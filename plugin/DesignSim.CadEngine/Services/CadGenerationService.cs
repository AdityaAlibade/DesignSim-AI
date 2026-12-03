using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using DesignSim.CadEngine.Generators;
using DesignSim.CadEngine.Models;
using DesignSim.CadEngine.Utilities;
using DesignSim.Core.Models;

namespace DesignSim.CadEngine.Services;

/// <summary>
/// High-level CAD generation contract consuming validated DesignSpecification objects.
/// </summary>
public interface ICadGenerationService
{
    GeometryValidationResult ValidateSpecification(DesignSpecification? specification);

    CadGenerationResult Generate(Document? document, DesignSpecification? specification);

    CadGenerationResult Regenerate(
        Document? document,
        DesignSpecification? specification,
        ObjectId? previousEntityId = null);
}

/// <summary>
/// Orchestrates specification validation, model dispatch, transaction-safe Solid3d creation,
/// volume verification, metadata tagging, and non-destructive entity replacement.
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

    public CadGenerationResult Generate(Document? document, DesignSpecification? specification)
    {
        string modelType = specification?.ModelType?.Trim() ?? string.Empty;

        (GeometryValidationResult validation, CadGenerationPlan? plan) = CadSpecificationMapper.TryMap(specification);
        if (!validation.IsValid || plan is null)
        {
            return CadGenerationResult.Failed(
                modelType,
                validation.ErrorCode,
                validation.ErrorMessage ?? "Design specification failed geometric validation.",
                validation.Warnings);
        }

        if (document is null)
        {
            return CadGenerationResult.Failed(
                plan.ModelType,
                CadErrorCodes.NoActiveDocument,
                "No active AutoCAD document is available for CAD generation.",
                plan.Warnings);
        }

        try
        {
            CadOperationResult opResult = DispatchPlan(document, plan);
            var warnings = new List<string>(plan.Warnings);

            AttachMetadataXData(document, opResult.EntityId, plan.ModelType, opResult.ExpectedVolume);

            if (opResult.MeasuredVolume.HasValue && opResult.ExpectedVolume.HasValue && opResult.ExpectedVolume.Value > 0.0)
            {
                double relativeError = Math.Abs(opResult.MeasuredVolume.Value - opResult.ExpectedVolume.Value) / opResult.ExpectedVolume.Value;
                if (relativeError > GeometryLimits.VolumeRelativeTolerance)
                {
                    warnings.Add(
                        $"Measured volume ({opResult.MeasuredVolume.Value:F2} mm^3) deviates by {relativeError:P2} from analytical expectation ({opResult.ExpectedVolume.Value:F2} mm^3).");
                }
            }

            return CadGenerationResult.Succeeded(
                modelType: plan.ModelType,
                entityType: opResult.EntityType,
                entityId: opResult.EntityId.ToString(),
                summary: opResult.Summary,
                expectedVolume: opResult.ExpectedVolume ?? plan.ExpectedVolume,
                measuredVolume: opResult.MeasuredVolume,
                warnings: warnings,
                appliedDimensions: plan.AppliedDimensions);
        }
        catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException)
        {
            return CadGenerationResult.Failed(plan.ModelType, CadErrorCodes.InvalidDimensions, ex.Message, plan.Warnings);
        }
        catch (InvalidOperationException ex)
        {
            string code = ex.Message.Contains("Boolean", StringComparison.OrdinalIgnoreCase)
                ? CadErrorCodes.BooleanOperationFailed
                : ex.Message.Contains("Extrud", StringComparison.OrdinalIgnoreCase)
                    ? CadErrorCodes.ExtrusionFailed
                    : CadErrorCodes.CadOperationFailed;
            return CadGenerationResult.Failed(plan.ModelType, code, ex.Message, plan.Warnings);
        }
        catch (Exception ex)
        {
            return CadGenerationResult.Failed(plan.ModelType, CadErrorCodes.CadOperationFailed, ex.Message, plan.Warnings);
        }
    }

    public CadGenerationResult Regenerate(
        Document? document,
        DesignSpecification? specification,
        ObjectId? previousEntityId = null)
    {
        CadGenerationResult result = Generate(document, specification);
        if (!result.Success || document is null || previousEntityId is null || previousEntityId.Value.IsNull)
        {
            return result;
        }

        ObjectId targetId = previousEntityId.Value;
        if (!targetId.IsValid || targetId.IsErased)
        {
            return result;
        }

        try
        {
            TransactionHelper.ExecuteInModelSpace(document, (_, tr, _) =>
            {
                if (tr.GetObject(targetId, OpenMode.ForWrite, false) is Entity previousEntity && !previousEntity.IsErased)
                {
                    previousEntity.Erase(true);
                }

                return true;
            });
        }
        catch (Exception ex)
        {
            var updatedWarnings = new List<string>(result.Warnings)
            {
                $"New CAD entity was created, but previous entity {targetId} could not be erased cleanly: {ex.Message}"
            };

            return result with { Warnings = updatedWarnings };
        }

        return result;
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

    private static void AttachMetadataXData(
        Document document,
        ObjectId entityId,
        string modelType,
        double? expectedVolume)
    {
        if (entityId.IsNull || !entityId.IsValid)
        {
            return;
        }

        try
        {
            TransactionHelper.ExecuteInModelSpace(document, (db, tr, _) =>
            {
                var regAppTable = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
                if (!regAppTable.Has(DesignSimAppName))
                {
                    regAppTable.UpgradeOpen();
                    using var appRecord = new RegAppTableRecord { Name = DesignSimAppName };
                    regAppTable.Add(appRecord);
                    tr.AddNewlyCreatedDBObject(appRecord, true);
                }

                if (tr.GetObject(entityId, OpenMode.ForWrite, false) is Entity entity)
                {
                    using var rb = new ResultBuffer(
                        new TypedValue((int)DxfCode.ExtendedDataRegAppName, DesignSimAppName),
                        new TypedValue((int)DxfCode.ExtendedDataAsciiString, $"model_type={modelType}"),
                        new TypedValue((int)DxfCode.ExtendedDataReal, expectedVolume ?? 0.0));
                    entity.XData = rb;
                }

                return true;
            });
        }
        catch
        {
            // XData metadata is non-critical; never fail solid creation if RegApp annotation throws.
        }
    }
}
