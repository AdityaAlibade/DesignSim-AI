using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DesignSim.Plugin.Services;

namespace DesignSim.Plugin.ViewModels;

/// <summary>
/// ViewModel backing the dockable MainPalette WPF sidebar.
/// </summary>
public sealed class MainPaletteViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly ApiClient _apiClient;

    private string _promptText = string.Empty;
    private string? _selectedSketchPath;
    private string _selectedSketchFileName = "No sketch selected.";
    private ImageSource? _sketchPreviewImage;
    private string _lengthText = "100";
    private string _widthText = "60";
    private string _thicknessText = "5";
    private string _holeDiameterText = "8";
    private string _holeCountText = "4";
    private string _edgeOffsetText = "10";
    private string _materialText = "aluminium";
    private string _backendStatusText = "Checking...";
    private bool _isBackendConnected;
    private bool _isCheckingBackend;
    private string _statusMessage = "DesignSim AI initialized. Enter a prompt or upload a sketch.";

    public MainPaletteViewModel(ApiClient? apiClient = null)
    {
        _apiClient = apiClient ?? new ApiClient();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string BackendBaseUrl => _apiClient.BaseUrl;

    public string PromptText
    {
        get => _promptText;
        set => SetProperty(ref _promptText, value);
    }

    public string? SelectedSketchPath
    {
        get => _selectedSketchPath;
        private set
        {
            if (SetProperty(ref _selectedSketchPath, value))
            {
                OnPropertyChanged(nameof(HasSketch));
            }
        }
    }

    public bool HasSketch => !string.IsNullOrWhiteSpace(SelectedSketchPath);

    public string SelectedSketchFileName
    {
        get => _selectedSketchFileName;
        private set => SetProperty(ref _selectedSketchFileName, value);
    }

    public ImageSource? SketchPreviewImage
    {
        get => _sketchPreviewImage;
        private set => SetProperty(ref _sketchPreviewImage, value);
    }

    public string LengthText
    {
        get => _lengthText;
        set => SetProperty(ref _lengthText, value);
    }

    public string WidthText
    {
        get => _widthText;
        set => SetProperty(ref _widthText, value);
    }

    public string ThicknessText
    {
        get => _thicknessText;
        set => SetProperty(ref _thicknessText, value);
    }

    public string HoleDiameterText
    {
        get => _holeDiameterText;
        set => SetProperty(ref _holeDiameterText, value);
    }

    public string HoleCountText
    {
        get => _holeCountText;
        set => SetProperty(ref _holeCountText, value);
    }

    public string EdgeOffsetText
    {
        get => _edgeOffsetText;
        set => SetProperty(ref _edgeOffsetText, value);
    }

    public string MaterialText
    {
        get => _materialText;
        set => SetProperty(ref _materialText, value);
    }

    public string BackendStatusText
    {
        get => _backendStatusText;
        private set => SetProperty(ref _backendStatusText, value);
    }

    public bool IsBackendConnected
    {
        get => _isBackendConnected;
        private set => SetProperty(ref _isBackendConnected, value);
    }

    public bool IsCheckingBackend
    {
        get => _isCheckingBackend;
        private set => SetProperty(ref _isCheckingBackend, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    /// <summary>
    /// Checks GET /health asynchronously without blocking the WPF UI thread.
    /// </summary>
    public async Task CheckBackendHealthAsync(CancellationToken cancellationToken = default)
    {
        if (IsCheckingBackend)
        {
            return;
        }

        IsCheckingBackend = true;
        BackendStatusText = "Checking...";

        try
        {
            var result = await _apiClient.CheckHealthAsync(cancellationToken);
            IsBackendConnected = result.IsConnected;
            BackendStatusText = result.StatusText;

            if (!result.IsConnected && !string.IsNullOrWhiteSpace(result.ErrorMessage))
            {
                StatusMessage = $"Backend unavailable: {result.ErrorMessage}";
            }
            else if (result.IsConnected)
            {
                StatusMessage = $"Connected to DesignSim backend ({BackendBaseUrl}). Ready for Day 1 testing.";
            }
        }
        finally
        {
            IsCheckingBackend = false;
        }
    }

    /// <summary>
    /// Stores the selected sketch path and loads a non-locking thumbnail preview.
    /// </summary>
    public void SelectSketch(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            StatusMessage = "Selected sketch file could not be found.";
            return;
        }

        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = 320;
            bitmap.UriSource = new Uri(filePath, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();

            SelectedSketchPath = filePath;
            SelectedSketchFileName = Path.GetFileName(filePath);
            SketchPreviewImage = bitmap;
            StatusMessage = $"Sketch '{SelectedSketchFileName}' loaded. AI sketch interpretation will be integrated on Day 3.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Unable to preview sketch image: {ex.Message}";
        }
    }

    /// <summary>
    /// Day 1 Generate CAD validation and placeholder handler.
    /// Does not modify the AutoCAD drawing or invoke unimplemented AI/CAD generation.
    /// </summary>
    public void HandleGenerateCad()
    {
        bool hasPrompt = !string.IsNullOrWhiteSpace(PromptText);
        if (!hasPrompt && !HasSketch)
        {
            StatusMessage = "Validation error: Please enter a design prompt or upload a sketch before generating CAD.";
            return;
        }

        string inputSummary = hasPrompt && HasSketch
            ? $"prompt and sketch '{SelectedSketchFileName}'"
            : hasPrompt
                ? "text prompt"
                : $"sketch '{SelectedSketchFileName}'";

        string backendNote = IsBackendConnected
            ? "Backend health check is online."
            : $"Backend at {BackendBaseUrl} is currently offline.";

        StatusMessage = $"Day 1 placeholder: {inputSummary} validated. {backendNote} AI-to-CAD generation will be integrated on Day 2.";
    }

    private bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    public void Dispose()
    {
        _apiClient.Dispose();
    }
}
