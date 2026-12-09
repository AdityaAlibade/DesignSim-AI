"""Deterministic geometric area, volume, and estimated physical mass calculations."""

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


def l_bracket_volume_mm3(length: float, width: float, height: float, thickness: float) -> float:
    """
    Volume of a 90-degree L-bracket built from a horizontal base leg (length x width x thickness)
    and vertical upright leg (thickness x width x height):
    width * thickness * (length + height - thickness).
    """
    return width * thickness * (length + height - thickness)


def through_hole_removed_volume_mm3(
    hole_diameter: float,
    thickness: float,
    hole_count: int,
) -> float:
    if hole_count <= 0:
        return 0.0
    radius = hole_diameter / 2.0
    return float(hole_count) * cylinder_volume_mm3(radius, thickness)


def flange_net_volume_mm3(
    outer_diameter: float,
    inner_diameter: float,
    thickness: float,
    bolt_hole_count: int = 0,
    bolt_hole_diameter: float = 0.0,
) -> tuple[float, float, float]:
    outer_r = outer_diameter / 2.0
    inner_r = inner_diameter / 2.0
    outer_vol = cylinder_volume_mm3(outer_r, thickness)
    bore_vol = cylinder_volume_mm3(inner_r, thickness)
    bolt_vol = through_hole_removed_volume_mm3(bolt_hole_diameter, thickness, bolt_hole_count)
    removed_vol = bore_vol + bolt_vol
    return outer_vol, removed_vol, outer_vol - removed_vol


def estimated_mass_grams(net_volume_mm3: float, density_kg_m3: float) -> float:
    """Convert volume (mm^3) and density (kg/m^3) to mass in grams."""
    return net_volume_mm3 * density_kg_m3 * 1e-6


def analyze_design(spec: DesignSpecification) -> AnalysisResponse:
    """
    Validate geometry deterministically and compute analytical area, gross/removed/net
    volume, and physical mass estimate (when nominal material density is known).
    """
    validation = validate_design_specification(spec)
    if not validation.valid:
        raise EngineeringValidationError(validation.errors)

    normalized = validation.specification
    p = normalized.parameters
    warnings = list(validation.warnings)
    assumptions: list[str] = [
        "Theoretical CAD analytical calculation (distinct from AutoCAD MASSPROP native measurement).",
        "All linear dimensions normalized to millimetres (mm); volumes in mm^3.",
        "Geometric validation and mass calculations do not imply structural safety, FEA, or fatigue certification.",
    ]

    if normalized.model_type == "cylinder":
        radius = float(p.radius if p.radius is not None else (p.diameter or 0.0) / 2.0)
        height = float(p.height or 0.0)
        area_mm2 = circular_area_mm2(radius)
        area_meaning = "Circular cross-sectional base area (pi * r^2)"
        gross_vol = cylinder_volume_mm3(radius, height)
        removed_vol = 0.0
        net_vol = gross_vol
        assumptions.append(f"Bounding envelope: D={radius * 2.0:.2f} mm x H={height:.2f} mm.")

    elif normalized.model_type == "l_bracket":
        length = float(p.length or 0.0)
        width = float(p.width or 0.0)
        height = float(p.height or 0.0)
        thickness = float(p.thickness or 0.0)
        area_mm2 = rectangular_area_mm2(length, width)
        area_meaning = "L-bracket horizontal XY base footprint area (length * width)"
        base_vol = rectangular_solid_volume_mm3(length, width, thickness)
        vertical_vol = rectangular_solid_volume_mm3(thickness, width, height)
        overlap_vol = thickness * width * thickness
        gross_vol = base_vol + vertical_vol - overlap_vol
        removed_vol = 0.0
        net_vol = l_bracket_volume_mm3(length, width, height, thickness)
        assumptions.append(
            f"Bounding envelope: {length:.2f} x {width:.2f} x {height:.2f} mm (uniform thickness {thickness:.2f} mm); "
            f"overlap corner={overlap_vol:.2f} mm^3 subtracted once."
        )

    elif normalized.model_type == "circular_flange":
        od = float(p.outer_diameter if p.outer_diameter is not None else (p.diameter or 0.0))
        id_val = float(p.inner_diameter if p.inner_diameter is not None else (p.bore_diameter or 0.0))
        thk = float(p.thickness if p.thickness is not None else (p.height or 0.0))
        bolt_count = int(p.bolt_hole_count if p.bolt_hole_count is not None else (p.hole_count or 0))
        bolt_dia = float(p.bolt_hole_diameter if p.bolt_hole_diameter is not None else (p.hole_diameter or 0.0))

        area_mm2 = circular_area_mm2(od / 2.0) - circular_area_mm2(id_val / 2.0)
        area_meaning = "Flange annular face area excluding central bore"
        gross_vol, removed_vol, net_vol = flange_net_volume_mm3(
            outer_diameter=od,
            inner_diameter=id_val,
            thickness=thk,
            bolt_hole_count=bolt_count,
            bolt_hole_diameter=bolt_dia,
        )
        assumptions.append(
            f"Flange OD={od:.2f} mm, bore ID={id_val:.2f} mm, thickness={thk:.2f} mm, bolt holes={bolt_count}."
        )

    elif normalized.model_type == "hollow_cylinder":
        od = float(p.outer_diameter or 0.0)
        id_val = float(p.inner_diameter if p.inner_diameter is not None else (p.bore_diameter or 0.0))
        height = float(p.height or 0.0)
        area_mm2 = circular_area_mm2(od / 2.0) - circular_area_mm2(id_val / 2.0)
        area_meaning = "Hollow cylinder annular cross-sectional area"
        gross_vol, removed_vol, net_vol = flange_net_volume_mm3(
            outer_diameter=od,
            inner_diameter=id_val,
            thickness=height,
            bolt_hole_count=0,
            bolt_hole_diameter=0.0,
        )
        assumptions.append(f"Hollow cylinder OD={od:.2f} mm, ID={id_val:.2f} mm, H={height:.2f} mm.")

    elif normalized.model_type == "circular_plate":
        dia = float(p.diameter if p.diameter is not None else (p.outer_diameter if p.outer_diameter is not None else 2.0 * (p.radius or 0.0)))
        thk = float(p.thickness or 0.0)
        hole_dia = float(p.hole_diameter if p.hole_diameter is not None else (p.inner_diameter if p.inner_diameter is not None else (p.bore_diameter or 0.0)))
        outer_area = circular_area_mm2(dia / 2.0)
        area_mm2 = outer_area - (circular_area_mm2(hole_dia / 2.0) if hole_dia > 0 else 0.0)
        area_meaning = "Circular plate top surface area"
        gross_vol = cylinder_volume_mm3(dia / 2.0, thk)
        removed_vol = cylinder_volume_mm3(hole_dia / 2.0, thk) if hole_dia > 0 else 0.0
        net_vol = gross_vol - removed_vol
        assumptions.append(
            f"Circular plate D={dia:.2f} mm, t={thk:.2f} mm" + (f", central hole D={hole_dia:.2f} mm." if hole_dia > 0 else ".")
        )

    elif normalized.model_type in ("rectangular_plate", "square_plate", "box", "mounting_plate"):
        length = float(p.length if p.length is not None else (p.side or 0.0))
        width = float(p.width if p.width is not None else length)
        z_dim = (
            float(p.height if p.height is not None else (p.thickness or 0.0))
            if normalized.model_type == "box"
            else float(p.thickness or 0.0)
        )
        area_mm2 = rectangular_area_mm2(length, width)
        area_meaning = "Gross rectangular XY footprint area (length * width)"
        gross_vol = rectangular_solid_volume_mm3(length, width, z_dim)

        hole_count = int(
            p.hole_count
            if p.hole_count is not None
            else (len(p.hole_positions) if p.hole_positions else (1 if p.hole_diameter is not None and normalized.model_type != "box" else 0))
        )
        if normalized.model_type in ("mounting_plate", "rectangular_plate", "square_plate") and hole_count > 0 and p.hole_diameter is not None:
            removed_vol = through_hole_removed_volume_mm3(
                float(p.hole_diameter),
                z_dim,
                hole_count,
            )
            assumptions.append(
                f"Subtracted {hole_count} cylindrical through-hole(s) of diameter {p.hole_diameter} mm."
            )
        else:
            removed_vol = 0.0

        net_vol = gross_vol - removed_vol
        assumptions.append(f"Bounding envelope: {length:.2f} x {width:.2f} x {z_dim:.2f} mm.")
    else:
        raise EngineeringValidationError(
            [f"Engineering analysis is not supported for model_type '{normalized.model_type}'."]
        )

    material_prop = lookup_material(normalized.material)
    density: float | None = None
    mass_g: float | None = None
    mass_kg: float | None = None
    if material_prop is not None:
        density = material_prop.density_kg_m3
        raw_mass_g = estimated_mass_grams(net_vol, density)
        mass_g = round(raw_mass_g, 6)
        mass_kg = round(raw_mass_g / 1000.0, 9)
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
        volume_cm3=round(net_vol / 1000.0, 6),
        material=normalized.material,
        material_density_kg_m3=density,
        estimated_mass_grams=mass_g,
        estimated_mass_kg=mass_kg,
        warnings=warnings,
        assumptions=assumptions,
    )
