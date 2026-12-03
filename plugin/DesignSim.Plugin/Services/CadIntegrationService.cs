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
    double? ExpectedVolume = null);

public interface ICadIntegrationService
{
    CadGenerationOutcome GenerateGeometry(DesignSpecification specification);
}

public enum CadOperationKind
{
    Box,
    MountingPlate,
    PlateWithSingleHole,
    Cylinder
}

public sealed record CadBuildPlan(
    CadOperationKind Operation,
    BoxParameters? Box = null,
    MountingPlateParameters? MountingPlate = null,
    PlateWithHoleParameters? SingleHolePlate = null,
    CylinderParameters? Cylinder = null);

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
                case "box":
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

                case "mounting_plate":
                {
                    if (p.Length is not double len || p.Width is not double wid || p.Thickness is not double thk)
                    {
                        return new CadMappingResult(
                            false,
                            "Missing required mounting plate dimensions (length, width, thickness).",
                            null);
                    }

                    int holeCount = p.HoleCount ?? 0;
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

                    if (holeCount == 1 && p.HolePositions is { Count: 1 })
                    {
                        var pos = p.HolePositions[0];
                        var single = new PlateWithHoleParameters(
                            new Point3D(0, 0, 0),
                            len,
                            wid,
                            thk,
                            holeDia,
                            pos.X,
                            pos.Y);
                        GeometryValidator.ValidatePlateWithHole(single);
                        return new CadMappingResult(
                            true,
                            null,
                            new CadBuildPlan(CadOperationKind.PlateWithSingleHole, SingleHolePlate: single));
                    }

                    return new CadMappingResult(
                        false,
                        $"CAD engine currently supports 0, 4 (with edge_offset), or 1 (with hole_positions) holes; hole_count={holeCount} is not yet supported.",
                        null);
                }

                case "cylinder":
                {
                    if (p.Height is not double height)
                    {
                        return new CadMappingResult(false, "Missing required 'height' for cylinder.", null);
                    }

                    double? radius = p.Radius ?? (p.Diameter.HasValue ? p.Diameter.Value / 2.0 : null);
                    if (radius is not double rad)
                    {
                        return new CadMappingResult(false, "Missing required 'radius' or 'diameter' for cylinder.", null);
                    }

                    var cyl = new CylinderParameters(new Point3D(0, 0, 0), rad, height);
                    GeometryValidator.ValidateCylinder(cyl);
                    return new CadMappingResult(true, null, new CadBuildPlan(CadOperationKind.Cylinder, Cylinder: cyl));
                }

                case "l_bracket":
                case "circular_flange":
                    return new CadMappingResult(
                        false,
                        $"Model type '{modelType}' is recognized by the backend, but native CAD generation in DesignSim.CadEngine is pending Member 2's Day 3 implementation.",
                        null);

                default:
                    return new CadMappingResult(
                        false,
                        $"Model type '{modelType}' is not supported by the CAD engine.",
                        null);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException)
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

    public CadGenerationOutcome GenerateGeometry(DesignSpecification specification)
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
            return _uiDispatcher.Invoke(() => ExecuteBuildPlan(mapping.Plan));
        }

        return ExecuteBuildPlan(mapping.Plan);
    }

    private CadGenerationOutcome ExecuteBuildPlan(CadBuildPlan plan)
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null)
        {
            return new CadGenerationOutcome(
                Succeeded: false,
                IsUnsupported: false,
                Message: "No active AutoCAD drawing is open. Open or create a metric drawing and try again.");
        }

        try
        {
            CadOperationResult result = plan.Operation switch
            {
                CadOperationKind.Box => _cadEngine.CreateBox(doc, plan.Box!),
                CadOperationKind.MountingPlate => _cadEngine.CreateMountingPlate(doc, plan.MountingPlate!),
                CadOperationKind.PlateWithSingleHole => _cadEngine.CreatePlateWithHole(doc, plan.SingleHolePlate!),
                CadOperationKind.Cylinder => _cadEngine.CreateCylinder(doc, plan.Cylinder!),
                _ => throw new NotSupportedException($"Unsupported CAD operation: {plan.Operation}")
            };

            doc.Editor.WriteMessage(
                $"\n[DesignSim AI] {result.Summary} ObjectId={result.EntityId}" +
                (result.MeasuredVolume.HasValue ? $" | Volume={result.MeasuredVolume.Value:F2} mm^3\n" : "\n"));

            return new CadGenerationOutcome(
                Succeeded: true,
                IsUnsupported: false,
                Message: result.Summary,
                EntityId: result.EntityId.ToString(),
                MeasuredVolume: result.MeasuredVolume,
                ExpectedVolume: result.ExpectedVolume);
        }
        catch (Exception ex)
        {
            doc.Editor.WriteMessage($"\n[DesignSim AI] CAD generation error: {ex.Message}\n");
            return new CadGenerationOutcome(
                Succeeded: false,
                IsUnsupported: false,
                Message: $"CAD generation failed: {ex.Message}");
        }
    }
}
