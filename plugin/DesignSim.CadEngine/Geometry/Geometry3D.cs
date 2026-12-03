using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using DesignSim.CadEngine.Models;
using DesignSim.CadEngine.Utilities;

namespace DesignSim.CadEngine.Geometry;

/// <summary>
/// Native AutoCAD 3D Solid3d primitive builders (Box and Cylinder).
/// </summary>
public sealed class Geometry3D
{
    public CadOperationResult CreateBox(Document document, BoxParameters parameters)
    {
        GeometryValidator.ValidateBox(parameters);

        return TransactionHelper.ExecuteInModelSpace(document, (db, tr, modelSpace) =>
        {
            Solid3d solid = BuildBoxSolid(db, parameters);
            ObjectId id = TransactionHelper.AppendToModelSpace(tr, modelSpace, solid);
            double measuredVolume = solid.MassProperties.Volume;
            double expectedVolume = GeometryVolumeCalculator.BoxVolume(
                parameters.Length,
                parameters.Width,
                parameters.Height);

            return new CadOperationResult(
                id,
                "Solid3d",
                $"Created Solid3d box {parameters.Length} x {parameters.Width} x {parameters.Height} mm.",
                measuredVolume,
                expectedVolume);
        });
    }

    public CadOperationResult CreateCylinder(Document document, CylinderParameters parameters)
    {
        GeometryValidator.ValidateCylinder(parameters);

        return TransactionHelper.ExecuteInModelSpace(document, (db, tr, modelSpace) =>
        {
            Solid3d solid = BuildCylinderSolid(db, parameters);
            ObjectId id = TransactionHelper.AppendToModelSpace(tr, modelSpace, solid);
            double measuredVolume = solid.MassProperties.Volume;
            double expectedVolume = GeometryVolumeCalculator.CylinderVolume(
                parameters.Radius,
                parameters.Height);

            return new CadOperationResult(
                id,
                "Solid3d",
                $"Created Solid3d cylinder R={parameters.Radius} mm, H={parameters.Height} mm.",
                measuredVolume,
                expectedVolume);
        });
    }

    /// <summary>
    /// Builds a Solid3d box whose lower-left-bottom corner sits at parameters.Origin.
    /// (Solid3d.CreateBox defaults to centering at WCS origin.)
    /// </summary>
    internal static Solid3d BuildBoxSolid(Database db, BoxParameters parameters)
    {
        var solid = new Solid3d();
        solid.SetDatabaseDefaults(db);
        solid.CreateBox(parameters.Length, parameters.Width, parameters.Height);

        var displacement = new Vector3d(
            parameters.Origin.X + parameters.Length / 2.0,
            parameters.Origin.Y + parameters.Width / 2.0,
            parameters.Origin.Z + parameters.Height / 2.0);
        solid.TransformBy(Matrix3d.Displacement(displacement));

        return solid;
    }

    /// <summary>
    /// Builds a Solid3d cylinder using CreateFrustum whose bottom circular face center
    /// sits at parameters.BaseCenter. (CreateFrustum defaults to centering at WCS origin.)
    /// </summary>
    internal static Solid3d BuildCylinderSolid(Database db, CylinderParameters parameters)
    {
        var solid = new Solid3d();
        solid.SetDatabaseDefaults(db);
        solid.CreateFrustum(
            parameters.Height,
            parameters.Radius,
            parameters.Radius,
            parameters.Radius);

        var displacement = new Vector3d(
            parameters.BaseCenter.X,
            parameters.BaseCenter.Y,
            parameters.BaseCenter.Z + parameters.Height / 2.0);
        solid.TransformBy(Matrix3d.Displacement(displacement));

        return solid;
    }
}
