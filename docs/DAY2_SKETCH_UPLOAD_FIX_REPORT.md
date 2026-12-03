# DesignSim AI — Day 2 Sketch Upload & Vision AI Fix Report

**Status**: `DAY 2 SKETCH UPLOAD FIX — SUCCESS, READY FOR MANUAL RETEST`  
**Branch**: `feature/backend-engineering`  
**Live Vision Provider Verified**: `ollama` / `gemma4:latest` (`http://127.0.0.1:11434`, automatic CPU fallback `num_gpu=0`)  

---

## 1. Root Cause Analysis

Before the fix, uploading a sketch to `POST /generate/image` failed Pydantic validation for `DesignSpecification` with:
- `status`: received `'complete'` (contract allows `'ready'`, `'needs_clarification'`, `'invalid'`, `'unsupported'`, `'error'`)
- `model_type`: received `'null'` as a literal string (contract allows `'mounting_plate'`, `'rectangular_plate'`, `'box'`, `'cylinder'`, `'l_bracket'`, `'circular_flange'`, `'unsupported'`)

Four interacting root causes were identified:
1. **Under-constrained vision instruction ([prompt_templates.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/prompt_templates.py))**: `SKETCH_SYSTEM_INSTRUCTION` was four lines long without listing the allowed enum values, prohibiting `'complete'`/`'null'`, specifying `"parameters"`, or providing valid JSON examples.
2. **Unconstrained Ollama vision output ([ollama_service.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/ollama_service.py))**: Image-bearing calls passed open `format="json"` rather than a schema constraining top-level enum fields (`status`, `model_type`, `units`).
3. **Incomplete normalization in JSON parser ([json_parser.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/json_parser.py))**: `sanitize_specification_payload` did not normalize `'complete'`/`'completed'`/`'success'` aliases, did not unwrap nested wrappers (`design_specification`/`specification`/`result`/`data`) or `"dimensions"` -> `"parameters"`, and did not detect unresolved string sentinel values like `"null"`/`"unknown"` for `model_type` or `"null"` for `units`.
4. **No bounded vision repair loop & noisy 502 error formatting ([vision_service.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/vision_service.py), [generate.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/api/generate.py))**: `VisionService` made only a single provider call without repair retries, had no controlled `'unsupported'` resolution when a sketch remained unidentifiable after bounded retries, and surfaced multi-line raw Pydantic tracebacks in HTTP `ErrorResponse.details`.

---

## 2. Implemented Changes

- **[prompt_templates.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/prompt_templates.py)**: Expanded `SKETCH_SYSTEM_INSTRUCTION` and `build_sketch_prompt` with exact allowed `status` and `model_type` enums, explicit prohibitions on `'complete'`/`'null'`/`'unknown'`, two few-shot JSON examples, and `build_vision_repair_prompt` for bounded repair retries.
- **[ollama_service.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/ollama_service.py)**: Added compact flat `_VISION_OLLAMA_SCHEMA` constraining `status`, `model_type`, `units`, and top-level keys (`additionalProperties: false`, nested `parameters` left object-typed so all optional parameter fields remain valid) when `images` are supplied.
- **[json_parser.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/json_parser.py)**: Added `_STATUS_CANDIDATE_ALIASES` (`complete`/`completed`/`done`/`finished`/`success`/`succeeded`/`ok`/`valid` -> `'ready'` candidate, subject to engineering completeness/validity downgrade; `incomplete`/`clarification_required`/`clarify` -> `'needs_clarification'`), wrapper unwrapping, `"dimensions"` -> `"parameters"` rescue, `is_unresolved_model_type`, and `"null"`/`"none"` `units` normalization. Arbitrary unknown status strings remain unaliased so schema rejection tests still pass.
- **[vision_service.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/vision_service.py)**: Added bounded repair (`max_repair_attempts = 2`, max 3 total provider calls), structured `logger.warning` diagnostics, controlled fallback to `status="unsupported", model_type="unsupported"` when unresolved after retries, and concise non-traceback `ValueError` messages on unrecoverable parse/schema exhaustion.
- **[generate.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/api/generate.py)**: Sanitized `ValueError` details returned in HTTP `502` `ErrorResponse` for `POST /generate/image`.

---

## 3. Synthetic Sketch Fixtures & Regression Tests Added

- Synthetic sketch PNGs in `test-data/sketches/`:
  - [synthetic_rect_plate_100x60x5.png](file:///c:/Users/aliba/Desktop/DesignSim-AI/test-data/sketches/synthetic_rect_plate_100x60x5.png)
  - [synthetic_dimensioned_mounting_plate.png](file:///c:/Users/aliba/Desktop/DesignSim-AI/test-data/sketches/synthetic_dimensioned_mounting_plate.png)
  - [synthetic_rect_plate_no_thickness.png](file:///c:/Users/aliba/Desktop/DesignSim-AI/test-data/sketches/synthetic_rect_plate_no_thickness.png)
  - [synthetic_no_dimensions_sketch.png](file:///c:/Users/aliba/Desktop/DesignSim-AI/test-data/sketches/synthetic_no_dimensions_sketch.png)
  - [synthetic_unrecognizable_sketch.png](file:///c:/Users/aliba/Desktop/DesignSim-AI/test-data/sketches/synthetic_unrecognizable_sketch.png)
- Automated mocked/unit regression tests added in [test_image_processing.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/tests/ai/test_image_processing.py) and [test_api.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/tests/test_api.py).
- Live Ollama vision E2E tests added in [test_live_vision_sketches.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/tests/ai/test_live_vision_sketches.py).

---

## 4. Verification Results

| Check | Command | Observed Result |
|---|---|---|
| Python Compile & Unit Suite | `.venv\Scripts\python.exe -m compileall -q app` + `.venv\Scripts\python.exe -m pytest tests -v` | **88 passed, 0 failed** (`8` live tests deselected by default) in `8.94s` |
| Live Ollama Vision & E2E | `.venv\Scripts\python.exe -m pytest -o "addopts=" -m live_ollama tests/ai/test_live_vision_sketches.py tests/test_live_backend_e2e.py tests/ai/test_live_ollama.py -v -s` | **7 passed, 0 failed** in `30.70s` |
| Case A (`100x60x5` Plate) | `POST /generate/image` + `/validate` + `/analyze` | `200`, `status="ready"`, `model_type="rectangular_plate"`, `net_volume_mm3 = 30000.0` |
| Case B (Mounting Plate `4x d8 offset 10`) | `POST /generate/image` (no text prompt) + `/validate` + `/analyze` | `200`, `status="ready"`, `model_type="mounting_plate"`, `gross=30000.0`, `net=28994.690351`, aluminium `mass_g=78.285664` |
| Case C (Missing Thickness) | `POST /generate/image` | `200`, `status="needs_clarification"`, `thickness=None`, `missing=['thickness']` |
| Case D (Undimensioned Sketch) | `POST /generate/image` | `200`, `status="needs_clarification"`, `missing=['length', 'thickness', 'width']` (no fabricated thickness/dims) |
| Case E (Unrecognizable Turbine Doodle) | `POST /generate/image` | `200`, `status="unsupported"`, `model_type="unsupported"`, helpful clarifying question |
| C# CAD Engine Tests | `dotnet test DesignSim.sln -c Debug -p:Platform=x64 --no-restore` | **24 passed, 0 failed, 0 skipped** |
| C# Plugin Unit Tests | `dotnet run --project DesignSim.Plugin.Tests/DesignSim.Plugin.Tests.csproj -c Debug -p:Platform=x64 --no-build` | **15 passed, 0 failed** |
