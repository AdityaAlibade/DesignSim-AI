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

                    if (p.HolePositions is { Count: > 0 } holePositions)
                    {
                        if (holeCount > 0 && holeCount != holePositions.Count)
                        {
                            return new CadMappingResult(
                                false,
                                $"Hole count ({holeCount}) does not match explicit hole_positions ({holePositions.Count}).",
                                null);
                        }

                        var pts = holePositions.Select(hp => new Point2D(hp.X, hp.Y)).ToArray();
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
                CadOperationKind.LBracket => _cadEngine.CreateLBracket(doc, plan.LBracket!),
                CadOperationKind.CircularFlange => _cadEngine.CreateFlange(doc, plan.Flange!),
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
