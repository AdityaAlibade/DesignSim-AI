"""Repeatable Day 4 AI & Computer Vision benchmark runner computing all 20 benchmark metrics."""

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

BACKEND_ROOT = Path(__file__).resolve().parents[2]
if str(BACKEND_ROOT) not in sys.path:
    sys.path.insert(0, str(BACKEND_ROOT))

from app.ai.clarification import ModificationService  # noqa: E402
from app.ai.provider_factory import get_ai_provider  # noqa: E402
from app.ai.text_interpreter import TextInterpreter  # noqa: E402
from app.ai.vision_service import VisionService  # noqa: E402
from app.config import Settings, get_settings  # noqa: E402
from app.engineering.validator import validate_design_specification  # noqa: E402
from app.schemas.design import DesignSpecification  # noqa: E402


def _approx_match(actual: Any, expected: Any, tol: float = 1e-3) -> bool:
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


def _compute_latency_stats(latencies: list[float]) -> dict[str, Any]:
    if not latencies:
        return {
            "sample_count": 0,
            "avg_ms": None,
            "median_ms": None,
            "p95_ms": None,
            "cold_start_ms": None,
            "warm_avg_ms": None,
        }
    warm = latencies[1:] if len(latencies) > 1 else []
    return {
        "sample_count": len(latencies),
        "avg_ms": round(sum(latencies) / len(latencies), 1),
        "median_ms": round(statistics.median(latencies), 1),
        "p95_ms": _percentile(latencies, 95.0),
        "cold_start_ms": round(latencies[0], 1),
        "warm_avg_ms": round(sum(warm) / len(warm), 1) if warm else None,
    }


def _evaluate_missing_pr(
    expected_missing_sets: list[set[str]],
    actual_missing_sets: list[set[str]],
) -> tuple[float | None, float | None]:
    tp = fp = fn = 0
    for exp, act in zip(expected_missing_sets, actual_missing_sets):
        tp += len(exp & act)
        fp += len(act - exp)
        fn += len(exp - act)
    precision = round(100.0 * tp / (tp + fp), 2) if (tp + fp) > 0 else None
    recall = round(100.0 * tp / (tp + fn), 2) if (tp + fn) > 0 else None
    return precision, recall


def _finalize_with_engineering_validator(spec: DesignSpecification) -> DesignSpecification:
    checked = spec.model_copy(deep=True)
    if checked.status == "ready":
        val = validate_design_specification(checked)
        if not val.valid:
            checked.status = "invalid"
            checked.clarification_questions = val.errors
        else:
            checked = val.specification
    return checked


def run_benchmark(
    provider_name: str | None = None,
    model_name: str | None = None,
    categories: set[str] | None = None,
    write_results: bool = True,
) -> dict[str, Any]:
    repo_root = Path(__file__).resolve().parents[3]
    dataset_path = repo_root / "test-data" / "ai" / "benchmark_dataset.json"
    dataset = json.loads(dataset_path.read_text(encoding="utf-8"))

    settings: Settings = get_settings()
    active_provider_name = (provider_name or settings.ai_provider).strip().lower()
    if active_provider_name == "ollama":
        effective_settings = settings.model_copy(
            update={
                "ai_provider": "ollama",
                "ollama_model": model_name or settings.ollama_model or "gemma4:latest",
                "ai_timeout_seconds": max(settings.ai_timeout_seconds, 90),
            }
        )
    else:
        effective_settings = settings.model_copy(update={"ai_provider": active_provider_name})

    provider = get_ai_provider(provider_name=active_provider_name, settings=effective_settings)
    selected_categories = categories or {"text", "vision", "modification"}

    text_section: dict[str, Any] = {"executed": 0, "skipped": True}
    vision_section: dict[str, Any] = {"executed": 0, "skipped": True}
    mod_section: dict[str, Any] = {"executed": 0, "skipped": True}
    all_latencies: list[float] = []

    # 1. Text benchmark
    if "text" in selected_categories:
        interpreter = TextInterpreter(provider=provider)
        text_cases = dataset["text_cases"]
        latencies: list[float] = []
        raw_parse_ok = schema_ok = model_ok = param_ok = exact_ok = 0
        miss_total = miss_ok = conflict_total = conflict_ok = unsup_total = unsup_ok = 0
        hallucinated = repairs_triggered = repairs_succeeded = failures = 0
        exp_miss_sets: list[set[str]] = []
        act_miss_sets: list[set[str]] = []
        details: list[dict[str, Any]] = []

        for case in text_cases:
            exp = case["expected"]
            t0 = time.perf_counter()
            try:
                res = interpreter.interpret_text(case["prompt"])
                ms = (time.perf_counter() - t0) * 1000.0
                latencies.append(ms)
                all_latencies.append(ms)
                raw_parse_ok += 1
                schema_ok += 1
                spec = _finalize_with_engineering_validator(res.specification)
                if res.repair_attempts > 0:
                    repairs_triggered += 1
                    repairs_succeeded += 1
            except Exception as exc:
                ms = (time.perf_counter() - t0) * 1000.0
                failures += 1
                details.append({"id": case["id"], "ok": False, "error": str(exc), "ms": round(ms, 1)})
                continue

            params_dict = spec.parameters.model_dump()
            m_match = ("model_type" not in exp) or (spec.model_type == exp["model_type"])
            if m_match:
                model_ok += 1

            exp_params = exp.get("parameters") or {}
            p_match = all(_approx_match(params_dict.get(k), v) for k, v in exp_params.items()) if exp_params else True
            if p_match:
                param_ok += 1

            s_match = spec.status == exp.get("status")
            mat_match = ("material" not in exp) or (spec.material == exp["material"])
            unit_match = ("units" not in exp) or (spec.units == exp["units"])

            exp_miss = set(exp.get("missing_parameters") or [])
            act_miss = set(spec.missing_parameters)
            exp_miss_sets.append(exp_miss)
            act_miss_sets.append(act_miss)
            if exp_miss:
                miss_total += 1
                if exp_miss.issubset(act_miss) and spec.status == "needs_clarification":
                    miss_ok += 1
                # Hallucination check: filled a field marked as explicitly expected missing
                if any(params_dict.get(k) is not None for k in exp_miss):
                    hallucinated += 1
            if ("material" in exp and exp["material"] == "unspecified" and spec.material != "unspecified"):
                hallucinated += 1

            if exp.get("status") == "invalid":
                conflict_total += 1
                if spec.status in {"invalid", "needs_clarification"}:
                    conflict_ok += 1
            if exp.get("status") == "unsupported":
                unsup_total += 1
                if spec.status == "unsupported" and spec.model_type == "unsupported":
                    unsup_ok += 1

            full_match = bool(m_match and p_match and s_match and mat_match and unit_match and exp_miss.issubset(act_miss))
            if full_match:
                exact_ok += 1

            details.append(
                {
                    "id": case["id"],
                    "ok": full_match,
                    "ms": round(ms, 1),
                    "model": spec.model_type,
                    "status": spec.status,
                    "missing": spec.missing_parameters,
                }
            )

        miss_prec, miss_rec = _evaluate_missing_pr(exp_miss_sets, act_miss_sets)
        total = len(text_cases)
        text_section = {
            "skipped": False,
            "executed": total,
            "raw_json_parse_success_pct": round(100.0 * raw_parse_ok / max(1, total), 2),
            "final_schema_compliance_pct": round(100.0 * schema_ok / max(1, total), 2),
            "model_classification_accuracy_pct": round(100.0 * model_ok / max(1, total), 2),
            "required_parameter_accuracy_pct": round(100.0 * param_ok / max(1, total), 2),
            "exact_spec_match_pct": round(100.0 * exact_ok / max(1, total), 2),
            "missing_detection_accuracy_pct": round(100.0 * miss_ok / max(1, miss_total), 2) if miss_total else None,
            "missing_precision_pct": miss_prec,
            "missing_recall_pct": miss_rec,
            "conflict_invalid_detection_pct": round(100.0 * conflict_ok / max(1, conflict_total), 2) if conflict_total else None,
            "unsupported_detection_pct": round(100.0 * unsup_ok / max(1, unsup_total), 2) if unsup_total else None,
            "hallucination_rate_pct": round(100.0 * hallucinated / max(1, total), 2),
            "repair_frequency_pct": round(100.0 * repairs_triggered / max(1, total), 2),
            "repair_success_rate_pct": round(100.0 * repairs_succeeded / max(1, repairs_triggered), 2) if repairs_triggered else None,
            "provider_failure_rate_pct": round(100.0 * failures / max(1, total), 2),
            "latency": _compute_latency_stats(latencies),
            "details": details,
        }

    # 2. Vision benchmark (runs only when provider supports vision!)
    if "vision" in selected_categories:
        vision_cases = dataset["vision_cases"]
        if not getattr(provider, "supports_vision", False):
            vision_section = {
                "skipped": True,
                "executed": 0,
                "reason": f"Provider '{provider.provider_name}' does not support vision input.",
            }
        else:
            vision_service = VisionService(provider=provider)
            latencies = []
            raw_parse_ok = schema_ok = model_ok = param_ok = exact_ok = 0
            hallucinated = failures = 0
            details = []

            for case in vision_cases:
                img_path = repo_root / case["image_path"]
                exp = case["expected"]
                t0 = time.perf_counter()
                try:
                    vres = vision_service.interpret_image(img_path, additional_prompt=case.get("additional_prompt"))
                    ms = (time.perf_counter() - t0) * 1000.0
                    latencies.append(ms)
                    all_latencies.append(ms)
                    if vres.specification is None:
                        failures += 1
                        details.append({"id": case["id"], "ok": False, "error": vres.message, "ms": round(ms, 1)})
                        continue
                    raw_parse_ok += 1
                    schema_ok += 1
                    spec = _finalize_with_engineering_validator(vres.specification)
                except Exception as exc:
                    ms = (time.perf_counter() - t0) * 1000.0
                    failures += 1
                    details.append({"id": case["id"], "ok": False, "error": str(exc), "ms": round(ms, 1)})
                    continue

                params_dict = spec.parameters.model_dump()
                allowed_models = set(exp.get("allow_models") or ([exp["model_type"]] if "model_type" in exp else []))
                m_match = not allowed_models or (spec.model_type in allowed_models)
                if m_match:
                    model_ok += 1

                exp_params = exp.get("parameters") or {}
                p_match = all(_approx_match(params_dict.get(k), v) for k, v in exp_params.items()) if exp_params else True
                if p_match:
                    param_ok += 1

                allowed_statuses = set(exp.get("allow_statuses") or ([exp["status"]] if "status" in exp else []))
                s_match = not allowed_statuses or (spec.status in allowed_statuses)

                must_not_invent = exp.get("must_not_invent") or []
                if any(params_dict.get(k) is not None for k in must_not_invent):
                    hallucinated += 1
                    p_match = False

                exp_miss = set(exp.get("missing_parameters") or [])
                miss_match = exp_miss.issubset(set(spec.missing_parameters))

                full_match = bool(m_match and p_match and s_match and miss_match)
                if full_match:
                    exact_ok += 1

                details.append(
                    {
                        "id": case["id"],
                        "sketch_kind": case["sketch_kind"],
                        "ok": full_match,
                        "ms": round(ms, 1),
                        "model": spec.model_type,
                        "status": spec.status,
                        "params": {k: v for k, v in params_dict.items() if v is not None},
                    }
                )

            total_v = len(vision_cases)
            vision_section = {
                "skipped": False,
                "executed": total_v,
                "raw_json_parse_success_pct": round(100.0 * raw_parse_ok / max(1, total_v), 2),
                "final_schema_compliance_pct": round(100.0 * schema_ok / max(1, total_v), 2),
                "model_classification_accuracy_pct": round(100.0 * model_ok / max(1, total_v), 2),
                "required_parameter_accuracy_pct": round(100.0 * param_ok / max(1, total_v), 2),
                "exact_spec_match_pct": round(100.0 * exact_ok / max(1, total_v), 2),
                "hallucination_rate_pct": round(100.0 * hallucinated / max(1, total_v), 2),
                "provider_failure_rate_pct": round(100.0 * failures / max(1, total_v), 2),
                "latency": _compute_latency_stats(latencies),
                "details": details,
            }

    # 3. Modification benchmark
    if "modification" in selected_categories:
        mod_service = ModificationService(provider=provider)
        baseline = DesignSpecification.model_validate(dataset["modification_baseline"])
        mod_cases = dataset["modification_cases"]
        latencies = []
        target_ok = preserved_ok = status_ok = failures = schema_ok = 0
        details = []

        for case in mod_cases:
            exp = case["expected"]
            t0 = time.perf_counter()
            try:
                updated, _ = mod_service.apply_modification(baseline, case["instruction"])
                ms = (time.perf_counter() - t0) * 1000.0
                latencies.append(ms)
                schema_ok += 1
                updated = _finalize_with_engineering_validator(updated)
            except Exception as exc:
                ms = (time.perf_counter() - t0) * 1000.0
                failures += 1
                details.append({"id": case["id"], "ok": False, "error": str(exc), "ms": round(ms, 1)})
                continue

            s_match = updated.status == exp.get("status")
            if s_match:
                status_ok += 1

            up_params = updated.parameters.model_dump()
            base_params = baseline.parameters.model_dump()
            changed_ok = True
            for k, v in (exp.get("changed") or {}).items():
                if not _approx_match(up_params.get(k), v):
                    changed_ok = False
            if "changed_material" in exp and updated.material != exp["changed_material"]:
                changed_ok = False
            if s_match and changed_ok:
                target_ok += 1

            pres_fields = exp.get("preserved") or []
            pres_match = True
            for pf in pres_fields:
                if pf == "material":
                    if updated.material != baseline.material:
                        pres_match = False
                elif not _approx_match(up_params.get(pf), base_params.get(pf)):
                    pres_match = False
            if pres_match:
                preserved_ok += 1

            full_match = bool(s_match and changed_ok and pres_match)
            details.append({"id": case["id"], "ok": full_match, "ms": round(ms, 1), "status": updated.status})

        total_m = len(mod_cases)
        mod_section = {
            "skipped": False,
            "executed": total_m,
            "final_schema_compliance_pct": round(100.0 * schema_ok / max(1, total_m), 2),
            "modification_target_accuracy_pct": round(100.0 * target_ok / max(1, total_m), 2),
            "unchanged_parameter_preservation_pct": round(100.0 * preserved_ok / max(1, total_m), 2),
            "status_accuracy_pct": round(100.0 * status_ok / max(1, total_m), 2),
            "provider_failure_rate_pct": round(100.0 * failures / max(1, total_m), 2),
            "latency": _compute_latency_stats(latencies),
            "details": details,
        }

    report: dict[str, Any] = {
        "executed_at_utc": datetime.now(timezone.utc).isoformat(),
        "provider": provider.provider_name,
        "model": provider.model_name,
        "supports_vision": bool(getattr(provider, "supports_vision", False)),
        "dataset_version": dataset.get("dataset_version", "day4-v1.0"),
        "prompt_version": "day4-v1",
        "text": text_section,
        "vision": vision_section,
        "modification": mod_section,
        "overall_ai_latency": _compute_latency_stats(all_latencies),
    }

    if write_results:
        out_dir = Path(__file__).resolve().parent / "results"
        out_dir.mkdir(parents=True, exist_ok=True)
        safe_model = (provider.model_name or "unknown").replace(":", "_")
        json_path = out_dir / f"benchmark_{provider.provider_name}_{safe_model}.json"
        json_path.write_text(json.dumps(report, indent=2), encoding="utf-8")
        report["result_file"] = str(json_path)

    return report


def main() -> None:
    parser = argparse.ArgumentParser(description="DesignSim AI Day 4 Benchmark Runner")
    parser.add_argument("--provider", default=None, help="ollama | mock | gemini")
    parser.add_argument("--model", default=None, help="Model override for ollama")
    parser.add_argument(
        "--categories",
        default="text,vision,modification",
        help="Comma-separated subset: text,vision,modification",
    )
    args = parser.parse_args()
    cats = {c.strip().lower() for c in args.categories.split(",") if c.strip()}
    result = run_benchmark(provider_name=args.provider, model_name=args.model, categories=cats)
    summary = {
        "provider": result["provider"],
        "model": result["model"],
        "result_file": result.get("result_file"),
        "text": {k: v for k, v in result["text"].items() if k != "details"},
        "vision": {k: v for k, v in result["vision"].items() if k != "details"},
        "modification": {k: v for k, v in result["modification"].items() if k != "details"},
        "overall_ai_latency": result["overall_ai_latency"],
    }
    print(json.dumps(summary, indent=2))


if __name__ == "__main__":
    main()
