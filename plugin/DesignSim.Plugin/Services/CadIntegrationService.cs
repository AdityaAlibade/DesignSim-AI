using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using System.Windows.Threading;
using DesignSim.CadEngine;
using DesignSim.CadEngine.Models;
using DesignSim.CadEngine.Utilities;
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

public interface ICadIntegrationService
{
    CadGenerationOutcome GenerateGeometry(DesignSpecification specification);
    CadGenerationOutcome RegenerateGeometry(
        DesignSpecification specification,
        string? expectedDocumentKey = null,
        string? previousEntityId = null);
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
/// </summary>
public static class CadParameterMapper
{
    public static CadMappingResult TryMap(DesignSpecification? specification)
    {
        if (specification is null)
        {
            return new CadMappingResult(false, "Design specification is null.", null);
        }

        if (!string.Equals(specification.Status, "ready", StringComparison.OrdinalIgnoreCase))
        {
            return new CadMappingResult(
                false,
                $"Cannot generate CAD when design status is '{specification.Status}'.",
                null);
        }

        if (!string.Equals(specification.Units, "mm", StringComparison.OrdinalIgnoreCase))
        {
            return new CadMappingResult(
                false,
                $"CAD engine expects normalized 'mm' units (received '{specification.Units}').",
                null);
        }

        string modelType = (specification.model_type_safe()).ToLowerInvariant();
        var p = specification.Parameters;

        try
        {
            switch (modelType)
            {
                case "rectangular_plate":
                {
                    if (p.Length is not double len || p.Width is not double wid || p.Thickness is not double thk)
                    {
                        return new CadMappingResult(
                            false,
                            "Missing required plate dimensions (length, width, thickness).",
                            null);
                    }

                    var box = new BoxParameters(new Point3D(0, 0, 0), len, wid, thk);
                    GeometryValidator.ValidateBox(box);
                    return new CadMappingResult(true, null, new CadBuildPlan(CadOperationKind.Box, Box: box));
                }

                case "box":
                {
                    double? zDim = p.Height ?? p.Thickness;
                    if (p.Length is not double len || p.Width is not double wid || zDim is not double hgt)
                    {
                        return new CadMappingResult(
                            false,
                            "Missing required box dimensions (length, width, height/thickness).",
                            null);
                    }

                    if (p.Height.HasValue && p.Thickness.HasValue &&
                        Math.Abs(p.Height.Value - p.Thickness.Value) > GeometryLimits.ToleranceMm)
                    {
                        return new CadMappingResult(
                            false,
                            $"Conflicting box dimensions: height ({p.Height.Value}) conflicts with thickness ({p.Thickness.Value}).",
                            null);
                    }

                    var box = new BoxParameters(new Point3D(0, 0, 0), len, wid, hgt);
                    GeometryValidator.ValidateBox(box);
                    return new CadMappingResult(true, null, new CadBuildPlan(CadOperationKind.Box, Box: box));
                }

                case "mounting_plate":
                {
                    if (p.Length is not double len || p.Width is not double wid || p.Thickness is not double thk)
                    {
                        return new CadMappingResult(
                            false,
                            "Missing required mounting plate dimensions (length, width, thickness).",
                            null);
                    }

                    int holeCount = p.HoleCount ?? p.HolePositions?.Count ?? 0;
                    if (holeCount == 0)
                    {
                        var box = new BoxParameters(new Point3D(0, 0, 0), len, wid, thk);
                        GeometryValidator.ValidateBox(box);
                        return new CadMappingResult(true, null, new CadBuildPlan(CadOperationKind.Box, Box: box));
                    }

                    if (p.HoleDiameter is not double holeDia)
                    {
                        return new CadMappingResult(
                            false,
                            "Missing required 'hole_diameter' for mounting plate.",
                            null);
                    }

                    if (p.HolePositions is not null)
                    {
                        if (p.HolePositions.Count == 0)
                        {
                            return new CadMappingResult(
                                false,
                                $"Hole count ({holeCount}) does not match explicit hole_positions (0).",
                                null);
                        }

                        if (holeCount > 0 && holeCount != p.HolePositions.Count)
                        {
                            return new CadMappingResult(
                                false,
                                $"Hole count ({holeCount}) does not match explicit hole_positions ({p.HolePositions.Count}).",
                                null);
                        }

                        var pts = p.HolePositions.Select(hp => new Point2D(hp.X, hp.Y)).ToArray();
                        var mpExplicit = MountingPlateParameters.WithExplicitHoles(
                            new Point3D(0, 0, 0),
                            len,
                            wid,
                            thk,
                            holeDia,
                            pts);
                        GeometryValidator.ResolveMountingPlateHoles(mpExplicit);
                        return new CadMappingResult(
                            true,
                            null,
                            new CadBuildPlan(CadOperationKind.MountingPlate, MountingPlate: mpExplicit));
                    }

                    if (holeCount == 4)
                    {
                        if (p.EdgeOffset is not double edgeOffset)
                        {
                            return new CadMappingResult(
                                false,
                                "Missing required 'edge_offset' for 4-corner mounting plate.",
                                null);
                        }

                        var mp = new MountingPlateParameters(
                            new Point3D(0, 0, 0),
                            len,
                            wid,
                            thk,
                            holeCount,
                            holeDia,
                            edgeOffset);
                        GeometryValidator.ResolveSymmetricCornerHoles(mp);
                        return new CadMappingResult(
                            true,
                            null,
                            new CadBuildPlan(CadOperationKind.MountingPlate, MountingPlate: mp));
                    }

                    return new CadMappingResult(
                        false,
                        $"CAD engine supports 0 holes, 4 holes with edge_offset, or explicit hole_positions; hole_count={holeCount} without hole_positions cannot be mapped.",
                        null);
                }

                case "cylinder":
                {
                    if (p.Height is not double height)
                    {
                        return new CadMappingResult(false, "Missing required 'height' for cylinder.", null);
                    }

                    if (!p.Radius.HasValue && !p.Diameter.HasValue)
                    {
                        return new CadMappingResult(false, "Missing required 'radius' or 'diameter' for cylinder.", null);
                    }

                    double rad = GeometryValidator.ResolveConsistentCylinderRadius(p.Radius, p.Diameter);
                    var cyl = new CylinderParameters(new Point3D(0, 0, 0), rad, height);
                    GeometryValidator.ValidateCylinder(cyl);
                    return new CadMappingResult(true, null, new CadBuildPlan(CadOperationKind.Cylinder, Cylinder: cyl));
                }

                case "l_bracket":
                {
                    if (p.Length is not double len || p.Width is not double wid ||
                        p.Height is not double hgt || p.Thickness is not double thk)
                    {
                        return new CadMappingResult(
                            false,
                            "Missing required L-bracket dimensions (length, width, height, thickness).",
                            null);
                    }

                    var lBracket = new LBracketParameters(new Point3D(0, 0, 0), len, wid, hgt, thk);
                    GeometryValidator.ValidateLBracket(lBracket);
                    return new CadMappingResult(
                        true,
                        null,
                        new CadBuildPlan(CadOperationKind.LBracket, LBracket: lBracket));
                }

                case "circular_flange":
                case "flange":
                {
                    double? odVal = p.OuterDiameter ?? p.Diameter;
                    double? idVal = p.InnerDiameter ?? p.BoreDiameter;
                    double? thkVal = p.Thickness ?? p.Height;
                    if (odVal is not double od || idVal is not double id || thkVal is not double thk)
                    {
                        return new CadMappingResult(
                            false,
                            "Missing required flange dimensions (outer_diameter, inner_diameter/bore_diameter, thickness).",
                            null);
                    }

                    int boltCount = p.BoltHoleCount ?? p.HoleCount ?? 0;
                    double boltDia = p.BoltHoleDiameter ?? p.HoleDiameter ?? 0.0;
                    double pcd = p.BoltCircleDiameter ?? 0.0;
                    var flange = new FlangeParameters(new Point3D(0, 0, 0), od, id, thk, boltCount, boltDia, pcd);
                    GeometryValidator.ValidateFlange(flange);
                    return new CadMappingResult(
                        true,
                        null,
                        new CadBuildPlan(CadOperationKind.CircularFlange, Flange: flange));
                }

                default:
                    return new CadMappingResult(
                        false,
                        $"Model type '{modelType}' is not supported by the CAD engine.",
                        null);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException or InvalidOperationException)
        {
            return new CadMappingResult(false, ex.Message, null);
        }
    }

    private static string model_type_safe(this DesignSpecification spec) =>
        spec.ModelType?.Trim() ?? string.Empty;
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
        string? previousEntityId = null)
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
                ExecuteSpecificationOperation(specification, expectedDocumentKey, previousEntityId));
        }

        return ExecuteSpecificationOperation(specification, expectedDocumentKey, previousEntityId);
    }

    private CadGenerationOutcome ExecuteSpecificationOperation(
        DesignSpecification specification,
        string? expectedDocumentKey,
        string? previousEntityId)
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
            var options = new CadGenerationOptions(
                PreservePlacement: true,
                PreserveVisualProperties: true,
                AllowMissingEntityRecovery: true,
                Revision: 1);

            CadGenerationResult result = resolvedPreviousId.HasValue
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
