"""Centralized deterministic dimension convention parser and strict no-assumption guard."""

from __future__ import annotations

from dataclasses import dataclass, field
import re
from typing import Any

from app.ai.unit_normalizer import UNIT_TO_MM_FACTOR, canonicalize_unit
from app.schemas.design import DesignParameters, DesignSpecification

_UNIT_TOKEN = r"(?:millimetres?|millimeters?|mm|centimetres?|centimeters?|cm|metres?|meters?|m|inches?|inch|in)"

# Match positional triplets: "100x50x5 mm", "100 mm x 50 mm x 5 mm", "100 by 50 by 5 mm"
_POSITIONAL_3_PATTERN = re.compile(
    rf"(?<!\d)(?P<v1>[-+]?\d+(?:\.\d+)?)\s*(?P<u1>{_UNIT_TOKEN})?\s*"
    rf"(?:[x×*]|\bby\b)\s*"
    rf"(?P<v2>[-+]?\d+(?:\.\d+)?)\s*(?P<u2>{_UNIT_TOKEN})?\s*"
    rf"(?:[x×*]|\bby\b)\s*"
    rf"(?P<v3>[-+]?\d+(?:\.\d+)?)\s*(?P<u3>{_UNIT_TOKEN})?(?!\s*[x×*]\s*\d)",
    re.IGNORECASE,
)

# Match positional pairs: "100mm x 5mm", "100 x 50 mm", "100 by 50 mm"
# Excludes preceding hole count syntax ("4 x 8 mm hole", "4 x Ø8") via post-filter on hole keywords.
_POSITIONAL_2_PATTERN = re.compile(
    rf"(?<!\d)(?P<v1>[-+]?\d+(?:\.\d+)?)\s*(?P<u1>{_UNIT_TOKEN})?\s*"
    rf"(?:[x×*]|\bby\b)\s*"
    rf"(?P<prefix>ø|Ø|dia(?:meter)?\s*)?(?P<v2>[-+]?\d+(?:\.\d+)?)\s*(?P<u2>{_UNIT_TOKEN})?"
    rf"(?!\s*(?:[x×*]|\bby\b)\s*[-+]?\d)",
    re.IGNORECASE,
)

_HOLE_PAIR_SUFFIX_PATTERN = re.compile(
    r"^\s*(?:through[\s-]*)?(?:holes?|bolts?|bolt[\s-]*holes?)\b",
    re.IGNORECASE,
)

# Center / central hole detection: "one 10mm diameter hole through the center", "central 10 mm through-hole", "Ø10 mm hole in the center"
_CENTER_PHRASE_PATTERN = re.compile(
    r"(?:through\s+the\s+cent(?:er|re)|in\s+the\s+cent(?:er|re)|at\s+(?:the\s+)?cent(?:er|re)|"
    r"\bcentr(?:al|ally)\b)",
    re.IGNORECASE,
)

_SINGLE_HOLE_DIA_PATTERNS = (
    re.compile(
        rf"(?:with\s+)?(?:one|1|a|an|single|central)?\s*(?:[øØ]|diameter\s+)?(?P<val>[-+]?\d+(?:\.\d+)?)\s*(?P<unit>{_UNIT_TOKEN})?\s*"
        rf"(?:diameter\s+|dia\.?\s+)?(?:through[\s-]*)?hole\b",
        re.IGNORECASE,
    ),
    re.compile(
        rf"\b(?:hole|through[\s-]*hole|bore)\s+(?:of\s+)?(?:diameter\s+|dia\.?\s+|[øØ]\s*)?"
        rf"(?P<val>[-+]?\d+(?:\.\d+)?)\s*(?P<unit>{_UNIT_TOKEN})?\b",
        re.IGNORECASE,
    ),
)

# Explicit named scalar parameters: "length 100 mm", "width is 50 mm", "thickness = 5 mm", "diameter 100 mm", "radius 20 mm"
_NAMED_FIELD_PATTERN = re.compile(
    r"(?:(?:overall|uniform)[\s_]+)?"
    r"(?P<prefix>outer[\s_]+|inner[\s_]+(?:bore[\s_]+)?|bore[\s_]+|bolt[\s_]+hole[\s_]+|"
    r"bolt[\s_]+circle[\s_]+|hole[\s_]+|wall[\s_]+|base[\s_]+)?"
    r"(?P<field>length|width|thickness|height|radius|diameter|side|edge[\s_]+offset|pcd)\s*"
    rf"(?:is|of|=|:|to)?\s*(?P<val>[-+]?\d+(?:\.\d+)?)(?!\s*(?:%|percent\b))\s*(?P<unit>{_UNIT_TOKEN})?\b",
    re.IGNORECASE,
)

_NAMED_ADJ_PATTERN = re.compile(
    rf"(?P<val>[-+]?\d+(?:\.\d+)?)\s*(?P<unit>{_UNIT_TOKEN})?\s+"
    r"(?P<adj>long|wide|thick|tall|high)\b",
    re.IGNORECASE,
)

# Corner hole edge-offset phrasing ("positioned 15 mm from both adjacent edges", "18 mm from each edge")
# Negative lookahead avoids matching hole-boundary clearance ("from the edge of the hole").
_CORNER_EDGE_OFFSET_PATTERN = re.compile(
    r"(?:holes?|hole\s+cent(?:er|re)s?|cent(?:er|re)s?)\s+"
    r"(?:(?:positioned|located|placed|inset|spaced|offset|set)\s+)?(?:at\s+)?"
    rf"(?P<val>[-+]?\d+(?:\.\d+)?)\s*(?P<unit>{_UNIT_TOKEN})?\s+"
    r"from\s+(?:both\s+|each\s+|all\s+|every\s+|the\s+)?(?:adjacent\s+)?(?:plate\s+)?(?:edges?|sides?)(?!\s+of\b)",
    re.IGNORECASE,
)

# Circular flange PCD aliases ("pitch circle diameter (PCD) of 75 mm", "bolt pitch circle diameter 90 mm")
_PCD_NAMED_PATTERN = re.compile(
    r"(?:(?:bolt[\s_-]+)?pitch[\s_-]+circle[\s_-]+diameter|"
    r"(?:bolt|mounting[\s_-]+hole)[\s_-]+circle[\s_-]+diameter|"
    r"diameter[\s_-]+of[\s_-]+(?:the[\s_-]+)?(?:bolt|mounting[\s_-]+hole|pitch)[\s_-]+circle|"
    r"\b(?:pcd|bcd)\b)"
    r"(?:\s*\((?:pcd|bcd)\))?\s*(?:is|of|=|:|to|at)?\s*"
    rf"(?P<val>[-+]?\d+(?:\.\d+)?)(?!\s*(?:%|percent\b))\s*(?P<unit>{_UNIT_TOKEN})?\b",
    re.IGNORECASE,
)

_SUPPORTED_SHAPE_NOUN_PATTERN = re.compile(
    r"\b(?:mounting[\s_-]+plate|rectangular[\s_-]+plate|square[\s_-]+plate|circular[\s_-]+plate|"
    r"round[\s_-]+plate|circular[\s_-]+flange|hollow[\s_-]+cylinder|hollow[\s_-]+tube|hollow[\s_-]+pipe|"
    r"hollow[\s_-]+(?:rectangular[\s_-]+)?box|l[\s_-]*(?:shaped[\s_-]+)?bracket|angle[\s_-]+bracket|"
    r"plate|flange|cylinder|shaft|box|cube|disc|disk|sphere|pipe|tube|"
    r"gear|turbine|assembly|manifold|impeller|washer|nut|bolt|screw|enclosure)\b",
    re.IGNORECASE,
)

_GENERIC_AMBIGUOUS_NOUN_PATTERN = re.compile(
    r"\b(?:model|part|object|shape|piece|component|item|geometry|thing|structure|solid)\b",
    re.IGNORECASE,
)

_EXPLICIT_MODEL_PATTERNS: list[tuple[re.Pattern[str], str]] = [
    (re.compile(r"\bhollow[\s_-]+cylinder\b", re.IGNORECASE), "hollow_cylinder"),
    (re.compile(r"\b(?:circular[\s_-]+flange|flange)\b", re.IGNORECASE), "circular_flange"),
    (re.compile(r"\b(?:circular[\s_-]+plate|round[\s_-]+plate|circular[\s_-]+disc|circular[\s_-]+disk)\b", re.IGNORECASE), "circular_plate"),
    (re.compile(r"\bsquare[\s_-]+plate\b", re.IGNORECASE), "square_plate"),
    (re.compile(r"\bmounting[\s_-]+plate\b", re.IGNORECASE), "mounting_plate"),
    (re.compile(r"\brectangular[\s_-]+plate\b", re.IGNORECASE), "rectangular_plate"),
    (re.compile(r"\b(?:l[\s_-]*(?:shaped[\s_-]+)?bracket|angle[\s_-]+bracket)\b", re.IGNORECASE), "l_bracket"),
    (re.compile(r"\b(?:rectangular[\s_-]+)?box\b", re.IGNORECASE), "box"),
    (re.compile(r"\b(?:solid[\s_-]+)?(?:cylinder|shaft)\b", re.IGNORECASE), "cylinder"),
]

SUPPORTED_DIMENSION_CONVENTIONS: dict[str, tuple[str, ...]] = {
    "rectangular_plate": ("length", "width", "thickness"),
    "mounting_plate": ("length", "width", "thickness"),
    "square_plate": ("side", "thickness"),
    "box": ("length", "width", "height"),
    "circular_plate": ("diameter", "thickness"),
    "cylinder": ("diameter", "height"),
    "hollow_cylinder": ("outer_diameter", "inner_diameter", "height"),
    "l_bracket": ("length", "width", "height", "thickness"),
    "circular_flange": ("outer_diameter", "bore_diameter", "thickness"),
}


@dataclass
class ParsedDimensionsResult:
    """Structured result of deterministic dimension convention parsing."""

    explicit_model_type: str | None = None
    ambiguous_geometry: bool = False
    named_values_mm: dict[str, float] = field(default_factory=dict)
    positional_tuple_mm: list[float] = field(default_factory=list)
    positional_unit: str = "mm"
    has_center_hole: bool = False
    hole_diameter_mm: float | None = None
    hole_count: int | None = None
    contradictions: list[str] = field(default_factory=list)


def _to_mm(val: float, raw_unit: str | None, fallback_unit: str = "mm") -> float:
    unit_key = canonicalize_unit(raw_unit or fallback_unit)
    factor = UNIT_TO_MM_FACTOR.get(unit_key, 1.0)
    return round(float(val) * factor, 6)


def detect_explicit_geometry_type(prompt: str) -> tuple[str | None, bool]:
    """
    Detect explicit geometry type from prompt without guessing when shape is missing/generic.
    Returns (explicit_model_type, is_ambiguous_missing_geometry).
    """
    text = (prompt or "").strip()
    if not text:
        return None, False

    for pat, mtype in _EXPLICIT_MODEL_PATTERNS:
        if pat.search(text):
            return mtype, False

    if _SUPPORTED_SHAPE_NOUN_PATTERN.search(text):
        # e.g. bare "plate" -> let context/convention distinguish if needed; not generic "model"
        return None, False

    if _GENERIC_AMBIGUOUS_NOUN_PATTERN.search(text) or _POSITIONAL_3_PATTERN.search(text) or _POSITIONAL_2_PATTERN.search(text):
        return None, True

    return None, False


def parse_prompt_dimensions(prompt: str, fallback_unit: str = "mm") -> ParsedDimensionsResult:
    """
    Deterministically parse named dimensions, positional tuples, units, and central hole phrases
    while preserving user-supplied numbers without invention.
    """
    result = ParsedDimensionsResult()
    if not prompt or not prompt.strip():
        return result

    explicit_model, is_ambiguous = detect_explicit_geometry_type(prompt)
    result.explicit_model_type = explicit_model
    result.ambiguous_geometry = is_ambiguous

    # Strip out explicit hole phrasing cleanly before positional scanning where ambiguous
    # Collect positional 3-tuples first
    consumed_spans: list[tuple[int, int]] = []
    for m in _POSITIONAL_3_PATTERN.finditer(prompt):
        consumed_spans.append(m.span())
        common_u = m.group("u3") or m.group("u2") or m.group("u1") or fallback_unit
        result.positional_unit = canonicalize_unit(common_u)
        vals = [
            _to_mm(float(m.group("v1")), m.group("u1") or common_u, fallback_unit),
            _to_mm(float(m.group("v2")), m.group("u2") or common_u, fallback_unit),
            _to_mm(float(m.group("v3")), m.group("u3") or common_u, fallback_unit),
        ]
        if not result.positional_tuple_mm:
            result.positional_tuple_mm = vals

    if not result.positional_tuple_mm:
        for m in _POSITIONAL_2_PATTERN.finditer(prompt):
            if any(not (m.end() <= s or m.start() >= e) for s, e in consumed_spans):
                continue
            trailing = prompt[m.end(): m.end() + 28]
            if m.group("prefix") or _HOLE_PAIR_SUFFIX_PATTERN.match(trailing):
                continue
            common_u = m.group("u2") or m.group("u1") or fallback_unit
            result.positional_unit = canonicalize_unit(common_u)
            result.positional_tuple_mm = [
                _to_mm(float(m.group("v1")), m.group("u1") or common_u, fallback_unit),
                _to_mm(float(m.group("v2")), m.group("u2") or common_u, fallback_unit),
            ]
            break

    # Collect named fields
    named_lists: dict[str, list[float]] = {}
    for m in _NAMED_FIELD_PATTERN.finditer(prompt):
        prefix = re.sub(r"[\s_]+", "_", (m.group("prefix") or "").strip().lower()).rstrip("_")
        field_tok = re.sub(r"[\s_]+", "_", m.group("field").strip().lower())
        if prefix == "wall" and field_tok == "thickness":
            canonical = "wall_thickness"
        elif prefix == "base" and field_tok in ("length", "width"):
            canonical = field_tok
        elif prefix == "bolt_circle" and field_tok == "diameter":
            canonical = "bolt_circle_diameter"
        elif prefix == "bolt_hole" and field_tok == "diameter":
            canonical = "bolt_hole_diameter"
        elif prefix == "hole" and field_tok == "diameter":
            canonical = "hole_diameter"
        elif prefix in ("outer", "inner", "bore", "inner_bore") and field_tok == "diameter":
            canonical = "inner_diameter" if prefix == "inner" else ("bore_diameter" if "bore" in prefix else "outer_diameter")
        elif prefix == "" and field_tok == "pcd":
            canonical = "bolt_circle_diameter"
        elif prefix == "" and field_tok in ("length", "width", "thickness", "height", "radius", "diameter", "side", "edge_offset"):
            preceding = prompt[max(0, m.start() - 32) : m.start()].lower()
            if field_tok == "diameter" and re.search(r"\bbolt[\s_-]*holes?(?:\s+of)?\s*$", preceding):
                canonical = "bolt_hole_diameter"
            elif field_tok == "diameter" and re.search(r"\b(?:through[\s-]*)?holes?(?:\s+of)?\s*$", preceding):
                canonical = "hole_diameter"
            elif field_tok == "diameter" and re.search(r"\bbore(?:\s+of)?\s*$", preceding):
                canonical = "bore_diameter"
            else:
                canonical = field_tok
        else:
            continue

        val_mm = _to_mm(float(m.group("val")), m.group("unit"), fallback_unit)
        named_lists.setdefault(canonical, []).append(val_mm)
        result.named_values_mm[canonical] = val_mm

    for m in _NAMED_ADJ_PATTERN.finditer(prompt):
        adj = m.group("adj").lower()
        target = {"long": "length", "wide": "width", "thick": "thickness", "tall": "height", "high": "height"}[adj]
        val_mm = _to_mm(float(m.group("val")), m.group("unit"), fallback_unit)
        named_lists.setdefault(target, []).append(val_mm)
        result.named_values_mm[target] = val_mm

    for m in _CORNER_EDGE_OFFSET_PATTERN.finditer(prompt):
        val_mm = _to_mm(float(m.group("val")), m.group("unit"), fallback_unit)
        named_lists.setdefault("edge_offset", []).append(val_mm)
        result.named_values_mm["edge_offset"] = val_mm

    for m in _PCD_NAMED_PATTERN.finditer(prompt):
        trailing_pcd = prompt[m.end() : m.end() + 16].lower()
        if re.match(r"^\s*(?:radius|rad\b)", trailing_pcd):
            continue
        val_mm = _to_mm(float(m.group("val")), m.group("unit"), fallback_unit)
        named_lists.setdefault("bolt_circle_diameter", []).append(val_mm)
        result.named_values_mm["bolt_circle_diameter"] = val_mm

    for fname, vals in named_lists.items():
        distinct: list[float] = []
        for v in vals:
            if not any(abs(v - ex) <= 1e-4 for ex in distinct):
                distinct.append(v)
        if len(distinct) >= 2:
            result.contradictions.append(
                f"Conflicting values detected for '{fname}' ({' vs '.join(f'{d:g} mm' for d in distinct)})."
            )

    # Central hole detection
    if _CENTER_PHRASE_PATTERN.search(prompt) and re.search(r"\b(?:hole|through[\s-]*hole|bore)\b", prompt, re.IGNORECASE):
        result.has_center_hole = True
        result.hole_count = 1
        for hpat in _SINGLE_HOLE_DIA_PATTERNS:
            hm = hpat.search(prompt)
            if hm:
                result.hole_diameter_mm = _to_mm(float(hm.group("val")), hm.group("unit"), fallback_unit)
                break

    return result


def reconcile_interpretation_with_prompt(
    spec: DesignSpecification,
    source_prompt: str,
) -> tuple[DesignSpecification, list[str]]:
    """
    Enforce strict documented dimension conventions on an AI-returned DesignSpecification
    after unit normalization to mm. Rejects ambiguous geometry and blocks silent 2-dim width->thickness swaps.
    """
    warnings: list[str] = []
    if not source_prompt or not source_prompt.strip():
        return spec, warnings

    parsed = parse_prompt_dimensions(source_prompt, fallback_unit="mm")

    # 1. Generic missing geometry type ("Create a model 100 x 50 x 5 mm.")
    if parsed.ambiguous_geometry and parsed.explicit_model_type is None:
        updated = spec.model_copy(deep=True)
        updated.model_type = "unsupported"
        updated.status = "needs_clarification"
        updated.parameters = DesignParameters()
        updated.missing_parameters = ["model_type"]
        updated.clarification_questions = [
            "Geometry type is missing or ambiguous. Please specify a supported shape "
            "(rectangular_plate, square_plate, circular_plate, box, cylinder, hollow_cylinder, "
            "mounting_plate, l_bracket, or circular_flange) and its dimensions."
        ]
        return updated, ["Blocked ambiguous specification without explicit geometry type."]

    updated = spec.model_copy(deep=True)
    if parsed.explicit_model_type in {"circular_plate", "square_plate", "hollow_cylinder", "l_bracket", "circular_flange"}:
        if updated.model_type != parsed.explicit_model_type:
            was_unsupported = updated.model_type == "unsupported"
            updated.model_type = parsed.explicit_model_type  # type: ignore[assignment]
            if was_unsupported:
                updated.missing_parameters = []
                updated.clarification_questions = []
                updated.error_title = None

    params_dict = updated.parameters.model_dump()
    mtype = updated.model_type

    # 2. Enforce documented positional conventions cleanly
    if mtype in {"rectangular_plate", "mounting_plate"} and parsed.positional_tuple_mm:
        pos = parsed.positional_tuple_mm
        if len(pos) == 2:
            # Strict convention: Length x Width (Thickness is MISSING unless explicitly named!)
            exp_l, exp_w = pos[0], pos[1]
            # Check if named values conflict with positional
            if "length" in parsed.named_values_mm and abs(parsed.named_values_mm["length"] - exp_l) > 1e-4:
                parsed.contradictions.append(
                    f"Named length ({parsed.named_values_mm['length']:g} mm) conflicts with positional length ({exp_l:g} mm)."
                )
            if "width" in parsed.named_values_mm and abs(parsed.named_values_mm["width"] - exp_w) > 1e-4:
                parsed.contradictions.append(
                    f"Named width ({parsed.named_values_mm['width']:g} mm) conflicts with positional width ({exp_w:g} mm)."
                )
            params_dict["length"] = parsed.named_values_mm.get("length", exp_l)
            params_dict["width"] = parsed.named_values_mm.get("width", exp_w)
            if "thickness" not in parsed.named_values_mm and "height" not in parsed.named_values_mm:
                if params_dict.get("thickness") is not None:
                    warnings.append(
                        "Enforced Length x Width x Thickness convention: prevented 2nd positional dimension from being reassigned as thickness."
                    )
                params_dict["thickness"] = None
            else:
                params_dict["thickness"] = parsed.named_values_mm.get("thickness")
        elif len(pos) == 3:
            exp_l, exp_w, exp_t = pos[0], pos[1], pos[2]
            for fn, pv in (("length", exp_l), ("width", exp_w), ("thickness", exp_t)):
                if fn in parsed.named_values_mm and abs(parsed.named_values_mm[fn] - pv) > 1e-4:
                    parsed.contradictions.append(
                        f"Named {fn} ({parsed.named_values_mm[fn]:g} mm) conflicts with positional {fn} ({pv:g} mm)."
                    )
                params_dict[fn] = parsed.named_values_mm.get(fn, pv)

    elif mtype == "square_plate":
        if "side" in parsed.named_values_mm:
            s_val = parsed.named_values_mm["side"]
            params_dict["side"] = s_val
            params_dict["length"] = s_val
            params_dict["width"] = s_val
        elif len(parsed.positional_tuple_mm) == 2:
            s_val, t_val = parsed.positional_tuple_mm[0], parsed.positional_tuple_mm[1]
            params_dict["side"] = s_val
            params_dict["length"] = s_val
            params_dict["width"] = s_val
            if "thickness" not in parsed.named_values_mm:
                params_dict["thickness"] = t_val
        for fn in ("thickness",):
            if fn in parsed.named_values_mm:
                params_dict[fn] = parsed.named_values_mm[fn]

    elif mtype == "circular_plate":
        if "diameter" in parsed.named_values_mm:
            params_dict["diameter"] = parsed.named_values_mm["diameter"]
        elif len(parsed.positional_tuple_mm) == 2:
            params_dict["diameter"] = parsed.positional_tuple_mm[0]
            if "thickness" not in parsed.named_values_mm:
                params_dict["thickness"] = parsed.positional_tuple_mm[1]
        if "thickness" in parsed.named_values_mm:
            params_dict["thickness"] = parsed.named_values_mm["thickness"]

    elif mtype == "hollow_cylinder":
        if len(parsed.positional_tuple_mm) == 3:
            od, idv, h = parsed.positional_tuple_mm
            params_dict["outer_diameter"] = parsed.named_values_mm.get("outer_diameter", od)
            params_dict["inner_diameter"] = parsed.named_values_mm.get("inner_diameter", idv)
            params_dict["height"] = parsed.named_values_mm.get("height", h)
        elif len(parsed.positional_tuple_mm) == 2:
            od, idv = parsed.positional_tuple_mm
            params_dict["outer_diameter"] = parsed.named_values_mm.get("outer_diameter", od)
            params_dict["inner_diameter"] = parsed.named_values_mm.get("inner_diameter", idv)
            if "height" not in parsed.named_values_mm:
                params_dict["height"] = None
        for fn in ("outer_diameter", "inner_diameter", "bore_diameter", "height"):
            if fn in parsed.named_values_mm:
                params_dict[fn] = parsed.named_values_mm[fn]

    elif mtype == "box" and parsed.positional_tuple_mm:
        if len(parsed.positional_tuple_mm) == 2:
            params_dict["length"] = parsed.named_values_mm.get("length", parsed.positional_tuple_mm[0])
            params_dict["width"] = parsed.named_values_mm.get("width", parsed.positional_tuple_mm[1])
            if "height" not in parsed.named_values_mm and "thickness" not in parsed.named_values_mm:
                params_dict["height"] = None
        elif len(parsed.positional_tuple_mm) == 3:
            params_dict["length"] = parsed.named_values_mm.get("length", parsed.positional_tuple_mm[0])
            params_dict["width"] = parsed.named_values_mm.get("width", parsed.positional_tuple_mm[1])
            params_dict["height"] = parsed.named_values_mm.get("height", parsed.positional_tuple_mm[2])

    # 3. Ensure any explicitly named dimensions are NEVER dropped by the LLM
    for fn, nv in parsed.named_values_mm.items():
        mapped_fn = "thickness" if (fn == "wall_thickness" and updated.model_type in {"l_bracket", "hollow_cylinder"}) else fn
        if mapped_fn in DesignParameters.model_fields:
            # Preserve explicit length + thickness even if LLM swapped thickness into width
            if mapped_fn == "thickness" and "width" not in parsed.named_values_mm and not parsed.positional_tuple_mm:
                if params_dict.get("width") is not None and abs(float(params_dict["width"]) - nv) < 1e-4 and params_dict.get("thickness") is None:
                    params_dict["width"] = None
            params_dict[mapped_fn] = nv

    # 4. Enforce central hole metadata when explicitly requested
    if parsed.has_center_hole:
        params_dict["hole_count"] = 1
        params_dict["hole_position"] = "center"
        if parsed.hole_diameter_mm is not None:
            params_dict["hole_diameter"] = parsed.hole_diameter_mm
        l_val = params_dict.get("length")
        w_val = params_dict.get("width")
        if mtype in {"rectangular_plate", "mounting_plate", "square_plate"}:
            if isinstance(l_val, (int, float)) and l_val > 0 and isinstance(w_val, (int, float)) and w_val > 0:
                params_dict["hole_positions"] = [
                    {"x": round(float(l_val) / 2.0, 6), "y": round(float(w_val) / 2.0, 6)}
                ]
            else:
                params_dict["hole_positions"] = None

    updated.parameters = DesignParameters.model_validate(params_dict)

    if parsed.contradictions:
        updated.status = "invalid"
        updated.clarification_questions = list(parsed.contradictions)

    return updated, warnings
