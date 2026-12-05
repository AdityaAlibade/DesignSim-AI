using System.Globalization;
using System.Windows.Media;
using DesignSim.Core.Models;

namespace DesignSim.Plugin.ViewModels;

/// <summary>
/// High-level lifecycle stage of the design inside a single AutoCAD drawing context.
/// </summary>
public enum DesignWorkflowStage
{
    Draft,
    ClarificationRequired,
    Validated,
    Generated,
    ModifiedAwaitingValidation,
    FailedOperation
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
/// tracked AutoCAD entity ID, engineering analysis, and rollback snapshot.
/// </summary>
public sealed class DesignSessionState
{
    public DesignSessionState(string documentKey, string documentName)
    {
        DocumentKey = documentKey;
        DocumentName = documentName;
    }

    public string DocumentKey { get; set; }
    public string DocumentName { get; set; }

    public SidebarState SidebarState { get; set; } = SidebarState.Ready;
    public DesignWorkflowStage WorkflowStage { get; set; } = DesignWorkflowStage.Draft;
    public string StatusMessage { get; set; } = "Plugin initialized. Enter a design prompt or upload a sketch.";

    public string PromptText { get; set; } = string.Empty;
    public string OriginalPrompt { get; set; } = string.Empty;
    public string ModificationInstructionText { get; set; } = string.Empty;

    public DesignSpecification? ActiveSpecification { get; set; }
    public DesignSpecification? LastSuccessfulSpecification { get; set; }
    public AnalysisResponse? LastAnalysis { get; set; }
    public string AnalysisStatusText { get; set; } = "No analysis yet.";
    public string? LastAnalysisError { get; set; }

    public string? TrackedEntityId { get; set; }
    public string? TrackedDocumentKey { get; set; }
    public int Revision { get; set; }
    public string ValidationStatusText { get; set; } = "Not validated";
    public string DraftValidationError { get; set; } = string.Empty;
    public string RawJsonPreview { get; set; } = string.Empty;

    public bool IsClarificationRequired { get; set; }
    public string MissingParametersText { get; set; } = string.Empty;
    public string ClarificationQuestionsText { get; set; } = string.Empty;
    public string ClarificationAnswerText { get; set; } = string.Empty;

    public string? SelectedSketchPath { get; set; }
    public string SelectedSketchFileName { get; set; } = "No sketch selected.";
    public ImageSource? SketchPreviewImage { get; set; }

    public EditableParameterDraft Draft { get; } = new();

    public void ResetEditingStateOnly()
    {
        SidebarState = SidebarState.Ready;
        WorkflowStage = DesignWorkflowStage.Draft;
        StatusMessage = "Editing session reset. Existing CAD entities in the drawing were preserved.";
        PromptText = string.Empty;
        OriginalPrompt = string.Empty;
        ModificationInstructionText = string.Empty;

        ActiveSpecification = null;
        LastSuccessfulSpecification = null;
        LastAnalysis = null;
        AnalysisStatusText = "No analysis yet.";
        LastAnalysisError = null;
        ValidationStatusText = "Not validated";
        DraftValidationError = string.Empty;
        RawJsonPreview = string.Empty;

        // Release editing/regeneration ownership without deleting existing drawing solids.
        TrackedEntityId = null;
        TrackedDocumentKey = null;
        Revision = 0;

        IsClarificationRequired = false;
        MissingParametersText = string.Empty;
        ClarificationQuestionsText = string.Empty;
        ClarificationAnswerText = string.Empty;

        SelectedSketchPath = null;
        SelectedSketchFileName = "No sketch selected.";
        SketchPreviewImage = null;

        Draft.Clear();
    }
}
