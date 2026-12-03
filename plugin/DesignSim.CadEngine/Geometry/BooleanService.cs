using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using DesignSim.CadEngine.Models;
using DesignSim.CadEngine.Utilities;

namespace DesignSim.CadEngine.Geometry;

/// <summary>
/// Native AutoCAD Solid3d Boolean operations (subtraction primary; union/intersection utilities).
/// </summary>
public sealed class BooleanService
{
    private const double ThroughHoleOvershootMm = 2.0;

    /// <summary>
    /// Creates a rectangular plate solid and subtracts a cylindrical cutter to produce a genuine through-hole.
    /// </summary>
    public CadOperationResult CreatePlateWithHole(
        Document document,
        PlateWithHoleParameters parameters)
    {
        GeometryValidator.ValidatePlateWithHole(parameters);

        return TransactionHelper.ExecuteInModelSpace(document, (db, tr, modelSpace) =>
        {
            var boxParams = new BoxParameters(
                parameters.Origin,
                parameters.Length,
                parameters.Width,
                parameters.Thickness);

            var cylinderParams = new CylinderParameters(
                new Point3D(
                    parameters.Origin.X + parameters.HoleCenterX,
                    parameters.Origin.Y + parameters.HoleCenterY,
                    parameters.Origin.Z - ThroughHoleOvershootMm / 2.0),
                parameters.HoleDiameter / 2.0,
                parameters.Thickness + ThroughHoleOvershootMm);

            Solid3d? plate = null;
            Solid3d? cutter = null;

            try
            {
                plate = Geometry3D.BuildBoxSolid(db, boxParams);
                cutter = Geometry3D.BuildCylinderSolid(db, cylinderParams);

                Subtract(plate, cutter);

                if (plate.IsNull || plate.MassProperties.Volume <= 0.0)
                {
                    throw new InvalidOperationException(
                        "Boolean subtraction failed to produce a valid 3D solid.");
                }

                ObjectId id = TransactionHelper.AppendToModelSpace(tr, modelSpace, plate);
                double measuredVolume = plate.MassProperties.Volume;
                double expectedVolume = GeometryVolumeCalculator.PlateWithThroughHoleVolume(
                    parameters.Length,
                    parameters.Width,
                    parameters.Thickness,
                    parameters.HoleDiameter);

                plate = null; // Ownership transferred to ModelSpace / Transaction.

                return new CadOperationResult(
                    id,
                    "Solid3d",
                    $"Created {parameters.Length} x {parameters.Width} x {parameters.Thickness} mm plate with {parameters.HoleDiameter} mm through-hole at ({parameters.HoleCenterX}, {parameters.HoleCenterY}).",
                    measuredVolume,
                    expectedVolume);
            }
            finally
            {
                cutter?.Dispose();
                plate?.Dispose();
            }
        });
    }

    public CadOperationResult CreateMountingPlate(
        Document document,
        MountingPlateParameters parameters)
    {
        IReadOnlyList<(double X, double Y)> holes = GeometryValidator.ResolveSymmetricCornerHoles(parameters);

        return TransactionHelper.ExecuteInModelSpace(document, (db, tr, modelSpace) =>
        {
            var boxParams = new BoxParameters(
                parameters.Origin,
                parameters.Length,
                parameters.Width,
                parameters.Thickness);

            Solid3d? plate = null;
            var cutters = new List<Solid3d>();

            try
            {
                plate = Geometry3D.BuildBoxSolid(db, boxParams);

                foreach (var (hx, hy) in holes)
                {
                    var cylParams = new CylinderParameters(
                        new Point3D(
                            parameters.Origin.X + hx,
                            parameters.Origin.Y + hy,
                            parameters.Origin.Z - ThroughHoleOvershootMm / 2.0),
                        parameters.HoleDiameter / 2.0,
                        parameters.Thickness + ThroughHoleOvershootMm);

                    var cutter = Geometry3D.BuildCylinderSolid(db, cylParams);
                    cutters.Add(cutter);
                    Subtract(plate, cutter);
                }

                if (plate.IsNull || plate.MassProperties.Volume <= 0.0)
                {
                    throw new InvalidOperationException(
                        "Boolean subtraction failed to produce a valid mounting plate solid.");
                }

                ObjectId id = TransactionHelper.AppendToModelSpace(tr, modelSpace, plate);
                double measuredVolume = plate.MassProperties.Volume;
                double expectedVolume = GeometryVolumeCalculator.MountingPlateVolume(
                    parameters.Length,
                    parameters.Width,
                    parameters.Thickness,
                    parameters.HoleCount,
                    parameters.HoleDiameter);

                plate = null;

                return new CadOperationResult(
                    id,
                    "Solid3d",
                    $"Created {parameters.Length} x {parameters.Width} x {parameters.Thickness} mm mounting plate with {parameters.HoleCount} x {parameters.HoleDiameter} mm holes.",
                    measuredVolume,
                    expectedVolume);
            }
            finally
            {
                foreach (var cutter in cutters)
                {
                    cutter.Dispose();
                }

                plate?.Dispose();
            }
        });
    }

    public static void Subtract(Solid3d target, Solid3d cutter)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(cutter);
        target.BooleanOperation(BooleanOperationType.BoolSubtract, cutter);
    }

    public static void Union(Solid3d target, Solid3d tool)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(tool);
        target.BooleanOperation(BooleanOperationType.BoolUnite, tool);
    }

    public static void Intersect(Solid3d target, Solid3d tool)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(tool);
        target.BooleanOperation(BooleanOperationType.BoolIntersect, tool);
    }
}
