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
        ViewModel = new MainViewModel(new ApiClient(), cadService);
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

    private void RemoveSketchButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.RemoveSketch();
    }

    private async void GenerateCadButton_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.GenerateCadAsync();
    }

    private async void SubmitClarificationButton_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.SubmitClarificationAsync();
    }

    private void CancelRequestButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.CancelCurrentRequest();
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
