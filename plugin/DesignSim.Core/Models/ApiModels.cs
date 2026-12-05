using System.Text.Json.Serialization;

namespace DesignSim.Core.Models;

public class TextGenerationRequest
{
    [JsonPropertyName("prompt")]
    public string Prompt { get; set; } = string.Empty;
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
}

public sealed class ModificationRequest
{
    [JsonPropertyName("specification")]
    public DesignSpecification Specification { get; set; } = new();

    [JsonPropertyName("instruction")]
    public string Instruction { get; set; } = string.Empty;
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

    [JsonPropertyName("gemini_configured")]
    public bool GeminiConfigured { get; set; }

    [JsonPropertyName("gemini_model_configured")]
    public bool GeminiModelConfigured { get; set; }

    [JsonPropertyName("ollama_configured")]
    public bool OllamaConfigured { get; set; }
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

    [JsonPropertyName("material")]
    public string Material { get; set; } = string.Empty;

    [JsonPropertyName("material_density_kg_m3")]
    public double? MaterialDensityKgM3 { get; set; }

    [JsonPropertyName("estimated_mass_grams")]
    public double? EstimatedMassGrams { get; set; }

    [JsonPropertyName("warnings")]
    public List<string> Warnings { get; set; } = new();

    [JsonPropertyName("assumptions")]
    public List<string> Assumptions { get; set; } = new();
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
