"""Deterministic material identifier extraction and synonym normalization."""

import re

CANONICAL_MATERIALS: dict[str, str] = {
    "aluminium": "aluminium",
    "aluminum": "aluminium",
    "al": "aluminium",
    "stainless steel": "stainless_steel",
    "stainless_steel": "stainless_steel",
    "ss": "stainless_steel",
    "mild steel": "steel",
    "carbon steel": "steel",
    "mild_steel": "steel",
    "steel": "steel",
    "copper": "copper",
    "brass": "brass",
    "titanium": "titanium",
    "plastic": "plastic",
    "abs": "abs_plastic",
    "abs plastic": "abs_plastic",
    "abs_plastic": "abs_plastic",
    "pla": "plastic",
    "nylon": "plastic",
    "polycarbonate": "plastic",
    "acrylic": "plastic",
}

_PROMPT_MATERIAL_PATTERNS: list[tuple[re.Pattern[str], str]] = [
    (re.compile(r"\bstainless[\s_-]+steel\b", re.IGNORECASE), "stainless_steel"),
    (re.compile(r"\b(?:mild|carbon)[\s_-]+steel\b", re.IGNORECASE), "steel"),
    (re.compile(r"\balumin(?:i)?um\b", re.IGNORECASE), "aluminium"),
    (re.compile(r"\bsteel\b", re.IGNORECASE), "steel"),
    (re.compile(r"\bcopper\b", re.IGNORECASE), "copper"),
    (re.compile(r"\bbrass\b", re.IGNORECASE), "brass"),
    (re.compile(r"\btitanium\b", re.IGNORECASE), "titanium"),
    (re.compile(r"\b(?:abs[\s_-]+plastic|abs)\b", re.IGNORECASE), "abs_plastic"),
    (re.compile(r"\b(?:plastic|nylon|polycarbonate|acrylic|pla)\b", re.IGNORECASE), "plastic"),
]


def detect_material_in_text(text: str | None) -> str | None:
    """Return canonical material mentioned in raw text, or None if not stated."""
    if not text:
        return None
    for pattern, canonical in _PROMPT_MATERIAL_PATTERNS:
        if pattern.search(text):
            return canonical
    return None


def normalize_material(raw_material: str | None, source_prompt: str | None = None) -> str:
    """
    Normalize material aliases to shared identifiers and prevent invented materials
    when the source prompt did not state any material.
    """
    prompt_material = detect_material_in_text(source_prompt) if source_prompt is not None else None

    if source_prompt is not None and prompt_material is None:
        # Guard against LLMs inventing default materials (e.g. 'aluminium') when prompt omits it.
        raw_clean = (raw_material or "").strip().lower()
        if raw_clean in {"", "unspecified", "none", "null", "unknown"}:
            return "unspecified"
        return "unspecified"

    if prompt_material is not None:
        return prompt_material

    if not raw_material:
        return "unspecified"

    key = raw_material.strip().lower().replace("-", " ")
    key = re.sub(r"\s+", " ", key)
    if key in {"", "unspecified", "none", "null", "unknown"}:
        return "unspecified"

    return CANONICAL_MATERIALS.get(key, raw_material.strip().lower().replace(" ", "_"))
