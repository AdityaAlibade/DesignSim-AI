using System.Net.Http;
using System.Net.Http.Json;
using DesignSim.Core.Models;

namespace DesignSim.Core.Services;

/// <summary>
/// Lightweight REST client for communicating with the local DesignSim FastAPI backend.
/// </summary>
public sealed class BackendApiClient : IDisposable
{
    private readonly HttpClient _httpClient;

    public BackendApiClient(string? baseUrl = null)
    {
        var resolvedUrl = baseUrl
            ?? Environment.GetEnvironmentVariable("DESIGNSIM_BACKEND_URL")
            ?? "http://127.0.0.1:8000";

        _httpClient = new HttpClient
        {
            BaseAddress = new Uri(resolvedUrl.TrimEnd('/') + "/"),
            Timeout = TimeSpan.FromSeconds(15)
        };
    }

    public async Task<HealthResponse?> CheckHealthAsync(CancellationToken cancellationToken = default)
    {
        return await _httpClient.GetFromJsonAsync<HealthResponse>("health", cancellationToken);
    }

    public async Task<DesignSpecification?> GenerateFromTextAsync(string prompt, CancellationToken cancellationToken = default)
    {
        var request = new TextGenerateRequest { Prompt = prompt };
        using var response = await _httpClient.PostAsJsonAsync("generate/text", request, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<DesignSpecification>(cancellationToken: cancellationToken);
    }

    public async Task<ValidationResponse?> ValidateAsync(DesignSpecification specification, CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.PostAsJsonAsync("validate", specification, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ValidationResponse>(cancellationToken: cancellationToken);
    }

    public void Dispose()
    {
        _httpClient.Dispose();
    }
}

