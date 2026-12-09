using System.Drawing;
using Autodesk.AutoCAD.Runtime;
using Autodesk.AutoCAD.Windows;
using DesignSim.Plugin.Views;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;

[assembly: CommandClass(typeof(DesignSim.Plugin.Commands.PluginCommands))]

namespace DesignSim.Plugin.Commands;

/// <summary>
/// AutoCAD commands exposed by the DesignSim AI plugin UI assembly.
/// CAD test commands (CREATEBOX, DSLINE, etc.) live in DesignSim.CadEngine.
/// </summary>
public sealed class PluginCommands
{
    private static PaletteSet? _paletteSet;
    private static MainPalette? _paletteView;
    private static readonly Guid PaletteGuid = new("D3B8B2E0-9C64-4B9E-8F1B-2E5A3A6C9101");

    /// <summary>
    /// Initializes and opens (or reopens) the dockable DesignSim AI WPF sidebar without duplicating palettes or resetting active drawing context.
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
                    MinimumSize = new Size(290, 440),
                    Size = new Size(380, 680),
                    DockEnabled = DockSides.Left | DockSides.Right
                };

                _paletteView = new MainPalette();
                _paletteSet.AddVisual("DesignSim AI", _paletteView);
            }

            _paletteSet.Visible = true;
            _paletteSet.KeepFocus = false;
            _paletteView?.ViewModel.SynchronizeActiveDrawing();
            doc?.Editor.WriteMessage("\n[DesignSim AI] DesignSim AI sidebar initialized and visible.\n");
        }
        catch (System.Exception ex)
        {
            doc?.Editor.WriteMessage($"\n[DesignSim AI] Failed to open sidebar: {ex.Message}\n");
        }
    }

    internal static void Cleanup()
    {
        try
        {
            _paletteView?.ViewModel.Dispose();
            _paletteView = null;
            _paletteSet?.Dispose();
            _paletteSet = null;
        }
        catch
        {
            // Ignore cleanup exceptions during AutoCAD shutdown.
        }
    }
}
