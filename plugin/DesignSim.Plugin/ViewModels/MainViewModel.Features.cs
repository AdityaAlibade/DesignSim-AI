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
        if (!ReferenceEquals(session, _activeSession))
        {
            return;
        }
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
        IsFeatureGraphSectionExpanded = HasFeatureGraph;
    }

    public Task GenerateWithFeatureRoutingAsync(string prompt)
    {
        DesignSessionState targetSession = _activeSession;

        return ExecuteForSessionAsync(targetSession, async (token, requestGenId) =>
        {
            ClearClarificationAndErrors(targetSession);
            SetSessionStatus(targetSession, SidebarState.ProcessingRequest, null, "Analyzing design requirements...", "Checking backend availability...");

            var health = await _connectionService.RefreshAsync(token);
            if (!IsSessionRequestValid(targetSession, requestGenId)) return;

            IsBackendConnected = health.IsConnected;
            BackendStatusText = health.StatusText;
            if (!health.IsConnected)
            {
                if (IsSessionActive(targetSession))
                {
                    HandleConnectionFailure(health.ErrorMessage ?? $"Backend at {BackendBaseUrl} is unavailable.");
                }
                else
                {
                    SetSessionStatus(targetSession, SidebarState.BackendDisconnected, null, health.ErrorMessage ?? $"Backend at {BackendBaseUrl} is unavailable.");
                }
                return;
            }

            SetSessionStatus(targetSession, SidebarState.WaitingForAiResponse, null, "Interpreting design prompt...", "Analyzing design requirements & preparing feature specification...");
            var planReq = new FeaturePlanRequestDto
            {
                Prompt = prompt,
                Mode = "auto",
                DesignId = targetSession.DesignId,
                Name = targetSession.DocumentName,
                OperationId = $"plan-{Guid.NewGuid():N}"
            };

            ApiResult<FeaturePlanResponseDto> planResult = await _apiClient.PlanFeaturesAsync(planReq, token);
            if (!IsSessionRequestValid(targetSession, requestGenId)) return;
            targetSession.LastCorrelationId = planResult.CorrelationId;

            if (planResult.IsCancelled)
            {
                SetSessionStatus(targetSession, SidebarState.RequestCancelled, targetSession.WorkflowStage, "Request cancelled by user.");
                return;
            }

            // Backward compatibility: if an older backend doesn't expose /features/plan yet, fall back to /generate/text
            if (planResult.IsNotImplemented || planResult.StatusCode == HttpStatusCode.NotFound)
            {
                if (IsSessionActive(targetSession))
                {
                    LoadingMessage = "Routing request to legacy generation endpoint...";
                }
                var legacyFallback = await _apiClient.GenerateFromTextAsync(
                    prompt,
                    targetSession.DesignId,
                    targetSession.DocumentName,
                    $"gen-{Guid.NewGuid():N}",
                    token);
                if (!IsSessionRequestValid(targetSession, requestGenId)) return;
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
                string errBanner = planResult.IsTimeout ? "Generation Timed Out" : "Generation Request Failed";
                string errMsg = planResult.ErrorMessage ?? "Feature planning failed.";
                ClearClarificationAndErrors(targetSession);
                SetSessionErrorBanner(targetSession, errBanner, errMsg);
                SetSessionStatus(targetSession, SidebarState.ErrorOccurred, DesignWorkflowStage.FailedOperation, errMsg);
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
                if (IsSessionActive(targetSession))
                {
                    LoadingMessage = "Validating engineering dimensions...";
                }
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

            if (IsSessionActive(targetSession))
            {
                LoadingMessage = "Validating engineering dimensions...";
            }
            await HandleFeaturePlanResultAsync(targetSession, planResult.Data, token, requestGenId);
        });
    }

    public async Task ValidateAndExecuteFeaturesAsync()
    {
        DesignSessionState targetSession = _activeSession;
        if (targetSession.IsBusy || !FeatureEditor.HasFeatureGraph) return;

        if (!FeatureEditor.TryBuildEditedSpecification(out FeatureDesignSpecification? candidate, out string buildErr) || candidate is null)
        {
            ClearClarificationAndErrors(targetSession);
            SetSessionErrorBanner(targetSession, "Invalid Feature Parameter", buildErr);
            SetSessionStatus(targetSession, SidebarState.ValidationFailed, null, buildErr);
            return;
        }

        await ExecuteForSessionAsync(targetSession, async (token, requestGenId) =>
        {
            ClearClarificationAndErrors(targetSession);
            SetSessionStatus(targetSession, SidebarState.ProcessingRequest, null,
                "Running deterministic dependency & geometry validation on POST /features/validate...",
                "Validating parametric feature graph...");

            ApiResult<FeatureValidateResponseDto> valRes = await _apiClient.ValidateFeaturesAsync(candidate, token);
            if (!IsSessionRequestValid(targetSession, requestGenId)) return;

            if (valRes.IsCancelled)
            {
                SetSessionStatus(targetSession, SidebarState.RequestCancelled, targetSession.WorkflowStage, "Feature validation cancelled by user.");
                return;
            }
            if (!valRes.IsSuccess || valRes.Data is null)
            {
                string err = valRes.ErrorMessage ?? "Feature validation request failed.";
                SetSessionErrorBanner(targetSession, "Validation Error", err);
                SetSessionStatus(targetSession, SidebarState.ErrorOccurred, DesignWorkflowStage.FailedOperation, err);
                return;
            }

            if (!valRes.Data.Valid)
            {
                string errText = string.Join("\n", valRes.Data.Errors);
                SetSessionErrorBanner(targetSession, "Feature Validation Failed", errText);
                SetSessionStatus(targetSession, SidebarState.ValidationFailed, DesignWorkflowStage.FailedOperation,
                    valRes.Data.Errors.FirstOrDefault() ?? "Feature graph validation failed.");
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
        DesignSessionState targetSession = _activeSession;
        if (targetSession.IsBusy || !FeatureEditor.HasFeatureGraph || string.IsNullOrWhiteSpace(ModificationInstructionText)) return;

        FeatureDesignSpecification? current = targetSession.ActiveFeatureSpecification ?? targetSession.LastCommittedFeatureSpecification;
        if (current is null) return;

        string instruction = ModificationInstructionText.Trim();
        await ExecuteForSessionAsync(targetSession, async (token, requestGenId) =>
        {
            ClearClarificationAndErrors(targetSession);
            SetSessionStatus(targetSession, SidebarState.ProcessingRequest, null, "Applying modification...", "Modifying feature graph...");

            var req = new FeatureModifyRequestDto
            {
                Specification = current,
                Instruction = instruction,
                DesignId = targetSession.DesignId,
                ExpectedRevision = targetSession.BackendRevision,
                OperationId = $"fmod-{Guid.NewGuid():N}"
            };

            ApiResult<FeaturePlanResponseDto> modRes = await _apiClient.ModifyFeaturesAsync(req, token);
            if (!IsSessionRequestValid(targetSession, requestGenId)) return;

            if (modRes.IsCancelled)
            {
                SetSessionStatus(targetSession, SidebarState.RequestCancelled, targetSession.WorkflowStage, "Feature modification cancelled by user.");
                return;
            }
            if (!modRes.IsSuccess || modRes.Data is null)
            {
                string err = modRes.ErrorMessage ?? "Feature modification failed.";
                SetSessionErrorBanner(targetSession, "Modification Failed", err);
                SetSessionStatus(targetSession, SidebarState.ErrorOccurred, DesignWorkflowStage.FailedOperation, err);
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
            ClearClarificationAndErrors(targetSession);
            SetSessionErrorBanner(targetSession, "Invalid Response", "Backend returned empty feature specification.");
            SetSessionStatus(targetSession, SidebarState.ErrorOccurred, DesignWorkflowStage.FailedOperation, "Backend returned empty feature_specification.");
            return;
        }

        targetSession.ActiveFeatureSpecification = featSpec;
        targetSession.LastFeatureExecutionOrder = plan.ExecutionOrder.ToList();

        if (string.Equals(plan.Status, "needs_clarification", StringComparison.OrdinalIgnoreCase))
        {
            var mergedMissing = plan.MissingParameters
                .Concat(featSpec.MissingParameters)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var mergedQuestions = plan.ClarificationQuestions
                .Concat(featSpec.ClarificationQuestions)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s.Trim())
                .Distinct(StringComparer.Ordinal)
                .ToList();

            if (mergedMissing.Count == 0 && mergedQuestions.Count == 0)
            {
                ClearClarificationAndErrors(targetSession);
                const string incompleteMsg = "The backend indicated clarification is required but did not identify missing parameters or questions. Please provide full engineering dimensions and try again.";
                SetSessionErrorBanner(targetSession, "Incomplete Clarification Response", incompleteMsg);
                SetSessionStatus(targetSession, SidebarState.ErrorOccurred, DesignWorkflowStage.FailedOperation, incompleteMsg);
                SyncFeatureEditorFromSession(targetSession);
                return;
            }

            string missingText = mergedMissing.Count > 0 ? string.Join(", ", mergedMissing) : string.Empty;
            string questionsText = mergedQuestions.Count > 0
                ? string.Join("\n", mergedQuestions)
                : $"Please provide the following missing parameter(s): {missingText}.";

            SetSessionErrorBanner(targetSession, string.Empty, string.Empty);
            SetSessionClarification(targetSession, required: true, missingText, questionsText, answer: string.Empty);
            SetSessionStatus(
                targetSession,
                SidebarState.ClarificationRequired,
                DesignWorkflowStage.ClarificationRequired,
                mergedQuestions.FirstOrDefault() ?? "Clarification required for feature specification.");
            SyncFeatureEditorFromSession(targetSession);
            return;
        }

        if (string.Equals(plan.Status, "unsupported", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(plan.Status, "invalid", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(plan.Status, "error", StringComparison.OrdinalIgnoreCase))
        {
            bool isUnsupported = string.Equals(plan.Status, "unsupported", StringComparison.OrdinalIgnoreCase);
            ClearClarificationAndErrors(targetSession);
            if (targetSession.LastCommittedFeatureSpecification is not null)
            {
                targetSession.ActiveFeatureSpecification = targetSession.LastCommittedFeatureSpecification.DeepClone();
            }

            var msgs = plan.Errors.Concat(featSpec.ValidationErrors)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (msgs.Count == 0)
            {
                msgs = plan.ClarificationQuestions.Concat(featSpec.ClarificationQuestions)
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
            }
            if (msgs.Count == 0)
            {
                msgs.Add(isUnsupported
                    ? "Requested geometry or modeling feature is outside current CAD engine capabilities."
                    : "Requested dimensions or feature constraints are invalid.");
            }

            bool isInternalGraphErr = !isUnsupported &&
                (string.Equals(plan.Status, "error", StringComparison.OrdinalIgnoreCase) || IsInternalFeatureGraphError(msgs));

            string errTitle = isUnsupported
                ? "Unsupported Geometry"
                : (isInternalGraphErr ? "Internal Feature Graph Error" : "Incorrect Dimensions");
            SidebarState targetState = isUnsupported
                ? SidebarState.UnsupportedGeometry
                : (isInternalGraphErr ? SidebarState.ErrorOccurred : SidebarState.ValidationFailed);
            string joinedMsgs = string.Join("\n", msgs);
            SetSessionErrorBanner(targetSession, errTitle, joinedMsgs);
            SetSessionStatus(
                targetSession,
                targetState,
                DesignWorkflowStage.FailedOperation,
                msgs[0]);
            SyncFeatureEditorFromSession(targetSession);
            return;
        }

        ClearClarificationAndErrors(targetSession);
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
        ActiveDrawingInfo currentDoc = _documentContextProvider.GetActiveDrawing();
        bool safeToExecuteInTargetDoc = IsSessionActive(targetSession) &&
            (!currentDoc.HasActiveDocument || string.Equals(currentDoc.DocumentKey, targetSession.DocumentKey, StringComparison.Ordinal));
        if (!safeToExecuteInTargetDoc)
        {
            targetSession.ActiveFeatureSpecification = spec.DeepClone();
            targetSession.IsReviewPending = true;
            SetSessionStatus(
                targetSession,
                SidebarState.ParametersExtracted,
                DesignWorkflowStage.ParametersExtractedReview,
                $"Feature specification ready for '{targetSession.DocumentName}'. Return to that drawing and click 'Execute Features' to generate native geometry safely.");
            return;
        }

        SetSessionStatus(
            targetSession,
            SidebarState.GeneratingCad,
            null,
            $"Running FeatureExecutionEngine ({spec.Features.Count} operations)...",
            $"Constructing native CAD geometry ({spec.Features.Count} operations)...");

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

        if (!IsSessionRequestValid(targetSession, requestGenId)) return;

        targetSession.LastFeatureExecution = execResult;
        if (IsSessionActive(targetSession))
        {
            FeatureEditor.ApplyStepDiagnostics(execResult);
        }

        if (!execResult.Succeeded)
        {
            if (targetSession.LastCommittedFeatureSpecification is not null)
            {
                targetSession.ActiveFeatureSpecification = targetSession.LastCommittedFeatureSpecification.DeepClone();
                SyncFeatureEditorFromSession(targetSession);
            }
            ClearClarificationAndErrors(targetSession);
            SetSessionErrorBanner(targetSession, "Native Feature CAD Failure (Rolled Back)", execResult.Message);
            string failStatus = !string.IsNullOrWhiteSpace(execResult.FailedFeatureId)
                ? $"Feature execution rolled back at '{execResult.FailedFeatureId}' ({execResult.FailedFeatureType ?? "unknown"}). Existing geometry preserved."
                : "Native feature CAD execution rolled back. Existing geometry preserved.";
            SetSessionStatus(targetSession, SidebarState.ErrorOccurred, DesignWorkflowStage.FailedOperation, failStatus);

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
        targetSession.IsReviewPending = false;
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
        if (IsSessionActive(targetSession))
        {
            OnPropertyChanged(nameof(DesignRevision));
            OnPropertyChanged(nameof(TrackedEntityIdDisplay));
        }

        string? confirmedRevId = targetSession.PendingBackendRevisionId;
        if (!string.IsNullOrWhiteSpace(targetSession.PendingBackendRevisionId))
        {
            if (IsSessionActive(targetSession))
            {
                LoadingMessage = "Saving design revision...";
            }
            string confirmOpId = $"fconf-ok-{Guid.NewGuid():N}";
            ApiResult<PersistenceMutationResponse> conf = await _apiClient.ConfirmRevisionAsync(
                targetSession.DesignId,
                targetSession.PendingBackendRevisionId,
                new RevisionConfirmRequest
                {
                    Succeeded = true,
                    ExpectedBaseRevision = targetSession.BackendRevision,
                    OperationId = confirmOpId,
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
                targetSession.ClearPendingBackendSync();
                targetSession.BackendSyncStatus = $"Synced (Rev {targetSession.BackendRevision})";
            }
            else
            {
                targetSession.HasPendingBackendSync = true;
                targetSession.PendingSyncConfirmRevisionId = confirmedRevId;
                targetSession.PendingSyncOperationId = confirmOpId;
                targetSession.PendingSyncEntityId = execResult.PrimaryEntityId;
                targetSession.PendingSyncDocumentKey = targetSession.DocumentKey;
                targetSession.PendingSyncFeatureSpecification = spec.DeepClone();
                targetSession.PendingSyncOperationType = operationType;
                targetSession.PendingSyncInstruction = instruction;
                targetSession.PendingSyncMeasuredVolume = execResult.MeasuredVolumeMm3;
                targetSession.BackendSyncStatus = $"CAD succeeded locally; backend sync pending ({conf.ErrorMessage ?? "retry sync"})";
            }
        }
        else
        {
            if (IsSessionActive(targetSession))
            {
                LoadingMessage = "Saving feature design revision to SQLite...";
            }
            string persistOpId = $"fhist-{Guid.NewGuid():N}";
            ApiResult<PersistenceMutationResponse> persistRes = await _apiClient.PersistFeatureHistoryAsync(
                new FeatureHistoryCreateRequest
                {
                    DesignId = targetSession.DesignId,
                    Name = string.IsNullOrWhiteSpace(spec.Name) ? targetSession.DocumentName : spec.Name,
                    Specification = spec.DeepClone(),
                    OriginalPrompt = string.IsNullOrWhiteSpace(targetSession.OriginalPrompt)
                        ? (instruction ?? spec.Name)
                        : targetSession.OriginalPrompt,
                    SourceType = operationType.Contains("Modification", StringComparison.OrdinalIgnoreCase)
                        ? "modification"
                        : "feature_edit",
                    ModificationInstruction = instruction,
                    ExpectedRevision = targetSession.BackendRevision > 0 ? targetSession.BackendRevision : null,
                    OperationId = persistOpId,
                    CadConfirmed = true,
                    CadEntityId = execResult.PrimaryEntityId,
                    CadDocumentKey = targetSession.DocumentKey
                },
                token);
            if (persistRes.IsSuccess && persistRes.Data?.Revision is not null)
            {
                confirmedRevId = persistRes.Data.Revision.RevisionId;
                targetSession.LastConfirmedRevisionId = confirmedRevId;
                targetSession.BackendRevision = persistRes.Data.Revision.RevisionNumber;
                targetSession.ClearPendingBackendSync();
                targetSession.BackendSyncStatus = $"Synced (SQLite Rev {targetSession.BackendRevision})";
            }
            else if (!persistRes.IsNotImplemented)
            {
                targetSession.HasPendingBackendSync = true;
                targetSession.PendingSyncConfirmRevisionId = null;
                targetSession.PendingSyncOperationId = persistOpId;
                targetSession.PendingSyncEntityId = execResult.PrimaryEntityId;
                targetSession.PendingSyncDocumentKey = targetSession.DocumentKey;
                targetSession.PendingSyncFeatureSpecification = spec.DeepClone();
                targetSession.PendingSyncOperationType = operationType;
                targetSession.PendingSyncInstruction = instruction;
                targetSession.PendingSyncMeasuredVolume = execResult.MeasuredVolumeMm3;
                targetSession.BackendSyncStatus = $"CAD succeeded locally; backend sync pending ({persistRes.ErrorMessage ?? "retry sync"})";
            }
            else
            {
                targetSession.BackendSyncStatus = "Session-only (backend persistence endpoint unavailable)";
            }
        }

        if (IsSessionActive(targetSession))
        {
            OnPropertyChanged(nameof(BackendSyncStatusText));
            OnPropertyChanged(nameof(HasPendingBackendSync));
            OnPropertyChanged(nameof(CanRetryBackendSync));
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

        if (IsSessionActive(targetSession))
        {
            LoadingMessage = "Verifying generated solid and computing engineering properties...";
        }
        ApiResult<FeatureAnalyzeResponseDto> ana = await _apiClient.AnalyzeFeaturesAsync(
            spec, execResult.MeasuredVolumeMm3, token);
        if (!IsSessionRequestValid(targetSession, requestGenId)) return;

        if (ana.IsSuccess && ana.Data is not null)
        {
            targetSession.LastFeatureAnalysis = ana.Data;
            targetSession.ValidationStatusText = "Valid (Feature CAD Confirmed)";
            if (IsSessionActive(targetSession))
            {
                FeatureAnalysisSummary = FormatFeatureAnalysisSummary(ana.Data);
                DisplayModelType = spec.OutputBodies.Count > 1
                    ? $"{spec.Name} ({spec.OutputBodies.Count} bodies)"
                    : $"Feature Graph ({ana.Data.FeatureCount} ops)";
                DisplayMaterial = ana.Data.Material;
                DisplayValidationStatus = targetSession.ValidationStatusText;
            }
        }

        SetSessionStatus(targetSession, SidebarState.CadGeneratedSuccessfully, DesignWorkflowStage.Generated, execResult.Message);
        if (IsSessionActive(targetSession))
        {
            OnPropertyChanged(nameof(HasFeatureGraph));
            OnPropertyChanged(nameof(CanExecuteFeatureGraph));
            OnPropertyChanged(nameof(CanApplyFeatureModification));
            OnPropertyChanged(nameof(ShowInternalRetryButton));
            NotifyActionStatesChanged();
        }
    }

    private static bool IsInternalFeatureGraphError(IEnumerable<string> msgs)
    {
        foreach (string msg in msgs)
        {
            if (string.IsNullOrWhiteSpace(msg)) continue;
            if (msg.Contains("requires valid 'body'", StringComparison.OrdinalIgnoreCase) ||
                msg.Contains("requires a valid 'target'", StringComparison.OrdinalIgnoreCase) ||
                msg.Contains("requires at least one tool", StringComparison.OrdinalIgnoreCase) ||
                msg.Contains("consumed/modified by multiple features", StringComparison.OrdinalIgnoreCase) ||
                msg.Contains("dependency cycle", StringComparison.OrdinalIgnoreCase) ||
                msg.Contains("not registered in the allowlisted executor", StringComparison.OrdinalIgnoreCase) ||
                (msg.Contains("is missing required parameter", StringComparison.OrdinalIgnoreCase) &&
                 msg.Contains("Feature '", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }
        return false;
    }

    private static string FormatFeatureAnalysisSummary(FeatureAnalyzeResponseDto? ana)
    {
        if (ana is null) return string.Empty;
        string vol = ana.NetVolumeMm3.HasValue ? $"{ana.NetVolumeMm3.Value:F2} mm^3 ({ana.VolumeSource})" : "N/A";
        string mass = ana.EstimatedMassGrams.HasValue ? $"{ana.EstimatedMassGrams.Value:F2} g" : "Unknown (density unspecified)";
        return $"Material: {ana.Material} | Net Vol: {vol} | Est. Mass: {mass}";
    }
}
