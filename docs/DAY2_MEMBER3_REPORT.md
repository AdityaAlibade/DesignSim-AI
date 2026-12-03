# Day 2 Report — Member 3 (AI Engine & Computer Vision Developer)

**Branch**: `feature/ai-vision`  
**Configured Provider / Model**: `ollama` / `gemma4:latest` (`http://127.0.0.1:11434`)  
**Status**: `DAY 2 MEMBER 3 — DEVELOPMENT SUCCESS: ALL MANDATORY IMPLEMENTATION AND AUTOMATED TESTS PASSED; COMBINED MANUAL TESTING DEFERRED`

---

## 1. Initial Audit Summary (Before Day 2 Implementation)

- **Preserved Day 1 Foundation**: `OllamaService` (`ollama`), `GeminiService` (`google-genai`), `AIProvider` protocol & `MockAIProvider`, `TextInterpreter`, `prompt_templates.py`, `clarification.py`, `image_processing.py` (OpenCV + Pillow + NumPy preprocessing), `VisionService` foundation, and `40` existing backend tests (`40 passed`).
- **Identified Day 2 Gaps & Root Causes**:
  - `clarification.py` omitted `"height"` from `l_bracket` required fields, did not detect conflicting cylinder `radius`/`diameter`, did not reject blind/countersunk/hollow-pipe features, and preserved hallucinated `"none"` entries in `missing_parameters`.
  - No standalone `json_parser.py` existed for fence stripping, balanced-brace extraction, safe string-to-number coercion, key-alias normalization, null-unit sanitization on unsupported shapes, and bounded 1-shot schema repair.
  - `unit_normalizer.py` was missing (existing `text_interpreter.py` did not convert `"inch"`/`"inches"`/`"millimetres"` variants, did not scale `hole_positions`, and did not guard against mixed-unit double conversion).
  - No `material_normalizer.py` existed (synonyms + anti-hallucination guard when prompt specifies no material).
  - No `ClarificationService` (follow-up answer merging with parameter preservation) or `ModificationService` foundation existed.
  - **Live Gemma 4 Runtime Issue Diagnosed via `server.log`**: Ollama `0.40.19` crashed `gemma4:latest` on `RTX 3050 6GB` CUDA (`ggml_cuda_kernel_can_use_pdl` -> `cudaFuncGetAttributes`, `exit status 0xc0000409`, HTTP `500`), whereas per-request `num_gpu=0` (CPU inference) and `qwen2.5:3b` GPU ran cleanly.
  - Ollama GBNF grammar decoding with 16+ nullable `anyOf` properties on `DesignParameters` caused `gemma4:latest` to drop trailing keys (`hole_diameter`, `edge_offset`, `height`, `thickness`) and stalled `qwen2.5:3b` on `l_bracket`.
  - `image_processing.py` lacked EXIF orientation fix, pixel safety limits, adaptive thresholding, original BGR preservation, and explainable contour/circle/L-shape detection (`detect_sketch_features`), and `VisionService` lacked vision-provider inference integration.

---

## 2. Implemented Functionality

- **`app/ai/json_parser.py`**: Fence stripping, balanced-brace JSON extraction, safe scalar coercion, alias normalization (`hole_radius` -> `hole_diameter`, `hole_placement_from_edge` -> `edge_offset`, `flange` -> `circular_flange`), `_mm` / trailing-`_` cleanup, junk `"none"`/`"null"` stripping, null-unit normalization, and bounded 1-shot repair prompt (`build_json_repair_prompt`).
- **`app/ai/unit_normalizer.py`**: Supports `mm`/`cm`/`m`/`in`/`inch` + plural spellings, scales all linear fields & `hole_positions`, prevents mixed-unit or already-normalized double conversion, and flags unitless prompts with documented `'mm'` default warning.
- **`app/ai/material_normalizer.py`**: Normalizes `aluminium`, `steel`, `stainless_steel`, `copper`, `brass`, `titanium`, `plastic` and enforces `"unspecified"` when prompt names no material.
- **`app/ai/prompt_templates.py`**: Concise engineering `SYSTEM_INSTRUCTION` with concrete JSON examples (`mounting_plate`, `l_bracket`, `cylinder`, `needs_clarification`), `<design_request>` untrusted-input wrapping, `SKETCH_SYSTEM_INSTRUCTION`, and `build_clarification_prompt` / `build_modification_prompt` / `build_sketch_prompt`.
- **`app/ai/clarification.py`**: Updated required parameters (`l_bracket` requires `length`, `width`, `height`, `thickness`), conflicting cylinder detection, unsupported hole feature detection, plus `ClarificationService` and `ModificationService`.
- **`app/ai/ollama_service.py` & `gemini_service.py` & `provider_factory.py`**:
  - Added async (`agenerate_structured_json`), capability introspection (`supports_vision`, `capabilities`), bounded transient retries, structured diagnostic logging without prompt/key leakage, and automatic CUDA `0xc0000409` CPU fallback (`options.num_gpu = 0`) for `gemma4:latest`.
  - Switched Ollama chat `format` from heavy `$defs/anyOf` grammar to `"json"` combined with Pydantic validation + bounded repair, raising live `gemma4:latest` complete accuracy from `77.27%` to `100.0%`.
  - Added vision-gated multimodal `images` support on both `OllamaService` (verified `'vision'` capability on `gemma4:latest`) and `GeminiService` (401/403, 429, 404, timeout, no key leaks).
- **`app/ai/image_processing.py` & `vision_service.py`**: Added EXIF transpose, `25M`-pixel cap, adaptive thresholding, preserved `original_bgr`, non-metric `SketchFeatureObservations` (`rectangle`, `l_shape`, `HoughCircles` + circularity circles, dominant orientations, `possible_model_type`), and vision-enabled `VisionService.interpret_image`.

---

## 3. Provider Capability Inspection

Inspected locally via `ollama --version` (`0.40.19`), `ollama ls`, `ollama show`:
- **`gemma4:latest`** (`6.6 GB`): `['completion', 'vision', 'audio', 'tools', 'thinking']` — supports vision; runs reliably via automatic `num_gpu=0` fallback after CUDA PDL init crash.
- **`qwen2.5:3b`** (`1.9 GB`): `['completion', 'tools']` — text-only.
- **`llama3.1:8b`** (`4.9 GB`): `['completion', 'tools']` — text-only.
- **`qwen2.5-coder:7b`** (`4.7 GB`): `['completion', 'tools', 'insert']` — text-only.
- **Gemini (`GEMINI_API_KEY`)**: Not configured in environment (`GEMINI_KEY_SET=False`); verified via mocked unit tests (`GeminiService`). Live Gemini verification unavailable due to missing credentials.

---

## 4. Files Created & Modified

### Created
- `backend/app/ai/json_parser.py`
- `backend/app/ai/unit_normalizer.py`
- `backend/app/ai/material_normalizer.py`
- `backend/pytest.ini`
- `backend/tests/ai/eval_accuracy.py`
- `backend/tests/ai/test_live_ollama.py`
- `test-data/ai_eval/evaluation_prompts.json` (`22` prompts across 15+ categories & held-out variations)
- `docs/AI_ENGINE_CONTRACT.md`
- `docs/DAY2_MEMBER3_REPORT.md`

### Modified
- `backend/app/ai/__init__.py`
- `backend/app/ai/prompt_templates.py`
- `backend/app/ai/clarification.py`
- `backend/app/ai/text_interpreter.py`
- `backend/app/ai/ollama_service.py`
- `backend/app/ai/gemini_service.py`
- `backend/app/ai/provider_factory.py`
- `backend/app/ai/image_processing.py`
- `backend/app/ai/vision_service.py`
- `backend/tests/ai/test_text_interpreter.py`
- `backend/tests/ai/test_clarification.py`
- `backend/tests/ai/test_providers.py`
- `backend/tests/ai/test_image_processing.py`
- `docs/DAY2_MANUAL_VERIFICATION_CHECKLIST.md`

---

## 5. Automated Verification, Accuracy & Latency Metrics

- **Python Environment**: Python `3.14.0` (`backend/.venv`), `pip check` -> `No broken requirements found`, `compileall -q app` -> `0` syntax/import errors.
- **Automated Deterministic / Mocked Backend Suite** (`python -m pytest tests -v`):
  - **67 passed, 0 failed** (`1` `live_ollama` test separated by `pytest.ini` default filter).
  - Covers Member 3 Text Tests **A–T**, JSON/Provider error & CUDA fallback tests, Clarification & Modification tests, CV Tests **A–J**, and all Member 4 schema/API/validator/calculation regression tests.
- **Live Ollama Integration (`pytest -o "addopts=" -m live_ollama tests/ai/test_live_ollama.py -v`)**:
  - **1 passed in 55.84s** (`gemma4:latest` text mounting plate, rectangular plate, missing thickness clarification, unsupported jet turbine, AND live sketch vision on `synthetic_mounting_plate_sketch.png`).
- **Live 22-Prompt AI Accuracy Evaluation (`eval_accuracy.py --model gemma4:latest`)**:
  - **Evaluation Dataset Size**: `22`
  - **Actual Model Tested**: `gemma4:latest` (with automatic `num_gpu=0` fallback)
  - **Failed Provider Requests**: `0`
  - **JSON Schema Validity Rate**: `100.0%` (`22/22`)
  - **Model Recognition Accuracy**: `100.0%` (`22/22`)
  - **Parameter Extraction Accuracy**: `100.0%` (`22/22`)
  - **Complete Specification Accuracy**: `100.0%` (`22/22`)
  - **Missing-Parameter Detection Accuracy**: `100.0%` (`4/4`)
  - **Unsupported-Request Handling Accuracy**: `100.0%` (`2/2`)
  - **Average Response Latency**: `8,861.6 ms` (~8.86 s)
  - *(Baseline comparison recorded earlier on smaller text-only `qwen2.5:3b`: `59.09%` complete accuracy, `1,905.9 ms` avg latency prior to final JSON-mode switch.)*

---

## 6. Remaining Cross-Member Dependencies & Deferred Tests

- **Member 4**: Wiring `ClarificationService` (`POST /clarify`), `VisionService` (`POST /generate/image`), and `ModificationService` (`POST /modify`) into live FastAPI routes (scheduled Day 3/4 per `api/generate.py`).
- **Live Gemini Provider**: Unexecuted live (`GEMINI_API_KEY` unset); verified via mocked error/schema tests.
- **Interactive End-to-End Manual Testing**: `DEFERRED — COMBINED DAY 2 MANUAL TESTING` in `docs/DAY2_MANUAL_VERIFICATION_CHECKLIST.md`.
