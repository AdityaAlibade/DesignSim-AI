"""Deterministic engineering calculation endpoint."""

from fastapi import APIRouter, status
from fastapi.responses import JSONResponse

from app.engineering.calculations import analyze_design
from app.engineering.validator import EngineeringValidationError
from app.schemas.requests import AnalysisRequest
from app.schemas.responses import AnalysisResponse, ErrorResponse

router = APIRouter(tags=["Engineering Analysis"])


@router.post(
    "/analyze",
    response_model=AnalysisResponse,
    responses={422: {"model": ErrorResponse}},
)
def analyze_specification(request: AnalysisRequest) -> AnalysisResponse | JSONResponse:
    """Validate design geometry and return deterministic area, volume, and mass estimates."""
    try:
        return analyze_design(request.specification)
    except EngineeringValidationError as exc:
        err = ErrorResponse(
            error_code="ENGINEERING_VALIDATION_FAILED",
            message="Design specification failed deterministic engineering validation.",
            details=exc.errors,
        )
        return JSONResponse(status_code=status.HTTP_422_UNPROCESSABLE_CONTENT, content=err.model_dump())
