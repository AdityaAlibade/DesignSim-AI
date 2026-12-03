"""Deterministic tests for missing-dimension and invalid-dimension detection."""

from app.ai.clarification import apply_missing_dimension_checks
from app.schemas.design import DesignParameters, DesignSpecification


def test_missing_thickness_on_rectangular_plate() -> None:
    spec = DesignSpecification(
        status="ready",
        model_type="rectangular_plate",
        units="mm",
        parameters=DesignParameters(length=100, width=60, thickness=None),
    )
    checked = apply_missing_dimension_checks(spec)
    assert checked.status == "needs_clarification"
    assert checked.missing_parameters == ["thickness"]
    assert checked.parameters.thickness is None
    assert len(checked.clarification_questions) == 1


def test_negative_thickness_is_invalid_not_missing() -> None:
    spec = DesignSpecification(
        status="ready",
        model_type="rectangular_plate",
        units="mm",
        parameters=DesignParameters(length=100, width=60, thickness=-5),
    )
    checked = apply_missing_dimension_checks(spec)
    assert checked.status == "invalid"
    assert checked.missing_parameters == []
    assert any("thickness" in q for q in checked.clarification_questions)


def test_ambiguous_hole_placement_requires_edge_offset() -> None:
    spec = DesignSpecification(
        status="ready",
        model_type="mounting_plate",
        units="mm",
        parameters=DesignParameters(
            length=100,
            width=60,
            thickness=5,
            hole_count=4,
            hole_diameter=8,
            edge_offset=None,
        ),
    )
    checked = apply_missing_dimension_checks(spec)
    assert checked.status == "needs_clarification"
    assert "edge_offset" in checked.missing_parameters
    assert any("hole placement" in q.lower() for q in checked.clarification_questions)
