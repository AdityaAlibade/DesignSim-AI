"""Missing-dimension and invalid-dimension checks for CAD specifications."""

import math
from app.schemas.design import DesignSpecification

REQUIRED_PARAMETERS_BY_MODEL: dict[str, tuple[str, ...]] = {
    "mounting_plate": ("length", "width", "thickness"),
    "rectangular_plate": ("length", "width", "thickness"),
    "box": ("length", "width", "thickness"),
    "l_bracket": ("length", "width", "thickness"),
    "circular_flange": ("thickness",),
    "cylinder": ("height",),
}

POSITIVE_DIMENSION_FIELDS = (
    "length",
    "width",
    "thickness",
    "height",
    "hole_diameter",
    "radius",
    "diameter",
    "outer_diameter",
    "bore_diameter",
)


def detect_invalid_parameters(spec: DesignSpecification) -> list[str]:
    """Identify supplied numeric dimensions that are <= 0, NaN, or infinite."""
    params = spec.parameters.model_dump()
    invalid: list[str] = []

    for field in POSITIVE_DIMENSION_FIELDS:
        val = params.get(field)
        if isinstance(val, (int, float)) and not isinstance(val, bool):
            if math.isnan(val) or math.isinf(val) or val <= 0:
                invalid.append(field)

    hole_count = params.get("hole_count")
    if isinstance(hole_count, (int, float)) and not isinstance(hole_count, bool):
        if hole_count < 0:
            invalid.append("hole_count")

    edge_offset = params.get("edge_offset")
    if isinstance(edge_offset, (int, float)) and not isinstance(edge_offset, bool):
        if math.isnan(edge_offset) or math.isinf(edge_offset) or edge_offset < 0:
            invalid.append("edge_offset")

    return invalid


def detect_missing_parameters(spec: DesignSpecification) -> list[str]:
    """Return required parameter keys that are None for the specification's model_type."""
    required = list(REQUIRED_PARAMETERS_BY_MODEL.get(spec.model_type, ()))
    params_dict = spec.parameters.model_dump()

    if spec.model_type == "cylinder":
        if params_dict.get("radius") is None and params_dict.get("diameter") is None:
            required.append("radius")

    if spec.model_type == "mounting_plate":
        hole_count = params_dict.get("hole_count")
        hole_diameter = params_dict.get("hole_diameter")
        if (hole_count is not None and hole_count > 0) or hole_diameter is not None:
            if "hole_count" not in required:
                required.append("hole_count")
            if "hole_diameter" not in required:
                required.append("hole_diameter")
            if params_dict.get("hole_positions") is None and "edge_offset" not in required:
                required.append("edge_offset")

    return [field for field in required if params_dict.get(field) is None]


def build_clarification_questions(missing_parameters: list[str], units: str) -> list[str]:
    """Generate concise, specific clarification questions for missing dimensions."""
    questions: list[str] = []
    for param in missing_parameters:
        if param == "edge_offset":
            questions.append(
                f"What is the hole placement / edge offset from the plate edges (in {units})?"
            )
        elif param == "hole_count":
            questions.append("How many holes are required?")
        else:
            questions.append(f"What should be the {param.replace('_', ' ')} (in {units})?")
    return questions


def apply_missing_dimension_checks(spec: DesignSpecification) -> DesignSpecification:
    """Apply deterministic invalid, unsupported, and missing-dimension status checks."""
    if spec.model_type == "unsupported":
        spec.status = "unsupported"
        return spec

    invalid = detect_invalid_parameters(spec)
    if invalid:
        spec.status = "invalid"
        spec.clarification_questions = [
            f"Invalid value for '{field}': dimensions must be strictly positive."
            for field in invalid
        ]
        return spec

    missing = detect_missing_parameters(spec)
    if missing:
        spec.status = "needs_clarification"
        spec.missing_parameters = sorted(set(spec.missing_parameters) | set(missing))
        if not spec.clarification_questions:
            spec.clarification_questions = build_clarification_questions(
                spec.missing_parameters, spec.units
            )
    elif spec.missing_parameters:
        spec.status = "needs_clarification"
        if not spec.clarification_questions:
            spec.clarification_questions = build_clarification_questions(
                spec.missing_parameters, spec.units
            )

    return spec
