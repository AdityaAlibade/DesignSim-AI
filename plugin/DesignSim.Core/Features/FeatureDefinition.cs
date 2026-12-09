using System.Text.Json;
using System.Text.Json.Serialization;

namespace DesignSim.Core.Features;

public sealed class FeatureDefinition
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("inputs")]
    public Dictionary<string, JsonElement> Inputs { get; set; } = new();

    [JsonPropertyName("parameters")]
    public Dictionary<string, JsonElement> Parameters { get; set; } = new();

    [JsonPropertyName("depends_on")]
    public List<string> DependsOn { get; set; } = new();

    public IEnumerable<string> GetAllReferencedFeatureIds()
    {
        foreach (string dep in DependsOn)
        {
            if (!string.IsNullOrWhiteSpace(dep)) yield return dep;
        }
        foreach (string inp in FeatureReference.ExtractFeatureIds(Inputs))
        {
            yield return inp;
        }
    }

    public FeatureDefinition DeepClone()
    {
        var copy = new FeatureDefinition
        {
            Id = Id,
            Name = Name,
            Type = Type,
            DependsOn = new List<string>(DependsOn),
            Inputs = new Dictionary<string, JsonElement>(StringComparer.Ordinal),
            Parameters = new Dictionary<string, JsonElement>(StringComparer.Ordinal)
        };
        foreach (var kv in Inputs) copy.Inputs[kv.Key] = kv.Value.Clone();
        foreach (var kv in Parameters) copy.Parameters[kv.Key] = kv.Value.Clone();
        return copy;
    }
}
