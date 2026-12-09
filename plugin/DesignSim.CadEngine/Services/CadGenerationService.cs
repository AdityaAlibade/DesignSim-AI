using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using DesignSim.CadEngine.Generators;
using DesignSim.CadEngine.Models;
using DesignSim.CadEngine.Utilities;
using DesignSim.Core.Models;

namespace DesignSim.CadEngine.Services;

/// <summary>
/// Centralized factory interface creating native AutoCAD Solid3d geometry from validated CadGenerationPlan instances.
/// </summary>
public interface ICadGeometryFactory
{
    CadGenerationResult Generate(Document? document, DesignSpecification? specification);
}

/// <summary>
/// High-level CAD generation and transaction-safe regeneration contract consuming validated DesignSpecification objects.
/// </summary>
public interface ICadGenerationService : ICadGeometryFactory
{
    GeometryValidationResult ValidateSpecification(DesignSpecification? specification);

    CadGenerationResult Generate(
        Document? document,
        DesignSpecification? specification,
        CadGenerationOptions? options);

    CadGenerationResult Regenerate(
        Document? document,
        DesignSpecification? specification,
        ObjectId? previousEntityId = null);

    CadGenerationResult Regenerate(
        Document? document,
        DesignSpecification? specification,
        ObjectId? previousEntityId,
        CadGenerationOptions? options);

    CadGenerationResult RestoreRevision(
        Document? document,
        DesignSpecification? historicalSpecification,
        ObjectId? currentEntityId,
        int targetRevision,
        CadGenerationOptions? options = null);

    CadGenerationResult UndoLastGeometryChange(
        Document? document,
        DesignSpecification? previousSpecification,
        ObjectId? currentEntityId,
        int targetRevision,
        CadGenerationOptions? options = null);

    CadEntityMetadata? TryReadEntityMetadata(Document? document, ObjectId entityId);
}

/// <summary>
/// Orchestrates specification validation, model dispatch, atomic transaction-safe Solid3d creation
/// and replacement, volume verification, metadata tagging, visual/placement preservation, and document checks.
/// </summary>
public sealed class CadGenerationService : ICadGenerationService
{
    private const string DesignSimAppName = "DESIGNSIM_AI";

    private readonly RectangularPlateGenerator _plateGenerator = new();
    private readonly MountingPlateGenerator _mountingPlateGenerator = new();
    private readonly CylinderGenerator _cylinderGenerator = new();
    private readonly LBracketGenerator _lBracketGenerator = new();
    private readonly FlangeGenerator _flangeGenerator = new();

    public GeometryValidationResult ValidateSpecification(DesignSpecification? specification)
    {
        (GeometryValidationResult validation, _) = CadSpecificationMapper.TryMap(specification);
        return validation;
    }

    public CadGenerationResult Generate(Document? document, DesignSpecification? specification) =>
        Generate(document, specification, options: null);

    public CadGenerationResult Generate(
        Document? document,
        DesignSpecification? specification,
        CadGenerationOptions? options) =>
        ExecuteAtomic(document, specification, previousEntityId: null, options ?? new CadGenerationOptions());

    public CadGenerationResult Regenerate(
        Document? document,
        DesignSpecification? specification,
        ObjectId? previousEntityId = null) =>
        Regenerate(document, specification, previousEntityId, options: null);

    public CadGenerationResult Regenerate(
        Document? document,
        DesignSpecification? specification,
        ObjectId? previousEntityId,
        CadGenerationOptions? options) =>
        ExecuteAtomic(document, specification, previousEntityId, options ?? new CadGenerationOptions());

    public CadGenerationResult RestoreRevision(
        Document? document,
        DesignSpecification? historicalSpecification,
        ObjectId? currentEntityId,
        int targetRevision,
        CadGenerationOptions? options = null)
    {
        CadGenerationOptions effective = (options ?? new CadGenerationOptions()) with
        {
            Revision = targetRevision > 0 ? targetRevision : 1,
            PreservePlacement = true,
            PreserveVisualProperties = true
        };

        CadGenerationResult result = ExecuteAtomic(document, historicalSpecification, currentEntityId, effective);
        if (!result.Success && string.Equals(result.ErrorCode, CadErrorCodes.CadOperationFailed, StringComparison.Ordinal))
        {
            return result with
            {
                ErrorCode = CadErrorCodes.RevisionRestoreFailed,
                OriginalGeometryPreserved = true
            };
        }

        return result;
    }

    public CadGenerationResult UndoLastGeometryChange(
        Document? document,
        DesignSpecification? previousSpecification,
        ObjectId? currentEntityId,
        int targetRevision,
        CadGenerationOptions? options = null) =>
        RestoreRevision(document, previousSpecification, currentEntityId, targetRevision, options);

    public CadEntityMetadata? TryReadEntityMetadata(Document? document, ObjectId entityId)
    {
        if (document is null || entityId.IsNull || !entityId.IsValid || entityId.IsErased ||
            entityId.Database != document.Database)
        {
            return null;
        }

        try
        {
            return TransactionHelper.ExecuteInModelSpace(document, (_, tr, _) =>
            {
                if (tr.GetObject(entityId, OpenMode.ForRead, openErased: false) is not Entity ent || ent.IsErased)
                {
                    return null;
                }

                return TryReadMetadataXData(ent, out _, out _, out _, out _, out _, out _, out _)
                    ? ReadMetadataRecord(ent)
                    : null;
            });
        }
        catch
        {
            return null;
        }
    }

    internal CadOperationResult DispatchPlan(Document document, CadGenerationPlan plan) =>
        plan.ModelKind switch
        {
            CadModelKind.RectangularPlate => _plateGenerator.Generate(document, plan.RectangularPlate!),
            CadModelKind.Box => _plateGenerator.Generate(
                document,
                new RectangularPlateParameters(
                    plan.Box!.Origin,
                    plan.Box.Length,
                    plan.Box.Width,
                    plan.Box.Height)),
            CadModelKind.MountingPlate => _mountingPlateGenerator.Generate(document, plan.MountingPlate!),
            CadModelKind.Cylinder => _cylinderGenerator.Generate(document, plan.Cylinder!),
            CadModelKind.LBracket => _lBracketGenerator.Generate(document, plan.LBracket!),
            CadModelKind.CircularFlange => _flangeGenerator.Generate(document, plan.Flange!),
            _ => throw new NotSupportedException($"Unsupported CAD model kind '{plan.ModelKind}'.")
        };

    private (Solid3d Solid, string Summary, double ExpectedVolume, double MeasuredVolume) BuildSolidForPlan(
        Database db,
        CadGenerationPlan plan) =>
        plan.ModelKind switch
        {
            CadModelKind.RectangularPlate => _plateGenerator.BuildSolid(db, plan.RectangularPlate!),
            CadModelKind.Box => _plateGenerator.BuildSolid(
                db,
                new RectangularPlateParameters(
                    plan.Box!.Origin,
                    plan.Box.Length,
                    plan.Box.Width,
                    plan.Box.Height)),
            CadModelKind.MountingPlate => _mountingPlateGenerator.BuildSolid(db, plan.MountingPlate!),
            CadModelKind.Cylinder => _cylinderGenerator.BuildSolid(db, plan.Cylinder!),
            CadModelKind.LBracket => _lBracketGenerator.BuildSolid(db, plan.LBracket!),
            CadModelKind.CircularFlange => _flangeGenerator.BuildSolid(db, plan.Flange!),
            _ => throw new NotSupportedException($"Unsupported CAD model kind '{plan.ModelKind}'.")
        };

    private CadGenerationResult ExecuteAtomic(
        Document? document,
        DesignSpecification? specification,
        ObjectId? previousEntityId,
        CadGenerationOptions options)
    {
        string operationId = string.IsNullOrWhiteSpace(options.OperationId)
            ? Guid.NewGuid().ToString("N")[..12]
            : options.OperationId.Trim();
        string rawModelType = specification?.ModelType?.Trim() ?? string.Empty;
        string material = string.IsNullOrWhiteSpace(specification?.Material)
            ? "unspecified"
            : specification.Material.Trim();
        string? prevIdString = previousEntityId.HasValue && !previousEntityId.Value.IsNull
            ? previousEntityId.Value.ToString()
            : null;
        bool hasPreviousTarget = !string.IsNullOrEmpty(prevIdString);

        // 1. Validate explicit placement transform before touching any CAD document.
        if (options.Placement is not null)
        {
            try
            {
                PlacementValidator.Validate(options.Placement);
            }
            catch (Exception ex)
            {
                return CadGenerationResult.Failed(
                    rawModelType,
                    CadErrorCodes.UnsupportedPlacementTransform,
                    ex.Message,
                    previousEntityId: prevIdString,
                    revision: options.Revision,
                    operationId: operationId,
                    designId: options.DesignId,
                    originalGeometryPreserved: hasPreviousTarget);
            }
        }

        // 2. Validate specification & build deterministic CAD execution plan.
        (GeometryValidationResult validation, CadGenerationPlan? plan) = CadSpecificationMapper.TryMap(specification);
        if (!validation.IsValid || plan is null)
        {
            return CadGenerationResult.Failed(
                rawModelType,
                validation.ErrorCode,
                validation.ErrorMessage ?? "Design specification failed geometric validation.",
                validation.Warnings,
                previousEntityId: prevIdString,
                revision: options.Revision,
                operationId: operationId,
                designId: options.DesignId,
                originalGeometryPreserved: hasPreviousTarget);
        }

        if (document is null)
        {
            return CadGenerationResult.Failed(
                plan.ModelType,
                CadErrorCodes.NoActiveDocument,
                "No active AutoCAD document is available for CAD generation.",
                plan.Warnings,
                previousEntityId: prevIdString,
                revision: options.Revision,
                operationId: operationId,
                designId: options.DesignId,
                originalGeometryPreserved: hasPreviousTarget);
        }

        string documentKey = $"doc-{document.UnmanagedObject.ToInt64():X}";

        // 3. Validate AutoCAD drawing INSUNITS against DesignSim millimetre contract.
        GeometryValidationResult unitValidation = DrawingUnitValidator.ValidateUnitName(
            document.Database.Insunits.ToString(),
            options.AllowUnitlessDrawing);
        if (!unitValidation.IsValid)
        {
            return CadGenerationResult.Failed(
                plan.ModelType,
                unitValidation.ErrorCode,
                unitValidation.ErrorMessage ?? "Unsupported AutoCAD drawing units.",
                plan.Warnings,
                previousEntityId: prevIdString,
                documentKey: documentKey,
                revision: options.Revision,
                operationId: operationId,
                designId: options.DesignId,
                originalGeometryPreserved: hasPreviousTarget);
        }

        var combinedPlanWarnings = new List<string>(plan.Warnings);
        combinedPlanWarnings.AddRange(unitValidation.Warnings);
        string newGeometrySignature = PlacementValidator.ComputeGeometrySignature(plan);

        // 4. Enforce drawing database ownership before opening a transaction.
        if (previousEntityId.HasValue && !previousEntityId.Value.IsNull &&
            previousEntityId.Value.Database != document.Database)
        {
            return CadGenerationResult.Failed(
                plan.ModelType,
                CadErrorCodes.WrongDocument,
                $"Entity identifier {prevIdString} does not belong to the active AutoCAD document '{document.Name}'.",
                combinedPlanWarnings,
                previousEntityId: prevIdString,
                documentKey: documentKey,
                revision: options.Revision,
                operationId: operationId,
                designId: options.DesignId,
                originalGeometryPreserved: false);
        }

        try
        {
            return TransactionHelper.ExecuteInModelSpace(document, (db, tr, modelSpace) =>
            {
                Entity? previousEntity = null;
                bool previousEntityMissing = false;
                bool placementPreserved = false;
                PlacementTransform effectivePlacement = options.Placement ?? PlacementTransform.Identity;

                // Visual properties captured before erasing previous entity
                ObjectId? preservedLayerId = null;
                Autodesk.AutoCAD.Colors.Color? preservedColor = null;
                ObjectId? preservedLinetypeId = null;
                double? preservedLinetypeScale = null;
                LineWeight? preservedLineWeight = null;

                string recordedSignature = string.Empty;
                string? recordedDesignId = null;
                double recordedExpectedVolume = plan.ExpectedVolume;

                if (previousEntityId.HasValue && !previousEntityId.Value.IsNull)
                {
                    ObjectId targetId = previousEntityId.Value;
                    if (!targetId.IsValid || targetId.IsErased)
                    {
                        if (!options.AllowMissingEntityRecovery)
                        {
                            return CadGenerationResult.Failed(
                                plan.ModelType,
                                CadErrorCodes.MissingEntity,
                                $"Previously generated entity {targetId} was deleted or is invalid in this drawing.",
                                combinedPlanWarnings,
                                previousEntityId: targetId.ToString(),
                                previousEntityMissing: true,
                                documentKey: documentKey,
                                revision: options.Revision,
                                operationId: operationId,
                                designId: options.DesignId,
                                originalGeometryPreserved: false);
                        }

                        previousEntityMissing = true;
                    }
                    else
                    {
                        previousEntity = tr.GetObject(targetId, OpenMode.ForWrite, openErased: false) as Entity;
                        if (previousEntity is null || previousEntity.IsErased)
                        {
                            if (!options.AllowMissingEntityRecovery)
                            {
                                return CadGenerationResult.Failed(
                                    plan.ModelType,
                                    CadErrorCodes.MissingEntity,
                                    $"Previously generated entity {targetId} could not be found in ModelSpace.",
                                    combinedPlanWarnings,
                                    previousEntityId: targetId.ToString(),
                                    previousEntityMissing: true,
                                    documentKey: documentKey,
                                    revision: options.Revision,
                                    operationId: operationId,
                                    designId: options.DesignId,
                                    originalGeometryPreserved: false);
                            }

                            previousEntity = null;
                            previousEntityMissing = true;
                        }
                        else if (previousEntity is Solid3d prevSolid)
                        {
                            bool hasMeta = TryReadMetadataXData(
                                prevSolid,
                                out double recordedVol,
                                out Point3D recordedCentroid,
                                out PlacementTransform recordedPlacement,
                                out double recordedExtentZ,
                                out _,
                                out recordedDesignId,
                                out recordedSignature);

                            if (hasMeta)
                            {
                                recordedExpectedVolume = recordedVol;

                                // Detect unsupported external scaling or manual Boolean edits before altering geometry.
                                if (PlacementValidator.HasSignificantVolumeDrift(prevSolid.MassProperties.Volume, recordedVol))
                                {
                                    return CadGenerationResult.Failed(
                                        plan.ModelType,
                                        CadErrorCodes.UnsupportedPlacementTransform,
                                        "Existing generated solid appears externally scaled or distorted outside parametric tolerances; original geometry preserved.",
                                        combinedPlanWarnings,
                                        previousEntityId: targetId.ToString(),
                                        documentKey: documentKey,
                                        revision: options.Revision,
                                        operationId: operationId,
                                        designId: options.DesignId ?? recordedDesignId,
                                        originalGeometryPreserved: true);
                                }

                                // Detect unsupported out-of-plane 3D rotation via preserved Z extent height.
                                double currentExtentZ = GetSolidExtentZ(prevSolid);
                                if (recordedExtentZ > 0.0 &&
                                    PlacementValidator.HasSignificantZExtentChange(currentExtentZ, recordedExtentZ))
                                {
                                    return CadGenerationResult.Failed(
                                        plan.ModelType,
                                        CadErrorCodes.UnsupportedPlacementTransform,
                                        "Existing generated solid appears rotated out of the XY plane (unsupported 3D tilt); original geometry preserved.",
                                        combinedPlanWarnings,
                                        previousEntityId: targetId.ToString(),
                                        documentKey: documentKey,
                                        revision: options.Revision,
                                        operationId: operationId,
                                        designId: options.DesignId ?? recordedDesignId,
                                        originalGeometryPreserved: true);
                                }

                                if (options.PreservePlacement && options.Placement is null)
                                {
                                    var currentAcCentroid = prevSolid.MassProperties.Centroid;
                                    effectivePlacement = PlacementValidator.ResolvePreservedPlacement(
                                        recordedCentroid,
                                        recordedPlacement,
                                        new Point3D(currentAcCentroid.X, currentAcCentroid.Y, currentAcCentroid.Z));

                                    placementPreserved =
                                        Math.Abs(effectivePlacement.RotationZDegrees) > GeometryLimits.ToleranceMm ||
                                        Math.Abs(effectivePlacement.Translation.X) > GeometryLimits.ToleranceMm ||
                                        Math.Abs(effectivePlacement.Translation.Y) > GeometryLimits.ToleranceMm ||
                                        Math.Abs(effectivePlacement.Translation.Z) > GeometryLimits.ToleranceMm;
                                }

                                // Material-only modification fast path: geometry dimensions, holes, and placement are unchanged.
                                if (options.SkipReplacementIfGeometryUnchanged &&
                                    options.Placement is null &&
                                    !string.IsNullOrEmpty(recordedSignature) &&
                                    string.Equals(recordedSignature, newGeometrySignature, StringComparison.Ordinal))
                                {
                                    AttachMetadataXData(
                                        db,
                                        tr,
                                        prevSolid,
                                        plan.ModelType,
                                        recordedExpectedVolume,
                                        recordedCentroid,
                                        effectivePlacement,
                                        recordedExtentZ,
                                        options.Revision,
                                        options.DesignId ?? recordedDesignId,
                                        material,
                                        newGeometrySignature);

                                    double unchangedVolume = prevSolid.MassProperties.Volume;
                                    double deviation = Math.Abs(unchangedVolume - recordedExpectedVolume);
                                    return CadGenerationResult.Succeeded(
                                        modelType: plan.ModelType,
                                        entityType: "Solid3d",
                                        entityId: targetId.ToString(),
                                        summary: $"Updated design metadata (material='{material}', revision={options.Revision}) without replacing native geometry.",
                                        expectedVolume: recordedExpectedVolume,
                                        measuredVolume: unchangedVolume,
                                        warnings: combinedPlanWarnings,
                                        appliedDimensions: plan.AppliedDimensions,
                                        previousEntityId: prevIdString,
                                        placementPreserved: placementPreserved,
                                        previousEntityMissing: false,
                                        documentKey: documentKey,
                                        revision: options.Revision,
                                        operationId: operationId,
                                        designId: options.DesignId ?? recordedDesignId,
                                        material: material,
                                        geometryReplaced: false,
                                        appliedPlacement: effectivePlacement,
                                        originalGeometryPreserved: true,
                                        volumeDeviationMm3: deviation);
                                }
                            }

                            if (options.PreserveVisualProperties)
                            {
                                preservedLayerId = previousEntity.LayerId;
                                preservedColor = previousEntity.Color?.Clone() as Autodesk.AutoCAD.Colors.Color;
                                preservedLinetypeId = previousEntity.LinetypeId;
                                preservedLinetypeScale = previousEntity.LinetypeScale;
                                preservedLineWeight = previousEntity.LineWeight;
                            }
                        }
                    }
                }

                Solid3d? newSolid = null;
                try
                {
                    (newSolid, string summary, double expectedVolume, double measuredVolume) = BuildSolidForPlan(db, plan);

                    double volumeDeviation = Math.Abs(measuredVolume - expectedVolume);
                    if (!GeometryLimits.IsWithinVerificationVolumeTolerance(measuredVolume, expectedVolume))
                    {
                        combinedPlanWarnings.Add(
                            $"Measured native volume ({measuredVolume:F4} mm^3) deviates from analytical expectation ({expectedVolume:F4} mm^3) by {volumeDeviation:F4} mm^3.");
                    }

                    // Capture canonical centroid & vertical extent BEFORE displacement/rotation so future transforms remain exact.
                    Point3d acCanonicalCentroid = newSolid.MassProperties.Centroid;
                    var canonicalCentroidRecord = new Point3D(acCanonicalCentroid.X, acCanonicalCentroid.Y, acCanonicalCentroid.Z);
                    double canonicalExtentZ = GetSolidExtentZ(newSolid);

                    if (options.Placement is not null || placementPreserved)
                    {
                        ApplyExplicitPlacement(newSolid, effectivePlacement);
                        placementPreserved = true;
                    }

                    if (options.PreserveVisualProperties && previousEntity is not null)
                    {
                        if (preservedLayerId.HasValue && preservedLayerId.Value.IsValid)
                            newSolid.LayerId = preservedLayerId.Value;
                        if (preservedColor is not null)
                            newSolid.Color = preservedColor;
                        if (preservedLinetypeId.HasValue && preservedLinetypeId.Value.IsValid)
                            newSolid.LinetypeId = preservedLinetypeId.Value;
                        if (preservedLinetypeScale.HasValue)
                            newSolid.LinetypeScale = preservedLinetypeScale.Value;
                        if (preservedLineWeight.HasValue)
                            newSolid.LineWeight = preservedLineWeight.Value;
                    }

                    string? effectiveDesignId = string.IsNullOrWhiteSpace(options.DesignId)
                        ? recordedDesignId
                        : options.DesignId.Trim();

                    ObjectId newEntityId = TransactionHelper.AppendToModelSpace(tr, modelSpace, newSolid);
                    AttachMetadataXData(
                        db,
                        tr,
                        newSolid,
                        plan.ModelType,
                        expectedVolume,
                        canonicalCentroidRecord,
                        effectivePlacement,
                        canonicalExtentZ,
                        options.Revision,
                        effectiveDesignId,
                        material,
                        newGeometrySignature);

                    if (previousEntity is not null && !previousEntity.IsErased)
                    {
                        previousEntity.Erase(true);
                    }

                    newSolid = null; // Ownership transferred to committed transaction.

                    return CadGenerationResult.Succeeded(
                        modelType: plan.ModelType,
                        entityType: "Solid3d",
                        entityId: newEntityId.ToString(),
                        summary: summary,
                        expectedVolume: expectedVolume,
                        measuredVolume: measuredVolume,
                        warnings: combinedPlanWarnings,
                        appliedDimensions: plan.AppliedDimensions,
                        previousEntityId: prevIdString,
                        placementPreserved: placementPreserved,
                        previousEntityMissing: previousEntityMissing,
                        documentKey: documentKey,
                        revision: options.Revision,
                        operationId: operationId,
                        designId: effectiveDesignId,
                        material: material,
                        geometryReplaced: previousEntity is not null && !previousEntityMissing,
                        appliedPlacement: effectivePlacement,
                        originalGeometryPreserved: false,
                        volumeDeviationMm3: volumeDeviation);
                }
                finally
                {
                    newSolid?.Dispose();
                }
            });
        }
        catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException)
        {
            return CadGenerationResult.Failed(
                plan.ModelType,
                CadErrorCodes.InvalidDimensions,
                ex.Message,
                combinedPlanWarnings,
                previousEntityId: prevIdString,
                documentKey: documentKey,
                revision: options.Revision,
                operationId: operationId,
                designId: options.DesignId,
                originalGeometryPreserved: hasPreviousTarget);
        }
        catch (InvalidOperationException ex)
        {
            string code = ex.Message.Contains("Boolean", StringComparison.OrdinalIgnoreCase)
                ? CadErrorCodes.BooleanOperationFailed
                : ex.Message.Contains("Extrud", StringComparison.OrdinalIgnoreCase)
                    ? CadErrorCodes.ExtrusionFailed
                    : ex.Message.Contains("scaled", StringComparison.OrdinalIgnoreCase) ||
                      ex.Message.Contains("Mirror", StringComparison.OrdinalIgnoreCase) ||
                      ex.Message.Contains("tilt", StringComparison.OrdinalIgnoreCase)
                        ? CadErrorCodes.UnsupportedPlacementTransform
                        : CadErrorCodes.CadOperationFailed;
            return CadGenerationResult.Failed(
                plan.ModelType,
                code,
                ex.Message,
                combinedPlanWarnings,
                previousEntityId: prevIdString,
                documentKey: documentKey,
                revision: options.Revision,
                operationId: operationId,
                designId: options.DesignId,
                originalGeometryPreserved: hasPreviousTarget);
        }
        catch (Exception ex)
        {
            return CadGenerationResult.Failed(
                plan.ModelType,
                CadErrorCodes.TransactionFailed,
                ex.Message,
                combinedPlanWarnings,
                previousEntityId: prevIdString,
                documentKey: documentKey,
                revision: options.Revision,
                operationId: operationId,
                designId: options.DesignId,
                originalGeometryPreserved: hasPreviousTarget);
        }
    }

    internal static double GetSolidExtentZ(Solid3d solid)
    {
        try
        {
            Extents3d ext = solid.GeometricExtents;
            return Math.Abs(ext.MaxPoint.Z - ext.MinPoint.Z);
        }
        catch
        {
            return 0.0;
        }
    }

    internal static void ApplyExplicitPlacement(Solid3d solid, PlacementTransform placement)
    {
        if (Math.Abs(placement.RotationZDegrees) > GeometryLimits.ToleranceMm)
        {
            double rad = placement.RotationZDegrees * (Math.PI / 180.0);
            solid.TransformBy(Matrix3d.Rotation(rad, Vector3d.ZAxis, Point3d.Origin));
        }

        if (Math.Abs(placement.Translation.X) > GeometryLimits.ToleranceMm ||
            Math.Abs(placement.Translation.Y) > GeometryLimits.ToleranceMm ||
            Math.Abs(placement.Translation.Z) > GeometryLimits.ToleranceMm)
        {
            solid.TransformBy(Matrix3d.Displacement(new Vector3d(
                placement.Translation.X,
                placement.Translation.Y,
                placement.Translation.Z)));
        }
    }

    internal static void AttachMetadataXData(
        Database db,
        Transaction tr,
        Entity entity,
        string modelType,
        double expectedVolume,
        Point3D canonicalCentroid,
        PlacementTransform placement,
        double canonicalExtentZ,
        int revision,
        string? designId,
        string material,
        string geometrySignature)
    {
        try
        {
            var regAppTable = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
            if (!regAppTable.Has(DesignSimAppName))
            {
                regAppTable.UpgradeOpen();
                using var appRecord = new RegAppTableRecord { Name = DesignSimAppName };
                regAppTable.Add(appRecord);
                tr.AddNewlyCreatedDBObject(appRecord, true);
            }

            string placementMeta = PlacementValidator.SerializePlacementMetadata(
                canonicalCentroid,
                placement,
                revision,
                designId,
                material,
                geometrySignature,
                canonicalExtentZ);
            using var rb = new ResultBuffer(
                new TypedValue((int)DxfCode.ExtendedDataRegAppName, DesignSimAppName),
                new TypedValue((int)DxfCode.ExtendedDataAsciiString, $"model_type={modelType};schema=1.0;units=mm"),
                new TypedValue((int)DxfCode.ExtendedDataReal, expectedVolume),
                new TypedValue((int)DxfCode.ExtendedDataAsciiString, placementMeta));
            entity.XData = rb;
        }
        catch
        {
            // XData annotation failure must never roll back valid CAD geometry creation.
        }
    }

    private static CadEntityMetadata? ReadMetadataRecord(Entity entity)
    {
        try
        {
            using ResultBuffer? rb = entity.GetXDataForApplication(DesignSimAppName);
            if (rb is null) return null;

            string modelType = string.Empty;
            double recordedVolume = 0.0;
            foreach (TypedValue tv in rb)
            {
                if (tv.TypeCode == (int)DxfCode.ExtendedDataAsciiString &&
                    tv.Value is string header &&
                    header.StartsWith("model_type=", StringComparison.Ordinal))
                {
                    string[] parts = header.Split(';');
                    modelType = parts[0]["model_type=".Length..];
                }
                else if (tv.TypeCode == (int)DxfCode.ExtendedDataReal && tv.Value is double vol)
                {
                    recordedVolume = vol;
                }
                else if (tv.TypeCode == (int)DxfCode.ExtendedDataAsciiString &&
                         tv.Value is string s &&
                         PlacementValidator.TryParsePlacementMetadata(
                             s,
                             out Point3D centroid,
                             out PlacementTransform placement,
                             out int revision,
                             out string? designId,
                             out string material,
                             out string gsig,
                             out _))
                {
                    return new CadEntityMetadata(
                        SchemaVersion: "1.0",
                        ModelType: modelType,
                        Units: "mm",
                        Material: material,
                        Revision: revision,
                        DesignId: designId,
                        ExpectedVolume: recordedVolume,
                        CanonicalCentroid: centroid,
                        Placement: placement,
                        GeometrySignature: gsig);
                }
            }

            return null;
        }
        catch
        {
            return null;
        }
    }

    internal static bool TryReadMetadataXData(
        Entity entity,
        out double recordedVolume,
        out Point3D canonicalCentroid,
        out PlacementTransform placement,
        out double canonicalExtentZ,
        out int revision,
        out string? designId,
        out string geometrySignature)
    {
        recordedVolume = 0.0;
        canonicalCentroid = new Point3D(0, 0, 0);
        placement = PlacementTransform.Identity;
        canonicalExtentZ = 0.0;
        revision = 0;
        designId = null;
        geometrySignature = string.Empty;

        try
        {
            using ResultBuffer? rb = entity.GetXDataForApplication(DesignSimAppName);
            if (rb is null)
            {
                return false;
            }

            bool hasCentroid = false;
            foreach (TypedValue tv in rb)
            {
                if (tv.TypeCode == (int)DxfCode.ExtendedDataReal && tv.Value is double vol)
                {
                    recordedVolume = vol;
                }
                else if (tv.TypeCode == (int)DxfCode.ExtendedDataAsciiString && tv.Value is string s &&
                         s.Contains("cx=", StringComparison.Ordinal))
                {
                    hasCentroid = PlacementValidator.TryParsePlacementMetadata(
                        s,
                        out canonicalCentroid,
                        out placement,
                        out revision,
                        out designId,
                        out _,
                        out geometrySignature,
                        out canonicalExtentZ);
                }
            }

            return hasCentroid;
        }
        catch
        {
            return false;
        }
    }
}
