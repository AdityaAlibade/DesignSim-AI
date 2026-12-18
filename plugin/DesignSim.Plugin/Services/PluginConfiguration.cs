using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DesignSim.Plugin.Services;

public enum PluginLogLevel
{
    Debug = 0,
    Info = 1,
    Warning = 2,
    Error = 3
}

public sealed record PluginConfigurationData(
    [property: JsonPropertyName("backend_url")] string? BackendUrl = null,
    [property: JsonPropertyName("request_timeout_seconds")] int? RequestTimeoutSeconds = null,
    [property: JsonPropertyName("generation_timeout_seconds")] int? GenerationTimeoutSeconds = null,
    [property: JsonPropertyName("health_check_timeout_seconds")] int? HealthCheckTimeoutSeconds = null,
    [property: JsonPropertyName("readonly_retry_count")] int? ReadOnlyRetryCount = null,
    [property: JsonPropertyName("log_level")] string? LogLevel = null);

/// <summary>
/// Portable configuration loader for DesignSim.Plugin with safe validation and non-crashing fallbacks.
/// </summary>
public sealed class PluginConfiguration
{
    public const string DefaultBackendUrl = "http://127.0.0.1:8000";
    public const int DefaultRequestTimeoutSeconds = 60;
    public const int DefaultGenerationTimeoutSeconds = 240;
    public const int DefaultHealthCheckTimeoutSeconds = 5;
    public const int DefaultReadOnlyRetryCount = 1;
    public const string ConfigFileName = "DesignSim.Plugin.config.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private static PluginConfiguration? _current;
    private static readonly object SyncLock = new();

    public string BackendUrl { get; }
    public int RequestTimeoutSeconds { get; }
    public int GenerationTimeoutSeconds { get; }
    public int HealthCheckTimeoutSeconds { get; }
    public int ReadOnlyRetryCount { get; }
    public PluginLogLevel LogLevel { get; }
    public string? LoadedFromPath { get; }
    public string LogDirectoryPath { get; }
    public IReadOnlyList<string> Warnings { get; }

    public TimeSpan RequestTimeout => TimeSpan.FromSeconds(RequestTimeoutSeconds);
    public TimeSpan GenerationTimeout => TimeSpan.FromSeconds(GenerationTimeoutSeconds);
    public TimeSpan HealthCheckTimeout => TimeSpan.FromSeconds(HealthCheckTimeoutSeconds);

    private PluginConfiguration(
        string backendUrl,
        int requestTimeoutSeconds,
        int generationTimeoutSeconds,
        int healthCheckTimeoutSeconds,
        int readOnlyRetryCount,
        PluginLogLevel logLevel,
        string? loadedFromPath,
        string logDirectoryPath,
        IReadOnlyList<string> warnings)
    {
        BackendUrl = backendUrl;
        RequestTimeoutSeconds = requestTimeoutSeconds;
        GenerationTimeoutSeconds = generationTimeoutSeconds;
        HealthCheckTimeoutSeconds = healthCheckTimeoutSeconds;
        ReadOnlyRetryCount = readOnlyRetryCount;
        LogLevel = logLevel;
        LoadedFromPath = loadedFromPath;
        LogDirectoryPath = logDirectoryPath;
        Warnings = warnings;
    }

    public static PluginConfiguration Current
    {
        get
        {
            if (_current is null)
            {
                lock (SyncLock)
                {
                    _current ??= Load();
                }
            }

            return _current;
        }
    }

    public static PluginConfiguration Reload(string? explicitConfigPath = null, string? explicitLogDirectory = null)
    {
        lock (SyncLock)
        {
            _current = Load(explicitConfigPath, explicitLogDirectory);
            return _current;
        }
    }

    public static PluginConfiguration Load(
        string? explicitConfigPath = null,
        string? explicitLogDirectory = null,
        string? environmentUrlOverride = null)
    {
        var warnings = new List<string>();
        string backendUrl = DefaultBackendUrl;
        int requestTimeout = DefaultRequestTimeoutSeconds;
        int generationTimeout = DefaultGenerationTimeoutSeconds;
        int healthTimeout = DefaultHealthCheckTimeoutSeconds;
        int retryCount = DefaultReadOnlyRetryCount;
        PluginLogLevel logLevel = PluginLogLevel.Info;
        string? resolvedConfigPath = ResolveConfigFilePath(explicitConfigPath, warnings);

        if (!string.IsNullOrWhiteSpace(resolvedConfigPath) && File.Exists(resolvedConfigPath))
        {
            try
            {
                string rawJson = File.ReadAllText(resolvedConfigPath);
                PluginConfigurationData? parsed = JsonSerializer.Deserialize<PluginConfigurationData>(rawJson, JsonOptions);
                if (parsed is null)
                {
                    warnings.Add($"Configuration file '{Path.GetFileName(resolvedConfigPath)}' was empty; using safe defaults.");
                }
                else
                {
                    if (!string.IsNullOrWhiteSpace(parsed.BackendUrl))
                    {
                        if (TryNormalizeHttpUrl(parsed.BackendUrl, out string validUrl))
                        {
                            backendUrl = validUrl;
                        }
                        else
                        {
                            warnings.Add($"Invalid backend_url '{parsed.BackendUrl}' in configuration; reverted to default '{DefaultBackendUrl}'.");
                        }
                    }

                    if (parsed.RequestTimeoutSeconds.HasValue)
                    {
                        if (parsed.RequestTimeoutSeconds.Value is >= 5 and <= 300)
                        {
                            requestTimeout = parsed.RequestTimeoutSeconds.Value;
                        }
                        else
                        {
                            warnings.Add($"Invalid request_timeout_seconds '{parsed.RequestTimeoutSeconds.Value}' (must be 5..300); reverted to {DefaultRequestTimeoutSeconds}s.");
                        }
                    }

                    if (parsed.GenerationTimeoutSeconds.HasValue)
                    {
                        if (parsed.GenerationTimeoutSeconds.Value is >= 30 and <= 600)
                        {
                            generationTimeout = parsed.GenerationTimeoutSeconds.Value;
                        }
                        else
                        {
                            warnings.Add($"Invalid generation_timeout_seconds '{parsed.GenerationTimeoutSeconds.Value}' (must be 30..600); reverted to {DefaultGenerationTimeoutSeconds}s.");
                        }
                    }

                    if (parsed.HealthCheckTimeoutSeconds.HasValue)
                    {
                        if (parsed.HealthCheckTimeoutSeconds.Value is >= 1 and <= 30)
                        {
                            healthTimeout = parsed.HealthCheckTimeoutSeconds.Value;
                        }
                        else
                        {
                            warnings.Add($"Invalid health_check_timeout_seconds '{parsed.HealthCheckTimeoutSeconds.Value}' (must be 1..30); reverted to {DefaultHealthCheckTimeoutSeconds}s.");
                        }
                    }

                    if (parsed.ReadOnlyRetryCount.HasValue)
                    {
                        if (parsed.ReadOnlyRetryCount.Value is >= 0 and <= 2)
                        {
                            retryCount = parsed.ReadOnlyRetryCount.Value;
                        }
                        else
                        {
                            warnings.Add($"Invalid readonly_retry_count '{parsed.ReadOnlyRetryCount.Value}' (must be 0..2); reverted to {DefaultReadOnlyRetryCount}.");
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(parsed.LogLevel))
                    {
                        if (Enum.TryParse<PluginLogLevel>(parsed.LogLevel.Trim(), ignoreCase: true, out PluginLogLevel parsedLevel) &&
                            Enum.IsDefined(typeof(PluginLogLevel), parsedLevel))
                        {
                            logLevel = parsedLevel;
                        }
                        else
                        {
                            warnings.Add($"Unsupported log_level '{parsed.LogLevel}'; reverted to Info.");
                        }
                    }
                }
            }
            catch (JsonException ex)
            {
                warnings.Add($"Malformed JSON in configuration '{Path.GetFileName(resolvedConfigPath)}': {ex.Message}. Using safe defaults.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                warnings.Add($"Could not read configuration '{Path.GetFileName(resolvedConfigPath)}': {ex.Message}. Using safe defaults.");
            }
        }

        string? envUrl = environmentUrlOverride ?? Environment.GetEnvironmentVariable("DESIGNSIM_BACKEND_URL");
        if (!string.IsNullOrWhiteSpace(envUrl))
        {
            if (TryNormalizeHttpUrl(envUrl, out string validEnvUrl))
            {
                backendUrl = validEnvUrl;
            }
            else
            {
                warnings.Add($"Invalid DESIGNSIM_BACKEND_URL environment variable '{envUrl}'; ignored.");
            }
        }

        string? envGenTimeout = Environment.GetEnvironmentVariable("DESIGNSIM_GENERATION_TIMEOUT_SECONDS");
        if (!string.IsNullOrWhiteSpace(envGenTimeout) && int.TryParse(envGenTimeout.Trim(), out int parsedGenTimeout) && parsedGenTimeout is >= 30 and <= 600)
        {
            generationTimeout = parsedGenTimeout;
        }

        string logDir = ResolveWritableLogDirectory(explicitLogDirectory);
        return new PluginConfiguration(
            backendUrl,
            requestTimeout,
            generationTimeout,
            healthTimeout,
            retryCount,
            logLevel,
            resolvedConfigPath is not null && File.Exists(resolvedConfigPath) ? resolvedConfigPath : null,
            logDir,
            warnings);
    }

    public static bool TryNormalizeHttpUrl(string? rawUrl, out string normalizedUrl)
    {
        normalizedUrl = string.Empty;
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return false;
        }

        string candidate = rawUrl.Trim().TrimEnd('/');
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out Uri? uri))
        {
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        normalizedUrl = candidate;
        return true;
    }

    private static string? ResolveConfigFilePath(string? explicitPath, List<string> warnings)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            return explicitPath;
        }

        string? envConfigPath = Environment.GetEnvironmentVariable("DESIGNSIM_PLUGIN_CONFIG");
        if (!string.IsNullOrWhiteSpace(envConfigPath))
        {
            if (File.Exists(envConfigPath))
            {
                return envConfigPath;
            }

            warnings.Add($"DESIGNSIM_PLUGIN_CONFIG pointed to missing file '{envConfigPath}'; falling back to assembly folder.");
        }

        string assemblyDir = Path.GetDirectoryName(typeof(PluginConfiguration).Assembly.Location) ?? AppContext.BaseDirectory;
        return Path.Combine(assemblyDir, ConfigFileName);
    }

    private static string ResolveWritableLogDirectory(string? explicitDirectory)
    {
        if (!string.IsNullOrWhiteSpace(explicitDirectory))
        {
            return explicitDirectory;
        }

        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            return Path.Combine(localAppData, "DesignSimAI", "logs");
        }

        return Path.Combine(Path.GetTempPath(), "DesignSimAI", "logs");
    }
}
