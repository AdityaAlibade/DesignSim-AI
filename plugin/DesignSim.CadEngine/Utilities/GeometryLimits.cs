namespace DesignSim.CadEngine.Utilities;

/// <summary>
/// Centralized numeric tolerances and safety limits for DesignSim CAD generation.
/// Prevents invalid tolerances, runaway coordinate values, and excessive Boolean operations.
/// </summary>
public static class GeometryLimits
{
    public const double ToleranceMm = 1e-6;
    public const double MinDimensionMm = 1e-4;
    public const double MaxDimensionMm = 100_000.0;
    public const int MaxHoleCount = 64;
    public const double VolumeRelativeTolerance = 0.01;
    public const double ThinWallWarningThresholdMm = 0.5;
}
