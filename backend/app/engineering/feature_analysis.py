"""Deterministic analytical engineering volume, provenance, and nominal mass for FeatureGraphs."""

from __future__ import annotations

import math
from typing import Any

from app.engineering.feature_validator import FeatureValidationResult, validate_feature_specification
from app.engineering.materials import lookup_material
from app.schemas.features import FeatureDesignSpecification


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
    unbounded_features = False

    for fid in val.execution_order:
        feat = by_id[fid]
        r = rp.get(fid, {})
        ft = feat.type
        if ft in ("rectangle_profile", "circle_profile", "polygon_profile", "explicit_polygon_profile", "rounded_rectangle_profile", "slot_profile"):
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
            open_top = r.get("open_top", True)
            outer_v = l * w * h
            inner_h = (h - wt) if open_top else (h - 2.0 * wt)
            inner_v = (l - 2.0 * wt) * (w - 2.0 * wt) * inner_h
            body_volumes[fid] = outer_v - inner_v
            body_thickness[fid] = h
        elif ft == "revolve":
            # Exact Pappus volume supported for rectangular profile rotated around Z/Y parallel axis without crossing
            prof_id = feat.inputs["profile"]
            if by_id[prof_id].type == "rectangle_profile":
                pr = rp.get(prof_id, {})
                ox = (pr.get("origin") or [0.0, 0.0])[0]
                aox = r["axis_origin"][0]
                ri = abs(ox - aox)
                ro = ri + pr["length"]
                h = pr["width"]
                body_volumes[fid] = (r["angle"] / 360.0) * math.pi * (ro ** 2 - ri ** 2) * h
            else:
                body_volumes[fid] = None
            body_thickness[fid] = None
        elif ft in ("hole", "hole_pattern", "rectangular_cutout", "slot"):
            target = feat.inputs["body"]
            base_v = body_volumes.get(target)
            t = r.get("depth") if not r.get("through_all", True) else body_thickness.get(target)
            if base_v is None or t is None:
                body_volumes[fid] = None
            elif ft == "hole":
                body_volumes[fid] = base_v - math.pi * ((r["diameter"] / 2.0) ** 2) * t
            elif ft == "hole_pattern":
                cnt = 4 if r.get("layout") == "four_corners" else len(r.get("centers", []))
                body_volumes[fid] = base_v - cnt * math.pi * ((r["diameter"] / 2.0) ** 2) * t
            elif ft == "rectangular_cutout":
                body_volumes[fid] = base_v - r["width"] * r["height"] * t
            elif ft == "slot":
                l, w = r["length"], r["width"]
                area = (l * w) if r.get("slot_kind", "rounded_end") == "rectangular" else ((l - w) * w + math.pi * (w / 2.0) ** 2)
                body_volumes[fid] = base_v - area * t
            body_thickness[fid] = body_thickness.get(target)
        elif ft in ("boolean_union", "boolean_subtract", "boolean_intersect", "chamfer", "fillet", "linear_pattern", "rectangular_pattern", "circular_pattern"):
            # Safe additive sum only when a single non-overlapping coaxial union stack is explicitly provable (e.g. hex bolt head + shaft along Z)
            if ft == "boolean_union" and _is_disjoint_z_stack(by_id, rp, feat.inputs.get("target"), feat.inputs.get("tools")):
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
            else:
                body_volumes[fid] = None
                body_thickness[fid] = None
                unbounded_features = True

    analytical_vol: float | None = None
    if not unbounded_features and len(norm.output_bodies) == 1:
        analytical_vol = body_volumes.get(norm.output_bodies[0])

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
        "errors": [],
        "warnings": val.warnings,
        "assumptions": [
            "Volume and mass are purely geometric nominal values (no FEA or structural claims)."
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
        tz_end = (rp.get(target_id, {}).get("distance") or 0.0)
        so = rp.get(tool_ids[0], {}).get("origin") or [0.0, 0.0, 0.0]
        sh = rp.get(tool_ids[0], {}).get("height") or 0.0
        # Non-overlapping if cylinder sits strictly at/below z=0 or strictly at/above tz_end
        return (so[2] >= tz_end - 1e-6) or (so[2] + sh <= 1e-6)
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
