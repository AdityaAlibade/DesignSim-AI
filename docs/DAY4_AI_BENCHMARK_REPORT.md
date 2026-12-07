# DesignSim AI — Day 4 AI & Computer Vision Benchmark Report (Consolidated Master + Member 3)

**Author**: Master Verification Lead & Member 3 — Pawan Ghule  
**Live Provider Evaluated**: `ollama` — **`gemma4:latest`** (`dc35e8d9c606`, `7.5B`, `Q4_K_M`, capabilities: `completion`, `vision`, `audio`, `tools`, `thinking`)  
**Gemini Provider**: **NOT CONFIGURED** (`GEMINI_API_KEY` and `GEMINI_MODEL` absent in `.env`)  
**Master 60-Case Runner**: [benchmark_day4.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/scripts/benchmark_day4.py)  
**Master 60-Case Dataset**: [benchmark_dataset_v1.json](file:///c:/Users/aliba/Desktop/DesignSim-AI/test-data/benchmarks/day4/benchmark_dataset_v1.json) (`dataset_version = day4-master-v1.0`)  
**Master Artifact**: [day4_master_benchmark_ollama_gemma4_latest.json](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/tests/benchmarks/results/day4_master_benchmark_ollama_gemma4_latest.json)  
**Member 3 36-Case Artifact**: [benchmark_ollama_gemma4_latest.json](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/tests/benchmarks/results/benchmark_ollama_gemma4_latest.json)

---

## 1. Master 60-Case Benchmark: Before vs After Master Fix

Running the independent 60-case `day4-master-v1.0` dataset (`15` complete text, `10` unit/material, `10` incomplete/ambiguous, `10` invalid/unsupported, `10` contextual modification, `5` sketch vision) revealed:
- `_INLINE_CONFLICT_DIM_PATTERN` in [clarification.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/clarification.py) falsely collided on `"outer diameter"` vs `"inner bore diameter"` in `circular_flange` prompts (`T11`, `T12`).
- Complete non-vague specs with non-empty advisory text (`T11`, `U04`) remained locked in `needs_clarification` despite zero missing fields.
- `"abs"` collapsed to `"plastic"` in [material_normalizer.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/material_normalizer.py), losing ABS density (`1040.0 kg/m³`).

| Metric | Before Fix (`task-2427`) | After Fix (`task-2450`) | Target |
|---|---|---|---|
| **Executed / Total / Blocked** | `60 / 60 / 0` | `60 / 60 / 0` | — |
| **End-to-End Semantic Success** | `49 / 60` (`81.67%`) | **`54 / 60` (`90.0%`)** | — |
| **First-Attempt Schema Validity** | `60 / 60` (`100.0%`) | **`60 / 60` (`100.0%`)** | — |
| **Final Schema Validity** | `60 / 60` (`100.0%`) | **`60 / 60` (`100.0%`)** | >= 95% |
| **Model Type Accuracy** | `36 / 37` (`97.3%`) | **`36 / 37` (`97.3%`)** | >= 90% |
| **Parameter Accuracy (field-level)** | `148 / 148` (`100.0%`) | **`148 / 148` (`100.0%`)** | — |
| **Whole-Case Parameter Correctness** | `15 / 15` (`100.0%`) | **`15 / 15` (`100.0%`)** | >= 90% |
| **Status Accuracy** | `57 / 60` (`95.0%`) | **`60 / 60` (`100.0%`)** | — |
| **Clarification Accuracy** | `9 / 10` (`90.0%`) | **`9 / 10` (`90.0%`)** | >= 90% |
| **Modification Accuracy** | `9 / 10` (`90.0%`) | **`9 / 10` (`90.0%`)** | >= 90% |
| **Sketch Accuracy (N=5 synthetic smoke set)** | `5 / 5` (`100.0%`) | **`5 / 5` (`100.0%`)** | >= 80% |
| **Invalid-Ready Rate** | `0 / 10` (`0.0%`) | **`0 / 10` (`0.0%`)** | 0% |

---

## 2. Detailed Latency & Repair Statistics (`task-2450`, Warm GPU Execution)

- **All Executed Cases (`N = 60`, includes 10 deterministic ms modifications)**:
  - Median Latency: `1623.8 ms` | P95 Latency: `2585.9 ms` | Maximum Latency: `3248.0 ms` | Timeout Count: `0`
- **Live LLM Calls (`N = 50`: Text + Vision)**:
  - First / Cold Call Latency in Run: `1731.9 ms` (note: separate fresh-process cold model load measured earlier by Member 3 in `task-2079` was `20927.7 ms`)
  - Warm Average Latency: `1853.0 ms` | LLM Median: `1734.5 ms` | LLM P95: `2710.0 ms` | LLM Max: `3248.0 ms`
- **Repair Statistics**:
  - Cases Requiring Repair: `0` | Successful Repairs: `0` | Failed Repairs: `0` | Average Repair Attempts: `0.0` (strict JSON schema grammar succeeded on attempt 1 across all 60 cases).

---

## 3. Honest Failure & Limitation Breakdown (`task-2450`)

- **5 Exact-String Synonym Misses (Valid Shared Contract Behavior)**:
  - `T03`, `T09`, `U02`, `M06`: Returned `"steel"`, whereas dataset expected `"mild_steel"` (`materials.py` maps both `"steel"` and `"mild_steel"` identically to `7850 kg/m³`).
  - `C08`: Returned `missing_parameters: ["bore_diameter"]`, whereas dataset expected `["inner_diameter"]` (`circular_flange` accepts either key).
- **1 Lexical Model Classification Choice**:
  - `T06` (`"Create a brass solid block of length 110 mm, width 55 mm, height 35 mm."`): Returned `rectangular_plate` (`110x55x35`, `brass`, identical solid volume `211,750 mm³`) instead of `box`.
- **Scope Limitations**:
  - All 5 Vision cases (`S01–S05`) in `day4-master-v1.0` and all 10 Vision cases (`V01–V10`) in Member 3's `benchmark_dataset.json` (where `V08` & `V10` missed small bitmap labels and safely returned `needs_clarification`, `80.0%` param extraction) are synthetic images, not scanned human CAD drawings.
  - Gemini comparison remains **NOT CONFIGURED**.
