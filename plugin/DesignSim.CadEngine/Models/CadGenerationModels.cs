namespace DesignSim.CadEngine.Models;

/// <summary>
/// Machine-readable error codes returned by CAD validation, regeneration, and placement pipelines.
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
    public const string WrongDocument = "WRONG_DOCUMENT";
    public const string MissingEntity = "MISSING_ENTITY";
    public const string UnsupportedPlacementTransform = "UNSUPPORTED_PLACEMENT_TRANSFORM";
    public const string ExtrusionFailed = "EXTRUSION_FAILED";
    public const string BooleanOperationFailed = "BOOLEAN_OPERATION_FAILED";
    public const string TransactionFailed = "TRANSACTION_FAILED";
    public const string RevisionRestoreFailed = "REVISION_RESTORE_FAILED";
    public const string ExportFailed = "EXPORT_FAILED";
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
/// Explicit rigid placement specification (translation + planar Z rotation).
/// Non-uniform scaling and mirroring are rejected cleanly by PlacementValidator.
/// </summary>
public sealed record PlacementTransform(
    Point3D Translation,
    double RotationZDegrees = 0.0,
    double ScaleX = 1.0,
    double ScaleY = 1.0,
    double ScaleZ = 1.0,
    bool IsMirrored = false)
{
    public static PlacementTransform Identity { get; } = new(new Point3D(0, 0, 0));

    public static PlacementTransform Rigid(Point3D translation, double rotationZDegrees = 0.0) =>
        new(translation, rotationZDegrees, 1.0, 1.0, 1.0, false);
}

/// <summary>
/// Controls regeneration behavior such as placement preservation, visual properties,
/// missing-entity recovery, and tracked revision metadata.
/// </summary>
public sealed record CadGenerationOptions(
    PlacementTransform? Placement = null,
    bool PreservePlacement = true,
    bool PreserveVisualProperties = true,
    bool AllowMissingEntityRecovery = false,
    int Revision = 1,
    string? DesignId = null,
    bool AllowUnitlessDrawing = true,
    bool SkipReplacementIfGeometryUnchanged = true,
    string? OperationId = null);

public enum CadExportFormat
{
    Dwg,
    Dxf
}

public sealed record CadEntityMetadata(
    string SchemaVersion,
    string ModelType,
    string Units,
    string Material,
    int Revision,
    string? DesignId,
    double ExpectedVolume,
    Point3D CanonicalCentroid,
    PlacementTransform Placement,
    string GeometrySignature);

public sealed record CadExportResult(
    bool Success,
    string OutputPath,
    CadExportFormat Format,
    string ExportScope,
    string? EntityId,
    string? ErrorCode,
    string? ErrorMessage);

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
/// Structured CAD generation/regeneration response returned by CadGenerationService.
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
    IReadOnlyDictionary<string, double> AppliedDimensions,
    string? PreviousEntityId = null,
    bool PlacementPreserved = false,
    bool PreviousEntityMissing = false,
    string? DocumentKey = null,
    int Revision = 0,
    string? OperationId = null,
    string? DesignId = null,
    string? Material = null,
    bool GeometryReplaced = true,
    PlacementTransform? AppliedPlacement = null,
    bool OriginalGeometryPreserved = false,
    double? VolumeDeviationMm3 = null)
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
        IReadOnlyList<string>? additionalEntityIds = null,
        string? previousEntityId = null,
        bool placementPreserved = false,
        bool previousEntityMissing = false,
        string? documentKey = null,
        int revision = 0,
        string? operationId = null,
        string? designId = null,
        string? material = null,
        bool geometryReplaced = true,
        PlacementTransform? appliedPlacement = null,
        bool originalGeometryPreserved = false,
        double? volumeDeviationMm3 = null)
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
            AppliedDimensions: appliedDimensions ?? new Dictionary<string, double>(),
            PreviousEntityId: previousEntityId,
            PlacementPreserved: placementPreserved,
            PreviousEntityMissing: previousEntityMissing,
            DocumentKey: documentKey,
            Revision: revision,
            OperationId: operationId,
            DesignId: designId,
            Material: material,
            GeometryReplaced: geometryReplaced,
            AppliedPlacement: appliedPlacement,
            OriginalGeometryPreserved: originalGeometryPreserved,
            VolumeDeviationMm3: volumeDeviationMm3);
    }

    public static CadGenerationResult Failed(
        string modelType,
        string errorCode,
        string errorMessage,
        IReadOnlyList<string>? warnings = null,
        string? previousEntityId = null,
        bool previousEntityMissing = false,
        string? documentKey = null,
        int revision = 0,
        string? operationId = null,
        string? designId = null,
        bool originalGeometryPreserved = false) =>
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
            AppliedDimensions: new Dictionary<string, double>(),
            PreviousEntityId: previousEntityId,
            PlacementPreserved: false,
            PreviousEntityMissing: previousEntityMissing,
            DocumentKey: documentKey,
            Revision: revision,
            OperationId: operationId,
            DesignId: designId,
            OriginalGeometryPreserved: originalGeometryPreserved);
}
