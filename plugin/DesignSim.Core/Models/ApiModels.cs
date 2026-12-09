using System.Text.Json.Serialization;

namespace DesignSim.Core.Models;

public class TextGenerationRequest
{
    [JsonPropertyName("prompt")]
    public string Prompt { get; set; } = string.Empty;

    [JsonPropertyName("design_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DesignId { get; set; }

    [JsonPropertyName("name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }

    [JsonPropertyName("operation_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OperationId { get; set; }
}

/// <summary>
/// Backward-compatible alias for <see cref="TextGenerationRequest"/>.
/// </summary>
public sealed class TextGenerateRequest : TextGenerationRequest
{
}

public sealed class ClarificationRequest
{
    [JsonPropertyName("specification")]
    public DesignSpecification Specification { get; set; } = new();

    [JsonPropertyName("answers")]
    public Dictionary<string, string> Answers { get; set; } = new();

    [JsonPropertyName("original_prompt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OriginalPrompt { get; set; }

    [JsonPropertyName("design_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DesignId { get; set; }

    [JsonPropertyName("expected_revision")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ExpectedRevision { get; set; }

    [JsonPropertyName("operation_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OperationId { get; set; }
}

public sealed class ModificationRequest
{
    [JsonPropertyName("specification")]
    public DesignSpecification Specification { get; set; } = new();

    [JsonPropertyName("instruction")]
    public string Instruction { get; set; } = string.Empty;

    [JsonPropertyName("design_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DesignId { get; set; }

    [JsonPropertyName("expected_revision")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ExpectedRevision { get; set; }

    [JsonPropertyName("operation_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OperationId { get; set; }
}

public sealed class AnalysisRequest
{
    [JsonPropertyName("specification")]
    public DesignSpecification Specification { get; set; } = new();
}

public sealed class DesignResponse : DesignSpecification
{
}

public sealed class HealthResponse
{
    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("service")]
    public string Service { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    [JsonPropertyName("ai_provider")]
    public string AiProvider { get; set; } = string.Empty;

    [JsonPropertyName("configured_model")]
    public string ConfiguredModel { get; set; } = string.Empty;

    [JsonPropertyName("gemini_configured")]
    public bool GeminiConfigured { get; set; }

    [JsonPropertyName("gemini_model_configured")]
    public bool GeminiModelConfigured { get; set; }

    [JsonPropertyName("ollama_configured")]
    public bool OllamaConfigured { get; set; }

    [JsonPropertyName("provider_ready")]
    public bool? ProviderReady { get; set; }

    [JsonPropertyName("provider_available")]
    public bool? ProviderAvailable { get; set; }

    [JsonPropertyName("provider_status")]
    public string ProviderStatus { get; set; } = string.Empty;

    [JsonPropertyName("database_connected")]
    public bool? DatabaseConnected { get; set; }

    [JsonPropertyName("database_status")]
    public string DatabaseStatus { get; set; } = string.Empty;

    [JsonPropertyName("database_schema_version")]
    public int? DatabaseSchemaVersion { get; set; }
}

public sealed class ValidationResponse
{
    [JsonPropertyName("valid")]
    public bool Valid { get; set; }

    [JsonPropertyName("errors")]
    public List<string> Errors { get; set; } = new();

    [JsonPropertyName("warnings")]
    public List<string> Warnings { get; set; } = new();

    [JsonPropertyName("specification")]
    public DesignSpecification? Specification { get; set; }
}

public sealed class AnalysisResponse
{
    [JsonPropertyName("valid")]
    public bool Valid { get; set; }

    [JsonPropertyName("model_type")]
    public string ModelType { get; set; } = string.Empty;

    [JsonPropertyName("units")]
    public string Units { get; set; } = "mm";

    [JsonPropertyName("area_mm2")]
    public double AreaMm2 { get; set; }

    [JsonPropertyName("area_meaning")]
    public string AreaMeaning { get; set; } = string.Empty;

    [JsonPropertyName("gross_volume_mm3")]
    public double GrossVolumeMm3 { get; set; }

    [JsonPropertyName("removed_volume_mm3")]
    public double RemovedVolumeMm3 { get; set; }

    [JsonPropertyName("net_volume_mm3")]
    public double NetVolumeMm3 { get; set; }

    [JsonPropertyName("volume_cm3")]
    public double? VolumeCm3 { get; set; }

    [JsonPropertyName("material")]
    public string Material { get; set; } = string.Empty;

    [JsonPropertyName("material_density_kg_m3")]
    public double? MaterialDensityKgM3 { get; set; }

    [JsonPropertyName("estimated_mass_grams")]
    public double? EstimatedMassGrams { get; set; }

    [JsonPropertyName("estimated_mass_kg")]
    public double? EstimatedMassKg { get; set; }

    [JsonPropertyName("warnings")]
    public List<string> Warnings { get; set; } = new();

    [JsonPropertyName("assumptions")]
    public List<string> Assumptions { get; set; } = new();
}

public sealed class HistoryCreateRequest
{
    [JsonPropertyName("specification")]
    public DesignSpecification Specification { get; set; } = new();

    [JsonPropertyName("original_prompt")]
    public string OriginalPrompt { get; set; } = string.Empty;

    [JsonPropertyName("source_type")]
    public string SourceType { get; set; } = "text";

    [JsonPropertyName("design_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DesignId { get; set; }

    [JsonPropertyName("name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }

    [JsonPropertyName("modification_instruction")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ModificationInstruction { get; set; }

    [JsonPropertyName("provider_name")]
    public string ProviderName { get; set; } = "autocad_plugin";

    [JsonPropertyName("model_name")]
    public string ModelName { get; set; } = "user_or_ai";

    [JsonPropertyName("expected_revision")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ExpectedRevision { get; set; }

    [JsonPropertyName("operation_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OperationId { get; set; }

    [JsonPropertyName("cad_confirmed")]
    public bool CadConfirmed { get; set; }

    [JsonPropertyName("cad_entity_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CadEntityId { get; set; }

    [JsonPropertyName("cad_document_key")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CadDocumentKey { get; set; }
}

public sealed class RevisionConfirmRequest
{
    [JsonPropertyName("succeeded")]
    public bool Succeeded { get; set; }

    [JsonPropertyName("expected_base_revision")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ExpectedBaseRevision { get; set; }

    [JsonPropertyName("operation_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OperationId { get; set; }

    [JsonPropertyName("cad_entity_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CadEntityId { get; set; }

    [JsonPropertyName("cad_document_key")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CadDocumentKey { get; set; }

    [JsonPropertyName("measured_volume_mm3")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MeasuredVolumeMm3 { get; set; }

    [JsonPropertyName("error_code")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ErrorCode { get; set; }

    [JsonPropertyName("error_message")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ErrorMessage { get; set; }
}

public sealed class RevisionRestoreRequest
{
    [JsonPropertyName("expected_base_revision")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ExpectedBaseRevision { get; set; }

    [JsonPropertyName("operation_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OperationId { get; set; }
}

public sealed class ReportRequest
{
    [JsonPropertyName("design_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DesignId { get; set; }

    [JsonPropertyName("revision_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RevisionId { get; set; }

    [JsonPropertyName("specification")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DesignSpecification? Specification { get; set; }

    [JsonPropertyName("format")]
    public string Format { get; set; } = "json";

    [JsonPropertyName("include_history")]
    public bool IncludeHistory { get; set; } = true;
}

public sealed class PersistedDesignDto
{
    [JsonPropertyName("design_id")]
    public string DesignId { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("model_type")]
    public string ModelType { get; set; } = string.Empty;

    [JsonPropertyName("current_revision_id")]
    public string? CurrentRevisionId { get; set; }

    [JsonPropertyName("current_revision_number")]
    public int CurrentRevisionNumber { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;
}

public sealed class PersistedRevisionDto
{
    [JsonPropertyName("revision_id")]
    public string RevisionId { get; set; } = string.Empty;

    [JsonPropertyName("design_id")]
    public string DesignId { get; set; } = string.Empty;

    [JsonPropertyName("revision_number")]
    public int RevisionNumber { get; set; }

    [JsonPropertyName("restored_from_revision_id")]
    public string? RestoredFromRevisionId { get; set; }

    [JsonPropertyName("specification")]
    public DesignSpecification? Specification { get; set; }

    [JsonPropertyName("modification_instruction")]
    public string? ModificationInstruction { get; set; }

    [JsonPropertyName("source_type")]
    public string SourceType { get; set; } = string.Empty;

    [JsonPropertyName("revision_status")]
    public string RevisionStatus { get; set; } = string.Empty;

    [JsonPropertyName("measured_volume_mm3")]
    public double? MeasuredVolumeMm3 { get; set; }

    [JsonPropertyName("cad_entity_id")]
    public string? CadEntityId { get; set; }
}

public sealed class PersistenceMutationResponse
{
    [JsonPropertyName("idempotent_replay")]
    public bool IdempotentReplay { get; set; }

    [JsonPropertyName("design")]
    public PersistedDesignDto Design { get; set; } = new();

    [JsonPropertyName("revision")]
    public PersistedRevisionDto Revision { get; set; } = new();
}

public sealed class HistoryItemDto
{
    [JsonPropertyName("design_id")]
    public string DesignId { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("model_type")]
    public string ModelType { get; set; } = string.Empty;

    [JsonPropertyName("source_type")]
    public string SourceType { get; set; } = string.Empty;

    [JsonPropertyName("original_prompt")]
    public string OriginalPrompt { get; set; } = string.Empty;

    [JsonPropertyName("current_revision_id")]
    public string? CurrentRevisionId { get; set; }

    [JsonPropertyName("current_revision_number")]
    public int CurrentRevisionNumber { get; set; }

    [JsonPropertyName("revision_count")]
    public int RevisionCount { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("material")]
    public string Material { get; set; } = string.Empty;

    [JsonPropertyName("updated_at")]
    public string UpdatedAt { get; set; } = string.Empty;

    [JsonPropertyName("created_at")]
    public string CreatedAt { get; set; } = string.Empty;

    [JsonPropertyName("analysis_summary")]
    public string? AnalysisSummary { get; set; }

    [JsonIgnore]
    public string DisplayTitle =>
        $"{(string.IsNullOrWhiteSpace(Name) ? DesignId : Name)} — {ModelType} (Rev {CurrentRevisionNumber}, {Status})";

    [JsonIgnore]
    public string DisplayDetail =>
        string.IsNullOrWhiteSpace(AnalysisSummary)
            ? $"ID: {DesignId} | {Material} | Updated: {UpdatedAt}"
            : $"{AnalysisSummary} | Updated: {UpdatedAt}";
}

public sealed class HistoryListResponse
{
    [JsonPropertyName("items")]
    public List<HistoryItemDto> Items { get; set; } = new();

    [JsonPropertyName("total")]
    public int Total { get; set; }

    [JsonPropertyName("limit")]
    public int Limit { get; set; }

    [JsonPropertyName("offset")]
    public int Offset { get; set; }
}

public sealed class DesignDetailResponse
{
    [JsonPropertyName("design")]
    public HistoryItemDto Design { get; set; } = new();

    [JsonPropertyName("current_revision")]
    public PersistedRevisionDto? CurrentRevision { get; set; }

    [JsonPropertyName("current_specification")]
    public DesignSpecification? CurrentSpecification { get; set; }

    [JsonPropertyName("engineering_analysis")]
    public AnalysisResponse? EngineeringAnalysis { get; set; }

    [JsonPropertyName("revisions")]
    public List<PersistedRevisionDto> Revisions { get; set; } = new();
}

public sealed class ErrorResponse
{
    [JsonPropertyName("status")]
    public string Status { get; set; } = "error";

    [JsonPropertyName("error_code")]
    public string ErrorCode { get; set; } = string.Empty;

    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;

    [JsonPropertyName("details")]
    public List<string> Details { get; set; } = new();
}
