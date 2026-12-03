using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using DesignSim.CadEngine.Geometry;
using DesignSim.CadEngine.Models;
using DesignSim.CadEngine.Utilities;

namespace DesignSim.CadEngine.Generators;

/// <summary>
/// Generates a native AutoCAD Solid3d cylinder with base center at parameters.BaseCenter.
/// </summary>
public sealed class CylinderGenerator
{
    public CadOperationResult Generate(Document document, CylinderParameters parameters)
    {
        GeometryValidator.ValidateCylinder(parameters);

        return TransactionHelper.ExecuteInModelSpace(document, (db, tr, modelSpace) =>
        {
            Solid3d? solid = null;
            try
            {
                solid = Geometry3D.BuildCylinderSolid(db, parameters);
                BooleanOperationService.ValidateSolidResult(solid, "Cylinder creation");

                ObjectId id = TransactionHelper.AppendToModelSpace(tr, modelSpace, solid);
                double measuredVolume = solid.MassProperties.Volume;
                double expectedVolume = GeometryVolumeCalculator.CylinderVolume(
                    parameters.Radius,
                    parameters.Height);

                solid = null;

                return new CadOperationResult(
                    id,
                    "Solid3d",
                    $"Created Solid3d cylinder R={parameters.Radius} mm (D={parameters.Radius * 2.0} mm), H={parameters.Height} mm.",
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
