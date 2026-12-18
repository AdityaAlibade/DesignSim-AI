using System.IO;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using System.Windows.Threading;
using DesignSim.CadEngine;
using DesignSim.CadEngine.Features;
using DesignSim.CadEngine.Models;
using DesignSim.CadEngine.Services;
using DesignSim.CadEngine.Utilities;
using DesignSim.Core.Features;
using DesignSim.Core.Models;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DesignSim.Plugin.Services;

public sealed record CadGenerationOutcome(
    bool Succeeded,
    bool IsUnsupported,
    string Message,
    string? EntityId = null,
    double? MeasuredVolume = null,
    double? ExpectedVolume = null,
    string? DocumentKey = null,
    bool PreviousEntityMissing = false,
    IReadOnlyList<string>? Warnings = null,
    IReadOnlyList<string>? EntityIds = null,
    bool GeometryReplaced = true);

public sealed record CadExportOutcome(
    bool Succeeded,
    string Message,
    string? OutputPath = null,
    string? ExportScope = null);

public interface ICadIntegrationService
{
    CadGenerationOutcome GenerateGeometry(DesignSpecification specification);
    CadGenerationOutcome RegenerateGeometry(
        DesignSpecification specification,
        string? expectedDocumentKey = null,
        string? previousEntityId = null);
    CadGenerationOutcome ExecuteRevisionGeometry(
        DesignSpecification specification,
        string? expectedDocumentKey,
        string? previousEntityId,
        int revision,
        string? designId,
        bool isRestoration = false) =>
        RegenerateGeometry(specification, expectedDocumentKey, previousEntityId);
    CadExportOutcome ExportSelectedDesign(
        string? expectedDocumentKey,
        string entityId,
        string outputPath,
        bool overwrite = true) =>
        new(false, "Selected design export is only available inside AutoCAD.", outputPath, "SelectedDesignEntity");

    FeatureExecutionResult ExecuteFeatureGraph(
        FeatureDesignSpecification specification,
        string? expectedDocumentKey,
        string? previousEntityId,
        int revision,
        string? designId) =>
        new() { Succeeded = false, Status = "error", Message = "Feature CAD execution is only available inside AutoCAD." };

    FeatureExecutionResult ExecuteFeatureGraph(
        FeatureDesignSpecification specification,
        string? expectedDocumentKey,
        IReadOnlyList<string>? previousEntityIds,
        int revision,
        string? designId) =>
        ExecuteFeatureGraph(specification, expectedDocumentKey, previousEntityIds?.FirstOrDefault(), revision, designId);
}

public enum CadOperationKind
{
    Box,
    MountingPlate,
    PlateWithSingleHole,
    Cylinder,
    LBracket,
    CircularFlange
}

public sealed record CadBuildPlan(
    CadOperationKind Operation,
    BoxParameters? Box = null,
    MountingPlateParameters? MountingPlate = null,
    PlateWithHoleParameters? SingleHolePlate = null,
    CylinderParameters? Cylinder = null,
    LBracketParameters? LBracket = null,
    FlangeParameters? Flange = null);

public sealed record CadMappingResult(
    bool IsSupported,
    string? ErrorMessage,
    CadBuildPlan? Plan);

/// <summary>
/// Pure C# parameter mapper validating DesignSpecification before touching AutoCAD.
/// Delegates directly to <see cref="CadSpecificationMapper"/> to maintain single-source-of-truth parity.
/// </summary>
public static class CadParameterMapper
{
    public static CadMappingResult TryMap(DesignSpecification? specification)
    {
        (GeometryValidationResult validation, CadGenerationPlan? plan) = CadSpecificationMapper.TryMap(specification);
        if (!validation.IsValid || plan is null)
        {
            return new CadMappingResult(false, validation.ErrorMessage ?? "Design specification could not be mapped.", null);
        }

        CadBuildPlan? buildPlan = plan.ModelKind switch
        {
            CadModelKind.RectangularPlate => new CadBuildPlan(CadOperationKind.Box, Box: plan.RectangularPlate!.ToBoxParameters()),
            CadModelKind.Box => new CadBuildPlan(CadOperationKind.Box, Box: plan.Box),
            CadModelKind.MountingPlate => new CadBuildPlan(CadOperationKind.MountingPlate, MountingPlate: plan.MountingPlate),
            CadModelKind.Cylinder => new CadBuildPlan(CadOperationKind.Cylinder, Cylinder: plan.Cylinder),
            CadModelKind.LBracket => new CadBuildPlan(CadOperationKind.LBracket, LBracket: plan.LBracket),
            CadModelKind.CircularFlange => new CadBuildPlan(CadOperationKind.CircularFlange, Flange: plan.Flange),
            _ => null
        };

        return buildPlan is not null
            ? new CadMappingResult(true, null, buildPlan)
            : new CadMappingResult(false, $"Model type '{plan.ModelType}' is not supported by the CAD engine.", null);
    }
}

/// <summary>
/// Bridges validated specifications from the WPF UI onto AutoCAD's main thread and Member 2's CadEngineService.
/// Never executes drawing operations from background HTTP threads.
/// </summary>
public sealed class CadIntegrationService : ICadIntegrationService
{
    private readonly Dispatcher? _uiDispatcher;
    private readonly CadEngineService _cadEngine = new();

    public CadIntegrationService(Dispatcher? uiDispatcher = null)
    {
        _uiDispatcher = uiDispatcher;
    }

    public CadGenerationOutcome GenerateGeometry(DesignSpecification specification) =>
        RegenerateGeometry(specification, expectedDocumentKey: null, previousEntityId: null);

    public CadGenerationOutcome RegenerateGeometry(
        DesignSpecification specification,
        string? expectedDocumentKey = null,
        string? previousEntityId = null) =>
        ExecuteRevisionGeometry(specification, expectedDocumentKey, previousEntityId, revision: 1, designId: null, isRestoration: false);

    public CadGenerationOutcome ExecuteRevisionGeometry(
        DesignSpecification specification,
        string? expectedDocumentKey,
        string? previousEntityId,
        int revision,
        string? designId,
        bool isRestoration = false)
    {
        CadMappingResult mapping = CadParameterMapper.TryMap(specification);
        if (!mapping.IsSupported || mapping.Plan is null)
        {
            return new CadGenerationOutcome(
                Succeeded: false,
                IsUnsupported: true,
                Message: mapping.ErrorMessage ?? "Design cannot be mapped to CAD geometry.");
        }

        if (_uiDispatcher is not null && !_uiDispatcher.CheckAccess())
        {
            return _uiDispatcher.Invoke(() =>
                ExecuteSpecificationOperation(specification, expectedDocumentKey, previousEntityId, revision, designId, isRestoration));
        }

        return ExecuteSpecificationOperation(specification, expectedDocumentKey, previousEntityId, revision, designId, isRestoration);
    }

    public CadExportOutcome ExportSelectedDesign(
        string? expectedDocumentKey,
        string entityId,
        string outputPath,
        bool overwrite = true)
    {
        if (string.IsNullOrWhiteSpace(entityId))
        {
            return new CadExportOutcome(false, "No tracked AutoCAD entity exists to export.");
        }

        if (_uiDispatcher is not null && !_uiDispatcher.CheckAccess())
        {
            return _uiDispatcher.Invoke(() =>
                ExecuteExportOperation(expectedDocumentKey, entityId, outputPath, overwrite));
        }

        return ExecuteExportOperation(expectedDocumentKey, entityId, outputPath, overwrite);
    }

    public FeatureExecutionResult ExecuteFeatureGraph(
        FeatureDesignSpecification specification,
        string? expectedDocumentKey,
        string? previousEntityId,
        int revision,
        string? designId) =>
        ExecuteFeatureGraph(
            specification,
            expectedDocumentKey,
            string.IsNullOrWhiteSpace(previousEntityId) ? null : new[] { previousEntityId },
            revision,
            designId);

    public FeatureExecutionResult ExecuteFeatureGraph(
        FeatureDesignSpecification specification,
        string? expectedDocumentKey,
        IReadOnlyList<string>? previousEntityIds,
        int revision,
        string? designId)
    {
        if (_uiDispatcher is not null && !_uiDispatcher.CheckAccess())
        {
            return _uiDispatcher.Invoke(() =>
                RunFeatureGraphOnUiThread(specification, expectedDocumentKey, previousEntityIds, revision, designId));
        }

        return RunFeatureGraphOnUiThread(specification, expectedDocumentKey, previousEntityIds, revision, designId);
    }

    private FeatureExecutionResult RunFeatureGraphOnUiThread(
        FeatureDesignSpecification specification,
        string? expectedDocumentKey,
        IReadOnlyList<string>? previousEntityIds,
        int revision,
        string? designId)
    {
        Document? doc;
        try
        {
            doc = AcApp.DocumentManager.MdiActiveDocument;
        }
        catch
        {
            doc = null;
        }

        if (doc is null)
        {
            return new FeatureExecutionResult
            {
                Status = "error",
                Succeeded = false,
                ErrorCode = CadErrorCodes.NoActiveDocument,
                Message = "No active AutoCAD drawing is open."
            };
        }

        string activeDocKey = AutoCadDocumentContextProvider.ComputeDocumentKey(doc);
        if (!string.IsNullOrWhiteSpace(expectedDocumentKey) &&
            !string.Equals(activeDocKey, expectedDocumentKey, StringComparison.Ordinal))
        {
            return new FeatureExecutionResult
            {
                Status = "error",
                Succeeded = false,
                ErrorCode = CadErrorCodes.WrongDocument,
                Message = "Active drawing changed during feature execution; aborted cleanly to protect other drawings."
            };
        }

        var resolvedPrevious = new List<ObjectId>();
        if (previousEntityIds is not null)
        {
            foreach (string rawPrev in previousEntityIds)
            {
                if (!string.IsNullOrWhiteSpace(rawPrev) && TryResolveLiveEntityId(doc, rawPrev, out ObjectId liveId))
                {
                    resolvedPrevious.Add(liveId);
                }
            }
        }

        var engine = new FeatureExecutionEngine();
        var opts = new CadGenerationOptions(
            PreservePlacement: true,
            PreserveVisualProperties: true,
            AllowMissingEntityRecovery: true,
            Revision: revision > 0 ? revision : 1,
            DesignId: designId);
        return engine.Execute(doc, specification, resolvedPrevious, opts);
    }

    private CadGenerationOutcome ExecuteSpecificationOperation(
        DesignSpecification specification,
        string? expectedDocumentKey,
        string? previousEntityId,
        int revision,
        string? designId,
        bool isRestoration)
    {
        Document? doc;
        try
        {
            doc = AcApp.DocumentManager.MdiActiveDocument;
        }
        catch
        {
            doc = null;
        }

        if (doc is null)
        {
            return new CadGenerationOutcome(
                Succeeded: false,
                IsUnsupported: false,
                Message: "No active AutoCAD drawing is open. Open or create a metric drawing and try again.");
        }

        string activeDocKey = AutoCadDocumentContextProvider.ComputeDocumentKey(doc);
        if (!string.IsNullOrWhiteSpace(expectedDocumentKey) &&
            !string.Equals(activeDocKey, expectedDocumentKey, StringComparison.Ordinal))
        {
            doc.Editor.WriteMessage("\n[DesignSim AI] Active drawing changed before geometry generation; operation aborted to prevent modifying another drawing.\n");
            return new CadGenerationOutcome(
                Succeeded: false,
                IsUnsupported: false,
                Message: "Active drawing changed during operation. Generation aborted to prevent creating geometry in the wrong drawing.",
                DocumentKey: activeDocKey);
        }

        ObjectId? resolvedPreviousId = null;
        bool previousEntityMissing = false;

        if (!string.IsNullOrWhiteSpace(previousEntityId))
        {
            if (TryResolveLiveEntityId(doc, previousEntityId, out ObjectId parsedId))
            {
                resolvedPreviousId = parsedId;
            }
            else
            {
                previousEntityMissing = true;
            }
        }

        try
        {
            int targetRev = Math.Max(1, revision);
            string opPrefix = isRestoration ? "restore" : (resolvedPreviousId.HasValue ? "regen" : "gen");
            var options = new CadGenerationOptions(
                PreservePlacement: true,
                PreserveVisualProperties: true,
                AllowMissingEntityRecovery: true,
                Revision: targetRev,
                DesignId: designId,
                OperationId: $"{opPrefix}-r{targetRev}-{Guid.NewGuid().ToString("N")[..8]}");

            CadGenerationResult result = isRestoration
                ? _cadEngine.RestoreRevision(doc, specification, resolvedPreviousId, targetRev, options)
                : resolvedPreviousId.HasValue
                    ? _cadEngine.Regenerate(doc, specification, resolvedPreviousId, options)
                    : _cadEngine.Generate(doc, specification, options);

            if (!result.Success)
            {
                bool isUnsupported = string.Equals(result.ErrorCode, CadErrorCodes.UnsupportedModelType, StringComparison.Ordinal);
                doc.Editor.WriteMessage($"\n[DesignSim AI] CAD error ({result.ErrorCode}): {result.ErrorMessage}\n");
                return new CadGenerationOutcome(
                    Succeeded: false,
                    IsUnsupported: isUnsupported,
                    Message: result.ErrorMessage ?? "CAD generation failed.",
                    DocumentKey: activeDocKey,
                    PreviousEntityMissing: previousEntityMissing || result.PreviousEntityMissing,
                    Warnings: result.Warnings);
            }

            doc.Editor.WriteMessage(
                $"\n[DesignSim AI] {result.Summary} ObjectId={result.EntityId}" +
                (result.MeasuredVolume.HasValue ? $" | Volume={result.MeasuredVolume.Value:F2} mm^3\n" : "\n"));

            return new CadGenerationOutcome(
                Succeeded: true,
                IsUnsupported: false,
                Message: result.Summary,
                EntityId: result.EntityId,
                MeasuredVolume: result.MeasuredVolume,
                ExpectedVolume: result.ExpectedVolume,
                DocumentKey: activeDocKey,
                PreviousEntityMissing: previousEntityMissing || result.PreviousEntityMissing,
                Warnings: result.Warnings,
                EntityIds: result.EntityIds,
                GeometryReplaced: result.GeometryReplaced);
        }
        catch (Exception ex)
        {
            doc.Editor.WriteMessage($"\n[DesignSim AI] CAD generation error: {ex.Message}\n");
            return new CadGenerationOutcome(
                Succeeded: false,
                IsUnsupported: false,
                Message: $"CAD operation failed: {ex.Message}",
                DocumentKey: activeDocKey,
                PreviousEntityMissing: previousEntityMissing);
        }
    }

    private CadExportOutcome ExecuteExportOperation(
        string? expectedDocumentKey,
        string rawEntityId,
        string outputPath,
        bool overwrite)
    {
        Document? doc;
        try
        {
            doc = AcApp.DocumentManager.MdiActiveDocument;
        }
        catch
        {
            doc = null;
        }

        if (doc is null)
        {
            return new CadExportOutcome(false, "No active AutoCAD drawing is open to export from.");
        }

        string activeDocKey = AutoCadDocumentContextProvider.ComputeDocumentKey(doc);
        if (!string.IsNullOrWhiteSpace(expectedDocumentKey) &&
            !string.Equals(activeDocKey, expectedDocumentKey, StringComparison.Ordinal))
        {
            return new CadExportOutcome(false, "Active drawing changed before export; switch back to the originating drawing.");
        }

        if (!TryResolveLiveEntityId(doc, rawEntityId, out ObjectId liveId))
        {
            return new CadExportOutcome(false, "Tracked solid entity is missing or erased in this drawing; regenerate geometry before exporting.");
        }

        CadExportFormat fmt = Path.GetExtension(outputPath).Equals(".dxf", StringComparison.OrdinalIgnoreCase)
            ? CadExportFormat.Dxf
            : CadExportFormat.Dwg;

        CadExportResult res = _cadEngine.ExportDesign(doc, liveId, outputPath, fmt, overwrite);
        return res.Success
            ? new CadExportOutcome(true, $"Exported {res.Format.ToString().ToUpperInvariant()} ({res.ExportScope}) to '{Path.GetFileName(res.OutputPath)}'.", res.OutputPath, res.ExportScope)
            : new CadExportOutcome(false, res.ErrorMessage ?? "Export failed.", res.OutputPath, res.ExportScope);
    }

    private static bool TryResolveLiveEntityId(Document doc, string rawEntityId, out ObjectId liveId)
    {
        liveId = ObjectId.Null;
        string trimmed = rawEntityId.Trim().Trim('(', ')');
        if (!long.TryParse(trimmed, out long rawPtr) || rawPtr == 0)
        {
            return false;
        }

        var candidate = new ObjectId(new IntPtr(rawPtr));
        if (candidate.IsNull || !candidate.IsValid || candidate.Database != doc.Database)
        {
            return false;
        }

        try
        {
            return TransactionHelper.ExecuteInModelSpace(doc, (_, tr, _) =>
            {
                if (tr.GetObject(candidate, OpenMode.ForRead, openErased: false) is Entity ent && !ent.IsErased)
                {
                    return true;
                }

                return false;
            }) && Assign(candidate, out liveId);
        }
        catch
        {
            return false;
        }
    }

    private static bool Assign(ObjectId source, out ObjectId target)
    {
        target = source;
        return true;
    }
}
