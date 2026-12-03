namespace DesignSim.CadEngine.Models;

/// <summary>
/// Immutable 3D coordinate in millimetres (DesignSim CAD convention).
/// </summary>
public readonly record struct Point3D(double X, double Y, double Z = 0.0);

/// <summary>
/// Immutable 2D hole coordinate in millimetres relative to plate Origin (X, Y).
/// </summary>
public readonly record struct Point2D(double X, double Y);

public sealed record LineParameters(Point3D Start, Point3D End);

public sealed record RectangleParameters(Point3D Origin, double Length, double Width);

public sealed record CircleParameters(Point3D Center, double Radius);

public sealed record BoxParameters(Point3D Origin, double Length, double Width, double Height);

public sealed record RectangularPlateParameters(Point3D Origin, double Length, double Width, double Thickness)
{
    public BoxParameters ToBoxParameters() => new(Origin, Length, Width, Thickness);
}

public sealed record CylinderParameters(Point3D BaseCenter, double Radius, double Height)
{
    public static CylinderParameters FromDiameter(Point3D baseCenter, double diameter, double height) =>
        new(baseCenter, diameter / 2.0, height);
}

public sealed record PlateWithHoleParameters(
    Point3D Origin,
    double Length,
    double Width,
    double Thickness,
    double HoleDiameter,
    double HoleCenterX,
    double HoleCenterY);

public sealed record MountingPlateParameters(
    Point3D Origin,
    double Length,
    double Width,
    double Thickness,
    int HoleCount,
    double HoleDiameter,
    double EdgeOffset)
{
    /// <summary>
    /// Optional explicit hole center coordinates relative to Origin.
    /// When provided and non-empty, explicit hole positions take precedence over 4-corner edge offset layout.
    /// </summary>
    public IReadOnlyList<Point2D>? ExplicitHoles { get; init; }

    public static MountingPlateParameters WithExplicitHoles(
        Point3D origin,
        double length,
        double width,
        double thickness,
        double holeDiameter,
        IReadOnlyList<Point2D> holePositions) =>
        new(origin, length, width, thickness, holePositions.Count, holeDiameter, 0.0)
        {
            ExplicitHoles = holePositions
        };
}

public sealed record LBracketParameters(
    Point3D Origin,
    double Length,
    double Width,
    double Height,
    double Thickness);

public sealed record FlangeParameters(
    Point3D BaseCenter,
    double OuterDiameter,
    double InnerDiameter,
    double Thickness,
    int BoltHoleCount = 0,
    double BoltHoleDiameter = 0.0,
    double BoltCircleDiameter = 0.0);

/// <summary>
/// Deterministic analytical volume formulas (in cubic millimetres).
/// </summary>
public static class GeometryVolumeCalculator
{
    public static double BoxVolume(double length, double width, double height) =>
        length * width * height;

    public static double RectangularPlateVolume(double length, double width, double thickness) =>
        BoxVolume(length, width, thickness);

    public static double CylinderVolume(double radius, double height) =>
        Math.PI * radius * radius * height;

    public static double CylinderVolumeFromDiameter(double diameter, double height) =>
        CylinderVolume(diameter / 2.0, height);

    public static double PlateWithThroughHoleVolume(
        double length,
        double width,
        double thickness,
        double holeDiameter)
    {
        double radius = holeDiameter / 2.0;
        return BoxVolume(length, width, thickness) - CylinderVolume(radius, thickness);
    }

    public static double MountingPlateVolume(
        double length,
        double width,
        double thickness,
        int holeCount,
        double holeDiameter)
    {
        double radius = holeDiameter / 2.0;
        return BoxVolume(length, width, thickness) - (holeCount * CylinderVolume(radius, thickness));
    }

    public static double LBracketVolume(
        double length,
        double width,
        double height,
        double thickness) =>
        width * thickness * (length + height - thickness);

    public static double FlangeVolume(
        double outerDiameter,
        double innerDiameter,
        double thickness,
        int boltHoleCount = 0,
        double boltHoleDiameter = 0.0)
    {
        double outerRadius = outerDiameter / 2.0;
        double innerRadius = innerDiameter / 2.0;
        double discVolume = Math.PI * ((outerRadius * outerRadius) - (innerRadius * innerRadius)) * thickness;

        if (boltHoleCount <= 0 || boltHoleDiameter <= 0.0)
        {
            return discVolume;
        }

        double boltRadius = boltHoleDiameter / 2.0;
        return discVolume - (boltHoleCount * Math.PI * boltRadius * boltRadius * thickness);
    }
}
