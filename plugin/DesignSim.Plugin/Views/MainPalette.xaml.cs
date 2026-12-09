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
        ViewModel = CreateDefaultAutoCadViewModel(Dispatcher);
        DataContext = ViewModel;
        Loaded += MainPalette_Loaded;
    }

    public MainPalette(MainViewModel viewModel)
    {
        InitializeComponent();
        ViewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        DataContext = ViewModel;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static MainViewModel CreateDefaultAutoCadViewModel(System.Windows.Threading.Dispatcher dispatcher)
    {
        var cadService = new CadIntegrationService(dispatcher);
        var docProvider = new AutoCadDocumentContextProvider();
        return new MainViewModel(new ApiClient(), cadService, docProvider);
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
        if (ViewModel.HasFeatureGraph && ViewModel.CurrentValidatedSpecification is null)
        {
            await ViewModel.ApplyFeatureModificationAsync();
        }
        else
        {
            await ViewModel.ApplyModificationAsync();
        }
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
        bool hasActiveOrDraftState = ViewModel.HasPendingDraftEdits
            || ViewModel.HasDesignParameters
            || ViewModel.LastSuccessfulSpecification is not null;

        if (hasActiveOrDraftState)
        {
            MessageBoxResult confirmation = MessageBox.Show(
                "Reset the active sidebar design context?\n\nExisting AutoCAD drawing geometry will be preserved.",
                "DesignSim AI — Confirm Reset",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question,
                MessageBoxResult.No);

            if (confirmation != MessageBoxResult.Yes)
            {
                return;
            }
        }

        ViewModel.ResetDesign();
    }

    private void CopyErrorDetailsButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(ViewModel.CopyableErrorDetailsText);
            StatusTextBlock.ToolTip = "Diagnostic details copied to clipboard.";
        }
        catch
        {
            // Ignore clipboard lock contention from external Windows clipboard viewers.
        }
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
            Filter = "JSON Report (*.json)|*.json|Text Report (*.txt)|*.txt|Markdown Report (*.md)|*.md|All Files (*.*)|*.*",
            FileName = defaultName
        };

        if (dialog.ShowDialog() == true)
        {
            await ViewModel.ExportEngineeringReportAsync(dialog.FileName);
        }
    }

    private void ExportCadButton_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.LastSuccessfulSpecification is null)
        {
            return;
        }

        string defaultName = string.IsNullOrWhiteSpace(ViewModel.LastSuccessfulSpecification.ModelType)
            ? "design_part.dwg"
            : $"{ViewModel.LastSuccessfulSpecification.ModelType}_export.dwg";

        var dialog = new SaveFileDialog
        {
            Title = "Export Selected Design CAD Geometry",
            Filter = "AutoCAD Drawing (*.dwg)|*.dwg|Drawing Exchange Format (*.dxf)|*.dxf",
            FileName = defaultName,
            DefaultExt = ".dwg",
            OverwritePrompt = true
        };

        if (dialog.ShowDialog() == true)
        {
            ViewModel.ExportCadGeometry(dialog.FileName, overwrite: true);
        }
    }

    private async void RetrySyncButton_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.RetryBackendSyncAsync();
    }

    private async void RefreshHistoryButton_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.LoadBackendHistoryAsync();
    }

    private async void LoadHistoryDesignButton_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.LoadSelectedBackendDesignAsync();
    }

    private async void ExecuteFeaturesButton_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.ValidateAndExecuteFeaturesAsync();
    }

    private void DiscardFeatureEditsButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.DiscardFeatureEdits();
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
