using System.Diagnostics;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using DesignSim.CadEngine.Models;
using DesignSim.CadEngine.Services;
using DesignSim.CadEngine.Utilities;
using DesignSim.Core.Features;

namespace DesignSim.CadEngine.Features;

/// <summary>
/// Atomic native AutoCAD parametric feature executor.
/// Executes allowlisted FeatureDesignSpecification graphs in topological order inside a single
/// locked document transaction, rolling back cleanly on any failure without disturbing existing geometry.
/// </summary>
public sealed class FeatureExecutionEngine
{
    private readonly FeatureOperationRegistry _registry;

    public FeatureExecutionEngine(FeatureOperationRegistry? registry = null)
    {
        _registry = registry ?? FeatureOperationRegistry.CreateDefault();
    }

    public IReadOnlyCollection<string> RegisteredOperationTypes => _registry.RegisteredTypes;

    /// <summary>
    /// Host-independent deterministic validation of graph topology, allowlisted operation registration,
    /// unit support, and explicit parameter bounds (safe to run without an AutoCAD process).
    /// </summary>
    public FeatureGraphPlan ValidatePlan(FeatureDesignSpecification? specification, out List<string> errors)
    {
        errors = new List<string>();
        if (specification is null)
        {
            errors.Add("Feature specification is null.");
            return new FeatureGraphPlan(false, errors, Array.Empty<string>(), new Dictionary<string, FeatureDefinition>());
        }

        if (!string.Equals(specification.Status, "ready", StringComparison.OrdinalIgnoreCase))
        {
            errors.Add($"Feature specification status is '{specification.Status}' and cannot be executed in AutoCAD.");
            return new FeatureGraphPlan(false, errors, Array.Empty<string>(), new Dictionary<string, FeatureDefinition>());
        }

        if (!FeatureParameterResolver.TryGetUnitScaleToMm(specification.Units, out _, out string? unitErr))
        {
            errors.Add(unitErr!);
            return new FeatureGraphPlan(false, errors, Array.Empty<string>(), new Dictionary<string, FeatureDefinition>());
        }

        FeatureGraphPlan plan = FeatureDependencyResolver.Resolve(specification);
        if (!plan.IsValid)
        {
            errors.AddRange(plan.Errors);
            return plan;
        }

        foreach (string fid in plan.ExecutionOrder)
        {
            FeatureDefinition feat = plan.FeaturesById[fid];
            if (!_registry.TryGetOperation(feat.Type, out _))
            {
                errors.Add($"Operation type '{feat.Type}' in feature '{fid}' is not registered in the allowlisted executor.");
            }
        }

        return plan with { IsValid = errors.Count == 0, Errors = errors };
    }

    /// <summary>
    /// Atomically builds all features in topological order and appends output Solid3d bodies to ModelSpace.
    /// Reuses previousEntity placement/layer/visual properties when regenerating or restoring revisions.
    /// </summary>
    public FeatureExecutionResult Execute(
        Document? document,
        FeatureDesignSpecification? specification,
        ObjectId? previousEntityId = null,
        CadGenerationOptions? options = null)
    {
        IReadOnlyList<ObjectId>? previousIds = previousEntityId.HasValue && !previousEntityId.Value.IsNull
            ? new[] { previousEntityId.Value }
            : null;
        return Execute(document, specification, previousIds, options);
    }

    public FeatureExecutionResult Execute(
        Document? document,
        FeatureDesignSpecification? specification,
        IReadOnlyList<ObjectId>? previousEntityIds,
        CadGenerationOptions? options = null)
    {
        options ??= new CadGenerationOptions();

        FeatureGraphPlan plan = ValidatePlan(specification, out List<string> planErrors);
        if (!plan.IsValid || specification is null)
        {
            string reason = string.Join(" ", planErrors);
            string structuredMsg = plan.FailedFeatureId is not null
                ? $"Failed feature: {plan.FailedFeatureId}\nOperation: {plan.FailedFeatureType ?? "unknown"}\nStage: {plan.FailureStage ?? "Dependency validation"}\nReason: {reason}\nTransaction: Rolled back"
                : reason;
            return new FeatureExecutionResult
            {
                Status = "error",
                Succeeded = false,
                FailedFeatureId = plan.FailedFeatureId,
                FailedFeatureType = plan.FailedFeatureType,
                ErrorCode = CadErrorCodes.InvalidDimensions,
                Message = structuredMsg
            };
        }

        if (options.Placement is not null)
        {
            try
            {
                PlacementValidator.Validate(options.Placement);
            }
            catch (Exception ex)
            {
                return new FeatureExecutionResult
                {
                    Status = "error",
                    Succeeded = false,
                    ErrorCode = CadErrorCodes.UnsupportedPlacementTransform,
                    Message = ex.Message
                };
            }
        }

        if (document is null)
        {
            return new FeatureExecutionResult
            {
                Status = "error",
                Succeeded = false,
                ErrorCode = CadErrorCodes.NoActiveDocument,
                Message = "No active AutoCAD document is available for feature CAD execution."
            };
        }

        GeometryValidationResult unitValidation = DrawingUnitValidator.ValidateUnitName(
            document.Database.Insunits.ToString(),
            options.AllowUnitlessDrawing);
        if (!unitValidation.IsValid)
        {
            return new FeatureExecutionResult
            {
                Status = "error",
                Succeeded = false,
                ErrorCode = unitValidation.ErrorCode,
                Message = unitValidation.ErrorMessage ?? "Unsupported AutoCAD drawing units."
            };
        }

        var prevIdList = (previousEntityIds ?? Array.Empty<ObjectId>())
            .Where(id => !id.IsNull)
            .Distinct()
            .ToList();

        foreach (ObjectId prevId in prevIdList)
        {
            if (prevId.Database != document.Database)
            {
                return new FeatureExecutionResult
                {
                    Status = "error",
                    Succeeded = false,
                    ErrorCode = CadErrorCodes.WrongDocument,
                    Message = $"Tracked entity {prevId} does not belong to active drawing '{document.Name}'."
                };
            }
        }

        FeatureParameterResolver.TryGetUnitScaleToMm(specification.Units, out double unitScale, out _);
        Dictionary<string, double> namedParams = FeatureParameterResolver.NormalizeNamedParameters(specification.Parameters, unitScale);

        try
        {
            return TransactionHelper.ExecuteInModelSpace(document, (db, tr, modelSpace) =>
            {
                var previousEntities = new List<Entity>();
                PlacementTransform effectivePlacement = options.Placement ?? PlacementTransform.Identity;
                bool preserveVisuals = options.PreserveVisualProperties;
                ObjectId? preservedLayerId = null;
                Autodesk.AutoCAD.Colors.Color? preservedColor = null;
                ObjectId? preservedLinetypeId = null;
                double? preservedLinetypeScale = null;
                LineWeight? preservedLineWeight = null;
                string? recordedDesignId = null;

                foreach (ObjectId targetId in prevIdList)
                {
                    if (!targetId.IsValid || targetId.IsErased)
                    {
                        if (!options.AllowMissingEntityRecovery)
                        {
                            return new FeatureExecutionResult
                            {
                                Status = "error",
                                Succeeded = false,
                                ErrorCode = CadErrorCodes.MissingEntity,
                                Message = $"Tracked entity {targetId} was deleted or erased in this drawing."
                            };
                        }
                        continue;
                    }

                    Entity? prevEnt = tr.GetObject(targetId, OpenMode.ForWrite, openErased: false) as Entity;
                    if (prevEnt is not null && !prevEnt.IsErased)
                    {
                        if (previousEntities.Count == 0)
                        {
                            if (prevEnt is Solid3d prevSolid &&
                                CadGenerationService.TryReadMetadataXData(
                                    prevSolid,
                                    out _,
                                    out Point3D recordedCentroid,
                                    out PlacementTransform recordedPlacement,
                                    out _,
                                    out _,
                                    out recordedDesignId,
                                    out _) &&
                                options.PreservePlacement &&
                                options.Placement is null)
                            {
                                Point3d curCentroid = prevSolid.MassProperties.Centroid;
                                effectivePlacement = PlacementValidator.ResolvePreservedPlacement(
                                    recordedCentroid,
                                    recordedPlacement,
                                    new Point3D(curCentroid.X, curCentroid.Y, curCentroid.Z));
                            }

                            if (preserveVisuals)
                            {
                                preservedLayerId = prevEnt.LayerId;
                                preservedColor = prevEnt.Color?.Clone() as Autodesk.AutoCAD.Colors.Color;
                                preservedLinetypeId = prevEnt.LinetypeId;
                                preservedLinetypeScale = prevEnt.LinetypeScale;
                                preservedLineWeight = prevEnt.LineWeight;
                            }
                        }
                        previousEntities.Add(prevEnt);
                    }
                }

                using var ctx = new FeatureExecutionContext(document, db, tr, modelSpace, specification, unitScale, namedParams);
                FeatureDefinition? currentFeat = null;

                try
                {
                    foreach (string fid in plan.ExecutionOrder)
                    {
                        currentFeat = plan.FeaturesById[fid];
                        if (!_registry.TryGetOperation(currentFeat.Type, out IFeatureOperation? op) || op is null)
                        {
                            throw new NotSupportedException($"Unsupported operation '{currentFeat.Type}'.");
                        }

                        var sw = Stopwatch.StartNew();
                        string msg = op.Execute(currentFeat, ctx);
                        sw.Stop();

                        ctx.StepDiagnostics.Add(new FeatureStepDiagnostic
                        {
                            FeatureId = currentFeat.Id,
                            FeatureType = currentFeat.Type,
                            Status = "succeeded",
                            OutputKind = op.OutputKind,
                            Message = msg,
                            DurationMs = Math.Round(sw.Elapsed.TotalMilliseconds, 3)
                        });
                    }

                    // Finalize output bodies, measure volume, preserve placement & visual properties, append cleanly
                    var outputEntityIds = new List<string>();
                    var finalSolids = new List<(string BodyId, Solid3d Solid)>();
                    double totalMeasuredVol = 0.0;
                    string? primaryEntityId = null;

                    foreach (string outId in specification.OutputBodies)
                    {
                        Solid3d solid = ctx.GetRequiredBody(outId, outId);
                        finalSolids.Add((outId, solid));
                        double vol = solid.MassProperties.Volume;
                        totalMeasuredVol += vol;

                        Point3d canonicalAcCentroid = solid.MassProperties.Centroid;
                        var canonicalCentroid = new Point3D(canonicalAcCentroid.X, canonicalAcCentroid.Y, canonicalAcCentroid.Z);
                        double extentZ = CadGenerationService.GetSolidExtentZ(solid);

                        CadGenerationService.ApplyExplicitPlacement(solid, effectivePlacement);

                        if (preserveVisuals && previousEntities.Count > 0)
                        {
                            if (preservedLayerId.HasValue && preservedLayerId.Value.IsValid)
                                solid.LayerId = preservedLayerId.Value;
                            if (preservedColor is not null)
                                solid.Color = preservedColor;
                            if (preservedLinetypeId.HasValue && preservedLinetypeId.Value.IsValid)
                                solid.LinetypeId = preservedLinetypeId.Value;
                            if (preservedLinetypeScale.HasValue)
                                solid.LinetypeScale = preservedLinetypeScale.Value;
                            if (preservedLineWeight.HasValue)
                                solid.LineWeight = preservedLineWeight.Value;
                        }

                        ObjectId appendedId = solid.ObjectId.IsNull
                            ? TransactionHelper.AppendToModelSpace(tr, modelSpace, solid)
                            : solid.ObjectId;
                        ctx.MarkBodyAppended(outId);

                        CadGenerationService.AttachMetadataXData(
                            db,
                            tr,
                            solid,
                            modelType: "feature_graph",
                            expectedVolume: vol,
                            canonicalCentroid: canonicalCentroid,
                            placement: effectivePlacement,
                            canonicalExtentZ: extentZ,
                            revision: options.Revision,
                            designId: string.IsNullOrWhiteSpace(options.DesignId) ? recordedDesignId : options.DesignId.Trim(),
                            material: specification.Material ?? "unspecified",
                            geometrySignature: $"fg:{specification.Features.Count}:{outId}:{string.Join(",", specification.OutputBodies)}");

                        string idStr = appendedId.ToString();
                        outputEntityIds.Add(idStr);
                        primaryEntityId ??= idStr;
                    }

                    // Multi-body assembly pairwise solid interference check (native Solid3d.CheckInterference)
                    var interferencePairs = new List<string>();
                    if (finalSolids.Count > 1)
                    {
                        for (int i = 0; i < finalSolids.Count; i++)
                        {
                            for (int j = i + 1; j < finalSolids.Count; j++)
                            {
                                if (finalSolids[i].Solid.CheckInterference(finalSolids[j].Solid))
                                {
                                    interferencePairs.Add($"{finalSolids[i].BodyId} <-> {finalSolids[j].BodyId}");
                                }
                            }
                        }

                        ctx.StepDiagnostics.Add(new FeatureStepDiagnostic
                        {
                            FeatureId = "assembly_interference_check",
                            FeatureType = "interference_check",
                            Status = interferencePairs.Count == 0 ? "succeeded" : "warning",
                            OutputKind = "diagnostic",
                            Message = interferencePairs.Count == 0
                                ? $"Verified {finalSolids.Count} assembly solid(s) with 0 pairwise intersections."
                                : $"Detected {interferencePairs.Count} solid intersection pair(s): {string.Join(", ", interferencePairs)}."
                        });
                    }

                    // Erase any temporary solids appended during fillet/chamfer that are NOT final output_bodies
                    foreach (var kv in ctx.Bodies.ToList())
                    {
                        if (!ctx.AppendedBodyIds.Contains(kv.Key) && !kv.Value.ObjectId.IsNull && !kv.Value.IsErased)
                        {
                            kv.Value.Erase(true);
                        }
                    }

                    // Replace ALL previously tracked entities atomically ONLY after all new output bodies succeed
                    foreach (Entity prev in previousEntities)
                    {
                        if (!prev.IsErased)
                        {
                            prev.Erase(true);
                        }
                    }

                    string interferenceNote = interferencePairs.Count > 0
                        ? $" [Interference: {string.Join(", ", interferencePairs)}]"
                        : string.Empty;

                    return new FeatureExecutionResult
                    {
                        Status = "succeeded",
                        Succeeded = true,
                        Message = $"Executed {ctx.StepDiagnostics.Count} parametric feature(s) across {finalSolids.Count} solid body(s) (measured volume {totalMeasuredVol:F4} mm^3).{interferenceNote}",
                        PrimaryEntityId = primaryEntityId,
                        OutputEntityIds = outputEntityIds,
                        MeasuredVolumeMm3 = totalMeasuredVol,
                        VolumeSource = "native_cad",
                        StepDiagnostics = ctx.StepDiagnostics
                    };
                }
                catch (Exception ex)
                {
                    if (currentFeat is not null)
                    {
                        ctx.StepDiagnostics.Add(new FeatureStepDiagnostic
                        {
                            FeatureId = currentFeat.Id,
                            FeatureType = currentFeat.Type,
                            Status = "failed",
                            OutputKind = "error",
                            Message = ex.Message
                        });
                    }
                    // Throwing inside ExecuteInModelSpace aborts the Transaction so NO partial geometry persists.
                    throw new FeatureExecutionStepException(currentFeat?.Id, currentFeat?.Type, ex.Message, ctx.StepDiagnostics, ex);
                }
            });
        }
        catch (FeatureExecutionStepException fex)
        {
            return new FeatureExecutionResult
            {
                Status = "error",
                Succeeded = false,
                FailedFeatureId = fex.FailedFeatureId,
                FailedFeatureType = fex.FailedFeatureType,
                ErrorCode = CadErrorCodes.CadOperationFailed,
                Message = $"Failed feature: {fex.FailedFeatureId ?? "unknown"}\nOperation: {fex.FailedFeatureType ?? "unknown"}\nStage: Native CAD execution\nReason: {fex.Message}\nTransaction: Rolled back (existing drawing entities preserved)",
                StepDiagnostics = fex.StepDiagnostics.ToList()
            };
        }
        catch (Exception ex)
        {
            return new FeatureExecutionResult
            {
                Status = "error",
                Succeeded = false,
                ErrorCode = CadErrorCodes.TransactionFailed,
                Message = ex.Message
            };
        }
    }

    private sealed class FeatureExecutionStepException : Exception
    {
        public string? FailedFeatureId { get; }
        public string? FailedFeatureType { get; }
        public IReadOnlyList<FeatureStepDiagnostic> StepDiagnostics { get; }

        public FeatureExecutionStepException(
            string? failedFeatureId,
            string? failedFeatureType,
            string message,
            IReadOnlyList<FeatureStepDiagnostic> diagnostics,
            Exception inner)
            : base(message, inner)
        {
            FailedFeatureId = failedFeatureId;
            FailedFeatureType = failedFeatureType;
            StepDiagnostics = diagnostics;
        }
    }
}
