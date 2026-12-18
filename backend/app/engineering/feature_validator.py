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
        "head_diameter",
        "shaft_length",
        "shaft_diameter",
        "hole_diameter",
        "pitch",
        "nominal_diameter",
        "threaded_length",
        "thread_start_z",
        "length_below_head",
        "socket_across_flats",
        "socket_depth",
        "drive_across_flats",
        "drive_depth",
        "countersink_diameter",
        "module",
        "face_width",
        "bore_diameter",
        "base_length",
        "base_width",
        "base_thickness",
        "housing_width",
        "housing_depth",
        "housing_height",
        "bore_center_z_above_base",
        "mounting_hole_diameter",
        "bolt_across_flats",
        "bolt_head_height",
        "bolt_shaft_diameter",
        "bolt_length_below_head",
        "nut_across_flats",
        "nut_thickness",
        "nut_bore_diameter",
        "washer_outer_diameter",
        "washer_inner_diameter",
        "washer_thickness",
        "chamfer_distance",
        "fillet_radius",
    }
)

_NON_LINEAR_GLOBAL_KEYS: frozenset[str] = frozenset(
    {
        "tooth_count",
        "pressure_angle_deg",
        "included_angle_deg",
        "side_count",
        "profile_shift",
        "angle",
        "angle_deg",
        "count",
        "turns",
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
            if ft == "hole" and isinstance(p["direction"], str):
                res["direction"] = p["direction"]
            else:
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
        raw_face = str(p.get("open_face", "")).strip().lower()
        if raw_face:
            if raw_face not in ("top", "front_y", "none"):
                errors.append(f"Feature '{feat.id}' hollow_box open_face must be 'top', 'front_y', or 'none' (got '{raw_face}').")
            open_face = raw_face
            open_top = raw_face == "top"
        else:
            open_top = bool(p.get("open_top", p.get("top_open", True)))
            open_face = "top" if open_top else "none"
        res["open_face"] = open_face
        res["open_top"] = open_top
        if open_face == "front_y":
            if l is not None and wt is not None and wt * 2.0 >= l:
                errors.append(f"Feature '{feat.id}' wall_thickness ({wt}) leaves no interior cavity across width ({l}).")
            if h is not None and wt is not None and wt * 2.0 >= h:
                errors.append(f"Feature '{feat.id}' wall_thickness ({wt}) leaves no interior cavity across height ({h}).")
            if w is not None and wt is not None and wt >= w:
                errors.append(f"Feature '{feat.id}' wall_thickness ({wt}) exceeds depth ({w}).")
        else:
            if l is not None and w is not None and wt is not None and wt * 2.0 >= min(l, w):
                errors.append(f"Feature '{feat.id}' wall_thickness ({wt}) leaves no interior cavity across L/W.")
            if h is not None and wt is not None and wt >= (h if open_top else h / 2.0):
                errors.append(f"Feature '{feat.id}' wall_thickness ({wt}) exceeds cavity height ({h}).")
    elif ft == "hole":
        d = need_scalar("diameter")
        if "center" not in p:
            errors.append(f"Feature '{feat.id}' (hole) requires explicit 'center'.")
        raw_axis = p.get("direction", p.get("axis"))
        dir_axis = "z"
        if raw_axis is not None:
            if isinstance(raw_axis, str):
                tok = raw_axis.strip().lower().lstrip("+-")
                if tok in ("x", "y", "z"):
                    dir_axis = tok
                else:
                    errors.append(f"Feature '{feat.id}' (hole) unsupported direction '{raw_axis}'. Must be X, Y, or Z principal axis.")
            elif isinstance(raw_axis, list) and len(raw_axis) == 3:
                try:
                    vx, vy, vz = (resolve_numeric_value(c, named, field_label=f"{feat.id}.direction") for c in raw_axis)
                    nz = [i for i, v in enumerate((vx, vy, vz)) if abs(v) > 1e-6]
                    if len(nz) == 1:
                        dir_axis = ("x", "y", "z")[nz[0]]
                    else:
                        errors.append(f"Feature '{feat.id}' (hole) direction vector {raw_axis} must be aligned with a principal axis (X, Y, or Z).")
                except ParameterResolutionError as exc:
                    errors.append(str(exc))
            else:
                errors.append(f"Feature '{feat.id}' (hole) direction must be 'x'/'y'/'z' or a 3D principal unit vector.")
        res["direction_axis"] = dir_axis
        if not bool(p.get("through_all", True)):
            need_scalar("depth")
        res["through_all"] = bool(p.get("through_all", True))
    elif ft == "hole_pattern":
        d = need_scalar("diameter")
        default_layout = "explicit_centers" if "centers" in p else "four_corners"
        layout = str(p.get("layout", default_layout)).strip().lower()
        res["layout"] = layout
        res["through_all"] = bool(p.get("through_all", True))
        if layout not in ("four_corners", "circular", "explicit_centers"):
            errors.append(
                f"Feature '{feat.id}' hole_pattern unsupported layout '{layout}'. "
                "Supported layouts: four_corners, circular, explicit_centers."
            )
        elif layout == "four_corners":
            need_scalar("edge_offset")
        elif layout == "circular":
            cnt = opt_scalar("count", scale_linear=False, positive=False)
            if cnt is None or not cnt.is_integer() or int(cnt) < 2 or int(cnt) > limits.max_pattern_instances:
                errors.append(f"Feature '{feat.id}' circular hole_pattern count must be in [2, {limits.max_pattern_instances}].")
            else:
                res["count"] = int(cnt)
            bcd = opt_scalar("bolt_circle_diameter", positive=True)
            rad = opt_scalar("radius", positive=True)
            if bcd is None and rad is None:
                errors.append(f"Feature '{feat.id}' circular hole_pattern requires 'bolt_circle_diameter' or 'radius'.")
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
        cnt_int = int(cnt) if cnt is not None and cnt.is_integer() else None
        if cnt_int is None or cnt_int < 1 or cnt_int > limits.max_pattern_instances:
            errors.append(f"Feature '{feat.id}' linear pattern count must be an integer in [1, {limits.max_pattern_instances}].")
        else:
            res["count"] = cnt_int
        need_scalar("spacing", positive=(cnt_int is None or cnt_int > 1))
        direction = p.get("direction")
        if direction is None:
            errors.append(f"Feature '{feat.id}' linear_pattern requires 'direction'.")
        elif isinstance(direction, (list, tuple)) and len(direction) >= 2:
            try:
                dx_v, dy_v = float(direction[0]), float(direction[1])
                if math.hypot(dx_v, dy_v) <= 1e-9:
                    errors.append(f"Feature '{feat.id}' linear_pattern direction cannot be a zero vector.")
                else:
                    res["direction"] = [dx_v, dy_v] + ([float(direction[2])] if len(direction) > 2 else [])
            except (TypeError, ValueError):
                errors.append(f"Feature '{feat.id}' linear_pattern direction must be numeric.")
        else:
            errors.append(f"Feature '{feat.id}' linear_pattern direction must be a [dx, dy] vector.")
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
        need_scalar("spacing_x", positive=(cx is None or cx > 1))
        need_scalar("spacing_y", positive=(cy is None or cy > 1))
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
        allowed_selectors = {
            "all_top_edges",
            "all_bottom_edges",
            "outer_perimeter_edges",
            "all_edges",
            "top_outer_edges",
            "bottom_outer_edges",
            "top_bore_edges",
            "bottom_bore_edges",
            "circular_bore_edges",
            "fastener_head_top_edges",
            "shaft_tip_edges",
            "vertical_edges",
        }
        if sel not in allowed_selectors:
            errors.append(
                f"Feature '{feat.id}' ({ft}) requires a validated semantic edge_selector in {sorted(allowed_selectors)} "
                "(raw AI edge indices are disallowed)."
            )
        else:
            res["edge_selector"] = sel
        warnings.append(f"Feature '{feat.id}' ({ft}) topology feasibility requires native kernel confirmation.")
    elif ft == "involute_gear_profile":
        mod = need_scalar("module")
        zc = opt_scalar("tooth_count", scale_linear=False, positive=False)
        if zc is None or not zc.is_integer() or int(zc) < 6 or int(zc) > limits.max_gear_teeth:
            errors.append(f"Feature '{feat.id}' involute_gear_profile tooth_count must be an integer in [6, {limits.max_gear_teeth}].")
        else:
            res["tooth_count"] = int(zc)
        alpha = opt_scalar("pressure_angle_deg", 20.0, scale_linear=False, positive=True)
        if alpha is not None and (alpha < 10.0 or alpha > 35.0):
            errors.append(f"Feature '{feat.id}' gear pressure_angle_deg ({alpha}) must be in [10, 35] degrees.")
        if mod is not None and "tooth_count" in res and alpha is not None:
            z_int = res["tooth_count"]
            root_d = mod * (z_int - 2.5)
            if root_d <= 0.0:
                errors.append(f"Feature '{feat.id}' gear root diameter ({root_d:.3f} mm) is non-positive.")
            min_z = 2.0 / (math.sin(math.radians(alpha)) ** 2)
            if z_int < min_z:
                warnings.append(
                    f"Feature '{feat.id}' tooth_count={z_int} is below standard involute undercut limit ({min_z:.1f} teeth at {alpha:g} deg)."
                )
    elif ft == "helix_path":
        rad = need_scalar("radius")
        pitch = need_scalar("pitch")
        height = need_scalar("height")
        turns_opt = opt_scalar("turns", scale_linear=False, positive=True)
        handed = str(p.get("handedness", "right")).strip().lower()
        if handed not in ("right", "left"):
            errors.append(f"Feature '{feat.id}' helix_path handedness must be 'right' or 'left'.")
        res["handedness"] = handed
        if pitch is not None and height is not None:
            turns = height / pitch
            if turns > limits.max_thread_turns:
                errors.append(
                    f"Feature '{feat.id}' helix turns ({turns:.1f}) exceeds resource limit ({limits.max_thread_turns})."
                )
            if turns_opt is not None and abs(turns_opt - turns) > 1e-2:
                errors.append(
                    f"Feature '{feat.id}' conflicting helix turns={turns_opt} vs height/pitch={turns:.4f}."
                )
            res["turns"] = turns
        if rad is not None and pitch is not None and pitch >= rad * 4.0:
            warnings.append(f"Feature '{feat.id}' helix pitch ({pitch} mm) is steep relative to radius ({rad} mm).")
    elif ft == "sweep":
        sf = opt_scalar("scale_factor", 1.0, scale_linear=False, positive=True)
        res["scale_factor"] = sf if sf is not None else 1.0
        res["twist_deg"] = opt_scalar("twist_deg", 0.0, scale_linear=False, positive=False)
    elif ft in ("external_thread", "internal_thread"):
        nd = need_scalar("nominal_diameter")
        pitch = need_scalar("pitch")
        tlen = need_scalar("threaded_length")
        opt_scalar("thread_start_z", 0.0, positive=False)
        handed = str(p.get("handedness", "right")).strip().lower()
        detail = str(p.get("detail_level", "simplified")).strip().lower()
        if handed not in ("right", "left"):
            errors.append(f"Feature '{feat.id}' ({ft}) handedness must be 'right' or 'left'.")
        if detail not in ("simplified", "detailed"):
            errors.append(f"Feature '{feat.id}' ({ft}) detail_level must be 'simplified' or 'detailed'.")
        res["handedness"] = handed
        res["detail_level"] = detail
        if nd is not None and pitch is not None:
            if pitch >= nd * 0.45:
                errors.append(f"Feature '{feat.id}' ({ft}) pitch ({pitch} mm) is too large relative to nominal_diameter ({nd} mm).")
            minor_d = nd - 1.08253175 * pitch
            if minor_d <= 0.2:
                errors.append(f"Feature '{feat.id}' ({ft}) leaves non-positive minor core diameter ({minor_d:.3f} mm).")
        if pitch is not None and tlen is not None:
            turns = tlen / pitch
            if turns > limits.max_thread_turns:
                errors.append(
                    f"Feature '{feat.id}' ({ft}) thread turn count ({turns:.1f}) exceeds maximum limit ({limits.max_thread_turns})."
                )
    elif ft == "transform":
        if "translation" in p and p["translation"] is not None:
            try:
                res["translation"] = _scale_vector(p["translation"], scale, f"{feat.id}.translation", named)
            except (ParameterResolutionError, ValueError) as exc:
                errors.append(str(exc))
        opt_scalar("rotation_deg", 0.0, scale_linear=False, positive=False)

    resolved_out[feat.id] = res


def _check_planar_panel_clearances(
    spec: FeatureDesignSpecification,
    resolved: dict[str, dict[str, Any]],
    errors: list[str],
) -> None:
    """Check deterministic 2D panel/cylinder/hexagon boundary & overlap rules."""
    rects = [f for f in spec.features if f.type == "rectangle_profile"]
    boxes = [f for f in spec.features if f.type in ("box_solid", "hollow_box")]
    cyls = [f for f in spec.features if f.type == "cylinder_solid"]
    circs = [f for f in spec.features if f.type == "circle_profile"]
    polys = [f for f in spec.features if f.type == "polygon_profile"]

    subtracted_cutters = {
        cid
        for f in spec.features
        if f.type == "boolean_subtract"
        for cid in (f.inputs.get("cutters") or f.inputs.get("tools") or [])
        if isinstance(cid, str)
    }

    if len(rects) == 0 and len(boxes) == 0 and (len(cyls) == 1 or len(circs) == 1 or len(polys) == 1):
        # Validate radial containment inside base cylinder/circle or polygon inradius
        base_f = cyls[0] if len(cyls) == 1 else (circs[0] if len(circs) == 1 else polys[0])
        if base_f.id in subtracted_cutters:
            return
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
            radial_cuts: list[tuple[str, float, float, float]] = []
            for f in spec.features:
                r = resolved.get(f.id, {})
                if f.type == "hole" and "center" in r and "diameter" in r:
                    radial_cuts.append((f.id, r["center"][0], r["center"][1], r["diameter"] / 2.0))
                elif f.type == "hole_pattern" and "diameter" in r:
                    hrad = r["diameter"] / 2.0
                    layout = r.get("layout")
                    if layout == "explicit_centers":
                        for c in r.get("centers", []):
                            radial_cuts.append((f.id, c[0], c[1], hrad))
                    elif layout == "circular":
                        cnt = int(r.get("count", 0))
                        crad = (r["bolt_circle_diameter"] / 2.0) if "bolt_circle_diameter" in r else r.get("radius", 0.0)
                        ctr = r.get("center") or [0.0, 0.0]
                        start_deg = float(r.get("start_angle", 0.0))
                        for idx in range(cnt):
                            ang = math.radians(start_deg + (360.0 * idx / max(1, cnt)))
                            radial_cuts.append((f.id, ctr[0] + crad * math.cos(ang), ctr[1] + crad * math.sin(ang), hrad))

            for fid_lbl, hx, hy, hrad in radial_cuts:
                if math.hypot(hx - bc[0], hy - bc[1]) + hrad > outer_r + 1e-6:
                    errors.append(
                        f"Feature '{fid_lbl}' hole D={2.0 * hrad:g} mm exceeds or equals {bound_label} bounds."
                    )

            for i in range(len(radial_cuts)):
                id1, x1, y1, r1 = radial_cuts[i]
                for j in range(i + 1, len(radial_cuts)):
                    id2, x2, y2, r2 = radial_cuts[j]
                    if id1 == id2 and math.hypot(x1 - x2, y1 - y2) < 1e-6:
                        continue
                    if math.hypot(x1 - x2, y1 - y2) < (r1 + r2) - 1e-6:
                        errors.append(f"Features '{id1}' and '{id2}' circular holes overlap.")
        return

    # Check directional holes directly targeting a box_solid (e.g., enclosure door lock hole)
    feature_by_id_box = {f.id: f for f in spec.features}
    for f in spec.features:
        if f.type != "hole":
            continue
        target_id = f.inputs.get("body") or f.inputs.get("target")
        if not isinstance(target_id, str) or target_id not in feature_by_id_box:
            continue
        bf = feature_by_id_box[target_id]
        if bf.type != "box_solid":
            continue
        br = resolved.get(bf.id, {})
        hr = resolved.get(f.id, {})
        if "center" not in hr or "diameter" not in hr:
            continue
        orig = br.get("origin") or [0.0, 0.0, 0.0]
        box_ox, box_oy = orig[0], orig[1]
        box_oz = orig[2] if len(orig) >= 3 else 0.0
        box_l, box_w, box_h = br.get("length", 0.0), br.get("width", 0.0), br.get("height", 0.0)
        axis = hr.get("direction_axis", "z")
        ctr = hr["center"]
        hrad = hr["diameter"] / 2.0
        if axis == "y":
            hx = ctr[0]
            hz = ctr[2] if len(ctr) >= 3 else (ctr[1] if len(ctr) >= 2 else 0.0)
            if hx - hrad < box_ox - 1e-6 or hx + hrad > box_ox + box_l + 1e-6 or hz - hrad < box_oz - 1e-6 or hz + hrad > box_oz + box_h + 1e-6:
                errors.append(
                    f"Feature '{f.id}' Y-axis hole D={hr['diameter']:g} at ({hx:g}, {hz:g}) extends outside target box XZ bounds "
                    f"[{box_ox:g}, {box_ox + box_l:g}] x [{box_oz:g}, {box_oz + box_h:g}]."
                )
        elif axis == "x":
            hy = ctr[1] if len(ctr) >= 2 else 0.0
            hz = ctr[2] if len(ctr) >= 3 else 0.0
            if hy - hrad < box_oy - 1e-6 or hy + hrad > box_oy + box_w + 1e-6 or hz - hrad < box_oz - 1e-6 or hz + hrad > box_oz + box_h + 1e-6:
                errors.append(
                    f"Feature '{f.id}' X-axis hole D={hr['diameter']:g} at ({hy:g}, {hz:g}) extends outside target box YZ bounds."
                )
        else:
            hx, hy = ctr[0], (ctr[1] if len(ctr) >= 2 else 0.0)
            if hx - hrad < box_ox - 1e-6 or hx + hrad > box_ox + box_l + 1e-6 or hy - hrad < box_oy - 1e-6 or hy + hrad > box_oy + box_w + 1e-6:
                errors.append(
                    f"Feature '{f.id}' Z-axis hole D={hr['diameter']:g} at ({hx:g}, {hy:g}) extends outside target box XY bounds."
                )

    if len(rects) != 1:
        return
    rect = resolved.get(rects[0].id, {})
    bx, by = (rect.get("origin") or [0.0, 0.0])[0], (rect.get("origin") or [0.0, 0.0])[1]
    bl, bw = rect.get("length"), rect.get("width")
    if bl is None or bw is None:
        return

    cut_boxes: list[tuple[str, float, float, float, float]] = []
    cut_circles: list[tuple[str, float, float, float]] = []
    feature_by_id = {f.id: f for f in spec.features}

    def _add_cut_circle(label: str, cx: float, cy: float, rad: float) -> None:
        if cx - rad < bx - 1e-6 or cx + rad > bx + bl + 1e-6 or cy - rad < by - 1e-6 or cy + rad > by + bw + 1e-6:
            errors.append(f"Feature '{label}' hole at ({cx:g}, {cy:g}) D={2.0 * rad:g} extends outside plate bounds.")
        cut_circles.append((label, cx, cy, rad))

    def _add_cut_box(label: str, ox: float, oy: float, cw: float, ch: float, kind: str) -> None:
        if ox < bx - 1e-6 or ox + cw > bx + bl + 1e-6 or oy < by - 1e-6 or oy + ch > by + bw + 1e-6:
            errors.append(f"Feature '{label}' {kind} extends beyond panel boundary.")
        cut_boxes.append((label, ox, oy, ox + cw, oy + ch))

    for f in spec.features:
        r = resolved.get(f.id, {})
        if f.type == "hole" and "center" in r and "diameter" in r:
            _add_cut_circle(f.id, r["center"][0], r["center"][1], r["diameter"] / 2.0)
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
                    _add_cut_circle(f.id, c[0], c[1], rad)
        elif f.type == "rectangular_cutout" and "origin" in r and "width" in r and "height" in r:
            _add_cut_box(f.id, r["origin"][0], r["origin"][1], r["width"], r["height"], "rectangular_cutout")
        elif f.type == "slot" and "origin" in r and "length" in r and "width" in r:
            _add_cut_box(f.id, r["origin"][0], r["origin"][1], r["length"], r["width"], "slot")
        elif f.type == "linear_pattern" and "count" in r and "spacing" in r and isinstance(r.get("direction"), list):
            raw_input_seed = f.inputs.get("seed_feature")
            seed_id = raw_input_seed if (isinstance(raw_input_seed, str) and raw_input_seed in feature_by_id) else next((t for t in f.targets if t in feature_by_id), None)
            if seed_id is None:
                raw_seed = f.parameters.get("seed_feature")
                if isinstance(raw_seed, str) and raw_seed in feature_by_id:
                    seed_id = raw_seed
            if seed_id is not None:
                seed_f = feature_by_id[seed_id]
                sr = resolved.get(seed_id, {})
                dx_raw, dy_raw = float(r["direction"][0]), float(r["direction"][1])
                norm_dir = math.hypot(dx_raw, dy_raw)
                if norm_dir > 1e-9:
                    ux, uy = dx_raw / norm_dir, dy_raw / norm_dir
                    spacing = float(r["spacing"])
                    for idx in range(1, int(r["count"])):
                        off_x = ux * spacing * idx
                        off_y = uy * spacing * idx
                        inst_label = f"{f.id}[{idx}]"
                        if seed_f.type == "hole" and "center" in sr and "diameter" in sr:
                            _add_cut_circle(inst_label, sr["center"][0] + off_x, sr["center"][1] + off_y, sr["diameter"] / 2.0)
                        elif seed_f.type == "rectangular_cutout" and "origin" in sr and "width" in sr and "height" in sr:
                            _add_cut_box(inst_label, sr["origin"][0] + off_x, sr["origin"][1] + off_y, sr["width"], sr["height"], "patterned rectangular_cutout")
                        elif seed_f.type == "slot" and "origin" in sr and "length" in sr and "width" in sr:
                            _add_cut_box(inst_label, sr["origin"][0] + off_x, sr["origin"][1] + off_y, sr["length"], sr["width"], "patterned slot")
        elif f.type == "rectangular_pattern" and "count_x" in r and "count_y" in r and "spacing_x" in r and "spacing_y" in r:
            raw_input_seed = f.inputs.get("seed_feature")
            seed_id = raw_input_seed if (isinstance(raw_input_seed, str) and raw_input_seed in feature_by_id) else next((t for t in f.targets if t in feature_by_id), None)
            if seed_id is None:
                raw_seed = f.parameters.get("seed_feature")
                if isinstance(raw_seed, str) and raw_seed in feature_by_id:
                    seed_id = raw_seed
            if seed_id is not None:
                seed_f = feature_by_id[seed_id]
                sr = resolved.get(seed_id, {})
                sx_val, sy_val = float(r["spacing_x"]), float(r["spacing_y"])
                for ix in range(int(r["count_x"])):
                    for iy in range(int(r["count_y"])):
                        if ix == 0 and iy == 0:
                            continue
                        off_x, off_y = ix * sx_val, iy * sy_val
                        inst_label = f"{f.id}[{ix},{iy}]"
                        if seed_f.type == "hole" and "center" in sr and "diameter" in sr:
                            _add_cut_circle(inst_label, sr["center"][0] + off_x, sr["center"][1] + off_y, sr["diameter"] / 2.0)
                        elif seed_f.type == "rectangular_cutout" and "origin" in sr and "width" in sr and "height" in sr:
                            _add_cut_box(inst_label, sr["origin"][0] + off_x, sr["origin"][1] + off_y, sr["width"], sr["height"], "patterned rectangular_cutout")
                        elif seed_f.type == "slot" and "origin" in sr and "length" in sr and "width" in sr:
                            _add_cut_box(inst_label, sr["origin"][0] + off_x, sr["origin"][1] + off_y, sr["length"], sr["width"], "patterned slot")

    # Pairwise circle-circle overlap
    for i in range(len(cut_circles)):
        id1, x1, y1, r1 = cut_circles[i]
        for j in range(i + 1, len(cut_circles)):
            id2, x2, y2, r2 = cut_circles[j]
            if id1 == id2 and math.hypot(x1 - x2, y1 - y2) < 1e-6:
                continue
            if math.hypot(x1 - x2, y1 - y2) < (r1 + r2) - 1e-6:
                errors.append(f"Features '{id1}' and '{id2}' circular holes overlap.")

    # Pairwise circle-box overlap
    for cid, cx, cy, cr in cut_circles:
        for bid, bx1, by1, bx2, by2 in cut_boxes:
            closest_x = min(max(cx, bx1), bx2)
            closest_y = min(max(cy, by1), by2)
            if ((cx - closest_x) ** 2 + (cy - closest_y) ** 2) < (cr ** 2) - 1e-6:
                errors.append(f"Features '{cid}' and '{bid}' overlap.")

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
            kl = k.lower()
            is_non_linear = (
                kl in _NON_LINEAR_GLOBAL_KEYS
                or kl.endswith("_count")
                or kl.endswith("_deg")
                or kl.endswith("_ratio")
                or kl.endswith("_factor")
            )
            factor = scale if (k in LINEAR_PARAM_KEYS or not is_non_linear) else 1.0
            scaled_globals[k] = round(v * factor, 9)
    norm.parameters = scaled_globals

    if scale != 1.0:
        for feat in norm.features:
            for k, v in list(feat.parameters.items()):
                if isinstance(v, (int, float)) and not isinstance(v, bool) and k in LINEAR_PARAM_KEYS:
                    feat.parameters[k] = round(float(v) * scale, 9)
                elif isinstance(v, list) and k in ("origin", "center", "axis_origin", "points", "centers", "translation", "rotation_origin"):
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

    # Stage 8c: Mechanical component constraints (threads, gears, chamfer/fillet feasibility, assembly limit)
    _check_mechanical_constraints(norm, resolved, limits, errors)

    warnings = list(dict.fromkeys(warnings))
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


def _check_mechanical_constraints(
    spec: FeatureDesignSpecification,
    resolved: dict[str, dict[str, Any]],
    limits: FeatureResourceLimits,
    errors: list[str],
) -> None:
    """Enforce Phase 3 mechanical feasibility: assembly count, threads, gear bore vs root, edge ops."""
    if len(spec.output_bodies) > limits.max_assembly_components:
        errors.append(
            f"Assembly output body count ({len(spec.output_bodies)}) exceeds limit ({limits.max_assembly_components})."
        )

    by_id = {f.id: f for f in spec.features}

    def _trace_cyl_and_extrude_dims(fid: str, visited: set[str] | None = None) -> tuple[float | None, float | None]:
        """Trace approximate radial diameter and axial height across chain of operations."""
        seen = visited or set()
        if fid in seen or fid not in by_id:
            return None, None
        seen.add(fid)
        f = by_id[fid]
        r = resolved.get(fid, {})
        if f.type == "cylinder_solid":
            rad = r.get("radius")
            return (2.0 * rad if rad is not None else None), r.get("height")
        if f.type == "box_solid":
            l, w, h = r.get("length"), r.get("width"), r.get("height")
            dims = [v for v in (l, w) if v is not None]
            return (min(dims) if dims else None), h
        if f.type == "extrude":
            pid = f.inputs.get("profile")
            d_prof: float | None = None
            if isinstance(pid, str) and pid in by_id:
                pr = resolved.get(pid, {})
                pf = by_id[pid]
                if pf.type == "polygon_profile":
                    d_prof = pr.get("across_flats") or (2.0 * pr["circumradius"] * math.cos(math.pi / pr.get("side_count", 6)) if "circumradius" in pr else None)
                elif pf.type == "circle_profile":
                    d_prof = 2.0 * pr["radius"] if "radius" in pr else None
                elif pf.type == "rectangle_profile":
                    dims = [v for v in (pr.get("length"), pr.get("width")) if v is not None]
                    d_prof = min(dims) if dims else None
            return d_prof, r.get("distance")
        if f.type == "boolean_union":
            t = f.inputs.get("target")
            tools = f.inputs.get("tools")
            tool_id = tools[0] if isinstance(tools, list) and tools else tools
            td, th = _trace_cyl_and_extrude_dims(t, set(seen)) if isinstance(t, str) else (None, None)
            sd, sh = _trace_cyl_and_extrude_dims(tool_id, set(seen)) if isinstance(tool_id, str) else (None, None)
            # For bolt head + shaft, shaft has smaller diameter and height
            d_cand = [d for d in (td, sd) if d is not None]
            return (min(d_cand) if d_cand else None), sh or th
        if f.type in ("boolean_subtract", "hole", "chamfer", "fillet", "transform", "external_thread", "internal_thread"):
            inp_id = f.inputs.get("target") or f.inputs.get("body") or f.inputs.get("target_body")
            return _trace_cyl_and_extrude_dims(inp_id, seen) if isinstance(inp_id, str) else (None, None)
        return None, None

    # Gear root vs bore feasibility
    gear_feats = [f for f in spec.features if f.type == "involute_gear_profile"]
    if len(gear_feats) == 1:
        gf = gear_feats[0]
        gr = resolved.get(gf.id, {})
        mod = gr.get("module")
        zc = gr.get("tooth_count")
        if mod is not None and zc is not None:
            root_d = mod * (zc - 2.5)
            for f in spec.features:
                if f.type == "boolean_subtract":
                    cutters = f.inputs.get("cutters") or f.inputs.get("tools") or []
                    for cid in (cutters if isinstance(cutters, list) else [cutters]):
                        if cid in by_id and by_id[cid].type == "cylinder_solid":
                            cr = resolved.get(cid, {})
                            if "radius" in cr and 2.0 * cr["radius"] >= root_d - 0.5:
                                errors.append(
                                    f"Gear bore diameter ({2.0 * cr['radius']:g} mm) exceeds or intrudes into gear root diameter ({root_d:.3f} mm)."
                                )
                elif f.type == "hole":
                    hr = resolved.get(f.id, {})
                    if "diameter" in hr and hr["diameter"] >= root_d - 0.5:
                        errors.append(
                            f"Gear bore diameter ({hr['diameter']:g} mm) exceeds or intrudes into gear root diameter ({root_d:.3f} mm)."
                        )

    # Thread bounds vs shaft/nut body + chamfer/fillet magnitude vs body thickness
    for f in spec.features:
        r = resolved.get(f.id, {})
        if f.type in ("external_thread", "internal_thread"):
            bid = f.inputs.get("body") or f.inputs.get("target_body") or f.inputs.get("target")
            if isinstance(bid, str) and bid in by_id:
                host_d, host_h = _trace_cyl_and_extrude_dims(bid)
                nd = r.get("nominal_diameter")
                tlen = r.get("threaded_length")
                tsz = r.get("thread_start_z", 0.0)
                if f.type == "external_thread":
                    if host_h is not None and tlen is not None and (tsz + tlen) > host_h + 1e-3:
                        errors.append(
                            f"Feature '{f.id}' threaded_length ({tlen:g} mm starting at {tsz:g} mm) exceeds available shaft length ({host_h:g} mm)."
                        )
                    if host_d is not None and nd is not None and abs(nd - host_d) > max(1.0, 0.25 * nd):
                        errors.append(
                            f"Feature '{f.id}' external thread nominal_diameter ({nd:g} mm) is incompatible with shaft diameter ({host_d:g} mm)."
                        )
                elif f.type == "internal_thread":
                    if host_h is not None and tlen is not None and (tsz + tlen) > host_h + 1e-3:
                        errors.append(
                            f"Feature '{f.id}' internal threaded_length ({tlen:g} mm) exceeds nut/boss thickness ({host_h:g} mm)."
                        )
                    if host_d is not None and nd is not None and nd >= host_d - 0.8:
                        errors.append(
                            f"Feature '{f.id}' internal thread nominal_diameter ({nd:g} mm) leaves insufficient wall inside outer dimension ({host_d:g} mm)."
                        )
        elif f.type in ("chamfer", "fillet"):
            bid = f.inputs.get("body") or f.inputs.get("target_body") or f.inputs.get("target")
            dim_val = r.get("distance") if f.type == "chamfer" else r.get("radius")
            if isinstance(bid, str) and dim_val is not None:
                host_d, host_h = _trace_cyl_and_extrude_dims(bid)
                limits_list = [v for v in (host_d, host_h) if v is not None]
                if limits_list and dim_val * 2.0 >= min(limits_list):
                    errors.append(
                        f"Feature '{f.id}' ({f.type}={dim_val:g} mm) is impossible for component minimum dimension ({min(limits_list):g} mm)."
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
