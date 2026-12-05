# DesignSim AI — Day 3 Member 3 Completion Report (AI & Computer Vision)

**Role**: Member 3 — AI & Computer Vision Developer  
**Date**: 2026-12-05  
**Scope**: `backend/app/ai/`, `backend/app/config.py`, `backend/tests/ai/`, `test-data/sketches/`, and Day 3 AI documentation.

---

## 1. Environment & Provider Verification

| Check | Observed Value |
|---|---|
| Python Runtime | `Python 3.14.0` (`backend\.venv\Scripts\python.exe`) |
| Dependency Integrity (`pip check`) | `No broken requirements found.` |
| Ollama CLI / Daemon | `0.40.21` at `http://127.0.0.1:11434` |
| Configured AI Provider | `AI_PROVIDER=ollama`, `OLLAMA_MODEL=gemma4:latest` |
| Installed Ollama Models | `gemma4:latest` (`completion`, `vision`, `audio`, `tools`, `thinking`), `qwen2.5:3b`, `llama3.1:8b`, `qwen2.5-coder:7b` |
| Gemini Provider Status | `NOT CONFIGURED` (`GEMINI_API_KEY` and `GEMINI_MODEL` unset — safely skipped; no key logged or invented) |

---

## 2. Day 3 Audit Gaps Resolved & Key Upgrades

1. **Contextual Modification Engine ([clarification.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/clarification.py), [diagnostics.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/diagnostics.py))**:
   - Upgraded `ModificationService` to support direct scalar changes, percentage scaling (`+25%`), compound relative deltas (`Increase thickness to 10 mm and length by 20 mm`), multi-field postfix dimensions (`150 mm long and 80 mm wide`), hole updates, unit normalization during edits (`0.8 cm -> 8.0 mm`), and material changes.
   - Added `ModificationPatch` Pydantic contract (`extra="forbid"`) + `_MODIFICATION_PATCH_OLLAMA_SCHEMA` in [ollama_service.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/ollama_service.py) for natural-language modifications requiring LLM extraction, enforced through `SCALAR_EDITABLE_FIELDS` allowlisting and bounded repair (`max_repair_attempts=2`).
   - Enforced deep-copy immutability (`base = existing_spec.model_copy(deep=True)`), vague comparative rejection (`"Make the plate bigger"` -> `needs_clarification`), negative value rejection (`-5 mm` -> `invalid`), and unsupported mechanical guards (`gear`, `threads`, `blind holes`, `chamfer`, `fillet` -> `unsupported`).
2. **Multi-Round Clarification Fix ([clarification.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/clarification.py))**:
   - Fixed a live-discovered bug in `apply_missing_dimension_checks`: `spec.missing_parameters` is now authoritatively recomputed from `detect_missing_parameters(spec)`, eliminating stale/hallucinated LLM `missing_parameters` entries when all required dimensions are present (fixed Case 4 L-bracket and Case 7 clarification transition to `status="ready"`).
   - Added dedicated `CLARIFICATION_SYSTEM_INSTRUCTION` and `MODIFICATION_SYSTEM_INSTRUCTION` in [prompt_templates.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/prompt_templates.py).
3. **Async Repair & Redacted Diagnostics ([text_interpreter.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/text_interpreter.py), [vision_service.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/vision_service.py), [config.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/config.py))**:
   - Fixed `TextInterpreter.ainterpret_text` so malformed JSON or validation errors trigger bounded async repair instead of bypassing repair; added `request_id` and `repair_attempts` metadata on `InterpretationResult`.
   - Added `AI_DEBUG_LOGGING` (`False` by default), `AIInvocationTrace`, `redact_sensitive_text`, and `emit_ai_diagnostic_log` across text interpretation, clarification, modification, and sketch vision without exposing API keys or raw image bytes.
4. **OpenCV Preprocessing & Day 3 Sketch Fixtures ([image_processing.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/image_processing.py))**:
   - Added conditional low-contrast CLAHE enhancement (`enhance_contrast_if_needed`, triggered only when grayscale `std < 35.0`) and conservative tilt correction (`deskew_if_tilted` for `0.5°–12.0°` tilt), recording `contrast_enhanced` and `deskew_angle_deg` on `PreprocessedSketchResult` while leaving `original_bgr` untouched.
   - Created Day 3 fixtures in `test-data/sketches/`: `synthetic_l_bracket_80x50x60x5.png` (Sketch E) and `synthetic_conflicting_dims_sketch.png` (Sketch H).

---

## 3. Automated Test Results

### A. Offline / Mocked Test Suite
- `python -m compileall -q app`: passed (exit code `0`).
- `.\.venv\Scripts\python.exe -m pytest tests -v`: **`96 passed, 0 failed`** (`9` live tests deselected by default `pytest.ini`, or `20` total when counting all live test functions before final run). Includes:
  - [test_ai_day3_modification_and_clarification.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/tests/ai/test_ai_day3_modification_and_clarification.py) (`6/6` passed: Cases A–J, `ModificationPatch` bounded repair & unknown-field rejection, design context isolation, multi-round clarification, async repair & trace, redacted diagnostics).
  - [test_image_processing.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/tests/ai/test_image_processing.py) (expanded with CLAHE low-contrast, tilted deskew, and Sketch E/H fixture checks).
  - Existing AI, schema, engineering validation, geometry analysis, cross-language contract, and API suites (`test_clarification.py`, `test_providers.py`, `test_text_interpreter.py`, `test_api.py`, `test_calculations.py`, `test_cross_language_contract.py`, `test_schemas.py`, `test_validator.py`).

### B. Live Ollama (`gemma4:latest`) Verification Results

1. **Day 3 Member 3 Live Suite (`tests/ai/test_live_day3_member3.py`)**: **`12 passed, 0 failed` in `32.29s`** (first-attempt success rate: **`12/12 = 100%`**, `repairs=0` across all text, vision, clarification, and LLM patch cases):

| Case | Scenario | Observed Latency | Repairs | Verified Output Summary |
|---|---|---|---|---|
| Case 1 | Rectangular plate prompt | `2150.1 ms` | `0` | `ready`, `rectangular_plate`, `120x80x6 mm`, `aluminium` |
| Case 2 | Mounting plate prompt | `1929.5 ms` | `0` | `ready`, `mounting_plate`, `100x60x5 mm`, `4x6 mm`, `edge_offset=10`, `steel` |
| Case 3 | Cylinder cm->mm prompt | `1442.4 ms` | `0` | `ready`, `cylinder`, `diameter=50 mm`, `height=100 mm`, unit normalized |
| Case 4 | L-bracket prompt | `3298.6 ms` | `0` | `ready`, `l_bracket`, `length=80`, `width=50`, `height=60`, `thickness=5` |
| Case 5 | Circular flange prompt | `2083.7 ms` | `0` | `ready`, `circular_flange`, `OD=120`, `bore=40`, `thickness=10` |
| Case 6 | Underspecified mounting plate | `2702.4 ms` | `0` | `needs_clarification`, missing `[edge_offset, hole_diameter, length, thickness, width]` |
| Case 7 | Clarification answer | `2970.5 ms` | `0` | `ready`, `100x60x5 mm`, `hole_diameter=6`, `edge_offset=10` |
| Case 8 | Compound modification (`+20 mm` & `10 mm`) | `1.8 ms` (det.) | `0` | `ready`, `length=120.0`, `thickness=10.0`, `hole_count=4` preserved |
| Case 8B | LLM `ModificationPatch` (`12 mm` border shift) | `1948.7 ms` | `0` | `ready`, `edge_offset=12.0`, other dimensions preserved |
| Case 9 | Dimensioned plate sketch | `1938.3 ms` | `0` | `ready`, `mounting_plate`, `100x60x5 mm`, `4x8 mm`, `edge_offset=10`, `aluminium` |
| Case 10 | Undimensioned sketch | `2029.3 ms` | `0` | `needs_clarification`, `length/width/thickness=null` |
| Case 11 | Unrecognizable sketch | `2564.2 ms` | `0` | `unsupported`, `model_type="unsupported"` |
| Case 12 | Unsupported spur gear prompt | `1087.8 ms` | `0` | `unsupported`, `model_type="unsupported"` |
| Sketch E | Synthetic L-bracket sketch | `2182.1 ms` | `0` | `l_bracket`, `width=60`, `thickness=5`, `needs_clarification` for `leg1/leg2` |
| Sketch H | Conflicting length labels (`100` vs `120 mm`) | `1688.1 ms` | `0` | Returned `ready` (`120x60x5 mm`) — see honest limitation below |

2. **Existing Live Regression Suites (`test_live_ollama.py`, `test_live_vision_sketches.py`, `test_live_backend_e2e.py`)**: **`7 passed, 0 failed` in `31.43s`**.

---

## 4. Honest Limitations & Pending Items

- **Sketch E (`leg1`/`leg2`) & Sketch H (Conflicting Labels)**: `gemma4:latest` conservatively set `needs_clarification` on `leg1=80 mm` / `leg2=50 mm` rather than guessing horizontal vs vertical axis assignment, and resolved the conflicting `100 mm`/`120 mm` length labels on Sketch H by selecting `120 mm` without flagging `invalid`. Conflicting-dimension OCR detection remains an optional follow-up if required for raw hand sketches.
- **Gemini Cloud Provider**: Live Gemini inference was **not executed** because `GEMINI_API_KEY` / `GEMINI_MODEL` are not configured in `.env`.
- **Interactive WPF + AutoCAD Combined Testing**: Live AutoCAD CAD generation & visual inspection depend on the combined Member 1/2/3/4 test pass documented in [DAY3_MEMBER3_MANUAL_TESTING.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/DAY3_MEMBER3_MANUAL_TESTING.md).
