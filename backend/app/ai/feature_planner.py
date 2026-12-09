"""AI & deterministic FeatureGraph planning service (schema_version=2.0) with strict validation."""

from __future__ import annotations

import logging
import math
import re
from typing import Any

import base64
import cv2
from app.ai.feature_prompts import (
    FEATURE_PLANNER_SYSTEM_INSTRUCTION,
    build_feature_plan_prompt,
    build_feature_repair_prompt,
)
from app.ai.image_processing import preprocess_sketch
from app.ai.json_parser import JsonParseError, parse_raw_json_object
from app.ai.material_normalizer import detect_material_in_text
from app.ai.provider_factory import AIProvider, MockAIProvider, get_ai_provider
from app.ai.unit_normalizer import UNIT_TO_MM_FACTOR as UNIT_FACTOR
from app.engineering.feature_validator import validate_feature_specification
from app.schemas.features import FeatureDefinition, FeatureDesignSpecification


def detect_unsupported_features(prompt: str) -> list[str]:
    """Detect mechanisms outside the bounded Phase 2 parametric scope."""
    lower = (prompt or "").lower()
    reasons: list[str] = []
    if re.search(r"\b(?:knurl(?:ing)?|loft(?:ed)?|swept|sweep|helix|manifold|impeller|jet\s+engine|complete\s+engine)\b", lower):
        reasons.append("Unsupported complex surface/mechanical feature (loft, sweep, helix, knurl, impeller, or manifold).")
    return reasons

logger = logging.getLogger("designsim.ai.feature_planner")

_FEATURE_ROUTING_KEYWORDS = (
    "feature-based",
    "feature graph",
    "feature mode",
    "hexagonal",
    "hex nut",
    "hex-head",
    "hex head",
    "nut blank",
    "bolt blank",
    "washer",
    "enclosure",
    "hollow enclosure",
    "hollow box",
    "control panel",
    "mounting panel",
    "ventilation",
    "display cutout",
    "rectangular cutout",
    "cutout",
    "slot",
    "revolve",
    "chamfer",
    "fillet",
    "linear pattern",
    "rectangular pattern",
    "circular pattern",
    "boolean union",
    "boolean subtract",
    "boolean intersect",
)

_MATERIAL_RE = re.compile(r"\b(aluminium|aluminum|stainless\s+steel|mild\s+steel|steel|copper|brass|titanium|abs\s+plastic|abs)\b", re.IGNORECASE)
_NUM_UNIT_PAIR = r"(-?\d+(?:\.\d+)?)\s*(mm|cm|m|inches|inch|in)?\b"


def route_representation(prompt: str, mode: str = "auto") -> str:
    """Explicit routing between 'legacy' and 'feature_graph' modes."""
    clean_mode = (mode or "auto").strip().lower()
    if clean_mode in ("legacy", "feature_graph"):
        return clean_mode
    lower = (prompt or "").lower()
    if any(kw in lower for kw in _FEATURE_ROUTING_KEYWORDS):
        return "feature_graph"
    return "legacy"


def _extract_material(text: str) -> str:
    m = _MATERIAL_RE.search(text or "")
    return detect_material_in_text(m.group(1)) or "unspecified" if m else "unspecified"


def _to_mm(num_str: str, unit_str: str | None) -> float:
    return float(num_str) * UNIT_FACTOR.get((unit_str or "mm").lower(), 1.0)


def _try_deterministic_feature_plan(prompt: str) -> FeatureDesignSpecification | None:
    """
    Fast deterministic planner for strictly specified engineering feature prompts,
    ambiguous plate prompts, incomplete fastener/panel prompts, and reference benchmarks.
    Returns None when prompt requires general LLM feature planning.
    """
    text = (prompt or "").strip()
    lower = text.lower()
    mat = _extract_material(text)

    # 0. Unsupported mechanisms / threads
    unsupported_reasons = detect_unsupported_features(text)
    if "thread" in lower and "do not" not in lower and "unthreaded" not in lower and "without thread" not in lower:
        unsupported_reasons.append("True helical threads are outside the frozen Phase 2 unthreaded fastener scope.")
    if any(w in lower for w in ("gear", "bearing", "turbine", "automobile engine", "camshaft", "turbine assembly")):
        unsupported_reasons.append("Complex mechanical gears, bearings, and multi-part assemblies are unsupported.")
    if unsupported_reasons:
        return FeatureDesignSpecification(
            status="unsupported",
            name="Unsupported Request",
            material=mat,
            validation_errors=unsupported_reasons,
            clarification_questions=[unsupported_reasons[0]],
        )

    # 1. Ambiguous/Invalid Regression: "100 mm x 5 mm with a 10 mm diameter hole" (missing thickness & hole > width)
    m_2d_plate = re.search(
        r"(?:rectangular\s+)?plate[^\d-]*?(-?\d+(?:\.\d+)?)\s*(?:mm)?\s*[x×by]+\s*(-?\d+(?:\.\d+)?)\s*(?:mm)?(?:\s|$|,|\.)",
        lower,
    )
    m_3d_plate = re.search(
        r"(?:rectangular\s+|mounting\s+)?plate[^\d-]*?(-?\d+(?:\.\d+)?)\s*(?:mm|cm|m|in)?\s*[x×]\s*(-?\d+(?:\.\d+)?)\s*(?:mm|cm|m|in)?\s*[x×]\s*(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?",
        lower,
    )
    if m_2d_plate and not m_3d_plate and "thickness" not in lower:
        l_val = float(m_2d_plate.group(1))
        w_val = float(m_2d_plate.group(2))
        errors = ["Thickness is missing (for rectangular plates, positional dimensions are Length x Width x Thickness)."]
        m_hole = re.search(r"(\d+(?:\.\d+)?)\s*(?:mm)?\s*(?:diameter\s*)?hole", lower)
        if m_hole:
            hd = float(m_hole.group(1))
            if hd > min(l_val, w_val):
                errors.append(f"A {hd:g} mm diameter hole cannot fit within a {min(l_val, w_val):g} mm wide plate.")
        return FeatureDesignSpecification(
            status="invalid" if len(errors) > 1 else "needs_clarification",
            name="Ambiguous Plate",
            units="mm",
            material=mat,
            parameters={"length": l_val, "width": w_val},
            missing_parameters=["thickness"],
            validation_errors=errors,
            clarification_questions=["Thickness is missing. " + " ".join(errors)],
        )

    # 2. Incomplete hex nut ("Make an M10 hex nut." / "Create a hexagonal nut with a central hole.")
    if ("hex" in lower or "hexagonal" in lower) and "nut" in lower and not re.search(r"across[- ]?flats", lower):
        missing = ["across_flats", "thickness", "bore_diameter"]
        return FeatureDesignSpecification(
            status="needs_clarification",
            name="Hexagonal Nut Blank",
            units="mm",
            material=mat,
            missing_parameters=missing,
            clarification_questions=[
                "What is the across-flats dimension (mm)?",
                "What is the nut thickness (mm)?",
                "What is the central bore diameter (mm)?",
            ],
        )

    # 2b. Incomplete bolt blank without dimensions
    if ("hex" in lower and "bolt" in lower) and not re.search(r"across[- ]?flats", lower):
        return FeatureDesignSpecification(
            status="needs_clarification",
            name="Hex-Head Bolt Blank",
            units="mm",
            material=mat,
            missing_parameters=["across_flats", "head_height", "shaft_diameter", "shaft_length"],
            clarification_questions=[
                "What are the head across-flats and head height (mm)?",
                "What are the cylindrical shaft diameter and length (mm)?",
            ],
        )

    # 3. Incomplete panel ("Create an electrical control panel with ventilation slots." / missing dimensions)
    if "panel" in lower and not re.search(r"\d+(?:\.\d+)?\s*(?:mm|cm|m|in)?\s*(?:[x×]|\bby\b)\s*\d", lower) and not re.search(r"(width|length)\s*(?:of|:|=)?\s*\d", lower):
        missing = ["panel_width", "panel_height", "thickness", "display_width", "display_height", "slot_width", "slot_height"]
        return FeatureDesignSpecification(
            status="needs_clarification",
            name="Control / Ventilation Panel",
            units="mm",
            material=mat,
            missing_parameters=missing,
            clarification_questions=[
                "What are the panel length, width, and thickness (mm)?",
                "What are the cutout/slot dimensions and locations (mm)?",
            ],
        )

    # 4. Hexagonal nut blank with explicit across_flats, thickness, bore
    if ("hex" in lower or "hexagonal" in lower) and "nut" in lower:
        af_m = re.search(rf"(?:across[- ]?flats[^0-9-]*{_NUM_UNIT_PAIR}|(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*across[- ]?flats)", lower)
        th_m = re.search(rf"(?:(?:thickness|thick|height)[^0-9-]*{_NUM_UNIT_PAIR}|(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*thick\b)", lower)
        bo_m = re.search(rf"(?:central\s+|through[- ]+|center\s+)?(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*(?:diameter\s*)?(?:through[- ]?)?(?:bore|hole)", lower)
        if not bo_m:
            bo_m = re.search(rf"(?:bore|hole)\s*(?:diameter)?[^0-9-]*{_NUM_UNIT_PAIR}", lower)
        if af_m and th_m and bo_m:
            af = _to_mm(af_m.group(1) or af_m.group(3), af_m.group(2) or af_m.group(4))
            th = _to_mm(th_m.group(1) or th_m.group(3), th_m.group(2) or th_m.group(4))
            bo = _to_mm(bo_m.group(1), bo_m.group(2))
            spec = FeatureDesignSpecification(
                name="Hexagonal Nut Blank",
                material=mat,
                parameters={"across_flats": af, "thickness": th, "bore_diameter": bo},
                features=[
                    FeatureDefinition(id="hex_001", name="Hexagon Profile", type="polygon_profile", parameters={"center": [0, 0, 0], "side_count": 6, "across_flats": {"parameter_ref": "across_flats"}}),
                    FeatureDefinition(id="body_001", name="Nut Extrusion", type="extrude", inputs={"profile": "hex_001"}, parameters={"distance": {"parameter_ref": "thickness"}, "direction": [0, 0, 1]}),
                    FeatureDefinition(id="bore_001", name="Central Bore", type="hole", inputs={"body": "body_001"}, parameters={"center": [0, 0, 0], "diameter": {"parameter_ref": "bore_diameter"}, "through_all": True}),
                ],
                output_bodies=["bore_001"],
            )
            val = validate_feature_specification(spec)
            if not val.valid:
                spec.status = "invalid"
                spec.validation_errors = val.errors
                spec.clarification_questions = val.errors
                return spec
            return val.normalized_spec or spec

    # 5. Unthreaded hex-head bolt blank
    if ("hex" in lower and "bolt" in lower) and re.search(r"across[- ]?flats", lower):
        af_m = re.search(rf"across[- ]?flats[^0-9-]*{_NUM_UNIT_PAIR}", lower)
        hh_m = re.search(rf"(?:head[^0-9-]*?height|height[^0-9-]*?(?:of)?)\s*{_NUM_UNIT_PAIR}", lower)
        sd_m = re.search(rf"(?:shaft|cylindrical\s+shaft)[^0-9-]*?diameter[^0-9-]*{_NUM_UNIT_PAIR}", lower)
        sl_m = re.search(rf"(?:shaft[^0-9-]*?)?length[^0-9-]*{_NUM_UNIT_PAIR}", lower)
        if af_m and hh_m and sd_m and sl_m:
            af = _to_mm(af_m.group(1), af_m.group(2))
            hh = _to_mm(hh_m.group(1), hh_m.group(2))
            sd = _to_mm(sd_m.group(1), sd_m.group(2))
            sl = _to_mm(sl_m.group(1), sl_m.group(2))
            spec = FeatureDesignSpecification(
                name="Hex-Head Bolt Blank",
                material=mat,
                parameters={"across_flats": af, "head_height": hh, "shaft_diameter": sd, "shaft_length": sl},
                features=[
                    FeatureDefinition(id="head_prof", name="Hex Head Profile", type="polygon_profile", parameters={"center": [0, 0, 0], "side_count": 6, "across_flats": {"parameter_ref": "across_flats"}}),
                    FeatureDefinition(id="head_body", name="Head Extrusion", type="extrude", inputs={"profile": "head_prof"}, parameters={"distance": {"parameter_ref": "head_height"}, "direction": [0, 0, 1]}),
                    FeatureDefinition(id="shaft_body", name="Cylindrical Shaft", type="cylinder_solid", parameters={"origin": [0, 0, {"parameter_ref": "head_height"}], "diameter": {"parameter_ref": "shaft_diameter"}, "height": {"parameter_ref": "shaft_length"}}),
                    FeatureDefinition(id="bolt_001", name="Joined Bolt Blank", type="boolean_union", inputs={"target": "head_body", "tools": ["shaft_body"]}, parameters={}),
                ],
                output_bodies=["bolt_001"],
            )
            val = validate_feature_specification(spec)
            return val.normalized_spec or spec

    # 6. Washer
    if "washer" in lower:
        od_m = re.search(rf"(?:outer\s*diameter|\bod\b)[^0-9-]*{_NUM_UNIT_PAIR}", lower)
        id_m = re.search(rf"(?:inner(?:\s+hole)?\s*diameter|bore(?:\s+diameter)?|\bid\b)[^0-9-]*{_NUM_UNIT_PAIR}", lower)
        th_m = re.search(rf"thickness[^0-9-]*{_NUM_UNIT_PAIR}", lower)
        if not (od_m and id_m and th_m):
            return FeatureDesignSpecification(
                status="needs_clarification",
                name="Flat Washer",
                units="mm",
                material=mat,
                missing_parameters=["outer_diameter", "inner_diameter", "thickness"],
                clarification_questions=["Please specify outer diameter, inner diameter, and thickness (mm) for the washer."],
            )
        if od_m and id_m and th_m:
            od = _to_mm(od_m.group(1), od_m.group(2))
            idd = _to_mm(id_m.group(1), id_m.group(2))
            th = _to_mm(th_m.group(1), th_m.group(2))
            spec = FeatureDesignSpecification(
                name="Flat Washer",
                material=mat,
                parameters={"outer_diameter": od, "inner_diameter": idd, "thickness": th},
                features=[
                    FeatureDefinition(id="outer_disc", name="Outer Washer Disc", type="cylinder_solid", parameters={"center": [0, 0, 0], "diameter": {"parameter_ref": "outer_diameter"}, "height": {"parameter_ref": "thickness"}}),
                    FeatureDefinition(id="washer_001", name="Inner Bore", type="hole", inputs={"body": "outer_disc"}, parameters={"center": [0, 0, 0], "diameter": {"parameter_ref": "inner_diameter"}, "through_all": True}),
                ],
                output_bodies=["washer_001"],
            )
            val = validate_feature_specification(spec)
            if not val.valid:
                spec.status = "invalid"
                spec.validation_errors = val.errors
                spec.clarification_questions = val.errors
                return spec
            return val.normalized_spec or spec

    # 7. Open-top hollow enclosure
    if ("enclosure" in lower or "hollow" in lower) and ("wall" in lower or "box" in lower or not re.search(r"\d", lower)):
        l_m = re.search(rf"length[^0-9-]*{_NUM_UNIT_PAIR}", lower)
        w_m = re.search(rf"width[^0-9-]*{_NUM_UNIT_PAIR}", lower)
        h_m = re.search(rf"height[^0-9-]*{_NUM_UNIT_PAIR}", lower)
        m_trip_enc = re.search(
            r"(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*(?:[x×]|\bby\b)\s*(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*(?:[x×]|\bby\b)\s*(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?",
            lower,
        )
        wt_m = re.search(rf"(?:(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*wall(?:\s+and\s+bottom)?\s*thickness|wall(?:\s+and\s+bottom)?\s*thickness[^0-9-]*{_NUM_UNIT_PAIR})", lower)
        if not wt_m and not m_trip_enc and not (l_m and w_m and h_m):
            return FeatureDesignSpecification(
                status="needs_clarification",
                name="Hollow Enclosure",
                units="mm",
                material=mat,
                missing_parameters=["length", "width", "height", "wall_thickness"],
                clarification_questions=["Please specify length, width, height, and wall thickness (mm) for the hollow enclosure."],
            )
        if wt_m and (m_trip_enc or (l_m and w_m and h_m)):
            if l_m and w_m and h_m:
                el = _to_mm(l_m.group(1), l_m.group(2))
                ew = _to_mm(w_m.group(1), w_m.group(2))
                eh = _to_mm(h_m.group(1), h_m.group(2))
            else:
                assert m_trip_enc is not None
                shared_u = m_trip_enc.group(6) or m_trip_enc.group(4) or m_trip_enc.group(2)
                el = _to_mm(m_trip_enc.group(1), m_trip_enc.group(2) or shared_u)
                ew = _to_mm(m_trip_enc.group(3), m_trip_enc.group(4) or shared_u)
                eh = _to_mm(m_trip_enc.group(5), m_trip_enc.group(6) or shared_u)
            wt = _to_mm(wt_m.group(1) or wt_m.group(3), wt_m.group(2) or wt_m.group(4))
            spec = FeatureDesignSpecification(
                name="Hollow Enclosure",
                material=mat,
                parameters={"length": el, "width": ew, "height": eh, "wall_thickness": wt},
                features=[
                    FeatureDefinition(
                        id="enclosure_001",
                        name="Hollow Box Shell",
                        type="hollow_box",
                        parameters={
                            "origin": [0, 0, 0],
                            "length": {"parameter_ref": "length"},
                            "width": {"parameter_ref": "width"},
                            "height": {"parameter_ref": "height"},
                            "wall_thickness": {"parameter_ref": "wall_thickness"},
                            "open_top": "closed" not in lower,
                        },
                    )
                ],
                output_bodies=["enclosure_001"],
            )
            val = validate_feature_specification(spec)
            if not val.valid:
                spec.status = "invalid"
                spec.validation_errors = val.errors
                spec.clarification_questions = val.errors
                return spec
            return val.normalized_spec or spec

    # 8. Feature-based Panel, Mounting Plate, or Rectangular Plate (holes, cutouts, slots, chamfer, fillet)
    if "plate" in lower or "panel" in lower or "chamfer" in lower or "fillet" in lower:
        m_panel_trip = re.search(
            r"(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*(?:[x×]|\bby\b)\s*(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*(?:[x×]|\bby\b)\s*(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?",
            lower,
        )
        l_m = re.search(rf"length[^0-9-]*{_NUM_UNIT_PAIR}", lower)
        w_m = re.search(rf"width[^0-9-]*{_NUM_UNIT_PAIR}", lower)
        t_m = re.search(rf"thickness[^0-9-]*{_NUM_UNIT_PAIR}", lower)
        if l_m and w_m and t_m:
            l_val = _to_mm(l_m.group(1), l_m.group(2))
            w_val = _to_mm(w_m.group(1), w_m.group(2))
            t_val = _to_mm(t_m.group(1), t_m.group(2))
        elif m_panel_trip:
            su = m_panel_trip.group(6) or m_panel_trip.group(4) or m_panel_trip.group(2)
            l_val = _to_mm(m_panel_trip.group(1), m_panel_trip.group(2) or su)
            w_val = _to_mm(m_panel_trip.group(3), m_panel_trip.group(4) or su)
            t_val = _to_mm(m_panel_trip.group(5), m_panel_trip.group(6) or su)
        else:
            l_val = w_val = t_val = None

        if l_val is not None and w_val is not None and t_val is not None:
            params: dict[str, float] = {"length": l_val, "width": w_val, "thickness": t_val}
            feats = [
                FeatureDefinition(id="panel_profile", name="Base Rectangle", type="rectangle_profile", parameters={"origin": [0, 0], "length": {"parameter_ref": "length"}, "width": {"parameter_ref": "width"}}),
                FeatureDefinition(id="panel_base", name="Base Extrusion", type="extrude", inputs={"profile": "panel_profile"}, parameters={"distance": {"parameter_ref": "thickness"}, "direction": [0, 0, 1]}),
            ]
            cur_id = "panel_base"

            # Single center hole
            m_single_h = re.search(rf"(?:one|1|center)\s+(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*(?:diameter\s*)?(?:center\s*)?hole", lower)
            if m_single_h:
                hd = _to_mm(m_single_h.group(1), m_single_h.group(2))
                params["hole_diameter"] = hd
                feats.append(FeatureDefinition(id="hole_center", type="hole", inputs={"body": cur_id}, parameters={"center": [l_val / 2.0, w_val / 2.0, 0.0], "diameter": {"parameter_ref": "hole_diameter"}, "through_all": True}))
                cur_id = "hole_center"

            # 4 corner mounting holes
            hd_m = re.search(rf"(?:four|4)\s+(?:corner\s+(?:mounting\s+)?holes\s+)?(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*(?:diameter\s*)?(?:corner\s*(?:mounting\s*)?)?(?:through[- ]?)?holes?", lower)
            if not hd_m:
                hd_m = re.search(rf"(?:four|4)\s+(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?", lower)
            eo_m = re.search(rf"(?:offset[^0-9-]*{_NUM_UNIT_PAIR}|(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*(?:from\s+(?:the\s+)?(?:adjacent\s+)?edges|edge\s*offset))", lower)
            if hd_m and eo_m:
                hd = _to_mm(hd_m.group(1), hd_m.group(2))
                eo_raw = eo_m.group(1) or eo_m.group(3)
                eo_u = eo_m.group(2) or eo_m.group(4)
                eo = _to_mm(eo_raw, eo_u)
                params["hole_diameter"] = hd
                params["edge_offset"] = eo
                feats.append(FeatureDefinition(id="corner_holes", type="hole_pattern", inputs={"body": cur_id}, parameters={"layout": "four_corners", "diameter": {"parameter_ref": "hole_diameter"}, "edge_offset": {"parameter_ref": "edge_offset"}, "through_all": True}))
                cur_id = "corner_holes"

            # Rectangular cutout ("60 x 40 mm display cutout at (30, 55)")
            m_cut = re.search(r"(\d+(?:\.\d+)?)\s*(?:mm)?\s*[x×]\s*(\d+(?:\.\d+)?)\s*(?:mm)?\s*(?:rectangular\s+|display\s+)?cutout(?:\s+at\s*\(\s*(-?\d+(?:\.\d+)?)\s*,\s*(-?\d+(?:\.\d+)?)\s*\))?", lower)
            if m_cut:
                cw, ch = float(m_cut.group(1)), float(m_cut.group(2))
                cx = float(m_cut.group(3)) if m_cut.group(3) else max(5.0, (l_val - cw) * 0.25)
                cy = float(m_cut.group(4)) if m_cut.group(4) else max(5.0, (w_val - ch) * 0.5)
                feats.append(FeatureDefinition(id="display_cutout", type="rectangular_cutout", inputs={"body": cur_id}, parameters={"origin": [cx, cy], "width": cw, "height": ch, "through_all": True}))
                cur_id = "display_cutout"

            # Ventilation slots ("3 ventilation slots 40 x 8 mm")
            m_slots = re.search(r"(\d+)\s+ventilation\s+slots?\s+(\d+(?:\.\d+)?)\s*(?:mm)?\s*[x×]\s*(\d+(?:\.\d+)?)\s*(?:mm)?", lower)
            if m_slots:
                n_slots = min(10, max(1, int(m_slots.group(1))))
                sl, sw = float(m_slots.group(2)), float(m_slots.group(3))
                sx = max(10.0, l_val - sl - 25.0)
                usable_y = max(10.0, w_val - 40.0)
                step_y = max(sw + 6.0, usable_y / max(1, n_slots))
                for idx in range(n_slots):
                    sy = 20.0 + idx * step_y
                    if sy + sw <= w_val - 5.0:
                        sid = f"vent_slot_{idx + 1}"
                        feats.append(FeatureDefinition(id=sid, type="slot", inputs={"body": cur_id}, parameters={"origin": [sx, sy], "length": sl, "width": sw, "axis": "x", "through_all": True}))
                        cur_id = sid

            # Chamfer / Fillet
            m_ch = re.search(rf"(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*chamfer", lower)
            if m_ch:
                feats.append(FeatureDefinition(id="chamfer_top", type="chamfer", inputs={"body": cur_id}, parameters={"distance": _to_mm(m_ch.group(1), m_ch.group(2)), "edge_selector": "all_top_edges"}))
                cur_id = "chamfer_top"
            m_fl = re.search(rf"(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*fillet", lower)
            if m_fl:
                feats.append(FeatureDefinition(id="fillet_top", type="fillet", inputs={"body": cur_id}, parameters={"radius": _to_mm(m_fl.group(1), m_fl.group(2)), "edge_selector": "all_top_edges"}))
                cur_id = "fillet_top"

            spec = FeatureDesignSpecification(
                name="Parametric Panel / Plate",
                material=mat,
                parameters=params,
                features=feats,
                output_bodies=[cur_id],
            )
            val = validate_feature_specification(spec)
            return val.normalized_spec or spec

    # 9. Circular pattern on disc ("circular pattern of 6 holes diameter 8 mm on 80 mm bolt circle on a 110 mm diameter thickness 10 mm steel disc")
    if "circular pattern" in lower:
        cnt_m = re.search(r"(\d+)\s+holes", lower)
        hd_m = re.search(rf"diameter\s+{_NUM_UNIT_PAIR}", lower)
        bcd_m = re.search(rf"(\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*(?:bolt\s+circle|pcd|bcd)", lower)
        od_m = re.search(rf"(\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*diameter\s*(?:thickness|[\d,])?", lower)
        th_m = re.search(rf"thickness\s*{_NUM_UNIT_PAIR}", lower)
        all_dia = re.findall(rf"(\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*diameter", lower)
        if cnt_m and bcd_m and th_m and len(all_dia) >= 1:
            n_h = int(cnt_m.group(1))
            hd = _to_mm(hd_m.group(1), hd_m.group(2)) if hd_m else _to_mm(all_dia[0][0], all_dia[0][1])
            bcd = _to_mm(bcd_m.group(1), bcd_m.group(2))
            od = _to_mm(all_dia[-1][0], all_dia[-1][1]) if len(all_dia) >= 2 else (bcd + 30.0)
            th = _to_mm(th_m.group(1), th_m.group(2))
            centers = [[round((bcd / 2.0) * math.cos(2 * math.pi * i / n_h), 4), round((bcd / 2.0) * math.sin(2 * math.pi * i / n_h), 4), 0.0] for i in range(n_h)]
            spec = FeatureDesignSpecification(
                name="Circular Bolt-Circle Plate",
                material=mat,
                parameters={"outer_diameter": od, "thickness": th, "hole_diameter": hd, "bolt_circle": bcd},
                features=[
                    FeatureDefinition(id="base_disc", type="cylinder_solid", parameters={"center": [0, 0, 0], "diameter": {"parameter_ref": "outer_diameter"}, "height": {"parameter_ref": "thickness"}}),
                    FeatureDefinition(id="bolt_circle_holes", type="hole_pattern", inputs={"body": "base_disc"}, parameters={"layout": "explicit_centers", "diameter": {"parameter_ref": "hole_diameter"}, "centers": centers, "through_all": True}),
                ],
                output_bodies=["bolt_circle_holes"],
            )
            val = validate_feature_specification(spec)
            return val.normalized_spec or spec

    return None


class FeaturePlannerService:
    """Orchestrates deterministic & LLM-driven schema_version='2.0' feature planning + validation."""

    def __init__(self, provider: AIProvider | None = None) -> None:
        self._provider = provider

    def _get_provider(self) -> AIProvider:
        return self._provider if self._provider is not None else get_ai_provider()

    def plan_from_text(self, prompt: str) -> tuple[FeatureDesignSpecification, dict[str, Any]]:
        clean = (prompt or "").strip()
        if not clean:
            raise ValueError("Feature prompt cannot be empty.")

        # Try deterministic strict parser first (handles reference shapes, missing dims, conflicts & exact geometry cleanly)
        det = _try_deterministic_feature_plan(clean)
        if det is not None:
            return det, {"provider": "deterministic_feature_planner", "model": "rule_engine", "repair_attempts": 0}

        provider = self._get_provider()
        if isinstance(provider, MockAIProvider):
            return (
                FeatureDesignSpecification(
                    status="needs_clarification",
                    name="Mock Feature Plan",
                    missing_parameters=["length", "width", "thickness"],
                    clarification_questions=["Please supply explicit dimensions and allowlisted feature types."],
                ),
                {"provider": provider.provider_name, "model": provider.model_name, "repair_attempts": 0},
            )

        raw_result = provider.generate_structured_json(
            prompt=build_feature_plan_prompt(clean),
            system_instruction=FEATURE_PLANNER_SYSTEM_INSTRUCTION,
        )
        return self._parse_repair_and_validate(provider, raw_result)

    def plan_from_sketch(self, image_bytes: bytes, prompt: str = "") -> tuple[FeatureDesignSpecification, dict[str, Any]]:
        cv_result = preprocess_sketch(image_bytes)
        if not cv_result.quality_report.is_acceptable:
            return (
                FeatureDesignSpecification(
                    status="needs_clarification",
                    name="Unreadable Sketch",
                    missing_parameters=["sketch_clarity"],
                    clarification_questions=cv_result.quality_report.issues or ["Sketch image could not be read reliably."],
                ),
                {"provider": "opencv_gate", "model": "cv", "repair_attempts": 0},
            )

        provider = self._get_provider()
        if not getattr(provider, "supports_vision", True) or isinstance(provider, MockAIProvider):
            return (
                FeatureDesignSpecification(
                    status="needs_clarification" if isinstance(provider, MockAIProvider) else "unsupported",
                    name="Vision Provider Unavailable",
                    validation_errors=[f"Active AI provider '{provider.provider_name}' does not support live vision feature planning."],
                ),
                {"provider": provider.provider_name, "model": provider.model_name, "repair_attempts": 0},
            )

        hint_text = (
            f"OpenCV detected hints (non-metric pixel analysis only; DO NOT convert pixels to mm): "
            f"contours={cv_result.contour_count}, circles={len(cv_result.feature_observations.detected_circles)}.\n"
            f"User note: {prompt.strip() or 'None'}"
        )
        ok, buf = cv2.imencode(".png", cv_result.original_bgr)
        img_bytes = buf.tobytes() if ok else image_bytes
        raw_result = provider.generate_structured_json(
            prompt=build_feature_plan_prompt(hint_text),
            system_instruction=FEATURE_PLANNER_SYSTEM_INSTRUCTION,
            images=[img_bytes],
        )
        return self._parse_repair_and_validate(provider, raw_result)

    def _parse_repair_and_validate(
        self,
        provider: AIProvider,
        raw_result: dict[str, Any],
    ) -> tuple[FeatureDesignSpecification, dict[str, Any]]:
        raw_text = str(raw_result.get("raw_text", ""))
        repairs = 0
        parsed_spec: FeatureDesignSpecification | None = None
        last_err = ""

        for attempt in range(3):
            try:
                obj = parse_raw_json_object(raw_text)
                obj.setdefault("schema_version", "2.0")
                obj.setdefault("representation", "feature_graph")
                parsed_spec = FeatureDesignSpecification.model_validate(obj)
                break
            except (JsonParseError, Exception) as exc:
                last_err = str(exc)
                if attempt >= 2:
                    break
                repairs += 1
                rep = provider.generate_structured_json(
                    prompt=build_feature_repair_prompt(raw_text, [last_err]),
                    system_instruction=FEATURE_PLANNER_SYSTEM_INSTRUCTION,
                )
                raw_text = str(rep.get("raw_text", ""))

        if parsed_spec is None:
            return (
                FeatureDesignSpecification(
                    status="error",
                    name="Invalid AI Feature Plan",
                    validation_errors=[f"AI returned invalid feature specification after bounded repair: {last_err}"],
                ),
                {"provider": provider.provider_name, "model": provider.model_name, "repair_attempts": repairs},
            )

        if parsed_spec.status == "ready":
            val = validate_feature_specification(parsed_spec)
            if not val.valid or val.normalized_spec is None:
                parsed_spec.status = "invalid"
                parsed_spec.validation_errors = val.errors
                parsed_spec.warnings = val.warnings
            else:
                parsed_spec = val.normalized_spec

        return parsed_spec, {"provider": provider.provider_name, "model": provider.model_name, "repair_attempts": repairs}
