using System.Text.Json;
using DesignSim.Core.Features;

namespace DesignSim.CadEngine.Features;

/// <summary>
/// Resolves units, named parameters, bounded expressions, and typed feature parameter values
/// cleanly and deterministically (zero reflection or code evaluation).
/// </summary>
public static class FeatureParameterResolver
{
    private static readonly Dictionary<string, double> UnitFactors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["mm"] = 1.0,
        ["cm"] = 10.0,
        ["m"] = 1000.0,
        ["in"] = 25.4,
        ["inch"] = 25.4
    };

    private static readonly HashSet<string> LinearKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "length", "width", "height", "thickness", "radius", "diameter",
        "across_flats", "circumradius", "inner_radius", "outer_radius",
        "inner_diameter", "outer_diameter", "bottom_radius", "top_radius",
        "wall_thickness", "distance", "depth", "edge_offset", "corner_radius",
        "spacing", "spacing_x", "spacing_y", "slot_width", "slot_length",
        "head_height", "head_diameter", "shaft_length", "shaft_diameter", "hole_diameter",
        "pitch", "nominal_diameter", "threaded_length", "thread_start_z",
        "length_below_head", "socket_across_flats", "socket_depth",
        "drive_across_flats", "drive_depth", "countersink_diameter",
        "module", "face_width", "bore_diameter",
        "base_length", "base_width", "base_thickness", "housing_width",
        "housing_depth", "housing_height", "bore_center_z_above_base", "mounting_hole_diameter",
        "bolt_across_flats", "bolt_head_height", "bolt_shaft_diameter", "bolt_length_below_head",
        "nut_across_flats", "nut_thickness", "nut_bore_diameter",
        "washer_outer_diameter", "washer_inner_diameter", "washer_thickness",
        "chamfer_distance", "fillet_radius",
        "center", "origin", "axis_point", "points", "locations", "step",
        "translation", "rotation_origin"
    };

    public static bool TryGetUnitScaleToMm(string? units, out double scale, out string? error)
    {
        error = null;
        string clean = (units ?? "mm").Trim().ToLowerInvariant();
        if (UnitFactors.TryGetValue(clean, out scale))
        {
            return true;
        }
        scale = 1.0;
        error = $"Unsupported units '{units}'. Supported: mm, cm, m, in.";
        return false;
    }

    public static Dictionary<string, double> NormalizeNamedParameters(
        IReadOnlyDictionary<string, double> rawParams,
        double scale)
    {
        var result = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var kv in rawParams)
        {
            string k = kv.Key.ToLowerInvariant();
            bool nonLinear = !IsLinearKey(k) &&
                (k.EndsWith("_count", StringComparison.Ordinal) ||
                 k == "count" || k == "sides" || k == "rows" || k == "cols" ||
                 k.Contains("angle", StringComparison.Ordinal) ||
                 k.EndsWith("_deg", StringComparison.Ordinal) ||
                 k.EndsWith("_ratio", StringComparison.Ordinal) ||
                 k.EndsWith("_factor", StringComparison.Ordinal));
            double factor = nonLinear ? 1.0 : scale;
            result[kv.Key] = kv.Value * factor;
        }
        return result;
    }

    public static bool IsLinearKey(string key) => LinearKeys.Contains(key);

    public static bool TryGetDouble(
        FeatureDefinition feature,
        string key,
        IReadOnlyDictionary<string, double> namedParams,
        double scale,
        out double value,
        out string? error)
    {
        value = 0.0;
        error = null;
        if (!feature.Parameters.TryGetValue(key, out JsonElement el))
        {
            error = $"Feature '{feature.Id}' is missing required parameter '{key}'.";
            return false;
        }

        if (!FeatureParameter.TryResolveDouble(el, namedParams, out double raw, out string? err))
        {
            error = $"Feature '{feature.Id}' parameter '{key}': {err}";
            return false;
        }

        // Named parameter expressions already reference scaled linear parameters; literal scalars use scale once.
        bool isLiteral = el.ValueKind == JsonValueKind.Number;
        value = (isLiteral && IsLinearKey(key)) ? raw * scale : raw;
        return true;
    }

    public static double GetOptionalDouble(
        FeatureDefinition feature,
        string key,
        double defaultValueMm,
        IReadOnlyDictionary<string, double> namedParams,
        double scale)
    {
        if (!feature.Parameters.ContainsKey(key))
        {
            return defaultValueMm;
        }
        return TryGetDouble(feature, key, namedParams, scale, out double val, out _)
            ? val
            : defaultValueMm;
    }

    public static bool GetOptionalBool(FeatureDefinition feature, string key, bool defaultValue)
    {
        if (!feature.Parameters.TryGetValue(key, out JsonElement el))
        {
            return defaultValue;
        }
        return el.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => defaultValue
        };
    }

    public static string? GetOptionalString(FeatureDefinition feature, string key, string? defaultValue = null)
    {
        if (!feature.Parameters.TryGetValue(key, out JsonElement el))
        {
            return defaultValue;
        }
        return el.ValueKind == JsonValueKind.String ? el.GetString() : defaultValue;
    }

    public static int GetOptionalInt(FeatureDefinition feature, string key, int defaultValue)
    {
        if (!feature.Parameters.TryGetValue(key, out JsonElement el))
        {
            return defaultValue;
        }
        if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out int v))
        {
            return v;
        }
        if (el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out double d))
        {
            return (int)Math.Round(d);
        }
        return defaultValue;
    }

    public static bool TryGetVector2Or3(
        FeatureDefinition feature,
        string key,
        IReadOnlyDictionary<string, double> namedParams,
        double scale,
        out double x,
        out double y,
        out double z,
        out string? error)
    {
        x = y = z = 0.0;
        error = null;
        if (!feature.Parameters.TryGetValue(key, out JsonElement el) || el.ValueKind != JsonValueKind.Array)
        {
            error = $"Feature '{feature.Id}' parameter '{key}' must be a 2D or 3D vector.";
            return false;
        }

        int len = el.GetArrayLength();
        if (len is < 2 or > 3)
        {
            error = $"Feature '{feature.Id}' parameter '{key}' must have 2 or 3 components.";
            return false;
        }

        double s = IsLinearKey(key) ? scale : 1.0;
        var vals = new double[3];
        for (int i = 0; i < len; i++)
        {
            JsonElement item = el[i];
            if (!FeatureParameter.TryResolveDouble(item, namedParams, out double raw, out string? err))
            {
                error = $"Feature '{feature.Id}' parameter '{key}[{i}]': {err}";
                return false;
            }
            vals[i] = item.ValueKind == JsonValueKind.Number ? raw * s : raw;
        }

        x = vals[0];
        y = vals[1];
        z = vals[2];
        return true;
    }

    public static void GetOptionalVector(
        FeatureDefinition feature,
        string key,
        double defX,
        double defY,
        double defZ,
        IReadOnlyDictionary<string, double> namedParams,
        double scale,
        out double x,
        out double y,
        out double z)
    {
        if (feature.Parameters.ContainsKey(key) &&
            TryGetVector2Or3(feature, key, namedParams, scale, out x, out y, out z, out _))
        {
            return;
        }
        x = defX;
        y = defY;
        z = defZ;
    }

    public static bool TryGetPointList2D(
        FeatureDefinition feature,
        string key,
        IReadOnlyDictionary<string, double> namedParams,
        double scale,
        out List<(double X, double Y)> points,
        out string? error)
    {
        points = new List<(double X, double Y)>();
        error = null;
        if (!feature.Parameters.TryGetValue(key, out JsonElement el) || el.ValueKind != JsonValueKind.Array)
        {
            error = $"Feature '{feature.Id}' parameter '{key}' must be an array of 2D/3D points.";
            return false;
        }

        double s = IsLinearKey(key) ? scale : 1.0;
        int idx = 0;
        foreach (JsonElement pt in el.EnumerateArray())
        {
            if (pt.ValueKind != JsonValueKind.Array || pt.GetArrayLength() < 2)
            {
                error = $"Feature '{feature.Id}' {key}[{idx}] must be [x, y].";
                return false;
            }
            string? ey = null;
            if (!FeatureParameter.TryResolveDouble(pt[0], namedParams, out double rx, out string? ex) ||
                !FeatureParameter.TryResolveDouble(pt[1], namedParams, out double ry, out ey))
            {
                error = $"Feature '{feature.Id}' {key}[{idx}]: {ex ?? ey}";
                return false;
            }
            double px = pt[0].ValueKind == JsonValueKind.Number ? rx * s : rx;
            double py = pt[1].ValueKind == JsonValueKind.Number ? ry * s : ry;
            points.Add((px, py));
            idx++;
        }

        return true;
    }

    public static string? GetInputId(FeatureDefinition feature, string key)
    {
        if (feature.Inputs.TryGetValue(key, out JsonElement el) && el.ValueKind == JsonValueKind.String)
        {
            return el.GetString();
        }
        return null;
    }

    public static List<string> GetInputIdList(FeatureDefinition feature, string key)
    {
        var ids = new List<string>();
        if (!feature.Inputs.TryGetValue(key, out JsonElement el))
        {
            return ids;
        }
        if (el.ValueKind == JsonValueKind.String)
        {
            string? s = el.GetString();
            if (!string.IsNullOrWhiteSpace(s)) ids.Add(s);
        }
        else if (el.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in el.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    string? s = item.GetString();
                    if (!string.IsNullOrWhiteSpace(s)) ids.Add(s);
                }
            }
        }
        return ids;
    }

    public static (string? TargetId, List<string> ToolIds) ResolveBooleanInputs(FeatureDefinition feature)
    {
        ArgumentNullException.ThrowIfNull(feature);
        List<string> bodies = GetInputIdList(feature, "bodies");
        string? target = GetInputId(feature, "target")?.Trim();
        if (string.IsNullOrWhiteSpace(target))
        {
            target = GetInputId(feature, "body")?.Trim();
        }
        if (string.IsNullOrWhiteSpace(target) && bodies.Count > 0)
        {
            target = bodies[0].Trim();
        }

        var tools = new List<string>();
        foreach (string key in new[] { "cutters", "cutter", "tools", "tool" })
        {
            foreach (string rawId in GetInputIdList(feature, key))
            {
                string trimmed = rawId.Trim();
                if (!string.IsNullOrWhiteSpace(trimmed))
                {
                    tools.Add(trimmed);
                }
            }
        }
        if (tools.Count == 0 && bodies.Count > 1)
        {
            tools.AddRange(bodies.Skip(1).Select(b => b.Trim()).Where(b => !string.IsNullOrWhiteSpace(b)));
        }

        return (target, tools);
    }
}
