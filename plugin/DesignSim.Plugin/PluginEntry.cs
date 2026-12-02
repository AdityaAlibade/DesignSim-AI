using Autodesk.AutoCAD.Runtime;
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
        doc?.Editor.WriteMessage("\n[DesignSim AI] Plugin loaded. Run DESIGNSIM for the sidebar or CREATEBOX for a 100x60x5 mm test solid.\n");
    }

    public void Terminate()
    {
        // Clean up UI resources when AutoCAD exits if needed.
    }
}

