namespace DesignSim.Plugin.Services;

/// <summary>
/// Manages backend connectivity state, initial health checks, and manual reconnection.
/// </summary>
public sealed class BackendConnectionService
{
    private readonly IApiClient _apiClient;

    public BackendConnectionService(IApiClient apiClient)
    {
        _apiClient = apiClient ?? throw new ArgumentNullException(nameof(apiClient));
    }

    public bool IsConnected { get; private set; }
    public bool IsAiProviderAvailable { get; private set; } = true;
    public bool IsDatabaseAvailable { get; private set; } = true;
    public string StatusText { get; private set; } = "Checking...";
    public string? LastErrorMessage { get; private set; }
    public string BaseUrl => _apiClient.BaseUrl;

    public async Task<BackendHealthResult> RefreshAsync(CancellationToken cancellationToken = default)
    {
        var result = await _apiClient.CheckHealthAsync(cancellationToken);
        IsConnected = result.IsConnected;
        IsAiProviderAvailable = result.IsAiProviderAvailable;
        IsDatabaseAvailable = result.IsDatabaseAvailable;
        StatusText = result.StatusText;
        LastErrorMessage = result.ErrorMessage;
        return result;
    }

    public void MarkDisconnected(string reason)
    {
        IsConnected = false;
        IsAiProviderAvailable = false;
        IsDatabaseAvailable = false;
        StatusText = "Offline";
        LastErrorMessage = reason;
    }
}
