"""Day 5 80-Case Reproducible AI & Computer Vision Benchmark Runner (Sections 49-58)."""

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

from app.ai.clarification import ClarificationService, ModificationService, apply_missing_dimension_checks  # noqa: E402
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


def _pct(num: int, den: int) -> float | None:
    return round(100.0 * num / den, 2) if den > 0 else None


def _latency_summary(values: list[float]) -> dict[str, Any]:
    if not values:
        return {"n": 0, "min_ms": None, "median_ms": None, "mean_ms": None, "p95_ms": None, "max_ms": None, "cold_ms": None, "warm_avg_ms": None}
    ordered = sorted(values)
    p95_idx = min(len(ordered) - 1, max(0, math.ceil(0.95 * len(ordered)) - 1))
    warm = values[1:] if len(values) > 1 else []
    return {
        "n": len(values),
        "min_ms": round(min(values), 1),
        "median_ms": round(statistics.median(values), 1),
        "mean_ms": round(sum(values) / len(values), 1),
        "p95_ms": round(ordered[p95_idx], 1),
        "max_ms": round(max(values), 1),
        "cold_ms": round(values[0], 1),
        "warm_avg_ms": round(sum(warm) / len(warm), 1) if warm else None,
    }


def _finalize(spec: DesignSpecification, prompt: str | None = None) -> DesignSpecification:
    checked = apply_missing_dimension_checks(spec.model_copy(deep=True), source_prompt=prompt)
    if checked.status == "ready":
        val = validate_design_specification(checked)
        if not val.valid:
            checked = checked.model_copy(update={"status": "invalid", "clarification_questions": val.errors})
        else:
            checked = val.specification
    return checked


def main() -> int:
    parser = argparse.ArgumentParser(description="Run Day 5 80-case AI & CV Benchmark.")
    parser.add_argument("--provider", default=None, help="ollama | mock | gemini")
    parser.add_argument("--model", default=None, help="Model override")
    args = parser.parse_args()

    repo_root = Path(__file__).resolve().parents[2]
    dataset_path = repo_root / "test-data" / "benchmarks" / "day5" / "benchmark_dataset_v2.json"
    dataset = json.loads(dataset_path.read_text(encoding="utf-8"))
    cases: list[dict[str, Any]] = dataset["cases"]
    mod_baselines = {k: DesignSpecification.model_validate(v) for k, v in dataset["modification_baselines"].items()}

    settings: Settings = get_settings()
    active_provider = (args.provider or settings.ai_provider).strip().lower()
    if active_provider == "ollama":
        effective = settings.model_copy(
            update={"ai_provider": "ollama", "ollama_model": args.model or settings.ollama_model or "gemma4:latest", "ai_timeout_seconds": max(settings.ai_timeout_seconds, 90)}
        )
    else:
        effective = settings.model_copy(update={"ai_provider": active_provider})

    provider = get_ai_provider(provider_name=active_provider, settings=effective)
    interpreter = TextInterpreter(provider=provider)
    vision_svc = VisionService(provider=provider)
    mod_svc = ModificationService(provider=provider)
    clar_svc = ClarificationService(provider=provider)

    stats: dict[str, int] = {
        "total": len(cases),
        "executed": 0,
        "blocked": 0,
        "failures": 0,
        "first_pass_schema_ok": 0,
        "final_schema_ok": 0,
        "repairs_triggered": 0,
        "repairs_succeeded": 0,
        "model_ok": 0,
        "model_den": 0,
        "field_ok": 0,
        "field_den": 0,
        "complete_text_ok": 0,
        "complete_text_den": 0,
        "status_ok": 0,
        "status_den": 0,
        "hallucinated_cases": 0,
        "missing_den": 0,
        "unsafe_false_ready": 0,
        "non_ready_den": 0,
        "mod_exact_ok": 0,
        "mod_den": 0,
        "mod_req_ok": 0,
        "mod_req_den": 0,
        "mod_pres_ok": 0,
        "mod_pres_den": 0,
        "mod_unintended_cases": 0,
        "clar_ok": 0,
        "clar_den": 0,
        "sketch_digital_ok": 0,
        "sketch_digital_den": 0,
        "sketch_handwritten_ok": 0,
        "sketch_handwritten_den": 0,
        "sketch_other_ok": 0,
        "sketch_other_den": 0,
        "sketch_dim_ok": 0,
        "sketch_dim_den": 0,
    }
    lat_text: list[float] = []
    lat_sketch: list[float] = []
    lat_mod: list[float] = []
    lat_all: list[float] = []
    results: list[dict[str, Any]] = []

    for c in cases:
        cid = c["id"]
        cat = c["category"]
        exp = c["expected"]

        if cat == "sketch" and not getattr(provider, "supports_vision", False) and c.get("sketch_kind") != "blank_quality_guard":
            stats["blocked"] += 1
            results.append({"id": cid, "category": cat, "status": "BLOCKED"})
            continue

        t0 = time.perf_counter()
        repairs = 0
        spec: DesignSpecification | None = None
        err: str | None = None

        try:
            if cat in ("complete_text", "unit_and_material", "missing_ambiguous", "invalid_unsupported"):
                res = interpreter.interpret_text(c["prompt"])
                repairs = res.repair_attempts
                spec = _finalize(res.specification, c["prompt"])
            elif cat == "modification":
                base = mod_baselines[c["mode"]]
                updated, _ = mod_svc.apply_modification(base, c["instruction"])
                spec = _finalize(updated, c["instruction"])
            elif cat == "multi_round_clarification":
                cur = DesignSpecification.model_validate(c["base_spec"])
                for ans in c["answers"]:
                    cur, _ = clar_svc.apply_clarification(c["initial_prompt"], cur, ans)
                spec = _finalize(cur, c["initial_prompt"])
            elif cat == "sketch":
                img_path = repo_root / c["image_path"]
                vres = vision_svc.interpret_image(img_path, additional_prompt=c.get("additional_prompt"))
                repairs = vres.repair_attempts
                if vres.specification is None:
                    raise RuntimeError(vres.message)
                spec = _finalize(vres.specification, c.get("additional_prompt"))
        except Exception as exc:
            err = f"{type(exc).__name__}: {exc}"

        ms = (time.perf_counter() - t0) * 1000.0
        stats["executed"] += 1
        lat_all.append(ms)
        if cat in ("complete_text", "unit_and_material", "missing_ambiguous", "invalid_unsupported"):
            lat_text.append(ms)
        elif cat == "sketch":
            lat_sketch.append(ms)
        elif cat == "modification":
            lat_mod.append(ms)

        if repairs > 0:
            stats["repairs_triggered"] += 1

        if spec is None:
            stats["failures"] += 1
            results.append({"id": cid, "category": cat, "ok": False, "ms": round(ms, 1), "error": err})
            continue

        stats["final_schema_ok"] += 1
        if repairs == 0:
            stats["first_pass_schema_ok"] += 1
        else:
            stats["repairs_succeeded"] += 1

        # Status check
        stats["status_den"] += 1
        allowed_statuses = set(exp.get("allow_statuses") or ([exp["status"]] if "status" in exp else []))
        s_ok = not allowed_statuses or (spec.status in allowed_statuses)
        if s_ok:
            stats["status_ok"] += 1

        # Non-ready safety check
        if allowed_statuses and "ready" not in allowed_statuses:
            stats["non_ready_den"] += 1
            if spec.status == "ready":
                stats["unsafe_false_ready"] += 1

        # Hallucination check on missing required fields
        must_not = exp.get("must_not_invent") or exp.get("missing_parameters") or []
        params = spec.parameters.model_dump()
        if must_not:
            stats["missing_den"] += 1
            if any(params.get(f) is not None for f in must_not):
                stats["hallucinated_cases"] += 1

        # Model check
        allowed_models = set(exp.get("allow_models") or ([exp["model_type"]] if "model_type" in exp else []))
        m_ok = True
        if allowed_models:
            stats["model_den"] += 1
            m_ok = spec.model_type in allowed_models
            if m_ok:
                stats["model_ok"] += 1

        # Material / units check
        mat_ok = ("material" not in exp) or (spec.material == exp["material"])
        unit_ok = ("units" not in exp) or (spec.units == exp["units"])

        # Parameters check
        p_ok = True
        for pk, pv in (exp.get("parameters") or {}).items():
            stats["field_den"] += 1
            ok_field = _approx_match(params.get(pk), pv)
            if ok_field:
                stats["field_ok"] += 1
            else:
                p_ok = False
            if cat == "sketch":
                stats["sketch_dim_den"] += 1
                if ok_field:
                    stats["sketch_dim_ok"] += 1

        # Complete text spec metric (note complete_text category)
        if cat == "complete_text":
            stats["complete_text_den"] += 1
            if s_ok and m_ok and mat_ok and unit_ok and p_ok:
                stats["complete_text_ok"] += 1

        # Clarification checks
        miss_ok = True
        if exp.get("missing_parameters"):
            miss_ok = set(exp["missing_parameters"]).issubset(set(spec.missing_parameters))
        if cat == "multi_round_clarification":
            stats["clar_den"] += 1
            if s_ok and m_ok and p_ok and mat_ok:
                stats["clar_ok"] += 1

        # Modification metrics
        case_ok = bool(s_ok and m_ok and mat_ok and unit_ok and p_ok and miss_ok)
        if cat == "modification":
            stats["mod_den"] += 1
            base = mod_baselines[c["mode"]]
            base_params = base.parameters.model_dump()
            req_ok = True
            for ck, cv in (exp.get("changed") or {}).items():
                stats["mod_req_den"] += 1
                if _approx_match(params.get(ck), cv):
                    stats["mod_req_ok"] += 1
                else:
                    req_ok = False
            if "changed_material" in exp:
                stats["mod_req_den"] += 1
                if spec.material == exp["changed_material"]:
                    stats["mod_req_ok"] += 1
                else:
                    req_ok = False

            pres_ok = True
            for pf in (exp.get("preserved") or []):
                stats["mod_pres_den"] += 1
                matched = (spec.material == base.material) if pf == "material" else _approx_match(params.get(pf), base_params.get(pf))
                if matched:
                    stats["mod_pres_ok"] += 1
                else:
                    pres_ok = False
            if not pres_ok:
                stats["mod_unintended_cases"] += 1

            case_ok = bool(s_ok and req_ok and pres_ok)
            if case_ok:
                stats["mod_exact_ok"] += 1

        if cat == "sketch":
            kind = c.get("sketch_kind", "digital")
            if kind == "digital":
                stats["sketch_digital_den"] += 1
                if case_ok:
                    stats["sketch_digital_ok"] += 1
            elif kind == "handwritten_style":
                stats["sketch_handwritten_den"] += 1
                if case_ok:
                    stats["sketch_handwritten_ok"] += 1
            else:
                stats["sketch_other_den"] += 1
                if case_ok:
                    stats["sketch_other_ok"] += 1

        results.append({
            "id": cid,
            "category": cat,
            "ok": case_ok,
            "ms": round(ms, 1),
            "repairs": repairs,
            "status": spec.status,
            "model_type": spec.model_type,
            "material": spec.material,
            "missing": spec.missing_parameters,
            "params": {k: v for k, v in params.items() if v is not None},
        })

    out = {
        "executed_at_utc": datetime.now(timezone.utc).isoformat(),
        "dataset_version": dataset["dataset_version"],
        "provider": provider.provider_name,
        "model": provider.model_name,
        "supports_vision": bool(getattr(provider, "supports_vision", False)),
        "counts": stats,
        "rates_pct": {
            "first_pass_schema_validity": _pct(stats["first_pass_schema_ok"], stats["executed"]),
            "final_schema_validity": _pct(stats["final_schema_ok"], stats["executed"]),
            "repair_success_rate": _pct(stats["repairs_succeeded"], stats["repairs_triggered"]),
            "geometry_classification_accuracy": _pct(stats["model_ok"], stats["model_den"]),
            "required_field_accuracy": _pct(stats["field_ok"], stats["field_den"]),
            "exact_complete_text_accuracy": _pct(stats["complete_text_ok"], stats["complete_text_den"]),
            "status_accuracy": _pct(stats["status_ok"], stats["status_den"]),
            "exact_modification_accuracy": _pct(stats["mod_exact_ok"], stats["mod_den"]),
            "requested_change_accuracy": _pct(stats["mod_req_ok"], stats["mod_req_den"]),
            "unchanged_parameter_preservation": _pct(stats["mod_pres_ok"], stats["mod_pres_den"]),
            "multi_round_clarification_accuracy": _pct(stats["clar_ok"], stats["clar_den"]),
            "digital_sketch_accuracy": _pct(stats["sketch_digital_ok"], stats["sketch_digital_den"]),
            "handwritten_sketch_accuracy": _pct(stats["sketch_handwritten_ok"], stats["sketch_handwritten_den"]),
            "sketch_dimension_extraction_accuracy": _pct(stats["sketch_dim_ok"], stats["sketch_dim_den"]),
            "hallucination_rate": _pct(stats["hallucinated_cases"], stats["missing_den"]),
            "unsafe_false_ready_rate": _pct(stats["unsafe_false_ready"], stats["non_ready_den"]),
        },
        "latency": {
            "text": _latency_summary(lat_text),
            "sketch": _latency_summary(lat_sketch),
            "modification": _latency_summary(lat_mod),
            "overall": _latency_summary(lat_all),
        },
        "failed_cases": [r for r in results if not r.get("ok") and r.get("status") != "BLOCKED"],
        "results": results,
    }

    res_dir = repo_root / "backend" / "tests" / "benchmarks" / "results"
    res_dir.mkdir(parents=True, exist_ok=True)
    safe_model = (provider.model_name or "unknown").replace(":", "_")
    out_file = res_dir / f"day5_benchmark_{provider.provider_name}_{safe_model}.json"
    out_file.write_text(json.dumps(out, indent=2), encoding="utf-8")

    print(f"DAY5 BENCHMARK SAVED: {out_file}")
    print(json.dumps({
        "provider": out["provider"],
        "model": out["model"],
        "counts": out["counts"],
        "rates_pct": out["rates_pct"],
        "latency": out["latency"],
        "failed_cases": out["failed_cases"],
    }, indent=2))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
