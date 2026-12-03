"""Tests for deterministic engineering geometry validation."""

from app.engineering.validator import validate_design_specification
from app.schemas.design import DesignParameters, DesignSpecification


def _mounting_plate(**param_overrides) -> DesignSpecification:
    params = {
        "length": 100.0,
        "width": 60.0,
        "thickness": 5.0,
        "hole_count": 4,
        "hole_diameter": 8.0,
        "edge_offset": 10.0,
    }
    params.update(param_overrides)
    return DesignSpecification(
        schema_version="1.0",
        status="ready",
        model_type="mounting_plate",
        units="mm",
        parameters=DesignParameters(**params),
        material="aluminium",
    )


def test_valid_mounting_plate_and_cylinder() -> None:
    assert validate_design_specification(_mounting_plate()).valid is True

    cyl = DesignSpecification(
        model_type="cylinder",
        units="mm",
        parameters=DesignParameters(radius=20, height=50),
        material="mild_steel",
    )
    assert validate_design_specification(cyl).valid is True


def test_rejects_zero_negative_and_invalid_hole_diameter() -> None:
    assert validate_design_specification(_mounting_plate(length=0)).valid is False
    assert validate_design_specification(_mounting_plate(thickness=-5)).valid is False
    assert validate_design_specification(_mounting_plate(hole_diameter=0)).valid is False

    bad_cyl = DesignSpecification(
        model_type="cylinder",
        units="mm",
        parameters=DesignParameters(radius=-10, height=50),
    )
    assert validate_design_specification(bad_cyl).valid is False


def test_rejects_hole_outside_plate_and_overlapping_holes() -> None:
    outside = _mounting_plate(hole_diameter=12, edge_offset=4)
    res_out = validate_design_specification(outside)
    assert res_out.valid is False
    assert any("boundary" in err for err in res_out.errors)

    overlapping = _mounting_plate(
        hole_count=2,
        hole_diameter=10,
        edge_offset=None,
        hole_positions=[{"x": 30, "y": 30}, {"x": 35, "y": 30}],
    )
    res_ov = validate_design_specification(overlapping)
    assert res_ov.valid is False
    assert any("overlap" in err.lower() for err in res_ov.errors)


def test_rejects_missing_hole_placement_and_unsupported_hole_patterns() -> None:
    missing_offset = _mounting_plate(edge_offset=None)
    res_miss = validate_design_specification(missing_offset)
    assert res_miss.valid is False
    assert any("placement" in err.lower() for err in res_miss.errors)

    three_holes = _mounting_plate(hole_count=3, edge_offset=10)
    res_three = validate_design_specification(three_holes)
    assert res_three.valid is False
    assert any("unsupported hole_count=3" in err.lower() for err in res_three.errors)
