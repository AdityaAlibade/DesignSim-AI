using System.Drawing;
using Autodesk.AutoCAD.Runtime;
using Autodesk.AutoCAD.Windows;
using DesignSim.CadEngine;
using DesignSim.Plugin.UI;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;

[assembly: CommandClass(typeof(DesignSim.Plugin.Commands.DesignSimCommands))]

namespace DesignSim.Plugin.Commands;

/// <summary>
/// AutoCAD commands exposed by the DesignSim AI plugin.
/// </summary>
public sealed class DesignSimCommands
{
    private static PaletteSet? _paletteSet;
    private static readonly Guid PaletteGuid = new("D3B8B2E0-9C64-4B9E-8F1B-2E5A3A6C9101");

    /// <summary>
    /// Opens or focuses the dockable DesignSim AI WPF sidebar.
    /// </summary>
    [CommandMethod("DESIGNSIM")]
    public void OpenDesignSimSidebar()
    {
        if (_paletteSet is null)
        {
            _paletteSet = new PaletteSet("DesignSim AI", PaletteGuid)
            {
                Style = PaletteSetStyles.ShowAutoHideButton
                        | PaletteSetStyles.ShowCloseButton
                        | PaletteSetStyles.Snappable,
                MinimumSize = new Size(320, 480),
                Size = new Size(360, 640),
                DockEnabled = DockSides.Left | DockSides.Right
            };

            var sidebar = new DesignSimSidebar();
            _paletteSet.AddVisual("DesignSim AI", sidebar);
        }

        _paletteSet.Visible = true;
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

        var cadEngine = new CadEngineService();
        var solidId = cadEngine.CreateBox(doc, length: 100.0, width: 60.0, height: 5.0);
        doc.Editor.WriteMessage($"\n[DesignSim AI] Created 100 x 60 x 5 mm Solid3d box (ObjectId: {solidId}).\n");
    }
}

