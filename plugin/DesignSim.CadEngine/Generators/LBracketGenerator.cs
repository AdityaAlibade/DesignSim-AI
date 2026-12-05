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
            Solid3d? bracket = null;
            try
            {
                (bracket, string summary, double expectedVolume, double measuredVolume) = BuildSolid(db, parameters);
                ObjectId id = TransactionHelper.AppendToModelSpace(tr, modelSpace, bracket);
                bracket = null;

                return new CadOperationResult(id, "Solid3d", summary, measuredVolume, expectedVolume);
            }
            finally
            {
                bracket?.Dispose();
            }
        });
    }

    internal (Solid3d Solid, string Summary, double ExpectedVolume, double MeasuredVolume) BuildSolid(
        Database db,
        LBracketParameters parameters)
    {
        GeometryValidator.ValidateLBracket(parameters);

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

            double measuredVolume = bracket.MassProperties.Volume;
            double expectedVolume = GeometryVolumeCalculator.LBracketVolume(
                parameters.Length,
                parameters.Width,
                parameters.Height,
                parameters.Thickness);
            string summary = $"Created L-bracket {parameters.Length} x {parameters.Width} x {parameters.Height} mm (t={parameters.Thickness} mm).";

            Solid3d owned = bracket;
            bracket = null;
            return (owned, summary, expectedVolume, measuredVolume);
        }
        finally
        {
            verticalLeg?.Dispose();
            bracket?.Dispose();
        }
    }
}
