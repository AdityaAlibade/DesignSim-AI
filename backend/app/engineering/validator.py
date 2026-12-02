"""Deterministic validation rules for CAD design specifications."""

from app.schemas.design import DesignSpecification, ValidationResponse

SUPPORTED_MODEL_TYPES = {"mounting_plate", "l_bracket", "circular_flange", "box"}


def validate_design_specification(spec: DesignSpecification) -> ValidationResponse:
    """Validate geometric and parametric constraints before sending to AutoCAD."""
    errors: list[str] = []
    warnings: list[str] = []

    if spec.schema_version != "1.0":
        errors.append(f"Unsupported schema_version '{spec.schema_version}'. Expected '1.0'.")

    if spec.model_type not in SUPPORTED_MODEL_TYPES:
        errors.append(
            f"Unsupported model_type '{spec.model_type}'. "
            f"Supported types: {', '.join(sorted(SUPPORTED_MODEL_TYPES))}."
        )

    p = spec.parameters
    for field_name in ("length", "width", "thickness"):
        val = getattr(p, field_name)
        if val is None:
            errors.append(f"Missing required parameter '{field_name}'.")
        elif val <= 0:
            errors.append(f"Parameter '{field_name}' must be greater than 0 (got {val}).")

    if p.hole_count is not None and p.hole_count < 0:
        errors.append(f"Parameter 'hole_count' cannot be negative (got {p.hole_count}).")

    if p.hole_diameter is not None and p.hole_diameter <= 0:
        errors.append(f"Parameter 'hole_diameter' must be greater than 0 (got {p.hole_diameter}).")

    if p.edge_offset is not None and p.edge_offset < 0:
        errors.append(f"Parameter 'edge_offset' cannot be negative (got {p.edge_offset}).")

    if (
        p.length is not None
        and p.width is not None
        and p.hole_diameter is not None
        and p.edge_offset is not None
        and (p.hole_count or 0) > 0
    ):
        required_span = p.hole_diameter + 2 * p.edge_offset
        if required_span >= min(p.length, p.width):
            errors.append(
                "Hole diameter plus 2 * edge_offset exceeds or touches the plate boundary."
            )

    if spec.status != "ready":
        warnings.append(f"Specification status is '{spec.status}', not 'ready'.")

    return ValidationResponse(
        valid=len(errors) == 0,
        errors=errors,
        warnings=warnings,
        specification=spec,
    )

