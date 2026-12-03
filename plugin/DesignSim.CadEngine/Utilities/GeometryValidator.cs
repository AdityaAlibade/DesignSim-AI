using DesignSim.CadEngine.Models;

namespace DesignSim.CadEngine.Utilities;

/// <summary>
/// Deterministic geometric validation rules (all dimensions in millimetres).
/// Rejects negative, zero, NaN, infinite, degenerate, colliding, and out-of-limits geometry without substituting defaults.
/// </summary>
public static class GeometryValidator
{
    private const double Tolerance = GeometryLimits.ToleranceMm;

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

        if (value > GeometryLimits.MaxDimensionMm)
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                value,
                $"Parameter '{parameterName}' ({value} mm) exceeds safe modeling limit of {GeometryLimits.MaxDimensionMm} mm.");
        }
    }

    public static void ValidatePoint(Point3D point, string parameterName)
    {
        ValidateFinite(point.X, $"{parameterName}.X");
        ValidateFinite(point.Y, $"{parameterName}.Y");
        ValidateFinite(point.Z, $"{parameterName}.Z");
    }

    public static void ValidatePoint2D(Point2D point, string parameterName)
    {
        ValidateFinite(point.X, $"{parameterName}.X");
        ValidateFinite(point.Y, $"{parameterName}.Y");
    }

    public static void ValidateLine(LineParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ValidatePoint(parameters.Start, nameof(parameters.Start));
        ValidatePoint(parameters.End, nameof(parameters.End));

        double dx = parameters.End.X - parameters.Start.X;
        double dy = parameters.End.Y - parameters.Start.Y;
        double dz = parameters.End.Z - parameters.Start.Z;
        double lengthSquared = (dx * dx) + (dy * dy) + (dz * dz);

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

    public static void ValidateRectangularPlate(RectangularPlateParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ValidatePoint(parameters.Origin, nameof(parameters.Origin));
        ValidatePositive(parameters.Length, nameof(parameters.Length));
        ValidatePositive(parameters.Width, nameof(parameters.Width));
        ValidatePositive(parameters.Thickness, nameof(parameters.Thickness));
    }

    public static void ValidateCylinder(CylinderParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ValidatePoint(parameters.BaseCenter, nameof(parameters.BaseCenter));
        ValidatePositive(parameters.Radius, nameof(parameters.Radius));
        ValidatePositive(parameters.Height, nameof(parameters.Height));
    }

    public static double ResolveConsistentCylinderRadius(double? radius, double? diameter)
    {
        if (!radius.HasValue && !diameter.HasValue)
        {
            throw new ArgumentException("Cylinder requires either 'radius' or 'diameter'.");
        }

        if (radius.HasValue)
        {
            ValidatePositive(radius.Value, "radius");
        }

        if (diameter.HasValue)
        {
            ValidatePositive(diameter.Value, "diameter");
        }

        if (radius.HasValue && diameter.HasValue)
        {
            double expectedDiameter = radius.Value * 2.0;
            if (Math.Abs(diameter.Value - expectedDiameter) > Tolerance)
            {
                throw new InvalidOperationException(
                    $"Conflicting cylinder dimensions: radius={radius.Value} mm (implied diameter {expectedDiameter} mm) conflicts with diameter={diameter.Value} mm.");
            }
        }

        return radius ?? (diameter!.Value / 2.0);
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

        ValidateHoleInsidePlate(
            parameters.HoleCenterX,
            parameters.HoleCenterY,
            parameters.HoleDiameter / 2.0,
            parameters.Length,
            parameters.Width);
    }

    public static IReadOnlyList<(double X, double Y)> ResolveSymmetricCornerHoles(
        MountingPlateParameters parameters)
    {
        IReadOnlyList<Point2D> resolved = ResolveMountingPlateHoles(parameters);
        var tuples = new (double X, double Y)[resolved.Count];
        for (int i = 0; i < resolved.Count; i++)
        {
            tuples[i] = (resolved[i].X, resolved[i].Y);
        }

        return tuples;
    }

    public static IReadOnlyList<Point2D> ResolveMountingPlateHoles(MountingPlateParameters parameters)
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

        if (parameters.HoleCount > GeometryLimits.MaxHoleCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(parameters.HoleCount),
                parameters.HoleCount,
                $"HoleCount ({parameters.HoleCount}) exceeds safe modeling limit of {GeometryLimits.MaxHoleCount}.");
        }

        // Explicit coordinates path
        if (parameters.ExplicitHoles is { Count: > 0 } explicitHoles)
        {
            if (parameters.HoleCount > 0 && parameters.HoleCount != explicitHoles.Count)
            {
                throw new ArgumentException(
                    $"HoleCount ({parameters.HoleCount}) does not match explicit hole position count ({explicitHoles.Count}).",
                    nameof(parameters));
            }

            if (explicitHoles.Count > GeometryLimits.MaxHoleCount)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(parameters.ExplicitHoles),
                    explicitHoles.Count,
                    $"Explicit hole count ({explicitHoles.Count}) exceeds safe modeling limit of {GeometryLimits.MaxHoleCount}.");
            }

            ValidatePositive(parameters.HoleDiameter, nameof(parameters.HoleDiameter));
            double r = parameters.HoleDiameter / 2.0;

            for (int i = 0; i < explicitHoles.Count; i++)
            {
                Point2D h = explicitHoles[i];
                ValidatePoint2D(h, $"hole_positions[{i}]");
                ValidateHoleInsidePlate(h.X, h.Y, r, parameters.Length, parameters.Width);

                for (int j = i + 1; j < explicitHoles.Count; j++)
                {
                    Point2D other = explicitHoles[j];
                    ValidatePoint2D(other, $"hole_positions[{j}]");
                    double dx = other.X - h.X;
                    double dy = other.Y - h.Y;
                    double distance = Math.Sqrt((dx * dx) + (dy * dy));

                    if (distance <= Tolerance)
                    {
                        throw new ArgumentException(
                            $"Duplicate hole position detected at ({h.X}, {h.Y}).",
                            nameof(parameters));
                    }

                    if (distance <= parameters.HoleDiameter + Tolerance)
                    {
                        throw new ArgumentException(
                            $"Holes at ({h.X}, {h.Y}) and ({other.X}, {other.Y}) overlap or touch (center distance {distance:F3} mm <= diameter {parameters.HoleDiameter:F3} mm).",
                            nameof(parameters));
                    }
                }
            }

            return explicitHoles;
        }

        if (parameters.HoleCount == 0)
        {
            return Array.Empty<Point2D>();
        }

        if (parameters.HoleCount != 4)
        {
            throw new ArgumentException(
                $"Symmetric corner placement supports 4 holes (got {parameters.HoleCount}); provide explicit hole_positions for custom hole counts.",
                nameof(parameters));
        }

        ValidatePositive(parameters.HoleDiameter, nameof(parameters.HoleDiameter));
        ValidatePositive(parameters.EdgeOffset, nameof(parameters.EdgeOffset));

        double radius = parameters.HoleDiameter / 2.0;
        if (parameters.EdgeOffset >= Math.Min(parameters.Length, parameters.Width) / 2.0)
        {
            throw new ArgumentException(
                $"EdgeOffset ({parameters.EdgeOffset} mm) must be strictly less than half of the smallest plate side ({Math.Min(parameters.Length, parameters.Width) / 2.0} mm).",
                nameof(parameters));
        }

        if (parameters.EdgeOffset - radius <= Tolerance ||
            (parameters.EdgeOffset * 2.0) + parameters.HoleDiameter >= parameters.Length - Tolerance ||
            (parameters.EdgeOffset * 2.0) + parameters.HoleDiameter >= parameters.Width - Tolerance)
        {
            throw new ArgumentException(
                "4-corner mounting plate holes exceed plate boundaries or overlap each other.",
                nameof(parameters));
        }

        double offset = parameters.EdgeOffset;
        return new[]
        {
            new Point2D(offset, offset),
            new Point2D(parameters.Length - offset, offset),
            new Point2D(parameters.Length - offset, parameters.Width - offset),
            new Point2D(offset, parameters.Width - offset),
        };
    }

    public static void ValidateLBracket(LBracketParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ValidatePoint(parameters.Origin, nameof(parameters.Origin));
        ValidatePositive(parameters.Length, nameof(parameters.Length));
        ValidatePositive(parameters.Width, nameof(parameters.Width));
        ValidatePositive(parameters.Height, nameof(parameters.Height));
        ValidatePositive(parameters.Thickness, nameof(parameters.Thickness));

        if (parameters.Thickness >= parameters.Length - Tolerance)
        {
            throw new ArgumentException(
                $"L-bracket thickness ({parameters.Thickness} mm) must be strictly smaller than length ({parameters.Length} mm).",
                nameof(parameters));
        }

        if (parameters.Thickness >= parameters.Height - Tolerance)
        {
            throw new ArgumentException(
                $"L-bracket thickness ({parameters.Thickness} mm) must be strictly smaller than height ({parameters.Height} mm).",
                nameof(parameters));
        }
    }

    public static void ValidateFlange(FlangeParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ValidatePoint(parameters.BaseCenter, nameof(parameters.BaseCenter));
        ValidatePositive(parameters.OuterDiameter, nameof(parameters.OuterDiameter));
        ValidatePositive(parameters.InnerDiameter, nameof(parameters.InnerDiameter));
        ValidatePositive(parameters.Thickness, nameof(parameters.Thickness));

        if (parameters.InnerDiameter >= parameters.OuterDiameter - Tolerance)
        {
            throw new ArgumentException(
                $"Flange inner diameter ({parameters.InnerDiameter} mm) must be strictly smaller than outer diameter ({parameters.OuterDiameter} mm).",
                nameof(parameters));
        }

        if (parameters.BoltHoleCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(parameters.BoltHoleCount), "BoltHoleCount cannot be negative.");
        }

        if (parameters.BoltHoleCount > GeometryLimits.MaxHoleCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(parameters.BoltHoleCount),
                parameters.BoltHoleCount,
                $"BoltHoleCount ({parameters.BoltHoleCount}) exceeds safe modeling limit of {GeometryLimits.MaxHoleCount}.");
        }

        if (parameters.BoltHoleCount > 0)
        {
            ValidatePositive(parameters.BoltHoleDiameter, nameof(parameters.BoltHoleDiameter));
            ValidatePositive(parameters.BoltCircleDiameter, nameof(parameters.BoltCircleDiameter));

            if (parameters.BoltCircleDiameter - parameters.BoltHoleDiameter <= parameters.InnerDiameter + Tolerance)
            {
                throw new ArgumentException(
                    "Bolt circle diameter is too small: bolt holes intersect or breach the inner bore.",
                    nameof(parameters));
            }

            if (parameters.BoltCircleDiameter + parameters.BoltHoleDiameter >= parameters.OuterDiameter - Tolerance)
            {
                throw new ArgumentException(
                    "Bolt circle diameter is too large: bolt holes breach the outer flange rim.",
                    nameof(parameters));
            }

            if (parameters.BoltHoleCount > 1)
            {
                double chordDistance = parameters.BoltCircleDiameter * Math.Sin(Math.PI / parameters.BoltHoleCount);
                if (chordDistance <= parameters.BoltHoleDiameter + Tolerance)
                {
                    throw new ArgumentException(
                        $"Adjacent bolt holes overlap on bolt circle (spacing {chordDistance:F3} mm <= bolt diameter {parameters.BoltHoleDiameter:F3} mm).",
                        nameof(parameters));
                }
            }
        }
    }

    private static void ValidateHoleInsidePlate(
        double centerX,
        double centerY,
        double holeRadius,
        double plateLength,
        double plateWidth)
    {
        if (centerX - holeRadius <= Tolerance ||
            centerX + holeRadius >= plateLength - Tolerance ||
            centerY - holeRadius <= Tolerance ||
            centerY + holeRadius >= plateWidth - Tolerance)
        {
            throw new ArgumentException(
                $"Hole at ({centerX}, {centerY}) with radius {holeRadius} mm falls outside or touches the plate boundary ({plateLength} x {plateWidth} mm).");
        }
    }
}
