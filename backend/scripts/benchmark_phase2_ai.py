"""Phase 2 60-Case & 100-Case AI/CV Benchmark Runner (Deterministic & Live Ollama Modes)."""

from __future__ import annotations

import argparse
import json
from pathlib import Path
import statistics
import sys
import time

REPO_ROOT = Path(__file__).resolve().parents[2]
BACKEND_DIR = REPO_ROOT / "backend"
if str(BACKEND_DIR) not in sys.path:
    sys.path.insert(0, str(BACKEND_DIR))

from app.ai.feature_modifier import FeatureModificationService  # noqa: E402
from app.ai.feature_planner import FeaturePlannerService, route_representation  # noqa: E402
from app.ai.image_processing import ImageValidationError  # noqa: E402
from app.ai.provider_factory import MockAIProvider, get_ai_provider  # noqa: E402
from app.ai.text_interpreter import TextInterpreter  # noqa: E402
from app.schemas.features import FeatureDefinition, FeatureDesignSpecification  # noqa: E402


def _make_mod_bases() -> dict[str, FeatureDesignSpecification]:
    return {
        "plate": FeatureDesignSpecification(
            material="aluminium",
            parameters={"length": 100.0, "width": 60.0, "thickness": 5.0, "hole_diameter": 8.0, "edge_offset": 10.0},
            features=[
                FeatureDefinition(id="rp", type="rectangle_profile", parameters={"origin": [0, 0], "length": {"parameter_ref": "length"}, "width": {"parameter_ref": "width"}}),
                FeatureDefinition(id="base", type="extrude", inputs={"profile": "rp"}, parameters={"distance": {"parameter_ref": "thickness"}}),
                FeatureDefinition(id="holes", type="hole_pattern", inputs={"body": "base"}, parameters={"layout": "four_corners", "diameter": {"parameter_ref": "hole_diameter"}, "edge_offset": {"parameter_ref": "edge_offset"}}),
            ],
            output_bodies=["holes"],
        ),
        "nut": FeatureDesignSpecification(
            material="steel",
            parameters={"across_flats": 17.0, "thickness": 8.0, "bore_diameter": 10.0},
            features=[
                FeatureDefinition(id="hex_p", type="polygon_profile", parameters={"side_count": 6, "across_flats": {"parameter_ref": "across_flats"}}),
                FeatureDefinition(id="hex_b", type="extrude", inputs={"profile": "hex_p"}, parameters={"distance": {"parameter_ref": "thickness"}}),
                FeatureDefinition(id="bore", type="hole", inputs={"body": "hex_b"}, parameters={"center": [0, 0, 0], "diameter": {"parameter_ref": "bore_diameter"}}),
            ],
            output_bodies=["bore"],
        ),
        "washer": FeatureDesignSpecification(
            material="steel",
            parameters={"outer_diameter": 24.0, "inner_diameter": 12.0, "thickness": 2.0},
            features=[
                FeatureDefinition(id="disc", type="cylinder_solid", parameters={"center": [0, 0, 0], "diameter": {"parameter_ref": "outer_diameter"}, "height": {"parameter_ref": "thickness"}}),
                FeatureDefinition(id="bore", type="hole", inputs={"body": "disc"}, parameters={"center": [0, 0, 0], "diameter": {"parameter_ref": "inner_diameter"}}),
            ],
            output_bodies=["bore"],
        ),
        "panel": FeatureDesignSpecification(
            material="steel",
            parameters={"length": 200.0, "width": 150.0, "thickness": 4.0},
            features=[
                FeatureDefinition(id="rp", type="rectangle_profile", parameters={"origin": [0, 0], "length": {"parameter_ref": "length"}, "width": {"parameter_ref": "width"}}),
                FeatureDefinition(id="panel_base", type="extrude", inputs={"profile": "rp"}, parameters={"distance": {"parameter_ref": "thickness"}}),
                FeatureDefinition(id="disp", type="rectangular_cutout", inputs={"body": "panel_base"}, parameters={"origin": [30.0, 55.0], "width": 60.0, "height": 40.0}),
                FeatureDefinition(id="vent_slot_1", type="slot", inputs={"body": "disp"}, parameters={"origin": [120.0, 20.0], "length": 40.0, "width": 6.0, "slot_kind": "rectangular"}),
                FeatureDefinition(id="vent_slot_2", type="slot", inputs={"body": "vent_slot_1"}, parameters={"origin": [120.0, 32.0], "length": 40.0, "width": 6.0, "slot_kind": "rectangular"}),
                FeatureDefinition(id="vent_slot_3", type="slot", inputs={"body": "vent_slot_2"}, parameters={"origin": [120.0, 44.0], "length": 40.0, "width": 6.0, "slot_kind": "rectangular"}),
                FeatureDefinition(id="vent_slot_4", type="slot", inputs={"body": "vent_slot_3"}, parameters={"origin": [120.0, 56.0], "length": 40.0, "width": 6.0, "slot_kind": "rectangular"}),
                FeatureDefinition(id="vent_slot_5", type="slot", inputs={"body": "vent_slot_4"}, parameters={"origin": [120.0, 68.0], "length": 40.0, "width": 6.0, "slot_kind": "rectangular"}),
                FeatureDefinition(id="vent_slot_6", type="slot", inputs={"body": "vent_slot_5"}, parameters={"origin": [120.0, 80.0], "length": 40.0, "width": 6.0, "slot_kind": "rectangular"}),
            ],
            output_bodies=["vent_slot_6"],
        ),
    }


def run_100_case_benchmark(*, live_ollama: bool = False) -> dict:
    data_path = REPO_ROOT / "test-data" / "phase2" / "ai-benchmarks" / "feature_benchmark_100.json"
    dataset = json.loads(data_path.read_text(encoding="utf-8"))

    provider = get_ai_provider() if live_ollama else MockAIProvider()
    planner = FeaturePlannerService(provider=provider)
    modifier = FeatureModificationService()
    legacy_interp = TextInterpreter() if live_ollama else TextInterpreter(provider=provider)
    mod_bases = _make_mod_bases()

    latencies_ms: list[float] = []
    results: list[dict] = []
    section_counts = {"basic": [0, 0], "complex": [0, 0], "missing": [0, 0], "mod": [0, 0], "invalid": [0, 0], "sketch": [0, 0]}
    invalid_ready = 0
    hallucinated_dims = 0
    first_pass_valid = 0
    final_schema_valid = 0
    total_text_plan_cases = 0

    # 1. Text planning groups
    for sec_key, list_key in (("basic", "basic_plans"), ("complex", "complex_plans"), ("missing", "missing_or_conflicting"), ("invalid", "invalid_or_unsupported")):
        for case in dataset[list_key]:
            section_counts[sec_key][1] += 1
            total_text_plan_cases += 1
            t0 = time.perf_counter()
            route = route_representation(case["prompt"], mode="auto")
            actual_status = "error"
            ops: list[str] = []
            repairs = 0
            err_msg = ""
            try:
                if route == "legacy":
                    res = legacy_interp.interpret_text(case["prompt"])
                    actual_status = res.specification.status
                    final_schema_valid += 1
                    first_pass_valid += 1
                else:
                    spec, meta = planner.plan_from_text(case["prompt"])
                    actual_status = spec.status
                    ops = [f.type for f in spec.features]
                    repairs = int(meta.get("repair_attempts", 0))
                    final_schema_valid += 1
                    if repairs == 0:
                        first_pass_valid += 1
            except Exception as exc:
                err_msg = str(exc)

            dt = (time.perf_counter() - t0) * 1000.0
            latencies_ms.append(dt)

            exp_s = case["expected_status"]
            if exp_s in ("needs_clarification", "invalid", "unsupported") and actual_status == "ready":
                invalid_ready += 1
                if sec_key == "missing":
                    hallucinated_dims += 1

            ok = (actual_status == exp_s) and (case.get("expected_op") is None or case["expected_op"] in ops)
            if ok:
                section_counts[sec_key][0] += 1
            results.append({"id": case["id"], "section": sec_key, "passed": ok, "expected_status": exp_s, "actual_status": actual_status, "latency_ms": round(dt, 2), "error": err_msg})

    # 2. Contextual modification cases
    for case in dataset["modifications"]:
        section_counts["mod"][1] += 1
        t0 = time.perf_counter()
        base = mod_bases[case["base"]].model_copy(deep=True)
        out_spec, _ = modifier.modify(base, case["instruction"])
        dt = (time.perf_counter() - t0) * 1000.0
        latencies_ms.append(dt)

        ok = out_spec.status == case["expected_status"]
        if ok and "check_key" in case:
            ok = abs(float(out_spec.parameters.get(case["check_key"], -1e9)) - float(case["check_val"])) < 1e-4
        if ok and "check_material" in case:
            ok = out_spec.material == case["check_material"]
        if ok and "check_added_type" in case:
            ok = any(f.type == case["check_added_type"] for f in out_spec.features)
        if ok and "check_cutout_y" in case:
            disp = next(f for f in out_spec.features if f.type == "rectangular_cutout")
            ok = abs(float(disp.parameters["origin"][1]) - float(case["check_cutout_y"])) < 1e-4
        if ok and "check_cutout_x" in case:
            disp = next(f for f in out_spec.features if f.type == "rectangular_cutout")
            ok = abs(float(disp.parameters["origin"][0]) - float(case["check_cutout_x"])) < 1e-4
        if ok and "check_slot_count" in case:
            ok = sum(1 for f in out_spec.features if f.type == "slot") == int(case["check_slot_count"])

        if ok:
            section_counts["mod"][0] += 1
        results.append({"id": case["id"], "section": "mod", "passed": ok, "expected_status": case["expected_status"], "actual_status": out_spec.status, "latency_ms": round(dt, 2)})

    # 3. Sketch / CV cases
    for case in dataset["sketches"]:
        section_counts["sketch"][1] += 1
        img_path = REPO_ROOT / case["path"]
        t0 = time.perf_counter()
        actual_readable = False
        actual_status = "error"
        ok = False
        err_msg = ""
        try:
            raw = img_path.read_bytes()
            spec, _ = planner.plan_from_sketch(raw, case.get("prompt", ""))
            actual_status = spec.status
            actual_readable = not (spec.name == "Unreadable Sketch" and spec.status == "needs_clarification")
            if not case["expect_readable"]:
                ok = (not actual_readable) or actual_status in ("needs_clarification", "invalid", "error")
            elif case.get("expect_no_invention"):
                ok = actual_status != "ready"
            else:
                ok = actual_status in ("ready", "needs_clarification") if not live_ollama else actual_status == "ready"
        except ImageValidationError as exc:
            err_msg = str(exc)
            actual_readable = False
            ok = not case["expect_readable"]
        except Exception as exc:
            err_msg = str(exc)

        dt = (time.perf_counter() - t0) * 1000.0
        latencies_ms.append(dt)
        if ok:
            section_counts["sketch"][0] += 1
        results.append({"id": case["id"], "section": "sketch", "passed": ok, "actual_status": actual_status, "latency_ms": round(dt, 2), "error": err_msg})

    sorted_lat = sorted(latencies_ms)
    total = sum(v[1] for v in section_counts.values())
    passed = sum(v[0] for v in section_counts.values())
    return {
        "mode": "live_ollama" if live_ollama else "deterministic_and_mock_provider",
        "total_cases": total,
        "passed": passed,
        "overall_accuracy_pct": round(100.0 * passed / max(1, total), 2),
        "breakdown": {k: {"passed": v[0], "total": v[1], "pct": round(100.0 * v[0] / max(1, v[1]), 2)} for k, v in section_counts.items()},
        "first_pass_json_valid_pct": round(100.0 * first_pass_valid / max(1, total_text_plan_cases), 2),
        "final_schema_valid_pct": round(100.0 * final_schema_valid / max(1, total_text_plan_cases), 2),
        "invalid_ready_count": invalid_ready,
        "hallucinated_required_dims": hallucinated_dims,
        "latency_median_ms": round(statistics.median(sorted_lat), 2),
        "latency_p95_ms": round(sorted_lat[min(len(sorted_lat) - 1, int(0.95 * len(sorted_lat)))], 2),
        "latency_max_ms": round(max(sorted_lat), 2),
        "failed_cases": [r for r in results if not r["passed"]],
        "results": results,
    }


def run_benchmark(*, live_ollama: bool = False) -> dict:
    dataset_path = REPO_ROOT / "test-data" / "phase2" / "ai-benchmarks" / "feature_benchmark_dataset.json"
    cases = json.loads(dataset_path.read_text(encoding="utf-8"))
    provider = get_ai_provider() if live_ollama else MockAIProvider()
    planner = FeaturePlannerService(provider=provider)
    legacy_interp = TextInterpreter() if live_ollama else TextInterpreter(provider=provider)
    results, latencies_ms = [], []
    passed = zero_hallucinations = total_ambiguous = 0
    for case in cases:
        t0 = time.perf_counter()
        actual_route = route_representation(case["prompt"], mode="auto")
        status_actual, ops_present, err_msg = "error", [], ""
        try:
            if actual_route == "legacy":
                status_actual = legacy_interp.interpret_text(case["prompt"]).specification.status
            else:
                spec, _ = planner.plan_from_text(case["prompt"])
                status_actual = spec.status
                ops_present = [f.type for f in spec.features]
        except Exception as exc:
            err_msg = str(exc)
        dt_ms = (time.perf_counter() - t0) * 1000.0
        latencies_ms.append(dt_ms)
        if case["expected_status"] in ("needs_clarification", "invalid", "unsupported"):
            total_ambiguous += 1
            if status_actual != "ready":
                zero_hallucinations += 1
        ok = ((actual_route == case["expected_route"]) or (case["expected_status"] == "unsupported" and status_actual == "unsupported")) and (status_actual == case["expected_status"]) and (case.get("expected_op") is None or case["expected_op"] in ops_present)
        if ok:
            passed += 1
        results.append({"id": case["id"], "passed": ok, "actual_status": status_actual, "latency_ms": round(dt_ms, 2), "error": err_msg})
    sorted_lat = sorted(latencies_ms)
    return {
        "mode": "live_ollama" if live_ollama else "deterministic_and_configured",
        "total_cases": len(cases),
        "passed": passed,
        "accuracy_pct": round(100.0 * passed / len(cases), 2),
        "ambiguous_cases": total_ambiguous,
        "zero_hallucination_rate_pct": round(100.0 * zero_hallucinations / max(1, total_ambiguous), 2),
        "latency_median_ms": round(statistics.median(sorted_lat), 2),
        "latency_p95_ms": round(sorted_lat[min(len(sorted_lat) - 1, int(0.95 * len(sorted_lat)))], 2),
        "latency_max_ms": round(max(sorted_lat), 2),
        "failed_cases": [r for r in results if not r["passed"]],
        "results": results,
    }


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--suite", choices=["60", "100"], default="100")
    parser.add_argument("--live-ollama", action="store_true")
    parser.add_argument("--out", default="")
    args = parser.parse_args()
    out = run_100_case_benchmark(live_ollama=args.live_ollama) if args.suite == "100" else run_benchmark(live_ollama=args.live_ollama)
    print(json.dumps({k: v for k, v in out.items() if k != "results"}, indent=2))
    if args.out:
        Path(args.out).write_text(json.dumps(out, indent=2), encoding="utf-8")
