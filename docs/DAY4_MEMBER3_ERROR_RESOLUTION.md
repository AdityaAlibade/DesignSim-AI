# Day 4 Member 3 — Error Resolution & Debugging Log

**Member**: Pawan Ghule (AI & Computer Vision Developer)

---

## 1. Errors & Gaps Resolved During Day 4 Development

### Issue 1: Ollama Text & `ModificationPatch` Requests Did Not Enforce Strict JSON Schema Grammar
- **Root Cause**: `_strict_ollama_schema` in [ollama_service.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/ollama_service.py) previously constrained enums (`_VISION_OLLAMA_SCHEMA`) only when `has_images=True`, leaving `DesignSpecification` text generation and `ModificationPatch` using generic `"json"` grammar (`_MODIFICATION_PATCH_OLLAMA_SCHEMA` was defined but unused).
- **Fix Applied**: Wired `_strict_ollama_schema` to return `_MODIFICATION_PATCH_OLLAMA_SCHEMA` for `ModificationPatch` and `_VISION_OLLAMA_SCHEMA` for both text and vision `DesignSpecification` calls, plus added bounded retry on transient HTTP `429/500/502/503/504` responses (bounded by `max_retries=1`).
- **Verification**: Verified in `test_day4_ai_and_cv.py::test_ollama_strict_schema_selection_and_provider_error_paths` and live `gemma4:latest` benchmark (`100.0%` raw JSON parse & `100.0%` schema compliance across all 22 live LLM calls).

### Issue 2: `circular_flange` Bolt Field Names Omitted by Live `gemma4:latest` (`T12`)
- **Symptom**: First Day 4 live benchmark run (`91.67%` exact spec match) revealed `T12_circular_flange` returned `bolt_hole_count=null, bolt_hole_diameter=null, bolt_circle_diameter=null` even when stated in the prompt.
- **Root Cause**: `SYSTEM_INSTRUCTION` in [prompt_templates.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/prompt_templates.py) listed `"optional bolt holes"` instead of naming the exact contract fields.
- **Fix Applied**: Updated `SYSTEM_INSTRUCTION` to explicitly list `bolt_hole_count, bolt_hole_diameter, bolt_circle_diameter (PCD)`.
- **Verification**: Re-ran live `gemma4:latest` benchmark -> `T12_circular_flange` extracted all 3 bolt fields accurately (`100.0%` text required parameter accuracy & `100.0%` exact spec match, `12/12`).

### Issue 3: Missing `"double"` / `"halve"` / Explicit Hole Coordinate & Vague Modification Patterns
- **Root Cause**: [clarification.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/clarification.py) previously lacked deterministic patterns for `"Double the thickness"`, `"Reduce thickness by half"`, `"Move hole 1 to (20, 20)"`, and vague comparative instructions like `"Make it stronger"` or `"Move the holes outward"`.
- **Fix Applied**: Added `_DOUBLE_PATTERN`, `_HALVE_PATTERN`, `_HOLE_COORD_EDIT_PATTERN` (`ModificationPatch.hole_positions`), and expanded `_VAGUE_COMPARATIVE_PATTERN` cleanly.
- **Verification**: Passed `test_day4_modification_double_halve_explicit_holes_and_ambiguous_cases` and achieved `14/14` (`100.0%`) on modification benchmark cases `M01–M14`.

### Issue 4: Missing Inline Conflicting-Dimension Detection & Sketch + Text Combination Checks
- **Root Cause**: Conflicting inline values (e.g., `"length 100 mm and overall length 120 mm"`) or contradictory accompanying text notes uploaded alongside a sketch were not flagged into `needs_clarification` before reaching validation.
- **Fix Applied**: Added `_detect_inline_prompt_conflicts` (distinguishing un-overridden contradictions from explicit `"actually"`/`"instead"` corrections) in [clarification.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/clarification.py) and deterministic Sketch + Text note merging/conflict flagging in [vision_service.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/vision_service.py).
- **Verification**: Passed `test_inline_conflicting_dimensions_and_explicit_correction_distinction` and `test_image_quality_blank_detection_and_sketch_plus_text_combination`.

### Issue 5: Blank / Unusable Sketch Images Passed Directly to Multimodal Vision Inference
- **Root Cause**: Valid empty PNGs (e.g., all-white `200x200` canvas) decoded without error and triggered vision model inference.
- **Fix Applied**: Implemented `ImageQualityReport` and `assess_image_quality` in [image_processing.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/image_processing.py); blank or `< 32 px` images now return a controlled `needs_clarification` recovery response **prior** to calling the vision provider (`calls == 0`).
- **Verification**: Passed `test_image_quality_blank_detection_and_sketch_plus_text_combination`.

### Issue 6: Working-Directory Relative `.env` Sensitivity Observed in Live Pytest Run
- **Observation**: Invoking `pytest -m live_ollama` from repo root failed because Member 4's `app/config.py` specifies relative `env_file=".env"`, leaving `ai_provider` at default `"gemini"` (unconfigured). Running from `backend/` loads `backend/.env` (`AI_PROVIDER=ollama`, `OLLAMA_MODEL=gemma4:latest`).
- **Resolution**: Executed live pytest inside `backend/` cleanly (`20/20 passed`) and documented this cross-member runtime detail for Member 4 in [DAY4_INTEGRATION_DEPENDENCIES.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/DAY4_INTEGRATION_DEPENDENCIES.md).

---

## 2. Measured Limitations (Live `gemma4:latest` Vision Edge Cases)
- **`V08_l_bracket_sketch`** (`synthetic_l_bracket_80x50x60x5.png`) and **`V10_explicit_holes_sketch`** (`synthetic_explicit_holes_mounting_plate.png`): In both cases `gemma4:latest` classified `model_type` accurately (`100%`) and safely returned `status="needs_clarification"` with zero hallucinated values (`0%` hallucination), missing small bitmap dimension text (`length/height` on L-bracket, `thickness` and coordinate pairs on explicit-hole plate). Overall clean + degraded vision parameter extraction achieved **80.0% (`8/10`)**.
- **Gemini Provider**: Live Gemini verification is **NOT CONFIGURED** (`GEMINI_API_KEY` absent); only offline error/timeout/credential tests ran against `GeminiService`.
