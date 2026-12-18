using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DesignSim.Core.Features;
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
public sealed partial class MainViewModel : INotifyPropertyChanged, IDisposable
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
        "abs_plastic",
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
    private bool _isAiProviderAvailable = true;
    private bool _isDatabaseAvailable = true;
    private string _backendStatusText = "Checking...";
    private string _loadingMessage = string.Empty;
    private string _elapsedProcessingText = string.Empty;
    private bool _reviewSketchBeforeGenerate = true;
    private string _historySearchText = string.Empty;
    private HistoryItemDto? _selectedBackendHistoryItem;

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
    private string _parameterDiffText = string.Empty;
    private DesignRevisionEntry? _selectedRevisionEntry;

    public ObservableCollection<EditableHoleCoordinateItem> EditableHoleCoordinates { get; } = new();
    public ObservableCollection<DesignRevisionEntry> RevisionHistory { get; } = new();
    public ObservableCollection<HistoryItemDto> BackendHistoryItems { get; } = new();

    // Clarification & validation error banners
    private bool _isClarificationRequired;
    private string _missingParametersText = string.Empty;
    private string _clarificationQuestionsText = string.Empty;
    private string _clarificationAnswerText = string.Empty;
    private string _errorBannerTitle = string.Empty;
    private string _validationErrorsText = string.Empty;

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
    public string BackendSyncStatusText => _activeSession.BackendSyncStatus;
    public string TrackedEntityIdDisplay =>
        string.IsNullOrWhiteSpace(_activeSession.TrackedEntityId)
            ? "None"
            : _activeSession.TrackedEntityIds.Count > 1
                ? $"{_activeSession.TrackedEntityId} (+{_activeSession.TrackedEntityIds.Count - 1} more)"
                : _activeSession.TrackedEntityId!;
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
                OnPropertyChanged(nameof(IsInternalExecutionError));
                OnPropertyChanged(nameof(ShowClarificationInputControls));
                OnPropertyChanged(nameof(ShowInternalRetryButton));
                OnPropertyChanged(nameof(CorrectionPanelTitle));
                NotifyUiPresentationChanged();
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
        DesignWorkflowStage.ParametersExtractedReview => "Sketch Review Required",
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
                _activeSession.IsBusy = value;
                NotifyActionStatesChanged();
            }
        }
    }

    public bool CanGenerate => !IsBusy;
    public bool IsIdle => !IsBusy;
    public bool CanInterpretSketch => HasSketch && !IsBusy;
    public bool CanRemoveSketch => HasSketch && !IsBusy;
    public bool CanCancel => IsBusy;
    public bool CanEditOrRegenerate => !IsBusy && !IsClarificationRequired && (_activeSession.LastSuccessfulSpecification is not null || _activeSession.IsReviewPending);
    public bool CanDiscardDraftEdits => !IsBusy && (_activeSession.Draft.HasPendingEdits || _activeSession.IsReviewPending) && (_activeSession.LastSuccessfulSpecification is not null || _activeSession.ActiveSpecification is not null);
    public bool CanApplyModification => !IsBusy && !IsClarificationRequired && (_activeSession.LastSuccessfulSpecification is not null || _activeSession.LastCommittedFeatureSpecification is not null);
    public bool CanUndoModification => !IsBusy && !IsClarificationRequired && _activeSession.RevisionHistory.Count >= 2;
    public bool CanRestoreSelectedRevision => !IsBusy && !IsClarificationRequired && SelectedRevisionEntry is not null && !SelectedRevisionEntry.IsCurrent;
    public bool CanExportSpecification => !IsBusy && (_activeSession.LastSuccessfulSpecification is not null || _activeSession.LastCommittedFeatureSpecification is not null);
    public bool CanExportCadGeometry => !IsBusy && !string.IsNullOrWhiteSpace(_activeSession.TrackedEntityId);
    public bool HasPendingBackendSync => _activeSession.HasPendingBackendSync;
    public bool CanRetryBackendSync => !IsBusy && _activeSession.HasPendingBackendSync;
    public bool HasBackendHistory => BackendHistoryItems.Count > 0;
    public bool CanLoadSelectedBackendDesign => !IsBusy && SelectedBackendHistoryItem is not null;
    public bool HasPendingDraftEdits => _activeSession.Draft.HasPendingEdits;
    public bool IsReviewPending => _activeSession.IsReviewPending;
    public bool ReviewSketchBeforeGenerate { get => _reviewSketchBeforeGenerate; set => SetProperty(ref _reviewSketchBeforeGenerate, value); }
    public string ValidateActionButtonLabel => _activeSession.IsReviewPending &&
        _activeSession.LastSuccessfulSpecification is null &&
        _activeSession.LastCommittedFeatureSpecification is null
        ? "Validate & Generate CAD"
        : "Validate & Regenerate CAD";

    public string LoadingMessage { get => _loadingMessage; private set { if (SetProperty(ref _loadingMessage, value)) _activeSession.LoadingMessage = value; } }
    public string ElapsedProcessingText { get => _elapsedProcessingText; private set { if (SetProperty(ref _elapsedProcessingText, value)) _activeSession.ElapsedProcessingText = value; } }

    public string? SelectedSketchPath
    {
        get => _selectedSketchPath;
        private set
        {
            if (SetProperty(ref _selectedSketchPath, value))
            {
                _activeSession.SelectedSketchPath = value;
                OnPropertyChanged(nameof(HasSketch));
                NotifyUiPresentationChanged();
            }
        }
    }

    public bool HasSketch => !string.IsNullOrWhiteSpace(SelectedSketchPath);
    public string SelectedSketchFileName { get => _selectedSketchFileName; private set { if (SetProperty(ref _selectedSketchFileName, value)) _activeSession.SelectedSketchFileName = value; } }
    public ImageSource? SketchPreviewImage { get => _sketchPreviewImage; private set { if (SetProperty(ref _sketchPreviewImage, value)) _activeSession.SketchPreviewImage = value; } }

    public bool IsBackendConnected { get => _isBackendConnected; private set { if (SetProperty(ref _isBackendConnected, value)) NotifyUiPresentationChanged(); } }
    public bool IsAiProviderAvailable { get => _isAiProviderAvailable; private set { if (SetProperty(ref _isAiProviderAvailable, value)) NotifyUiPresentationChanged(); } }
    public bool IsDatabaseAvailable { get => _isDatabaseAvailable; private set { if (SetProperty(ref _isDatabaseAvailable, value)) NotifyUiPresentationChanged(); } }
    public bool IsCheckingBackend { get => _isCheckingBackend; private set { if (SetProperty(ref _isCheckingBackend, value)) NotifyUiPresentationChanged(); } }
    public string HistorySearchText { get => _historySearchText; set => SetProperty(ref _historySearchText, value); }
    public HistoryItemDto? SelectedBackendHistoryItem
    {
        get => _selectedBackendHistoryItem;
        set
        {
            if (SetProperty(ref _selectedBackendHistoryItem, value))
            {
                OnPropertyChanged(nameof(CanLoadSelectedBackendDesign));
            }
        }
    }
    public string BackendStatusText { get => _backendStatusText; private set => SetProperty(ref _backendStatusText, value); }
    public string StatusMessage { get => _statusMessage; private set { if (SetProperty(ref _statusMessage, value)) { _activeSession.StatusMessage = value; NotifyStatusToneChanged(); } } }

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
                NotifyUiPresentationChanged();
            }
        }
    }

    public bool HasDraftValidationError => !string.IsNullOrWhiteSpace(DraftValidationError);

    public string ParameterDiffText
    {
        get => _parameterDiffText;
        private set
        {
            if (SetProperty(ref _parameterDiffText, value))
            {
                _activeSession.ParameterDiffText = value;
                OnPropertyChanged(nameof(HasParameterDiff));
            }
        }
    }

    public bool HasParameterDiff => !string.IsNullOrWhiteSpace(ParameterDiffText);
    public bool HasRevisionHistory => RevisionHistory.Count > 0;

    public DesignRevisionEntry? SelectedRevisionEntry
    {
        get => _selectedRevisionEntry;
        set
        {
            if (SetProperty(ref _selectedRevisionEntry, value))
            {
                _activeSession.SelectedRevisionNumber = value?.Revision;
                OnPropertyChanged(nameof(CanRestoreSelectedRevision));
                OnPropertyChanged(nameof(RestoreRevisionTooltip));
            }
        }
    }

    public bool IsClarificationRequired
    {
        get => _isClarificationRequired;
        private set
        {
            if (SetProperty(ref _isClarificationRequired, value))
            {
                _activeSession.IsClarificationRequired = value;
                OnPropertyChanged(nameof(IsInternalExecutionError));
                OnPropertyChanged(nameof(ShowClarificationInputControls));
                OnPropertyChanged(nameof(ShowInternalRetryButton));
                OnPropertyChanged(nameof(ShowClarificationOrCorrectionPanel));
                OnPropertyChanged(nameof(CorrectionPanelTitle));
                NotifyActionStatesChanged();
            }
        }
    }

    public string ErrorBannerTitle
    {
        get => _errorBannerTitle;
        private set
        {
            if (SetProperty(ref _errorBannerTitle, value))
            {
                _activeSession.ErrorBannerTitle = value;
                OnPropertyChanged(nameof(HasValidationErrorBanner));
                OnPropertyChanged(nameof(IsInternalExecutionError));
                OnPropertyChanged(nameof(ShowClarificationInputControls));
                OnPropertyChanged(nameof(ShowInternalRetryButton));
                OnPropertyChanged(nameof(ShowClarificationOrCorrectionPanel));
                OnPropertyChanged(nameof(CorrectionPanelTitle));
                NotifyUiPresentationChanged();
            }
        }
    }

    public bool HasValidationErrorBanner => !string.IsNullOrWhiteSpace(ErrorBannerTitle);
    public bool HasValidationErrorsText => !string.IsNullOrWhiteSpace(ValidationErrorsText);
    public bool HasClarificationQuestionsText => !string.IsNullOrWhiteSpace(ClarificationQuestionsText);
    public bool IsInternalExecutionError => CurrentState == SidebarState.ErrorOccurred && !IsClarificationRequired && HasValidationErrorBanner;
    public bool ShowClarificationOrCorrectionPanel => IsClarificationRequired || HasValidationErrorBanner || HasValidationErrorsText;
    public bool ShowClarificationInputControls => IsClarificationRequired || (HasValidationErrorBanner && !IsInternalExecutionError);
    public bool ShowInternalRetryButton => IsInternalExecutionError && HasFeatureGraph;
    public string CorrectionPanelTitle => IsInternalExecutionError
        ? ErrorBannerTitle
        : (HasValidationErrorBanner
            ? $"{ErrorBannerTitle} — Correction Required"
            : "Clarification Required");

    public string ValidationErrorsText { get => _validationErrorsText; private set { if (SetProperty(ref _validationErrorsText, value)) { _activeSession.ValidationErrorsText = value; OnPropertyChanged(nameof(HasValidationErrorsText)); OnPropertyChanged(nameof(ShowClarificationOrCorrectionPanel)); NotifyStatusToneChanged(); } } }
    public bool HasMissingParametersText => !string.IsNullOrWhiteSpace(MissingParametersText);

    public string MissingParametersText { get => _missingParametersText; private set { if (SetProperty(ref _missingParametersText, value)) { _activeSession.MissingParametersText = value; OnPropertyChanged(nameof(HasMissingParametersText)); } } }
    public string ClarificationQuestionsText { get => _clarificationQuestionsText; private set { if (SetProperty(ref _clarificationQuestionsText, value)) { _activeSession.ClarificationQuestionsText = value; OnPropertyChanged(nameof(HasClarificationQuestionsText)); } } }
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
            IsAiProviderAvailable = result.IsAiProviderAvailable;
            IsDatabaseAvailable = result.IsDatabaseAvailable;
            BackendStatusText = result.StatusText;
            UpdateProviderDiagnostics(result);

            if (!result.IsConnected)
            {
                if (!IsBusy)
                {
                    CurrentState = SidebarState.BackendDisconnected;
                    StatusMessage = result.ErrorMessage ?? $"Backend at {BackendBaseUrl} is offline.";
                }
            }
            else if (!result.IsDatabaseAvailable && !IsBusy)
            {
                CurrentState = _activeSession.LastSuccessfulSpecification is not null
                    ? SidebarState.CadGeneratedSuccessfully
                    : SidebarState.Ready;
                StatusMessage = $"Connected to backend ({BackendBaseUrl}), but SQLite storage is unavailable ({result.StatusText}).";
            }
            else if (!result.IsAiProviderAvailable && !IsBusy)
            {
                CurrentState = _activeSession.LastSuccessfulSpecification is not null
                    ? SidebarState.CadGeneratedSuccessfully
                    : SidebarState.Ready;
                StatusMessage = $"Connected to backend ({BackendBaseUrl}), but configured AI provider is currently unavailable ({result.StatusText}).";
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
            byte[] imageBytes = File.ReadAllBytes(filePath);
            using var ms = new MemoryStream(imageBytes);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = 320;
            bitmap.StreamSource = ms;
            bitmap.EndInit();
            bitmap.Freeze();

            SelectedSketchPath = filePath;
            SelectedSketchFileName = Path.GetFileName(filePath);
            SketchPreviewImage = bitmap;
            CurrentState = SidebarState.Ready;
            StatusMessage = $"Sketch '{SelectedSketchFileName}' loaded ({fileLength / 1024.0:F1} KB). Click 'Interpret Sketch (Review)' or 'Generate CAD'.";
        }
        catch (Exception ex)
        {
            CurrentState = SidebarState.ErrorOccurred;
            StatusMessage = $"Unable to load sketch preview (file may be corrupted): {ex.Message}";
        }
    }

    public void RemoveSketch()
    {
        SelectedSketchPath = null;
        SelectedSketchFileName = "No sketch selected.";
        SketchPreviewImage = null;
        StatusMessage = "Sketch removed.";
    }

    public Task InterpretSketchForReviewAsync() => UploadSketchToBackendAsync(reviewBeforeGenerate: true);

    public Task UploadSketchToBackendAsync() => UploadSketchToBackendAsync(reviewBeforeGenerate: ReviewSketchBeforeGenerate);

    public async Task UploadSketchToBackendAsync(bool reviewBeforeGenerate)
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
        targetSession.InputSourceType = "sketch";
        targetSession.OriginalPrompt = additionalPrompt?.Trim() ?? string.Empty;

        await ExecuteForSessionAsync(targetSession, async (token, requestGenId) =>
        {
            ClearClarificationAndErrors(targetSession);
            SetSessionStatus(targetSession, SidebarState.ProcessingRequest, null,
                "Sending sketch to POST /generate/image...",
                "Uploading and interpreting sketch...");

            var result = await _apiClient.GenerateFromImageAsync(sketchPath!, additionalPrompt, token);
            if (!IsSessionRequestValid(targetSession, requestGenId))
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

            await HandleNewGenerationResultAsync(
                targetSession,
                result,
                token,
                requestGenId,
                replaceExistingEntity: false,
                pauseForReview: reviewBeforeGenerate,
                operationLabel: "Sketch Generation");
        });
    }

    public Task GenerateCadAsync()
    {
        DesignSessionState targetSession = _activeSession;
        if (targetSession.IsBusy)
        {
            return Task.CompletedTask;
        }

        if (HasSketch)
        {
            return UploadSketchToBackendAsync();
        }

        string trimmedPrompt = PromptText?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedPrompt))
        {
            ClearClarificationAndErrors(targetSession);
            SetSessionStatus(targetSession, SidebarState.ValidationFailed, null,
                "Please enter a design prompt (or upload a sketch) before generating CAD.");
            return Task.CompletedTask;
        }

        targetSession.InputSourceType = "text";
        targetSession.OriginalPrompt = trimmedPrompt;
        return GenerateWithFeatureRoutingAsync(trimmedPrompt);
    }

    public async Task SubmitClarificationAsync()
    {
        DesignSessionState targetSession = _activeSession;
        if (targetSession.IsBusy)
        {
            return;
        }

        string answer = ClarificationAnswerText?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(answer))
        {
            SetSessionStatus(targetSession, SidebarState.ValidationFailed, null,
                "Please enter a clarification answer before submitting.");
            return;
        }

        string originalPrompt = string.IsNullOrWhiteSpace(targetSession.OriginalPrompt)
            ? targetSession.PromptText.Trim()
            : targetSession.OriginalPrompt;

        // Feature-graph clarification path (bearing housing, enclosure, panel, etc.)
        if (targetSession.ActiveSpecification is null && targetSession.ActiveFeatureSpecification is not null)
        {
            string combinedFeaturePrompt = string.IsNullOrWhiteSpace(originalPrompt)
                ? answer
                : $"{originalPrompt}\nClarification provided by user: {answer}";

            await ExecuteForSessionAsync(targetSession, async (token, requestGenId) =>
            {
                SetSessionStatus(targetSession, SidebarState.WaitingForAiResponse, null,
                    "Submitting clarification to POST /features/plan...",
                    "Re-planning with your clarification...");

                var planReq = new FeaturePlanRequestDto
                {
                    Prompt = combinedFeaturePrompt,
                    Mode = "auto",
                    DesignId = targetSession.DesignId,
                    Name = targetSession.DocumentName,
                    ExpectedRevision = targetSession.BackendRevision > 0 ? targetSession.BackendRevision : null,
                    OperationId = $"fclar-{Guid.NewGuid():N}"
                };

                ApiResult<FeaturePlanResponseDto> planResult = await _apiClient.PlanFeaturesAsync(planReq, token);
                if (!IsSessionRequestValid(targetSession, requestGenId)) return;

                if (planResult.StatusCode == HttpStatusCode.Conflict)
                {
                    planResult = await TryRecoverRevisionConflictAsync(
                        targetSession,
                        planResult,
                        retryRev => _apiClient.PlanFeaturesAsync(
                            new FeaturePlanRequestDto
                            {
                                Prompt = combinedFeaturePrompt,
                                Mode = "auto",
                                DesignId = targetSession.DesignId,
                                Name = targetSession.DocumentName,
                                ExpectedRevision = retryRev > 0 ? retryRev : null,
                                OperationId = $"fclar-{Guid.NewGuid():N}"
                            },
                            token),
                        requestGenId,
                        token);
                    if (!IsSessionRequestValid(targetSession, requestGenId)) return;
                }

                if (planResult.IsCancelled)
                {
                    SetSessionStatus(targetSession, SidebarState.RequestCancelled, targetSession.WorkflowStage, "Clarification request cancelled.");
                    return;
                }
                if (!planResult.IsSuccess || planResult.Data is null)
                {
                    string err = planResult.ErrorMessage ?? "Feature clarification failed.";
                    ClearClarificationAndErrors(targetSession);
                    SetSessionErrorBanner(targetSession, "Clarification Failed", err);
                    SetSessionStatus(targetSession, SidebarState.ErrorOccurred, DesignWorkflowStage.FailedOperation, err);
                    return;
                }

                if (!string.IsNullOrWhiteSpace(planResult.DesignId ?? planResult.Data.DesignId))
                    targetSession.DesignId = (planResult.DesignId ?? planResult.Data.DesignId)!;
                if (!string.IsNullOrWhiteSpace(planResult.RevisionId ?? planResult.Data.RevisionId))
                    targetSession.PendingBackendRevisionId = planResult.RevisionId ?? planResult.Data.RevisionId;
                if ((planResult.BackendRevision ?? planResult.Data.Revision).HasValue)
                    targetSession.BackendRevision = (planResult.BackendRevision ?? planResult.Data.Revision)!.Value;

                targetSession.OriginalPrompt = combinedFeaturePrompt;
                await HandleFeaturePlanResultAsync(targetSession, planResult.Data, token, requestGenId, operationType: "Feature Clarification", instruction: answer);
            });
            return;
        }

        DesignSpecification? clarifyContext = targetSession.ActiveSpecification;
        if (clarifyContext is null)
        {
            ClearClarificationAndErrors(targetSession);
            SetSessionErrorBanner(targetSession, "Clarification Unavailable", "No active clarification context found. Please click Generate CAD first.");
            SetSessionStatus(targetSession, SidebarState.ErrorOccurred, null, "No active clarification context found. Please click Generate CAD first.");
            return;
        }

        DesignSpecification contextClone = clarifyContext.DeepClone();

        await ExecuteForSessionAsync(targetSession, async (token, requestGenId) =>
        {
            SetSessionStatus(targetSession, SidebarState.ProcessingRequest, null,
                "Submitting clarification response to POST /clarify...",
                "Submitting clarification...");

            var answers = new Dictionary<string, string> { ["clarification"] = answer };
            string clarOpId = $"clar-{Guid.NewGuid():N}";
            var clarifyResult = await _apiClient.ClarifyAsync(
                contextClone,
                answers,
                originalPrompt,
                targetSession.DesignId,
                targetSession.BackendRevision,
                clarOpId,
                token);
            if (!IsSessionRequestValid(targetSession, requestGenId))
            {
                return;
            }

            if (clarifyResult.StatusCode == HttpStatusCode.Conflict)
            {
                clarifyResult = await TryRecoverRevisionConflictAsync(
                    targetSession,
                    clarifyResult,
                    retryRev => _apiClient.ClarifyAsync(
                        contextClone,
                        answers,
                        originalPrompt,
                        targetSession.DesignId,
                        retryRev,
                        $"clar-{Guid.NewGuid():N}",
                        token),
                    requestGenId,
                    token);
                if (!IsSessionRequestValid(targetSession, requestGenId))
                {
                    return;
                }
                if (clarifyResult.StatusCode == HttpStatusCode.Conflict)
                {
                    RestoreRollbackAfterCancelOrFailure(
                        targetSession,
                        clarifyResult.ErrorMessage ?? "Design revision conflict during clarification. Current state preserved.",
                        SidebarState.ErrorOccurred);
                    return;
                }
            }

            if (!string.IsNullOrWhiteSpace(clarifyResult.DesignId))
            {
                targetSession.DesignId = clarifyResult.DesignId!;
            }
            if (!string.IsNullOrWhiteSpace(clarifyResult.RevisionId))
            {
                targetSession.PendingBackendRevisionId = clarifyResult.RevisionId;
            }
            if (clarifyResult.BackendRevision.HasValue)
            {
                targetSession.BackendRevision = clarifyResult.BackendRevision.Value;
            }

            if (!clarifyResult.IsNotImplemented)
            {
                await HandleNewGenerationResultAsync(
                    targetSession,
                    clarifyResult,
                    token,
                    requestGenId,
                    replaceExistingEntity: !string.IsNullOrWhiteSpace(targetSession.TrackedEntityId),
                    pauseForReview: targetSession.InputSourceType == "sketch" && ReviewSketchBeforeGenerate && targetSession.LastSuccessfulSpecification is null,
                    operationLabel: "Clarification");
                return;
            }

            string missingHint = contextClone.MissingParameters.Count > 0
                ? string.Join(", ", contextClone.MissingParameters)
                : "missing parameters";

            string combinedPrompt = $"{originalPrompt}. User clarification for {missingHint}: {answer}";
            targetSession.OriginalPrompt = combinedPrompt;

            SetSessionStatus(targetSession, SidebarState.WaitingForAiResponse, null,
                "Re-submitting prompt with your clarification to POST /generate/text...",
                "Re-interpreting with clarification...");

            var textResult = await _apiClient.GenerateFromTextAsync(combinedPrompt, token);
            if (!IsSessionRequestValid(targetSession, requestGenId))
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

        await ExecuteForSessionAsync(targetSession, async (token, requestGenId) =>
        {
            SetSessionStatus(targetSession, SidebarState.ProcessingRequest, null,
                "Validating updated parameters with backend POST /validate...",
                "Validating edited parameters...");

            var valResult = await _apiClient.ValidateAsync(candidate, token);
            if (!IsSessionRequestValid(targetSession, requestGenId))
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
                if (IsSessionActive(targetSession))
                {
                    HandleConnectionFailure(valResult.ErrorMessage ?? $"Cannot reach backend at {BackendBaseUrl}.");
                }
                else
                {
                    SetSessionStatus(targetSession, SidebarState.BackendDisconnected, null, valResult.ErrorMessage ?? $"Cannot reach backend at {BackendBaseUrl}.");
                }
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
                    ? string.Join("\n", valResult.Data.Errors)
                    : "Edited parameters failed deterministic engineering validation.";
                targetSession.DraftValidationError = errText;
                if (IsSessionActive(targetSession))
                {
                    DraftValidationError = errText;
                }
                SetSessionErrorBanner(targetSession, "Incorrect Dimensions", errText);
                RestoreRollbackAfterCancelOrFailure(targetSession, $"{errText} Original CAD preserved.", SidebarState.ValidationFailed);
                return;
            }

            DesignSpecification validatedSpec = valResult.Data.Specification ?? candidate;
            bool isInitialReviewCommit = targetSession.IsReviewPending && targetSession.LastSuccessfulSpecification is null;
            string opLabel = isInitialReviewCommit ? "Generated from reviewed sketch" : "Regenerated";
            string opType = isInitialReviewCommit ? "Sketch Generation" : "Parameter Edit";
            ParameterDiffText = ParameterComparisonHelper.BuildComparisonSummary(targetSession.LastSuccessfulSpecification, validatedSpec);

            await RegenerateAnalyzeAndCommitAsync(
                targetSession,
                validatedSpec,
                rawJson: null,
                actionLabel: opLabel,
                operationType: opType,
                operationInstruction: targetSession.OriginalPrompt,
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
            if (targetSession.LastCommittedFeatureSpecification is not null || FeatureEditor.HasFeatureGraph)
            {
                await ApplyFeatureModificationAsync();
                return;
            }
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

        await ExecuteForSessionAsync(targetSession, async (token, requestGenId) =>
        {
            ClearClarificationAndErrors(targetSession);
            SetSessionStatus(targetSession, SidebarState.WaitingForAiResponse, null,
                $"Applying modification: \"{instruction}\" via POST /modify...",
                "Applying modification with AI...");

            var modifyResult = await _apiClient.ModifyAsync(
                baseClone,
                instruction,
                targetSession.DesignId,
                targetSession.BackendRevision,
                $"mod-{Guid.NewGuid():N}",
                token);
            if (!IsSessionRequestValid(targetSession, requestGenId))
            {
                return;
            }

            if (modifyResult.StatusCode == HttpStatusCode.Conflict)
            {
                modifyResult = await TryRecoverRevisionConflictAsync(
                    targetSession,
                    modifyResult,
                    retryRev => _apiClient.ModifyAsync(
                        baseClone,
                        instruction,
                        targetSession.DesignId,
                        retryRev,
                        $"mod-{Guid.NewGuid():N}",
                        token),
                    requestGenId,
                    token);
                if (!IsSessionRequestValid(targetSession, requestGenId))
                {
                    return;
                }
                if (modifyResult.StatusCode == HttpStatusCode.Conflict)
                {
                    RestoreRollbackAfterCancelOrFailure(
                        targetSession,
                        modifyResult.ErrorMessage ?? "Stale revision rejected by backend (HTTP 409). Original geometry preserved.",
                        SidebarState.ErrorOccurred);
                    return;
                }
            }

            if (!string.IsNullOrWhiteSpace(modifyResult.DesignId))
            {
                targetSession.DesignId = modifyResult.DesignId!;
            }
            if (!string.IsNullOrWhiteSpace(modifyResult.RevisionId))
            {
                targetSession.PendingBackendRevisionId = modifyResult.RevisionId;
            }
            if (modifyResult.BackendRevision.HasValue)
            {
                targetSession.BackendRevision = modifyResult.BackendRevision.Value;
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
            if (!IsSessionRequestValid(targetSession, requestGenId))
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
            ParameterDiffText = ParameterComparisonHelper.BuildComparisonSummary(baseClone, validatedSpec);
            bool committed = await RegenerateAnalyzeAndCommitAsync(
                targetSession,
                validatedSpec,
                modifyResult.RawJson,
                actionLabel: "Modified & regenerated",
                operationType: "NL Modification",
                operationInstruction: instruction,
                token,
                requestGenId);

            if (committed)
            {
                ModificationInstructionText = string.Empty;
            }
        });
    }

    public void ClearInputs()
    {
        if (IsBusy)
        {
            return;
        }

        _activeSession.ClearInputFieldsOnly();
        PromptText = string.Empty;
        ModificationInstructionText = string.Empty;
        SelectedSketchPath = null;
        SelectedSketchFileName = "No sketch selected.";
        SketchPreviewImage = null;
        StatusMessage = _activeSession.StatusMessage;
        NotifyActionStatesChanged();
    }

    public void DiscardDraftEdits()
    {
        if (IsBusy)
        {
            return;
        }

        DesignSpecification? baseline = _activeSession.LastSuccessfulSpecification ?? _activeSession.ActiveSpecification;
        if (baseline is null)
        {
            return;
        }

        DraftValidationError = string.Empty;
        PopulateDesignDisplay(_activeSession, baseline, rawJson: null, reloadDraft: true);
        if (_activeSession.LastSuccessfulSpecification is not null)
        {
            WorkflowStage = DesignWorkflowStage.Generated;
            CurrentState = SidebarState.CadGeneratedSuccessfully;
            StatusMessage = "Pending parameter edits discarded; restored committed specification values.";
        }
        else
        {
            WorkflowStage = _activeSession.IsReviewPending
                ? DesignWorkflowStage.ParametersExtractedReview
                : DesignWorkflowStage.Draft;
            CurrentState = SidebarState.ParametersExtracted;
            StatusMessage = "Edits restored to initial interpreted values.";
        }

        ParameterDiffText = string.Empty;
        NotifyActionStatesChanged();
    }

    public void CancelClarification()
    {
        if (IsBusy)
        {
            return;
        }

        ClearClarificationAndErrors(_activeSession);
        _activeSession.IsReviewPending = false;

        if (_activeSession.LastSuccessfulSpecification is not null)
        {
            RestoreRollbackAfterCancelOrFailure(
                _activeSession,
                "Clarification dismissed. Restored last committed design without generating geometry.",
                SidebarState.CadGeneratedSuccessfully);
            WorkflowStage = DesignWorkflowStage.Generated;
        }
        else if (_activeSession.LastCommittedFeatureSpecification is not null)
        {
            _activeSession.ActiveFeatureSpecification = _activeSession.LastCommittedFeatureSpecification.DeepClone();
            SyncFeatureEditorFromSession(_activeSession);
            SetSessionStatus(
                _activeSession,
                SidebarState.CadGeneratedSuccessfully,
                DesignWorkflowStage.Generated,
                "Clarification dismissed. Restored last committed design without generating geometry.");
        }
        else
        {
            SetSessionStatus(
                _activeSession,
                SidebarState.Ready,
                DesignWorkflowStage.Draft,
                "Clarification dismissed. No CAD geometry was generated.");
        }

        NotifyActionStatesChanged();
    }

    public void SwitchToExplicitHoleCoordinates()
    {
        if (IsBusy || !ShowMountingHoleFields)
        {
            return;
        }

        if (!TryParseRequiredPositiveDouble(EditLength, "length", out double len, out _) ||
            !TryParseRequiredPositiveDouble(EditWidth, "width", out double wid, out _))
        {
            DraftValidationError = "Valid positive plate length and width are required before generating explicit hole coordinates.";
            return;
        }

        double offset = double.TryParse(EditEdgeOffset, NumberStyles.Float, CultureInfo.InvariantCulture, out double eo) && eo > 0
            ? eo
            : 10.0;

        var defaultPoints = new List<HolePosition>
        {
            new() { X = offset, Y = offset },
            new() { X = Math.Max(offset, len - offset), Y = offset },
            new() { X = Math.Max(offset, len - offset), Y = Math.Max(offset, wid - offset) },
            new() { X = offset, Y = Math.Max(offset, wid - offset) }
        };

        LoadHoleCoordinateCollection(_activeSession, defaultPoints);
        _activeSession.Draft.HasPendingEdits = true;
        DraftValidationError = string.Empty;
        UpdateDraftDiffPreview();
        NotifyActionStatesChanged();
    }

    public void ClearExplicitHoleCoordinates()
    {
        if (IsBusy)
        {
            return;
        }

        _activeSession.Draft.PreservedHolePositions = null;
        _activeSession.Draft.HolePositionTextPairs.Clear();
        EditableHoleCoordinates.Clear();
        HasExplicitHolePositions = false;
        ExplicitHolePositionsSummary = string.Empty;
        _activeSession.Draft.HasPendingEdits = true;
        UpdateDraftDiffPreview();
        NotifyActionStatesChanged();
    }

    public Task UndoLastModificationAsync()
    {
        if (IsBusy || _activeSession.RevisionHistory.Count < 2)
        {
            return Task.CompletedTask;
        }

        DesignRevisionEntry targetEntry = _activeSession.RevisionHistory[^2];
        return RestoreRevisionInternalAsync(targetEntry, $"Undo Last (to Rev {targetEntry.Revision})");
    }

    public Task RestoreSelectedRevisionAsync()
    {
        if (IsBusy || SelectedRevisionEntry is null || SelectedRevisionEntry.IsCurrent)
        {
            return Task.CompletedTask;
        }

        return RestoreRevisionInternalAsync(SelectedRevisionEntry, $"Revision Restore (from Rev {SelectedRevisionEntry.Revision})");
    }

    private static bool TryExtractFeatureSpecFromRaw(string? rawJson, out FeatureDesignSpecification? featureSpec)
    {
        featureSpec = null;
        if (string.IsNullOrWhiteSpace(rawJson)) return false;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(rawJson);
            if (!doc.RootElement.TryGetProperty("revision", out JsonElement revEl)) return false;
            if (!revEl.TryGetProperty("specification", out JsonElement specEl)) return false;
            if (specEl.TryGetProperty("representation", out JsonElement reprEl) &&
                string.Equals(reprEl.GetString(), "feature_graph", StringComparison.OrdinalIgnoreCase))
            {
                featureSpec = JsonSerializer.Deserialize<FeatureDesignSpecification>(specEl.GetRawText());
                return featureSpec is not null;
            }
        }
        catch
        {
            // Ignore raw extraction failures and fall back cleanly to local snapshot.
        }
        return false;
    }

    private Task RestoreRevisionInternalAsync(DesignRevisionEntry entry, string operationType)
    {
        DesignSessionState targetSession = _activeSession;
        if (!_activeSession.RevisionHistory.Contains(entry))
        {
            CurrentState = SidebarState.ValidationFailed;
            StatusMessage = "Selected revision does not belong to the active drawing session.";
            return Task.CompletedTask;
        }

        if (entry.FeatureSpecification is not null)
        {
            FeatureDesignSpecification candidateFeatureSpec = entry.FeatureSpecification.DeepClone();
            return ExecuteWithBusyGuardAsync(async (token, requestGenId) =>
            {
                FeatureDesignSpecification restoredFeatureSpec = candidateFeatureSpec;
                List<string> execOrder = new();

                if (!string.IsNullOrWhiteSpace(entry.BackendRevisionId))
                {
                    CurrentState = SidebarState.ProcessingRequest;
                    LoadingMessage = $"Restoring persisted Feature Rev {entry.Revision}...";
                    StatusMessage = $"Requesting safe zero-AI revision restoration for Rev {entry.Revision}...";

                    var restoreResult = await _apiClient.RestoreRevisionAsync(
                        targetSession.DesignId,
                        entry.BackendRevisionId!,
                        new RevisionRestoreRequest
                        {
                            ExpectedBaseRevision = targetSession.BackendRevision > 0 ? targetSession.BackendRevision : null,
                            OperationId = $"restore-{entry.BackendRevisionId}-{Guid.NewGuid():N}"[..32]
                        },
                        token);
                    if (!IsSessionRequestValid(targetSession, requestGenId)) return;

                    if (restoreResult.StatusCode == HttpStatusCode.Conflict)
                    {
                        RestoreRollbackAfterCancelOrFailure(
                            targetSession,
                            restoreResult.ErrorMessage ?? "Stale revision conflict during restore (HTTP 409). Current design preserved.",
                            SidebarState.ErrorOccurred);
                        return;
                    }

                    if (restoreResult.IsSuccess && restoreResult.Data?.Revision is not null)
                    {
                        targetSession.PendingBackendRevisionId = restoreResult.Data.Revision.RevisionId;
                        if (TryExtractFeatureSpecFromRaw(restoreResult.RawJson, out FeatureDesignSpecification? extracted) && extracted is not null)
                        {
                            restoredFeatureSpec = extracted;
                        }
                    }
                    else if (restoreResult.IsConnectionFailure)
                    {
                        HandleConnectionFailure(restoreResult.ErrorMessage ?? $"Cannot reach backend at {BackendBaseUrl}.");
                        return;
                    }
                    else if (restoreResult.StatusCode is not (HttpStatusCode.NotFound or HttpStatusCode.NotImplemented))
                    {
                        RestoreRollbackAfterCancelOrFailure(
                            targetSession,
                            $"{restoreResult.ErrorMessage ?? "Backend rejected revision restoration."} Current design preserved.",
                            SidebarState.ValidationFailed);
                        return;
                    }
                }

                CurrentState = SidebarState.ProcessingRequest;
                LoadingMessage = $"Validating restored Feature Rev {entry.Revision}...";
                ApiResult<FeatureValidateResponseDto> valRes = await _apiClient.ValidateFeaturesAsync(restoredFeatureSpec, token);
                if (!IsSessionRequestValid(targetSession, requestGenId)) return;
                if (valRes.IsConnectionFailure)
                {
                    HandleConnectionFailure(valRes.ErrorMessage ?? $"Cannot reach backend at {BackendBaseUrl}.");
                    return;
                }
                if (!valRes.IsSuccess || valRes.Data is null || !valRes.Data.Valid)
                {
                    string errMsg = valRes.Data is { Errors.Count: > 0 }
                        ? string.Join(" ", valRes.Data.Errors)
                        : (valRes.ErrorMessage ?? "Historical feature revision failed backend validation.");
                    RestoreRollbackAfterCancelOrFailure(targetSession, $"{errMsg} Current design preserved.", SidebarState.ValidationFailed);
                    return;
                }

                restoredFeatureSpec = valRes.Data.Specification ?? restoredFeatureSpec;
                execOrder = valRes.Data.ExecutionOrder.ToList();
                targetSession.ActiveFeatureSpecification = restoredFeatureSpec;
                targetSession.LastFeatureExecutionOrder = execOrder;
                SyncFeatureEditorFromSession(targetSession);

                await ExecuteNativeFeatureAndAnalyzeAsync(
                    targetSession,
                    restoredFeatureSpec,
                    token,
                    requestGenId,
                    operationType: operationType,
                    instruction: entry.Instruction);
            });
        }

        DesignSpecification candidateSpec = entry.Specification.DeepClone();
        DesignSpecification? baseline = targetSession.LastSuccessfulSpecification?.DeepClone();

        return ExecuteWithBusyGuardAsync(async (token, requestGenId) =>
        {
            DesignSpecification validatedSpec;
            if (!string.IsNullOrWhiteSpace(entry.BackendRevisionId))
            {
                CurrentState = SidebarState.ProcessingRequest;
                LoadingMessage = $"Restoring persisted Rev {entry.Revision}...";
                StatusMessage = $"Requesting safe zero-AI revision restoration for Rev {entry.Revision}...";

                var restoreResult = await _apiClient.RestoreRevisionAsync(
                    targetSession.DesignId,
                    entry.BackendRevisionId!,
                    new RevisionRestoreRequest
                    {
                        ExpectedBaseRevision = targetSession.BackendRevision > 0 ? targetSession.BackendRevision : null,
                        OperationId = $"restore-{entry.BackendRevisionId}-{Guid.NewGuid():N}"[..32]
                    },
                    token);
                if (!IsSessionRequestValid(targetSession, requestGenId))
                {
                    return;
                }

                if (restoreResult.StatusCode == HttpStatusCode.Conflict)
                {
                    RestoreRollbackAfterCancelOrFailure(
                        targetSession,
                        restoreResult.ErrorMessage ?? "Stale revision conflict during restore (HTTP 409). Current design preserved.",
                        SidebarState.ErrorOccurred);
                    return;
                }

                if (restoreResult.IsSuccess && restoreResult.Data?.Revision?.Specification is not null)
                {
                    targetSession.PendingBackendRevisionId = restoreResult.Data.Revision.RevisionId;
                    validatedSpec = restoreResult.Data.Revision.Specification;
                }
                else if (restoreResult.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.NotImplemented)
                {
                    var fallbackVal = await _apiClient.ValidateAsync(candidateSpec, token);
                    if (!IsSessionRequestValid(targetSession, requestGenId)) return;
                    if (!fallbackVal.IsSuccess || fallbackVal.Data is null || !fallbackVal.Data.Valid)
                    {
                        RestoreRollbackAfterCancelOrFailure(targetSession, "Historical revision failed validation. Current design preserved.", SidebarState.ValidationFailed);
                        return;
                    }
                    validatedSpec = fallbackVal.Data.Specification ?? candidateSpec;
                }
                else if (restoreResult.IsConnectionFailure)
                {
                    HandleConnectionFailure(restoreResult.ErrorMessage ?? $"Cannot reach backend at {BackendBaseUrl}.");
                    return;
                }
                else
                {
                    RestoreRollbackAfterCancelOrFailure(
                        targetSession,
                        $"{restoreResult.ErrorMessage ?? "Backend rejected revision restoration."} Current design preserved.",
                        SidebarState.ValidationFailed);
                    return;
                }
            }
            else
            {
                CurrentState = SidebarState.ProcessingRequest;
                LoadingMessage = $"Validating Rev {entry.Revision} for restoration...";
                StatusMessage = $"Validating Revision {entry.Revision} before restoring geometry...";

                var valResult = await _apiClient.ValidateAsync(candidateSpec, token);
                if (!IsSessionRequestValid(targetSession, requestGenId))
                {
                    return;
                }

                if (valResult.IsConnectionFailure)
                {
                    HandleConnectionFailure(valResult.ErrorMessage ?? $"Cannot reach backend at {BackendBaseUrl}.");
                    return;
                }

                if (!valResult.IsSuccess || valResult.Data is null || !valResult.Data.Valid)
                {
                    string msg = valResult.Data is { Errors.Count: > 0 }
                        ? string.Join(" ", valResult.Data.Errors)
                        : (valResult.ErrorMessage ?? "Historical revision failed backend validation.");
                    RestoreRollbackAfterCancelOrFailure(targetSession, $"{msg} Current design preserved.", SidebarState.ValidationFailed);
                    return;
                }

                validatedSpec = valResult.Data.Specification ?? candidateSpec;
            }

            ParameterDiffText = ParameterComparisonHelper.BuildComparisonSummary(baseline, validatedSpec);
            await ExecuteCadAndAnalysisCommitAsync(
                targetSession,
                validatedSpec,
                rawJson: null,
                actionLabel: $"Restored Rev {entry.Revision}",
                operationType: operationType,
                operationInstruction: entry.Instruction,
                targetSession.TrackedEntityId,
                token,
                requestGenId,
                preservePreviousOnFailure: true,
                isRestoration: true);
        });
    }

    public async Task<(bool Succeeded, string Message)> ExportEngineeringReportAsync(string? savePath = null)
    {
        if (IsBusy)
        {
            return (false, "Another operation is currently in progress.");
        }

        DesignSessionState targetSession = _activeSession;
        DesignSpecification? committed = targetSession.LastSuccessfulSpecification;
        FeatureDesignSpecification? committedFeature = targetSession.LastCommittedFeatureSpecification;
        bool hasValidLegacy = committed is not null && string.Equals(committed.Status, "ready", StringComparison.OrdinalIgnoreCase);
        bool hasValidFeature = committedFeature is not null && string.Equals(committedFeature.Status, "ready", StringComparison.OrdinalIgnoreCase);
        if (!hasValidLegacy && !hasValidFeature)
        {
            string msg = "Generate and validate a CAD design before exporting an engineering report.";
            StatusMessage = msg;
            return (false, msg);
        }

        object reportSpec = hasValidFeature && (!hasValidLegacy || targetSession.LastCommittedFeatureSpecification is not null)
            ? (object)committedFeature!.DeepClone()
            : committed!.DeepClone();

        string? resultMsg = null;
        bool ok = false;

        await ExecuteForSessionAsync(targetSession, async (token, requestGenId) =>
        {
            SetSessionStatus(targetSession, SidebarState.ProcessingRequest, null, "Requesting engineering report from POST /report...", "Requesting engineering report...");

            string fmt = !string.IsNullOrWhiteSpace(savePath) &&
                (Path.GetExtension(savePath).Equals(".txt", StringComparison.OrdinalIgnoreCase) ||
                 Path.GetExtension(savePath).Equals(".md", StringComparison.OrdinalIgnoreCase))
                ? "text"
                : "json";

            var reportReq = new ReportRequest
            {
                DesignId = !string.IsNullOrWhiteSpace(targetSession.LastConfirmedRevisionId) ? targetSession.DesignId : null,
                RevisionId = targetSession.LastConfirmedRevisionId,
                Specification = reportSpec,
                Format = fmt,
                IncludeHistory = true
            };
            var reportRes = await _apiClient.RequestReportAsync(reportReq, token);
            if (!IsSessionRequestValid(targetSession, requestGenId))
            {
                return;
            }

            if (reportRes.IsNotImplemented)
            {
                resultMsg = "Backend engineering report endpoint (POST /report) is not implemented yet (HTTP 501). Use 'Export JSON' for validated specifications.";
                CurrentState = (_activeSession.LastSuccessfulSpecification is not null || _activeSession.LastCommittedFeatureSpecification is not null)
                    ? SidebarState.CadGeneratedSuccessfully
                    : SidebarState.Ready;
                StatusMessage = resultMsg;
                return;
            }

            if (!reportRes.IsSuccess || string.IsNullOrWhiteSpace(reportRes.Data))
            {
                resultMsg = reportRes.ErrorMessage ?? "Engineering report generation failed on the backend.";
                CurrentState = SidebarState.ErrorOccurred;
                StatusMessage = resultMsg;
                return;
            }

            if (!string.IsNullOrWhiteSpace(savePath))
            {
                string contentToWrite = reportRes.Data;
                if (fmt == "text")
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(reportRes.Data);
                        if (doc.RootElement.TryGetProperty("report_text", out var txtProp) && txtProp.ValueKind == JsonValueKind.String)
                        {
                            contentToWrite = txtProp.GetString() ?? reportRes.Data;
                        }
                    }
                    catch (JsonException) { }
                }
                else
                {
                    contentToWrite = FormatPrettyJson(reportRes.Data);
                }

                File.WriteAllText(savePath, contentToWrite);
                resultMsg = $"Exported engineering report to '{Path.GetFileName(savePath)}'.";
            }
            else
            {
                resultMsg = "Received engineering report payload from backend.";
            }

            ok = true;
            CurrentState = SidebarState.CadGeneratedSuccessfully;
            StatusMessage = resultMsg;
        });

        return (ok, resultMsg ?? StatusMessage);
    }

    public async Task<(bool Succeeded, string Message)> RetryBackendSyncAsync()
    {
        if (IsBusy)
        {
            return (false, "Another operation is currently in progress.");
        }

        DesignSessionState targetSession = _activeSession;
        if (!targetSession.HasPendingBackendSync ||
            (targetSession.PendingSyncSpecification is null && targetSession.PendingSyncFeatureSpecification is null))
        {
            return (false, "No pending backend synchronization to retry.");
        }

        bool ok = false;
        string? syncMsg = null;

        await ExecuteWithBusyGuardAsync(async (token, requestGenId) =>
        {
            CurrentState = SidebarState.ProcessingRequest;
            LoadingMessage = "Retrying SQLite confirmation...";
            StatusMessage = "Retrying backend synchronization without regenerating CAD geometry...";

            ApiResult<PersistenceMutationResponse> persistRes;
            if (!string.IsNullOrWhiteSpace(targetSession.PendingSyncConfirmRevisionId))
            {
                persistRes = await _apiClient.ConfirmRevisionAsync(
                    targetSession.DesignId,
                    targetSession.PendingSyncConfirmRevisionId!,
                    new RevisionConfirmRequest
                    {
                        Succeeded = true,
                        OperationId = targetSession.PendingSyncOperationId,
                        CadEntityId = targetSession.PendingSyncEntityId,
                        CadDocumentKey = targetSession.PendingSyncDocumentKey ?? targetSession.DocumentKey,
                        MeasuredVolumeMm3 = targetSession.PendingSyncMeasuredVolume
                    },
                    token);
            }
            else if (targetSession.PendingSyncFeatureSpecification is not null)
            {
                persistRes = await _apiClient.PersistFeatureHistoryAsync(
                    new FeatureHistoryCreateRequest
                    {
                        DesignId = targetSession.DesignId,
                        Name = string.IsNullOrWhiteSpace(targetSession.PendingSyncFeatureSpecification.Name)
                            ? targetSession.DocumentName
                            : targetSession.PendingSyncFeatureSpecification.Name,
                        Specification = targetSession.PendingSyncFeatureSpecification.DeepClone(),
                        OriginalPrompt = string.IsNullOrWhiteSpace(targetSession.OriginalPrompt)
                            ? (targetSession.PendingSyncInstruction ?? targetSession.PendingSyncFeatureSpecification.Name)
                            : targetSession.OriginalPrompt,
                        SourceType = "feature_edit",
                        ModificationInstruction = targetSession.PendingSyncInstruction,
                        ExpectedRevision = targetSession.BackendRevision > 0 ? targetSession.BackendRevision : null,
                        OperationId = targetSession.PendingSyncOperationId,
                        CadConfirmed = true,
                        CadEntityId = targetSession.PendingSyncEntityId,
                        CadDocumentKey = targetSession.PendingSyncDocumentKey ?? targetSession.DocumentKey
                    },
                    token);
            }
            else
            {
                persistRes = await _apiClient.PersistHistoryAsync(
                    new HistoryCreateRequest
                    {
                        DesignId = targetSession.DesignId,
                        Name = targetSession.DocumentName,
                        Specification = targetSession.PendingSyncSpecification!.DeepClone(),
                        OriginalPrompt = string.IsNullOrWhiteSpace(targetSession.OriginalPrompt)
                            ? (targetSession.PendingSyncInstruction ?? targetSession.PendingSyncSpecification.ModelType)
                            : targetSession.OriginalPrompt,
                        SourceType = (targetSession.PendingSyncOperationType ?? string.Empty).Contains("Sketch", StringComparison.OrdinalIgnoreCase) ? "image" : "manual_edit",
                        ModificationInstruction = targetSession.PendingSyncInstruction,
                        ExpectedRevision = targetSession.BackendRevision > 0 ? targetSession.BackendRevision : null,
                        OperationId = targetSession.PendingSyncOperationId,
                        CadConfirmed = true,
                        CadEntityId = targetSession.PendingSyncEntityId,
                        CadDocumentKey = targetSession.PendingSyncDocumentKey ?? targetSession.DocumentKey
                    },
                    token);
            }

            if (!IsSessionRequestValid(targetSession, requestGenId))
            {
                return;
            }

            if (persistRes.IsSuccess && persistRes.Data?.Revision is not null)
            {
                DesignRevisionEntry? curEntry = targetSession.RevisionHistory.LastOrDefault(r => r.IsCurrent);
                if (curEntry is not null)
                {
                    curEntry.BackendRevisionId = persistRes.Data.Revision.RevisionId;
                }
                targetSession.LastConfirmedRevisionId = persistRes.Data.Revision.RevisionId;
                targetSession.BackendRevision = persistRes.Data.Revision.RevisionNumber;
                targetSession.PendingBackendRevisionId = null;
                targetSession.ClearPendingBackendSync();
                targetSession.BackendSyncStatus = $"Synced (SQLite Rev {persistRes.Data.Revision.RevisionNumber})";
                ok = true;
                syncMsg = $"Synchronization recovered: {targetSession.BackendSyncStatus}.";
                CurrentState = SidebarState.CadGeneratedSuccessfully;
            }
            else
            {
                syncMsg = $"Backend sync still pending: {persistRes.ErrorMessage ?? "backend unreachable"}";
                targetSession.BackendSyncStatus = $"CAD succeeded locally; backend sync pending ({persistRes.ErrorMessage ?? "retry sync"})";
                CurrentState = SidebarState.CadGeneratedSuccessfully;
            }

            OnPropertyChanged(nameof(BackendSyncStatusText));
            OnPropertyChanged(nameof(HasPendingBackendSync));
            OnPropertyChanged(nameof(CanRetryBackendSync));
            StatusMessage = syncMsg;
        });

        return (ok, syncMsg ?? StatusMessage);
    }

    public async Task LoadBackendHistoryAsync(CancellationToken cancellationToken = default)
    {
        if (IsBusy)
        {
            return;
        }

        DesignSessionState historyTargetSession = _activeSession;
        await ExecuteForSessionAsync(historyTargetSession, async (token, requestGenId) =>
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, cancellationToken);
            CurrentState = SidebarState.ProcessingRequest;
            LoadingMessage = "Loading design history...";
            StatusMessage = "Fetching persisted design history from GET /history...";

            var res = await _apiClient.GetHistoryAsync(HistorySearchText, limit: 25, linked.Token);
            if (!IsSessionRequestValid(historyTargetSession, requestGenId))
            {
                return;
            }

            BackendHistoryItems.Clear();
            string histStatus;
            if (res.IsSuccess && res.Data?.Items is { Count: > 0 } items)
            {
                foreach (HistoryItemDto item in items)
                {
                    BackendHistoryItems.Add(item);
                }
                SelectedBackendHistoryItem = BackendHistoryItems.FirstOrDefault();
                histStatus = $"Loaded {BackendHistoryItems.Count} persisted design(s) from SQLite history.";
            }
            else if (res.IsNotImplemented || res.StatusCode == HttpStatusCode.NotFound)
            {
                histStatus = "Persisted design history endpoint unavailable on this server.";
            }
            else if (!res.IsSuccess)
            {
                histStatus = res.ErrorMessage ?? "Failed to load persisted design history.";
            }
            else
            {
                histStatus = "No persisted designs found matching filter.";
            }

            SetSessionStatus(
                historyTargetSession,
                historyTargetSession.LastSuccessfulSpecification is not null
                    ? SidebarState.CadGeneratedSuccessfully
                    : SidebarState.Ready,
                null,
                histStatus);
            OnPropertyChanged(nameof(HasBackendHistory));
            OnPropertyChanged(nameof(CanLoadSelectedBackendDesign));
        });
    }

    public async Task LoadSelectedBackendDesignAsync()
    {
        if (IsBusy || SelectedBackendHistoryItem is null)
        {
            return;
        }

        string designId = SelectedBackendHistoryItem.DesignId;
        DesignSessionState targetSession = _activeSession;

        await ExecuteWithBusyGuardAsync(async (token, requestGenId) =>
        {
            CurrentState = SidebarState.ProcessingRequest;
            LoadingMessage = $"Loading {designId}...";
            StatusMessage = $"Retrieving revision history for '{designId}'...";

            var detail = await _apiClient.GetDesignAsync(designId, token);
            if (!IsSessionRequestValid(targetSession, requestGenId))
            {
                return;
            }

            if (!detail.IsSuccess || detail.Data is null ||
                (detail.Data.CurrentSpecification is null && detail.Data.CurrentFeatureSpecification is null))
            {
                CurrentState = SidebarState.ErrorOccurred;
                StatusMessage = detail.ErrorMessage ?? $"Could not load design '{designId}'.";
                return;
            }

            DesignDetailResponse payload = detail.Data;
            targetSession.DesignId = payload.Design.DesignId;
            targetSession.OriginalPrompt = payload.Design.OriginalPrompt;
            targetSession.BackendRevision = payload.Design.CurrentRevisionNumber;
            targetSession.LastConfirmedRevisionId = payload.CurrentRevision?.RevisionId;
            targetSession.PendingBackendRevisionId = null;
            targetSession.ClearPendingBackendSync();
            targetSession.BackendSyncStatus = $"Loaded SQLite Rev {payload.Design.CurrentRevisionNumber} (review/restore ready)";
            targetSession.RevisionHistory.Clear();

            var orderedRevs = payload.Revisions.OrderBy(r => r.RevisionNumber).ToList();
            foreach (PersistedRevisionDto rev in orderedRevs)
            {
                if (rev.Specification is null && rev.FeatureSpecification is null) continue;
                bool isCur = rev.RevisionId == payload.CurrentRevision?.RevisionId;
                DesignSpecification legacyRevSpec = rev.FeatureSpecification is not null
                    ? new DesignSpecification
                    {
                        SchemaVersion = "1.0",
                        Status = "ready",
                        ModelType = "feature_graph",
                        Units = rev.FeatureSpecification.Units,
                        Material = rev.FeatureSpecification.Material
                    }
                    : rev.Specification!;
                targetSession.RevisionHistory.Add(new DesignRevisionEntry(
                    rev.RevisionNumber,
                    DateTimeOffset.Now,
                    $"{rev.SourceType} ({rev.RevisionStatus})",
                    rev.ModificationInstruction ?? $"Loaded Rev {rev.RevisionNumber}",
                    rev.ModificationInstruction,
                    legacyRevSpec,
                    isCur ? payload.EngineeringAnalysis : null,
                    isCur,
                    rev.RevisionId,
                    rev.FeatureSpecification));
            }
            targetSession.Revision = payload.Design.CurrentRevisionNumber;
            targetSession.SelectedRevisionNumber = payload.Design.CurrentRevisionNumber;
            if (payload.CurrentFeatureSpecification is not null)
            {
                targetSession.ActiveSpecification = null;
                targetSession.LastSuccessfulSpecification = null;
                targetSession.ActiveFeatureSpecification = payload.CurrentFeatureSpecification.DeepClone();
                targetSession.LastCommittedFeatureSpecification = payload.CurrentFeatureSpecification.DeepClone();
                targetSession.LastFeatureExecutionOrder.Clear();
                targetSession.IsReviewPending = true;
                targetSession.RawJsonPreview = FormatPrettyJson(JsonSerializer.Serialize(payload.CurrentFeatureSpecification, PrettyJsonOptions));
                if (IsSessionActive(targetSession))
                {
                    RawJsonPreview = targetSession.RawJsonPreview;
                    FeatureDesignSpecification loadedFeat = targetSession.ActiveFeatureSpecification;
                    DisplayModelType = loadedFeat.OutputBodies.Count > 1
                        ? $"{loadedFeat.Name} ({loadedFeat.OutputBodies.Count} bodies)"
                        : $"Feature Graph ({loadedFeat.Features.Count} ops)";
                    DisplayMaterial = FormatMaterial(loadedFeat.Material);
                    DisplayValidationStatus = "Loaded from SQLite";
                }
                SyncFeatureEditorFromSession(targetSession);
            }
            else
            {
                targetSession.ActiveFeatureSpecification = null;
                targetSession.LastCommittedFeatureSpecification = null;
                targetSession.ActiveSpecification = payload.CurrentSpecification!.DeepClone();
                targetSession.LastSuccessfulSpecification = payload.CurrentSpecification.DeepClone();
                targetSession.IsReviewPending = true;
                PopulateDesignDisplay(targetSession, payload.CurrentSpecification, rawJson: null, reloadDraft: true);
                SyncFeatureEditorFromSession(targetSession);
            }
            if (payload.EngineeringAnalysis is { Valid: true } ana)
            {
                ApplyAnalysisResult(targetSession, ana);
            }
            SyncRevisionCollectionFromSession(targetSession);
            OnPropertyChanged(nameof(BackendSyncStatusText));
            OnPropertyChanged(nameof(DesignRevision));
            WorkflowStage = DesignWorkflowStage.ParametersExtractedReview;
            CurrentState = SidebarState.ParametersExtracted;
            StatusMessage = payload.CurrentFeatureSpecification is not null
                ? $"Loaded feature design '{payload.Design.Name}' (Rev {payload.Design.CurrentRevisionNumber}, {targetSession.RevisionHistory.Count} immutable revisions). Execute features or restore a revision."
                : $"Loaded design '{payload.Design.Name}' (Rev {payload.Design.CurrentRevisionNumber}, {targetSession.RevisionHistory.Count} immutable revisions). Click 'Validate & Regenerate CAD' or select a revision to restore.";
            NotifyActionStatesChanged();
        });
    }

    public (bool Succeeded, string Message) ExportCadGeometry(string outputPath, bool overwrite = true)
    {
        if (IsBusy)
        {
            return (false, "Wait for the current operation to finish before exporting CAD geometry.");
        }

        if (string.IsNullOrWhiteSpace(_activeSession.TrackedEntityId))
        {
            string msg = "Generate CAD geometry in this drawing before exporting DWG/DXF.";
            StatusMessage = msg;
            return (false, msg);
        }

        CadExportOutcome outcome = _cadService.ExportSelectedDesign(
            _activeSession.DocumentKey,
            _activeSession.TrackedEntityId!,
            outputPath,
            overwrite);

        StatusMessage = outcome.Message;
        if (!outcome.Succeeded)
        {
            CurrentState = SidebarState.ErrorOccurred;
        }
        return (outcome.Succeeded, outcome.Message);
    }

    public void SynchronizeActiveDrawing()
    {
        ActiveDrawingInfo current = _documentContextProvider.GetActiveDrawing();
        if (!string.Equals(_activeSession.DocumentKey, current.DocumentKey, StringComparison.Ordinal))
        {
            SwitchActiveDocument(current.DocumentKey, current.DocumentName);
        }
    }

    public void ResetDesign()
    {
        CancelCurrentRequest();
        _activeSession.CancelAndDisposePendingRequest();
        _requestGenerationId++;

        _activeSession.ResetEditingStateOnly();
        LoadSessionIntoProperties(_activeSession);
        ParameterDiffText = string.Empty;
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
        FeatureDesignSpecification? featSpec = _activeSession.LastCommittedFeatureSpecification;
        bool hasLegacy = spec is not null && string.Equals(spec.Status, "ready", StringComparison.OrdinalIgnoreCase);
        bool hasFeature = featSpec is not null && string.Equals(featSpec.Status, "ready", StringComparison.OrdinalIgnoreCase);
        if (!hasLegacy && !hasFeature)
        {
            message = "Only a successfully validated design specification can be exported.";
            StatusMessage = message;
            return false;
        }

        try
        {
            // Serialize solely the clean specification contract (never credentials, paths, or drafts).
            string json = hasFeature && (!hasLegacy || _activeSession.LastCommittedFeatureSpecification is not null)
                ? JsonSerializer.Serialize(featSpec!.DeepClone(), PrettyJsonOptions)
                : JsonSerializer.Serialize(spec!.DeepClone(), PrettyJsonOptions);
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
            _activeSession.PendingRequestCts?.Cancel();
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

        // Advance generation fence for legacy active-only operations while allowing isolated background
        // sessions to finish safely into their own DesignSessionState without leaking into this tab.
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

        return ExecuteForSessionAsync(targetSession, async (token, requestGenId) =>
        {
            ClearClarificationAndErrors(targetSession);
            SetSessionStatus(targetSession, SidebarState.ProcessingRequest, null, "Sending design prompt to backend...", "Checking backend...");

            var health = await _connectionService.RefreshAsync(token);
            if (!IsSessionRequestValid(targetSession, requestGenId))
            {
                return;
            }

            IsBackendConnected = health.IsConnected;
            BackendStatusText = health.StatusText;

            if (!health.IsConnected)
            {
                if (IsSessionActive(targetSession))
                {
                    HandleConnectionFailure(health.ErrorMessage ?? $"Backend at {BackendBaseUrl} is unavailable.");
                }
                else
                {
                    SetSessionStatus(targetSession, SidebarState.BackendDisconnected, null, health.ErrorMessage ?? $"Backend at {BackendBaseUrl} is unavailable.");
                }
                return;
            }

            SetSessionStatus(targetSession, SidebarState.WaitingForAiResponse, null, "Interpreting design prompt with AI...", "Waiting for AI response...");

            var result = await _apiClient.GenerateFromTextAsync(
                prompt,
                targetSession.DesignId,
                targetSession.DocumentName,
                $"gen-{Guid.NewGuid():N}",
                token);
            if (!IsSessionRequestValid(targetSession, requestGenId))
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(result.DesignId))
            {
                targetSession.DesignId = result.DesignId!;
            }
            if (!string.IsNullOrWhiteSpace(result.RevisionId))
            {
                targetSession.PendingBackendRevisionId = result.RevisionId;
            }
            if (result.BackendRevision.HasValue)
            {
                targetSession.BackendRevision = result.BackendRevision.Value;
            }

            await HandleNewGenerationResultAsync(
                targetSession,
                result,
                token,
                requestGenId,
                replaceExistingEntity: false,
                pauseForReview: false,
                operationLabel: "Text Generation");
        });
    }

    private Task ExecuteWithBusyGuardAsync(Func<CancellationToken, long, Task> work) =>
        ExecuteForSessionAsync(_activeSession, work);

    private async Task ExecuteForSessionAsync(
        DesignSessionState targetSession,
        Func<CancellationToken, long, Task> work)
    {
        if (targetSession.IsBusy || targetSession.IsDisposed)
        {
            return;
        }

        targetSession.IsBusy = true;
        targetSession.PendingRequestCts?.Dispose();
        var sessionCts = new CancellationTokenSource();
        targetSession.PendingRequestCts = sessionCts;
        long sessionReqToken = ++targetSession.RequestToken;

        if (IsSessionActive(targetSession))
        {
            _activeRequestCts = sessionCts;
            IsBusy = true;
        }

        var sw = System.Diagnostics.Stopwatch.StartNew();
        targetSession.ElapsedProcessingText = "00:00 elapsed";
        if (IsSessionActive(targetSession))
        {
            ElapsedProcessingText = targetSession.ElapsedProcessingText;
        }

        SynchronizationContext? syncCtx = SynchronizationContext.Current;
        using var elapsedCts = CancellationTokenSource.CreateLinkedTokenSource(sessionCts.Token);
        Task elapsedLoop = Task.Run(async () =>
        {
            try
            {
                while (!elapsedCts.Token.IsCancellationRequested)
                {
                    await Task.Delay(1000, elapsedCts.Token);
                    string formatted = $"{sw.Elapsed:mm\\:ss} elapsed";
                    if (syncCtx is not null)
                    {
                        syncCtx.Post(_ =>
                        {
                            if (IsSessionRequestValid(targetSession, sessionReqToken) && targetSession.IsBusy)
                            {
                                targetSession.ElapsedProcessingText = formatted;
                                if (IsSessionActive(targetSession))
                                {
                                    ElapsedProcessingText = formatted;
                                }
                            }
                        }, null);
                    }
                    else if (IsSessionRequestValid(targetSession, sessionReqToken) && targetSession.IsBusy)
                    {
                        targetSession.ElapsedProcessingText = formatted;
                        if (IsSessionActive(targetSession))
                        {
                            ElapsedProcessingText = formatted;
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
        });

        try
        {
            await work(sessionCts.Token, sessionReqToken);
        }
        catch (Exception ex)
        {
            if (IsSessionRequestValid(targetSession, sessionReqToken))
            {
                SetSessionStatus(targetSession, SidebarState.ErrorOccurred, DesignWorkflowStage.FailedOperation, $"Unexpected error: {ex.Message}");
            }
        }
        finally
        {
            elapsedCts.Cancel();
            sw.Stop();
            try { await elapsedLoop; } catch { }
            targetSession.ElapsedProcessingText = string.Empty;
            targetSession.LoadingMessage = string.Empty;
            targetSession.IsBusy = false;
            if (ReferenceEquals(targetSession.PendingRequestCts, sessionCts))
            {
                targetSession.PendingRequestCts = null;
            }
            sessionCts.Dispose();
            if (ReferenceEquals(_activeRequestCts, sessionCts))
            {
                _activeRequestCts = null;
            }
            if (IsSessionActive(targetSession))
            {
                ElapsedProcessingText = string.Empty;
                LoadingMessage = string.Empty;
                IsBusy = false;
            }
        }
    }

    private bool IsCurrentRequest(long requestGenId) => requestGenId == _requestGenerationId;

    private bool IsSessionActive(DesignSessionState session) => ReferenceEquals(session, _activeSession);

    private bool IsSessionRequestValid(DesignSessionState session, long requestToken) =>
        !session.IsDisposed &&
        requestToken == session.RequestToken &&
        _sessions.TryGetValue(session.DocumentKey, out DesignSessionState? tracked) &&
        ReferenceEquals(tracked, session);

    private void ClearClarificationAndErrors(DesignSessionState targetSession)
    {
        targetSession.ClearClarificationAndErrorsOnly();
        if (IsSessionActive(targetSession))
        {
            SetProperty(ref _isClarificationRequired, false, nameof(IsClarificationRequired));
            SetProperty(ref _missingParametersText, string.Empty, nameof(MissingParametersText));
            SetProperty(ref _clarificationQuestionsText, string.Empty, nameof(ClarificationQuestionsText));
            SetProperty(ref _clarificationAnswerText, string.Empty, nameof(ClarificationAnswerText));
            SetProperty(ref _errorBannerTitle, string.Empty, nameof(ErrorBannerTitle));
            SetProperty(ref _validationErrorsText, string.Empty, nameof(ValidationErrorsText));
            NotifyClarificationAndBannerPropertiesChanged();
            NotifyActionStatesChanged();
        }
    }

    private void SetSessionClarification(
        DesignSessionState targetSession,
        bool required,
        string missingParametersText,
        string clarificationQuestionsText,
        string? answer = null)
    {
        targetSession.IsClarificationRequired = required;
        targetSession.MissingParametersText = missingParametersText;
        targetSession.ClarificationQuestionsText = clarificationQuestionsText;
        if (answer is not null)
        {
            targetSession.ClarificationAnswerText = answer;
        }
        if (IsSessionActive(targetSession))
        {
            SetProperty(ref _isClarificationRequired, required, nameof(IsClarificationRequired));
            SetProperty(ref _missingParametersText, missingParametersText, nameof(MissingParametersText));
            SetProperty(ref _clarificationQuestionsText, clarificationQuestionsText, nameof(ClarificationQuestionsText));
            if (answer is not null)
            {
                SetProperty(ref _clarificationAnswerText, answer, nameof(ClarificationAnswerText));
            }
            NotifyClarificationAndBannerPropertiesChanged();
            NotifyActionStatesChanged();
        }
    }

    private void SetSessionErrorBanner(DesignSessionState targetSession, string title, string errorsText)
    {
        targetSession.ErrorBannerTitle = title;
        targetSession.ValidationErrorsText = errorsText;
        if (IsSessionActive(targetSession))
        {
            SetProperty(ref _errorBannerTitle, title, nameof(ErrorBannerTitle));
            SetProperty(ref _validationErrorsText, errorsText, nameof(ValidationErrorsText));
            NotifyClarificationAndBannerPropertiesChanged();
        }
    }

    private void SetSessionStatus(
        DesignSessionState targetSession,
        SidebarState state,
        DesignWorkflowStage? stage,
        string statusMessage,
        string? loadingMessage = null)
    {
        targetSession.SidebarState = state;
        if (stage.HasValue)
        {
            targetSession.WorkflowStage = stage.Value;
        }
        targetSession.StatusMessage = statusMessage;
        if (loadingMessage is not null)
        {
            targetSession.LoadingMessage = loadingMessage;
        }
        if (IsSessionActive(targetSession))
        {
            SetProperty(ref _currentState, state, nameof(CurrentState));
            OnPropertyChanged(nameof(StateDisplayLabel));
            if (stage.HasValue)
            {
                SetProperty(ref _workflowStage, stage.Value, nameof(WorkflowStage));
                OnPropertyChanged(nameof(WorkflowStageLabel));
            }
            SetProperty(ref _statusMessage, statusMessage, nameof(StatusMessage));
            if (loadingMessage is not null)
            {
                SetProperty(ref _loadingMessage, loadingMessage, nameof(LoadingMessage));
            }
            NotifyClarificationAndBannerPropertiesChanged();
            NotifyStatusToneChanged();
            NotifyUiPresentationChanged();
        }
    }

    private void NotifyClarificationAndBannerPropertiesChanged()
    {
        OnPropertyChanged(nameof(HasMissingParametersText));
        OnPropertyChanged(nameof(HasClarificationQuestionsText));
        OnPropertyChanged(nameof(HasValidationErrorBanner));
        OnPropertyChanged(nameof(HasValidationErrorsText));
        OnPropertyChanged(nameof(IsInternalExecutionError));
        OnPropertyChanged(nameof(ShowClarificationInputControls));
        OnPropertyChanged(nameof(ShowInternalRetryButton));
        OnPropertyChanged(nameof(ShowClarificationOrCorrectionPanel));
        OnPropertyChanged(nameof(CorrectionPanelTitle));
    }

    private async Task HandleNewGenerationResultAsync(
        DesignSessionState targetSession,
        ApiResult<DesignSpecification> result,
        CancellationToken cancellationToken,
        long requestGenId,
        bool replaceExistingEntity,
        bool pauseForReview = false,
        string operationLabel = "Initial Generation")
    {
        if (result.IsCancelled)
        {
            SetSessionStatus(targetSession, SidebarState.RequestCancelled, null, "Request cancelled.");
            return;
        }

        if (result.IsConnectionFailure)
        {
            if (IsSessionActive(targetSession))
            {
                HandleConnectionFailure(result.ErrorMessage ?? $"Cannot reach backend at {BackendBaseUrl}.");
            }
            else
            {
                SetSessionStatus(targetSession, SidebarState.BackendDisconnected, null, result.ErrorMessage ?? $"Cannot reach backend at {BackendBaseUrl}.");
            }
            return;
        }

        if (result.IsTimeout)
        {
            ClearClarificationAndErrors(targetSession);
            string toMsg = result.ErrorMessage ?? "AI request timed out.";
            SetSessionErrorBanner(targetSession, "Request Timed Out", toMsg);
            SetSessionStatus(targetSession, SidebarState.ErrorOccurred, DesignWorkflowStage.FailedOperation, toMsg);
            return;
        }

        if (!result.IsSuccess || result.Data is null)
        {
            ClearClarificationAndErrors(targetSession);
            string failMsg = result.ErrorMessage ?? "Backend request failed.";
            SetSessionErrorBanner(targetSession, "Backend Request Failed", failMsg);
            SetSessionStatus(targetSession, SidebarState.ErrorOccurred, DesignWorkflowStage.FailedOperation, failMsg);
            return;
        }

        IsBackendConnected = true;
        DesignSpecification spec = result.Data;
        targetSession.ActiveSpecification = spec.DeepClone();
        targetSession.DraftValidationError = string.Empty;
        if (IsSessionActive(targetSession))
        {
            DraftValidationError = string.Empty;
        }

        string status = (spec.Status ?? string.Empty).Trim().ToLowerInvariant();
        switch (status)
        {
            case "needs_clarification":
                EnterClarificationMode(targetSession, spec, result.RawJson);
                return;

            case "unsupported":
                ClearClarificationAndErrors(targetSession);
                PopulateDesignDisplay(targetSession, spec, result.RawJson, reloadDraft: true);
                targetSession.ValidationStatusText = "Unsupported geometry";
                if (IsSessionActive(targetSession)) DisplayValidationStatus = targetSession.ValidationStatusText;
                ClearAnalysisDisplay(targetSession, "Analysis unavailable for unsupported geometry.");
                var unsupMsgs = spec.ValidationErrors.Count > 0 ? spec.ValidationErrors : spec.ClarificationQuestions;
                string unsupText = unsupMsgs.Count > 0
                    ? string.Join("\n", unsupMsgs)
                    : $"Geometry '{spec.ModelType}' is not supported.";
                SetSessionErrorBanner(targetSession, "Unsupported Geometry", unsupText);
                SetSessionStatus(targetSession, SidebarState.UnsupportedGeometry, DesignWorkflowStage.FailedOperation, unsupText);
                return;

            case "invalid":
            case "error":
                ClearClarificationAndErrors(targetSession);
                PopulateDesignDisplay(targetSession, spec, result.RawJson, reloadDraft: true);
                var errs = spec.ValidationErrors.Count > 0 ? spec.ValidationErrors : spec.ClarificationQuestions;
                string errTitle = string.IsNullOrWhiteSpace(spec.ErrorTitle) ? "Incorrect Dimensions" : spec.ErrorTitle!;
                string errText = errs.Count > 0
                    ? string.Join("\n", errs)
                    : "Design parameters are invalid and cannot be sent to CAD.";
                SetSessionErrorBanner(targetSession, errTitle, errText);
                targetSession.ValidationStatusText = errTitle;
                if (IsSessionActive(targetSession)) DisplayValidationStatus = errTitle;
                ClearAnalysisDisplay(targetSession, "Analysis unavailable: invalid parameters.");
                SetSessionStatus(
                    targetSession,
                    SidebarState.ValidationFailed,
                    DesignWorkflowStage.FailedOperation,
                    errs.Count > 0 ? $"{errTitle}: {string.Join(" ", errs)}" : "Design parameters are invalid and cannot be sent to CAD.");
                if (IsSessionActive(targetSession)) NotifyActionStatesChanged();
                return;
        }

        ClearClarificationAndErrors(targetSession);
        PopulateDesignDisplay(targetSession, spec, result.RawJson, reloadDraft: true);

        SetSessionStatus(targetSession, SidebarState.ParametersExtracted, null, targetSession.StatusMessage, "Validating parameters...");

        var valResult = await _apiClient.ValidateAsync(spec, cancellationToken);
        if (!IsSessionRequestValid(targetSession, requestGenId))
        {
            return;
        }

        if (valResult.IsCancelled)
        {
            SetSessionStatus(targetSession, SidebarState.RequestCancelled, null, "Request cancelled during validation.");
            return;
        }

        if (!valResult.IsSuccess || valResult.Data is null)
        {
            string valErr = valResult.ErrorMessage ?? "Failed to validate extracted design parameters.";
            targetSession.ValidationStatusText = "Validation request failed";
            if (IsSessionActive(targetSession)) DisplayValidationStatus = targetSession.ValidationStatusText;
            SetSessionErrorBanner(targetSession, "Validation Failed", valErr);
            SetSessionStatus(targetSession, SidebarState.ErrorOccurred, DesignWorkflowStage.FailedOperation, valErr);
            return;
        }

        if (!valResult.Data.Valid)
        {
            string valErrText = valResult.Data.Errors.Count > 0
                ? string.Join("\n", valResult.Data.Errors)
                : "Design failed deterministic engineering validation.";
            targetSession.ValidationStatusText = "Incorrect Dimensions";
            if (IsSessionActive(targetSession)) DisplayValidationStatus = targetSession.ValidationStatusText;
            SetSessionErrorBanner(targetSession, "Incorrect Dimensions", valErrText);
            SetSessionStatus(
                targetSession,
                SidebarState.ValidationFailed,
                DesignWorkflowStage.FailedOperation,
                valResult.Data.Errors.Count > 0 ? string.Join(" ", valResult.Data.Errors) : "Design failed deterministic engineering validation.");
            return;
        }

        SetSessionErrorBanner(targetSession, string.Empty, string.Empty);

        DesignSpecification validatedSpec = valResult.Data.Specification ?? spec;

        if (pauseForReview)
        {
            targetSession.ActiveSpecification = validatedSpec.DeepClone();
            targetSession.IsReviewPending = true;
            PopulateDesignDisplay(targetSession, validatedSpec, result.RawJson, reloadDraft: true);
            targetSession.ValidationStatusText = "Validated (Review before CAD)";
            string diff = ParameterComparisonHelper.BuildComparisonSummary(targetSession.LastSuccessfulSpecification, validatedSpec);
            targetSession.ParameterDiffText = diff;
            if (IsSessionActive(targetSession))
            {
                DisplayValidationStatus = targetSession.ValidationStatusText;
                ParameterDiffText = diff;
                NotifyActionStatesChanged();
            }
            SetSessionStatus(
                targetSession,
                SidebarState.ParametersExtracted,
                DesignWorkflowStage.ParametersExtractedReview,
                "Sketch parameters extracted and validated. Review or adjust dimensions below, then click 'Validate & Generate CAD'.");
            return;
        }

        string? previousEntityId = replaceExistingEntity ? targetSession.TrackedEntityId : null;

        await ExecuteCadAndAnalysisCommitAsync(
            targetSession,
            validatedSpec,
            result.RawJson,
            actionLabel: replaceExistingEntity ? "Generated (updated from clarification)" : "CAD generated",
            operationType: operationLabel,
            operationInstruction: targetSession.OriginalPrompt,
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
        string operationType,
        string? operationInstruction,
        CancellationToken cancellationToken,
        long requestGenId)
    {
        return await ExecuteCadAndAnalysisCommitAsync(
            targetSession,
            validatedSpec,
            rawJson,
            actionLabel,
            operationType,
            operationInstruction,
            targetSession.TrackedEntityId,
            cancellationToken,
            requestGenId,
            preservePreviousOnFailure: targetSession.LastSuccessfulSpecification is not null);
    }

    private async Task<bool> ExecuteCadAndAnalysisCommitAsync(
        DesignSessionState targetSession,
        DesignSpecification validatedSpec,
        string? rawJson,
        string actionLabel,
        string operationType,
        string? operationInstruction,
        string? previousEntityId,
        CancellationToken cancellationToken,
        long requestGenId,
        bool preservePreviousOnFailure,
        bool isRestoration = false)
    {
        // Guard against active drawing changes that happened while waiting on backend HTTP calls.
        ActiveDrawingInfo currentDrawing = _documentContextProvider.GetActiveDrawing();
        bool docMatchesTarget = IsSessionActive(targetSession) &&
            (!currentDrawing.HasActiveDocument || string.Equals(currentDrawing.DocumentKey, targetSession.DocumentKey, StringComparison.Ordinal));
        if (!docMatchesTarget)
        {
            targetSession.ActiveSpecification = validatedSpec.DeepClone();
            targetSession.IsReviewPending = true;
            PopulateDesignDisplay(targetSession, validatedSpec, rawJson, reloadDraft: true);
            string switchMsg = $"Response ready for '{targetSession.DocumentName}' while '{currentDrawing.DocumentName}' is active. Return to '{targetSession.DocumentName}' and click 'Validate & Generate CAD' to generate native geometry safely.";
            SetSessionStatus(targetSession, SidebarState.ParametersExtracted, DesignWorkflowStage.ParametersExtractedReview, switchMsg);
            return false;
        }

        if (!string.IsNullOrWhiteSpace(targetSession.TrackedDocumentKey) &&
            !string.Equals(targetSession.TrackedDocumentKey, targetSession.DocumentKey, StringComparison.Ordinal))
        {
            previousEntityId = null;
        }

        SetSessionStatus(
            targetSession,
            SidebarState.GeneratingCad,
            DesignWorkflowStage.Validated,
            $"Parameters validated for {FormatModelType(validatedSpec.ModelType)}. Executing CAD operation...",
            string.IsNullOrWhiteSpace(previousEntityId) ? "Generating AutoCAD geometry..." : "Regenerating AutoCAD geometry...");

        int targetCadRevision = Math.Max(1, targetSession.Revision + 1);
        CadGenerationOutcome cadOutcome = _cadService.ExecuteRevisionGeometry(
            validatedSpec,
            targetSession.DocumentKey,
            (string.IsNullOrWhiteSpace(previousEntityId) && targetSession.LastSuccessfulSpecification is null) ? null : previousEntityId,
            targetCadRevision,
            targetSession.DesignId,
            isRestoration);

        if (!cadOutcome.Succeeded)
        {
            if (!string.IsNullOrWhiteSpace(targetSession.PendingBackendRevisionId))
            {
                try
                {
                    await _apiClient.ConfirmRevisionAsync(
                        targetSession.DesignId,
                        targetSession.PendingBackendRevisionId!,
                        new RevisionConfirmRequest
                        {
                            Succeeded = false,
                            ErrorCode = "CAD_GENERATION_FAILED",
                            ErrorMessage = cadOutcome.Message,
                            OperationId = $"fail-{targetSession.PendingBackendRevisionId}"
                        },
                        cancellationToken);
                }
                catch
                {
                    // Best-effort failure notification; never mask local rollback.
                }
                targetSession.PendingBackendRevisionId = null;
            }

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

        string? committedBackendRevisionId = targetSession.PendingBackendRevisionId;
        targetSession.PendingBackendRevisionId = null;

        // Promote validated & CAD-generated state atomically.
        DesignSpecification? previousCommitted = targetSession.LastSuccessfulSpecification?.DeepClone();
        targetSession.ActiveSpecification = validatedSpec.DeepClone();
        targetSession.LastSuccessfulSpecification = validatedSpec.DeepClone();
        targetSession.IsReviewPending = false;
        targetSession.TrackedDocumentKey = cadOutcome.DocumentKey ?? targetSession.DocumentKey;
        if (!string.IsNullOrWhiteSpace(cadOutcome.EntityId))
        {
            targetSession.TrackedEntityId = cadOutcome.EntityId;
        }
        targetSession.Revision++;

        foreach (DesignRevisionEntry oldEntry in targetSession.RevisionHistory)
        {
            oldEntry.IsCurrent = false;
        }

        string changeSummary = ParameterComparisonHelper.BuildCompactChangeNote(previousCommitted, validatedSpec);
        var newRevEntry = new DesignRevisionEntry(
            targetSession.Revision,
            DateTimeOffset.Now,
            operationType,
            changeSummary,
            string.IsNullOrWhiteSpace(operationInstruction) ? null : operationInstruction.Trim(),
            validatedSpec,
            analysis: null,
            isCurrent: true,
            backendRevisionId: committedBackendRevisionId);
        targetSession.RevisionHistory.Add(newRevEntry);
        targetSession.SelectedRevisionNumber = newRevEntry.Revision;

        // Commit or persist confirmed CAD revision in SQLite backend (with graceful degradation & recovery tracking).
        string opId = !string.IsNullOrWhiteSpace(committedBackendRevisionId)
            ? $"confirm-{committedBackendRevisionId}"
            : $"hist-{targetSession.DesignId}-r{targetSession.Revision}-{Guid.NewGuid():N}"[..40];

        ApiResult<PersistenceMutationResponse> persistRes;
        if (!string.IsNullOrWhiteSpace(committedBackendRevisionId))
        {
            persistRes = await _apiClient.ConfirmRevisionAsync(
                targetSession.DesignId,
                committedBackendRevisionId!,
                new RevisionConfirmRequest
                {
                    Succeeded = true,
                    OperationId = opId,
                    CadEntityId = cadOutcome.EntityId,
                    CadDocumentKey = cadOutcome.DocumentKey ?? targetSession.DocumentKey,
                    MeasuredVolumeMm3 = cadOutcome.MeasuredVolume
                },
                cancellationToken);
        }
        else
        {
            persistRes = await _apiClient.PersistHistoryAsync(
                new HistoryCreateRequest
                {
                    DesignId = targetSession.DesignId,
                    Name = targetSession.DocumentName,
                    Specification = validatedSpec.DeepClone(),
                    OriginalPrompt = string.IsNullOrWhiteSpace(targetSession.OriginalPrompt)
                        ? (operationInstruction ?? $"{validatedSpec.ModelType} {operationType}")
                        : targetSession.OriginalPrompt,
                    SourceType = operationType.Contains("Sketch", StringComparison.OrdinalIgnoreCase) ? "image" : "manual_edit",
                    ModificationInstruction = string.IsNullOrWhiteSpace(operationInstruction) ? null : operationInstruction.Trim(),
                    ExpectedRevision = targetSession.BackendRevision > 0 ? targetSession.BackendRevision : null,
                    OperationId = opId,
                    CadConfirmed = true,
                    CadEntityId = cadOutcome.EntityId,
                    CadDocumentKey = cadOutcome.DocumentKey ?? targetSession.DocumentKey
                },
                cancellationToken);
        }

        if (persistRes.IsSuccess && persistRes.Data?.Revision is not null)
        {
            newRevEntry.BackendRevisionId = persistRes.Data.Revision.RevisionId;
            targetSession.LastConfirmedRevisionId = persistRes.Data.Revision.RevisionId;
            targetSession.BackendRevision = persistRes.Data.Revision.RevisionNumber;
            targetSession.ClearPendingBackendSync();
            targetSession.BackendSyncStatus = $"Synced (SQLite Rev {persistRes.Data.Revision.RevisionNumber})";
        }
        else if (persistRes.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.NotImplemented)
        {
            targetSession.ClearPendingBackendSync();
            targetSession.BackendSyncStatus = "Session-only (backend persistence endpoint unavailable)";
        }
        else
        {
            targetSession.HasPendingBackendSync = true;
            targetSession.PendingSyncConfirmRevisionId = committedBackendRevisionId;
            targetSession.PendingSyncOperationId = opId;
            targetSession.PendingSyncEntityId = cadOutcome.EntityId;
            targetSession.PendingSyncDocumentKey = cadOutcome.DocumentKey ?? targetSession.DocumentKey;
            targetSession.PendingSyncSpecification = validatedSpec.DeepClone();
            targetSession.PendingSyncOperationType = operationType;
            targetSession.PendingSyncInstruction = operationInstruction;
            targetSession.PendingSyncMeasuredVolume = cadOutcome.MeasuredVolume;
            targetSession.BackendSyncStatus = $"CAD succeeded locally; backend sync pending ({persistRes.ErrorMessage ?? "retry sync"})";
        }
        if (ReferenceEquals(targetSession, _activeSession))
        {
            OnPropertyChanged(nameof(BackendSyncStatusText));
            OnPropertyChanged(nameof(HasPendingBackendSync));
            OnPropertyChanged(nameof(CanRetryBackendSync));
        }

        IsClarificationRequired = false;
        ClarificationAnswerText = string.Empty;
        DraftValidationError = string.Empty;

        PopulateDesignDisplay(targetSession, validatedSpec, rawJson, reloadDraft: true);
        ParameterDiffText = ParameterComparisonHelper.BuildComparisonSummary(previousCommitted, validatedSpec);
        DisplayValidationStatus = "Valid (Ready)";
        WorkflowStage = DesignWorkflowStage.Generated;
        if (ReferenceEquals(targetSession, _activeSession))
        {
            SyncRevisionCollectionFromSession(targetSession);
        }
        OnPropertyChanged(nameof(DesignRevision));
        OnPropertyChanged(nameof(TrackedEntityIdDisplay));
        OnPropertyChanged(nameof(CurrentValidatedSpecification));
        OnPropertyChanged(nameof(LastSuccessfulSpecification));
        OnPropertyChanged(nameof(HasPendingDraftEdits));
        OnPropertyChanged(nameof(IsReviewPending));
        OnPropertyChanged(nameof(HasFeatureGraph));
        OnPropertyChanged(nameof(CanExecuteFeatureGraph));
        OnPropertyChanged(nameof(CanApplyFeatureModification));
        OnPropertyChanged(nameof(ValidateActionButtonLabel));
        NotifyActionStatesChanged();

        // Refresh engineering analysis after successful geometry creation/regeneration.
        LoadingMessage = "Refreshing engineering analysis...";
        var analysisResult = await _apiClient.AnalyzeAsync(validatedSpec, cancellationToken);
        if (!IsSessionRequestValid(targetSession, requestGenId))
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
            int revIdx = targetSession.RevisionHistory.FindIndex(r => r.Revision == newRevEntry.Revision);
            if (revIdx >= 0)
            {
                DesignRevisionEntry cur = targetSession.RevisionHistory[revIdx];
                targetSession.RevisionHistory[revIdx] = new DesignRevisionEntry(
                    cur.Revision, cur.Timestamp, cur.OperationType, cur.Summary, cur.Instruction, cur.Specification, analysis, cur.IsCurrent, cur.BackendRevisionId);
                if (ReferenceEquals(targetSession, _activeSession))
                {
                    SyncRevisionCollectionFromSession(targetSession);
                }
            }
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

    private async Task<ApiResult<T>> TryRecoverRevisionConflictAsync<T>(
        DesignSessionState targetSession,
        ApiResult<T> conflictResult,
        Func<int, Task<ApiResult<T>>> retryOnceAsync,
        long requestGenId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(targetSession.DesignId))
        {
            return conflictResult;
        }

        var detail = await _apiClient.GetDesignAsync(targetSession.DesignId, cancellationToken);
        if (!IsSessionRequestValid(targetSession, requestGenId) || !detail.IsSuccess || detail.Data is null)
        {
            return conflictResult;
        }

        int backendRev = detail.Data.Design.CurrentRevisionNumber;
        string? backendHeadId = detail.Data.Design.CurrentRevisionId;
        bool safeToResyncAndRetry =
            string.Equals(backendHeadId, targetSession.LastConfirmedRevisionId, StringComparison.Ordinal) ||
            (backendRev == 0 && string.IsNullOrEmpty(targetSession.LastConfirmedRevisionId));

        targetSession.BackendRevision = backendRev;
        if (ReferenceEquals(targetSession, _activeSession))
        {
            OnPropertyChanged(nameof(DesignRevision));
        }

        if (!safeToResyncAndRetry)
        {
            return new ApiResult<T>(
                IsSuccess: false,
                StatusCode: HttpStatusCode.Conflict,
                Data: default,
                Error: conflictResult.Error,
                ErrorMessage: $"Revision conflict: backend committed Rev {backendRev} independently. Your pending correction was preserved; review and resubmit.");
        }

        string syncMsg = $"Synchronized client revision to backend Rev {backendRev} and retrying...";
        targetSession.StatusMessage = syncMsg;
        if (IsSessionActive(targetSession))
        {
            StatusMessage = syncMsg;
        }
        return await retryOnceAsync(backendRev);
    }

    private void EnterClarificationMode(
        DesignSessionState targetSession,
        DesignSpecification spec,
        string? rawJson)
    {
        targetSession.ActiveSpecification = spec.DeepClone();
        PopulateDesignDisplay(targetSession, spec, rawJson, reloadDraft: true);

        var missingList = spec.MissingParameters
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var questionList = spec.ClarificationQuestions
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (missingList.Count == 0 && questionList.Count == 0)
        {
            ClearClarificationAndErrors(targetSession);
            const string incompleteMsg = "The backend returned 'needs_clarification' without specifying missing parameters or questions. Please refine your prompt and try again.";
            targetSession.ValidationStatusText = "Incomplete clarification";
            if (IsSessionActive(targetSession)) DisplayValidationStatus = targetSession.ValidationStatusText;
            SetSessionErrorBanner(targetSession, "Incomplete Clarification Response", incompleteMsg);
            ClearAnalysisDisplay(targetSession, "Analysis pending until valid design parameters are provided.");
            SetSessionStatus(targetSession, SidebarState.ErrorOccurred, DesignWorkflowStage.FailedOperation, incompleteMsg);
            if (IsSessionActive(targetSession)) NotifyActionStatesChanged();
            return;
        }

        string missingText = missingList.Count > 0 ? string.Join(", ", missingList) : string.Empty;
        string questionsText = questionList.Count > 0
            ? string.Join("\n", questionList)
            : $"Please provide the missing parameter(s): {missingText}.";

        SetSessionErrorBanner(targetSession, string.Empty, string.Empty);
        SetSessionClarification(targetSession, required: true, missingText, questionsText, answer: string.Empty);
        targetSession.ValidationStatusText = "Clarification required";
        if (IsSessionActive(targetSession)) DisplayValidationStatus = targetSession.ValidationStatusText;
        ClearAnalysisDisplay(targetSession, "Analysis pending until clarification is completed.");
        SetSessionStatus(
            targetSession,
            SidebarState.ClarificationRequired,
            DesignWorkflowStage.ClarificationRequired,
            questionList.FirstOrDefault() ?? "Additional dimensions are required before generating CAD.");
        if (IsSessionActive(targetSession)) NotifyActionStatesChanged();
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
            targetSession.ValidationStatusText = "Valid (Original Preserved)";
            if (IsSessionActive(targetSession)) DisplayValidationStatus = targetSession.ValidationStatusText;

            if (targetSession.LastAnalysis is not null)
            {
                ApplyAnalysisResult(targetSession, targetSession.LastAnalysis);
            }
        }
        else
        {
            targetSession.WorkflowStage = DesignWorkflowStage.FailedOperation;
        }

        SetSessionStatus(targetSession, failureState, targetSession.WorkflowStage, message);
        if (IsSessionActive(targetSession)) NotifyActionStatesChanged();
    }

    private void HandleConnectionFailure(string message)
    {
        _connectionService.MarkDisconnected(message);
        IsBackendConnected = false;
        BackendStatusText = "Offline";
        AiProviderSummaryText = "Unavailable (backend offline)";
        DatabaseSummaryText = "Unavailable (backend offline)";
        CurrentState = SidebarState.BackendDisconnected;
        StatusMessage = message;
        NotifyUiPresentationChanged();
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

                if (HasExplicitHolePositions && EditableHoleCoordinates.Count > 0)
                {
                    var parsedPositions = new List<HolePosition>(EditableHoleCoordinates.Count);
                    foreach (var item in EditableHoleCoordinates)
                    {
                        if (!TryParseRequiredPositiveDouble(item.XText, $"Hole {item.HoleNumber} X", out double hx, out errorMessage) ||
                            !TryParseRequiredPositiveDouble(item.YText, $"Hole {item.HoleNumber} Y", out double hy, out errorMessage))
                        {
                            return false;
                        }

                        parsedPositions.Add(new HolePosition { X = hx, Y = hy });
                    }

                    updatedParams.HolePositions = parsedPositions;
                    if (mpHoleCount.HasValue && mpHoleCount.Value != parsedPositions.Count)
                    {
                        errorMessage = $"Hole count ({mpHoleCount.Value}) must match the {parsedPositions.Count} explicit hole coordinates.";
                        return false;
                    }
                    updatedParams.HoleCount ??= parsedPositions.Count;
                }
                else if (session.Draft.PreservedHolePositions is { Count: > 0 } existingHoles &&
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
        string formattedJson = !string.IsNullOrWhiteSpace(rawJson)
            ? FormatPrettyJson(rawJson)
            : JsonSerializer.Serialize(spec, PrettyJsonOptions);
        session.RawJsonPreview = formattedJson;
        session.ValidationStatusText = spec.Status;

        if (reloadDraft)
        {
            _isLoadingDraft = true;
            try
            {
                session.Draft.LoadFrom(spec);
                if (modelKey == "box" && string.IsNullOrWhiteSpace(session.Draft.Height) && !string.IsNullOrWhiteSpace(session.Draft.Thickness))
                {
                    session.Draft.Height = session.Draft.Thickness;
                }
            }
            finally
            {
                _isLoadingDraft = false;
            }
        }

        if (!IsSessionActive(session))
        {
            return;
        }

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

        UpdateShapeEditorVisibility(session, modelKey, p);

        if (reloadDraft)
        {
            _isLoadingDraft = true;
            try
            {
                CopyDraftToBindableProperties(session.Draft);
            }
            finally
            {
                _isLoadingDraft = false;
            }
        }

        RawJsonPreview = formattedJson;
        NotifyActionStatesChanged();
    }

    private void UpdateShapeEditorVisibility(DesignSessionState session, string modelKey, DesignParameters p)
    {
        ShowLengthWidthFields = modelKey is "rectangular_plate" or "box" or "mounting_plate" or "l_bracket";
        ShowThicknessField = modelKey is "rectangular_plate" or "mounting_plate" or "l_bracket" or "circular_flange" or "flange";
        ShowHeightField = modelKey is "cylinder" or "l_bracket" or "box";
        ShowCylinderFields = modelKey == "cylinder";
        ShowMountingHoleFields = modelKey == "mounting_plate";
        ShowFlangeFields = modelKey is "circular_flange" or "flange";

        bool isActive = ReferenceEquals(session, _activeSession);
        if (modelKey == "mounting_plate" && p.HolePositions is { Count: > 0 } holePositions)
        {
            if (isActive)
            {
                HasExplicitHolePositions = true;
                ExplicitHolePositionsSummary = "Explicit hole coordinates (mm): " + string.Join(
                    ", ",
                    holePositions.Select(hp => $"({hp.X:0.##}, {hp.Y:0.##})"));
                LoadHoleCoordinateCollection(session, holePositions);
            }
        }
        else if (isActive)
        {
            HasExplicitHolePositions = false;
            ExplicitHolePositionsSummary = string.Empty;
            EditableHoleCoordinates.Clear();
        }
    }

    private void LoadHoleCoordinateCollection(DesignSessionState session, IEnumerable<HolePosition> positions)
    {
        session.Draft.PreservedHolePositions = positions.Select(h => h.DeepClone()).ToList();
        session.Draft.HolePositionTextPairs = session.Draft.PreservedHolePositions
            .Select(h => (h.X.ToString("0.######", CultureInfo.InvariantCulture), h.Y.ToString("0.######", CultureInfo.InvariantCulture)))
            .ToList();

        EditableHoleCoordinates.Clear();
        int idx = 1;
        foreach (HolePosition hp in session.Draft.PreservedHolePositions)
        {
            int capturedIdx = idx - 1;
            EditableHoleCoordinates.Add(new EditableHoleCoordinateItem(idx, hp.X, hp.Y, () => OnHoleCoordinateEdited(capturedIdx)));
            idx++;
        }

        HasExplicitHolePositions = EditableHoleCoordinates.Count > 0;
        ExplicitHolePositionsSummary = HasExplicitHolePositions
            ? $"Editing {EditableHoleCoordinates.Count} explicit hole coordinates (mm):"
            : string.Empty;
    }

    private void OnHoleCoordinateEdited(int index)
    {
        if (_isLoadingDraft)
        {
            return;
        }

        if (index >= 0 && index < EditableHoleCoordinates.Count && index < _activeSession.Draft.HolePositionTextPairs.Count)
        {
            var item = EditableHoleCoordinates[index];
            _activeSession.Draft.HolePositionTextPairs[index] = (item.XText, item.YText);
        }

        _activeSession.Draft.HasPendingEdits = true;
        DraftValidationError = string.Empty;
        if (_activeSession.LastSuccessfulSpecification is not null)
        {
            WorkflowStage = DesignWorkflowStage.ModifiedAwaitingValidation;
        }

        UpdateDraftDiffPreview();
        NotifyActionStatesChanged();
    }

    private void UpdateDraftDiffPreview()
    {
        DesignSpecification? baseline = _activeSession.LastSuccessfulSpecification;
        if (baseline is null)
        {
            return;
        }

        if (TryBuildCandidateFromDraft(_activeSession, out DesignSpecification? candidate, out _) && candidate is not null)
        {
            ParameterDiffText = ParameterComparisonHelper.BuildComparisonSummary(baseline, candidate);
        }
        else if (_activeSession.Draft.HasPendingEdits)
        {
            ParameterDiffText = "Draft has pending edits (enter valid positive numbers to preview changes).";
        }
    }

    private void SyncRevisionCollectionFromSession(DesignSessionState session)
    {
        RevisionHistory.Clear();
        foreach (DesignRevisionEntry entry in session.RevisionHistory)
        {
            RevisionHistory.Add(entry);
        }

        SelectedRevisionEntry = session.SelectedRevisionNumber.HasValue
            ? RevisionHistory.FirstOrDefault(r => r.Revision == session.SelectedRevisionNumber.Value)
            : RevisionHistory.LastOrDefault();

        OnPropertyChanged(nameof(HasRevisionHistory));
        OnPropertyChanged(nameof(CanUndoModification));
        OnPropertyChanged(nameof(CanRestoreSelectedRevision));
    }

    private void ApplyAnalysisResult(DesignSessionState session, AnalysisResponse analysis)
    {
        session.LastAnalysis = analysis;
        session.LastAnalysisError = null;
        session.AnalysisStatusText = analysis.Valid ? "Verified" : "Unavailable";
        if (!IsSessionActive(session))
        {
            return;
        }

        OnPropertyChanged(nameof(CurrentAnalysis));
        AnalysisStatusText = session.AnalysisStatusText;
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
        session.AnalysisStatusText = statusText;
        if (!IsSessionActive(session))
        {
            return;
        }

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

        if (_activeSession.LastSuccessfulSpecification is not null)
        {
            WorkflowStage = DesignWorkflowStage.ModifiedAwaitingValidation;
        }
        else if (_activeSession.ActiveSpecification is not null && !_activeSession.IsReviewPending)
        {
            WorkflowStage = DesignWorkflowStage.ModifiedAwaitingValidation;
        }

        UpdateDraftDiffPreview();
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
        session.IsClarificationRequired = IsClarificationRequired;
        session.MissingParametersText = MissingParametersText;
        session.ClarificationQuestionsText = ClarificationQuestionsText;
        session.ClarificationAnswerText = ClarificationAnswerText;
        session.ErrorBannerTitle = ErrorBannerTitle;
        session.ValidationErrorsText = ValidationErrorsText;
        session.StatusMessage = StatusMessage;
        session.SidebarState = CurrentState;
        session.WorkflowStage = WorkflowStage;
        session.IsBusy = IsBusy;
        session.LoadingMessage = LoadingMessage;
        session.ElapsedProcessingText = ElapsedProcessingText;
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
            SetProperty(ref _errorBannerTitle, session.ErrorBannerTitle, nameof(ErrorBannerTitle));
            SetProperty(ref _validationErrorsText, session.ValidationErrorsText, nameof(ValidationErrorsText));
            SetProperty(ref _draftValidationError, session.DraftValidationError, nameof(DraftValidationError));
            OnPropertyChanged(nameof(HasDraftValidationError));
            SetProperty(ref _parameterDiffText, session.ParameterDiffText, nameof(ParameterDiffText));
            OnPropertyChanged(nameof(HasParameterDiff));

            SetProperty(ref _isBusy, session.IsBusy, nameof(IsBusy));
            SetProperty(ref _loadingMessage, session.LoadingMessage, nameof(LoadingMessage));
            SetProperty(ref _elapsedProcessingText, session.ElapsedProcessingText, nameof(ElapsedProcessingText));

            SetProperty(ref _currentState, session.SidebarState, nameof(CurrentState));
            OnPropertyChanged(nameof(StateDisplayLabel));
            SetProperty(ref _workflowStage, session.WorkflowStage, nameof(WorkflowStage));
            OnPropertyChanged(nameof(WorkflowStageLabel));
            SetProperty(ref _statusMessage, session.StatusMessage, nameof(StatusMessage));
            OnPropertyChanged(nameof(BackendSyncStatusText));
            OnPropertyChanged(nameof(HasPendingBackendSync));
            OnPropertyChanged(nameof(CanRetryBackendSync));
            NotifyClarificationAndBannerPropertiesChanged();
            NotifyStatusToneChanged();

            SyncFeatureEditorFromSession(session);
            DesignSpecification? spec = session.ActiveSpecification ?? session.LastSuccessfulSpecification;
            if (spec is not null)
            {
                PopulateDesignDisplay(session, spec, session.RawJsonPreview, reloadDraft: false);
                CopyDraftToBindableProperties(session.Draft);
                if (session.Draft.HolePositionTextPairs.Count > 0)
                {
                    EditableHoleCoordinates.Clear();
                    int idx = 1;
                    foreach (var pair in session.Draft.HolePositionTextPairs)
                    {
                        int capturedIdx = idx - 1;
                        EditableHoleCoordinates.Add(new EditableHoleCoordinateItem(idx, pair.X, pair.Y, () => OnHoleCoordinateEdited(capturedIdx)));
                        idx++;
                    }
                    HasExplicitHolePositions = true;
                    ExplicitHolePositionsSummary = $"Editing {EditableHoleCoordinates.Count} explicit hole coordinates (mm):";
                }
                else
                {
                    EditableHoleCoordinates.Clear();
                    HasExplicitHolePositions = false;
                    ExplicitHolePositionsSummary = string.Empty;
                }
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
                EditableHoleCoordinates.Clear();
                CopyDraftToBindableProperties(session.Draft);
            }

            SyncRevisionCollectionFromSession(session);
            OnPropertyChanged(nameof(IsReviewPending));
            OnPropertyChanged(nameof(ValidateActionButtonLabel));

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
        if (string.IsNullOrWhiteSpace(documentKey))
        {
            return;
        }

        if (_sessions.TryGetValue(documentKey, out DesignSessionState? closedSession))
        {
            if (closedSession.HasPendingBackendSync)
            {
                PluginLogger.Warning(
                    "DocumentClosed",
                    $"Closed drawing '{closedSession.DocumentName}' had pending backend synchronization (design={closedSession.DesignId}, op={closedSession.PendingSyncOperationId}).",
                    operationId: closedSession.PendingSyncOperationId);
            }

            closedSession.IsDisposed = true;
            closedSession.CancelAndDisposePendingRequest();
            _sessions.Remove(documentKey);

            if (ReferenceEquals(closedSession, _activeSession))
            {
                ActiveDrawingInfo nextDoc = _documentContextProvider.GetActiveDrawing();
                string nextKey = (!nextDoc.HasActiveDocument || string.Equals(nextDoc.DocumentKey, documentKey, StringComparison.Ordinal))
                    ? "no-active-drawing"
                    : nextDoc.DocumentKey;
                string nextName = nextKey == "no-active-drawing" ? "No active drawing" : nextDoc.DocumentName;
                _activeSession = GetOrCreateSession(nextKey, nextName);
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
        }
    }

    private void NotifyActionStatesChanged()
    {
        OnPropertyChanged(nameof(CanGenerate));
        OnPropertyChanged(nameof(IsIdle));
        OnPropertyChanged(nameof(CanInterpretSketch));
        OnPropertyChanged(nameof(CanRemoveSketch));
        OnPropertyChanged(nameof(CanCancel));
        OnPropertyChanged(nameof(CanEditOrRegenerate));
        OnPropertyChanged(nameof(CanDiscardDraftEdits));
        OnPropertyChanged(nameof(CanApplyModification));
        OnPropertyChanged(nameof(CanUndoModification));
        OnPropertyChanged(nameof(CanRestoreSelectedRevision));
        OnPropertyChanged(nameof(CanExportSpecification));
        OnPropertyChanged(nameof(CanExportCadGeometry));
        OnPropertyChanged(nameof(HasPendingBackendSync));
        OnPropertyChanged(nameof(CanRetryBackendSync));
        OnPropertyChanged(nameof(CanLoadSelectedBackendDesign));
        OnPropertyChanged(nameof(HasPendingDraftEdits));
        OnPropertyChanged(nameof(IsReviewPending));
        OnPropertyChanged(nameof(HasFeatureGraph));
        OnPropertyChanged(nameof(CanExecuteFeatureGraph));
        OnPropertyChanged(nameof(CanApplyFeatureModification));
        OnPropertyChanged(nameof(ValidateActionButtonLabel));
        OnPropertyChanged(nameof(HasRevisionHistory));
        NotifyUiPresentationChanged();
    }

    private static string FormatDimension(double? value, string units) =>
        value.HasValue
            ? $"{value.Value.ToString("0.###", CultureInfo.InvariantCulture)} {units}"
            : "Not specified";

    private static string FormatModelType(string? modelType) => (modelType ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "mounting_plate" => "Mounting Plate",
        "rectangular_plate" => "Rectangular Plate",
        "square_plate" => "Square Plate",
        "circular_plate" => "Circular Plate",
        "box" => "Box",
        "cylinder" => "Cylinder",
        "hollow_cylinder" => "Hollow Cylinder",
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
        foreach (DesignSessionState s in _sessions.Values)
        {
            s.IsDisposed = true;
            s.CancelAndDisposePendingRequest();
        }
        _activeRequestCts?.Cancel();
        _activeRequestCts?.Dispose();
        _sketchPreviewImage = null;
        _sessions.Clear();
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
