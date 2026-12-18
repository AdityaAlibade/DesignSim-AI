"""AI & deterministic FeatureGraph planning service (schema_version=2.0) with strict validation."""

from __future__ import annotations

import logging
import math
import re
from typing import Any

import base64
import cv2
from pydantic import ValidationError
from app.ai.enclosure_planner import try_plan_enclosure_prompt
from app.ai.feature_prompts import (
    COMPACT_ENCLOSURE_SYSTEM_INSTRUCTION,
    COMPACT_MECHANICAL_SYSTEM_INSTRUCTION,
    COMPACT_PANEL_SYSTEM_INSTRUCTION,
    FEATURE_PLANNER_SYSTEM_INSTRUCTION,
    build_compact_enclosure_prompt,
    build_compact_mechanical_prompt,
    build_compact_panel_prompt,
    build_feature_plan_prompt,
    build_feature_repair_prompt,
)
from app.ai.image_processing import preprocess_sketch
from app.ai.json_parser import JsonParseError, parse_raw_json_object
from app.ai.material_normalizer import detect_material_in_text
from app.ai.mechanical_planner import try_plan_mechanical_prompt
from app.ai.provider_factory import AIProvider, MockAIProvider, get_ai_provider
from app.ai.unit_normalizer import UNIT_TO_MM_FACTOR as UNIT_FACTOR
from app.engineering.enclosure_compiler import compile_enclosure_specification
from app.engineering.feature_compiler import compile_compact_panel
from app.engineering.feature_validator import validate_feature_specification
from app.engineering.mechanical_compiler import compile_mechanical_specification
from app.schemas.compact_spec import (
    CompactBasePanel,
    CompactCutout,
    CompactHoleGroup,
    CompactPanelSpecification,
    CompactSlotPattern,
)
from app.schemas.enclosure_spec import CompactEnclosureSpecification
from app.schemas.features import FeatureDefinition, FeatureDesignSpecification
from app.schemas.mechanical_spec import CompactMechanicalSpecification


def detect_unsupported_features(prompt: str) -> list[str]:
    """Detect mechanisms outside the bounded Phase 3 parametric scope."""
    lower = (prompt or "").lower()
    reasons: list[str] = []
    if re.search(r"\b(?:knurl(?:ing)?|manifold|impeller|turbine(?:\s+blade)?|jet\s+engine|complete\s+engine|automobile\s+engine|camshaft|crankshaft)\b", lower):
        reasons.append("Unsupported complex surface/rotating assembly feature (knurl, manifold, impeller, turbine, camshaft, or engine assembly).")
    if re.search(r"\byin[-\s]*yang\b|\b(?:engraved|carved|embossed|relief)\s+(?:symbol|logo|motif|artwork|emblem|pattern)\b|\bengrav(?:e|ed|ing)\b", lower):
        reasons.append(
            "Unsupported freeform curved or partial-depth surface engraving (such as Yin-Yang artwork): "
            "the current 31-operation CAD engine supports through/blind planar primitives, fillets, chamfers, threads, gears, panels, and enclosures rather than arbitrary curved spline/relief engraving."
        )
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
    "hollow rectangular box",
    "open top",
    "top face open",
    "open along",
    "wall thickness",
    "circular flange",
    "pitch circle",
    "bolt circle",
    "pcd",
    "annular plate",
    "central hole",
    "central bore",
    "panel box",
    "cabinet",
    "front door",
    "hinge",
    "hinges",
    "lock hole",
    "control panel",
    "electrical panel",
    "ventilation panel",
    "mounting panel",
    "mounting plate",
    "panel",
    "ventilation",
    "display cutout",
    "rectangular cutout",
    "through-cutout",
    "through cutout",
    "through-holes",
    "through holes",
    "through-hole",
    "button hole",
    "corner mounting",
    "cutout",
    "slot",
    "revolve",
    "helix",
    "sweep",
    "chamfer",
    "fillet",
    "threaded",
    "thread",
    "internal thread",
    "external thread",
    "pitch",
    "socket-head",
    "socket head",
    "cap screw",
    "countersunk",
    "screw",
    "spur gear",
    "involute",
    "gear",
    "bearing housing",
    "fastener assembly",
    "assembly",
    "yin-yang",
    "yin yang",
    "engraved",
    "engraving",
    "left-hand",
    "right-hand",
    "linear pattern",
    "rectangular pattern",
    "circular pattern",
    "boolean union",
    "boolean subtract",
    "boolean intersect",
)

_MATERIAL_RE = re.compile(r"\b(aluminium|aluminum|stainless\s+steel|mild\s+steel|steel|copper|brass|titanium|abs\s+plastic|abs)\b", re.IGNORECASE)
_NUM_UNIT_PAIR = r"(-?\d+(?:\.\d+)?)\s*(mm|cm|m|inches|inch|in)?\b"
_WORD_COUNTS: dict[str, int] = {
    "zero": 0, "one": 1, "two": 2, "three": 3, "four": 4, "five": 5,
    "six": 6, "seven": 7, "eight": 8, "nine": 9, "ten": 10,
    "eleven": 11, "twelve": 12, "thirteen": 13, "fourteen": 14, "fifteen": 15,
    "sixteen": 16, "eighteen": 18, "twenty": 20,
}
_COUNT_TOKEN_PATTERN = r"(?:\d+|zero|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|thirteen|fourteen|fifteen|sixteen|eighteen|twenty)"

_CORNER_HOLES_RE = re.compile(
    r"(?:four|4)\s+"
    r"(?:"
    r"(?:diameter\s+|ø\s*|dia\.?\s*)?(?P<dia>-?\d+(?:\.\d+)?)\s*(?P<du>mm|cm|m|in)?\s*"
    r"(?:diameter\s+)?(?:(?:corner|mounting)\s+|through[-\s]+)*holes?"
    r"|"
    r"(?:(?:corner|mounting)\s+|through[-\s]+)*holes?\s*(?:(?:of|with)\s+(?:a\s+)?)?(?:diameter\s*(?:of\s*)?|ø\s*|dia\.?\s*)?(?P<dia_s>-?\d+(?:\.\d+)?)\s*(?P<du_s>mm|cm|m|in)?(?:\s*diameter)?"
    r")"
    r"(?:[^.;]*?(?:"
    r"(?:(?:hole\s+)?centers?\s+(?:are\s+)?(?:positioned|located|placed|set|inset)?|(?:corner\s+hole\s+|center\s+)?distance)\s*"
    r"(?:of\s+|at\s+|is\s+)?(?P<eo1>-?\d+(?:\.\d+)?)\s*(?P<eu1>mm|cm|m|in)?\s*from\s+(?:the\s+)?(?:both\s+|each\s+|all\s+)?(?:adjacent\s+)?(?:panel\s+|plate\s+)?(?:edges?|sides?)"
    r"|(?:corner\s+hole\s+|edge\s+)offset\s*(?:of\s+|by\s+|is\s+|:|=)?\s*(?P<eo2>-?\d+(?:\.\d+)?)\s*(?P<eu2>mm|cm|m|in)?"
    r"|\boffset\s*(?:by\s+|of\s+|is\s+|:|=)?\s*(?P<eo3>-?\d+(?:\.\d+)?)\s*(?P<eu3>mm|cm|m|in)?(?:\s*from\s+(?:the\s+)?(?:both\s+|each\s+)?(?:adjacent\s+)?(?:panel\s+|plate\s+)?(?:edges?|sides?))?"
    r"|(?P<eo4>-?\d+(?:\.\d+)?)\s*(?P<eu4>mm|cm|m|in)?\s*from\s+(?:the\s+)?(?:both\s+|each\s+)?(?:adjacent\s+)?(?:panel\s+|plate\s+)?(?:edges?|sides?)"
    r"))?",
    re.IGNORECASE,
)

_EXPLICIT_HOLES_RE = re.compile(
    rf"(?P<cnt>{_COUNT_TOKEN_PATTERN})\s+"
    r"(?:"
    r"(?:diameter\s+|ø\s*|dia\.?\s*)?(?P<dia>-?\d+(?:\.\d+)?)\s*(?P<du>mm|cm|m|in)?\s*"
    r"(?:diameter\s+)?(?:(?:button|indicator|switch|mounting|auxiliary)\s+|through[-\s]+)*holes?"
    r"|"
    r"(?:(?:button|indicator|switch|mounting|auxiliary)\s+|through[-\s]+)*holes?\s*(?:(?:of|with)\s+(?:a\s+)?)?(?:diameter\s*(?:of\s*)?|ø\s*|dia\.?\s*)(?P<dia_s>-?\d+(?:\.\d+)?)\s*(?P<du_s>mm|cm|m|in)?"
    r")\s*"
    r"(?:located\s+|positioned\s+|centered\s+)?(?:at\s*:?\s*)"
    r"(?P<coords>(?:\(\s*-?\d+(?:\.\d+)?\s*,\s*-?\d+(?:\.\d+)?\s*\)(?:\s*(?:,\s*and|and|,)\s*)?)+)",
    re.IGNORECASE,
)

_CUTOUT_PREFIX_RE = re.compile(
    r"(?:(?:rectangular|square|display|screen|through[-\s]*)\s+)*(?:cutout|opening)(?:s)?(?:\s+(?:of|with))?\s+"
    r"(?P<w>-?\d+(?:\.\d+)?)\s*(?P<wu>mm|cm|m|in)?\s*(?:width|wide|w)?\s*(?:[x×]|\bby\b)\s*"
    r"(?P<h>-?\d+(?:\.\d+)?)\s*(?P<hu>mm|cm|m|in)?\s*(?:height|high|h|length)?"
    r"(?:\s*(?:where\s+it\s+|which\s+)?(?:start(?:s|ing)?\s+)?at\s*(?:(?:the\s+)?(?:lower[-\s]*left\s+)?(?:corner\s+|coordinate\s+|origin\s+)*)?\(\s*(?P<ox>-?\d+(?:\.\d+)?)\s*,\s*(?P<oy>-?\d+(?:\.\d+)?)\s*\))?",
    re.IGNORECASE,
)

_CUTOUT_SUFFIX_RE = re.compile(
    r"(?P<w>-?\d+(?:\.\d+)?)\s*(?P<wu>mm|cm|m|in)?\s*(?:width\s+)?(?:[x×]|\bby\b)\s*"
    r"(?P<h>-?\d+(?:\.\d+)?)\s*(?P<hu>mm|cm|m|in)?\s*(?:height\s+)?"
    r"(?:(?:rectangular|square|display|screen|through[-\s]*)\s+)+(?:cutout|opening)"
    r"(?:\s*(?:start(?:s|ing)?\s+)?at\s*(?:(?:the\s+)?(?:lower[-\s]*left\s+)?(?:corner\s+|coordinate\s+|origin\s+)*)?\(\s*(?P<ox>-?\d+(?:\.\d+)?)\s*,\s*(?P<oy>-?\d+(?:\.\d+)?)\s*\))?",
    re.IGNORECASE,
)

_SLOTS_RE = re.compile(
    rf"(?P<cnt>{_COUNT_TOKEN_PATTERN})\s+"
    r"(?:(?P<shape>rectangular|rounded|obround)\s+)?(?:ventilation\s+|cooling\s+)?slots?"
    r"(?:\s+(?:each|of))?\s+"
    r"(?P<slen>-?\d+(?:\.\d+)?)\s*(?P<su>mm|cm|m|in)?\s*(?:width|long|length)?\s*(?:[x×]|\bby\b)\s*"
    r"(?P<swid>-?\d+(?:\.\d+)?)\s*(?P<swu>mm|cm|m|in)?\s*(?:height|wide|width)?"
    r"(?:[^.;]*?(?:start(?:s|ing)?\s+at|at)\s*(?:(?:the\s+)?(?:lower[-\s]*left\s+)?(?:corner\s+|coordinate\s+|origin\s+)*)?\(\s*(?P<sx>-?\d+(?:\.\d+)?)\s*,\s*(?P<sy>-?\d+(?:\.\d+)?)\s*\))?"
    r"(?:[^.;]*?(?P<dir>vertical|horizontal)?\s*spacing\s*(?:of\s*)?(?P<sp>-?\d+(?:\.\d+)?)\s*(?P<spu>mm|cm|m|in)?)?",
    re.IGNORECASE,
)


def _parse_count_token(token: str) -> int | None:
    t = (token or "").strip().lower()
    if t in _WORD_COUNTS:
        return _WORD_COUNTS[t]
    if t.isdigit():
        return int(t)
    return None


def _try_parse_compact_panel_prompt(text: str, lower: str, mat: str) -> FeatureDesignSpecification | None:
    """Parse arbitrary planar control/mounting panel or perforated plate specs via CompactPanelSpecification."""
    head_clause = re.split(
        r"\badd\b|\bholes?\b|\bcutout\b|\bopening\b|\bslots?\b|\bwith\s+(?:ø|\d|four|three|one|two|a\b|an\b)",
        lower,
        maxsplit=1,
    )[0]
    m_panel_trip = re.search(
        r"(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*(?:length|width)?\s*(?:[x×]|\bby\b)\s*"
        r"(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*(?:width|height)?\s*(?:[x×]|\bby\b)\s*"
        r"(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*(?:thickness|thick|height)?",
        lower,
    )
    len_m = re.search(rf"\blength[^0-9-]*{_NUM_UNIT_PAIR}", head_clause)
    wid_m = re.search(rf"\bwidth[^0-9-]*{_NUM_UNIT_PAIR}", head_clause)
    hgt_m = re.search(rf"\bheight[^0-9-]*{_NUM_UNIT_PAIR}", head_clause)
    t_m = re.search(rf"\bthickness[^0-9-]*{_NUM_UNIT_PAIR}", head_clause)

    if m_panel_trip:
        su = m_panel_trip.group(6) or m_panel_trip.group(4) or m_panel_trip.group(2)
        pw = _to_mm(m_panel_trip.group(1), m_panel_trip.group(2) or su)
        ph = _to_mm(m_panel_trip.group(3), m_panel_trip.group(4) or su)
        pt = _to_mm(m_panel_trip.group(5), m_panel_trip.group(6) or su)
    elif len_m and wid_m and t_m:
        pw = _to_mm(len_m.group(1), len_m.group(2))
        ph = _to_mm(wid_m.group(1), wid_m.group(2))
        pt = _to_mm(t_m.group(1), t_m.group(2))
    elif wid_m and hgt_m and t_m:
        pw = _to_mm(wid_m.group(1), wid_m.group(2))
        ph = _to_mm(hgt_m.group(1), hgt_m.group(2))
        pt = _to_mm(t_m.group(1), t_m.group(2))
    else:
        return None

    if pw <= 0 or ph <= 0 or pt <= 0:
        return FeatureDesignSpecification(
            status="invalid",
            name="Invalid Panel Dimensions",
            material=mat,
            validation_errors=[f"Panel dimensions must all be strictly positive (got {pw:g} x {ph:g} x {pt:g} mm)."],
        )

    if re.search(r"\b(?:zero|0(?:\.0+)?\s*mm?)\s*(?:vertical\s+|horizontal\s+)?(?:ventilation\s+)?(?:slot\s+)?spacing\b|\bspacing\s*(?:of\s*)?(?:-?\d+(?:\.\d+)?|zero)\b", lower):
        m_zero = re.search(r"(?:zero|0(?:\.0+)?)\s*(?:mm)?\s*(?:vertical\s+|horizontal\s+)?(?:ventilation\s+)?(?:slot\s+)?spacing|spacing\s*(?:of\s*)?(?P<v>-?\d+(?:\.\d+)?|zero)", lower)
        if m_zero:
            v_str = (m_zero.group("v") or "").strip().lower() if "v" in m_zero.groupdict() and m_zero.group("v") else "0"
            if v_str == "zero" or float(v_str) <= 0:
                return FeatureDesignSpecification(
                    status="invalid",
                    name="Invalid Ventilation Spacing",
                    material=mat,
                    validation_errors=["Ventilation slot spacing must be strictly positive (> 0 mm)."],
                )

    cutouts: list[CompactCutout] = []
    used_spans: list[tuple[int, int]] = []
    missing_params: list[str] = []
    clarifications: list[str] = []

    def _overlaps_span(span: tuple[int, int]) -> bool:
        return any(max(span[0], s[0]) < min(span[1], s[1]) for s in used_spans)

    for rx in (_CUTOUT_PREFIX_RE, _CUTOUT_SUFFIX_RE):
        for m in rx.finditer(lower):
            if _overlaps_span(m.span()):
                continue
            used_spans.append(m.span())
            cw = _to_mm(m.group("w"), m.group("wu"))
            ch = _to_mm(m.group("h"), m.group("hu") or m.group("wu"))
            if cw <= 0 or ch <= 0:
                return FeatureDesignSpecification(
                    status="invalid",
                    name="Invalid Cutout Dimensions",
                    material=mat,
                    validation_errors=[f"Cutout dimensions must be > 0 (got {cw:g} x {ch:g} mm)."],
                )
            if m.group("ox") is None or m.group("oy") is None:
                missing_params.append("cutout_origin")
                clarifications.append("Please specify the (X, Y) starting origin (mm) for the rectangular cutout.")
            else:
                cutouts.append(
                    CompactCutout(
                        shape="rectangle",
                        width=cw,
                        height=ch,
                        origin=[float(m.group("ox")), float(m.group("oy"))],
                        through_all=True,
                    )
                )

    hole_groups: list[CompactHoleGroup] = []
    explicit_spans: list[tuple[int, int]] = []
    explicit_idx = 0

    for m_exp in _EXPLICIT_HOLES_RE.finditer(lower):
        explicit_spans.append(m_exp.span())
        used_spans.append(m_exp.span())
        explicit_idx += 1
        cnt = _parse_count_token(m_exp.group("cnt"))
        hd = _to_mm(m_exp.group("dia") or m_exp.group("dia_s"), m_exp.group("du") or m_exp.group("du_s"))
        coord_pairs = re.findall(r"\(\s*(-?\d+(?:\.\d+)?)\s*,\s*(-?\d+(?:\.\d+)?)\s*\)", m_exp.group("coords"))
        centers = [[float(x), float(y)] for x, y in coord_pairs]
        if cnt is not None and cnt != len(centers):
            return FeatureDesignSpecification(
                status="invalid",
                name="Hole Count Mismatch",
                material=mat,
                validation_errors=[f"Specified {cnt} holes but provided {len(centers)} coordinates."],
            )
        if hd <= 0:
            return FeatureDesignSpecification(
                status="invalid",
                name="Invalid Hole Diameter",
                material=mat,
                validation_errors=[f"Through-hole diameter must be > 0 (got {hd:g} mm)."],
            )
        snippet = m_exp.group(0).lower()
        gname = "mounting_holes" if "mounting" in snippet else (
            "button_holes" if "button" in snippet or explicit_idx == 1 else f"hole_group_{explicit_idx}"
        )
        hole_groups.append(
            CompactHoleGroup(
                name=gname,
                diameter=hd,
                layout="explicit_centers",
                centers=centers,
                through_all=True,
            )
        )

    for m_corner in _CORNER_HOLES_RE.finditer(lower):
        if any(max(m_corner.span()[0], s[0]) < min(m_corner.span()[1], s[1]) for s in explicit_spans):
            continue
        used_spans.append(m_corner.span())
        hd = _to_mm(m_corner.group("dia") or m_corner.group("dia_s"), m_corner.group("du") or m_corner.group("du_s"))
        eo_raw = m_corner.group("eo1") or m_corner.group("eo2") or m_corner.group("eo3") or m_corner.group("eo4")
        eo_u = m_corner.group("eu1") or m_corner.group("eu2") or m_corner.group("eu3") or m_corner.group("eu4") or m_corner.group("du") or m_corner.group("du_s")
        if eo_raw is not None and re.search(r"\b(?:hole\s+(?:boundary|edge)|boundary\s+to\s+(?:the\s+)?edge|gap\s+(?:from|to|between))\b", m_corner.group(0)):
            eo_raw = str(_to_mm(eo_raw, eo_u) + (hd / 2.0))
            eo_u = "mm"
        if eo_raw is None:
            # Also check standalone trailing sentence in prompt if user stated edge offset in next clause
            tail_eo = re.search(
                r"(?:(?:hole\s+)?centers?\s+(?:are\s+)?(?:positioned|located|placed|set|inset)\s+|(?:corner\s+hole\s+|center\s+)?distance\s*(?:from\s+(?:the\s+)?(?:both\s+|each\s+|adjacent\s+)?edges?\s*)?(?:of|is|:|=)?\s*)"
                r"(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*(?:from\s+(?:the\s+)?(?:both\s+|each\s+)?(?:adjacent\s+)?edges?)?"
                r"|\bcorner\s+hole\s+offset\s*(?:of|is|:|=)?\s*(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\b",
                lower[m_corner.start():],
            )
            if tail_eo:
                eo_raw = tail_eo.group(1) or tail_eo.group(3)
                eo_u = tail_eo.group(2) or tail_eo.group(4) or eo_u
            missing_params.append("edge_offset")
            clarifications.append("Please specify the edge offset (mm) for the four corner mounting holes.")
        else:
            eo = _to_mm(eo_raw, eo_u)
            if hd <= 0 or eo <= 0:
                return FeatureDesignSpecification(
                    status="invalid",
                    name="Invalid Mounting Hole Parameters",
                    material=mat,
                    validation_errors=[f"Corner hole diameter ({hd:g} mm) and edge offset ({eo:g} mm) must be > 0."],
                )
            hole_groups.append(
                CompactHoleGroup(
                    name="corner_holes",
                    diameter=hd,
                    layout="four_corners",
                    edge_offset=eo,
                    through_all=True,
                )
            )
        break

    # Single center hole when not already covered by explicit centers
    m_single_h = re.search(
        r"(?:"
        r"(?:one|1|a\s+central|a\s+center|central|center)\s+(?:diameter\s+|ø\s*|dia\.?\s*)?(?P<d1>-?\d+(?:\.\d+)?)\s*(?P<u1>mm|cm|m|in)?\s*(?:diameter\s*)?(?:center\s+|central\s+)?(?:through[-\s]*)?hole"
        r"|"
        r"(?:one|1|a|the)?\s*(?:central\s+|center\s+)?(?:through[-\s]*)?hole\s+(?:(?:of|with)\s+(?:a\s+)?)?(?:diameter\s*(?:of\s*)?|ø\s*|dia\.?\s*)(?P<d2>-?\d+(?:\.\d+)?)\s*(?P<u2>mm|cm|m|in)?(?:\s*(?:through\s+the\s+|in\s+the\s+)?(?:center|central))?"
        r")",
        lower,
    )
    if m_single_h and not any(max(m_single_h.span()[0], s[0]) < min(m_single_h.span()[1], s[1]) for s in used_spans):
        hd = _to_mm(m_single_h.group("d1") or m_single_h.group("d2"), m_single_h.group("u1") or m_single_h.group("u2"))
        used_spans.append(m_single_h.span())
        if hd <= 0:
            return FeatureDesignSpecification(
                status="invalid",
                name="Invalid Center Hole Diameter",
                material=mat,
                validation_errors=[f"Center hole diameter must be > 0 (got {hd:g} mm)."],
            )
        hole_groups.append(
            CompactHoleGroup(
                name="hole_center",
                diameter=hd,
                layout="explicit_centers",
                centers=[[round(pw / 2.0, 6), round(ph / 2.0, 6)]],
                through_all=True,
            )
        )

    slot_patterns: list[CompactSlotPattern] = []
    for m_slot in _SLOTS_RE.finditer(lower):
        cnt = _parse_count_token(m_slot.group("cnt"))
        if cnt is None or cnt < 1:
            return FeatureDesignSpecification(
                status="invalid",
                name="Invalid Slot Count",
                material=mat,
                validation_errors=["Ventilation slot count must be an integer >= 1."],
            )
        sl = _to_mm(m_slot.group("slen"), m_slot.group("su"))
        sw = _to_mm(m_slot.group("swid"), m_slot.group("swu") or m_slot.group("su"))
        if sl <= 0 or sw <= 0:
            return FeatureDesignSpecification(
                status="invalid",
                name="Invalid Slot Dimensions",
                material=mat,
                validation_errors=[f"Slot dimensions must be > 0 (got {sl:g} x {sw:g} mm)."],
            )
        sx_s, sy_s = m_slot.group("sx"), m_slot.group("sy")
        sp_s, spu_s = m_slot.group("sp"), m_slot.group("spu")
        dir_word = (m_slot.group("dir") or "vertical").lower()
        dir_vec = [1.0, 0.0] if dir_word == "horizontal" else [0.0, 1.0]

        if sx_s is not None and sy_s is not None and sp_s is not None:
            sx, sy = float(sx_s), float(sy_s)
            spacing = _to_mm(sp_s, spu_s)
        elif sx_s is None and sy_s is None and sp_s is None:
            sx = max(10.0, pw - sl - 25.0)
            sy = 20.0
            usable_y = max(10.0, ph - 40.0)
            spacing = max(sw + 6.0, usable_y / max(1, cnt))
        else:
            missing_params.append("slot_pattern_origin_or_spacing")
            clarifications.append("Please specify both starting (X, Y) origin and spacing (mm) for the ventilation slots.")
            continue

        if cnt > 1 and spacing <= 0:
            return FeatureDesignSpecification(
                status="invalid",
                name="Invalid Slot Spacing",
                material=mat,
                validation_errors=[f"Slot spacing must be > 0 mm (got {spacing:g} mm)."],
            )

        shape = "rounded_end" if (m_slot.group("shape") or "rectangular").lower() in ("rounded", "obround") else "rectangle"
        slot_patterns.append(
            CompactSlotPattern(
                shape=shape,
                width=sl,
                height=sw,
                origin=[sx, sy],
                direction=dir_vec,
                spacing=spacing,
                count=cnt,
                through_all=True,
            )
        )

    if missing_params:
        return FeatureDesignSpecification(
            status="needs_clarification",
            name="Panel Clarification Required",
            material=mat,
            missing_parameters=sorted(set(missing_params)),
            clarification_questions=clarifications,
        )

    # Requested-feature completeness guard (Section 19): never silently omit requested holes/cutouts/slots and return ready
    if re.search(r"\b(?:through[-\s]*)?holes?\b", lower) and len(hole_groups) == 0:
        return None
    if re.search(r"\b(?:cutout|display\s+opening|rectangular\s+opening)\b", lower) and len(cutouts) == 0:
        return None
    if re.search(r"\bslots?\b", lower) and len(slot_patterns) == 0:
        return None

    comp_type = "ventilation_panel" if "ventilation panel" in lower else (
        "mounting_plate" if "mounting plate" in lower else "control_panel"
    )
    compact = CompactPanelSpecification(
        component_type=comp_type,
        status="ready",
        name="Parametric Control Panel" if "panel" in lower else "Parametric Plate",
        units="mm",
        material=mat,
        base=CompactBasePanel(width=pw, height=ph, thickness=pt),
        cutouts=cutouts,
        hole_groups=hole_groups,
        slot_patterns=slot_patterns,
    )
    compiled = compile_compact_panel(compact)
    if compiled.status != "ready":
        return compiled

    m_ch = re.search(rf"(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*chamfer", lower)
    m_fl = re.search(rf"(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*fillet", lower)
    if m_ch or m_fl:
        cur_id = compiled.output_bodies[-1] if compiled.output_bodies else "panel_base"
        if m_ch:
            compiled.features.append(
                FeatureDefinition(
                    id="chamfer_top",
                    type="chamfer",
                    inputs={"body": cur_id},
                    parameters={"distance": _to_mm(m_ch.group(1), m_ch.group(2)), "edge_selector": "all_top_edges"},
                )
            )
            cur_id = "chamfer_top"
        if m_fl:
            compiled.features.append(
                FeatureDefinition(
                    id="fillet_top",
                    type="fillet",
                    inputs={"body": cur_id},
                    parameters={"radius": _to_mm(m_fl.group(1), m_fl.group(2)), "edge_selector": "all_top_edges"},
                )
            )
            cur_id = "fillet_top"
        compiled.output_bodies = [cur_id]
        val_edge = validate_feature_specification(compiled)
        if not val_edge.valid or val_edge.normalized_spec is None:
            compiled.status = "invalid"
            compiled.validation_errors = val_edge.errors
            compiled.clarification_questions = val_edge.errors
            return compiled
        return val_edge.normalized_spec

    return compiled


def route_representation(prompt: str, mode: str = "auto") -> str:
    """Explicit routing between 'legacy' and 'feature_graph' modes."""
    clean_mode = (mode or "auto").strip().lower()
    if clean_mode in ("legacy", "feature_graph"):
        return clean_mode
    lower = (prompt or "").lower()
    if any(kw in lower for kw in _FEATURE_ROUTING_KEYWORDS):
        return "feature_graph"
    if re.search(r"\b(?:circular|round|annular)\b.*\b(?:plate|disc|disk)\b", lower) and re.search(r"\b(?:hole|bore)\b", lower):
        return "feature_graph"
    if re.search(r"\bm\d+(?:\.\d+)?(?:\s*[x×\*]\s*\d+(?:\.\d+)?)?\b", lower):
        return "feature_graph"
    return "legacy"


def _extract_material(text: str) -> str:
    m = _MATERIAL_RE.search(text or "")
    return detect_material_in_text(m.group(1)) or "unspecified" if m else "unspecified"


def _to_mm(num_str: str, unit_str: str | None) -> float:
    return float(num_str) * UNIT_FACTOR.get((unit_str or "mm").lower(), 1.0)


def _try_deterministic_feature_plan_with_meta(prompt: str) -> tuple[FeatureDesignSpecification, dict[str, Any]] | None:
    text = (prompt or "").strip()
    lower = text.lower()
    mat = _extract_material(text)

    # 0. Unsupported mechanisms
    unsupported_reasons = detect_unsupported_features(text)
    if unsupported_reasons:
        return (
            FeatureDesignSpecification(
                status="unsupported",
                name="Unsupported Request",
                material=mat,
                validation_errors=unsupported_reasons,
                clarification_questions=[unsupported_reasons[0]],
            ),
            {},
        )

    # 0a. Electrical enclosure assembly (open-front cabinet, door, hinges, lock hole)
    enc = try_plan_enclosure_prompt(text)
    if enc is not None:
        return enc

    # 0b. Phase 3 mechanical components & assemblies (threaded nuts/bolts, screws, gears, housings, assemblies)
    mech = try_plan_mechanical_prompt(text)
    if mech is not None:
        return mech

    spec = _try_deterministic_feature_plan(prompt)
    if spec is not None:
        return spec, {}
    return None


def _try_deterministic_feature_plan(prompt: str) -> FeatureDesignSpecification | None:
    """
    Fast deterministic planner for strictly specified engineering feature prompts,
    ambiguous plate prompts, incomplete fastener/panel prompts, and reference benchmarks.
    Returns None when prompt requires general LLM feature planning.
    """
    text = (prompt or "").strip()
    lower = text.lower()
    mat = _extract_material(text)

    # 0. Unsupported mechanisms
    unsupported_reasons = detect_unsupported_features(text)
    if unsupported_reasons:
        return FeatureDesignSpecification(
            status="unsupported",
            name="Unsupported Request",
            material=mat,
            validation_errors=unsupported_reasons,
            clarification_questions=[unsupported_reasons[0]],
        )

    # 1. Ambiguous/Invalid Regression: "100 mm x 5 mm with a 10 mm diameter hole" (missing thickness & hole > width)
    plate_head = re.split(
        r"\badd\b|\bholes?\b|\bcutout\b|\bopening\b|\bslots?\b|\bwith\s+(?:ø|\d|four|three|one|two|a\b|an\b)",
        lower,
        maxsplit=1,
    )[0]
    m_2d_plate = re.search(
        r"(?:rectangular\s+|electrical\s+|control\s+|mounting\s+)?(?:plate|panel)[^\d-]*?(-?\d+(?:\.\d+)?)\s*(?:mm)?\s*(?:[x×]|\bby\b)\s*(-?\d+(?:\.\d+)?)\s*(?:mm)?(?:\s|$|,|\.)",
        plate_head,
    )
    m_3d_plate = re.search(
        r"(?:rectangular\s+|mounting\s+|electrical\s+|control\s+|ventilation\s+)?(?:plate|panel)[^\d-]*?(-?\d+(?:\.\d+)?)\s*(?:mm|cm|m|in)?\s*(?:length|width)?\s*(?:[x×]|\bby\b)\s*(-?\d+(?:\.\d+)?)\s*(?:mm|cm|m|in)?\s*(?:width|height)?\s*(?:[x×]|\bby\b)\s*(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?",
        plate_head,
    )
    if m_2d_plate and not m_3d_plate and "thickness" not in lower and len(re.findall(r"-?\d+(?:\.\d+)?\s*(?:mm|cm|m|in)\b", plate_head)) < 3:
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
    has_panel_dims = bool(
        re.search(r"-?\d+(?:\.\d+)?\s*(?:mm|cm|m|in)?\s*(?:length|width)?\s*(?:[x×]|\bby\b)\s*-?\d", lower)
        or re.search(r"(?:width|length|span)\s*(?:of|:|=)?\s*-?\d|-?\d+(?:\.\d+)?\s*(?:mm|cm|m|in)?\s*(?:width|length|span)", lower)
        or len(re.findall(r"-?\d+(?:\.\d+)?\s*(?:mm|cm|m|in)\b", lower)) >= 3
    )
    if "panel" in lower and not has_panel_dims:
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

    # 6b. Circular Flange (central bore + optional equally spaced bolt holes on pitch circle diameter)
    if "flange" in lower and ("circular" in lower or "bore" in lower or "pcd" in lower or "pitch circle" in lower or "bolt circle" in lower):
        od_m = re.search(rf"(?:outer\s*diameter|\bod\b)\s*(?:is|of|=|:|to)?\s*{_NUM_UNIT_PAIR}", lower) or re.search(
            rf"(-?\d+(?:\.\d+)?)\s*(mm|cm|m|inches|inch|in)?\s*(?:outer\s*diameter|\bod\b)", lower
        )
        bore_m = re.search(
            rf"(?:central\s+)?(?:through[-\s]*)?(?:inner\s*diameter|bore\s*diameter|bore(?:\s+of\s+diameter)?|\bid\b)\s*(?:is|of|=|:|to)?\s*{_NUM_UNIT_PAIR}",
            lower,
        ) or re.search(
            rf"(-?\d+(?:\.\d+)?)\s*(mm|cm|m|inches|inch|in)?\s*(?:central\s+)?(?:through[-\s]*)?(?:bore|inner\s+diameter)",
            lower,
        )
        th_m = re.search(rf"(?:thickness|thick)\s*(?:is|of|=|:|to)?\s*{_NUM_UNIT_PAIR}", lower) or re.search(
            rf"(-?\d+(?:\.\d+)?)\s*(mm|cm|m|inches|inch|in)?\s*thick\b", lower
        )
        bh_re = re.compile(
            rf"(?P<cnt>{_COUNT_TOKEN_PATTERN})\s*(?:equally[-\s]+spaced\s+|evenly[-\s]+spaced\s+)?"
            r"(?:"
            rf"(?:diameter\s+|ø\s*|dia\.?\s*)?(?P<dia>-?\d+(?:\.\d+)?)\s*(?P<du>mm|cm|m|in)?\s*(?:diameter\s+)?(?:bolt[\s-]*|mounting[\s-]*)?(?:through[\s-]*)?holes?"
            r"|"
            rf"(?:bolt[\s-]*|mounting[\s-]*)?(?:through[\s-]*)?holes?\s*(?:of\s+)?(?:diameter\s*(?:of\s*)?|ø\s*|dia\.?\s*)?(?P<dia_s>-?\d+(?:\.\d+)?)\s*(?P<du_s>mm|cm|m|in)?"
            r")",
            re.IGNORECASE,
        )
        bh_m = bh_re.search(lower)
        _pcd_kw = (
            r"(?:bolt\s+pitch\s+circle\s+diameter|pitch\s+circle\s+diameter|bolt\s+circle\s+diameter|"
            r"diameter\s+of\s+(?:the\s+)?mounting\s+hole\s+circle|mounting\s+hole\s+circle\s+diameter|"
            r"(?:pitch\s+circle|bolt\s+circle)(?!\s*radius)|\bpcd\b|\bbcd\b)"
        )
        pcd_m = re.search(
            rf"{_pcd_kw}(?:\s*\([^)]+\))?\s*(?:is|of|=|:|to)?\s*{_NUM_UNIT_PAIR}",
            lower,
        ) or re.search(
            rf"(-?\d+(?:\.\d+)?)\s*(mm|cm|m|inches|inch|in)?\s*{_pcd_kw}",
            lower,
        )
        missing_flange: list[str] = []
        if not od_m:
            missing_flange.append("outer_diameter")
        if not th_m:
            missing_flange.append("thickness")
        wants_bolts = bool(bh_m or pcd_m or "bolt hole" in lower or "through-hole" in lower or "through hole" in lower)
        if wants_bolts and not bh_m:
            missing_flange.extend(["bolt_hole_count", "bolt_hole_diameter"])
        if wants_bolts and not pcd_m:
            missing_flange.append("bolt_circle_diameter")
        if missing_flange:
            return FeatureDesignSpecification(
                status="needs_clarification",
                name="Circular Flange",
                units="mm",
                material=mat,
                missing_parameters=missing_flange,
                clarification_questions=[f"Please specify {', '.join(missing_flange)} (mm) for the circular flange."],
            )
        if od_m and th_m:
            od = _to_mm(od_m.group(1), od_m.group(2))
            th = _to_mm(th_m.group(1), th_m.group(2))
            bore = _to_mm(bore_m.group(1), bore_m.group(2)) if bore_m else None
            params: dict[str, float] = {"outer_diameter": od, "outer_radius": round(od / 2.0, 6), "thickness": th}
            feats: list[FeatureDefinition] = [
                FeatureDefinition(
                    id="flange_profile",
                    name="Outer Flange Circle",
                    type="circle_profile",
                    parameters={"center": [0, 0, 0], "radius": {"parameter_ref": "outer_radius"}},
                ),
                FeatureDefinition(
                    id="flange_base",
                    name="Flange Extrusion",
                    type="extrude",
                    inputs={"profile": "flange_profile"},
                    parameters={"distance": {"parameter_ref": "thickness"}, "direction": [0, 0, 1]},
                ),
            ]
            cur_body = "flange_base"
            if bore is not None:
                params["bore_diameter"] = bore
                feats.append(
                    FeatureDefinition(
                        id="flange_bore",
                        name="Central Bore Hole",
                        type="hole",
                        inputs={"body": cur_body},
                        parameters={"center": [0, 0, 0], "diameter": {"parameter_ref": "bore_diameter"}, "through_all": True},
                    )
                )
                cur_body = "flange_bore"
            if bh_m and pcd_m:
                n_bh = _parse_count_token(bh_m.group("cnt")) or 0
                bh_dia = _to_mm(bh_m.group("dia") or bh_m.group("dia_s"), bh_m.group("du") or bh_m.group("du_s"))
                pcd = _to_mm(pcd_m.group(1), pcd_m.group(2))
                sa_m = re.search(r"start(?:ing)?\s+angle[^0-9-]*(-?\d+(?:\.\d+)?)", lower)
                start_deg = float(sa_m.group(1)) if sa_m else 0.0
                if n_bh <= 0:
                    return FeatureDesignSpecification(
                        status="invalid",
                        name="Circular Flange",
                        material=mat,
                        validation_errors=[f"Circular flange bolt_hole_count must be positive (got {n_bh})."],
                    )
                params["bolt_hole_diameter"] = bh_dia
                params["bolt_circle_diameter"] = pcd
                centers = [
                    [
                        round((pcd / 2.0) * math.cos(math.radians(start_deg + (360.0 * i / n_bh))), 6),
                        round((pcd / 2.0) * math.sin(math.radians(start_deg + (360.0 * i / n_bh))), 6),
                    ]
                    for i in range(n_bh)
                ]
                feats.append(
                    FeatureDefinition(
                        id="flange_bolt_holes",
                        name=f"Bolt Circle Pattern ({n_bh}x)",
                        type="hole_pattern",
                        inputs={"body": cur_body},
                        parameters={
                            "layout": "explicit_centers",
                            "diameter": {"parameter_ref": "bolt_hole_diameter"},
                            "centers": centers,
                            "through_all": True,
                        },
                    )
                )
                cur_body = "flange_bolt_holes"
            spec = FeatureDesignSpecification(
                name="Circular Flange",
                material=mat,
                parameters=params,
                features=feats,
                output_bodies=[cur_body],
            )
            val = validate_feature_specification(spec)
            if not val.valid or val.normalized_spec is None:
                spec.status = "invalid"
                spec.validation_errors = val.errors
                spec.clarification_questions = val.errors
                return spec
            return val.normalized_spec

    # 6c. Circular / Annular Plate with optional central through-hole
    is_circular_plate = bool(
        re.search(r"\b(?:circular|round|annular)\b(?:\s+\w+){0,2}\s+\b(?:plate|disc|disk)\b", lower)
    )
    if (
        is_circular_plate
        and "flange" not in lower
        and "circular pattern" not in lower
    ):
        od_m = re.search(rf"(?:outer\s*)?diameter\s*(?:is|of|=|:|to)?\s*{_NUM_UNIT_PAIR}", lower) or re.search(
            rf"(-?\d+(?:\.\d+)?)\s*(mm|cm|m|inches|inch|in)?\s*(?:outer\s*)?diameter", lower
        )
        rad_m = re.search(rf"\bradius\s*(?:is|of|=|:|to)?\s*{_NUM_UNIT_PAIR}", lower)
        th_m = re.search(rf"(?:thickness|thick)\s*(?:is|of|=|:|to)?\s*{_NUM_UNIT_PAIR}", lower) or re.search(
            rf"(-?\d+(?:\.\d+)?)\s*(mm|cm|m|inches|inch|in)?\s*thick\b", lower
        )
        hole_m = (
            re.search(
                rf"(?:central\s+|center\s+)?(?:through[-\s]*)?(?:hole|bore)\s*(?:of\s+)?(?:diameter\s*(?:of\s*)?|ø\s*|dia\.?\s*)?{_NUM_UNIT_PAIR}",
                lower,
            )
            or re.search(
                rf"(-?\d+(?:\.\d+)?)\s*(mm|cm|m|inches|inch|in)?\s*(?:diameter\s+)?(?:central\s+)?(?:through[-\s]*)?(?:hole|bore)\b",
                lower,
            )
        )
        wants_hole = bool(re.search(r"\b(?:hole|bore|through[-\s]*hole)\b", lower))
        missing_cplate: list[str] = []
        if not od_m and not rad_m:
            missing_cplate.append("outer_diameter")
        if not th_m:
            missing_cplate.append("thickness")
        if wants_hole and not hole_m:
            missing_cplate.append("hole_diameter")
        if missing_cplate:
            return FeatureDesignSpecification(
                status="needs_clarification",
                name="Circular Plate",
                units="mm",
                material=mat,
                missing_parameters=missing_cplate,
                clarification_questions=[f"Please specify {', '.join(missing_cplate)} (mm) for the circular plate."],
            )
        od = _to_mm(od_m.group(1), od_m.group(2)) if od_m else (2.0 * _to_mm(rad_m.group(1), rad_m.group(2)))  # type: ignore[union-attr]
        th = _to_mm(th_m.group(1), th_m.group(2))  # type: ignore[union-attr]
        c_params: dict[str, float] = {"outer_diameter": od, "outer_radius": round(od / 2.0, 6), "thickness": th}
        c_feats: list[FeatureDefinition] = [
            FeatureDefinition(
                id="plate_profile",
                name="Outer Circular Profile",
                type="circle_profile",
                parameters={"center": [0, 0, 0], "radius": {"parameter_ref": "outer_radius"}},
            ),
            FeatureDefinition(
                id="plate_base",
                name="Circular Plate Extrusion",
                type="extrude",
                inputs={"profile": "plate_profile"},
                parameters={"distance": {"parameter_ref": "thickness"}, "direction": [0, 0, 1]},
            ),
        ]
        out_id = "plate_base"
        if hole_m:
            hd = _to_mm(hole_m.group(1), hole_m.group(2))
            c_params["hole_diameter"] = hd
            c_feats.append(
                FeatureDefinition(
                    id="plate_center_hole",
                    name="Central Through-Hole",
                    type="hole",
                    inputs={"body": "plate_base"},
                    parameters={"center": [0, 0, 0], "diameter": {"parameter_ref": "hole_diameter"}, "through_all": True},
                )
            )
            out_id = "plate_center_hole"
        c_spec = FeatureDesignSpecification(
            name="Circular Plate",
            material=mat,
            parameters=c_params,
            features=c_feats,
            output_bodies=[out_id],
        )
        val = validate_feature_specification(c_spec)
        if not val.valid or val.normalized_spec is None:
            c_spec.status = "invalid"
            c_spec.validation_errors = val.errors
            c_spec.clarification_questions = val.errors
            return c_spec
        return val.normalized_spec

    # 7. Open-top hollow enclosure (simple box without door/hinge/lock assembly)
    if (
        ("enclosure" in lower or "hollow" in lower)
        and ("wall" in lower or "box" in lower or not re.search(r"\d", lower))
        and not any(w in lower for w in ("door", "hinge", "lock", "open front", "open-front"))
    ):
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

    # 8. Feature-based Panel, Mounting Plate, or Rectangular Plate (compact compiler + strict validation)
    if (
        ("plate" in lower or "panel" in lower or "chamfer" in lower or "fillet" in lower)
        and not any(w in lower for w in ("gusset", "rib", "boss", "alignment block", "stepped", "l-bracket", "flange"))
    ):
        panel_spec = _try_parse_compact_panel_prompt(text, lower, mat)
        if panel_spec is not None:
            return panel_spec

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

        # Try deterministic strict parser first (handles reference shapes, mechanical specs, missing dims & conflicts cleanly)
        det_res = _try_deterministic_feature_plan_with_meta(clean)
        if det_res is not None:
            det, extra_meta = det_res
            meta_out: dict[str, Any] = {
                "provider": "deterministic_feature_planner",
                "model": "rule_engine",
                "repair_attempts": 0,
                "response_source": "deterministic",
            }
            meta_out.update(extra_meta or {})
            return det, meta_out

        provider = self._get_provider()
        if isinstance(provider, MockAIProvider):
            return (
                FeatureDesignSpecification(
                    status="needs_clarification",
                    name="Mock Feature Plan",
                    missing_parameters=["length", "width", "thickness"],
                    clarification_questions=["Please supply explicit dimensions and allowlisted feature types."],
                ),
                {"provider": provider.provider_name, "model": provider.model_name, "repair_attempts": 0, "response_source": "mock"},
            )

        lower = clean.lower()
        if any(kw in lower for kw in ("enclosure", "panel box", "cabinet", "front door", "hinge", "lock hole")):
            enc_raw = provider.generate_structured_json(
                prompt=build_compact_enclosure_prompt(clean),
                system_instruction=COMPACT_ENCLOSURE_SYSTEM_INSTRUCTION,
                response_schema=CompactEnclosureSpecification,
            )
            try:
                enc_obj = parse_raw_json_object(str(enc_raw.get("raw_text", "")))
                enc_spec = CompactEnclosureSpecification.model_validate(enc_obj)
                compiled_enc, enc_meta = compile_enclosure_specification(enc_spec)
                out_meta: dict[str, Any] = {
                    "provider": provider.provider_name,
                    "model": provider.model_name,
                    "repair_attempts": 0,
                    "response_source": "hybrid",
                }
                out_meta.update(enc_meta)
                return compiled_enc, out_meta
            except (JsonParseError, ValidationError, Exception) as exc:
                logger.warning("Compact AI enclosure compilation failed (%s); falling back to bounded feature repair.", exc)

        if any(kw in lower for kw in ("nut", "bolt", "screw", "gear", "bearing", "washer", "assembly", "thread")):
            mech_raw = provider.generate_structured_json(
                prompt=build_compact_mechanical_prompt(clean),
                system_instruction=COMPACT_MECHANICAL_SYSTEM_INSTRUCTION,
                response_schema=CompactMechanicalSpecification,
            )
            try:
                mech_obj = parse_raw_json_object(str(mech_raw.get("raw_text", "")))
                mech_spec = CompactMechanicalSpecification.model_validate(mech_obj)
                compiled_mech, mech_meta = compile_mechanical_specification(mech_spec)
                out_meta: dict[str, Any] = {
                    "provider": provider.provider_name,
                    "model": provider.model_name,
                    "repair_attempts": 0,
                    "response_source": "hybrid",
                }
                out_meta.update(mech_meta)
                return compiled_mech, out_meta
            except (JsonParseError, ValidationError, Exception) as exc:
                logger.warning("Compact AI mechanical compilation failed (%s); falling back to bounded feature repair.", exc)

        if any(kw in lower for kw in ("panel", "mounting plate", "ventilation", "display cutout", "through-cutout")):
            compact_raw = provider.generate_structured_json(
                prompt=build_compact_panel_prompt(clean),
                system_instruction=COMPACT_PANEL_SYSTEM_INSTRUCTION,
                response_schema=CompactPanelSpecification,
            )
            try:
                compact_obj = parse_raw_json_object(str(compact_raw.get("raw_text", "")))
                compact_spec = CompactPanelSpecification.model_validate(compact_obj)
                compiled = compile_compact_panel(compact_spec)
                return compiled, {
                    "provider": provider.provider_name,
                    "model": provider.model_name,
                    "repair_attempts": 0,
                    "response_source": "hybrid",
                }
            except (JsonParseError, ValidationError, Exception) as exc:
                logger.warning("Compact AI panel compilation failed (%s); falling back to bounded feature repair.", exc)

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
