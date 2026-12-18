"""Deterministic parser for compact Phase 3 mechanical specifications & missing-parameter detection."""

from __future__ import annotations

import re
from typing import Any

from app.ai.material_normalizer import detect_material_in_text
from app.ai.unit_normalizer import UNIT_TO_MM_FACTOR as UNIT_FACTOR
from app.engineering.mechanical_compiler import compile_mechanical_specification
from app.engineering.standards import lookup_metric_standard, parse_metric_designation
from app.schemas.features import FeatureDesignSpecification
from app.schemas.mechanical_spec import (
    CompactMechanicalSpecification,
    MechanicalAssemblySpec,
    MechanicalGearSpec,
    MechanicalHousingSpec,
    MechanicalThreadSpec,
)

_NUM_UNIT = r"(-?\d+(?:\.\d+)?)\s*(mm|cm|m|inches|inch|in)?\b"
_MATERIAL_RE = re.compile(
    r"\b(aluminium|aluminum|stainless\s+steel|mild\s+steel|steel|copper|brass|titanium|abs\s+plastic|abs)\b",
    re.IGNORECASE,
)


def _to_mm(num_str: str, unit_str: str | None) -> float:
    return round(float(num_str) * UNIT_FACTOR.get((unit_str or "mm").lower(), 1.0), 6)


def _extract_material(text: str) -> str:
    m = _MATERIAL_RE.search(text or "")
    return detect_material_in_text(m.group(1)) or "unspecified" if m else "unspecified"


def _thread_detail_from_prompt(lower: str, default_when_threaded: str = "detailed") -> str:
    if "simplified" in lower:
        return "simplified"
    if any(k in lower for k in ("actual helical", "helical thread", "detailed", "actual external thread", "actual internal thread", "actual thread")):
        return "detailed"
    return default_when_threaded


def _handedness_from_prompt(lower: str) -> str:
    return "left" if re.search(r"\bleft[- ]hand(?:ed)?\b", lower) else "right"


def try_plan_mechanical_prompt(prompt: str) -> tuple[FeatureDesignSpecification, dict[str, Any]] | None:
    """Parse explicit Phase 3 mechanical prompts into validated compiled FeatureGraphs + metadata."""
    text = (prompt or "").strip()
    lower = text.lower()
    mat = _extract_material(text)

    is_unthreaded_explicit = bool(
        re.search(r"\b(unthreaded|blank|do\s+not\s+generate\s+threads|without\s+threads|smooth\s+central\s+bore)\b", lower)
    )
    has_thread_words = bool(
        re.search(r"\b(thread(?:s|ed|ing)?|helical|pitch|left[- ]hand|right[- ]hand)\b", lower)
    ) and not is_unthreaded_explicit

    # Check unsupported imperial/unknown designations when user requests a standard without custom dimensions
    m_imp = re.search(r"\b\d+/\d+\s*-\s*\d+\s*(?:unc|unf)\b", lower)
    if m_imp:
        return (
            FeatureDesignSpecification(
                status="unsupported",
                name="Unsupported Thread Standard",
                material=mat,
                validation_errors=[
                    f"Thread designation '{m_imp.group(0)}' is not in the supported ISO metric registry; specify explicit metric dimensions instead."
                ],
                clarification_questions=["Please supply explicit metric nominal diameter and pitch (mm)."],
            ),
            {"component_type": "unsupported_standard", "standards_provenance": "unsupported"},
        )

    # 1. Fastener Assembly (Bolt + Nut + Washers coaxially)
    if "assembly" in lower and "bolt" in lower and "nut" in lower:
        return _parse_fastener_assembly(text, lower, mat)

    # 2. Parametric Spur Gear
    if "gear" in lower:
        return _parse_spur_gear(text, lower, mat)

    # 3. Bearing Housing
    if "bearing housing" in lower or ("bearing" in lower and "housing" in lower):
        return _parse_bearing_housing(text, lower, mat)

    # 4. Countersunk Screw
    if "countersunk" in lower and ("screw" in lower or "bolt" in lower or "fastener" in lower):
        return _parse_countersunk_screw(text, lower, mat)

    # 5. Socket-Head Cap Screw
    if any(k in lower for k in ("socket-head", "socket head", "cap screw", "allen screw")):
        return _parse_socket_screw(text, lower, mat)

    # 6. Countersunk Washer
    if "countersunk" in lower and "washer" in lower:
        return _parse_countersunk_washer(text, lower, mat)

    # 7. Threaded Hex Nut (detailed or simplified; unthreaded blanks fall through to existing blank parser cleanly)
    if ("hex" in lower or "hexagonal" in lower or "metric" in lower or "nut" in lower) and "nut" in lower and has_thread_words:
        return _parse_threaded_nut(text, lower, mat)

    # 8. Threaded Hex Bolt (or incomplete threaded bolt / M-series bolt request)
    if ("bolt" in lower) and (has_thread_words or "create a threaded bolt" in lower or (parse_metric_designation(text) is not None and "blank" not in lower)):
        return _parse_threaded_bolt(text, lower, mat)

    return None


def _invalid_early(name: str, mat: str, errs: list[str], ctype: str) -> tuple[FeatureDesignSpecification, dict[str, Any]]:
    return (
        FeatureDesignSpecification(
            status="invalid",
            name=name,
            units="mm",
            material=mat,
            validation_errors=errs,
            clarification_questions=errs,
        ),
        {"component_type": ctype, "standards_provenance": "custom_user_specified"},
    )


def _clarify_early(name: str, mat: str, missing: list[str], questions: list[str], ctype: str) -> tuple[FeatureDesignSpecification, dict[str, Any]]:
    return (
        FeatureDesignSpecification(
            status="needs_clarification",
            name=name,
            units="mm",
            material=mat,
            missing_parameters=missing,
            clarification_questions=questions,
        ),
        {"component_type": ctype, "standards_provenance": "custom_user_specified"},
    )


def _parse_fastener_assembly(text: str, lower: str, mat: str) -> tuple[FeatureDesignSpecification, dict[str, Any]]:
    # Locate bolt, nut, washer clauses cleanly
    bolt_sec_m = re.search(r"bolt\s+head.*?(?=;\s*nut|\bnut\s+across)", lower)
    nut_sec_m = re.search(r"nut\s+across.*?(?=;\s*(?:each\s+)?washer|\beach\s+washer|$)", lower)
    wash_sec_m = re.search(r"(?:each\s+)?washer\s+outer.*?(?=\.\s*align|$)", lower)

    if not (bolt_sec_m and nut_sec_m and wash_sec_m):
        return _clarify_early(
            "Fastener Assembly",
            mat,
            ["bolt_dimensions", "nut_dimensions", "washer_dimensions"],
            ["Please provide explicit bolt, nut, and washer dimensions (mm) for the assembly."],
            "fastener_assembly",
        )

    bs, ns, ws = bolt_sec_m.group(0), nut_sec_m.group(0), wash_sec_m.group(0)
    b_af = re.search(rf"across[- ]?flats\s*{_NUM_UNIT}", bs)
    b_hh = re.search(rf"head\s*height\s*{_NUM_UNIT}", bs)
    b_sd = re.search(rf"shaft\s*diameter\s*{_NUM_UNIT}", bs)
    b_sl = re.search(rf"length\s*(?:below\s*(?:the\s*)?head)?\s*(?:of\s*)?{_NUM_UNIT}", bs)

    n_af = re.search(rf"across[- ]?flats\s*{_NUM_UNIT}", ns)
    n_thk = re.search(rf"thickness\s*{_NUM_UNIT}", ns)
    n_bore = re.search(rf"bore\s*(?:diameter)?\s*{_NUM_UNIT}", ns)

    w_od = re.search(rf"outer\s*diameter\s*{_NUM_UNIT}", ws)
    w_id = re.search(rf"inner\s*diameter\s*{_NUM_UNIT}", ws)
    w_thk = re.search(rf"thickness\s*{_NUM_UNIT}", ws)

    if not all([b_af, b_hh, b_sd, b_sl, n_af, n_thk, n_bore, w_od, w_id, w_thk]):
        return _clarify_early(
            "Fastener Assembly",
            mat,
            ["bolt_dimensions", "nut_dimensions", "washer_dimensions"],
            ["Some bolt, nut, or washer assembly dimensions are missing. Please specify all component dimensions (mm)."],
            "fastener_assembly",
        )

    compact = CompactMechanicalSpecification(
        component_type="fastener_assembly",
        name="Coaxial Fastener Assembly",
        material=mat,
        assembly=MechanicalAssemblySpec(
            bolt={
                "across_flats": _to_mm(b_af.group(1), b_af.group(2)),
                "head_height": _to_mm(b_hh.group(1), b_hh.group(2)),
                "shaft_diameter": _to_mm(b_sd.group(1), b_sd.group(2)),
                "length_below_head": _to_mm(b_sl.group(1), b_sl.group(2)),
            },
            nut={
                "across_flats": _to_mm(n_af.group(1), n_af.group(2)),
                "thickness": _to_mm(n_thk.group(1), n_thk.group(2)),
                "bore_diameter": _to_mm(n_bore.group(1), n_bore.group(2)),
            },
            washer_outer_diameter=_to_mm(w_od.group(1), w_od.group(2)),
            washer_inner_diameter=_to_mm(w_id.group(1), w_id.group(2)),
            washer_thickness=_to_mm(w_thk.group(1), w_thk.group(2)),
            washer_count=2,
            detail_level="simplified",
        ),
    )
    return compile_mechanical_specification(compact)


def _parse_spur_gear(text: str, lower: str, mat: str) -> tuple[FeatureDesignSpecification, dict[str, Any]]:
    tc_m = re.search(r"(-?\d+)\s+teeth|\btooth\s*count\s*(?:of|:|=)?\s*(-?\d+)", lower)
    mod_m = re.search(rf"module\s*(?:of|:|=)?\s*{_NUM_UNIT}", lower)
    pa_m = re.search(r"pressure\s+angle\s*(?:of|:|=)?\s*(\d+(?:\.\d+)?)\s*(?:deg|degrees)?", lower)
    fw_m = re.search(rf"face\s+width\s*(?:of|:|=)?\s*{_NUM_UNIT}", lower)
    bd_m = re.search(rf"(?:central\s+)?bore(?:\s+diameter)?\s*(?:of|:|=)?\s*{_NUM_UNIT}", lower)

    if tc_m:
        tc_val = int(tc_m.group(1) or tc_m.group(2))
        if tc_val <= 0:
            return _invalid_early("Invalid Spur Gear", mat, [f"Gear tooth_count must be positive (got {tc_val})."], "spur_gear")
    else:
        tc_val = None

    mod_val = _to_mm(mod_m.group(1), mod_m.group(2)) if mod_m else None
    if mod_val is not None and mod_val <= 0:
        return _invalid_early("Invalid Spur Gear", mat, [f"Gear module must be positive (got {mod_val})."], "spur_gear")

    fw_val = _to_mm(fw_m.group(1), fw_m.group(2)) if fw_m else None
    bd_val = _to_mm(bd_m.group(1), bd_m.group(2)) if bd_m else None
    pa_val = float(pa_m.group(1)) if pa_m else 20.0

    missing: list[str] = []
    if mod_val is None:
        missing.append("module")
    if tc_val is None:
        missing.append("tooth_count")
    if fw_val is None:
        missing.append("face_width")
    if bd_val is None:
        missing.append("bore_diameter")
    if missing:
        # If the user supplied numbers with unfamiliar paraphrasing (e.g. "face thickness 14 mm"),
        # let live Ollama extract the compact mechanical spec rather than prematurely stopping here.
        if re.search(r"\d", lower):
            return None
        return _clarify_early(
            "Parametric Involute Spur Gear",
            mat,
            missing,
            [f"Please specify {', '.join(missing)} for the spur gear."],
            "spur_gear",
        )

    compact = CompactMechanicalSpecification(
        component_type="spur_gear",
        name=f"Involute Spur Gear (Z={tc_val}, m={mod_val:g})",
        material=mat,
        gear=MechanicalGearSpec(
            module=mod_val,
            tooth_count=tc_val,
            pressure_angle_deg=pa_val,
            face_width=fw_val,
            bore_diameter=bd_val,
        ),
    )
    return compile_mechanical_specification(compact)


def _extract_scoped_dim(segment: str, *labels: str) -> tuple[float, str | None] | None:
    alt = "|".join(labels)
    # Use findall and return latest match so clarification updates override earlier ambiguous tokens cleanly
    pat_after = re.compile(rf"\b(?:{alt})\b(?:\s*\([^)]+\))?\s*(?:is|of|:|=)?\s*{_NUM_UNIT}", re.IGNORECASE)
    matches = list(pat_after.finditer(segment))
    if matches:
        last = matches[-1]
        return float(last.group(1)), last.group(2)
    pat_before = re.compile(rf"{_NUM_UNIT}\s*(?:{alt})\b", re.IGNORECASE)
    matches_b = list(pat_before.finditer(segment))
    if matches_b:
        last = matches_b[-1]
        return float(last.group(1)), last.group(2)
    return None


def _parse_bearing_housing(text: str, lower: str, mat: str) -> tuple[FeatureDesignSpecification, dict[str, Any]]:
    # Split optional clarification append block so we detect unreadable clarifications cleanly
    clar_split = re.split(r"\n\s*clarification\s+provided\s+by\s+user\s*:\s*", lower, maxsplit=1)
    base_lower = clar_split[0]
    clar_tail = clar_split[1].strip() if len(clar_split) > 1 else ""

    # Flexible base dimensions extraction:
    # Supports prose triplets, inline prose, and canonical key=val pairs ("base_length=140, base_width=60, base_thickness=12")
    bl_val: float | None = None
    bw_val: float | None = None
    bt_val: float | None = None

    base_trip = re.search(
        rf"(?:(?:rectangular\s+)?(?:mounting\s+)?base(?:\s+plate)?\s*(?:of\s*|with\s*)?length\s*|base\s+(?:plate\s+)?length\s*)"
        rf"{_NUM_UNIT}\s*(?:,\s*|\s+)(?:base\s+)?width\s*{_NUM_UNIT}\s*(?:,\s*(?:and\s+)?|\s+and\s+|\s+)(?:base\s+)?thickness\s*{_NUM_UNIT}",
        lower,
    ) or re.search(
        rf"(?:rectangular\s+)?(?:mounting\s+)?base(?:\s+plate)?\s*(?:of\s*)?{_NUM_UNIT}\s*(?:[x×]|\bby\b)\s*{_NUM_UNIT}\s*(?:[x×]|\bby\b)\s*{_NUM_UNIT}",
        lower,
    )
    if base_trip:
        bl_val = _to_mm(base_trip.group(1), base_trip.group(2))
        bw_val = _to_mm(base_trip.group(3), base_trip.group(4))
        bt_val = _to_mm(base_trip.group(5), base_trip.group(6))

    # Override/supplement individually from canonical key=val or standalone labeled phrases (latest clarification wins)
    base_clauses = [
        c.strip() for c in re.split(r"[.;\n]+", lower)
        if re.search(r"\b(?:base(?:_plate)?|base_length|base_width|base_thickness)\b", c, re.IGNORECASE)
    ]
    base_scope = ". ".join(base_clauses) if base_clauses else lower
    if m_bl := _extract_scoped_dim(base_scope, "base_length", "base\\s+plate\\s+length", "base\\s+length", "length"):
        bl_val = _to_mm(str(m_bl[0]), m_bl[1])
    if m_bw := _extract_scoped_dim(base_scope, "base_width", "base\\s+plate\\s+width", "base\\s+width", "width"):
        bw_val = _to_mm(str(m_bw[0]), m_bw[1])
    if m_bt := _extract_scoped_dim(base_scope, "base_thickness", "base\\s+plate\\s+thickness", "base\\s+thickness", "thickness"):
        bt_val = _to_mm(str(m_bt[0]), m_bt[1])

    up_m = re.search(
        rf"upright\s*housing\s*body\s*(?:of\s*)?width\s*{_NUM_UNIT}\s*,\s*depth\s*{_NUM_UNIT}\s*(?:,\s*(?:and\s+)?|\s+and\s+)height\s*{_NUM_UNIT}",
        lower,
    )

    cyl_od_tup = _extract_scoped_dim(
        lower,
        "housing_outer_diameter",
        "(?:cylindrical\\s+)?housing\\s+outer\\s+diameter",
        "(?:cylindrical\\s+)?housing\\s+od",
    )
    if cyl_od_tup is None:
        m_od = re.search(rf"(?:cylindrical\s+housing|housing)[^.;\n]*?\bouter\s+diameter\s*(?:of|is|:|=)?\s*{_NUM_UNIT}", lower)
        if m_od:
            cyl_od_tup = (float(m_od.group(1)), m_od.group(2))

    ax_depth_tup = _extract_scoped_dim(lower, "housing_axial_depth", "housing_depth", "axial_depth", "axial\\s+depth", "housing\\s+depth")
    if ax_depth_tup is None:
        m_ad = re.search(rf"(?:cylindrical\s+housing|housing)[^.;\n]*?\b(?:axial\s+)?depth\s*(?:of|is|:|=)?\s*{_NUM_UNIT}", lower)
        if m_ad:
            ax_depth_tup = (float(m_ad.group(1)), m_ad.group(2))

    bore_d_tup = (
        _extract_scoped_dim(lower, "bore_diameter", "bearing\\s+bore\\s+diameter", "through[-\\s]+bore\\s+(?:of\\s+)?diameter", "central\\s+bore\\s+diameter", "concentric\\s+bore\\s+(?:of\\s+)?diameter")
    )
    if bore_d_tup is None:
        m_bd = (
            re.search(rf"(?:concentric|central|through[-\s]+|bearing)\s+bore\s*(?:of\s*)?(?:diameter\s+|dia\.?\s+)?(?:is|of|=|:)?\s*{_NUM_UNIT}", lower)
            or re.search(rf"(?:bearing\s+)?bore\s*(?:of\s+)?(?:diameter|dia\.?)\s*(?:of|is|=|:)?\s*{_NUM_UNIT}", lower)
        )
        if m_bd:
            bore_d_tup = (float(m_bd.group(1)), m_bd.group(2))

    bore_height_ref = "base_top"
    bore_z_val: float | None = None
    # Explicit "bore ... above bottom/top of base" takes precedence over upright block height
    bore_z_above = re.search(
        rf"(?:bearing\s+bore|(?:horizontal\s+)?(?:through[-\s]*)?bore|concentric\s+bore)\b[^.;\n]*?(\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*above\s*(?:the\s*)?(?:(bottom|top(?:\s+surface)?)\s+of\s+(?:the\s+)?)?base",
        lower,
    ) or re.search(
        rf"(?<!upright\shousing\s)(?:centered\s+horizontally\s+and\s+|bore[^.;\n]*?)(\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*above\s*(?:the\s*)?(?:(bottom|top(?:\s+surface)?)\s+of\s+(?:the\s+)?)?base",
        lower,
    )
    if bore_z_above:
        bore_z_val = _to_mm(bore_z_above.group(1), bore_z_above.group(2))
        ref_txt = (bore_z_above.group(3) or "").lower()
        bore_height_ref = "base_bottom" if "bottom" in ref_txt else "base_top"

    # Explicit global Z coordinate ("bore center at X=70 mm and Z=42 mm", "bore_center_height=42", "bore_center_z=42")
    m_z_coord = re.search(
        rf"(?:bore\s+center|center(?:ed)?)\b[^.;\n]*?\bz\s*(?:coordinate)?\s*(?:is|of|=|:)?\s*{_NUM_UNIT}",
        lower,
    )
    if m_z_coord:
        bore_z_val = _to_mm(m_z_coord.group(1), m_z_coord.group(2))
        bore_height_ref = "base_bottom"

    if m_bz_can := _extract_scoped_dim(
        lower,
        "bore_center_z_above_base",
        "bore_center_height",
        "bore\\s+center\\s+height",
        "bore\\s+center\\s+z\\s+coordinate",
        "bore_center_z",
    ):
        bore_z_val = _to_mm(str(m_bz_can[0]), m_bz_can[1])
        # Nominal bore_center_height in mechanical compiler output represents Z from Z=0 (base_bottom) unless "above top"
        if not bore_z_above:
            bore_height_ref = "base_bottom"

    # Early geometric conflict check: bore >= housing outer diameter (even if secondary center height wasn't provided)
    if cyl_od_tup and bore_d_tup:
        od_chk = _to_mm(str(cyl_od_tup[0]), cyl_od_tup[1])
        bd_chk = _to_mm(str(bore_d_tup[0]), bore_d_tup[1])
        if bd_chk >= od_chk:
            return _invalid_early(
                "Bearing Housing",
                mat,
                [f"Invalid bearing housing dimensions: bore diameter ({bd_chk:g} mm) cannot equal or exceed housing outer diameter ({od_chk:g} mm)."],
                "bearing_housing",
            )

    has_cyl_body = bool(cyl_od_tup and ax_depth_tup)
    has_rect_body = bool(up_m)
    missing: list[str] = []
    if bl_val is None:
        missing.append("base_length")
    if bw_val is None:
        missing.append("base_width")
    if bt_val is None:
        missing.append("base_thickness")
    if not (has_cyl_body or has_rect_body):
        if cyl_od_tup and not ax_depth_tup:
            missing.append("housing_axial_depth")
        elif ax_depth_tup and not cyl_od_tup:
            missing.append("housing_outer_diameter")
        else:
            missing.append("housing_dimensions")
    if bore_d_tup is None:
        missing.append("bore_diameter")
    if bore_z_val is None:
        missing.append("bore_center_height")

    if missing:
        partial_params: dict[str, float] = {}
        if bl_val is not None:
            partial_params["base_length"] = bl_val
        if bw_val is not None:
            partial_params["base_width"] = bw_val
        if bt_val is not None:
            partial_params["base_thickness"] = bt_val
        if cyl_od_tup is not None:
            partial_params["housing_outer_diameter"] = _to_mm(str(cyl_od_tup[0]), cyl_od_tup[1])
        if ax_depth_tup is not None:
            partial_params["housing_axial_depth"] = _to_mm(str(ax_depth_tup[0]), ax_depth_tup[1])
        if bore_d_tup is not None:
            partial_params["bore_diameter"] = _to_mm(str(bore_d_tup[0]), bore_d_tup[1])
        if bore_z_val is not None:
            partial_params["bore_center_height"] = bore_z_val

        unparsed_note = ""
        if clar_tail and not re.search(r"\d", clar_tail):
            unparsed_note = f"Clarification '{clar_tail}' did not supply recognizable numeric values for remaining fields. "
        return (
            FeatureDesignSpecification(
                status="needs_clarification",
                name="Bearing Housing",
                units="mm",
                material=mat,
                parameters=partial_params,
                missing_parameters=missing,
                clarification_questions=[
                    f"{unparsed_note}Please specify the missing bearing housing parameter(s) (mm): {', '.join(missing)}."
                ],
            ),
            {"component_type": "bearing_housing", "standards_provenance": "unmatched_clarification" if clar_tail else "missing_parameters"},
        )

    m_holes_d = (
        re.search(rf"mounting\s+(?:through[-\s]*all\s+|through[-\s]*)?holes?\s*(?:of\s*)?(?:diameter\s*)?{_NUM_UNIT}", lower)
        or re.search(rf"{_NUM_UNIT}\s*(?:diameter\s+|dia\.?\s+)?(?:through[-\s]*all\s+|vertical\s+)*mounting\s+(?:through[-\s]*)?holes?", lower)
        or re.search(rf"diameter\s*{_NUM_UNIT}\s*(?:through[-\s]*all\s+|vertical\s+)*mounting\s+(?:through[-\s]*)?holes?", lower)
    )
    if m_holes_d is None:
        if m_hd_can := _extract_scoped_dim(lower, "mounting_hole_diameter"):
            m_holes_d_val = _to_mm(str(m_hd_can[0]), m_hd_can[1])
        else:
            m_holes_d_val = None
    else:
        m_holes_d_val = _to_mm(m_holes_d.group(1), m_holes_d.group(2))

    # Extract only 2D (X, Y) hole coordinate pairs (exclude X=.., Z=.. center descriptions)
    m_hole_coords = re.findall(r"\(\s*(-?\d+(?:\.\d+)?)\s*,\s*(-?\d+(?:\.\d+)?)\s*\)", lower)

    # Check if user explicitly requested mounting holes with count mismatch or missing diameter
    word_map = {"one": 1, "two": 2, "three": 3, "four": 4, "five": 5, "six": 6}
    m_hcnt = re.search(
        r"\b(\d+|one|two|three|four|five|six)\s+(?:(?:[-+]?\d+(?:\.\d+)?\s*(?:mm|cm|m|in)?\s*)?(?:diameter\s+|dia\.?\s*|through[-\s]*all\s+|vertical\s+|countersunk\s+|base\s+)*)\bmounting\s+(?:through[-\s]*all\s+|through[-\s]*)?holes?",
        lower,
    )
    if m_hcnt:
        tok = m_hcnt.group(1).lower()
        req_cnt = word_map[tok] if tok in word_map else int(tok)
        if m_holes_d_val is None or len(m_hole_coords) != req_cnt:
            hole_missing: list[str] = []
            if m_holes_d_val is None:
                hole_missing.append("mounting_hole_diameter")
            if len(m_hole_coords) != req_cnt:
                hole_missing.append("mounting_hole_centers")
            return _clarify_early(
                "Bearing Housing",
                mat,
                hole_missing,
                [f"Expected mounting hole diameter and {req_cnt} (X, Y) coordinates on the base plate (found {len(m_hole_coords)})."],
                "bearing_housing",
            )

    fillet_m = re.search(rf"(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*fillet", lower)
    axis_m = re.search(r"(?:bore|axis)[^.;\n]*?\balong\s+(?:the\s+)?([xyz])\b", lower)
    bore_axis = axis_m.group(1).lower() if axis_m else "y"

    assert bl_val is not None and bw_val is not None and bt_val is not None and bore_d_tup is not None and bore_z_val is not None
    housing_kwargs: dict[str, Any] = {
        "base_length": bl_val,
        "base_width": bw_val,
        "base_thickness": bt_val,
        "bore_diameter": _to_mm(str(bore_d_tup[0]), bore_d_tup[1]),
        "bore_center_z_above_base": bore_z_val,
        "bore_axis": bore_axis,
        "bore_height_reference": bore_height_ref,
        "mounting_hole_diameter": m_holes_d_val,
        "mounting_hole_centers": [[float(x), float(y)] for x, y in m_hole_coords] if len(m_hole_coords) >= 1 else [],
        "fillet_radius": _to_mm(fillet_m.group(1), fillet_m.group(2)) if fillet_m else None,
    }
    if has_cyl_body and cyl_od_tup and ax_depth_tup:
        housing_kwargs["housing_shape"] = "cylindrical"
        housing_kwargs["housing_outer_diameter"] = _to_mm(str(cyl_od_tup[0]), cyl_od_tup[1])
        housing_kwargs["housing_axial_depth"] = _to_mm(str(ax_depth_tup[0]), ax_depth_tup[1])
    else:
        assert up_m is not None
        housing_kwargs["housing_shape"] = "rectangular"
        housing_kwargs["housing_width"] = _to_mm(up_m.group(1), up_m.group(2))
        housing_kwargs["housing_depth"] = _to_mm(up_m.group(3), up_m.group(4))
        housing_kwargs["housing_height"] = _to_mm(up_m.group(5), up_m.group(6))

    compact = CompactMechanicalSpecification(
        component_type="bearing_housing",
        name="Bearing Housing",
        material=mat,
        bearing_housing=MechanicalHousingSpec(**housing_kwargs),
    )
    return compile_mechanical_specification(compact)


def _parse_countersunk_screw(text: str, lower: str, mat: str) -> tuple[FeatureDesignSpecification, dict[str, Any]]:
    sd_m = re.search(rf"(?:nominal\s+)?shaft\s*diameter\s*{_NUM_UNIT}", lower)
    sl_m = re.search(rf"(?:cylindrical\s+)?shaft\s*length\s*{_NUM_UNIT}", lower)
    hd_m = re.search(rf"head\s*diameter\s*{_NUM_UNIT}", lower)
    ang_m = re.search(r"included\s+(?:countersink\s+)?angle\s*(\d+(?:\.\d+)?)\s*(?:deg|degrees)?", lower)
    if not ang_m and "angle" in lower and "included" not in lower and "half" not in lower:
        return _clarify_early(
            "Countersunk Screw",
            mat,
            ["included_angle_deg"],
            ["Please clarify whether the specified countersink angle is an included cone angle (e.g. 90 deg) or a half-angle."],
            "countersunk_screw",
        )

    if not (sd_m and sl_m and hd_m and ang_m):
        return _clarify_early(
            "Countersunk Screw",
            mat,
            ["shaft_diameter", "shaft_length", "head_diameter", "included_angle_deg"],
            ["Please specify shaft diameter, shaft length below head, head diameter, and included countersink angle."],
            "countersunk_screw",
        )

    sd = _to_mm(sd_m.group(1), sd_m.group(2))
    sl = _to_mm(sl_m.group(1), sl_m.group(2))
    hd = _to_mm(hd_m.group(1), hd_m.group(2))
    ang = float(ang_m.group(1))
    if sd <= 0 or sl <= 0 or hd <= 0:
        return _invalid_early("Invalid Countersunk Screw", mat, ["Screw diameter and length must all be > 0."], "countersunk_screw")

    params: dict[str, float] = {
        "shaft_diameter": sd,
        "shaft_length": sl,
        "head_diameter": hd,
        "included_angle_deg": ang,
    }
    daf_m = re.search(rf"(?:drive\s+recess|socket).*?across[- ]?flats\s*{_NUM_UNIT}", lower)
    ddep_m = re.search(rf"depth\s*{_NUM_UNIT}", lower)
    if daf_m and ddep_m:
        params["drive_across_flats"] = _to_mm(daf_m.group(1), daf_m.group(2))
        params["drive_depth"] = _to_mm(ddep_m.group(1), ddep_m.group(2))

    thread_spec: MechanicalThreadSpec | None = None
    p_m = re.search(rf"pitch\s*(?:of\s*)?{_NUM_UNIT}", lower)
    tl_m = re.search(rf"(?:last|threaded\s+length\s*(?:of)?)\s*{_NUM_UNIT}", lower)
    if p_m or tl_m:
        if not p_m:
            return _clarify_early("Countersunk Screw", mat, ["pitch"], ["Please specify thread pitch (mm)."], "countersunk_screw")
        p_val = _to_mm(p_m.group(1), p_m.group(2))
        tl_val = _to_mm(tl_m.group(1), tl_m.group(2)) if tl_m else sl
        if p_val <= 0 or tl_val <= 0:
            return _invalid_early("Invalid Thread Parameters", mat, ["Thread pitch and threaded length must be > 0."], "countersunk_screw")
        thread_spec = MechanicalThreadSpec(
            thread_type="external",
            nominal_diameter=sd,
            pitch=p_val,
            threaded_length=tl_val,
            handedness=_handedness_from_prompt(lower),
            detail_level=_thread_detail_from_prompt(lower, "detailed"),
        )

    compact = CompactMechanicalSpecification(
        component_type="countersunk_screw",
        name="Countersunk Head Screw",
        material=mat,
        parameters=params,
        thread=thread_spec,
    )
    return compile_mechanical_specification(compact)


def _parse_socket_screw(text: str, lower: str, mat: str) -> tuple[FeatureDesignSpecification, dict[str, Any]]:
    sd_m = re.search(rf"(?:nominal\s+)?shaft\s*diameter\s*{_NUM_UNIT}", lower)
    sl_m = re.search(rf"shaft\s*length(?:\s*below\s*(?:the\s*)?head)?\s*{_NUM_UNIT}", lower)
    hd_m = re.search(rf"head\s*diameter\s*{_NUM_UNIT}", lower)
    hh_m = re.search(rf"head\s*height\s*{_NUM_UNIT}", lower)
    saf_m = re.search(rf"socket\s*across[- ]?flats\s*{_NUM_UNIT}", lower)
    sdep_m = re.search(rf"socket\s*depth\s*{_NUM_UNIT}", lower)

    if not all([sd_m, sl_m, hd_m, hh_m, saf_m, sdep_m]):
        return _clarify_early(
            "Socket-Head Cap Screw",
            mat,
            ["shaft_diameter", "length_below_head", "head_diameter", "head_height", "socket_across_flats", "socket_depth"],
            ["Please specify shaft diameter, length below head, head diameter, head height, socket across-flats, and socket depth (mm)."],
            "socket_head_cap_screw",
        )

    sd = _to_mm(sd_m.group(1), sd_m.group(2))
    sl = _to_mm(sl_m.group(1), sl_m.group(2))
    hd = _to_mm(hd_m.group(1), hd_m.group(2))
    hh = _to_mm(hh_m.group(1), hh_m.group(2))
    saf = _to_mm(saf_m.group(1), saf_m.group(2))
    sdep = _to_mm(sdep_m.group(1), sdep_m.group(2))
    if min(sd, sl, hd, hh, saf, sdep) <= 0:
        return _invalid_early("Invalid Socket Screw", mat, ["All screw and socket dimensions must be strictly positive."], "socket_head_cap_screw")

    thread_spec: MechanicalThreadSpec | None = None
    p_m = re.search(rf"pitch\s*(?:of\s*)?{_NUM_UNIT}", lower)
    tl_m = re.search(rf"(?:last|threaded\s+length\s*(?:of)?)\s*{_NUM_UNIT}", lower)
    if p_m or tl_m or "thread" in lower:
        if not p_m:
            return _clarify_early("Socket-Head Cap Screw", mat, ["pitch"], ["Please specify thread pitch (mm)."], "socket_head_cap_screw")
        p_val = _to_mm(p_m.group(1), p_m.group(2))
        tl_val = _to_mm(tl_m.group(1), tl_m.group(2)) if tl_m else sl
        if p_val <= 0 or tl_val <= 0:
            return _invalid_early("Invalid Thread Parameters", mat, ["Thread pitch and threaded length must be > 0."], "socket_head_cap_screw")
        thread_spec = MechanicalThreadSpec(
            thread_type="external",
            nominal_diameter=sd,
            pitch=p_val,
            threaded_length=tl_val,
            handedness=_handedness_from_prompt(lower),
            detail_level=_thread_detail_from_prompt(lower, "detailed"),
        )

    compact = CompactMechanicalSpecification(
        component_type="socket_head_cap_screw",
        name="Socket-Head Cap Screw",
        material=mat,
        parameters={
            "shaft_diameter": sd,
            "length_below_head": sl,
            "head_diameter": hd,
            "head_height": hh,
            "socket_across_flats": saf,
            "socket_depth": sdep,
        },
        thread=thread_spec,
    )
    return compile_mechanical_specification(compact)


def _parse_countersunk_washer(text: str, lower: str, mat: str) -> tuple[FeatureDesignSpecification, dict[str, Any]]:
    od_m = re.search(rf"(?:outer\s*diameter|\bod\b)[^0-9-]*{_NUM_UNIT}", lower)
    id_m = re.search(rf"(?:inner(?:\s+hole)?\s*diameter|bore(?:\s+diameter)?|\bid\b)[^0-9-]*{_NUM_UNIT}", lower)
    th_m = re.search(rf"thickness[^0-9-]*{_NUM_UNIT}", lower)
    csk_m = re.search(rf"countersink\s*diameter[^0-9-]*{_NUM_UNIT}", lower)
    if not (od_m and id_m and th_m):
        return _clarify_early(
            "Countersunk Washer",
            mat,
            ["outer_diameter", "inner_diameter", "thickness"],
            ["Please specify outer diameter, inner diameter, and thickness (mm) for the countersunk washer."],
            "countersunk_washer",
        )
    params = {
        "outer_diameter": _to_mm(od_m.group(1), od_m.group(2)),
        "inner_diameter": _to_mm(id_m.group(1), id_m.group(2)),
        "thickness": _to_mm(th_m.group(1), th_m.group(2)),
    }
    if csk_m:
        params["countersink_diameter"] = _to_mm(csk_m.group(1), csk_m.group(2))
    return compile_mechanical_specification(
        CompactMechanicalSpecification(component_type="countersunk_washer", name="Countersunk Washer", material=mat, parameters=params)
    )


def _parse_threaded_nut(text: str, lower: str, mat: str) -> tuple[FeatureDesignSpecification, dict[str, Any]]:
    af_m = re.search(rf"across[- ]?flats[^0-9-]*{_NUM_UNIT}", lower)
    th_m = re.search(rf"(?:thickness|thick|height)[^0-9-]*{_NUM_UNIT}", lower)
    nd_m = re.search(rf"nominal\s+diameter[^0-9-]*{_NUM_UNIT}", lower)
    p_m = re.search(rf"pitch\s*(?:of\s*)?{_NUM_UNIT}", lower)

    desig = parse_metric_designation(text)
    if desig and not (af_m and th_m and nd_m and p_m):
        std = lookup_metric_standard(desig[0])
        if not std.is_supported:
            return (
                FeatureDesignSpecification(status="unsupported", name="Unsupported Standard Nut", material=mat, validation_errors=[std.error or "Unsupported designation."]),
                {"component_type": "hex_nut", "standards_provenance": "unsupported"},
            )
        # Do not silently assume dimensions for ultra-brief "Make an M10 hex nut." (requires explicit thread or complete dimensions)
        if not (th_m or af_m):
            return _clarify_early(
                "Threaded Hex Nut",
                mat,
                ["across_flats", "thickness"],
                ["Please confirm across-flats and nut thickness (mm) or explicitly request nominal ISO reference dimensions."],
                "hex_nut",
            )

    if not (af_m and th_m):
        return _clarify_early(
            "Threaded Hex Nut",
            mat,
            ["across_flats", "thickness", "nominal_diameter", "pitch"],
            ["Please specify across-flats, thickness, nominal thread diameter, and pitch (mm)."],
            "hex_nut",
        )

    af = _to_mm(af_m.group(1), af_m.group(2))
    th = _to_mm(th_m.group(1), th_m.group(2))
    nd = _to_mm(nd_m.group(1), nd_m.group(2)) if nd_m else (desig[1] if desig else None)
    if p_m:
        pv = _to_mm(p_m.group(1), p_m.group(2))
    elif desig and desig[2] is not None:
        pv = desig[2]
    elif desig:
        std = lookup_metric_standard(desig[0])
        pv = std.pitch_mm
    else:
        pv = None

    if nd is None or pv is None:
        return _clarify_early("Threaded Hex Nut", mat, ["nominal_diameter", "pitch"], ["Please specify thread nominal diameter and pitch (mm)."], "hex_nut")
    if af <= 0 or th <= 0 or nd <= 0 or pv <= 0:
        return _invalid_early("Invalid Threaded Nut", mat, ["All nut and thread dimensions (across-flats, thickness, nominal_diameter, pitch) must be strictly positive."], "hex_nut")

    ch_m = re.search(rf"(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*chamfer", lower)
    chamfer_dist = _to_mm(ch_m.group(1), ch_m.group(2)) if ch_m else None

    compact = CompactMechanicalSpecification(
        component_type="hex_nut",
        name=f"Threaded Hex Nut (M{nd:g}x{pv:g})",
        material=mat,
        standards_provenance="iso_reference_nominal" if desig and not (nd_m and p_m) else "custom_user_specified",
        standard_designation=desig[0] if desig else None,
        parameters={"across_flats": af, "thickness": th},
        chamfer_distance=chamfer_dist,
        thread=MechanicalThreadSpec(
            thread_type="internal",
            designation=desig[0] if desig else f"M{nd:g}x{pv:g}",
            nominal_diameter=nd,
            pitch=pv,
            threaded_length=th,
            handedness=_handedness_from_prompt(lower),
            detail_level=_thread_detail_from_prompt(lower, "detailed"),
        ),
    )
    return compile_mechanical_specification(compact)


def _parse_threaded_bolt(text: str, lower: str, mat: str) -> tuple[FeatureDesignSpecification, dict[str, Any]]:
    af_m = re.search(rf"(?:head\s*)?across[- ]?flats[^0-9-]*{_NUM_UNIT}", lower)
    hh_m = re.search(rf"head\s*height[^0-9-]*{_NUM_UNIT}", lower)
    sd_m = re.search(rf"(?:nominal\s+)?shaft\s*diameter[^0-9-]*{_NUM_UNIT}", lower)
    sl_m = re.search(rf"(?:shaft\s*)?length(?:\s*below\s*(?:the\s*)?head)?\s*(?:of\s*)?{_NUM_UNIT}", lower)
    p_m = re.search(rf"pitch\s*(?:of\s*)?{_NUM_UNIT}", lower)
    tl_m = re.search(rf"(?:along\s+(?:the\s+)?last|threaded\s+length\s*(?:of)?)\s*{_NUM_UNIT}", lower)

    desig = parse_metric_designation(text)
    if desig and not (af_m and hh_m and sd_m):
        std = lookup_metric_standard(desig[0])
        if not std.is_supported or not std.hex_ref:
            return _clarify_early(
                "Threaded Hex Bolt",
                mat,
                ["across_flats", "head_height", "shaft_diameter", "length_below_head", "pitch"],
                [std.error or f"Please provide head, shaft, length, and thread pitch details for '{desig[0]}'."],
                "hex_bolt",
            )
        # If user asks "Create an M10 bolt of length 40 mm." -> use documented ISO reference ONLY if length is present & pitch/head unambiguous, or clarify threaded length
        if sl_m and (tl_m or p_m or "simplified" in lower or "standard" in lower):
            af_val = _to_mm(af_m.group(1), af_m.group(2)) if af_m else std.hex_ref["across_flats"]
            hh_val = _to_mm(hh_m.group(1), hh_m.group(2)) if hh_m else std.hex_ref["head_height"]
            sd_val = _to_mm(sd_m.group(1), sd_m.group(2)) if sd_m else float(std.nominal_diameter_mm or 10.0)
            sl_val = _to_mm(sl_m.group(1), sl_m.group(2))
            p_val = _to_mm(p_m.group(1), p_m.group(2)) if p_m else float(std.pitch_mm or 1.5)
            tl_val = _to_mm(tl_m.group(1), tl_m.group(2)) if tl_m else sl_val
            compact = CompactMechanicalSpecification(
                component_type="hex_bolt",
                name=f"Threaded Hex Bolt ({std.designation})",
                material=mat,
                standards_provenance="iso_reference_nominal",
                standard_designation=std.designation,
                parameters={"across_flats": af_val, "head_height": hh_val, "shaft_diameter": sd_val, "length_below_head": sl_val},
                thread=MechanicalThreadSpec(
                    thread_type="external",
                    designation=std.designation,
                    nominal_diameter=sd_val,
                    pitch=p_val,
                    threaded_length=tl_val,
                    handedness=_handedness_from_prompt(lower),
                    detail_level=_thread_detail_from_prompt(lower, "simplified"),
                ),
            )
            return compile_mechanical_specification(compact)
        return _clarify_early(
            "Threaded Hex Bolt",
            mat,
            ["threaded_length", "head_type_or_pitch"],
            [f"For {desig[0]} bolt, please confirm head across-flats/height (or explicit ISO hex reference) and desired threaded length (mm)."],
            "hex_bolt",
        )

    if not (af_m and hh_m and sd_m and sl_m):
        if re.search(r"\d", lower) and len(re.findall(r"\d+(?:\.\d+)?", lower)) >= 2:
            return None
        return _clarify_early(
            "Threaded Hex Bolt",
            mat,
            ["across_flats", "head_height", "shaft_diameter", "length_below_head", "pitch", "threaded_length"],
            ["Please provide head across-flats, head height, shaft diameter, length below head, pitch, and threaded length (mm)."],
            "hex_bolt",
        )

    af = _to_mm(af_m.group(1), af_m.group(2))
    hh = _to_mm(hh_m.group(1), hh_m.group(2))
    sd = _to_mm(sd_m.group(1), sd_m.group(2))
    sl = _to_mm(sl_m.group(1), sl_m.group(2))
    if min(af, hh, sd, sl) <= 0:
        return _invalid_early("Invalid Bolt Dimensions", mat, ["Bolt dimensions (across_flats, head_height, shaft_diameter, length_below_head) must be > 0."], "hex_bolt")

    pv = _to_mm(p_m.group(1), p_m.group(2)) if p_m else None
    if pv is None:
        return _clarify_early("Threaded Hex Bolt", mat, ["pitch"], ["Please specify external thread pitch (mm)."], "hex_bolt")
    tl = _to_mm(tl_m.group(1), tl_m.group(2)) if tl_m else sl
    if pv <= 0 or tl <= 0:
        return _invalid_early("Invalid Thread Parameters", mat, ["Thread pitch and threaded_length must be > 0."], "hex_bolt")

    ch_m = re.search(rf"(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*chamfer", lower)
    chamfer_dist = _to_mm(ch_m.group(1), ch_m.group(2)) if ch_m else None

    compact = CompactMechanicalSpecification(
        component_type="hex_bolt",
        name=f"Threaded Hex-Head Bolt (M{sd:g}x{pv:g})",
        material=mat,
        standards_provenance="custom_user_specified",
        parameters={"across_flats": af, "head_height": hh, "shaft_diameter": sd, "length_below_head": sl},
        chamfer_distance=chamfer_dist,
        thread=MechanicalThreadSpec(
            thread_type="external",
            designation=f"M{sd:g}x{pv:g}",
            nominal_diameter=sd,
            pitch=pv,
            threaded_length=tl,
            handedness=_handedness_from_prompt(lower),
            detail_level=_thread_detail_from_prompt(lower, "detailed"),
        ),
    )
    return compile_mechanical_specification(compact)
