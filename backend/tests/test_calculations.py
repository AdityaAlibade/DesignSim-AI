"""Comprehensive deterministic engineering calculation tests (Section 36 Tests A-K + flange)."""

import pytest

from app.engineering.calculations import analyze_design, estimated_mass_grams
from app.engineering.materials import get_material_density
from app.engineering.unit_converter import convert_to_mm, normalize_specification_to_mm
from app.engineering.validator import EngineeringValidationError
from app.schemas.design import DesignParameters, DesignSpecification


def test_A_and_B_rectangular_plate_volumes() -> None:
    for length, width, thickness, expected_vol in (
        (100, 60, 5, 30000.0),
        (135, 75, 7, 70875.0),
        (200, 80, 10, 160000.0),
    ):
        spec = DesignSpecification(
            model_type="rectangular_plate",
            units="mm",
            parameters=DesignParameters(length=length, width=width, thickness=thickness),
            material="aluminium",
        )
        res = analyze_design(spec)
        assert res.area_mm2 == pytest.approx(length * width, abs=1e-6)
        assert res.gross_volume_mm3 == pytest.approx(expected_vol, abs=1e-6)
        assert res.removed_volume_mm3 == pytest.approx(0.0, abs=1e-6)
        assert res.net_volume_mm3 == pytest.approx(expected_vol, abs=1e-6)


def test_C_standard_mounting_plate_volume_and_aluminium_mass() -> None:
    spec = DesignSpecification(
        model_type="mounting_plate",
        units="mm",
        parameters=DesignParameters(
            length=100,
            width=60,
            thickness=5,
            hole_count=4,
            hole_diameter=8,
            edge_offset=10,
        ),
        material="aluminium",
    )
    res = analyze_design(spec)
    assert res.gross_volume_mm3 == pytest.approx(30000.0, abs=1e-4)
    assert res.removed_volume_mm3 == pytest.approx(1005.309649, abs=1e-4)
    assert res.net_volume_mm3 == pytest.approx(28994.690351, abs=1e-4)
    assert res.material_density_kg_m3 == 2700.0
    assert res.estimated_mass_grams == pytest.approx(78.285664, abs=1e-4)


def test_D_different_mounting_plate_steel_mass() -> None:
    spec = DesignSpecification(
        model_type="mounting_plate",
        units="mm",
        parameters=DesignParameters(
            length=120,
            width=80,
            thickness=8,
            hole_count=4,
            hole_diameter=10,
            edge_offset=15,
        ),
        material="steel",
    )
    res = analyze_design(spec)
    assert res.net_volume_mm3 == pytest.approx(74286.725877, abs=1e-4)
    assert res.material_density_kg_m3 == 7850.0
    assert res.estimated_mass_grams == pytest.approx(583.150798, abs=1e-4)


def test_E_and_F_cylinder_volumes_by_radius_and_diameter() -> None:
    cyl_r = DesignSpecification(
        model_type="cylinder",
        units="mm",
        parameters=DesignParameters(radius=20, height=50),
        material="mild_steel",
    )
    res_r = analyze_design(cyl_r)
    assert res_r.net_volume_mm3 == pytest.approx(62831.853072, abs=1e-4)

    cyl_d = DesignSpecification(
        model_type="cylinder",
        units="mm",
        parameters=DesignParameters(diameter=30, height=40),
        material="copper",
    )
    res_d = analyze_design(cyl_d)
    assert res_d.net_volume_mm3 == pytest.approx(28274.333882, abs=1e-4)
    assert res_d.material_density_kg_m3 == 8960.0


def test_G_l_bracket_volume_and_aluminium_mass() -> None:
    spec = DesignSpecification(
        model_type="l_bracket",
        units="mm",
        parameters=DesignParameters(length=80, width=50, height=60, thickness=5),
        material="aluminium",
    )
    res = analyze_design(spec)
    assert res.net_volume_mm3 == pytest.approx(33750.0, abs=1e-4)
    assert res.material_density_kg_m3 == 2700.0
    assert res.estimated_mass_grams == pytest.approx(91.125, abs=1e-4)


def test_H_unspecified_and_unknown_material_never_invents_density() -> None:
    for mat in ("unspecified", "unobtanium", "plastic"):
        spec = DesignSpecification(
            model_type="rectangular_plate",
            units="mm",
            parameters=DesignParameters(length=100, width=60, thickness=5),
            material=mat,
        )
        res = analyze_design(spec)
        assert res.net_volume_mm3 == pytest.approx(30000.0)
        assert res.material_density_kg_m3 is None
        assert res.estimated_mass_grams is None
        assert any("density" in w.lower() or "unspecified" in w.lower() for w in res.warnings)


def test_I_material_aliases_and_catalog_densities() -> None:
    assert get_material_density("aluminium") == 2700.0
    assert get_material_density("aluminum") == 2700.0
    assert get_material_density("steel") == 7850.0
    assert get_material_density("stainless steel") == 8000.0
    assert get_material_density("copper") == 8960.0
    assert get_material_density("brass") == 8500.0
    assert get_material_density("titanium") == 4500.0


def test_J_mass_unit_conversion_grams_and_kilograms() -> None:
    mass_g = estimated_mass_grams(1_000_000.0, 2700.0)
    assert mass_g == pytest.approx(2700.0, abs=1e-6)
    assert (mass_g / 1000.0) == pytest.approx(2.7, abs=1e-6)


def test_K_modified_mounting_plate_updated_thickness_volume() -> None:
    spec = DesignSpecification(
        model_type="mounting_plate",
        units="mm",
        parameters=DesignParameters(
            length=100,
            width=60,
            thickness=8,
            hole_count=4,
            hole_diameter=8,
            edge_offset=10,
        ),
        material="aluminium",
    )
    res = analyze_design(spec)
    assert res.net_volume_mm3 == pytest.approx(46391.504561, abs=1e-4)


def test_secondary_circular_flange_analysis() -> None:
    flange = DesignSpecification(
        model_type="circular_flange",
        units="mm",
        parameters=DesignParameters(
            outer_diameter=100,
            inner_diameter=40,
            thickness=10,
            bolt_hole_count=4,
            bolt_hole_diameter=8,
            bolt_circle_diameter=70,
        ),
        material="steel",
    )
    res = analyze_design(flange)
    import math
    expected = (math.pi * (50.0**2 - 20.0**2) * 10.0) - (4 * math.pi * (4.0**2) * 10.0)
    assert res.net_volume_mm3 == pytest.approx(expected, abs=1e-4)


def test_plate_with_one_through_hole_and_unit_conversions() -> None:
    spec = DesignSpecification(
        model_type="mounting_plate",
        units="mm",
        parameters=DesignParameters(
            length=100,
            width=60,
            thickness=5,
            hole_count=1,
            hole_diameter=10,
            hole_positions=[{"x": 50, "y": 30}],
        ),
        material="aluminium",
    )
    assert analyze_design(spec).net_volume_mm3 == pytest.approx(29607.300918, abs=1e-3)

    assert convert_to_mm(10, "cm") == pytest.approx(100.0)
    assert convert_to_mm(1, "inch") == pytest.approx(25.4)
    cm_spec = DesignSpecification(
        model_type="rectangular_plate",
        units="cm",
        parameters=DesignParameters(length=10, width=6, thickness=0.5),
    )
    norm, converted = normalize_specification_to_mm(cm_spec)
    assert converted is True and norm.units == "mm" and norm.parameters.length == pytest.approx(100.0)
    norm2, converted2 = normalize_specification_to_mm(norm)
    assert converted2 is False and norm2.parameters.length == pytest.approx(100.0)

    with pytest.raises(EngineeringValidationError):
        analyze_design(
            DesignSpecification(
                model_type="rectangular_plate",
                units="mm",
                parameters=DesignParameters(length=-10, width=60, thickness=5),
            )
        )
