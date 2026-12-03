"""Repeatable AI accuracy & latency evaluation runner against live Ollama models."""

import argparse
import json
from pathlib import Path
import sys
import time

from app.ai.ollama_service import OllamaService
from app.ai.text_interpreter import TextInterpreter
from app.config import Settings


def _approx_match(actual: object, expected: object, tol: float = 1e-3) -> bool:
    if isinstance(expected, (int, float)) and isinstance(actual, (int, float)):
        return abs(float(actual) - float(expected)) <= tol
    return actual == expected


def evaluate_model(model_name: str) -> dict[str, object]:
    repo_root = Path(__file__).resolve().parents[3]
    dataset_path = repo_root / "test-data" / "ai_eval" / "evaluation_prompts.json"
    cases = json.loads(dataset_path.read_text(encoding="utf-8"))

    settings = Settings(ai_provider="ollama", ollama_model=model_name, ai_timeout_seconds=90)
    provider = OllamaService(settings=settings)
    interpreter = TextInterpreter(provider=provider)

    total = len(cases)
    provider_failures = 0
    schema_valid = 0
    model_correct = 0
    params_correct = 0
    complete_correct = 0
    missing_cases_total = 0
    missing_cases_correct = 0
    unsupported_total = 0
    unsupported_correct = 0
    latencies: list[float] = []
    details: list[dict[str, object]] = []

    for case in cases:
        cid = case["id"]
        prompt = case["prompt"]
        exp = case["expected"]

        t0 = time.perf_counter()
        try:
            res = interpreter.interpret_text(prompt)
            elapsed_ms = (time.perf_counter() - t0) * 1000.0
            latencies.append(elapsed_ms)
            schema_valid += 1
        except Exception as exc:
            elapsed_ms = (time.perf_counter() - t0) * 1000.0
            provider_failures += 1
            details.append({"id": cid, "ok": False, "error": f"{type(exc).__name__}: {exc}", "ms": round(elapsed_ms, 1)})
            print(f"[{cid}] ERROR ({elapsed_ms:.0f} ms): {exc}", flush=True)
            continue

        spec = res.specification
        spec_params = spec.parameters.model_dump()

        m_ok = spec.model_type == exp.get("model_type")
        if m_ok:
            model_correct += 1

        exp_params = exp.get("parameters") or {}
        p_ok = all(_approx_match(spec_params.get(k), v) for k, v in exp_params.items())
        if p_ok:
            params_correct += 1

        status_ok = spec.status == exp.get("status")
        units_ok = ("units" not in exp) or (spec.units == exp["units"])
        mat_ok = ("material" not in exp) or (spec.material == exp["material"])

        exp_missing = set(exp.get("missing_parameters") or [])
        miss_ok = True
        if exp_missing:
            missing_cases_total += 1
            miss_ok = exp_missing.issubset(set(spec.missing_parameters)) and spec.status == "needs_clarification"
            if miss_ok:
                missing_cases_correct += 1

        if exp.get("status") == "unsupported":
            unsupported_total += 1
            if spec.status == "unsupported" and spec.model_type == "unsupported":
                unsupported_correct += 1

        full_ok = bool(m_ok and p_ok and status_ok and units_ok and mat_ok and miss_ok)
        if full_ok:
            complete_correct += 1

        tag = "PASS" if full_ok else "MISS"
        details.append(
            {
                "id": cid,
                "ok": full_ok,
                "ms": round(elapsed_ms, 1),
                "got_status": spec.status,
                "got_model": spec.model_type,
                "got_mat": spec.material,
                "got_missing": spec.missing_parameters,
            }
        )
        print(
            f"[{cid}] {tag} ({elapsed_ms:.0f} ms) | model={spec.model_type} status={spec.status} "
            f"mat={spec.material} missing={spec.missing_parameters}",
            flush=True,
        )

    summary = {
        "model": model_name,
        "dataset_size": total,
        "provider_failures": provider_failures,
        "schema_validity_pct": round(100.0 * schema_valid / total, 2),
        "model_recognition_pct": round(100.0 * model_correct / total, 2),
        "parameter_extraction_pct": round(100.0 * params_correct / total, 2),
        "complete_specification_pct": round(100.0 * complete_correct / total, 2),
        "missing_detection_pct": round(100.0 * missing_cases_correct / max(1, missing_cases_total), 2),
        "unsupported_handling_pct": round(100.0 * unsupported_correct / max(1, unsupported_total), 2),
        "avg_latency_ms": round(sum(latencies) / max(1, len(latencies)), 1),
        "details": details,
    }
    print("\n=== SUMMARY ===", flush=True)
    print(json.dumps({k: v for k, v in summary.items() if k != "details"}, indent=2), flush=True)
    return summary


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--model", default="gemma4:latest")
    args = parser.parse_args()
    evaluate_model(args.model)
