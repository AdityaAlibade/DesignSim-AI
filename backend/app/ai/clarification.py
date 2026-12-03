"""Missing-dimension, conflict detection, follow-up clarification, and modification services."""

import math
import re
from typing import Any

from pydantic import ValidationError

from app.ai.json_parser import build_json_repair_prompt, sanitize_specification_payload
from app.ai.material_normalizer import normalize_material
from app.ai.prompt_templates import (
    SYSTEM_INSTRUCTION,
    build_clarification_prompt,
    build_modification_prompt,
)
from app.ai.unit_normalizer import UNIT_TO_MM_FACTOR, canonicalize_unit, normalize_units_to_mm
from app.schemas.design import DesignParameters, DesignSpecification

REQUIRED_PARAMETERS_BY_MODEL: dict[str, tuple[str, ...]] = {
    "mounting_plate": ("length", "width", "thickness"),
    "rectangular_plate": ("length", "width", "thickness"),
    "box": ("length", "width", "thickness"),
    "l_bracket": ("length", "width", "height", "thickness"),
    "circular_flange": ("outer_diameter", "thickness"),
    "cylinder": ("height",),
}

POSITIVE_DIMENSION_FIELDS = (
    "length",
    "width",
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

_UNSUPPORTED_FEATURE_PATTERNS: list[tuple[re.Pattern[str], str]] = [
    (re.compile(r"\bblind[\s_-]*holes?\b", re.IGNORECASE), "Blind holes are not yet supported (only through-holes)."),
    (re.compile(r"\bcounters(?:unk|ink)\b", re.IGNORECASE), "Countersunk holes are not yet supported (only plain cylindrical through-holes)."),
    (re.compile(r"\bcounterbor(?:e|ed)\b", re.IGNORECASE), "Counterbored holes are not yet supported (only plain cylindrical through-holes)."),
    (re.compile(r"\bhollow\s+(?:pipe|tube|cylinder)\b", re.IGNORECASE), "Hollow pipes/tubes cannot be mapped to a solid cylinder."),
]

_EDIT_DIM_PATTERN = re.compile(
    r"(?:change|set|update|increase|decrease|make|thickness|length|width|height|radius|diameter|hole_diameter|hole\s+diameter|edge_offset|edge\s+offset)?\s*"
    r"(?P<field>length|width|thickness|height|radius|diameter|hole[\s_]diameter|edge[\s_]offset)\s*"
    r"(?:is|=|:|to|should\s+be|be|of)?\s*(?P<val>[-+]?\d+(?:\.\d+)?)\s*"
    r"(?P<unit>millimetres?|millimeters?|mm|centimetres?|centimeters?|cm|metres?|meters?|m|inches?|inch|in)?\b",
    re.IGNORECASE,
)

_SINGLE_NUMBER_UNIT_PATTERN = re.compile(
    r"^\s*(?P<val>[-+]?\d+(?:\.\d+)?)\s*(?P<unit>millimetres?|millimeters?|mm|centimetres?|centimeters?|cm|metres?|meters?|m|inches?|inch|in)?\s*$",
    re.IGNORECASE,
)


def detect_semantic_conflicts(spec: DesignSpecification, source_prompt: str | None = None) -> list[str]:
    """Detect semantic geometry conflicts (e.g. cylinder radius vs diameter mismatch, unsupported features)."""
    conflicts: list[str] = []
    params = spec.parameters

    if spec.model_type == "cylinder" and params.radius is not None and params.diameter is not None:
        if params.radius > 0 and params.diameter > 0:
            if abs(params.diameter - (2.0 * params.radius)) > 1e-4:
                conflicts.append(
                    f"Conflicting cylinder dimensions: radius={params.radius} {spec.units} "
                    f"(implied diameter {2.0 * params.radius} {spec.units}) conflicts with diameter={params.diameter} {spec.units}."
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
        if (hole_count is not None and hole_count > 0) or hole_diameter is not None:
            if "hole_count" not in required:
                required.append("hole_count")
            if "hole_diameter" not in required:
                required.append("hole_diameter")
            if params_dict.get("hole_positions") is None:
                if hole_count in (None, 4) and "edge_offset" not in required:
                    required.append("edge_offset")
                elif hole_count is not None and hole_count != 4 and "hole_positions" not in required:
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
    # Sanitize junk tokens & bogus 'units' entries first so LLM hallucinations cannot break status
    spec.missing_parameters = [
        item
        for item in spec.missing_parameters
        if item and item.strip().lower() not in {"none", "null", "n/a", "na", "units"}
    ]

    if spec.model_type == "unsupported":
        spec.status = "unsupported"
        return spec

    conflicts = detect_semantic_conflicts(spec, source_prompt=source_prompt)
    if conflicts:
        # Unsupported sub-features like hollow pipe or blind hole -> unsupported; geometric conflicts -> invalid
        is_unsupported_feature = any("not yet supported" in c.lower() or "hollow pipes" in c.lower() for c in conflicts)
        spec.status = "unsupported" if is_unsupported_feature else "invalid"
        spec.clarification_questions = conflicts
        return spec

    invalid = detect_invalid_parameters(spec)
    if invalid:
        spec.status = "invalid"
        spec.clarification_questions = [
            f"Invalid value for '{field}': dimensions must be strictly positive."
            for field in invalid
        ]
        return spec

    missing = detect_missing_parameters(spec)
    if missing:
        spec.status = "needs_clarification"
        # Preserve only real schema missing fields
        spec.missing_parameters = sorted(set(missing))
        spec.clarification_questions = build_clarification_questions(
            spec.missing_parameters, spec.units
        )
        return spec

    # If AI originally marked needs_clarification for spurious reasons (e.g. missing_parameters=["none"])
    # while every required parameter is actually present and valid, normalize cleanly to ready!
    if spec.status == "needs_clarification" and not spec.missing_parameters:
        spec.status = "ready"
        spec.clarification_questions = []
    elif spec.status == "ready":
        spec.missing_parameters = []
        spec.clarification_questions = []

    return spec


def _convert_scalar_to_mm(value: float, unit_text: str | None) -> float:
    unit_key = canonicalize_unit(unit_text or "mm")
    factor = UNIT_TO_MM_FACTOR.get(unit_key, 1.0)
    return round(float(value) * factor, 6)


def _try_deterministic_parameter_updates(
    spec: DesignSpecification,
    answer: str,
) -> tuple[dict[str, float] | None, list[str]]:
    """
    Parse explicit scalar field assignments or single scalar answer when unambiguous.
    Returns (updates_in_mm, warnings). Returns (None, []) when LLM clarification should handle it.
    """
    text = (answer or "").strip()
    if not text:
        return None, []

    updates: dict[str, float] = {}
    warnings: list[str] = []

    # Case 1: Single missing parameter + bare scalar answer like "5 mm" or "0.5 cm" or "5"
    single_match = _SINGLE_NUMBER_UNIT_PATTERN.match(text)
    if single_match and len(spec.missing_parameters) == 1:
        target_field = spec.missing_parameters[0]
        raw_val = float(single_match.group("val"))
        unit_text = single_match.group("unit")
        if unit_text is None:
            warnings.append(f"No unit stated for '{target_field}'; interpreted as '{spec.units}'.")
            unit_text = spec.units
        updates[target_field] = _convert_scalar_to_mm(raw_val, unit_text)
        return updates, warnings

    # Case 2: Explicit named field updates, e.g. "Thickness is 5 mm, and change length to 120 mm."
    for match in _EDIT_DIM_PATTERN.finditer(text):
        field = match.group("field").strip().lower().replace(" ", "_")
        raw_val = float(match.group("val"))
        unit_text = match.group("unit")
        if unit_text is None:
            unit_text = spec.units
        updates[field] = _convert_scalar_to_mm(raw_val, unit_text)

    if updates:
        return updates, warnings

    return None, warnings


class ClarificationService:
    """Processes user clarification follow-ups while preserving original prompt & extracted fields."""

    def __init__(self, provider: Any | None = None) -> None:
        self._provider = provider

    def apply_clarification(
        self,
        original_prompt: str,
        previous_spec: DesignSpecification,
        user_answer: str,
    ) -> tuple[DesignSpecification, list[str]]:
        if not isinstance(user_answer, str) or not user_answer.strip():
            raise ValueError("Clarification answer must be a non-empty string.")

        base = previous_spec.model_copy(deep=True)
        updates, warnings = _try_deterministic_parameter_updates(base, user_answer)

        if updates is not None:
            params_dict = base.parameters.model_dump()
            for key, val in updates.items():
                if key in params_dict or hasattr(base.parameters, key):
                    params_dict[key] = val
            base.parameters = DesignParameters.model_validate(params_dict)
            base.units = "mm"
            base.missing_parameters = [m for m in base.missing_parameters if m not in updates]
            # Re-run deterministic checks cleanly; preserve existing status intent as ready unless still missing/invalid
            base.status = "ready"
            checked = apply_missing_dimension_checks(base, source_prompt=f"{original_prompt}\n{user_answer}")
            return checked, warnings

        if self._provider is None:
            # Ambiguous text with no LLM provider configured: ask user cleanly instead of guessing
            ambiguous = base.model_copy(deep=True)
            ambiguous.status = "needs_clarification"
            ambiguous.clarification_questions = [
                f"Clarification answer '{user_answer.strip()}' was ambiguous. "
                + (" ".join(build_clarification_questions(base.missing_parameters, base.units)) if base.missing_parameters else "Please state numeric dimensions clearly.")
            ]
            return ambiguous, ["Clarification answer could not be mapped unambiguously without guessing."]

        prompt = build_clarification_prompt(
            original_prompt=original_prompt,
            previous_spec_json=base.model_dump_json(),
            missing_parameters=base.missing_parameters,
            user_answer=user_answer,
        )
        raw_res = self._provider.generate_structured_json(
            prompt=prompt,
            system_instruction=SYSTEM_INSTRUCTION,
            response_schema=DesignSpecification,
        )
        sanitized = sanitize_specification_payload(raw_res["parsed_json"])
        try:
            updated = DesignSpecification.model_validate(sanitized)
        except ValidationError as exc:
            repair_prompt = build_json_repair_prompt(str(sanitized), str(exc))
            repaired = self._provider.generate_structured_json(
                prompt=repair_prompt,
                system_instruction=SYSTEM_INSTRUCTION,
                response_schema=DesignSpecification,
            )
            updated = DesignSpecification.model_validate(sanitize_specification_payload(repaired["parsed_json"]))

        # Preserve immutable design identity / untouched parameters from previous_spec unless changed
        merged_params = base.parameters.model_dump()
        for k, v in updated.parameters.model_dump().items():
            if v is not None:
                merged_params[k] = v
        updated.parameters = DesignParameters.model_validate(merged_params)
        updated.material = normalize_material(updated.material, source_prompt=f"{original_prompt}\n{user_answer}")
        if base.material != "unspecified" and updated.material == "unspecified":
            updated.material = base.material

        updated, unit_warnings = normalize_units_to_mm(updated, source_prompt=user_answer)
        updated = apply_missing_dimension_checks(updated, source_prompt=f"{original_prompt}\n{user_answer}")
        return updated, warnings + unit_warnings


class ModificationService:
    """Foundation service for explicit incremental CAD edits (for future POST /modify)."""

    def __init__(self, provider: Any | None = None) -> None:
        self._provider = provider

    def apply_modification(
        self,
        existing_spec: DesignSpecification,
        modification_request: str,
    ) -> tuple[DesignSpecification, list[str]]:
        if not isinstance(modification_request, str) or not modification_request.strip():
            raise ValueError("Modification request must be a non-empty string.")

        base = existing_spec.model_copy(deep=True)
        # Ensure we use deterministic field parsing first for explicit edits like "Increase thickness to 8 mm"
        updates, warnings = _try_deterministic_parameter_updates(
            base.model_copy(update={"missing_parameters": []}),
            modification_request,
        )

        if updates is not None:
            params_dict = base.parameters.model_dump()
            for key, val in updates.items():
                if key in params_dict or hasattr(base.parameters, key):
                    params_dict[key] = val
            base.parameters = DesignParameters.model_validate(params_dict)
            base.units = "mm"
            base.status = "ready"
            checked = apply_missing_dimension_checks(base, source_prompt=modification_request)
            return checked, warnings

        if self._provider is None:
            ambiguous = base.model_copy(deep=True)
            ambiguous.status = "needs_clarification"
            ambiguous.clarification_questions = [
                f"Modification request '{modification_request.strip()}' is ambiguous. "
                "Please specify the exact parameter name and numeric value (for example: 'thickness to 8 mm')."
            ]
            return ambiguous, ["Ambiguous modification request; preserved existing parameters."]

        prompt = build_modification_prompt(
            previous_spec_json=base.model_dump_json(),
            modification_request=modification_request,
        )
        raw_res = self._provider.generate_structured_json(
            prompt=prompt,
            system_instruction=SYSTEM_INSTRUCTION,
            response_schema=DesignSpecification,
        )
        updated = DesignSpecification.model_validate(sanitize_specification_payload(raw_res["parsed_json"]))

        merged_params = base.parameters.model_dump()
        for k, v in updated.parameters.model_dump().items():
            if v is not None:
                merged_params[k] = v
        updated.parameters = DesignParameters.model_validate(merged_params)
        updated, unit_warnings = normalize_units_to_mm(updated, source_prompt=modification_request)
        updated = apply_missing_dimension_checks(updated, source_prompt=modification_request)
        return updated, warnings + unit_warnings
