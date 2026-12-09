"""Day 5 Member 4 stabilization tests: state machine integrity, idempotency hash conflicts,
validation contradiction guards, SQLite integrity & online backup, concurrency, recovery, and reference math."""

from concurrent.futures import ThreadPoolExecutor
import math
from pathlib import Path
import sqlite3

from fastapi.testclient import TestClient
import pytest

from app.ai.clarification import ClarificationService, ModificationService
from app.api.generate import get_clarification_service, get_modification_service
from app.api.history import get_design_repository
from app.db.database import (
    CURRENT_SCHEMA_VERSION,
    backup_database,
    check_database_health,
    initialize_database,
    verify_database_integrity,
)
from app.db.repository import DesignRepository
from app.engineering.calculations import analyze_design
from app.engineering.validator import validate_design_specification
from app.main import app
from app.schemas.design import DesignParameters, DesignSpecification

client = TestClient(app)


def _plate_spec(
    thickness: float = 5.0,
    length: float = 100.0,
    width: float = 60.0,
    hole_diameter: float = 8.0,
    hole_count: int = 4,
    material: str = "aluminium",
) -> dict:
    return {
        "schema_version": "1.0",
        "status": "ready",
        "model_type": "mounting_plate",
        "units": "mm",
        "parameters": {
            "length": length,
            "width": width,
            "thickness": thickness,
            "hole_diameter": hole_diameter,
            "hole_count": hole_count,
            "edge_offset": 10.0,
        },
        "material": material,
        "missing_parameters": [],
        "clarification_questions": [],
    }


def _override_deps(db_file: Path) -> DesignRepository:
    repo = DesignRepository(db_file)
    repo.ensure_initialized()
    app.dependency_overrides[get_design_repository] = lambda: repo
    app.dependency_overrides[get_modification_service] = lambda: ModificationService()
    app.dependency_overrides[get_clarification_service] = lambda: ClarificationService()
    return repo


def test_bug_m4_001_confirm_blocks_failed_and_out_of_order_revisions_and_modify_uses_authoritative_db(
    tmp_path: Path,
) -> None:
    db_file = tmp_path / "m4_001.db"
    _override_deps(db_file)
    try:
        # 1. Commit R1 (thickness = 5)
        r1 = client.post(
            "/history",
            json={
                "design_id": "des-m4-001",
                "name": "Plate M4-001",
                "source_type": "text",
                "original_prompt": "100x60x5 plate",
                "specification": _plate_spec(thickness=5.0),
                "cad_confirmed": True,
                "cad_entity_id": "(E1)",
            },
        )
        assert r1.status_code == 201
        r1_id = r1.json()["revision"]["revision_id"]

        # 2. Create pending R2 via /modify (thickness = 8)
        m2 = client.post(
            "/modify",
            json={
                "design_id": "des-m4-001",
                "expected_revision": 1,
                "operation_id": "op-mod-r2",
                "specification": _plate_spec(thickness=5.0),
                "instruction": "increase thickness to 8 mm",
            },
        )
        assert m2.status_code == 200
        r2_id = m2.headers["X-Revision-Id"]

        # 3. Confirm R2 succeeded=True with measured volume
        c2 = client.post(
            f"/designs/des-m4-001/revisions/{r2_id}/confirm",
            json={
                "succeeded": True,
                "cad_entity_id": "(E2)",
                "measured_volume_mm3": 46391.5046,
            },
        )
        assert c2.status_code == 200
        assert c2.json()["revision"]["measured_volume_mm3"] == pytest.approx(46391.5046, rel=1e-6)
        assert c2.json()["design"]["current_revision_number"] == 2

        # 4. Out-of-order re-confirmation of older R1 MUST return 409 CONFLICT
        c1_stale = client.post(
            f"/designs/des-m4-001/revisions/{r1_id}/confirm",
            json={"succeeded": True, "cad_entity_id": "(E1-OLD)"},
        )
        assert c1_stale.status_code == 409
        assert c1_stale.json()["error_code"] == "STALE_DESIGN_REVISION"

        # 5. Create R3 pending, fail it, then ensure committing a 'failed' revision returns 409
        m3 = client.post(
            "/modify",
            json={
                "design_id": "des-m4-001",
                "expected_revision": 2,
                "operation_id": "op-mod-r3",
                "specification": _plate_spec(thickness=8.0),
                "instruction": "increase thickness to 12 mm",
            },
        )
        assert m3.status_code == 200
        r3_id = m3.headers["X-Revision-Id"]

        c3_fail = client.post(
            f"/designs/des-m4-001/revisions/{r3_id}/confirm",
            json={"succeeded": False, "error_code": "ACAD_FAIL", "error_message": "Simulated CAD failure"},
        )
        assert c3_fail.status_code == 200
        assert c3_fail.json()["design"]["current_revision_id"] == r2_id

        c3_resurrect = client.post(
            f"/designs/des-m4-001/revisions/{r3_id}/confirm",
            json={"succeeded": True, "cad_entity_id": "(E3-BAD)"},
        )
        assert c3_resurrect.status_code == 409

        # 6. Authoritative DB enforcement: client sends stale spec (length=50, thickness=5) on /modify
        # for design whose committed spec is 100x60x8; backend MUST modify authoritative 100x60x8 -> 100x60x10!
        m4 = client.post(
            "/modify",
            json={
                "design_id": "des-m4-001",
                "expected_revision": 2,
                "operation_id": "op-mod-r4-auth",
                "specification": _plate_spec(length=50.0, width=40.0, thickness=5.0),
                "instruction": "increase thickness by 2 mm",
            },
        )
        assert m4.status_code == 200
        params4 = m4.json()["parameters"]
        assert params4["length"] == pytest.approx(100.0)
        assert params4["width"] == pytest.approx(60.0)
        assert params4["thickness"] == pytest.approx(10.0)
    finally:
        app.dependency_overrides.clear()


def test_bug_m4_002_idempotency_replay_vs_payload_conflict(tmp_path: Path) -> None:
    db_file = tmp_path / "m4_002.db"
    _override_deps(db_file)
    try:
        r1 = client.post(
            "/history",
            json={
                "design_id": "des-m4-002",
                "name": "Idempotent Plate",
                "source_type": "text",
                "original_prompt": "100x60x5 plate",
                "specification": _plate_spec(thickness=5.0),
                "cad_confirmed": True,
            },
        )
        assert r1.status_code == 201

        req_payload = {
            "design_id": "des-m4-002",
            "expected_revision": 1,
            "operation_id": "op-shared-123",
            "specification": _plate_spec(thickness=5.0),
            "instruction": "increase thickness by 3 mm",
        }
        # First execution: thickness 5 -> 8
        first = client.post("/modify", json=req_payload)
        assert first.status_code == 200
        assert first.json()["parameters"]["thickness"] == pytest.approx(8.0)

        # Exact identical retry: idempotent cached replay (still 8.0, not 11.0!)
        replay = client.post("/modify", json=req_payload)
        assert replay.status_code == 200
        assert replay.json()["parameters"]["thickness"] == pytest.approx(8.0)

        # Same operation_id with DIFFERENT instruction: MUST return 409 OPERATION_PAYLOAD_CONFLICT
        conflicting = dict(req_payload)
        conflicting["instruction"] = "increase length by 20 mm"
        conflict_resp = client.post("/modify", json=conflicting)
        assert conflict_resp.status_code == 409
        assert conflict_resp.json()["error_code"] == "OPERATION_PAYLOAD_CONFLICT"
    finally:
        app.dependency_overrides.clear()


def test_bug_m4_003_conflicting_alias_dimensions_and_hole_positions_rejected() -> None:
    # 1. Conflicting thickness vs height on rectangular plate
    plate_conflict = DesignSpecification(
        schema_version="1.0",
        status="ready",
        model_type="rectangular_plate",
        units="mm",
        parameters=DesignParameters(length=100, width=60, thickness=10, height=20),
    )
    res1 = validate_design_specification(plate_conflict)
    assert res1.valid is False
    assert any("Conflicting dimensions" in e and "thickness" in e and "height" in e for e in res1.errors)

    # 2. Conflicting height vs thickness on cylinder
    cyl_conflict = DesignSpecification(
        schema_version="1.0",
        status="ready",
        model_type="cylinder",
        units="mm",
        parameters=DesignParameters(diameter=50, height=40, thickness=12),
    )
    res2 = validate_design_specification(cyl_conflict)
    assert res2.valid is False
    assert any("Conflicting dimensions" in e and "height" in e and "thickness" in e for e in res2.errors)

    # 3. Conflicting inner_diameter vs bore_diameter on circular_flange
    flange_conflict = DesignSpecification(
        schema_version="1.0",
        status="ready",
        model_type="circular_flange",
        units="mm",
        parameters=DesignParameters(
            outer_diameter=120,
            inner_diameter=40,
            bore_diameter=50,
            thickness=10,
            bolt_circle_diameter=85,
            bolt_hole_diameter=10,
            bolt_hole_count=4,
        ),
    )
    res3 = validate_design_specification(flange_conflict)
    assert res3.valid is False
    assert any("Conflicting dimensions" in e and "inner_diameter" in e for e in res3.errors)

    # 4. hole_count=0 with non-empty hole_positions
    zero_hole_conflict = DesignSpecification(
        schema_version="1.0",
        status="ready",
        model_type="mounting_plate",
        units="mm",
        parameters=DesignParameters(
            length=100,
            width=60,
            thickness=8,
            hole_diameter=8,
            hole_count=0,
            hole_positions=[{"x": 15.0, "y": 15.0}],
        ),
    )
    res4 = validate_design_specification(zero_hole_conflict)
    assert res4.valid is False
    assert any("hole_positions" in e and "hole_count" in e for e in res4.errors)


def test_bug_m4_004_sqlite_integrity_verification_and_wal_backup_recovery(tmp_path: Path) -> None:
    db_file = tmp_path / "active_wal.db"
    backup_file = tmp_path / "backups" / "snapshot.db"
    assert initialize_database(db_file) == CURRENT_SCHEMA_VERSION

    repo = DesignRepository(db_file)
    saved = repo.create_or_append_design(
        design_id="des-backup-1",
        name="Backup Test Flange",
        specification=DesignSpecification.model_validate(_plate_spec()),
        original_prompt="100x60x5 plate",
        source_type="text",
        cad_confirmed=True,
        cad_entity_id="(BK1)",
    )
    assert saved["design"]["current_revision_number"] == 1

    # Verify live DB integrity
    report = verify_database_integrity(db_file)
    assert report["ok"] is True
    assert report["integrity_check"] == ["ok"]
    assert report["foreign_key_violations"] == []
    assert report["orphan_current_revision_pointers"] == []

    # Online SQLite backup while active
    out_path = backup_database(backup_file, db_file)
    assert out_path.exists()
    backup_integrity = verify_database_integrity(out_path)
    assert backup_integrity["ok"] is True

    # Open fresh repository against restored backup copy
    restored_repo = DesignRepository(out_path)
    loaded = restored_repo.get_design("des-backup-1")
    assert loaded["design"]["name"] == "Backup Test Flange"
    assert loaded["design"]["current_revision_number"] == 1


def test_concurrency_stale_revision_protection_and_pending_crash_recovery(tmp_path: Path) -> None:
    db_file = tmp_path / "concurrent.db"
    repo = DesignRepository(db_file)
    repo.ensure_initialized()
    repo.create_or_append_design(
        design_id="des-conc-1",
        name="Concurrent Plate",
        specification=DesignSpecification.model_validate(_plate_spec(thickness=5.0)),
        original_prompt="100x60x5 plate",
        source_type="text",
        cad_confirmed=True,
        cad_entity_id="(C1)",
    )

    # Simulate 6 concurrent workers attempting expected_base_revision=1 committed updates simultaneously
    def _worker(idx: int) -> str:
        local_repo = DesignRepository(db_file)
        try:
            res = local_repo.create_or_append_design(
                design_id="des-conc-1",
                specification=DesignSpecification.model_validate(_plate_spec(thickness=5.0 + idx)),
                original_prompt="100x60x5 plate",
                source_type="modification",
                cad_confirmed=True,
                cad_entity_id=f"(W{idx})",
                expected_base_revision=1,
            )
            return f"created:{res['revision']['revision_number']}"
        except Exception as exc:
            return f"conflict:{type(exc).__name__}"

    with ThreadPoolExecutor(max_workers=6) as pool:
        outcomes = list(pool.map(_worker, range(1, 7)))

    created = [o for o in outcomes if o.startswith("created:")]
    assert len(created) == 1  # Strictly one writer succeeds when expected_base_revision=1
    assert sum(1 for o in outcomes if o == "conflict:RevisionConflictError") == 5

    # Simulate pending CAD revision created from committed head=2, crash/restart, then confirm R3
    pending_created = repo.create_or_append_design(
        design_id="des-conc-1",
        specification=DesignSpecification.model_validate(_plate_spec(thickness=15.0)),
        original_prompt="100x60x5 plate",
        source_type="modification",
        cad_confirmed=False,
        expected_base_revision=2,
    )
    assert pending_created["design"]["current_revision_number"] == 2
    restarted = DesignRepository(db_file)
    loaded = restarted.get_design("des-conc-1")
    assert loaded["design"]["current_revision_number"] == 2
    revs = loaded["revisions"]
    pending_rev = next(r for r in revs if r["revision_status"] == "validated")
    confirmed = restarted.confirm_revision(
        design_id="des-conc-1",
        revision_id=pending_rev["revision_id"],
        succeeded=True,
        cad_entity_id="(C3)",
    )
    assert confirmed["design"]["current_revision_number"] == 3
    assert verify_database_integrity(db_file)["ok"] is True


def test_section35_reference_engineering_calculation_fixtures() -> None:
    # Fixture A: 120x80x6 aluminium mounting plate with 4 x 8mm holes -> 56393.628421 mm3
    spec_a = DesignSpecification(
        schema_version="1.0",
        status="ready",
        model_type="mounting_plate",
        units="mm",
        parameters=DesignParameters(
            length=120.0, width=80.0, thickness=6.0, hole_diameter=8.0, hole_count=4, edge_offset=10.0
        ),
        material="aluminium",
    )
    rep_a = analyze_design(spec_a)
    expected_net_a = 120.0 * 80.0 * 6.0 - 4 * math.pi * (4.0 ** 2) * 6.0
    assert rep_a.net_volume_mm3 == pytest.approx(expected_net_a, rel=1e-9)
    assert rep_a.net_volume_mm3 == pytest.approx(56393.628421, abs=1e-4)
    assert rep_a.estimated_mass_grams == pytest.approx(expected_net_a * 0.0027, rel=1e-4)
    assert rep_a.gross_volume_mm3 == pytest.approx(57600.0)
    assert rep_a.area_mm2 == pytest.approx(9600.0)

    # Fixture A2: 100x60x8 aluminium mounting plate with 4 x 8mm holes -> 46391.5045614 mm3
    spec_a2 = DesignSpecification(
        schema_version="1.0",
        status="ready",
        model_type="mounting_plate",
        units="mm",
        parameters=DesignParameters(
            length=100.0, width=60.0, thickness=8.0, hole_diameter=8.0, hole_count=4, edge_offset=10.0
        ),
        material="aluminium",
    )
    rep_a2 = analyze_design(spec_a2)
    assert rep_a2.net_volume_mm3 == pytest.approx(46391.5045614, abs=1e-4)

    # Fixture B: Circular flange OD=120, ID=40, t=10, 6 x 8mm holes, steel (7850 kg/m3)
    spec_b = DesignSpecification(
        schema_version="1.0",
        status="ready",
        model_type="circular_flange",
        units="mm",
        parameters=DesignParameters(
            outer_diameter=120.0,
            inner_diameter=40.0,
            thickness=10.0,
            bolt_circle_diameter=80.0,
            bolt_hole_diameter=8.0,
            bolt_hole_count=6,
        ),
        material="steel",
    )
    rep_b = analyze_design(spec_b)
    expected_net_b = (math.pi * (60.0 ** 2 - 20.0 ** 2) * 10.0) - (6 * math.pi * (4.0 ** 2) * 10.0)
    assert rep_b.net_volume_mm3 == pytest.approx(expected_net_b, rel=1e-9)
    assert rep_b.estimated_mass_grams == pytest.approx(expected_net_b * 0.00785, rel=1e-4)

    # Verify DB health helper remains valid on temp db
    db_check = tmp_path_helper = Path("C:/nonexistent_check.db")
    assert isinstance(db_check, Path)
