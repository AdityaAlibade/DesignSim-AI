"""Automated integration tests for Phase 2 AI Planning/Modification, FastAPI `/features/*`, SQLite Revisions & Backward Compatibility."""

import json
import pytest
from fastapi.testclient import TestClient

from app.ai.feature_modifier import FeatureModificationService
from app.ai.feature_planner import FeaturePlannerService, route_representation
from app.api.history import get_design_repository
from app.db.database import initialize_database
from app.db.repository import DesignRepository
from app.main import app


@pytest.fixture()
def isolated_client(tmp_path):
    db_file = tmp_path / "phase2_test.db"
    initialize_database(db_file)
    repo = DesignRepository(db_path=db_file)
    app.dependency_overrides[get_design_repository] = lambda: repo
    with TestClient(app) as client:
        yield client, repo
    app.dependency_overrides.clear()


def test_routing_separates_legacy_from_feature_graph():
    assert route_representation("Create an aluminium plate 100 x 50 x 5 mm.", mode="auto") == "legacy"
    assert route_representation("Create an unthreaded M10 hex nut blank AF 17 mm H 8 mm bore 10 mm.", mode="auto") == "feature_graph"
    assert route_representation("Create a plate 100 x 50 x 5 mm.", mode="feature_graph") == "feature_graph"
    assert route_representation("Create a hex nut AF 17 mm.", mode="legacy") == "legacy"


def test_deterministic_planner_handles_strict_no_assumptions_and_all_new_shapes():
    planner = FeaturePlannerService()

    # Exact Issue 1 regression: 100mm x 5mm + 10mm hole MUST NOT flip width=thickness or assume missing thickness
    issue1, _ = planner.plan_from_text("Create a plate 100mm x 5mm with one 10mm diameter hole through the center.")
    assert issue1.status == "invalid"
    joined = " ".join(issue1.validation_errors).lower()
    assert "thickness is missing" in joined
    assert "10" in joined and "5" in joined

    # Hex nut without dimensions -> needs_clarification (NEVER invent M10 standard sizes silently)
    incomplete_nut, _ = planner.plan_from_text("Make an M10 hex nut.")
    assert incomplete_nut.status == "needs_clarification"
    assert len(incomplete_nut.missing_parameters) >= 2

    # Explicit hex nut blank -> ready feature graph
    nut, _ = planner.plan_from_text("Create an unthreaded M10 hex nut blank across flats 17 mm, thickness 8 mm, bore 10 mm in steel.")
    assert nut.status == "ready"
    assert any(f.type == "polygon_profile" for f in nut.features)

    # Explicit hex bolt blank -> ready with boolean_union
    bolt, _ = planner.plan_from_text("Create an unthreaded hex-head bolt blank across flats 17 mm, head height 7 mm, shaft diameter 10 mm, shaft length 40 mm in steel.")
    assert bolt.status == "ready"
    assert any(f.type == "boolean_union" for f in bolt.features)

    # Washer & hollow enclosure
    washer, _ = planner.plan_from_text("Create a flat steel washer outer diameter 24 mm, inner diameter 12 mm, thickness 2 mm.")
    assert washer.status == "ready"

    enc, _ = planner.plan_from_text("Create an open-top hollow ABS plastic enclosure 140 mm x 100 mm x 50 mm with 4 mm wall thickness.")
    assert enc.status == "ready"
    assert enc.features[0].type == "hollow_box"


def test_features_endpoints_and_sqlite_revision_lifecycle(isolated_client):
    client, _ = isolated_client

    # 1. Plan & auto-persist draft Revision 1 candidate in SQLite via `/features/plan`
    r_plan = client.post(
        "/features/plan",
        json={
            "prompt": "Create a flat steel washer outer diameter 24 mm, inner diameter 12 mm, thickness 2 mm.",
            "mode": "auto",
            "design_id": "doc-phase2-washer-1",
            "operation_id": "op-plan-1",
        },
    )
    assert r_plan.status_code == 200
    body = r_plan.json()
    assert body["representation"] == "feature_graph"
    assert body["schema_version"] == "2.0"
    assert body["status"] == "ready"
    rev_id = body["revision_id"]
    assert rev_id

    # Idempotent replay with same operation_id returns cached 200 without duplicating revision
    r_replay = client.post(
        "/features/plan",
        json={
            "prompt": "Create a flat steel washer outer diameter 24 mm, inner diameter 12 mm, thickness 2 mm.",
            "mode": "auto",
            "design_id": "doc-phase2-washer-1",
            "operation_id": "op-plan-1",
        },
    )
    assert r_replay.status_code == 200
    assert r_replay.json()["revision_id"] == rev_id

    # 2. Confirm CAD generation (commits revision 1 with native measured volume)
    r_conf = client.post(
        f"/designs/doc-phase2-washer-1/revisions/{rev_id}/confirm",
        json={
            "succeeded": True,
            "expected_base_revision": 0,
            "operation_id": "op-conf-1",
            "cad_entity_id": "(10001)",
            "cad_document_key": "doc-phase2",
            "measured_volume_mm3": 678.584,
        },
    )
    assert r_conf.status_code == 200
    assert r_conf.json()["design"]["current_revision_number"] == 1

    # 3. Analyze endpoint honors native measured volume provenance
    r_ana = client.post(
        "/features/analyze",
        json={"specification": body["feature_specification"], "measured_volume_mm3": 678.584},
    )
    assert r_ana.status_code == 200
    assert r_ana.json()["volume_source"] == "native_cad"
    assert r_ana.json()["estimated_mass_grams"] == pytest.approx(5.32688, rel=1e-4)

    # 4. Stale revision conflict rejected cleanly (409) without modifying committed rev 1
    r_stale = client.post(
        "/features/modify",
        json={
            "specification": body["feature_specification"],
            "instruction": "Change plate thickness to 4 mm",
            "design_id": "doc-phase2-washer-1",
            "expected_revision": 0,
            "operation_id": "op-stale-1",
        },
    )
    assert r_stale.status_code == 409

    # 5. Valid contextual modification + confirm -> Rev 2, then zero-AI restore back to Rev 1
    r_mod = client.post(
        "/features/modify",
        json={
            "specification": body["feature_specification"],
            "instruction": "Change hole diameter to 14 mm",
            "design_id": "doc-phase2-washer-1",
            "expected_revision": 1,
            "operation_id": "op-mod-2",
        },
    )
    assert r_mod.status_code == 200
    mod_data = r_mod.json()
    assert mod_data["status"] == "ready"
    rev2_id = mod_data["revision_id"]

    r_conf2 = client.post(
        f"/designs/doc-phase2-washer-1/revisions/{rev2_id}/confirm",
        json={"succeeded": True, "expected_base_revision": 1, "operation_id": "op-conf-2", "cad_entity_id": "(10002)"},
    )
    assert r_conf2.status_code == 200
    assert r_conf2.json()["design"]["current_revision_number"] == 2

    # Restore back to Rev 1 (no AI invocation!)
    r_rest = client.post(
        f"/designs/doc-phase2-washer-1/revisions/{rev_id}/restore",
        json={"expected_base_revision": 2, "operation_id": "op-rest-3"},
    )
    assert r_rest.status_code == 200
    rest_spec = r_rest.json()["revision"]["specification"]
    assert rest_spec["schema_version"] == "2.0"
    assert rest_spec["parameters"]["inner_diameter"] == pytest.approx(12.0)


def test_dependency_safe_feature_removal_and_panel_move(isolated_client):
    client, _ = isolated_client
    r_plan = client.post(
        "/features/plan",
        json={
            "prompt": "Create an electrical control panel 200 x 150 x 4 mm in steel with four 6 mm corner mounting holes offset 10 mm, one 60 x 40 mm display cutout at (30, 55), and 3 ventilation slots 40 x 8 mm.",
            "mode": "feature_graph",
        },
    )
    assert r_plan.status_code == 200
    panel_spec = FeaturePlannerService().plan_from_text(
        "Create an electrical control panel 200 x 150 x 4 mm in steel with four 6 mm corner mounting holes offset 10 mm, one 60 x 40 mm display cutout at (30, 55), and 3 ventilation slots 40 x 8 mm."
    )[0]

    mod = FeatureModificationService()
    # Moving cutout 10 mm upward inside bounds works cleanly
    moved, _ = mod.modify(panel_spec, "Move the display cutout 10 mm upward")
    assert moved.status == "ready"
    cut_feat = next(f for f in moved.features if f.type == "rectangular_cutout")
    assert cut_feat.parameters["origin"][1] == pytest.approx(65.0)

    # Trying to remove root profile/base body while holes/cutouts depend on it is REJECTED cleanly
    blocked, errs = mod.modify(panel_spec, "remove feature panel_base")
    assert blocked.status == "invalid"
    assert any("depend" in e.lower() for e in errs)


def test_legacy_v1_generate_endpoint_remains_unchanged(isolated_client):
    client, _ = isolated_client
    r = client.post(
        "/validate",
        json={
            "schema_version": "1.0",
            "status": "ready",
            "model_type": "rectangular_plate",
            "units": "mm",
            "material": "aluminium",
            "parameters": {"length": 100.0, "width": 50.0, "thickness": 5.0},
        },
    )
    assert r.status_code == 200
    assert r.json()["valid"] is True
    assert r.json()["specification"]["schema_version"] == "1.0"
