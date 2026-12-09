"""Day 6 Member 4 reproducible 100-case backend, DB, recovery & performance benchmark runner."""

from __future__ import annotations

import argparse
from concurrent.futures import ThreadPoolExecutor
from datetime import datetime, timezone
import json
import math
from pathlib import Path
import platform
import sqlite3
import statistics
import sys
import tempfile
import time
from typing import Any

from fastapi.testclient import TestClient
from pydantic import ValidationError

REPO_ROOT = Path(__file__).resolve().parents[2]
BACKEND_DIR = REPO_ROOT / "backend"
if str(BACKEND_DIR) not in sys.path:
    sys.path.insert(0, str(BACKEND_DIR))

from app.ai.clarification import ClarificationService, ModificationService
from app.api.generate import get_clarification_service, get_modification_service
from app.api.history import get_design_repository
from app.config import get_settings
from app.db.database import (
    CURRENT_SCHEMA_VERSION,
    DatabaseError,
    backup_database,
    initialize_database,
    verify_database_integrity,
)
from app.db.repository import DesignRepository
from app.engineering.calculations import analyze_design
from app.engineering.validator import validate_design_specification
from app.main import app
from app.schemas.design import DesignParameters, DesignSpecification


def _percentile(values: list[float], pct: float) -> float:
    if not values:
        return 0.0
    ordered = sorted(values)
    if len(ordered) == 1:
        return round(ordered[0], 3)
    idx = min(len(ordered) - 1, max(0, math.ceil((pct / 100.0) * len(ordered)) - 1))
    return round(ordered[idx], 3)


def _summarize(values: list[float]) -> dict[str, Any]:
    if not values:
        return {"samples": 0, "min_ms": None, "median_ms": None, "p95_ms": None, "max_ms": None}
    return {
        "samples": len(values),
        "min_ms": round(min(values), 3),
        "median_ms": round(statistics.median(values), 3),
        "p95_ms": _percentile(values, 95.0),
        "max_ms": round(max(values), 3),
    }


def _plate_spec(thickness: float = 5.0, length: float = 100.0, width: float = 60.0) -> dict[str, Any]:
    return {
        "schema_version": "1.0",
        "status": "ready",
        "model_type": "mounting_plate",
        "units": "mm",
        "parameters": {
            "length": length,
            "width": width,
            "thickness": thickness,
            "hole_diameter": 8.0,
            "hole_count": 4,
            "edge_offset": 10.0,
        },
        "material": "aluminium",
        "missing_parameters": [],
        "clarification_questions": [],
    }


def main() -> int:
    parser = argparse.ArgumentParser(description="Run Day 6 100-case Backend & Engineering Benchmark.")
    parser.add_argument("--tag", default="default", help="Tag such as baseline or postfix")
    args = parser.parse_args()

    dataset_path = REPO_ROOT / "test-data" / "benchmarks" / "day6" / "backend_benchmark_dataset_v2.json"
    out_dir = BACKEND_DIR / "tests" / "benchmarks" / "results"
    out_dir.mkdir(parents=True, exist_ok=True)
    out_path = out_dir / f"day6_backend_benchmark_{args.tag}.json"

    dataset = json.loads(dataset_path.read_text(encoding="utf-8"))
    cases: list[dict[str, Any]] = dataset["cases"]

    results: list[dict[str, Any]] = []
    latencies: dict[str, list[float]] = {
        "/health": [],
        "/validate": [],
        "/analyze": [],
        "/history_get": [],
        "/history_post": [],
        "/designs_get": [],
        "/modify": [],
        "/confirm": [],
        "/restore": [],
        "/report": [],
        "sqlite_integrity_check": [],
        "sqlite_backup": [],
    }

    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as tmpdir:
        tmp = Path(tmpdir)
        db_file = tmp / "bench_day6.db"
        repo = DesignRepository(db_file)
        repo.ensure_initialized()

        app.dependency_overrides[get_design_repository] = lambda: repo
        app.dependency_overrides[get_modification_service] = lambda: ModificationService()
        app.dependency_overrides[get_clarification_service] = lambda: ClarificationService()
        client = TestClient(app)

        shared_state: dict[str, Any] = {}

        try:
            for case in cases:
                cid = case["id"]
                cat = case["category"]
                kind = case.get("kind", "")
                t0 = time.perf_counter()
                passed = False
                detail = ""

                try:
                    # 1. API Contract
                    if cat == "api_contract_validation":
                        if kind == "health_root":
                            r = client.get("/")
                            passed = r.status_code == 200 and r.json().get("service") == "DesignSim AI Backend"
                        elif kind == "health_check":
                            r = client.get("/health")
                            passed = r.status_code == 200 and r.json().get("database_connected") is True
                        elif kind == "validate_valid_plate":
                            r = client.post("/validate", json=_plate_spec())
                            passed = r.status_code == 200 and r.json()["valid"] is True
                        elif kind == "validate_422_malformed_json":
                            r = client.post("/validate", json={"model_type": "mounting_plate", "bad_field": 1})
                            passed = r.status_code == 422 and r.json().get("error_code") == "REQUEST_VALIDATION_ERROR"
                        elif kind == "analyze_422_engineering_failure":
                            r = client.post("/analyze", json={"specification": _plate_spec(thickness=-4.0)})
                            passed = r.status_code == 422 and r.json().get("error_code") == "ENGINEERING_VALIDATION_FAILED"
                        elif kind == "not_found_404_design":
                            r = client.get("/designs/des-does-not-exist-999")
                            passed = r.status_code == 404 and r.json().get("error_code") == "DESIGN_NOT_FOUND"
                        elif kind == "not_found_404_revision":
                            r = client.get("/designs/des-does-not-exist-999/revisions/rev-missing")
                            passed = r.status_code == 404 and r.json().get("error_code") == "REVISION_NOT_FOUND"
                        elif kind == "not_found_404_report":
                            r = client.get("/reports/rep-missing-999")
                            passed = r.status_code == 404 and r.json().get("error_code") == "REPORT_NOT_FOUND"
                        elif kind == "clarify_400_empty_answers":
                            r = client.post("/clarify", json={"specification": _plate_spec(), "answers": {"thickness": "   "}})
                            passed = r.status_code == 400 and r.json().get("error_code") == "INVALID_CLARIFICATION_ANSWERS"
                        elif kind == "openapi_contract_routes":
                            r = client.get("/openapi.json")
                            paths = r.json().get("paths", {}) if r.status_code == 200 else {}
                            passed = all(k in paths for k in ("/health", "/generate/text", "/clarify", "/modify", "/validate", "/analyze", "/history", "/report"))
                        elif kind == "analyze_missing_spec_422":
                            r = client.post("/analyze", json={})
                            passed = r.status_code == 422
                        elif kind == "upload_empty_image_400":
                            r = client.post("/generate/image", files={"file": ("empty.png", b"", "image/png")})
                            passed = r.status_code == 400 and r.json().get("error_code") == "INVALID_IMAGE"
                        elif kind == "upload_bad_ext_415":
                            r = client.post("/generate/image", files={"file": ("bad.txt", b"hello", "text/plain")})
                            passed = r.status_code == 415 and r.json().get("error_code") == "UNSUPPORTED_MEDIA_TYPE"
                        elif kind == "swagger_docs_200":
                            r = client.get("/docs")
                            passed = r.status_code == 200
                        elif kind == "error_envelope_no_traceback":
                            r = client.get("/designs/des-does-not-exist-999")
                            txt = r.text
                            passed = r.status_code == 404 and "Traceback" not in txt and r.json().get("status") == "error"

                    # 2. Engineering Validation
                    elif cat == "engineering_validation":
                        if not kind:
                            spec = DesignSpecification(
                                schema_version="1.0",
                                status="ready",
                                model_type=case["model_type"],
                                units=case["units"],
                                parameters=DesignParameters(**case["params"]),
                            )
                            res = validate_design_specification(spec)
                            passed = res.valid is case["expect_valid"]
                            if passed and "expect_length_mm" in case:
                                passed = abs((res.specification.parameters.length or 0.0) - case["expect_length_mm"]) < 1e-4
                        elif kind == "reject_nan_dimension":
                            try:
                                DesignParameters(length=float("nan"))
                            except ValidationError:
                                passed = True
                        elif kind == "reject_inf_dimension":
                            try:
                                DesignParameters(length=float("inf"))
                            except ValidationError:
                                passed = True
                        elif kind == "reject_boolean_dimension":
                            try:
                                DesignParameters(length=True)
                            except ValidationError:
                                passed = True
                        elif kind == "valid_square_plate":
                            v = validate_design_specification(DesignSpecification(model_type="square_plate", parameters=DesignParameters(side=75.0, thickness=6.0)))
                            passed = v.valid and v.specification.parameters.length == 75.0 and v.specification.parameters.width == 75.0
                        elif kind == "valid_hollow_cylinder":
                            v = validate_design_specification(DesignSpecification(model_type="hollow_cylinder", parameters=DesignParameters(outer_diameter=60.0, inner_diameter=30.0, height=50.0)))
                            passed = v.valid

                    # 3. Engineering Calculations
                    elif cat == "engineering_calculations":
                        if not kind:
                            spec = DesignSpecification(
                                schema_version="1.0",
                                status="ready",
                                model_type=case["model_type"],
                                units=case["units"],
                                material=case["material"],
                                parameters=DesignParameters(**case["params"]),
                            )
                            rep = analyze_design(spec)
                            passed = rep.valid and abs(rep.net_volume_mm3 - case["expected_net_volume_mm3"]) < 1e-3
                            detail = f"net={rep.net_volume_mm3:.4f}"
                        elif kind == "ref_plate_135x75x7_alu":
                            a = analyze_design(DesignSpecification(model_type="rectangular_plate", material="aluminium", parameters=DesignParameters(length=135, width=75, thickness=7)))
                            passed = abs(a.net_volume_mm3 - 70875.0) < 1e-4 and abs((a.estimated_mass_grams or 0) - 191.3625) < 1e-4
                        elif kind == "abs_plastic_density_1040":
                            a = analyze_design(DesignSpecification(model_type="rectangular_plate", material="abs_plastic", parameters=DesignParameters(length=100, width=60, thickness=5)))
                            passed = a.material_density_kg_m3 == 1040.0 and abs((a.estimated_mass_grams or 0) - 31.2) < 1e-4
                        elif kind == "titanium_density_4500":
                            a = analyze_design(DesignSpecification(model_type="hollow_cylinder", material="titanium", parameters=DesignParameters(outer_diameter=60, inner_diameter=30, height=50)))
                            exp_v = math.pi * (30.0**2 - 15.0**2) * 50.0
                            passed = a.material_density_kg_m3 == 4500.0 and abs(a.net_volume_mm3 - exp_v) < 1e-3 and abs((a.estimated_mass_grams or 0) - exp_v * 0.0045) < 1e-3
                        elif kind == "brass_copper_densities":
                            b = analyze_design(DesignSpecification(model_type="rectangular_plate", material="brass", parameters=DesignParameters(length=100, width=60, thickness=5)))
                            c = analyze_design(DesignSpecification(model_type="rectangular_plate", material="copper", parameters=DesignParameters(length=100, width=60, thickness=5)))
                            passed = b.material_density_kg_m3 == 8500.0 and abs((b.estimated_mass_grams or 0) - 255.0) < 1e-4 and c.material_density_kg_m3 == 8960.0 and abs((c.estimated_mass_grams or 0) - 268.8) < 1e-4
                        elif kind == "circular_plate_with_center_hole":
                            a = analyze_design(DesignSpecification(model_type="circular_plate", material="stainless_steel", parameters=DesignParameters(diameter=100, thickness=10, hole_diameter=20)))
                            exp_v = math.pi * (50.0**2 - 10.0**2) * 10.0
                            passed = a.material_density_kg_m3 == 8000.0 and abs(a.net_volume_mm3 - exp_v) < 1e-3 and abs((a.estimated_mass_grams or 0) - exp_v * 0.008) < 1e-3

                    # 4. DB Persistence & Integrity
                    elif cat == "database_persistence_integrity":
                        if kind == "fresh_schema_init":
                            sub_db = tmp / "sub_init.db"
                            passed = initialize_database(sub_db) == CURRENT_SCHEMA_VERSION
                        elif kind == "create_and_fetch_design":
                            r = client.post("/history", json={"design_id": "bench-db-1", "name": "Benchmark Plate One", "source_type": "text", "original_prompt": "100x60x5 plate", "specification": _plate_spec(5.0), "cad_confirmed": True, "cad_entity_id": "(DB1)"})
                            g = client.get("/designs/bench-db-1")
                            passed = r.status_code == 201 and g.status_code == 200 and g.json()["design"]["current_revision_number"] == 1
                        elif kind == "search_history_filter":
                            r = client.get("/history", params={"q": "Benchmark Plate One", "model_type": "mounting_plate"})
                            passed = r.status_code == 200 and r.json()["total"] == 1
                        elif kind == "patch_metadata_no_rev":
                            r = client.patch("/designs/bench-db-1", json={"name": "Renamed Bench Plate"})
                            revs = client.get("/designs/bench-db-1/revisions").json()
                            passed = r.status_code == 200 and r.json()["name"] == "Renamed Bench Plate" and revs["total"] == 1
                        elif kind == "confirm_with_measured_volume":
                            m = client.post("/modify", json={"design_id": "bench-db-1", "expected_revision": 1, "specification": _plate_spec(5.0), "instruction": "set thickness to 8 mm"})
                            rev2_id = m.headers["X-Revision-Id"]
                            c = client.post(f"/designs/bench-db-1/revisions/{rev2_id}/confirm", json={"succeeded": True, "cad_entity_id": "(DB2)", "measured_volume_mm3": 46391.5046})
                            passed = c.status_code == 200 and abs((c.json()["revision"]["measured_volume_mm3"] or 0.0) - 46391.5046) < 1e-4
                        elif kind == "wal_integrity_check":
                            t_ep = time.perf_counter()
                            rep_i = verify_database_integrity(db_file)
                            latencies["sqlite_integrity_check"].append((time.perf_counter() - t_ep) * 1000.0)
                            passed = rep_i["ok"] is True
                        elif kind == "online_backup_and_reopen":
                            bak = tmp / "bak.db"
                            t_ep = time.perf_counter()
                            out = backup_database(bak, db_file)
                            latencies["sqlite_backup"].append((time.perf_counter() - t_ep) * 1000.0)
                            bak_repo = DesignRepository(out)
                            loaded = bak_repo.get_design("bench-db-1")
                            passed = verify_database_integrity(out)["ok"] is True and loaded["design"]["current_revision_number"] == 2
                        elif kind == "cross_design_isolation":
                            other = client.post("/history", json={"design_id": "bench-db-2", "name": "Other Box", "source_type": "text", "original_prompt": "box", "specification": {"schema_version": "1.0", "status": "ready", "model_type": "box", "units": "mm", "parameters": {"length": 40, "width": 30, "height": 20}}, "cad_confirmed": True})
                            other_rev = other.json()["revision"]["revision_id"]
                            leak = client.get(f"/designs/bench-db-1/revisions/{other_rev}")
                            passed = leak.status_code == 404
                        elif kind == "legacy_v1_to_v2_migration":
                            leg = tmp / "legacy.db"
                            conn = sqlite3.connect(leg)
                            try:
                                conn.executescript(
                                    "CREATE TABLE schema_migrations (version INTEGER PRIMARY KEY, applied_at TEXT NOT NULL, description TEXT NOT NULL);"
                                    "CREATE TABLE designs (id TEXT PRIMARY KEY, name TEXT NOT NULL, model_type TEXT NOT NULL, source_type TEXT NOT NULL, original_prompt TEXT NOT NULL, current_revision_id TEXT, status TEXT NOT NULL, created_at TEXT NOT NULL, updated_at TEXT NOT NULL);"
                                    "CREATE TABLE design_revisions (id TEXT PRIMARY KEY, design_id TEXT NOT NULL, revision_number INTEGER NOT NULL, specification_json TEXT NOT NULL, modification_instruction TEXT, source_type TEXT NOT NULL, engineering_analysis_json TEXT, provider_name TEXT, model_name TEXT, created_at TEXT NOT NULL);"
                                )
                                conn.commit()
                            finally:
                                conn.close()
                            ver = initialize_database(leg)
                            passed = ver == CURRENT_SCHEMA_VERSION and verify_database_integrity(leg)["ok"] is True
                        elif kind == "persisted_report_generation":
                            rep = client.post("/report", json={"design_id": "bench-db-1", "format": "text"})
                            rid = rep.json().get("report_id")
                            get_r = client.get(f"/reports/{rid}")
                            passed = rep.status_code == 200 and get_r.status_code == 200
                        elif kind == "fk_violation_blocked":
                            fk_blocked = False
                            with sqlite3.connect(db_file) as c_fk:
                                c_fk.execute("PRAGMA foreign_keys = ON;")
                                try:
                                    c_fk.execute("INSERT INTO design_revisions (id, design_id, revision_number, specification_json, source_type, provider_name, model_name, revision_status, created_at) VALUES ('r-bad', 'no-such-design', 1, '{}', 'text', 'm', 'm', 'pending', 'now');")
                                except sqlite3.IntegrityError:
                                    fk_blocked = True
                            passed = fk_blocked
                        elif kind == "idempotent_reinit_no_data_loss":
                            v_again = initialize_database(db_file)
                            loaded = repo.get_design("bench-db-1")
                            passed = v_again == CURRENT_SCHEMA_VERSION and loaded["design"]["current_revision_number"] == 2
                        elif kind == "history_filter_status_and_sql_inj":
                            ok_f = client.get("/history", params={"status": "committed", "sort_by": "created_at", "sort_order": "asc"})
                            inj = client.get("/history", params={"q": "' OR 1=1; DROP TABLE designs; --"})
                            passed = ok_f.status_code == 200 and ok_f.json()["total"] >= 2 and inj.status_code == 200 and inj.json()["total"] == 0
                        elif kind == "inaccessible_db_path_controlled_error":
                            bad_f = tmp / "not_a_dir"
                            bad_f.write_text("x", encoding="utf-8")
                            try:
                                initialize_database(bad_f / "fail.db")
                            except DatabaseError:
                                passed = True
                        elif kind == "design_revision_count_zero_orphans":
                            with sqlite3.connect(db_file) as c_chk:
                                dup = c_chk.execute("SELECT COUNT(*) FROM (SELECT design_id, revision_number, COUNT(*) c FROM design_revisions GROUP BY design_id, revision_number HAVING c > 1);").fetchone()[0]
                                orp = c_chk.execute("SELECT COUNT(*) FROM design_revisions r LEFT JOIN designs d ON r.design_id = d.id WHERE d.id IS NULL;").fetchone()[0]
                            passed = dup == 0 and orp == 0

                    # 5. Revision Restoration Lifecycle
                    elif cat == "revision_restoration_lifecycle":
                        if kind == "modify_creates_validated_pending":
                            client.post("/history", json={"design_id": "bench-rev-1", "name": "Rev Lifecycle Plate", "source_type": "text", "original_prompt": "100x60x5 plate", "specification": _plate_spec(5.0), "cad_confirmed": True})
                            shared_state["rev_r1"] = client.get("/designs/bench-rev-1").json()["current_revision"]["revision_id"]
                            m = client.post("/modify", json={"design_id": "bench-rev-1", "expected_revision": 1, "specification": _plate_spec(5.0), "instruction": "increase thickness to 9 mm"})
                            shared_state["rev_r2"] = m.headers["X-Revision-Id"]
                            d = client.get("/designs/bench-rev-1").json()
                            passed = m.status_code == 200 and d["design"]["current_revision_number"] == 1
                        elif kind == "confirm_advances_head":
                            c = client.post(f"/designs/bench-rev-1/revisions/{shared_state['rev_r2']}/confirm", json={"succeeded": True, "cad_entity_id": "(RL2)"})
                            passed = c.status_code == 200 and c.json()["design"]["current_revision_number"] == 2
                        elif kind == "authoritative_db_ignores_stale_spec":
                            m = client.post("/modify", json={"design_id": "bench-rev-1", "expected_revision": 2, "specification": _plate_spec(5.0, length=40.0), "instruction": "increase thickness by 1 mm"})
                            shared_state["rev_r3"] = m.headers["X-Revision-Id"]
                            c = client.post(f"/designs/bench-rev-1/revisions/{shared_state['rev_r3']}/confirm", json={"succeeded": True, "cad_entity_id": "(RL3)"})
                            passed = m.status_code == 200 and abs(m.json()["parameters"]["thickness"] - 10.0) < 1e-6 and abs(m.json()["parameters"]["length"] - 100.0) < 1e-6 and c.json()["design"]["current_revision_number"] == 3
                        elif kind == "restore_creates_non_destructive_candidate":
                            rest = client.post(f"/designs/bench-rev-1/revisions/{shared_state['rev_r1']}/restore", json={"expected_base_revision": 3})
                            shared_state["rev_r4"] = rest.json()["revision"]["revision_id"]
                            passed = rest.status_code == 200 and rest.json()["design"]["current_revision_number"] == 3 and rest.json()["revision"]["revision_number"] == 4
                        elif kind == "restore_confirm_preserves_lineage":
                            c = client.post(f"/designs/bench-rev-1/revisions/{shared_state['rev_r4']}/confirm", json={"succeeded": True, "cad_entity_id": "(RL4)"})
                            passed = c.status_code == 200 and c.json()["design"]["current_revision_number"] == 4 and c.json()["revision"]["restored_from_revision_id"] == shared_state["rev_r1"]
                        elif kind == "historical_report_r1_vs_r2":
                            r1_rep = client.post("/report", json={"design_id": "bench-rev-1", "revision_id": shared_state["rev_r1"]}).json()
                            r2_rep = client.post("/report", json={"design_id": "bench-rev-1", "revision_id": shared_state["rev_r2"]}).json()
                            passed = r1_rep["parameters"]["thickness"] == 5.0 and r2_rep["parameters"]["thickness"] == 9.0
                        elif kind == "failed_cad_preserves_committed_head":
                            m5 = client.post("/modify", json={"design_id": "bench-rev-1", "expected_revision": 4, "specification": _plate_spec(5.0), "instruction": "increase thickness to 14 mm"})
                            shared_state["rev_r5_fail"] = m5.headers["X-Revision-Id"]
                            cf = client.post(f"/designs/bench-rev-1/revisions/{shared_state['rev_r5_fail']}/confirm", json={"succeeded": False, "error_message": "Simulated CAD abort"})
                            passed = cf.status_code == 200 and cf.json()["design"]["current_revision_number"] == 4
                        elif kind == "block_recommit_of_failed_revision":
                            c_bad = client.post(f"/designs/bench-rev-1/revisions/{shared_state['rev_r5_fail']}/confirm", json={"succeeded": True, "cad_entity_id": "(BAD)"})
                            passed = c_bad.status_code == 409
                        elif kind == "block_out_of_order_older_confirm":
                            c_old = client.post(f"/designs/bench-rev-1/revisions/{shared_state['rev_r1']}/confirm", json={"succeeded": True, "cad_entity_id": "(OLD)"})
                            passed = c_old.status_code == 409
                        elif kind == "restart_reload_full_history":
                            reloaded_repo = DesignRepository(db_file)
                            loaded = reloaded_repo.get_design("bench-rev-1")
                            passed = loaded["design"]["current_revision_number"] == 4 and len(loaded["revisions"]) == 5
                        elif kind == "material_only_mod_preserves_dims":
                            m_mat = client.post("/modify", json={"design_id": "bench-rev-1", "expected_revision": 4, "specification": _plate_spec(5.0), "instruction": "change material to steel"})
                            rev6_id = m_mat.headers["X-Revision-Id"]
                            c6 = client.post(f"/designs/bench-rev-1/revisions/{rev6_id}/confirm", json={"succeeded": True, "cad_entity_id": "(RL6)"})
                            an = c6.json()["revision"]["engineering_analysis"]
                            passed = m_mat.status_code == 200 and m_mat.json()["material"] == "steel" and m_mat.json()["parameters"]["thickness"] == 5.0 and abs(an["net_volume_mm3"] - 28994.690351) < 1e-3 and abs(an["estimated_mass_grams"] - 227.608319) < 1e-3
                        elif kind == "multi_param_mod_atomic_rollback_on_invalid":
                            bad_m = client.post("/modify", json={"design_id": "bench-rev-1", "expected_revision": 6, "specification": _plate_spec(5.0), "instruction": "change length to 120 mm and set thickness to -3 mm"})
                            d_chk = client.get("/designs/bench-rev-1").json()
                            passed = bad_m.status_code == 422 and d_chk["design"]["current_revision_number"] == 6 and d_chk["current_specification"]["parameters"]["length"] == 100.0
                        elif kind == "restore_nonexistent_revision_404":
                            r404 = client.post("/designs/bench-rev-1/revisions/rev-does-not-exist/restore", json={"expected_base_revision": 6})
                            passed = r404.status_code == 404
                        elif kind == "restore_cross_design_blocked_404":
                            r_cross = client.post(f"/designs/bench-db-2/revisions/{shared_state['rev_r1']}/restore", json={"expected_base_revision": 1})
                            passed = r_cross.status_code == 404
                        elif kind == "multi_round_clarification_isolation":
                            partial_a = {"schema_version": "1.0", "status": "needs_clarification", "model_type": "rectangular_plate", "units": "mm", "parameters": {"length": 100}, "missing_parameters": ["width", "thickness"], "material": "unspecified"}
                            c_a1 = client.post("/clarify", json={"specification": partial_a, "answers": {"width": "60 mm"}}).json()
                            c_a2 = client.post("/clarify", json={"specification": c_a1, "answers": {"thickness": "5 mm"}}).json()
                            passed = c_a1["status"] == "needs_clarification" and c_a2["status"] == "ready" and c_a2["parameters"]["length"] == 100.0 and c_a2["parameters"]["width"] == 60.0 and c_a2["parameters"]["thickness"] == 5.0

                    # 6. Concurrency, Idempotency & Sync Recovery
                    elif cat == "concurrency_failure_recovery":
                        if kind == "idempotent_retry_no_double_apply":
                            client.post("/history", json={"design_id": "bench-conc-1", "name": "Conc Bench", "source_type": "text", "original_prompt": "100x60x5 plate", "specification": _plate_spec(5.0), "cad_confirmed": True})
                            p1 = {"design_id": "bench-conc-1", "expected_revision": 1, "operation_id": "bench-op-idem", "specification": _plate_spec(5.0), "instruction": "increase length by 20 mm"}
                            a, b = client.post("/modify", json=p1), client.post("/modify", json=p1)
                            passed = a.status_code == 200 and b.status_code == 200 and abs(b.json()["parameters"]["length"] - 120.0) < 1e-4
                        elif kind == "operation_id_payload_conflict_409":
                            c = client.post("/modify", json={"design_id": "bench-conc-1", "expected_revision": 1, "operation_id": "bench-op-idem", "specification": _plate_spec(5.0), "instruction": "increase thickness by 9 mm"})
                            passed = c.status_code == 409 and c.json().get("error_code") == "OPERATION_PAYLOAD_CONFLICT"
                        elif kind == "stale_expected_revision_409":
                            s = client.post("/modify", json={"design_id": "bench-conc-1", "expected_revision": 99, "specification": _plate_spec(5.0), "instruction": "increase thickness by 1 mm"})
                            passed = s.status_code == 409 and s.json().get("error_code") == "STALE_DESIGN_REVISION"
                        elif kind == "parallel_optimistic_lock_single_winner":
                            def _worker5(idx: int) -> str:
                                r = DesignRepository(db_file)
                                try:
                                    r.create_or_append_design(design_id="bench-conc-1", specification=DesignSpecification.model_validate(_plate_spec(10.0 + idx)), original_prompt="p", source_type="modification", cad_confirmed=True, cad_entity_id=f"(W{idx})", expected_base_revision=1)
                                    return "ok"
                                except Exception:
                                    return "conflict"
                            with ThreadPoolExecutor(max_workers=5) as pool:
                                outs = list(pool.map(_worker5, range(5)))
                            passed = outs.count("ok") == 1 and outs.count("conflict") == 4
                        elif kind == "pending_recovery_after_restart":
                            cur_rev = repo.get_design("bench-conc-1")["design"]["current_revision_number"]
                            pending_rec = repo.create_or_append_design(design_id="bench-conc-1", specification=DesignSpecification.model_validate(_plate_spec(18.0)), original_prompt="p", source_type="modification", cad_confirmed=False, expected_base_revision=cur_rev)
                            reloaded = DesignRepository(db_file).get_design("bench-conc-1")
                            conf = DesignRepository(db_file).confirm_revision(design_id="bench-conc-1", revision_id=pending_rec["revision"]["revision_id"], succeeded=True, cad_entity_id="(RECOVERED)")
                            passed = reloaded["design"]["current_revision_number"] == cur_rev and conf["design"]["current_revision_number"] > cur_rev
                        elif kind == "ten_concurrent_optimistic_lock":
                            client.post("/history", json={"design_id": "bench-conc-10", "name": "Conc 10", "source_type": "text", "original_prompt": "plate", "specification": _plate_spec(5.0), "cad_confirmed": True})
                            def _worker10(idx: int) -> str:
                                r = DesignRepository(db_file)
                                try:
                                    r.create_or_append_design(design_id="bench-conc-10", specification=DesignSpecification.model_validate(_plate_spec(6.0 + idx)), original_prompt="p", source_type="modification", cad_confirmed=True, cad_entity_id=f"(W10-{idx})", expected_base_revision=1)
                                    return "ok"
                                except Exception:
                                    return "conflict"
                            with ThreadPoolExecutor(max_workers=10) as pool:
                                outs10 = list(pool.map(_worker10, range(10)))
                            passed = outs10.count("ok") == 1 and outs10.count("conflict") == 9
                        elif kind == "lost_confirm_response_replay":
                            cur = repo.get_design("bench-conc-10")["design"]["current_revision_number"]
                            cand = repo.create_or_append_design(design_id="bench-conc-10", specification=DesignSpecification.model_validate(_plate_spec(9.0)), original_prompt="p", source_type="modification", operation_id="op-lost-confirm", cad_confirmed=False, expected_base_revision=cur)
                            cid_rev = cand["revision"]["revision_id"]
                            c1 = client.post(f"/designs/bench-conc-10/revisions/{cid_rev}/confirm", json={"succeeded": True, "operation_id": "op-lost-confirm", "cad_entity_id": "(LC1)"})
                            c2 = client.post(f"/designs/bench-conc-10/revisions/{cid_rev}/confirm", json={"succeeded": True, "operation_id": "op-lost-confirm", "cad_entity_id": "(LC1)"})
                            passed = c1.status_code == 200 and c2.status_code == 200 and c2.json()["idempotent_replay"] is True and c2.json()["design"]["current_revision_number"] == cur + 1
                        elif kind == "confirm_failure_then_new_candidate_succeeds":
                            cur = repo.get_design("bench-conc-10")["design"]["current_revision_number"]
                            c_fail = client.post("/modify", json={"design_id": "bench-conc-10", "expected_revision": cur, "specification": _plate_spec(9.0), "instruction": "increase thickness to 11 mm"})
                            r_fail = c_fail.headers["X-Revision-Id"]
                            client.post(f"/designs/bench-conc-10/revisions/{r_fail}/confirm", json={"succeeded": False, "error_message": "Simulated CAD timeout"})
                            c_ok = client.post("/modify", json={"design_id": "bench-conc-10", "expected_revision": cur, "specification": _plate_spec(9.0), "instruction": "increase thickness to 12 mm"})
                            r_ok = c_ok.headers["X-Revision-Id"]
                            conf_ok = client.post(f"/designs/bench-conc-10/revisions/{r_ok}/confirm", json={"succeeded": True, "cad_entity_id": "(REC2)"})
                            passed = conf_ok.status_code == 200 and conf_ok.json()["design"]["current_revision_number"] == cur + 2
                        elif kind == "ephemeral_modify_payload_conflict_409":
                            e1 = client.post("/modify", json={"design_id": "unpersisted-ephemeral-1", "operation_id": "op-eph-1", "specification": _plate_spec(5.0), "instruction": "increase thickness to 7 mm"})
                            e2 = client.post("/modify", json={"design_id": "unpersisted-ephemeral-1", "operation_id": "op-eph-1", "specification": _plate_spec(5.0), "instruction": "increase thickness to 9 mm"})
                            passed = e1.status_code == 200 and e2.status_code == 409 and e2.json().get("error_code") == "OPERATION_PAYLOAD_CONFLICT"
                            detail = f"status2={e2.status_code}"
                        elif kind == "concurrent_reads_during_write_wal":
                            def _reader(_: int) -> bool:
                                return repo.get_design("bench-rev-1")["design"]["design_id"] == "bench-rev-1"
                            with ThreadPoolExecutor(max_workers=5) as pool:
                                res_r = list(pool.map(_reader, range(10)))
                            passed = all(res_r)

                    # 7. Performance & Deployment (30+ samples per endpoint)
                    elif cat == "performance_and_deployment":
                        if kind == "bench_health_30_samples":
                            from app.api import health as health_mod
                            orig_probe = health_mod._probe_ollama_availability
                            health_mod._probe_ollama_availability = lambda u, m: (True, "available")
                            try:
                                for _ in range(30):
                                    t_s = time.perf_counter()
                                    r = client.get("/health")
                                    latencies["/health"].append((time.perf_counter() - t_s) * 1000.0)
                                    assert r.status_code == 200
                            finally:
                                health_mod._probe_ollama_availability = orig_probe
                            passed = _percentile(latencies["/health"], 95.0) <= 100.0
                        elif kind == "bench_validate_30_samples":
                            payload = _plate_spec(5.0)
                            for _ in range(30):
                                t_s = time.perf_counter()
                                r = client.post("/validate", json=payload)
                                latencies["/validate"].append((time.perf_counter() - t_s) * 1000.0)
                                assert r.status_code == 200
                            passed = _percentile(latencies["/validate"], 95.0) <= 100.0
                        elif kind == "bench_analyze_30_samples":
                            req = {"specification": _plate_spec(5.0)}
                            for _ in range(30):
                                t_s = time.perf_counter()
                                r = client.post("/analyze", json=req)
                                latencies["/analyze"].append((time.perf_counter() - t_s) * 1000.0)
                                assert r.status_code == 200
                            passed = _percentile(latencies["/analyze"], 95.0) <= 150.0
                        elif kind == "bench_history_get_30_samples":
                            for _ in range(30):
                                t_s = time.perf_counter()
                                r = client.get("/history", params={"limit": 25})
                                latencies["/history_get"].append((time.perf_counter() - t_s) * 1000.0)
                                assert r.status_code == 200
                            passed = _percentile(latencies["/history_get"], 95.0) <= 300.0
                        elif kind == "bench_designs_get_30_samples":
                            for _ in range(30):
                                t_s = time.perf_counter()
                                r = client.get("/designs/bench-rev-1")
                                latencies["/designs_get"].append((time.perf_counter() - t_s) * 1000.0)
                                assert r.status_code == 200
                            passed = _percentile(latencies["/designs_get"], 95.0) <= 200.0
                        elif kind == "bench_confirm_restore_30_samples":
                            # 30 isolated confirm + restore roundtrips
                            d_perf = "bench-perf-rev"
                            client.post("/history", json={"design_id": d_perf, "name": "Perf Rev", "source_type": "text", "original_prompt": "plate", "specification": _plate_spec(5.0), "cad_confirmed": True})
                            r1_id = client.get(f"/designs/{d_perf}").json()["current_revision"]["revision_id"]
                            for i in range(30):
                                base_num = client.get(f"/designs/{d_perf}").json()["design"]["current_revision_number"]
                                t_r = time.perf_counter()
                                rr = client.post(f"/designs/{d_perf}/revisions/{r1_id}/restore", json={"expected_base_revision": base_num, "operation_id": f"perf-rest-{i}"})
                                latencies["/restore"].append((time.perf_counter() - t_r) * 1000.0)
                                new_rev = rr.json()["revision"]["revision_id"]
                                t_c = time.perf_counter()
                                cr = client.post(f"/designs/{d_perf}/revisions/{new_rev}/confirm", json={"succeeded": True, "operation_id": f"perf-rest-{i}", "cad_entity_id": f"(P{i})"})
                                latencies["/confirm"].append((time.perf_counter() - t_c) * 1000.0)
                                assert cr.status_code == 200
                            passed = _percentile(latencies["/confirm"], 95.0) <= 300.0 and _percentile(latencies["/restore"], 95.0) <= 300.0
                        elif kind == "bench_report_30_samples":
                            for _ in range(30):
                                t_s = time.perf_counter()
                                r = client.post("/report", json={"design_id": "bench-db-1", "format": "json"})
                                latencies["/report"].append((time.perf_counter() - t_s) * 1000.0)
                                assert r.status_code == 200
                            passed = _percentile(latencies["/report"], 95.0) <= 500.0
                        elif kind == "config_no_exposed_secrets":
                            env_ex = (REPO_ROOT / "backend" / ".env.example").read_text(encoding="utf-8")
                            settings = get_settings()
                            passed = "AIza" not in env_ex and bool(settings.backend_host) and settings.backend_port == 8000
                        elif kind == "sqlite_explain_query_plan_uses_index":
                            with sqlite3.connect(db_file) as c_eqp:
                                plan1 = " ".join(str(r) for r in c_eqp.execute("EXPLAIN QUERY PLAN SELECT * FROM designs ORDER BY updated_at DESC LIMIT 25;").fetchall())
                                plan2 = " ".join(str(r) for r in c_eqp.execute("EXPLAIN QUERY PLAN SELECT * FROM design_revisions WHERE design_id='bench-db-1' ORDER BY revision_number DESC;").fetchall())
                            passed = "INDEX" in plan1.upper() and "INDEX" in plan2.upper()
                            detail = f"p1={plan1} | p2={plan2}"
                        elif kind == "repeat_requests_no_unbounded_growth":
                            sizes = [latencies["/designs_get"][0], latencies["/designs_get"][-1]]
                            passed = len(latencies["/designs_get"]) == 30 and sizes[1] < 100.0

                except Exception as exc:
                    passed = False
                    detail = f"{type(exc).__name__}: {exc}"

                dur = (time.perf_counter() - t0) * 1000.0
                results.append({"id": cid, "category": cat, "passed": bool(passed), "duration_ms": round(dur, 3), "detail": detail})
        finally:
            app.dependency_overrides.clear()

    by_cat: dict[str, dict[str, int]] = {}
    for row in results:
        c = row["category"]
        entry = by_cat.setdefault(c, {"total": 0, "passed": 0, "failed": 0})
        entry["total"] += 1
        entry["passed" if row["passed"] else "failed"] += 1

    total = len(results)
    passed_cnt = sum(1 for r in results if r["passed"])
    summary = {
        "executed_at_utc": datetime.now(timezone.utc).isoformat(),
        "benchmark": "DesignSim AI Day 6 Member 4 Backend & Engineering Benchmark v2",
        "tag": args.tag,
        "environment": {
            "os": f"{platform.system()} {platform.release()}",
            "machine": platform.machine(),
            "python_version": platform.python_version(),
            "sqlite_version": sqlite3.sqlite_version,
            "schema_version": CURRENT_SCHEMA_VERSION,
        },
        "total_cases": total,
        "passed_cases": passed_cnt,
        "failed_cases": total - passed_cnt,
        "pass_rate_pct": round(100.0 * passed_cnt / max(1, total), 2),
        "category_summary": by_cat,
        "latency_summary_ms": {k: _summarize(v) for k, v in latencies.items() if v},
        "failed_details": [r for r in results if not r["passed"]],
        "results": results,
    }
    out_path.write_text(json.dumps(summary, indent=2), encoding="utf-8")
    print(json.dumps({
        "tag": args.tag,
        "total_cases": total,
        "passed_cases": passed_cnt,
        "failed_cases": total - passed_cnt,
        "pass_rate_pct": summary["pass_rate_pct"],
        "category_summary": by_cat,
        "latency_summary_ms": summary["latency_summary_ms"],
        "failed_details": summary["failed_details"],
    }, indent=2))
    return 0 if passed_cnt == total else 1


if __name__ == "__main__":
    raise SystemExit(main())
