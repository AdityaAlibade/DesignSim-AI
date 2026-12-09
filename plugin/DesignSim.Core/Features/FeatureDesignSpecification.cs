using System.Text.Json.Serialization;

namespace DesignSim.Core.Features;

/// <summary>
/// Shared versioned Phase 2 Feature-Based CAD JSON contract (schema_version = "2.0").
/// Preserves complete isolation from Phase 1 DesignSpecification ("1.0").
/// </summary>
public sealed class FeatureDesignSpecification
{
    [JsonPropertyName("schema_version")]
    public string SchemaVersion { get; set; } = "2.0";

    [JsonPropertyName("representation")]
    public string Representation { get; set; } = "feature_graph";

    [JsonPropertyName("status")]
    public string Status { get; set; } = "ready";

    [JsonPropertyName("design_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DesignId { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = "Parametric Feature Design";

    [JsonPropertyName("units")]
    public string Units { get; set; } = "mm";

    [JsonPropertyName("material")]
    public string Material { get; set; } = "unspecified";

    [JsonPropertyName("coordinate_system")]
    public LocalCoordinateSystem CoordinateSystem { get; set; } = new();

    [JsonPropertyName("parameters")]
    public Dictionary<string, double> Parameters { get; set; } = new(StringComparer.Ordinal);

    [JsonPropertyName("features")]
    public List<FeatureDefinition> Features { get; set; } = new();

    [JsonPropertyName("output_bodies")]
    public List<string> OutputBodies { get; set; } = new();

    [JsonPropertyName("missing_parameters")]
    public List<string> MissingParameters { get; set; } = new();

    [JsonPropertyName("validation_errors")]
    public List<string> ValidationErrors { get; set; } = new();

    [JsonPropertyName("clarification_questions")]
    public List<string> ClarificationQuestions { get; set; } = new();

    [JsonPropertyName("warnings")]
    public List<string> Warnings { get; set; } = new();

    public FeatureDesignSpecification DeepClone() => new()
    {
        SchemaVersion = SchemaVersion,
        Representation = Representation,
        Status = Status,
        DesignId = DesignId,
        Name = Name,
        Units = Units,
        Material = Material,
        CoordinateSystem = CoordinateSystem?.DeepClone() ?? new LocalCoordinateSystem(),
        Parameters = new Dictionary<string, double>(Parameters, StringComparer.Ordinal),
        Features = Features.Select(f => f.DeepClone()).ToList(),
        OutputBodies = new List<string>(OutputBodies),
        MissingParameters = new List<string>(MissingParameters),
        ValidationErrors = new List<string>(ValidationErrors),
        ClarificationQuestions = new List<string>(ClarificationQuestions),
        Warnings = new List<string>(Warnings)
    };
}
