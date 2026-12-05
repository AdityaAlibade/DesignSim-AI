"""Deterministic engineering calculation endpoint."""

import logging
from fastapi import APIRouter, status
from fastapi.responses import JSONResponse

from app.engineering.calculations import analyze_design
from app.engineering.validator import EngineeringValidationError
from app.schemas.requests import AnalysisRequest
from app.schemas.responses import AnalysisResponse, ErrorResponse

logger = logging.getLogger("designsim.api.analyze")

router = APIRouter(tags=["Engineering Analysis"])


@router.post(
    "/analyze",
    response_model=AnalysisResponse,
    responses={422: {"model": ErrorResponse}},
)
def analyze_specification(request: AnalysisRequest) -> AnalysisResponse | JSONResponse:
    """Validate design geometry and return deterministic area, volume, and mass estimates."""
    try:
        result = analyze_design(request.specification)
        logger.info(
            "endpoint=/analyze model_type=%s valid=true net_volume_mm3=%.2f material=%s density_known=%s",
            result.model_type,
            result.net_volume_mm3,
            result.material,
            result.material_density_kg_m3 is not None,
        )
        return result
    except EngineeringValidationError as exc:
        logger.warning(
            "endpoint=/analyze model_type=%s valid=false error_code=ENGINEERING_VALIDATION_FAILED",
            request.specification.model_type,
        )
        err = ErrorResponse(
            error_code="ENGINEERING_VALIDATION_FAILED",
            message="Design specification failed deterministic engineering validation.",
            details=exc.errors,
        )
        return JSONResponse(status_code=status.HTTP_422_UNPROCESSABLE_CONTENT, content=err.model_dump())
