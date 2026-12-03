"""Deterministic geometric area, volume, and estimated mass calculations."""

import math
from app.engineering.materials import lookup_material
from app.engineering.validator import EngineeringValidationError, validate_design_specification
from app.schemas.design import DesignSpecification
from app.schemas.responses import AnalysisResponse


def rectangular_area_mm2(length: float, width: float) -> float:
    return length * width


def circular_area_mm2(radius: float) -> float:
    return math.pi * radius * radius


def rectangular_solid_volume_mm3(length: float, width: float, thickness: float) -> float:
    return length * width * thickness


def cylinder_volume_mm3(radius: float, height: float) -> float:
    return math.pi * radius * radius * height


def through_hole_removed_volume_mm3(
    hole_diameter: float,
    thickness: float,
    hole_count: int,
) -> float:
    if hole_count <= 0:
        return 0.0
    radius = hole_diameter / 2.0
    return float(hole_count) * cylinder_volume_mm3(radius, thickness)


def estimated_mass_grams(net_volume_mm3: float, density_kg_m3: float) -> float:
    """Convert volume (mm^3) and density (kg/m^3) to mass in grams."""
    return net_volume_mm3 * density_kg_m3 * 1e-6


def analyze_design(spec: DesignSpecification) -> AnalysisResponse:
    """
    Validate geometry first and compute deterministic area, gross/removed/net volume,
    and optional mass estimate (when material density is known).
    """
    validation = validate_design_specification(spec)
    if not validation.valid:
        raise EngineeringValidationError(validation.errors)

    normalized = validation.specification
    p = normalized.parameters
    assumptions: list[str] = [
        "All linear dimensions normalized to millimetres (mm); volumes in mm^3.",
        "Geometric feasibility checks do not constitute structural FEA or manufacturability certification.",
    ]

    if normalized.model_type == "cylinder":
        radius = float(p.radius if p.radius is not None else (p.diameter or 0.0) / 2.0)
        height = float(p.height or 0.0)
        area_mm2 = circular_area_mm2(radius)
        area_meaning = "Circular cross-sectional base area (pi * r^2)"
        gross_vol = cylinder_volume_mm3(radius, height)
        removed_vol = 0.0
        net_vol = gross_vol
    elif normalized.model_type in ("rectangular_plate", "box", "mounting_plate"):
        length = float(p.length or 0.0)
        width = float(p.width or 0.0)
        thickness = float(p.thickness or 0.0)
        area_mm2 = rectangular_area_mm2(length, width)
        area_meaning = "Gross rectangular XY footprint area (length * width)"
        gross_vol = rectangular_solid_volume_mm3(length, width, thickness)

        hole_count = int(p.hole_count or 0)
        if normalized.model_type == "mounting_plate" and hole_count > 0 and p.hole_diameter is not None:
            removed_vol = through_hole_removed_volume_mm3(
                float(p.hole_diameter),
                thickness,
                hole_count,
            )
            assumptions.append(
                f"Subtracted {hole_count} cylindrical through-hole(s) of diameter {p.hole_diameter} mm."
            )
        else:
            removed_vol = 0.0

        net_vol = gross_vol - removed_vol
    else:
        raise EngineeringValidationError(
            [f"Engineering analysis is not yet implemented for model_type '{normalized.model_type}'."]
        )

    material_prop = lookup_material(normalized.material)
    density: float | None = None
    mass_g: float | None = None
    if material_prop is not None:
        density = material_prop.density_kg_m3
        mass_g = round(estimated_mass_grams(net_vol, density), 6)
        assumptions.append(material_prop.note)
    else:
        assumptions.append(
            f"Material '{normalized.material}' is unspecified or has no nominal density entry; mass omitted."
        )

    return AnalysisResponse(
        valid=True,
        model_type=normalized.model_type,
        units="mm",
        area_mm2=round(area_mm2, 6),
        area_meaning=area_meaning,
        gross_volume_mm3=round(gross_vol, 6),
        removed_volume_mm3=round(removed_vol, 6),
        net_volume_mm3=round(net_vol, 6),
        material=normalized.material,
        material_density_kg_m3=density,
        estimated_mass_grams=mass_g,
        assumptions=assumptions,
    )
