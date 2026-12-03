using System.Drawing;
using Autodesk.AutoCAD.Runtime;
using Autodesk.AutoCAD.Windows;
using DesignSim.CadEngine;
using DesignSim.Plugin.Views;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;

[assembly: CommandClass(typeof(DesignSim.Plugin.Commands.PluginCommands))]

namespace DesignSim.Plugin.Commands;

/// <summary>
/// AutoCAD commands exposed by the DesignSim AI plugin.
/// </summary>
public sealed class PluginCommands
{
    private static PaletteSet? _paletteSet;
    private static readonly Guid PaletteGuid = new("D3B8B2E0-9C64-4B9E-8F1B-2E5A3A6C9101");

    /// <summary>
    /// Initializes and opens (or reopens) the dockable DesignSim AI WPF sidebar.
    /// </summary>
    [CommandMethod("DESIGNSIM")]
    public void OpenDesignSimSidebar()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;

        try
        {
            if (_paletteSet is null)
            {
                _paletteSet = new PaletteSet("DesignSim AI", PaletteGuid)
                {
                    Style = PaletteSetStyles.ShowAutoHideButton
                            | PaletteSetStyles.ShowCloseButton
                            | PaletteSetStyles.Snappable,
                    MinimumSize = new Size(300, 450),
                    Size = new Size(350, 600),
                    DockEnabled = DockSides.Left | DockSides.Right
                };

                var paletteView = new MainPalette();
                _paletteSet.AddVisual("DesignSim AI", paletteView);
            }

            _paletteSet.Visible = true;
            doc?.Editor.WriteMessage("\n[DesignSim AI] DesignSim AI sidebar initialized and visible.\n");
        }
        catch (System.Exception ex)
        {
            doc?.Editor.WriteMessage($"\n[DesignSim AI] Failed to open sidebar: {ex.Message}\n");
        }
    }

    /// <summary>
    /// Creates a native AutoCAD 3D solid box measuring 100 x 60 x 5 mm.
    /// </summary>
    [CommandMethod("CREATEBOX")]
    public void CreateDefaultBox()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null)
        {
            return;
        }

        try
        {
            var cadEngine = new CadEngineService();
            var solidId = cadEngine.CreateBox(doc, length: 100.0, width: 60.0, height: 5.0);
            doc.Editor.WriteMessage($"\n[DesignSim AI] Created 100 x 60 x 5 mm Solid3d box (ObjectId: {solidId}).\n");
        }
        catch (System.Exception ex)
        {
            doc.Editor.WriteMessage($"\n[DesignSim AI] CREATEBOX failed: {ex.Message}\n");
        }
    }
}
