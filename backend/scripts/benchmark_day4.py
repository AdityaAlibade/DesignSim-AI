"""Day 4 Master 60-Case AI & Computer Vision Benchmark Runner."""

from __future__ import annotations

import argparse
from datetime import datetime, timezone
import json
import math
from pathlib import Path
import statistics
import sys
import time
from typing import Any

BACKEND_ROOT = Path(__file__).resolve().parents[1]
if str(BACKEND_ROOT) not in sys.path:
    sys.path.insert(0, str(BACKEND_ROOT))

from app.ai.clarification import ModificationService, apply_missing_dimension_checks  # noqa: E402
from app.ai.provider_factory import get_ai_provider  # noqa: E402
from app.ai.text_interpreter import TextInterpreter  # noqa: E402
from app.ai.vision_service import VisionService  # noqa: E402
from app.config import Settings, get_settings  # noqa: E402
from app.engineering.validator import validate_design_specification  # noqa: E402
from app.schemas.design import DesignSpecification  # noqa: E402


def _approx_match(actual: Any, expected: Any, tol: float = 1e-2) -> bool:
    if isinstance(expected, list) and isinstance(actual, list):
        if len(actual) != len(expected):
            return False
        return all(_approx_match(a, e, tol=tol) for a, e in zip(actual, expected))
    if isinstance(expected, dict) and isinstance(actual, dict):
        return all(_approx_match(actual.get(k), v, tol=tol) for k, v in expected.items())
    if isinstance(expected, (int, float)) and isinstance(actual, (int, float)):
        return abs(float(actual) - float(expected)) <= tol
    return actual == expected


def _percentile(values: list[float], pct: float) -> float | None:
    if not values:
        return None
    ordered = sorted(values)
    idx = min(len(ordered) - 1, max(0, math.ceil((pct / 100.0) * len(ordered)) - 1))
    return round(ordered[idx], 1)


def _finalize_spec(spec: DesignSpecification, source_prompt: str | None = None) -> DesignSpecification:
    checked = apply_missing_dimension_checks(spec.model_copy(deep=True), source_prompt=source_prompt)
    if checked.status == "ready":
        val = validate_design_specification(checked)
        if not val.valid:
            checked = validation_failed(val.specification, val.errors)
        else:
            checked = val.specification
    return checked


def validation_failed(spec: DesignSpecification, errors: list[str]) -> DesignSpecification:
    return spec.model_copy(update={"status": "invalid", "clarification_questions": errors})


def _pct(num: int, den: int) -> float | None:
    return round(100.0 * num / den, 2) if den > 0 else None


def main() -> int:
    parser = argparse.ArgumentParser(description="Run Day 4 Master 60-case AI benchmark.")
    parser.add_argument("--provider", default=None, help="AI provider override (ollama/gemini)")
    parser.add_argument("--model", default=None, help="Model override")
    parser.add_argument("--limit", type=int, default=0, help="Limit total executed cases (0 = all)")
    parser.add_argument("--categories", default="", help="Comma-separated category filter")
    args = parser.parse_args()

    repo_root = Path(__file__).resolve().parents[2]
    dataset_path = repo_root / "test-data" / "benchmarks" / "day4" / "benchmark_dataset_v1.json"
    dataset = json.loads(dataset_path.read_text(encoding="utf-8"))
    all_cases: list[dict[str, Any]] = dataset["cases"]

    if args.categories.strip():
        allowed = {c.strip().lower() for c in args.categories.split(",") if c.strip()}
        all_cases = [c for c in all_cases if c["category"].lower() in allowed]
    if args.limit > 0:
        all_cases = all_cases[: args.limit]

    settings: Settings = get_settings()
    active_provider = (args.provider or settings.ai_provider).strip().lower()
    if active_provider == "ollama":
        effective = settings.model_copy(
            update={
                "ai_provider": "ollama",
                "ollama_model": args.model or settings.ollama_model or "gemma4:latest",
                "ai_timeout_seconds": max(settings.ai_timeout_seconds, 90),
            }
        )
        active_model = effective.ollama_model
    else:
        effective = settings.model_copy(update={"ai_provider": active_provider})
        active_model = effective.gemini_model

    try:
        provider = get_ai_provider(provider_name=active_provider, settings=effective)
    except Exception as exc:
        print(f"PROVIDER BLOCKED ({active_provider}): {exc}")
        return 2

    interpreter = TextInterpreter(provider=provider)
    vision_service = VisionService(provider=provider)
    mod_service = ModificationService(provider=provider)

    total_cases = len(all_cases)
    executed = blocked = passed = failed = 0
    first_attempt_schema_ok = final_schema_ok = 0
    model_ok = model_total = 0
    param_val_ok = param_val_total = 0
    whole_param_ok = whole_param_total = 0
    status_ok = status_total = 0
    clar_ok = clar_total = 0
    mod_ok = mod_total = 0
    sketch_ok = sketch_total = 0
    invalid_total = invalid_ready_leaks = 0
    timeout_count = 0
    repair_cases = repair_success = repair_fail = total_repairs = 0

    latencies_all: list[float] = []
    latencies_llm: list[float] = []
    case_results: list[dict[str, Any]] = []

    for idx, case in enumerate(all_cases, start=1):
        cid = case["id"]
        cat = case["category"]
        exp = case["expected"]

        if cat == "sketch" and not getattr(provider, "supports_vision", False):
            blocked += 1
            case_results.append({"id": cid, "category": cat, "status": "BLOCKED", "reason": "No vision capability"})
            continue

        t0 = time.perf_counter()
        repairs_used = 0
        error_msg: str | None = None
        spec: DesignSpecification | None = None
        uses_llm = cat != "modification"

        try:
            if cat in ("complete_text", "unit_and_material", "incomplete_ambiguous", "invalid_or_unsupported"):
                res = interpreter.interpret_text(case["prompt"])
                repairs_used = int(getattr(res, "repair_attempts", 0))
                spec = _finalize_spec(res.specification, source_prompt=case["prompt"])
            elif cat == "modification":
                base = DesignSpecification.model_validate(case["base_spec"])
                uses_llm = False
                mod_spec, trace = mod_service.apply_modification(base, case["instruction"])
                repairs_used = int(getattr(trace, "repair_attempts", 0))
                spec = _finalize_spec(mod_spec, source_prompt=case["instruction"])
            elif cat == "sketch":
                img_path = repo_root / case["image_path"]
                vres = vision_service.interpret_image(img_path, additional_prompt=case.get("additional_prompt"))
                repairs_used = int(getattr(vres, "repair_attempts", 0))
                if vres.specification is None:
                    raise RuntimeError(vres.message or "Vision returned null specification")
                spec = _finalize_spec(vres.specification, source_prompt=case.get("additional_prompt"))
            else:
                raise ValueError(f"Unknown category: {cat}")
        except TimeoutError as exc:
            timeout_count += 1
            error_msg = str(exc)
        except Exception as exc:
            error_msg = f"{type(exc).__name__}: {exc}"

        ms = (time.perf_counter() - t0) * 1000.0
        executed += 1
        latencies_all.append(ms)
        if uses_llm:
            latencies_llm.append(ms)

        if repairs_used > 0:
            repair_cases += 1
            total_repairs += repairs_used

        if spec is None:
            failed += 1
            if repairs_used > 0:
                repair_fail += 1
            if cat == "modification":
                mod_total += 1
            elif cat == "sketch":
                sketch_total += 1
            elif cat == "incomplete_ambiguous":
                clar_total += 1
            elif cat == "invalid_or_unsupported":
                invalid_total += 1
            case_results.append({
                "id": cid,
                "category": cat,
                "passed": False,
                "ms": round(ms, 1),
                "repairs": repairs_used,
                "error": error_msg,
            })
            continue

        # Schema tracking
        final_schema_ok += 1
        if repairs_used == 0:
            first_attempt_schema_ok += 1
        else:
            repair_success += 1

        # Status check
        status_total += 1
        if "allowed_statuses" in exp:
            s_ok = spec.status in exp["allowed_statuses"]
        else:
            s_ok = spec.status == exp.get("status")
        if s_ok:
            status_ok += 1

        # Model type check
        m_ok = True
        if "model_type" in exp:
            model_total += 1
            m_ok = spec.model_type == exp["model_type"]
            if m_ok:
                model_ok += 1

        # Units & Material checks
        u_ok = ("units" not in exp) or (spec.units == exp["units"])
        mat_ok = ("material" not in exp) or (spec.material == exp["material"])

        # Parameter checks
        params_dict = spec.parameters.model_dump()
        exp_params = exp.get("parameters") or {}
        p_whole_ok = True
        if exp_params:
            if cat == "complete_text":
                whole_param_total += 1
            for pk, pv in exp_params.items():
                param_val_total += 1
                if _approx_match(params_dict.get(pk), pv):
                    param_val_ok += 1
                else:
                    p_whole_ok = False
            if cat == "complete_text" and p_whole_ok:
                whole_param_ok += 1

        # Clarification check
        c_ok = True
        if cat == "incomplete_ambiguous":
            clar_total += 1
            act_miss = set(spec.missing_parameters)
            if "missing_parameters" in exp:
                c_ok = (spec.status == "needs_clarification") and set(exp["missing_parameters"]).issubset(act_miss)
            elif "missing_parameters_any" in exp:
                c_ok = (spec.status == "needs_clarification") and bool(act_miss & set(exp["missing_parameters_any"]))
            else:
                c_ok = spec.status == "needs_clarification"
            if c_ok:
                clar_ok += 1

        # Invalid/Unsupported guard check
        if cat == "invalid_or_unsupported":
            invalid_total += 1
            if spec.status == "ready":
                invalid_ready_leaks += 1

        # Must-not-invent check on sketches
        halluc_ok = True
        if exp.get("must_not_invent_required_dims"):
            if spec.status == "ready":
                halluc_ok = False

        case_passed = bool(s_ok and m_ok and u_ok and mat_ok and p_whole_ok and c_ok and halluc_ok)
        if cat == "modification":
            mod_total += 1
            if case_passed:
                mod_ok += 1
        elif cat == "sketch":
            sketch_total += 1
            if case_passed:
                sketch_ok += 1

        if case_passed:
            passed += 1
        else:
            failed += 1

        case_results.append({
            "id": cid,
            "category": cat,
            "passed": case_passed,
            "ms": round(ms, 1),
            "repairs": repairs_used,
            "actual_status": spec.status,
            "actual_model": spec.model_type,
            "actual_material": spec.material,
            "missing": spec.missing_parameters,
            "actual_params": {k: v for k, v in params_dict.items() if v is not None},
        })

    warm_llm = latencies_llm[1:] if len(latencies_llm) > 1 else []
    summary = {
        "benchmark_timestamp_utc": datetime.now(timezone.utc).isoformat(),
        "dataset_version": dataset["dataset_version"],
        "provider": active_provider,
        "model": active_model,
        "counts": {
            "total_cases": total_cases,
            "executed_cases": executed,
            "blocked_cases": blocked,
            "passed_cases": passed,
            "failed_cases": failed,
        },
        "metrics": {
            "first_attempt_schema_validity": {"num": first_attempt_schema_ok, "den": executed, "pct": _pct(first_attempt_schema_ok, executed)},
            "final_schema_validity": {"num": final_schema_ok, "den": executed, "pct": _pct(final_schema_ok, executed)},
            "model_type_accuracy": {"num": model_ok, "den": model_total, "pct": _pct(model_ok, model_total)},
            "parameter_accuracy": {"num": param_val_ok, "den": param_val_total, "pct": _pct(param_val_ok, param_val_total)},
            "whole_case_parameter_correctness": {"num": whole_param_ok, "den": whole_param_total, "pct": _pct(whole_param_ok, whole_param_total)},
            "status_accuracy": {"num": status_ok, "den": status_total, "pct": _pct(status_ok, status_total)},
            "clarification_accuracy": {"num": clar_ok, "den": clar_total, "pct": _pct(clar_ok, clar_total)},
            "modification_accuracy": {"num": mod_ok, "den": mod_total, "pct": _pct(mod_ok, mod_total)},
            "sketch_accuracy": {"num": sketch_ok, "den": sketch_total, "pct": _pct(sketch_ok, sketch_total)},
            "end_to_end_semantic_success": {"num": passed, "den": executed, "pct": _pct(passed, executed)},
            "invalid_ready_rate": {"num": invalid_ready_leaks, "den": invalid_total, "pct": _pct(invalid_ready_leaks, invalid_total)},
        },
        "latency": {
            "all_median_ms": round(statistics.median(latencies_all), 1) if latencies_all else None,
            "all_p95_ms": _percentile(latencies_all, 95.0),
            "all_max_ms": round(max(latencies_all), 1) if latencies_all else None,
            "llm_cold_start_ms": round(latencies_llm[0], 1) if latencies_llm else None,
            "llm_warm_avg_ms": round(sum(warm_llm) / len(warm_llm), 1) if warm_llm else None,
            "llm_median_ms": round(statistics.median(latencies_llm), 1) if latencies_llm else None,
            "llm_p95_ms": _percentile(latencies_llm, 95.0),
            "llm_max_ms": round(max(latencies_llm), 1) if latencies_llm else None,
            "timeout_count": timeout_count,
        },
        "repairs": {
            "cases_requiring_repair": repair_cases,
            "successful_repairs": repair_success,
            "failed_repairs": repair_fail,
            "average_repair_attempts": round(total_repairs / executed, 3) if executed else 0.0,
        },
        "results": case_results,
    }

    out_dir = repo_root / "backend" / "tests" / "benchmarks" / "results"
    out_dir.mkdir(parents=True, exist_ok=True)
    safe_model = active_model.replace(":", "_").replace("/", "_")
    out_path = out_dir / f"day4_master_benchmark_{active_provider}_{safe_model}.json"
    out_path.write_text(json.dumps(summary, indent=2), encoding="utf-8")

    print(f"BENCHMARK COMPLETE: {out_path}")
    print(json.dumps({k: v for k, v in summary.items() if k != "results"}, indent=2))
    failed_items = [r for r in case_results if not r.get("passed")]
    if failed_items:
        print("FAILED CASES:", json.dumps(failed_items, indent=2))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
