"""Robust JSON extraction, sanitization, and bounded repair for untrusted LLM outputs."""

import json
import math
import re
from typing import Any

from app.schemas.design import DesignParameters, DesignSpecification

_VALID_STATUSES = {"ready", "needs_clarification", "invalid", "unsupported", "error"}
_VALID_UNITS = {"mm", "cm", "m", "in", "inch"}
_VALID_MODEL_TYPES = {
    "mounting_plate",
    "rectangular_plate",
    "square_plate",
    "circular_plate",
    "box",
    "cylinder",
    "hollow_cylinder",
    "l_bracket",
    "circular_flange",
    "unsupported",
}
_MODEL_TYPE_ALIASES: dict[str, str] = {
    "flange": "circular_flange",
    "circular flange": "circular_flange",
    "circular plate": "circular_plate",
    "round plate": "circular_plate",
    "circular disc": "circular_plate",
    "square plate": "square_plate",
    "hollow cylinder": "hollow_cylinder",
    "l-bracket": "l_bracket",
    "l bracket": "l_bracket",
    "angle_bracket": "l_bracket",
    "right_angle_bracket": "l_bracket",
    "mounting plate": "mounting_plate",
    "rectangular plate": "rectangular_plate",
    "plate": "rectangular_plate",
    "solid_cylinder": "cylinder",
    "shaft": "cylinder",
}
_NUMERIC_PARAMETER_FIELDS = (
    "length",
    "width",
    "side",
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
_INTEGER_PARAMETER_FIELDS = ("hole_count", "bolt_hole_count")
_ALLOWED_PARAMETER_KEYS = set(DesignParameters.model_fields.keys())
_JUNK_MISSING_TOKENS = {"none", "null", "n/a", "na", "nil", "empty", ""}


class JsonParseError(ValueError):
    """Raised when provider output cannot be safely parsed into a JSON object."""


def strip_json_fences(raw_text: str) -> str:
    """Remove surrounding Markdown code fences without altering JSON content."""
    text = (raw_text or "").strip()
    if text.startswith("```"):
        lines = text.splitlines()
        if lines and lines[0].lstrip().startswith("```"):
            lines = lines[1:]
        if lines and lines[-1].strip() == "```":
            lines = lines[:-1]
        text = "\n".join(lines).strip()
    return text


def extract_first_json_object(raw_text: str) -> str:
    """
    Extract the first balanced top-level JSON object substring from raw text.
    Useful when local LLMs emit explanatory prose before or after JSON.
    """
    cleaned = strip_json_fences(raw_text)
    if not cleaned:
        raise JsonParseError("AI provider returned an empty response.")

    if cleaned.startswith("{") and cleaned.endswith("}"):
        return cleaned

    start = cleaned.find("{")
    if start == -1:
        raise JsonParseError("No JSON object found in AI provider response.")

    depth = 0
    in_string = False
    escape = False
    for idx in range(start, len(cleaned)):
        ch = cleaned[idx]
        if escape:
            escape = False
            continue
        if ch == "\\" and in_string:
            escape = True
            continue
        if ch == '"':
            in_string = not in_string
            continue
        if in_string:
            continue
        if ch == "{":
            depth += 1
        elif ch == "}":
            depth -= 1
            if depth == 0:
                return cleaned[start : idx + 1]

    raise JsonParseError("Truncated or unbalanced JSON object in AI provider response.")


def parse_raw_json_object(raw_text: str) -> dict[str, Any]:
    """Parse raw model text into a Python dict using standard json.loads only."""
    candidate = extract_first_json_object(raw_text)
    try:
        parsed = json.loads(candidate)
    except json.JSONDecodeError as exc:
        raise JsonParseError(f"Malformed JSON from AI provider: {exc}") from exc

    if not isinstance(parsed, dict):
        raise JsonParseError(f"AI JSON output must be a JSON object, got {type(parsed).__name__}.")
    return parsed


def _coerce_safe_float(value: Any) -> Any:
    if value is None or isinstance(value, bool):
        return value
    if isinstance(value, (int, float)):
        return float(value) if not (math.isnan(value) or math.isinf(value)) else value
    if isinstance(value, str):
        text = value.strip()
        if not text or text.lower() in {"null", "none", "n/a", "unknown"}:
            return None
        match = re.fullmatch(r"[-+]?\d+(?:\.\d+)?", text)
        if match:
            return float(text)
    return value


def _coerce_safe_int(value: Any) -> Any:
    if value is None or isinstance(value, bool):
        return value
    if isinstance(value, int):
        return value
    if isinstance(value, float) and value.is_integer():
        return int(value)
    if isinstance(value, str):
        text = value.strip()
        if not text or text.lower() in {"null", "none", "n/a", "unknown"}:
            return None
        if re.fullmatch(r"[-+]?\d+", text):
            return int(text)
    return value


_STATUS_CANDIDATE_ALIASES: dict[str, str] = {
    "complete": "ready",
    "completed": "ready",
    "done": "ready",
    "finished": "ready",
    "success": "ready",
    "succeeded": "ready",
    "ok": "ready",
    "valid": "ready",
    "incomplete": "needs_clarification",
    "clarification_required": "needs_clarification",
    "clarify": "needs_clarification",
}
_UNRESOLVED_MODEL_TOKENS = {"", "null", "none", "n/a", "na", "nil", "unknown", "unrecognized"}


def is_unresolved_model_type(value: Any) -> bool:
    """Return True when raw model_type is null, 'null', empty, or an unknown placeholder."""
    if value is None:
        return True
    return str(value).strip().lower() in _UNRESOLVED_MODEL_TOKENS


def sanitize_specification_payload(payload: dict[str, Any]) -> dict[str, Any]:
    """
    Normalize common LLM payload quirks cleanly into canonical DesignSpecification dicts
    without fabricating any missing engineering dimensions.
    """
    if not isinstance(payload, dict):
        raise ValueError("AI output payload must be a dictionary.")

    cleaned: dict[str, Any] = dict(payload)

    # Unwrap common nested response envelopes (e.g. {"specification": {...}})
    for wrapper_key in ("specification", "design_specification", "result", "data"):
        if wrapper_key in cleaned and isinstance(cleaned[wrapper_key], dict) and "model_type" not in cleaned:
            cleaned = dict(cleaned[wrapper_key])
            break

    # Rescue models that output "dimensions": {...} instead of "parameters": {...}
    if "parameters" not in cleaned and isinstance(cleaned.get("dimensions"), dict):
        cleaned["parameters"] = cleaned.pop("dimensions")

    # Normalize schema version
    if "schema_version" not in cleaned or cleaned["schema_version"] is None:
        cleaned["schema_version"] = "1.0"
    else:
        cleaned["schema_version"] = str(cleaned["schema_version"]).strip()

    # Normalize model_type aliases (never blindly invent a shape for "null"/None)
    raw_model_val = cleaned.get("model_type")
    if raw_model_val is None:
        cleaned["model_type"] = None
    else:
        raw_model = str(raw_model_val).strip().lower()
        raw_model = _MODEL_TYPE_ALIASES.get(raw_model, raw_model)
        cleaned["model_type"] = raw_model

    # Normalize units synonyms at top-level unit string; handle null units cleanly for unsupported/no-dim specs
    raw_unit_val = cleaned.get("units")
    if raw_unit_val is None or not str(raw_unit_val).strip() or str(raw_unit_val).strip().lower() in {"null", "none"}:
        cleaned["units"] = "mm"
    else:
        raw_unit = str(raw_unit_val).strip().lower()
        unit_aliases = {
            "millimetre": "mm",
            "millimetres": "mm",
            "millimeter": "mm",
            "millimeters": "mm",
            "centimetre": "cm",
            "centimetres": "cm",
            "centimeter": "cm",
            "centimeters": "cm",
            "metre": "m",
            "metres": "m",
            "meter": "m",
            "meters": "m",
            "inches": "in",
            "inch": "in",
            '"': "in",
        }
        cleaned["units"] = unit_aliases.get(raw_unit, raw_unit)

    # Normalize status casing & map unambiguous completion aliases to candidate 'ready'
    # (downstream deterministic validation still downgrades 'ready' if incomplete or invalid).
    if "status" in cleaned and isinstance(cleaned["status"], str):
        norm_status = cleaned["status"].strip().lower()
        cleaned["status"] = _STATUS_CANDIDATE_ALIASES.get(norm_status, norm_status)

    # Sanitize parameters block
    raw_params = cleaned.get("parameters")
    if raw_params is None:
        params: dict[str, Any] = {}
    elif isinstance(raw_params, dict):
        params = dict(raw_params)
    else:
        raise ValueError("Field 'parameters' must be a JSON object.")

    # Map known key aliases cleanly
    if params.get("hole_diameter") is None and params.get("hole_radius") is not None:
        r_val = _coerce_safe_float(params.pop("hole_radius"))
        if isinstance(r_val, (int, float)) and not isinstance(r_val, bool):
            params["hole_diameter"] = round(float(r_val) * 2.0, 6)

    if params.get("edge_offset") is None:
        for alias in ("hole_placement_from_edge", "edge_distance", "corner_offset"):
            if alias in params and params[alias] is not None:
                params["edge_offset"] = params.pop(alias)
                break

    if params.get("inner_diameter") is None and params.get("bore_diameter") is not None:
        params["inner_diameter"] = params["bore_diameter"]
    elif params.get("bore_diameter") is None and params.get("inner_diameter") is not None:
        params["bore_diameter"] = params["inner_diameter"]

    # Coerce numeric strings & drop unknown extra hallucinated keys (normalize _mm / trailing _ typos)
    normalized_params: dict[str, Any] = {}
    for key, val in params.items():
        clean_key = str(key).strip().lower().rstrip("_")
        if clean_key.endswith("_mm") and clean_key[:-3] in _ALLOWED_PARAMETER_KEYS:
            clean_key = clean_key[:-3]
        if clean_key not in _ALLOWED_PARAMETER_KEYS:
            continue
        if clean_key in _NUMERIC_PARAMETER_FIELDS:
            normalized_params[clean_key] = _coerce_safe_float(val)
        elif clean_key in _INTEGER_PARAMETER_FIELDS:
            normalized_params[clean_key] = _coerce_safe_int(val)
        elif clean_key == "hole_positions" and isinstance(val, list):
            pts: list[dict[str, float]] = []
            for item in val:
                if isinstance(item, dict) and "x" in item and "y" in item:
                    x_val = _coerce_safe_float(item["x"])
                    y_val = _coerce_safe_float(item["y"])
                    if isinstance(x_val, (int, float)) and isinstance(y_val, (int, float)):
                        pts.append({"x": float(x_val), "y": float(y_val)})
            normalized_params["hole_positions"] = pts if pts else None
        else:
            normalized_params[clean_key] = val

    cleaned["parameters"] = normalized_params

    # Normalize material string
    raw_mat = cleaned.get("material")
    if raw_mat is None or not str(raw_mat).strip():
        cleaned["material"] = "unspecified"
    else:
        cleaned["material"] = str(raw_mat).strip()

    # Sanitize missing_parameters & clarification_questions (never retain "none" or nulls!)
    raw_missing = cleaned.get("missing_parameters")
    if isinstance(raw_missing, list):
        cleaned["missing_parameters"] = [
            str(item).strip()
            for item in raw_missing
            if item is not None and str(item).strip().lower() not in _JUNK_MISSING_TOKENS
        ]
    elif raw_missing is None:
        cleaned["missing_parameters"] = []

    raw_questions = cleaned.get("clarification_questions")
    if isinstance(raw_questions, list):
        cleaned["clarification_questions"] = [
            str(item).strip()
            for item in raw_questions
            if item is not None and str(item).strip().lower() not in _JUNK_MISSING_TOKENS
        ]
    elif raw_questions is None:
        cleaned["clarification_questions"] = []

    # Drop unexpected top-level keys that would violate extra="forbid"
    allowed_top = set(DesignSpecification.model_fields.keys())
    return {k: v for k, v in cleaned.items() if k in allowed_top}


def build_json_repair_prompt(raw_response: str, error_detail: str) -> str:
    """Build a single bounded JSON syntax/schema repair instruction without inventing dimensions."""
    snippet = (raw_response or "")[:1500]
    return (
        "Your previous output failed strict JSON / DesignSpecification schema validation.\n"
        f"Validation error: {error_detail}\n"
        "Return ONLY one valid JSON object matching schema_version '1.0' with keys:\n"
        "schema_version, status, model_type, units, parameters, material, missing_parameters, clarification_questions.\n"
        "CRITICAL: Do NOT invent or guess any missing numeric dimensions. Keep missing fields as null.\n"
        f"Malformed output to fix:\n{snippet}"
    )
