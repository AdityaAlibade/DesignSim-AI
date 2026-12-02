"""Missing-dimension detection and clarification question builder."""

from app.schemas.design import DesignSpecification

REQUIRED_PARAMETERS_BY_MODEL: dict[str, tuple[str, ...]] = {
    "mounting_plate": ("length", "width", "thickness"),
    "box": ("length", "width", "thickness"),
    "l_bracket": ("length", "width", "thickness"),
    "circular_flange": ("thickness",),
}


def detect_missing_parameters(spec: DesignSpecification) -> list[str]:
    """Return required parameter keys that are None for the specification's model_type."""
    required = REQUIRED_PARAMETERS_BY_MODEL.get(spec.model_type, ())
    params_dict = spec.parameters.model_dump()
    return [field for field in required if params_dict.get(field) is None]


def build_clarification_questions(missing_parameters: list[str], units: str) -> list[str]:
    """Generate human-readable clarification questions for missing dimensions."""
    return [
        f"What is the {param.replace('_', ' ')} (in {units})?"
        for param in missing_parameters
    ]


def apply_missing_dimension_checks(spec: DesignSpecification) -> DesignSpecification:
    """Ensure missing dimensions mark status as needs_clarification without inventing values."""
    if spec.model_type == "unsupported":
        spec.status = "unsupported"
        return spec

    missing = detect_missing_parameters(spec)
    if missing:
        spec.status = "needs_clarification"
        spec.missing_parameters = sorted(set(spec.missing_parameters) | set(missing))
        if not spec.clarification_questions:
            spec.clarification_questions = build_clarification_questions(
                spec.missing_parameters, spec.units
            )
    return spec

