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
        string rawModelType = specification?.ModelType?.Trim() ?? string.Empty;
        string? prevIdString = previousEntityId.HasValue && !previousEntityId.Value.IsNull
            ? previousEntityId.Value.ToString()
            : null;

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
                    revision: options.Revision);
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
                revision: options.Revision);
        }

        if (document is null)
        {
            return CadGenerationResult.Failed(
                plan.ModelType,
                CadErrorCodes.NoActiveDocument,
                "No active AutoCAD document is available for CAD generation.",
                plan.Warnings,
                previousEntityId: prevIdString,
                revision: options.Revision);
        }

        string documentKey = $"doc-{document.UnmanagedObject.ToInt64():X}";

        // 3. Enforce drawing database ownership before opening a transaction.
        if (previousEntityId.HasValue && !previousEntityId.Value.IsNull &&
            previousEntityId.Value.Database != document.Database)
        {
            return CadGenerationResult.Failed(
                plan.ModelType,
                CadErrorCodes.WrongDocument,
                $"Entity identifier {prevIdString} does not belong to the active AutoCAD document '{document.Name}'.",
                plan.Warnings,
                previousEntityId: prevIdString,
                documentKey: documentKey,
                revision: options.Revision);
        }

        try
        {
            return TransactionHelper.ExecuteInModelSpace(document, (db, tr, modelSpace) =>
            {
                Entity? previousEntity = null;
                bool previousEntityMissing = false;
                bool placementPreserved = false;
                Point3D preservedDelta = new(0, 0, 0);

                // Visual properties captured before erasing previous entity
                ObjectId? preservedLayerId = null;
                Autodesk.AutoCAD.Colors.Color? preservedColor = null;
                ObjectId? preservedLinetypeId = null;
                double? preservedLinetypeScale = null;
                LineWeight? preservedLineWeight = null;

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
                                plan.Warnings,
                                previousEntityId: targetId.ToString(),
                                previousEntityMissing: true,
                                documentKey: documentKey,
                                revision: options.Revision);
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
                                    plan.Warnings,
                                    previousEntityId: targetId.ToString(),
                                    previousEntityMissing: true,
                                    documentKey: documentKey,
                                    revision: options.Revision);
                            }

                            previousEntity = null;
                            previousEntityMissing = true;
                        }
                        else if (previousEntity is Solid3d prevSolid)
                        {
                            // Detect unsupported external scaling before modifying the drawing
                            if (TryReadMetadataXData(prevSolid, out double recordedVol, out Point3D canonicalCentroid) &&
                                PlacementValidator.HasSignificantVolumeDrift(prevSolid.MassProperties.Volume, recordedVol))
                            {
                                return CadGenerationResult.Failed(
                                    plan.ModelType,
                                    CadErrorCodes.UnsupportedPlacementTransform,
                                    "Existing generated solid appears externally scaled or distorted outside parametric tolerances; original geometry preserved.",
                                    plan.Warnings,
                                    previousEntityId: targetId.ToString(),
                                    documentKey: documentKey,
                                    revision: options.Revision);
                            }

                            if (options.PreservePlacement && options.Placement is null &&
                                TryReadMetadataXData(prevSolid, out _, out Point3D recordedCentroid))
                            {
                                var currentAcCentroid = prevSolid.MassProperties.Centroid;
                                preservedDelta = PlacementValidator.ComputeTranslationDelta(
                                    new Point3D(currentAcCentroid.X, currentAcCentroid.Y, currentAcCentroid.Z),
                                    recordedCentroid);
                                placementPreserved =
                                    Math.Abs(preservedDelta.X) > GeometryLimits.ToleranceMm ||
                                    Math.Abs(preservedDelta.Y) > GeometryLimits.ToleranceMm ||
                                    Math.Abs(preservedDelta.Z) > GeometryLimits.ToleranceMm;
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

                    var warnings = new List<string>(plan.Warnings);
                    if (PlacementValidator.HasSignificantVolumeDrift(measuredVolume, expectedVolume))
                    {
                        warnings.Add(
                            $"Measured volume ({measuredVolume:F2} mm^3) deviates from analytical expectation ({expectedVolume:F2} mm^3).");
                    }

                    // Capture canonical centroid BEFORE displacement/rotation so future translations remain exact.
                    Point3d acCanonicalCentroid = newSolid.MassProperties.Centroid;
                    var canonicalCentroidRecord = new Point3D(acCanonicalCentroid.X, acCanonicalCentroid.Y, acCanonicalCentroid.Z);

                    if (options.Placement is not null)
                    {
                        ApplyExplicitPlacement(newSolid, options.Placement);
                        placementPreserved = true;
                    }
                    else if (placementPreserved)
                    {
                        newSolid.TransformBy(Matrix3d.Displacement(
                            new Vector3d(preservedDelta.X, preservedDelta.Y, preservedDelta.Z)));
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

                    ObjectId newEntityId = TransactionHelper.AppendToModelSpace(tr, modelSpace, newSolid);
                    AttachMetadataXData(
                        db,
                        tr,
                        newSolid,
                        plan.ModelType,
                        expectedVolume,
                        canonicalCentroidRecord,
                        options.Revision,
                        options.DesignId);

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
                        warnings: warnings,
                        appliedDimensions: plan.AppliedDimensions,
                        previousEntityId: prevIdString,
                        placementPreserved: placementPreserved,
                        previousEntityMissing: previousEntityMissing,
                        documentKey: documentKey,
                        revision: options.Revision);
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
                plan.Warnings,
                previousEntityId: prevIdString,
                documentKey: documentKey,
                revision: options.Revision);
        }
        catch (InvalidOperationException ex)
        {
            string code = ex.Message.Contains("Boolean", StringComparison.OrdinalIgnoreCase)
                ? CadErrorCodes.BooleanOperationFailed
                : ex.Message.Contains("Extrud", StringComparison.OrdinalIgnoreCase)
                    ? CadErrorCodes.ExtrusionFailed
                    : ex.Message.Contains("scaled", StringComparison.OrdinalIgnoreCase) || ex.Message.Contains("Mirror", StringComparison.OrdinalIgnoreCase)
                        ? CadErrorCodes.UnsupportedPlacementTransform
                        : CadErrorCodes.CadOperationFailed;
            return CadGenerationResult.Failed(
                plan.ModelType,
                code,
                ex.Message,
                plan.Warnings,
                previousEntityId: prevIdString,
                documentKey: documentKey,
                revision: options.Revision);
        }
        catch (Exception ex)
        {
            return CadGenerationResult.Failed(
                plan.ModelType,
                CadErrorCodes.TransactionFailed,
                ex.Message,
                plan.Warnings,
                previousEntityId: prevIdString,
                documentKey: documentKey,
                revision: options.Revision);
        }
    }

    private static void ApplyExplicitPlacement(Solid3d solid, PlacementTransform placement)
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

    private static void AttachMetadataXData(
        Database db,
        Transaction tr,
        Entity entity,
        string modelType,
        double expectedVolume,
        Point3D canonicalCentroid,
        int revision,
        string? designId)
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

            string placementMeta = PlacementValidator.SerializeCentroidMetadata(canonicalCentroid, revision, designId);
            using var rb = new ResultBuffer(
                new TypedValue((int)DxfCode.ExtendedDataRegAppName, DesignSimAppName),
                new TypedValue((int)DxfCode.ExtendedDataAsciiString, $"model_type={modelType}"),
                new TypedValue((int)DxfCode.ExtendedDataReal, expectedVolume),
                new TypedValue((int)DxfCode.ExtendedDataAsciiString, placementMeta));
            entity.XData = rb;
        }
        catch
        {
            // XData annotation failure must never roll back valid CAD geometry creation.
        }
    }

    private static bool TryReadMetadataXData(
        Entity entity,
        out double recordedVolume,
        out Point3D canonicalCentroid)
    {
        recordedVolume = 0.0;
        canonicalCentroid = new Point3D(0, 0, 0);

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
                    hasCentroid = PlacementValidator.TryParseCentroidMetadata(s, out canonicalCentroid, out _);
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
