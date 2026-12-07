using DesignSim.CadEngine.Models;

namespace DesignSim.CadEngine.Utilities;

/// <summary>
/// Centralized deterministic hole layout resolution, boundary containment checks,
/// overlap/ligament detection, and bolt circle coordinate generation.
/// </summary>
public static class HoleLayoutResolver
{
    private const double Tolerance = GeometryLimits.ToleranceMm;

    public static IReadOnlyList<Point2D> ResolveMountingPlateHoles(
        MountingPlateParameters parameters,
        ICollection<string>? warnings = null)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        GeometryValidator.ValidatePoint(parameters.Origin, nameof(parameters.Origin));
        GeometryValidator.ValidatePositive(parameters.Length, nameof(parameters.Length));
        GeometryValidator.ValidatePositive(parameters.Width, nameof(parameters.Width));
        GeometryValidator.ValidatePositive(parameters.Thickness, nameof(parameters.Thickness));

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

        // Explicit coordinates take precedence over symmetric corner offset.
        if (parameters.ExplicitHoles is not null)
        {
            if (parameters.ExplicitHoles.Count == 0)
            {
                if (parameters.HoleCount > 0)
                {
                    throw new ArgumentException(
                        $"HoleCount ({parameters.HoleCount}) does not match explicit hole_positions count (0).",
                        nameof(parameters));
                }

                return Array.Empty<Point2D>();
            }

            if (parameters.EdgeOffset > Tolerance && warnings is not null)
            {
                warnings.Add("Both explicit 'hole_positions' and 'edge_offset' were provided; used explicit 'hole_positions'.");
            }

            if (parameters.HoleCount > 0 && parameters.HoleCount != parameters.ExplicitHoles.Count)
            {
                throw new ArgumentException(
                    $"HoleCount ({parameters.HoleCount}) does not match explicit hole position count ({parameters.ExplicitHoles.Count}).",
                    nameof(parameters));
            }

            if (parameters.ExplicitHoles.Count > GeometryLimits.MaxHoleCount)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(parameters.ExplicitHoles),
                    parameters.ExplicitHoles.Count,
                    $"Explicit hole count ({parameters.ExplicitHoles.Count}) exceeds safe modeling limit of {GeometryLimits.MaxHoleCount}.");
            }

            ValidateHoleCollection(
                parameters.ExplicitHoles,
                parameters.Length,
                parameters.Width,
                parameters.HoleDiameter,
                warnings);

            return parameters.ExplicitHoles;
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

        GeometryValidator.ValidatePositive(parameters.HoleDiameter, nameof(parameters.HoleDiameter));
        GeometryValidator.ValidatePositive(parameters.EdgeOffset, nameof(parameters.EdgeOffset));

        if (parameters.EdgeOffset >= Math.Min(parameters.Length, parameters.Width) / 2.0)
        {
            throw new ArgumentException(
                $"EdgeOffset ({parameters.EdgeOffset} mm) must be strictly less than half of the smallest plate side ({Math.Min(parameters.Length, parameters.Width) / 2.0} mm).",
                nameof(parameters));
        }

        double offset = parameters.EdgeOffset;
        Point2D[] corners =
        {
            new Point2D(offset, offset),
            new Point2D(parameters.Length - offset, offset),
            new Point2D(parameters.Length - offset, parameters.Width - offset),
            new Point2D(offset, parameters.Width - offset),
        };

        ValidateHoleCollection(corners, parameters.Length, parameters.Width, parameters.HoleDiameter, warnings);
        return corners;
    }

    public static IReadOnlyList<Point2D> ResolveFlangeBoltCenters(FlangeParameters parameters)
    {
        GeometryValidator.ValidateFlange(parameters);
        if (parameters.BoltHoleCount <= 0)
        {
            return Array.Empty<Point2D>();
        }

        double pcdRadius = parameters.BoltCircleDiameter / 2.0;
        var centers = new Point2D[parameters.BoltHoleCount];
        for (int i = 0; i < parameters.BoltHoleCount; i++)
        {
            double angle = (2.0 * Math.PI * i) / parameters.BoltHoleCount;
            centers[i] = new Point2D(
                pcdRadius * Math.Cos(angle),
                pcdRadius * Math.Sin(angle));
        }

        return centers;
    }

    private static void ValidateHoleCollection(
        IReadOnlyList<Point2D> centers,
        double plateLength,
        double plateWidth,
        double holeDiameter,
        ICollection<string>? warnings)
    {
        GeometryValidator.ValidatePositive(holeDiameter, nameof(holeDiameter));
        double radius = holeDiameter / 2.0;
        double minEdgeClearance = double.PositiveInfinity;
        double minLigament = double.PositiveInfinity;

        for (int i = 0; i < centers.Count; i++)
        {
            Point2D h = centers[i];
            GeometryValidator.ValidatePoint2D(h, $"hole_positions[{i}]");

            double left = h.X - radius;
            double right = plateLength - (h.X + radius);
            double bottom = h.Y - radius;
            double top = plateWidth - (h.Y + radius);
            double localMin = Math.Min(Math.Min(left, right), Math.Min(bottom, top));

            if (localMin <= Tolerance)
            {
                throw new ArgumentException(
                    $"Hole at ({h.X}, {h.Y}) with radius {radius} mm falls outside or touches the plate boundary ({plateLength} x {plateWidth} mm).");
            }

            minEdgeClearance = Math.Min(minEdgeClearance, localMin);

            for (int j = i + 1; j < centers.Count; j++)
            {
                Point2D other = centers[j];
                GeometryValidator.ValidatePoint2D(other, $"hole_positions[{j}]");
                double dx = other.X - h.X;
                double dy = other.Y - h.Y;
                double distance = Math.Sqrt((dx * dx) + (dy * dy));

                if (distance <= Tolerance)
                {
                    throw new ArgumentException(
                        $"Duplicate hole position detected at ({h.X}, {h.Y}).",
                        nameof(centers));
                }

                if (distance <= holeDiameter + Tolerance)
                {
                    throw new ArgumentException(
                        $"Holes at ({h.X}, {h.Y}) and ({other.X}, {other.Y}) overlap or touch (center distance {distance:F3} mm <= diameter {holeDiameter:F3} mm).",
                        nameof(centers));
                }

                minLigament = Math.Min(minLigament, distance - holeDiameter);
            }
        }

        double remainingArea = (plateLength * plateWidth) - (centers.Count * Math.PI * radius * radius);
        if (remainingArea <= Tolerance)
        {
            throw new ArgumentException(
                "Removed hole area leaves no positive remaining solid cross-section.",
                nameof(centers));
        }

        if (warnings is not null)
        {
            if (minEdgeClearance > Tolerance && minEdgeClearance < GeometryLimits.TightClearanceWarningMm)
            {
                warnings.Add(
                    $"Small remaining edge clearance ({minEdgeClearance:F2} mm) between hole boundary and plate edge.");
            }

            if (minLigament > Tolerance && minLigament < GeometryLimits.TightClearanceWarningMm)
            {
                warnings.Add(
                    $"Small remaining ligament ({minLigament:F2} mm) between adjacent holes.");
            }
        }
    }
}
