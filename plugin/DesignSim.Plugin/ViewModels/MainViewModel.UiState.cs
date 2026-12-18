using System.Globalization;
using System.Text;
using DesignSim.Plugin.Services;

namespace DesignSim.Plugin.ViewModels;

/// <summary>
/// UI presentation state, status tones, section expand triggers, disabled tooltips,
/// inline field validation tags, and copyable diagnostics for the WPF sidebar.
/// Separated into a partial class so engineering/API/CAD logic stays uncluttered.
/// </summary>
public sealed partial class MainViewModel
{
    private string _aiProviderSummaryText = "Checking...";
    private string _databaseSummaryText = "Checking...";

    private bool _isConnectionSectionExpanded;
    private bool _isTextSectionExpanded = true;
    private bool _isSketchSectionExpanded;
    private bool _isOverviewSectionExpanded;
    private bool _isParametersSectionExpanded = true;
    private bool _isModifySectionExpanded;
    private bool _isValidationSectionExpanded;
    private bool _isEngineeringSectionExpanded;
    private bool _isHistorySectionExpanded;
    private bool _isExportSectionExpanded;
    private bool _isStatusSectionExpanded = true;

    public string AiProviderSummaryText
    {
        get => _aiProviderSummaryText;
        private set => SetProperty(ref _aiProviderSummaryText, value);
    }

    public string DatabaseSummaryText
    {
        get => _databaseSummaryText;
        private set => SetProperty(ref _databaseSummaryText, value);
    }

    public bool IsConnectionSectionExpanded { get => _isConnectionSectionExpanded; set => SetProperty(ref _isConnectionSectionExpanded, value); }
    public bool IsTextSectionExpanded { get => _isTextSectionExpanded; set => SetProperty(ref _isTextSectionExpanded, value); }
    public bool IsSketchSectionExpanded { get => _isSketchSectionExpanded; set => SetProperty(ref _isSketchSectionExpanded, value); }
    public bool IsOverviewSectionExpanded { get => _isOverviewSectionExpanded; set => SetProperty(ref _isOverviewSectionExpanded, value); }
    public bool IsParametersSectionExpanded { get => _isParametersSectionExpanded; set => SetProperty(ref _isParametersSectionExpanded, value); }
    public bool IsModifySectionExpanded { get => _isModifySectionExpanded; set => SetProperty(ref _isModifySectionExpanded, value); }
    public bool IsValidationSectionExpanded { get => _isValidationSectionExpanded; set => SetProperty(ref _isValidationSectionExpanded, value); }
    public bool IsEngineeringSectionExpanded { get => _isEngineeringSectionExpanded; set => SetProperty(ref _isEngineeringSectionExpanded, value); }
    public bool IsHistorySectionExpanded { get => _isHistorySectionExpanded; set => SetProperty(ref _isHistorySectionExpanded, value); }
    public bool IsExportSectionExpanded { get => _isExportSectionExpanded; set => SetProperty(ref _isExportSectionExpanded, value); }
    public bool IsStatusSectionExpanded { get => _isStatusSectionExpanded; set => SetProperty(ref _isStatusSectionExpanded, value); }

    public bool IsRevisionHistoryEmpty => !HasRevisionHistory;

    /// <summary>
    /// Connection badge tone: Checking | Connected | Degraded | Offline
    /// </summary>
    public string ConnectionTone
    {
        get
        {
            if (IsCheckingBackend)
            {
                return "Checking";
            }

            if (!IsBackendConnected)
            {
                return "Offline";
            }

            if (!IsAiProviderAvailable || !IsDatabaseAvailable)
            {
                return "Degraded";
            }

            return "Connected";
        }
    }

    /// <summary>
    /// Persistence sync badge tone:
    /// Synchronized (Green), Synchronizing (Blue), NotSynchronized (Amber), Failed (Red).
    /// "Not synced" is explicitly mapped to NotSynchronized (Amber) and never Green.
    /// </summary>
    public string PersistenceSyncTone
    {
        get
        {
            if (IsBusy && LoadingMessage.Contains("sync", StringComparison.OrdinalIgnoreCase))
            {
                return "Synchronizing";
            }

            if (HasPendingBackendSync ||
                BackendSyncStatusText.Contains("Failed", StringComparison.OrdinalIgnoreCase) ||
                BackendSyncStatusText.Contains("Error", StringComparison.OrdinalIgnoreCase))
            {
                return "Failed";
            }

            if (BackendSyncStatusText.StartsWith("Synced", StringComparison.OrdinalIgnoreCase) ||
                BackendSyncStatusText.StartsWith("Loaded SQLite", StringComparison.OrdinalIgnoreCase))
            {
                return "Synchronized";
            }

            return "NotSynchronized";
        }
    }

    /// <summary>
    /// Primary activity/status tone: Processing | Error | Warning | Success | Ready
    /// </summary>
    public string StatusTone
    {
        get
        {
            if (IsBusy)
            {
                return "Processing";
            }

            if (CurrentState is SidebarState.BackendDisconnected
                             or SidebarState.ValidationFailed
                             or SidebarState.UnsupportedGeometry
                             or SidebarState.ErrorOccurred ||
                HasValidationErrorBanner ||
                HasDraftValidationError)
            {
                return "Error";
            }

            if (CurrentState is SidebarState.ClarificationRequired or SidebarState.RequestCancelled ||
                IsClarificationRequired ||
                HasPendingBackendSync ||
                (IsBackendConnected && (!IsAiProviderAvailable || !IsDatabaseAvailable)))
            {
                return "Warning";
            }

            if (CurrentState is SidebarState.CadGeneratedSuccessfully or SidebarState.ParametersExtracted)
            {
                return "Success";
            }

            return "Ready";
        }
    }

    public bool HasErrorStatus => StatusTone == "Error";

    public string CopyableErrorDetailsText
    {
        get
        {
            var sb = new StringBuilder();
            sb.AppendLine($"State: {StateDisplayLabel} ({CurrentState})");
            sb.AppendLine($"Drawing: {ActiveDocumentName} ({ActiveDocumentKey})");
            sb.AppendLine($"Backend: {BackendBaseUrl} | {BackendStatusText}");
            sb.AppendLine($"Design ID: {_activeSession.DesignId} | Revision: {DesignRevision} | Sync: {BackendSyncStatusText}");
            if (!string.IsNullOrWhiteSpace(_activeSession.LastCorrelationId))
            {
                sb.AppendLine($"Request ID: {_activeSession.LastCorrelationId}");
            }
            sb.AppendLine($"Plugin Log: {PluginLogger.CurrentLogFilePath}");
            if (!string.IsNullOrWhiteSpace(ErrorBannerTitle))
            {
                sb.AppendLine($"Error Banner: {ErrorBannerTitle}");
            }
            if (!string.IsNullOrWhiteSpace(ValidationErrorsText))
            {
                sb.AppendLine($"Validation Errors: {ValidationErrorsText}");
            }
            if (!string.IsNullOrWhiteSpace(DraftValidationError))
            {
                sb.AppendLine($"Draft Error: {DraftValidationError}");
            }
            sb.AppendLine($"Status: {StatusMessage}");
            return sb.ToString().TrimEnd();
        }
    }

    // =====================================================================
    // Informative Tooltips (including disabled explanations)
    // =====================================================================
    public string GenerateTooltip => CanGenerate
        ? "Interpret your prompt (or sketch + notes), validate dimensions, and generate native 3D AutoCAD geometry."
        : "Wait for the active request to complete or cancel it first.";

    public string InterpretSketchTooltip => CanInterpretSketch
        ? "Upload the selected sketch to extract and validate parameters without modifying drawing geometry yet."
        : (!HasSketch ? "Select a PNG or JPEG sketch image first." : "Wait for the current operation to complete.");

    public string RemoveSketchTooltip => CanRemoveSketch
        ? "Clear the selected sketch preview."
        : (!HasSketch ? "No sketch is currently selected." : "Cannot remove sketch while a request is in progress.");

    public string ValidateRegenerateTooltip => CanEditOrRegenerate
        ? "Validate edited parameters on the backend and safely regenerate native AutoCAD geometry."
        : (IsClarificationRequired
            ? "Resolve pending clarification or validation issues before regenerating CAD."
            : "Generate or interpret a design first to enable parameter editing.");

    public string DiscardEditsTooltip => CanDiscardDraftEdits
        ? "Revert unsaved parameter edits back to the last validated design."
        : "No pending parameter edits to discard.";

    public string ApplyModificationTooltip => CanApplyModification
        ? "Apply a natural language modification to the active design and regenerate after validation."
        : (IsClarificationRequired
            ? "Complete clarification before modifying the design."
            : "Generate a valid CAD design first before applying modifications.");

    public string UndoModificationTooltip => CanUndoModification
        ? "Revert to the previous committed design revision and regenerate safely."
        : "At least two committed revisions are required to undo.";

    public string RestoreRevisionTooltip => CanRestoreSelectedRevision
        ? "Restore the selected historical revision without AI inference and regenerate CAD."
        : (SelectedRevisionEntry is null
            ? "Select a non-current revision from the list above to restore."
            : "The selected revision is already the active revision.");

    public string ExportSpecTooltip => CanExportSpecification
        ? "Save the validated structured JSON design specification to disk."
        : "Generate and validate a design first before exporting JSON.";

    public string ExportReportTooltip => CanExportSpecification
        ? "Generate and save a deterministic engineering analysis report (.json, .txt, or .md)."
        : "Generate and validate a design first before exporting an engineering report.";

    public string ExportCadTooltip => CanExportCadGeometry
        ? "Export only the DesignSim-tracked native AutoCAD solid via Wblock (.dwg or .dxf)."
        : "Generate CAD geometry in this drawing before exporting DWG or DXF.";

    public string LoadHistoryTooltip => CanLoadSelectedBackendDesign
        ? "Load the selected saved design and its SQLite revision history into the sidebar."
        : "Select a saved design from the SQLite history list above.";

    public string ResetDesignTooltip => IsIdle
        ? "Clear sidebar design inputs and draft state. Existing AutoCAD drawing geometry is preserved."
        : "Wait for the active operation to complete before resetting.";

    // =====================================================================
    // Inline Parameter Field Validation Tags ("Invalid" triggers red border)
    // =====================================================================
    public string LengthFieldTag => ShowLengthWidthFields ? ValidateRequiredPositiveTag(EditLength) : string.Empty;
    public string WidthFieldTag => ShowLengthWidthFields ? ValidateRequiredPositiveTag(EditWidth) : string.Empty;
    public string ThicknessFieldTag => ShowThicknessField ? ValidateRequiredPositiveTag(EditThickness) : string.Empty;
    public string HeightFieldTag => ShowHeightField ? ValidateRequiredPositiveTag(EditHeight) : string.Empty;
    public string RadiusFieldTag => ShowCylinderFields ? ValidateOptionalPositiveTag(EditRadius) : string.Empty;
    public string DiameterFieldTag => ShowCylinderFields ? ValidateOptionalPositiveTag(EditDiameter) : string.Empty;
    public string HoleCountFieldTag => ShowMountingHoleFields ? ValidateOptionalNonNegativeIntTag(EditHoleCount) : string.Empty;
    public string HoleDiameterFieldTag => ShowMountingHoleFields ? ValidateOptionalPositiveTag(EditHoleDiameter) : string.Empty;
    public string EdgeOffsetFieldTag => ShowMountingHoleFields ? ValidateOptionalPositiveTag(EditEdgeOffset) : string.Empty;
    public string OuterDiameterFieldTag => ShowFlangeFields ? ValidateRequiredPositiveTag(EditOuterDiameter) : string.Empty;
    public string InnerDiameterFieldTag => ShowFlangeFields ? ValidateRequiredPositiveTag(EditInnerDiameter) : string.Empty;
    public string BoltHoleCountFieldTag => ShowFlangeFields ? ValidateOptionalNonNegativeIntTag(EditBoltHoleCount) : string.Empty;
    public string BoltHoleDiameterFieldTag => ShowFlangeFields ? ValidateOptionalPositiveTag(EditBoltHoleDiameter) : string.Empty;
    public string BoltCircleDiameterFieldTag => ShowFlangeFields ? ValidateOptionalPositiveTag(EditBoltCircleDiameter) : string.Empty;

    private string ValidateRequiredPositiveTag(string raw)
    {
        if (!HasDesignParameters || _isLoadingDraft)
        {
            return string.Empty;
        }

        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.IsNullOrWhiteSpace(DraftValidationError) ? string.Empty : "Invalid";
        }

        return TryParsePositiveFiniteDouble(raw) ? string.Empty : "Invalid";
    }

    private string ValidateOptionalPositiveTag(string raw)
    {
        if (!HasDesignParameters || _isLoadingDraft || string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        return TryParsePositiveFiniteDouble(raw) ? string.Empty : "Invalid";
    }

    private string ValidateOptionalNonNegativeIntTag(string raw)
    {
        if (!HasDesignParameters || _isLoadingDraft || string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        return int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) && parsed >= 0
            ? string.Empty
            : "Invalid";
    }

    private static bool TryParsePositiveFiniteDouble(string raw) =>
        double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v)
        && double.IsFinite(v)
        && v > 0;

    private void UpdateProviderDiagnostics(BackendHealthResult result)
    {
        if (!result.IsConnected)
        {
            AiProviderSummaryText = "Unavailable (backend offline)";
            DatabaseSummaryText = "Unavailable (backend offline)";
            return;
        }

        var health = result.Health;
        if (health is null)
        {
            AiProviderSummaryText = result.IsAiProviderAvailable ? "Configured" : "Unavailable";
            DatabaseSummaryText = result.IsDatabaseAvailable ? "SQLite ready" : "SQLite unavailable";
            return;
        }

        string provider = string.IsNullOrWhiteSpace(health.AiProvider) ? "auto" : health.AiProvider;
        string model = string.IsNullOrWhiteSpace(health.ConfiguredModel) ? string.Empty : $" ({health.ConfiguredModel})";
        AiProviderSummaryText = result.IsAiProviderAvailable
            ? $"{provider}{model} — Online"
            : $"{provider}{model} — Unavailable";

        DatabaseSummaryText = result.IsDatabaseAvailable
            ? $"SQLite ready (schema v{health.DatabaseSchemaVersion ?? 1})"
            : $"SQLite unavailable ({health.DatabaseStatus ?? "offline"})";
    }

    private void NotifyStatusToneChanged()
    {
        OnPropertyChanged(nameof(StatusTone));
        OnPropertyChanged(nameof(HasErrorStatus));
        OnPropertyChanged(nameof(CopyableErrorDetailsText));
    }

    private void NotifyUiPresentationChanged()
    {
        if (ShowClarificationOrCorrectionPanel)
        {
            IsValidationSectionExpanded = true;
        }

        if (HasSketch)
        {
            IsSketchSectionExpanded = true;
        }

        if (HasDesignParameters && !_isLoadingDraft)
        {
            IsParametersSectionExpanded = true;
        }

        OnPropertyChanged(nameof(ConnectionTone));
        OnPropertyChanged(nameof(PersistenceSyncTone));
        NotifyStatusToneChanged();
        OnPropertyChanged(nameof(IsRevisionHistoryEmpty));

        OnPropertyChanged(nameof(GenerateTooltip));
        OnPropertyChanged(nameof(InterpretSketchTooltip));
        OnPropertyChanged(nameof(RemoveSketchTooltip));
        OnPropertyChanged(nameof(ValidateRegenerateTooltip));
        OnPropertyChanged(nameof(DiscardEditsTooltip));
        OnPropertyChanged(nameof(ApplyModificationTooltip));
        OnPropertyChanged(nameof(UndoModificationTooltip));
        OnPropertyChanged(nameof(RestoreRevisionTooltip));
        OnPropertyChanged(nameof(ExportSpecTooltip));
        OnPropertyChanged(nameof(ExportReportTooltip));
        OnPropertyChanged(nameof(ExportCadTooltip));
        OnPropertyChanged(nameof(LoadHistoryTooltip));
        OnPropertyChanged(nameof(ResetDesignTooltip));

        OnPropertyChanged(nameof(LengthFieldTag));
        OnPropertyChanged(nameof(WidthFieldTag));
        OnPropertyChanged(nameof(ThicknessFieldTag));
        OnPropertyChanged(nameof(HeightFieldTag));
        OnPropertyChanged(nameof(RadiusFieldTag));
        OnPropertyChanged(nameof(DiameterFieldTag));
        OnPropertyChanged(nameof(HoleCountFieldTag));
        OnPropertyChanged(nameof(HoleDiameterFieldTag));
        OnPropertyChanged(nameof(EdgeOffsetFieldTag));
        OnPropertyChanged(nameof(OuterDiameterFieldTag));
        OnPropertyChanged(nameof(InnerDiameterFieldTag));
        OnPropertyChanged(nameof(BoltHoleCountFieldTag));
        OnPropertyChanged(nameof(BoltHoleDiameterFieldTag));
        OnPropertyChanged(nameof(BoltCircleDiameterFieldTag));
    }
}
