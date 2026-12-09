using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DesignSim.Core.Features;

namespace DesignSim.Plugin.Features;

/// <summary>
/// Bindable editable parameter entry inside a selected parametric feature node.
/// Numeric and simple text parameters are editable; complex expressions/arrays remain inspectable safely.
/// </summary>
public sealed class FeatureParameterViewModel : INotifyPropertyChanged
{
    private string _valueText;
    private readonly Action _onEdited;

    public FeatureParameterViewModel(
        string name,
        string initialValue,
        string unitLabel,
        bool isNumeric,
        bool isEditable,
        Action onEdited)
    {
        Name = name;
        OriginalValueText = initialValue;
        _valueText = initialValue;
        UnitLabel = unitLabel;
        IsNumeric = isNumeric;
        IsEditable = isEditable;
        _onEdited = onEdited;
    }

    public string Name { get; }
    public string OriginalValueText { get; }
    public string UnitLabel { get; }
    public bool IsNumeric { get; }
    public bool IsEditable { get; }

    public string ValueText
    {
        get => _valueText;
        set
        {
            if (string.Equals(_valueText, value, StringComparison.Ordinal)) return;
            _valueText = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ValueText)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsModified)));
            _onEdited();
        }
    }

    public bool IsModified => !string.Equals(_valueText, OriginalValueText, StringComparison.Ordinal);

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// Bindable node inside the Parametric Feature Tree panel (Feature ID, type badge, dependencies, step status).
/// </summary>
public sealed class FeatureNodeViewModel : INotifyPropertyChanged
{
    private string _executionStatus = "pending";
    private string _message = string.Empty;
    private string _durationDisplay = string.Empty;

    public FeatureNodeViewModel(
        int stepIndex,
        FeatureDefinition feature,
        string units,
        Action onParameterEdited)
    {
        StepIndex = stepIndex;
        FeatureId = feature.Id;
        DisplayName = string.IsNullOrWhiteSpace(feature.Name) ? feature.Id : feature.Name!;
        FeatureType = feature.Type;
        List<string> refs = feature.GetAllReferencedFeatureIds().Distinct(StringComparer.Ordinal).ToList();
        DependenciesSummary = refs.Count == 0 ? "Root" : $"Depends on: {string.Join(", ", refs)}";

        foreach (var kv in feature.Parameters)
        {
            JsonElement el = kv.Value;
            bool editable = el.ValueKind is JsonValueKind.Number or JsonValueKind.String;
            bool isNum = el.ValueKind == JsonValueKind.Number;
            string text = el.ValueKind switch
            {
                JsonValueKind.Number => el.GetDouble().ToString("0.####", CultureInfo.InvariantCulture),
                JsonValueKind.String => el.GetString() ?? string.Empty,
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                _ => el.GetRawText()
            };
            string unit = InferUnitLabel(kv.Key, units, isNum);
            Parameters.Add(new FeatureParameterViewModel(kv.Key, text, unit, isNum, editable, onParameterEdited));
        }
    }

    public int StepIndex { get; }
    public string FeatureId { get; }
    public string DisplayName { get; }
    public string FeatureType { get; }
    public string DependenciesSummary { get; }
    public ObservableCollection<FeatureParameterViewModel> Parameters { get; } = new();

    public string ExecutionStatus
    {
        get => _executionStatus;
        set
        {
            if (string.Equals(_executionStatus, value, StringComparison.Ordinal)) return;
            _executionStatus = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HeaderLabel));
        }
    }

    public string Message
    {
        get => _message;
        set
        {
            if (string.Equals(_message, value, StringComparison.Ordinal)) return;
            _message = value;
            OnPropertyChanged();
        }
    }

    public string DurationDisplay
    {
        get => _durationDisplay;
        set
        {
            if (string.Equals(_durationDisplay, value, StringComparison.Ordinal)) return;
            _durationDisplay = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HeaderLabel));
        }
    }

    public string HeaderLabel =>
        string.IsNullOrWhiteSpace(DurationDisplay)
            ? $"{StepIndex}. {DisplayName} [{FeatureType}] ({ExecutionStatus})"
            : $"{StepIndex}. {DisplayName} [{FeatureType}] ({ExecutionStatus}, {DurationDisplay})";

    public event PropertyChangedEventHandler? PropertyChanged;

    private static string InferUnitLabel(string key, string specUnit, bool isNum)
    {
        if (!isNum) return string.Empty;
        string lower = key.ToLowerInvariant();
        if (lower.Contains("angle") || lower.EndsWith("_deg")) return "deg";
        if (lower.EndsWith("_count") || lower is "count" or "sides" or "rows" or "cols") return "cnt";
        return specUnit;
    }

    private void OnPropertyChanged([CallerMemberName] string? prop = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
}

/// <summary>
/// Per-session Feature Graph editor coordinator synchronizing UI node editing,
/// draft tracking, validation messages, and native step diagnostics.
/// </summary>
public sealed class FeatureEditorViewModel : INotifyPropertyChanged
{
    private FeatureDesignSpecification? _baseSpec;
    private FeatureNodeViewModel? _selectedFeature;
    private bool _hasPendingEdits;
    private string _executionOrderSummary = string.Empty;
    private string _outputBodiesSummary = string.Empty;
    private string _nativeDiagnosticsSummary = "No native feature execution yet.";

    public ObservableCollection<FeatureNodeViewModel> FeatureNodes { get; } = new();
    public ObservableCollection<FeatureParameterViewModel> GlobalParameters { get; } = new();

    public bool HasFeatureGraph => _baseSpec is not null && FeatureNodes.Count > 0;

    public FeatureNodeViewModel? SelectedFeature
    {
        get => _selectedFeature;
        set
        {
            if (ReferenceEquals(_selectedFeature, value)) return;
            _selectedFeature = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSelectedFeature));
        }
    }

    public bool HasSelectedFeature => SelectedFeature is not null;

    public bool HasPendingEdits
    {
        get => _hasPendingEdits;
        private set
        {
            if (_hasPendingEdits == value) return;
            _hasPendingEdits = value;
            OnPropertyChanged();
        }
    }

    public string ExecutionOrderSummary
    {
        get => _executionOrderSummary;
        private set
        {
            if (_executionOrderSummary == value) return;
            _executionOrderSummary = value;
            OnPropertyChanged();
        }
    }

    public string OutputBodiesSummary
    {
        get => _outputBodiesSummary;
        private set
        {
            if (_outputBodiesSummary == value) return;
            _outputBodiesSummary = value;
            OnPropertyChanged();
        }
    }

    public string NativeDiagnosticsSummary
    {
        get => _nativeDiagnosticsSummary;
        private set
        {
            if (_nativeDiagnosticsSummary == value) return;
            _nativeDiagnosticsSummary = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void LoadFeatureGraph(FeatureDesignSpecification? spec, IReadOnlyList<string>? executionOrder = null)
    {
        FeatureNodes.Clear();
        GlobalParameters.Clear();
        SelectedFeature = null;
        HasPendingEdits = false;

        if (spec is null || spec.Features.Count == 0)
        {
            _baseSpec = null;
            ExecutionOrderSummary = string.Empty;
            OutputBodiesSummary = string.Empty;
            NativeDiagnosticsSummary = "No active parametric feature graph.";
            RaiseGraphStateChanged();
            return;
        }

        _baseSpec = spec.DeepClone();
        foreach (var kv in _baseSpec.Parameters)
        {
            string valText = kv.Value.ToString("0.####", CultureInfo.InvariantCulture);
            GlobalParameters.Add(new FeatureParameterViewModel(
                kv.Key,
                valText,
                kv.Key.EndsWith("_count", StringComparison.OrdinalIgnoreCase) || kv.Key is "count" or "sides"
                    ? "cnt"
                    : _baseSpec.Units,
                isNumeric: true,
                isEditable: true,
                onEdited: OnAnyParameterEdited));
        }

        List<FeatureDefinition> ordered = new();
        if (executionOrder is not null && executionOrder.Count == _baseSpec.Features.Count)
        {
            var byId = _baseSpec.Features.ToDictionary(f => f.Id, StringComparer.Ordinal);
            foreach (string id in executionOrder)
            {
                if (byId.TryGetValue(id, out var f)) ordered.Add(f);
            }
        }
        if (ordered.Count == 0)
        {
            ordered.AddRange(_baseSpec.Features);
        }

        int step = 1;
        foreach (FeatureDefinition feat in ordered)
        {
            FeatureNodes.Add(new FeatureNodeViewModel(step++, feat, _baseSpec.Units, OnAnyParameterEdited));
        }

        SelectedFeature = FeatureNodes.FirstOrDefault();
        ExecutionOrderSummary = string.Join(" -> ", ordered.Select(f => f.Id));
        OutputBodiesSummary = _baseSpec.OutputBodies.Count > 0 ? string.Join(", ", _baseSpec.OutputBodies) : "None";
        RaiseGraphStateChanged();
    }

    public void ApplyStepDiagnostics(FeatureExecutionResult result)
    {
        var byId = FeatureNodes.ToDictionary(n => n.FeatureId, StringComparer.Ordinal);
        foreach (FeatureStepDiagnostic diag in result.StepDiagnostics)
        {
            if (byId.TryGetValue(diag.FeatureId, out var node))
            {
                node.ExecutionStatus = diag.Status;
                node.Message = diag.Message ?? string.Empty;
                node.DurationDisplay = diag.DurationMs > 0 ? $"{diag.DurationMs:F1} ms" : string.Empty;
            }
        }
        NativeDiagnosticsSummary = result.Succeeded
            ? $"{result.Message}"
            : $"FAILED at '{result.FailedFeatureId ?? "?"}': {result.Message}";
    }

    public bool TryBuildEditedSpecification(out FeatureDesignSpecification? updatedSpec, out string error)
    {
        error = string.Empty;
        if (_baseSpec is null)
        {
            updatedSpec = null;
            error = "No active feature graph is loaded.";
            return false;
        }

        updatedSpec = _baseSpec.DeepClone();

        foreach (FeatureParameterViewModel gp in GlobalParameters)
        {
            if (!double.TryParse(gp.ValueText, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ||
                double.IsNaN(d) || double.IsInfinity(d))
            {
                error = $"Global parameter '{gp.Name}' has invalid numeric value '{gp.ValueText}'.";
                return false;
            }
            updatedSpec.Parameters[gp.Name] = d;
        }

        var nodesById = FeatureNodes.ToDictionary(n => n.FeatureId, StringComparer.Ordinal);
        foreach (FeatureDefinition feat in updatedSpec.Features)
        {
            if (!nodesById.TryGetValue(feat.Id, out var node)) continue;
            foreach (FeatureParameterViewModel paramVm in node.Parameters)
            {
                if (!paramVm.IsEditable) continue;
                if (paramVm.IsNumeric)
                {
                    if (!double.TryParse(paramVm.ValueText, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ||
                        double.IsNaN(d) || double.IsInfinity(d))
                    {
                        error = $"Feature '{feat.Id}' parameter '{paramVm.Name}' must be a valid finite number (got '{paramVm.ValueText}').";
                        return false;
                    }
                    feat.Parameters[paramVm.Name] = JsonSerializer.SerializeToElement(d);
                }
                else
                {
                    feat.Parameters[paramVm.Name] = JsonSerializer.SerializeToElement(paramVm.ValueText.Trim());
                }
            }
        }

        return true;
    }

    public FeatureDesignSpecification? DiscardEdits()
    {
        if (_baseSpec is null) return null;
        FeatureDesignSpecification clean = _baseSpec.DeepClone();
        LoadFeatureGraph(clean);
        return clean;
    }

    private void OnAnyParameterEdited() =>
        HasPendingEdits = GlobalParameters.Any(p => p.IsModified) ||
                          FeatureNodes.Any(n => n.Parameters.Any(p => p.IsModified));

    private void RaiseGraphStateChanged()
    {
        OnPropertyChanged(nameof(HasFeatureGraph));
        OnPropertyChanged(nameof(HasSelectedFeature));
    }

    private void OnPropertyChanged([CallerMemberName] string? prop = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
}
