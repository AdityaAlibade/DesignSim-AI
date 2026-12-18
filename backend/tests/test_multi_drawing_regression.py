"""Automated multi-drawing generation regression suite (Errors A-E & MD01-MD24 Python coverage)."""

from __future__ import annotations

import math
from pathlib import Path
from typing import Any

from fastapi.testclient import TestClient

from app.ai.clarification import apply_missing_dimension_checks
from app.ai.dimension_parser import parse_prompt_dimensions, reconcile_interpretation_with_prompt
from app.ai.feature_planner import FeaturePlannerService, route_representation
from app.db.repository import DesignRepository
from app.engineering.calculations import analyze_design
from app.engineering.feature_analysis import analyze_feature_design
from app.engineering.feature_validator import validate_feature_specification
from app.engineering.validator import validate_design_specification
from app.main import app
from app.schemas.design import DesignParameters, DesignSpecification
from app.schemas.features import FeatureDefinition, FeatureDesignSpecification


class _StubProvider:
    """Test-only local callable stub simulating an AI response without touching production."""

    def __init__(self, spec: DesignSpecification) -> None:
        self._spec = spec
        self.provider_name = "stub-local"
        self.model_name = "stub-model"

    def generate_structured_json(self, **_: Any) -> dict[str, Any]:
        return {
            "provider": self.provider_name,
            "model": self.model_name,
            "parsed_json": self._spec.model_dump(),
            "raw_text": self._spec.model_dump_json(),
            "latency_ms": 1.0,
            "is_mock": False,
        }


def test_error_b_l_shaped_bracket_recognized_even_when_ai_returns_unsupported() -> None:
    prompt = (
        "Create an aluminium L-shaped bracket with overall base length 90 mm, "
        "overall width 60 mm, overall height 70 mm, and uniform thickness 8 mm."
    )
    ai_bad_spec = DesignSpecification(
        schema_version="1.0",
        status="needs_clarification",
        model_type="unsupported",
        units="mm",
        parameters=DesignParameters(),
        material="aluminium",
        missing_parameters=["model_type"],
        clarification_questions=["What geometry type do you want?"],
    )

    reconciled, _ = reconcile_interpretation_with_prompt(ai_bad_spec, prompt)
    final_spec = apply_missing_dimension_checks(reconciled, source_prompt=prompt)
    val = validate_design_specification(final_spec)

    assert final_spec.model_type == "l_bracket"
    assert final_spec.status == "ready"
    assert final_spec.missing_parameters == []
    assert val.valid, val.errors
    assert final_spec.parameters.length == 90.0
    assert final_spec.parameters.width == 60.0
    assert final_spec.parameters.height == 70.0
    assert final_spec.parameters.thickness == 8.0

    # V = 60 * (90*8 + (70-8)*8) = 60 * (720 + 496) = 72,960 mm^3
    props = analyze_design(final_spec)
    assert props.valid
    assert abs((props.net_volume_mm3 or 0.0) - 72960.0) < 1e-3


def test_error_d_hollow_rectangular_box_routes_to_feature_graph_and_preserves_wall_thickness() -> None:
    prompt = (
        "Create a hollow rectangular steel box of length 100 mm, width 80 mm, "
        "height 60 mm, wall thickness 3 mm, with top face open along positive Z."
    )
    # Dimension parser must not alias wall thickness into plate thickness
    parsed = parse_prompt_dimensions(prompt)
    assert parsed.named_values_mm.get("wall_thickness") == 3.0
    assert "thickness" not in parsed.named_values_mm

    assert route_representation(prompt, mode="auto") == "feature_graph"
    planner = FeaturePlannerService()
    spec, meta = planner.plan_from_text(prompt)

    assert spec.status == "ready", spec.validation_errors
    assert spec.material == "steel"
    assert len(spec.features) == 1
    assert spec.features[0].type == "hollow_box"

    ana = analyze_feature_design(spec)
    assert ana["valid"]
    # 100*80*60 - 94*74*57 = 480000 - 396492 = 83508 mm^3
    assert abs(ana["volume_mm3"] - 83508.0) < 1e-3
    assert meta["response_source"] == "deterministic"


def test_error_a_circular_plate_with_central_hole_uses_valid_feature_graph_and_exact_volume() -> None:
    prompt = (
        "Create a circular steel plate with outer diameter 160 mm, "
        "thickness 12 mm, and a central through-hole of diameter 40 mm."
    )
    assert route_representation(prompt, mode="auto") == "feature_graph"
    planner = FeaturePlannerService()
    spec, _ = planner.plan_from_text(prompt)

    assert spec.status == "ready", spec.validation_errors
    val = validate_feature_specification(spec)
    assert val.valid, val.errors

    ana = analyze_feature_design(spec)
    expected_v = math.pi * (80.0 ** 2 - 20.0 ** 2) * 12.0  # 226194.671058 mm^3
    assert ana["valid"]
    assert abs(ana["volume_mm3"] - expected_v) < 1e-2


def test_error_c_circular_flange_pitch_circle_holes_validates_and_analyzes() -> None:
    prompt = (
        "Create a circular steel flange with outer diameter 100 mm, central through-bore "
        "diameter 40 mm, thickness 10 mm, and 4 equally-spaced 8 mm diameter through-holes "
        "on a pitch circle diameter of 75 mm."
    )
    assert route_representation(prompt, mode="auto") == "feature_graph"
    planner = FeaturePlannerService()
    spec, _ = planner.plan_from_text(prompt)

    assert spec.status == "ready", spec.validation_errors
    val = validate_feature_specification(spec)
    assert val.valid, val.errors
    assert any(f.type == "hole_pattern" for f in spec.features)

    ana = analyze_feature_design(spec)
    expected_v = (math.pi * (50.0 ** 2 - 20.0 ** 2) * 10.0) - 4.0 * math.pi * (4.0 ** 2) * 10.0
    assert ana["valid"]
    assert abs(ana["volume_mm3"] - expected_v) < 1e-2


def test_unseen_parametric_variations_prove_no_hardcoded_dimensions() -> None:
    planner = FeaturePlannerService()

    # Unseen annular plate: copper, 200mm OD, 15mm thick, 50mm center hole
    s_plate, _ = planner.plan_from_text(
        "Create a circular copper plate with outer diameter 200 mm, thickness 15 mm, and a central through-hole of diameter 50 mm."
    )
    assert s_plate.status == "ready"
    a_plate = analyze_feature_design(s_plate)
    exp_plate = math.pi * (100.0 ** 2 - 25.0 ** 2) * 15.0
    assert abs(a_plate["volume_mm3"] - exp_plate) < 1e-2

    # Unseen circular flange: brass, 140mm OD, 50mm bore, 14mm thick, 6x 10mm holes on PCD 95mm
    s_flange, _ = planner.plan_from_text(
        "Create a circular brass flange with outer diameter 140 mm, central through-bore diameter 50 mm, "
        "thickness 14 mm, and 6 equally-spaced 10 mm diameter through-holes on a pitch circle diameter of 95 mm."
    )
    assert s_flange.status == "ready"
    a_flange = analyze_feature_design(s_flange)
    exp_flange = (math.pi * (70.0 ** 2 - 25.0 ** 2) * 14.0) - 6.0 * math.pi * (5.0 ** 2) * 14.0
    assert abs(a_flange["volume_mm3"] - exp_flange) < 1e-2

    # Unseen hollow box: aluminium, 120 x 90 x 70 mm, wall 4 mm, open top
    s_box, _ = planner.plan_from_text(
        "Create a hollow rectangular aluminium box of length 120 mm, width 90 mm, height 70 mm, wall thickness 4 mm, with top face open."
    )
    assert s_box.status == "ready"
    a_box = analyze_feature_design(s_box)
    exp_box = (120.0 * 90.0 * 70.0) - (112.0 * 82.0 * 66.0)
    assert abs(a_box["volume_mm3"] - exp_box) < 1e-2

    # Unseen L-bracket: steel, 110 x 75 x 85 x 10 mm
    l_prompt = (
        "Create a steel L-shaped bracket with overall base length 110 mm, "
        "overall width 75 mm, overall height 85 mm, and uniform thickness 10 mm."
    )
    l_rec, _ = reconcile_interpretation_with_prompt(
        DesignSpecification(status="needs_clarification", model_type="unsupported"), l_prompt
    )
    l_final = apply_missing_dimension_checks(l_rec, source_prompt=l_prompt)
    assert l_final.status == "ready"
    assert l_final.model_type == "l_bracket"
    l_props = analyze_design(l_final)
    assert abs((l_props.net_volume_mm3 or 0.0) - (75.0 * (110.0 * 10.0 + 75.0 * 10.0))) < 1e-2


def test_md09_to_md12_invalid_and_missing_inputs_rejected_strictly() -> None:
    planner = FeaturePlannerService()

    # Central hole exceeds plate diameter
    bad_plate, _ = planner.plan_from_text(
        "Create a circular steel plate with outer diameter 100 mm, thickness 10 mm, and a central through-hole of diameter 120 mm."
    )
    assert bad_plate.status == "invalid"
    assert bad_plate.validation_errors

    # Flange PCD intersects central bore (bore=60, PCD=65, bolt=10 -> 65-10=55 <= 60)
    bad_flange, _ = planner.plan_from_text(
        "Create a circular steel flange with outer diameter 120 mm, central through-bore diameter 60 mm, "
        "thickness 10 mm, and 4 equally-spaced 10 mm diameter through-holes on a pitch circle diameter of 65 mm."
    )
    assert bad_flange.status == "invalid"
    assert any("intersect inner bore" in e or "overlap" in e for e in bad_flange.validation_errors)

    # Missing thickness on annular plate enters clear needs_clarification
    miss_plate, _ = planner.plan_from_text(
        "Create a circular steel plate with outer diameter 160 mm and a central through-hole of diameter 40 mm."
    )
    assert miss_plate.status == "needs_clarification"
    assert "thickness" in miss_plate.missing_parameters
    assert len(miss_plate.clarification_questions) >= 1

    # Excessive hollow box wall thickness rejected cleanly
    bad_box, _ = planner.plan_from_text(
        "Create a hollow rectangular box of length 40 mm, width 30 mm, height 50 mm, wall thickness 20 mm, open top."
    )
    assert bad_box.status == "invalid"
    assert bad_box.validation_errors


def test_md23_md24_malformed_boolean_and_hole_pattern_rejected_deterministically() -> None:
    # MD23: boolean_subtract missing cutter/tool
    bad_bool = FeatureDesignSpecification(
        name="Malformed Boolean",
        material="steel",
        features=[
            FeatureDefinition(id="body_001", type="cylinder_solid", parameters={"radius": 80, "height": 12}),
            FeatureDefinition(id="plate_001", type="boolean_subtract", inputs={"target": "body_001"}),
        ],
        output_bodies=["plate_001"],
    )
    val_bool = validate_feature_specification(bad_bool)
    assert not val_bool.valid
    assert any("tool/cutter" in e for e in val_bool.errors)

    # MD24: hole_pattern missing body reference, diameter, and edge_offset
    bad_pat = FeatureDesignSpecification(
        name="Malformed Hole Pattern",
        material="steel",
        features=[
            FeatureDefinition(id="base_001", type="box_solid", parameters={"length": 100, "width": 80, "height": 10}),
            FeatureDefinition(id="hole_pattern_001", type="hole_pattern", inputs={}, parameters={}),
        ],
        output_bodies=["hole_pattern_001"],
    )
    val_pat = validate_feature_specification(bad_pat)
    assert not val_pat.valid
    joined = " | ".join(val_pat.errors)
    assert "valid 'body' reference" in joined
    assert "missing required parameter 'diameter'" in joined
    assert "missing required parameter 'edge_offset'" in joined


def test_md07_reverse_order_persistence_isolation_in_sqlite(tmp_path: Path) -> None:
    db_file = tmp_path / "md_isolation.db"
    repo = DesignRepository(db_file)
    planner = FeaturePlannerService()

    prompts_in_reverse = [
        ("doc-R6", "Create a hollow rectangular steel box of length 100 mm, width 80 mm, height 60 mm, wall thickness 3 mm, with top face open along positive Z."),
        ("doc-R5", "Create a circular steel flange with outer diameter 100 mm, central through-bore diameter 40 mm, thickness 10 mm, and 4 equally-spaced 8 mm diameter through-holes on a pitch circle diameter of 75 mm."),
        ("doc-R3", "Create a circular steel plate with outer diameter 160 mm, thickness 12 mm, and a central through-hole of diameter 40 mm."),
    ]
    expected_vols = {
        "doc-R6": 83508.0,
        "doc-R5": 63962.826425,
        "doc-R3": 226194.671058,
    }

    for did, p in prompts_in_reverse:
        spec, meta = planner.plan_from_text(p)
        assert spec.status == "ready"
        saved = repo.create_or_append_design(
            design_id=did,
            name=did,
            specification=spec,
            original_prompt=p,
            source_type="text",
            provider_name=str(meta.get("provider", "test")),
            model_name=str(meta.get("model", "test")),
            operation_id=f"op-{did}",
            cad_confirmed=True,
        )
        assert saved["design"]["design_id"] == did
        assert saved["design"]["current_revision_number"] == 1

    # Verify independent HTTP /features/plan endpoint & database lookup isolation via TestClient
    client = TestClient(app)
    for did, exp_v in expected_vols.items():
        detail = repo.get_design(did)
        assert detail is not None
        fspec = FeatureDesignSpecification.model_validate(detail["revisions"][0]["specification"])
        resp = client.post("/features/analyze", json={"specification": fspec.model_dump()})
        assert resp.status_code == 200
        data = resp.json()
        assert data["valid"] is True
        assert abs(data["volume_mm3"] - exp_v) < 1e-2
