"""Deterministic engineering validation for schema_version=2.0 FeatureDesignSpecification."""

from __future__ import annotations

from dataclasses import dataclass, field
import math
from typing import Any

from app.engineering.dependency_validator import (
    DEFAULT_LIMITS,
    FeatureResourceLimits,
    ParameterResolutionError,
    resolve_numeric_value,
    validate_feature_dependencies,
)
from app.engineering.materials import lookup_material
from app.engineering.unit_converter import UNIT_TO_MM_FACTOR as UNIT_TO_MM
from app.engineering.validator import GEOMETRY_TOLERANCE_MM, MAX_DIMENSION_MM


class GeometryLimits:
    MIN_DIMENSION_MM = 0.0
    MAX_DIMENSION_MM = MAX_DIMENSION_MM
    TOLERANCE_MM = GEOMETRY_TOLERANCE_MM
from app.schemas.features import ALLOWLISTED_FEATURE_TYPES, FeatureDefinition, FeatureDesignSpecification

LINEAR_PARAM_KEYS: frozenset[str] = frozenset(
    {
        "length",
        "width",
        "height",
        "thickness",
        "radius",
        "diameter",
        "across_flats",
        "circumradius",
        "inner_radius",
        "outer_radius",
        "inner_diameter",
        "outer_diameter",
        "bottom_radius",
        "top_radius",
        "wall_thickness",
        "distance",
        "depth",
        "edge_offset",
        "corner_radius",
        "spacing",
        "spacing_x",
        "spacing_y",
        "slot_width",
        "slot_length",
        "head_height",
        "shaft_length",
        "shaft_diameter",
        "hole_diameter",
    }
)


@dataclass
class FeatureValidationResult:
    valid: bool
    errors: list[str] = field(default_factory=list)
    warnings: list[str] = field(default_factory=list)
    execution_order: list[str] = field(default_factory=list)
    normalized_spec: FeatureDesignSpecification | None = None
    resolved_features: dict[str, dict[str, Any]] = field(default_factory=dict)


def _scale_vector(raw_vec: Any, scale: float, label: str, named: dict[str, float]) -> list[float]:
    if not isinstance(raw_vec, list) or len(raw_vec) not in (2, 3):
        raise ValueError(f"'{label}' must be a 2D or 3D numeric vector.")
    return [resolve_numeric_value(raw_vec[i], named, field_label=f"{label}[{i}]") * scale for i in range(len(raw_vec))]


def _positive_dim(val: float, label: str, errors: list[str]) -> bool:
    if val <= GeometryLimits.MIN_DIMENSION_MM:
        errors.append(f"{label} must be positive (got {val}).")
        return False
    if val > GeometryLimits.MAX_DIMENSION_MM:
        errors.append(f"{label} exceeds maximum limit {GeometryLimits.MAX_DIMENSION_MM} mm (got {val}).")
        return False
    return True


def _validate_operation_parameters(
    feat: FeatureDefinition,
    named: dict[str, float],
    scale: float,
    limits: FeatureResourceLimits,
    errors: list[str],
    warnings: list[str],
    resolved_out: dict[str, Any],
) -> None:
    ft = feat.type
    p = feat.parameters
    res: dict[str, Any] = {}

    def need_scalar(key: str, *, scale_linear: bool = True, positive: bool = True) -> float | None:
        if key not in p:
            errors.append(f"Feature '{feat.id}' ({ft}) is missing required parameter '{key}'.")
            return None
        try:
            v = resolve_numeric_value(p[key], named, field_label=f"{feat.id}.{key}")
        except ParameterResolutionError as exc:
            errors.append(str(exc))
            return None
        if scale_linear:
            v *= scale
        if positive and not _positive_dim(v, f"{feat.id}.{key}", errors):
            return None
        res[key] = v
        return v

    def opt_scalar(key: str, default: float | None = None, *, scale_linear: bool = True, positive: bool = False) -> float | None:
        if key not in p or p[key] is None:
            return default
        try:
            v = resolve_numeric_value(p[key], named, field_label=f"{feat.id}.{key}")
        except ParameterResolutionError as exc:
            errors.append(str(exc))
            return None
        if scale_linear:
            v *= scale
        if positive and not _positive_dim(v, f"{feat.id}.{key}", errors):
            return None
        res[key] = v
        return v

    try:
        if "origin" in p and p["origin"] is not None:
            res["origin"] = _scale_vector(p["origin"], scale, f"{feat.id}.origin", named)
        if "center" in p and p["center"] is not None:
            res["center"] = _scale_vector(p["center"], scale, f"{feat.id}.center", named)
        if "direction" in p and p["direction"] is not None:
            vec = _scale_vector(p["direction"], 1.0, f"{feat.id}.direction", named)
            if math.sqrt(sum(c * c for c in vec)) <= 1e-9:
                errors.append(f"Feature '{feat.id}' direction vector cannot be zero.")
            res["direction"] = vec
    except (ParameterResolutionError, ValueError) as exc:
        errors.append(str(exc))

    if ft == "rectangle_profile":
        need_scalar("length")
        need_scalar("width")
    elif ft == "circle_profile":
        has_r = "radius" in p and p["radius"] is not None
        has_d = "diameter" in p and p["diameter"] is not None
        if not has_r and not has_d:
            errors.append(f"Feature '{feat.id}' (circle_profile) requires 'radius' or 'diameter'.")
        else:
            r = opt_scalar("radius", positive=True)
            d = opt_scalar("diameter", positive=True)
            if r is not None and d is not None and abs(2.0 * r - d) > 1e-4:
                errors.append(f"Feature '{feat.id}' has conflicting radius ({r}) and diameter ({d}).")
            res["radius"] = r if r is not None else (d / 2.0 if d is not None else 0.0)
    elif ft == "polygon_profile":
        sc = opt_scalar("side_count", scale_linear=False, positive=False)
        if sc is None:
            sc = opt_scalar("sides", scale_linear=False, positive=False)
        if sc is None or not sc.is_integer() or int(sc) < 3 or int(sc) > limits.max_polygon_vertices:
            errors.append(f"Feature '{feat.id}' side_count/sides must be an integer in [3, {limits.max_polygon_vertices}].")
        else:
            res["side_count"] = int(sc)
        af = opt_scalar("across_flats", positive=True)
        cr = opt_scalar("circumradius", positive=True)
        if af is None and cr is None:
            errors.append(f"Feature '{feat.id}' (polygon_profile) requires 'across_flats' or 'circumradius'.")
        elif af is not None and cr is not None and res.get("side_count", 6) == 6:
            expected_cr = af / math.sqrt(3.0)
            if abs(expected_cr - cr) > 1e-3:
                errors.append(f"Feature '{feat.id}' has conflicting hexagon across_flats ({af}) and circumradius ({cr}).")
        if af is not None and res.get("side_count", 6) % 2 == 0:
            n_sides = res.get("side_count", 6)
            res["circumradius"] = af / (2.0 * math.cos(math.pi / n_sides))
            res["across_flats"] = af
        elif cr is not None:
            res["circumradius"] = cr
        res["rotation"] = opt_scalar("rotation", 0.0, scale_linear=False, positive=False)
    elif ft == "explicit_polygon_profile":
        pts = p.get("points")
        if not isinstance(pts, list) or len(pts) < 3 or len(pts) > limits.max_polygon_vertices:
            errors.append(f"Feature '{feat.id}' points must contain [3, {limits.max_polygon_vertices}] vertices.")
        else:
            scaled_pts: list[list[float]] = []
            try:
                for i, pt in enumerate(pts):
                    scaled_pts.append(_scale_vector(pt, scale, f"{feat.id}.points[{i}]", named))
                # Check zero-length consecutive edges & non-zero shoelace area
                area2 = 0.0
                for i in range(len(scaled_pts)):
                    x1, y1 = scaled_pts[i][0], scaled_pts[i][1]
                    x2, y2 = scaled_pts[(i + 1) % len(scaled_pts)][0], scaled_pts[(i + 1) % len(scaled_pts)][1]
                    if math.hypot(x2 - x1, y2 - y1) <= GeometryLimits.MIN_DIMENSION_MM:
                        errors.append(f"Feature '{feat.id}' contains a zero-length edge at vertex {i}.")
                    area2 += x1 * y2 - x2 * y1
                if abs(area2) * 0.5 <= GeometryLimits.MIN_DIMENSION_MM ** 2:
                    errors.append(f"Feature '{feat.id}' polygon is collinear / degenerate (zero area).")
                res["points"] = scaled_pts
            except (ParameterResolutionError, ValueError) as exc:
                errors.append(str(exc))
    elif ft == "rounded_rectangle_profile":
        l = need_scalar("length")
        w = need_scalar("width")
        r = need_scalar("corner_radius")
        if l is not None and w is not None and r is not None and r * 2.0 > min(l, w) + 1e-6:
            errors.append(f"Feature '{feat.id}' corner_radius ({r}) exceeds half minimum side.")
    elif ft == "slot_profile":
        l = need_scalar("length")
        w = need_scalar("width")
        if l is not None and w is not None and l < w:
            errors.append(f"Feature '{feat.id}' slot length ({l}) must be >= slot width ({w}).")
        res["slot_kind"] = str(p.get("slot_kind", "rounded_end"))
    elif ft == "extrude":
        need_scalar("distance")
        res.setdefault("direction", [0.0, 0.0, 1.0])
    elif ft == "revolve":
        angle = need_scalar("angle", scale_linear=False)
        if angle is not None and (angle <= 0.0 or angle > 360.0):
            errors.append(f"Feature '{feat.id}' revolve angle must be in (0, 360] degrees.")
        if "axis_origin" not in p or "axis_direction" not in p:
            errors.append(f"Feature '{feat.id}' revolve requires 'axis_origin' and 'axis_direction'.")
        else:
            try:
                res["axis_origin"] = _scale_vector(p["axis_origin"], scale, f"{feat.id}.axis_origin", named)
                adir = _scale_vector(p["axis_direction"], 1.0, f"{feat.id}.axis_direction", named)
                if math.sqrt(sum(c * c for c in adir)) <= 1e-9:
                    errors.append(f"Feature '{feat.id}' revolve axis_direction cannot be zero.")
                res["axis_direction"] = adir
            except (ParameterResolutionError, ValueError) as exc:
                errors.append(str(exc))
    elif ft == "box_solid":
        need_scalar("length")
        need_scalar("width")
        need_scalar("height")
    elif ft == "cylinder_solid":
        need_scalar("height")
        origin_or_center = p.get("origin") if "origin" in p else p.get("center")
        if origin_or_center is not None:
            try:
                res["origin"] = _scale_vector(origin_or_center, scale, f"{feat.id}.origin", named)
            except (ParameterResolutionError, ValueError) as exc:
                errors.append(str(exc))
        has_r = "radius" in p and p["radius"] is not None
        has_d = "diameter" in p and p["diameter"] is not None
        if not has_r and not has_d:
            errors.append(f"Feature '{feat.id}' (cylinder_solid) requires 'radius' or 'diameter'.")
        else:
            r = opt_scalar("radius", positive=True)
            d = opt_scalar("diameter", positive=True)
            if r is not None and d is not None and abs(2.0 * r - d) > 1e-4:
                errors.append(f"Feature '{feat.id}' has conflicting radius ({r}) and diameter ({d}).")
            res["radius"] = r if r is not None else (d / 2.0 if d is not None else 0.0)
    elif ft == "cone_solid":
        need_scalar("bottom_radius", positive=True)
        tr = opt_scalar("top_radius", 0.0, positive=False)
        if tr is not None and tr < 0.0:
            errors.append(f"Feature '{feat.id}' top_radius cannot be negative.")
        need_scalar("height")
    elif ft == "sphere_solid":
        need_scalar("radius")
    elif ft == "hollow_box":
        l = need_scalar("length")
        w = need_scalar("width")
        h = need_scalar("height")
        wt = need_scalar("wall_thickness")
        open_top = bool(p.get("open_top", p.get("top_open", True)))
        res["open_top"] = open_top
        if l is not None and w is not None and wt is not None and wt * 2.0 >= min(l, w):
            errors.append(f"Feature '{feat.id}' wall_thickness ({wt}) leaves no interior cavity across L/W.")
        if h is not None and wt is not None and wt >= (h if open_top else h / 2.0):
            errors.append(f"Feature '{feat.id}' wall_thickness ({wt}) exceeds cavity height ({h}).")
    elif ft == "hole":
        d = need_scalar("diameter")
        if "center" not in p:
            errors.append(f"Feature '{feat.id}' (hole) requires explicit 'center'.")
        if not bool(p.get("through_all", True)):
            need_scalar("depth")
        res["through_all"] = bool(p.get("through_all", True))
    elif ft == "hole_pattern":
        d = need_scalar("diameter")
        layout = str(p.get("layout", "four_corners")).strip().lower()
        res["layout"] = layout
        res["through_all"] = bool(p.get("through_all", True))
        if layout == "four_corners":
            need_scalar("edge_offset")
        elif layout == "explicit_centers":
            centers = p.get("centers")
            if not isinstance(centers, list) or not centers:
                errors.append(f"Feature '{feat.id}' explicit_centers requires non-empty 'centers'.")
            elif len(centers) > limits.max_pattern_instances:
                errors.append(f"Feature '{feat.id}' center count {len(centers)} exceeds limit ({limits.max_pattern_instances}).")
            else:
                try:
                    c_list = [_scale_vector(c, scale, f"{feat.id}.centers[{i}]", named) for i, c in enumerate(centers)]
                    res["centers"] = c_list
                    if d is not None:
                        for i in range(len(c_list)):
                            for j in range(i + 1, len(c_list)):
                                if math.hypot(c_list[i][0] - c_list[j][0], c_list[i][1] - c_list[j][1]) < d - 1e-6:
                                    errors.append(f"Feature '{feat.id}' holes {i} and {j} overlap.")
                except (ParameterResolutionError, ValueError) as exc:
                    errors.append(str(exc))
    elif ft == "rectangular_cutout":
        if "origin" not in p:
            errors.append(f"Feature '{feat.id}' (rectangular_cutout) requires 'origin'.")
        need_scalar("width")
        need_scalar("height")
        res["through_all"] = bool(p.get("through_all", True))
    elif ft == "slot":
        if "origin" not in p and "center" not in p:
            errors.append(f"Feature '{feat.id}' (slot) requires 'origin' or 'center'.")
        sl = need_scalar("length")
        sw = need_scalar("width")
        if sl is not None and sw is not None and sl < sw:
            errors.append(f"Feature '{feat.id}' slot length ({sl}) must be >= width ({sw}).")
        res["slot_kind"] = str(p.get("slot_kind", "rounded_end"))
        res["through_all"] = bool(p.get("through_all", True))
    elif ft == "linear_pattern":
        cnt = opt_scalar("count", scale_linear=False, positive=False)
        if cnt is None or not cnt.is_integer() or int(cnt) < 1 or int(cnt) > limits.max_pattern_instances:
            errors.append(f"Feature '{feat.id}' linear pattern count must be an integer in [1, {limits.max_pattern_instances}].")
        else:
            res["count"] = int(cnt)
        need_scalar("spacing")
        if "direction" not in p:
            errors.append(f"Feature '{feat.id}' linear_pattern requires 'direction'.")
    elif ft == "rectangular_pattern":
        cx = opt_scalar("count_x", scale_linear=False, positive=False)
        cy = opt_scalar("count_y", scale_linear=False, positive=False)
        if cx is None or cy is None or not cx.is_integer() or not cy.is_integer() or cx < 1 or cy < 1:
            errors.append(f"Feature '{feat.id}' rectangular_pattern count_x/count_y must be positive integers.")
        elif int(cx) * int(cy) > limits.max_pattern_instances:
            errors.append(f"Feature '{feat.id}' grid instances {int(cx) * int(cy)} exceeds limit ({limits.max_pattern_instances}).")
        else:
            res["count_x"] = int(cx)
            res["count_y"] = int(cy)
        need_scalar("spacing_x")
        need_scalar("spacing_y")
    elif ft == "circular_pattern":
        ic = opt_scalar("instance_count", scale_linear=False, positive=False)
        if ic is None or not ic.is_integer() or int(ic) < 2 or int(ic) > limits.max_pattern_instances:
            errors.append(f"Feature '{feat.id}' instance_count must be an integer in [2, {limits.max_pattern_instances}].")
        else:
            res["instance_count"] = int(ic)
        need_scalar("radius")
        span = opt_scalar("angular_span", 360.0, scale_linear=False, positive=True)
        if span is not None and span > 360.0:
            errors.append(f"Feature '{feat.id}' angular_span cannot exceed 360 degrees.")
        res["start_angle"] = opt_scalar("start_angle", 0.0, scale_linear=False, positive=False)
    elif ft in ("chamfer", "fillet"):
        key = "distance" if ft == "chamfer" else "radius"
        need_scalar(key)
        sel = str(p.get("edge_selector", "")).strip()
        allowed_selectors = {"all_top_edges", "all_bottom_edges", "outer_perimeter_edges", "all_edges"}
        if sel not in allowed_selectors:
            errors.append(
                f"Feature '{feat.id}' ({ft}) requires a validated semantic edge_selector in {sorted(allowed_selectors)} "
                "(raw AI edge indices are disallowed)."
            )
        else:
            res["edge_selector"] = sel
        warnings.append(f"Feature '{feat.id}' ({ft}) topology feasibility requires native kernel confirmation.")

    resolved_out[feat.id] = res


def _check_planar_panel_clearances(
    spec: FeatureDesignSpecification,
    resolved: dict[str, dict[str, Any]],
    errors: list[str],
) -> None:
    """Check deterministic 2D panel/cylinder/hexagon boundary & overlap rules."""
    rects = [f for f in spec.features if f.type == "rectangle_profile"]
    cyls = [f for f in spec.features if f.type == "cylinder_solid"]
    circs = [f for f in spec.features if f.type == "circle_profile"]
    polys = [f for f in spec.features if f.type == "polygon_profile"]

    if len(rects) == 0 and (len(cyls) == 1 or len(circs) == 1 or len(polys) == 1):
        # Validate radial containment inside base cylinder/circle or polygon inradius
        base_f = cyls[0] if len(cyls) == 1 else (circs[0] if len(circs) == 1 else polys[0])
        br = resolved.get(base_f.id, {})
        bc = br.get("center") or br.get("origin") or [0.0, 0.0]
        if base_f.type in ("cylinder_solid", "circle_profile"):
            outer_r = br.get("radius") or 0.0
            bound_label = f"cylinder/circle diameter {2.0 * outer_r:g} mm"
        else:
            n_sides = br.get("side_count", 6)
            cr = br.get("circumradius", 0.0)
            outer_r = (br["across_flats"] / 2.0) if "across_flats" in br else (cr * math.cos(math.pi / max(3, n_sides)))
            bound_label = f"polygon across-flats {2.0 * outer_r:g} mm"
        if outer_r > 0:
            for f in spec.features:
                if f.type == "hole":
                    r = resolved.get(f.id, {})
                    if "center" in r and "diameter" in r:
                        hx, hy = r["center"][0], r["center"][1]
                        hrad = r["diameter"] / 2.0
                        if math.hypot(hx - bc[0], hy - bc[1]) + hrad > outer_r + 1e-6:
                            errors.append(
                                f"Feature '{f.id}' hole D={r['diameter']:g} mm exceeds or equals {bound_label} bounds."
                            )
        return

    if len(rects) != 1:
        return
    rect = resolved.get(rects[0].id, {})
    bx, by = (rect.get("origin") or [0.0, 0.0])[0], (rect.get("origin") or [0.0, 0.0])[1]
    bl, bw = rect.get("length"), rect.get("width")
    if bl is None or bw is None:
        return

    cut_boxes: list[tuple[str, float, float, float, float]] = []
    cut_circles: list[tuple[str, float, float, float]] = []

    for f in spec.features:
        r = resolved.get(f.id, {})
        if f.type == "hole" and "center" in r and "diameter" in r:
            cx, cy = r["center"][0], r["center"][1]
            rad = r["diameter"] / 2.0
            if cx - rad < bx - 1e-6 or cx + rad > bx + bl + 1e-6 or cy - rad < by - 1e-6 or cy + rad > by + bw + 1e-6:
                errors.append(f"Feature '{f.id}' hole at ({cx}, {cy}) D={r['diameter']} extends outside plate bounds.")
            cut_circles.append((f.id, cx, cy, rad))
        elif f.type == "hole_pattern":
            d = r.get("diameter")
            if d is None:
                continue
            rad = d / 2.0
            if r.get("layout") == "four_corners" and "edge_offset" in r:
                eo = r["edge_offset"]
                if eo - rad < -1e-6 or eo * 2.0 + d > min(bl, bw) + 1e-6:
                    errors.append(f"Feature '{f.id}' four_corners edge_offset={eo} with D={d} violates plate clearances.")
                for cx, cy in ((bx + eo, by + eo), (bx + bl - eo, by + eo), (bx + bl - eo, by + bw - eo), (bx + eo, by + bw - eo)):
                    cut_circles.append((f.id, cx, cy, rad))
            elif r.get("layout") == "explicit_centers":
                for c in r.get("centers", []):
                    cx, cy = c[0], c[1]
                    if cx - rad < bx - 1e-6 or cx + rad > bx + bl + 1e-6 or cy - rad < by - 1e-6 or cy + rad > by + bw + 1e-6:
                        errors.append(f"Feature '{f.id}' hole ({cx}, {cy}) extends outside plate bounds.")
                    cut_circles.append((f.id, cx, cy, rad))
        elif f.type == "rectangular_cutout" and "origin" in r and "width" in r and "height" in r:
            ox, oy = r["origin"][0], r["origin"][1]
            cw, ch = r["width"], r["height"]
            if ox < bx - 1e-6 or ox + cw > bx + bl + 1e-6 or oy < by - 1e-6 or oy + ch > by + bw + 1e-6:
                errors.append(f"Feature '{f.id}' rectangular_cutout extends beyond panel boundary.")
            cut_boxes.append((f.id, ox, oy, ox + cw, oy + ch))
        elif f.type == "slot" and "origin" in r and "length" in r and "width" in r:
            ox, oy = r["origin"][0], r["origin"][1]
            sl, sw = r["length"], r["width"]
            if ox < bx - 1e-6 or ox + sl > bx + bl + 1e-6 or oy < by - 1e-6 or oy + sw > by + bw + 1e-6:
                errors.append(f"Feature '{f.id}' slot extends beyond panel boundary.")
            cut_boxes.append((f.id, ox, oy, ox + sl, oy + sw))

    # Pairwise circle-circle overlap
    for i in range(len(cut_circles)):
        id1, x1, y1, r1 = cut_circles[i]
        for j in range(i + 1, len(cut_circles)):
            id2, x2, y2, r2 = cut_circles[j]
            if id1 != id2 and math.hypot(x1 - x2, y1 - y2) < (r1 + r2) - 1e-6:
                errors.append(f"Features '{id1}' and '{id2}' circular holes overlap.")

    # Pairwise cutout/slot overlap
    for i in range(len(cut_boxes)):
        id1, ax1, ay1, ax2, ay2 = cut_boxes[i]
        for j in range(i + 1, len(cut_boxes)):
            id2, bx1, by1, bx2, by2 = cut_boxes[j]
            if ax1 < bx2 - 1e-6 and ax2 > bx1 + 1e-6 and ay1 < by2 - 1e-6 and ay2 > by1 + 1e-6:
                errors.append(f"Features '{id1}' and '{id2}' rectangular cutouts overlap.")


def validate_feature_specification(
    spec: FeatureDesignSpecification,
    *,
    limits: FeatureResourceLimits = DEFAULT_LIMITS,
) -> FeatureValidationResult:
    """Execute 10-stage deterministic validation on a schema_version=2.0 FeatureDesignSpecification."""
    errors: list[str] = []
    warnings: list[str] = list(spec.warnings)

    if spec.schema_version != "2.0" or spec.representation != "feature_graph":
        return FeatureValidationResult(valid=False, errors=["Unsupported feature representation or schema version."])

    if spec.status in ("needs_clarification", "invalid", "unsupported", "error"):
        return FeatureValidationResult(
            valid=False,
            errors=list(spec.validation_errors) or [f"Specification status is '{spec.status}' and cannot be executed."],
            warnings=warnings,
        )

    scale = UNIT_TO_MM.get(spec.units)
    if scale is None:
        return FeatureValidationResult(valid=False, errors=[f"Unsupported unit '{spec.units}'."])

    # Stage 4: Single-pass canonical mm normalization of global parameters & literal linear fields
    norm = spec.model_copy(deep=True)
    norm.units = "mm"
    scaled_globals: dict[str, float] = {}
    for k, v in norm.parameters.items():
        if math.isnan(v) or math.isinf(v):
            errors.append(f"Parameter '{k}' must be finite.")
        else:
            factor = scale if (k in LINEAR_PARAM_KEYS or not k.endswith("_count")) else 1.0
            scaled_globals[k] = round(v * factor, 9)
    norm.parameters = scaled_globals

    if scale != 1.0:
        for feat in norm.features:
            for k, v in list(feat.parameters.items()):
                if isinstance(v, (int, float)) and not isinstance(v, bool) and k in LINEAR_PARAM_KEYS:
                    feat.parameters[k] = round(float(v) * scale, 9)
                elif isinstance(v, list) and k in ("origin", "center", "axis_origin", "points", "centers"):
                    feat.parameters[k] = _scale_vector_in_place(v, scale)

    # Check material honesty
    if lookup_material(norm.material) is None:
        warnings.append(f"Material '{norm.material}' has no nominal reference density; mass will be unavailable.")

    # Stage 5 & 6: Feature IDs, Dependency Graph & Complexity Limits
    dep = validate_feature_dependencies(norm, limits=limits)
    errors.extend(dep.errors)

    # Stage 7-9: Operation-specific parameters & deterministic limits (already normalized -> scale=1.0)
    resolved: dict[str, dict[str, Any]] = {}
    for feat in norm.features:
        if feat.type not in ALLOWLISTED_FEATURE_TYPES:
            errors.append(f"Unsupported feature operation '{feat.type}'.")
            continue
        _validate_operation_parameters(feat, norm.parameters, 1.0, limits, errors, warnings, resolved)

    # Stage 8b: Planar cutout / hole boundary clearances
    _check_planar_panel_clearances(norm, resolved, errors)

    if errors:
        norm.status = "invalid"
        norm.validation_errors = list(errors)
    else:
        norm.status = "ready"
        norm.validation_errors = []
    norm.warnings = warnings

    return FeatureValidationResult(
        valid=(len(errors) == 0),
        errors=errors,
        warnings=warnings,
        execution_order=dep.execution_order,
        normalized_spec=norm,
        resolved_features=resolved,
    )


def _scale_vector_in_place(raw: list[Any], scale: float) -> list[Any]:
    out: list[Any] = []
    for item in raw:
        if isinstance(item, list):
            out.append(_scale_vector_in_place(item, scale))
        elif isinstance(item, (int, float)) and not isinstance(item, bool):
            out.append(round(float(item) * scale, 9))
        else:
            out.append(item)
    return out
