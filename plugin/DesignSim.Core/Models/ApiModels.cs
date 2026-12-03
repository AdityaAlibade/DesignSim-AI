using System.Text.Json.Serialization;

namespace DesignSim.Core.Models;

public sealed class TextGenerateRequest
{
    [JsonPropertyName("prompt")]
    public string Prompt { get; set; } = string.Empty;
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
