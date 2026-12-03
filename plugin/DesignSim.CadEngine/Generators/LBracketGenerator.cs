using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using DesignSim.CadEngine.Geometry;
using DesignSim.CadEngine.Models;
using DesignSim.CadEngine.Utilities;

namespace DesignSim.CadEngine.Generators;

/// <summary>
/// Generates a connected 90-degree L-bracket Solid3d using Boolean union of a horizontal
/// base leg (Length x Width x Thickness) and vertical upright leg (Thickness x Width x Height).
/// </summary>
public sealed class LBracketGenerator
{
    public CadOperationResult Generate(Document document, LBracketParameters parameters)
    {
        GeometryValidator.ValidateLBracket(parameters);

        return TransactionHelper.ExecuteInModelSpace(document, (db, tr, modelSpace) =>
        {
            var horizontalLegParams = new BoxParameters(
                parameters.Origin,
                parameters.Length,
                parameters.Width,
                parameters.Thickness);

            var verticalLegParams = new BoxParameters(
                parameters.Origin,
                parameters.Thickness,
                parameters.Width,
                parameters.Height);

            Solid3d? bracket = null;
            Solid3d? verticalLeg = null;

            try
            {
                bracket = Geometry3D.BuildBoxSolid(db, horizontalLegParams);
                verticalLeg = Geometry3D.BuildBoxSolid(db, verticalLegParams);

                BooleanOperationService.Union(bracket, verticalLeg);

                ObjectId id = TransactionHelper.AppendToModelSpace(tr, modelSpace, bracket);
                double measuredVolume = bracket.MassProperties.Volume;
                double expectedVolume = GeometryVolumeCalculator.LBracketVolume(
                    parameters.Length,
                    parameters.Width,
                    parameters.Height,
                    parameters.Thickness);

                bracket = null;

                return new CadOperationResult(
                    id,
                    "Solid3d",
                    $"Created L-bracket {parameters.Length} x {parameters.Width} x {parameters.Height} mm (t={parameters.Thickness} mm).",
                    measuredVolume,
                    expectedVolume);
            }
            finally
            {
                verticalLeg?.Dispose();
                bracket?.Dispose();
            }
        });
    }
}
