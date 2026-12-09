using System.Text.Json.Serialization;

namespace DesignSim.Core.Features;

public sealed class FeatureStepDiagnostic
{
    [JsonPropertyName("feature_id")]
    public string FeatureId { get; set; } = string.Empty;

    [JsonPropertyName("feature_type")]
    public string FeatureType { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = "pending";

    [JsonPropertyName("output_kind")]
    public string OutputKind { get; set; } = string.Empty;

    [JsonPropertyName("message")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Message { get; set; }

    [JsonPropertyName("duration_ms")]
    public double DurationMs { get; set; }
}

public sealed class FeatureExecutionResult
{
    [JsonPropertyName("status")]
    public string Status { get; set; } = "error";

    [JsonPropertyName("succeeded")]
    public bool Succeeded { get; set; }

    [JsonPropertyName("failed_feature_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FailedFeatureId { get; set; }

    [JsonPropertyName("failed_feature_type")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FailedFeatureType { get; set; }

    [JsonPropertyName("error_code")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ErrorCode { get; set; }

    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;

    [JsonPropertyName("primary_entity_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PrimaryEntityId { get; set; }

    [JsonPropertyName("output_entity_ids")]
    public List<string> OutputEntityIds { get; set; } = new();

    [JsonPropertyName("measured_volume_mm3")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MeasuredVolumeMm3 { get; set; }

    [JsonPropertyName("volume_source")]
    public string VolumeSource { get; set; } = "native_cad";

    [JsonPropertyName("step_diagnostics")]
    public List<FeatureStepDiagnostic> StepDiagnostics { get; set; } = new();
}
