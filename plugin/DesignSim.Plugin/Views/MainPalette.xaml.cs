using System.Windows;
using System.Windows.Controls;
using DesignSim.Plugin.Services;
using DesignSim.Plugin.ViewModels;
using Microsoft.Win32;

namespace DesignSim.Plugin.Views;

/// <summary>
/// Dockable WPF sidebar UserControl hosted inside AutoCAD's PaletteSet.
/// </summary>
public partial class MainPalette : UserControl
{
    public MainViewModel ViewModel { get; }

    public MainPalette()
    {
        InitializeComponent();
        var cadService = new CadIntegrationService(Dispatcher);
        var docProvider = new AutoCadDocumentContextProvider();
        ViewModel = new MainViewModel(new ApiClient(), cadService, docProvider);
        DataContext = ViewModel;
        Loaded += MainPalette_Loaded;
    }

    private async void MainPalette_Loaded(object sender, RoutedEventArgs e)
    {
        Loaded -= MainPalette_Loaded;
        await ViewModel.CheckBackendHealthAsync();
    }

    private void UploadSketchButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select Engineering Sketch",
            Filter = "Image Files (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg|All Files (*.*)|*.*"
        };

        if (dialog.ShowDialog() == true)
        {
            ViewModel.SelectSketch(dialog.FileName);
        }
    }

    private async void InterpretSketchButton_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.InterpretSketchForReviewAsync();
    }

    private void RemoveSketchButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.RemoveSketch();
    }

    private async void GenerateCadButton_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.GenerateCadAsync();
    }

    private void ClearInputButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ClearInputs();
    }

    private void CancelRequestButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.CancelCurrentRequest();
    }

    private async void SubmitClarificationButton_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.SubmitClarificationAsync();
    }

    private void CancelClarificationButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.CancelClarification();
    }

    private async void ValidateAndRegenerateButton_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.ValidateAndRegenerateAsync();
    }

    private void DiscardEditsButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.DiscardDraftEdits();
    }

    private void SwitchToExplicitHolesButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.SwitchToExplicitHoleCoordinates();
    }

    private void ClearExplicitHolesButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ClearExplicitHoleCoordinates();
    }

    private async void ApplyModificationButton_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.ApplyModificationAsync();
    }

    private async void UndoModificationButton_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.UndoLastModificationAsync();
    }

    private async void RestoreRevisionButton_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.RestoreSelectedRevisionAsync();
    }

    private void ResetDesignButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ResetDesign();
    }

    private void ExportSpecificationButton_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.LastSuccessfulSpecification is null)
        {
            return;
        }

        string defaultName = string.IsNullOrWhiteSpace(ViewModel.LastSuccessfulSpecification.ModelType)
            ? "design_specification.json"
            : $"{ViewModel.LastSuccessfulSpecification.ModelType}_spec.json";

        var dialog = new SaveFileDialog
        {
            Title = "Export Validated Design Specification",
            Filter = "JSON Files (*.json)|*.json|All Files (*.*)|*.*",
            FileName = defaultName,
            DefaultExt = ".json"
        };

        if (dialog.ShowDialog() == true)
        {
            ViewModel.ExportSpecificationJson(dialog.FileName, out _);
        }
    }

    private async void ExportReportButton_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.LastSuccessfulSpecification is null)
        {
            return;
        }

        string defaultName = string.IsNullOrWhiteSpace(ViewModel.LastSuccessfulSpecification.ModelType)
            ? "engineering_report.json"
            : $"{ViewModel.LastSuccessfulSpecification.ModelType}_report.json";

        var dialog = new SaveFileDialog
        {
            Title = "Save Engineering Report",
            Filter = "Report Files (*.json;*.md;*.txt)|*.json;*.md;*.txt|All Files (*.*)|*.*",
            FileName = defaultName
        };

        if (dialog.ShowDialog() == true)
        {
            await ViewModel.ExportEngineeringReportAsync(dialog.FileName);
        }
    }

    private async void RetryHealthButton_Click(object sender, RoutedEventArgs e)
    {
        RetryHealthButton.IsEnabled = false;
        try
        {
            await ViewModel.CheckBackendHealthAsync();
        }
        finally
        {
            RetryHealthButton.IsEnabled = true;
        }
    }
}
