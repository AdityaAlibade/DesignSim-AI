using System.Text.Json.Serialization;

namespace DesignSim.Core.Features;

/// <summary>
/// Allowlisted Phase 2 native parametric operation types synchronized with Python schemas/features.py.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FeatureType
{
    [JsonPropertyName("rectangle_profile")] rectangle_profile,
    [JsonPropertyName("circle_profile")] circle_profile,
    [JsonPropertyName("polygon_profile")] polygon_profile,
    [JsonPropertyName("explicit_polygon_profile")] explicit_polygon_profile,
    [JsonPropertyName("rounded_rectangle_profile")] rounded_rectangle_profile,
    [JsonPropertyName("slot_profile")] slot_profile,

    [JsonPropertyName("extrude")] extrude,
    [JsonPropertyName("revolve")] revolve,
    [JsonPropertyName("box_solid")] box_solid,
    [JsonPropertyName("cylinder_solid")] cylinder_solid,
    [JsonPropertyName("cone_solid")] cone_solid,
    [JsonPropertyName("sphere_solid")] sphere_solid,
    [JsonPropertyName("hollow_box")] hollow_box,

    [JsonPropertyName("boolean_union")] boolean_union,
    [JsonPropertyName("boolean_subtract")] boolean_subtract,
    [JsonPropertyName("boolean_intersect")] boolean_intersect,

    [JsonPropertyName("hole")] hole,
    [JsonPropertyName("hole_pattern")] hole_pattern,
    [JsonPropertyName("rectangular_cutout")] rectangular_cutout,
    [JsonPropertyName("slot")] slot,

    [JsonPropertyName("linear_pattern")] linear_pattern,
    [JsonPropertyName("rectangular_pattern")] rectangular_pattern,
    [JsonPropertyName("circular_pattern")] circular_pattern,

    [JsonPropertyName("chamfer")] chamfer,
    [JsonPropertyName("fillet")] fillet
}

public static class FeatureTypeRegistry
{
    private static readonly HashSet<string> AllowlistedNames = new(StringComparer.Ordinal)
    {
        "rectangle_profile", "circle_profile", "polygon_profile", "explicit_polygon_profile",
        "rounded_rectangle_profile", "slot_profile",
        "extrude", "revolve", "box_solid", "cylinder_solid", "cone_solid", "sphere_solid", "hollow_box",
        "boolean_union", "boolean_subtract", "boolean_intersect",
        "hole", "hole_pattern", "rectangular_cutout", "slot",
        "linear_pattern", "rectangular_pattern", "circular_pattern",
        "chamfer", "fillet"
    };

    public static bool IsAllowlisted(string? operationType) =>
        !string.IsNullOrWhiteSpace(operationType) && AllowlistedNames.Contains(operationType.Trim());
}
