"""Missing-dimension, conflict detection, multi-round clarification, and deterministic parameter modification."""

import logging
import math
import re
import time
import uuid
from typing import Any

from pydantic import ValidationError

from app.ai.diagnostics import AIInvocationTrace, ModificationPatch, emit_ai_diagnostic_log
from app.ai.json_parser import (
    JsonParseError,
    build_json_repair_prompt,
    parse_raw_json_object,
    sanitize_specification_payload,
)
from app.ai.material_normalizer import detect_material_in_text, normalize_material
from app.ai.prompt_templates import (
    CLARIFICATION_SYSTEM_INSTRUCTION,
    MODIFICATION_SYSTEM_INSTRUCTION,
    SYSTEM_INSTRUCTION,
    build_clarification_prompt,
    build_modification_patch_repair_prompt,
    build_modification_prompt,
)
from app.ai.unit_normalizer import UNIT_TO_MM_FACTOR, canonicalize_unit, normalize_units_to_mm
from app.schemas.design import DesignParameters, DesignSpecification

logger = logging.getLogger("designsim.ai.clarification")

REQUIRED_PARAMETERS_BY_MODEL: dict[str, tuple[str, ...]] = {
    "mounting_plate": ("length", "width", "thickness"),
    "rectangular_plate": ("length", "width", "thickness"),
    "square_plate": ("length", "thickness"),
    "circular_plate": ("diameter", "thickness"),
    "box": ("length", "width"),
    "l_bracket": ("length", "width", "height", "thickness"),
    "circular_flange": ("outer_diameter", "thickness"),
    "cylinder": ("height",),
    "hollow_cylinder": ("outer_diameter", "inner_diameter", "height"),
}

POSITIVE_DIMENSION_FIELDS = (
    "length",
    "width",
    "side",
    "thickness",
    "height",
    "hole_diameter",
    "radius",
    "diameter",
    "outer_diameter",
    "inner_diameter",
    "bore_diameter",
    "bolt_hole_diameter",
    "bolt_circle_diameter",
)

INTEGER_PARAMETER_FIELDS = {"hole_count", "bolt_hole_count"}
SCALAR_EDITABLE_FIELDS = set(POSITIVE_DIMENSION_FIELDS) | INTEGER_PARAMETER_FIELDS | {"edge_offset"}

_UNSUPPORTED_FEATURE_PATTERNS: list[tuple[re.Pattern[str], str]] = [
    (re.compile(r"\bblind[\s_-]*holes?\b", re.IGNORECASE), "Blind holes are not yet supported (only through-holes)."),
    (re.compile(r"\bcounters(?:unk|ink)\b", re.IGNORECASE), "Countersunk holes are not yet supported (only plain cylindrical through-holes)."),
    (re.compile(r"\bcounterbor(?:e|ed)\b", re.IGNORECASE), "Counterbored holes are not yet supported (only plain cylindrical through-holes)."),
    (re.compile(r"\bhollow\s+(?:pipe|tube)\b", re.IGNORECASE), "Hollow pipes/tubes cannot be mapped to a solid cylinder."),
    (re.compile(r"\b(?:gear|gears|gear\s+mechanism|spur\s+gear|helical\s+gear|turbine|ball\s+bearings?|bearings?|camshaft|automobile\s+engine|lofted|threaded|threads|screw\s+thread|knurl|chamfer|fillet)\b", re.IGNORECASE), "Complex mechanical features such as gears, bearings, engines, threads, fillets, or chamfers are unsupported by current geometry builders."),
]

_VAGUE_COMPARATIVE_PATTERN = re.compile(
    r"(?:\b(?:make\s+it|make\s+the\s+\w+|grow|shrink|enlarge|scale)\s+"
    r"(?:(?:slightly|a\s+little|a\s+bit|somewhat|much)\s+)?"
    r"(?:bigger|smaller|larger|thicker|thinner|longer|shorter|wider|narrower|taller|stronger|lighter|normal\s+size)\b"
    r"|\b(?:increase|decrease|reduce|expand|shrink)\s+(?:the\s+)?(?:length|width|thickness|height|radius|diameter|hole\s+diameter|edge\s+offset|size)\b(?!.*\d)(?!.*\bby\s+(?:a\s+)?half\b)"
    r"|\b(?:small|medium|large)(?:-sized)?\s+(?:plate|mounting\s+plate|bracket|l-bracket|cylinder|box|flange)\b"
    r"|\bmove\s+(?:the\s+)?holes?\s+(?:outward|inward|closer|farther|further)\b"
    r"|\bimprove\s+(?:the\s+)?design\b)",
    re.IGNORECASE,
)

_CORRECTION_MARKER_PATTERN = re.compile(
    r"\b(?:actually|instead|rather|correct(?:ed)?\s+to|replace\s+with|override)\b",
    re.IGNORECASE,
)

_INLINE_CONFLICT_DIM_PATTERN = re.compile(
    r"(?:overall\s+|total\s+)?(?P<field>"
    r"outer[\s_]diameter|inner[\s_](?:bore[\s_])?diameter|bore[\s_]diameter|bolt[\s_]hole[\s_]diameter|"
    r"bolt[\s_]circle[\s_]diameter|hole[\s_]diameter|edge[\s_]offset|"
    r"length|width|thickness|height|radius|diameter"
    r")\s*"
    r"(?:is|of|=|:|to)?\s*(?P<val>[-+]?\d+(?:\.\d+)?)(?!\s*(?:%|percent\b))\s*"
    r"(?P<unit>millimetres?|millimeters?|mm|centimetres?|centimeters?|cm|metres?|meters?|m|inches?|inch|in)?\b",
    re.IGNORECASE,
)

_DOUBLE_PATTERN = re.compile(
    r"\bdouble\s+(?:the\s+)?(?P<field>"
    r"outer[\s_]diameter|inner[\s_]diameter|bore[\s_]diameter|bolt[\s_]hole[\s_]diameter|"
    r"bolt[\s_]circle[\s_]diameter|hole[\s_]diameter|edge[\s_]offset|length|width|thickness|height|radius|diameter"
    r")\b",
    re.IGNORECASE,
)

_HALVE_PATTERN = re.compile(
    r"(?:\bhalve\s+(?:the\s+)?(?P<field>"
    r"outer[\s_]diameter|inner[\s_]diameter|bore[\s_]diameter|bolt[\s_]hole[\s_]diameter|"
    r"bolt[\s_]circle[\s_]diameter|hole[\s_]diameter|edge[\s_]offset|length|width|thickness|height|radius|diameter"
    r")\b|\b(?:reduce|cut|decrease)\s+(?:the\s+)?(?P<field2>"
    r"outer[\s_]diameter|inner[\s_]diameter|bore[\s_]diameter|bolt[\s_]hole[\s_]diameter|"
    r"bolt[\s_]circle[\s_]diameter|hole[\s_]diameter|edge[\s_]offset|length|width|thickness|height|radius|diameter"
    r")\s+(?:by\s+half|in\s+half)\b)",
    re.IGNORECASE,
)

_HOLE_COORD_EDIT_PATTERN = re.compile(
    r"\b(?:move|set|change|update)\s+hole\s+(?P<idx>\d+)\s+(?:to|at)\s*\(\s*(?P<x>[-+]?\d+(?:\.\d+)?)\s*,\s*(?P<y>[-+]?\d+(?:\.\d+)?)\s*\)(?:\s*(?P<unit>mm|cm|m|in|inch))?",
    re.IGNORECASE,
)

_HOLE_AT_COORD_EDIT_PATTERN = re.compile(
    r"\b(?:move|shift|change|set|relocate|update)\s+(?:the\s+)?hole\s+at\s*"
    r"\(\s*(?P<sx>[-+]?\d+(?:\.\d+)?)\s*,\s*(?P<sy>[-+]?\d+(?:\.\d+)?)\s*\)"
    r"(?:\s*(?P<sunit>mm|cm|m|in|inch))?\s+to\s*"
    r"\(\s*(?P<tx>[-+]?\d+(?:\.\d+)?)\s*,\s*(?P<ty>[-+]?\d+(?:\.\d+)?)\s*\)"
    r"(?:\s*(?P<tunit>mm|cm|m|in|inch))?",
    re.IGNORECASE,
)

_FIELD_TOKEN = (
    r"outer[\s_]diameter|inner[\s_]diameter|bore[\s_]diameter|bolt[\s_]hole[\s_]diameter|"
    r"(?:bolt[\s_]+)?pitch[\s_]+circle[\s_]+diameter(?:\s*\((?:pcd|bcd)\))?|"
    r"(?:mounting[\s_]+)?hole[\s_]+circle[\s_]+diameter(?:\s*\((?:pcd|bcd)\))?|"
    r"diameter[\s_]+of[\s_]+(?:the[\s_]+)?(?:bolt|mounting[\s_]+hole|pitch)[\s_]+circle|"
    r"bolt[\s_]circle[\s_]diameter(?:\s*\((?:pcd|bcd)\))?|bolt[\s_]hole[\s_]count|"
    r"hole[\s_]diameter|hole[\s_]count|"
    r"edge[\s_]offset|length|width|side|thickness|height|radius|diameter|pcd|bcd"
)
_UNIT_TOKEN = r"millimetres?|millimeters?|mm|centimetres?|centimeters?|cm|metres?|meters?|m|inches?|inch|in"

_PERCENT_DELTA_PATTERN = re.compile(
    rf"(?P<verb>increase|grow|expand|add|decrease|reduce|shrink|subtract)\s+"
    rf"(?:the\s+)?(?P<field>{_FIELD_TOKEN})\s+by\s+"
    rf"(?P<val>[-+]?\d+(?:\.\d+)?)\s*(?:%|percent\b)",
    re.IGNORECASE,
)

_RELATIVE_DELTA_PATTERN = re.compile(
    rf"(?P<verb>increase|grow|expand|add|decrease|reduce|shrink|subtract)\s+"
    rf"(?:the\s+)?(?P<field>{_FIELD_TOKEN})\s+by\s+"
    rf"(?P<val>[-+]?\d+(?:\.\d+)?)(?!\s*(?:%|percent\b))\s*(?:(?P<unit>{_UNIT_TOKEN})\b)?",
    re.IGNORECASE,
)

_IMPLICIT_PERCENT_PATTERN = re.compile(
    rf"\b(?P<field>{_FIELD_TOKEN})\s+by\s+"
    rf"(?P<val>[-+]?\d+(?:\.\d+)?)\s*(?:%|percent\b)",
    re.IGNORECASE,
)

_IMPLICIT_RELATIVE_PATTERN = re.compile(
    rf"\b(?P<field>{_FIELD_TOKEN})\s+by\s+"
    rf"(?P<val>[-+]?\d+(?:\.\d+)?)(?!\s*(?:%|percent\b))\s*(?:(?P<unit>{_UNIT_TOKEN})\b)?",
    re.IGNORECASE,
)

_POLARITY_VERB_PATTERN = re.compile(
    r"\b(?P<verb>increase|grow|expand|add|decrease|reduce|shrink|subtract)\b",
    re.IGNORECASE,
)

_ABSOLUTE_PERCENT_OF_PATTERN = re.compile(
    rf"(?:set|change|make|update)\s+(?:the\s+)?(?P<field>{_FIELD_TOKEN})\s+"
    rf"(?:to|is|=|:)?\s*(?P<val>[-+]?\d+(?:\.\d+)?)\s*(?:%|percent\b)"
    rf"(?:\s+(?:of|from)\s+(?:its\s+|the\s+)?(?:current|existing|original|present)(?:\s+value)?)?",
    re.IGNORECASE,
)

_EDIT_DIM_PATTERN = re.compile(
    rf"(?:change|set|update|make)?\s*(?:the\s+)?(?P<field>{_FIELD_TOKEN})\s*"
    rf"(?:to|is|=|:|should\s+be|be|of)?\s*(?P<val>[-+]?\d+(?:\.\d+)?)(?!\s*(?:%|percent\b))\s*"
    rf"(?P<unit>{_UNIT_TOKEN})?\b",
    re.IGNORECASE,
)

_MODEL_SWITCH_PATTERNS: list[tuple[re.Pattern[str], str]] = [
    (re.compile(r"\bmounting[\s_-]+plate\b", re.IGNORECASE), "mounting_plate"),
    (re.compile(r"\brectangular[\s_-]+plate\b", re.IGNORECASE), "rectangular_plate"),
    (re.compile(r"\b(?:l[\s_-]*bracket|angle[\s_-]+bracket)\b", re.IGNORECASE), "l_bracket"),
    (re.compile(r"\b(?:circular[\s_-]+flange|flange)\b", re.IGNORECASE), "circular_flange"),
    (re.compile(r"\b(?:cylinder|shaft)\b", re.IGNORECASE), "cylinder"),
    (re.compile(r"\bbox\b", re.IGNORECASE), "box"),
]


def _detect_explicit_model_switch(text: str | None) -> str | None:
    if not text:
        return None
    for pat, model_name in _MODEL_SWITCH_PATTERNS:
        if pat.search(text):
            return model_name
    return None

_POSTFIX_ADJ_PATTERN = re.compile(
    rf"(?P<val>[-+]?\d+(?:\.\d+)?)\s*(?P<unit>{_UNIT_TOKEN})?\s+"
    rf"(?P<adj>long|wide|thick|tall|high)\b",
    re.IGNORECASE,
)

_SINGLE_NUMBER_UNIT_PATTERN = re.compile(
    rf"^\s*(?:(?:make\s+it|it\s+is|set\s+to|should\s+be)\s+)?(?P<val>[-+]?\d+(?:\.\d+)?)\s*(?P<unit>{_UNIT_TOKEN})?\s*$",
    re.IGNORECASE,
)

_ADJ_TO_FIELD: dict[str, str] = {
    "long": "length",
    "wide": "width",
    "thick": "thickness",
    "tall": "height",
    "high": "height",
}


_SHORTHAND_TRIPLET_PATTERN = re.compile(
    rf"(?P<l>[-+]?\d+(?:\.\d+)?)\s*[x×]\s*(?P<w>[-+]?\d+(?:\.\d+)?)\s*[x×]\s*(?P<t>[-+]?\d+(?:\.\d+)?)\s*(?P<unit>{_UNIT_TOKEN})?\b",
    re.IGNORECASE,
)

_CONFLICT_ADVISORY_PATTERN = re.compile(
    r"\b(?:conflict|contradict|ambiguous|unclear|illegible|blur|which\s+value|multiple\s+values|readable)\b",
    re.IGNORECASE,
)


def _canonical_param_name(raw_field: str) -> str:
    key = re.sub(r"[\s_()]+", "_", raw_field.strip().lower()).strip("_")
    if (
        key in {"pcd", "bcd"}
        or "pitch_circle" in key
        or "hole_circle" in key
        or "bolt_circle_diameter" in key
    ):
        return "bolt_circle_diameter"
    if key == "inner_bore_diameter":
        return "bore_diameter"
    return key


def _detect_inline_prompt_conflicts(source_prompt: str | None) -> list[str]:
    """
    Detect contradictory values for the same dimension inside a single text/sketch note
    when no explicit correction ('actually', 'instead') resolves them.
    """
    if not source_prompt or _CORRECTION_MARKER_PATTERN.search(source_prompt):
        return []

    observed: dict[str, list[tuple[float, str]]] = {}
    for match in _SHORTHAND_TRIPLET_PATTERN.finditer(source_prompt):
        unit = canonicalize_unit(match.group("unit") or "mm")
        fac = UNIT_TO_MM_FACTOR.get(unit, 1.0)
        for field_name, grp in (("length", "l"), ("width", "w"), ("thickness", "t")):
            val = float(match.group(grp))
            observed.setdefault(field_name, []).append((round(val * fac, 4), f"{val:g} {unit}"))

    for match in _INLINE_CONFLICT_DIM_PATTERN.finditer(source_prompt):
        raw_field = _canonical_param_name(match.group("field"))
        val = float(match.group("val"))
        unit = canonicalize_unit(match.group("unit") or "mm")
        mm_val = round(val * UNIT_TO_MM_FACTOR.get(unit, 1.0), 4)
        label = f"{val:g} {unit}"
        observed.setdefault(raw_field, []).append((mm_val, label))

    conflicts: list[str] = []
    for field, entries in observed.items():
        distinct_mm: list[tuple[float, str]] = []
        for mm_v, lbl in entries:
            if not any(abs(mm_v - ex_v) <= 1e-4 for ex_v, _ in distinct_mm):
                distinct_mm.append((mm_v, lbl))
        if len(distinct_mm) >= 2:
            labels = " vs ".join(lbl for _, lbl in distinct_mm)
            conflicts.append(
                f"Conflicting values detected for '{field}' ({labels}). Which value should be used?"
            )
    return conflicts


def detect_semantic_conflicts(spec: DesignSpecification, source_prompt: str | None = None) -> list[str]:
    """Detect semantic geometry conflicts and invalid physical relationships even when some fields are missing."""
    conflicts: list[str] = []
    params = spec.parameters

    if spec.model_type in ("cylinder", "circular_plate") and params.radius is not None and params.diameter is not None:
        if params.radius > 0 and params.diameter > 0:
            if abs(params.diameter - (2.0 * params.radius)) > 1e-4:
                conflicts.append(
                    f"Conflicting {spec.model_type} dimensions: radius={params.radius} {spec.units} "
                    f"(implied diameter {2.0 * params.radius} {spec.units}) conflicts with diameter={params.diameter} {spec.units}."
                )

    if spec.model_type in {"box", "rectangular_plate", "square_plate", "mounting_plate", "circular_plate", "circular_flange", "cylinder", "hollow_cylinder"}:
        if params.height is not None and params.thickness is not None:
            if abs(params.height - params.thickness) > 1e-4:
                conflicts.append(
                    f"Conflicting {spec.model_type} dimensions: height={params.height} {spec.units} "
                    f"conflicts with thickness={params.thickness} {spec.units}."
                )

    if spec.model_type == "square_plate":
        if params.length is not None and params.width is not None and abs(params.length - params.width) > 1e-4:
            conflicts.append(
                f"Square plate requires equal length ({params.length} {spec.units}) and width ({params.width} {spec.units})."
            )
        if params.side is not None and params.length is not None and abs(params.side - params.length) > 1e-4:
            conflicts.append(
                f"Conflicting square_plate side ({params.side} {spec.units}) and length ({params.length} {spec.units})."
            )

    if spec.model_type in {"circular_flange", "hollow_cylinder", "circular_plate"}:
        if params.inner_diameter is not None and params.bore_diameter is not None:
            if abs(params.inner_diameter - params.bore_diameter) > 1e-4:
                conflicts.append(
                    f"Conflicting bore dimensions: inner_diameter={params.inner_diameter} {spec.units} "
                    f"conflicts with bore_diameter={params.bore_diameter} {spec.units}."
                )
        od = params.outer_diameter if params.outer_diameter is not None else (
            params.diameter if params.diameter is not None else (2.0 * params.radius if params.radius is not None else None)
        )
        bore_d = params.inner_diameter if params.inner_diameter is not None else (
            params.bore_diameter if params.bore_diameter is not None else params.hole_diameter
        )
        if od is not None and od > 0 and bore_d is not None and bore_d >= od - 1e-6:
            target_lbl = "circular plate diameter" if spec.model_type == "circular_plate" else "outer diameter"
            hole_lbl = "Hole diameter" if params.hole_diameter is not None and spec.model_type == "circular_plate" else "Inner diameter"
            conflicts.append(
                f"{hole_lbl} ({bore_d:g} {spec.units}) must be smaller than the {target_lbl} ({od:g} {spec.units})."
            )

    if spec.model_type in {"rectangular_plate", "mounting_plate", "square_plate"}:
        if params.hole_diameter is not None and params.hole_diameter > 0:
            if params.width is not None and params.width > 0 and params.hole_diameter >= params.width - 1e-6:
                conflicts.append(
                    f"Hole diameter of {params.hole_diameter:g} {spec.units} exceeds or equals the plate width of {params.width:g} {spec.units}."
                )
            if params.length is not None and params.length > 0 and params.hole_diameter >= params.length - 1e-6:
                conflicts.append(
                    f"Hole diameter of {params.hole_diameter:g} {spec.units} exceeds or equals the plate length of {params.length:g} {spec.units}."
                )
            if spec.model_type == "mounting_plate" and params.edge_offset is not None and (params.hole_count in (None, 4)):
                if params.edge_offset <= (params.hole_diameter / 2.0) + 1e-6:
                    conflicts.append(
                        f"Mounting plate edge_offset ({params.edge_offset:g} {spec.units}) causes {params.hole_diameter:g} {spec.units} holes to breach plate edges."
                    )
                if params.length is not None and (params.length - 2.0 * params.edge_offset) <= params.hole_diameter + 1e-6:
                    conflicts.append(
                        f"Four {params.hole_diameter:g} {spec.units} holes at edge_offset={params.edge_offset:g} {spec.units} overlap along plate length ({params.length:g} {spec.units})."
                    )
                if params.width is not None and (params.width - 2.0 * params.edge_offset) <= params.hole_diameter + 1e-6:
                    conflicts.append(
                        f"Four {params.hole_diameter:g} {spec.units} holes at edge_offset={params.edge_offset:g} {spec.units} overlap along plate width ({params.width:g} {spec.units})."
                    )

    if spec.model_type == "l_bracket":
        if params.thickness is not None and params.length is not None and params.thickness >= params.length:
            conflicts.append(
                f"L-bracket thickness ({params.thickness} {spec.units}) must be smaller than length ({params.length} {spec.units})."
            )
        if params.thickness is not None and params.height is not None and params.thickness >= params.height:
            conflicts.append(
                f"L-bracket thickness ({params.thickness} {spec.units}) must be smaller than height ({params.height} {spec.units})."
            )

    if source_prompt:
        for pattern, message in _UNSUPPORTED_FEATURE_PATTERNS:
            if pattern.search(source_prompt):
                conflicts.append(message)

    return conflicts


def detect_invalid_parameters(spec: DesignSpecification) -> list[str]:
    """Identify supplied numeric dimensions that are <= 0, NaN, or infinite."""
    params = spec.parameters.model_dump()
    invalid: list[str] = []

    for field in POSITIVE_DIMENSION_FIELDS:
        val = params.get(field)
        if isinstance(val, (int, float)) and not isinstance(val, bool):
            if math.isnan(val) or math.isinf(val) or val <= 0:
                invalid.append(field)

    for int_field in ("hole_count", "bolt_hole_count"):
        val = params.get(int_field)
        if isinstance(val, (int, float)) and not isinstance(val, bool):
            if val < 0:
                invalid.append(int_field)

    edge_offset = params.get("edge_offset")
    if isinstance(edge_offset, (int, float)) and not isinstance(edge_offset, bool):
        if math.isnan(edge_offset) or math.isinf(edge_offset) or edge_offset < 0:
            invalid.append("edge_offset")

    return invalid


def detect_missing_parameters(spec: DesignSpecification) -> list[str]:
    """Return required parameter keys that are None for the specification's model_type."""
    required = list(REQUIRED_PARAMETERS_BY_MODEL.get(spec.model_type, ()))
    params_dict = spec.parameters.model_dump()

    if spec.model_type == "square_plate":
        if params_dict.get("side") is None and params_dict.get("length") is None and params_dict.get("width") is None:
            required = ["side" if f == "length" else f for f in required]

    if spec.model_type == "circular_plate":
        if params_dict.get("diameter") is not None or params_dict.get("radius") is not None:
            required = [f for f in required if f != "diameter"]

    if spec.model_type == "hollow_cylinder":
        if params_dict.get("inner_diameter") is not None or params_dict.get("bore_diameter") is not None:
            required = [f for f in required if f != "inner_diameter"]

    if spec.model_type == "box":
        if params_dict.get("height") is None and params_dict.get("thickness") is None:
            required.append("height")

    if spec.model_type == "cylinder":
        if params_dict.get("radius") is None and params_dict.get("diameter") is None:
            required.append("radius")

    if spec.model_type == "circular_flange":
        if params_dict.get("bore_diameter") is None and params_dict.get("inner_diameter") is None:
            required.append("bore_diameter")
        bolt_count = params_dict.get("bolt_hole_count") or params_dict.get("hole_count")
        if bolt_count is not None and bolt_count > 0:
            if params_dict.get("bolt_hole_diameter") is None and params_dict.get("hole_diameter") is None:
                required.append("bolt_hole_diameter")
            if params_dict.get("bolt_circle_diameter") is None:
                required.append("bolt_circle_diameter")

    if spec.model_type == "mounting_plate":
        hole_count = params_dict.get("hole_count")
        hole_diameter = params_dict.get("hole_diameter")
        is_center = str(params_dict.get("hole_position") or "").strip().lower() == "center"
        if (hole_count is not None and hole_count > 0) or hole_diameter is not None:
            if "hole_count" not in required:
                required.append("hole_count")
            if "hole_diameter" not in required:
                required.append("hole_diameter")
            if params_dict.get("hole_positions") is None and not (hole_count == 1 and is_center):
                if hole_count in (None, 4) and "edge_offset" not in required:
                    required.append("edge_offset")
                elif hole_count is not None and hole_count != 4 and not (hole_count == 1 and is_center) and "hole_positions" not in required:
                    required.append("hole_positions")

    return [field for field in required if params_dict.get(field) is None]


def build_clarification_questions(missing_parameters: list[str], units: str) -> list[str]:
    """Generate concise, specific clarification questions for missing dimensions."""
    questions: list[str] = []
    for param in missing_parameters:
        if param == "edge_offset":
            questions.append(
                f"What is the hole placement / edge offset from the plate edges (in {units})?"
            )
        elif param == "hole_positions":
            questions.append(
                f"What are the explicit (x, y) hole center coordinates relative to the plate origin (in {units})?"
            )
        elif param == "hole_count":
            questions.append("How many holes are required?")
        elif param == "radius":
            questions.append(f"What should be the cylinder radius or diameter (in {units})?")
        else:
            questions.append(f"What should be the {param.replace('_', ' ')} (in {units})?")
    return questions


def apply_missing_dimension_checks(
    spec: DesignSpecification,
    source_prompt: str | None = None,
) -> DesignSpecification:
    """Apply deterministic unsupported, invalid/conflict, and missing-dimension status checks."""
    spec.missing_parameters = [
        item
        for item in spec.missing_parameters
        if item and item.strip().lower() not in {"none", "null", "n/a", "na", "units"}
    ]
    had_missing_entries = bool(spec.missing_parameters)

    if spec.model_type == "unsupported":
        if source_prompt:
            unsupported_msgs = [msg for pat, msg in _UNSUPPORTED_FEATURE_PATTERNS if pat.search(source_prompt)]
            if unsupported_msgs:
                spec.status = "unsupported"
                if not spec.validation_errors:
                    spec.validation_errors = unsupported_msgs
                if not spec.clarification_questions:
                    spec.clarification_questions = [unsupported_msgs[0]]
                return spec
        if spec.status == "needs_clarification" and spec.clarification_questions:
            spec.error_title = spec.error_title or "Ambiguous Geometry"
            return spec
        spec.status = "unsupported"
        return spec

    missing = sorted(set(detect_missing_parameters(spec)))
    spec.missing_parameters = missing

    inline_conflicts = _detect_inline_prompt_conflicts(source_prompt)
    conflicts = detect_semantic_conflicts(spec, source_prompt=source_prompt)
    invalid = detect_invalid_parameters(spec)

    if conflicts or invalid:
        is_unsupported_feature = any(
            "not yet supported" in c.lower()
            or "hollow pipes" in c.lower()
            or "unsupported by current geometry" in c.lower()
            for c in conflicts
        )
        all_errors: list[str] = []
        for field in missing:
            label = f"{spec.model_type.replace('_', ' ').title()} {field.replace('_', ' ')} is missing."
            if "plate" in spec.model_type and field == "thickness":
                label = "Plate thickness is missing."
            all_errors.append(label)
        for field in invalid:
            all_errors.append(f"Invalid value for '{field}': dimensions must be strictly positive.")
        for msg in conflicts:
            if msg not in all_errors:
                all_errors.append(msg)
        for msg in inline_conflicts:
            if msg not in all_errors:
                all_errors.append(msg)

        spec.status = "unsupported" if (is_unsupported_feature and not invalid) else "invalid"
        spec.error_title = "Unsupported Geometry" if spec.status == "unsupported" else "Incorrect Dimensions"
        spec.validation_errors = all_errors
        spec.clarification_questions = list(all_errors)
        return spec

    if inline_conflicts:
        spec.status = "needs_clarification"
        spec.error_title = "Conflicting Input"
        spec.validation_errors = list(inline_conflicts)
        spec.clarification_questions = inline_conflicts
        return spec

    if missing:
        spec.status = "needs_clarification"
        spec.error_title = None
        spec.validation_errors = []
        spec.clarification_questions = build_clarification_questions(missing, spec.units)
        return spec

    if spec.status == "invalid" and spec.validation_errors:
        return spec

    if spec.status == "needs_clarification":
        is_vague_prompt = bool(source_prompt and _VAGUE_COMPARATIVE_PATTERN.search(source_prompt))
        has_conflict_question = any(_CONFLICT_ADVISORY_PATTERN.search(q) for q in spec.clarification_questions)
        if not has_conflict_question and (
            had_missing_entries
            or not spec.clarification_questions
            or (source_prompt and not is_vague_prompt)
            or source_prompt is None
        ):
            spec.status = "ready"
            spec.error_title = None
            spec.validation_errors = []
            spec.clarification_questions = []
    elif spec.status == "ready":
        spec.error_title = None
        spec.validation_errors = []
        spec.clarification_questions = []

    return spec


def _convert_scalar_to_mm(value: float, unit_text: str | None) -> float:
    unit_key = canonicalize_unit(unit_text or "mm")
    factor = UNIT_TO_MM_FACTOR.get(unit_key, 1.0)
    return round(float(value) * factor, 6)


def _apply_patch_to_specification(
    base: DesignSpecification,
    patch: ModificationPatch,
) -> tuple[DesignSpecification, list[str]]:
    """Deterministically apply a validated ModificationPatch onto a deep-copied DesignSpecification."""
    warnings: list[str] = []
    updated = base.model_copy(deep=True)
    params_dict = updated.parameters.model_dump()

    for raw_key in (
        list(patch.changes.keys())
        + list(patch.relative_deltas.keys())
        + list(patch.percentage_deltas.keys())
    ):
        clean_key = _canonical_param_name(raw_key)
        if clean_key not in SCALAR_EDITABLE_FIELDS:
            raise ValueError(f"Modification patch targeted unsupported or forbidden field '{raw_key}'.")

    # 1. Absolute changes
    for raw_key, raw_val in patch.changes.items():
        key = _canonical_param_name(raw_key)
        if raw_val is None:
            params_dict[key] = None
        elif key in INTEGER_PARAMETER_FIELDS:
            params_dict[key] = int(round(float(raw_val)))
        else:
            params_dict[key] = _convert_scalar_to_mm(float(raw_val), patch.units)

        if key == "bore_diameter":
            params_dict["inner_diameter"] = params_dict[key]
        elif key == "inner_diameter":
            params_dict["bore_diameter"] = params_dict[key]
        elif key == "side" and updated.model_type == "square_plate":
            params_dict["length"] = params_dict[key]
            params_dict["width"] = params_dict[key]

    # 2. Relative deltas (+ / - offset in patch.units)
    for raw_key, delta in patch.relative_deltas.items():
        key = _canonical_param_name(raw_key)
        current_val = params_dict.get(key)
        if current_val is None:
            updated.status = "needs_clarification"
            updated.missing_parameters = sorted(set(updated.missing_parameters + [key]))
            updated.clarification_questions = [
                f"Cannot apply relative change to '{key}' because its current value is missing. Please state an exact target value in mm."
            ]
            return updated, warnings

        if key in INTEGER_PARAMETER_FIELDS:
            params_dict[key] = int(current_val) + int(round(float(delta)))
        else:
            delta_mm = _convert_scalar_to_mm(float(delta), patch.units)
            params_dict[key] = round(float(current_val) + delta_mm, 6)

    # 3. Percentage deltas (value * (1 + pct / 100))
    for raw_key, pct in patch.percentage_deltas.items():
        key = _canonical_param_name(raw_key)
        current_val = params_dict.get(key)
        if current_val is None:
            updated.status = "needs_clarification"
            updated.missing_parameters = sorted(set(updated.missing_parameters + [key]))
            updated.clarification_questions = [
                f"Cannot apply percentage change to '{key}' because its current value is missing. Please state an exact value."
            ]
            return updated, warnings

        scaled = round(float(current_val) * (1.0 + (float(pct) / 100.0)), 6)
        params_dict[key] = int(round(scaled)) if key in INTEGER_PARAMETER_FIELDS else scaled

    # Resolve cylinder radius vs diameter cleanly if user modified only one of them
    if updated.model_type == "cylinder":
        changed_keys = {_canonical_param_name(k) for k in list(patch.changes) + list(patch.relative_deltas) + list(patch.percentage_deltas)}
        if "radius" in changed_keys and "diameter" not in changed_keys:
            params_dict["diameter"] = None
        elif "diameter" in changed_keys and "radius" not in changed_keys:
            params_dict["radius"] = None

    if patch.hole_positions is not None:
        converted_holes: list[dict[str, float]] = []
        for pt in patch.hole_positions:
            converted_holes.append(
                {
                    "x": _convert_scalar_to_mm(float(pt["x"]), patch.units),
                    "y": _convert_scalar_to_mm(float(pt["y"]), patch.units),
                }
            )
        params_dict["hole_positions"] = converted_holes
        params_dict["hole_count"] = len(converted_holes)
        params_dict["edge_offset"] = None
    elif (
        str(params_dict.get("hole_position") or "").strip().lower() == "center"
        and updated.model_type in {"rectangular_plate", "mounting_plate", "square_plate"}
        and isinstance(params_dict.get("length"), (int, float))
        and isinstance(params_dict.get("width"), (int, float))
        and float(params_dict["length"]) > 0
        and float(params_dict["width"]) > 0
    ):
        params_dict["hole_positions"] = [
            {
                "x": round(float(params_dict["length"]) / 2.0, 6),
                "y": round(float(params_dict["width"]) / 2.0, 6),
            }
        ]

    updated.parameters = DesignParameters.model_validate(params_dict)
    updated.units = "mm"

    if patch.material is not None and patch.material.strip():
        updated.material = normalize_material(patch.material)

    updated.status = "ready"
    return updated, warnings


def _try_deterministic_parameter_updates(
    spec: DesignSpecification,
    answer: str,
) -> tuple[ModificationPatch | None, list[str]]:
    """
    Deterministically extract unambiguous scalar edits, relative changes, percentage changes,
    postfix adjectives ('150 mm long and 80 mm wide'), and material changes into a ModificationPatch.
    """
    text = (answer or "").strip()
    if not text:
        return None, []

    changes: dict[str, float | int | None] = {}
    relative_deltas: dict[str, float] = {}
    percentage_deltas: dict[str, float] = {}
    warnings: list[str] = []

    # 1. Single bare number + optional unit when 1 missing parameter exists
    single_match = _SINGLE_NUMBER_UNIT_PATTERN.match(text)
    if single_match and len(spec.missing_parameters) == 1:
        target_field = _canonical_param_name(spec.missing_parameters[0])
        raw_val = float(single_match.group("val"))
        unit_text = single_match.group("unit")
        if unit_text is None:
            warnings.append(f"No unit stated for '{target_field}'; interpreted as '{spec.units}'.")
            unit_text = spec.units
        val_mm = int(round(raw_val)) if target_field in INTEGER_PARAMETER_FIELDS else _convert_scalar_to_mm(raw_val, unit_text)
        return ModificationPatch(operation="update_parameters", changes={target_field: val_mm}, units="mm"), warnings

    consumed_spans: list[tuple[int, int]] = []

    # 2. Percentage deltas ("increase the width by 25%") & explicit percent-of-current ("set thickness to 50%")
    for m in _PERCENT_DELTA_PATTERN.finditer(text):
        consumed_spans.append(m.span())
        field = _canonical_param_name(m.group("field"))
        verb = m.group("verb").lower()
        pct = float(m.group("val"))
        signed_pct = -pct if verb in {"decrease", "reduce", "shrink", "subtract"} else pct
        percentage_deltas[field] = signed_pct

    for m in _ABSOLUTE_PERCENT_OF_PATTERN.finditer(text):
        if any(not (m.end() <= s or m.start() >= e) for s, e in consumed_spans):
            continue
        consumed_spans.append(m.span())
        field = _canonical_param_name(m.group("field"))
        target_pct = float(m.group("val"))
        percentage_deltas[field] = round(target_pct - 100.0, 6)

    # 3. Relative deltas ("increase the length by 20 mm") + compound follow-ons ("and length by 20 mm")
    for m in _RELATIVE_DELTA_PATTERN.finditer(text):
        if any(not (m.end() <= s or m.start() >= e) for s, e in consumed_spans):
            continue
        consumed_spans.append(m.span())
        field = _canonical_param_name(m.group("field"))
        verb = m.group("verb").lower()
        raw_val = float(m.group("val"))
        unit_text = m.group("unit") or spec.units
        signed_mm = _convert_scalar_to_mm(raw_val, unit_text)
        if verb in {"decrease", "reduce", "shrink", "subtract"}:
            signed_mm = -signed_mm
        relative_deltas[field] = signed_mm

    def _prior_negative_polarity(pos: int) -> bool | None:
        verbs = [vm.group("verb").lower() for vm in _POLARITY_VERB_PATTERN.finditer(text[:pos])]
        if not verbs:
            return None
        return verbs[-1] in {"decrease", "reduce", "shrink", "subtract"}

    for m in _IMPLICIT_PERCENT_PATTERN.finditer(text):
        if any(not (m.end() <= s or m.start() >= e) for s, e in consumed_spans):
            continue
        is_neg = _prior_negative_polarity(m.start())
        if is_neg is None:
            continue
        consumed_spans.append(m.span())
        field = _canonical_param_name(m.group("field"))
        pct = float(m.group("val"))
        percentage_deltas[field] = -pct if is_neg else pct

    for m in _IMPLICIT_RELATIVE_PATTERN.finditer(text):
        if any(not (m.end() <= s or m.start() >= e) for s, e in consumed_spans):
            continue
        is_neg = _prior_negative_polarity(m.start())
        if is_neg is None:
            continue
        consumed_spans.append(m.span())
        field = _canonical_param_name(m.group("field"))
        raw_val = float(m.group("val"))
        unit_text = m.group("unit") or spec.units
        signed_mm = _convert_scalar_to_mm(raw_val, unit_text)
        relative_deltas[field] = -signed_mm if is_neg else signed_mm

    # 4. Absolute field edits ("thickness to 8 mm", "hole diameter to 10 mm")
    for m in _EDIT_DIM_PATTERN.finditer(text):
        if any(not (m.end() <= s or m.start() >= e) for s, e in consumed_spans):
            continue
        consumed_spans.append(m.span())
        field = _canonical_param_name(m.group("field"))
        raw_val = float(m.group("val"))
        unit_text = m.group("unit") or spec.units
        changes[field] = (
            int(round(raw_val))
            if field in INTEGER_PARAMETER_FIELDS
            else _convert_scalar_to_mm(raw_val, unit_text)
        )

    # 5. Postfix adjectives ("150 mm long and 80 mm wide", "60 mm high", "0.8 cm thick")
    for m in _POSTFIX_ADJ_PATTERN.finditer(text):
        if any(not (m.end() <= s or m.start() >= e) for s, e in consumed_spans):
            continue
        consumed_spans.append(m.span())
        field = _ADJ_TO_FIELD[m.group("adj").lower()]
        raw_val = float(m.group("val"))
        unit_text = m.group("unit") or spec.units
        changes[field] = _convert_scalar_to_mm(raw_val, unit_text)

    # 5b. Multiplier phrasing: "double the thickness", "halve the length", "reduce thickness by half"
    for m in _DOUBLE_PATTERN.finditer(text):
        consumed_spans.append(m.span())
        field = _canonical_param_name(m.group("field"))
        percentage_deltas[field] = 100.0

    for m in _HALVE_PATTERN.finditer(text):
        consumed_spans.append(m.span())
        field = _canonical_param_name(m.group("field") or m.group("field2"))
        percentage_deltas[field] = -50.0

    # 5c. Explicit indexed or coordinate-matched hole update ("move hole 1 to (20,20)" or "move the hole at (15,15) to (20,20)")
    hole_positions_patch: list[dict[str, float]] | None = None
    for m in _HOLE_AT_COORD_EDIT_PATTERN.finditer(text):
        existing_holes = spec.parameters.hole_positions
        if not existing_holes:
            return (
                ModificationPatch(
                    operation="clarify",
                    reason="No explicit hole_positions coordinates exist to match.",
                    clarification_questions=[
                        "Current specification uses symmetric corner edge_offset rather than explicit hole_positions. Supply full explicit coordinates or hole index."
                    ],
                ),
                warnings,
            )
        src_unit = m.group("sunit") or spec.units
        dst_unit = m.group("tunit") or spec.units
        sx_mm = _convert_scalar_to_mm(float(m.group("sx")), src_unit)
        sy_mm = _convert_scalar_to_mm(float(m.group("sy")), src_unit)
        tx_mm = _convert_scalar_to_mm(float(m.group("tx")), dst_unit)
        ty_mm = _convert_scalar_to_mm(float(m.group("ty")), dst_unit)
        matched_indices = [
            i
            for i, pt in enumerate(existing_holes)
            if math.hypot(float(pt["x"]) - sx_mm, float(pt["y"]) - sy_mm) <= 0.1
        ]
        if len(matched_indices) != 1:
            return (
                ModificationPatch(
                    operation="clarify",
                    reason="Target hole coordinate did not match a unique existing hole.",
                    clarification_questions=[
                        f"Could not uniquely locate hole at ({sx_mm}, {sy_mm}) mm. Please specify one of the existing hole coordinates or its 1-based hole index."
                    ],
                ),
                warnings,
            )
        if hole_positions_patch is None:
            hole_positions_patch = [{"x": float(p["x"]), "y": float(p["y"])} for p in existing_holes]
        hole_positions_patch[matched_indices[0]] = {"x": tx_mm, "y": ty_mm}

    for m in _HOLE_COORD_EDIT_PATTERN.finditer(text):
        existing_holes = spec.parameters.hole_positions
        idx = int(m.group("idx")) - 1
        if existing_holes is None or idx < 0 or idx >= len(existing_holes):
            return None, warnings
        if hole_positions_patch is None:
            hole_positions_patch = [{"x": float(p["x"]), "y": float(p["y"])} for p in existing_holes]
        unit_text = m.group("unit") or spec.units
        hole_positions_patch[idx] = {
            "x": _convert_scalar_to_mm(float(m.group("x")), unit_text),
            "y": _convert_scalar_to_mm(float(m.group("y")), unit_text),
        }

    # 6. Explicit material update ("Change the material to steel")
    detected_material = detect_material_in_text(text)

    if changes or relative_deltas or percentage_deltas or hole_positions_patch is not None or detected_material is not None:
        return (
            ModificationPatch(
                operation="update_parameters",
                changes=changes,
                relative_deltas=relative_deltas,
                percentage_deltas=percentage_deltas,
                units="mm",
                material=detected_material,
                hole_positions=hole_positions_patch,
            ),
            warnings,
        )

    return None, warnings


class ClarificationService:
    """Processes single- and multi-round user clarifications without losing existing design fields."""

    def __init__(self, provider: Any | None = None, max_repair_attempts: int = 2) -> None:
        self._provider = provider
        self._max_repair_attempts = max(0, max_repair_attempts)

    def apply_clarification(
        self,
        original_prompt: str,
        previous_spec: DesignSpecification,
        user_answer: str,
    ) -> tuple[DesignSpecification, list[str]]:
        if previous_spec is None:
            raise ValueError("Previous design specification context is required for clarification.")
        if not isinstance(user_answer, str) or not user_answer.strip():
            raise ValueError("Clarification answer must be a non-empty string.")

        request_id = uuid.uuid4().hex[:10]
        started = time.perf_counter()
        base = previous_spec.model_copy(deep=True)
        if _VAGUE_COMPARATIVE_PATTERN.search(user_answer) and not re.search(r"\d", user_answer):
            ambiguous = base.model_copy(deep=True)
            ambiguous.status = "needs_clarification"
            ambiguous.clarification_questions = [
                f"Clarification answer '{user_answer.strip()}' was ambiguous. "
                + (
                    " ".join(build_clarification_questions(base.missing_parameters, base.units))
                    if base.missing_parameters
                    else "Please state numeric dimensions clearly."
                )
            ]
            return ambiguous, ["Clarification answer was vague; preserved existing parameters without guessing."]
        explicit_switch = _detect_explicit_model_switch(user_answer)
        if explicit_switch is not None and explicit_switch != base.model_type:
            preserved_params = base.parameters.model_copy(deep=True)
            base = DesignSpecification(
                schema_version=base.schema_version,
                status="needs_clarification",
                model_type=explicit_switch,  # type: ignore[arg-type]
                units=base.units,
                material=base.material,
                parameters=preserved_params,
                missing_parameters=[],
            )
            base.missing_parameters = detect_missing_parameters(base)
            if not base.missing_parameters:
                checked_switched = apply_missing_dimension_checks(
                    base, source_prompt=f"{original_prompt}\n{user_answer}"
                )
                if checked_switched.status == "ready" or checked_switched.missing_parameters:
                    return checked_switched, [
                        f"Preserved extracted dimensions while classifying geometry as '{explicit_switch}'."
                    ]
        patch, warnings = _try_deterministic_parameter_updates(base, user_answer)

        if patch is not None:
            merged_spec, patch_warnings = _apply_patch_to_specification(base, patch)
            merged_spec.missing_parameters = [
                m for m in base.missing_parameters if m not in patch.changes
            ]
            checked = apply_missing_dimension_checks(
                merged_spec, source_prompt=user_answer
            )
            emit_ai_diagnostic_log(
                AIInvocationTrace(
                    request_id=request_id,
                    operation="clarification",
                    provider="deterministic",
                    model="regex_patch",
                    latency_ms=(time.perf_counter() - started) * 1000.0,
                    parse_result="ok",
                    schema_validation_result="ok",
                    repair_attempts=0,
                    final_status=checked.status,
                ),
                user_prompt=user_answer,
                final_spec=checked.model_dump(),
            )
            return checked, warnings + patch_warnings

        if self._provider is None:
            ambiguous = base.model_copy(deep=True)
            ambiguous.status = "needs_clarification"
            ambiguous.clarification_questions = [
                f"Clarification answer '{user_answer.strip()}' was ambiguous. "
                + (
                    " ".join(build_clarification_questions(base.missing_parameters, base.units))
                    if base.missing_parameters
                    else "Please state numeric dimensions clearly."
                )
            ]
            return ambiguous, ["Clarification answer could not be mapped unambiguously without guessing."]

        prompt = build_clarification_prompt(
            original_prompt=original_prompt,
            previous_spec_json=base.model_dump_json(),
            missing_parameters=base.missing_parameters,
            user_answer=user_answer,
        )
        updated, repair_count, raw_text = self._invoke_with_bounded_repair(prompt)

        # Preserve immutable design identity & existing non-null dimensions from previous_spec
        merged_params = base.parameters.model_dump()
        for k, v in updated.parameters.model_dump().items():
            if v is not None:
                merged_params[k] = v
        updated.parameters = DesignParameters.model_validate(merged_params)
        # Preserve existing model_type unless user explicitly switched geometry type in their answer
        explicit_switch = _detect_explicit_model_switch(user_answer)
        if explicit_switch is not None and updated.model_type != explicit_switch:
            updated.model_type = explicit_switch  # type: ignore[assignment]
        elif base.model_type != "unsupported":
            updated.model_type = base.model_type

        updated.material = normalize_material(
            updated.material, source_prompt=f"{original_prompt}\n{user_answer}"
        )
        if base.material != "unspecified" and updated.material == "unspecified":
            updated.material = base.material

        updated, unit_warnings = normalize_units_to_mm(updated, source_prompt=user_answer)
        checked = apply_missing_dimension_checks(
            updated, source_prompt=f"{original_prompt}\n{user_answer}"
        )
        emit_ai_diagnostic_log(
            AIInvocationTrace(
                request_id=request_id,
                operation="clarification",
                provider=str(getattr(self._provider, "provider_name", "unknown")),
                model=str(getattr(self._provider, "model_name", "")),
                latency_ms=(time.perf_counter() - started) * 1000.0,
                parse_result="ok",
                schema_validation_result="ok",
                repair_attempts=repair_count,
                final_status=checked.status,
            ),
            system_prompt=CLARIFICATION_SYSTEM_INSTRUCTION,
            user_prompt=prompt,
            raw_response=raw_text,
            final_spec=checked.model_dump(),
        )
        return checked, warnings + unit_warnings

    def _invoke_with_bounded_repair(self, prompt: str) -> tuple[DesignSpecification, int, str]:
        current_prompt = prompt
        last_raw = ""
        last_err = ""

        for attempt in range(1 + self._max_repair_attempts):
            raw_res = self._provider.generate_structured_json(
                prompt=current_prompt,
                system_instruction=CLARIFICATION_SYSTEM_INSTRUCTION,
                response_schema=DesignSpecification,
            )
            last_raw = str(raw_res.get("raw_text") or "")
            raw_payload = raw_res.get("parsed_json")
            try:
                if raw_payload is None:
                    raw_payload = parse_raw_json_object(last_raw)
                sanitized = sanitize_specification_payload(raw_payload)
                return DesignSpecification.model_validate(sanitized), attempt, last_raw
            except (JsonParseError, ValidationError, ValueError) as exc:
                last_err = str(exc)
                current_prompt = build_json_repair_prompt(last_raw or str(raw_payload), last_err)

        raise ValueError(f"Clarification response failed schema validation after repair: {last_err}")


class ModificationService:
    """Contextual natural-language modification service using deterministic parameter patches."""

    def __init__(self, provider: Any | None = None, max_repair_attempts: int = 2) -> None:
        self._provider = provider
        self._max_repair_attempts = max(0, max_repair_attempts)

    def apply_modification(
        self,
        existing_spec: DesignSpecification | None,
        modification_request: str,
    ) -> tuple[DesignSpecification, list[str]]:
        if existing_spec is None:
            raise ValueError("Existing design specification context is required before modifying a design.")
        if not isinstance(modification_request, str) or not modification_request.strip():
            raise ValueError("Modification request must be a non-empty string.")

        request_id = uuid.uuid4().hex[:10]
        started = time.perf_counter()
        text = modification_request.strip()
        base = existing_spec.model_copy(deep=True)

        # Reject modifying an unsupported base design cleanly without mutating caller state
        if base.model_type == "unsupported":
            res = base.model_copy(deep=True)
            res.status = "unsupported"
            res.clarification_questions = [
                "Cannot modify an unsupported geometry specification. Create a supported CAD shape first."
            ]
            return res, ["Existing specification is unsupported."]

        # 1. Explicit unsupported mechanism check (gears, threads, blind holes, etc.)
        for pat, msg in _UNSUPPORTED_FEATURE_PATTERNS:
            if pat.search(text):
                res = base.model_copy(deep=True)
                res.status = "unsupported"
                res.clarification_questions = [msg]
                emit_ai_diagnostic_log(
                    AIInvocationTrace(
                        request_id=request_id,
                        operation="modification",
                        provider="deterministic",
                        model="unsupported_guard",
                        latency_ms=(time.perf_counter() - started) * 1000.0,
                        parse_result="ok",
                        schema_validation_result="ok",
                        final_status="unsupported",
                    ),
                    user_prompt=text,
                )
                return res, [msg]

        # 2. Explicit vague/ambiguous comparative check with no numbers ("Make the plate bigger")
        if _VAGUE_COMPARATIVE_PATTERN.search(text) and not re.search(r"\d", text):
            res = base.model_copy(deep=True)
            res.status = "needs_clarification"
            res.clarification_questions = [
                "Modification request is ambiguous. Specify which dimension(s) should change and by how much (e.g. 'Increase thickness to 8 mm' or 'Increase length by 20 mm')."
            ]
            return res, ["Ambiguous comparative modification; no scale factor fabricated."]

        # 3. Deterministic NLP patch parsing (relative %, relative mm, multi-field, postfix, material)
        det_patch, warnings = _try_deterministic_parameter_updates(base, text)
        if det_patch is not None:
            if det_patch.operation == "clarify":
                res = base.model_copy(deep=True)
                res.status = "needs_clarification"
                res.clarification_questions = det_patch.clarification_questions or [
                    det_patch.reason or "Please specify which parameters should change and by how much."
                ]
                return res, warnings
            merged, patch_warnings = _apply_patch_to_specification(base, det_patch)
            checked = apply_missing_dimension_checks(merged, source_prompt=text)
            emit_ai_diagnostic_log(
                AIInvocationTrace(
                    request_id=request_id,
                    operation="modification",
                    provider="deterministic",
                    model="regex_patch",
                    latency_ms=(time.perf_counter() - started) * 1000.0,
                    parse_result="ok",
                    schema_validation_result="ok",
                    final_status=checked.status,
                ),
                user_prompt=text,
                final_spec=checked.model_dump(),
            )
            return checked, warnings + patch_warnings

        if self._provider is None:
            ambiguous = base.model_copy(deep=True)
            ambiguous.status = "needs_clarification"
            ambiguous.clarification_questions = [
                f"Modification request '{text}' is ambiguous. "
                "Please specify the exact parameter name and numeric value (for example: 'Increase thickness to 8 mm')."
            ]
            return ambiguous, ["Ambiguous modification request; preserved existing parameters."]

        # 4. Structured AI ModificationPatch extraction + bounded repair + deterministic merge
        base_json = base.model_dump_json()
        prompt = build_modification_prompt(
            previous_spec_json=base_json,
            modification_request=text,
        )
        patch, repair_count, raw_text = self._invoke_patch_with_repair(
            prompt,
            modification_request=text,
            previous_spec_json=base_json,
        )

        if patch.operation == "unsupported":
            res = base.model_copy(deep=True)
            res.status = "unsupported"
            res.clarification_questions = patch.clarification_questions or [
                patch.reason or "Requested modification is unsupported."
            ]
            return res, warnings

        if patch.operation == "clarify":
            res = base.model_copy(deep=True)
            res.status = "needs_clarification"
            res.clarification_questions = patch.clarification_questions or [
                patch.reason or "Please specify which parameters should change and by how much."
            ]
            return res, warnings

        if patch.operation == "invalid" and not patch.changes and not patch.relative_deltas and not patch.percentage_deltas:
            res = base.model_copy(deep=True)
            res.status = "invalid"
            res.clarification_questions = patch.clarification_questions or [
                patch.reason or "Requested modification produces invalid dimensions."
            ]
            return res, warnings

        merged, patch_warnings = _apply_patch_to_specification(base, patch)
        checked = apply_missing_dimension_checks(merged, source_prompt=text)
        emit_ai_diagnostic_log(
            AIInvocationTrace(
                request_id=request_id,
                operation="modification",
                provider=str(getattr(self._provider, "provider_name", "unknown")),
                model=str(getattr(self._provider, "model_name", "")),
                latency_ms=(time.perf_counter() - started) * 1000.0,
                parse_result="ok",
                schema_validation_result="ok",
                repair_attempts=repair_count,
                final_status=checked.status,
            ),
            system_prompt=MODIFICATION_SYSTEM_INSTRUCTION,
            user_prompt=prompt,
            raw_response=raw_text,
            final_spec=checked.model_dump(),
        )
        return checked, warnings + patch_warnings

    def _invoke_patch_with_repair(
        self,
        prompt: str,
        *,
        modification_request: str = "",
        previous_spec_json: str = "",
    ) -> tuple[ModificationPatch, int, str]:
        current_prompt = prompt
        last_raw = ""
        last_err = ""

        for attempt in range(1 + self._max_repair_attempts):
            raw_res = self._provider.generate_structured_json(
                prompt=current_prompt,
                system_instruction=MODIFICATION_SYSTEM_INSTRUCTION,
                response_schema=ModificationPatch,
            )
            last_raw = str(raw_res.get("raw_text") or "")
            raw_payload = raw_res.get("parsed_json")
            try:
                if raw_payload is None:
                    raw_payload = parse_raw_json_object(last_raw)
                if not isinstance(raw_payload, dict):
                    raise ValueError("ModificationPatch output must be a JSON object.")
                cleaned_patch = dict(raw_payload)
                if cleaned_patch.get("units") is None:
                    cleaned_patch["units"] = "mm"
                if isinstance(cleaned_patch.get("operation"), str):
                    cleaned_patch["operation"] = cleaned_patch["operation"].strip().lower()
                patch = ModificationPatch.model_validate(cleaned_patch)
                if (
                    patch.operation == "update_parameters"
                    and not patch.changes
                    and not patch.relative_deltas
                    and not patch.percentage_deltas
                    and patch.hole_positions is None
                    and not (patch.material and patch.material.strip())
                ):
                    raise ValueError(
                        "ModificationPatch with operation='update_parameters' must include at least one parameter edit, delta, or material change."
                    )
                # Verify all patch parameter keys exist in DesignParameters schema
                for k in list(patch.changes) + list(patch.relative_deltas) + list(patch.percentage_deltas):
                    if _canonical_param_name(k) not in SCALAR_EDITABLE_FIELDS:
                        raise ValueError(f"Unauthorized patch field '{k}'.")
                return patch, attempt, last_raw
            except (JsonParseError, ValidationError, ValueError) as exc:
                last_err = str(exc)
                current_prompt = build_modification_patch_repair_prompt(
                    last_raw or str(raw_payload),
                    last_err,
                    modification_request=modification_request,
                    previous_spec_json=previous_spec_json,
                )

        raise ValueError(f"Modification output failed structured patch validation after repair: {last_err}")
