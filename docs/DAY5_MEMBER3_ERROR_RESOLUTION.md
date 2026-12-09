# DesignSim AI — Day 5 Member 3 Error Resolution Log

**Owner**: Member 3 — Pawan Ghule (AI & Computer Vision Developer)  
**Scope**: Complete reproduction, root-cause diagnosis, implemented fixes, and automated verification of all Member 3 Day 5 defects.

---

## 1. Summary of Resolved Defects (`9` Total: `2` P0, `5` P1, `1` P2 + Dataset/Runner)

1. **`BUG-M3-001` (P0 — Percentage Target Scaling)**: Fixed `"Set thickness to 50% of its current value."` previously setting `thickness=50.0 mm` because `_EDIT_DIM_PATTERN` matched `50` before `%`. Added `(?!\s*(?:%|percent\b))` negative lookahead + `_ABSOLUTE_PERCENT_OF_PATTERN` in [clarification.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/clarification.py). Verified: `5.0 -> 2.5 mm`.
2. **`BUG-M3-002` (P1 — Explicit `(x,y)` Hole Coordinate Move & Schema)**: Added `_HOLE_AT_COORD_EDIT_PATTERN` and `det_patch.operation == "clarify"` handling in [clarification.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/clarification.py), plus added `"hole_positions"` to `_MODIFICATION_PATCH_OLLAMA_SCHEMA["properties"]` in [ollama_service.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/ollama_service.py).
3. **`BUG-M3-003` (P1 — Vague Adverbs & Cross-Shape Alias Conflicts)**: Expanded `_VAGUE_COMPARATIVE_PATTERN` cleanly (preserving `"Reduce thickness by half."`) and enforced uniform `thickness != height` & `inner_diameter != bore_diameter` conflict detection in `detect_semantic_conflicts`.
4. **`BUG-M3-004` (P1 — Vision Repair Telemetry & Async Thread Offload)**: Exposed `repair_attempts: int = 0` on `VisionInterpretationResult` ([vision_service.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/vision_service.py)) and offloaded synchronous provider calls in `TextInterpreter.ainterpret_text` ([text_interpreter.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/text_interpreter.py)) via `asyncio.to_thread`. Preserved HTTP `503` on provider exceptions (`test_api.py` compatibility) and HTTP `504` on native `TimeoutError`.
5. **`BUG-M3-005` (P1 — Clarification Vague Guard & Model Switch)**: Added early vague-answer guard (`_VAGUE_COMPARATIVE_PATTERN`) and explicit model-type switch detection (`_detect_explicit_model_switch`) inside `ClarificationService.apply_clarification`.
6. **`BUG-M3-006` (P1 — `box` `height` Prompt Rule)**: Separated `"box": length, width, height` from `"rectangular_plate"` inside `SYSTEM_INSTRUCTION` ([prompt_templates.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/prompt_templates.py)), fixing all `box` height extractions (`T07`, `T14`, `U09`).
7. **`BUG-M3-007` (P1 — Mixed-Unit `m -> mm` Scaling Recovery)**: Updated `normalize_units_to_mm` ([unit_normalizer.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/unit_normalizer.py)) so mixed-unit inputs preserve `canonical_factor` when scaling fields expressed in declared top-level units (`U02`, `U07`).
8. **`BUG-M3-008` (P0 — Shorthand Triplet Conflicts & Blank/Complete Sketch Status)**: Added `_SHORTHAND_TRIPLET_PATTERN` to `_detect_inline_prompt_conflicts` (`A07`), `_CONFLICT_ADVISORY_PATTERN` for non-conflict sketch completion (`V02`), and blank-readability `needs_clarification` preservation (`V11`).
9. **`BUG-M3-009` (P2 — Day 5 80-Case Benchmark Suite)**: Built [benchmark_dataset_v2.json](file:///c:/Users/aliba/Desktop/DesignSim-AI/test-data/benchmarks/day5/benchmark_dataset_v2.json) and [benchmark_day5.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/scripts/benchmark_day5.py).

---

## 2. Unresolved Model Limitation Remaining Under Stabilization

- **Stochastic Conflicting Labels on Synthetic Sketch `V07`**: In `day5_benchmark_ollama_gemma4_latest.json`, `gemma4:latest` (`7.5B`, `Q4_K_M`) returned `length=100, status="ready"` on `synthetic_conflicting_dims_sketch.png` instead of flagging conflict (`1 / 29` non-ready benchmark cases; `3 / 12` other digital bitmap sketches `V08`, `V10`, `V13` missed small bitmap dimension text and safely returned `needs_clarification`). Because no deterministic pixel OCR is trusted for uncalibrated labels, this remains a documented vision model capability ceiling rather than masked via pixel-guessing.
