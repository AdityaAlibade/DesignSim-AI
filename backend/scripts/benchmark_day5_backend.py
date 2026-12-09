"""Day 5 Member 4 reproducible 60-case backend & engineering benchmark runner."""

from __future__ import annotations

from concurrent.futures import ThreadPoolExecutor
import json
import math
from pathlib import Path
import sqlite3
import statistics
import sys
import tempfile
import time

from fastapi.testclient import TestClient

REPO_ROOT = Path(__file__).resolve().parents[2]
BACKEND_DIR = REPO_ROOT / "backend"
if str(BACKEND_DIR) not in sys.path:
    sys.path.insert(0, str(BACKEND_DIR))

from app.ai.clarification import ClarificationService, ModificationService
from app.api.generate import get_clarification_service, get_modification_service
from app.api.history import get_design_repository
from app.db.database import (
    CURRENT_SCHEMA_VERSION,
    backup_database,
    initialize_database,
    verify_database_integrity,
)
from app.db.repository import DesignRepository
from app.engineering.calculations import analyze_design
from app.engineering.validator import validate_design_specification
from app.main import app
from app.schemas.design import DesignParameters, DesignSpecification


def _percentile(sorted_vals: list[float], pct: float) -> float:
    if not sorted_vals:
        return 0.0
    if len(sorted_vals) == 1:
        return round(sorted_vals[0], 3)
    idx = min(len(sorted_vals) - 1, max(0, math.ceil((pct / 100.0) * len(sorted_vals)) - 1))
    return round(sorted_vals[idx], 3)


def _plate_spec(thickness: float = 5.0, length: float = 100.0, width: float = 60.0) -> dict:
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
    dataset_path = REPO_ROOT / "test-data" / "benchmarks" / "day5" / "backend_benchmark_dataset_v1.json"
    out_path = BACKEND_DIR / "tests" / "benchmarks" / "results" / "day5_backend_benchmark.json"
    out_path.parent.mkdir(parents=True, exist_ok=True)

    dataset = json.loads(dataset_path.read_text(encoding="utf-8"))
    cases = dataset["cases"]

    results: list[dict] = []
    latencies: dict[str, list[float]] = {
        "/health": [],
        "/validate": [],
        "/analyze": [],
        "/history_post": [],
        "/history_get": [],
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
        db_file = tmp / "bench.db"
        repo = DesignRepository(db_file)
        repo.ensure_initialized()

        app.dependency_overrides[get_design_repository] = lambda: repo
        app.dependency_overrides[get_modification_service] = lambda: ModificationService()
        app.dependency_overrides[get_clarification_service] = lambda: ClarificationService()
        client = TestClient(app)

        shared_state: dict[str, str] = {}

        try:
            for case in cases:
                cid = case["id"]
                cat = case["category"]
                t0 = time.perf_counter()
                passed = False
                detail = ""

                try:
                    if cat == "api_contract_validation":
                        kind = case["kind"]
                        if kind == "health_root":
                            r = client.get("/")
                            passed = r.status_code == 200 and r.json().get("service") == "DesignSim AI Backend"
                        elif kind == "health_check":
                            t_ep = time.perf_counter()
                            r = client.get("/health")
                            latencies["/health"].append((time.perf_counter() - t_ep) * 1000.0)
                            body = r.json()
                            passed = r.status_code == 200 and body.get("database_connected") is True
                        elif kind == "validate_valid_plate":
                            t_ep = time.perf_counter()
                            r = client.post("/validate", json=_plate_spec())
                            latencies["/validate"].append((time.perf_counter() - t_ep) * 1000.0)
                            passed = r.status_code == 200 and r.json()["valid"] is True
                        elif kind == "validate_422_malformed_json":
                            r = client.post("/validate", json={"model_type": "mounting_plate", "bad_field": 1})
                            passed = r.status_code == 422 and r.json().get("error_code") == "REQUEST_VALIDATION_ERROR"
                        elif kind == "analyze_422_engineering_failure":
                            bad = _plate_spec(thickness=-4.0)
                            r = client.post("/analyze", json={"specification": bad})
                            passed = r.status_code == 422 and r.json().get("error_code") == "ENGINEERING_VALIDATION_FAILED"
                        elif kind == "not_found_404_design":
                            r = client.get("/designs/des-does-not-exist-999")
                            passed = r.status_code == 404 and r.json().get("error_code") == "DESIGN_NOT_FOUND"
                        elif kind == "not_found_404_revision":
                            r = client.get("/designs/des-does-not-exist-999/revisions/rev-missing")
                            passed = r.status_code == 404
                        elif kind == "not_found_404_report":
                            r = client.get("/reports/rep-missing-999")
                            passed = r.status_code == 404
                        elif kind == "clarify_400_empty_answers":
                            r = client.post(
                                "/clarify",
                                json={"specification": _plate_spec(), "answers": {"thickness": "   "}},
                            )
                            passed = r.status_code == 400 and r.json().get("error_code") == "INVALID_CLARIFICATION_ANSWERS"
                        elif kind == "openapi_contract_routes":
                            r = client.get("/openapi.json")
                            paths = set(r.json().get("paths", {}).keys())
                            required = {"/health", "/validate", "/analyze", "/modify", "/history", "/report"}
                            passed = r.status_code == 200 and required.issubset(paths)

                    elif cat == "engineering_validation":
                        spec = DesignSpecification(
                            schema_version="1.0",
                            status="ready",
                            model_type=case["model_type"],
                            units=case["units"],
                            parameters=DesignParameters(**case["params"]),
                        )
                        t_ep = time.perf_counter()
                        res = validate_design_specification(spec)
                        latencies["/validate"].append((time.perf_counter() - t_ep) * 1000.0)
                        passed = res.valid is case["expect_valid"]
                        if passed and "expect_length_mm" in case:
                            passed = abs((res.specification.parameters.length or 0.0) - case["expect_length_mm"]) < 1e-4

                    elif cat == "engineering_calculations":
                        spec = DesignSpecification(
                            schema_version="1.0",
                            status="ready",
                            model_type=case["model_type"],
                            units=case["units"],
                            material=case["material"],
                            parameters=DesignParameters(**case["params"]),
                        )
                        t_ep = time.perf_counter()
                        rep = analyze_design(spec)
                        latencies["/analyze"].append((time.perf_counter() - t_ep) * 1000.0)
                        diff = abs(rep.net_volume_mm3 - case["expected_net_volume_mm3"])
                        passed = rep.valid and diff < 1e-3
                        detail = f"net={rep.net_volume_mm3:.4f}"

                    elif cat == "database_persistence_integrity":
                        kind = case["kind"]
                        if kind == "fresh_schema_init":
                            sub_db = tmp / "sub_init.db"
                            passed = initialize_database(sub_db) == CURRENT_SCHEMA_VERSION
                        elif kind == "create_and_fetch_design":
                            t_ep = time.perf_counter()
                            r = client.post(
                                "/history",
                                json={
                                    "design_id": "bench-db-1",
                                    "name": "Benchmark Plate One",
                                    "source_type": "text",
                                    "original_prompt": "100x60x5 plate",
                                    "specification": _plate_spec(thickness=5.0),
                                    "cad_confirmed": True,
                                    "cad_entity_id": "(B1)",
                                },
                            )
                            latencies["/history_post"].append((time.perf_counter() - t_ep) * 1000.0)
                            shared_state["db1_r1"] = r.json()["revision"]["revision_id"]
                            t_get = time.perf_counter()
                            g = client.get("/designs/bench-db-1")
                            latencies["/designs_get"].append((time.perf_counter() - t_get) * 1000.0)
                            passed = r.status_code == 201 and g.status_code == 200 and g.json()["design"]["current_revision_number"] == 1
                        elif kind == "search_history_filter":
                            t_ep = time.perf_counter()
                            r = client.get("/history", params={"search": "Benchmark Plate One"})
                            latencies["/history_get"].append((time.perf_counter() - t_ep) * 1000.0)
                            passed = r.status_code == 200 and len(r.json()["items"]) >= 1
                        elif kind == "patch_metadata_no_rev":
                            r = client.patch("/designs/bench-db-1", json={"name": "Benchmark Plate Renamed"})
                            revs = client.get("/designs/bench-db-1/revisions").json()
                            passed = r.status_code == 200 and r.json()["name"] == "Benchmark Plate Renamed" and revs["total"] == 1
                        elif kind == "confirm_with_measured_volume":
                            m = client.post(
                                "/modify",
                                json={
                                    "design_id": "bench-db-1",
                                    "expected_revision": 1,
                                    "specification": _plate_spec(thickness=5.0),
                                    "instruction": "increase thickness to 8 mm",
                                },
                            )
                            r2_id = m.headers["X-Revision-Id"]
                            t_ep = time.perf_counter()
                            c = client.post(
                                f"/designs/bench-db-1/revisions/{r2_id}/confirm",
                                json={"succeeded": True, "cad_entity_id": "(B2)", "measured_volume_mm3": 46391.5046},
                            )
                            latencies["/confirm"].append((time.perf_counter() - t_ep) * 1000.0)
                            shared_state["db1_r2"] = r2_id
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
                            other = client.post(
                                "/history",
                                json={
                                    "design_id": "bench-db-2",
                                    "name": "Other Flange",
                                    "source_type": "text",
                                    "original_prompt": "flange",
                                    "specification": {
                                        "schema_version": "1.0",
                                        "status": "ready",
                                        "model_type": "box",
                                        "units": "mm",
                                        "parameters": {"length": 40, "width": 30, "height": 20},
                                    },
                                    "cad_confirmed": True,
                                },
                            )
                            other_rev = other.json()["revision"]["revision_id"]
                            leak = client.get(f"/designs/bench-db-1/revisions/{other_rev}")
                            passed = leak.status_code == 404
                        elif kind == "legacy_v1_to_v2_migration":
                            leg = tmp / "legacy.db"
                            conn = sqlite3.connect(leg)
                            try:
                                conn.executescript(
                                    """
                                    CREATE TABLE schema_migrations (version INTEGER PRIMARY KEY, applied_at TEXT NOT NULL, description TEXT NOT NULL);
                                    CREATE TABLE designs (id TEXT PRIMARY KEY, name TEXT NOT NULL, model_type TEXT NOT NULL, source_type TEXT NOT NULL, original_prompt TEXT NOT NULL, current_revision_id TEXT, status TEXT NOT NULL, created_at TEXT NOT NULL, updated_at TEXT NOT NULL);
                                    CREATE TABLE design_revisions (id TEXT PRIMARY KEY, design_id TEXT NOT NULL, revision_number INTEGER NOT NULL, specification_json TEXT NOT NULL, modification_instruction TEXT, source_type TEXT NOT NULL, engineering_analysis_json TEXT, provider_name TEXT, model_name TEXT, created_at TEXT NOT NULL);
                                    """
                                )
                                conn.commit()
                            finally:
                                conn.close()
                            ver = initialize_database(leg)
                            passed = ver == CURRENT_SCHEMA_VERSION and verify_database_integrity(leg)["ok"] is True
                        elif kind == "persisted_report_generation":
                            t_ep = time.perf_counter()
                            rep = client.post("/report", json={"design_id": "bench-db-1", "format": "text"})
                            latencies["/report"].append((time.perf_counter() - t_ep) * 1000.0)
                            rid = rep.json().get("report_id")
                            get_r = client.get(f"/reports/{rid}")
                            passed = rep.status_code == 200 and get_r.status_code == 200

                    elif cat == "revision_restoration_lifecycle":
                        kind = case["kind"]
                        if kind == "modify_creates_validated_pending":
                            client.post(
                                "/history",
                                json={
                                    "design_id": "bench-rev-1",
                                    "name": "Rev Lifecycle Plate",
                                    "source_type": "text",
                                    "original_prompt": "100x60x5 plate",
                                    "specification": _plate_spec(thickness=5.0),
                                    "cad_confirmed": True,
                                },
                            )
                            shared_state["rev_r1"] = client.get("/designs/bench-rev-1").json()["current_revision"]["revision_id"]
                            t_ep = time.perf_counter()
                            m = client.post(
                                "/modify",
                                json={
                                    "design_id": "bench-rev-1",
                                    "expected_revision": 1,
                                    "specification": _plate_spec(thickness=5.0),
                                    "instruction": "increase thickness to 9 mm",
                                },
                            )
                            latencies["/modify"].append((time.perf_counter() - t_ep) * 1000.0)
                            shared_state["rev_r2"] = m.headers["X-Revision-Id"]
                            d = client.get("/designs/bench-rev-1").json()
                            passed = m.status_code == 200 and d["design"]["current_revision_number"] == 1
                        elif kind == "confirm_advances_head":
                            t_ep = time.perf_counter()
                            c = client.post(
                                f"/designs/bench-rev-1/revisions/{shared_state['rev_r2']}/confirm",
                                json={"succeeded": True, "cad_entity_id": "(RL2)"},
                            )
                            latencies["/confirm"].append((time.perf_counter() - t_ep) * 1000.0)
                            passed = c.status_code == 200 and c.json()["design"]["current_revision_number"] == 2
                        elif kind == "authoritative_db_ignores_stale_spec":
                            m = client.post(
                                "/modify",
                                json={
                                    "design_id": "bench-rev-1",
                                    "expected_revision": 2,
                                    "specification": _plate_spec(thickness=5.0, length=40.0),
                                    "instruction": "increase thickness by 1 mm",
                                },
                            )
                            shared_state["rev_r3"] = m.headers["X-Revision-Id"]
                            c = client.post(
                                f"/designs/bench-rev-1/revisions/{shared_state['rev_r3']}/confirm",
                                json={"succeeded": True, "cad_entity_id": "(RL3)"},
                            )
                            passed = (
                                m.status_code == 200
                                and abs(m.json()["parameters"]["thickness"] - 10.0) < 1e-6
                                and abs(m.json()["parameters"]["length"] - 100.0) < 1e-6
                                and c.json()["design"]["current_revision_number"] == 3
                            )
                        elif kind == "restore_creates_non_destructive_candidate":
                            t_ep = time.perf_counter()
                            rest = client.post(
                                f"/designs/bench-rev-1/revisions/{shared_state['rev_r1']}/restore",
                                json={"expected_base_revision": 3},
                            )
                            latencies["/restore"].append((time.perf_counter() - t_ep) * 1000.0)
                            shared_state["rev_r4"] = rest.json()["revision"]["revision_id"]
                            passed = rest.status_code == 200 and rest.json()["design"]["current_revision_number"] == 3 and rest.json()["revision"]["revision_number"] == 4
                        elif kind == "restore_confirm_preserves_lineage":
                            c = client.post(
                                f"/designs/bench-rev-1/revisions/{shared_state['rev_r4']}/confirm",
                                json={"succeeded": True, "cad_entity_id": "(RL4)"},
                            )
                            passed = (
                                c.status_code == 200
                                and c.json()["design"]["current_revision_number"] == 4
                                and c.json()["revision"]["restored_from_revision_id"] == shared_state["rev_r1"]
                            )
                        elif kind == "historical_report_r1_vs_r2":
                            r1_rep = client.post("/report", json={"design_id": "bench-rev-1", "revision_id": shared_state["rev_r1"]}).json()
                            r2_rep = client.post("/report", json={"design_id": "bench-rev-1", "revision_id": shared_state["rev_r2"]}).json()
                            passed = r1_rep["parameters"]["thickness"] == 5.0 and r2_rep["parameters"]["thickness"] == 9.0
                        elif kind == "failed_cad_preserves_committed_head":
                            m5 = client.post(
                                "/modify",
                                json={
                                    "design_id": "bench-rev-1",
                                    "expected_revision": 4,
                                    "specification": _plate_spec(thickness=5.0),
                                    "instruction": "increase thickness to 14 mm",
                                },
                            )
                            shared_state["rev_r5_fail"] = m5.headers["X-Revision-Id"]
                            cf = client.post(
                                f"/designs/bench-rev-1/revisions/{shared_state['rev_r5_fail']}/confirm",
                                json={"succeeded": False, "error_message": "Simulated CAD abort"},
                            )
                            passed = cf.status_code == 200 and cf.json()["design"]["current_revision_number"] == 4
                        elif kind == "block_recommit_of_failed_revision":
                            c_bad = client.post(
                                f"/designs/bench-rev-1/revisions/{shared_state['rev_r5_fail']}/confirm",
                                json={"succeeded": True, "cad_entity_id": "(BAD)"},
                            )
                            passed = c_bad.status_code == 409
                        elif kind == "block_out_of_order_older_confirm":
                            c_old = client.post(
                                f"/designs/bench-rev-1/revisions/{shared_state['rev_r1']}/confirm",
                                json={"succeeded": True, "cad_entity_id": "(OLD)"},
                            )
                            passed = c_old.status_code == 409
                        elif kind == "restart_reload_full_history":
                            reloaded_repo = DesignRepository(db_file)
                            loaded = reloaded_repo.get_design("bench-rev-1")
                            passed = loaded["design"]["current_revision_number"] == 4 and len(loaded["revisions"]) == 5

                    elif cat == "concurrency_failure_recovery":
                        kind = case["kind"]
                        if kind == "idempotent_retry_no_double_apply":
                            client.post(
                                "/history",
                                json={
                                    "design_id": "bench-conc-1",
                                    "name": "Concurrent Bench",
                                    "source_type": "text",
                                    "original_prompt": "100x60x5 plate",
                                    "specification": _plate_spec(thickness=5.0),
                                    "cad_confirmed": True,
                                },
                            )
                            p1 = {
                                "design_id": "bench-conc-1",
                                "expected_revision": 1,
                                "operation_id": "bench-op-idem",
                                "specification": _plate_spec(thickness=5.0),
                                "instruction": "increase thickness by 3 mm",
                            }
                            a = client.post("/modify", json=p1)
                            b = client.post("/modify", json=p1)
                            passed = a.status_code == 200 and b.status_code == 200 and b.json()["parameters"]["thickness"] == 8.0
                        elif kind == "operation_id_payload_conflict_409":
                            c = client.post(
                                "/modify",
                                json={
                                    "design_id": "bench-conc-1",
                                    "expected_revision": 1,
                                    "operation_id": "bench-op-idem",
                                    "specification": _plate_spec(thickness=5.0),
                                    "instruction": "increase thickness by 9 mm",
                                },
                            )
                            passed = c.status_code == 409 and c.json().get("error_code") == "OPERATION_PAYLOAD_CONFLICT"
                        elif kind == "stale_expected_revision_409":
                            s = client.post(
                                "/modify",
                                json={
                                    "design_id": "bench-conc-1",
                                    "expected_revision": 99,
                                    "specification": _plate_spec(thickness=5.0),
                                    "instruction": "increase thickness by 1 mm",
                                },
                            )
                            passed = s.status_code == 409 and s.json().get("error_code") == "STALE_DESIGN_REVISION"
                        elif kind == "parallel_optimistic_lock_single_winner":
                            def _worker(idx: int) -> str:
                                r = DesignRepository(db_file)
                                try:
                                    r.create_or_append_design(
                                        design_id="bench-conc-1",
                                        specification=DesignSpecification.model_validate(_plate_spec(thickness=10.0 + idx)),
                                        original_prompt="p",
                                        source_type="modification",
                                        cad_confirmed=True,
                                        cad_entity_id=f"(W{idx})",
                                        expected_base_revision=1,
                                    )
                                    return "ok"
                                except Exception:
                                    return "conflict"

                            with ThreadPoolExecutor(max_workers=5) as pool:
                                outs = list(pool.map(_worker, range(5)))
                            passed = outs.count("ok") == 1 and outs.count("conflict") == 4
                        elif kind == "pending_recovery_after_restart":
                            pending_rec = repo.create_or_append_design(
                                design_id="bench-conc-1",
                                specification=DesignSpecification.model_validate(_plate_spec(thickness=18.0)),
                                original_prompt="p",
                                source_type="modification",
                                cad_confirmed=False,
                                expected_base_revision=3,
                            )
                            restarted = DesignRepository(db_file)
                            conf = restarted.confirm_revision(
                                design_id="bench-conc-1",
                                revision_id=pending_rec["revision"]["revision_id"],
                                succeeded=True,
                                cad_entity_id="(REC)",
                            )
                            passed = conf["design"]["current_revision_number"] == 4
                except Exception as exc:
                    passed = False
                    detail = f"{type(exc).__name__}: {exc}"

                elapsed_ms = (time.perf_counter() - t0) * 1000.0
                results.append(
                    {
                        "id": cid,
                        "category": cat,
                        "passed": passed,
                        "duration_ms": round(elapsed_ms, 3),
                        "detail": detail,
                    }
                )
        finally:
            app.dependency_overrides.clear()

    passed_count = sum(1 for r in results if r["passed"])
    category_summary: dict[str, dict[str, int]] = {}
    for r in results:
        c = r["category"]
        bucket = category_summary.setdefault(c, {"total": 0, "passed": 0, "failed": 0})
        bucket["total"] += 1
        if r["passed"]:
            bucket["passed"] += 1
        else:
            bucket["failed"] += 1

    latency_summary: dict[str, dict[str, float | int]] = {}
    for op, vals in latencies.items():
        if vals:
            s = sorted(vals)
            latency_summary[op] = {
                "samples": len(s),
                "median_ms": round(statistics.median(s), 3),
                "p95_ms": _percentile(s, 95.0),
                "max_ms": round(max(s), 3),
            }

    report = {
        "benchmark": "DesignSim AI Day 5 Member 4 Backend & Engineering Benchmark v1",
        "total_cases": len(results),
        "passed_cases": passed_count,
        "failed_cases": len(results) - passed_count,
        "pass_rate_pct": round((passed_count / len(results)) * 100.0, 2),
        "category_summary": category_summary,
        "latency_summary_ms": latency_summary,
        "failed_details": [r for r in results if not r["passed"]],
        "results": results,
    }
    out_path.write_text(json.dumps(report, indent=2), encoding="utf-8")
    print(json.dumps({k: v for k, v in report.items() if k != "results"}, indent=2))
    return 0 if passed_count == len(results) else 1


if __name__ == "__main__":
    raise SystemExit(main())
