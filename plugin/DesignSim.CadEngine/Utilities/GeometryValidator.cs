using DesignSim.CadEngine.Models;

namespace DesignSim.CadEngine.Utilities;

/// <summary>
/// Deterministic geometric validation rules (all dimensions in millimetres).
/// Rejects negative, zero, NaN, infinite, and degenerate geometry without substituting defaults.
/// </summary>
public static class GeometryValidator
{
    private const double Tolerance = 1e-6;

    public static void ValidateFinite(double value, string parameterName)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                value,
                $"Parameter '{parameterName}' must be a finite number.");
        }
    }

    public static void ValidatePositive(double value, string parameterName)
    {
        ValidateFinite(value, parameterName);
        if (value <= 0.0)
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                value,
                $"Parameter '{parameterName}' must be strictly positive (> 0 mm).");
        }
    }

    public static void ValidatePoint(Point3D point, string parameterName)
    {
        ValidateFinite(point.X, $"{parameterName}.X");
        ValidateFinite(point.Y, $"{parameterName}.Y");
        ValidateFinite(point.Z, $"{parameterName}.Z");
    }

    public static void ValidateLine(LineParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ValidatePoint(parameters.Start, nameof(parameters.Start));
        ValidatePoint(parameters.End, nameof(parameters.End));

        double dx = parameters.End.X - parameters.Start.X;
        double dy = parameters.End.Y - parameters.Start.Y;
        double dz = parameters.End.Z - parameters.Start.Z;
        double lengthSquared = dx * dx + dy * dy + dz * dz;

        if (lengthSquared <= Tolerance * Tolerance)
        {
            throw new ArgumentException(
                "Line start and end points must be distinct.",
                nameof(parameters));
        }
    }

    public static void ValidateRectangle(RectangleParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ValidatePoint(parameters.Origin, nameof(parameters.Origin));
        ValidatePositive(parameters.Length, nameof(parameters.Length));
        ValidatePositive(parameters.Width, nameof(parameters.Width));
    }

    public static void ValidateCircle(CircleParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ValidatePoint(parameters.Center, nameof(parameters.Center));
        ValidatePositive(parameters.Radius, nameof(parameters.Radius));
    }

    public static void ValidateBox(BoxParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ValidatePoint(parameters.Origin, nameof(parameters.Origin));
        ValidatePositive(parameters.Length, nameof(parameters.Length));
        ValidatePositive(parameters.Width, nameof(parameters.Width));
        ValidatePositive(parameters.Height, nameof(parameters.Height));
    }

    public static void ValidateCylinder(CylinderParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ValidatePoint(parameters.BaseCenter, nameof(parameters.BaseCenter));
        ValidatePositive(parameters.Radius, nameof(parameters.Radius));
        ValidatePositive(parameters.Height, nameof(parameters.Height));
    }

    public static void ValidatePlateWithHole(PlateWithHoleParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ValidatePoint(parameters.Origin, nameof(parameters.Origin));
        ValidatePositive(parameters.Length, nameof(parameters.Length));
        ValidatePositive(parameters.Width, nameof(parameters.Width));
        ValidatePositive(parameters.Thickness, nameof(parameters.Thickness));
        ValidatePositive(parameters.HoleDiameter, nameof(parameters.HoleDiameter));
        ValidateFinite(parameters.HoleCenterX, nameof(parameters.HoleCenterX));
        ValidateFinite(parameters.HoleCenterY, nameof(parameters.HoleCenterY));

        if (parameters.HoleDiameter >= parameters.Length || parameters.HoleDiameter >= parameters.Width)
        {
            throw new ArgumentException(
                $"Hole diameter ({parameters.HoleDiameter} mm) must be smaller than both plate length ({parameters.Length} mm) and width ({parameters.Width} mm).",
                nameof(parameters));
        }

        double radius = parameters.HoleDiameter / 2.0;
        if (parameters.HoleCenterX - radius <= 0.0 ||
            parameters.HoleCenterX + radius >= parameters.Length ||
            parameters.HoleCenterY - radius <= 0.0 ||
            parameters.HoleCenterY + radius >= parameters.Width)
        {
            throw new ArgumentException(
                $"Hole at ({parameters.HoleCenterX}, {parameters.HoleCenterY}) with radius {radius} mm falls outside or touches the plate boundary ({parameters.Length} x {parameters.Width} mm).",
                nameof(parameters));
        }
    }

    public static IReadOnlyList<(double X, double Y)> ResolveSymmetricCornerHoles(
        MountingPlateParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ValidatePoint(parameters.Origin, nameof(parameters.Origin));
        ValidatePositive(parameters.Length, nameof(parameters.Length));
        ValidatePositive(parameters.Width, nameof(parameters.Width));
        ValidatePositive(parameters.Thickness, nameof(parameters.Thickness));

        if (parameters.HoleCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(parameters.HoleCount), "HoleCount cannot be negative.");
        }

        if (parameters.HoleCount == 0)
        {
            return Array.Empty<(double, double)>();
        }

        if (parameters.HoleCount != 4)
        {
            throw new ArgumentException(
                $"Symmetric corner placement supports only 4 holes (got {parameters.HoleCount}).",
                nameof(parameters));
        }

        ValidatePositive(parameters.HoleDiameter, nameof(parameters.HoleDiameter));
        ValidatePositive(parameters.EdgeOffset, nameof(parameters.EdgeOffset));

        double r = parameters.HoleDiameter / 2.0;
        if (parameters.EdgeOffset - r <= 0.0 ||
            parameters.EdgeOffset * 2.0 + parameters.HoleDiameter >= parameters.Length ||
            parameters.EdgeOffset * 2.0 + parameters.HoleDiameter >= parameters.Width)
        {
            throw new ArgumentException(
                "4-corner mounting plate holes exceed boundary or overlap.",
                nameof(parameters));
        }

        double offset = parameters.EdgeOffset;
        return new (double, double)[]
        {
            (offset, offset),
            (parameters.Length - offset, offset),
            (parameters.Length - offset, parameters.Width - offset),
            (offset, parameters.Width - offset),
        };
    }
}
