using DesignSim.CadEngine.Models;

namespace DesignSim.CadEngine.Utilities;

/// <summary>
/// Pure C# validator for AutoCAD drawing INSUNITS against DesignSim's canonical millimetre contract.
/// Never silently alters a drawing's INSUNITS or applies duplicate unit conversion.
/// </summary>
public static class DrawingUnitValidator
{
    public static GeometryValidationResult ValidateUnitName(
        string? unitName,
        bool allowUnitless = true)
    {
        if (string.IsNullOrWhiteSpace(unitName))
        {
            return ValidateUnitless(allowUnitless);
        }

        string normalized = unitName.Trim();
        if (string.Equals(normalized, "mm", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(normalized, "millimeters", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(normalized, "millimetres", StringComparison.OrdinalIgnoreCase))
        {
            return GeometryValidationResult.Ok();
        }

        if (string.Equals(normalized, "unitless", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(normalized, "undefined", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(normalized, "none", StringComparison.OrdinalIgnoreCase))
        {
            return ValidateUnitless(allowUnitless);
        }

        return GeometryValidationResult.Fail(
            CadErrorCodes.UnsupportedUnit,
            $"Active drawing INSUNITS is '{normalized}', whereas DesignSim CAD geometry operates in Millimeters. " +
            "Open a metric Millimeters drawing (INSUNITS=4 / acadiso.dwt); DesignSim will not silently alter drawing units or scale geometry twice.");
    }

    private static GeometryValidationResult ValidateUnitless(bool allowUnitless) =>
        allowUnitless
            ? GeometryValidationResult.Ok(new[]
            {
                "Active drawing INSUNITS is Unitless (Undefined); geometry generated using 1 drawing unit = 1 mm without modifying drawing units."
            })
            : GeometryValidationResult.Fail(
                CadErrorCodes.UnsupportedUnit,
                "Active drawing INSUNITS is Unitless (Undefined); switch to a metric Millimeters drawing (acadiso.dwt) before generating CAD.");
}
