using System.Net;
using DesignSim.Core.Features;
using DesignSim.Core.Models;
using DesignSim.Plugin.Features;
using DesignSim.Plugin.Services;

namespace DesignSim.Plugin.ViewModels;

/// <summary>
/// Phase 2 Parametric Feature CAD UI state, automatic routing,
/// feature-tree editing, native execution, confirmation, analysis, and revision protection.
/// </summary>
public sealed partial class MainViewModel
{
    private bool _isFeatureGraphSectionExpanded;
    private string _featureAnalysisSummary = string.Empty;

    public FeatureEditorViewModel FeatureEditor { get; } = new();

    public bool IsFeatureGraphSectionExpanded
    {
        get => _isFeatureGraphSectionExpanded;
        set => SetProperty(ref _isFeatureGraphSectionExpanded, value);
    }

    public bool HasFeatureGraph => FeatureEditor.HasFeatureGraph;

    public bool CanExecuteFeatureGraph => !IsBusy && IsBackendConnected && FeatureEditor.HasFeatureGraph && !IsClarificationRequired;

    public bool CanApplyFeatureModification =>
        !IsBusy && IsBackendConnected && FeatureEditor.HasFeatureGraph && !string.IsNullOrWhiteSpace(ModificationInstructionText);

    public string FeatureAnalysisSummary
    {
        get => _featureAnalysisSummary;
        private set
        {
            if (SetProperty(ref _featureAnalysisSummary, value))
            {
                OnPropertyChanged(nameof(HasFeatureAnalysisSummary));
            }
        }
    }

    public bool HasFeatureAnalysisSummary => !string.IsNullOrWhiteSpace(_featureAnalysisSummary);

    private void SyncFeatureEditorFromSession(DesignSessionState session)
    {
        FeatureEditor.LoadFeatureGraph(session.ActiveFeatureSpecification, session.LastFeatureExecutionOrder);
        if (session.LastFeatureExecution is not null)
        {
            FeatureEditor.ApplyStepDiagnostics(session.LastFeatureExecution);
        }
        FeatureAnalysisSummary = FormatFeatureAnalysisSummary(session.LastFeatureAnalysis);
        OnPropertyChanged(nameof(HasFeatureGraph));
        OnPropertyChanged(nameof(CanExecuteFeatureGraph));
        OnPropertyChanged(nameof(CanApplyFeatureModification));
        OnPropertyChanged(nameof(ShowInternalRetryButton));
        if (HasFeatureGraph)
        {
            IsFeatureGraphSectionExpanded = true;
        }
    }

    public Task GenerateWithFeatureRoutingAsync(string prompt)
    {
        DesignSessionState targetSession = _activeSession;

        return ExecuteWithBusyGuardAsync(async (token, requestGenId) =>
        {
            CurrentState = SidebarState.ProcessingRequest;
            ErrorBannerTitle = string.Empty;
            ValidationErrorsText = string.Empty;
            LoadingMessage = "Checking backend availability...";
            StatusMessage = "Analyzing design requirements...";

            var health = await _connectionService.RefreshAsync(token);
            if (!IsCurrentRequest(requestGenId)) return;

            IsBackendConnected = health.IsConnected;
            BackendStatusText = health.StatusText;
            if (!health.IsConnected)
            {
                CurrentState = SidebarState.BackendDisconnected;
                StatusMessage = health.ErrorMessage ?? $"Backend at {BackendBaseUrl} is unavailable.";
                return;
            }

            CurrentState = SidebarState.WaitingForAiResponse;
            LoadingMessage = "Analyzing design requirements & preparing feature specification...";
            var planReq = new FeaturePlanRequestDto
            {
                Prompt = prompt,
                Mode = "auto",
                DesignId = targetSession.DesignId,
                Name = targetSession.DocumentName,
                OperationId = $"plan-{Guid.NewGuid():N}"
            };

            ApiResult<FeaturePlanResponseDto> planResult = await _apiClient.PlanFeaturesAsync(planReq, token);
            if (!IsCurrentRequest(requestGenId)) return;
            targetSession.LastCorrelationId = planResult.CorrelationId;

            if (planResult.IsCancelled)
            {
                CurrentState = SidebarState.RequestCancelled;
                WorkflowStage = targetSession.WorkflowStage;
                StatusMessage = "Request cancelled by user.";
                return;
            }

            // Backward compatibility: if an older backend doesn't expose /features/plan yet, fall back to /generate/text
            if (planResult.IsNotImplemented || planResult.StatusCode == HttpStatusCode.NotFound)
            {
                LoadingMessage = "Routing request to legacy generation endpoint...";
                var legacyFallback = await _apiClient.GenerateFromTextAsync(
                    prompt,
                    targetSession.DesignId,
                    targetSession.DocumentName,
                    $"gen-{Guid.NewGuid():N}",
                    token);
                if (!IsCurrentRequest(requestGenId)) return;
                targetSession.LastCorrelationId = legacyFallback.CorrelationId;
                if (!string.IsNullOrWhiteSpace(legacyFallback.DesignId))
                    targetSession.DesignId = legacyFallback.DesignId!;
                if (!string.IsNullOrWhiteSpace(legacyFallback.RevisionId))
                    targetSession.PendingBackendRevisionId = legacyFallback.RevisionId;
                if (legacyFallback.BackendRevision.HasValue)
                    targetSession.BackendRevision = legacyFallback.BackendRevision.Value;
                await HandleNewGenerationResultAsync(
                    targetSession,
                    legacyFallback,
                    token,
                    requestGenId,
                    replaceExistingEntity: false,
                    pauseForReview: false,
                    operationLabel: "Text Generation");
                return;
            }

            if (!planResult.IsSuccess || planResult.Data is null)
            {
                CurrentState = SidebarState.ErrorOccurred;
                WorkflowStage = DesignWorkflowStage.FailedOperation;
                ErrorBannerTitle = planResult.IsTimeout ? "Generation Timed Out" : "Generation Request Failed";
                StatusMessage = planResult.ErrorMessage ?? "Feature planning failed.";
                return;
            }

            if (!string.IsNullOrWhiteSpace(planResult.DesignId ?? planResult.Data.DesignId))
                targetSession.DesignId = (planResult.DesignId ?? planResult.Data.DesignId)!;
            if (!string.IsNullOrWhiteSpace(planResult.RevisionId ?? planResult.Data.RevisionId))
                targetSession.PendingBackendRevisionId = planResult.RevisionId ?? planResult.Data.RevisionId;
            if ((planResult.BackendRevision ?? planResult.Data.Revision).HasValue)
                targetSession.BackendRevision = (planResult.BackendRevision ?? planResult.Data.Revision)!.Value;

            targetSession.LastDetectedRepresentation = planResult.Data.Representation;

            if (string.Equals(planResult.Data.Representation, "legacy", StringComparison.OrdinalIgnoreCase) &&
                planResult.Data.LegacySpecification is not null)
            {
                LoadingMessage = "Validating engineering dimensions...";
                var legacyApiResult = new ApiResult<DesignSpecification>(
                    IsSuccess: true,
                    StatusCode: planResult.StatusCode,
                    Data: planResult.Data.LegacySpecification,
                    Error: null,
                    ErrorMessage: null,
                    BackendRevision: targetSession.BackendRevision,
                    DesignId: targetSession.DesignId,
                    RevisionId: targetSession.PendingBackendRevisionId,
                    CorrelationId: planResult.CorrelationId);

                await HandleNewGenerationResultAsync(
                    targetSession,
                    legacyApiResult,
                    token,
                    requestGenId,
                    replaceExistingEntity: false,
                    pauseForReview: false,
                    operationLabel: "Auto-Routed Standard CAD Generation");
                return;
            }

            LoadingMessage = "Validating engineering dimensions...";
            await HandleFeaturePlanResultAsync(targetSession, planResult.Data, token, requestGenId);
        });
    }

    public async Task ValidateAndExecuteFeaturesAsync()
    {
        if (IsBusy || !FeatureEditor.HasFeatureGraph) return;

        DesignSessionState targetSession = _activeSession;
        if (!FeatureEditor.TryBuildEditedSpecification(out FeatureDesignSpecification? candidate, out string buildErr) || candidate is null)
        {
            CurrentState = SidebarState.ValidationFailed;
            ErrorBannerTitle = "Invalid Feature Parameter";
            ValidationErrorsText = buildErr;
            StatusMessage = buildErr;
            return;
        }

        await ExecuteWithBusyGuardAsync(async (token, requestGenId) =>
        {
            CurrentState = SidebarState.ProcessingRequest;
            LoadingMessage = "Validating parametric feature graph...";
            StatusMessage = "Running deterministic dependency & geometry validation on POST /features/validate...";

            ApiResult<FeatureValidateResponseDto> valRes = await _apiClient.ValidateFeaturesAsync(candidate, token);
            if (!IsCurrentRequest(requestGenId)) return;

            if (valRes.IsCancelled)
            {
                CurrentState = SidebarState.RequestCancelled;
                StatusMessage = "Feature validation cancelled by user.";
                return;
            }
            if (!valRes.IsSuccess || valRes.Data is null)
            {
                CurrentState = SidebarState.ErrorOccurred;
                StatusMessage = valRes.ErrorMessage ?? "Feature validation request failed.";
                return;
            }

            if (!valRes.Data.Valid)
            {
                CurrentState = SidebarState.ValidationFailed;
                WorkflowStage = DesignWorkflowStage.FailedOperation;
                ErrorBannerTitle = "Feature Validation Failed";
                ValidationErrorsText = string.Join("\n", valRes.Data.Errors);
                StatusMessage = valRes.Data.Errors.FirstOrDefault() ?? "Feature graph validation failed.";
                return;
            }

            FeatureDesignSpecification validatedSpec = valRes.Data.Specification ?? candidate;
            targetSession.ActiveFeatureSpecification = validatedSpec;
            targetSession.LastFeatureExecutionOrder = valRes.Data.ExecutionOrder.ToList();
            SyncFeatureEditorFromSession(targetSession);

            await ExecuteNativeFeatureAndAnalyzeAsync(
                targetSession,
                validatedSpec,
                token,
                requestGenId,
                operationType: "Feature Edit",
                instruction: "Manual feature parameter edit");
        });
    }

    public async Task ApplyFeatureModificationAsync()
    {
        if (IsBusy || !FeatureEditor.HasFeatureGraph || string.IsNullOrWhiteSpace(ModificationInstructionText)) return;

        DesignSessionState targetSession = _activeSession;
        FeatureDesignSpecification? current = targetSession.ActiveFeatureSpecification ?? targetSession.LastCommittedFeatureSpecification;
        if (current is null) return;

        string instruction = ModificationInstructionText.Trim();
        await ExecuteWithBusyGuardAsync(async (token, requestGenId) =>
        {
            CurrentState = SidebarState.ProcessingRequest;
            LoadingMessage = "Modifying feature graph...";

            var req = new FeatureModifyRequestDto
            {
                Specification = current,
                Instruction = instruction,
                DesignId = targetSession.DesignId,
                ExpectedRevision = targetSession.BackendRevision,
                OperationId = $"fmod-{Guid.NewGuid():N}"
            };

            ApiResult<FeaturePlanResponseDto> modRes = await _apiClient.ModifyFeaturesAsync(req, token);
            if (!IsCurrentRequest(requestGenId)) return;

            if (modRes.IsCancelled)
            {
                CurrentState = SidebarState.RequestCancelled;
                StatusMessage = "Feature modification cancelled by user.";
                return;
            }
            if (!modRes.IsSuccess || modRes.Data is null)
            {
                CurrentState = SidebarState.ErrorOccurred;
                StatusMessage = modRes.ErrorMessage ?? "Feature modification failed.";
                return;
            }

            if (!string.IsNullOrWhiteSpace(modRes.RevisionId ?? modRes.Data.RevisionId))
                targetSession.PendingBackendRevisionId = modRes.RevisionId ?? modRes.Data.RevisionId;

            await HandleFeaturePlanResultAsync(
                targetSession,
                modRes.Data,
                token,
                requestGenId,
                operationType: "Feature Modification",
                instruction: instruction);
        });
    }

    public void DiscardFeatureEdits()
    {
        FeatureDesignSpecification? reverted = FeatureEditor.DiscardEdits();
        if (reverted is not null)
        {
            _activeSession.ActiveFeatureSpecification = reverted;
            StatusMessage = "Discarded unsaved feature parameter draft edits. Committed CAD geometry preserved.";
        }
    }

    private async Task HandleFeaturePlanResultAsync(
        DesignSessionState targetSession,
        FeaturePlanResponseDto plan,
        CancellationToken token,
        long requestGenId,
        string operationType = "Feature Generation",
        string? instruction = null)
    {
        FeatureDesignSpecification? featSpec = plan.FeatureSpecification;
        if (featSpec is null)
        {
            CurrentState = SidebarState.ErrorOccurred;
            StatusMessage = "Backend returned empty feature_specification.";
            return;
        }

        targetSession.ActiveFeatureSpecification = featSpec;
        targetSession.LastFeatureExecutionOrder = plan.ExecutionOrder.ToList();

        if (string.Equals(plan.Status, "needs_clarification", StringComparison.OrdinalIgnoreCase))
        {
            targetSession.IsClarificationRequired = true;
            IsClarificationRequired = true;
            MissingParametersText = string.Join(", ", featSpec.MissingParameters);
            ClarificationQuestionsText = string.Join("\n", plan.ClarificationQuestions);
            CurrentState = SidebarState.ClarificationRequired;
            WorkflowStage = DesignWorkflowStage.ClarificationRequired;
            IsValidationSectionExpanded = true;
            StatusMessage = plan.ClarificationQuestions.FirstOrDefault() ?? "Clarification required for feature specification.";
            SyncFeatureEditorFromSession(targetSession);
            return;
        }

        if (string.Equals(plan.Status, "unsupported", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(plan.Status, "invalid", StringComparison.OrdinalIgnoreCase))
        {
            ErrorBannerTitle = string.Equals(plan.Status, "unsupported", StringComparison.OrdinalIgnoreCase)
                ? "Unsupported Geometry"
                : "Incorrect Dimensions";
            List<string> msgs = plan.Errors.Count > 0 ? plan.Errors : featSpec.ValidationErrors;
            if (msgs.Count == 0) msgs = plan.ClarificationQuestions;
            ValidationErrorsText = string.Join("\n", msgs);
            CurrentState = string.Equals(plan.Status, "unsupported", StringComparison.OrdinalIgnoreCase)
                ? SidebarState.UnsupportedGeometry
                : SidebarState.ValidationFailed;
            WorkflowStage = DesignWorkflowStage.FailedOperation;
            IsValidationSectionExpanded = true;
            StatusMessage = msgs.FirstOrDefault() ?? $"Feature plan status: {plan.Status}.";
            SyncFeatureEditorFromSession(targetSession);
            return;
        }

        ErrorBannerTitle = string.Empty;
        ValidationErrorsText = string.Empty;
        targetSession.IsClarificationRequired = false;
        IsClarificationRequired = false;
        SyncFeatureEditorFromSession(targetSession);

        await ExecuteNativeFeatureAndAnalyzeAsync(
            targetSession,
            featSpec,
            token,
            requestGenId,
            operationType: operationType,
            instruction: instruction);
    }

    private async Task ExecuteNativeFeatureAndAnalyzeAsync(
        DesignSessionState targetSession,
        FeatureDesignSpecification spec,
        CancellationToken token,
        long requestGenId,
        string operationType = "Feature Generation",
        string? instruction = null)
    {
        CurrentState = SidebarState.GeneratingCad;
        LoadingMessage = $"Constructing native CAD geometry ({spec.Features.Count} operations)...";
        StatusMessage = $"Running FeatureExecutionEngine ({spec.Features.Count} operations)...";

        int nextRev = targetSession.Revision + 1;
        IReadOnlyList<string>? previousIds = targetSession.TrackedEntityIds.Count > 0
            ? targetSession.TrackedEntityIds.ToList()
            : (!string.IsNullOrWhiteSpace(targetSession.TrackedEntityId) ? new[] { targetSession.TrackedEntityId! } : null);

        FeatureExecutionResult execResult = _cadService.ExecuteFeatureGraph(
            spec,
            targetSession.DocumentKey,
            previousIds,
            nextRev,
            targetSession.DesignId);

        if (!IsCurrentRequest(requestGenId)) return;

        targetSession.LastFeatureExecution = execResult;
        FeatureEditor.ApplyStepDiagnostics(execResult);

        if (!execResult.Succeeded)
        {
            if (targetSession.LastCommittedFeatureSpecification is not null)
            {
                targetSession.ActiveFeatureSpecification = targetSession.LastCommittedFeatureSpecification.DeepClone();
                SyncFeatureEditorFromSession(targetSession);
            }
            CurrentState = SidebarState.ErrorOccurred;
            WorkflowStage = DesignWorkflowStage.FailedOperation;
            IsClarificationRequired = false;
            MissingParametersText = string.Empty;
            ClarificationQuestionsText = string.Empty;
            ErrorBannerTitle = "Native Feature CAD Failure (Rolled Back)";
            ValidationErrorsText = execResult.Message;
            IsValidationSectionExpanded = true;
            StatusMessage = !string.IsNullOrWhiteSpace(execResult.FailedFeatureId)
                ? $"Feature execution rolled back at '{execResult.FailedFeatureId}' ({execResult.FailedFeatureType ?? "unknown"}). Existing geometry preserved."
                : "Native feature CAD execution rolled back. Existing geometry preserved.";

            if (!string.IsNullOrWhiteSpace(targetSession.PendingBackendRevisionId))
            {
                await _apiClient.ConfirmRevisionAsync(
                    targetSession.DesignId,
                    targetSession.PendingBackendRevisionId,
                    new RevisionConfirmRequest
                    {
                        Succeeded = false,
                        ExpectedBaseRevision = targetSession.BackendRevision,
                        OperationId = $"fconf-fail-{Guid.NewGuid():N}",
                        ErrorCode = execResult.ErrorCode ?? "CAD_FEATURE_FAILED",
                        ErrorMessage = execResult.Message
                    },
                    token);
            }
            return;
        }

        targetSession.LastCommittedFeatureSpecification = spec.DeepClone();
        targetSession.TrackedEntityIds.Clear();
        if (execResult.OutputEntityIds.Count > 0)
        {
            targetSession.TrackedEntityIds.AddRange(execResult.OutputEntityIds);
        }
        else if (!string.IsNullOrWhiteSpace(execResult.PrimaryEntityId))
        {
            targetSession.TrackedEntityIds.Add(execResult.PrimaryEntityId!);
        }
        targetSession.TrackedEntityId = execResult.PrimaryEntityId ?? targetSession.TrackedEntityIds.FirstOrDefault();
        targetSession.TrackedDocumentKey = targetSession.DocumentKey;
        targetSession.Revision = nextRev;
        OnPropertyChanged(nameof(DesignRevision));
        OnPropertyChanged(nameof(TrackedEntityIdDisplay));

        string? confirmedRevId = targetSession.PendingBackendRevisionId;
        if (!string.IsNullOrWhiteSpace(targetSession.PendingBackendRevisionId))
        {
            LoadingMessage = "Saving design revision...";
            ApiResult<PersistenceMutationResponse> conf = await _apiClient.ConfirmRevisionAsync(
                targetSession.DesignId,
                targetSession.PendingBackendRevisionId,
                new RevisionConfirmRequest
                {
                    Succeeded = true,
                    ExpectedBaseRevision = targetSession.BackendRevision,
                    OperationId = $"fconf-ok-{Guid.NewGuid():N}",
                    CadEntityId = execResult.PrimaryEntityId,
                    CadDocumentKey = targetSession.DocumentKey,
                    MeasuredVolumeMm3 = execResult.MeasuredVolumeMm3
                },
                token);
            if (conf.IsSuccess && conf.Data is not null)
            {
                targetSession.BackendRevision = conf.Data.Design.CurrentRevisionNumber;
                targetSession.LastConfirmedRevisionId = targetSession.PendingBackendRevisionId;
                targetSession.PendingBackendRevisionId = null;
                targetSession.BackendSyncStatus = $"Synced (Rev {targetSession.BackendRevision})";
                OnPropertyChanged(nameof(BackendSyncStatusText));
            }
        }

        foreach (DesignRevisionEntry oldRev in targetSession.RevisionHistory)
        {
            oldRev.IsCurrent = false;
        }

        string revSummary = $"{spec.Name} | {spec.OutputBodies.Count} body(s), {spec.Features.Count} ops" +
            (execResult.MeasuredVolumeMm3.HasValue ? $" | V={execResult.MeasuredVolumeMm3.Value:F2} mm^3" : string.Empty);
        var revEntry = new DesignRevisionEntry(
            targetSession.Revision,
            DateTimeOffset.Now,
            operationType,
            revSummary,
            instruction,
            new DesignSpecification { SchemaVersion = "1.0", Status = "ready", ModelType = "feature_graph", Units = spec.Units, Material = spec.Material },
            analysis: null,
            isCurrent: true,
            backendRevisionId: confirmedRevId ?? targetSession.LastConfirmedRevisionId,
            featureSpecification: spec.DeepClone(),
            outputEntityIds: targetSession.TrackedEntityIds.ToList());
        targetSession.RevisionHistory.Add(revEntry);
        targetSession.SelectedRevisionNumber = revEntry.Revision;
        if (ReferenceEquals(targetSession, _activeSession))
        {
            SyncRevisionCollectionFromSession(targetSession);
        }

        LoadingMessage = "Verifying generated solid and computing engineering properties...";
        ApiResult<FeatureAnalyzeResponseDto> ana = await _apiClient.AnalyzeFeaturesAsync(
            spec, execResult.MeasuredVolumeMm3, token);
        if (IsCurrentRequest(requestGenId) && ana.IsSuccess && ana.Data is not null)
        {
            targetSession.LastFeatureAnalysis = ana.Data;
            FeatureAnalysisSummary = FormatFeatureAnalysisSummary(ana.Data);
            DisplayModelType = spec.OutputBodies.Count > 1
                ? $"{spec.Name} ({spec.OutputBodies.Count} bodies)"
                : $"Feature Graph ({ana.Data.FeatureCount} ops)";
            DisplayMaterial = ana.Data.Material;
            DisplayValidationStatus = "Valid (Feature CAD Confirmed)";
        }

        CurrentState = SidebarState.CadGeneratedSuccessfully;
        WorkflowStage = DesignWorkflowStage.Generated;
        StatusMessage = execResult.Message;
        OnPropertyChanged(nameof(HasFeatureGraph));
        OnPropertyChanged(nameof(CanExecuteFeatureGraph));
        OnPropertyChanged(nameof(CanApplyFeatureModification));
        OnPropertyChanged(nameof(ShowInternalRetryButton));
        NotifyActionStatesChanged();
    }

    private static string FormatFeatureAnalysisSummary(FeatureAnalyzeResponseDto? ana)
    {
        if (ana is null) return string.Empty;
        string vol = ana.NetVolumeMm3.HasValue ? $"{ana.NetVolumeMm3.Value:F2} mm^3 ({ana.VolumeSource})" : "N/A";
        string mass = ana.EstimatedMassGrams.HasValue ? $"{ana.EstimatedMassGrams.Value:F2} g" : "Unknown (density unspecified)";
        return $"Material: {ana.Material} | Net Vol: {vol} | Est. Mass: {mass}";
    }
}
