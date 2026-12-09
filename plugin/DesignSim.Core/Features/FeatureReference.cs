using System.Text.Json;
using System.Text.Json.Serialization;

namespace DesignSim.Core.Features;

/// <summary>
/// Represents an explicit logical reference from one feature to one or more upstream features.
/// </summary>
public sealed class FeatureReference
{
    public string Role { get; set; } = string.Empty;
    public List<string> TargetFeatureIds { get; set; } = new();

    public static IEnumerable<string> ExtractFeatureIds(IReadOnlyDictionary<string, JsonElement>? inputs)
    {
        if (inputs is null) yield break;
        foreach (JsonElement el in inputs.Values)
        {
            if (el.ValueKind == JsonValueKind.String)
            {
                string? s = el.GetString();
                if (!string.IsNullOrWhiteSpace(s)) yield return s;
            }
            else if (el.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in el.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                    {
                        string? s = item.GetString();
                        if (!string.IsNullOrWhiteSpace(s)) yield return s;
                    }
                }
            }
        }
    }
}

public sealed class LocalCoordinateSystem
{
    [JsonPropertyName("origin")]
    public List<double> Origin { get; set; } = new() { 0.0, 0.0, 0.0 };

    [JsonPropertyName("x_axis")]
    public List<double> XAxis { get; set; } = new() { 1.0, 0.0, 0.0 };

    [JsonPropertyName("y_axis")]
    public List<double> YAxis { get; set; } = new() { 0.0, 1.0, 0.0 };

    [JsonPropertyName("z_axis")]
    public List<double> ZAxis { get; set; } = new() { 0.0, 0.0, 1.0 };

    public LocalCoordinateSystem DeepClone() => new()
    {
        Origin = new List<double>(Origin),
        XAxis = new List<double>(XAxis),
        YAxis = new List<double>(YAxis),
        ZAxis = new List<double>(ZAxis)
    };
}
