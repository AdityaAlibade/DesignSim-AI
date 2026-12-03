using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using DesignSim.CadEngine.Geometry;
using DesignSim.CadEngine.Models;
using DesignSim.CadEngine.Utilities;

namespace DesignSim.CadEngine.Generators;

/// <summary>
/// Generates a solid rectangular plate (Length x Width x Thickness) as a native AutoCAD Solid3d.
/// </summary>
public sealed class RectangularPlateGenerator
{
    public CadOperationResult Generate(Document document, RectangularPlateParameters parameters)
    {
        GeometryValidator.ValidateRectangularPlate(parameters);

        return TransactionHelper.ExecuteInModelSpace(document, (db, tr, modelSpace) =>
        {
            Solid3d? solid = null;
            try
            {
                solid = Geometry3D.BuildBoxSolid(db, parameters.ToBoxParameters());
                BooleanOperationService.ValidateSolidResult(solid, "Rectangular plate creation");

                ObjectId id = TransactionHelper.AppendToModelSpace(tr, modelSpace, solid);
                double measuredVolume = solid.MassProperties.Volume;
                double expectedVolume = GeometryVolumeCalculator.RectangularPlateVolume(
                    parameters.Length,
                    parameters.Width,
                    parameters.Thickness);

                solid = null;

                return new CadOperationResult(
                    id,
                    "Solid3d",
                    $"Created rectangular plate {parameters.Length} x {parameters.Width} x {parameters.Thickness} mm.",
                    measuredVolume,
                    expectedVolume);
            }
            finally
            {
                solid?.Dispose();
            }
        });
    }
}
