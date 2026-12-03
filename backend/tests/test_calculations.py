"""Tests for deterministic engineering calculations and unit conversions."""

import pytest

from app.engineering.calculations import analyze_design
from app.engineering.unit_converter import convert_to_mm, normalize_specification_to_mm
from app.engineering.validator import EngineeringValidationError
from app.schemas.design import DesignParameters, DesignSpecification


def test_rectangular_plate_volume() -> None:
    spec = DesignSpecification(
        model_type="rectangular_plate",
        units="mm",
        parameters=DesignParameters(length=100, width=60, thickness=5),
        material="aluminium",
    )
    res = analyze_design(spec)
    assert res.area_mm2 == pytest.approx(6000.0, abs=1e-6)
    assert res.gross_volume_mm3 == pytest.approx(30000.0, abs=1e-6)
    assert res.removed_volume_mm3 == pytest.approx(0.0, abs=1e-6)
    assert res.net_volume_mm3 == pytest.approx(30000.0, abs=1e-6)


def test_cylinder_volume() -> None:
    spec = DesignSpecification(
        model_type="cylinder",
        units="mm",
        parameters=DesignParameters(radius=20, height=50),
        material="mild_steel",
    )
    res = analyze_design(spec)
    assert res.net_volume_mm3 == pytest.approx(62831.853, abs=1e-3)


def test_plate_with_one_through_hole_volume() -> None:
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
    res = analyze_design(spec)
    assert res.net_volume_mm3 == pytest.approx(29607.301, abs=1e-3)


def test_mounting_plate_four_holes_volume_and_aluminium_mass() -> None:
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
    assert res.gross_volume_mm3 == pytest.approx(30000.0, abs=1e-3)
    assert res.net_volume_mm3 == pytest.approx(28994.690, abs=1e-3)
    assert res.material_density_kg_m3 == 2700.0
    assert res.estimated_mass_grams == pytest.approx(78.286, abs=1e-3)


def test_unit_conversions_and_no_double_conversion() -> None:
    assert convert_to_mm(10, "cm") == pytest.approx(100.0)
    assert convert_to_mm(0.5, "cm") == pytest.approx(5.0)
    assert convert_to_mm(1, "inch") == pytest.approx(25.4)

    cm_spec = DesignSpecification(
        model_type="rectangular_plate",
        units="cm",
        parameters=DesignParameters(length=10, width=6, thickness=0.5),
        material="unspecified",
    )
    norm, converted = normalize_specification_to_mm(cm_spec)
    assert converted is True
    assert norm.units == "mm"
    assert norm.parameters.length == pytest.approx(100.0)

    norm2, converted2 = normalize_specification_to_mm(norm)
    assert converted2 is False
    assert norm2.parameters.length == pytest.approx(100.0)


def test_unknown_material_returns_volume_without_mass_and_invalid_rejected() -> None:
    spec = DesignSpecification(
        model_type="rectangular_plate",
        units="mm",
        parameters=DesignParameters(length=100, width=60, thickness=5),
        material="unobtanium",
    )
    res = analyze_design(spec)
    assert res.net_volume_mm3 == pytest.approx(30000.0)
    assert res.material_density_kg_m3 is None
    assert res.estimated_mass_grams is None

    invalid = DesignSpecification(
        model_type="rectangular_plate",
        units="mm",
        parameters=DesignParameters(length=-10, width=60, thickness=5),
    )
    with pytest.raises(EngineeringValidationError):
        analyze_design(invalid)
