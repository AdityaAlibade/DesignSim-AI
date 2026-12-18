namespace DesignSim.CadEngine.Features;

/// <summary>
/// Deterministic resource caps guarding AutoCAD against runaway feature graphs.
/// Synchronized with Python feature validation bounds.
/// </summary>
public static class FeatureResourceLimits
{
    public const int MaxFeatures = 100;
    public const int MaxPolygonVertices = 128;
    public const int MaxGearProfileVertices = 4096;
    public const int MaxGearTeeth = 120;
    public const int MaxThreadTurns = 60;
    public const int MaxPatternInstances = 100;
    public const int MaxAssemblyComponents = 16;
    public const int MaxGeneratedBodies = 32;
    public const int MaxDependencyDepth = 50;
    public const int MaxNamedParameters = 100;
    public const double MinDimensionMm = 0.0;
    public const double MaxDimensionMm = 100_000.0;
    public const double GeometryToleranceMm = 1e-6;
}
