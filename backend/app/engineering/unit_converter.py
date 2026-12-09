"""Deterministic linear unit normalization (canonical internal unit: mm)."""

from app.schemas.design import DesignParameters, DesignSpecification

UNIT_TO_MM_FACTOR: dict[str, float] = {
    "mm": 1.0,
    "cm": 10.0,
    "m": 1000.0,
    "in": 25.4,
    "inch": 25.4,
}

LINEAR_DIMENSION_FIELDS = (
    "length",
    "width",
    "side",
    "thickness",
    "height",
    "radius",
    "diameter",
    "hole_diameter",
    "edge_offset",
    "outer_diameter",
    "inner_diameter",
    "bore_diameter",
    "bolt_hole_diameter",
    "bolt_circle_diameter",
)


def get_scale_factor_to_mm(unit: str) -> float:
    """Return multiplier converting `unit` to millimetres, rejecting unknown units."""
    key = unit.strip().lower()
    if key not in UNIT_TO_MM_FACTOR:
        supported = ", ".join(sorted(UNIT_TO_MM_FACTOR))
        raise ValueError(f"Unsupported unit '{unit}'. Supported units: {supported}.")
    return UNIT_TO_MM_FACTOR[key]


def convert_to_mm(value: float, unit: str) -> float:
    """Convert a scalar linear dimension from `unit` into millimetres."""
    factor = get_scale_factor_to_mm(unit)
    return round(float(value) * factor, 6)


def normalize_specification_to_mm(
    specification: DesignSpecification,
) -> tuple[DesignSpecification, bool]:
    """
    Convert specification dimensions to millimetres if not already in 'mm'.
    Prevents double conversion when units are already 'mm'.
    Returns (normalized_spec, was_converted).
    """
    factor = get_scale_factor_to_mm(specification.units)
    if factor == 1.0 and specification.units == "mm":
        return specification.model_copy(deep=True), False

    params_dict = specification.parameters.model_dump()
    for field_name in LINEAR_DIMENSION_FIELDS:
        val = params_dict.get(field_name)
        if isinstance(val, (int, float)) and not isinstance(val, bool):
            params_dict[field_name] = round(float(val) * factor, 6)

    hole_positions = params_dict.get("hole_positions")
    if isinstance(hole_positions, list):
        params_dict["hole_positions"] = [
            {
                "x": round(float(pt["x"]) * factor, 6),
                "y": round(float(pt["y"]) * factor, 6),
            }
            for pt in hole_positions
            if isinstance(pt, dict) and "x" in pt and "y" in pt
        ]

    normalized = specification.model_copy(deep=True)
    normalized.parameters = DesignParameters.model_validate(params_dict)
    normalized.units = "mm"
    return normalized, True
