"""Automated tests for Phase 2 Deterministic Feature Validation & Engineering Analysis."""

from pathlib import Path
import json
import pytest

from app.engineering.feature_validator import validate_feature_specification
from app.engineering.feature_analysis import analyze_feature_design
from app.schemas.features import FeatureDefinition, FeatureDesignSpecification

REPO_ROOT = Path(__file__).resolve().parents[2]
PHASE2_FIXTURES = REPO_ROOT / "test-data" / "phase2"


def test_all_7_demo_models_validate_and_match_expected_volumes():
    expected = json.loads((PHASE2_FIXTURES / "geometry-references" / "expected_volumes.json").read_text(encoding="utf-8"))
    spec_dir = PHASE2_FIXTURES / "feature-specifications"

    for fname, ref in expected.items():
        raw = json.loads((spec_dir / fname).read_text(encoding="utf-8"))
        spec = FeatureDesignSpecification.model_validate(raw)
        val = validate_feature_specification(spec)
        assert val.valid, f"{fname} failed validation: {val.errors}"

        analysis = analyze_feature_design(val.normalized_spec or spec)
        assert analysis["valid"] is True
        assert analysis["net_volume_mm3"] == pytest.approx(ref["expected_net_volume_mm3"], rel=1e-5)
        assert analysis["estimated_mass_grams"] == pytest.approx(ref["expected_mass_grams"], rel=1e-4)
        assert analysis["material"] == ref["material"]
        assert analysis["volume_source"] == "analytical_feature_graph"


def test_native_cad_measured_volume_overrides_analytical_honestly():
    raw = json.loads((PHASE2_FIXTURES / "feature-specifications" / "m3_m10_hex_nut_blank.json").read_text(encoding="utf-8"))
    spec = FeatureDesignSpecification.model_validate(raw)
    analysis = analyze_feature_design(spec, measured_volume_mm3=1373.95)
    assert analysis["volume_source"] == "native_cad"
    assert analysis["net_volume_mm3"] == pytest.approx(1373.95, rel=1e-6)


def test_single_pass_unit_conversion_cm_and_inches():
    spec_cm = FeatureDesignSpecification(
        units="cm",
        material="steel",
        parameters={"outer_diameter": 2.4, "inner_diameter": 1.2, "thickness": 0.2},
        features=[
            FeatureDefinition(
                id="disc",
                type="cylinder_solid",
                parameters={"diameter": {"parameter_ref": "outer_diameter"}, "height": {"parameter_ref": "thickness"}},
            ),
            FeatureDefinition(
                id="bore",
                type="hole",
                inputs={"body": "disc"},
                parameters={"center": [0, 0, 0], "diameter": {"parameter_ref": "inner_diameter"}, "through_all": True},
            ),
        ],
        output_bodies=["bore"],
    )
    val = validate_feature_specification(spec_cm)
    assert val.valid
    assert val.normalized_spec is not None
    assert val.normalized_spec.units == "mm"
    assert val.normalized_spec.parameters["outer_diameter"] == pytest.approx(24.0)
    analysis = analyze_feature_design(val.normalized_spec)
    assert analysis["net_volume_mm3"] == pytest.approx(678.584013, rel=1e-5)


def test_rejects_washer_id_ge_od_and_hollow_box_excessive_wall():
    bad_washer = json.loads((PHASE2_FIXTURES / "invalid-graphs" / "washer_id_ge_od.json").read_text(encoding="utf-8"))
    val = validate_feature_specification(FeatureDesignSpecification.model_validate(bad_washer))
    assert not val.valid
    assert any("hole" in e.lower() or "bounds" in e.lower() or "exceed" in e.lower() for e in val.errors)

    bad_box = FeatureDesignSpecification(
        material="abs_plastic",
        features=[
            FeatureDefinition(
                id="enc",
                type="hollow_box",
                parameters={"length": 40, "width": 40, "height": 20, "wall_thickness": 25, "top_open": True},
            )
        ],
        output_bodies=["enc"],
    )
    val_box = validate_feature_specification(bad_box)
    assert not val_box.valid
    assert any("wall_thickness" in e.lower() or "cavity" in e.lower() for e in val_box.errors)


def test_rejects_invalid_hex_bore_exceeding_across_flats():
    bad_nut = FeatureDesignSpecification(
        material="steel",
        parameters={"across_flats": 10.0, "thickness": 6.0, "hole_diameter": 12.0},
        features=[
            FeatureDefinition(id="p", type="polygon_profile", parameters={"sides": 6, "across_flats": 10.0}),
            FeatureDefinition(id="e", type="extrude", inputs={"profile": "p"}, parameters={"distance": 6.0}),
            FeatureDefinition(id="h", type="hole", inputs={"body": "e"}, parameters={"center": [0, 0, 0], "diameter": 12.0, "through_all": True}),
        ],
        output_bodies=["h"],
    )
    val = validate_feature_specification(bad_nut)
    assert not val.valid
    assert any("across" in e.lower() or "exceed" in e.lower() for e in val.errors)


def test_rejects_overlapping_holes_and_cutouts():
    overlap = FeatureDesignSpecification(
        material="steel",
        features=[
            FeatureDefinition(id="rp", type="rectangle_profile", parameters={"origin": [0, 0], "length": 100, "width": 60}),
            FeatureDefinition(id="base", type="extrude", inputs={"profile": "rp"}, parameters={"distance": 5}),
            FeatureDefinition(id="h1", type="hole", inputs={"body": "base"}, parameters={"center": [30, 30, 0], "diameter": 20}),
            FeatureDefinition(id="h2", type="hole", inputs={"body": "h1"}, parameters={"center": [40, 30, 0], "diameter": 20}),
        ],
        output_bodies=["h2"],
    )
    val = validate_feature_specification(overlap)
    assert not val.valid
    assert any("overlap" in e.lower() for e in val.errors)


def test_validates_chamfer_fillet_and_revolve_bounds():
    valid_fillet = FeatureDesignSpecification(
        material="aluminium",
        features=[
            FeatureDefinition(id="b", type="box_solid", parameters={"length": 50, "width": 50, "height": 10}),
            FeatureDefinition(id="f", type="fillet", inputs={"body": "b"}, parameters={"radius": 2.0, "edge_selector": "all_top_edges"}),
        ],
        output_bodies=["f"],
    )
    assert validate_feature_specification(valid_fillet).valid

    bad_selector = FeatureDesignSpecification(
        material="aluminium",
        features=[
            FeatureDefinition(id="b", type="box_solid", parameters={"length": 50, "width": 50, "height": 10}),
            FeatureDefinition(id="f", type="fillet", inputs={"body": "b"}, parameters={"radius": 2.0, "edge_selector": "raw_script_edge"}),
        ],
        output_bodies=["f"],
    )
    assert not validate_feature_specification(bad_selector).valid

    bad_revolve = FeatureDesignSpecification(
        material="steel",
        features=[
            FeatureDefinition(id="rp", type="rectangle_profile", parameters={"origin": [10, 0], "length": 5, "width": 10}),
            FeatureDefinition(id="rev", type="revolve", inputs={"profile": "rp"}, parameters={"angle_deg": 420.0}),
        ],
        output_bodies=["rev"],
    )
    assert not validate_feature_specification(bad_revolve).valid
