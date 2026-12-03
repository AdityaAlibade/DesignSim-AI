"""Deterministic model-specific engineering geometry validation."""

import math
from app.engineering.unit_converter import normalize_specification_to_mm
from app.schemas.design import DesignSpecification
from app.schemas.responses import ValidationResponse

SUPPORTED_MODEL_TYPES = {
    "mounting_plate",
    "rectangular_plate",
    "box",
    "cylinder",
    "l_bracket",
    "circular_flange",
}


class EngineeringValidationError(ValueError):
    """Raised when a design specification fails deterministic engineering checks."""

    def __init__(self, errors: list[str]) -> None:
        self.errors = errors
        super().__init__("; ".join(errors))


def resolve_hole_centers(
    length: float,
    width: float,
    hole_count: int,
    edge_offset: float | None,
    hole_positions: list[dict[str, float]] | None,
) -> tuple[list[tuple[float, float]], list[str]]:
    """
    Resolve explicit or symmetric 4-corner hole centers without inventing arbitrary layouts.
    For symmetric 4-corner mounting plates, edge_offset is the distance from each hole center
    to its two adjacent plate edges.
    """
    errors: list[str] = []
    if hole_count <= 0:
        return [], errors

    if hole_positions is not None:
        if len(hole_positions) != hole_count:
            errors.append(
                f"Expected {hole_count} hole_positions entries, got {len(hole_positions)}."
            )
            return [], errors

        centers: list[tuple[float, float]] = []
        for idx, pt in enumerate(hole_positions):
            if "x" not in pt or "y" not in pt:
                errors.append(f"hole_positions[{idx}] must include 'x' and 'y' coordinates.")
                return [], errors
            centers.append((float(pt["x"]), float(pt["y"])))
        return centers, errors

    if hole_count == 4:
        if edge_offset is None:
            errors.append(
                "Missing required hole placement: provide 'edge_offset' for symmetric 4-corner holes or explicit 'hole_positions'."
            )
            return [], errors
        return [
            (edge_offset, edge_offset),
            (length - edge_offset, edge_offset),
            (length - edge_offset, width - edge_offset),
            (edge_offset, width - edge_offset),
        ], errors

    if hole_count == 1:
        # A centered single hole requires explicit hole_positions or edge_offset convention.
        if edge_offset is not None:
            errors.append(
                "Ambiguous placement for single hole with edge_offset; provide explicit 'hole_positions' [{\"x\": ..., \"y\": ...}]."
            )
        else:
            errors.append(
                "Missing hole placement for single hole; provide explicit 'hole_positions'."
            )
        return [], errors

    errors.append(
        f"Unsupported hole_count={hole_count} without explicit 'hole_positions'. "
        "Automatic symmetric placement is defined only for 4-corner mounting plates."
    )
    return [], errors


def validate_design_specification(spec: DesignSpecification) -> ValidationResponse:
    """Validate units, required fields, geometric feasibility, hole boundaries, and overlaps."""
    errors: list[str] = []
    warnings: list[str] = []

    try:
        normalized, converted = normalize_specification_to_mm(spec)
    except ValueError as exc:
        errors.append(str(exc))
        return ValidationResponse(valid=False, errors=errors, warnings=warnings, specification=spec)

    if converted:
        warnings.append(f"Normalized units from '{spec.units}' to 'mm'.")

    if normalized.schema_version != "1.0":
        errors.append(f"Unsupported schema_version '{normalized.schema_version}'. Expected '1.0'.")

    if normalized.model_type == "unsupported":
        errors.append("Requested geometry is unsupported for CAD generation.")
        return ValidationResponse(
            valid=False, errors=errors, warnings=warnings, specification=normalized
        )

    if normalized.model_type not in SUPPORTED_MODEL_TYPES:
        errors.append(
            f"Unsupported model_type '{normalized.model_type}'. "
            f"Supported types: {', '.join(sorted(SUPPORTED_MODEL_TYPES))}."
        )
        return ValidationResponse(
            valid=False, errors=errors, warnings=warnings, specification=normalized
        )

    p = normalized.parameters

    if normalized.model_type == "cylinder":
        if p.height is None:
            errors.append("Missing required parameter 'height'.")
        elif p.height <= 0:
            errors.append(f"Parameter 'height' must be greater than 0 (got {p.height}).")

        if p.radius is None and p.diameter is None:
            errors.append("Missing required parameter 'radius' (or 'diameter') for cylinder.")
        if p.radius is not None and p.radius <= 0:
            errors.append(f"Parameter 'radius' must be greater than 0 (got {p.radius}).")
        if p.diameter is not None and p.diameter <= 0:
            errors.append(f"Parameter 'diameter' must be greater than 0 (got {p.diameter}).")
        if p.radius is not None and p.diameter is not None:
            if abs(p.diameter - 2.0 * p.radius) > 1e-4:
                errors.append(
                    f"Conflicting cylinder radius ({p.radius} mm) and diameter ({p.diameter} mm)."
                )
    elif normalized.model_type == "circular_flange":
        if p.thickness is None:
            errors.append("Missing required parameter 'thickness'.")
        elif p.thickness <= 0:
            errors.append(f"Parameter 'thickness' must be greater than 0 (got {p.thickness}).")
    else:
        # mounting_plate, rectangular_plate, box, l_bracket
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

    if normalized.model_type == "mounting_plate" and (p.hole_count or 0) > 0:
        if p.hole_diameter is None:
            errors.append("Missing required parameter 'hole_diameter' when hole_count > 0.")
        elif p.length is not None and p.width is not None and p.length > 0 and p.width > 0:
            centers, placement_errors = resolve_hole_centers(
                p.length,
                p.width,
                int(p.hole_count or 0),
                p.edge_offset,
                p.hole_positions,
            )
            errors.extend(placement_errors)

            if p.hole_diameter > 0 and centers:
                radius = p.hole_diameter / 2.0
                for idx, (cx, cy) in enumerate(centers):
                    if (
                        cx - radius <= 0.0
                        or cx + radius >= p.length
                        or cy - radius <= 0.0
                        or cy + radius >= p.width
                    ):
                        errors.append(
                            f"Hole {idx + 1} at ({cx:.2f}, {cy:.2f}) with radius {radius:.2f} mm "
                            f"exceeds or touches plate boundary ({p.length} x {p.width} mm)."
                        )

                for i in range(len(centers)):
                    for j in range(i + 1, len(centers)):
                        dist = math.hypot(centers[i][0] - centers[j][0], centers[i][1] - centers[j][1])
                        if dist <= 2.0 * radius:
                            errors.append(
                                f"Hole {i + 1} and Hole {j + 1} overlap or touch "
                                f"(center distance {dist:.2f} mm <= diameter {p.hole_diameter:.2f} mm)."
                            )

    if normalized.status != "ready":
        warnings.append(f"Specification status is '{normalized.status}', not 'ready'.")

    return ValidationResponse(
        valid=len(errors) == 0,
        errors=errors,
        warnings=warnings,
        specification=normalized,
    )
