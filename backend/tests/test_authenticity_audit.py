"""Automated Production Authenticity, Provenance, Held-Out Differential & No-Fallback Tests."""

from __future__ import annotations

import hashlib
import math
import sqlite3
import cv2
import numpy as np
import pytest
from fastapi.testclient import TestClient

from app.ai.feature_modifier import FeatureModificationService
from app.ai.feature_planner import FeaturePlannerService, route_representation
from app.ai.ollama_service import OllamaProviderError, OllamaService
from app.ai.provider_factory import MockAIProvider, get_ai_provider
from app.ai.vision_service import VisionService
from app.api.history import get_design_repository
from app.config import Settings
from app.db.database import initialize_database
from app.db.repository import DesignRepository
from app.engineering.calculations import analyze_design
from app.engineering.feature_analysis import analyze_feature_design
from app.engineering.feature_validator import validate_feature_specification
from app.main import app
from app.schemas.features import FeatureDefinition, FeatureDesignSpecification
from app.schemas.requests import AnalysisRequest


def _make_sketch_png(width: int, height: int, holes: list[tuple[int, int, int]]) -> bytes:
    canvas = np.full((height, width, 3), 255, dtype=np.uint8)
    cv2.rectangle(canvas, (40, 40), (width - 40, height - 40), (0, 0, 0), 3)
    for cx, cy, r in holes:
        cv2.circle(canvas, (cx, cy), r, (0, 0, 0), 2)
    ok, buf = cv2.imencode(".png", canvas)
    assert ok
    return buf.tobytes()


def test_section_8_and_35_default_settings_never_select_mock_and_dead_ollama_fails_closed(monkeypatch):
    monkeypatch.setenv("AI_PROVIDER", "ollama")
    monkeypatch.setenv("OLLAMA_BASE_URL", "http://127.0.0.1:59999")
    monkeypatch.setenv("OLLAMA_MODEL", "gemma4:latest")
    monkeypatch.setenv("AI_TIMEOUT_SECONDS", "2")

    prov = get_ai_provider()
    assert isinstance(prov, OllamaService)
    assert not isinstance(prov, MockAIProvider)

    with TestClient(app) as client:
        # AI-dependent legacy generation MUST return 503 when Ollama is unreachable — zero mock fallback
        r_legacy = client.post(
            "/generate/text",
            json={"prompt": "Create an aluminium rectangular plate of length 137 mm, width 83 mm and thickness 7 mm."},
        )
        assert r_legacy.status_code == 503
        assert r_legacy.json()["error_code"] == "AI_PROVIDER_UNAVAILABLE"

        # Novel feature_graph prompt requiring LLM MUST ALSO return 503 when Ollama is unreachable
        r_feat = client.post(
            "/features/plan",
            json={
                "prompt": "Create a chamfered stepped alignment block with two asymmetric gussets 95 x 55 x 18 mm in steel.",
                "mode": "feature_graph",
            },
        )
        assert r_feat.status_code == 503
        assert r_feat.json()["error_code"] == "AI_PROVIDER_UNAVAILABLE"


def test_section_14_and_16_held_out_differential_washer_nut_and_complex_panel():
    planner = FeaturePlannerService()

    # Test D: Held-out Washer
    washer, meta_w = planner.plan_from_text(
        "Create a steel washer with outer diameter 37 mm, inner diameter 13 mm and thickness 4.5 mm."
    )
    assert washer.status == "ready"
    assert meta_w["provider"] == "deterministic_feature_planner"
    ana_w = analyze_feature_design(washer)
    expected_w = math.pi * (18.5 ** 2 - 6.5 ** 2) * 4.5
    assert ana_w["net_volume_mm3"] == pytest.approx(expected_w, rel=1e-5)

    # Test E: Held-out Hexagonal Nut Blank
    nut, meta_n = planner.plan_from_text(
        "Create a steel hexagonal nut blank with across flats 23 mm, thickness 11 mm and central bore diameter 12 mm. Do not generate threads."
    )
    assert nut.status == "ready"
    assert meta_n["provider"] == "deterministic_feature_planner"
    ana_n = analyze_feature_design(nut)
    # Exact hex area from AF: (sqrt(3)/2) * AF^2 minus bore area
    expected_n = ((math.sqrt(3.0) * (23.0 ** 2) / 2.0) - math.pi * (6.0 ** 2)) * 11.0
    assert ana_n["net_volume_mm3"] == pytest.approx(expected_n, rel=1e-5)

    # Section 16: Held-Out Complex Panel with 15 openings (1 display + 3 holes + 4 holes + 7 slots)
    panel = FeatureDesignSpecification(
        name="Held-Out Complex Electrical Panel",
        units="mm",
        material="steel",
        parameters={"width": 340.0, "height": 460.0, "thickness": 4.0},
        features=[
            FeatureDefinition(id="rect_base", type="rectangle_profile", parameters={"origin": [0.0, 0.0], "length": {"parameter_ref": "width"}, "width": {"parameter_ref": "height"}}),
            FeatureDefinition(id="base_solid", type="extrude", inputs={"profile": "rect_base"}, parameters={"distance": {"parameter_ref": "thickness"}, "direction": [0, 0, 1]}),
            FeatureDefinition(id="display_cut", type="rectangular_cutout", inputs={"body": "base_solid"}, parameters={"origin": [75.0, 280.0], "width": 190.0, "height": 125.0, "through_all": True}),
            FeatureDefinition(id="button_holes", type="hole_pattern", inputs={"body": "display_cut"}, parameters={"layout": "explicit_centers", "diameter": 24.0, "centers": [[80.0, 220.0], [170.0, 220.0], [260.0, 220.0]], "through_all": True}),
            FeatureDefinition(id="mount_holes", type="hole_pattern", inputs={"body": "button_holes"}, parameters={"layout": "explicit_centers", "diameter": 10.0, "centers": [[18.0, 18.0], [322.0, 18.0], [322.0, 442.0], [18.0, 442.0]], "through_all": True}),
            FeatureDefinition(id="vent_slot_1", type="slot", inputs={"body": "mount_holes"}, parameters={"origin": [100.0, 40.0], "length": 140.0, "width": 6.0, "slot_kind": "rectangular", "through_all": True}),
            FeatureDefinition(id="vent_slot_2", type="slot", inputs={"body": "vent_slot_1"}, parameters={"origin": [100.0, 55.0], "length": 140.0, "width": 6.0, "slot_kind": "rectangular", "through_all": True}),
            FeatureDefinition(id="vent_slot_3", type="slot", inputs={"body": "vent_slot_2"}, parameters={"origin": [100.0, 70.0], "length": 140.0, "width": 6.0, "slot_kind": "rectangular", "through_all": True}),
            FeatureDefinition(id="vent_slot_4", type="slot", inputs={"body": "vent_slot_3"}, parameters={"origin": [100.0, 85.0], "length": 140.0, "width": 6.0, "slot_kind": "rectangular", "through_all": True}),
            FeatureDefinition(id="vent_slot_5", type="slot", inputs={"body": "vent_slot_4"}, parameters={"origin": [100.0, 100.0], "length": 140.0, "width": 6.0, "slot_kind": "rectangular", "through_all": True}),
            FeatureDefinition(id="vent_slot_6", type="slot", inputs={"body": "vent_slot_5"}, parameters={"origin": [100.0, 115.0], "length": 140.0, "width": 6.0, "slot_kind": "rectangular", "through_all": True}),
            FeatureDefinition(id="vent_slot_7", type="slot", inputs={"body": "vent_slot_6"}, parameters={"origin": [100.0, 130.0], "length": 140.0, "width": 6.0, "slot_kind": "rectangular", "through_all": True}),
        ],
        output_bodies=["vent_slot_7"],
    )
    val = validate_feature_specification(panel)
    assert val.valid, f"Panel validation errors: {val.errors}"
    ana_p = analyze_feature_design(val.normalized_spec or panel)
    expected_p = (
        340.0 * 460.0 * 4.0
        - 190.0 * 125.0 * 4.0
        - 3.0 * math.pi * (12.0 ** 2) * 4.0
        - 4.0 * math.pi * (5.0 ** 2) * 4.0
        - 7.0 * 140.0 * 6.0 * 4.0
    )
    assert ana_p["net_volume_mm3"] == pytest.approx(expected_p, rel=1e-6)


def test_section_17_unseen_contextual_modifications():
    mod = FeatureModificationService()
    panel = FeatureDesignSpecification(
        material="steel",
        parameters={"length": 340.0, "width": 460.0, "thickness": 4.0, "hole_diameter": 10.0, "edge_offset": 18.0},
        features=[
            FeatureDefinition(id="rp", type="rectangle_profile", parameters={"origin": [0.0, 0.0], "length": {"parameter_ref": "length"}, "width": {"parameter_ref": "width"}}),
            FeatureDefinition(id="base", type="extrude", inputs={"profile": "rp"}, parameters={"distance": {"parameter_ref": "thickness"}}),
            FeatureDefinition(id="holes", type="hole_pattern", inputs={"body": "base"}, parameters={"layout": "four_corners", "diameter": {"parameter_ref": "hole_diameter"}, "edge_offset": {"parameter_ref": "edge_offset"}}),
            FeatureDefinition(id="disp", type="rectangular_cutout", inputs={"body": "holes"}, parameters={"origin": [75.0, 280.0], "width": 190.0, "height": 125.0}),
            FeatureDefinition(id="vent_slot_1", type="slot", inputs={"body": "disp"}, parameters={"origin": [100.0, 40.0], "length": 140.0, "width": 6.0, "slot_kind": "rectangular"}),
            FeatureDefinition(id="vent_slot_2", type="slot", inputs={"body": "vent_slot_1"}, parameters={"origin": [100.0, 55.0], "length": 140.0, "width": 6.0, "slot_kind": "rectangular"}),
        ],
        output_bodies=["vent_slot_2"],
    )

    s1, _ = mod.modify(panel, "Increase thickness by 2.7 mm")
    assert s1.status == "ready" and s1.parameters["thickness"] == pytest.approx(6.7)
    s2, _ = mod.modify(s1, "Increase length by 13%")
    assert s2.status == "ready" and s2.parameters["length"] == pytest.approx(384.2)
    s3, _ = mod.modify(s2, "Change hole diameter to 9.4 mm")
    assert s3.status == "ready" and s3.parameters["hole_diameter"] == pytest.approx(9.4)
    s4, _ = mod.modify(s3, "Move an opening upward by 17 mm")
    disp = next(f for f in s4.features if f.id == "disp")
    assert s4.status == "ready" and disp.parameters["origin"] == [75.0, 297.0]
    s5, _ = mod.modify(s4, "Change ventilation slot count to nine")
    assert s5.status == "ready" and sum(1 for f in s5.features if f.type == "slot") == 9
    s6, _ = mod.modify(s5, "Change material to aluminium")
    assert s6.status == "ready" and s6.material == "aluminium"
    # Verify same geometry aluminum vs steel has identical volume and scaled mass (2700 vs 7850)
    v_steel = analyze_feature_design(s5)
    v_alu = analyze_feature_design(s6)
    assert v_steel["net_volume_mm3"] == pytest.approx(v_alu["net_volume_mm3"], rel=1e-7)
    assert v_alu["estimated_mass_grams"] / v_steel["estimated_mass_grams"] == pytest.approx(2700.0 / 7850.0, rel=1e-5)


def test_section_18_no_assumption_clarification():
    planner = FeaturePlannerService()
    nut_inc, _ = planner.plan_from_text("Create a hexagonal nut with a central hole.")
    assert nut_inc.status == "needs_clarification"
    assert set(["across_flats", "thickness", "bore_diameter"]).issubset(set(nut_inc.missing_parameters))

    plate_inc, _ = planner.plan_from_text("Create a rectangular plate of 100 mm x 5 mm.")
    assert plate_inc.status == "needs_clarification"
    assert plate_inc.parameters["length"] == 100.0
    assert plate_inc.parameters["width"] == 5.0
    assert "thickness" in plate_inc.missing_parameters


def test_section_19_and_20_distinct_sketches_and_no_mock_vision_fabrication():
    sk_plain = _make_sketch_png(520, 340, [])
    sk_mounting = _make_sketch_png(640, 420, [(90, 90, 14), (550, 90, 14), (550, 330, 14), (90, 330, 14)])
    assert hashlib.sha256(sk_plain).hexdigest() != hashlib.sha256(sk_mounting).hexdigest()

    vis = VisionService(provider=MockAIProvider())
    r_plain = vis.interpret_image(sk_plain)
    r_mount = vis.interpret_image(sk_mounting)

    # Vision unavailable on MockAIProvider MUST return unsupported cleanly — never fabricate a plate!
    assert r_plain.status == "unsupported" and r_plain.specification is None
    assert r_mount.status == "unsupported" and r_mount.specification is None
    # OpenCV feature observations differ genuinely between the two sketches
    assert len(r_plain.feature_observations["detected_circles"]) == 0
    assert len(r_mount.feature_observations["detected_circles"]) == 4
    assert r_mount.image_metadata["dimensions_extracted_from_pixels"] is False


def test_section_28_29_30_34_persistence_restart_provenance_and_integrity(tmp_path):
    db_file = tmp_path / "auth_audit.db"
    initialize_database(db_file)
    repo = DesignRepository(db_path=db_file)
    app.dependency_overrides[get_design_repository] = lambda: repo
    try:
        with TestClient(app) as client:
            r1 = client.post(
                "/features/plan",
                json={
                    "prompt": "Create a steel washer with outer diameter 37 mm, inner diameter 13 mm and thickness 4.5 mm.",
                    "mode": "feature_graph",
                    "design_id": "doc-auth-01",
                    "operation_id": "op-auth-1",
                },
            )
            assert r1.status_code == 200
            b1 = r1.json()
            assert b1["response_source"] == "deterministic"
            assert r1.headers["X-Response-Source"] == "deterministic"

            # Re-sending identical operation_id replays cached response honestly labeled 'cache'
            r1_replay = client.post(
                "/features/plan",
                json={
                    "prompt": "Create a steel washer with outer diameter 37 mm, inner diameter 13 mm and thickness 4.5 mm.",
                    "mode": "feature_graph",
                    "design_id": "doc-auth-01",
                    "operation_id": "op-auth-1",
                },
            )
            assert r1_replay.status_code == 200
            assert r1_replay.headers["X-Response-Source"] == "cache"

            c1 = client.post(
                f"/designs/doc-auth-01/revisions/{b1['revision_id']}/confirm",
                json={"succeeded": True, "expected_base_revision": 0, "cad_entity_id": "E101"},
            )
            assert c1.status_code == 200

            # Simulate restart by instantiating a brand new DesignRepository against the same SQLite file
            repo_restarted = DesignRepository(db_path=db_file)
            loaded = repo_restarted.get_design("doc-auth-01")
            assert loaded["design"]["current_revision_number"] == 1
            assert loaded["revisions"][0]["cad_entity_id"] == "E101"

        with sqlite3.connect(db_file) as conn:
            assert conn.execute("PRAGMA integrity_check;").fetchone()[0] == "ok"
            assert conn.execute("PRAGMA foreign_key_check;").fetchall() == []
    finally:
        app.dependency_overrides.clear()
