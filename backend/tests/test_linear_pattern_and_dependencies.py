"""Comprehensive regression suite for Section 18–20 feature dependencies, linear patterns, and complex panels."""

from __future__ import annotations

import math
import pytest

from app.ai.feature_modifier import FeatureModificationService
from app.ai.feature_planner import FeaturePlannerService
from app.engineering.dependency_validator import validate_feature_dependencies
from app.engineering.feature_analysis import analyze_feature_design
from app.engineering.feature_validator import validate_feature_specification
from app.schemas.features import FeatureDefinition, FeatureDesignSpecification

EXACT_REPRO_PANEL_PROMPT = (
    "Create a steel electrical control panel with width 340 mm, height 460 mm and thickness 4 mm. "
    "Use the lower-left corner as origin. Add a 190 × 125 mm display cutout at lower-left coordinate (75,280). "
    "Add three 24 mm diameter holes at (80,220), (170,220) and (260,220). "
    "Add four 10 mm diameter mounting holes at (18,18), (322,18), (322,442) and (18,442). "
    "Add seven rectangular ventilation slots of 140 × 6 mm starting at lower-left coordinate (100,40), "
    "with vertical spacing of 15 mm. All openings must be through-all. "
    "Generate one native solid using feature-based geometry."
)

UNSEEN_PANEL_PROMPT = (
    "Create an aluminium panel of width 420 mm, height 520 mm and thickness 5 mm. "
    "Add a 220 × 140 mm display opening at (100,330). "
    "Add four Ø25 mm holes at: (90,250), (170,250), (250,250), (330,250). "
    "Add four Ø12 mm mounting holes with centers 20 mm from adjacent edges. "
    "Add eight rectangular ventilation slots of 180 × 7 mm starting at (120,45), with vertical spacing of 16 mm. "
    "All openings must be through-all."
)


def _base_panel_features() -> list[FeatureDefinition]:
    return [
        FeatureDefinition(id="rect_p", type="rectangle_profile", parameters={"origin": [0, 0], "length": 340.0, "width": 460.0}),
        FeatureDefinition(id="base", type="extrude", inputs={"profile": "rect_p"}, parameters={"distance": 4.0, "direction": [0, 0, 1]}),
    ]


def test_section_3_exact_reproduction_panel_slots_volume_and_mass():
    spec, meta = FeaturePlannerService().plan_from_text(EXACT_REPRO_PANEL_PROMPT)
    assert meta["response_source"] == "deterministic"
    assert spec.status == "ready"

    dep = validate_feature_dependencies(spec)
    assert dep.valid, dep.errors

    val = validate_feature_specification(spec)
    assert val.valid, val.errors

    # Verify exact slot coordinates logic: start y=40, spacing=15, count=7 -> y = 40, 55, 70, 85, 100, 115, 130
    seed_slot = next(f for f in spec.features if f.type == "slot")
    lp = next(f for f in spec.features if f.type == "linear_pattern")
    assert lp.inputs["body"] == seed_slot.id
    assert lp.inputs["seed_feature"] == seed_slot.id
    assert seed_slot.parameters["origin"] == [100.0, 40.0]
    assert seed_slot.parameters["length"] == pytest.approx(140.0)
    assert seed_slot.parameters["width"] == pytest.approx(6.0)
    assert lp.parameters["count"] == 7
    assert lp.parameters["spacing"] == pytest.approx(15.0)
    assert lp.parameters["direction"] == [0.0, 1.0, 0.0]

    y_coords = [seed_slot.parameters["origin"][1] + i * lp.parameters["spacing"] for i in range(int(lp.parameters["count"]))]
    assert y_coords == [40.0, 55.0, 70.0, 85.0, 100.0, 115.0, 130.0]

    # Exact volume & steel mass checks
    ana = analyze_feature_design(spec)
    expected_vol = 507080.0 - 2128.0 * math.pi  # 500394.690833 mm^3
    assert ana["net_volume_mm3"] == pytest.approx(expected_vol, rel=1e-6)
    assert ana["mass_kg"] == pytest.approx(3.9281, abs=1e-3)


def test_section_19_unseen_aluminium_panel_17_openings():
    spec, _ = FeaturePlannerService().plan_from_text(UNSEEN_PANEL_PROMPT)
    assert spec.status == "ready"
    assert spec.material == "aluminium"
    assert validate_feature_dependencies(spec).valid
    assert validate_feature_specification(spec).valid

    ana = analyze_feature_design(spec)
    expected_vol = (
        420.0 * 520.0 * 5.0
        - 220.0 * 140.0 * 5.0
        - 4 * math.pi * (12.5 ** 2) * 5.0
        - 4 * math.pi * (6.0 ** 2) * 5.0
        - 8 * 180.0 * 7.0 * 5.0
    )
    assert ana["net_volume_mm3"] == pytest.approx(expected_vol, rel=1e-6)


def test_section_20_parametric_modification_sequence_on_repro_panel():
    planner = FeaturePlannerService()
    mod = FeatureModificationService()
    spec, _ = planner.plan_from_text(EXACT_REPRO_PANEL_PROMPT)

    s1, _ = mod.modify(spec, "Change panel thickness from 4 mm to 6 mm")
    assert s1.status == "ready" and s1.parameters["thickness"] == pytest.approx(6.0)

    s2, _ = mod.modify(s1, "Increase ventilation slots from seven to nine")
    assert s2.status == "ready"
    assert next(f for f in s2.features if f.type == "linear_pattern").parameters["count"] == 9

    s3, _ = mod.modify(s2, "Change ventilation spacing from 15 mm to 18 mm")
    assert s3.status == "ready"
    assert next(f for f in s3.features if f.type == "linear_pattern").parameters["spacing"] == pytest.approx(18.0)

    s4, _ = mod.modify(s3, "Change material from steel to aluminium")
    assert s4.status == "ready" and s4.material == "aluminium"

    ana = analyze_feature_design(s4)
    expected_final = (
        340.0 * 460.0 * 6.0
        - 190.0 * 125.0 * 6.0
        - 3 * math.pi * (12.0 ** 2) * 6.0
        - 4 * math.pi * (5.0 ** 2) * 6.0
        - 9 * 140.0 * 6.0 * 6.0
    )
    assert ana["net_volume_mm3"] == pytest.approx(expected_final, rel=1e-6)


def test_section_18_dependency_and_pattern_contract_cases():
    # 1. Same feature referenced read-only (seed_feature) AND destructive (body) is VALID
    spec_ok = FeatureDesignSpecification(
        material="steel",
        features=_base_panel_features() + [
            FeatureDefinition(id="vent_slot_1", type="slot", inputs={"body": "base"}, parameters={"origin": [100, 40], "length": 140, "width": 6, "slot_kind": "rectangular"}),
            FeatureDefinition(id="vent_pattern_1", type="linear_pattern", inputs={"target_body": "vent_slot_1", "seed_feature": "vent_slot_1"}, parameters={"mode": "subtractive_feature", "count": 7, "spacing": 15, "direction": [0, 1, 0]}),
        ],
        output_bodies=["vent_pattern_1"],
    )
    assert validate_feature_dependencies(spec_ok).valid
    assert validate_feature_specification(spec_ok).valid

    # 2. Two genuinely different destructive consumers on same solid REJECTED
    spec_multi = FeatureDesignSpecification(
        material="steel",
        features=_base_panel_features() + [
            FeatureDefinition(id="hole_a", type="hole", inputs={"body": "base"}, parameters={"center": [50, 50], "diameter": 10}),
            FeatureDefinition(id="hole_b", type="hole", inputs={"body": "base"}, parameters={"center": [100, 50], "diameter": 10}),
        ],
        output_bodies=["hole_a", "hole_b"],
    )
    dep_multi = validate_feature_dependencies(spec_multi)
    assert not dep_multi.valid
    assert any("consumed/modified by multiple" in e for e in dep_multi.errors)

    # 3. Same solid used as Boolean target and cutter REJECTED
    spec_same_bool = FeatureDesignSpecification(
        material="steel",
        features=_base_panel_features() + [
            FeatureDefinition(id="bool_bad", type="boolean_subtract", inputs={"target": "base", "cutters": ["base"]}),
        ],
        output_bodies=["bool_bad"],
    )
    assert not validate_feature_dependencies(spec_same_bool).valid

    # 4. Duplicate tool inside Boolean cutters REJECTED
    spec_dup_tool = FeatureDesignSpecification(
        material="steel",
        features=_base_panel_features() + [
            FeatureDefinition(id="cyl", type="cylinder_solid", parameters={"origin": [50, 50, 0], "diameter": 10, "height": 10}),
            FeatureDefinition(id="bool_dup", type="boolean_subtract", inputs={"target": "base", "cutters": ["cyl", "cyl"]}),
        ],
        output_bodies=["bool_dup"],
    )
    assert not validate_feature_dependencies(spec_dup_tool).valid

    # 5. Missing pattern seed REJECTED
    spec_no_seed = FeatureDesignSpecification(
        material="steel",
        features=_base_panel_features() + [
            FeatureDefinition(id="pat_bad", type="linear_pattern", inputs={"body": "base", "seed_feature": "missing_slot"}, parameters={"count": 3, "spacing": 15, "direction": [0, 1]}),
        ],
        output_bodies=["pat_bad"],
    )
    assert not validate_feature_dependencies(spec_no_seed).valid

    # 6. Invalid target body REJECTED
    spec_bad_target = FeatureDesignSpecification(
        material="steel",
        features=_base_panel_features() + [
            FeatureDefinition(id="pat_bad2", type="linear_pattern", inputs={"body": "ghost_body"}, parameters={"count": 3, "spacing": 15, "direction": [0, 1]}),
        ],
        output_bodies=["pat_bad2"],
    )
    assert not validate_feature_dependencies(spec_bad_target).valid

    # 7. Dependency cycle REJECTED
    spec_cycle = FeatureDesignSpecification(
        material="steel",
        features=[
            FeatureDefinition(id="a", type="hole", inputs={"body": "b"}, parameters={"center": [10, 10], "diameter": 5}),
            FeatureDefinition(id="b", type="hole", inputs={"body": "a"}, parameters={"center": [20, 20], "diameter": 5}),
        ],
        output_bodies=["b"],
    )
    assert not validate_feature_dependencies(spec_cycle).valid

    # 8. Pattern count of 1 with zero spacing ALLOWED
    spec_cnt1 = FeatureDesignSpecification(
        material="steel",
        features=_base_panel_features() + [
            FeatureDefinition(id="s1", type="slot", inputs={"body": "base"}, parameters={"origin": [100, 40], "length": 140, "width": 6, "slot_kind": "rectangular"}),
            FeatureDefinition(id="lp1", type="linear_pattern", inputs={"body": "s1", "seed_feature": "s1"}, parameters={"count": 1, "spacing": 0, "direction": [0, 1]}),
        ],
        output_bodies=["lp1"],
    )
    assert validate_feature_specification(spec_cnt1).valid

    # 9-12. Zero count, negative count, and zero spacing with count > 1 REJECTED
    for bad_params in (
        {"count": 0, "spacing": 15, "direction": [0, 1]},
        {"count": -2, "spacing": 15, "direction": [0, 1]},
        {"count": 5, "spacing": 0, "direction": [0, 1]},
    ):
        spec_badp = FeatureDesignSpecification(
            material="steel",
            features=_base_panel_features() + [
                FeatureDefinition(id="s1", type="slot", inputs={"body": "base"}, parameters={"origin": [100, 40], "length": 140, "width": 6}),
                FeatureDefinition(id="lp_bad", type="linear_pattern", inputs={"body": "s1", "seed_feature": "s1"}, parameters=bad_params),
            ],
            output_bodies=["lp_bad"],
        )
        assert not validate_feature_specification(spec_badp).valid

    # 13. Out-of-bounds rectangular_pattern & overlapping rectangular slots REJECTED
    spec_rect_oob = FeatureDesignSpecification(
        material="steel",
        features=_base_panel_features() + [
            FeatureDefinition(id="s1", type="slot", inputs={"body": "base"}, parameters={"origin": [100, 40], "length": 140, "width": 10, "slot_kind": "rectangular"}),
            FeatureDefinition(id="rp_oob", type="rectangular_pattern", inputs={"body": "s1", "seed_feature": "s1"}, parameters={"count_x": 3, "count_y": 2, "spacing_x": 150, "spacing_y": 20}),
        ],
        output_bodies=["rp_oob"],
    )
    assert not validate_feature_specification(spec_rect_oob).valid

    # 14. Circular hole pattern
    spec_circ = FeatureDesignSpecification(
        material="steel",
        features=[
            FeatureDefinition(id="c1", type="cylinder_solid", parameters={"center": [0, 0, 0], "diameter": 100, "height": 8}),
            FeatureDefinition(id="hp", type="hole_pattern", inputs={"body": "c1"}, parameters={"layout": "circular", "count": 6, "diameter": 8, "bolt_circle_diameter": 70}),
        ],
        output_bodies=["hp"],
    )
    assert validate_feature_specification(spec_circ).valid
