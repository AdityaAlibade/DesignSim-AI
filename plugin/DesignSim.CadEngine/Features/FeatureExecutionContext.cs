using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using DesignSim.Core.Features;

namespace DesignSim.CadEngine.Features;

/// <summary>
/// Holds scoped transaction resources, resolved parameter table, active curves,
/// active Solid3d bodies, consumed-body tracking, and per-step diagnostics.
/// Disposes any un-appended native CAD objects deterministically on error or completion.
/// </summary>
public sealed class FeatureExecutionContext : IDisposable
{
    public Document Document { get; }
    public Database Database { get; }
    public Transaction Transaction { get; }
    public BlockTableRecord ModelSpace { get; }
    public FeatureDesignSpecification Specification { get; }
    public double UnitScaleToMm { get; }
    public IReadOnlyDictionary<string, double> NamedParameters { get; }

    public Dictionary<string, Curve> Profiles { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, Solid3d> Bodies { get; } = new(StringComparer.Ordinal);
    public HashSet<string> ConsumedBodies { get; } = new(StringComparer.Ordinal);
    public HashSet<string> AppendedBodyIds { get; } = new(StringComparer.Ordinal);
    public List<FeatureStepDiagnostic> StepDiagnostics { get; } = new();

    private bool _disposed;

    public FeatureExecutionContext(
        Document document,
        Database database,
        Transaction transaction,
        BlockTableRecord modelSpace,
        FeatureDesignSpecification specification,
        double unitScaleToMm,
        IReadOnlyDictionary<string, double> namedParameters)
    {
        Document = document;
        Database = database;
        Transaction = transaction;
        ModelSpace = modelSpace;
        Specification = specification;
        UnitScaleToMm = unitScaleToMm;
        NamedParameters = namedParameters;
    }

    public void RegisterProfile(string featureId, Curve profile)
    {
        if (Profiles.TryGetValue(featureId, out Curve? existing) && !ReferenceEquals(existing, profile))
        {
            existing.Dispose();
        }
        Profiles[featureId] = profile;
    }

    public Curve GetRequiredProfile(string featureId, string consumerId)
    {
        if (!Profiles.TryGetValue(featureId, out Curve? curve) || curve.IsDisposed)
        {
            throw new InvalidOperationException($"Feature '{consumerId}' references missing or disposed profile '{featureId}'.");
        }
        return curve;
    }

    public void RegisterBody(string featureId, Solid3d solid)
    {
        if (Bodies.TryGetValue(featureId, out Solid3d? existing) && !ReferenceEquals(existing, solid))
        {
            existing.Dispose();
        }
        Bodies[featureId] = solid;
    }

    public Solid3d GetRequiredBody(string featureId, string consumerId)
    {
        if (ConsumedBodies.Contains(featureId))
        {
            throw new InvalidOperationException($"Feature '{consumerId}' attempted to reuse already-consumed body '{featureId}'.");
        }
        if (!Bodies.TryGetValue(featureId, out Solid3d? solid) || solid.IsDisposed)
        {
            throw new InvalidOperationException($"Feature '{consumerId}' references missing or invalid solid body '{featureId}'.");
        }
        return solid;
    }

    /// <summary>
    /// Detaches an input solid from active registry after it has been mutated or consumed by a Boolean operation.
    /// </summary>
    public Solid3d TakeBodyForConsumption(string featureId, string consumerId, bool disposeAfterTransfer = false)
    {
        Solid3d solid = GetRequiredBody(featureId, consumerId);
        Bodies.Remove(featureId);
        ConsumedBodies.Add(featureId);
        if (disposeAfterTransfer)
        {
            solid.Dispose();
        }
        return solid;
    }

    public void DisposeConsumedBody(string featureId)
    {
        ConsumedBodies.Add(featureId);
        if (Bodies.Remove(featureId, out Solid3d? solid) && !AppendedBodyIds.Contains(featureId) && !solid.IsDisposed)
        {
            solid.Dispose();
        }
    }

    public void MarkBodyAppended(string featureId) => AppendedBodyIds.Add(featureId);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        foreach (Curve c in Profiles.Values)
        {
            if (!c.IsDisposed)
            {
                try { c.Dispose(); } catch { /* ignore cleanup error */ }
            }
        }
        Profiles.Clear();

        foreach (var kv in Bodies)
        {
            if (!AppendedBodyIds.Contains(kv.Key) && !kv.Value.IsDisposed)
            {
                try { kv.Value.Dispose(); } catch { /* ignore cleanup error */ }
            }
        }
        Bodies.Clear();
    }
}
