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
        IReadOnlyList<Point2D> holes = GeometryValidator.ResolveMountingPlateHoles(parameters);

        return TransactionHelper.ExecuteInModelSpace(document, (db, tr, modelSpace) =>
        {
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

                ObjectId id = TransactionHelper.AppendToModelSpace(tr, modelSpace, plate);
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

                plate = null;

                return new CadOperationResult(
                    id,
                    "Solid3d",
                    $"Created {parameters.Length} x {parameters.Width} x {parameters.Thickness} mm mounting plate with {holes.Count} through-hole(s) (D={parameters.HoleDiameter} mm).",
                    measuredVolume,
                    expectedVolume);
            }
            finally
            {
                plate?.Dispose();
            }
        });
    }
}
