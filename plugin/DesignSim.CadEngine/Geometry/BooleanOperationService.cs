using Autodesk.AutoCAD.DatabaseServices;
using DesignSim.CadEngine.Models;
using DesignSim.CadEngine.Utilities;

namespace DesignSim.CadEngine.Geometry;

/// <summary>
/// Reusable AutoCAD Solid3d Boolean operation helpers with overshoot cutter construction,
/// null/positive-volume validation, and deterministic disposal of cutter solids.
/// </summary>
public static class BooleanOperationService
{
    public const double ThroughHoleOvershootMm = 2.0;

    public static void Subtract(Solid3d target, Solid3d cutter)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(cutter);

        target.BooleanOperation(BooleanOperationType.BoolSubtract, cutter);
        ValidateSolidResult(target, "Boolean subtraction");
    }

    public static void Union(Solid3d target, Solid3d tool)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(tool);

        target.BooleanOperation(BooleanOperationType.BoolUnite, tool);
        ValidateSolidResult(target, "Boolean union");
    }

    public static void Intersect(Solid3d target, Solid3d tool)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(tool);

        target.BooleanOperation(BooleanOperationType.BoolIntersect, tool);
        ValidateSolidResult(target, "Boolean intersection");
    }

    /// <summary>
    /// Subtracts cylindrical through-holes from targetSolid using vertical overshoot cutters
    /// centered at each (x, y) offset relative to baseOrigin.
    /// </summary>
    public static void SubtractThroughHoles(
        Database db,
        Solid3d targetSolid,
        Point3D baseOrigin,
        double plateThickness,
        double holeDiameter,
        IEnumerable<Point2D> holeCenters)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(targetSolid);
        ArgumentNullException.ThrowIfNull(holeCenters);

        double radius = holeDiameter / 2.0;
        double cutterHeight = plateThickness + ThroughHoleOvershootMm;
        double cutterZ = baseOrigin.Z - (ThroughHoleOvershootMm / 2.0);

        foreach (Point2D hole in holeCenters)
        {
            var cutterParams = new CylinderParameters(
                new Point3D(baseOrigin.X + hole.X, baseOrigin.Y + hole.Y, cutterZ),
                radius,
                cutterHeight);

            using Solid3d cutter = Geometry3D.BuildCylinderSolid(db, cutterParams);
            Subtract(targetSolid, cutter);
        }
    }

    internal static void ValidateSolidResult(Solid3d solid, string operationName)
    {
        if (solid.IsNull)
        {
            throw new InvalidOperationException($"{operationName} produced a null Solid3d.");
        }

        double volume = solid.MassProperties.Volume;
        if (double.IsNaN(volume) || double.IsInfinity(volume) || volume <= 0.0)
        {
            throw new InvalidOperationException(
                $"{operationName} produced an invalid or non-positive Solid3d volume ({volume}).");
        }
    }
}
