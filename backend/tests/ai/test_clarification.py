"""Deterministic tests for missing-dimension detection, clarification follow-ups, and modification foundation."""

from app.ai.clarification import (
    ClarificationService,
    ModificationService,
    apply_missing_dimension_checks,
)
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


def test_missing_height_on_l_bracket_requires_clarification() -> None:
    spec = DesignSpecification(
        status="ready",
        model_type="l_bracket",
        units="mm",
        parameters=DesignParameters(length=80, width=50, thickness=5, height=None),
    )
    checked = apply_missing_dimension_checks(spec)
    assert checked.status == "needs_clarification"
    assert checked.missing_parameters == ["height"]
    assert checked.parameters.height is None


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


def test_clarification_service_handles_overrides_and_ambiguous_answers() -> None:
    base = DesignSpecification(
        status="needs_clarification",
        model_type="rectangular_plate",
        units="mm",
        material="steel",
        parameters=DesignParameters(length=100, width=60, thickness=None),
        missing_parameters=["thickness"],
    )

    updated, _ = ClarificationService().apply_clarification(
        original_prompt="Steel rectangular plate 100 mm x 60 mm",
        previous_spec=base,
        user_answer="Thickness is 5 mm, and change length to 120 mm.",
    )
    assert updated.status == "ready"
    assert updated.material == "steel"
    assert (updated.parameters.length, updated.parameters.width, updated.parameters.thickness) == (120.0, 60.0, 5.0)

    ambiguous, warnings = ClarificationService().apply_clarification(
        original_prompt="Steel rectangular plate 100 mm x 60 mm",
        previous_spec=base,
        user_answer="make it normal size",
    )
    assert ambiguous.status == "needs_clarification"
    assert ambiguous.parameters.thickness is None
    assert warnings


def test_modification_service_updates_thickness_and_preserves_existing() -> None:
    existing = DesignSpecification(
        status="ready",
        model_type="mounting_plate",
        units="mm",
        material="aluminium",
        parameters=DesignParameters(
            length=100,
            width=60,
            thickness=5,
            hole_diameter=8,
            hole_count=4,
            edge_offset=10,
        ),
    )
    modified, _ = ModificationService().apply_modification(
        existing_spec=existing,
        modification_request="Increase the thickness to 8 mm.",
    )
    assert modified.status == "ready"
    assert modified.parameters.thickness == 8.0
    assert (modified.parameters.length, modified.parameters.width, modified.parameters.hole_diameter, modified.parameters.hole_count, modified.parameters.edge_offset) == (100, 60, 8, 4, 10)
    assert modified.material == "aluminium"


def test_unsupported_blind_and_countersunk_features_flagged() -> None:
    spec = DesignSpecification(
        status="ready",
        model_type="mounting_plate",
        units="mm",
        parameters=DesignParameters(
            length=100, width=60, thickness=5, hole_count=4, hole_diameter=8, edge_offset=10
        ),
    )
    checked = apply_missing_dimension_checks(spec, source_prompt="Add 4 blind holes 8 mm diameter.")
    assert checked.status == "unsupported"
    assert any("blind" in q.lower() for q in checked.clarification_questions)
