using DesignSim.Core.Features;

namespace DesignSim.CadEngine.Features;

public sealed record FeatureGraphPlan(
    bool IsValid,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> ExecutionOrder,
    IReadOnlyDictionary<string, FeatureDefinition> FeaturesById,
    string? FailedFeatureId = null,
    string? FailedFeatureType = null,
    string? FailureStage = null);

/// <summary>
/// Pure host-independent dependency graph validator and Kahn topological sorter.
/// Separates read-only definition references (profiles, pattern seed_feature) from
/// destructive/mutating solid body ownership and tracks distinct consuming feature IDs.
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
        "slot_profile",
        "involute_gear_profile",
        "helix_path"
    };

    private static readonly HashSet<string> ConsumingBooleanTypes = new(StringComparer.Ordinal)
    {
        "boolean_union",
        "boolean_subtract",
        "boolean_intersect"
    };

    private static readonly HashSet<string> PatternTypes = new(StringComparer.Ordinal)
    {
        "linear_pattern",
        "rectangular_pattern",
        "circular_pattern"
    };

    private static readonly HashSet<string> DestructiveModifierTypes = new(StringComparer.Ordinal)
    {
        "hole",
        "hole_pattern",
        "rectangular_cutout",
        "slot",
        "chamfer",
        "fillet",
        "external_thread",
        "internal_thread",
        "transform"
    };

    public static bool IsProfileType(string? operationType) =>
        !string.IsNullOrWhiteSpace(operationType) && ProfileTypes.Contains(operationType);

    private static string? TryGetSingleInputId(IReadOnlyDictionary<string, System.Text.Json.JsonElement> inputs, string key)
    {
        if (inputs.TryGetValue(key, out var el) && el.ValueKind == System.Text.Json.JsonValueKind.String)
        {
            string? val = el.GetString();
            return string.IsNullOrWhiteSpace(val) ? null : val.Trim();
        }
        return null;
    }

    private static List<string> GetInputIdList(IReadOnlyDictionary<string, System.Text.Json.JsonElement> inputs, params string[] keys)
    {
        var result = new List<string>();
        foreach (string key in keys)
        {
            if (!inputs.TryGetValue(key, out var el)) continue;
            if (el.ValueKind == System.Text.Json.JsonValueKind.String)
            {
                string? s = el.GetString();
                if (!string.IsNullOrWhiteSpace(s)) result.Add(s.Trim());
            }
            else if (el.ValueKind == System.Text.Json.JsonValueKind.Array)
            {
                foreach (var item in el.EnumerateArray())
                {
                    if (item.ValueKind == System.Text.Json.JsonValueKind.String)
                    {
                        string? s = item.GetString();
                        if (!string.IsNullOrWhiteSpace(s)) result.Add(s.Trim());
                    }
                }
            }
        }
        return result;
    }

    private static string? ResolvePatternTargetBodyId(FeatureDefinition feat)
    {
        return TryGetSingleInputId(feat.Inputs, "target_body")
            ?? TryGetSingleInputId(feat.Inputs, "body")
            ?? TryGetSingleInputId(feat.Inputs, "target")
            ?? TryGetSingleInputId(feat.Inputs, "source");
    }

    private static string? ResolvePatternSeedFeatureId(FeatureDefinition feat)
    {
        string? raw = TryGetSingleInputId(feat.Inputs, "seed_feature");
        if (!string.IsNullOrWhiteSpace(raw)) return raw;
        if (feat.Parameters.TryGetValue("seed_feature", out var pel) && pel.ValueKind == System.Text.Json.JsonValueKind.String)
        {
            string? s = pel.GetString();
            return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        }
        return null;
    }

    public static FeatureGraphPlan Resolve(FeatureDesignSpecification? spec)
    {
        var errors = new List<string>();
        var order = new List<string>();
        var byId = new Dictionary<string, FeatureDefinition>(StringComparer.Ordinal);
        string? failedId = null;
        string? failedType = null;
        string? failureStage = null;

        void RecordError(string message, FeatureDefinition? f = null, string stage = "Dependency validation")
        {
            errors.Add(message);
            if (failedId is null && f is not null)
            {
                failedId = f.Id;
                failedType = f.Type;
                failureStage = stage;
            }
        }

        if (spec is null)
        {
            errors.Add("Feature specification is null.");
            return new FeatureGraphPlan(false, errors, order, byId, null, null, "Specification check");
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
            return new FeatureGraphPlan(false, errors, order, byId, null, null, "Specification check");
        }

        if (spec.Features.Count > FeatureResourceLimits.MaxFeatures)
        {
            errors.Add($"Feature count {spec.Features.Count} exceeds limit {FeatureResourceLimits.MaxFeatures}.");
            return new FeatureGraphPlan(false, errors, order, byId, null, null, "Resource limit check");
        }

        // Index and check duplicates + allowlisted operations
        foreach (FeatureDefinition feat in spec.Features)
        {
            string fid = feat.Id?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(fid))
            {
                RecordError("Feature ID must not be empty.", feat);
                continue;
            }
            if (!byId.TryAdd(fid, feat))
            {
                RecordError($"Duplicate feature ID '{fid}'.", feat);
                continue;
            }
            if (!FeatureTypeRegistry.IsAllowlisted(feat.Type))
            {
                RecordError($"Unsupported operation type '{feat.Type}' in feature '{fid}'.", feat);
            }
        }

        if (errors.Count > 0)
        {
            return new FeatureGraphPlan(false, errors, order, byId, failedId, failedType, failureStage);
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
                    RecordError($"Feature '{fid}' cannot reference itself.", feat);
                    continue;
                }
                if (!byId.ContainsKey(depId))
                {
                    RecordError($"Feature '{fid}' references missing feature '{depId}'.", feat);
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
            return new FeatureGraphPlan(false, errors, order, byId, failedId, failedType, failureStage);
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
            FeatureDefinition? firstCycleFeat = cycleNodes.Count > 0 && byId.TryGetValue(cycleNodes[0], out var cf) ? cf : null;
            RecordError($"Dependency cycle detected involving features: {string.Join(", ", cycleNodes)}.", firstCycleFeat);
            return new FeatureGraphPlan(false, errors, order, byId, failedId, failedType, failureStage);
        }

        int maxDepth = depth.Values.DefaultIfEmpty(0).Max();
        if (maxDepth > FeatureResourceLimits.MaxDependencyDepth)
        {
            RecordError($"Feature dependency chain depth {maxDepth} exceeds limit {FeatureResourceLimits.MaxDependencyDepth}.");
        }

        // Consumed body check (order-independent single-owner check separating destructive vs read-only roles)
        var solidConsumers = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var consumed = new HashSet<string>(StringComparer.Ordinal);
        int solidCount = 0;

        void RegisterDestructiveConsumer(string bodyRef, FeatureDefinition consumer)
        {
            if (byId.TryGetValue(bodyRef, out var srcFeat) && !IsProfileType(srcFeat.Type))
            {
                if (!solidConsumers.TryGetValue(bodyRef, out var consumers))
                {
                    consumers = new HashSet<string>(StringComparer.Ordinal);
                    solidConsumers[bodyRef] = consumers;
                }
                consumers.Add(consumer.Id);
                consumed.Add(bodyRef);
            }
        }

        foreach (string fid in order)
        {
            FeatureDefinition feat = byId[fid];
            if (!IsProfileType(feat.Type))
            {
                solidCount++;
            }

            if (feat.Type == "sweep")
            {
                string? profRef = TryGetSingleInputId(feat.Inputs, "profile") ?? TryGetSingleInputId(feat.Inputs, "section");
                string? pathRef = TryGetSingleInputId(feat.Inputs, "path");
                if (string.IsNullOrWhiteSpace(profRef) || !byId.ContainsKey(profRef) || !IsProfileType(byId[profRef].Type))
                {
                    RecordError($"Feature '{fid}' (sweep) requires a valid 'profile' curve reference.", feat);
                }
                if (string.IsNullOrWhiteSpace(pathRef) || !byId.ContainsKey(pathRef) || !IsProfileType(byId[pathRef].Type))
                {
                    RecordError($"Feature '{fid}' (sweep) requires a valid 'path' curve reference.", feat);
                }
            }
            else if (ConsumingBooleanTypes.Contains(feat.Type))
            {
                var (targetRef, cutterRefs) = FeatureParameterResolver.ResolveBooleanInputs(feat);
                if (string.IsNullOrWhiteSpace(targetRef) || !byId.ContainsKey(targetRef))
                {
                    RecordError($"Feature '{fid}' ({feat.Type}) requires a valid 'target' solid reference.", feat);
                }
                else if (IsProfileType(byId[targetRef].Type))
                {
                    RecordError($"Feature '{fid}' ({feat.Type}) target '{targetRef}' is a profile, not a solid body.", feat);
                }
                else
                {
                    RegisterDestructiveConsumer(targetRef, feat);
                }

                if (cutterRefs.Count == 0)
                {
                    RecordError($"Feature '{fid}' ({feat.Type}) requires at least one tool/cutter body reference.", feat);
                }
                var seenCutters = new HashSet<string>(StringComparer.Ordinal);
                foreach (string cRef in cutterRefs)
                {
                    if (!byId.ContainsKey(cRef))
                    {
                        RecordError($"Feature '{fid}' ({feat.Type}) references missing tool/cutter '{cRef}'.", feat);
                        continue;
                    }
                    if (IsProfileType(byId[cRef].Type))
                    {
                        RecordError($"Feature '{fid}' ({feat.Type}) tool '{cRef}' is a profile, not a solid body.", feat);
                        continue;
                    }
                    if (string.Equals(cRef, targetRef, StringComparison.Ordinal))
                    {
                        RecordError($"Feature '{fid}' ({feat.Type}) cannot consume '{cRef}' as both target and tool/cutter.", feat);
                        continue;
                    }
                    if (!seenCutters.Add(cRef))
                    {
                        RecordError($"Feature '{fid}' ({feat.Type}) references duplicate tool/cutter '{cRef}'.", feat);
                        continue;
                    }
                    RegisterDestructiveConsumer(cRef, feat);
                }
            }
            else if (DestructiveModifierTypes.Contains(feat.Type))
            {
                string? bodyRef = TryGetSingleInputId(feat.Inputs, "body")
                    ?? TryGetSingleInputId(feat.Inputs, "target_body")
                    ?? TryGetSingleInputId(feat.Inputs, "target")
                    ?? TryGetSingleInputId(feat.Inputs, "source");
                if (string.IsNullOrWhiteSpace(bodyRef) || !byId.ContainsKey(bodyRef))
                {
                    RecordError($"Feature '{fid}' ({feat.Type}) requires a valid 'body' solid reference.", feat);
                }
                else if (IsProfileType(byId[bodyRef].Type))
                {
                    RecordError($"Feature '{fid}' ({feat.Type}) input '{bodyRef}' is a profile, not a solid body.", feat);
                }
                else
                {
                    RegisterDestructiveConsumer(bodyRef, feat);
                }

                if (string.Equals(feat.Type, "hole_pattern", StringComparison.Ordinal))
                {
                    double unitScale = FeatureParameterResolver.TryGetUnitScaleToMm(spec.Units, out double sc, out _) ? sc : 1.0;
                    IReadOnlyDictionary<string, double> named = FeatureParameterResolver.NormalizeNamedParameters(spec.Parameters, unitScale);
                    if (!FeatureParameterResolver.TryGetDouble(feat, "diameter", named, unitScale, out double dia, out string? diaErr))
                    {
                        RecordError(diaErr!, feat);
                    }
                    else if (dia <= 0.0)
                    {
                        RecordError($"Feature '{fid}' hole_pattern diameter must be positive (got {dia:G}).", feat);
                    }

                    string layout = (FeatureParameterResolver.GetOptionalString(feat, "layout")
                        ?? (feat.Parameters.ContainsKey("centers") ? "explicit_centers" : "four_corners")).Trim().ToLowerInvariant();
                    if (layout == "four_corners")
                    {
                        if (!FeatureParameterResolver.TryGetDouble(feat, "edge_offset", named, unitScale, out double eo, out string? eoErr))
                        {
                            RecordError(eoErr!, feat);
                        }
                        else if (eo <= 0.0)
                        {
                            RecordError($"Feature '{fid}' hole_pattern edge_offset must be positive (got {eo:G}).", feat);
                        }
                    }
                    else if (layout == "circular")
                    {
                        bool hasBcd = FeatureParameterResolver.TryGetDouble(feat, "bolt_circle_diameter", named, unitScale, out double bcd, out _);
                        bool hasRad = FeatureParameterResolver.TryGetDouble(feat, "radius", named, unitScale, out double rad, out _);
                        if ((!hasBcd || bcd <= 0.0) && (!hasRad || rad <= 0.0))
                        {
                            RecordError($"Feature '{fid}' circular hole_pattern requires positive 'bolt_circle_diameter' or 'radius'.", feat);
                        }
                    }
                    else if (layout == "explicit_centers")
                    {
                        if (!FeatureParameterResolver.TryGetPointList2D(feat, "centers", named, unitScale, out var pts, out string? ptsErr) || pts.Count == 0)
                        {
                            RecordError(ptsErr ?? $"Feature '{fid}' explicit_centers hole_pattern requires non-empty 'centers'.", feat);
                        }
                    }
                    else
                    {
                        RecordError($"Feature '{fid}' hole_pattern has unsupported layout '{layout}'.", feat);
                    }
                }
            }
            else if (PatternTypes.Contains(feat.Type))
            {
                // Distinct target keys with conflicting IDs are ambiguous and invalid
                var explicitTargetKeys = new[] { "target_body", "body", "target", "source" }
                    .Select(k => TryGetSingleInputId(feat.Inputs, k))
                    .Where(v => !string.IsNullOrWhiteSpace(v))
                    .Select(v => v!)
                    .Distinct(StringComparer.Ordinal)
                    .ToList();

                if (explicitTargetKeys.Count > 1)
                {
                    RecordError($"Pattern feature '{fid}' specifies conflicting target body inputs ({string.Join(", ", explicitTargetKeys)}).", feat);
                }

                string? targetRef = ResolvePatternTargetBodyId(feat);
                string? seedRef = ResolvePatternSeedFeatureId(feat);

                if (string.IsNullOrWhiteSpace(targetRef) && string.IsNullOrWhiteSpace(seedRef))
                {
                    RecordError($"Pattern feature '{fid}' ({feat.Type}) requires a 'target_body'/'body' or 'seed_feature' input.", feat);
                }

                if (!string.IsNullOrWhiteSpace(targetRef))
                {
                    if (!byId.ContainsKey(targetRef))
                    {
                        RecordError($"Pattern feature '{fid}' references missing target body '{targetRef}'.", feat);
                    }
                    else if (IsProfileType(byId[targetRef].Type))
                    {
                        RecordError($"Pattern feature '{fid}' target '{targetRef}' is a profile, not a solid body.", feat);
                    }
                    else
                    {
                        RegisterDestructiveConsumer(targetRef, feat);
                    }
                }

                // seed_feature is a READ-ONLY definition lookup; validate it exists without marking it destructively consumed.
                if (!string.IsNullOrWhiteSpace(seedRef) && !byId.ContainsKey(seedRef))
                {
                    RecordError($"Pattern feature '{fid}' references missing seed_feature '{seedRef}'.", feat);
                }
            }
        }

        foreach (var kv in solidConsumers)
        {
            if (kv.Value.Count > 1)
            {
                List<string> sortedConsumers = kv.Value.OrderBy(x => x, StringComparer.Ordinal).ToList();
                FeatureDefinition? firstConsumer = byId.TryGetValue(sortedConsumers[0], out var fc) ? fc : null;
                RecordError(
                    $"Solid body '{kv.Key}' was consumed/modified by multiple features ({string.Join(", ", sortedConsumers)}).",
                    firstConsumer);
            }
        }

        if (solidCount > FeatureResourceLimits.MaxGeneratedBodies)
        {
            RecordError($"Solid-producing feature count {solidCount} exceeds limit {FeatureResourceLimits.MaxGeneratedBodies}.");
        }

        if (spec.OutputBodies.Count == 0)
        {
            RecordError("Feature specification must declare at least one entry in 'output_bodies'.");
        }
        else if (spec.OutputBodies.Count > FeatureResourceLimits.MaxAssemblyComponents)
        {
            RecordError($"Assembly output body count {spec.OutputBodies.Count} exceeds limit {FeatureResourceLimits.MaxAssemblyComponents}.");
        }
        else
        {
            foreach (string outId in spec.OutputBodies)
            {
                if (!byId.TryGetValue(outId, out FeatureDefinition? outFeat))
                {
                    RecordError($"output_bodies references unknown feature '{outId}'.");
                }
                else if (IsProfileType(outFeat.Type))
                {
                    RecordError($"output_bodies references profile feature '{outId}' instead of a solid body.", outFeat);
                }
                else if (consumed.Contains(outId))
                {
                    RecordError($"output_bodies references consumed body '{outId}'.", outFeat);
                }
            }
        }

        return new FeatureGraphPlan(errors.Count == 0, errors, order, byId, failedId, failedType, failureStage);
    }
}
