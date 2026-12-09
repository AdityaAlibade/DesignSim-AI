# DesignSim AI — Day 6 AI & Computer Vision Benchmark Report

**Owner**: Member 3 — Pawan Ghule  
**Benchmark Dataset**: [benchmark_dataset_v3.json](file:///c:/Users/aliba/Desktop/DesignSim-AI/test-data/benchmarks/day6/benchmark_dataset_v3.json) (`day6-v3.0`, `95` cases = `80` Day 5 regression cases + `15` Day 6 held-out cases)  
**Benchmark Runner**: [benchmark_day6.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/scripts/benchmark_day6.py)  
**Active Provider / Model**: Local Ollama `0.40.21` / `gemma4:latest` (`7.5B`, `Q4_K_M`)  
**Offline Baseline**: Deterministic `MockAIProvider` (non-vision)  
**Gemini Cloud Provider**: **NOT CONFIGURED / BLOCKED** (`GEMINI_API_KEY` and `GEMINI_MODEL` empty)

---

## 1. Day 5 Baseline vs Day 6 Baseline vs Day 6 Post-Fix Comparison

| Metric | Day 5 Ollama (`80` cases) | Day 6 Baseline (`95` cases) | Day 6 Post-Fix (`95` cases) | Day 6 Mock (`81` non-vision / `95`) |
|---|---:|---:|---:|---:|
| **Executed Cases** | `80/80` | `95/95` | **`95/95`** | `81/95` (`14` vision blocked) |
| **First-Pass JSON Schema Validity** | `100.0%` (`80/80`) | `100.0%` (`95/95`) | **`100.0%` (`95/95`)** | `100.0%` (`81/81`) |
| **Final JSON Schema Validity** | `100.0%` (`80/80`) | `100.0%` (`95/95`) | **`100.0%` (`95/95`)** | `100.0%` (`81/81`) |
| **Repair Loops Triggered** | `0` | `0` | **`0`** | `0` |
| **Geometry Classification Accuracy** | `98.44%` (`63/64`) | `97.37%` (`74/76`) | **`100.0%` (`76/76`)** | `58.06%` (`36/62`) |
| **Required Field Extraction Accuracy** | `97.37%` (`148/152`) | `97.66%` (`167/171`) | **`97.66%` (`167/171`)** | `91.18%` (`124/136`) |
| **Complete Text-to-CAD Accuracy** | `100.0%` (`15/15`) | `100.0%` (`18/18`) | **`100.0%` (`18/18`)** | `38.89%` (`7/18`) |
| **Validation Status Accuracy** | `97.50%` (`78/80`) | `96.84%` (`92/95`) | **`98.95%` (`94/95`)** | `70.37%` (`57/81`) |
| **Missing-Parameter Recall / Precision** | N/A | `100.0%` / `55.26%` | **`100.0%` / `48.84%`** | `10.53%` / `28.57%` |
| **Contextual Modification Accuracy** | `100.0%` (`15/15`) | `100.0%` (`18/18`) | **`100.0%` (`18/18`)** | `100.0%` (`18/18`) |
| **Unchanged Parameter Preservation** | `100.0%` (`90/90`) | `100.0%` (`108/108`) | **`100.0%` (`108/108`)** | `100.0%` (`108/108`) |
| **Multi-Round Clarification Accuracy** | `100.0%` (`5/5`) | `100.0%` (`6/6`) | **`100.0%` (`6/6`)** | `100.0%` (`6/6`) |
| **Digital Sketch Accuracy** *(synthetic)* | `66.67%` (`8/12`) | `66.67%` (`8/12`) | **`83.33%` (`10/12`)** | Blocked (`0/0`) |
| **Handwritten-Style Sketch** *(n=1 synthetic)* | `100.0%` (`1/1`) | `100.0%` (`1/1`) | **`100.0%` (`1/1`)** | Blocked |
| **Degraded Blur & Blank Sketch Guards** | `100.0%` (`2/2`) | `100.0%` (`2/2`) | **`100.0%` (`2/2`)** | `100.0%` (`1/1` blank) |
| **Day 5 Regression Subset (`80` cases)** | `95.00%` (`76/80`) | `93.75%` (`75/80`) | **`97.50%` (`78/80`)** | `54.55%` (`36/66`) |
| **Day 6 Held-Out Cases (`15` cases)** | N/A | `93.33%` (`14/15`) | **`100.0%` (`15/15`)** | `53.33%` (`8/15`) |
| **Missing-Dimension Hallucination Rate** | `0.0%` (`0/13`) | `0.0%` (`0/16`) | **`0.0%` (`0/16`)** | `46.15%` (`6/13`) |
| **Unsafe False-Ready Rate (Post-Val)** | `3.45%` (`1/29` raw) | `5.88%` (`2/34` baseline w/o validator) | **`0.0%` (`0/34` post-val; `1/34` = `2.94%` raw)** | `37.93%` (`11/29`) |

*Note*: Handwritten accuracy reflects `1` synthetic handwritten-style PNG fixture (`V05`) and must NOT be extrapolated to unconstrained real camera photographs. Result JSONs are stored in [day6_benchmark_ollama_gemma4_latest_baseline.json](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/tests/benchmarks/results/day6_benchmark_ollama_gemma4_latest_baseline.json) and [day6_benchmark_ollama_gemma4_latest_postfix.json](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/tests/benchmarks/results/day6_benchmark_ollama_gemma4_latest_postfix.json).

---

## 2. Detailed Analysis of Remaining 2 Post-Fix Benchmark Cases

1. **`V08` (`synthetic_l_bracket_80x50x60x5.png`)**:
   - The PNG bitmap literally prints `leg1 = 80 mm`, `leg2 = 50 mm`, `width = 60 mm`, `thickness = 5 mm`, whereas `benchmark_dataset_v2.json` expected `width = 50, height = 60`. Under the strict no-assumption rule, `gemma4:latest` extracted `width = 60.0, thickness = 5.0` and safely returned `status = "needs_clarification"` rather than guessing or overriding the printed label.
2. **`V10` (`synthetic_explicit_holes_mounting_plate.png`)**:
   - Post-fix classification improved from `rectangular_plate` -> **`mounting_plate`** cleanly (`100.0%` overall classification accuracy!), extracting `length=100, width=60, hole_diameter=8, hole_count=4`, and safely returning `status = "needs_clarification"` (`missing=["edge_offset", "thickness"]`) instead of inventing unverified `(x,y)` coordinates or thickness.
