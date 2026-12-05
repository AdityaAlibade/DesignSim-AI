using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using DesignSim.CadEngine.Geometry;
using DesignSim.CadEngine.Models;
using DesignSim.CadEngine.Utilities;

namespace DesignSim.CadEngine.Generators;

/// <summary>
/// Generates a circular flange Solid3d with a central bore and optional symmetric bolt circle holes.
/// </summary>
public sealed class FlangeGenerator
{
    public CadOperationResult Generate(Document document, FlangeParameters parameters)
    {
        GeometryValidator.ValidateFlange(parameters);

        return TransactionHelper.ExecuteInModelSpace(document, (db, tr, modelSpace) =>
        {
            Solid3d? flange = null;
            try
            {
                (flange, string summary, double expectedVolume, double measuredVolume) = BuildSolid(db, parameters);
                ObjectId id = TransactionHelper.AppendToModelSpace(tr, modelSpace, flange);
                flange = null;

                return new CadOperationResult(id, "Solid3d", summary, measuredVolume, expectedVolume);
            }
            finally
            {
                flange?.Dispose();
            }
        });
    }

    internal (Solid3d Solid, string Summary, double ExpectedVolume, double MeasuredVolume) BuildSolid(
        Database db,
        FlangeParameters parameters)
    {
        GeometryValidator.ValidateFlange(parameters);

        var outerParams = new CylinderParameters(
            parameters.BaseCenter,
            parameters.OuterDiameter / 2.0,
            parameters.Thickness);

        var boreParams = new CylinderParameters(
            new Point3D(
                parameters.BaseCenter.X,
                parameters.BaseCenter.Y,
                parameters.BaseCenter.Z - (BooleanOperationService.ThroughHoleOvershootMm / 2.0)),
            parameters.InnerDiameter / 2.0,
            parameters.Thickness + BooleanOperationService.ThroughHoleOvershootMm);

        Solid3d? flange = null;
        Solid3d? boreCutter = null;

        try
        {
            flange = Geometry3D.BuildCylinderSolid(db, outerParams);
            boreCutter = Geometry3D.BuildCylinderSolid(db, boreParams);
            BooleanOperationService.Subtract(flange, boreCutter);

            if (parameters.BoltHoleCount > 0)
            {
                double pcdRadius = parameters.BoltCircleDiameter / 2.0;
                var boltOffsets = new Point2D[parameters.BoltHoleCount];
                for (int i = 0; i < parameters.BoltHoleCount; i++)
                {
                    double angle = (2.0 * Math.PI * i) / parameters.BoltHoleCount;
                    boltOffsets[i] = new Point2D(
                        pcdRadius * Math.Cos(angle),
                        pcdRadius * Math.Sin(angle));
                }

                BooleanOperationService.SubtractThroughHoles(
                    db,
                    flange,
                    parameters.BaseCenter,
                    parameters.Thickness,
                    parameters.BoltHoleDiameter,
                    boltOffsets);
            }

            double measuredVolume = flange.MassProperties.Volume;
            double expectedVolume = GeometryVolumeCalculator.FlangeVolume(
                parameters.OuterDiameter,
                parameters.InnerDiameter,
                parameters.Thickness,
                parameters.BoltHoleCount,
                parameters.BoltHoleDiameter);
            string summary = $"Created circular flange OD={parameters.OuterDiameter} mm, ID={parameters.InnerDiameter} mm, t={parameters.Thickness} mm, bolts={parameters.BoltHoleCount}.";

            Solid3d owned = flange;
            flange = null;
            return (owned, summary, expectedVolume, measuredVolume);
        }
        finally
        {
            boreCutter?.Dispose();
            flange?.Dispose();
        }
    }
}
