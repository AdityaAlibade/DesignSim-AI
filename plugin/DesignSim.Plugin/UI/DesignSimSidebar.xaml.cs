using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using DesignSim.CadEngine;
using DesignSim.Core.Models;
using DesignSim.Core.Services;
using Microsoft.Win32;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DesignSim.Plugin.UI;

/// <summary>
/// Dockable WPF sidebar hosted inside AutoCAD's PaletteSet.
/// </summary>
public partial class DesignSimSidebar : UserControl
{
    private readonly BackendApiClient _apiClient = new();
    private readonly CadEngineService _cadEngine = new();
    private string? _selectedSketchPath;

    public DesignSimSidebar()
    {
        InitializeComponent();
    }

    private void UploadSketchButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select Engineering Sketch",
            Filter = "Image Files (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp|All Files (*.*)|*.*"
        };

        if (dialog.ShowDialog() == true)
        {
            _selectedSketchPath = dialog.FileName;
            SelectedSketchText.Text = $"Sketch: {System.IO.Path.GetFileName(_selectedSketchPath)}";
            SetStatus("Sketch selected. Image-to-CAD endpoint integration is scheduled for Day 3.");
        }
    }

    private async void GenerateCadButton_Click(object sender, RoutedEventArgs e)
    {
        string prompt = PromptTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(prompt))
        {
            SetStatus("Please enter a design prompt before generating CAD.");
            return;
        }

        GenerateCadButton.IsEnabled = false;
        SetStatus("Sending prompt to DesignSim backend...");

        try
        {
            DesignSpecification? spec = await _apiClient.GenerateFromTextAsync(prompt);
            if (spec is null)
            {
                SetStatus("Backend returned an empty specification.");
                return;
            }

            PopulateParameters(spec);

            var activeDoc = AcApp.DocumentManager.MdiActiveDocument;
            if (activeDoc is null)
            {
                SetStatus($"Spec received ({spec.ModelType}), but no active AutoCAD drawing is open.");
                return;
            }

            if (string.Equals(spec.Status, "ready", StringComparison.OrdinalIgnoreCase))
            {
                var solidId = _cadEngine.GenerateFromSpecification(activeDoc, spec);
                SetStatus($"Generated {spec.ModelType} solid (ObjectId: {solidId}) from backend response.");
            }
            else
            {
                string questions = spec.ClarificationQuestions.Count > 0
                    ? string.Join(" ", spec.ClarificationQuestions)
                    : "Additional parameters required.";
                SetStatus($"Status: {spec.Status}. {questions}");
            }
        }
        catch (Exception ex)
        {
            SetStatus($"Backend unavailable or CAD error: {ex.Message}");
        }
        finally
        {
            GenerateCadButton.IsEnabled = true;
        }
    }

    private void PopulateParameters(DesignSpecification spec)
    {
        var p = spec.Parameters;
        LengthTextBox.Text = FormatDouble(p.Length);
        WidthTextBox.Text = FormatDouble(p.Width);
        ThicknessTextBox.Text = FormatDouble(p.Thickness);
        HoleDiameterTextBox.Text = FormatDouble(p.HoleDiameter);
        HoleCountTextBox.Text = p.HoleCount?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        EdgeOffsetTextBox.Text = FormatDouble(p.EdgeOffset);
        MaterialTextBox.Text = spec.Material;
    }

    private static string FormatDouble(double? value) =>
        value.HasValue ? value.Value.ToString("0.###", CultureInfo.InvariantCulture) : string.Empty;

    private void SetStatus(string message)
    {
        StatusTextBlock.Text = message;
    }
}

