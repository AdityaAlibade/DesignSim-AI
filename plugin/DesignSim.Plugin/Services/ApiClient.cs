using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using DesignSim.Core.Models;

namespace DesignSim.Plugin.Services;

public sealed record BackendHealthResult(
    bool IsConnected,
    string StatusText,
    HealthResponse? Health,
    string? ErrorMessage,
    bool IsAiProviderAvailable = true);

public sealed record ApiResult<T>(
    bool IsSuccess,
    HttpStatusCode? StatusCode,
    T? Data,
    ErrorResponse? Error,
    string? ErrorMessage,
    bool IsTimeout = false,
    bool IsCancelled = false,
    bool IsConnectionFailure = false,
    bool IsNotImplemented = false,
    string? RawJson = null,
    int? BackendRevision = null,
    string? DesignId = null,
    string? RevisionId = null,
    string? RevisionStatus = null);

public interface IApiClient : IDisposable
{
    string BaseUrl { get; }
    TimeSpan RequestTimeout { get; }
    Task<BackendHealthResult> CheckHealthAsync(CancellationToken cancellationToken = default);
    Task<ApiResult<DesignSpecification>> GenerateFromTextAsync(string prompt, CancellationToken cancellationToken = default);
    Task<ApiResult<DesignSpecification>> GenerateFromTextAsync(
        string prompt,
        string? designId,
        string? name,
        string? operationId,
        CancellationToken cancellationToken = default) =>
        GenerateFromTextAsync(prompt, cancellationToken);
    Task<ApiResult<ValidationResponse>> ValidateAsync(DesignSpecification specification, CancellationToken cancellationToken = default);
    Task<ApiResult<AnalysisResponse>> AnalyzeAsync(DesignSpecification specification, CancellationToken cancellationToken = default);
    Task<ApiResult<DesignSpecification>> GenerateFromImageAsync(string imagePath, string? additionalPrompt = null, CancellationToken cancellationToken = default);
    Task<ApiResult<DesignSpecification>> ClarifyAsync(DesignSpecification specification, Dictionary<string, string> answers, CancellationToken cancellationToken = default);
    Task<ApiResult<DesignSpecification>> ClarifyAsync(DesignSpecification specification, Dictionary<string, string> answers, string? originalPrompt, CancellationToken cancellationToken = default);
    Task<ApiResult<DesignSpecification>> ClarifyAsync(DesignSpecification specification, Dictionary<string, string> answers, string? originalPrompt, string? designId, int? expectedRevision, CancellationToken cancellationToken = default);
    Task<ApiResult<DesignSpecification>> ClarifyAsync(
        DesignSpecification specification,
        Dictionary<string, string> answers,
        string? originalPrompt,
        string? designId,
        int? expectedRevision,
        string? operationId,
        CancellationToken cancellationToken = default) =>
        ClarifyAsync(specification, answers, originalPrompt, designId, expectedRevision, cancellationToken);
    Task<ApiResult<DesignSpecification>> ModifyAsync(DesignSpecification specification, string instruction, CancellationToken cancellationToken = default);
    Task<ApiResult<DesignSpecification>> ModifyAsync(DesignSpecification specification, string instruction, string? designId, int? expectedRevision, CancellationToken cancellationToken = default);
    Task<ApiResult<DesignSpecification>> ModifyAsync(
        DesignSpecification specification,
        string instruction,
        string? designId,
        int? expectedRevision,
        string? operationId,
        CancellationToken cancellationToken = default) =>
        ModifyAsync(specification, instruction, designId, expectedRevision, cancellationToken);
    Task<ApiResult<string>> RequestReportAsync(DesignSpecification specification, CancellationToken cancellationToken = default);
    Task<ApiResult<string>> RequestReportAsync(ReportRequest request, CancellationToken cancellationToken = default) =>
        RequestReportAsync(request.Specification ?? new DesignSpecification(), cancellationToken);
    Task<ApiResult<PersistenceMutationResponse>> PersistHistoryAsync(HistoryCreateRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ApiResult<PersistenceMutationResponse>(false, HttpStatusCode.NotImplemented, null, null, "Not implemented", IsNotImplemented: true));
    Task<ApiResult<PersistenceMutationResponse>> ConfirmRevisionAsync(string designId, string revisionId, RevisionConfirmRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ApiResult<PersistenceMutationResponse>(false, HttpStatusCode.NotImplemented, null, null, "Not implemented", IsNotImplemented: true));
    Task<ApiResult<PersistenceMutationResponse>> RestoreRevisionAsync(string designId, string revisionId, RevisionRestoreRequest? request = null, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ApiResult<PersistenceMutationResponse>(false, HttpStatusCode.NotImplemented, null, null, "Not implemented", IsNotImplemented: true));
}

/// <summary>
/// Asynchronous REST client for the DesignSim FastAPI backend.
/// Reuses a single <see cref="HttpClient"/> instance and surfaces structured errors cleanly.
/// </summary>
public sealed class ApiClient : IApiClient
{
    public const string DefaultBaseUrl = "http://127.0.0.1:8000";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _httpClient;

    public string BaseUrl { get; }
    public TimeSpan RequestTimeout { get; }

    public ApiClient(
        string? baseUrl = null,
        HttpMessageHandler? handler = null,
        TimeSpan? timeout = null)
    {
        var resolvedUrl = string.IsNullOrWhiteSpace(baseUrl)
            ? Environment.GetEnvironmentVariable("DESIGNSIM_BACKEND_URL") ?? DefaultBaseUrl
            : baseUrl;

        BaseUrl = resolvedUrl.TrimEnd('/');
        RequestTimeout = timeout ?? TimeSpan.FromSeconds(60);

        _httpClient = handler is null
            ? new HttpClient()
            : new HttpClient(handler, disposeHandler: false);

        _httpClient.BaseAddress = new Uri(BaseUrl + "/");
        _httpClient.Timeout = RequestTimeout;
    }

    public async Task<BackendHealthResult> CheckHealthAsync(CancellationToken cancellationToken = default)
    {
        using var healthCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        healthCts.CancelAfter(TimeSpan.FromSeconds(5));

        var result = await SendAsync<HealthResponse>(
            () => new HttpRequestMessage(HttpMethod.Get, "health"),
            healthCts.Token,
            cancellationToken);

        if (!result.IsSuccess || result.Data is null)
        {
            string statusText = result.IsTimeout
                ? "Timed Out"
                : result.IsConnectionFailure
                    ? "Offline"
                    : result.StatusCode.HasValue
                        ? $"Error ({(int)result.StatusCode.Value})"
                        : "Unavailable";

            return new BackendHealthResult(
                IsConnected: false,
                StatusText: statusText,
                Health: null,
                ErrorMessage: result.ErrorMessage);
        }

        var health = result.Data;
        bool providerAvailable = health.ProviderAvailable ?? health.ProviderReady ??
            (string.Equals(health.AiProvider, "ollama", StringComparison.OrdinalIgnoreCase)
                ? health.OllamaConfigured
                : string.Equals(health.AiProvider, "gemini", StringComparison.OrdinalIgnoreCase)
                    ? (health.GeminiConfigured && health.GeminiModelConfigured)
                    : true);

        string providerNote = string.IsNullOrWhiteSpace(health.AiProvider)
            ? (health.GeminiConfigured ? "Gemini ready" : "AI unconfigured")
            : providerAvailable
                ? $"provider: {health.AiProvider}" + (string.IsNullOrWhiteSpace(health.ConfiguredModel) ? "" : $" ({health.ConfiguredModel})")
                : $"provider: {health.AiProvider} unavailable" + (string.IsNullOrWhiteSpace(health.ProviderStatus) ? "" : $" [{health.ProviderStatus}]");

        string dbNote = health.DatabaseConnected == true
            ? $" | DB v{health.DatabaseSchemaVersion ?? 1}"
            : string.IsNullOrWhiteSpace(health.DatabaseStatus) ? string.Empty : $" | DB {health.DatabaseStatus}";

        return new BackendHealthResult(
            IsConnected: true,
            StatusText: $"Connected (v{health.Version}, {providerNote}{dbNote})",
            Health: health,
            ErrorMessage: null,
            IsAiProviderAvailable: providerAvailable);
    }

    public Task<ApiResult<DesignSpecification>> GenerateFromTextAsync(
        string prompt,
        CancellationToken cancellationToken = default) =>
        GenerateFromTextAsync(prompt, designId: null, name: null, operationId: null, cancellationToken);

    public Task<ApiResult<DesignSpecification>> GenerateFromTextAsync(
        string prompt,
        string? designId,
        string? name,
        string? operationId,
        CancellationToken cancellationToken = default)
    {
        var payload = new TextGenerationRequest
        {
            Prompt = prompt,
            DesignId = string.IsNullOrWhiteSpace(designId) ? null : designId.Trim(),
            Name = string.IsNullOrWhiteSpace(name) ? null : name.Trim(),
            OperationId = string.IsNullOrWhiteSpace(operationId) ? null : operationId.Trim()
        };
        return SendAsync<DesignSpecification>(
            () => new HttpRequestMessage(HttpMethod.Post, "generate/text")
            {
                Content = JsonContent.Create(payload, options: JsonOptions)
            },
            cancellationToken,
            cancellationToken);
    }

    public Task<ApiResult<ValidationResponse>> ValidateAsync(
        DesignSpecification specification,
        CancellationToken cancellationToken = default)
    {
        return SendAsync<ValidationResponse>(
            () => new HttpRequestMessage(HttpMethod.Post, "validate")
            {
                Content = JsonContent.Create(specification, options: JsonOptions)
            },
            cancellationToken,
            cancellationToken);
    }

    public Task<ApiResult<AnalysisResponse>> AnalyzeAsync(
        DesignSpecification specification,
        CancellationToken cancellationToken = default)
    {
        var payload = new AnalysisRequest { Specification = specification };
        return SendAsync<AnalysisResponse>(
            () => new HttpRequestMessage(HttpMethod.Post, "analyze")
            {
                Content = JsonContent.Create(payload, options: JsonOptions)
            },
            cancellationToken,
            cancellationToken);
    }

    public async Task<ApiResult<DesignSpecification>> GenerateFromImageAsync(
        string imagePath,
        string? additionalPrompt = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
        {
            return new ApiResult<DesignSpecification>(
                IsSuccess: false,
                StatusCode: null,
                Data: null,
                Error: null,
                ErrorMessage: "Selected sketch file does not exist.");
        }

        byte[] bytes = await File.ReadAllBytesAsync(imagePath, cancellationToken);
        string ext = Path.GetExtension(imagePath).ToLowerInvariant();
        string mediaType = ext == ".png" ? "image/png" : "image/jpeg";

        return await SendAsync<DesignSpecification>(
            () =>
            {
                var form = new MultipartFormDataContent();
                var fileContent = new ByteArrayContent(bytes);
                fileContent.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
                form.Add(fileContent, "file", Path.GetFileName(imagePath));

                if (!string.IsNullOrWhiteSpace(additionalPrompt))
                {
                    form.Add(new StringContent(additionalPrompt.Trim()), "prompt");
                }

                return new HttpRequestMessage(HttpMethod.Post, "generate/image") { Content = form };
            },
            cancellationToken,
            cancellationToken);
    }

    public Task<ApiResult<DesignSpecification>> ClarifyAsync(
        DesignSpecification specification,
        Dictionary<string, string> answers,
        CancellationToken cancellationToken = default) =>
        ClarifyAsync(specification, answers, originalPrompt: null, cancellationToken);

    public Task<ApiResult<DesignSpecification>> ClarifyAsync(
        DesignSpecification specification,
        Dictionary<string, string> answers,
        string? originalPrompt,
        CancellationToken cancellationToken = default) =>
        ClarifyAsync(specification, answers, originalPrompt, designId: null, expectedRevision: null, cancellationToken);

    public Task<ApiResult<DesignSpecification>> ClarifyAsync(
        DesignSpecification specification,
        Dictionary<string, string> answers,
        string? originalPrompt,
        string? designId,
        int? expectedRevision,
        CancellationToken cancellationToken = default) =>
        ClarifyAsync(specification, answers, originalPrompt, designId, expectedRevision, operationId: null, cancellationToken);

    public Task<ApiResult<DesignSpecification>> ClarifyAsync(
        DesignSpecification specification,
        Dictionary<string, string> answers,
        string? originalPrompt,
        string? designId,
        int? expectedRevision,
        string? operationId,
        CancellationToken cancellationToken = default)
    {
        var payload = new ClarificationRequest
        {
            Specification = specification,
            Answers = answers,
            OriginalPrompt = string.IsNullOrWhiteSpace(originalPrompt) ? null : originalPrompt.Trim(),
            DesignId = string.IsNullOrWhiteSpace(designId) ? null : designId.Trim(),
            ExpectedRevision = expectedRevision,
            OperationId = string.IsNullOrWhiteSpace(operationId) ? null : operationId.Trim()
        };
        return SendAsync<DesignSpecification>(
            () => new HttpRequestMessage(HttpMethod.Post, "clarify")
            {
                Content = JsonContent.Create(payload, options: JsonOptions)
            },
            cancellationToken,
            cancellationToken);
    }

    public Task<ApiResult<DesignSpecification>> ModifyAsync(
        DesignSpecification specification,
        string instruction,
        CancellationToken cancellationToken = default) =>
        ModifyAsync(specification, instruction, designId: null, expectedRevision: null, operationId: null, cancellationToken);

    public Task<ApiResult<DesignSpecification>> ModifyAsync(
        DesignSpecification specification,
        string instruction,
        string? designId,
        int? expectedRevision,
        CancellationToken cancellationToken = default) =>
        ModifyAsync(specification, instruction, designId, expectedRevision, operationId: null, cancellationToken);

    public Task<ApiResult<DesignSpecification>> ModifyAsync(
        DesignSpecification specification,
        string instruction,
        string? designId,
        int? expectedRevision,
        string? operationId,
        CancellationToken cancellationToken = default)
    {
        var payload = new ModificationRequest
        {
            Specification = specification,
            Instruction = instruction,
            DesignId = string.IsNullOrWhiteSpace(designId) ? null : designId.Trim(),
            ExpectedRevision = expectedRevision,
            OperationId = string.IsNullOrWhiteSpace(operationId) ? null : operationId.Trim()
        };
        return SendAsync<DesignSpecification>(
            () => new HttpRequestMessage(HttpMethod.Post, "modify")
            {
                Content = JsonContent.Create(payload, options: JsonOptions)
            },
            cancellationToken,
            cancellationToken);
    }

    public Task<ApiResult<PersistenceMutationResponse>> PersistHistoryAsync(
        HistoryCreateRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<PersistenceMutationResponse>(
            () => new HttpRequestMessage(HttpMethod.Post, "history")
            {
                Content = JsonContent.Create(request, options: JsonOptions)
            },
            cancellationToken,
            cancellationToken);

    public Task<ApiResult<PersistenceMutationResponse>> ConfirmRevisionAsync(
        string designId,
        string revisionId,
        RevisionConfirmRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<PersistenceMutationResponse>(
            () => new HttpRequestMessage(HttpMethod.Post, $"designs/{Uri.EscapeDataString(designId)}/revisions/{Uri.EscapeDataString(revisionId)}/confirm")
            {
                Content = JsonContent.Create(request, options: JsonOptions)
            },
            cancellationToken,
            cancellationToken);

    public Task<ApiResult<PersistenceMutationResponse>> RestoreRevisionAsync(
        string designId,
        string revisionId,
        RevisionRestoreRequest? request = null,
        CancellationToken cancellationToken = default) =>
        SendAsync<PersistenceMutationResponse>(
            () => new HttpRequestMessage(HttpMethod.Post, $"designs/{Uri.EscapeDataString(designId)}/revisions/{Uri.EscapeDataString(revisionId)}/restore")
            {
                Content = JsonContent.Create(request ?? new RevisionRestoreRequest(), options: JsonOptions)
            },
            cancellationToken,
            cancellationToken);

    public Task<ApiResult<string>> RequestReportAsync(
        DesignSpecification specification,
        CancellationToken cancellationToken = default) =>
        RequestReportAsync(new ReportRequest { Specification = specification }, cancellationToken);

    public async Task<ApiResult<string>> RequestReportAsync(
        ReportRequest payload,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "report")
            {
                Content = JsonContent.Create(payload, options: JsonOptions)
            };
            using var response = await _httpClient.SendAsync(request, cancellationToken);
            string rawBody = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                ErrorResponse? err = TryDeserialize<ErrorResponse>(rawBody);
                return new ApiResult<string>(
                    IsSuccess: false,
                    StatusCode: response.StatusCode,
                    Data: null,
                    Error: err,
                    ErrorMessage: BuildHttpErrorMessage(response.StatusCode, err, rawBody),
                    IsNotImplemented: response.StatusCode == HttpStatusCode.NotImplemented,
                    RawJson: rawBody);
            }

            return new ApiResult<string>(
                IsSuccess: true,
                StatusCode: response.StatusCode,
                Data: rawBody,
                Error: null,
                ErrorMessage: null,
                RawJson: rawBody);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new ApiResult<string>(false, null, null, null, "Report request cancelled.", IsCancelled: true);
        }
        catch (OperationCanceledException)
        {
            return new ApiResult<string>(false, null, null, null, $"Report request to {BaseUrl} timed out.", IsTimeout: true);
        }
        catch (HttpRequestException ex)
        {
            return new ApiResult<string>(false, null, null, null, $"Cannot reach backend at {BaseUrl}: {ex.Message}", IsConnectionFailure: true);
        }
    }

    private async Task<ApiResult<T>> SendAsync<T>(
        Func<HttpRequestMessage> requestFactory,
        CancellationToken effectiveToken,
        CancellationToken callerToken)
    {
        try
        {
            using var request = requestFactory();
            using var response = await _httpClient.SendAsync(request, effectiveToken);
            string rawBody = await response.Content.ReadAsStringAsync(effectiveToken);

            if (!response.IsSuccessStatusCode)
            {
                ErrorResponse? err = TryDeserialize<ErrorResponse>(rawBody);
                string message = BuildHttpErrorMessage(response.StatusCode, err, rawBody);
                return new ApiResult<T>(
                    IsSuccess: false,
                    StatusCode: response.StatusCode,
                    Data: default,
                    Error: err,
                    ErrorMessage: message,
                    IsNotImplemented: response.StatusCode == HttpStatusCode.NotImplemented,
                    RawJson: rawBody);
            }

            if (string.IsNullOrWhiteSpace(rawBody))
            {
                return new ApiResult<T>(
                    IsSuccess: false,
                    StatusCode: response.StatusCode,
                    Data: default,
                    Error: null,
                    ErrorMessage: "Backend returned an empty response body.");
            }

            T? data = JsonSerializer.Deserialize<T>(rawBody, JsonOptions);
            if (data is null)
            {
                return new ApiResult<T>(
                    IsSuccess: false,
                    StatusCode: response.StatusCode,
                    Data: default,
                    Error: null,
                    ErrorMessage: "Backend returned null JSON payload.",
                    RawJson: rawBody);
            }

            int? backendRev = null;
            if (response.Headers.TryGetValues("X-Design-Revision", out var revValues) &&
                int.TryParse(revValues.FirstOrDefault(), out int parsedRev))
            {
                backendRev = parsedRev;
            }

            string? hdrDesignId = response.Headers.TryGetValues("X-Design-Id", out var didVals) ? didVals.FirstOrDefault() : null;
            string? hdrRevisionId = response.Headers.TryGetValues("X-Revision-Id", out var ridVals) ? ridVals.FirstOrDefault() : null;
            string? hdrRevStatus = response.Headers.TryGetValues("X-Revision-Status", out var rstVals) ? rstVals.FirstOrDefault() : null;

            return new ApiResult<T>(
                IsSuccess: true,
                StatusCode: response.StatusCode,
                Data: data,
                Error: null,
                ErrorMessage: null,
                RawJson: rawBody,
                BackendRevision: backendRev,
                DesignId: hdrDesignId,
                RevisionId: hdrRevisionId,
                RevisionStatus: hdrRevStatus);
        }
        catch (OperationCanceledException) when (callerToken.IsCancellationRequested)
        {
            return new ApiResult<T>(
                IsSuccess: false,
                StatusCode: null,
                Data: default,
                Error: null,
                ErrorMessage: "Request cancelled by user.",
                IsCancelled: true);
        }
        catch (OperationCanceledException)
        {
            return new ApiResult<T>(
                IsSuccess: false,
                StatusCode: null,
                Data: default,
                Error: null,
                ErrorMessage: $"Request to {BaseUrl} timed out.",
                IsTimeout: true);
        }
        catch (HttpRequestException ex)
        {
            return new ApiResult<T>(
                IsSuccess: false,
                StatusCode: null,
                Data: default,
                Error: null,
                ErrorMessage: $"Cannot reach backend at {BaseUrl}: {ex.Message}",
                IsConnectionFailure: true);
        }
        catch (JsonException ex)
        {
            return new ApiResult<T>(
                IsSuccess: false,
                StatusCode: null,
                Data: default,
                Error: null,
                ErrorMessage: $"Invalid JSON received from backend: {ex.Message}");
        }
    }

    private static T? TryDeserialize<T>(string json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string BuildHttpErrorMessage(
        HttpStatusCode statusCode,
        ErrorResponse? err,
        string rawBody)
    {
        if (err is not null && !string.IsNullOrWhiteSpace(err.Message))
        {
            var cleanDetails = err.Details
                .Select(SanitizeSingleLineDetail)
                .Where(d => !string.IsNullOrWhiteSpace(d))
                .Take(3)
                .ToList();
            string details = cleanDetails.Count > 0 ? $" ({string.Join("; ", cleanDetails)})" : string.Empty;
            return $"{SanitizeSingleLineDetail(err.Message)}{details}";
        }

        if (!string.IsNullOrWhiteSpace(rawBody))
        {
            try
            {
                using var doc = JsonDocument.Parse(rawBody);
                if (doc.RootElement.TryGetProperty("detail", out var detailProp))
                {
                    return $"HTTP {(int)statusCode}: {detailProp}";
                }
            }
            catch (JsonException)
            {
                // Ignore non-JSON body.
            }
        }

        return statusCode switch
        {
            HttpStatusCode.BadRequest => "HTTP 400: Bad request sent to backend.",
            HttpStatusCode.Conflict => "HTTP 409: Revision conflict — design state changed since this request started.",
            HttpStatusCode.UnprocessableEntity => "HTTP 422: Request failed backend validation.",
            HttpStatusCode.InternalServerError => "HTTP 500: Backend internal server error.",
            HttpStatusCode.NotImplemented => "HTTP 501: Endpoint is not implemented yet.",
            HttpStatusCode.BadGateway => "HTTP 502: AI provider returned an invalid response.",
            HttpStatusCode.ServiceUnavailable => "HTTP 503: Configured AI service is currently unavailable.",
            HttpStatusCode.GatewayTimeout => "HTTP 504: AI service request timed out.",
            _ => $"HTTP {(int)statusCode}: Backend request failed."
        };
    }

    private static string SanitizeSingleLineDetail(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        if (raw.Contains("validation errors for DesignSpecification", StringComparison.OrdinalIgnoreCase) ||
            raw.Contains("Traceback (most recent call last)", StringComparison.OrdinalIgnoreCase))
        {
            return "Interpretation output failed schema contract validation.";
        }

        string firstLine = raw.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim()
            ?? string.Empty;
        return firstLine.Length <= 220 ? firstLine : firstLine[..217] + "...";
    }

    public void Dispose()
    {
        _httpClient.Dispose();
    }
}
