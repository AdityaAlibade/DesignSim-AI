# Day 1 Report — Member 3 (AI & Computer Vision Developer)

## 1. Member 3 Responsibilities
- Natural-language engineering prompt interpretation to strict CAD JSON (`text_interpreter.py`, `prompt_templates.py`)
- Multi-provider AI integration (`gemini_service.py`, `ollama_service.py`, `provider_factory.py`) with deterministic mock support
- Missing-dimension & invalid-dimension detection (`clarification.py`) — never inventing missing dimensions
- OpenCV / NumPy / Pillow sketch preprocessing pipeline (`image_processing.py`) and multimodal vision foundation (`vision_service.py`)
- Deterministic AI test fixtures and `pytest` suite (`backend/tests/ai/`)

---

## 2. Initial Repository Audit (Before Member 3 Implementation)
- **COMPLETED (prior setup)**: `backend/.venv`, base Python packages (`google-genai`, `opencv-python`, `numpy`, `pillow`, `pydantic`, `python-dotenv`, `httpx`, `pytest`), `backend/app/schemas/design.py`, `contracts/design_schema.json`.
- **PARTIALLY COMPLETED**:
  - `backend/requirements.txt` & `backend/.env.example`: Missing `ollama`, `AI_PROVIDER`, `OLLAMA_BASE_URL`, `OLLAMA_MODEL`, `AI_TIMEOUT_SECONDS`.
  - `backend/app/config.py`: Missing Ollama and AI provider selection settings.
  - `gemini_service.py`, `text_interpreter.py`, `clarification.py`, `prompt_templates.py`, `image_processing.py`, `vision_service.py`: Minimal Day 1 stubs/PoC only.
- **NOT IMPLEMENTED**: `ollama_service.py`, `provider_factory.py`, `backend/tests/ai/*`, synthetic sketch fixture, and `docs/DAY1_MEMBER3_REPORT.md`.

---

## 3. Development Environment Verification & Installed Dependencies
- **Python**: `3.14.0` (`backend/.venv\Scripts\python.exe`, `pip 26.3`)
- **Git**: `2.55.0.windows.5` on branch `feature/ai-vision`
- **Ollama**: `ollama version 0.40.19` running locally at `http://127.0.0.1:11434`
  - Installed local models: `gemma4:latest` (`6.6 GB`, vision + completion), `qwen2.5:3b`, `llama3.1:8b`, `qwen2.5-coder:7b`.
- **Installed Python Packages**: `fastapi`, `uvicorn`, `pydantic 2.14.4`, `python-dotenv 1.2.4`, `google-genai 3.6.1`, `ollama 0.6.4`, `opencv-python 5.1.0.95`, `numpy 2.5.5`, `pillow 13.0.0`, `httpx 0.29.0`, `pytest 9.2.0`, `sqlalchemy 2.1.9`.
- `python -m pip check`: **No broken requirements found.**

---

## 4. Files Created and Modified (on `feature/ai-vision`)

### Created
- `backend/app/ai/ollama_service.py`
- `backend/app/ai/provider_factory.py`
- `backend/tests/ai/__init__.py`
- `backend/tests/ai/test_text_interpreter.py`
- `backend/tests/ai/test_clarification.py`
- `backend/tests/ai/test_image_processing.py`
- `backend/tests/ai/test_providers.py`
- `test-data/prompts/mounting_plate.txt`
- `test-data/prompts/rectangular_plate.txt`
- `test-data/prompts/missing_dimensions.txt`
- `test-data/prompts/invalid_dimensions.txt`
- `test-data/prompts/unit_conversion.txt`
- `test-data/prompts/ambiguous_geometry.txt`
- `test-data/prompts/unsupported_geometry.txt`
- `test-data/expected-results/missing_dimensions_expected.json`
- `test-data/sketches/synthetic_mounting_plate_sketch.png` (clearly labeled synthetic fixture)
- `docs/DAY1_MEMBER3_REPORT.md`

### Modified
- `backend/requirements.txt` (added `ollama`)
- `backend/.env.example` (added `AI_PROVIDER`, `OLLAMA_BASE_URL`, `OLLAMA_MODEL`, `AI_TIMEOUT_SECONDS`)
- `backend/app/config.py` (added Ollama/AI provider configuration properties)
- `backend/app/ai/__init__.py`
- `backend/app/ai/gemini_service.py` (normalized provider output, timeout/API/auth/quota/malformed JSON handling)
- `backend/app/ai/prompt_templates.py` (canonical field mapping, injection boundary `<design_request>`, examples)
- `backend/app/ai/text_interpreter.py` (`interpret_text(prompt)` + deterministic unit normalization to `mm`)
- `backend/app/ai/clarification.py` (missing vs. invalid dimension separation, hole placement checks)
- `backend/app/ai/image_processing.py` (validation, aspect-preserving resize, grayscale, blur, Otsu threshold, Canny edges, contours)
- `backend/app/ai/vision_service.py` (`interpret_image(image, additional_prompt)` foundation)

*Note*: Local `backend/.env` was configured for Ollama (`AI_PROVIDER=ollama`, `OLLAMA_MODEL=gemma4:latest`) and remains excluded by `.gitignore`.

---

## 5. AI Architecture & Member 4 Integration Interface
- **Import path**: `from app.ai.text_interpreter import TextInterpreter, InterpretationResult`
- **Usage**:
  ```python
  interpreter = TextInterpreter()
  result: InterpretationResult = interpreter.interpret_text(prompt)
  spec = result.specification  # DesignSpecification
  ```
- **Supported `status` values**: `"ready"`, `"needs_clarification"`, `"invalid"`, `"unsupported"`.
- **Error-handling**: Raises `ValueError` on empty prompts or malformed schema output; raises `GeminiConfigurationError` / `GeminiProviderError` or `OllamaConfigurationError` / `OllamaProviderError` on missing credentials, unreachable services, timeouts, or malformed JSON.
- **Shared Contract Coordination Note**: `rectangular_plate` and `cylinder` are supported by `TextInterpreter` and `DesignSpecification` (`model_type: str`), and should be added to `contracts/design_schema.json`'s `model_type` enum with Member 4/Team consensus.

---

## 6. Automated Test Results (Offline / Mocked)
Executed from `backend/`:
```powershell
.\.venv\Scripts\python.exe -m pytest tests/ai -v
.\.venv\Scripts\python.exe -m pytest -v
```
- **`tests/ai/`**: **16 passed, 0 failed, 0 skipped** (`1.35s` / `2.57s` across runs).
- **Full `backend/tests/` suite**: **25 passed, 0 failed, 0 skipped** (`2.57s`).

---

## 7. Live AI Provider Verification Results

### Gemini API
- **Status**: **BLOCKED** (`GEMINI_API_KEY` and `GEMINI_MODEL` are not configured in `backend/.env`).

### Local Ollama (`gemma4:latest` at `http://127.0.0.1:11434`)
- **Connectivity**: Connected (`supports_vision = True`).
- **Test 1 — Complete Mounting Plate (`test-data/prompts/mounting_plate.txt`, `2.58s`, `2299.85 ms` model)**:
  - Returned `status: "ready"`, `model_type: "mounting_plate"`, `units: "mm"`, `material: "aluminium"`, `parameters: {length: 100.0, width: 60.0, thickness: 5.0, hole_diameter: 8.0, hole_count: 4, edge_offset: 10.0}`, `missing_parameters: []`.
  - *(Initial prompt returned `hole_placement_from_edge` and `hole_count: null`; refined `prompt_templates.py` to enforce canonical parameter names and number-word conversion, after which `gemma4:latest` produced an exact contract match.)*
- **Test 2 — Missing Dimensions (`test-data/prompts/missing_dimensions.txt`, `2.18s`, `1911.28 ms` model)**:
  - Returned `status: "needs_clarification"`, `model_type: "rectangular_plate"`, `parameters: {length: 100.0, width: 60.0, thickness: null}`, `material: "unspecified"`, `missing_parameters: ["thickness"]`, `clarification_questions: ["What should be the thickness of the rectangular plate?"]`.
- **Vision Preprocessing Check (`test-data/sketches/synthetic_mounting_plate_sketch.png`)**:
  - `VisionService.interpret_image` validated PNG (`520x360`), produced grayscale/threshold/Canny edges (`24` contours), confirmed `dimensions_extracted_from_pixels: false`, and returned `status: "pending"` (Day 3 multimodal integration).

---

## 8. Known Limitations, Blockers & Day 2 Dependencies
- **Blocker**: Live Google Gemini verification is blocked until `GEMINI_API_KEY` and `GEMINI_MODEL` are supplied in `backend/.env`.
- **Day 2 Dependencies**:
  - Member 4: Wire `TextInterpreter.interpret_text()` into `POST /generate/text` and `/validate`.
  - Member 2: Consume `DesignSpecification` fields cleanly for multi-hole mounting plates, rectangular plates, and cylinders.
