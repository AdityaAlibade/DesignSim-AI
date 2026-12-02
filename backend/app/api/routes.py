"""Day 1 REST API endpoints for DesignSim AI."""

from fastapi import APIRouter

from app.config import get_settings
from app.engineering.validator import validate_design_specification
from app.schemas.design import (
    DesignParameters,
    DesignSpecification,
    HealthResponse,
    TextGenerateRequest,
    ValidationResponse,
)

router = APIRouter()


@router.get("/health", response_model=HealthResponse, tags=["System"])
def health_check() -> HealthResponse:
    """Return service status and Gemini configuration readiness."""
    settings = get_settings()
    return HealthResponse(
        status="ok",
        service=settings.app_name,
        version=settings.app_version,
        gemini_configured=bool(settings.gemini_api_key),
        gemini_model_configured=bool(settings.gemini_model),
    )


@router.post("/generate/text", response_model=DesignSpecification, tags=["Generation"])
def generate_from_text(request: TextGenerateRequest) -> DesignSpecification:
    """Day 1 mock endpoint returning the baseline mounting plate JSON contract."""
    _ = request.prompt
    return DesignSpecification(
        schema_version="1.0",
        status="ready",
        model_type="mounting_plate",
        units="mm",
        parameters=DesignParameters(
            length=100,
            width=60,
            thickness=5,
            hole_diameter=8,
            hole_count=4,
            edge_offset=10,
        ),
        material="aluminium",
        missing_parameters=[],
        clarification_questions=[],
    )


@router.post("/validate", response_model=ValidationResponse, tags=["Validation"])
def validate_specification(specification: DesignSpecification) -> ValidationResponse:
    """Deterministically validate a DesignSpecification payload."""
    return validate_design_specification(specification)

