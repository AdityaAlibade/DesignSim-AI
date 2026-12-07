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
    public const double VolumeVerificationAbsoluteToleranceMm3 = 0.01;
    public const double VolumeVerificationRelativeTolerance = 1e-5; // 0.001%
    public const double ThinWallWarningThresholdMm = 0.5;
    public const double TightClearanceWarningMm = 1.5;

    public static bool IsWithinVerificationVolumeTolerance(double measuredVolume, double expectedVolume)
    {
        if (double.IsNaN(measuredVolume) || double.IsInfinity(measuredVolume) ||
            double.IsNaN(expectedVolume) || double.IsInfinity(expectedVolume) ||
            expectedVolume <= 0.0)
        {
            return false;
        }

        double allowedDelta = Math.Max(
            VolumeVerificationAbsoluteToleranceMm3,
            Math.Abs(expectedVolume) * VolumeVerificationRelativeTolerance);
        return Math.Abs(measuredVolume - expectedVolume) <= allowedDelta;
    }
}
