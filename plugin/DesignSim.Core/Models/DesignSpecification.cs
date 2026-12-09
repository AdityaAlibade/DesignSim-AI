using System.Text.Json;
using System.Text.Json.Serialization;

namespace DesignSim.Core.Models;

/// <summary>
/// Shared CAD design specification contract exchanged between the AutoCAD plugin,
/// FastAPI backend, and AI interpreter.
/// </summary>
public class DesignSpecification
{
    [JsonPropertyName("schema_version")]
    public string SchemaVersion { get; set; } = "1.0";

    [JsonPropertyName("status")]
    public string Status { get; set; } = "ready";

    [JsonPropertyName("model_type")]
    public string ModelType { get; set; } = "mounting_plate";

    [JsonPropertyName("units")]
    public string Units { get; set; } = "mm";

    [JsonPropertyName("parameters")]
    public DesignParameters Parameters { get; set; } = new();

    [JsonPropertyName("material")]
    public string Material { get; set; } = "aluminium";

    [JsonPropertyName("missing_parameters")]
    public List<string> MissingParameters { get; set; } = new();

    [JsonPropertyName("validation_errors")]
    public List<string> ValidationErrors { get; set; } = new();

    [JsonPropertyName("error_title")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ErrorTitle { get; set; }

    [JsonPropertyName("clarification_questions")]
    public List<string> ClarificationQuestions { get; set; } = new();

    /// <summary>
    /// Creates an isolated deep copy of this specification so draft edits never mutate
    /// the last validated snapshot in place.
    /// </summary>
    public DesignSpecification DeepClone() => new()
    {
        SchemaVersion = SchemaVersion,
        Status = Status,
        ModelType = ModelType,
        Units = Units,
        Parameters = Parameters?.DeepClone() ?? new DesignParameters(),
        Material = Material,
        MissingParameters = new List<string>(MissingParameters),
        ValidationErrors = new List<string>(ValidationErrors),
        ErrorTitle = ErrorTitle,
        ClarificationQuestions = new List<string>(ClarificationQuestions)
    };
}

public sealed class HolePosition
{
    [JsonPropertyName("x")]
    public double X { get; set; }

    [JsonPropertyName("y")]
    public double Y { get; set; }

    public HolePosition DeepClone() => new() { X = X, Y = Y };
}

/// <summary>
/// Parametric dimensions for CAD generation. Matches Python DesignParameters fields
/// and preserves additional shape-specific parameters via extension data.
/// </summary>
public sealed class DesignParameters
{
    [JsonPropertyName("length")]
    public double? Length { get; set; }

    [JsonPropertyName("width")]
    public double? Width { get; set; }

    [JsonPropertyName("side")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Side { get; set; }

    [JsonPropertyName("thickness")]
    public double? Thickness { get; set; }

    [JsonPropertyName("height")]
    public double? Height { get; set; }

    [JsonPropertyName("radius")]
    public double? Radius { get; set; }

    [JsonPropertyName("diameter")]
    public double? Diameter { get; set; }

    [JsonPropertyName("hole_diameter")]
    public double? HoleDiameter { get; set; }

    [JsonPropertyName("hole_count")]
    public int? HoleCount { get; set; }

    [JsonPropertyName("hole_position")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? HolePosition { get; set; }

    [JsonPropertyName("edge_offset")]
    public double? EdgeOffset { get; set; }

    [JsonPropertyName("hole_positions")]
    public List<HolePosition>? HolePositions { get; set; }

    [JsonPropertyName("outer_diameter")]
    public double? OuterDiameter { get; set; }

    [JsonPropertyName("inner_diameter")]
    public double? InnerDiameter { get; set; }

    [JsonPropertyName("bore_diameter")]
    public double? BoreDiameter { get; set; }

    [JsonPropertyName("bolt_hole_diameter")]
    public double? BoltHoleDiameter { get; set; }

    [JsonPropertyName("bolt_hole_count")]
    public int? BoltHoleCount { get; set; }

    [JsonPropertyName("bolt_circle_diameter")]
    public double? BoltCircleDiameter { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalParameters { get; set; }

    public DesignParameters DeepClone() => new()
    {
        Length = Length,
        Width = Width,
        Side = Side,
        Thickness = Thickness,
        Height = Height,
        Radius = Radius,
        Diameter = Diameter,
        HoleDiameter = HoleDiameter,
        HoleCount = HoleCount,
        HolePosition = HolePosition,
        EdgeOffset = EdgeOffset,
        HolePositions = HolePositions?.Select(h => h.DeepClone()).ToList(),
        OuterDiameter = OuterDiameter,
        InnerDiameter = InnerDiameter,
        BoreDiameter = BoreDiameter,
        BoltHoleDiameter = BoltHoleDiameter,
        BoltHoleCount = BoltHoleCount,
        BoltCircleDiameter = BoltCircleDiameter,
        AdditionalParameters = AdditionalParameters is null
            ? null
            : new Dictionary<string, JsonElement>(AdditionalParameters)
    };
}
