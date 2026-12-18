using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DesignSim.Core.Features;

namespace DesignSim.Plugin.Features;

/// <summary>
/// Bindable editable parameter entry inside a selected parametric feature node.
/// Resolves global parameter references cleanly into readable numbers instead of raw JSON objects.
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
        Action onEdited,
        string? referencedGlobalParam = null)
    {
        Name = name;
        DisplayLabel = FormatLabel(name);
        ReferencedGlobalParam = referencedGlobalParam;
        OriginalValueText = initialValue;
        _valueText = initialValue;
        UnitLabel = unitLabel;
        IsNumeric = isNumeric;
        IsEditable = isEditable;
        _onEdited = onEdited;
    }

    public string Name { get; }
    public string DisplayLabel { get; }
    public string? ReferencedGlobalParam { get; }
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

    private static string FormatLabel(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return raw;
        return raw.Trim().ToLowerInvariant() switch
        {
            "across_flats" => "Across Flats",
            "nominal_diameter" => "Nominal Dia",
            "shaft_diameter" => "Shaft Dia",
            "length_below_head" => "Shaft Length",
            "head_height" => "Head Height",
            "head_diameter" => "Head Dia",
            "threaded_length" => "Threaded Len",
            "thread_start_z" => "Thread Start Z",
            "detail_level" => "Thread Detail",
            "tooth_count" => "Teeth",
            "pressure_angle_deg" => "Pressure Angle",
            "face_width" => "Face Width",
            "bore_diameter" => "Bore Dia",
            "socket_across_flats" => "Socket AF",
            "socket_depth" => "Socket Depth",
            "included_angle_deg" => "Countersink Ang",
            "edge_selector" => "Edge Target",
            "cabinet_width" => "Cabinet Width",
            "cabinet_depth" => "Cabinet Depth",
            "cabinet_height" => "Cabinet Height",
            "wall_thickness" => "Wall Thickness",
            "door_width" => "Door Width",
            "door_height" => "Door Height",
            "door_thickness" => "Door Thickness",
            "lock_hole_diameter" => "Lock Hole Dia",
            "hinge_barrel_diameter" => "Hinge Dia",
            "hinge_barrel_length" => "Hinge Length",
            _ => string.Join(" ", raw.Split('_', StringSplitOptions.RemoveEmptyEntries)
                .Select(w => char.ToUpperInvariant(w[0]) + w[1..]))
        };
    }
}

/// <summary>
/// Read-only assembly component summary item displayed for multi-body fastener assemblies.
/// </summary>
public sealed class AssemblyComponentItem
{
    public AssemblyComponentItem(string bodyId, string componentTitle, string material, string summary)
    {
        BodyId = bodyId;
        ComponentTitle = componentTitle;
        Material = material;
        Summary = summary;
    }

    public string BodyId { get; }
    public string ComponentTitle { get; }
    public string Material { get; }
    public string Summary { get; }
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
        Action onParameterEdited,
        IReadOnlyDictionary<string, double>? namedParameters = null)
    {
        StepIndex = stepIndex;
        FeatureId = feature.Id;
        DisplayName = string.IsNullOrWhiteSpace(feature.Name) ? HumanizeFeatureId(feature) : feature.Name!;
        FeatureType = feature.Type;
        List<string> refs = feature.GetAllReferencedFeatureIds().Distinct(StringComparer.Ordinal).ToList();
        DependenciesSummary = refs.Count == 0 ? "Root" : $"Depends on: {string.Join(", ", refs)}";

        foreach (var kv in feature.Parameters)
        {
            JsonElement el = kv.Value;
            string? paramRef = null;
            bool editable;
            bool isNum;
            string text;

            if (el.ValueKind == JsonValueKind.Object &&
                el.TryGetProperty("parameter_ref", out JsonElement refEl) &&
                refEl.ValueKind == JsonValueKind.String)
            {
                paramRef = refEl.GetString();
                if (!string.IsNullOrWhiteSpace(paramRef) &&
                    namedParameters is not null &&
                    namedParameters.TryGetValue(paramRef, out double resolvedVal))
                {
                    editable = true;
                    isNum = true;
                    text = resolvedVal.ToString("0.####", CultureInfo.InvariantCulture);
                }
                else
                {
                    editable = false;
                    isNum = false;
                    text = string.IsNullOrWhiteSpace(paramRef) ? el.GetRawText() : $"@{paramRef}";
                }
            }
            else
            {
                editable = el.ValueKind is JsonValueKind.Number or JsonValueKind.String;
                isNum = el.ValueKind == JsonValueKind.Number;
                text = el.ValueKind switch
                {
                    JsonValueKind.Number => el.GetDouble().ToString("0.####", CultureInfo.InvariantCulture),
                    JsonValueKind.String => el.GetString() ?? string.Empty,
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    _ => el.GetRawText()
                };
            }

            string unit = InferUnitLabel(kv.Key, units, isNum);
            Parameters.Add(new FeatureParameterViewModel(kv.Key, text, unit, isNum, editable, onParameterEdited, paramRef));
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

    private static string HumanizeFeatureId(FeatureDefinition f) => f.Type switch
    {
        "extrude" => "Solid Extrusion",
        "revolve" => "Revolved Body",
        "helix_path" => "Helical Path",
        "sweep" => "Swept Profile",
        "external_thread" => "External Thread",
        "internal_thread" => "Internal Thread",
        "involute_gear_profile" => "Gear Tooth Profile",
        "chamfer" => "Edge Chamfer",
        "fillet" => "Edge Fillet",
        "transform" => "Component Transform",
        _ => f.Id
    };

    private static string InferUnitLabel(string key, string specUnit, bool isNum)
    {
        if (!isNum) return string.Empty;
        string lower = key.ToLowerInvariant();
        if (lower.Contains("angle") || lower.EndsWith("_deg")) return "deg";
        if (lower == "tooth_count") return "t";
        if (lower.EndsWith("_count") || lower is "count" or "sides" or "rows" or "cols") return "cnt";
        return specUnit;
    }

    private void OnPropertyChanged([CallerMemberName] string? prop = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
}

/// <summary>
/// Per-session Feature Graph editor coordinator synchronizing UI node editing,
/// contextual thread detail preference, assembly inspection, draft tracking, and step diagnostics.
/// </summary>
public sealed class FeatureEditorViewModel : INotifyPropertyChanged
{
    private FeatureDesignSpecification? _baseSpec;
    private FeatureNodeViewModel? _selectedFeature;
    private bool _hasPendingEdits;
    private string _executionOrderSummary = string.Empty;
    private string _outputBodiesSummary = string.Empty;
    private string _nativeDiagnosticsSummary = "No native feature execution yet.";
    private string _assemblyOverviewSummary = string.Empty;
    private string _geometryExecutionState = "Pending CAD Execution";

    public ObservableCollection<FeatureNodeViewModel> FeatureNodes { get; } = new();
    public ObservableCollection<FeatureParameterViewModel> GlobalParameters { get; } = new();
    public ObservableCollection<AssemblyComponentItem> AssemblyComponents { get; } = new();

    public bool HasFeatureGraph => _baseSpec is not null && FeatureNodes.Count > 0;
    public bool IsMultiBodyAssembly => AssemblyComponents.Count > 1;
    public bool IsEnclosureAssembly => _baseSpec is not null &&
        _baseSpec.Parameters.ContainsKey("cabinet_width") &&
        _baseSpec.Parameters.ContainsKey("cabinet_depth");
    public bool HasEnclosureOverview => !string.IsNullOrWhiteSpace(_assemblyOverviewSummary);
    public bool HasThreadedFeatures => FeatureNodes.Any(n => n.FeatureType is "external_thread" or "internal_thread");

    public string AssemblyOverviewSummary
    {
        get => _assemblyOverviewSummary;
        private set
        {
            if (_assemblyOverviewSummary == value) return;
            _assemblyOverviewSummary = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasEnclosureOverview));
        }
    }

    public bool IsDetailedThreadMode
    {
        get
        {
            FeatureNodeViewModel? th = FeatureNodes.FirstOrDefault(n => n.FeatureType is "external_thread" or "internal_thread");
            FeatureParameterViewModel? p = th?.Parameters.FirstOrDefault(x => x.Name == "detail_level");
            return p is not null && string.Equals(p.ValueText.Trim(), "detailed", StringComparison.OrdinalIgnoreCase);
        }
        set
        {
            string target = value ? "detailed" : "simplified";
            bool changed = false;
            foreach (FeatureNodeViewModel node in FeatureNodes.Where(n => n.FeatureType is "external_thread" or "internal_thread"))
            {
                FeatureParameterViewModel? p = node.Parameters.FirstOrDefault(x => x.Name == "detail_level");
                if (p is not null && !string.Equals(p.ValueText, target, StringComparison.OrdinalIgnoreCase))
                {
                    p.ValueText = target;
                    changed = true;
                }
            }
            if (changed)
            {
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsSimplifiedThreadMode));
                OnPropertyChanged(nameof(ShowDetailedThreadPerfWarning));
            }
        }
    }

    public bool IsSimplifiedThreadMode
    {
        get => !IsDetailedThreadMode;
        set
        {
            if (value) IsDetailedThreadMode = false;
        }
    }

    public bool ShowDetailedThreadPerfWarning => HasThreadedFeatures && IsDetailedThreadMode;

    public string ThreadDetailPerformanceWarning =>
        "Detailed helical geometry generates 3D helix sweeps and Booleans inside AutoCAD and increases compute time.";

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
        AssemblyComponents.Clear();
        SelectedFeature = null;
        HasPendingEdits = false;

        if (spec is null || spec.Features.Count == 0)
        {
            _baseSpec = null;
            ExecutionOrderSummary = string.Empty;
            OutputBodiesSummary = string.Empty;
            NativeDiagnosticsSummary = "No active parametric feature graph.";
            _geometryExecutionState = "Pending CAD Execution";
            AssemblyOverviewSummary = string.Empty;
            RaiseGraphStateChanged();
            return;
        }

        _baseSpec = spec.DeepClone();
        _geometryExecutionState = "Validated (Pending Native CAD)";
        foreach (var kv in _baseSpec.Parameters)
        {
            string valText = kv.Value.ToString("0.####", CultureInfo.InvariantCulture);
            GlobalParameters.Add(new FeatureParameterViewModel(
                kv.Key,
                valText,
                kv.Key.EndsWith("_count", StringComparison.OrdinalIgnoreCase) || kv.Key is "count" or "sides" or "tooth_count"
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
            FeatureNodes.Add(new FeatureNodeViewModel(step++, feat, _baseSpec.Units, OnAnyParameterEdited, _baseSpec.Parameters));
        }

        if (_baseSpec.OutputBodies.Count > 1)
        {
            var byId = _baseSpec.Features.ToDictionary(f => f.Id, StringComparer.Ordinal);
            foreach (string bodyId in _baseSpec.OutputBodies)
            {
                byId.TryGetValue(bodyId, out FeatureDefinition? f);
                string title = !string.IsNullOrWhiteSpace(f?.Name) ? f!.Name! : bodyId;
                string summary = bodyId.StartsWith("hinge_", StringComparison.OrdinalIgnoreCase)
                    ? "Simplified static hinge (barrel + leaves, non-articulating)"
                    : bodyId == "enclosure_cabinet"
                        ? "Open-front hollow cabinet (-Y)"
                        : bodyId.StartsWith("enclosure_door", StringComparison.OrdinalIgnoreCase)
                            ? "Separate inset door (+Y)"
                            : f?.Type == "transform" && f.Parameters.TryGetValue("translation", out var trEl)
                                ? $"Transform {trEl.GetRawText()} mm"
                                : $"Type: {f?.Type ?? "solid"}";
                AssemblyComponents.Add(new AssemblyComponentItem(bodyId, title, _baseSpec.Material, summary));
            }
        }

        SelectedFeature = FeatureNodes.FirstOrDefault();
        ExecutionOrderSummary = string.Join(" -> ", ordered.Select(f => f.Id));
        OutputBodiesSummary = _baseSpec.OutputBodies.Count > 0 ? string.Join(", ", _baseSpec.OutputBodies) : "None";
        RefreshAssemblyOverviewSummary();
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
        _geometryExecutionState = result.Succeeded
            ? $"CAD Confirmed ({result.OutputEntityIds.Count} native solid(s))"
            : $"CAD Rolled Back ({result.ErrorCode ?? "CAD_ERROR"})";
        RefreshAssemblyOverviewSummary();
        NativeDiagnosticsSummary = result.Succeeded
            ? $"{result.Message}"
            : (!string.IsNullOrWhiteSpace(result.FailedFeatureId)
                ? $"FAILED at '{result.FailedFeatureId}' ({result.FailedFeatureType ?? "unknown"}): {result.Message}"
                : $"FAILED ({result.ErrorCode ?? "CAD_ERROR"}): {result.Message}");
    }

    private void RefreshAssemblyOverviewSummary()
    {
        if (_baseSpec is null || !IsEnclosureAssembly)
        {
            AssemblyOverviewSummary = string.Empty;
            return;
        }

        var p = _baseSpec.Parameters;
        string Fmt(string k) => p.TryGetValue(k, out double v) ? v.ToString("0.##", CultureInfo.InvariantCulture) : "?";
        int hingeCount = _baseSpec.OutputBodies.Count(b => b.StartsWith("hinge_", StringComparison.OrdinalIgnoreCase));
        string hingeLine = hingeCount > 0
            ? $"{hingeCount}x Simplified Static Hinges (Ø{Fmt("hinge_barrel_diameter")} x {Fmt("hinge_barrel_length")} mm barrel + leaves; non-articulating)"
            : "None";
        string lockLine = p.TryGetValue("lock_hole_diameter", out double ld)
            ? $"Ø{ld.ToString("0.##", CultureInfo.InvariantCulture)} mm (Y-axis through-door)"
            : "None";

        AssemblyOverviewSummary =
            $"Cabinet: {Fmt("cabinet_width")} × {Fmt("cabinet_height")} × {Fmt("cabinet_depth")} mm (Wall {Fmt("wall_thickness")} mm, Open Front -Y)\n" +
            $"Door: {Fmt("door_width")} × {Fmt("door_height")} × {Fmt("door_thickness")} mm | Lock Hole: {lockLine}\n" +
            $"Hinges: {hingeLine}\n" +
            $"Material: {_baseSpec.Material} | Solids: {_baseSpec.OutputBodies.Count} | Status: {_geometryExecutionState}";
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
                error = $"Global parameter '{gp.DisplayLabel}' has invalid numeric value '{gp.ValueText}'.";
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
                        error = $"Feature '{feat.Id}' parameter '{paramVm.DisplayLabel}' must be a valid finite number (got '{paramVm.ValueText}').";
                        return false;
                    }
                    if (!string.IsNullOrWhiteSpace(paramVm.ReferencedGlobalParam))
                    {
                        if (paramVm.IsModified)
                        {
                            updatedSpec.Parameters[paramVm.ReferencedGlobalParam] = d;
                        }
                    }
                    else
                    {
                        feat.Parameters[paramVm.Name] = JsonSerializer.SerializeToElement(d);
                    }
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

    private void OnAnyParameterEdited()
    {
        HasPendingEdits = GlobalParameters.Any(p => p.IsModified) ||
                          FeatureNodes.Any(n => n.Parameters.Any(p => p.IsModified));
        OnPropertyChanged(nameof(IsDetailedThreadMode));
        OnPropertyChanged(nameof(IsSimplifiedThreadMode));
        OnPropertyChanged(nameof(ShowDetailedThreadPerfWarning));
    }

    private void RaiseGraphStateChanged()
    {
        OnPropertyChanged(nameof(HasFeatureGraph));
        OnPropertyChanged(nameof(HasSelectedFeature));
        OnPropertyChanged(nameof(IsMultiBodyAssembly));
        OnPropertyChanged(nameof(HasThreadedFeatures));
        OnPropertyChanged(nameof(IsDetailedThreadMode));
        OnPropertyChanged(nameof(IsSimplifiedThreadMode));
        OnPropertyChanged(nameof(ShowDetailedThreadPerfWarning));
    }

    private void OnPropertyChanged([CallerMemberName] string? prop = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
}
