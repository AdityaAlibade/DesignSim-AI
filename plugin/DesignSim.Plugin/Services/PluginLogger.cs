using System.IO;
using System.Reflection;

namespace DesignSim.Plugin.Services;

/// <summary>
/// Thread-safe, bounded rolling file logger for DesignSim.Plugin.
/// Logs operational telemetry without secrets, auth tokens, full images, or raw prompts by default.
/// </summary>
public static class PluginLogger
{
    public const long MaxLogFileBytes = 1024L * 1024L; // 1 MB rotation cap prevents unbounded growth.
    public const string LogFileName = "designsim-plugin.log";

    private static readonly object LogLock = new();
    private static readonly string PluginVersion = ResolvePluginVersion();

    private static string ResolvePluginVersion()
    {
        try
        {
            return typeof(PluginLogger).Assembly.GetName().Version?.ToString() ?? "1.0.0";
        }
        catch
        {
            return "1.0.0";
        }
    }

    private static string? _customLogDirectory;
    private static PluginLogLevel? _overrideLevel;

    public static string CurrentLogFilePath
    {
        get
        {
            string dir = _customLogDirectory ?? PluginConfiguration.Current.LogDirectoryPath;
            return Path.Combine(dir, LogFileName);
        }
    }

    public static void ConfigureForTesting(string? logDirectory, PluginLogLevel? minLevel = null)
    {
        lock (LogLock)
        {
            _customLogDirectory = logDirectory;
            _overrideLevel = minLevel;
        }
    }

    public static void Info(string category, string message, string? correlationId = null, string? operationId = null) =>
        Write(PluginLogLevel.Info, category, message, correlationId, operationId);

    public static void Warning(string category, string message, string? correlationId = null, string? operationId = null) =>
        Write(PluginLogLevel.Warning, category, message, correlationId, operationId);

    public static void Error(string category, string message, string? correlationId = null, string? operationId = null, Exception? ex = null)
    {
        string detail = ex is null ? message : $"{message} | ex={ex.GetType().Name}: {SanitizeText(ex.Message)}";
        Write(PluginLogLevel.Error, category, detail, correlationId, operationId);
    }

    public static void Write(
        PluginLogLevel level,
        string category,
        string message,
        string? correlationId = null,
        string? operationId = null)
    {
        try
        {
            PluginLogLevel minLevel = _overrideLevel ?? PluginConfiguration.Current.LogLevel;
            if (level < minLevel)
            {
                return;
            }

            string safeCat = string.IsNullOrWhiteSpace(category) ? "Plugin" : category.Trim();
            string safeMsg = SanitizeText(message);
            string corrToken = string.IsNullOrWhiteSpace(correlationId) ? "-" : correlationId.Trim();
            string opToken = string.IsNullOrWhiteSpace(operationId) ? "-" : operationId.Trim();
            string line = $"{DateTimeOffset.UtcNow:yyyy-MM-ddTHH:mm:ss.fffZ} [{level.ToString().ToUpperInvariant()}] [v{PluginVersion}] [{safeCat}] [corr={corrToken}] [op={opToken}] {safeMsg}";

            lock (LogLock)
            {
                string logPath = CurrentLogFilePath;
                string? dir = Path.GetDirectoryName(logPath);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                RotateIfOversized(logPath);
                File.AppendAllText(logPath, line + Environment.NewLine);
            }
        }
        catch
        {
            // Logging failure must never crash AutoCAD or block plugin execution.
        }
    }

    private static void RotateIfOversized(string logPath)
    {
        if (!File.Exists(logPath))
        {
            return;
        }

        var info = new FileInfo(logPath);
        if (info.Length < MaxLogFileBytes)
        {
            return;
        }

        string archivePath = logPath + ".1";
        if (File.Exists(archivePath))
        {
            File.Delete(archivePath);
        }

        File.Move(logPath, archivePath);
    }

    private static string SanitizeText(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        string singleLine = raw.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return singleLine.Length <= 400 ? singleLine : singleLine[..397] + "...";
    }
}
