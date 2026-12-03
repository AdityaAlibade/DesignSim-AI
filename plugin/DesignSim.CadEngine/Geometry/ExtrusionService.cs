using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using DesignSim.CadEngine.Models;
using DesignSim.CadEngine.Utilities;

namespace DesignSim.CadEngine.Geometry;

/// <summary>
/// Extrudes closed planar AutoCAD curve profiles into native 3D solids.
/// Disposes all temporary Region and profile objects cleanly.
/// </summary>
public sealed class ExtrusionService
{
    public CadOperationResult ExtrudeProfile(Document document, Curve profile, double height)
    {
        CurveProfileValidator.ValidateClosedPlanarCurve(profile, height);

        return TransactionHelper.ExecuteInModelSpace(document, (db, tr, modelSpace) =>
        {
            Solid3d solid = ExtrudeCurveToSolid(db, profile, height);
            ObjectId id = TransactionHelper.AppendToModelSpace(tr, modelSpace, solid);
            double measuredVolume = solid.MassProperties.Volume;

            return new CadOperationResult(
                id,
                "Solid3d",
                $"Extruded closed planar profile by {height} mm.",
                measuredVolume);
        });
    }

    public CadOperationResult ExtrudeRectangle(
        Document document,
        RectangleParameters rectangle,
        double height)
    {
        GeometryValidator.ValidateRectangle(rectangle);
        GeometryValidator.ValidatePositive(height, nameof(height));

        using Polyline profile = Geometry2D.BuildClosedRectanglePolyline(rectangle);
        CurveProfileValidator.ValidateClosedPlanarCurve(profile, height);

        return TransactionHelper.ExecuteInModelSpace(document, (db, tr, modelSpace) =>
        {
            Solid3d solid = ExtrudeCurveToSolid(db, profile, height);
            ObjectId id = TransactionHelper.AppendToModelSpace(tr, modelSpace, solid);
            double measuredVolume = solid.MassProperties.Volume;
            double expectedVolume = GeometryVolumeCalculator.BoxVolume(
                rectangle.Length,
                rectangle.Width,
                height);

            return new CadOperationResult(
                id,
                "Solid3d",
                $"Extruded {rectangle.Length} x {rectangle.Width} mm rectangle by {height} mm.",
                measuredVolume,
                expectedVolume);
        });
    }

    private static Solid3d ExtrudeCurveToSolid(Database db, Curve profile, double height)
    {
        DBObjectCollection? curves = null;
        DBObjectCollection? regions = null;

        try
        {
            curves = new DBObjectCollection { profile };
            regions = Region.CreateFromCurves(curves);

            if (regions is null || regions.Count == 0 || regions[0] is not Region region)
            {
                throw new InvalidOperationException(
                    "Failed to create a planar Region from the supplied closed profile.");
            }

            if (region.Area <= 0.0)
            {
                throw new InvalidOperationException(
                    "Extrusion profile produced a zero-area Region.");
            }

            var solid = new Solid3d();
            solid.SetDatabaseDefaults(db);
            solid.Extrude(region, height, 0.0);

            if (solid.IsNull)
            {
                solid.Dispose();
                throw new InvalidOperationException("Solid3d extrusion produced a null solid.");
            }

            return solid;
        }
        finally
        {
            TransactionHelper.DisposeCollection(regions);
            curves?.Dispose();
        }
    }
}
