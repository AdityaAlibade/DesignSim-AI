# Day 4 AI Prompt & Structured Output Specification

**Author**: Member 3 — Pawan Ghule (AI & Computer Vision Developer)

---

## 1. System Prompt Architecture ([prompt_templates.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/prompt_templates.py))

All AI prompts isolate untrusted user inputs inside XML delimiter tags (`<design_request>`, `<clarification_answer>`, `<modification_request>`) and enforce deterministic Pydantic validation downstream:

1. **Text Interpretation (`SYSTEM_INSTRUCTION` + `build_text_to_json_prompt`)**:
   - Enforces `schema_version = "1.0"`, allowed `status` (`ready`, `needs_clarification`, `invalid`, `unsupported`, `error`), and allowed `model_type` (`mounting_plate`, `rectangular_plate`, `box`, `cylinder`, `l_bracket`, `circular_flange`, `unsupported`).
   - Distinguishes symmetric corner `edge_offset` (`hole_positions: null`) from explicit `(x, y)` `hole_positions` measured from lower-left `(0, 0)` origin; leaves ambiguous layouts (e.g., 6 holes with no coordinates) in `needs_clarification`.
   - Prohibits generating C#, Python, shell, or AutoCAD commands and prohibits inventing omitted dimensions or materials (`"unspecified"`).
2. **Vision Sketch Interpretation (`SKETCH_SYSTEM_INSTRUCTION` + `build_sketch_prompt`)**:
   - Receives non-metric OpenCV pixel contour hints (`detected_shapes`, `detected_circles_count`, `possible_model_type`) and explicit user notes alongside the encoded sketch image.
   - Explicitly forbids pixel-to-millimetre estimation, revision/date number extraction as geometry, and enum drift (`"complete"`, `"null"`).
3. **Contextual Modification (`MODIFICATION_SYSTEM_INSTRUCTION` + `build_modification_prompt`)**:
   - Uses an immutable patch contract (`ModificationPatch`) distinguishing `changes` (absolute), `relative_deltas` (`+`/`-` offset), `percentage_deltas` (`%` scaling), optional `material`, and `hole_positions` so deterministic Python arithmetic executes relative/percentage/double/halve edits idempotently without LLM rounding errors.
4. **Clarification Merge (`CLARIFICATION_SYSTEM_INSTRUCTION` + `build_clarification_prompt`)**:
   - Preserves committed known dimensions across multi-round turns and isolates conflicting values unless an explicit override marker (`actually`, `instead`, `change it to`) resolves them.

---

## 2. Structured Output & Bounded Repair ([ollama_service.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/ollama_service.py), [json_parser.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/json_parser.py))

- **Provider Schema Grammar**:
  - `OllamaService._strict_ollama_schema(...)` attaches `_VISION_OLLAMA_SCHEMA` (strict enum constraints for `schema_version`, `status`, `model_type`, `units`, and required top-level keys) for **both** text and vision `DesignSpecification` calls, and attaches `_MODIFICATION_PATCH_OLLAMA_SCHEMA` for AI `ModificationPatch` calls.
  - `GeminiService` passes `response_mime_type="application/json"` and `response_schema` via `google-genai`.
- **Bounded Repair Loop (`TextInterpreter` max 1 repair, `VisionService` / `ClarificationService` / `ModificationService` max 2 repairs)**:
  1. Strip Markdown fences and extract balanced top-level JSON object (`parse_raw_json_object`) without `eval`.
  2. Apply deterministic key/enum alias normalization (`sanitize_specification_payload`, keeping unresolved `"null"`/`"unknown"` model types invalid/controlled rather than inventing shapes).
  3. Validate with strict Pydantic `DesignSpecification` (`extra="forbid"`).
  4. On parse/validation failure within retry budget, invoke concise schema repair prompt (forbidding fabricated dimensions); on exhaustion return controlled error or `unsupported` (never `ready`).

---

## 3. Image Quality Assessment & Pixel-to-mm Protection ([image_processing.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/image_processing.py), [vision_service.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/vision_service.py))

- `validate_and_load_image`: verifies real decoded PNG/JPEG headers via Pillow (`verify()` + EXIF transpose), enforces 20 MB and 25M pixel caps safely before OpenCV conversion, preserving `original_bgr` untouched.
- `preprocess_sketch`: resizes (`<= 1024 px`), applies mild CLAHE only if `std < 35.0`, conservatively deskews `0.5°–12°`, runs Gaussian blur, Otsu/adaptive thresholds, Canny edges, and contour/circle hint detection (`dimensions_extracted_from_pixels = False`).
- `assess_image_quality`: measures deterministic `laplacian_variance`, `luminance_std`, `edge_density_pct`, dark shadow fraction, and `min_side_px` (without uncalibrated confidence %). Blank/uniform or `< 32 px` images return controlled `needs_clarification` recovery guidance **before** invoking any multimodal model.
- **Sketch + Text Context Combination**: explicit scalar dimensions from `additional_prompt` fill missing null fields (`explicit_text`) and flag contradictory sketch vs text measurements into `needs_clarification`.
