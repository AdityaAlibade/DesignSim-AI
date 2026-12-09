# DesignSim AI — Day 5 AI & Computer Vision Benchmark Report

**Author**: Member 3 — Pawan Ghule (AI & Computer Vision Developer)  
**Day 5 Dataset**: [benchmark_dataset_v2.json](file:///c:/Users/aliba/Desktop/DesignSim-AI/test-data/benchmarks/day5/benchmark_dataset_v2.json) (`day5-v2.0`, `80` cases)  
**Day 5 Runner**: [benchmark_day5.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/scripts/benchmark_day5.py)  
**Live Artifact**: [day5_benchmark_ollama_gemma4_latest.json](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/tests/benchmarks/results/day5_benchmark_ollama_gemma4_latest.json)  
**Mock Artifact**: [day5_benchmark_mock_deterministic-mock.json](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/tests/benchmarks/results/day5_benchmark_mock_deterministic-mock.json)

---

## 1. Day 4 (`60`-Case) vs Day 5 Baseline (`80`-Case) vs Day 5 Final (`80`-Case)

*Note*: Day 4 used `day4-master-v1.0` (`60` cases) and `day5` expanded to `day5-v2.0` (`80` cases adding percentage targets, explicit `(x,y)` hole moves, multi-round clarification, blank/combined sketches, and mixed-unit downscale cases); differences reflect both expanded dataset difficulty and Day 5 fixes (`BUG-M3-001`..`BUG-M3-009`).

| Metric | Day 4 Master (`60` cases, `gemma4:latest`) | Day 5 Baseline (`day5-v2.0`, Pre-Fix `gemma4:latest`) | Day 5 Final (`day5-v2.0`, Post-Fix `gemma4:latest`) | Day 5 Acceptance Target |
|---|---|---|---|---|
| **First-Pass Schema Validity** | `60 / 60` (`100.0%`) | `80 / 80` (`100.0%`) | **`80 / 80` (`100.0%`)** | >= 95% |
| **Final Schema Validity** | `60 / 60` (`100.0%`) | `80 / 80` (`100.0%`) | **`80 / 80` (`100.0%`)** | `100%` (Automated) |
| **Repair Success Rate** | N/A (`0` needed) | N/A (`0` needed) | **N/A (`0` needed)** | Bounded <= 2 |
| **Geometry Classification Accuracy** | `36 / 37` (`97.3%`) | `63 / 64` (`98.44%`) | **`63 / 64` (`98.44%`)** | — |
| **Required Parameter Field Accuracy** | `148 / 148` (`100.0%`) | `143 / 152` (`94.08%`) | **`148 / 152` (`97.37%`)** (`+3.29 pp` vs Baseline) | — |
| **Exact Complete Text Spec Accuracy** | `15 / 15` (`100.0%` params) | `13 / 15` (`86.67%`) | **`15 / 15` (`100.0%`)** (`+13.33 pp`) | >= 95% |
| **Status Accuracy** | `60 / 60` (`100.0%`) | `76 / 80` (`95.0%`) | **`78 / 80` (`97.5%`)** (`+2.5 pp`) | — |
| **Contextual Modification (Exact)** | `9 / 10` (`90.0%`) | `15 / 15` (`100.0%`) | **`15 / 15` (`100.0%`)** | >= 95% |
| **Requested Changes / Preserved Fields** | `9 / 10` / — | `15 / 15` / `90 / 90` | **`15 / 15` (`100%`) / `90 / 90` (`100%`)** | `0` unintended edits |
| **Multi-Round Clarification Accuracy** | — (`clar=9/10` single-turn) | `5 / 5` (`100.0%`) | **`5 / 5` (`100.0%`)** | — |
| **Digital Sketch Accuracy** | `5 / 5` (smaller subset) | `8 / 12` (`66.67%`) | **`8 / 12` (`66.67%`)** | >= 85% (**Unmet**) |
| **Handwritten-Style Sketch Accuracy** | `1 / 1` (Member 3 Day 4 set) | `1 / 1` (`100.0%`) | **`1 / 1` (`100.0%`)** *(Synthetic `n=1` only)* | Measure separately |
| **Hallucinated Required Dimensions** | `0 / 10` (`0.0%`) | `0 / 13` (`0.0%`) | **`0 / 13` (`0.0%`)** | `0` observed |
| **Unsafe False-Ready Cases** | `0 / 10` (`0.0%`) | `1 / 29` (`3.45%`, `A07`) | **`1 / 29` (`3.45%`, `V07` sketch)** *(0/20 on text/mod)* | `0` observed |

---

## 2. Live Ollama (`gemma4:latest`) Remaining Failure Analysis (`4 / 80`)

| Case ID | Image Fixture | Actual Output | Safe/Unsafe Outcome | Explanation |
|---|---|---|---|---|
| `V07` | `synthetic_conflicting_dims_sketch.png` | `rectangular_plate`, `ready`, `100x60x5` | **Unsafe False-Ready (`1/29`)** | `gemma4:latest` stochastically selected `100` instead of flagging the conflicting length labels (`100` vs `120`) inside the PNG. |
| `V08` | `synthetic_l_bracket_80x50x60x5.png` | `l_bracket`, `needs_clarification`, missing `length, height` | Safe (no CAD) | Small L-bracket edge dimension text missed; refused to invent values. |
| `V10` | `synthetic_explicit_holes_mounting_plate.png` | `mounting_plate`, `needs_clarification`, missing `thickness` | Safe (no CAD) | Missed fine coordinate text & `"t=5 mm"` annotation cleanly without fabricating. |
| `V13` | `synthetic_mounting_plate_sketch.png` | `rectangular_plate`, `needs_clarification`, missing `thickness`, `hole_count=2` | Safe (no CAD) | Missed bitmap hole labels & thickness cleanly without fabricating. |

---

## 3. Separate Deterministic Mock Evaluation (`mock` / `deterministic-mock`)

- **Executed / Blocked**: `66 / 80` executed (`14` vision-requiring sketches deterministically blocked with `supports_vision=False`; blank quality guard `V11` ran OpenCV gate cleanly and passed).
- **Exact Modification Accuracy**: `15 / 15` (`100.0%`, `90/90` preserved fields); **Clarification**: `5 / 5` (`100.0%`).
- **Text Extraction**: `6 / 15` complete text (`MockAIProvider` is a narrow keyword stub used exclusively for offline transport/schema tests and never mixed with live AI metrics).

**Reproduction Commands**:
```powershell
cd C:\Users\aliba\Desktop\DesignSim-AI
.\backend\.venv\Scripts\python.exe backend\scripts\benchmark_day5.py --provider ollama --model gemma4:latest
.\backend\.venv\Scripts\python.exe backend\scripts\benchmark_day5.py --provider mock
```
