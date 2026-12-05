using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using DesignSim.CadEngine.Geometry;
using DesignSim.CadEngine.Models;
using DesignSim.CadEngine.Utilities;

namespace DesignSim.CadEngine.Generators;

/// <summary>
/// Generates a rectangular mounting plate Solid3d and subtracts symmetric 4-corner
/// or explicit arbitrary through-holes via Boolean subtraction.
/// </summary>
public sealed class MountingPlateGenerator
{
    public CadOperationResult Generate(Document document, MountingPlateParameters parameters)
    {
        GeometryValidator.ResolveMountingPlateHoles(parameters);

        return TransactionHelper.ExecuteInModelSpace(document, (db, tr, modelSpace) =>
        {
            Solid3d? plate = null;
            try
            {
                (plate, string summary, double expectedVolume, double measuredVolume) = BuildSolid(db, parameters);
                ObjectId id = TransactionHelper.AppendToModelSpace(tr, modelSpace, plate);
                plate = null;

                return new CadOperationResult(id, "Solid3d", summary, measuredVolume, expectedVolume);
            }
            finally
            {
                plate?.Dispose();
            }
        });
    }

    internal (Solid3d Solid, string Summary, double ExpectedVolume, double MeasuredVolume) BuildSolid(
        Database db,
        MountingPlateParameters parameters)
    {
        IReadOnlyList<Point2D> holes = GeometryValidator.ResolveMountingPlateHoles(parameters);

        var boxParams = new BoxParameters(
            parameters.Origin,
            parameters.Length,
            parameters.Width,
            parameters.Thickness);

        Solid3d? plate = null;
        try
        {
            plate = Geometry3D.BuildBoxSolid(db, boxParams);

            if (holes.Count > 0)
            {
                BooleanOperationService.SubtractThroughHoles(
                    db,
                    plate,
                    parameters.Origin,
                    parameters.Thickness,
                    parameters.HoleDiameter,
                    holes);
            }
            else
            {
                BooleanOperationService.ValidateSolidResult(plate, "Mounting plate creation");
            }

            double measuredVolume = plate.MassProperties.Volume;
            double expectedVolume = holes.Count > 0
                ? GeometryVolumeCalculator.MountingPlateVolume(
                    parameters.Length,
                    parameters.Width,
                    parameters.Thickness,
                    holes.Count,
                    parameters.HoleDiameter)
                : GeometryVolumeCalculator.BoxVolume(
                    parameters.Length,
                    parameters.Width,
                    parameters.Thickness);
            string summary = $"Created {parameters.Length} x {parameters.Width} x {parameters.Thickness} mm mounting plate with {holes.Count} through-hole(s) (D={parameters.HoleDiameter} mm).";

            Solid3d owned = plate;
            plate = null;
            return (owned, summary, expectedVolume, measuredVolume);
        }
        finally
        {
            plate?.Dispose();
        }
    }
}
