"""Deterministic parser for open-front electrical enclosure prompts (with strict missing-parameter detection)."""

from __future__ import annotations

import re
from typing import Any

from app.ai.material_normalizer import detect_material_in_text
from app.ai.unit_normalizer import UNIT_TO_MM_FACTOR as UNIT_FACTOR
from app.engineering.enclosure_compiler import compile_enclosure_specification
from app.schemas.enclosure_spec import (
    CompactEnclosureCabinet,
    CompactEnclosureDoor,
    CompactEnclosureHinges,
    CompactEnclosureLockHole,
    CompactEnclosureSpecification,
)
from app.schemas.features import FeatureDesignSpecification

_NUM_UNIT = r"(-?\d+(?:\.\d+)?)\s*(mm|cm|m|inches|inch|in)?\b"
_MATERIAL_RE = re.compile(
    r"\b(aluminium|aluminum|stainless\s+steel|mild\s+steel|steel|copper|brass|titanium|abs\s+plastic|abs)\b",
    re.IGNORECASE,
)
_WORD_COUNTS = {
    "zero": 0, "one": 1, "two": 2, "three": 3, "four": 4, "five": 5, "six": 6,
}


def _to_mm(num_str: str, unit_str: str | None) -> float:
    return round(float(num_str) * UNIT_FACTOR.get((unit_str or "mm").lower(), 1.0), 6)


def _extract_named_dim(segment: str, *names: str) -> float | None:
    alt = "|".join(names)
    # Form A: "width 500 mm" or "width of 500 mm" or "width: 500 mm"
    m1 = re.search(rf"\b(?:{alt})\b\s*(?:is|of|:|=)?\s*{_NUM_UNIT}", segment, re.IGNORECASE)
    if m1:
        return _to_mm(m1.group(1), m1.group(2))
    # Form B: "500 mm width" or "500 mm wide" or "600 mm height"
    m2 = re.search(rf"{_NUM_UNIT}\s*(?:{alt})\b", segment, re.IGNORECASE)
    if m2:
        return _to_mm(m2.group(1), m2.group(2))
    return None


def try_plan_enclosure_prompt(prompt: str) -> tuple[FeatureDesignSpecification, dict[str, Any]] | None:
    """
    Parse explicit open-front electrical enclosure prompts (cabinet + door + hinges + lock hole)
    deterministically without inventing missing dimensions or confusing hinge barrel length with cabinet dimensions.
    Returns None for simple non-assembly open-top hollow boxes or unrecognized freeform wording.
    """
    text = (prompt or "").strip()
    lower = text.lower()
    mat_m = _MATERIAL_RE.search(text)
    mat = detect_material_in_text(mat_m.group(1)) or "unspecified" if mat_m else "unspecified"

    has_door_req = bool(re.search(r"\b(?:front\s+)?door\b", lower))
    has_hinge_req = bool(re.search(r"\bhinges?\b", lower))
    has_lock_req = bool(re.search(r"\b(?:lock(?:\s+through)?[-\s]*hole|(?:circular\s+)?(?:through[-\s]*)?holes?)\b", lower))
    has_open_front_req = bool(re.search(r"\bopen\s+front\b|\bfront\s+face\s+open\b|\bopen\s+along\s+(?:negative\s+)?-?\s*y\b", lower))
    is_enclosure_noun = bool(re.search(r"\benclosure\b|\bpanel\s+box\b|\bcabinet\b", lower))

    if not (is_enclosure_noun or (has_door_req and (has_hinge_req or has_lock_req))):
        return None

    # Simple Phase 2 open-top hollow box without enclosure assembly features -> defer to standard hollow_box path
    if not (has_door_req or has_hinge_req or has_lock_req or has_open_front_req):
        return None

    # Split prompt into structured component sections (supporting multiline headings + bullets as well as inline prose)
    section_map: dict[str, list[str]] = {"cabinet": [], "door": [], "hinges": [], "lock": [], "general": []}
    active_section = "general"
    for raw_line in text.splitlines():
        line = raw_line.strip()
        if not line:
            continue
        heading_m = re.match(r"^(cabinet|door|hinges?|lock(?:\s+(?:opening|hole))?)\s*:\s*(.*)$", line, re.IGNORECASE)
        if heading_m:
            h_tok = heading_m.group(1).lower()
            rest = heading_m.group(2).strip()
            if h_tok == "cabinet":
                active_section = "cabinet"
            elif h_tok == "door":
                active_section = "door"
            elif h_tok.startswith("hinge"):
                active_section = "hinges"
            elif h_tok.startswith("lock"):
                active_section = "lock"
            if rest:
                section_map[active_section].append(rest)
            continue
        section_map[active_section].append(line.lstrip("-*• ").strip())

    clauses = [c.strip() for c in re.split(r"[.;\n]+", text) if c.strip()]
    if section_map["cabinet"]:
        cab_text = ". ".join(section_map["cabinet"])
    else:
        cabinet_clauses = [
            c for c in clauses
            if not re.search(r"\b(?:door|hinges?|barrel|lock(?:\s+hole|\s+opening)?)\b", c, re.IGNORECASE)
            or re.search(r"\b(?:enclosure|panel\s+box|cabinet|external\s+body|wall\s+thickness)\b", c, re.IGNORECASE)
        ]
        cab_text = ". ".join(cabinet_clauses)

    # Extract cabinet width (X), depth (Y), height (Z), wall_thickness
    cab_w = _extract_named_dim(cab_text, "external\\s+width", "width", "wide")
    cab_d = _extract_named_dim(cab_text, "external\\s+depth", "depth", "deep")
    cab_h = _extract_named_dim(cab_text, "external\\s+height", "height", "high", "tall")

    m_trip_cab = re.search(
        r"(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*(?:wide|width)?\s*(?:[x×]|\bby\b)\s*"
        r"(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*(?:deep|depth|height)?\s*(?:[x×]|\bby\b)\s*"
        r"(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?",
        cab_text,
        re.IGNORECASE,
    )
    if (cab_w is None or cab_d is None or cab_h is None) and m_trip_cab:
        u = m_trip_cab.group(6) or m_trip_cab.group(4) or m_trip_cab.group(2)
        v1 = _to_mm(m_trip_cab.group(1), m_trip_cab.group(2) or u)
        v2 = _to_mm(m_trip_cab.group(3), m_trip_cab.group(4) or u)
        v3 = _to_mm(m_trip_cab.group(5), m_trip_cab.group(6) or u)
        cab_w = cab_w if cab_w is not None else v1
        cab_d = cab_d if cab_d is not None else v2
        cab_h = cab_h if cab_h is not None else v3

    wt_m = re.search(
        rf"(?:(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*(?:uniform\s+)?wall\s+thickness|(?:uniform\s+)?wall\s+thickness\s*(?:is|of|:|=)?\s*{_NUM_UNIT})",
        lower,
    )
    wall_t = _to_mm(wt_m.group(1) or wt_m.group(3), wt_m.group(2) or wt_m.group(4)) if wt_m else None

    # Origin (only from cabinet clauses, never from inset door origin)
    cab_origin = [0.0, 0.0, 0.0]
    m_orig = re.search(r"origin[^(\d-]*\(\s*(-?\d+(?:\.\d+)?)\s*,\s*(-?\d+(?:\.\d+)?)\s*,\s*(-?\d+(?:\.\d+)?)\s*\)", cab_text, re.IGNORECASE)
    if m_orig:
        cab_origin = [float(m_orig.group(1)), float(m_orig.group(2)), float(m_orig.group(3))]

    # Door extraction strictly from door sentence(s)
    if section_map["door"]:
        door_text = ". ".join(section_map["door"])
    else:
        door_clauses = [c for c in clauses if re.search(r"\bdoor\b", c, re.IGNORECASE) and not re.search(r"\b(?:hinges?|lock(?:\s+through)?[-\s]*hole|for\s+the\s+lock)\b", c, re.IGNORECASE)]
        door_text = ". ".join(door_clauses)
    dw = dh = dt = None
    door_origin: list[float] | None = None
    if has_door_req:
        dw = _extract_named_dim(door_text, "width", "wide")
        dh = _extract_named_dim(door_text, "height", "high")
        dt = _extract_named_dim(door_text, "thickness", "thick")
        m_dtrip = re.search(
            r"(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*(?:[x×]|\bby\b)\s*"
            r"(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*(?:[x×]|\bby\b)\s*"
            r"(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?",
            door_text,
            re.IGNORECASE,
        )
        if m_dtrip:
            u = m_dtrip.group(6) or m_dtrip.group(4) or m_dtrip.group(2)
            dw = dw if dw is not None else _to_mm(m_dtrip.group(1), m_dtrip.group(2) or u)
            dh = dh if dh is not None else _to_mm(m_dtrip.group(3), m_dtrip.group(4) or u)
            dt = dt if dt is not None else _to_mm(m_dtrip.group(5), m_dtrip.group(6) or u)
        m_do = re.search(r"door[^.;]*origin[^(\d-]*\(\s*(-?\d+(?:\.\d+)?)\s*,\s*(-?\d+(?:\.\d+)?)\s*,\s*(-?\d+(?:\.\d+)?)\s*\)", door_text, re.IGNORECASE)
        if m_do:
            door_origin = [float(m_do.group(1)), float(m_do.group(2)), float(m_do.group(3))]

    # Hinges extraction strictly from hinge segment(s), excluding joined lock clauses
    if section_map["hinges"]:
        hinge_text = ". ".join(section_map["hinges"])
    else:
        hinge_clauses = [
            re.split(r"\band\s+(?:a\s+)?[^.;]*\block\b", c, flags=re.IGNORECASE)[0]
            for c in clauses
            if re.search(r"\b(?:hinges?|barrel)\b", c, re.IGNORECASE)
        ]
        hinge_text = ". ".join(hinge_clauses)
    hinge_count = 0
    hinge_side: str = "right" if re.search(r"\bright\b", hinge_text, re.IGNORECASE) else "left"
    if cab_w is not None and not re.search(r"\b(?:left|right)\b", hinge_text, re.IGNORECASE):
        m_hx = re.search(rf"\bx\s*=\s*{_NUM_UNIT}", hinge_text, re.IGNORECASE)
        if m_hx:
            hx_mm = _to_mm(m_hx.group(1), m_hx.group(2))
            if hx_mm >= cab_origin[0] + cab_w - 1.0:
                hinge_side = "right"
    barrel_d = barrel_l = leaf_w = leaf_t = None
    z_centers: list[float] = []
    if has_hinge_req:
        m_hcnt = re.search(
            r"\b(\d+|one|two|three|four|five|six)\s+(?:(?:simplified|external|cylindrical|left(?:\s+side|-side)?|right(?:\s+side|-side)?|side)\s+)*(?:hinges?|hinge\s+barrels?|barrels?)\b",
            hinge_text,
            re.IGNORECASE,
        )
        if m_hcnt:
            tok = m_hcnt.group(1).lower()
            hinge_count = _WORD_COUNTS[tok] if tok in _WORD_COUNTS else int(tok)
        barrel_d = _extract_named_dim(hinge_text, "barrel\\s+diameter", "diameter", "dia\\.?")
        barrel_l = _extract_named_dim(hinge_text, "barrel\\s+length", "length", "height")
        z_matches = re.findall(rf"\bz\s*=\s*{_NUM_UNIT}", hinge_text, re.IGNORECASE)
        if z_matches:
            z_centers = [_to_mm(v, u) for v, u in z_matches]
        else:
            m_heights = re.search(
                r"(?:at\s+)?heights?\s+((?:-?\d+(?:\.\d+)?\s*(?:mm|cm|m|in)?(?:\s*(?:,|and)\s*)?)+)",
                hinge_text,
                re.IGNORECASE,
            )
            if m_heights:
                for val_s, u_s in re.findall(rf"(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?", m_heights.group(1), re.IGNORECASE):
                    if val_s:
                        z_centers.append(_to_mm(val_s, u_s))
        leaf_w = _extract_named_dim(hinge_text, "leaf\\s+width")
        leaf_t = _extract_named_dim(hinge_text, "leaf\\s+thickness")

    # Lock-hole extraction strictly from lock/hole segment(s), excluding joined hinge prefix
    lock_clauses = [
        re.sub(r"^.*?\b(?:hinges?|barrel)\b[^.;]*?\band\s+", "", c, flags=re.IGNORECASE)
        if re.search(r"\b(?:hinges?|barrel)\b[^.;]*?\band\s+", c, re.IGNORECASE) else c
        for c in clauses
        if re.search(r"\block\b|\b(?:through[-\s]*)?hole\b", c, re.IGNORECASE)
    ]
    lock_text = ". ".join(section_map["lock"]) if section_map["lock"] else ". ".join(lock_clauses)
    lock_d = None
    lock_xz: list[float] | None = None
    lock_dir = "y"
    if has_lock_req:
        lock_d = _extract_named_dim(lock_text, "diameter", "dia\\.?")
        if lock_d is None:
            m_ld = re.search(rf"{_NUM_UNIT}\s*(?:diameter\s+|dia\.?\s+)?(?:through[-\s]*)?(?:lock\s*)?holes?\b", lock_text, re.IGNORECASE)
            if m_ld:
                lock_d = _to_mm(m_ld.group(1), m_ld.group(2))
        m_xz_eq = re.search(rf"\bx\s*=\s*{_NUM_UNIT}[^;\n]*?\bz\s*=\s*{_NUM_UNIT}", lock_text, re.IGNORECASE)
        m_xz_pair = re.search(r"\(\s*(-?\d+(?:\.\d+)?)\s*,\s*(-?\d+(?:\.\d+)?)\s*\)", lock_text)
        if m_xz_eq:
            lock_xz = [_to_mm(m_xz_eq.group(1), m_xz_eq.group(2)), _to_mm(m_xz_eq.group(3), m_xz_eq.group(4))]
        elif m_xz_pair:
            lock_xz = [float(m_xz_pair.group(1)), float(m_xz_pair.group(2))]
        if re.search(r"\balong\s+(?:the\s+)?x\b", lock_text, re.IGNORECASE):
            lock_dir = "x"
        elif re.search(r"\balong\s+(?:the\s+)?z\b", lock_text, re.IGNORECASE):
            lock_dir = "z"

    # Assemble missing / early validation if core cabinet dimensions missing
    missing_top: list[str] = []
    questions_top: list[str] = []
    params_partial: dict[str, float] = {}
    if cab_w is not None:
        params_partial["cabinet_width"] = cab_w
    else:
        missing_top.append("cabinet_width")
    if cab_d is not None:
        params_partial["cabinet_depth"] = cab_d
    else:
        missing_top.append("cabinet_depth")
    if cab_h is not None:
        params_partial["cabinet_height"] = cab_h
    else:
        missing_top.append("cabinet_height")
    if wall_t is not None:
        params_partial["wall_thickness"] = wall_t
    else:
        missing_top.append("wall_thickness")
        questions_top.append("What is the cabinet wall thickness (mm)?")

    if cab_w is None or cab_d is None or cab_h is None or wall_t is None:
        # Also record missing requested door/hinge/lock fields honestly in one pass
        if has_door_req:
            if dw is None:
                missing_top.append("door_width")
            if dh is None:
                missing_top.append("door_height")
            if dt is None:
                missing_top.append("door_thickness")
            if dw is None or dh is None or dt is None:
                questions_top.append("What are the front door width, height, and thickness (mm)?")
        if has_hinge_req:
            if hinge_count == 0:
                missing_top.append("hinge_count")
            if barrel_d is None:
                missing_top.append("hinge_barrel_diameter")
            if barrel_l is None:
                missing_top.append("hinge_barrel_length")
            if not z_centers:
                missing_top.append("hinge_z_positions")
            if barrel_d is None or barrel_l is None or not z_centers:
                questions_top.append("What are the hinge barrel diameter, length, and vertical center positions (mm)?")
        if has_lock_req:
            if lock_d is None:
                missing_top.append("lock_hole_diameter")
            if lock_xz is None:
                missing_top.append("lock_hole_center")
            if lock_d is None or lock_xz is None:
                questions_top.append("What is the lock-hole diameter and (X, Z) center placement (mm)?")

        return (
            FeatureDesignSpecification(
                status="needs_clarification",
                name="Electrical Enclosure Assembly",
                units="mm",
                material=mat,
                parameters=params_partial,
                missing_parameters=list(dict.fromkeys(missing_top)),
                clarification_questions=list(dict.fromkeys(questions_top or ["Please specify cabinet dimensions and wall thickness (mm)."])),
            ),
            {"component_type": "electrical_enclosure", "enclosure_assembly": True},
        )

    # Reject zero/negative inputs cleanly rather than letting pydantic throw an unhandled ValueError
    if cab_w <= 0 or cab_d <= 0 or cab_h <= 0 or wall_t <= 0:
        return (
            FeatureDesignSpecification(
                status="invalid",
                name="Electrical Enclosure Assembly",
                units="mm",
                material=mat,
                validation_errors=[f"Cabinet dimensions and wall thickness must all be strictly positive (got {cab_w:g}x{cab_d:g}x{cab_h:g}, wall={wall_t:g} mm)."],
                clarification_questions=["Please supply strictly positive enclosure dimensions (mm)."],
            ),
            {"component_type": "electrical_enclosure", "enclosure_assembly": True},
        )

    compact = CompactEnclosureSpecification(
        status="ready",
        name="Electrical Enclosure Assembly",
        units="mm",
        material=mat,
        cabinet=CompactEnclosureCabinet(
            width=cab_w,
            depth=cab_d,
            height=cab_h,
            wall_thickness=wall_t,
            origin=cab_origin,
            open_face="front_y",
        ),
        door=CompactEnclosureDoor(
            enabled=has_door_req,
            width=dw,
            height=dh,
            thickness=dt,
            origin=door_origin,
        ) if has_door_req else None,
        hinges=CompactEnclosureHinges(
            enabled=has_hinge_req,
            count=hinge_count,
            side="right" if hinge_side == "right" else "left",
            barrel_diameter=barrel_d,
            barrel_length=barrel_l,
            z_centers=z_centers,
            representation="simplified_barrel_with_leaves",
            leaf_thickness=leaf_t,
            leaf_width=leaf_w,
        ) if has_hinge_req else None,
        lock_hole=CompactEnclosureLockHole(
            enabled=has_lock_req,
            diameter=lock_d,
            center_xz=lock_xz,
            direction="x" if lock_dir == "x" else ("z" if lock_dir == "z" else "y"),
            through_all=True,
        ) if has_lock_req else None,
    )
    return compile_enclosure_specification(compact)
