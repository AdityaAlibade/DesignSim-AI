namespace DesignSim.CadEngine.Models;

/// <summary>
/// Immutable 3D coordinate in millimetres (DesignSim CAD convention).
/// </summary>
public readonly record struct Point3D(double X, double Y, double Z = 0.0);

public sealed record LineParameters(Point3D Start, Point3D End);

public sealed record RectangleParameters(Point3D Origin, double Length, double Width);

public sealed record CircleParameters(Point3D Center, double Radius);

public sealed record BoxParameters(Point3D Origin, double Length, double Width, double Height);

public sealed record CylinderParameters(Point3D BaseCenter, double Radius, double Height);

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
    double EdgeOffset);

/// <summary>
/// Deterministic analytical volume formulas (in cubic millimetres) for Day 1 fixtures.
/// </summary>
public static class GeometryVolumeCalculator
{
    public static double BoxVolume(double length, double width, double height) =>
        length * width * height;

    public static double CylinderVolume(double radius, double height) =>
        Math.PI * radius * radius * height;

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
}
