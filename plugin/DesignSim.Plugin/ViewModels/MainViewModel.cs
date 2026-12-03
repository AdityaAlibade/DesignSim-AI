using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DesignSim.Core.Models;
using DesignSim.Plugin.Services;

namespace DesignSim.Plugin.ViewModels;

public enum SidebarState
{
    Ready,
    BackendDisconnected,
    ProcessingRequest,
    WaitingForAiResponse,
    ParametersExtracted,
    ClarificationRequired,
    ValidationFailed,
    UnsupportedGeometry,
    GeneratingCad,
    CadGeneratedSuccessfully,
    RequestCancelled,
    ErrorOccurred
}

/// <summary>
/// Day 2 MVVM ViewModel driving the dockable MainPalette sidebar inside AutoCAD.
/// </summary>
public sealed class MainViewModel : INotifyPropertyChanged, IDisposable
{
    private const long MaxSketchFileBytes = 10L * 1024L * 1024L;
    private static readonly string[] AllowedSketchExtensions = [".png", ".jpg", ".jpeg"];
    private static readonly JsonSerializerOptions PrettyJsonOptions = new() { WriteIndented = true };

    private readonly IApiClient _apiClient;
    private readonly BackendConnectionService _connectionService;
    private readonly ICadIntegrationService _cadService;
    private CancellationTokenSource? _activeRequestCts;

    private SidebarState _currentState = SidebarState.Ready;
    private string _promptText = string.Empty;
    private string _lastSubmittedPrompt = string.Empty;
    private DesignSpecification? _lastSpecification;

    private string? _selectedSketchPath;
    private string _selectedSketchFileName = "No sketch selected.";
    private ImageSource? _sketchPreviewImage;

    private bool _isBusy;
    private bool _isCheckingBackend;
    private bool _isBackendConnected;
    private string _backendStatusText = "Checking...";
    private string _statusMessage = "Plugin initialized. Enter a design prompt or upload a sketch.";
    private string _loadingMessage = string.Empty;

    private bool _hasDesignParameters;
    private string _displayModelType = "Not specified";
    private string _displayLength = "Not specified";
    private string _displayWidth = "Not specified";
    private string _displayThickness = "Not specified";
    private string _displayHeight = "Not specified";
    private string _displayRadius = "Not specified";
    private string _displayDiameter = "Not specified";
    private string _displayHoleCount = "Not specified";
    private string _displayHoleDiameter = "Not specified";
    private string _displayEdgeOffset = "Not specified";
    private string _displayMaterial = "Not specified";
    private string _displayUnits = "Not specified";
    private string _displayValidationStatus = "Not validated";
    private string _displayAnalysisSummary = string.Empty;
    private string _rawJsonPreview = string.Empty;

    private bool _hasHeight;
    private bool _hasRadius;
    private bool _hasDiameter;
    private bool _hasHoleFields;
    private bool _hasAnalysisSummary;

    private bool _isClarificationRequired;
    private string _missingParametersText = string.Empty;
    private string _clarificationQuestionsText = string.Empty;
    private string _clarificationAnswerText = string.Empty;

    public MainViewModel()
        : this(new ApiClient(), new CadIntegrationService())
    {
    }

    public MainViewModel(
        IApiClient apiClient,
        ICadIntegrationService cadService)
    {
        _apiClient = apiClient ?? throw new ArgumentNullException(nameof(apiClient));
        _connectionService = new BackendConnectionService(_apiClient);
        _cadService = cadService ?? throw new ArgumentNullException(nameof(cadService));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string BackendBaseUrl => _apiClient.BaseUrl;

    public SidebarState CurrentState
    {
        get => _currentState;
        private set
        {
            if (SetProperty(ref _currentState, value))
            {
                OnPropertyChanged(nameof(StateDisplayLabel));
            }
        }
    }

    public string StateDisplayLabel => CurrentState switch
    {
        SidebarState.Ready => "Ready",
        SidebarState.BackendDisconnected => "Backend Disconnected",
        SidebarState.ProcessingRequest => "Processing Request...",
        SidebarState.WaitingForAiResponse => "Waiting for AI Response...",
        SidebarState.ParametersExtracted => "Parameters Extracted",
        SidebarState.ClarificationRequired => "Clarification Required",
        SidebarState.ValidationFailed => "Validation Failed",
        SidebarState.UnsupportedGeometry => "Unsupported Geometry",
        SidebarState.GeneratingCad => "Generating CAD...",
        SidebarState.CadGeneratedSuccessfully => "CAD Generated",
        SidebarState.RequestCancelled => "Cancelled",
        SidebarState.ErrorOccurred => "Error",
        _ => CurrentState.ToString()
    };

    public string PromptText
    {
        get => _promptText;
        set => SetProperty(ref _promptText, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(CanGenerate));
                OnPropertyChanged(nameof(CanCancel));
            }
        }
    }

    public bool CanGenerate => !IsBusy;
    public bool CanCancel => IsBusy;

    public string LoadingMessage
    {
        get => _loadingMessage;
        private set => SetProperty(ref _loadingMessage, value);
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

    public string BackendStatusText
    {
        get => _backendStatusText;
        private set => SetProperty(ref _backendStatusText, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public bool HasDesignParameters
    {
        get => _hasDesignParameters;
        private set
        {
            if (SetProperty(ref _hasDesignParameters, value))
            {
                OnPropertyChanged(nameof(ShowEmptyParametersNotice));
            }
        }
    }

    public bool ShowEmptyParametersNotice => !HasDesignParameters;

    public string DisplayModelType { get => _displayModelType; private set => SetProperty(ref _displayModelType, value); }
    public string DisplayLength { get => _displayLength; private set => SetProperty(ref _displayLength, value); }
    public string DisplayWidth { get => _displayWidth; private set => SetProperty(ref _displayWidth, value); }
    public string DisplayThickness { get => _displayThickness; private set => SetProperty(ref _displayThickness, value); }
    public string DisplayHeight { get => _displayHeight; private set => SetProperty(ref _displayHeight, value); }
    public string DisplayRadius { get => _displayRadius; private set => SetProperty(ref _displayRadius, value); }
    public string DisplayDiameter { get => _displayDiameter; private set => SetProperty(ref _displayDiameter, value); }
    public string DisplayHoleCount { get => _displayHoleCount; private set => SetProperty(ref _displayHoleCount, value); }
    public string DisplayHoleDiameter { get => _displayHoleDiameter; private set => SetProperty(ref _displayHoleDiameter, value); }
    public string DisplayEdgeOffset { get => _displayEdgeOffset; private set => SetProperty(ref _displayEdgeOffset, value); }
    public string DisplayMaterial { get => _displayMaterial; private set => SetProperty(ref _displayMaterial, value); }
    public string DisplayUnits { get => _displayUnits; private set => SetProperty(ref _displayUnits, value); }
    public string DisplayValidationStatus { get => _displayValidationStatus; private set => SetProperty(ref _displayValidationStatus, value); }
    public string DisplayAnalysisSummary { get => _displayAnalysisSummary; private set => SetProperty(ref _displayAnalysisSummary, value); }
    public string RawJsonPreview { get => _rawJsonPreview; private set => SetProperty(ref _rawJsonPreview, value); }

    public bool HasHeight { get => _hasHeight; private set => SetProperty(ref _hasHeight, value); }
    public bool HasRadius { get => _hasRadius; private set => SetProperty(ref _hasRadius, value); }
    public bool HasDiameter { get => _hasDiameter; private set => SetProperty(ref _hasDiameter, value); }
    public bool HasHoleFields { get => _hasHoleFields; private set => SetProperty(ref _hasHoleFields, value); }
    public bool HasAnalysisSummary { get => _hasAnalysisSummary; private set => SetProperty(ref _hasAnalysisSummary, value); }

    public bool IsClarificationRequired
    {
        get => _isClarificationRequired;
        private set => SetProperty(ref _isClarificationRequired, value);
    }

    public string MissingParametersText { get => _missingParametersText; private set => SetProperty(ref _missingParametersText, value); }
    public string ClarificationQuestionsText { get => _clarificationQuestionsText; private set => SetProperty(ref _clarificationQuestionsText, value); }
    public string ClarificationAnswerText { get => _clarificationAnswerText; set => SetProperty(ref _clarificationAnswerText, value); }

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
            BackendHealthResult result = await _connectionService.RefreshAsync(cancellationToken);
            IsBackendConnected = result.IsConnected;
            BackendStatusText = result.StatusText;

            if (!result.IsConnected)
            {
                if (!IsBusy)
                {
                    CurrentState = SidebarState.BackendDisconnected;
                    StatusMessage = result.ErrorMessage ?? $"Backend at {BackendBaseUrl} is offline.";
                }
            }
            else if (!IsBusy && CurrentState == SidebarState.BackendDisconnected)
            {
                CurrentState = SidebarState.Ready;
                StatusMessage = $"Reconnected to DesignSim backend ({BackendBaseUrl}).";
            }
            else if (!IsBusy && CurrentState == SidebarState.Ready)
            {
                StatusMessage = $"Connected to DesignSim backend ({BackendBaseUrl}). Ready.";
            }
        }
        finally
        {
            IsCheckingBackend = false;
        }
    }

    public void SelectSketch(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            CurrentState = SidebarState.ErrorOccurred;
            StatusMessage = "Selected sketch file could not be found.";
            return;
        }

        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        if (!AllowedSketchExtensions.Contains(ext))
        {
            CurrentState = SidebarState.ValidationFailed;
            StatusMessage = $"Unsupported sketch format '{ext}'. Please select a PNG, JPG, or JPEG image.";
            return;
        }

        long fileLength = new FileInfo(filePath).Length;
        if (fileLength == 0)
        {
            CurrentState = SidebarState.ValidationFailed;
            StatusMessage = "Selected sketch image is empty.";
            return;
        }

        if (fileLength > MaxSketchFileBytes)
        {
            CurrentState = SidebarState.ValidationFailed;
            StatusMessage = "Selected sketch exceeds the 10 MB backend upload limit.";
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
            CurrentState = SidebarState.Ready;
            StatusMessage = $"Sketch '{SelectedSketchFileName}' ready ({fileLength / 1024.0:F1} KB). Note: POST /generate/image is scheduled for Day 3.";
        }
        catch (Exception ex)
        {
            CurrentState = SidebarState.ErrorOccurred;
            StatusMessage = $"Unable to load sketch preview: {ex.Message}";
        }
    }

    public void RemoveSketch()
    {
        SelectedSketchPath = null;
        SelectedSketchFileName = "No sketch selected.";
        SketchPreviewImage = null;
        StatusMessage = "Sketch removed.";
    }

    public async Task UploadSketchToBackendAsync()
    {
        if (IsBusy)
        {
            return;
        }

        if (!HasSketch || string.IsNullOrWhiteSpace(SelectedSketchPath))
        {
            CurrentState = SidebarState.ValidationFailed;
            StatusMessage = "Please select a PNG or JPEG sketch first.";
            return;
        }

        await ExecuteWithBusyGuardAsync(async token =>
        {
            CurrentState = SidebarState.ProcessingRequest;
            LoadingMessage = "Uploading sketch...";
            StatusMessage = "Sending sketch to POST /generate/image...";

            var result = await _apiClient.GenerateFromImageAsync(SelectedSketchPath!, PromptText, token);
            if (result.IsNotImplemented)
            {
                CurrentState = SidebarState.ErrorOccurred;
                StatusMessage = "Sketch interpretation (POST /generate/image) is not yet implemented on the backend (Day 3).";
                return;
            }

            await HandleDesignApiResultAsync(result, token);
        });
    }

    public Task GenerateCadAsync()
    {
        if (IsBusy)
        {
            return Task.CompletedTask;
        }

        string trimmedPrompt = PromptText?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedPrompt))
        {
            if (HasSketch)
            {
                return UploadSketchToBackendAsync();
            }

            CurrentState = SidebarState.ValidationFailed;
            StatusMessage = "Please enter a design prompt (or upload a sketch) before generating CAD.";
            return Task.CompletedTask;
        }

        _lastSubmittedPrompt = trimmedPrompt;
        return ExecutePromptGenerationAsync(trimmedPrompt);
    }

    public async Task SubmitClarificationAsync()
    {
        if (IsBusy)
        {
            return;
        }

        string answer = ClarificationAnswerText?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(answer))
        {
            CurrentState = SidebarState.ValidationFailed;
            StatusMessage = "Please enter a clarification answer before submitting.";
            return;
        }

        if (_lastSpecification is null)
        {
            CurrentState = SidebarState.ErrorOccurred;
            StatusMessage = "No active clarification context found. Please click Generate CAD first.";
            return;
        }

        await ExecuteWithBusyGuardAsync(async token =>
        {
            CurrentState = SidebarState.ProcessingRequest;
            LoadingMessage = "Submitting clarification...";
            StatusMessage = "Submitting clarification response...";

            var answers = new Dictionary<string, string> { ["clarification"] = answer };
            var clarifyResult = await _apiClient.ClarifyAsync(_lastSpecification, answers, token);

            if (!clarifyResult.IsNotImplemented)
            {
                await HandleDesignApiResultAsync(clarifyResult, token);
                return;
            }

            // Fallback when POST /clarify is still a 501 stub on Day 2:
            // Preserve the original prompt and append the explicit user answer.
            string basePrompt = string.IsNullOrWhiteSpace(_lastSubmittedPrompt)
                ? PromptText.Trim()
                : _lastSubmittedPrompt;
            string missingHint = _lastSpecification.MissingParameters.Count > 0
                ? string.Join(", ", _lastSpecification.MissingParameters)
                : "missing parameters";

            string combinedPrompt = $"{basePrompt}. User clarification for {missingHint}: {answer}";
            _lastSubmittedPrompt = combinedPrompt;

            CurrentState = SidebarState.WaitingForAiResponse;
            LoadingMessage = "Re-interpreting with clarification...";
            StatusMessage = "POST /clarify is pending (501); re-submitting prompt with your clarification to POST /generate/text...";

            var textResult = await _apiClient.GenerateFromTextAsync(combinedPrompt, token);
            await HandleDesignApiResultAsync(textResult, token);
        });
    }

    public void CancelCurrentRequest()
    {
        try
        {
            _activeRequestCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Ignore if already disposed.
        }
    }

    private Task ExecutePromptGenerationAsync(string prompt) =>
        ExecuteWithBusyGuardAsync(async token =>
        {
            CurrentState = SidebarState.ProcessingRequest;
            LoadingMessage = "Checking backend...";
            StatusMessage = "Sending design prompt to backend...";

            var health = await _connectionService.RefreshAsync(token);
            IsBackendConnected = health.IsConnected;
            BackendStatusText = health.StatusText;

            if (!health.IsConnected)
            {
                CurrentState = SidebarState.BackendDisconnected;
                StatusMessage = health.ErrorMessage ?? $"Backend at {BackendBaseUrl} is unavailable.";
                return;
            }

            CurrentState = SidebarState.WaitingForAiResponse;
            LoadingMessage = "Waiting for AI response...";
            StatusMessage = "Interpreting design prompt with AI...";

            var result = await _apiClient.GenerateFromTextAsync(prompt, token);
            await HandleDesignApiResultAsync(result, token);
        });

    private async Task ExecuteWithBusyGuardAsync(Func<CancellationToken, Task> work)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        _activeRequestCts?.Dispose();
        _activeRequestCts = new CancellationTokenSource();

        try
        {
            await work(_activeRequestCts.Token);
        }
        catch (Exception ex)
        {
            CurrentState = SidebarState.ErrorOccurred;
            StatusMessage = $"Unexpected error: {ex.Message}";
        }
        finally
        {
            LoadingMessage = string.Empty;
            IsBusy = false;
            _activeRequestCts?.Dispose();
            _activeRequestCts = null;
        }
    }

    private async Task HandleDesignApiResultAsync(
        ApiResult<DesignSpecification> result,
        CancellationToken cancellationToken)
    {
        if (result.IsCancelled)
        {
            CurrentState = SidebarState.RequestCancelled;
            StatusMessage = "Request cancelled.";
            return;
        }

        if (result.IsConnectionFailure)
        {
            _connectionService.MarkDisconnected(result.ErrorMessage ?? "Backend unreachable.");
            IsBackendConnected = false;
            BackendStatusText = "Offline";
            CurrentState = SidebarState.BackendDisconnected;
            StatusMessage = result.ErrorMessage ?? $"Cannot reach backend at {BackendBaseUrl}.";
            return;
        }

        if (result.IsTimeout)
        {
            CurrentState = SidebarState.ErrorOccurred;
            StatusMessage = result.ErrorMessage ?? "AI request timed out.";
            return;
        }

        if (!result.IsSuccess || result.Data is null)
        {
            CurrentState = SidebarState.ErrorOccurred;
            StatusMessage = result.ErrorMessage ?? "Backend request failed.";
            return;
        }

        // Backend responded cleanly -> ensure connection status reflects recovery.
        IsBackendConnected = true;
        DesignSpecification spec = result.Data;
        _lastSpecification = spec;
        PopulateDesignDisplay(spec, result.RawJson);

        string status = (spec.Status ?? string.Empty).Trim().ToLowerInvariant();
        switch (status)
        {
            case "needs_clarification":
                CurrentState = SidebarState.ClarificationRequired;
                IsClarificationRequired = true;
                MissingParametersText = spec.MissingParameters.Count > 0
                    ? string.Join(", ", spec.MissingParameters)
                    : "Additional dimensions required";
                ClarificationQuestionsText = spec.ClarificationQuestions.Count > 0
                    ? string.Join("\n", spec.ClarificationQuestions)
                    : $"Please specify: {MissingParametersText}";
                DisplayValidationStatus = "Clarification required";
                StatusMessage = "Additional dimensions are required before generating CAD.";
                return;

            case "unsupported":
                IsClarificationRequired = false;
                CurrentState = SidebarState.UnsupportedGeometry;
                DisplayValidationStatus = "Unsupported geometry";
                StatusMessage = spec.ClarificationQuestions.Count > 0
                    ? string.Join(" ", spec.ClarificationQuestions)
                    : $"Geometry '{spec.ModelType}' is not supported.";
                return;

            case "invalid":
            case "error":
                IsClarificationRequired = false;
                CurrentState = SidebarState.ValidationFailed;
                DisplayValidationStatus = "Invalid parameters";
                StatusMessage = spec.ClarificationQuestions.Count > 0
                    ? string.Join(" ", spec.ClarificationQuestions)
                    : "Design parameters are invalid and cannot be sent to CAD.";
                return;
        }

        IsClarificationRequired = false;
        ClarificationAnswerText = string.Empty;
        CurrentState = SidebarState.ParametersExtracted;
        LoadingMessage = "Validating parameters...";

        var valResult = await _apiClient.ValidateAsync(spec, cancellationToken);
        if (valResult.IsCancelled)
        {
            CurrentState = SidebarState.RequestCancelled;
            StatusMessage = "Request cancelled during validation.";
            return;
        }

        if (!valResult.IsSuccess || valResult.Data is null)
        {
            CurrentState = SidebarState.ErrorOccurred;
            DisplayValidationStatus = "Validation request failed";
            StatusMessage = valResult.ErrorMessage ?? "Failed to validate extracted design parameters.";
            return;
        }

        if (!valResult.Data.Valid)
        {
            CurrentState = SidebarState.ValidationFailed;
            DisplayValidationStatus = "Validation failed";
            StatusMessage = valResult.Data.Errors.Count > 0
                ? string.Join(" ", valResult.Data.Errors)
                : "Design failed deterministic engineering validation.";
            return;
        }

        DesignSpecification validatedSpec = valResult.Data.Specification ?? spec;
        _lastSpecification = validatedSpec;
        PopulateDesignDisplay(validatedSpec, result.RawJson);
        DisplayValidationStatus = "Valid (Ready)";

        // Optional engineering analysis enrichment (non-fatal if unsupported for a shape).
        var analysisResult = await _apiClient.AnalyzeAsync(validatedSpec, cancellationToken);
        if (analysisResult.IsSuccess && analysisResult.Data is { Valid: true } analysis)
        {
            string massText = analysis.EstimatedMassGrams.HasValue
                ? $" | Est. Mass: {analysis.EstimatedMassGrams.Value:F2} g"
                : string.Empty;
            DisplayAnalysisSummary = $"Net Volume: {analysis.NetVolumeMm3:N2} mm³{massText}";
            HasAnalysisSummary = true;
        }
        else
        {
            DisplayAnalysisSummary = string.Empty;
            HasAnalysisSummary = false;
        }

        // Invoke native AutoCAD CAD engine synchronously on UI/AutoCAD context.
        CurrentState = SidebarState.GeneratingCad;
        LoadingMessage = "Generating AutoCAD geometry...";
        StatusMessage = $"Parameters validated for {DisplayModelType}. Generating native AutoCAD geometry...";

        CadGenerationOutcome cadOutcome = _cadService.GenerateGeometry(validatedSpec);
        if (cadOutcome.Succeeded)
        {
            CurrentState = SidebarState.CadGeneratedSuccessfully;
            string volNote = cadOutcome.MeasuredVolume.HasValue
                ? $" Volume: {cadOutcome.MeasuredVolume.Value:N2} mm³."
                : string.Empty;
            StatusMessage = $"CAD generated: {cadOutcome.Message}{volNote}";
        }
        else if (cadOutcome.IsUnsupported)
        {
            CurrentState = SidebarState.UnsupportedGeometry;
            StatusMessage = cadOutcome.Message;
        }
        else
        {
            CurrentState = SidebarState.ErrorOccurred;
            StatusMessage = cadOutcome.Message;
        }
    }

    private void PopulateDesignDisplay(DesignSpecification spec, string? rawJson)
    {
        var p = spec.Parameters;
        HasDesignParameters = true;

        DisplayModelType = FormatModelType(spec.ModelType);
        DisplayUnits = string.IsNullOrWhiteSpace(spec.Units) ? "Not specified" : spec.Units;
        DisplayMaterial = FormatMaterial(spec.Material);
        DisplayValidationStatus = spec.Status;

        DisplayLength = FormatDimension(p.Length, spec.Units);
        DisplayWidth = FormatDimension(p.Width, spec.Units);
        DisplayThickness = FormatDimension(p.Thickness, spec.Units);

        HasHeight = p.Height.HasValue;
        DisplayHeight = FormatDimension(p.Height, spec.Units);

        HasRadius = p.Radius.HasValue;
        DisplayRadius = FormatDimension(p.Radius, spec.Units);

        HasDiameter = p.Diameter.HasValue;
        DisplayDiameter = FormatDimension(p.Diameter, spec.Units);

        HasHoleFields = p.HoleCount.HasValue || p.HoleDiameter.HasValue || p.EdgeOffset.HasValue;
        DisplayHoleCount = p.HoleCount.HasValue
            ? p.HoleCount.Value.ToString(CultureInfo.InvariantCulture)
            : "Not specified";
        DisplayHoleDiameter = FormatDimension(p.HoleDiameter, spec.Units);
        DisplayEdgeOffset = FormatDimension(p.EdgeOffset, spec.Units);

        RawJsonPreview = !string.IsNullOrWhiteSpace(rawJson)
            ? FormatPrettyJson(rawJson)
            : JsonSerializer.Serialize(spec, PrettyJsonOptions);
    }

    private static string FormatDimension(double? value, string units) =>
        value.HasValue
            ? $"{value.Value.ToString("0.###", CultureInfo.InvariantCulture)} {units}"
            : "Not specified";

    private static string FormatModelType(string? modelType) => (modelType ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "mounting_plate" => "Mounting Plate",
        "rectangular_plate" => "Rectangular Plate",
        "box" => "Box",
        "cylinder" => "Cylinder",
        "l_bracket" => "L-Bracket",
        "circular_flange" => "Circular Flange",
        "unsupported" => "Unsupported",
        "" => "Not specified",
        var other => other
    };

    private static string FormatMaterial(string? material)
    {
        if (string.IsNullOrWhiteSpace(material) ||
            string.Equals(material, "unspecified", StringComparison.OrdinalIgnoreCase))
        {
            return "Not specified";
        }

        return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(material.Replace('_', ' '));
    }

    private static string FormatPrettyJson(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return JsonSerializer.Serialize(doc.RootElement, PrettyJsonOptions);
        }
        catch (JsonException)
        {
            return json;
        }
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
        _activeRequestCts?.Cancel();
        _activeRequestCts?.Dispose();
        _apiClient.Dispose();
    }
}
