using System.Windows;
using System.Windows.Controls;
using DesignSim.Plugin.ViewModels;
using Microsoft.Win32;

namespace DesignSim.Plugin.Views;

/// <summary>
/// Dockable WPF sidebar UserControl hosted inside AutoCAD's PaletteSet.
/// </summary>
public partial class MainPalette : UserControl
{
    public MainPaletteViewModel ViewModel { get; }

    public MainPalette()
    {
        InitializeComponent();
        ViewModel = new MainPaletteViewModel();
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

    private void GenerateCadButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.HandleGenerateCad();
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
