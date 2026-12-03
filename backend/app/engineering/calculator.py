"""Backward-compatible re-export for material density lookups."""

from app.engineering.materials import MATERIAL_CATALOG, get_material_density, lookup_material

__all__ = ["MATERIAL_CATALOG", "get_material_density", "lookup_material"]
