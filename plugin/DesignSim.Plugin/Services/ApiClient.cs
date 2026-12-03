using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using DesignSim.Core.Models;

namespace DesignSim.Plugin.Services;

/// <summary>
/// Result returned by <see cref="ApiClient.CheckHealthAsync"/>.
/// </summary>
public sealed record BackendHealthResult(
    bool IsConnected,
    string StatusText,
    HealthResponse? Health,
    string? ErrorMessage);

/// <summary>
/// REST client for communicating with the local DesignSim FastAPI backend.
/// Reuses a single <see cref="HttpClient"/> instance across requests.
/// </summary>
public sealed class ApiClient : IDisposable
{
    public const string DefaultBaseUrl = "http://127.0.0.1:8000";

    private readonly HttpClient _httpClient;

    public string BaseUrl { get; }

    public ApiClient(string? baseUrl = null, HttpMessageHandler? handler = null)
    {
        var resolvedUrl = string.IsNullOrWhiteSpace(baseUrl)
            ? Environment.GetEnvironmentVariable("DESIGNSIM_BACKEND_URL") ?? DefaultBaseUrl
            : baseUrl;

        BaseUrl = resolvedUrl.TrimEnd('/');

        _httpClient = handler is null
            ? new HttpClient()
            : new HttpClient(handler, disposeHandler: false);

        _httpClient.BaseAddress = new Uri(BaseUrl + "/");
        _httpClient.Timeout = TimeSpan.FromSeconds(5);
    }

    /// <summary>
    /// Calls GET /health asynchronously without throwing on network or HTTP failures.
    /// </summary>
    public async Task<BackendHealthResult> CheckHealthAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await _httpClient.GetAsync("health", cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return new BackendHealthResult(
                    IsConnected: false,
                    StatusText: $"Error ({(int)response.StatusCode})",
                    Health: null,
                    ErrorMessage: $"Backend returned HTTP {(int)response.StatusCode} ({response.ReasonPhrase}).");
            }

            var health = await response.Content.ReadFromJsonAsync<HealthResponse>(cancellationToken: cancellationToken);
            if (health is null)
            {
                return new BackendHealthResult(
                    IsConnected: false,
                    StatusText: "Invalid Response",
                    Health: null,
                    ErrorMessage: "Backend returned an empty health payload.");
            }

            string geminiNote = health.GeminiConfigured ? "Gemini ready" : "Gemini unconfigured";
            return new BackendHealthResult(
                IsConnected: true,
                StatusText: $"Connected (v{health.Version}, {geminiNote})",
                Health: health,
                ErrorMessage: null);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new BackendHealthResult(
                IsConnected: false,
                StatusText: "Timed Out",
                Health: null,
                ErrorMessage: $"Timed out connecting to backend at {BaseUrl}.");
        }
        catch (HttpRequestException ex)
        {
            return new BackendHealthResult(
                IsConnected: false,
                StatusText: "Offline",
                Health: null,
                ErrorMessage: $"Cannot reach backend at {BaseUrl}: {ex.Message}");
        }
        catch (JsonException ex)
        {
            return new BackendHealthResult(
                IsConnected: false,
                StatusText: "Invalid JSON",
                Health: null,
                ErrorMessage: $"Malformed health response from {BaseUrl}: {ex.Message}");
        }
    }

    // Future endpoint stubs (Day 2+ integration)

    public Task<DesignSpecification?> GenerateFromTextAsync(string prompt, CancellationToken cancellationToken = default) =>
        throw new NotImplementedException("POST /generate/text integration is scheduled for Day 2.");

    public Task<DesignSpecification?> GenerateFromImageAsync(string imagePath, CancellationToken cancellationToken = default) =>
        throw new NotImplementedException("POST /generate/image integration is scheduled for Day 3.");

    public Task<DesignSpecification?> ClarifyAsync(DesignSpecification specification, Dictionary<string, string> answers, CancellationToken cancellationToken = default) =>
        throw new NotImplementedException("POST /clarify integration is scheduled for Day 3.");

    public Task<DesignSpecification?> ModifyAsync(DesignSpecification specification, string instruction, CancellationToken cancellationToken = default) =>
        throw new NotImplementedException("POST /modify integration is scheduled for Day 4.");

    public Task<string> AnalyzeAsync(DesignSpecification specification, CancellationToken cancellationToken = default) =>
        throw new NotImplementedException("POST /analyze integration is scheduled for Day 4.");

    public void Dispose()
    {
        _httpClient.Dispose();
    }
}
