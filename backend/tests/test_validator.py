"""Comprehensive deterministic engineering geometry validation tests (Section 37)."""

from pydantic import ValidationError
import pytest

from app.engineering.validator import MAX_DIMENSION_MM, MAX_HOLE_COUNT, validate_design_specification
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


def test_valid_models_and_engineering_warnings() -> None:
    assert validate_design_specification(_mounting_plate()).valid is True

    plate = DesignSpecification(
        model_type="rectangular_plate",
        units="mm",
        parameters=DesignParameters(length=100, width=60, thickness=5),
        material="steel",
    )
    assert validate_design_specification(plate).valid is True

    cyl = DesignSpecification(
        model_type="cylinder",
        units="mm",
        parameters=DesignParameters(radius=20, height=50),
        material="mild_steel",
    )
    assert validate_design_specification(cyl).valid is True

    l_bracket = DesignSpecification(
        model_type="l_bracket",
        units="mm",
        parameters=DesignParameters(length=80, width=50, height=60, thickness=5),
        material="aluminium",
    )
    assert validate_design_specification(l_bracket).valid is True

    thin_plate = DesignSpecification(
        model_type="rectangular_plate",
        units="mm",
        parameters=DesignParameters(length=100, width=60, thickness=0.3),
        material="unspecified",
    )
    thin_res = validate_design_specification(thin_plate)
    assert thin_res.valid is True
    assert any("thin" in w.lower() for w in thin_res.warnings)
    assert any("unspecified" in w.lower() for w in thin_res.warnings)


def test_rejects_zero_negative_nan_inf_bool_and_resource_limits() -> None:
    assert validate_design_specification(_mounting_plate(length=0)).valid is False
    assert validate_design_specification(_mounting_plate(thickness=-5)).valid is False
    assert validate_design_specification(_mounting_plate(hole_diameter=0)).valid is False
    assert validate_design_specification(_mounting_plate(hole_count=-1)).valid is False
    assert validate_design_specification(_mounting_plate(hole_count=MAX_HOLE_COUNT + 1)).valid is False
    assert validate_design_specification(_mounting_plate(length=MAX_DIMENSION_MM + 1.0)).valid is False

    for bad_val in (float("nan"), float("inf"), True):
        with pytest.raises((ValueError, ValidationError)):
            DesignParameters(length=bad_val)

    bad_cyl = DesignSpecification(
        model_type="cylinder",
        units="mm",
        parameters=DesignParameters(radius=-10, height=50),
    )
    assert validate_design_specification(bad_cyl).valid is False


def test_missing_parameters_and_conflicting_cylinder_dimensions() -> None:
    missing_thickness = DesignSpecification(
        model_type="rectangular_plate",
        units="mm",
        parameters=DesignParameters(length=100, width=60, thickness=None),
    )
    assert validate_design_specification(missing_thickness).valid is False

    missing_cyl_height = DesignSpecification(
        model_type="cylinder",
        units="mm",
        parameters=DesignParameters(diameter=40, height=None),
    )
    assert validate_design_specification(missing_cyl_height).valid is False

    missing_l_height = DesignSpecification(
        model_type="l_bracket",
        units="mm",
        parameters=DesignParameters(length=80, width=50, thickness=5, height=None),
    )
    res_lh = validate_design_specification(missing_l_height)
    assert res_lh.valid is False
    assert any("height" in err for err in res_lh.errors)

    conflict_cyl = DesignSpecification(
        model_type="cylinder",
        units="mm",
        parameters=DesignParameters(radius=10, diameter=30, height=40),
    )
    res_conf = validate_design_specification(conflict_cyl)
    assert res_conf.valid is False
    assert any("conflicting" in err.lower() for err in res_conf.errors)


def test_l_bracket_and_flange_constraints() -> None:
    bad_l1 = DesignSpecification(
        model_type="l_bracket",
        units="mm",
        parameters=DesignParameters(length=10, width=50, height=60, thickness=15),
    )
    assert validate_design_specification(bad_l1).valid is False

    bad_l2 = DesignSpecification(
        model_type="l_bracket",
        units="mm",
        parameters=DesignParameters(length=80, width=50, height=10, thickness=10),
    )
    assert validate_design_specification(bad_l2).valid is False

    bad_flange = DesignSpecification(
        model_type="circular_flange",
        units="mm",
        parameters=DesignParameters(
            outer_diameter=100,
            inner_diameter=40,
            thickness=10,
            bolt_hole_count=4,
            bolt_hole_diameter=8,
            bolt_circle_diameter=44,
        ),
    )
    assert validate_design_specification(bad_flange).valid is False


def test_hole_boundaries_overlaps_duplicates_and_patterns() -> None:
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

    duplicate = _mounting_plate(
        hole_count=2,
        hole_diameter=8,
        edge_offset=None,
        hole_positions=[{"x": 30, "y": 30}, {"x": 30, "y": 30}],
    )
    res_dup = validate_design_specification(duplicate)
    assert res_dup.valid is False
    assert any("duplicate" in err.lower() for err in res_dup.errors)

    mismatch = _mounting_plate(
        hole_count=3,
        hole_diameter=8,
        edge_offset=None,
        hole_positions=[{"x": 20, "y": 20}, {"x": 80, "y": 20}],
    )
    assert validate_design_specification(mismatch).valid is False

    missing_offset = _mounting_plate(edge_offset=None)
    res_miss = validate_design_specification(missing_offset)
    assert res_miss.valid is False
    assert any("placement" in err.lower() for err in res_miss.errors)

    three_holes = _mounting_plate(hole_count=3, edge_offset=10)
    res_three = validate_design_specification(three_holes)
    assert res_three.valid is False
    assert any("unsupported hole_count=3" in err.lower() for err in res_three.errors)

    unsupported = DesignSpecification(model_type="unsupported", units="mm")
    assert validate_design_specification(unsupported).valid is False
