namespace DesignSim.CadEngine.Models;

/// <summary>
/// Machine-readable error codes returned by CAD validation and generation pipelines.
/// </summary>
public static class CadErrorCodes
{
    public const string None = "";
    public const string NullSpecification = "NULL_SPECIFICATION";
    public const string InvalidStatus = "INVALID_STATUS";
    public const string UnsupportedUnit = "UNSUPPORTED_UNIT";
    public const string UnsupportedModelType = "UNSUPPORTED_MODEL_TYPE";
    public const string MissingParameters = "MISSING_PARAMETERS";
    public const string InvalidDimensions = "INVALID_DIMENSIONS";
    public const string ConflictingParameters = "CONFLICTING_PARAMETERS";
    public const string InvalidHoleGeometry = "INVALID_HOLE_GEOMETRY";
    public const string ResourceLimitExceeded = "RESOURCE_LIMIT_EXCEEDED";
    public const string NoActiveDocument = "NO_ACTIVE_DOCUMENT";
    public const string ExtrusionFailed = "EXTRUSION_FAILED";
    public const string BooleanOperationFailed = "BOOLEAN_OPERATION_FAILED";
    public const string CadOperationFailed = "CAD_OPERATION_FAILED";
}

/// <summary>
/// Supported CAD geometry kinds handled by the DesignSim native engine.
/// </summary>
public enum CadModelKind
{
    RectangularPlate,
    Box,
    MountingPlate,
    Cylinder,
    LBracket,
    CircularFlange
}

/// <summary>
/// Structured outcome of pre-CAD specification and parameter validation.
/// </summary>
public sealed record GeometryValidationResult(
    bool IsValid,
    string ErrorCode,
    string? ErrorMessage,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings)
{
    public static GeometryValidationResult Ok(IReadOnlyList<string>? warnings = null) =>
        new(true, CadErrorCodes.None, null, Array.Empty<string>(), warnings ?? Array.Empty<string>());

    public static GeometryValidationResult Fail(
        string errorCode,
        string errorMessage,
        IReadOnlyList<string>? warnings = null) =>
        new(false, errorCode, errorMessage, new[] { errorMessage }, warnings ?? Array.Empty<string>());
}

/// <summary>
/// Validated, deterministic execution plan ready for AutoCAD Solid3d builders.
/// Contains zero Autodesk.AutoCAD types so mapping and calculations are testable without AutoCAD runtime.
/// </summary>
public sealed record CadGenerationPlan(
    CadModelKind ModelKind,
    string ModelType,
    double ExpectedVolume,
    IReadOnlyList<string> Warnings,
    IReadOnlyDictionary<string, double> AppliedDimensions,
    RectangularPlateParameters? RectangularPlate = null,
    BoxParameters? Box = null,
    MountingPlateParameters? MountingPlate = null,
    IReadOnlyList<Point2D>? ResolvedHoles = null,
    CylinderParameters? Cylinder = null,
    LBracketParameters? LBracket = null,
    FlangeParameters? Flange = null);

/// <summary>
/// Structured CAD generation response returned by CadGenerationService.
/// </summary>
public sealed record CadGenerationResult(
    bool Success,
    string ModelType,
    string EntityType,
    string EntityId,
    IReadOnlyList<string> EntityIds,
    string Summary,
    string? ErrorCode,
    string? ErrorMessage,
    IReadOnlyList<string> Warnings,
    double? ExpectedVolume,
    double? MeasuredVolume,
    IReadOnlyDictionary<string, double> AppliedDimensions)
{
    public static CadGenerationResult Succeeded(
        string modelType,
        string entityType,
        string entityId,
        string summary,
        double? expectedVolume,
        double? measuredVolume,
        IReadOnlyList<string>? warnings = null,
        IReadOnlyDictionary<string, double>? appliedDimensions = null,
        IReadOnlyList<string>? additionalEntityIds = null)
    {
        IReadOnlyList<string> ids = additionalEntityIds is { Count: > 0 }
            ? additionalEntityIds
            : (string.IsNullOrEmpty(entityId) ? Array.Empty<string>() : new[] { entityId });

        return new CadGenerationResult(
            Success: true,
            ModelType: modelType,
            EntityType: entityType,
            EntityId: entityId,
            EntityIds: ids,
            Summary: summary,
            ErrorCode: null,
            ErrorMessage: null,
            Warnings: warnings ?? Array.Empty<string>(),
            ExpectedVolume: expectedVolume,
            MeasuredVolume: measuredVolume,
            AppliedDimensions: appliedDimensions ?? new Dictionary<string, double>());
    }

    public static CadGenerationResult Failed(
        string modelType,
        string errorCode,
        string errorMessage,
        IReadOnlyList<string>? warnings = null) =>
        new(
            Success: false,
            ModelType: modelType,
            EntityType: string.Empty,
            EntityId: string.Empty,
            EntityIds: Array.Empty<string>(),
            Summary: errorMessage,
            ErrorCode: errorCode,
            ErrorMessage: errorMessage,
            Warnings: warnings ?? Array.Empty<string>(),
            ExpectedVolume: null,
            MeasuredVolume: null,
            AppliedDimensions: new Dictionary<string, double>());
}
