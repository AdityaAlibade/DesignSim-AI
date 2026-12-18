"""Design persistence, history search/filtering, revision lifecycle, CAD confirmation, and engineering reports."""

import logging
from typing import Any
from fastapi import APIRouter, Depends, Query, status
from fastapi.responses import JSONResponse

from app.db.database import DatabaseError
from app.db.repository import DesignRepository, ResourceNotFoundError, RevisionConflictError
from app.engineering.feature_validator import validate_feature_specification
from app.engineering.validator import EngineeringValidationError, validate_design_specification
from app.schemas.features import FeatureDesignSpecification
from app.schemas.requests import (
    DesignMetadataUpdateRequest,
    HistoryCreateRequest,
    ReportRequest,
    RevisionConfirmRequest,
    RevisionRestoreRequest,
)
from app.schemas.responses import ErrorResponse

logger = logging.getLogger("designsim.api.history")

router = APIRouter(tags=["History, Revisions & Reports"])


def get_design_repository() -> DesignRepository:
    """FastAPI dependency returning configured SQLite DesignRepository."""
    return DesignRepository()


def _error_json(status_code: int, error_code: str, message: str, details: list[str] | None = None) -> JSONResponse:
    err = ErrorResponse(error_code=error_code, message=message, details=details or [])
    return JSONResponse(status_code=status_code, content=err.model_dump())


@router.get("/history", response_model=None)
def list_design_history(
    q: str | None = Query(default=None, max_length=200),
    model_type: str | None = Query(default=None, max_length=64),
    source_type: str | None = Query(default=None, max_length=64),
    design_status: str | None = Query(default=None, alias="status", max_length=64),
    sort_by: str = Query(default="updated_at", pattern="^(updated_at|created_at)$"),
    sort_order: str = Query(default="desc", pattern="^(asc|desc)$"),
    limit: int = Query(default=25, ge=1, le=100),
    offset: int = Query(default=0, ge=0),
    repo: DesignRepository = Depends(get_design_repository),
) -> dict[str, Any] | JSONResponse:
    """Retrieve paginated persistent design history with optional search & filtering."""
    try:
        return repo.list_designs(
            query=q,
            model_type=model_type,
            source_type=source_type,
            status=design_status,
            sort_by=sort_by,
            sort_order=sort_order,
            limit=limit,
            offset=offset,
        )
    except DatabaseError as exc:
        return _error_json(status.HTTP_503_SERVICE_UNAVAILABLE, "DATABASE_UNAVAILABLE", str(exc))


@router.post(
    "/history",
    response_model=None,
    status_code=status.HTTP_201_CREATED,
    responses={
        409: {"model": ErrorResponse},
        422: {"model": ErrorResponse},
        503: {"model": ErrorResponse},
    },
)
def persist_design_history(
    request: HistoryCreateRequest,
    repo: DesignRepository = Depends(get_design_repository),
) -> JSONResponse:
    """
    Create or append a design record in SQLite after authoritative engineering validation.
    Only marks revision as committed when `cad_confirmed=True`.
    """
    if isinstance(request.specification, FeatureDesignSpecification):
        feat_val = validate_feature_specification(request.specification)
        if not feat_val.valid:
            return _error_json(
                status.HTTP_422_UNPROCESSABLE_CONTENT,
                "ENGINEERING_VALIDATION_FAILED",
                "Cannot persist invalid feature specification.",
                feat_val.errors,
            )
        validated_spec = feat_val.normalized_spec or request.specification
    else:
        validation = validate_design_specification(request.specification)
        if not validation.valid:
            return _error_json(
                status.HTTP_422_UNPROCESSABLE_CONTENT,
                "ENGINEERING_VALIDATION_FAILED",
                "Cannot persist invalid geometry specification.",
                validation.errors,
            )
        validated_spec = validation.specification

    try:
        result = repo.create_or_append_design(
            specification=validated_spec,
            original_prompt=request.original_prompt,
            source_type=request.source_type,
            design_id=request.design_id,
            name=request.name,
            description=request.description,
            modification_instruction=request.modification_instruction,
            provider_name=request.provider_name,
            model_name=request.model_name,
            operation_id=request.operation_id,
            cad_confirmed=request.cad_confirmed,
            cad_entity_id=request.cad_entity_id,
            cad_document_key=request.cad_document_key,
            expected_base_revision=request.expected_revision,
        )
        design_id = result["design"]["design_id"]
        rev_num = result["revision"]["revision_number"]
        return JSONResponse(
            status_code=status.HTTP_201_CREATED,
            content=result,
            headers={
                "X-Design-Id": str(design_id),
                "X-Revision-Id": str(result["revision"]["revision_id"]),
                "X-Design-Revision": str(rev_num),
                "X-Revision-Status": str(result["revision"]["revision_status"]),
            },
        )
    except RevisionConflictError as exc:
        return _error_json(
            status.HTTP_409_CONFLICT,
            "STALE_DESIGN_REVISION",
            str(exc),
            [f"current_revision={exc.current_revision}", f"expected_revision={exc.expected_revision}"],
        )
    except DatabaseError as exc:
        return _error_json(status.HTTP_503_SERVICE_UNAVAILABLE, "DATABASE_UNAVAILABLE", str(exc))


@router.get("/designs/{design_id}", response_model=None)
def get_design_detail(
    design_id: str,
    repo: DesignRepository = Depends(get_design_repository),
) -> dict[str, Any] | JSONResponse:
    """Retrieve design metadata, current committed snapshot, engineering analysis, and revision summaries."""
    try:
        return repo.get_design(design_id)
    except ResourceNotFoundError as exc:
        return _error_json(status.HTTP_404_NOT_FOUND, exc.error_code, str(exc))
    except DatabaseError as exc:
        return _error_json(status.HTTP_503_SERVICE_UNAVAILABLE, "DATABASE_UNAVAILABLE", str(exc))


@router.patch("/designs/{design_id}", response_model=None)
def update_design_metadata(
    design_id: str,
    request: DesignMetadataUpdateRequest,
    repo: DesignRepository = Depends(get_design_repository),
) -> dict[str, Any] | JSONResponse:
    """Update design name/description metadata without altering parameters or creating a revision."""
    try:
        return repo.update_design_metadata(design_id, name=request.name, description=request.description)
    except ResourceNotFoundError as exc:
        return _error_json(status.HTTP_404_NOT_FOUND, exc.error_code, str(exc))
    except DatabaseError as exc:
        return _error_json(status.HTTP_503_SERVICE_UNAVAILABLE, "DATABASE_UNAVAILABLE", str(exc))


@router.get("/designs/{design_id}/revisions", response_model=None)
def list_design_revisions(
    design_id: str,
    repo: DesignRepository = Depends(get_design_repository),
) -> dict[str, Any] | JSONResponse:
    """Retrieve all immutable revisions recorded for a design."""
    try:
        revisions = repo.list_revisions(design_id)
        return {"design_id": design_id, "revisions": revisions, "total": len(revisions)}
    except ResourceNotFoundError as exc:
        return _error_json(status.HTTP_404_NOT_FOUND, exc.error_code, str(exc))
    except DatabaseError as exc:
        return _error_json(status.HTTP_503_SERVICE_UNAVAILABLE, "DATABASE_UNAVAILABLE", str(exc))


@router.get("/designs/{design_id}/revisions/{revision_id}", response_model=None)
def get_design_revision(
    design_id: str,
    revision_id: str,
    repo: DesignRepository = Depends(get_design_repository),
) -> dict[str, Any] | JSONResponse:
    """Retrieve one exact historical revision belonging to the specified design."""
    try:
        return repo.get_revision(design_id, revision_id)
    except ResourceNotFoundError as exc:
        return _error_json(status.HTTP_404_NOT_FOUND, exc.error_code, str(exc))
    except DatabaseError as exc:
        return _error_json(status.HTTP_503_SERVICE_UNAVAILABLE, "DATABASE_UNAVAILABLE", str(exc))


@router.post("/designs/{design_id}/revisions/{revision_id}/restore", response_model=None)
def restore_design_revision(
    design_id: str,
    revision_id: str,
    request: RevisionRestoreRequest | None = None,
    repo: DesignRepository = Depends(get_design_repository),
) -> dict[str, Any] | JSONResponse:
    """
    Create a validated restoration candidate from an immutable historical revision (zero AI calls).
    Preserves all historical revisions and keeps current_revision_id unchanged until CAD confirmation.
    """
    req = request or RevisionRestoreRequest()
    try:
        return repo.prepare_restore_revision(
            design_id=design_id,
            target_revision_id=revision_id,
            expected_base_revision=req.expected_base_revision,
            operation_id=req.operation_id,
        )
    except ResourceNotFoundError as exc:
        return _error_json(status.HTTP_404_NOT_FOUND, exc.error_code, str(exc))
    except RevisionConflictError as exc:
        return _error_json(
            status.HTTP_409_CONFLICT,
            "STALE_DESIGN_REVISION",
            str(exc),
            [f"current_revision={exc.current_revision}", f"expected_revision={exc.expected_revision}"],
        )
    except EngineeringValidationError as exc:
        return _error_json(
            status.HTTP_422_UNPROCESSABLE_CONTENT,
            "ENGINEERING_VALIDATION_FAILED",
            "Historical revision failed current engineering validation.",
            exc.errors,
        )
    except DatabaseError as exc:
        return _error_json(status.HTTP_503_SERVICE_UNAVAILABLE, "DATABASE_UNAVAILABLE", str(exc))


@router.post("/designs/{design_id}/revisions/{revision_id}/confirm", response_model=None)
def confirm_design_revision(
    design_id: str,
    revision_id: str,
    request: RevisionConfirmRequest,
    repo: DesignRepository = Depends(get_design_repository),
) -> dict[str, Any] | JSONResponse:
    """
    Commit or fail a pending/validated CAD revision after plugin execution.
    Idempotent on identical repeat requests; preserves previous committed revision on CAD failure.
    """
    try:
        return repo.confirm_revision(
            design_id=design_id,
            revision_id=revision_id,
            succeeded=request.succeeded,
            expected_base_revision=request.expected_base_revision,
            operation_id=request.operation_id,
            cad_entity_id=request.cad_entity_id,
            cad_document_key=request.cad_document_key,
            measured_volume_mm3=request.measured_volume_mm3,
            error_code=request.error_code,
            error_message=request.error_message,
        )
    except ResourceNotFoundError as exc:
        return _error_json(status.HTTP_404_NOT_FOUND, exc.error_code, str(exc))
    except RevisionConflictError as exc:
        return _error_json(
            status.HTTP_409_CONFLICT,
            "STALE_DESIGN_REVISION",
            str(exc),
            [f"current_revision={exc.current_revision}", f"expected_revision={exc.expected_revision}"],
        )
    except DatabaseError as exc:
        return _error_json(status.HTTP_503_SERVICE_UNAVAILABLE, "DATABASE_UNAVAILABLE", str(exc))


@router.post("/report", response_model=None)
def create_engineering_report(
    request: ReportRequest,
    repo: DesignRepository = Depends(get_design_repository),
) -> dict[str, Any] | JSONResponse:
    """
    Generate a deterministic engineering report from either a stored design revision snapshot
    or a stateless DesignSpecification (compatible with Member 1's ApiClient.RequestReportAsync).
    """
    try:
        return repo.generate_and_store_report(
            specification=request.specification,
            design_id=request.design_id,
            revision_id=request.revision_id,
            report_format=request.format,
            include_history=request.include_history,
        )
    except ResourceNotFoundError as exc:
        return _error_json(status.HTTP_404_NOT_FOUND, exc.error_code, str(exc))
    except EngineeringValidationError as exc:
        return _error_json(
            status.HTTP_422_UNPROCESSABLE_CONTENT,
            "ENGINEERING_VALIDATION_FAILED",
            "Specification failed engineering validation; report not generated.",
            exc.errors,
        )
    except ValueError as exc:
        return _error_json(status.HTTP_422_UNPROCESSABLE_CONTENT, "INVALID_REPORT_REQUEST", str(exc))
    except DatabaseError as exc:
        return _error_json(status.HTTP_503_SERVICE_UNAVAILABLE, "DATABASE_UNAVAILABLE", str(exc))


@router.get("/reports/{report_id}", response_model=None)
def get_engineering_report(
    report_id: str,
    repo: DesignRepository = Depends(get_design_repository),
) -> dict[str, Any] | JSONResponse:
    """Retrieve a previously stored engineering report."""
    try:
        return repo.get_report(report_id)
    except ResourceNotFoundError as exc:
        return _error_json(status.HTTP_404_NOT_FOUND, exc.error_code, str(exc))
    except DatabaseError as exc:
        return _error_json(status.HTTP_503_SERVICE_UNAVAILABLE, "DATABASE_UNAVAILABLE", str(exc))
