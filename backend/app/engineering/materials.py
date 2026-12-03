"""Approximate engineering material density reference (used solely for mass estimates).

Note: Actual material properties depend on alloy grade, temper, and manufacturing process.
This table provides nominal densities only; it does not supply yield/tensile/thermal limits.
"""

from dataclasses import dataclass


@dataclass(frozen=True)
class MaterialProperty:
    canonical_name: str
    density_kg_m3: float
    note: str


MATERIAL_CATALOG: dict[str, MaterialProperty] = {
    "aluminium": MaterialProperty(
        canonical_name="aluminium",
        density_kg_m3=2700.0,
        note="Approximate density for nominal aluminium alloys (2,700 kg/m^3).",
    ),
    "aluminum": MaterialProperty(
        canonical_name="aluminium",
        density_kg_m3=2700.0,
        note="Approximate density for nominal aluminium alloys (2,700 kg/m^3).",
    ),
    "mild_steel": MaterialProperty(
        canonical_name="mild_steel",
        density_kg_m3=7850.0,
        note="Approximate density for nominal mild/carbon steel (7,850 kg/m^3).",
    ),
    "steel": MaterialProperty(
        canonical_name="mild_steel",
        density_kg_m3=7850.0,
        note="Approximate density for nominal mild/carbon steel (7,850 kg/m^3).",
    ),
    "stainless_steel": MaterialProperty(
        canonical_name="stainless_steel",
        density_kg_m3=8000.0,
        note="Approximate density for austenitic stainless steel (~8,000 kg/m^3).",
    ),
    "brass": MaterialProperty(
        canonical_name="brass",
        density_kg_m3=8500.0,
        note="Approximate density for nominal brass alloys (~8,500 kg/m^3).",
    ),
}


def lookup_material(material: str | None) -> MaterialProperty | None:
    """Return nominal material density info, or None if unspecified or unknown."""
    if not material:
        return None
    key = material.strip().lower().replace("-", "_").replace(" ", "_")
    if key in ("", "unspecified", "unknown", "none"):
        return None
    return MATERIAL_CATALOG.get(key)


def get_material_density(material: str | None) -> float | None:
    """Return density in kg/m^3 for known materials, or None if unknown."""
    prop = lookup_material(material)
    return prop.density_kg_m3 if prop is not None else None
