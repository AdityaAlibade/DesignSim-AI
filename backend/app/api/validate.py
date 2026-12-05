"""Deterministic CAD specification validation endpoint."""

import logging
from fastapi import APIRouter

from app.engineering.validator import validate_design_specification
from app.schemas.design import DesignSpecification
from app.schemas.responses import ValidationResponse

logger = logging.getLogger("designsim.api.validate")

router = APIRouter(tags=["Validation"])


@router.post("/validate", response_model=ValidationResponse)
def validate_specification(specification: DesignSpecification) -> ValidationResponse:
    """Deterministically validate units, required dimensions, and geometric constraints."""
    result = validate_design_specification(specification)
    logger.info(
        "endpoint=/validate model_type=%s valid=%s errors=%d warnings=%d",
        result.specification.model_type,
        result.valid,
        len(result.errors),
        len(result.warnings),
    )
    return result
