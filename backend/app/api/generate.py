"""Generation, clarification, sketch interpretation, and modification endpoints."""

import asyncio
import hashlib
import json
import logging
from pathlib import Path
import threading
from fastapi import APIRouter, Depends, File, Form, UploadFile, status
from fastapi.responses import JSONResponse

from app.ai.clarification import (
    ClarificationService,
    ModificationService,
    apply_missing_dimension_checks,
)
from app.ai.gemini_service import GeminiConfigurationError, GeminiProviderError
from app.ai.image_processing import SUPPORTED_IMAGE_EXTENSIONS, ImageValidationError
from app.ai.ollama_service import OllamaConfigurationError, OllamaProviderError
from app.ai.provider_factory import get_ai_provider
from app.ai.text_interpreter import TextInterpreter
from app.ai.vision_service import VisionService
from app.api.history import get_design_repository
from app.config import get_settings
from app.db.database import DatabaseError
from app.db.repository import DesignRepository, ResourceNotFoundError, RevisionConflictError
from app.engineering.validator import validate_design_specification
from app.schemas.design import DesignSpecification
from app.schemas.requests import (
    ClarificationRequest,
    ModificationRequest,
    TextGenerationRequest,
)
from app.schemas.responses import DesignResponse, ErrorResponse

logger = logging.getLogger("designsim.api.generate")

router = APIRouter(tags=["Generation"])

_REVISION_LOCK = threading.Lock()
_DESIGN_REVISIONS: dict[str, int] = {}
_EPHEMERAL_IDEMPOTENCY: dict[str, tuple[str | None, dict, dict[str, str]]] = {}


def _classify_response_source(provider_name: str | None, *, is_mock: bool = False) -> str:
    """Trusted server-side classification of response origin (never inferred from AI output)."""
    p = (provider_name or "").strip().lower()
    if is_mock or p == "mock":
        return "explicit_development_mock"
    if p in (
        "deterministic",
        "deterministic_feature_planner",
        "rule_engine",
        "feature_modifier",
        "clarification_service",
        "modification_service",
        "opencv_gate",
    ):
        return "deterministic"
    if p in ("hybrid", "hybrid_ai_compiler"):
        return "hybrid"
    if p in ("history_restore", "stored_revision"):
        return "stored_revision"
    if p in ("ollama", "gemini"):
        return "live_ai"
    return "deterministic"


def _compute_request_hash(payload: dict) -> str:
    """Compute a deterministic SHA-256 fingerprint for idempotency conflict checks."""
    return hashlib.sha256(
        json.dumps(payload, sort_keys=True, default=str).encode("utf-8")
    ).hexdigest()


def _check_persisted_idempotency(
    repo: DesignRepository,
    design_id: str | None,
    operation_id: str | None,
    request_hash: str,
) -> JSONResponse | None:
    """Return cached 200 JSONResponse if idempotent, 409 JSONResponse on hash conflict, or None."""
    if not design_id or not operation_id:
        return None
    try:
        cached = repo.get_idempotent_operation(design_id, operation_id, request_hash=request_hash)
        if cached is not None:
            return JSONResponse(
                status_code=status.HTTP_200_OK,
                content=cached,
                headers={"X-Response-Source": "cache"},
            )
    except RevisionConflictError as exc:
        err = ErrorResponse(error_code="OPERATION_PAYLOAD_CONFLICT", message=str(exc), details=[])
        return JSONResponse(status_code=status.HTTP_409_CONFLICT, content=err.model_dump())
    except DatabaseError:
        return None
    return None


def _try_get_persisted_design(repo: DesignRepository, design_id: str | None) -> dict | None:
    if not design_id:
        return None
    try:
        return repo.get_design(design_id)
    except (ResourceNotFoundError, DatabaseError):
        return None


def _check_revision_conflict(
    design_id: str | None,
    expected_revision: int | None,
) -> JSONResponse | None:
    if not design_id or expected_revision is None:
        return None
    with _REVISION_LOCK:
        current_rev = _DESIGN_REVISIONS.get(design_id)
        if current_rev is not None and expected_revision != current_rev:
            err = ErrorResponse(
                error_code="STALE_DESIGN_REVISION",
                message=(
                    f"Design '{design_id}' is currently at revision {current_rev}; "
                    f"expected revision {expected_revision} is stale."
                ),
                details=[f"current_revision={current_rev}", f"expected_revision={expected_revision}"],
            )
            return JSONResponse(status_code=status.HTTP_409_CONFLICT, content=err.model_dump())
    return None


def _advance_revision(design_id: str | None, expected_revision: int | None) -> int | None:
    if not design_id:
        return None
    with _REVISION_LOCK:
        base = _DESIGN_REVISIONS.get(design_id)
        if base is None:
            base = expected_revision if expected_revision is not None else 0
        next_rev = base + 1
        _DESIGN_REVISIONS[design_id] = next_rev
        return next_rev

_PROVIDER_EXCEPTIONS = (
    GeminiConfigurationError,
    OllamaConfigurationError,
    GeminiProviderError,
    OllamaProviderError,
)


def get_text_interpreter() -> TextInterpreter:
    """FastAPI dependency factory for Member 3's TextInterpreter."""
    return TextInterpreter()


def get_clarification_service() -> ClarificationService:
    """FastAPI dependency factory for Member 3's ClarificationService."""
    try:
        provider = get_ai_provider()
    except Exception:
        provider = None
    return ClarificationService(provider=provider)


def get_modification_service() -> ModificationService:
    """FastAPI dependency factory for Member 3's ModificationService."""
    try:
        provider = get_ai_provider()
    except Exception:
        provider = None
    return ModificationService(provider=provider)


def get_vision_service() -> VisionService:
    """FastAPI dependency factory for Member 3's VisionService."""
    return VisionService()


def _finalize_spec_for_response(spec: DesignSpecification) -> DesignResponse:
    """
    Enforce deterministic engineering validation so invalid or incomplete specs
    are never returned with status='ready'.
    """
    checked = apply_missing_dimension_checks(spec.model_copy(deep=True))
    if checked.status == "ready":
        validation = validate_design_specification(checked)
        if not validation.valid:
            checked = validation.specification.model_copy(
                update={
                    "status": "invalid",
                    "clarification_questions": validation.errors,
                }
            )
        else:
            checked = validation.specification
    return DesignResponse.model_validate(checked.model_dump())


def _provider_error_response(exc: Exception, operation: str) -> JSONResponse:
    logger.warning("AI provider unavailable during %s: %s", operation, type(exc).__name__)
    err = ErrorResponse(
        error_code="AI_PROVIDER_UNAVAILABLE",
        message="Configured AI provider is unavailable or failed to respond.",
        details=[str(exc)],
    )
    return JSONResponse(status_code=status.HTTP_503_SERVICE_UNAVAILABLE, content=err.model_dump())


@router.post(
    "/generate/text",
    response_model=DesignResponse,
    responses={
        422: {"model": ErrorResponse},
        502: {"model": ErrorResponse},
        503: {"model": ErrorResponse},
        504: {"model": ErrorResponse},
    },
)
async def generate_from_text(
    request: TextGenerationRequest,
    interpreter: TextInterpreter = Depends(get_text_interpreter),
    repo: DesignRepository = Depends(get_design_repository),
) -> DesignResponse | JSONResponse:
    """
    Interpret a natural-language CAD prompt via Member 3's TextInterpreter,
    apply deterministic validation, and return the shared DesignResponse contract.
    """
    text_hash = _compute_request_hash({"prompt": request.prompt, "name": request.name})
    if request.design_id and request.operation_id:
        idempotent_resp = _check_persisted_idempotency(
            repo, request.design_id, request.operation_id, text_hash
        )
        if idempotent_resp is not None:
            return idempotent_resp

    try:
        if hasattr(interpreter, "ainterpret_text"):
            result = await interpreter.ainterpret_text(request.prompt)  # type: ignore[attr-defined]
        else:
            result = await asyncio.to_thread(interpreter.interpret_text, request.prompt)
    except _PROVIDER_EXCEPTIONS as exc:
        return _provider_error_response(exc, "/generate/text")
    except TimeoutError as exc:
        logger.warning("Upstream timeout during /generate/text: %s", type(exc).__name__)
        err = ErrorResponse(
            error_code="AI_PROVIDER_TIMEOUT",
            message="AI provider timed out while interpreting the prompt.",
            details=[],
        )
        return JSONResponse(status_code=status.HTTP_504_GATEWAY_TIMEOUT, content=err.model_dump())
    except ValueError as exc:
        logger.warning("Malformed AI output or invalid input during /generate/text: %s", exc)
        err = ErrorResponse(
            error_code="AI_INTERPRETATION_ERROR",
            message="AI response could not be validated against the shared CAD contract.",
            details=[str(exc)],
        )
        return JSONResponse(status_code=status.HTTP_502_BAD_GATEWAY, content=err.model_dump())

    final_resp = _finalize_spec_for_response(result.specification)
    resp_source = _classify_response_source(result.provider, is_mock=result.is_mock)
    prov_hdrs = {
        "X-Response-Source": resp_source,
        "X-Provider-Name": result.provider,
        "X-Model-Name": result.model,
    }
    if request.design_id and final_resp.status != "invalid":
        try:
            saved = repo.create_or_append_design(
                design_id=request.design_id,
                name=request.name,
                specification=DesignSpecification.model_validate(final_resp.model_dump()),
                original_prompt=request.prompt,
                source_type="text",
                provider_name=result.provider,
                model_name=result.model,
                operation_id=request.operation_id,
                cad_confirmed=False,
            )
            if request.operation_id:
                repo.save_idempotent_operation(
                    design_id=request.design_id,
                    operation_id=request.operation_id,
                    operation_type="generate_text",
                    revision_id=saved["revision"]["revision_id"],
                    response_payload=final_resp.model_dump(),
                    request_hash=text_hash,
                )
            return JSONResponse(
                status_code=status.HTTP_200_OK,
                content=final_resp.model_dump(),
                headers={
                    **prov_hdrs,
                    "X-Design-Id": saved["design"]["design_id"],
                    "X-Revision-Id": saved["revision"]["revision_id"],
                    "X-Design-Revision": str(saved["design"]["current_revision_number"]),
                    "X-Candidate-Revision": str(saved["revision"]["revision_number"]),
                    "X-Revision-Status": saved["revision"]["revision_status"],
                },
            )
        except RevisionConflictError as exc:
            err = ErrorResponse(error_code="STALE_DESIGN_REVISION", message=str(exc), details=[])
            return JSONResponse(status_code=status.HTTP_409_CONFLICT, content=err.model_dump())
        except DatabaseError:
            pass
    return JSONResponse(status_code=status.HTTP_200_OK, content=final_resp.model_dump(), headers=prov_hdrs)


@router.post(
    "/clarify",
    response_model=DesignResponse,
    responses={
        400: {"model": ErrorResponse},
        422: {"model": ErrorResponse},
        502: {"model": ErrorResponse},
        503: {"model": ErrorResponse},
    },
)
async def clarify_specification(
    request: ClarificationRequest,
    service: ClarificationService = Depends(get_clarification_service),
    repo: DesignRepository = Depends(get_design_repository),
) -> DesignResponse | JSONResponse:
    """
    Merge user clarification answers into an incomplete DesignSpecification while preserving
    existing context and re-running deterministic engineering validation.
    """
    clar_hash = _compute_request_hash(
        {
            "answers": request.answers,
            "expected_revision": request.expected_revision,
            "spec": request.specification.model_dump(mode="json"),
        }
    )
    persisted = _try_get_persisted_design(repo, request.design_id)
    if persisted is not None and request.design_id:
        if request.operation_id:
            idempotent_resp = _check_persisted_idempotency(
                repo, request.design_id, request.operation_id, clar_hash
            )
            if idempotent_resp is not None:
                return idempotent_resp
        current_rev = int(persisted["design"]["current_revision_number"])
        if request.expected_revision is not None and request.expected_revision != current_rev:
            err = ErrorResponse(
                error_code="STALE_DESIGN_REVISION",
                message=(
                    f"Design '{request.design_id}' is currently at revision {current_rev}; "
                    f"expected revision {request.expected_revision} is stale."
                ),
                details=[f"current_revision={current_rev}", f"expected_revision={request.expected_revision}"],
            )
            return JSONResponse(status_code=status.HTTP_409_CONFLICT, content=err.model_dump())
    else:
        conflict_resp = _check_revision_conflict(request.design_id, request.expected_revision)
        if conflict_resp is not None:
            return conflict_resp

    non_empty_pairs = [
        (k.strip(), v.strip())
        for k, v in request.answers.items()
        if isinstance(v, str) and v.strip()
    ]
    if not non_empty_pairs:
        err = ErrorResponse(
            error_code="INVALID_CLARIFICATION_ANSWERS",
            message="Clarification request must include at least one non-empty answer.",
            details=["Provide 'answers' mapping missing parameter names or 'answer' text."],
        )
        return JSONResponse(status_code=status.HTTP_400_BAD_REQUEST, content=err.model_dump())

    if len(non_empty_pairs) == 1 and non_empty_pairs[0][0].lower() in ("answer", "clarification", "reply"):
        combined_answer = non_empty_pairs[0][1]
    elif len(non_empty_pairs) == 1 and len(request.specification.missing_parameters) == 1 and non_empty_pairs[0][0] == request.specification.missing_parameters[0]:
        # E.g. {"thickness": "5 mm"} -> "thickness is 5 mm"
        combined_answer = f"{non_empty_pairs[0][0]} is {non_empty_pairs[0][1]}"
    else:
        combined_answer = ", ".join(
            f"{k} is {v}" if k.lower() not in ("answer", "clarification", "reply") else v
            for k, v in non_empty_pairs
        )

    original_prompt = (
        request.original_prompt.strip()
        if isinstance(request.original_prompt, str) and request.original_prompt.strip()
        else f"Model {request.specification.model_type} in {request.specification.units}"
    )

    try:
        updated_spec, _ = await asyncio.to_thread(
            service.apply_clarification,
            original_prompt,
            request.specification,
            combined_answer,
        )
    except _PROVIDER_EXCEPTIONS as exc:
        return _provider_error_response(exc, "/clarify")
    except ValueError as exc:
        err = ErrorResponse(
            error_code="CLARIFICATION_FAILED",
            message="Could not process clarification response safely.",
            details=[str(exc)],
        )
        return JSONResponse(status_code=status.HTTP_422_UNPROCESSABLE_CONTENT, content=err.model_dump())

    final_resp = _finalize_spec_for_response(updated_spec)
    logger.info(
        "endpoint=/clarify model_type=%s status=%s missing=%d",
        final_resp.model_type,
        final_resp.status,
        len(final_resp.missing_parameters),
    )
    if persisted is not None and request.design_id and final_resp.status != "invalid":
        try:
            saved = repo.create_or_append_design(
                design_id=request.design_id,
                specification=DesignSpecification.model_validate(final_resp.model_dump()),
                original_prompt=original_prompt,
                source_type="clarification",
                modification_instruction=combined_answer,
                provider_name="clarification_service",
                model_name="deterministic_or_ai",
                operation_id=request.operation_id,
                cad_confirmed=False,
                expected_base_revision=request.expected_revision,
            )
            if request.operation_id:
                repo.save_idempotent_operation(
                    design_id=request.design_id,
                    operation_id=request.operation_id,
                    operation_type="clarify",
                    revision_id=saved["revision"]["revision_id"],
                    response_payload=final_resp.model_dump(),
                    request_hash=clar_hash,
                )
            return JSONResponse(
                status_code=status.HTTP_200_OK,
                content=final_resp.model_dump(),
                headers={
                    "X-Design-Id": request.design_id,
                    "X-Revision-Id": str(saved["revision"]["revision_id"]),
                    "X-Design-Revision": str(saved["design"]["current_revision_number"]),
                    "X-Candidate-Revision": str(saved["revision"]["revision_number"]),
                    "X-Revision-Status": str(saved["revision"]["revision_status"]),
                },
            )
        except RevisionConflictError as exc:
            err = ErrorResponse(error_code="STALE_DESIGN_REVISION", message=str(exc), details=[])
            return JSONResponse(status_code=status.HTTP_409_CONFLICT, content=err.model_dump())
    elif request.design_id and final_resp.status != "invalid":
        with _REVISION_LOCK:
            committed_rev = _DESIGN_REVISIONS.get(request.design_id, 0)
        return JSONResponse(
            status_code=status.HTTP_200_OK,
            content=final_resp.model_dump(),
            headers={"X-Design-Id": request.design_id, "X-Design-Revision": str(committed_rev)},
        )
    return final_resp


@router.post(
    "/generate/image",
    response_model=DesignResponse,
    responses={
        400: {"model": ErrorResponse},
        413: {"model": ErrorResponse},
        415: {"model": ErrorResponse},
        422: {"model": ErrorResponse},
        503: {"model": ErrorResponse},
    },
)
async def generate_from_image(
    file: UploadFile = File(...),
    prompt: str | None = Form(default=None),
    vision_service: VisionService = Depends(get_vision_service),
) -> DesignResponse | JSONResponse:
    """
    Validate and preprocess an uploaded sketch image (.png/.jpg/.jpeg), detect visual features,
    and run vision-provider interpretation when supported without fabricating missing scale/thickness.
    """
    settings = get_settings()
    max_bytes = settings.max_upload_size_mb * 1024 * 1024

    try:
        filename = (file.filename or "sketch.png").strip()
        ext = Path(filename).suffix.lower()
        if ext and ext not in SUPPORTED_IMAGE_EXTENSIONS:
            err = ErrorResponse(
                error_code="UNSUPPORTED_MEDIA_TYPE",
                message=f"Unsupported sketch file extension '{ext}'. Allowed: PNG, JPG, JPEG.",
                details=[],
            )
            return JSONResponse(status_code=status.HTTP_415_UNSUPPORTED_MEDIA_TYPE, content=err.model_dump())

        raw_bytes = await file.read()
        if not raw_bytes:
            err = ErrorResponse(
                error_code="INVALID_IMAGE",
                message="Uploaded sketch file is empty.",
                details=[],
            )
            return JSONResponse(status_code=status.HTTP_400_BAD_REQUEST, content=err.model_dump())

        if len(raw_bytes) > max_bytes:
            err = ErrorResponse(
                error_code="PAYLOAD_TOO_LARGE",
                message=f"Uploaded sketch exceeds maximum size of {settings.max_upload_size_mb} MB.",
                details=[],
            )
            return JSONResponse(status_code=status.HTTP_413_CONTENT_TOO_LARGE, content=err.model_dump())

        vision_result = await asyncio.to_thread(vision_service.interpret_image, raw_bytes, prompt)
    except ImageValidationError as exc:
        msg = str(exc)
        status_code = (
            status.HTTP_415_UNSUPPORTED_MEDIA_TYPE
            if "Unsupported" in msg
            else status.HTTP_422_UNPROCESSABLE_CONTENT
        )
        err = ErrorResponse(
            error_code="INVALID_IMAGE",
            message="Uploaded sketch failed image validation.",
            details=[msg],
        )
        return JSONResponse(status_code=status_code, content=err.model_dump())
    except _PROVIDER_EXCEPTIONS as exc:
        return _provider_error_response(exc, "/generate/image")
    except ValueError as exc:
        logger.warning("Sketch interpretation failed contract validation: %s", exc)
        err = ErrorResponse(
            error_code="AI_INTERPRETATION_ERROR",
            message="Sketch interpretation output could not be mapped to a valid CAD specification.",
            details=[str(exc).splitlines()[0][:240]],
        )
        return JSONResponse(status_code=status.HTTP_502_BAD_GATEWAY, content=err.model_dump())
    finally:
        await file.close()

    if not vision_result.supports_vision or vision_result.specification is None:
        unsupported_spec = DesignSpecification(
            schema_version="1.0",
            status="unsupported",
            model_type="unsupported",
            units="mm",
            material="unspecified",
            missing_parameters=[],
            clarification_questions=[vision_result.message],
        )
        return JSONResponse(
            status_code=status.HTTP_200_OK,
            content=DesignResponse.model_validate(unsupported_spec.model_dump()).model_dump(),
            headers={
                "X-Response-Source": _classify_response_source(vision_result.provider),
                "X-Provider-Name": vision_result.provider,
                "X-Model-Name": vision_result.model,
            },
        )

    vis_resp = _finalize_spec_for_response(vision_result.specification)
    return JSONResponse(
        status_code=status.HTTP_200_OK,
        content=vis_resp.model_dump(),
        headers={
            "X-Response-Source": _classify_response_source(vision_result.provider),
            "X-Provider-Name": vision_result.provider,
            "X-Model-Name": vision_result.model,
        },
    )


@router.post(
    "/modify",
    response_model=DesignResponse,
    responses={
        409: {"model": ErrorResponse},
        422: {"model": ErrorResponse},
        502: {"model": ErrorResponse},
        503: {"model": ErrorResponse},
    },
)
async def modify_specification(
    request: ModificationRequest,
    service: ModificationService = Depends(get_modification_service),
    repo: DesignRepository = Depends(get_design_repository),
) -> DesignResponse | JSONResponse:
    """
    Apply explicit parameter edits to an existing DesignSpecification, preserve unchanged
    parameters, and validate deterministically before returning the updated design.
    """
    mod_hash = _compute_request_hash(
        {
            "instruction": request.instruction,
            "expected_revision": request.expected_revision,
            "spec": request.specification.model_dump(mode="json"),
        }
    )
    if request.design_id and request.operation_id:
        op_key = f"{request.design_id}:{request.operation_id}"
        with _REVISION_LOCK:
            if op_key in _EPHEMERAL_IDEMPOTENCY:
                stored_hash, cached_body, cached_hdrs = _EPHEMERAL_IDEMPOTENCY[op_key]
                if stored_hash and stored_hash != mod_hash:
                    err = ErrorResponse(
                        error_code="OPERATION_PAYLOAD_CONFLICT",
                        message=f"Operation ID '{request.operation_id}' was already used on design '{request.design_id}' with a different payload.",
                        details=[],
                    )
                    return JSONResponse(status_code=status.HTTP_409_CONFLICT, content=err.model_dump())
                return JSONResponse(status_code=status.HTTP_200_OK, content=cached_body, headers=cached_hdrs)

    persisted = _try_get_persisted_design(repo, request.design_id)
    if persisted is not None:
        if request.operation_id:
            idempotent_resp = _check_persisted_idempotency(
                repo, request.design_id, request.operation_id, mod_hash
            )
            if idempotent_resp is not None:
                return idempotent_resp
        current_rev = int(persisted["design"]["current_revision_number"])
        if request.expected_revision is not None and request.expected_revision != current_rev:
            err = ErrorResponse(
                error_code="STALE_DESIGN_REVISION",
                message=(
                    f"Design '{request.design_id}' is currently at revision {current_rev}; "
                    f"expected revision {request.expected_revision} is stale."
                ),
                details=[f"current_revision={current_rev}", f"expected_revision={request.expected_revision}"],
            )
            return JSONResponse(status_code=status.HTTP_409_CONFLICT, content=err.model_dump())
    else:
        conflict_resp = _check_revision_conflict(request.design_id, request.expected_revision)
        if conflict_resp is not None:
            return conflict_resp

    authoritative_spec = request.specification
    if (
        persisted is not None
        and persisted.get("current_revision") is not None
        and persisted["design"].get("current_revision_id")
        == persisted["current_revision"].get("revision_id")
    ):
        authoritative_spec = DesignSpecification.model_validate(
            persisted["current_revision"]["specification"]
        )

    try:
        updated_spec, _ = await asyncio.to_thread(
            service.apply_modification,
            authoritative_spec,
            request.instruction,
        )
    except _PROVIDER_EXCEPTIONS as exc:
        return _provider_error_response(exc, "/modify")
    except ValueError as exc:
        err = ErrorResponse(
            error_code="MODIFICATION_FAILED",
            message="Could not apply design modification safely.",
            details=[str(exc)],
        )
        return JSONResponse(status_code=status.HTTP_422_UNPROCESSABLE_CONTENT, content=err.model_dump())

    checked = apply_missing_dimension_checks(updated_spec.model_copy(deep=True), source_prompt=request.instruction)
    if checked.status == "invalid":
        err = ErrorResponse(
            error_code="ENGINEERING_VALIDATION_FAILED",
            message="Requested modification violates engineering constraints; original specification preserved.",
            details=checked.clarification_questions,
        )
        return JSONResponse(status_code=status.HTTP_422_UNPROCESSABLE_CONTENT, content=err.model_dump())

    if checked.status == "ready":
        validation = validate_design_specification(checked)
        if not validation.valid:
            err = ErrorResponse(
                error_code="ENGINEERING_VALIDATION_FAILED",
                message="Requested modification violates engineering constraints; original specification preserved.",
                details=validation.errors,
            )
            return JSONResponse(status_code=status.HTTP_422_UNPROCESSABLE_CONTENT, content=err.model_dump())
        checked = validation.specification

    final_resp = DesignResponse.model_validate(checked.model_dump())
    logger.info(
        "endpoint=/modify model_type=%s status=%s",
        final_resp.model_type,
        final_resp.status,
    )
    if persisted is not None and request.design_id:
        try:
            saved = repo.create_or_append_design(
                design_id=request.design_id,
                specification=DesignSpecification.model_validate(final_resp.model_dump()),
                original_prompt=persisted["design"]["original_prompt"],
                source_type="modification",
                modification_instruction=request.instruction,
                provider_name="modification_service",
                model_name="deterministic_or_ai",
                operation_id=request.operation_id,
                cad_confirmed=False,
                expected_base_revision=request.expected_revision,
            )
            if request.operation_id:
                repo.save_idempotent_operation(
                    design_id=request.design_id,
                    operation_id=request.operation_id,
                    operation_type="modify",
                    revision_id=saved["revision"]["revision_id"],
                    response_payload=final_resp.model_dump(),
                    request_hash=mod_hash,
                )
            return JSONResponse(
                status_code=status.HTTP_200_OK,
                content=final_resp.model_dump(),
                headers={
                    "X-Design-Id": request.design_id,
                    "X-Revision-Id": str(saved["revision"]["revision_id"]),
                    "X-Design-Revision": str(saved["design"]["current_revision_number"]),
                    "X-Candidate-Revision": str(saved["revision"]["revision_number"]),
                    "X-Revision-Status": str(saved["revision"]["revision_status"]),
                },
            )
        except RevisionConflictError as exc:
            err = ErrorResponse(error_code="STALE_DESIGN_REVISION", message=str(exc), details=[])
            return JSONResponse(status_code=status.HTTP_409_CONFLICT, content=err.model_dump())
    elif request.design_id:
        new_rev = _advance_revision(request.design_id, request.expected_revision)
        hdrs = {"X-Design-Id": request.design_id, "X-Design-Revision": str(new_rev)}
        if request.operation_id:
            with _REVISION_LOCK:
                _EPHEMERAL_IDEMPOTENCY[f"{request.design_id}:{request.operation_id}"] = (mod_hash, final_resp.model_dump(), hdrs)
        return JSONResponse(
            status_code=status.HTTP_200_OK,
            content=final_resp.model_dump(),
            headers=hdrs,
        )
    return final_resp
