"""Day 6 Member 4 verification tests: optimization equivalence, sync recovery, 5-step R1->R5 lifecycle, math & security."""

import math
from pathlib import Path
import sqlite3
from unittest.mock import patch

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
    invalidate_database_cache,
    verify_database_integrity,
)
from app.db.repository import DesignRepository
from app.engineering.calculations import analyze_design
from app.engineering.materials import MATERIAL_CATALOG, get_material_density
from app.engineering.validator import validate_design_specification
from app.main import app
from app.schemas.design import DesignParameters, DesignSpecification

client = TestClient(app)


def _plate_spec(
    *,
    length: float = 100.0,
    width: float = 60.0,
    thickness: float = 5.0,
    hole_diameter: float = 8.0,
    hole_count: int = 4,
    edge_offset: float | None = 10.0,
    hole_positions: list[dict[str, float]] | None = None,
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
            "edge_offset": edge_offset,
            "hole_positions": hole_positions,
        },
        "material": material,
        "missing_parameters": [],
        "clarification_questions": [],
    }


def test_day6_full_r1_to_r5_restoration_and_historical_report_accuracy(tmp_path: Path) -> None:
    db_file = tmp_path / "r1_to_r5.db"
    repo = DesignRepository(db_file)
    repo.ensure_initialized()
    app.dependency_overrides[get_design_repository] = lambda: repo
    app.dependency_overrides[get_modification_service] = lambda: ModificationService()
    try:
        # R1: 100x60x5, 4x8mm @10mm aluminium -> 28994.6903509 mm3, 78.2856639474 g
        c1 = client.post(
            "/history",
            json={
                "design_id": "des-d6-seq",
                "name": "Sequence Plate",
                "source_type": "text",
                "original_prompt": "Create aluminium mounting plate 100x60x5, 4x8mm @10",
                "specification": _plate_spec(),
                "cad_confirmed": True,
                "cad_entity_id": "(R1)",
            },
        )
        assert c1.status_code == 201
        r1_id = c1.json()["revision"]["revision_id"]
        assert c1.json()["revision"]["engineering_analysis"]["net_volume_mm3"] == pytest.approx(28994.690351, abs=1e-4)
        assert c1.json()["revision"]["engineering_analysis"]["estimated_mass_grams"] == pytest.approx(78.285664, abs=1e-4)

        # R2: thickness 5 -> 8 mm -> 46391.5045614 mm3, 125.2570623 g
        m2 = client.post(
            "/modify",
            json={
                "design_id": "des-d6-seq",
                "expected_revision": 1,
                "operation_id": "seq-op-2",
                "specification": _plate_spec(),
                "instruction": "Change thickness to 8 mm.",
            },
        )
        assert m2.status_code == 200
        r2_id = m2.headers["X-Revision-Id"]
        conf2 = client.post(
            f"/designs/des-d6-seq/revisions/{r2_id}/confirm",
            json={"succeeded": True, "expected_base_revision": 1, "operation_id": "seq-op-2", "cad_entity_id": "(R2)"},
        )
        assert conf2.status_code == 200
        assert conf2.json()["revision"]["engineering_analysis"]["net_volume_mm3"] == pytest.approx(46391.5045614, abs=1e-4)
        assert conf2.json()["revision"]["engineering_analysis"]["estimated_mass_grams"] == pytest.approx(125.2570623, abs=1e-4)

        # R3: Increase length by 20 mm -> 120x60x8 mm -> 55991.5045614 mm3, 151.1770623 g
        m3 = client.post(
            "/modify",
            json={
                "design_id": "des-d6-seq",
                "expected_revision": 2,
                "operation_id": "seq-op-3",
                "specification": _plate_spec(thickness=8.0),
                "instruction": "Increase length by 20 mm.",
            },
        )
        assert m3.status_code == 200
        r3_id = m3.headers["X-Revision-Id"]
        conf3 = client.post(
            f"/designs/des-d6-seq/revisions/{r3_id}/confirm",
            json={"succeeded": True, "expected_base_revision": 2, "operation_id": "seq-op-3", "cad_entity_id": "(R3)"},
        )
        assert conf3.status_code == 200
        assert conf3.json()["revision"]["engineering_analysis"]["net_volume_mm3"] == pytest.approx(55991.5045614, abs=1e-4)
        assert conf3.json()["revision"]["engineering_analysis"]["estimated_mass_grams"] == pytest.approx(151.1770623, abs=1e-4)

        # R4: Change material aluminium -> steel -> 55991.5045614 mm3, 439.5333108 g
        m4 = client.post(
            "/modify",
            json={
                "design_id": "des-d6-seq",
                "expected_revision": 3,
                "operation_id": "seq-op-4",
                "specification": _plate_spec(length=120.0, thickness=8.0),
                "instruction": "Change material to steel.",
            },
        )
        assert m4.status_code == 200
        r4_id = m4.headers["X-Revision-Id"]
        conf4 = client.post(
            f"/designs/des-d6-seq/revisions/{r4_id}/confirm",
            json={"succeeded": True, "expected_base_revision": 3, "operation_id": "seq-op-4", "cad_entity_id": "(R4)"},
        )
        assert conf4.status_code == 200
        assert conf4.json()["revision"]["engineering_analysis"]["net_volume_mm3"] == pytest.approx(55991.5045614, abs=1e-4)
        assert conf4.json()["revision"]["engineering_analysis"]["estimated_mass_grams"] == pytest.approx(439.5333108, abs=1e-4)

        # R5: Zero-AI Restore R1 -> preserves R1..R4 & creates R5 restoring exact R1 specs
        rest5 = client.post(
            f"/designs/des-d6-seq/revisions/{r1_id}/restore",
            json={"expected_base_revision": 4, "operation_id": "seq-op-5"},
        )
        assert rest5.status_code == 200
        r5_id = rest5.json()["revision"]["revision_id"]
        assert rest5.json()["revision"]["revision_number"] == 5
        assert rest5.json()["revision"]["restored_from_revision_id"] == r1_id
        assert rest5.json()["design"]["current_revision_number"] == 4
        conf5 = client.post(
            f"/designs/des-d6-seq/revisions/{r5_id}/confirm",
            json={"succeeded": True, "expected_base_revision": 4, "operation_id": "seq-op-5", "cad_entity_id": "(R5)"},
        )
        assert conf5.status_code == 200
        assert conf5.json()["design"]["current_revision_number"] == 5
        assert conf5.json()["revision"]["engineering_analysis"]["net_volume_mm3"] == pytest.approx(28994.690351, abs=1e-4)

        # Historical engineering report accuracy for R1 vs R4 remains intact after R5 restoration
        rep_r1 = client.post("/report", json={"design_id": "des-d6-seq", "revision_id": r1_id}).json()
        rep_r4 = client.post("/report", json={"design_id": "des-d6-seq", "revision_id": r4_id}).json()
        assert rep_r1["parameters"]["thickness"] == 5.0
        assert rep_r1["material"] == "aluminium"
        assert rep_r1["net_volume_mm3"] == pytest.approx(28994.690351, abs=1e-4)
        assert rep_r1["estimated_mass_grams"] == pytest.approx(78.285664, abs=1e-4)

        assert rep_r4["parameters"]["length"] == 120.0
        assert rep_r4["parameters"]["thickness"] == 8.0
        assert rep_r4["material"] == "steel"
        assert rep_r4["net_volume_mm3"] == pytest.approx(55991.5045614, abs=1e-4)
        assert rep_r4["estimated_mass_grams"] == pytest.approx(439.5333108, abs=1e-4)
    finally:
        app.dependency_overrides.clear()


def test_day6_db_init_cache_invalidation_join_query_and_health_degraded(tmp_path: Path) -> None:
    db_file = tmp_path / "cache_test.db"
    assert initialize_database(db_file) == CURRENT_SCHEMA_VERSION
    repo = DesignRepository(db_file)
    repo.create_or_append_design(
        design_id="des-join-1",
        name="Join One",
        specification=DesignSpecification.model_validate(_plate_spec()),
        original_prompt="100x60x5 plate",
        cad_confirmed=True,
    )
    repo.create_or_append_design(
        design_id="des-join-2",
        name="Pending Only Two",
        specification=DesignSpecification.model_validate(_plate_spec(thickness=8.0)),
        original_prompt="100x60x8 plate",
        cad_confirmed=False,
    )
    listed = repo.list_designs(limit=10)
    assert listed["total"] == 2
    by_id = {item["design_id"]: item for item in listed["items"]}
    assert "28994.6904" in (by_id["des-join-1"]["engineering_summary"] or "")
    assert "46391.5046" in (by_id["des-join-2"]["engineering_summary"] or "")

    # Delete and recreate DB file at same path -> cache must miss and re-initialize cleanly!
    db_file.unlink()
    invalidate_database_cache(db_file)
    assert initialize_database(db_file) == CURRENT_SCHEMA_VERSION

    # Health check reports degraded when DB is unavailable cleanly without crashing
    with patch("app.api.health.check_database_health", return_value=(False, "unavailable", 0)), patch(
        "app.api.health._probe_ollama_availability", return_value=(False, "unreachable")
    ):
        resp = client.get("/health")
        assert resp.status_code == 200
        assert resp.json()["status"] == "degraded"
        assert resp.json()["database_connected"] is False


def test_day6_ephemeral_modify_payload_conflict_and_explicit_holes_preservation(tmp_path: Path) -> None:
    # Unpersisted design reusing same operation_id with a different instruction returns 409
    r1 = client.post(
        "/modify",
        json={
            "design_id": "ephemeral-d6-test",
            "operation_id": "eph-op-1",
            "specification": _plate_spec(),
            "instruction": "increase thickness to 7 mm",
        },
    )
    assert r1.status_code == 200
    r2 = client.post(
        "/modify",
        json={
            "design_id": "ephemeral-d6-test",
            "operation_id": "eph-op-1",
            "specification": _plate_spec(),
            "instruction": "increase thickness to 11 mm",
        },
    )
    assert r2.status_code == 409
    assert r2.json()["error_code"] == "OPERATION_PAYLOAD_CONFLICT"

    # Explicit holes (15,15),(75,10),(40,45),(85,45) validate & preserve on thickness mod
    pts = [{"x": 15.0, "y": 15.0}, {"x": 75.0, "y": 10.0}, {"x": 40.0, "y": 45.0}, {"x": 85.0, "y": 45.0}]
    explicit_spec = _plate_spec(edge_offset=None, hole_positions=pts)
    assert validate_design_specification(DesignSpecification.model_validate(explicit_spec)).valid is True
    mod_svc = ModificationService()
    updated, _ = mod_svc.apply_modification(DesignSpecification.model_validate(explicit_spec), "Change thickness to 8 mm.")
    assert updated.parameters.thickness == 8.0
    assert updated.parameters.hole_positions == pts
    assert updated.parameters.edge_offset is None


def test_day6_all_material_densities_and_numeric_edge_guards() -> None:
    expected = {
        "aluminium": 2700.0,
        "steel": 7850.0,
        "mild_steel": 7850.0,
        "stainless_steel": 8000.0,
        "copper": 8960.0,
        "brass": 8500.0,
        "titanium": 4500.0,
        "abs_plastic": 1040.0,
    }
    for mat, rho in expected.items():
        assert mat in MATERIAL_CATALOG
        assert get_material_density(mat) == rho

    assert get_material_density("unspecified") is None
    assert get_material_density("unknown") is None

    for bad_val in (float("nan"), float("inf"), float("-inf"), True):
        with pytest.raises(Exception):
            DesignParameters(length=bad_val)  # type: ignore[arg-type]
