"""Deterministic model-specific engineering geometry validation (zero LLM dependency)."""

import math
from app.engineering.materials import lookup_material
from app.engineering.unit_converter import normalize_specification_to_mm
from app.schemas.design import DesignSpecification
from app.schemas.responses import ValidationResponse

SUPPORTED_MODEL_TYPES = {
    "mounting_plate",
    "rectangular_plate",
    "square_plate",
    "circular_plate",
    "box",
    "cylinder",
    "hollow_cylinder",
    "l_bracket",
    "circular_flange",
}

MAX_DIMENSION_MM = 100_000.0
MAX_HOLE_COUNT = 64
GEOMETRY_TOLERANCE_MM = 1e-6
THIN_WALL_WARNING_MM = 0.5
HIGH_ASPECT_RATIO_THRESHOLD = 50.0
TIGHT_CLEARANCE_WARNING_MM = 1.5


class EngineeringValidationError(ValueError):
    """Raised when a design specification fails deterministic engineering checks."""

    def __init__(self, errors: list[str]) -> None:
        self.errors = errors
        super().__init__("; ".join(errors))


def _check_positive_finite_limit(value: float | None, name: str, errors: list[str]) -> None:
    if value is None:
        return
    if math.isnan(value) or math.isinf(value):
        errors.append(f"Parameter '{name}' must be finite.")
    elif value <= 0.0:
        errors.append(f"Parameter '{name}' must be greater than 0 (got {value}).")
    elif value > MAX_DIMENSION_MM:
        errors.append(
            f"Parameter '{name}' ({value} mm) exceeds safe modeling limit of {MAX_DIMENSION_MM} mm."
        )


def _check_alias_conflict(
    primary: float | int | None,
    alias: float | int | None,
    primary_name: str,
    alias_name: str,
    errors: list[str],
) -> None:
    if primary is not None and alias is not None:
        if abs(float(primary) - float(alias)) > GEOMETRY_TOLERANCE_MM:
            errors.append(
                f"Conflicting dimensions: {primary_name}={primary} conflicts with {alias_name}={alias}."
            )


def resolve_hole_centers(
    length: float,
    width: float,
    hole_count: int,
    edge_offset: float | None,
    hole_positions: list[dict[str, float]] | None,
    warnings: list[str] | None = None,
    hole_position: str | None = None,
) -> tuple[list[tuple[float, float]], list[str]]:
    """
    Resolve explicit or symmetric 4-corner hole centers without inventing arbitrary layouts.
    Precedence: explicit `hole_positions` takes precedence over symmetric `edge_offset`
    (with an informational warning if both are provided).
    """
    errors: list[str] = []
    if hole_count <= 0:
        return [], errors

    if hole_positions is not None:
        if edge_offset is not None and warnings is not None:
            warnings.append(
                "Both explicit 'hole_positions' and 'edge_offset' were provided; used explicit 'hole_positions'."
            )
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
            cx = float(pt["x"])
            cy = float(pt["y"])
            if math.isnan(cx) or math.isinf(cx) or math.isnan(cy) or math.isinf(cy):
                errors.append(f"hole_positions[{idx}] coordinates must be finite numbers.")
                return [], errors
            centers.append((cx, cy))
        return centers, errors

    if hole_count == 4:
        if edge_offset is None:
            errors.append(
                "Missing required hole placement: provide 'edge_offset' for symmetric 4-corner holes or explicit 'hole_positions'."
            )
            return [], errors
        if edge_offset <= 0.0:
            errors.append(f"Parameter 'edge_offset' must be greater than 0 for 4-corner placement (got {edge_offset}).")
            return [], errors
        if edge_offset >= min(length, width) / 2.0:
            errors.append(
                f"Edge offset ({edge_offset} mm) must be strictly less than half of minimum plate dimension ({min(length, width) / 2.0:.2f} mm)."
            )
            return [], errors
        return [
            (edge_offset, edge_offset),
            (length - edge_offset, edge_offset),
            (length - edge_offset, width - edge_offset),
            (edge_offset, width - edge_offset),
        ], errors

    if hole_count == 1:
        if hole_position and hole_position.strip().lower() == "center":
            return [(round(length / 2.0, 6), round(width / 2.0, 6))], errors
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
    """Validate units, required fields, physical bounds, hole geometry, and surface engineering warnings."""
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

    # 1. Model-specific validation
    if normalized.model_type == "cylinder":
        _check_alias_conflict(p.height, p.thickness, "height", "thickness", errors)
        if p.height is None:
            errors.append("Missing required parameter 'height'.")
        else:
            _check_positive_finite_limit(p.height, "height", errors)

        if p.radius is None and p.diameter is None:
            errors.append("Missing required parameter 'radius' (or 'diameter') for cylinder.")
        _check_positive_finite_limit(p.radius, "radius", errors)
        _check_positive_finite_limit(p.diameter, "diameter", errors)

        if (
            p.radius is not None
            and p.diameter is not None
            and p.radius > 0
            and p.diameter > 0
            and abs(p.diameter - 2.0 * p.radius) > 1e-4
        ):
            errors.append(
                f"Conflicting cylinder radius ({p.radius} mm) and diameter ({p.diameter} mm)."
            )

        if not errors and p.height is not None:
            dia = float(p.diameter if p.diameter is not None else 2.0 * float(p.radius or 0.0))
            if dia > 0 and max(p.height / dia, dia / p.height) > HIGH_ASPECT_RATIO_THRESHOLD:
                warnings.append(
                    f"High cylinder aspect ratio ({max(p.height / dia, dia / p.height):.1f}:1) detected."
                )

    elif normalized.model_type == "l_bracket":
        for field_name in ("length", "width", "height", "thickness"):
            val = getattr(p, field_name)
            if val is None:
                errors.append(f"Missing required parameter '{field_name}'.")
            else:
                _check_positive_finite_limit(val, field_name, errors)

        if (
            p.thickness is not None
            and p.thickness > 0
            and p.length is not None
            and p.thickness >= p.length - GEOMETRY_TOLERANCE_MM
        ):
            errors.append(
                f"Invalid L-bracket thickness ({p.thickness} mm): must be strictly smaller than length ({p.length} mm)."
            )
        if (
            p.thickness is not None
            and p.thickness > 0
            and p.height is not None
            and p.thickness >= p.height - GEOMETRY_TOLERANCE_MM
        ):
            errors.append(
                f"Invalid L-bracket thickness ({p.thickness} mm): must be strictly smaller than height ({p.height} mm)."
            )

        if not errors and p.thickness is not None and p.thickness < THIN_WALL_WARNING_MM:
            warnings.append(f"Thin L-bracket wall thickness ({p.thickness} mm) detected.")

    elif normalized.model_type == "circular_flange":
        _check_alias_conflict(p.outer_diameter, p.diameter, "outer_diameter", "diameter", errors)
        _check_alias_conflict(p.inner_diameter, p.bore_diameter, "inner_diameter", "bore_diameter", errors)
        _check_alias_conflict(p.thickness, p.height, "thickness", "height", errors)
        _check_alias_conflict(p.bolt_hole_count, p.hole_count, "bolt_hole_count", "hole_count", errors)
        _check_alias_conflict(p.bolt_hole_diameter, p.hole_diameter, "bolt_hole_diameter", "hole_diameter", errors)
        od = p.outer_diameter if p.outer_diameter is not None else p.diameter
        id_val = p.inner_diameter if p.inner_diameter is not None else p.bore_diameter
        thk = p.thickness if p.thickness is not None else p.height

        if od is None:
            errors.append("Missing required parameter 'outer_diameter'.")
        else:
            _check_positive_finite_limit(od, "outer_diameter", errors)

        if id_val is None:
            errors.append("Missing required parameter 'inner_diameter' (or 'bore_diameter').")
        else:
            _check_positive_finite_limit(id_val, "inner_diameter", errors)

        if thk is None:
            errors.append("Missing required parameter 'thickness'.")
        else:
            _check_positive_finite_limit(thk, "thickness", errors)

        if od is not None and id_val is not None and od > 0 and id_val > 0:
            if id_val >= od - GEOMETRY_TOLERANCE_MM:
                errors.append(
                    f"Flange inner diameter ({id_val} mm) must be strictly smaller than outer diameter ({od} mm)."
                )

        bolt_count = p.bolt_hole_count if p.bolt_hole_count is not None else p.hole_count
        bolt_dia = p.bolt_hole_diameter if p.bolt_hole_diameter is not None else p.hole_diameter
        pcd = p.bolt_circle_diameter

        if bolt_count is not None:
            if bolt_count < 0:
                errors.append(f"Parameter 'bolt_hole_count' cannot be negative (got {bolt_count}).")
            elif bolt_count > MAX_HOLE_COUNT:
                errors.append(
                    f"Bolt hole count ({bolt_count}) exceeds safe modeling limit of {MAX_HOLE_COUNT}."
                )
            elif bolt_count > 0:
                if bolt_dia is None:
                    errors.append("Missing required 'bolt_hole_diameter' when bolt holes > 0.")
                else:
                    _check_positive_finite_limit(bolt_dia, "bolt_hole_diameter", errors)

                if pcd is None:
                    errors.append("Missing required 'bolt_circle_diameter' when bolt holes > 0.")
                else:
                    _check_positive_finite_limit(pcd, "bolt_circle_diameter", errors)

                if (
                    od is not None
                    and id_val is not None
                    and bolt_dia is not None
                    and pcd is not None
                    and bolt_dia > 0
                    and pcd > 0
                ):
                    if pcd - bolt_dia <= id_val + GEOMETRY_TOLERANCE_MM:
                        errors.append("Bolt circle diameter is too small: bolt holes intersect inner bore.")
                    if pcd + bolt_dia >= od - GEOMETRY_TOLERANCE_MM:
                        errors.append("Bolt circle diameter is too large: bolt holes breach outer rim.")
                    if bolt_count > 1:
                        chord = pcd * math.sin(math.pi / bolt_count)
                        if chord <= bolt_dia + GEOMETRY_TOLERANCE_MM:
                            errors.append(
                                f"Adjacent flange bolt holes overlap (chord distance {chord:.2f} mm <= diameter {bolt_dia:.2f} mm)."
                            )

    elif normalized.model_type == "hollow_cylinder":
        _check_alias_conflict(p.height, p.thickness, "height", "thickness", errors)
        _check_alias_conflict(p.inner_diameter, p.bore_diameter, "inner_diameter", "bore_diameter", errors)
        od = p.outer_diameter
        id_val = p.inner_diameter if p.inner_diameter is not None else p.bore_diameter
        if od is None:
            errors.append("Missing required parameter 'outer_diameter'.")
        else:
            _check_positive_finite_limit(od, "outer_diameter", errors)
        if id_val is None:
            errors.append("Missing required parameter 'inner_diameter'.")
        else:
            _check_positive_finite_limit(id_val, "inner_diameter", errors)
        if p.height is None:
            errors.append("Missing required parameter 'height'.")
        else:
            _check_positive_finite_limit(p.height, "height", errors)
        if od is not None and id_val is not None and od > 0 and id_val > 0 and id_val >= od - GEOMETRY_TOLERANCE_MM:
            errors.append(
                f"Inner diameter ({id_val} mm) must be strictly smaller than outer diameter ({od} mm)."
            )

    elif normalized.model_type == "circular_plate":
        _check_alias_conflict(p.thickness, p.height, "thickness", "height", errors)
        _check_alias_conflict(p.outer_diameter, p.diameter, "outer_diameter", "diameter", errors)
        _check_alias_conflict(p.inner_diameter, p.bore_diameter, "inner_diameter", "bore_diameter", errors)
        if (
            p.radius is not None
            and p.diameter is not None
            and p.radius > 0
            and p.diameter > 0
            and abs(p.diameter - 2.0 * p.radius) > 1e-4
        ):
            errors.append(
                f"Conflicting circular plate radius ({p.radius} mm) and diameter ({p.diameter} mm)."
            )
        dia = p.diameter if p.diameter is not None else (
            p.outer_diameter if p.outer_diameter is not None else (2.0 * p.radius if p.radius is not None else None)
        )
        if dia is None:
            errors.append("Missing required parameter 'diameter' (or 'radius') for circular plate.")
        else:
            _check_positive_finite_limit(dia, "diameter", errors)
        if p.thickness is None:
            errors.append("Plate thickness is missing.")
        else:
            _check_positive_finite_limit(p.thickness, "thickness", errors)
        hole_dia = p.hole_diameter if p.hole_diameter is not None else (
            p.inner_diameter if p.inner_diameter is not None else p.bore_diameter
        )
        if hole_dia is not None:
            _check_positive_finite_limit(hole_dia, "hole_diameter", errors)
            if dia is not None and dia > 0 and hole_dia >= dia - GEOMETRY_TOLERANCE_MM:
                errors.append(
                    f"Hole diameter ({hole_dia} mm) must be strictly smaller than circular plate diameter ({dia} mm)."
                )

    elif normalized.model_type == "box":
        for field_name in ("length", "width"):
            val = getattr(p, field_name)
            if val is None:
                errors.append(f"Missing required parameter '{field_name}'.")
            else:
                _check_positive_finite_limit(val, field_name, errors)

        z_dim = p.height if p.height is not None else p.thickness
        if z_dim is None:
            errors.append("Missing required parameter 'height' (or 'thickness') for box.")
        else:
            _check_positive_finite_limit(p.height, "height", errors)
            _check_positive_finite_limit(p.thickness, "thickness", errors)

        if (
            p.height is not None
            and p.thickness is not None
            and abs(p.height - p.thickness) > GEOMETRY_TOLERANCE_MM
        ):
            errors.append(
                f"Conflicting box dimensions: height ({p.height} mm) conflicts with thickness ({p.thickness} mm)."
            )

        if (
            not errors
            and p.length is not None
            and p.width is not None
            and z_dim is not None
            and z_dim > 0
        ):
            if z_dim < THIN_WALL_WARNING_MM:
                warnings.append(f"Very thin box wall thickness ({z_dim} mm) detected.")
            aspect = max(p.length, p.width, z_dim) / min(p.length, p.width, z_dim)
            if aspect > HIGH_ASPECT_RATIO_THRESHOLD:
                warnings.append(f"Large box aspect ratio ({aspect:.1f}:1) detected.")

    else:
        # mounting_plate, rectangular_plate, square_plate
        _check_alias_conflict(p.thickness, p.height, "thickness", "height", errors)
        if normalized.model_type == "square_plate":
            _check_alias_conflict(p.length, p.width, "length", "width", errors)
            _check_alias_conflict(p.side, p.length, "side", "length", errors)
            _check_alias_conflict(p.side, p.width, "side", "width", errors)
            effective_l = p.length if p.length is not None else (p.width if p.width is not None else p.side)
            effective_w = p.width if p.width is not None else effective_l
            if effective_l is None:
                errors.append("Missing required parameter 'side' (or 'length').")
            else:
                _check_positive_finite_limit(effective_l, "length", errors)
                if p.length is None:
                    p.length = effective_l
                if p.width is None:
                    p.width = effective_w
            if p.thickness is None:
                errors.append("Plate thickness is missing.")
            else:
                _check_positive_finite_limit(p.thickness, "thickness", errors)
        else:
            for field_name in ("length", "width", "thickness"):
                val = getattr(p, field_name)
                if val is None:
                    errors.append(
                        "Plate thickness is missing." if field_name == "thickness"
                        else f"Missing required parameter '{field_name}'."
                    )
                else:
                    _check_positive_finite_limit(val, field_name, errors)

        if (
            not errors
            and p.length is not None
            and p.width is not None
            and p.thickness is not None
        ):
            if p.thickness < THIN_WALL_WARNING_MM:
                warnings.append(f"Very thin plate thickness ({p.thickness} mm) detected.")
            aspect = max(p.length, p.width) / p.thickness
            if aspect > HIGH_ASPECT_RATIO_THRESHOLD:
                warnings.append(f"Large plate aspect ratio ({aspect:.1f}:1) detected.")

    # 2. Mounting-plate / rectangular_plate / square_plate hole constraints
    is_rect_or_mounting = normalized.model_type in ("mounting_plate", "rectangular_plate", "square_plate")
    effective_hole_count = (
        p.hole_count
        if p.hole_count is not None
        else (len(p.hole_positions) if is_rect_or_mounting and p.hole_positions else None)
    )
    if effective_hole_count is not None:
        if effective_hole_count < 0:
            errors.append(f"Parameter 'hole_count' cannot be negative (got {effective_hole_count}).")
        elif effective_hole_count > MAX_HOLE_COUNT:
            errors.append(
                f"Parameter 'hole_count' ({effective_hole_count}) exceeds safe modeling limit of {MAX_HOLE_COUNT}."
            )

    if p.hole_diameter is not None:
        _check_positive_finite_limit(p.hole_diameter, "hole_diameter", errors)

    if p.edge_offset is not None and (math.isnan(p.edge_offset) or math.isinf(p.edge_offset) or p.edge_offset < 0):
        errors.append(f"Parameter 'edge_offset' cannot be negative (got {p.edge_offset}).")

    if (
        is_rect_or_mounting
        and p.hole_count == 0
        and p.hole_positions is not None
        and len(p.hole_positions) > 0
    ):
        errors.append(
            f"Conflicting hole parameters: hole_count=0 conflicts with {len(p.hole_positions)} explicit hole_positions."
        )

    if (
        is_rect_or_mounting
        and (
            (effective_hole_count or 0) > 0
            or (effective_hole_count is None and p.hole_diameter is not None)
        )
        and (effective_hole_count or 0) <= MAX_HOLE_COUNT
    ):
        if p.hole_diameter is None:
            errors.append("Missing required parameter 'hole_diameter' when hole_count > 0.")
        elif p.length is not None and p.width is not None and p.length > 0 and p.width > 0:
            if p.hole_diameter > 0:
                if p.hole_diameter >= p.width - GEOMETRY_TOLERANCE_MM:
                    errors.append(
                        f"Hole diameter ({p.hole_diameter} mm) exceeds or equals the plate width ({p.width} mm)."
                    )
                if p.hole_diameter >= p.length - GEOMETRY_TOLERANCE_MM:
                    errors.append(
                        f"Hole diameter ({p.hole_diameter} mm) exceeds or equals the plate length ({p.length} mm)."
                    )
            resolved_cnt = int(effective_hole_count or 1)
            centers, placement_errors = resolve_hole_centers(
                p.length,
                p.width,
                resolved_cnt,
                p.edge_offset,
                p.hole_positions,
                warnings=warnings,
                hole_position=p.hole_position,
            )
            errors.extend(placement_errors)

            if p.hole_diameter > 0 and centers:
                radius = p.hole_diameter / 2.0
                min_edge_clearance = float("inf")
                for idx, (cx, cy) in enumerate(centers):
                    c_left = cx - radius
                    c_right = p.length - (cx + radius)
                    c_bottom = cy - radius
                    c_top = p.width - (cy + radius)
                    local_min = min(c_left, c_right, c_bottom, c_top)
                    min_edge_clearance = min(min_edge_clearance, local_min)
                    if local_min <= GEOMETRY_TOLERANCE_MM:
                        msg = (
                            f"Hole {idx + 1} at ({cx:.2f}, {cy:.2f}) with radius {radius:.2f} mm "
                            f"exceeds or touches plate boundary ({p.length} x {p.width} mm)."
                        )
                        if msg not in errors:
                            errors.append(msg)

                if min_edge_clearance > GEOMETRY_TOLERANCE_MM and min_edge_clearance < TIGHT_CLEARANCE_WARNING_MM:
                    warnings.append(
                        f"Small remaining edge clearance ({min_edge_clearance:.2f} mm) between hole boundary and plate edge."
                    )

                for i in range(len(centers)):
                    for j in range(i + 1, len(centers)):
                        dist = math.hypot(centers[i][0] - centers[j][0], centers[i][1] - centers[j][1])
                        if dist <= GEOMETRY_TOLERANCE_MM:
                            errors.append(
                                f"Duplicate hole centre detected at ({centers[i][0]:.2f}, {centers[i][1]:.2f})."
                            )
                        elif dist <= (2.0 * radius) + GEOMETRY_TOLERANCE_MM:
                            errors.append(
                                f"Hole {i + 1} and Hole {j + 1} overlap or touch "
                                f"(center distance {dist:.2f} mm <= diameter {p.hole_diameter:.2f} mm)."
                            )

                remaining_area = (p.length * p.width) - (len(centers) * math.pi * radius * radius)
                if remaining_area <= GEOMETRY_TOLERANCE_MM:
                    errors.append("Removed hole area leaves no positive remaining solid cross-section.")

    # 3. Non-blocking material advisory warnings
    if not normalized.material or normalized.material.strip().lower() == "unspecified":
        warnings.append("Material is unspecified; nominal density and physical mass calculations are unavailable.")
    elif lookup_material(normalized.material) is None:
        warnings.append(
            f"Material '{normalized.material}' has no nominal reference density entry; mass estimation will be omitted."
        )

    if normalized.status != "ready":
        warnings.append(f"Specification status is '{normalized.status}', not 'ready'.")

    return ValidationResponse(
        valid=len(errors) == 0,
        errors=errors,
        warnings=warnings,
        specification=normalized,
    )
