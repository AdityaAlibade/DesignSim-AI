using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using DesignSim.Core.Features;
using DesignSim.Core.Models;

namespace DesignSim.Plugin.Services;

public sealed record BackendHealthResult(
    bool IsConnected,
    string StatusText,
    HealthResponse? Health,
    string? ErrorMessage,
    bool IsAiProviderAvailable = true,
    bool IsDatabaseAvailable = true);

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
    string? RevisionStatus = null,
    string? CorrelationId = null);

public interface IApiClient : IDisposable
{
    string BaseUrl { get; }
    TimeSpan RequestTimeout { get; }
    TimeSpan GenerationTimeout => RequestTimeout;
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
        RequestReportAsync(request.Specification as DesignSpecification ?? new DesignSpecification(), cancellationToken);
    Task<ApiResult<PersistenceMutationResponse>> PersistHistoryAsync(HistoryCreateRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ApiResult<PersistenceMutationResponse>(false, HttpStatusCode.NotImplemented, null, null, "Not implemented", IsNotImplemented: true));
    Task<ApiResult<PersistenceMutationResponse>> ConfirmRevisionAsync(string designId, string revisionId, RevisionConfirmRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ApiResult<PersistenceMutationResponse>(false, HttpStatusCode.NotImplemented, null, null, "Not implemented", IsNotImplemented: true));
    Task<ApiResult<PersistenceMutationResponse>> RestoreRevisionAsync(string designId, string revisionId, RevisionRestoreRequest? request = null, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ApiResult<PersistenceMutationResponse>(false, HttpStatusCode.NotImplemented, null, null, "Not implemented", IsNotImplemented: true));
    Task<ApiResult<HistoryListResponse>> GetHistoryAsync(string? query = null, int limit = 25, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ApiResult<HistoryListResponse>(false, HttpStatusCode.NotImplemented, null, null, "Not implemented", IsNotImplemented: true));
    Task<ApiResult<DesignDetailResponse>> GetDesignAsync(string designId, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ApiResult<DesignDetailResponse>(false, HttpStatusCode.NotImplemented, null, null, "Not implemented", IsNotImplemented: true));

    Task<ApiResult<FeaturePlanResponseDto>> PlanFeaturesAsync(FeaturePlanRequestDto request, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ApiResult<FeaturePlanResponseDto>(false, HttpStatusCode.NotImplemented, null, null, "Not implemented", IsNotImplemented: true));

    Task<ApiResult<FeaturePlanResponseDto>> PlanFeaturesFromImageAsync(
        string imagePath,
        string? additionalPrompt = null,
        string? designId = null,
        string? operationId = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new ApiResult<FeaturePlanResponseDto>(false, HttpStatusCode.NotImplemented, null, null, "Not implemented", IsNotImplemented: true));

    Task<ApiResult<FeatureValidateResponseDto>> ValidateFeaturesAsync(FeatureDesignSpecification specification, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ApiResult<FeatureValidateResponseDto>(false, HttpStatusCode.NotImplemented, null, null, "Not implemented", IsNotImplemented: true));

    Task<ApiResult<FeaturePlanResponseDto>> ModifyFeaturesAsync(FeatureModifyRequestDto request, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ApiResult<FeaturePlanResponseDto>(false, HttpStatusCode.NotImplemented, null, null, "Not implemented", IsNotImplemented: true));

    Task<ApiResult<FeatureAnalyzeResponseDto>> AnalyzeFeaturesAsync(FeatureDesignSpecification specification, double? measuredVolumeMm3 = null, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ApiResult<FeatureAnalyzeResponseDto>(false, HttpStatusCode.NotImplemented, null, null, "Not implemented", IsNotImplemented: true));

    Task<ApiResult<PersistenceMutationResponse>> PersistFeatureHistoryAsync(FeatureHistoryCreateRequest request, CancellationToken cancellationToken = default) =>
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
    private readonly TimeSpan _healthCheckTimeout;
    private readonly int _readOnlyRetryCount;

    public string BaseUrl { get; }
    public TimeSpan RequestTimeout { get; }
    public TimeSpan GenerationTimeout { get; }

    public ApiClient(
        string? baseUrl = null,
        HttpMessageHandler? handler = null,
        TimeSpan? timeout = null,
        PluginConfiguration? configuration = null)
    {
        PluginConfiguration config = configuration ?? PluginConfiguration.Current;
        string? resolvedUrl;
        if (!string.IsNullOrWhiteSpace(baseUrl) && PluginConfiguration.TryNormalizeHttpUrl(baseUrl, out string validArgUrl))
        {
            resolvedUrl = validArgUrl;
        }
        else if (!string.IsNullOrWhiteSpace(baseUrl))
        {
            resolvedUrl = baseUrl.Trim().TrimEnd('/');
        }
        else
        {
            resolvedUrl = config.BackendUrl;
        }

        BaseUrl = resolvedUrl;
        RequestTimeout = timeout ?? config.RequestTimeout;
        GenerationTimeout = timeout ?? (config.GenerationTimeout > RequestTimeout ? config.GenerationTimeout : RequestTimeout);
        _healthCheckTimeout = config.HealthCheckTimeout;
        _readOnlyRetryCount = config.ReadOnlyRetryCount;

        _httpClient = handler is null
            ? new HttpClient()
            : new HttpClient(handler, disposeHandler: false);

        _httpClient.BaseAddress = new Uri(BaseUrl + "/");
        _httpClient.Timeout = GenerationTimeout > RequestTimeout ? GenerationTimeout : RequestTimeout;
    }

    public async Task<BackendHealthResult> CheckHealthAsync(CancellationToken cancellationToken = default)
    {
        using var healthCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        healthCts.CancelAfter(_healthCheckTimeout);

        var result = await SendCoreAsync<HealthResponse>(
            () => new HttpRequestMessage(HttpMethod.Get, "health"),
            healthCts.Token,
            cancellationToken,
            _healthCheckTimeout);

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

        bool dbAvailable = health.DatabaseConnected ?? !string.Equals(health.DatabaseStatus, "unavailable", StringComparison.OrdinalIgnoreCase);
        string dbNote = health.DatabaseConnected == true
            ? $" | DB v{health.DatabaseSchemaVersion ?? 1}"
            : string.IsNullOrWhiteSpace(health.DatabaseStatus) ? string.Empty : $" | DB {health.DatabaseStatus}";

        return new BackendHealthResult(
            IsConnected: true,
            StatusText: $"Connected (v{health.Version}, {providerNote}{dbNote})",
            Health: health,
            ErrorMessage: null,
            IsAiProviderAvailable: providerAvailable,
            IsDatabaseAvailable: dbAvailable);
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
        return SendGenerationAsync<DesignSpecification>(
            () => new HttpRequestMessage(HttpMethod.Post, "generate/text")
            {
                Content = JsonContent.Create(payload, options: JsonOptions)
            },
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

        return await SendGenerationAsync<DesignSpecification>(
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

    public Task<ApiResult<HistoryListResponse>> GetHistoryAsync(
        string? query = null,
        int limit = 25,
        CancellationToken cancellationToken = default)
    {
        int clampedLimit = Math.Clamp(limit, 1, 100);
        string path = string.IsNullOrWhiteSpace(query)
            ? $"history?limit={clampedLimit}"
            : $"history?limit={clampedLimit}&q={Uri.EscapeDataString(query.Trim())}";
        return SendAsync<HistoryListResponse>(
            () => new HttpRequestMessage(HttpMethod.Get, path),
            cancellationToken,
            cancellationToken,
            allowTransientRetry: true);
    }

    public async Task<ApiResult<DesignDetailResponse>> GetDesignAsync(
        string designId,
        CancellationToken cancellationToken = default)
    {
        ApiResult<DesignDetailResponse> res = await SendAsync<DesignDetailResponse>(
            () => new HttpRequestMessage(HttpMethod.Get, $"designs/{Uri.EscapeDataString(designId)}"),
            cancellationToken,
            cancellationToken,
            allowTransientRetry: true);

        if (res.IsSuccess && res.Data is not null && !string.IsNullOrWhiteSpace(res.RawJson))
        {
            HydrateFeatureSpecifications(res.Data, res.RawJson);
        }

        return res;
    }

    private static void HydrateFeatureSpecifications(DesignDetailResponse detail, string rawJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            JsonElement root = doc.RootElement;
            if (root.TryGetProperty("current_specification", out JsonElement curSpec) && IsFeatureGraphElement(curSpec))
            {
                detail.CurrentFeatureSpecification = curSpec.Deserialize<FeatureDesignSpecification>(JsonOptions);
            }
            if (root.TryGetProperty("revisions", out JsonElement revsEl) && revsEl.ValueKind == JsonValueKind.Array)
            {
                int idx = 0;
                foreach (JsonElement revEl in revsEl.EnumerateArray())
                {
                    if (idx >= detail.Revisions.Count) break;
                    if (revEl.TryGetProperty("specification", out JsonElement specEl) && IsFeatureGraphElement(specEl))
                    {
                        detail.Revisions[idx].FeatureSpecification = specEl.Deserialize<FeatureDesignSpecification>(JsonOptions);
                    }
                    idx++;
                }
            }
        }
        catch (JsonException)
        {
        }
    }

    private static bool IsFeatureGraphElement(JsonElement el) =>
        el.ValueKind == JsonValueKind.Object &&
        ((el.TryGetProperty("schema_version", out JsonElement sv) && sv.ValueKind == JsonValueKind.String && sv.GetString() == "2.0") ||
         (el.TryGetProperty("representation", out JsonElement rep) && rep.ValueKind == JsonValueKind.String && rep.GetString() == "feature_graph"));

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
        CancellationToken callerToken,
        bool allowTransientRetry = false)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(effectiveToken, callerToken);
        timeoutCts.CancelAfter(RequestTimeout);
        return await SendCoreAsync<T>(requestFactory, timeoutCts.Token, callerToken, RequestTimeout, allowTransientRetry);
    }

    private async Task<ApiResult<T>> SendGenerationAsync<T>(
        Func<HttpRequestMessage> requestFactory,
        CancellationToken callerToken)
    {
        using var generationCts = CancellationTokenSource.CreateLinkedTokenSource(callerToken);
        generationCts.CancelAfter(GenerationTimeout);
        return await SendCoreAsync<T>(requestFactory, generationCts.Token, callerToken, GenerationTimeout, allowTransientRetry: false);
    }

    private async Task<ApiResult<T>> SendCoreAsync<T>(
        Func<HttpRequestMessage> requestFactory,
        CancellationToken effectiveToken,
        CancellationToken callerToken,
        TimeSpan configuredTimeout,
        bool allowTransientRetry = false)
    {
        string correlationId = $"ds-{Guid.NewGuid().ToString("N")[..12]}";
        int maxAttempts = allowTransientRetry ? 1 + Math.Clamp(_readOnlyRetryCount, 0, 2) : 1;
        string lastEndpoint = string.Empty;

        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                using var request = requestFactory();
                if (!request.Headers.Contains("X-Correlation-ID"))
                {
                    request.Headers.TryAddWithoutValidation("X-Correlation-ID", correlationId);
                }

                string endpoint = request.RequestUri?.ToString() ?? string.Empty;
                lastEndpoint = endpoint;
                string method = request.Method.Method;
                using var response = await _httpClient.SendAsync(request, effectiveToken);
                string rawBody = await response.Content.ReadAsStringAsync(effectiveToken);
                sw.Stop();

                if (!response.IsSuccessStatusCode)
                {
                    if (allowTransientRetry && attempt < maxAttempts &&
                        response.StatusCode is HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout)
                    {
                        PluginLogger.Warning("HTTP", $"{method} {endpoint} returned {(int)response.StatusCode}; retrying read-only request ({attempt}/{maxAttempts}).", correlationId);
                        await Task.Delay(150, effectiveToken);
                        continue;
                    }

                    ErrorResponse? err = TryDeserialize<ErrorResponse>(rawBody);
                    string message = BuildHttpErrorMessage(response.StatusCode, err, rawBody);
                    PluginLogger.Warning("HTTP", $"{method} {endpoint} failed status={(int)response.StatusCode} ms={sw.ElapsedMilliseconds} code={err?.ErrorCode ?? "-"}", correlationId);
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
                    PluginLogger.Warning("HTTP", $"{method} {endpoint} returned empty response body.", correlationId);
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

                PluginLogger.Write(
                    PluginLogLevel.Debug,
                    "HTTP",
                    $"{method} {endpoint} ok status={(int)response.StatusCode} ms={sw.ElapsedMilliseconds} rev={(backendRev?.ToString() ?? "-")}",
                    correlationId);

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
                    RevisionStatus: hdrRevStatus,
                    CorrelationId: correlationId);
            }
            catch (OperationCanceledException) when (callerToken.IsCancellationRequested)
            {
                PluginLogger.Info("HTTP", "Request cancelled by caller.", correlationId);
                return new ApiResult<T>(
                    IsSuccess: false,
                    StatusCode: null,
                    Data: default,
                    Error: null,
                    ErrorMessage: "Request cancelled by user.",
                    IsCancelled: true,
                    CorrelationId: correlationId);
            }
            catch (OperationCanceledException)
            {
                int timeoutSeconds = Math.Max(1, (int)Math.Round(configuredTimeout.TotalSeconds));
                string targetUri = string.IsNullOrWhiteSpace(lastEndpoint) ? BaseUrl : $"{BaseUrl}/{lastEndpoint.TrimStart('/')}";
                PluginLogger.Warning("HTTP", $"Request to {targetUri} timed out after {sw.ElapsedMilliseconds} ms (limit={timeoutSeconds}s).", correlationId);
                return new ApiResult<T>(
                    IsSuccess: false,
                    StatusCode: null,
                    Data: default,
                    Error: null,
                    ErrorMessage: $"Request to {targetUri} timed out after {timeoutSeconds}s (Correlation ID: {correlationId}).",
                    IsTimeout: true,
                    CorrelationId: correlationId);
            }
            catch (HttpRequestException ex)
            {
                if (allowTransientRetry && attempt < maxAttempts)
                {
                    PluginLogger.Warning("HTTP", $"Transient transport failure ({ex.Message}); retrying read-only request ({attempt}/{maxAttempts}).", correlationId);
                    try
                    {
                        await Task.Delay(150, effectiveToken);
                        continue;
                    }
                    catch (OperationCanceledException)
                    {
                        return new ApiResult<T>(false, null, default, null, "Request cancelled by user.", IsCancelled: true);
                    }
                }

                PluginLogger.Error("HTTP", $"Connection failure to {BaseUrl}.", correlationId, ex: ex);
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
                PluginLogger.Error("HTTP", "Invalid JSON payload received from backend.", correlationId, ex: ex);
                return new ApiResult<T>(
                    IsSuccess: false,
                    StatusCode: null,
                    Data: default,
                    Error: null,
                    ErrorMessage: $"Invalid JSON received from backend: {ex.Message}");
            }
        }

        return new ApiResult<T>(false, null, default, null, "Request failed after retry exhaustion.");
    }

    public Task<ApiResult<FeaturePlanResponseDto>> PlanFeaturesAsync(
        FeaturePlanRequestDto request,
        CancellationToken cancellationToken = default) =>
        SendGenerationAsync<FeaturePlanResponseDto>(
            () => new HttpRequestMessage(HttpMethod.Post, "features/plan")
            {
                Content = JsonContent.Create(request, options: JsonOptions)
            },
            cancellationToken);

    public async Task<ApiResult<FeaturePlanResponseDto>> PlanFeaturesFromImageAsync(
        string imagePath,
        string? additionalPrompt = null,
        string? designId = null,
        string? operationId = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
        {
            return new ApiResult<FeaturePlanResponseDto>(
                IsSuccess: false,
                StatusCode: null,
                Data: null,
                Error: null,
                ErrorMessage: "Selected sketch file does not exist.");
        }

        byte[] bytes = await File.ReadAllBytesAsync(imagePath, cancellationToken);
        string ext = Path.GetExtension(imagePath).ToLowerInvariant();
        string mediaType = ext == ".png" ? "image/png" : "image/jpeg";

        return await SendGenerationAsync<FeaturePlanResponseDto>(
            () =>
            {
                var form = new MultipartFormDataContent();
                var fileContent = new ByteArrayContent(bytes);
                fileContent.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
                form.Add(fileContent, "file", Path.GetFileName(imagePath));
                if (!string.IsNullOrWhiteSpace(additionalPrompt))
                    form.Add(new StringContent(additionalPrompt.Trim()), "prompt");
                if (!string.IsNullOrWhiteSpace(designId))
                    form.Add(new StringContent(designId), "design_id");
                if (!string.IsNullOrWhiteSpace(operationId))
                    form.Add(new StringContent(operationId), "operation_id");
                return new HttpRequestMessage(HttpMethod.Post, "features/plan-image") { Content = form };
            },
            cancellationToken);
    }

    public Task<ApiResult<FeatureValidateResponseDto>> ValidateFeaturesAsync(
        FeatureDesignSpecification specification,
        CancellationToken cancellationToken = default)
    {
        var payload = new FeatureValidateRequestDto { Specification = specification };
        return SendAsync<FeatureValidateResponseDto>(
            () => new HttpRequestMessage(HttpMethod.Post, "features/validate")
            {
                Content = JsonContent.Create(payload, options: JsonOptions)
            },
            cancellationToken,
            cancellationToken);
    }

    public Task<ApiResult<FeaturePlanResponseDto>> ModifyFeaturesAsync(
        FeatureModifyRequestDto request,
        CancellationToken cancellationToken = default) =>
        SendAsync<FeaturePlanResponseDto>(
            () => new HttpRequestMessage(HttpMethod.Post, "features/modify")
            {
                Content = JsonContent.Create(request, options: JsonOptions)
            },
            cancellationToken,
            cancellationToken);

    public Task<ApiResult<FeatureAnalyzeResponseDto>> AnalyzeFeaturesAsync(
        FeatureDesignSpecification specification,
        double? measuredVolumeMm3 = null,
        CancellationToken cancellationToken = default)
    {
        var payload = new FeatureAnalyzeRequestDto
        {
            Specification = specification,
            MeasuredVolumeMm3 = measuredVolumeMm3
        };
        return SendAsync<FeatureAnalyzeResponseDto>(
            () => new HttpRequestMessage(HttpMethod.Post, "features/analyze")
            {
                Content = JsonContent.Create(payload, options: JsonOptions)
            },
            cancellationToken,
            cancellationToken);
    }

    public Task<ApiResult<PersistenceMutationResponse>> PersistFeatureHistoryAsync(
        FeatureHistoryCreateRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<PersistenceMutationResponse>(
            () => new HttpRequestMessage(HttpMethod.Post, "history")
            {
                Content = JsonContent.Create(request, options: JsonOptions)
            },
            cancellationToken,
            cancellationToken);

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
