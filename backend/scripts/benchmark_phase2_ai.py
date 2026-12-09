"""Phase 2 60-Case AI Feature Planning Benchmark Runner (Deterministic & Live Ollama Modes)."""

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

from app.ai.feature_planner import FeaturePlannerService, route_representation  # noqa: E402
from app.ai.provider_factory import MockAIProvider, get_ai_provider  # noqa: E402
from app.ai.text_interpreter import TextInterpreter  # noqa: E402


def run_benchmark(*, live_ollama: bool = False) -> dict:
    dataset_path = REPO_ROOT / "test-data" / "phase2" / "ai-benchmarks" / "feature_benchmark_dataset.json"
    cases = json.loads(dataset_path.read_text(encoding="utf-8"))

    provider = get_ai_provider() if live_ollama else MockAIProvider()
    planner = FeaturePlannerService(provider=provider)
    legacy_interp = TextInterpreter(provider=provider) if not live_ollama else TextInterpreter()

    results = []
    latencies_ms = []
    passed = 0
    zero_hallucinations = 0
    total_ambiguous = 0

    for case in cases:
        cid = case["id"]
        prompt = case["prompt"]
        expected_route = case["expected_route"]
        expected_status = case["expected_status"]
        expected_op = case.get("expected_op")

        t0 = time.perf_counter()
        actual_route = route_representation(prompt, mode="auto")
        status_actual = "error"
        ops_present: list[str] = []
        err_msg = ""

        try:
            if actual_route == "legacy":
                res = legacy_interp.interpret_text(prompt)
                status_actual = res.specification.status
            else:
                spec, meta = planner.plan_from_text(prompt)
                status_actual = spec.status
                ops_present = [f.type for f in spec.features]
        except Exception as exc:
            err_msg = str(exc)

        dt_ms = (time.perf_counter() - t0) * 1000.0
        latencies_ms.append(dt_ms)

        # Unsupported prompts may legitimately be rejected by either pipeline; ready prompts must match expected route.
        route_ok = (actual_route == expected_route) or (expected_status == "unsupported" and status_actual == "unsupported")
        status_ok = status_actual == expected_status
        op_ok = expected_op is None or expected_op in ops_present

        # No-assumption strict check: ambiguous prompts must NEVER become "ready"
        if expected_status in ("needs_clarification", "invalid", "unsupported"):
            total_ambiguous += 1
            if status_actual != "ready":
                zero_hallucinations += 1

        ok = route_ok and status_ok and op_ok
        if ok:
            passed += 1

        results.append(
            {
                "id": cid,
                "category": case["category"],
                "passed": ok,
                "expected_route": expected_route,
                "actual_route": actual_route,
                "expected_status": expected_status,
                "actual_status": status_actual,
                "ops_present": ops_present,
                "latency_ms": round(dt_ms, 2),
                "error": err_msg,
            }
        )

    sorted_lat = sorted(latencies_ms)
    p95_idx = min(len(sorted_lat) - 1, int(0.95 * len(sorted_lat)))
    summary = {
        "mode": "live_ollama" if live_ollama else "deterministic_and_configured",
        "total_cases": len(cases),
        "passed": passed,
        "accuracy_pct": round(100.0 * passed / len(cases), 2),
        "ambiguous_cases": total_ambiguous,
        "zero_hallucination_rate_pct": round(100.0 * zero_hallucinations / max(1, total_ambiguous), 2),
        "latency_median_ms": round(statistics.median(sorted_lat), 2),
        "latency_p95_ms": round(sorted_lat[p95_idx], 2),
        "latency_max_ms": round(max(sorted_lat), 2),
        "failed_cases": [r for r in results if not r["passed"]],
        "results": results,
    }
    return summary


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--live-ollama", action="store_true", help="Invoke live Ollama provider on ambiguous LLM cases.")
    parser.add_argument("--out", default="", help="Optional JSON output file path.")
    args = parser.parse_args()

    out = run_benchmark(live_ollama=args.live_ollama)
    print(json.dumps({k: v for k, v in out.items() if k != "results"}, indent=2))
    if args.out:
        Path(args.out).write_text(json.dumps(out, indent=2), encoding="utf-8")
