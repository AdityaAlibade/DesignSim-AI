"""Deterministic engineering validation, unit conversion, materials, and calculations."""

from app.engineering.calculations import (
    analyze_design,
    circular_area_mm2,
    cylinder_volume_mm3,
    estimated_mass_grams,
    rectangular_area_mm2,
    rectangular_solid_volume_mm3,
    through_hole_removed_volume_mm3,
)
from app.engineering.materials import get_material_density, lookup_material
from app.engineering.unit_converter import convert_to_mm, normalize_specification_to_mm
from app.engineering.validator import EngineeringValidationError, validate_design_specification

__all__ = [
    "EngineeringValidationError",
    "analyze_design",
    "circular_area_mm2",
    "convert_to_mm",
    "cylinder_volume_mm3",
    "estimated_mass_grams",
    "get_material_density",
    "lookup_material",
    "normalize_specification_to_mm",
    "rectangular_area_mm2",
    "rectangular_solid_volume_mm3",
    "through_hole_removed_volume_mm3",
    "validate_design_specification",
]
