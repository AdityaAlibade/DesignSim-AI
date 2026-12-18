using System.ComponentModel;
using System.Globalization;
using System.Windows.Media;
using DesignSim.Core.Features;
using DesignSim.Core.Models;

namespace DesignSim.Plugin.ViewModels;

/// <summary>
/// High-level lifecycle stage of the design inside a single AutoCAD drawing context.
/// </summary>
public enum DesignWorkflowStage
{
    Draft,
    ClarificationRequired,
    ParametersExtractedReview,
    Validated,
    Generated,
    ModifiedAwaitingValidation,
    FailedOperation
}

/// <summary>
/// Bindable X/Y coordinate pair for explicit mounting-plate hole editing in the UI.
/// </summary>
public sealed class EditableHoleCoordinateItem : INotifyPropertyChanged
{
    private string _xText;
    private string _yText;
    private readonly Action _onEdited;

    public EditableHoleCoordinateItem(int holeNumber, double x, double y, Action onEdited)
        : this(holeNumber, FormatNum(x), FormatNum(y), onEdited)
    {
    }

    public EditableHoleCoordinateItem(int holeNumber, string xText, string yText, Action onEdited)
    {
        HoleNumber = holeNumber;
        _xText = xText;
        _yText = yText;
        _onEdited = onEdited;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public int HoleNumber { get; }
    public string HoleLabel => $"Hole {HoleNumber} (X, Y mm):";

    public string XText
    {
        get => _xText;
        set
        {
            if (_xText != value)
            {
                _xText = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(XText)));
                _onEdited();
            }
        }
    }

    public string YText
    {
        get => _yText;
        set
        {
            if (_yText != value)
            {
                _yText = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(YText)));
                _onEdited();
            }
        }
    }

    private static string FormatNum(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);
}

/// <summary>
/// Immutable snapshot of a committed design revision in the current AutoCAD session.
/// </summary>
public sealed class DesignRevisionEntry
{
    public DesignRevisionEntry(
        int revision,
        DateTimeOffset timestamp,
        string operationType,
        string summary,
        string? instruction,
        DesignSpecification specification,
        AnalysisResponse? analysis,
        bool isCurrent,
        string? backendRevisionId = null,
        FeatureDesignSpecification? featureSpecification = null,
        IReadOnlyList<string>? outputEntityIds = null)
    {
        Revision = revision;
        Timestamp = timestamp;
        OperationType = operationType;
        Summary = summary;
        Instruction = instruction;
        Specification = specification.DeepClone();
        FeatureSpecification = featureSpecification?.DeepClone();
        OutputEntityIds = outputEntityIds is not null ? outputEntityIds.ToList() : Array.Empty<string>();
        Analysis = analysis;
        IsCurrent = isCurrent;
        BackendRevisionId = backendRevisionId;
    }

    public int Revision { get; }
    public DateTimeOffset Timestamp { get; }
    public string OperationType { get; }
    public string Summary { get; }
    public string? Instruction { get; }
    public DesignSpecification Specification { get; }
    public FeatureDesignSpecification? FeatureSpecification { get; }
    public IReadOnlyList<string> OutputEntityIds { get; }
    public AnalysisResponse? Analysis { get; }
    public bool IsCurrent { get; set; }
    public string? BackendRevisionId { get; set; }

    public string DisplayTitle =>
        $"Rev {Revision} — {OperationType}{(IsCurrent ? " (Current)" : string.Empty)}";

    public string DisplayDetail =>
        $"{Timestamp.LocalDateTime:HH:mm:ss} | {Summary}";
}

/// <summary>
/// Compares typed CAD specifications cleanly with tolerance to highlight real parameter differences.
/// </summary>
public static class ParameterComparisonHelper
{
    private const double Tolerance = 1e-6;

    public static string BuildComparisonSummary(
        DesignSpecification? baseline,
        DesignSpecification? candidate,
        bool includeUnchanged = true)
    {
        if (candidate is null)
        {
            return string.Empty;
        }

        if (baseline is null)
        {
            return $"New {candidate.ModelType} specification ready for review ({candidate.Units}).";
        }

        DesignParameters a = baseline.Parameters ?? new DesignParameters();
        DesignParameters b = candidate.Parameters ?? new DesignParameters();
        string units = string.IsNullOrWhiteSpace(candidate.Units) ? "mm" : candidate.Units;

        var lines = new List<string>();
        bool anyChange = false;

        void CompareNum(string label, double? v1, double? v2)
        {
            if (!v1.HasValue && !v2.HasValue)
            {
                return;
            }

            if (v1.HasValue && v2.HasValue && Math.Abs(v1.Value - v2.Value) <= Tolerance)
            {
                if (includeUnchanged)
                {
                    lines.Add($"{label}: Unchanged");
                }
                return;
            }

            anyChange = true;
            string s1 = v1.HasValue ? $"{v1.Value.ToString("0.###", CultureInfo.InvariantCulture)} {units}" : "None";
            string s2 = v2.HasValue ? $"{v2.Value.ToString("0.###", CultureInfo.InvariantCulture)} {units}" : "None";
            lines.Add($"{label}: {s1} -> {s2}");
        }

        void CompareInt(string label, int? v1, int? v2)
        {
            if (!v1.HasValue && !v2.HasValue)
            {
                return;
            }

            if (v1 == v2)
            {
                if (includeUnchanged)
                {
                    lines.Add($"{label}: Unchanged");
                }
                return;
            }

            anyChange = true;
            string s1 = v1?.ToString(CultureInfo.InvariantCulture) ?? "None";
            string s2 = v2?.ToString(CultureInfo.InvariantCulture) ?? "None";
            lines.Add($"{label}: {s1} -> {s2}");
        }

        CompareNum("Length", a.Length, b.Length);
        CompareNum("Width", a.Width, b.Width);
        CompareNum("Thickness", a.Thickness, b.Thickness);
        CompareNum("Height", a.Height, b.Height);
        CompareNum("Radius", a.Radius, b.Radius);
        CompareNum("Diameter", a.Diameter, b.Diameter);
        CompareInt("Hole count", a.HoleCount, b.HoleCount);
        CompareNum("Hole diameter", a.HoleDiameter, b.HoleDiameter);
        CompareNum("Edge offset", a.EdgeOffset, b.EdgeOffset);
        CompareNum("Outer diameter", a.OuterDiameter, b.OuterDiameter);
        CompareNum("Inner diameter", a.InnerDiameter ?? a.BoreDiameter, b.InnerDiameter ?? b.BoreDiameter);
        CompareInt("Bolt hole count", a.BoltHoleCount, b.BoltHoleCount);
        CompareNum("Bolt hole diameter", a.BoltHoleDiameter, b.BoltHoleDiameter);
        CompareNum("Bolt circle diameter", a.BoltCircleDiameter, b.BoltCircleDiameter);

        bool holesChanged = !HoleListsEqual(a.HolePositions, b.HolePositions);
        if (holesChanged)
        {
            anyChange = true;
            lines.Add($"Hole positions: {(a.HolePositions?.Count ?? 0)} pts -> {(b.HolePositions?.Count ?? 0)} pts");
        }
        else if (a.HolePositions is { Count: > 0 } && includeUnchanged)
        {
            lines.Add("Hole positions: Unchanged");
        }

        string m1 = (baseline.Material ?? "unspecified").Trim();
        string m2 = (candidate.Material ?? "unspecified").Trim();
        if (!string.Equals(m1, m2, StringComparison.OrdinalIgnoreCase))
        {
            anyChange = true;
            lines.Add($"Material: {m1} -> {m2}");
        }
        else if (includeUnchanged)
        {
            lines.Add("Material: Unchanged");
        }

        if (!anyChange)
        {
            return "No parameter changes detected compared to committed design.";
        }

        return string.Join("\n", lines);
    }

    public static string BuildCompactChangeNote(DesignSpecification? previous, DesignSpecification current)
    {
        if (previous is null)
        {
            return $"Initial {current.ModelType} ({current.Material})";
        }

        string full = BuildComparisonSummary(previous, current, includeUnchanged: false);
        var changedLines = full
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(l => l.Contains("->", StringComparison.Ordinal))
            .ToList();

        return changedLines.Count > 0
            ? string.Join("; ", changedLines.Take(3))
            : $"Updated {current.ModelType} ({current.Material})";
    }

    private static bool HoleListsEqual(List<HolePosition>? a, List<HolePosition>? b)
    {
        if (a is null && b is null) return true;
        if (a is null || b is null || a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (Math.Abs(a[i].X - b[i].X) > Tolerance || Math.Abs(a[i].Y - b[i].Y) > Tolerance)
            {
                return false;
            }
        }
        return true;
    }
}

/// <summary>
/// Editable parameter values staged in the UI before backend engineering validation.
/// Uses string inputs so empty fields never implicitly coerce to zero.
/// </summary>
public sealed class EditableParameterDraft
{
    public string ModelType { get; set; } = string.Empty;
    public string Units { get; set; } = "mm";
    public string Material { get; set; } = "unspecified";

    public string Length { get; set; } = string.Empty;
    public string Width { get; set; } = string.Empty;
    public string Thickness { get; set; } = string.Empty;
    public string Height { get; set; } = string.Empty;
    public string Radius { get; set; } = string.Empty;
    public string Diameter { get; set; } = string.Empty;

    public string HoleCount { get; set; } = string.Empty;
    public string HoleDiameter { get; set; } = string.Empty;
    public string EdgeOffset { get; set; } = string.Empty;
    public List<HolePosition>? PreservedHolePositions { get; set; }
    public List<(string X, string Y)> HolePositionTextPairs { get; set; } = new();

    public string OuterDiameter { get; set; } = string.Empty;
    public string InnerDiameter { get; set; } = string.Empty;
    public string BoltHoleCount { get; set; } = string.Empty;
    public string BoltHoleDiameter { get; set; } = string.Empty;
    public string BoltCircleDiameter { get; set; } = string.Empty;

    public bool HasPendingEdits { get; set; }

    public void LoadFrom(DesignSpecification? spec)
    {
        Clear();
        if (spec is null)
        {
            return;
        }

        ModelType = (spec.ModelType ?? string.Empty).Trim().ToLowerInvariant();
        Units = string.IsNullOrWhiteSpace(spec.Units) ? "mm" : spec.Units.Trim();
        Material = string.IsNullOrWhiteSpace(spec.Material) ? "unspecified" : spec.Material.Trim().ToLowerInvariant();

        DesignParameters p = spec.Parameters ?? new DesignParameters();
        Length = FormatOpt(p.Length);
        Width = FormatOpt(p.Width);
        Thickness = FormatOpt(p.Thickness);
        Height = FormatOpt(p.Height);
        Radius = FormatOpt(p.Radius);
        Diameter = FormatOpt(p.Diameter);

        HoleCount = p.HoleCount.HasValue ? p.HoleCount.Value.ToString(CultureInfo.InvariantCulture) : string.Empty;
        HoleDiameter = FormatOpt(p.HoleDiameter);
        EdgeOffset = FormatOpt(p.EdgeOffset);
        PreservedHolePositions = p.HolePositions?.Select(h => h.DeepClone()).ToList();
        if (PreservedHolePositions is { Count: > 0 })
        {
            HolePositionTextPairs = PreservedHolePositions
                .Select(h => (FormatOpt(h.X), FormatOpt(h.Y)))
                .ToList();
        }

        OuterDiameter = FormatOpt(p.OuterDiameter ?? (ModelType == "circular_flange" ? p.Diameter : null));
        InnerDiameter = FormatOpt(p.InnerDiameter ?? p.BoreDiameter);
        BoltHoleCount = (p.BoltHoleCount ?? (ModelType == "circular_flange" ? p.HoleCount : null)) is int bhc
            ? bhc.ToString(CultureInfo.InvariantCulture)
            : string.Empty;
        BoltHoleDiameter = FormatOpt(p.BoltHoleDiameter ?? (ModelType == "circular_flange" ? p.HoleDiameter : null));
        BoltCircleDiameter = FormatOpt(p.BoltCircleDiameter);
        HasPendingEdits = false;
    }

    public void Clear()
    {
        ModelType = string.Empty;
        Units = "mm";
        Material = "unspecified";
        Length = string.Empty;
        Width = string.Empty;
        Thickness = string.Empty;
        Height = string.Empty;
        Radius = string.Empty;
        Diameter = string.Empty;
        HoleCount = string.Empty;
        HoleDiameter = string.Empty;
        EdgeOffset = string.Empty;
        PreservedHolePositions = null;
        HolePositionTextPairs.Clear();
        OuterDiameter = string.Empty;
        InnerDiameter = string.Empty;
        BoltHoleCount = string.Empty;
        BoltHoleDiameter = string.Empty;
        BoltCircleDiameter = string.Empty;
        HasPendingEdits = false;
    }

    private static string FormatOpt(double? value) =>
        value.HasValue ? value.Value.ToString("0.######", CultureInfo.InvariantCulture) : string.Empty;
}

/// <summary>
/// Isolated per-drawing design context tracking prompt, validated state, draft edits,
/// tracked AutoCAD entity ID, engineering analysis, session revision history, and rollback snapshot.
/// </summary>
public sealed class DesignSessionState
{
    public DesignSessionState(string documentKey, string documentName)
    {
        DocumentKey = documentKey;
        DocumentName = documentName;
        DesignId = $"{documentKey}-{Guid.NewGuid().ToString("N")[..8]}";
    }

    public string DocumentKey { get; set; }
    public string DocumentName { get; set; }
    public string DesignId { get; set; }
    public int BackendRevision { get; set; }
    public string? PendingBackendRevisionId { get; set; }
    public string? LastConfirmedRevisionId { get; set; }
    public string BackendSyncStatus { get; set; } = "Not synced";

    public bool HasPendingBackendSync { get; set; }
    public string? PendingSyncConfirmRevisionId { get; set; }
    public string? PendingSyncOperationId { get; set; }
    public string? PendingSyncEntityId { get; set; }
    public string? PendingSyncDocumentKey { get; set; }
    public DesignSpecification? PendingSyncSpecification { get; set; }
    public FeatureDesignSpecification? PendingSyncFeatureSpecification { get; set; }
    public string? PendingSyncOperationType { get; set; }
    public string? PendingSyncInstruction { get; set; }
    public double? PendingSyncMeasuredVolume { get; set; }

    public void ClearPendingBackendSync()
    {
        HasPendingBackendSync = false;
        PendingSyncConfirmRevisionId = null;
        PendingSyncOperationId = null;
        PendingSyncEntityId = null;
        PendingSyncDocumentKey = null;
        PendingSyncSpecification = null;
        PendingSyncFeatureSpecification = null;
        PendingSyncOperationType = null;
        PendingSyncInstruction = null;
        PendingSyncMeasuredVolume = null;
    }

    public SidebarState SidebarState { get; set; } = SidebarState.Ready;
    public DesignWorkflowStage WorkflowStage { get; set; } = DesignWorkflowStage.Draft;
    public string StatusMessage { get; set; } = "Plugin initialized. Enter a design prompt or upload a sketch.";

    public string InputSourceType { get; set; } = "text";
    public bool IsReviewPending { get; set; }
    public string PromptText { get; set; } = string.Empty;
    public string OriginalPrompt { get; set; } = string.Empty;
    public string ModificationInstructionText { get; set; } = string.Empty;

    public DesignSpecification? ActiveSpecification { get; set; }
    public DesignSpecification? LastSuccessfulSpecification { get; set; }
    public string LastDetectedRepresentation { get; set; } = "auto";
    public string? LastCorrelationId { get; set; }
    public FeatureDesignSpecification? ActiveFeatureSpecification { get; set; }
    public FeatureDesignSpecification? LastCommittedFeatureSpecification { get; set; }
    public FeatureExecutionResult? LastFeatureExecution { get; set; }
    public FeatureAnalyzeResponseDto? LastFeatureAnalysis { get; set; }
    public List<string> LastFeatureExecutionOrder { get; set; } = new();
    public AnalysisResponse? LastAnalysis { get; set; }
    public string AnalysisStatusText { get; set; } = "No analysis yet.";
    public string? LastAnalysisError { get; set; }

    public string? TrackedEntityId { get; set; }
    public List<string> TrackedEntityIds { get; } = new();
    public string? TrackedDocumentKey { get; set; }
    public int Revision { get; set; }
    public string ValidationStatusText { get; set; } = "Not validated";
    public string DraftValidationError { get; set; } = string.Empty;
    public string ParameterDiffText { get; set; } = string.Empty;
    public string RawJsonPreview { get; set; } = string.Empty;

    public bool IsClarificationRequired { get; set; }
    public string MissingParametersText { get; set; } = string.Empty;
    public string ClarificationQuestionsText { get; set; } = string.Empty;
    public string ClarificationAnswerText { get; set; } = string.Empty;
    public string ErrorBannerTitle { get; set; } = string.Empty;
    public string ValidationErrorsText { get; set; } = string.Empty;

    public bool IsBusy { get; set; }
    public string LoadingMessage { get; set; } = string.Empty;
    public string ElapsedProcessingText { get; set; } = string.Empty;
    public CancellationTokenSource? PendingRequestCts { get; set; }
    public long RequestToken { get; set; }
    public bool IsDisposed { get; set; }

    public string? SelectedSketchPath { get; set; }
    public string SelectedSketchFileName { get; set; } = "No sketch selected.";
    public ImageSource? SketchPreviewImage { get; set; }

    public EditableParameterDraft Draft { get; } = new();
    public List<DesignRevisionEntry> RevisionHistory { get; } = new();
    public int? SelectedRevisionNumber { get; set; }

    public void CancelAndDisposePendingRequest()
    {
        RequestToken++;
        try
        {
            PendingRequestCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        try
        {
            PendingRequestCts?.Dispose();
        }
        catch (ObjectDisposedException)
        {
        }
        PendingRequestCts = null;
        IsBusy = false;
        LoadingMessage = string.Empty;
        ElapsedProcessingText = string.Empty;
    }

    public void ClearClarificationAndErrorsOnly()
    {
        IsClarificationRequired = false;
        MissingParametersText = string.Empty;
        ClarificationQuestionsText = string.Empty;
        ClarificationAnswerText = string.Empty;
        ErrorBannerTitle = string.Empty;
        ValidationErrorsText = string.Empty;
    }

    public void ClearInputFieldsOnly()
    {
        PromptText = string.Empty;
        ModificationInstructionText = string.Empty;
        SelectedSketchPath = null;
        SelectedSketchFileName = "No sketch selected.";
        SketchPreviewImage = null;
        StatusMessage = "Prompt and sketch input cleared. Existing CAD geometry preserved.";
    }

    public void ResetEditingStateOnly()
    {
        DesignId = $"{DocumentKey}-{Guid.NewGuid().ToString("N")[..8]}";
        BackendRevision = 0;
        PendingBackendRevisionId = null;
        LastConfirmedRevisionId = null;
        BackendSyncStatus = "Not synced";
        ClearPendingBackendSync();
        SidebarState = SidebarState.Ready;
        WorkflowStage = DesignWorkflowStage.Draft;
        StatusMessage = "Design context reset. Existing CAD entities in the drawing were preserved.";
        InputSourceType = "text";
        IsReviewPending = false;
        PromptText = string.Empty;
        OriginalPrompt = string.Empty;
        ModificationInstructionText = string.Empty;

        ActiveSpecification = null;
        LastSuccessfulSpecification = null;
        ActiveFeatureSpecification = null;
        LastCommittedFeatureSpecification = null;
        LastFeatureExecution = null;
        LastFeatureAnalysis = null;
        LastFeatureExecutionOrder.Clear();
        LastAnalysis = null;
        AnalysisStatusText = "No analysis yet.";
        LastAnalysisError = null;
        ValidationStatusText = "Not validated";
        DraftValidationError = string.Empty;
        ParameterDiffText = string.Empty;
        RawJsonPreview = string.Empty;

        TrackedEntityId = null;
        TrackedEntityIds.Clear();
        TrackedDocumentKey = null;
        Revision = 0;
        RevisionHistory.Clear();
        SelectedRevisionNumber = null;

        ClearClarificationAndErrorsOnly();

        SelectedSketchPath = null;
        SelectedSketchFileName = "No sketch selected.";
        SketchPreviewImage = null;

        Draft.Clear();
    }
}
