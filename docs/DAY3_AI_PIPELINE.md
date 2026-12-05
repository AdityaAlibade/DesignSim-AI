# DesignSim AI — Day 3 AI & Computer Vision Pipeline Reference

Technical architecture and prompt-engineering guide covering Member 3 (`backend/app/ai/`) for mentor and cross-team review.

---

## 1. Pipeline Overview & Model Configuration

- **Default Local Runtime**: Ollama (`http://127.0.0.1:11434`) running `gemma4:latest` (`OLLAMA_MODEL=gemma4:latest`), selected via `get_ai_provider()` in [provider_factory.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/provider_factory.py).
- **Cloud Provider Option**: `GeminiService` in [gemini_service.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/gemini_service.py) supports multimodal `response_schema` generation when `GEMINI_API_KEY` + `GEMINI_MODEL` are configured.
- **CPU Fallback & Schema Enforcement**: [ollama_service.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/ollama_service.py) binds constrained JSON schemas via `_strict_ollama_schema` (`DesignSpecification` and `ModificationPatch`) and automatically falls back to `num_gpu=0` if Windows Ollama exits with CUDA error `0xc0000409`.

---

## 2. Prompt Engineering & Anti-Hallucination Design

1. **System Prompts ([prompt_templates.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/prompt_templates.py))**:
   - `SYSTEM_INSTRUCTION`: Restricts output strictly to schema `1.0` JSON, enumerates exact required fields per geometry (`rectangular_plate`, `box`, `mounting_plate`, `cylinder`, `l_bracket`, `circular_flange`, `unsupported`), treats user prompts strictly as untrusted data (resisting prompt injection), and includes compact few-shot JSON examples.
   - `SKETCH_SYSTEM_INSTRUCTION`: Forbids estimating physical millimetres from pixel ratios, blocks invalid aliases (`"complete"`, `"null"` strings), and enforces `needs_clarification` whenever thickness or key dimensions are unreadable.
   - `MODIFICATION_SYSTEM_INSTRUCTION` & `CLARIFICATION_SYSTEM_INSTRUCTION`: Prevent changing `model_type` or dropping already-known dimensions across follow-up turns.
2. **Deterministic Normalizers & Validators**:
   - **JSON Extraction & Repair ([json_parser.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/json_parser.py))**: Strips markdown fences, rescues balanced JSON substrings, normalizes `"complete"`/`"success"` aliases, converts `"dimensions"` -> `"parameters"`, and validates strictly with Pydantic. Both `TextInterpreter` (`max_repair_attempts=1`) and `VisionService`/`ClarificationService`/`ModificationService` (`max_repair_attempts=2`) perform bounded repair loops before failing safely.
   - **Unit Normalization ([unit_normalizer.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/unit_normalizer.py))**: Converts `cm`, `m`, and `in`/`inch` to canonical `mm` ONCE without double conversion; documents default `mm` warnings when no unit was given.
   - **Material & Hole Semantics ([material_normalizer.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/material_normalizer.py), [text_interpreter.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/text_interpreter.py))**: Canonicalizes aliases (`aluminum -> aluminium`) while refusing to invent unstated materials; converts explicit boundary-clearance phrases (`"clearance from hole edge"`) to hole-center `edge_offset = clearance + hole_diameter / 2`.

---

## 3. Contextual Modification & Multi-Round Clarification

1. **Two-Stage `ModificationService` ([clarification.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/clarification.py))**:
   - **Fast Deterministic Parser**: Handles direct scalar edits, negative/zero rejection, unsupported feature guards (`gear`, `threads`, `blind holes`), vague comparatives (`"make it bigger"` -> `needs_clarification`), compound relative deltas (`Increase thickness to 10 mm and length by 20 mm`), percentage edits (`+25%`), postfix dimensions (`150 mm long and 80 mm wide`), unit conversions (`0.8 cm -> 8.0 mm`), and material updates (`1–2 ms`, zero LLM tokens).
   - **Structured LLM Patch Fallback**: Invokes Ollama/Gemini with `ModificationPatch` (`operation`, `changes`, `relative_deltas`, `percentage_deltas`, `units`, `material`, `clarification_questions`, `extra="forbid"`), validates every target key against `SCALAR_EDITABLE_FIELDS`, and deterministically merges changes onto a deep copy of `existing_spec`.
2. **Authoritative Multi-Round `ClarificationService`**:
   - Tracks unresolved fields across rounds, merges newly supplied parameters onto existing `previous_spec.parameters`, and recomputes `spec.missing_parameters = sorted(set(detect_missing_parameters(spec)))` so fulfilled specifications transition cleanly to `"ready"`.

---

## 4. OpenCV Preprocessing & Observability

- **Non-Destructive Sketch Preprocessing ([image_processing.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/image_processing.py))**:
  - Validates file existence, extension, image decode integrity, and pixel limit (`MAX_IMAGE_PIXELS`).
  - Preserves `original_bgr` untouched for multimodal vision encoding while creating resized grayscale, conditional CLAHE low-contrast boost (`enhance_contrast_if_needed`, std `< 35.0`), conservative tilt deskew (`deskew_if_tilted`, `0.5°–12.0°`), Gaussian blur, Otsu + adaptive thresholds, Canny edges, and contour/circle hints (`SketchFeatureObservations` explicitly flagged `dimensions_extracted_from_pixels=False`).
- **Redacted Diagnostics ([diagnostics.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/diagnostics.py))**:
  - Emits `AIInvocationTrace` (`request_id`, `operation`, `provider`, `model`, `latency_ms`, `repair_attempts`, `final_status`) with verbose payload traces disabled by default (`AI_DEBUG_LOGGING=false`) and API keys / Bearer tokens masked via `redact_sensitive_text`.
