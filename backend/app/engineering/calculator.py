"""Deterministic engineering calculations (mass, volume, bounding box) for Day 4+."""

MATERIAL_DENSITY_KG_M3: dict[str, float] = {
    "aluminium": 2700.0,
    "aluminum": 2700.0,
    "steel": 7850.0,
    "stainless_steel": 8000.0,
    "abs": 1040.0,
}


def get_material_density(material: str) -> float | None:
    """Return density in kg/m^3 for known engineering materials, or None if unknown."""
    return MATERIAL_DENSITY_KG_M3.get(material.strip().lower().replace(" ", "_"))

