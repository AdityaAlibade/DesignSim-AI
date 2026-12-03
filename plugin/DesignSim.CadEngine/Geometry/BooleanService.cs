using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using DesignSim.CadEngine.Generators;
using DesignSim.CadEngine.Models;
using DesignSim.CadEngine.Utilities;

namespace DesignSim.CadEngine.Geometry;

/// <summary>
/// Backwards-compatible Day 1 Boolean facade delegating to BooleanOperationService
/// and MountingPlateGenerator.
/// </summary>
public sealed class BooleanService
{
    private readonly MountingPlateGenerator _mountingPlateGenerator = new();

    public CadOperationResult CreatePlateWithHole(
        Document document,
        PlateWithHoleParameters parameters)
    {
        GeometryValidator.ValidatePlateWithHole(parameters);

        var plateParams = MountingPlateParameters.WithExplicitHoles(
            parameters.Origin,
            parameters.Length,
            parameters.Width,
            parameters.Thickness,
            parameters.HoleDiameter,
            new[] { new Point2D(parameters.HoleCenterX, parameters.HoleCenterY) });

        CadOperationResult op = _mountingPlateGenerator.Generate(document, plateParams);
        return op with
        {
            Summary = $"Created {parameters.Length} x {parameters.Width} x {parameters.Thickness} mm plate with {parameters.HoleDiameter} mm through-hole at ({parameters.HoleCenterX}, {parameters.HoleCenterY})."
        };
    }

    public CadOperationResult CreateMountingPlate(
        Document document,
        MountingPlateParameters parameters) =>
        _mountingPlateGenerator.Generate(document, parameters);

    public static void Subtract(Solid3d target, Solid3d cutter) =>
        BooleanOperationService.Subtract(target, cutter);

    public static void Union(Solid3d target, Solid3d tool) =>
        BooleanOperationService.Union(target, tool);

    public static void Intersect(Solid3d target, Solid3d tool) =>
        BooleanOperationService.Intersect(target, tool);
}
