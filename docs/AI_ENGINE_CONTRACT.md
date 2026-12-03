# DesignSim AI — AI Interpretation & Computer Vision Engine Contract

**Version**: Day 2 (`1.0`)  
**Scope**: Member 3 (`backend/app/ai/`) — Text Interpretation, JSON Repair, Unit Normalization, Material Extraction, Clarification/Modification Services, Ollama/Gemini Providers, and OpenCV Sketch Processing.

---

## 1. Shared Public Specification Contract (`contracts/design_schema.json` & `app/schemas/design.py`)

Public responses returned from AI interpretation MUST conform to `DesignSpecification`:

```json
{
  "schema_version": "1.0",
  "status": "ready",
  "model_type": "mounting_plate",
  "units": "mm",
  "parameters": {
    "length": 100.0,
    "width": 60.0,
    "thickness": 5.0,
    "height": null,
    "radius": null,
    "diameter": null,
    "hole_diameter": 8.0,
    "hole_count": 4,
    "edge_offset": 10.0,
    "hole_positions": null
  },
  "material": "aluminium",
  "missing_parameters": [],
  "clarification_questions": []
}
```

### Enforced Contract Invariants
- **`schema_version`**: `"1.0"`.
- **`status`**: `"ready"`, `"needs_clarification"`, `"invalid"`, `"unsupported"`, or `"error"`.
- **`units`**: Canonicalized to `"mm"` (`1 cm = 10 mm`, `1 m = 1000 mm`, `1 in = 25.4 mm`) with double-conversion guards; unitless prompts default to `"mm"` with an explicit warning.
- **No Fabricated Defaults**: Missing required parameters remain `null`, are listed in `missing_parameters`, and downgrade `status` to `"needs_clarification"`. Hallucinated tokens (`"none"`, `"null"`, `"n/a"`, `"units"`) are stripped cleanly.
- **Anti-Hallucination Material Rule**: If the prompt omits a material, `material` is forced to `"unspecified"`. Known aliases (`aluminum` -> `aluminium`, `stainless steel` -> `stainless_steel`, `steel`, `copper`, `brass`, `titanium`, `plastic`) are normalized consistently with `app/engineering/materials.py`.

---

## 2. Supported `model_type` & Required Parameter Registry

| `model_type` | Required Fields (`mm`) | Optional Fields | Reject / Special Rules |
|---|---|---|---|
| `rectangular_plate` / `box` | `length`, `width`, `thickness` | `material` | Never requires `radius` or `hole_diameter` |
| `mounting_plate` | `length`, `width`, `thickness`, plus (`hole_count`, `hole_diameter`, and `edge_offset` or `hole_positions` when holes > 0) | `material` | `edge_offset` = hole **center** to edge; boundary clearance converts via `clearance + diameter / 2`; blind/countersunk holes -> `unsupported` |
| `cylinder` | `height`, plus `radius` **or** `diameter` | `material` | Conflicting `radius` and `diameter` -> `status="invalid"`; hollow pipes/tubes -> `status="unsupported"` |
| `l_bracket` | `length`, `width`, `height`, `thickness` | `material` | `thickness >= length` or `thickness >= height` -> `status="invalid"` |
| `circular_flange` *(contract extension)* | `outer_diameter`, `bore_diameter`/`inner_diameter`, `thickness` | `bolt_hole_count`, `bolt_hole_diameter`, `bolt_circle_diameter` | Enabled for extraction; CAD generation synchronized with Member 2 |
| `unsupported` | — | — | Jet engines, gearboxes, turbine blades, arbitrary assemblies -> `status="unsupported"` |

---

## 3. Service Interfaces for Member 4 (`backend/app/api/`)

### A. Text Interpretation (`app.ai.text_interpreter.TextInterpreter`)
- `interpret_text(prompt: str) -> InterpretationResult` (and async `ainterpret_text(prompt: str)`)
- **Inputs**: Non-empty prompt `<= 4000` characters (`ValueError` otherwise).
- **Outputs**: `InterpretationResult(specification: DesignSpecification, provider: str, model: str, is_mock: bool, latency_ms: float, warnings: list[str])`.
- **Errors**: Raises `OllamaConfigurationError`, `OllamaProviderError`, `GeminiConfigurationError`, `GeminiProviderError` (HTTP `503`), or `ValueError` / `JsonParseError` (HTTP `502`) without leaking API keys or stack traces.

### B. Clarification Follow-Up (`app.ai.clarification.ClarificationService`)
- `apply_clarification(original_prompt: str, previous_spec: DesignSpecification, user_answer: str) -> tuple[DesignSpecification, list[str]]`
- **Behavior**: Preserves original `model_type`, `material`, `units`, and untouched dimensions; parses explicit scalar updates (`"5 mm"`) or named overrides (`"Thickness is 5 mm, and change length to 120 mm."`); rejects ambiguous answers cleanly (`needs_clarification`); uses configured LLM with 1 bounded repair call if complex phrasing requires it.

### C. Design Modification Foundation (`app.ai.clarification.ModificationService`)
- `apply_modification(existing_spec: DesignSpecification, modification_request: str) -> tuple[DesignSpecification, list[str]]`
- **Behavior**: Updates explicitly modified fields (e.g. `"Increase the thickness to 8 mm."`), preserves unchanged dimensions, re-runs semantic/missing checks, ready for Day 4 `POST /modify`.

### D. Computer Vision Preprocessing & Vision (`app.ai.image_processing` & `app.ai.vision_service.VisionService`)
- `preprocess_sketch(image_source, output_dir=None, max_dimension=1024, save_outputs=False) -> PreprocessedSketchResult`
  - Validates `.png`/`.jpg`/`.jpeg`, size `<= 20 MB`, pixels `<= 25,000,000`, EXIF orientation correction, aspect-ratio resize, preserves `original_bgr` alongside grayscale, Gaussian blur, Otsu + adaptive threshold, Canny edges, and explainable `SketchFeatureObservations` (`detected_shapes`, `detected_circles`, `dominant_orientations`, `possible_model_type`).
  - Strictly sets `dimensions_extracted_from_pixels = False` (pixel measurements are **never** converted to millimetres).
- `VisionService.interpret_image(image, additional_prompt=None) -> VisionInterpretationResult`
  - Uses `AIProvider.supports_vision` gating: sends preserved `original_bgr` + visual observations only when `supports_vision` is `True`; otherwise returns `status="unsupported"` with completed OpenCV preprocessing metadata.

---

## 4. AI Provider Abstraction (`app.ai.provider_factory`)

- **`OllamaService`**: Local `http://127.0.0.1:11434` (`OLLAMA_MODEL`, `AI_TIMEOUT_SECONDS`), strict `additionalProperties=False` schema decoding, `num_predict=512`, bounded network retries (`max_retries=1`), vision capability introspection via `/api/show`, and automatic CUDA `0xc0000409` CPU fallback (`options.num_gpu = 0`) when the GPU runner crashes on `gemma4:latest`.
- **`GeminiService`**: `google-genai` JSON-schema generation + multimodal image bytes, explicit handling of `401/403`, `429`, `404`, timeouts, and zero API key leakage.
- **`MockAIProvider`**: Offline test-only provider (`supports_vision=False`).

---

## 5. Cross-Member Integration Summary
- **Member 1 (WPF Plugin)**: Consumes `DesignResponse` (`DesignSpecification`) cleanly with nullables intact, `status` enum values, `missing_parameters`, and `clarification_questions`.
- **Member 2 (CAD Engine)**: Aligned on `mm` normalized dimensions, L-bracket `(length, width, height, thickness)`, center-based `edge_offset`, and cylinder `radius`/`diameter` consistency.
- **Member 4 (FastAPI & Engineering Validator)**: `TextInterpreter` already wired to `POST /generate/text`; `ClarificationService`, `ModificationService`, and `VisionService` expose ready-to-wire Python interfaces for Day 3/4 endpoints (`POST /clarify`, `POST /generate/image`, `POST /modify`).
