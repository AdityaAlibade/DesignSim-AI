using Autodesk.AutoCAD.DatabaseServices;

namespace DesignSim.CadEngine.Utilities;

/// <summary>
/// AutoCAD curve profile validation for extrusion operations.
/// </summary>
public static class CurveProfileValidator
{
    public static void ValidateClosedPlanarCurve(Curve profile, double height)
    {
        ArgumentNullException.ThrowIfNull(profile);
        GeometryValidator.ValidatePositive(height, nameof(height));

        if (!profile.Closed)
        {
            throw new ArgumentException(
                "Extrusion profile curve must be closed.",
                nameof(profile));
        }

        if (!profile.IsPlanar)
        {
            throw new ArgumentException(
                "Extrusion profile curve must be planar.",
                nameof(profile));
        }
    }
}
