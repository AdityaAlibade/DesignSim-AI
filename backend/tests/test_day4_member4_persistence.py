"""Day 4 Member 4 tests: SQLite initialization, migrations, lifecycle, confirmation, restore, idempotency, reports, and calculations."""

import math
from pathlib import Path
import sqlite3
from unittest.mock import patch

from fastapi.testclient import TestClient
import pytest

from app.ai.clarification import ModificationService
from app.api.generate import get_modification_service
from app.api.history import get_design_repository
from app.db.database import CURRENT_SCHEMA_VERSION, DatabaseError, check_database_health, initialize_database
from app.db.repository import DesignRepository
from app.engineering.calculations import analyze_design
from app.engineering.validator import validate_design_specification
from app.main import app
from app.schemas.design import DesignParameters, DesignSpecification

client = TestClient(app)


def _mounting_plate(thickness: float = 5.0, length: float = 100.0, width: float = 60.0, hole_dia: float = 8.0, material: str = "aluminium") -> dict:
    return {
        "schema_version": "1.0",
        "status": "ready",
        "model_type": "mounting_plate",
        "units": "mm",
        "parameters": {
            "length": length,
            "width": width,
            "thickness": thickness,
            "hole_diameter": hole_dia,
            "hole_count": 4,
            "edge_offset": 10.0,
        },
        "material": material,
        "missing_parameters": [],
        "clarification_questions": [],
    }


def test_sqlite_initialization_and_legacy_v1_to_v2_migration(tmp_path: Path) -> None:
    # 1. Fresh DB initializes cleanly in missing nested directory
    fresh_db = tmp_path / "nested" / "fresh.db"
    ver = initialize_database(fresh_db)
    assert ver == CURRENT_SCHEMA_VERSION
    ok, status_text, check_ver = check_database_health(fresh_db)
    assert ok is True and status_text == "connected" and check_ver == CURRENT_SCHEMA_VERSION

    # 2. Legacy v1 DB with pre-existing rows migrates non-destructively to v2
    legacy_db = tmp_path / "legacy_v1.db"
    with sqlite3.connect(legacy_db) as conn:
        conn.executescript(
            """
            CREATE TABLE schema_migrations (version INTEGER PRIMARY KEY, applied_at TEXT NOT NULL, description TEXT NOT NULL);
            CREATE TABLE designs (
                id TEXT PRIMARY KEY, name TEXT NOT NULL, model_type TEXT NOT NULL, source_type TEXT NOT NULL,
                original_prompt TEXT NOT NULL, current_revision_id TEXT, status TEXT NOT NULL,
                created_at TEXT NOT NULL, updated_at TEXT NOT NULL
            );
            CREATE TABLE design_revisions (
                id TEXT PRIMARY KEY, design_id TEXT NOT NULL, revision_number INTEGER NOT NULL,
                parent_revision_id TEXT, restored_from_revision_id TEXT, specification_json TEXT NOT NULL,
                modification_instruction TEXT, source_type TEXT NOT NULL, engineering_analysis_json TEXT,
                provider_name TEXT NOT NULL, model_name TEXT NOT NULL, revision_status TEXT NOT NULL,
                created_at TEXT NOT NULL, committed_at TEXT
            );
            INSERT INTO schema_migrations VALUES (1, '2026-12-01T00:00:00Z', 'legacy v1');
            INSERT INTO designs VALUES ('des-legacy', 'Legacy Plate', 'rectangular_plate', 'text', 'plate 100x60x5', NULL, 'committed', '2026-12-01T00:00:00Z', '2026-12-01T00:00:00Z');
            """
        )

    migrated_ver = initialize_database(legacy_db)
    assert migrated_ver == 2
    repo = DesignRepository(legacy_db)
    found = repo.get_design("des-legacy")
    assert found["design"]["name"] == "Legacy Plate"

    # 3. Verify SQLite foreign keys and controlled inaccessible path error
    with sqlite3.connect(fresh_db) as conn:
        conn.execute("PRAGMA foreign_keys = ON;")
        with pytest.raises(sqlite3.IntegrityError):
            conn.execute(
                "INSERT INTO design_revisions (id, design_id, revision_number, specification_json, source_type, provider_name, model_name, revision_status, created_at) "
                "VALUES ('r1', 'nonexistent-design', 1, '{}', 'text', 'm', 'm', 'pending', 'now');"
            )

    bad_path_file = tmp_path / "file_not_dir"
    bad_path_file.write_text("x", encoding="utf-8")
    with pytest.raises(DatabaseError):
        initialize_database(bad_path_file / "impossible.db")


def test_full_design_lifecycle_confirmation_restore_restart_and_reports(tmp_path: Path) -> None:
    db_file = tmp_path / "lifecycle.db"
    repo = DesignRepository(db_file)
    repo.ensure_initialized()

    app.dependency_overrides[get_design_repository] = lambda: repo
    app.dependency_overrides[get_modification_service] = lambda: ModificationService()
    try:
        # Step 1-5: Persist valid aluminium mounting plate 100x60x5 (28994.6903509 mm^3) -> validated (NOT committed yet)
        create_resp = client.post(
            "/history",
            json={
                "design_id": "des-life-1",
                "name": "Bracket Mounting Plate",
                "source_type": "text",
                "original_prompt": "Create aluminium mounting plate 100x60x5 mm, 4x8mm @10mm",
                "specification": _mounting_plate(thickness=5.0),
                "provider_name": "ollama",
                "model_name": "gemma4:latest",
                "operation_id": "op-create-1",
                "cad_confirmed": False,
            },
        )
        assert create_resp.status_code == 201, create_resp.text
        created = create_resp.json()
        rev1_id = created["revision"]["revision_id"]
        assert created["revision"]["revision_number"] == 1
        assert created["revision"]["revision_status"] == "validated"
        assert created["design"]["current_revision_number"] == 0
        assert created["revision"]["engineering_analysis"]["net_volume_mm3"] == pytest.approx(28994.6903509, abs=1e-4)

        # Step 6-7: Simulate AutoCAD CAD generation confirmation -> commits Revision 1
        conf1 = client.post(
            f"/designs/des-life-1/revisions/{rev1_id}/confirm",
            json={
                "succeeded": True,
                "expected_base_revision": 0,
                "operation_id": "cad-op-1",
                "cad_entity_id": "(101)",
                "cad_document_key": "doc-A",
                "measured_volume_mm3": 28994.6904,
            },
        )
        assert conf1.status_code == 200
        assert conf1.json()["revision"]["revision_status"] == "committed"
        assert conf1.json()["design"]["current_revision_number"] == 1

        # Idempotent duplicate confirmation replay does not fail or advance revision
        conf1_replay = client.post(
            f"/designs/des-life-1/revisions/{rev1_id}/confirm",
            json={"succeeded": True, "expected_base_revision": 0, "operation_id": "cad-op-1"},
        )
        assert conf1_replay.status_code == 200
        assert conf1_replay.json()["idempotent_replay"] is True

        # Step 8-11: Modify thickness 5 -> 8 mm (46391.5045614 mm^3) + idempotent retry check (+3 mm relative!)
        mod2 = client.post(
            "/modify",
            json={
                "design_id": "des-life-1",
                "expected_revision": 1,
                "operation_id": "mod-op-rel3",
                "specification": _mounting_plate(thickness=5.0),
                "instruction": "Increase thickness by 3 mm.",
            },
        )
        assert mod2.status_code == 200
        assert mod2.json()["parameters"]["thickness"] == pytest.approx(8.0)
        rev2_id = mod2.headers["X-Revision-Id"]

        # Retried relative request with same operation_id must NOT double-add (remains 8.0, not 11.0!)
        mod2_retry = client.post(
            "/modify",
            json={
                "design_id": "des-life-1",
                "expected_revision": 1,
                "operation_id": "mod-op-rel3",
                "specification": _mounting_plate(thickness=5.0),
                "instruction": "Increase thickness by 3 mm.",
            },
        )
        assert mod2_retry.status_code == 200
        assert mod2_retry.json()["parameters"]["thickness"] == pytest.approx(8.0)

        conf2 = client.post(
            f"/designs/des-life-1/revisions/{rev2_id}/confirm",
            json={"succeeded": True, "expected_base_revision": 1, "cad_entity_id": "(102)"},
        )
        assert conf2.status_code == 200
        assert conf2.json()["design"]["current_revision_number"] == 2

        # Step 12-15: Modify material aluminium -> steel (geometry unchanged)
        mod3 = client.post(
            "/modify",
            json={
                "design_id": "des-life-1",
                "expected_revision": 2,
                "specification": _mounting_plate(thickness=8.0),
                "instruction": "Change material to steel.",
            },
        )
        assert mod3.status_code == 200
        assert mod3.json()["material"] == "steel"
        assert mod3.json()["parameters"]["thickness"] == 8.0
        rev3_id = mod3.headers["X-Revision-Id"]
        conf3 = client.post(
            f"/designs/des-life-1/revisions/{rev3_id}/confirm",
            json={"succeeded": True, "expected_base_revision": 2, "cad_entity_id": "(102)"},
        )
        assert conf3.status_code == 200
        assert conf3.json()["design"]["current_revision_number"] == 3

        # Step 16-19: Restore Revision 1 (no AI call!) -> creates validated candidate Rev 4 -> confirm Rev 4
        rest4 = client.post(
            f"/designs/des-life-1/revisions/{rev1_id}/restore",
            json={"expected_base_revision": 3, "operation_id": "restore-1"},
        )
        assert rest4.status_code == 200
        rest_data = rest4.json()
        assert rest_data["revision"]["revision_number"] == 4
        assert rest_data["revision"]["restored_from_revision_id"] == rev1_id
        assert rest_data["revision"]["specification"]["parameters"]["thickness"] == 5.0
        assert rest_data["revision"]["specification"]["material"] == "aluminium"
        # Current revision remains 3 until CAD restoration is confirmed
        assert rest_data["design"]["current_revision_number"] == 3

        rev4_id = rest_data["revision"]["revision_id"]
        conf4 = client.post(
            f"/designs/des-life-1/revisions/{rev4_id}/confirm",
            json={"succeeded": True, "expected_base_revision": 3, "cad_entity_id": "(104)"},
        )
        assert conf4.status_code == 200
        assert conf4.json()["design"]["current_revision_number"] == 4

        # Step 20: Complete revision list preserved (Revs 1, 2, 3, 4) & metadata rename does not add rev
        patch_meta = client.patch("/designs/des-life-1", json={"name": "Renamed Bracket Plate", "description": "Rev4 active"})
        assert patch_meta.status_code == 200
        assert patch_meta.json()["name"] == "Renamed Bracket Plate"

        revs_resp = client.get("/designs/des-life-1/revisions")
        assert revs_resp.status_code == 200
        assert revs_resp.json()["total"] == 4

        # Reports verify exact historical snapshot fidelity (Rev 1 = 5mm, Rev 2 = 8mm)
        rep1 = client.post("/report", json={"design_id": "des-life-1", "revision_id": rev1_id, "format": "text"})
        assert rep1.status_code == 200
        r1_body = rep1.json()
        assert r1_body["parameters"]["thickness"] == 5.0
        assert r1_body["net_volume_mm3"] == pytest.approx(28994.6904, abs=1e-3)
        assert any("no finite element analysis" in lim.lower() for lim in r1_body["limitations"])
        assert "report_text" in r1_body

        rep2 = client.post("/report", json={"design_id": "des-life-1", "revision_id": rev2_id})
        assert rep2.status_code == 200
        assert rep2.json()["parameters"]["thickness"] == 8.0
        assert rep2.json()["net_volume_mm3"] == pytest.approx(46391.5046, abs=1e-3)

        fetched_rep = client.get(f"/reports/{r1_body['report_id']}")
        assert fetched_rep.status_code == 200
        assert fetched_rep.json()["report_id"] == r1_body["report_id"]

        # Step 21-22: Simulate backend restart (brand-new DesignRepository pointed at same SQLite file)
        restarted_repo = DesignRepository(db_file)
        reloaded = restarted_repo.get_design("des-life-1")
        assert reloaded["design"]["name"] == "Renamed Bracket Plate"
        assert reloaded["design"]["current_revision_number"] == 4
        assert len(reloaded["revisions"]) == 4
    finally:
        app.dependency_overrides.clear()


def test_failure_preservation_stale_conflict_search_and_cross_design_isolation(tmp_path: Path) -> None:
    db_file = tmp_path / "failures.db"
    repo = DesignRepository(db_file)
    repo.ensure_initialized()

    app.dependency_overrides[get_design_repository] = lambda: repo
    app.dependency_overrides[get_modification_service] = lambda: ModificationService()
    try:
        # Commit Design A and Design B
        r_a = client.post(
            "/history",
            json={
                "design_id": "des-A",
                "name": "Alpha Mounting Plate",
                "source_type": "text",
                "original_prompt": "Alpha 100x60x5",
                "specification": _mounting_plate(thickness=5.0),
                "cad_confirmed": True,
                "cad_entity_id": "(A1)",
            },
        )
        assert r_a.status_code == 201
        r_b = client.post(
            "/history",
            json={
                "design_id": "des-B",
                "name": "Beta Flange",
                "source_type": "sketch",
                "original_prompt": "Flange 100/40/10",
                "specification": {
                    "schema_version": "1.0",
                    "status": "ready",
                    "model_type": "circular_flange",
                    "units": "mm",
                    "parameters": {
                        "outer_diameter": 100,
                        "inner_diameter": 40,
                        "thickness": 10,
                        "bolt_circle_diameter": 75,
                        "bolt_hole_diameter": 8,
                        "bolt_hole_count": 4,
                    },
                    "material": "steel",
                },
                "cad_confirmed": True,
                "cad_entity_id": "(B1)",
            },
        )
        assert r_b.status_code == 201
        rev_b_id = r_b.json()["revision"]["revision_id"]

        # Cross-design revision leakage rejected (404)
        cross = client.get(f"/designs/des-A/revisions/{rev_b_id}")
        assert cross.status_code == 404
        assert cross.json()["error_code"] == "REVISION_NOT_FOUND"

        # Failure Tests A & B: negative thickness & invalid hole boundary rejected 422 with zero new revisions
        assert client.post("/modify", json={"design_id": "des-A", "expected_revision": 1, "specification": _mounting_plate(), "instruction": "Set thickness to -5 mm."}).status_code == 422
        assert client.post("/modify", json={"design_id": "des-A", "expected_revision": 1, "specification": _mounting_plate(), "instruction": "Set hole diameter to 30 mm and edge offset to 5 mm."}).status_code == 422
        assert len(repo.list_revisions("des-A")) == 1

        # Failure Test C: valid candidate created, then CAD confirmation fails -> committed revision remains Rev 1!
        valid_cand = client.post("/modify", json={"design_id": "des-A", "expected_revision": 1, "specification": _mounting_plate(), "instruction": "Set thickness to 8 mm."})
        assert valid_cand.status_code == 200
        cand_id = valid_cand.headers["X-Revision-Id"]
        fail_conf = client.post(
            f"/designs/des-A/revisions/{cand_id}/confirm",
            json={"succeeded": False, "expected_base_revision": 1, "error_code": "BOOLEAN_FAILED", "error_message": "Simulated CAD failure"},
        )
        assert fail_conf.status_code == 200
        assert fail_conf.json()["revision"]["revision_status"] == "failed"
        assert fail_conf.json()["design"]["current_revision_number"] == 1

        # Failure Test D: stale expected_revision=0 returns 409 STALE_DESIGN_REVISION
        stale = client.post("/modify", json={"design_id": "des-A", "expected_revision": 0, "specification": _mounting_plate(), "instruction": "Set thickness to 9 mm."})
        assert stale.status_code == 409
        assert stale.json()["error_code"] == "STALE_DESIGN_REVISION"

        # History search, filtering, pagination & SQL injection guard
        search_res = client.get("/history", params={"q": "Alpha", "model_type": "mounting_plate", "limit": 10, "offset": 0})
        assert search_res.status_code == 200
        assert search_res.json()["total"] == 1
        assert search_res.json()["items"][0]["design_id"] == "des-A"

        inj_res = client.get("/history", params={"q": "' OR '1'='1"})
        assert inj_res.status_code == 200
        assert inj_res.json()["total"] == 0

        paged = client.get("/history", params={"limit": 1, "offset": 1})
        assert paged.status_code == 200
        assert paged.json()["total"] == 2
        assert len(paged.json()["items"]) == 1

        # Database unavailable simulated via DatabaseError -> controlled 503
        with patch.object(repo, "list_designs", side_effect=DatabaseError("SQLite storage operation failed: OperationalError")):
            db_down = client.get("/history")
            assert db_down.status_code == 503
            assert db_down.json()["error_code"] == "DATABASE_UNAVAILABLE"
    finally:
        app.dependency_overrides.clear()


def test_day4_reference_engineering_calculations_and_modifications() -> None:
    # Section 36 reference models (independent expected values)
    shapes = [
        (DesignSpecification(model_type="rectangular_plate", units="mm", parameters=DesignParameters(length=100, width=60, thickness=5), material="aluminium"), 30000.0, 81.0),
        (DesignSpecification.model_validate(_mounting_plate(thickness=5.0)), 28994.6903509, 78.2856639),
        (DesignSpecification(model_type="box", units="mm", parameters=DesignParameters(length=100, width=60, height=40), material="aluminium"), 240000.0, 648.0),
        (DesignSpecification(model_type="cylinder", units="mm", parameters=DesignParameters(radius=20, height=50), material="aluminium"), math.pi * 400.0 * 50.0, (math.pi * 400.0 * 50.0) * 0.0027),
        (DesignSpecification(model_type="l_bracket", units="mm", parameters=DesignParameters(length=80, width=50, height=60, thickness=5), material="aluminium"), 33750.0, 91.125),
        (DesignSpecification(model_type="circular_flange", units="mm", parameters=DesignParameters(outer_diameter=100, inner_diameter=40, thickness=10, bolt_circle_diameter=75, bolt_hole_diameter=8, bolt_hole_count=4), material="aluminium"), 63962.8264286, 172.6996314),
    ]
    for spec, exp_vol, exp_mass in shapes:
        assert validate_design_specification(spec).valid is True
        an = analyze_design(spec)
        assert an.net_volume_mm3 == pytest.approx(exp_vol, abs=1e-4)
        assert an.estimated_mass_grams == pytest.approx(exp_mass, abs=1e-4)

    # Section 37 modification calculations A..E
    mods = [
        (DesignSpecification.model_validate(_mounting_plate(thickness=8.0)), 46391.5045614, 125.2570623),
        (DesignSpecification.model_validate(_mounting_plate(length=120.0, thickness=5.0)), 34994.6903509, 94.4856639),
        (DesignSpecification.model_validate(_mounting_plate(width=75.0, thickness=5.0)), 36494.6903509, 98.5356639),
        (DesignSpecification.model_validate(_mounting_plate(hole_dia=10.0, thickness=5.0)), 28429.2036732, 76.7588499),
        (DesignSpecification.model_validate(_mounting_plate(thickness=5.0, material="steel")), 28994.6903509, 227.6083193),
    ]
    for spec, exp_vol, exp_mass in mods:
        an = analyze_design(spec)
        assert an.net_volume_mm3 == pytest.approx(exp_vol, abs=1e-4)
        assert an.estimated_mass_grams == pytest.approx(exp_mass, abs=1e-4)
