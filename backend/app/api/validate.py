"""Deterministic CAD specification validation endpoint."""

from fastapi import APIRouter

from app.engineering.validator import validate_design_specification
from app.schemas.design import DesignSpecification
from app.schemas.responses import ValidationResponse

router = APIRouter(tags=["Validation"])


@router.post("/validate", response_model=ValidationResponse)
def validate_specification(specification: DesignSpecification) -> ValidationResponse:
    """Deterministically validate units, required dimensions, and geometric constraints."""
    return validate_design_specification(specification)
