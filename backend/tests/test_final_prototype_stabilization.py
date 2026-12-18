"""Final Prototype Stabilization Regression Suite (F-001, F-002, F-003, F-004, F-006, F-008, Enclosures)."""

from __future__ import annotations

import math
import pytest
from fastapi.testclient import TestClient

from app.ai.feature_planner import FeaturePlannerService, route_representation
from app.ai.ollama_service import _strict_ollama_schema
from app.ai.provider_factory import AIProvider
from app.api.history import get_design_repository
from app.db.database import initialize_database
from app.db.repository import DesignRepository
from app.engineering.feature_analysis import analyze_feature_design
from app.main import app
from app.schemas.enclosure_spec import CompactEnclosureSpecification
from app.schemas.mechanical_spec import CompactMechanicalSpecification


class _StubLegacyCylinderProvider:
    provider_name = "ollama"
    model_name = "gemma4:latest"
    supports_vision = True

    def generate_structured_json(self, prompt: str, system_instruction: str = "", response_schema=None, images=None):
        raw = '{"schema_version":"1.0","status":"ready","model_type":"cylinder","units":"mm","parameters":{"radius":17.3,"diameter":34.6,"height":43.7},"material":"steel","missing_parameters":[],"clarification_questions":[]}'
        return {"raw_text": raw, "provider": "ollama", "model": "gemma4:latest"}


@pytest.fixture()
def isolated_final_client(tmp_path):
    db_file = tmp_path / "final_stab_test.db"
    initialize_database(db_file)
    repo = DesignRepository(db_path=db_file)
    app.dependency_overrides[get_design_repository] = lambda: repo
    with TestClient(app) as client:
        yield client, repo, db_file
    app.dependency_overrides.clear()


def test_f001_automatic_routing_legacy_with_and_without_design_id(isolated_final_client, monkeypatch):
    client, _, _ = isolated_final_client
    monkeypatch.setattr("app.api.features.get_ai_provider", lambda: _StubLegacyCylinderProvider(), raising=False)
    monkeypatch.setattr("app.ai.text_interpreter.get_ai_provider", lambda: _StubLegacyCylinderProvider())

    assert route_representation("Create a steel cylinder of radius 17.3 mm and height 43.7 mm.", mode="auto") == "legacy"

    # Without design_id
    r1 = client.post(
        "/features/plan",
        json={"prompt": "Create a steel cylinder of radius 17.3 mm and height 43.7 mm.", "mode": "auto"},
    )
    assert r1.status_code == 200
    d1 = r1.json()
    assert d1["representation"] == "legacy"
    assert d1["status"] == "ready"
    assert d1["legacy_specification"]["model_type"] == "cylinder"
    assert isinstance(d1["warnings"], list)
    assert isinstance(d1["missing_parameters"], list)

    # With design_id
    r2 = client.post(
        "/features/plan",
        json={
            "prompt": "Create a steel cylinder of radius 17.3 mm and height 43.7 mm.",
            "mode": "auto",
            "design_id": "test-f001-cyl-1",
            "operation_id": "op-f001-1",
        },
    )
    assert r2.status_code == 200
    d2 = r2.json()
    assert d2["design_id"] == "test-f001-cyl-1"
    assert d2["status"] == "ready"


def test_f004_hole_phrasings_and_invalid_hole_never_silently_dropped(isolated_final_client):
    client, _, _ = isolated_final_client

    # G02 mounting plate ("four through-holes of diameter 10 mm")
    r_mp = client.post(
        "/features/plan",
        json={
            "prompt": "Create an aluminium mounting plate of length 120 mm, width 80 mm and thickness 6 mm. Add four through-holes of diameter 10 mm, with centers 15 mm from adjacent edges.",
            "mode": "auto",
        },
    )
    assert r_mp.status_code == 200
    dmp = r_mp.json()
    assert dmp["status"] == "ready"
    ops_mp = [f["type"] for f in dmp["feature_specification"]["features"]]
    assert "hole_pattern" in ops_mp
    ana_mp = analyze_feature_design(FeaturePlannerService().plan_from_text(
        "Create an aluminium mounting plate of length 120 mm, width 80 mm and thickness 6 mm. Add four through-holes of diameter 10 mm, with centers 15 mm from adjacent edges."
    )[0])
    assert ana_mp["volume_mm3"] == pytest.approx((120 * 80 - 4 * math.pi * 25) * 6, rel=1e-5)

    # PANEL_UNSEEN (17 openings total, 887600 - 3845*pi mm^3)
    p_unseen = (
        "Create an aluminium electrical control panel with width 420 mm, height 520 mm and thickness 5 mm. "
        "Add a display opening of 220 × 140 mm at lower-left coordinate (100,330). "
        "Add four through-holes of diameter 25 mm at (90,250), (170,250), (250,250) and (330,250). "
        "Add four mounting holes of diameter 12 mm with centers 20 mm from adjacent edges. "
        "Add eight rectangular ventilation slots of 180 × 7 mm starting at (120,45), with vertical spacing of 16 mm. "
        "Generate one native solid."
    )
    r_pu = client.post("/features/plan", json={"prompt": p_unseen, "mode": "auto", "design_id": "test-panel-unseen"})
    assert r_pu.status_code == 200
    dpu = r_pu.json()
    assert dpu["status"] == "ready"
    assert len(dpu["feature_specification"]["features"]) == 7
    ana_pu = client.post("/features/analyze", json={"specification": dpu["feature_specification"]}).json()
    assert ana_pu["volume_mm3"] == pytest.approx(887600.0 - 3845.0 * math.pi, rel=1e-5)

    # VAL_INVALID (100x5x3 with "a central through-hole of diameter 10 mm" MUST be invalid)
    r_val = client.post(
        "/features/plan",
        json={
            "prompt": "Create a rectangular plate of length 100 mm, width 5 mm and thickness 3 mm with a central through-hole of diameter 10 mm.",
            "mode": "auto",
        },
    )
    assert r_val.status_code == 200
    dval = r_val.json()
    assert dval["status"] == "invalid"
    assert any("hole" in e.lower() for e in (dval.get("errors") or dval.get("validation_errors") or []))
    # F-008: warning deduplicated
    assert len(dval["warnings"]) == len(set(dval["warnings"]))


def test_enclosure_a_clarification_b_ready_c_clarification_and_complete(isolated_final_client):
    client, _, _ = isolated_final_client

    # ENC_A: Under-specified enclosure asks missing dimensions and never generates a box
    p_enc_a = "Create an electrical panel box of size 600 mm height, 500 mm width and 250 mm depth with a front door, two hinges and a lock hole."
    ra = client.post("/features/plan", json={"prompt": p_enc_a, "mode": "auto", "design_id": "test-enc-a"}).json()
    assert ra["status"] == "needs_clarification"
    assert len(ra["feature_specification"]["features"]) == 0
    assert "wall_thickness" in ra["missing_parameters"]
    assert "door_thickness" in ra["missing_parameters"]
    assert "lock_hole_diameter" in ra["missing_parameters"]

    # ENC_B: Full closed-door open-front enclosure (Section 33 & 34)
    p_enc_b = (
        "Create a steel electrical enclosure with external width 500 mm, height 600 mm and depth 250 mm. "
        "Use X as width, Y as depth and Z as height. Use the lower-left-front corner as origin. "
        "Wall thickness is 2 mm. Keep the front face open along negative Y while retaining the back, top, bottom and both side walls. "
        "Add a separate inset front door measuring 490 mm wide, 590 mm high and 2 mm thick, centered in the front opening with its outer face at Y=0. "
        "Add two simplified external left-side hinges with vertical cylindrical barrels of diameter 10 mm and length 50 mm, centered at heights 150 mm and 450 mm. "
        "Add a circular through-hole of diameter 22 mm at global X=450 mm and Z=300 mm, passing through the door along the Y axis. "
        "Keep the cabinet, door and hinge components separate."
    )
    rb = client.post("/features/plan", json={"prompt": p_enc_b, "mode": "auto", "design_id": "test-enc-b"}).json()
    assert rb["status"] == "ready"
    assert rb["response_source"] == "deterministic"
    fs_b = rb["feature_specification"]
    assert fs_b["output_bodies"] == ["enclosure_cabinet", "enclosure_door", "hinge_1", "hinge_2"]
    assert fs_b["parameters"]["cabinet_width"] == pytest.approx(500.0)
    assert fs_b["parameters"]["cabinet_depth"] == pytest.approx(250.0)
    assert fs_b["parameters"]["cabinet_height"] == pytest.approx(600.0)

    cab_f = next(f for f in fs_b["features"] if f["id"] == "enclosure_cabinet")
    assert cab_f["parameters"]["open_face"] == "front_y"
    door_f = next(f for f in fs_b["features"] if f["id"] == "enclosure_door_blank")
    assert door_f["parameters"]["origin"] == [5.0, 0.0, 5.0]
    lock_f = next(f for f in fs_b["features"] if f["id"] == "enclosure_door")
    assert lock_f["parameters"]["direction"] == "y"
    assert lock_f["parameters"]["center"] == [450.0, 0.0, 300.0]

    # Exact open-front cabinet volume: 500*250*600 - 496*248*596 = 1,687,232.0 mm^3
    ana_b = client.post("/features/analyze", json={"specification": fs_b}).json()
    bodies = {b["body_id"]: b["analytical_volume_mm3"] for b in ana_b["assembly_bodies"]}
    assert bodies["enclosure_cabinet"] == pytest.approx(1687232.0, rel=1e-6)
    assert bodies["enclosure_door"] == pytest.approx(578200.0 - 242.0 * math.pi, rel=1e-6)
    assert bodies["hinge_1"] is None  # unioned barrel+leaves: honest analytical_unavailable (no double count)
    assert ana_b["volume_source"] == "analytical_unavailable"

    # Multi-body enclosure depth modification
    rm = client.post(
        "/features/modify",
        json={
            "specification": fs_b,
            "instruction": "Change enclosure depth to 300 mm",
            "design_id": "test-enc-b",
        },
    ).json()
    assert rm["status"] == "ready"
    assert rm["feature_specification"]["parameters"]["cabinet_depth"] == pytest.approx(300.0)
    ana_m = client.post("/features/analyze", json={"specification": rm["feature_specification"]}).json()
    bodies_m = {b["body_id"]: b["analytical_volume_mm3"] for b in ana_m["assembly_bodies"]}
    assert bodies_m["enclosure_cabinet"] == pytest.approx(500 * 300 * 600 - 496 * 298 * 596, rel=1e-6)

    # ENC_C incomplete (missing hinge dims/positions + lock center)
    p_enc_c = (
        "Create a steel electrical enclosure with external width 420 mm, height 720 mm and depth 300 mm, "
        "uniform wall thickness 3 mm, open front face. Add a separate inset front door of width 408 mm, height 708 mm and thickness 3 mm. "
        "Add three external hinges on the left side and a 25 mm diameter lock hole."
    )
    rc = client.post("/features/plan", json={"prompt": p_enc_c, "mode": "auto"}).json()
    assert rc["status"] == "needs_clarification"
    assert "hinge_barrel_diameter" in rc["missing_parameters"]
    assert "lock_hole_center" in rc["missing_parameters"]

    # ENC_C complete unseen dimensions (5 solids)
    p_enc_c_full = (
        "Create a steel electrical enclosure with external width 420 mm, height 720 mm and depth 300 mm, "
        "uniform wall thickness 3 mm, open front face. Add a separate inset front door of width 408 mm, height 708 mm and thickness 3 mm. "
        "Add three external left hinges with barrel diameter 12 mm, barrel length 40 mm, centered at Z=120 mm, Z=360 mm and Z=600 mm. "
        "Add a 25 mm diameter lock hole centered at (370, 360) along Y."
    )
    rc_ok = client.post("/features/plan", json={"prompt": p_enc_c_full, "mode": "auto"}).json()
    assert rc_ok["status"] == "ready"
    assert rc_ok["feature_specification"]["output_bodies"] == ["enclosure_cabinet", "enclosure_door", "hinge_1", "hinge_2", "hinge_3"]


def test_enclosure_invalid_bounds_and_ollama_schema_registration():
    # Invalid wall & oversized lock hole & overlapping hinges rejected explicitly
    p_bad = (
        "Create a steel electrical enclosure width 100 mm, height 100 mm, depth 100 mm, wall thickness 10 mm, open front. "
        "Add a front door width 90 mm, height 90 mm, thickness 2 mm. "
        "Add two left hinges diameter 10 mm, length 40 mm at Z=30 mm and Z=50 mm. "
        "Add a lock hole diameter 20 mm at (95, 50)."
    )
    spec_bad, _ = FeaturePlannerService().plan_from_text(p_bad)
    assert spec_bad.status == "invalid"
    assert len(spec_bad.validation_errors) >= 2

    # F-006: Ollama schema mappings registered cleanly
    assert isinstance(_strict_ollama_schema(CompactEnclosureSpecification), dict)
    assert isinstance(_strict_ollama_schema(CompactMechanicalSpecification), dict)
