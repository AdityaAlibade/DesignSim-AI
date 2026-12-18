"""Deterministic analytical engineering volume, provenance, and nominal mass for FeatureGraphs."""

from __future__ import annotations

import math
from typing import Any

from app.engineering.feature_validator import FeatureValidationResult, validate_feature_specification
from app.engineering.materials import lookup_material
from app.schemas.features import FeatureDesignSpecification


def compute_involute_gear_points(
    module_mm: float,
    tooth_count: int,
    pressure_angle_deg: float = 20.0,
    center_xy: tuple[float, float] = (0.0, 0.0),
    rotation_deg: float = 0.0,
    involute_samples: int = 8,
) -> list[tuple[float, float]]:
    """Generate exact closed 2D planar perimeter (mm) for a standard unshifted external involute spur gear."""
    alpha = math.radians(pressure_angle_deg)
    inv_alpha = math.tan(alpha) - alpha
    dp = module_mm * tooth_count
    rp = dp / 2.0
    ra = rp + module_mm
    rb = rp * math.cos(alpha)
    rf = max(0.05 * module_mm, rp - 1.25 * module_mm)

    half_tooth_pitch_angle = math.pi / (2.0 * tooth_count)
    half_tooth_base_angle = half_tooth_pitch_angle + inv_alpha

    # Parameter t at addendum circle: r = rb * sqrt(1 + t^2) => t_max = sqrt((ra/rb)^2 - 1)
    t_max = math.sqrt(max(0.0, (ra / rb) ** 2 - 1.0))
    t_min = math.sqrt(max(0.0, (rf / rb) ** 2 - 1.0)) if rf > rb else 0.0

    cx, cy = center_xy
    rot0 = math.radians(rotation_deg)
    pts: list[tuple[float, float]] = []
    pitch_step = 2.0 * math.pi / tooth_count

    for k in range(tooth_count):
        tooth_center = rot0 + k * pitch_step
        # Root fillet/base start point before right flank
        root_start_ang = tooth_center - half_tooth_base_angle
        if rf < rb:
            pts.append((cx + rf * math.cos(root_start_ang), cy + rf * math.sin(root_start_ang)))

        # Rising involute flank (bottom to tip)
        for i in range(involute_samples + 1):
            t = t_min + (t_max - t_min) * (i / involute_samples)
            r = rb * math.sqrt(1.0 + t * t)
            inv_phi = t - math.atan(t)
            ang = tooth_center - (half_tooth_base_angle - inv_phi)
            pts.append((cx + r * math.cos(ang), cy + r * math.sin(ang)))

        # Falling involute flank (tip down to root, mirrored)
        for i in range(involute_samples, -1, -1):
            t = t_min + (t_max - t_min) * (i / involute_samples)
            r = rb * math.sqrt(1.0 + t * t)
            inv_phi = t - math.atan(t)
            ang = tooth_center + (half_tooth_base_angle - inv_phi)
            pts.append((cx + r * math.cos(ang), cy + r * math.sin(ang)))

        root_end_ang = tooth_center + half_tooth_base_angle
        if rf < rb:
            pts.append((cx + rf * math.cos(root_end_ang), cy + rf * math.sin(root_end_ang)))

    return pts


def _polygon_profile_area_mm2(ftype: str, rp: dict[str, Any]) -> float | None:
    if ftype == "rectangle_profile":
        return rp["length"] * rp["width"]
    if ftype == "circle_profile":
        return math.pi * rp["radius"] ** 2
    if ftype == "polygon_profile":
        n = rp["side_count"]
        r = rp["circumradius"]
        return 0.5 * n * (r ** 2) * math.sin(2.0 * math.pi / n)
    if ftype == "explicit_polygon_profile":
        pts = rp["points"]
        area2 = 0.0
        for i in range(len(pts)):
            x1, y1 = pts[i][0], pts[i][1]
            x2, y2 = pts[(i + 1) % len(pts)][0], pts[(i + 1) % len(pts)][1]
            area2 += x1 * y2 - x2 * y1
        return abs(area2) * 0.5
    if ftype == "slot_profile":
        l, w = rp["length"], rp["width"]
        if rp.get("slot_kind", "rounded_end") == "rectangular":
            return l * w
        return (l - w) * w + math.pi * (w / 2.0) ** 2
    if ftype == "rounded_rectangle_profile":
        l, w, r = rp["length"], rp["width"], rp["corner_radius"]
        return l * w - (4.0 - math.pi) * (r ** 2)
    if ftype == "involute_gear_profile":
        pts = compute_involute_gear_points(
            rp["module"],
            int(rp["tooth_count"]),
            float(rp.get("pressure_angle_deg", 20.0)),
        )
        area2 = 0.0
        for i in range(len(pts)):
            x1, y1 = pts[i]
            x2, y2 = pts[(i + 1) % len(pts)]
            area2 += x1 * y2 - x2 * y1
        return abs(area2) * 0.5
    return None


def analyze_feature_design(
    spec: FeatureDesignSpecification,
    *,
    measured_volume_mm3: float | None = None,
) -> dict[str, Any]:
    """
    Compute exact analytical volume for non-overlapping supported feature sequences,
    or report explicit 'analytical_unavailable' when arbitrary Boolean overlaps occur.
    Uses measured_volume_mm3 with volume_source='native_cad' when supplied from AutoCAD confirmation.
    """
    val: FeatureValidationResult = validate_feature_specification(spec)
    if not val.valid or val.normalized_spec is None:
        return {
            "valid": False,
            "volume_mm3": None,
            "volume_source": "invalid_specification",
            "material": spec.material,
            "density_kg_m3": None,
            "mass_g": None,
            "mass_kg": None,
            "errors": val.errors,
            "warnings": val.warnings,
            "assumptions": [],
        }

    norm = val.normalized_spec
    rp = val.resolved_features
    by_id = {f.id: f for f in norm.features}

    body_volumes: dict[str, float | None] = {}
    body_thickness: dict[str, float | None] = {}
    body_axis_dims: dict[str, dict[str, float]] = {}
    unbounded_features = False

    for fid in val.execution_order:
        feat = by_id[fid]
        r = rp.get(fid, {})
        ft = feat.type
        if ft in ("rectangle_profile", "circle_profile", "polygon_profile", "explicit_polygon_profile", "rounded_rectangle_profile", "slot_profile", "involute_gear_profile", "helix_path"):
            continue
        elif ft == "extrude":
            prof_id = feat.inputs["profile"]
            area = _polygon_profile_area_mm2(by_id[prof_id].type, rp.get(prof_id, {}))
            dist = r.get("distance", 0.0)
            body_volumes[fid] = (area * dist) if area is not None else None
            body_thickness[fid] = dist
        elif ft == "box_solid":
            body_volumes[fid] = r["length"] * r["width"] * r["height"]
            body_thickness[fid] = r["height"]
            body_axis_dims[fid] = {"x": r["length"], "y": r["width"], "z": r["height"]}
        elif ft == "cylinder_solid":
            body_volumes[fid] = math.pi * (r["radius"] ** 2) * r["height"]
            body_thickness[fid] = r["height"]
        elif ft == "cone_solid":
            r1, r2, h = r["bottom_radius"], r.get("top_radius", 0.0), r["height"]
            body_volumes[fid] = (math.pi * h / 3.0) * (r1 ** 2 + r1 * r2 + r2 ** 2)
            body_thickness[fid] = h
        elif ft == "sphere_solid":
            body_volumes[fid] = (4.0 / 3.0) * math.pi * (r["radius"] ** 3)
            body_thickness[fid] = None
        elif ft == "hollow_box":
            l, w, h, wt = r["length"], r["width"], r["height"], r["wall_thickness"]
            open_face = str(r.get("open_face") or ("top" if r.get("open_top", True) else "none")).lower()
            outer_v = l * w * h
            if open_face == "front_y":
                inner_v = (l - 2.0 * wt) * (w - wt) * (h - 2.0 * wt)
                body_thickness[fid] = w
                body_axis_dims[fid] = {"x": l, "y": w, "z": h}
            else:
                open_top = r.get("open_top", True)
                inner_h = (h - wt) if open_top else (h - 2.0 * wt)
                inner_v = (l - 2.0 * wt) * (w - 2.0 * wt) * inner_h
                body_thickness[fid] = h
            body_volumes[fid] = outer_v - inner_v
        elif ft == "revolve":
            prof_id = feat.inputs["profile"]
            pfeat = by_id[prof_id]
            pr = rp.get(prof_id, {})
            ang_frac = r["angle"] / 360.0
            if pfeat.type == "rectangle_profile":
                ox = (pr.get("origin") or [0.0, 0.0])[0]
                aox = r["axis_origin"][0]
                ri = abs(ox - aox)
                ro = ri + pr["length"]
                h = pr["width"]
                body_volumes[fid] = ang_frac * math.pi * (ro ** 2 - ri ** 2) * h
            elif pfeat.type == "explicit_polygon_profile" and str(pfeat.parameters.get("plane", "xy")).lower() == "xz":
                pts = pr.get("points") or []
                axis_r = float((r.get("axis_origin") or [0.0, 0.0, 0.0])[0])
                sum_rz = 0.0
                for i in range(len(pts)):
                    r1, z1 = abs(pts[i][0] - axis_r), pts[i][1]
                    r2, z2 = abs(pts[(i + 1) % len(pts)][0] - axis_r), pts[(i + 1) % len(pts)][1]
                    sum_rz += (r1 + r2) * (r1 * z2 - r2 * z1)
                body_volumes[fid] = ang_frac * (math.pi / 3.0) * abs(sum_rz)
            else:
                body_volumes[fid] = None
            body_thickness[fid] = None
        elif ft in ("hole", "hole_pattern", "rectangular_cutout", "slot"):
            target = feat.inputs["body"]
            base_v = body_volumes.get(target)
            dir_axis = r.get("direction_axis", "z")
            axis_t = (body_axis_dims.get(target) or {}).get(dir_axis) if ft == "hole" else None
            t = r.get("depth") if not r.get("through_all", True) else (axis_t or body_thickness.get(target))
            if base_v is None or t is None:
                body_volumes[fid] = None
            elif ft == "hole":
                body_volumes[fid] = base_v - math.pi * ((r["diameter"] / 2.0) ** 2) * t
            elif ft == "hole_pattern":
                if r.get("layout") == "four_corners":
                    cnt = 4
                elif r.get("layout") == "circular":
                    cnt = int(r.get("count", len(r.get("centers", []))))
                else:
                    cnt = len(r.get("centers", []))
                body_volumes[fid] = base_v - cnt * math.pi * ((r["diameter"] / 2.0) ** 2) * t
            elif ft == "rectangular_cutout":
                body_volumes[fid] = base_v - r["width"] * r["height"] * t
            elif ft == "slot":
                l, w = r["length"], r["width"]
                area = (l * w) if r.get("slot_kind", "rounded_end") == "rectangular" else ((l - w) * w + math.pi * (w / 2.0) ** 2)
                body_volumes[fid] = base_v - area * t
            body_thickness[fid] = body_thickness.get(target)
        elif ft in ("linear_pattern", "rectangular_pattern", "circular_pattern"):
            seed_id = feat.inputs.get("seed_feature")
            body_id = feat.inputs.get("body")
            if isinstance(seed_id, str) and seed_id in by_id and isinstance(body_id, str) and body_id in body_volumes and body_volumes[body_id] is not None:
                seed_feat = by_id[seed_id]
                sr = rp.get(seed_id, {})
                t_val = body_thickness.get(body_id)
                extra_instances = (r.get("count", 1) - 1) if ft == "linear_pattern" else (
                    (r.get("count_x", 1) * r.get("count_y", 1) - 1) if ft == "rectangular_pattern" else (r.get("instance_count", 1) - 1)
                )
                unit_cut_v = None
                if t_val is not None and extra_instances >= 0:
                    if seed_feat.type == "hole" and "diameter" in sr:
                        unit_cut_v = math.pi * ((sr["diameter"] / 2.0) ** 2) * t_val
                    elif seed_feat.type == "rectangular_cutout" and "width" in sr and "height" in sr:
                        unit_cut_v = sr["width"] * sr["height"] * t_val
                    elif seed_feat.type == "slot" and "length" in sr and "width" in sr:
                        sl, sw = sr["length"], sr["width"]
                        area = (sl * sw) if sr.get("slot_kind", "rounded_end") == "rectangular" else ((sl - sw) * sw + math.pi * (sw / 2.0) ** 2)
                        unit_cut_v = area * t_val
                if unit_cut_v is not None:
                    body_volumes[fid] = body_volumes[body_id] - extra_instances * unit_cut_v
                    body_thickness[fid] = t_val
                else:
                    body_volumes[fid] = None
                    body_thickness[fid] = None
                    unbounded_features = True
            else:
                body_volumes[fid] = None
                body_thickness[fid] = None
                unbounded_features = True
        # Safe additive sum only when a single non-overlapping coaxial union stack is explicitly provable (e.g. hex bolt head + shaft along Z)
        elif ft == "boolean_union" and _is_disjoint_z_stack(by_id, rp, feat.inputs.get("target"), feat.inputs.get("tools")):
            target_id = feat.inputs["target"]
            tool_ids = feat.inputs["tools"] if isinstance(feat.inputs["tools"], list) else [feat.inputs["tools"]]
            vols = [body_volumes.get(target_id)] + [body_volumes.get(tid) for tid in tool_ids]
            body_volumes[fid] = sum(vols) if all(v is not None for v in vols) else None
            body_thickness[fid] = None
        elif ft == "boolean_subtract" and _is_through_bore_subtract(by_id, rp, body_thickness, feat.inputs.get("target"), feat.inputs.get("cutters") or feat.inputs.get("tools")):
            target_id = feat.inputs["target"]
            tools = feat.inputs.get("cutters") or feat.inputs.get("tools")
            tool_ids = tools if isinstance(tools, list) else [tools]
            base_v = body_volumes.get(target_id)
            sub_v = sum(body_volumes[tid] for tid in tool_ids) if base_v is not None and all(body_volumes.get(tid) is not None for tid in tool_ids) else None
            body_volumes[fid] = (base_v - sub_v) if (base_v is not None and sub_v is not None) else None
            body_thickness[fid] = body_thickness.get(target_id)
        elif ft == "transform":
            target_id = feat.inputs.get("body") or feat.inputs.get("target")
            body_volumes[fid] = body_volumes.get(target_id) if isinstance(target_id, str) else None
            body_thickness[fid] = body_thickness.get(target_id) if isinstance(target_id, str) else None
        elif ft in ("external_thread", "internal_thread"):
            target_id = feat.inputs.get("body") or feat.inputs.get("target")
            detail = str(r.get("detail_level", "simplified")).lower()
            if detail == "simplified" and isinstance(target_id, str):
                body_volumes[fid] = body_volumes.get(target_id)
                body_thickness[fid] = body_thickness.get(target_id)
            else:
                # Detailed helical threads involve complex Boolean helix sweeps -> defer volume to native CAD MASSPROP
                body_volumes[fid] = None
                body_thickness[fid] = None
                unbounded_features = True
        else:
            body_volumes[fid] = None
            body_thickness[fid] = None
            unbounded_features = True

    analytical_vol: float | None = None
    body_breakdown: list[dict[str, Any]] = []
    if len(norm.output_bodies) >= 1:
        for ob_id in norm.output_bodies:
            ov = body_volumes.get(ob_id)
            body_breakdown.append({"body_id": ob_id, "analytical_volume_mm3": round(ov, 6) if ov is not None else None})
        if not unbounded_features:
            vols = [body_volumes.get(ob) for ob in norm.output_bodies]
            if all(v is not None for v in vols):
                analytical_vol = sum(v for v in vols if v is not None)

    if measured_volume_mm3 is not None and measured_volume_mm3 > 0:
        final_vol = float(measured_volume_mm3)
        volume_source = "native_cad"
    elif analytical_vol is not None and analytical_vol > 0:
        final_vol = float(analytical_vol)
        volume_source = "analytical_feature_graph"
    else:
        final_vol = None
        volume_source = "analytical_unavailable"

    mat_info = lookup_material(norm.material)
    density = mat_info.density_kg_m3 if mat_info else None
    mass_g = (final_vol * density / 1_000_000.0) if (final_vol is not None and density is not None) else None
    mass_kg = (mass_g / 1_000.0) if mass_g is not None else None

    vol_rounded = round(final_vol, 6) if final_vol is not None else None
    mass_g_rounded = round(mass_g, 6) if mass_g is not None else None
    mass_kg_rounded = round(mass_kg, 8) if mass_kg is not None else None
    vol_cm3_rounded = round(final_vol / 1000.0, 6) if final_vol is not None else None

    return {
        "valid": True,
        "representation": norm.representation,
        "units": norm.units,
        "volume_mm3": vol_rounded,
        "net_volume_mm3": vol_rounded,
        "volume_cm3": vol_cm3_rounded,
        "volume_source": volume_source,
        "material": norm.material,
        "density_kg_m3": density,
        "material_density_kg_m3": density,
        "mass_g": mass_g_rounded,
        "estimated_mass_grams": mass_g_rounded,
        "mass_kg": mass_kg_rounded,
        "estimated_mass_kg": mass_kg_rounded,
        "feature_count": len(norm.features),
        "output_bodies": list(norm.output_bodies),
        "assembly_component_count": len(norm.output_bodies),
        "assembly_bodies": body_breakdown,
        "errors": [],
        "warnings": val.warnings,
        "assumptions": [
            "Volume and mass are purely geometric nominal values (no FEA, torque, fatigue, or structural claims)."
        ],
    }


def _is_disjoint_z_stack(by_id: dict[str, Any], rp: dict[str, dict[str, Any]], target_id: Any, tools: Any) -> bool:
    if not isinstance(target_id, str) or target_id not in by_id:
        return False
    tool_ids = tools if isinstance(tools, list) else [tools]
    if len(tool_ids) != 1 or tool_ids[0] not in by_id:
        return False
    t_feat, s_feat = by_id[target_id], by_id[tool_ids[0]]
    if t_feat.type == "extrude" and s_feat.type == "cylinder_solid":
        prof_id = t_feat.inputs.get("profile")
        tz_start = 0.0
        if isinstance(prof_id, str):
            pr = rp.get(prof_id, {})
            po = pr.get("center") or pr.get("origin") or [0.0, 0.0, 0.0]
            if len(po) >= 3:
                tz_start = float(po[2])
        tz_end = tz_start + float(rp.get(target_id, {}).get("distance") or 0.0)
        s_params = rp.get(tool_ids[0], {})
        so = s_params.get("origin") or s_params.get("center") or [0.0, 0.0, 0.0]
        so_z = float(so[2]) if len(so) >= 3 else 0.0
        sh = float(s_params.get("height") or 0.0)
        # Non-overlapping if cylinder sits strictly below extrude start or strictly above extrude end
        return (so_z >= tz_end - 1e-6) or (so_z + sh <= tz_start + 1e-6)
    return False


def _is_through_bore_subtract(
    by_id: dict[str, Any],
    rp: dict[str, dict[str, Any]],
    body_thickness: dict[str, float | None],
    target_id: Any,
    tools: Any,
) -> bool:
    if not isinstance(target_id, str) or target_id not in by_id:
        return False
    t_thick = body_thickness.get(target_id)
    if t_thick is None:
        return False
    tool_ids = tools if isinstance(tools, list) else [tools]
    for tid in tool_ids:
        if tid not in by_id or by_id[tid].type != "cylinder_solid":
            return False
        if abs((rp.get(tid, {}).get("height") or 0.0) - t_thick) > 1e-4:
            return False
    return True
