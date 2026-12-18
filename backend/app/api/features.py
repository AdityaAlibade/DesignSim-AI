"""Phase 2 Feature-Based Parametric CAD API endpoints (`/features/plan`, `/features/plan-image`, `/features/validate`, `/features/modify`, `/features/analyze`)."""

import asyncio
import logging
from pathlib import Path
from typing import Any

from fastapi import APIRouter, Depends, File, Form, UploadFile, status
from fastapi.responses import JSONResponse

from app.ai.feature_modifier import FeatureModificationService
from app.ai.feature_planner import FeaturePlannerService, route_representation
from app.ai.gemini_service import GeminiConfigurationError, GeminiProviderError
from app.ai.image_processing import SUPPORTED_IMAGE_EXTENSIONS, ImageValidationError
from app.ai.ollama_service import OllamaConfigurationError, OllamaProviderError
from app.ai.provider_factory import get_ai_provider
from app.ai.text_interpreter import TextInterpreter
from app.api.generate import (
    _check_persisted_idempotency,
    _classify_response_source,
    _compute_request_hash,
    _finalize_spec_for_response,
    _provider_error_response,
    _try_get_persisted_design,
)
from app.api.history import get_design_repository
from app.config import get_settings
from app.db.database import DatabaseError
from app.db.repository import DesignRepository, RevisionConflictError
from app.engineering.feature_analysis import analyze_feature_design
from app.engineering.feature_validator import validate_feature_specification
from app.engineering.standards import list_supported_standards_metadata
from app.engineering.validator import validate_design_specification
from app.schemas.design import DesignSpecification
from app.schemas.features import FeatureDesignSpecification
from app.schemas.requests import (
    FeatureAnalyzeRequest,
    FeatureModifyRequest,
    FeaturePlanRequest,
    FeatureValidateRequest,
)
from app.schemas.responses import ErrorResponse

logger = logging.getLogger("designsim.api.features")

router = APIRouter(prefix="/features", tags=["Feature Parametric CAD (v2.0)"])

_PROVIDER_EXCEPTIONS = (
    GeminiConfigurationError,
    OllamaConfigurationError,
    GeminiProviderError,
    OllamaProviderError,
)


def get_feature_planner() -> FeaturePlannerService:
    """FastAPI dependency returning FeaturePlannerService with configured AI provider when available."""
    try:
        provider = get_ai_provider()
    except Exception:
        provider = None
    return FeaturePlannerService(provider=provider)


def get_feature_modifier() -> FeatureModificationService:
    """FastAPI dependency returning FeatureModificationService."""
    return FeatureModificationService()


def _error_json(status_code: int, error_code: str, message: str, details: list[str] | None = None) -> JSONResponse:
    err = ErrorResponse(error_code=error_code, message=message, details=details or [])
    return JSONResponse(status_code=status_code, content=err.model_dump())


def _build_plan_response_payload(
    *,
    representation: str,
    feature_spec: FeatureDesignSpecification | None,
    legacy_spec: DesignSpecification | None,
    execution_order: list[str] | None = None,
    errors: list[str] | None = None,
    warnings: list[str] | None = None,
    plan_metadata: dict[str, Any] | None = None,
    design_id: str | None = None,
    revision: int | None = None,
    revision_id: str | None = None,
    cad_confirmed: bool = False,
) -> dict[str, Any]:
    meta_out = dict(plan_metadata or {})
    resp_source = str(
        meta_out.get("response_source")
        or _classify_response_source(meta_out.get("provider"))
    )
    meta_out["response_source"] = resp_source
    if feature_spec is not None:
        merged_warnings = list(dict.fromkeys([*(feature_spec.warnings or []), *(warnings or [])]))
        return {
            "representation": "feature_graph",
            "schema_version": feature_spec.schema_version,
            "status": feature_spec.status,
            "response_source": resp_source,
            "design_id": design_id,
            "revision": revision,
            "revision_id": revision_id,
            "cad_confirmed": cad_confirmed,
            "feature_specification": feature_spec.model_dump(mode="json"),
            "legacy_specification": None,
            "missing_parameters": list(feature_spec.missing_parameters),
            "clarification_questions": list(feature_spec.clarification_questions),
            "warnings": merged_warnings,
            "errors": list(dict.fromkeys([*(errors or []), *(feature_spec.validation_errors or [])])),
            "assumptions": [],
            "validation_errors": list(feature_spec.validation_errors),
            "execution_order": list(execution_order or []),
            "plan_metadata": meta_out,
        }
    assert legacy_spec is not None
    legacy_warnings = list(dict.fromkeys([*(warnings or []), *(getattr(legacy_spec, "warnings", []) or [])]))
    legacy_assumptions = list(dict.fromkeys(getattr(legacy_spec, "assumptions", []) or []))
    return {
        "representation": representation,
        "schema_version": legacy_spec.schema_version,
        "status": legacy_spec.status,
        "response_source": resp_source,
        "design_id": design_id,
        "revision": revision,
        "revision_id": revision_id,
        "cad_confirmed": cad_confirmed,
        "feature_specification": None,
        "legacy_specification": legacy_spec.model_dump(mode="json"),
        "missing_parameters": list(getattr(legacy_spec, "missing_parameters", []) or []),
        "clarification_questions": list(legacy_spec.clarification_questions),
        "warnings": legacy_warnings,
        "errors": list(dict.fromkeys([*(errors or []), *(getattr(legacy_spec, "validation_errors", []) or [])])),
        "assumptions": legacy_assumptions,
        "execution_order": [],
        "plan_metadata": meta_out,
    }


def _persist_draft_if_tracked(
    *,
    repo: DesignRepository,
    design_id: str | None,
    name: str | None,
    spec: DesignSpecification | FeatureDesignSpecification,
    original_prompt: str,
    source_type: str,
    provider_name: str,
    model_name: str,
    operation_id: str | None,
    operation_type: str,
    request_hash: str,
    modification_instruction: str | None = None,
    response_payload_builder: Any = None,
) -> tuple[dict[str, Any] | None, JSONResponse | None]:
    if not design_id:
        return None, None
    try:
        saved = repo.create_or_append_design(
            design_id=design_id,
            name=name,
            specification=spec,
            original_prompt=original_prompt,
            source_type=source_type,
            modification_instruction=modification_instruction,
            provider_name=provider_name,
            model_name=model_name,
            operation_id=operation_id,
            cad_confirmed=False,
        )
        design_row = saved["design"]
        rev_row = saved["revision"]
        payload = response_payload_builder(
            design_id=design_row["design_id"],
            revision=design_row["current_revision_number"],
            revision_id=rev_row["revision_id"],
        )
        if operation_id:
            repo.save_idempotent_operation(
                design_id=design_row["design_id"],
                operation_id=operation_id,
                operation_type=operation_type,
                revision_id=rev_row["revision_id"],
                response_payload=payload,
                request_hash=request_hash,
            )
        headers = {
            "X-Response-Source": str(payload.get("response_source", "deterministic")),
            "X-Design-Id": design_row["design_id"],
            "X-Revision-Id": rev_row["revision_id"],
            "X-Design-Revision": str(design_row["current_revision_number"]),
            "X-Candidate-Revision": str(rev_row["revision_number"]),
            "X-Revision-Status": rev_row["revision_status"],
        }
        return {"payload": payload, "headers": headers}, None
    except RevisionConflictError as exc:
        return None, _error_json(
            status.HTTP_409_CONFLICT,
            "STALE_DESIGN_REVISION",
            str(exc),
            [f"current_revision={exc.current_revision}", f"expected_revision={exc.expected_revision}"],
        )
    except DatabaseError:
        return None, None


@router.post(
    "/plan",
    response_model=None,
    responses={
        409: {"model": ErrorResponse},
        422: {"model": ErrorResponse},
        502: {"model": ErrorResponse},
        503: {"model": ErrorResponse},
        504: {"model": ErrorResponse},
    },
)
async def plan_features_from_text(
    request: FeaturePlanRequest,
    planner: FeaturePlannerService = Depends(get_feature_planner),
    repo: DesignRepository = Depends(get_design_repository),
) -> JSONResponse:
    """
    Interpret a natural-language CAD prompt into either a Phase 2 FeatureDesignSpecification (`v2.0`)
    or a Phase 1 DesignSpecification (`v1.0`) according to `mode` and deterministic routing.
    """
    plan_hash = _compute_request_hash(
        {
            "prompt": request.prompt,
            "mode": request.mode,
            "expected_revision": request.expected_revision,
        }
    )
    persisted = _try_get_persisted_design(repo, request.design_id)
    if persisted is not None and request.design_id:
        if request.operation_id:
            idem = _check_persisted_idempotency(repo, request.design_id, request.operation_id, plan_hash)
            if idem is not None:
                return idem
        current_rev = persisted.get("design", {}).get("current_revision_number", 0)
        if request.expected_revision is not None and request.expected_revision != current_rev:
            return _error_json(
                status.HTTP_409_CONFLICT,
                "STALE_DESIGN_REVISION",
                (
                    f"Design '{request.design_id}' is currently at revision "
                    f"{current_rev}; expected revision {request.expected_revision} is stale."
                ),
                [
                    f"current_revision={current_rev}",
                    f"expected_revision={request.expected_revision}",
                ],
            )

    routed_mode = route_representation(request.prompt, mode=request.mode)
    if routed_mode == "legacy":
        interpreter = TextInterpreter()
        try:
            legacy_result = await interpreter.ainterpret_text(request.prompt)
        except TimeoutError as exc:
            return _error_json(status.HTTP_504_GATEWAY_TIMEOUT, "AI_PROVIDER_TIMEOUT", "AI text interpretation timed out.", [str(exc)])
        except _PROVIDER_EXCEPTIONS as exc:
            return _provider_error_response(exc, "features/plan(legacy)")
        except ValueError as exc:
            return _error_json(
                status.HTTP_502_BAD_GATEWAY,
                "AI_INTERPRETATION_ERROR",
                "AI output could not be mapped to a valid CAD specification.",
                [str(exc).splitlines()[0][:240]],
            )

        final_legacy = DesignSpecification.model_validate(_finalize_spec_for_response(legacy_result.specification).model_dump())
        legacy_warnings: list[str] = []
        if final_legacy.status == "ready":
            legacy_warnings = list(validate_design_specification(final_legacy).warnings)
        meta = {"routed_mode": "legacy", "requested_mode": request.mode, "provider": legacy_result.provider, "model": legacy_result.model, "response_source": _classify_response_source(legacy_result.provider, is_mock=legacy_result.is_mock)}

        def _build_legacy(design_id: str | None = None, revision: int | None = None, revision_id: str | None = None) -> dict[str, Any]:
            return _build_plan_response_payload(
                representation="legacy",
                feature_spec=None,
                legacy_spec=final_legacy,
                warnings=legacy_warnings,
                plan_metadata=meta,
                design_id=design_id,
                revision=revision,
                revision_id=revision_id,
            )

        persisted_out, err_resp = _persist_draft_if_tracked(
            repo=repo,
            design_id=request.design_id,
            name=request.name,
            spec=final_legacy,
            original_prompt=request.prompt,
            source_type="text",
            provider_name=legacy_result.provider,
            model_name=legacy_result.model,
            operation_id=request.operation_id,
            operation_type="feature_plan_legacy",
            request_hash=plan_hash,
            response_payload_builder=_build_legacy,
        )
        if err_resp is not None:
            return err_resp
        if persisted_out is not None:
            return JSONResponse(status_code=status.HTTP_200_OK, content=persisted_out["payload"], headers=persisted_out["headers"])
        stateless_leg = _build_legacy()
        return JSONResponse(status_code=status.HTTP_200_OK, content=stateless_leg, headers={"X-Response-Source": str(stateless_leg.get("response_source", "live_ai"))})

    try:
        feat_spec, meta = await asyncio.to_thread(planner.plan_from_text, request.prompt)
    except TimeoutError as exc:
        return _error_json(status.HTTP_504_GATEWAY_TIMEOUT, "AI_PROVIDER_TIMEOUT", "AI feature planning timed out.", [str(exc)])
    except _PROVIDER_EXCEPTIONS as exc:
        return _provider_error_response(exc, "features/plan")
    except ValueError as exc:
        return _error_json(
            status.HTTP_502_BAD_GATEWAY,
            "AI_INTERPRETATION_ERROR",
            "AI output could not be mapped to a valid FeatureDesignSpecification.",
            [str(exc).splitlines()[0][:240]],
        )

    validation = validate_feature_specification(feat_spec)
    errors: list[str] = []
    base_feat = validation.normalized_spec or feat_spec
    if feat_spec.status == "ready" and not validation.valid:
        errors = list(validation.errors)
        feat_spec = base_feat.model_copy(
            update={
                "status": "invalid",
                "clarification_questions": list(validation.errors),
            }
        )
    else:
        feat_spec = base_feat

    meta = {**meta, "routed_mode": "feature_graph", "requested_mode": request.mode}

    def _build_feat(design_id: str | None = None, revision: int | None = None, revision_id: str | None = None) -> dict[str, Any]:
        return _build_plan_response_payload(
            representation="feature_graph",
            feature_spec=feat_spec,
            legacy_spec=None,
            execution_order=validation.execution_order,
            errors=errors,
            plan_metadata=meta,
            design_id=design_id,
            revision=revision,
            revision_id=revision_id,
        )

    persisted_out, err_resp = _persist_draft_if_tracked(
        repo=repo,
        design_id=request.design_id,
        name=request.name,
        spec=feat_spec,
        original_prompt=request.prompt,
        source_type="feature_text",
        provider_name=str(meta.get("provider", "deterministic")),
        model_name=str(meta.get("model", "")),
        operation_id=request.operation_id,
        operation_type="feature_plan",
        request_hash=plan_hash,
        response_payload_builder=_build_feat,
    )
    if err_resp is not None:
        return err_resp
    if persisted_out is not None:
        return JSONResponse(status_code=status.HTTP_200_OK, content=persisted_out["payload"], headers=persisted_out["headers"])
    stateless_feat = _build_feat()
    return JSONResponse(status_code=status.HTTP_200_OK, content=stateless_feat, headers={"X-Response-Source": str(stateless_feat.get("response_source", "deterministic"))})


@router.post(
    "/plan-image",
    response_model=None,
    responses={
        400: {"model": ErrorResponse},
        413: {"model": ErrorResponse},
        415: {"model": ErrorResponse},
        502: {"model": ErrorResponse},
        503: {"model": ErrorResponse},
    },
)
async def plan_features_from_image(
    file: UploadFile = File(...),
    prompt: str = Form(default=""),
    design_id: str | None = Form(default=None),
    name: str | None = Form(default=None),
    operation_id: str | None = Form(default=None),
    planner: FeaturePlannerService = Depends(get_feature_planner),
    repo: DesignRepository = Depends(get_design_repository),
) -> JSONResponse:
    """Interpret an uploaded engineering sketch into a Phase 2 FeatureDesignSpecification (`v2.0`)."""
    settings = get_settings()
    max_bytes = settings.max_upload_size_mb * 1024 * 1024
    try:
        filename = (file.filename or "sketch.png").strip()
        ext = Path(filename).suffix.lower()
        if ext and ext not in SUPPORTED_IMAGE_EXTENSIONS:
            return _error_json(
                status.HTTP_415_UNSUPPORTED_MEDIA_TYPE,
                "UNSUPPORTED_MEDIA_TYPE",
                f"Unsupported sketch file extension '{ext}'. Allowed: PNG, JPG, JPEG.",
            )
        raw_bytes = await file.read()
        if not raw_bytes:
            return _error_json(status.HTTP_400_BAD_REQUEST, "INVALID_IMAGE", "Uploaded sketch file is empty.")
        if len(raw_bytes) > max_bytes:
            return _error_json(
                status.HTTP_413_CONTENT_TOO_LARGE,
                "PAYLOAD_TOO_LARGE",
                f"Uploaded sketch exceeds {settings.max_upload_size_mb} MB limit.",
            )

        feat_spec, meta = await asyncio.to_thread(planner.plan_from_sketch, raw_bytes, prompt)
    except ImageValidationError as exc:
        return _error_json(status.HTTP_400_BAD_REQUEST, "INVALID_IMAGE", str(exc))
    except _PROVIDER_EXCEPTIONS as exc:
        return _provider_error_response(exc, "features/plan-image")
    except ValueError as exc:
        return _error_json(
            status.HTTP_502_BAD_GATEWAY,
            "AI_INTERPRETATION_ERROR",
            "Sketch interpretation output could not be mapped to a valid FeatureDesignSpecification.",
            [str(exc).splitlines()[0][:240]],
        )
    finally:
        await file.close()

    validation = validate_feature_specification(feat_spec)
    errors: list[str] = []
    base_img = validation.normalized_spec or feat_spec
    if feat_spec.status == "ready" and not validation.valid:
        errors = list(validation.errors)
        feat_spec = base_img.model_copy(
            update={"status": "invalid", "clarification_questions": list(validation.errors)}
        )
    else:
        feat_spec = base_img

    plan_hash = _compute_request_hash({"filename": filename, "prompt": prompt, "size": len(raw_bytes)})

    def _build_img(design_id: str | None = None, revision: int | None = None, revision_id: str | None = None) -> dict[str, Any]:
        return _build_plan_response_payload(
            representation="feature_graph",
            feature_spec=feat_spec,
            legacy_spec=None,
            execution_order=validation.execution_order,
            errors=errors,
            plan_metadata={**meta, "routed_mode": "feature_graph"},
            design_id=design_id,
            revision=revision,
            revision_id=revision_id,
        )

    persisted_out, err_resp = _persist_draft_if_tracked(
        repo=repo,
        design_id=design_id,
        name=name,
        spec=feat_spec,
        original_prompt=prompt or f"[sketch:{filename}]",
        source_type="feature_sketch",
        provider_name=str(meta.get("provider", "unknown")),
        model_name=str(meta.get("model", "")),
        operation_id=operation_id,
        operation_type="feature_plan_image",
        request_hash=plan_hash,
        response_payload_builder=_build_img,
    )
    if err_resp is not None:
        return err_resp
    if persisted_out is not None:
        return JSONResponse(status_code=status.HTTP_200_OK, content=persisted_out["payload"], headers=persisted_out["headers"])
    return JSONResponse(status_code=status.HTTP_200_OK, content=_build_img())


@router.post("/validate", response_model=None)
def validate_feature_graph(request: FeatureValidateRequest) -> dict[str, Any]:
    """Deterministically validate feature dependency graph, units, bounds, and geometric rules."""
    result = validate_feature_specification(request.specification)
    norm_spec = result.normalized_spec or request.specification
    return {
        "valid": result.valid,
        "errors": result.errors,
        "warnings": result.warnings,
        "execution_order": result.execution_order,
        "specification": norm_spec.model_dump(mode="json"),
    }


@router.post(
    "/modify",
    response_model=None,
    responses={
        409: {"model": ErrorResponse},
        422: {"model": ErrorResponse},
        502: {"model": ErrorResponse},
        503: {"model": ErrorResponse},
    },
)
async def modify_feature_graph(
    request: FeatureModifyRequest,
    modifier: FeatureModificationService = Depends(get_feature_modifier),
    repo: DesignRepository = Depends(get_design_repository),
) -> JSONResponse:
    """
    Modify a Phase 2 FeatureDesignSpecification parametrically while preserving dependency integrity,
    performing deterministic validation before updating persisted draft revisions.
    """
    mod_hash = _compute_request_hash(
        {
            "instruction": request.instruction,
            "expected_revision": request.expected_revision,
            "spec": request.specification.model_dump(mode="json"),
        }
    )
    persisted = _try_get_persisted_design(repo, request.design_id)
    if persisted is not None and request.design_id:
        if request.operation_id:
            idem = _check_persisted_idempotency(repo, request.design_id, request.operation_id, mod_hash)
            if idem is not None:
                return idem
        current_rev = persisted.get("design", {}).get("current_revision_number", 0)
        if request.expected_revision is not None and request.expected_revision != current_rev:
            return _error_json(
                status.HTTP_409_CONFLICT,
                "STALE_DESIGN_REVISION",
                (
                    f"Design '{request.design_id}' is currently at revision "
                    f"{current_rev}; expected revision {request.expected_revision} is stale."
                ),
                [
                    f"current_revision={current_rev}",
                    f"expected_revision={request.expected_revision}",
                ],
            )

    try:
        modified_spec, applied_changes = await asyncio.to_thread(
            modifier.modify, request.specification, request.instruction
        )
    except _PROVIDER_EXCEPTIONS as exc:
        return _provider_error_response(exc, "features/modify")
    except ValueError as exc:
        return _error_json(
            status.HTTP_422_UNPROCESSABLE_CONTENT,
            "MODIFICATION_REJECTED",
            str(exc),
        )

    validation = validate_feature_specification(modified_spec)
    errors: list[str] = []
    norm_mod = validation.normalized_spec or modified_spec
    if not validation.valid:
        errors = list(validation.errors)
        final_spec = norm_mod.model_copy(
            update={"status": "invalid", "clarification_questions": list(validation.errors)}
        )
    else:
        final_spec = norm_mod

    meta = {"applied_changes": applied_changes, "routed_mode": "feature_graph"}

    def _build_mod(design_id: str | None = None, revision: int | None = None, revision_id: str | None = None) -> dict[str, Any]:
        return _build_plan_response_payload(
            representation="feature_graph",
            feature_spec=final_spec,
            legacy_spec=None,
            execution_order=validation.execution_order,
            errors=errors,
            plan_metadata=meta,
            design_id=design_id,
            revision=revision,
            revision_id=revision_id,
        )

    if not validation.valid:
        # Preserve prior committed revision on validation failure: do not save invalid spec as a new revision.
        return JSONResponse(status_code=status.HTTP_200_OK, content=_build_mod(design_id=request.design_id))

    persisted_out, err_resp = _persist_draft_if_tracked(
        repo=repo,
        design_id=request.design_id,
        name=None,
        spec=final_spec,
        original_prompt="",
        source_type="feature_modification",
        modification_instruction=request.instruction,
        provider_name="feature_modifier",
        model_name="",
        operation_id=request.operation_id,
        operation_type="feature_modify",
        request_hash=mod_hash,
        response_payload_builder=_build_mod,
    )
    if err_resp is not None:
        return err_resp
    if persisted_out is not None:
        return JSONResponse(status_code=status.HTTP_200_OK, content=persisted_out["payload"], headers=persisted_out["headers"])
    return JSONResponse(status_code=status.HTTP_200_OK, content=_build_mod())


@router.post(
    "/analyze",
    response_model=None,
    responses={422: {"model": ErrorResponse}},
)
def analyze_feature_graph(request: FeatureAnalyzeRequest) -> JSONResponse:
    """Compute engineering volume, mass, provenance, and warnings for a FeatureDesignSpecification."""
    validation = validate_feature_specification(request.specification)
    if not validation.valid:
        return _error_json(
            status.HTTP_422_UNPROCESSABLE_CONTENT,
            "ENGINEERING_VALIDATION_FAILED",
            "Feature specification failed deterministic engineering validation.",
            validation.errors,
        )
    analysis = analyze_feature_design(
        validation.normalized_spec or request.specification,
        measured_volume_mm3=request.measured_volume_mm3,
    )
    return JSONResponse(status_code=status.HTTP_200_OK, content=analysis)


@router.get("/standards", response_model=None)
def get_mechanical_standards_registry() -> JSONResponse:
    """Expose documented nominal mechanical standards registry & operation scope."""
    return JSONResponse(status_code=status.HTTP_200_OK, content=list_supported_standards_metadata())
