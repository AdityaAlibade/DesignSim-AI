using DesignSim.Core.Features;

namespace DesignSim.CadEngine.Features;

public sealed record FeatureGraphPlan(
    bool IsValid,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> ExecutionOrder,
    IReadOnlyDictionary<string, FeatureDefinition> FeaturesById);

/// <summary>
/// Pure host-independent dependency graph validator and Kahn topological sorter.
/// Rejects cycles, unknown operations, missing targets, and reused consumed bodies.
/// </summary>
public static class FeatureDependencyResolver
{
    private static readonly HashSet<string> ProfileTypes = new(StringComparer.Ordinal)
    {
        "rectangle_profile",
        "circle_profile",
        "polygon_profile",
        "explicit_polygon_profile",
        "rounded_rectangle_profile",
        "slot_profile"
    };

    private static readonly HashSet<string> ConsumingBooleanTypes = new(StringComparer.Ordinal)
    {
        "boolean_union",
        "boolean_subtract",
        "boolean_intersect"
    };

    public static bool IsProfileType(string? operationType) =>
        !string.IsNullOrWhiteSpace(operationType) && ProfileTypes.Contains(operationType);

    public static FeatureGraphPlan Resolve(FeatureDesignSpecification? spec)
    {
        var errors = new List<string>();
        var order = new List<string>();
        var byId = new Dictionary<string, FeatureDefinition>(StringComparer.Ordinal);

        if (spec is null)
        {
            errors.Add("Feature specification is null.");
            return new FeatureGraphPlan(false, errors, order, byId);
        }

        if (!string.Equals(spec.SchemaVersion, "2.0", StringComparison.Ordinal))
        {
            errors.Add($"Expected schema_version '2.0', got '{spec.SchemaVersion}'.");
        }

        if (!string.Equals(spec.Representation, "feature_graph", StringComparison.Ordinal))
        {
            errors.Add($"Expected representation 'feature_graph', got '{spec.Representation}'.");
        }

        if (spec.Parameters.Count > FeatureResourceLimits.MaxNamedParameters)
        {
            errors.Add($"Parameter count {spec.Parameters.Count} exceeds limit {FeatureResourceLimits.MaxNamedParameters}.");
        }

        if (spec.Features.Count == 0)
        {
            errors.Add("Feature graph contains no features.");
            return new FeatureGraphPlan(false, errors, order, byId);
        }

        if (spec.Features.Count > FeatureResourceLimits.MaxFeatures)
        {
            errors.Add($"Feature count {spec.Features.Count} exceeds limit {FeatureResourceLimits.MaxFeatures}.");
            return new FeatureGraphPlan(false, errors, order, byId);
        }

        // Index and check duplicates + allowlisted operations
        foreach (FeatureDefinition feat in spec.Features)
        {
            string fid = feat.Id?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(fid))
            {
                errors.Add("Feature ID must not be empty.");
                continue;
            }
            if (!byId.TryAdd(fid, feat))
            {
                errors.Add($"Duplicate feature ID '{fid}'.");
                continue;
            }
            if (!FeatureTypeRegistry.IsAllowlisted(feat.Type))
            {
                errors.Add($"Unsupported operation type '{feat.Type}' in feature '{fid}'.");
            }
        }

        if (errors.Count > 0)
        {
            return new FeatureGraphPlan(false, errors, order, byId);
        }

        // Build adjacency list & in-degrees
        var depsById = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var dependents = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var inDegree = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (string fid in byId.Keys)
        {
            depsById[fid] = new HashSet<string>(StringComparer.Ordinal);
            dependents[fid] = new List<string>();
            inDegree[fid] = 0;
        }

        foreach (FeatureDefinition feat in spec.Features)
        {
            string fid = feat.Id.Trim();
            foreach (string rawRef in feat.GetAllReferencedFeatureIds())
            {
                string depId = rawRef.Trim();
                if (string.IsNullOrEmpty(depId)) continue;
                if (string.Equals(depId, fid, StringComparison.Ordinal))
                {
                    errors.Add($"Feature '{fid}' cannot reference itself.");
                    continue;
                }
                if (!byId.ContainsKey(depId))
                {
                    errors.Add($"Feature '{fid}' references missing feature '{depId}'.");
                    continue;
                }
                if (depsById[fid].Add(depId))
                {
                    dependents[depId].Add(fid);
                    inDegree[fid] += 1;
                }
            }
        }

        if (errors.Count > 0)
        {
            return new FeatureGraphPlan(false, errors, order, byId);
        }

        // Kahn's topological sort preserving deterministic declaration order
        var ready = new Queue<string>(
            spec.Features.Select(f => f.Id.Trim()).Where(fid => inDegree[fid] == 0));
        var depth = byId.Keys.ToDictionary(k => k, _ => 1, StringComparer.Ordinal);

        while (ready.Count > 0)
        {
            string current = ready.Dequeue();
            order.Add(current);
            foreach (string nxt in dependents[current])
            {
                depth[nxt] = Math.Max(depth[nxt], depth[current] + 1);
                inDegree[nxt] -= 1;
                if (inDegree[nxt] == 0)
                {
                    ready.Enqueue(nxt);
                }
            }
        }

        if (order.Count != byId.Count)
        {
            var cycleNodes = byId.Keys.Where(k => !order.Contains(k, StringComparer.Ordinal)).ToList();
            errors.Add($"Dependency cycle detected involving features: {string.Join(", ", cycleNodes)}.");
            return new FeatureGraphPlan(false, errors, order, byId);
        }

        int maxDepth = depth.Values.DefaultIfEmpty(0).Max();
        if (maxDepth > FeatureResourceLimits.MaxDependencyDepth)
        {
            errors.Add($"Feature dependency chain depth {maxDepth} exceeds limit {FeatureResourceLimits.MaxDependencyDepth}.");
        }

        // Consumed body check (order-independent single-owner check) and output body validation
        var solidConsumers = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var consumed = new HashSet<string>(StringComparer.Ordinal);
        int solidCount = 0;
        foreach (string fid in order)
        {
            FeatureDefinition feat = byId[fid];
            if (!IsProfileType(feat.Type))
            {
                solidCount++;
            }

            bool mutatesOrConsumesSolid = ConsumingBooleanTypes.Contains(feat.Type) || feat.Type is
                "hole" or "hole_pattern" or "rectangular_cutout" or "slot" or "chamfer" or "fillet" or
                "linear_pattern" or "rectangular_pattern" or "circular_pattern";

            if (mutatesOrConsumesSolid)
            {
                foreach (string refId in FeatureReference.ExtractFeatureIds(feat.Inputs))
                {
                    if (byId.TryGetValue(refId, out var srcFeat) && !IsProfileType(srcFeat.Type))
                    {
                        if (!solidConsumers.TryGetValue(refId, out var list))
                        {
                            list = new List<string>();
                            solidConsumers[refId] = list;
                        }
                        list.Add(fid);
                        consumed.Add(refId);
                    }
                }
            }
        }

        foreach (var kv in solidConsumers)
        {
            if (kv.Value.Count > 1)
            {
                errors.Add($"Solid body '{kv.Key}' was consumed/modified by multiple features ({string.Join(", ", kv.Value)}).");
            }
        }

        if (solidCount > FeatureResourceLimits.MaxGeneratedBodies)
        {
            errors.Add($"Solid-producing feature count {solidCount} exceeds limit {FeatureResourceLimits.MaxGeneratedBodies}.");
        }

        if (spec.OutputBodies.Count == 0)
        {
            errors.Add("Feature specification must declare at least one entry in 'output_bodies'.");
        }
        else
        {
            foreach (string outId in spec.OutputBodies)
            {
                if (!byId.TryGetValue(outId, out FeatureDefinition? outFeat))
                {
                    errors.Add($"output_bodies references unknown feature '{outId}'.");
                }
                else if (IsProfileType(outFeat.Type))
                {
                    errors.Add($"output_bodies references profile feature '{outId}' instead of a solid body.");
                }
                else if (consumed.Contains(outId))
                {
                    errors.Add($"output_bodies references consumed body '{outId}'.");
                }
            }
        }

        return new FeatureGraphPlan(errors.Count == 0, errors, order, byId);
    }
}
