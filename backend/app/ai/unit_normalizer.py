"""Deterministic linear unit normalization for AI-extracted CAD specifications."""

import re
from typing import Iterable

from app.schemas.design import DesignParameters, DesignSpecification

UNIT_ALIASES: dict[str, str] = {
    "mm": "mm",
    "millimetre": "mm",
    "millimetres": "mm",
    "millimeter": "mm",
    "millimeters": "mm",
    "cm": "cm",
    "centimetre": "cm",
    "centimetres": "cm",
    "centimeter": "cm",
    "centimeters": "cm",
    "m": "m",
    "metre": "m",
    "metres": "m",
    "meter": "m",
    "meters": "m",
    "in": "in",
    "inch": "in",
    "inches": "in",
}

UNIT_TO_MM_FACTOR: dict[str, float] = {
    "mm": 1.0,
    "cm": 10.0,
    "m": 1000.0,
    "in": 25.4,
    "inch": 25.4,
}

LINEAR_DIMENSION_FIELDS = (
    "length",
    "width",
    "thickness",
    "height",
    "radius",
    "diameter",
    "hole_diameter",
    "edge_offset",
    "outer_diameter",
    "inner_diameter",
    "bore_diameter",
    "bolt_hole_diameter",
    "bolt_circle_diameter",
)

_MIXED_DIM_UNIT_PATTERN = re.compile(
    r"(?P<val>[-+]?\d+(?:\.\d+)?)\s*(?P<unit>millimetres?|millimeters?|mm|centimetres?|centimeters?|cm|metres?|meters?|m|inches?|inch|in)\b",
    re.IGNORECASE,
)


def canonicalize_unit(unit: str | None) -> str:
    """Normalize unit spelling variants to 'mm', 'cm', 'm', or 'in'."""
    key = (unit or "mm").strip().lower()
    return UNIT_ALIASES.get(key, key)


def detect_prompt_units(prompt: str | None) -> set[str]:
    """Return canonical units explicitly written alongside numbers in the user prompt."""
    if not prompt:
        return set()
    found: set[str] = set()
    for match in _MIXED_DIM_UNIT_PATTERN.finditer(prompt):
        found.add(canonicalize_unit(match.group("unit")))
    return found


def has_explicit_units(prompt: str | None) -> bool:
    """Return True if the user prompt explicitly mentions any supported dimensional unit."""
    return len(detect_prompt_units(prompt)) > 0


def _scale_value(value: float, factor: float) -> float:
    return round(float(value) * factor, 6)


def _almost_equal(a: float, b: float, tol: float = 1e-4) -> bool:
    return abs(a - b) <= tol * max(1.0, abs(a), abs(b))


def normalize_units_to_mm(
    spec: DesignSpecification,
    source_prompt: str | None = None,
) -> tuple[DesignSpecification, list[str]]:
    """
    Deterministically convert dimensions to millimetres while preventing double conversion.

    Handles:
    1. Pure non-mm payloads (cm, m, in/inch) -> scales linear fields + hole_positions to mm.
    2. Mixed-unit prompts (e.g. '0.1 m, 60 mm, 0.5 cm') -> prevents scaling values the LLM already
       converted to mm, or converts per-dimension raw values matching prompt occurrences.
    3. Unitless prompts -> retains documented metric 'mm' default with explicit warning.
    """
    warnings: list[str] = []
    canonical_unit = canonicalize_unit(spec.units)
    if canonical_unit in UNIT_TO_MM_FACTOR:
        spec.units = canonical_unit  # type: ignore[assignment]

    prompt_units = detect_prompt_units(source_prompt)

    # Guard against mixed-unit double conversion or already-mm LLM conversion
    if source_prompt and len(prompt_units) > 1:
        # Collect exact (value, unit -> mm_value) pairs mentioned in prompt
        prompt_pairs = [
            (float(m.group("val")), UNIT_TO_MM_FACTOR[canonicalize_unit(m.group("unit"))])
            for m in _MIXED_DIM_UNIT_PATTERN.finditer(source_prompt)
        ]
        canonical_factor = UNIT_TO_MM_FACTOR.get(canonical_unit, 1.0)
        params_data = spec.parameters.model_dump()
        converted_any = False

        if canonical_unit != "mm":
            spec.units = "mm"

        for field in LINEAR_DIMENSION_FIELDS:
            val = params_data.get(field)
            if not isinstance(val, (int, float)) or isinstance(val, bool):
                continue
            fval = float(val)
            # First check if LLM expressed this field in its declared top-level non-mm unit (e.g. units="m", width=0.06 for "60 mm")
            if canonical_factor != 1.0:
                scaled_by_top_unit = round(fval * canonical_factor, 6)
                if any(_almost_equal(scaled_by_top_unit, raw_v * fac) for raw_v, fac in prompt_pairs):
                    params_data[field] = scaled_by_top_unit
                    converted_any = True
                    continue

            # Check if LLM kept raw number from a non-mm prompt token (e.g. 0.1 for 0.1 m, or 0.5 for 0.5 cm)
            matching_raw = [raw_v * fac for raw_v, fac in prompt_pairs if _almost_equal(fval, raw_v)]
            matching_mm = [raw_v * fac for raw_v, fac in prompt_pairs if _almost_equal(fval, raw_v * fac)]
            if matching_mm and not any(_almost_equal(fval, raw_v) and fac != 1.0 for raw_v, fac in prompt_pairs):
                # Already normalized to mm by the LLM
                continue
            if len(set(round(x, 6) for x in matching_raw)) == 1:
                mm_target = round(matching_raw[0], 6)
                if not _almost_equal(mm_target, fval):
                    params_data[field] = mm_target
                    converted_any = True
                continue

            # Fallback: if value looks scaled down (e.g. 0.06 or 0.05 in m when prompt has 60 mm or 5 cm)
            if fval > 0:
                for infer_fac in (1000.0, 10.0, 25.4):
                    inferred_mm = round(fval * infer_fac, 6)
                    if any(
                        _almost_equal(inferred_mm, raw_v * fac)
                        and not _almost_equal(fval, raw_v * fac)
                        and not _almost_equal(fval, raw_v)
                        for raw_v, fac in prompt_pairs
                    ):
                        params_data[field] = inferred_mm
                        converted_any = True
                        break

        spec.parameters = DesignParameters.model_validate(params_data)
        if converted_any:
            warnings.append("Normalized mixed-unit dimensions deterministically to 'mm'.")
        else:
            warnings.append("Mixed-unit prompt validated in canonical 'mm' without double conversion.")
        return spec, warnings

    factor = UNIT_TO_MM_FACTOR.get(canonical_unit, 1.0)
    if factor == 1.0:
        if source_prompt is not None and not has_explicit_units(source_prompt):
            warnings.append(
                "No explicit unit found in prompt; applied documented default unit 'mm'."
            )
        return spec, warnings

    # Check if the LLM ALREADY normalized values into mm despite setting spec.units != 'mm'
    if source_prompt and len(prompt_units) == 1:
        raw_numbers = [float(m.group("val")) for m in _MIXED_DIM_UNIT_PATTERN.finditer(source_prompt)]
        params_data = spec.parameters.model_dump()
        present_vals = [
            float(params_data[f])
            for f in LINEAR_DIMENSION_FIELDS
            if isinstance(params_data.get(f), (int, float)) and not isinstance(params_data.get(f), bool)
        ]
        if present_vals and raw_numbers:
            looks_already_mm = all(
                any(_almost_equal(v, rn * factor) for rn in raw_numbers) for v in present_vals
            ) and not any(any(_almost_equal(v, rn) for rn in raw_numbers) for v in present_vals)
            if looks_already_mm:
                spec.units = "mm"
                warnings.append("Detected values already normalized to 'mm'; skipped duplicate scaling.")
                return spec, warnings

    params_data = spec.parameters.model_dump()
    for field in LINEAR_DIMENSION_FIELDS:
        val = params_data.get(field)
        if isinstance(val, (int, float)) and not isinstance(val, bool):
            params_data[field] = _scale_value(val, factor)

    hole_positions = params_data.get("hole_positions")
    if isinstance(hole_positions, list):
        params_data["hole_positions"] = [
            {
                "x": _scale_value(float(pt["x"]), factor),
                "y": _scale_value(float(pt["y"]), factor),
            }
            for pt in hole_positions
            if isinstance(pt, dict) and "x" in pt and "y" in pt
        ]

    warnings.append(f"Normalized dimensions from '{canonical_unit}' to 'mm' (factor {factor}).")
    spec.parameters = DesignParameters.model_validate(params_data)
    spec.units = "mm"
    return spec, warnings
