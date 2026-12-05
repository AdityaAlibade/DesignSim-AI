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
/// Day 3 MVVM ViewModel driving the dockable MainPalette sidebar inside AutoCAD.
/// Supports isolated per-document design contexts, dynamic parameter editing,
/// backend validation + safe CAD regeneration, natural language modification,
/// multi-round clarification, sketch interpretation, analysis display, reset, and JSON export.
/// </summary>
public sealed class MainViewModel : INotifyPropertyChanged, IDisposable
{
    private const long MaxSketchFileBytes = 10L * 1024L * 1024L;
    private static readonly string[] AllowedSketchExtensions = [".png", ".jpg", ".jpeg"];
    private static readonly JsonSerializerOptions PrettyJsonOptions = new() { WriteIndented = true };

    public static IReadOnlyList<string> StandardMaterials { get; } = new[]
    {
        "aluminium",
        "mild_steel",
        "steel",
        "stainless_steel",
        "copper",
        "brass",
        "titanium",
        "unspecified"
    };

    private readonly IApiClient _apiClient;
    private readonly BackendConnectionService _connectionService;
    private readonly ICadIntegrationService _cadService;
    private readonly IDocumentContextProvider _documentContextProvider;
    private readonly Dictionary<string, DesignSessionState> _sessions = new(StringComparer.Ordinal);

    private DesignSessionState _activeSession;
    private CancellationTokenSource? _activeRequestCts;
    private long _requestGenerationId;
    private bool _isLoadingDraft;

    private bool _isBusy;
    private bool _isCheckingBackend;
    private bool _isBackendConnected;
    private string _backendStatusText = "Checking...";
    private string _loadingMessage = string.Empty;

    private SidebarState _currentState = SidebarState.Ready;
    private DesignWorkflowStage _workflowStage = DesignWorkflowStage.Draft;
    private string _statusMessage = "Plugin initialized. Enter a design prompt or upload a sketch.";

    private string _promptText = string.Empty;
    private string _modificationInstructionText = string.Empty;

    private string? _selectedSketchPath;
    private string _selectedSketchFileName = "No sketch selected.";
    private ImageSource? _sketchPreviewImage;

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

    // Shape-specific editor visibility
    private bool _showLengthWidthFields;
    private bool _showThicknessField;
    private bool _showHeightField;
    private bool _showCylinderFields;
    private bool _showMountingHoleFields;
    private bool _showFlangeFields;
    private bool _hasExplicitHolePositions;
    private string _explicitHolePositionsSummary = string.Empty;

    // Editable draft fields
    private string _editLength = string.Empty;
    private string _editWidth = string.Empty;
    private string _editThickness = string.Empty;
    private string _editHeight = string.Empty;
    private string _editRadius = string.Empty;
    private string _editDiameter = string.Empty;
    private string _editHoleCount = string.Empty;
    private string _editHoleDiameter = string.Empty;
    private string _editEdgeOffset = string.Empty;
    private string _editOuterDiameter = string.Empty;
    private string _editInnerDiameter = string.Empty;
    private string _editBoltHoleCount = string.Empty;
    private string _editBoltHoleDiameter = string.Empty;
    private string _editBoltCircleDiameter = string.Empty;
    private string _editMaterial = "unspecified";
    private string _draftValidationError = string.Empty;

    // Clarification fields
    private bool _isClarificationRequired;
    private string _missingParametersText = string.Empty;
    private string _clarificationQuestionsText = string.Empty;
    private string _clarificationAnswerText = string.Empty;

    // Structured engineering analysis display
    private string _analysisStatusText = "No analysis yet.";
    private string _analysisModelDisplay = "-";
    private string _analysisMaterialDisplay = "-";
    private string _analysisAreaDisplay = "-";
    private string _analysisGrossVolumeDisplay = "-";
    private string _analysisRemovedVolumeDisplay = "-";
    private string _analysisNetVolumeDisplay = "-";
    private string _analysisDensityDisplay = "-";
    private string _analysisMassDisplay = "-";
    private string _analysisWarningsText = string.Empty;
    private string _analysisAssumptionsText = string.Empty;

    public MainViewModel()
        : this(new ApiClient(), new CadIntegrationService(), new AutoCadDocumentContextProvider())
    {
    }

    public MainViewModel(
        IApiClient apiClient,
        ICadIntegrationService cadService)
        : this(apiClient, cadService, null)
    {
    }

    public MainViewModel(
        IApiClient apiClient,
        ICadIntegrationService cadService,
        IDocumentContextProvider? documentContextProvider)
    {
        _apiClient = apiClient ?? throw new ArgumentNullException(nameof(apiClient));
        _connectionService = new BackendConnectionService(_apiClient);
        _cadService = cadService ?? throw new ArgumentNullException(nameof(cadService));
        _documentContextProvider = documentContextProvider ?? new FallbackDocumentContextProvider();

        ActiveDrawingInfo initialDoc = _documentContextProvider.GetActiveDrawing();
        _activeSession = GetOrCreateSession(initialDoc.DocumentKey, initialDoc.DocumentName);

        _documentContextProvider.ActiveDrawingChanged += OnProviderActiveDrawingChanged;
        _documentContextProvider.DrawingClosed += OnProviderDrawingClosed;

        LoadSessionIntoProperties(_activeSession);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string BackendBaseUrl => _apiClient.BaseUrl;
    public IReadOnlyList<string> AvailableMaterials => StandardMaterials;

    public string ActiveDocumentKey => _activeSession.DocumentKey;
    public string ActiveDocumentName => _activeSession.DocumentName;
    public int DesignRevision => _activeSession.Revision;
    public string TrackedEntityIdDisplay => string.IsNullOrWhiteSpace(_activeSession.TrackedEntityId) ? "None" : _activeSession.TrackedEntityId!;
    public DesignSpecification? CurrentValidatedSpecification => _activeSession.ActiveSpecification?.DeepClone();
    public DesignSpecification? LastSuccessfulSpecification => _activeSession.LastSuccessfulSpecification?.DeepClone();
    public AnalysisResponse? CurrentAnalysis => _activeSession.LastAnalysis;

    public SidebarState CurrentState
    {
        get => _currentState;
        private set
        {
            if (SetProperty(ref _currentState, value))
            {
                _activeSession.SidebarState = value;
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

    public DesignWorkflowStage WorkflowStage
    {
        get => _workflowStage;
        private set
        {
            if (SetProperty(ref _workflowStage, value))
            {
                _activeSession.WorkflowStage = value;
                OnPropertyChanged(nameof(WorkflowStageLabel));
            }
        }
    }

    public string WorkflowStageLabel => WorkflowStage switch
    {
        DesignWorkflowStage.Draft => "Draft",
        DesignWorkflowStage.ClarificationRequired => "Clarification Required",
        DesignWorkflowStage.Validated => "Validated",
        DesignWorkflowStage.Generated => "Generated",
        DesignWorkflowStage.ModifiedAwaitingValidation => "Modified (Awaiting Validation)",
        DesignWorkflowStage.FailedOperation => "Operation Failed",
        _ => WorkflowStage.ToString()
    };

    public string PromptText
    {
        get => _promptText;
        set
        {
            if (SetProperty(ref _promptText, value))
            {
                _activeSession.PromptText = value;
            }
        }
    }

    public string ModificationInstructionText
    {
        get => _modificationInstructionText;
        set
        {
            if (SetProperty(ref _modificationInstructionText, value))
            {
                _activeSession.ModificationInstructionText = value;
            }
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                NotifyActionStatesChanged();
            }
        }
    }

    public bool CanGenerate => !IsBusy;
    public bool CanCancel => IsBusy;
    public bool CanEditOrRegenerate => !IsBusy && !IsClarificationRequired && _activeSession.LastSuccessfulSpecification is not null;
    public bool CanApplyModification => !IsBusy && !IsClarificationRequired && _activeSession.LastSuccessfulSpecification is not null;
    public bool CanExportSpecification => !IsBusy && _activeSession.LastSuccessfulSpecification is not null;
    public bool HasPendingDraftEdits => _activeSession.Draft.HasPendingEdits;

    public string LoadingMessage { get => _loadingMessage; private set => SetProperty(ref _loadingMessage, value); }

    public string? SelectedSketchPath
    {
        get => _selectedSketchPath;
        private set
        {
            if (SetProperty(ref _selectedSketchPath, value))
            {
                _activeSession.SelectedSketchPath = value;
                OnPropertyChanged(nameof(HasSketch));
            }
        }
    }

    public bool HasSketch => !string.IsNullOrWhiteSpace(SelectedSketchPath);
    public string SelectedSketchFileName { get => _selectedSketchFileName; private set { if (SetProperty(ref _selectedSketchFileName, value)) _activeSession.SelectedSketchFileName = value; } }
    public ImageSource? SketchPreviewImage { get => _sketchPreviewImage; private set { if (SetProperty(ref _sketchPreviewImage, value)) _activeSession.SketchPreviewImage = value; } }

    public bool IsBackendConnected { get => _isBackendConnected; private set => SetProperty(ref _isBackendConnected, value); }
    public bool IsCheckingBackend { get => _isCheckingBackend; private set => SetProperty(ref _isCheckingBackend, value); }
    public string BackendStatusText { get => _backendStatusText; private set => SetProperty(ref _backendStatusText, value); }
    public string StatusMessage { get => _statusMessage; private set { if (SetProperty(ref _statusMessage, value)) _activeSession.StatusMessage = value; } }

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
    public string DisplayValidationStatus { get => _displayValidationStatus; private set { if (SetProperty(ref _displayValidationStatus, value)) _activeSession.ValidationStatusText = value; } }
    public string DisplayAnalysisSummary { get => _displayAnalysisSummary; private set => SetProperty(ref _displayAnalysisSummary, value); }
    public string RawJsonPreview { get => _rawJsonPreview; private set { if (SetProperty(ref _rawJsonPreview, value)) _activeSession.RawJsonPreview = value; } }

    public bool HasHeight { get => _hasHeight; private set => SetProperty(ref _hasHeight, value); }
    public bool HasRadius { get => _hasRadius; private set => SetProperty(ref _hasRadius, value); }
    public bool HasDiameter { get => _hasDiameter; private set => SetProperty(ref _hasDiameter, value); }
    public bool HasHoleFields { get => _hasHoleFields; private set => SetProperty(ref _hasHoleFields, value); }
    public bool HasAnalysisSummary { get => _hasAnalysisSummary; private set => SetProperty(ref _hasAnalysisSummary, value); }

    public bool ShowLengthWidthFields { get => _showLengthWidthFields; private set => SetProperty(ref _showLengthWidthFields, value); }
    public bool ShowThicknessField { get => _showThicknessField; private set => SetProperty(ref _showThicknessField, value); }
    public bool ShowHeightField { get => _showHeightField; private set => SetProperty(ref _showHeightField, value); }
    public bool ShowCylinderFields { get => _showCylinderFields; private set => SetProperty(ref _showCylinderFields, value); }
    public bool ShowMountingHoleFields { get => _showMountingHoleFields; private set => SetProperty(ref _showMountingHoleFields, value); }
    public bool ShowFlangeFields { get => _showFlangeFields; private set => SetProperty(ref _showFlangeFields, value); }
    public bool HasExplicitHolePositions { get => _hasExplicitHolePositions; private set => SetProperty(ref _hasExplicitHolePositions, value); }
    public string ExplicitHolePositionsSummary { get => _explicitHolePositionsSummary; private set => SetProperty(ref _explicitHolePositionsSummary, value); }

    public string EditLength { get => _editLength; set => SetDraftField(ref _editLength, value, (d, v) => d.Length = v); }
    public string EditWidth { get => _editWidth; set => SetDraftField(ref _editWidth, value, (d, v) => d.Width = v); }
    public string EditThickness { get => _editThickness; set => SetDraftField(ref _editThickness, value, (d, v) => d.Thickness = v); }
    public string EditHeight { get => _editHeight; set => SetDraftField(ref _editHeight, value, (d, v) => d.Height = v); }
    public string EditRadius { get => _editRadius; set => SetDraftField(ref _editRadius, value, (d, v) => d.Radius = v); }
    public string EditDiameter { get => _editDiameter; set => SetDraftField(ref _editDiameter, value, (d, v) => d.Diameter = v); }
    public string EditHoleCount { get => _editHoleCount; set => SetDraftField(ref _editHoleCount, value, (d, v) => d.HoleCount = v); }
    public string EditHoleDiameter { get => _editHoleDiameter; set => SetDraftField(ref _editHoleDiameter, value, (d, v) => d.HoleDiameter = v); }
    public string EditEdgeOffset { get => _editEdgeOffset; set => SetDraftField(ref _editEdgeOffset, value, (d, v) => d.EdgeOffset = v); }
    public string EditOuterDiameter { get => _editOuterDiameter; set => SetDraftField(ref _editOuterDiameter, value, (d, v) => d.OuterDiameter = v); }
    public string EditInnerDiameter { get => _editInnerDiameter; set => SetDraftField(ref _editInnerDiameter, value, (d, v) => d.InnerDiameter = v); }
    public string EditBoltHoleCount { get => _editBoltHoleCount; set => SetDraftField(ref _editBoltHoleCount, value, (d, v) => d.BoltHoleCount = v); }
    public string EditBoltHoleDiameter { get => _editBoltHoleDiameter; set => SetDraftField(ref _editBoltHoleDiameter, value, (d, v) => d.BoltHoleDiameter = v); }
    public string EditBoltCircleDiameter { get => _editBoltCircleDiameter; set => SetDraftField(ref _editBoltCircleDiameter, value, (d, v) => d.BoltCircleDiameter = v); }
    public string EditMaterial { get => _editMaterial; set => SetDraftField(ref _editMaterial, value, (d, v) => d.Material = string.IsNullOrWhiteSpace(v) ? "unspecified" : v); }

    public string DraftValidationError
    {
        get => _draftValidationError;
        private set
        {
            if (SetProperty(ref _draftValidationError, value))
            {
                _activeSession.DraftValidationError = value;
                OnPropertyChanged(nameof(HasDraftValidationError));
            }
        }
    }

    public bool HasDraftValidationError => !string.IsNullOrWhiteSpace(DraftValidationError);

    public bool IsClarificationRequired
    {
        get => _isClarificationRequired;
        private set
        {
            if (SetProperty(ref _isClarificationRequired, value))
            {
                _activeSession.IsClarificationRequired = value;
                NotifyActionStatesChanged();
            }
        }
    }

    public string MissingParametersText { get => _missingParametersText; private set { if (SetProperty(ref _missingParametersText, value)) _activeSession.MissingParametersText = value; } }
    public string ClarificationQuestionsText { get => _clarificationQuestionsText; private set { if (SetProperty(ref _clarificationQuestionsText, value)) _activeSession.ClarificationQuestionsText = value; } }
    public string ClarificationAnswerText { get => _clarificationAnswerText; set { if (SetProperty(ref _clarificationAnswerText, value)) _activeSession.ClarificationAnswerText = value; } }

    public string AnalysisStatusText { get => _analysisStatusText; private set { if (SetProperty(ref _analysisStatusText, value)) _activeSession.AnalysisStatusText = value; } }
    public string AnalysisModelDisplay { get => _analysisModelDisplay; private set => SetProperty(ref _analysisModelDisplay, value); }
    public string AnalysisMaterialDisplay { get => _analysisMaterialDisplay; private set => SetProperty(ref _analysisMaterialDisplay, value); }
    public string AnalysisAreaDisplay { get => _analysisAreaDisplay; private set => SetProperty(ref _analysisAreaDisplay, value); }
    public string AnalysisGrossVolumeDisplay { get => _analysisGrossVolumeDisplay; private set => SetProperty(ref _analysisGrossVolumeDisplay, value); }
    public string AnalysisRemovedVolumeDisplay { get => _analysisRemovedVolumeDisplay; private set => SetProperty(ref _analysisRemovedVolumeDisplay, value); }
    public string AnalysisNetVolumeDisplay { get => _analysisNetVolumeDisplay; private set => SetProperty(ref _analysisNetVolumeDisplay, value); }
    public string AnalysisDensityDisplay { get => _analysisDensityDisplay; private set => SetProperty(ref _analysisDensityDisplay, value); }
    public string AnalysisMassDisplay { get => _analysisMassDisplay; private set => SetProperty(ref _analysisMassDisplay, value); }
    public string AnalysisWarningsText { get => _analysisWarningsText; private set { if (SetProperty(ref _analysisWarningsText, value)) OnPropertyChanged(nameof(HasAnalysisWarnings)); } }
    public string AnalysisAssumptionsText { get => _analysisAssumptionsText; private set { if (SetProperty(ref _analysisAssumptionsText, value)) OnPropertyChanged(nameof(HasAnalysisAssumptions)); } }
    public bool HasAnalysisWarnings => !string.IsNullOrWhiteSpace(AnalysisWarningsText);
    public bool HasAnalysisAssumptions => !string.IsNullOrWhiteSpace(AnalysisAssumptionsText);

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
                CurrentState = _activeSession.LastSuccessfulSpecification is not null
                    ? SidebarState.CadGeneratedSuccessfully
                    : SidebarState.Ready;
                StatusMessage = $"Reconnected to DesignSim backend ({BackendBaseUrl}).";
            }
            else if (!IsBusy && CurrentState == SidebarState.Ready && _activeSession.LastSuccessfulSpecification is null)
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
            StatusMessage = $"Sketch '{SelectedSketchFileName}' loaded ({fileLength / 1024.0:F1} KB). Click 'Generate CAD' to interpret.";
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

        string? sketchPath = SelectedSketchPath;
        string? additionalPrompt = PromptText;
        DesignSessionState targetSession = _activeSession;

        await ExecuteWithBusyGuardAsync(async (token, requestGenId) =>
        {
            CurrentState = SidebarState.ProcessingRequest;
            LoadingMessage = "Uploading and interpreting sketch...";
            StatusMessage = "Sending sketch to POST /generate/image...";

            var result = await _apiClient.GenerateFromImageAsync(sketchPath!, additionalPrompt, token);
            if (!IsCurrentRequest(requestGenId))
            {
                return;
            }

            if (result.IsNotImplemented)
            {
                CurrentState = SidebarState.ErrorOccurred;
                WorkflowStage = DesignWorkflowStage.FailedOperation;
                StatusMessage = "Sketch interpretation (POST /generate/image) is not implemented on the backend.";
                return;
            }

            await HandleNewGenerationResultAsync(targetSession, result, token, requestGenId, replaceExistingEntity: false);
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

        _activeSession.OriginalPrompt = trimmedPrompt;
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

        DesignSessionState targetSession = _activeSession;
        DesignSpecification? clarifyContext = targetSession.ActiveSpecification;
        if (clarifyContext is null)
        {
            CurrentState = SidebarState.ErrorOccurred;
            StatusMessage = "No active clarification context found. Please click Generate CAD first.";
            return;
        }

        DesignSpecification contextClone = clarifyContext.DeepClone();
        string originalPrompt = string.IsNullOrWhiteSpace(targetSession.OriginalPrompt)
            ? PromptText.Trim()
            : targetSession.OriginalPrompt;

        await ExecuteWithBusyGuardAsync(async (token, requestGenId) =>
        {
            CurrentState = SidebarState.ProcessingRequest;
            LoadingMessage = "Submitting clarification...";
            StatusMessage = "Submitting clarification response to POST /clarify...";

            var answers = new Dictionary<string, string> { ["clarification"] = answer };
            var clarifyResult = await _apiClient.ClarifyAsync(contextClone, answers, originalPrompt, token);
            if (!IsCurrentRequest(requestGenId))
            {
                return;
            }

            if (!clarifyResult.IsNotImplemented)
            {
                await HandleNewGenerationResultAsync(
                    targetSession,
                    clarifyResult,
                    token,
                    requestGenId,
                    replaceExistingEntity: !string.IsNullOrWhiteSpace(targetSession.TrackedEntityId));
                return;
            }

            string missingHint = contextClone.MissingParameters.Count > 0
                ? string.Join(", ", contextClone.MissingParameters)
                : "missing parameters";

            string combinedPrompt = $"{originalPrompt}. User clarification for {missingHint}: {answer}";
            targetSession.OriginalPrompt = combinedPrompt;

            CurrentState = SidebarState.WaitingForAiResponse;
            LoadingMessage = "Re-interpreting with clarification...";
            StatusMessage = "Re-submitting prompt with your clarification to POST /generate/text...";

            var textResult = await _apiClient.GenerateFromTextAsync(combinedPrompt, token);
            if (!IsCurrentRequest(requestGenId))
            {
                return;
            }

            await HandleNewGenerationResultAsync(
                targetSession,
                textResult,
                token,
                requestGenId,
                replaceExistingEntity: !string.IsNullOrWhiteSpace(targetSession.TrackedEntityId));
        });
    }

    public async Task ValidateAndRegenerateAsync()
    {
        if (IsBusy)
        {
            return;
        }

        DesignSessionState targetSession = _activeSession;
        if (IsClarificationRequired)
        {
            CurrentState = SidebarState.ValidationFailed;
            DraftValidationError = "Complete pending clarification before regenerating CAD.";
            StatusMessage = DraftValidationError;
            return;
        }

        if (targetSession.LastSuccessfulSpecification is null && targetSession.ActiveSpecification is null)
        {
            CurrentState = SidebarState.ValidationFailed;
            DraftValidationError = "No active design specification to regenerate. Generate a design first.";
            StatusMessage = DraftValidationError;
            return;
        }

        if (!TryBuildCandidateFromDraft(targetSession, out DesignSpecification? candidate, out string errorMsg) || candidate is null)
        {
            DraftValidationError = errorMsg;
            CurrentState = SidebarState.ValidationFailed;
            StatusMessage = errorMsg;
            return;
        }

        DraftValidationError = string.Empty;

        await ExecuteWithBusyGuardAsync(async (token, requestGenId) =>
        {
            CurrentState = SidebarState.ProcessingRequest;
            LoadingMessage = "Validating edited parameters...";
            StatusMessage = "Validating updated parameters with backend POST /validate...";

            var valResult = await _apiClient.ValidateAsync(candidate, token);
            if (!IsCurrentRequest(requestGenId))
            {
                return;
            }

            if (valResult.IsCancelled)
            {
                RestoreRollbackAfterCancelOrFailure(targetSession, "Regeneration cancelled during validation.", SidebarState.RequestCancelled);
                return;
            }

            if (valResult.IsConnectionFailure)
            {
                HandleConnectionFailure(valResult.ErrorMessage ?? $"Cannot reach backend at {BackendBaseUrl}.");
                return;
            }

            if (!valResult.IsSuccess || valResult.Data is null)
            {
                RestoreRollbackAfterCancelOrFailure(
                    targetSession,
                    valResult.ErrorMessage ?? "Backend validation failed. Previous valid design preserved.",
                    SidebarState.ValidationFailed);
                return;
            }

            if (!valResult.Data.Valid)
            {
                string errText = valResult.Data.Errors.Count > 0
                    ? string.Join(" ", valResult.Data.Errors)
                    : "Edited parameters failed deterministic engineering validation.";
                DraftValidationError = errText;
                RestoreRollbackAfterCancelOrFailure(targetSession, $"{errText} Original CAD preserved.", SidebarState.ValidationFailed);
                return;
            }

            DesignSpecification validatedSpec = valResult.Data.Specification ?? candidate;
            await RegenerateAnalyzeAndCommitAsync(
                targetSession,
                validatedSpec,
                rawJson: null,
                actionLabel: "Regenerated",
                token,
                requestGenId);
        });
    }

    public async Task ApplyModificationAsync()
    {
        if (IsBusy)
        {
            return;
        }

        if (IsClarificationRequired)
        {
            CurrentState = SidebarState.ValidationFailed;
            StatusMessage = "Complete pending clarification before applying modifications.";
            return;
        }

        DesignSessionState targetSession = _activeSession;
        DesignSpecification? baselineSpec = targetSession.LastSuccessfulSpecification;
        if (baselineSpec is null)
        {
            CurrentState = SidebarState.ValidationFailed;
            StatusMessage = "No validated design exists yet. Generate a design before modifying it.";
            return;
        }

        string instruction = ModificationInstructionText?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(instruction))
        {
            CurrentState = SidebarState.ValidationFailed;
            StatusMessage = "Please enter a natural language modification instruction.";
            return;
        }

        DesignSpecification baseClone = baselineSpec.DeepClone();

        await ExecuteWithBusyGuardAsync(async (token, requestGenId) =>
        {
            CurrentState = SidebarState.WaitingForAiResponse;
            LoadingMessage = "Applying modification with AI...";
            StatusMessage = $"Applying modification: \"{instruction}\" via POST /modify...";

            var modifyResult = await _apiClient.ModifyAsync(baseClone, instruction, token);
            if (!IsCurrentRequest(requestGenId))
            {
                return;
            }

            if (modifyResult.IsCancelled)
            {
                RestoreRollbackAfterCancelOrFailure(targetSession, "Modification cancelled. Original design preserved.", SidebarState.RequestCancelled);
                return;
            }

            if (modifyResult.IsConnectionFailure)
            {
                HandleConnectionFailure(modifyResult.ErrorMessage ?? $"Cannot reach backend at {BackendBaseUrl}.");
                return;
            }

            if (modifyResult.IsNotImplemented)
            {
                RestoreRollbackAfterCancelOrFailure(
                    targetSession,
                    "Natural language modification (POST /modify) is not implemented on the backend.",
                    SidebarState.ErrorOccurred);
                return;
            }

            if (modifyResult.IsTimeout)
            {
                RestoreRollbackAfterCancelOrFailure(
                    targetSession,
                    modifyResult.ErrorMessage ?? "Modification request timed out. Original design preserved.",
                    SidebarState.ErrorOccurred);
                return;
            }

            if (!modifyResult.IsSuccess || modifyResult.Data is null)
            {
                RestoreRollbackAfterCancelOrFailure(
                    targetSession,
                    modifyResult.ErrorMessage ?? "Modification failed. Original design preserved.",
                    modifyResult.StatusCode == System.Net.HttpStatusCode.UnprocessableEntity
                        ? SidebarState.ValidationFailed
                        : SidebarState.ErrorOccurred);
                return;
            }

            IsBackendConnected = true;
            DesignSpecification modifiedSpec = modifyResult.Data;
            string status = (modifiedSpec.Status ?? string.Empty).Trim().ToLowerInvariant();

            if (status == "needs_clarification")
            {
                EnterClarificationMode(targetSession, modifiedSpec, modifyResult.RawJson);
                return;
            }

            if (status == "unsupported")
            {
                string msg = modifiedSpec.ClarificationQuestions.Count > 0
                    ? string.Join(" ", modifiedSpec.ClarificationQuestions)
                    : $"Modified geometry '{modifiedSpec.ModelType}' is unsupported.";
                RestoreRollbackAfterCancelOrFailure(targetSession, $"{msg} Original design preserved.", SidebarState.UnsupportedGeometry);
                return;
            }

            if (status is "invalid" or "error")
            {
                string msg = modifiedSpec.ClarificationQuestions.Count > 0
                    ? string.Join(" ", modifiedSpec.ClarificationQuestions)
                    : "Requested modification produced invalid dimensions.";
                RestoreRollbackAfterCancelOrFailure(targetSession, $"{msg} Original design preserved.", SidebarState.ValidationFailed);
                return;
            }

            // Re-validate deterministically before touching CAD or updating UI parameters.
            LoadingMessage = "Validating modified design...";
            var valResult = await _apiClient.ValidateAsync(modifiedSpec, token);
            if (!IsCurrentRequest(requestGenId))
            {
                return;
            }

            if (!valResult.IsSuccess || valResult.Data is null || !valResult.Data.Valid)
            {
                string msg = valResult.Data is { Errors.Count: > 0 }
                    ? string.Join(" ", valResult.Data.Errors)
                    : (valResult.ErrorMessage ?? "Modified design failed deterministic engineering validation.");
                RestoreRollbackAfterCancelOrFailure(targetSession, $"{msg} Original design preserved.", SidebarState.ValidationFailed);
                return;
            }

            DesignSpecification validatedSpec = valResult.Data.Specification ?? modifiedSpec;
            bool committed = await RegenerateAnalyzeAndCommitAsync(
                targetSession,
                validatedSpec,
                modifyResult.RawJson,
                actionLabel: "Modified & regenerated",
                token,
                requestGenId);

            if (committed)
            {
                ModificationInstructionText = string.Empty;
            }
        });
    }

    public void ResetDesign()
    {
        CancelCurrentRequest();
        _requestGenerationId++;

        _activeSession.ResetEditingStateOnly();
        LoadSessionIntoProperties(_activeSession);
        OnPropertyChanged(nameof(DesignRevision));
        OnPropertyChanged(nameof(TrackedEntityIdDisplay));
        OnPropertyChanged(nameof(CurrentValidatedSpecification));
        OnPropertyChanged(nameof(LastSuccessfulSpecification));
        OnPropertyChanged(nameof(CurrentAnalysis));
        OnPropertyChanged(nameof(HasPendingDraftEdits));
        NotifyActionStatesChanged();
    }

    public bool ExportSpecificationJson(string filePath, out string message)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            message = "No export file path was selected.";
            return false;
        }

        DesignSpecification? spec = _activeSession.LastSuccessfulSpecification;
        if (spec is null || !string.Equals(spec.Status, "ready", StringComparison.OrdinalIgnoreCase))
        {
            message = "Only a successfully validated design specification can be exported.";
            StatusMessage = message;
            return false;
        }

        try
        {
            // Serialize solely the clean DesignSpecification contract (never credentials, paths, or drafts).
            DesignSpecification cleanSpec = spec.DeepClone();
            string json = JsonSerializer.Serialize(cleanSpec, PrettyJsonOptions);
            File.WriteAllText(filePath, json);
            message = $"Exported validated specification to '{Path.GetFileName(filePath)}'.";
            StatusMessage = message;
            return true;
        }
        catch (Exception ex)
        {
            message = $"Failed to export specification: {ex.Message}";
            CurrentState = SidebarState.ErrorOccurred;
            StatusMessage = message;
            return false;
        }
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

    public void SwitchActiveDocument(string documentKey, string documentName)
    {
        string normalizedKey = string.IsNullOrWhiteSpace(documentKey) ? "default-doc" : documentKey;
        string normalizedName = string.IsNullOrWhiteSpace(documentName) ? "Untitled Drawing" : documentName;

        // Invalidate pending async UI updates belonging to the previous document context so old responses
        // never leak into the newly focused drawing.
        _requestGenerationId++;

        if (string.Equals(_activeSession.DocumentKey, normalizedKey, StringComparison.Ordinal))
        {
            if (!string.Equals(_activeSession.DocumentName, normalizedName, StringComparison.Ordinal))
            {
                _activeSession.DocumentName = normalizedName;
                OnPropertyChanged(nameof(ActiveDocumentName));
            }
            return;
        }

        SavePropertiesIntoSession(_activeSession);
        _activeSession = GetOrCreateSession(normalizedKey, normalizedName);
        LoadSessionIntoProperties(_activeSession);

        OnPropertyChanged(nameof(ActiveDocumentKey));
        OnPropertyChanged(nameof(ActiveDocumentName));
        OnPropertyChanged(nameof(DesignRevision));
        OnPropertyChanged(nameof(TrackedEntityIdDisplay));
        OnPropertyChanged(nameof(CurrentValidatedSpecification));
        OnPropertyChanged(nameof(LastSuccessfulSpecification));
        OnPropertyChanged(nameof(CurrentAnalysis));
        OnPropertyChanged(nameof(HasPendingDraftEdits));
        NotifyActionStatesChanged();
    }

    private Task ExecutePromptGenerationAsync(string prompt)
    {
        DesignSessionState targetSession = _activeSession;

        return ExecuteWithBusyGuardAsync(async (token, requestGenId) =>
        {
            CurrentState = SidebarState.ProcessingRequest;
            LoadingMessage = "Checking backend...";
            StatusMessage = "Sending design prompt to backend...";

            var health = await _connectionService.RefreshAsync(token);
            if (!IsCurrentRequest(requestGenId))
            {
                return;
            }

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
            if (!IsCurrentRequest(requestGenId))
            {
                return;
            }

            await HandleNewGenerationResultAsync(targetSession, result, token, requestGenId, replaceExistingEntity: false);
        });
    }

    private async Task ExecuteWithBusyGuardAsync(Func<CancellationToken, long, Task> work)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        _activeRequestCts?.Dispose();
        _activeRequestCts = new CancellationTokenSource();
        long requestGenId = ++_requestGenerationId;

        try
        {
            await work(_activeRequestCts.Token, requestGenId);
        }
        catch (Exception ex)
        {
            if (IsCurrentRequest(requestGenId))
            {
                CurrentState = SidebarState.ErrorOccurred;
                WorkflowStage = DesignWorkflowStage.FailedOperation;
                StatusMessage = $"Unexpected error: {ex.Message}";
            }
        }
        finally
        {
            LoadingMessage = string.Empty;
            IsBusy = false;
            _activeRequestCts?.Dispose();
            _activeRequestCts = null;
        }
    }

    private bool IsCurrentRequest(long requestGenId) => requestGenId == _requestGenerationId;

    private async Task HandleNewGenerationResultAsync(
        DesignSessionState targetSession,
        ApiResult<DesignSpecification> result,
        CancellationToken cancellationToken,
        long requestGenId,
        bool replaceExistingEntity)
    {
        if (result.IsCancelled)
        {
            CurrentState = SidebarState.RequestCancelled;
            StatusMessage = "Request cancelled.";
            return;
        }

        if (result.IsConnectionFailure)
        {
            HandleConnectionFailure(result.ErrorMessage ?? $"Cannot reach backend at {BackendBaseUrl}.");
            return;
        }

        if (result.IsTimeout)
        {
            CurrentState = SidebarState.ErrorOccurred;
            WorkflowStage = DesignWorkflowStage.FailedOperation;
            StatusMessage = result.ErrorMessage ?? "AI request timed out.";
            return;
        }

        if (!result.IsSuccess || result.Data is null)
        {
            CurrentState = SidebarState.ErrorOccurred;
            WorkflowStage = DesignWorkflowStage.FailedOperation;
            StatusMessage = result.ErrorMessage ?? "Backend request failed.";
            return;
        }

        IsBackendConnected = true;
        DesignSpecification spec = result.Data;
        targetSession.ActiveSpecification = spec.DeepClone();
        DraftValidationError = string.Empty;

        string status = (spec.Status ?? string.Empty).Trim().ToLowerInvariant();
        switch (status)
        {
            case "needs_clarification":
                EnterClarificationMode(targetSession, spec, result.RawJson);
                return;

            case "unsupported":
                IsClarificationRequired = false;
                WorkflowStage = DesignWorkflowStage.FailedOperation;
                CurrentState = SidebarState.UnsupportedGeometry;
                PopulateDesignDisplay(targetSession, spec, result.RawJson, reloadDraft: true);
                DisplayValidationStatus = "Unsupported geometry";
                ClearAnalysisDisplay(targetSession, "Analysis unavailable for unsupported geometry.");
                StatusMessage = spec.ClarificationQuestions.Count > 0
                    ? string.Join(" ", spec.ClarificationQuestions)
                    : $"Geometry '{spec.ModelType}' is not supported.";
                return;

            case "invalid":
            case "error":
                IsClarificationRequired = false;
                WorkflowStage = DesignWorkflowStage.FailedOperation;
                CurrentState = SidebarState.ValidationFailed;
                PopulateDesignDisplay(targetSession, spec, result.RawJson, reloadDraft: true);
                DisplayValidationStatus = "Invalid parameters";
                ClearAnalysisDisplay(targetSession, "Analysis unavailable: invalid parameters.");
                StatusMessage = spec.ClarificationQuestions.Count > 0
                    ? string.Join(" ", spec.ClarificationQuestions)
                    : "Design parameters are invalid and cannot be sent to CAD.";
                return;
        }

        IsClarificationRequired = false;
        ClarificationAnswerText = string.Empty;
        PopulateDesignDisplay(targetSession, spec, result.RawJson, reloadDraft: true);

        CurrentState = SidebarState.ParametersExtracted;
        LoadingMessage = "Validating parameters...";

        var valResult = await _apiClient.ValidateAsync(spec, cancellationToken);
        if (!IsCurrentRequest(requestGenId))
        {
            return;
        }

        if (valResult.IsCancelled)
        {
            CurrentState = SidebarState.RequestCancelled;
            StatusMessage = "Request cancelled during validation.";
            return;
        }

        if (!valResult.IsSuccess || valResult.Data is null)
        {
            CurrentState = SidebarState.ErrorOccurred;
            WorkflowStage = DesignWorkflowStage.FailedOperation;
            DisplayValidationStatus = "Validation request failed";
            StatusMessage = valResult.ErrorMessage ?? "Failed to validate extracted design parameters.";
            return;
        }

        if (!valResult.Data.Valid)
        {
            CurrentState = SidebarState.ValidationFailed;
            WorkflowStage = DesignWorkflowStage.FailedOperation;
            DisplayValidationStatus = "Validation failed";
            StatusMessage = valResult.Data.Errors.Count > 0
                ? string.Join(" ", valResult.Data.Errors)
                : "Design failed deterministic engineering validation.";
            return;
        }

        DesignSpecification validatedSpec = valResult.Data.Specification ?? spec;
        string? previousEntityId = replaceExistingEntity ? targetSession.TrackedEntityId : null;

        await ExecuteCadAndAnalysisCommitAsync(
            targetSession,
            validatedSpec,
            result.RawJson,
            actionLabel: replaceExistingEntity ? "Generated (updated from clarification)" : "CAD generated",
            previousEntityId,
            cancellationToken,
            requestGenId,
            preservePreviousOnFailure: replaceExistingEntity);
    }

    private async Task<bool> RegenerateAnalyzeAndCommitAsync(
        DesignSessionState targetSession,
        DesignSpecification validatedSpec,
        string? rawJson,
        string actionLabel,
        CancellationToken cancellationToken,
        long requestGenId)
    {
        return await ExecuteCadAndAnalysisCommitAsync(
            targetSession,
            validatedSpec,
            rawJson,
            actionLabel,
            targetSession.TrackedEntityId,
            cancellationToken,
            requestGenId,
            preservePreviousOnFailure: true);
    }

    private async Task<bool> ExecuteCadAndAnalysisCommitAsync(
        DesignSessionState targetSession,
        DesignSpecification validatedSpec,
        string? rawJson,
        string actionLabel,
        string? previousEntityId,
        CancellationToken cancellationToken,
        long requestGenId,
        bool preservePreviousOnFailure)
    {
        // Guard against active drawing changes that happened while waiting on backend HTTP calls.
        ActiveDrawingInfo currentDrawing = _documentContextProvider.GetActiveDrawing();
        if (currentDrawing.HasActiveDocument &&
            !string.Equals(currentDrawing.DocumentKey, targetSession.DocumentKey, StringComparison.Ordinal))
        {
            string switchMsg = $"Active drawing switched to '{currentDrawing.DocumentName}' during request. CAD generation aborted to avoid modifying another drawing.";
            if (preservePreviousOnFailure && targetSession.LastSuccessfulSpecification is not null)
            {
                RestoreRollbackAfterCancelOrFailure(targetSession, switchMsg, SidebarState.ErrorOccurred);
            }
            else
            {
                CurrentState = SidebarState.ErrorOccurred;
                WorkflowStage = DesignWorkflowStage.FailedOperation;
                StatusMessage = switchMsg;
            }
            return false;
        }

        if (!string.IsNullOrWhiteSpace(targetSession.TrackedDocumentKey) &&
            !string.Equals(targetSession.TrackedDocumentKey, targetSession.DocumentKey, StringComparison.Ordinal))
        {
            previousEntityId = null;
        }

        WorkflowStage = DesignWorkflowStage.Validated;
        CurrentState = SidebarState.GeneratingCad;
        LoadingMessage = string.IsNullOrWhiteSpace(previousEntityId)
            ? "Generating AutoCAD geometry..."
            : "Regenerating AutoCAD geometry...";
        StatusMessage = $"Parameters validated for {FormatModelType(validatedSpec.ModelType)}. Executing CAD operation...";

        CadGenerationOutcome cadOutcome = string.IsNullOrWhiteSpace(previousEntityId) && targetSession.LastSuccessfulSpecification is null
            ? _cadService.RegenerateGeometry(validatedSpec, targetSession.DocumentKey, null)
            : _cadService.RegenerateGeometry(validatedSpec, targetSession.DocumentKey, previousEntityId);

        if (!cadOutcome.Succeeded)
        {
            SidebarState failState = cadOutcome.IsUnsupported
                ? SidebarState.UnsupportedGeometry
                : SidebarState.ErrorOccurred;

            if (preservePreviousOnFailure && targetSession.LastSuccessfulSpecification is not null)
            {
                RestoreRollbackAfterCancelOrFailure(targetSession, cadOutcome.Message, failState);
            }
            else
            {
                CurrentState = failState;
                WorkflowStage = DesignWorkflowStage.FailedOperation;
                StatusMessage = cadOutcome.Message;
            }
            return false;
        }

        // Promote validated & CAD-generated state atomically.
        targetSession.ActiveSpecification = validatedSpec.DeepClone();
        targetSession.LastSuccessfulSpecification = validatedSpec.DeepClone();
        targetSession.TrackedDocumentKey = cadOutcome.DocumentKey ?? targetSession.DocumentKey;
        if (!string.IsNullOrWhiteSpace(cadOutcome.EntityId))
        {
            targetSession.TrackedEntityId = cadOutcome.EntityId;
        }
        targetSession.Revision++;

        IsClarificationRequired = false;
        ClarificationAnswerText = string.Empty;
        DraftValidationError = string.Empty;

        PopulateDesignDisplay(targetSession, validatedSpec, rawJson, reloadDraft: true);
        DisplayValidationStatus = "Valid (Ready)";
        WorkflowStage = DesignWorkflowStage.Generated;
        OnPropertyChanged(nameof(DesignRevision));
        OnPropertyChanged(nameof(TrackedEntityIdDisplay));
        OnPropertyChanged(nameof(CurrentValidatedSpecification));
        OnPropertyChanged(nameof(LastSuccessfulSpecification));
        OnPropertyChanged(nameof(HasPendingDraftEdits));
        NotifyActionStatesChanged();

        // Refresh engineering analysis after successful geometry creation/regeneration.
        LoadingMessage = "Refreshing engineering analysis...";
        var analysisResult = await _apiClient.AnalyzeAsync(validatedSpec, cancellationToken);
        if (!IsCurrentRequest(requestGenId))
        {
            return true;
        }

        string volNote = cadOutcome.MeasuredVolume.HasValue
            ? $" Volume: {cadOutcome.MeasuredVolume.Value:N2} mm³."
            : string.Empty;
        string missingEntityNote = cadOutcome.PreviousEntityMissing
            ? " Note: previously generated object was no longer present in the drawing, so a fresh replacement solid was created."
            : string.Empty;

        if (analysisResult.IsSuccess && analysisResult.Data is { Valid: true } analysis)
        {
            ApplyAnalysisResult(targetSession, analysis);
            CurrentState = SidebarState.CadGeneratedSuccessfully;
            StatusMessage = $"{actionLabel}: {cadOutcome.Message}{volNote}{missingEntityNote}";
        }
        else
        {
            string analysisErr = analysisResult.ErrorMessage ?? "Engineering analysis endpoint returned an invalid/unavailable result.";
            ClearAnalysisDisplay(targetSession, $"Analysis unavailable: {analysisErr}", analysisError: analysisErr);
            CurrentState = SidebarState.CadGeneratedSuccessfully;
            StatusMessage = $"{actionLabel}: {cadOutcome.Message}{volNote}{missingEntityNote} (Engineering analysis unavailable: {analysisErr})";
        }

        return true;
    }

    private void EnterClarificationMode(
        DesignSessionState targetSession,
        DesignSpecification spec,
        string? rawJson)
    {
        targetSession.ActiveSpecification = spec.DeepClone();
        PopulateDesignDisplay(targetSession, spec, rawJson, reloadDraft: true);

        WorkflowStage = DesignWorkflowStage.ClarificationRequired;
        CurrentState = SidebarState.ClarificationRequired;
        IsClarificationRequired = true;
        MissingParametersText = spec.MissingParameters.Count > 0
            ? string.Join(", ", spec.MissingParameters)
            : "Additional dimensions required";
        ClarificationQuestionsText = spec.ClarificationQuestions.Count > 0
            ? string.Join("\n", spec.ClarificationQuestions)
            : $"Please specify: {MissingParametersText}";
        DisplayValidationStatus = "Clarification required";
        ClearAnalysisDisplay(targetSession, "Analysis pending until clarification is completed.");
        StatusMessage = "Additional dimensions are required before generating CAD.";
        NotifyActionStatesChanged();
    }

    private void RestoreRollbackAfterCancelOrFailure(
        DesignSessionState targetSession,
        string message,
        SidebarState failureState)
    {
        if (targetSession.LastSuccessfulSpecification is not null)
        {
            targetSession.ActiveSpecification = targetSession.LastSuccessfulSpecification.DeepClone();
            PopulateDesignDisplay(targetSession, targetSession.LastSuccessfulSpecification, rawJson: null, reloadDraft: true);
            DisplayValidationStatus = "Valid (Original Preserved)";

            if (targetSession.LastAnalysis is not null)
            {
                ApplyAnalysisResult(targetSession, targetSession.LastAnalysis);
            }
        }
        else
        {
            WorkflowStage = DesignWorkflowStage.FailedOperation;
        }

        CurrentState = failureState;
        StatusMessage = message;
        NotifyActionStatesChanged();
    }

    private void HandleConnectionFailure(string message)
    {
        _connectionService.MarkDisconnected(message);
        IsBackendConnected = false;
        BackendStatusText = "Offline";
        CurrentState = SidebarState.BackendDisconnected;
        StatusMessage = message;
    }

    private bool TryBuildCandidateFromDraft(
        DesignSessionState session,
        out DesignSpecification? candidate,
        out string errorMessage)
    {
        candidate = null;
        errorMessage = string.Empty;

        DesignSpecification baseSpec = (session.LastSuccessfulSpecification ?? session.ActiveSpecification)!.DeepClone();
        string modelType = (baseSpec.ModelType ?? string.Empty).Trim().ToLowerInvariant();
        baseSpec.ModelType = modelType;
        baseSpec.Status = "ready";
        baseSpec.MissingParameters = new List<string>();
        baseSpec.ClarificationQuestions = new List<string>();
        baseSpec.Material = string.IsNullOrWhiteSpace(EditMaterial)
            ? "unspecified"
            : EditMaterial.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(baseSpec.Units))
        {
            baseSpec.Units = "mm";
        }

        var updatedParams = new DesignParameters
        {
            AdditionalParameters = baseSpec.Parameters.AdditionalParameters is null
                ? null
                : new Dictionary<string, JsonElement>(baseSpec.Parameters.AdditionalParameters)
        };

        switch (modelType)
        {
            case "rectangular_plate":
                if (!TryParseRequiredPositiveDouble(EditLength, "length", out double rpLen, out errorMessage) ||
                    !TryParseRequiredPositiveDouble(EditWidth, "width", out double rpWid, out errorMessage) ||
                    !TryParseRequiredPositiveDouble(EditThickness, "thickness", out double rpThk, out errorMessage))
                {
                    return false;
                }
                updatedParams.Length = rpLen;
                updatedParams.Width = rpWid;
                updatedParams.Thickness = rpThk;
                break;

            case "box":
                if (!TryParseRequiredPositiveDouble(EditLength, "length", out double boxLen, out errorMessage) ||
                    !TryParseRequiredPositiveDouble(EditWidth, "width", out double boxWid, out errorMessage) ||
                    !TryParseRequiredPositiveDouble(EditHeight, "height", out double boxHgt, out errorMessage))
                {
                    return false;
                }
                updatedParams.Length = boxLen;
                updatedParams.Width = boxWid;
                updatedParams.Thickness = boxHgt;
                updatedParams.Height = boxHgt;
                break;

            case "mounting_plate":
                if (!TryParseRequiredPositiveDouble(EditLength, "length", out double mpLen, out errorMessage) ||
                    !TryParseRequiredPositiveDouble(EditWidth, "width", out double mpWid, out errorMessage) ||
                    !TryParseRequiredPositiveDouble(EditThickness, "thickness", out double mpThk, out errorMessage) ||
                    !TryParseOptionalNonNegativeInt(EditHoleCount, "hole_count", out int? mpHoleCount, out errorMessage) ||
                    !TryParseOptionalPositiveDouble(EditHoleDiameter, "hole_diameter", out double? mpHoleDia, out errorMessage) ||
                    !TryParseOptionalPositiveDouble(EditEdgeOffset, "edge_offset", out double? mpEdgeOffset, out errorMessage))
                {
                    return false;
                }

                updatedParams.Length = mpLen;
                updatedParams.Width = mpWid;
                updatedParams.Thickness = mpThk;
                updatedParams.HoleCount = mpHoleCount;
                updatedParams.HoleDiameter = mpHoleDia;
                updatedParams.EdgeOffset = mpEdgeOffset;

                if (session.Draft.PreservedHolePositions is { Count: > 0 } existingHoles &&
                    (!mpHoleCount.HasValue || mpHoleCount.Value == existingHoles.Count) &&
                    !mpEdgeOffset.HasValue)
                {
                    updatedParams.HolePositions = existingHoles.Select(h => h.DeepClone()).ToList();
                }

                int effectiveHoles = mpHoleCount ?? updatedParams.HolePositions?.Count ?? 0;
                if (effectiveHoles > 0 && !mpHoleDia.HasValue)
                {
                    errorMessage = "Parameter 'hole_diameter' is required when hole count > 0.";
                    return false;
                }
                if (effectiveHoles == 4 && !mpEdgeOffset.HasValue && updatedParams.HolePositions is null)
                {
                    errorMessage = "Parameter 'edge_offset' is required for a 4-hole mounting plate.";
                    return false;
                }
                break;

            case "cylinder":
                if (!TryParseRequiredPositiveDouble(EditHeight, "height", out double cylHgt, out errorMessage) ||
                    !TryParseOptionalPositiveDouble(EditRadius, "radius", out double? cylRad, out errorMessage) ||
                    !TryParseOptionalPositiveDouble(EditDiameter, "diameter", out double? cylDia, out errorMessage))
                {
                    return false;
                }

                if (!cylRad.HasValue && !cylDia.HasValue)
                {
                    errorMessage = "Cylinder requires either 'radius' or 'diameter'.";
                    return false;
                }

                updatedParams.Height = cylHgt;
                updatedParams.Radius = cylRad;
                updatedParams.Diameter = cylDia;
                break;

            case "l_bracket":
                if (!TryParseRequiredPositiveDouble(EditLength, "length", out double lbLen, out errorMessage) ||
                    !TryParseRequiredPositiveDouble(EditWidth, "width", out double lbWid, out errorMessage) ||
                    !TryParseRequiredPositiveDouble(EditHeight, "height", out double lbHgt, out errorMessage) ||
                    !TryParseRequiredPositiveDouble(EditThickness, "thickness", out double lbThk, out errorMessage))
                {
                    return false;
                }
                updatedParams.Length = lbLen;
                updatedParams.Width = lbWid;
                updatedParams.Height = lbHgt;
                updatedParams.Thickness = lbThk;
                break;

            case "circular_flange":
                if (!TryParseRequiredPositiveDouble(EditOuterDiameter, "outer_diameter", out double flOd, out errorMessage) ||
                    !TryParseRequiredPositiveDouble(EditInnerDiameter, "inner_diameter", out double flId, out errorMessage) ||
                    !TryParseRequiredPositiveDouble(EditThickness, "thickness", out double flThk, out errorMessage) ||
                    !TryParseOptionalNonNegativeInt(EditBoltHoleCount, "bolt_hole_count", out int? flBoltCount, out errorMessage) ||
                    !TryParseOptionalPositiveDouble(EditBoltHoleDiameter, "bolt_hole_diameter", out double? flBoltDia, out errorMessage) ||
                    !TryParseOptionalPositiveDouble(EditBoltCircleDiameter, "bolt_circle_diameter", out double? flPcd, out errorMessage))
                {
                    return false;
                }

                if ((flBoltCount ?? 0) > 0)
                {
                    if (!flBoltDia.HasValue)
                    {
                        errorMessage = "Parameter 'bolt_hole_diameter' is required when bolt hole count > 0.";
                        return false;
                    }
                    if (!flPcd.HasValue)
                    {
                        errorMessage = "Parameter 'bolt_circle_diameter' is required when bolt hole count > 0.";
                        return false;
                    }
                }

                updatedParams.OuterDiameter = flOd;
                updatedParams.InnerDiameter = flId;
                updatedParams.Thickness = flThk;
                updatedParams.BoltHoleCount = flBoltCount;
                updatedParams.BoltHoleDiameter = flBoltDia;
                updatedParams.BoltCircleDiameter = flPcd;
                break;

            default:
                errorMessage = $"Editing parameters for '{modelType}' is not supported.";
                return false;
        }

        baseSpec.Parameters = updatedParams;
        candidate = baseSpec;
        return true;
    }

    private static bool TryParseRequiredPositiveDouble(
        string raw,
        string fieldName,
        out double value,
        out string errorMessage)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(raw))
        {
            errorMessage = $"Parameter '{fieldName}' is required and cannot be empty.";
            return false;
        }

        if (!double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) ||
            !double.IsFinite(value))
        {
            errorMessage = $"Parameter '{fieldName}' must be a valid finite number.";
            return false;
        }

        if (value <= 0)
        {
            errorMessage = $"Parameter '{fieldName}' must be greater than 0 (received {value}).";
            return false;
        }

        errorMessage = string.Empty;
        return true;
    }

    private static bool TryParseOptionalPositiveDouble(
        string raw,
        string fieldName,
        out double? value,
        out string errorMessage)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            errorMessage = string.Empty;
            return true;
        }

        if (!TryParseRequiredPositiveDouble(raw, fieldName, out double parsed, out errorMessage))
        {
            return false;
        }

        value = parsed;
        return true;
    }

    private static bool TryParseOptionalNonNegativeInt(
        string raw,
        string fieldName,
        out int? value,
        out string errorMessage)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            errorMessage = string.Empty;
            return true;
        }

        if (!int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
        {
            errorMessage = $"Parameter '{fieldName}' must be a whole integer (no decimals or text).";
            return false;
        }

        if (parsed < 0)
        {
            errorMessage = $"Parameter '{fieldName}' cannot be negative (received {parsed}).";
            return false;
        }

        value = parsed;
        errorMessage = string.Empty;
        return true;
    }

    private void PopulateDesignDisplay(
        DesignSessionState session,
        DesignSpecification spec,
        string? rawJson,
        bool reloadDraft)
    {
        var p = spec.Parameters ?? new DesignParameters();
        string modelKey = (spec.ModelType ?? string.Empty).Trim().ToLowerInvariant();
        HasDesignParameters = true;

        DisplayModelType = FormatModelType(spec.ModelType);
        DisplayUnits = string.IsNullOrWhiteSpace(spec.Units) ? "Not specified" : spec.Units;
        DisplayMaterial = FormatMaterial(spec.Material);
        DisplayValidationStatus = spec.Status;

        DisplayLength = FormatDimension(p.Length, spec.Units);
        DisplayWidth = FormatDimension(p.Width, spec.Units);
        DisplayThickness = FormatDimension(p.Thickness ?? (modelKey == "box" ? p.Height : null), spec.Units);

        double? effectiveHeight = modelKey == "box" ? (p.Height ?? p.Thickness) : p.Height;
        HasHeight = effectiveHeight.HasValue || modelKey is "cylinder" or "l_bracket" or "box";
        DisplayHeight = FormatDimension(effectiveHeight, spec.Units);

        HasRadius = p.Radius.HasValue;
        DisplayRadius = FormatDimension(p.Radius, spec.Units);

        HasDiameter = p.Diameter.HasValue;
        DisplayDiameter = FormatDimension(p.Diameter, spec.Units);

        HasHoleFields = p.HoleCount.HasValue || p.HoleDiameter.HasValue || p.EdgeOffset.HasValue || p.HolePositions is { Count: > 0 };
        DisplayHoleCount = p.HoleCount.HasValue
            ? p.HoleCount.Value.ToString(CultureInfo.InvariantCulture)
            : "Not specified";
        DisplayHoleDiameter = FormatDimension(p.HoleDiameter, spec.Units);
        DisplayEdgeOffset = FormatDimension(p.EdgeOffset, spec.Units);

        UpdateShapeEditorVisibility(modelKey, p);

        if (reloadDraft)
        {
            _isLoadingDraft = true;
            try
            {
                session.Draft.LoadFrom(spec);
                // For Box, keep EditHeight synchronized from Thickness/Height so Height editor shows cleanly.
                if (modelKey == "box" && string.IsNullOrWhiteSpace(session.Draft.Height) && !string.IsNullOrWhiteSpace(session.Draft.Thickness))
                {
                    session.Draft.Height = session.Draft.Thickness;
                }
                CopyDraftToBindableProperties(session.Draft);
            }
            finally
            {
                _isLoadingDraft = false;
            }
        }

        RawJsonPreview = !string.IsNullOrWhiteSpace(rawJson)
            ? FormatPrettyJson(rawJson)
            : JsonSerializer.Serialize(spec, PrettyJsonOptions);

        NotifyActionStatesChanged();
    }

    private void UpdateShapeEditorVisibility(string modelKey, DesignParameters p)
    {
        ShowLengthWidthFields = modelKey is "rectangular_plate" or "box" or "mounting_plate" or "l_bracket";
        ShowThicknessField = modelKey is "rectangular_plate" or "mounting_plate" or "l_bracket" or "circular_flange" or "flange";
        ShowHeightField = modelKey is "cylinder" or "l_bracket" or "box";
        ShowCylinderFields = modelKey == "cylinder";
        ShowMountingHoleFields = modelKey == "mounting_plate";
        ShowFlangeFields = modelKey is "circular_flange" or "flange";

        if (modelKey == "mounting_plate" && p.HolePositions is { Count: > 0 } holePositions)
        {
            HasExplicitHolePositions = true;
            ExplicitHolePositionsSummary = "Explicit coordinates (preserved): " + string.Join(
                ", ",
                holePositions.Select(hp => $"({hp.X:0.##}, {hp.Y:0.##})"));
        }
        else
        {
            HasExplicitHolePositions = false;
            ExplicitHolePositionsSummary = string.Empty;
        }
    }

    private void ApplyAnalysisResult(DesignSessionState session, AnalysisResponse analysis)
    {
        session.LastAnalysis = analysis;
        session.LastAnalysisError = null;
        OnPropertyChanged(nameof(CurrentAnalysis));

        AnalysisStatusText = analysis.Valid ? "Verified" : "Unavailable";
        AnalysisModelDisplay = FormatModelType(analysis.ModelType);
        AnalysisMaterialDisplay = FormatMaterial(analysis.Material);
        AnalysisAreaDisplay = $"{analysis.AreaMm2:N2} mm² ({analysis.AreaMeaning})";
        AnalysisGrossVolumeDisplay = $"{analysis.GrossVolumeMm3:N4} mm³";
        AnalysisRemovedVolumeDisplay = $"{analysis.RemovedVolumeMm3:N4} mm³";
        AnalysisNetVolumeDisplay = $"{analysis.NetVolumeMm3:N4} mm³";
        AnalysisDensityDisplay = analysis.MaterialDensityKgM3.HasValue
            ? $"{analysis.MaterialDensityKgM3.Value:N0} kg/m³"
            : "Unknown";
        AnalysisMassDisplay = analysis.EstimatedMassGrams.HasValue
            ? $"{analysis.EstimatedMassGrams.Value:N4} g"
            : "Unavailable (density unknown)";
        AnalysisWarningsText = analysis.Warnings.Count > 0 ? string.Join("\n", analysis.Warnings) : string.Empty;
        AnalysisAssumptionsText = analysis.Assumptions.Count > 0 ? string.Join("\n", analysis.Assumptions) : string.Empty;

        string massSummary = analysis.EstimatedMassGrams.HasValue
            ? $" | Est. Mass: {analysis.EstimatedMassGrams.Value:F2} g"
            : " | Mass: Unavailable";
        DisplayAnalysisSummary = $"Net Volume: {analysis.NetVolumeMm3:N2} mm³{massSummary}";
        HasAnalysisSummary = true;
    }

    private void ClearAnalysisDisplay(DesignSessionState session, string statusText, string? analysisError = null)
    {
        session.LastAnalysis = null;
        session.LastAnalysisError = analysisError;
        OnPropertyChanged(nameof(CurrentAnalysis));

        AnalysisStatusText = statusText;
        AnalysisModelDisplay = "-";
        AnalysisMaterialDisplay = "-";
        AnalysisAreaDisplay = "-";
        AnalysisGrossVolumeDisplay = "-";
        AnalysisRemovedVolumeDisplay = "-";
        AnalysisNetVolumeDisplay = "-";
        AnalysisDensityDisplay = "-";
        AnalysisMassDisplay = "-";
        AnalysisWarningsText = string.Empty;
        AnalysisAssumptionsText = string.Empty;
        DisplayAnalysisSummary = string.Empty;
        HasAnalysisSummary = false;
    }

    private void SetDraftField(ref string field, string value, Action<EditableParameterDraft, string> applyToDraft)
    {
        if (!SetProperty(ref field, value) || _isLoadingDraft)
        {
            return;
        }

        applyToDraft(_activeSession.Draft, value);
        _activeSession.Draft.HasPendingEdits = true;
        DraftValidationError = string.Empty;

        if (_activeSession.LastSuccessfulSpecification is not null || _activeSession.ActiveSpecification is not null)
        {
            WorkflowStage = DesignWorkflowStage.ModifiedAwaitingValidation;
        }

        OnPropertyChanged(nameof(HasPendingDraftEdits));
        NotifyActionStatesChanged();
    }

    private void CopyDraftToBindableProperties(EditableParameterDraft draft)
    {
        SetProperty(ref _editLength, draft.Length, nameof(EditLength));
        SetProperty(ref _editWidth, draft.Width, nameof(EditWidth));
        SetProperty(ref _editThickness, draft.Thickness, nameof(EditThickness));
        SetProperty(ref _editHeight, draft.Height, nameof(EditHeight));
        SetProperty(ref _editRadius, draft.Radius, nameof(EditRadius));
        SetProperty(ref _editDiameter, draft.Diameter, nameof(EditDiameter));
        SetProperty(ref _editHoleCount, draft.HoleCount, nameof(EditHoleCount));
        SetProperty(ref _editHoleDiameter, draft.HoleDiameter, nameof(EditHoleDiameter));
        SetProperty(ref _editEdgeOffset, draft.EdgeOffset, nameof(EditEdgeOffset));
        SetProperty(ref _editOuterDiameter, draft.OuterDiameter, nameof(EditOuterDiameter));
        SetProperty(ref _editInnerDiameter, draft.InnerDiameter, nameof(EditInnerDiameter));
        SetProperty(ref _editBoltHoleCount, draft.BoltHoleCount, nameof(EditBoltHoleCount));
        SetProperty(ref _editBoltHoleDiameter, draft.BoltHoleDiameter, nameof(EditBoltHoleDiameter));
        SetProperty(ref _editBoltCircleDiameter, draft.BoltCircleDiameter, nameof(EditBoltCircleDiameter));
        SetProperty(ref _editMaterial, string.IsNullOrWhiteSpace(draft.Material) ? "unspecified" : draft.Material, nameof(EditMaterial));
    }

    private void SavePropertiesIntoSession(DesignSessionState session)
    {
        session.PromptText = PromptText;
        session.ModificationInstructionText = ModificationInstructionText;
        session.ClarificationAnswerText = ClarificationAnswerText;
        session.StatusMessage = StatusMessage;
        session.SidebarState = CurrentState;
        session.WorkflowStage = WorkflowStage;
    }

    private void LoadSessionIntoProperties(DesignSessionState session)
    {
        _isLoadingDraft = true;
        try
        {
            SetProperty(ref _promptText, session.PromptText, nameof(PromptText));
            SetProperty(ref _modificationInstructionText, session.ModificationInstructionText, nameof(ModificationInstructionText));
            SetProperty(ref _selectedSketchPath, session.SelectedSketchPath, nameof(SelectedSketchPath));
            OnPropertyChanged(nameof(HasSketch));
            SetProperty(ref _selectedSketchFileName, session.SelectedSketchFileName, nameof(SelectedSketchFileName));
            SetProperty(ref _sketchPreviewImage, session.SketchPreviewImage, nameof(SketchPreviewImage));

            SetProperty(ref _isClarificationRequired, session.IsClarificationRequired, nameof(IsClarificationRequired));
            SetProperty(ref _missingParametersText, session.MissingParametersText, nameof(MissingParametersText));
            SetProperty(ref _clarificationQuestionsText, session.ClarificationQuestionsText, nameof(ClarificationQuestionsText));
            SetProperty(ref _clarificationAnswerText, session.ClarificationAnswerText, nameof(ClarificationAnswerText));
            SetProperty(ref _draftValidationError, session.DraftValidationError, nameof(DraftValidationError));
            OnPropertyChanged(nameof(HasDraftValidationError));

            SetProperty(ref _currentState, session.SidebarState, nameof(CurrentState));
            OnPropertyChanged(nameof(StateDisplayLabel));
            SetProperty(ref _workflowStage, session.WorkflowStage, nameof(WorkflowStage));
            OnPropertyChanged(nameof(WorkflowStageLabel));
            SetProperty(ref _statusMessage, session.StatusMessage, nameof(StatusMessage));

            DesignSpecification? spec = session.ActiveSpecification ?? session.LastSuccessfulSpecification;
            if (spec is not null)
            {
                PopulateDesignDisplay(session, spec, session.RawJsonPreview, reloadDraft: false);
                CopyDraftToBindableProperties(session.Draft);
            }
            else
            {
                HasDesignParameters = false;
                DisplayModelType = "Not specified";
                DisplayLength = "Not specified";
                DisplayWidth = "Not specified";
                DisplayThickness = "Not specified";
                DisplayHeight = "Not specified";
                DisplayRadius = "Not specified";
                DisplayDiameter = "Not specified";
                DisplayHoleCount = "Not specified";
                DisplayHoleDiameter = "Not specified";
                DisplayEdgeOffset = "Not specified";
                DisplayMaterial = "Not specified";
                DisplayUnits = "Not specified";
                DisplayValidationStatus = "Not validated";
                RawJsonPreview = string.Empty;
                HasHeight = false;
                HasRadius = false;
                HasDiameter = false;
                HasHoleFields = false;
                ShowLengthWidthFields = false;
                ShowThicknessField = false;
                ShowHeightField = false;
                ShowCylinderFields = false;
                ShowMountingHoleFields = false;
                ShowFlangeFields = false;
                HasExplicitHolePositions = false;
                ExplicitHolePositionsSummary = string.Empty;
                CopyDraftToBindableProperties(session.Draft);
            }

            if (session.LastAnalysis is not null)
            {
                ApplyAnalysisResult(session, session.LastAnalysis);
            }
            else
            {
                ClearAnalysisDisplay(session, session.AnalysisStatusText, session.LastAnalysisError);
            }
        }
        finally
        {
            _isLoadingDraft = false;
        }
    }

    private DesignSessionState GetOrCreateSession(string documentKey, string documentName)
    {
        if (!_sessions.TryGetValue(documentKey, out DesignSessionState? session))
        {
            session = new DesignSessionState(documentKey, documentName);
            _sessions[documentKey] = session;
        }
        else if (!string.IsNullOrWhiteSpace(documentName))
        {
            session.DocumentName = documentName;
        }

        return session;
    }

    private void OnProviderActiveDrawingChanged(object? sender, ActiveDrawingInfo info)
    {
        SwitchActiveDocument(info.DocumentKey, info.DocumentName);
    }

    private void OnProviderDrawingClosed(object? sender, string documentKey)
    {
        if (!string.IsNullOrWhiteSpace(documentKey) &&
            !string.Equals(documentKey, _activeSession.DocumentKey, StringComparison.Ordinal))
        {
            _sessions.Remove(documentKey);
        }
    }

    private void NotifyActionStatesChanged()
    {
        OnPropertyChanged(nameof(CanGenerate));
        OnPropertyChanged(nameof(CanCancel));
        OnPropertyChanged(nameof(CanEditOrRegenerate));
        OnPropertyChanged(nameof(CanApplyModification));
        OnPropertyChanged(nameof(CanExportSpecification));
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
        _documentContextProvider.ActiveDrawingChanged -= OnProviderActiveDrawingChanged;
        _documentContextProvider.DrawingClosed -= OnProviderDrawingClosed;
        _documentContextProvider.Dispose();
        _activeRequestCts?.Cancel();
        _activeRequestCts?.Dispose();
        _apiClient.Dispose();
    }

    private sealed class FallbackDocumentContextProvider : IDocumentContextProvider
    {
        private static readonly ActiveDrawingInfo DefaultDoc = new(true, "default-doc", "Drawing1.dwg");
        public event EventHandler<ActiveDrawingInfo>? ActiveDrawingChanged { add { } remove { } }
        public event EventHandler<string>? DrawingClosed { add { } remove { } }
        public ActiveDrawingInfo GetActiveDrawing() => DefaultDoc;
        public void Dispose() { }
    }
}
