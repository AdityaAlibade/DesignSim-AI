using Autodesk.AutoCAD.Runtime;
using DesignSim.Plugin.Services;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;

[assembly: ExtensionApplication(typeof(DesignSim.Plugin.PluginEntry))]

namespace DesignSim.Plugin;

/// <summary>
/// AutoCAD .NET plugin lifecycle entry point.
/// </summary>
public sealed class PluginEntry : IExtensionApplication
{
    public void Initialize()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        try
        {
            var config = PluginConfiguration.Current;
            PluginLogger.Info(
                "Initialize",
                $"Plugin initialized. backend={config.BackendUrl}, timeout={config.RequestTimeoutSeconds}s, log_level={config.LogLevel}, config_path={(config.LoadedFromPath ?? "defaults")}");

            foreach (string warning in config.Warnings)
            {
                PluginLogger.Warning("Config", warning);
            }

            doc?.Editor.WriteMessage("\n[DesignSim AI] Plugin loaded. Run DESIGNSIM for the sidebar or CREATEBOX for a 100x60x5 mm test solid.\n");
            if (config.Warnings.Count > 0)
            {
                doc?.Editor.WriteMessage($"\n[DesignSim AI] Configuration note: {string.Join(" ", config.Warnings)}\n");
            }
        }
        catch (System.Exception ex)
        {
            PluginLogger.Error("Initialize", "Plugin initialization encountered a controlled error.", ex: ex);
            doc?.Editor.WriteMessage($"\n[DesignSim AI] Initialization warning: {ex.Message}\n");
        }
    }

    public void Terminate()
    {
        PluginLogger.Info("Terminate", "AutoCAD shutting down; releasing DesignSim AI resources.");
        DesignSim.Plugin.Commands.PluginCommands.Cleanup();
    }
}

