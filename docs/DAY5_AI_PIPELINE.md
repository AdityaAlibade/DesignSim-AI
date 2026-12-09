# DesignSim AI — Day 5 Mentor AI & Computer Vision Pipeline Reference

**Author**: Member 3 — Pawan Ghule (AI & Computer Vision Developer)  
**Target Stack**: Python `3.14.0`, FastAPI, Pydantic, OpenCV/Pillow, Ollama `0.40.21` (`gemma4:latest`), C# AutoCAD 2026 Plugin.

---

## 1. What Is the Complete AI Architecture?

```text
User Prompt / Sketch Upload (.png/.jpg/.jpeg)
  ↓
Input & Upload Validation (generate.py max size/ext + TextInterpreter length <=4000 + image_processing.py decode/pixel/blank gate)
  ↓
OpenCV Preprocessing (resize <=1024 px, grayscale, CLAHE if low-std, conservative deskew, Gaussian blur, Canny edges, contour/Hough hints; pixel-only)
  ↓
Provider Selection (provider_factory.py -> OllamaService | GeminiService | MockAIProvider; never silent fallback)
  ↓
System Instruction + Structured JSON Schema (prompt_templates.py + ollama_service.py grammar)
  ↓
Provider Inference (raw text -> json_parser extract_first_json_object & strip fences)
  ↓
Safe Normalization & Conflict Checks (unit_normalizer.py + material_normalizer.py + clarification.py)
  ↓
Pydantic Validation & Bounded Repair (DesignSpecification / ModificationPatch; <=1–2 repairs)
  ↓
Deterministic Engineering Validation (app/engineering/validator.py — authoritative final gate)
  ↓
DesignResponse JSON -> Member 1 WPF Plugin -> Member 2 Native AutoCAD Solid3d Engine
```

## 2. What Exactly Goes to the AI?
- **Text Extraction**: `SYSTEM_INSTRUCTION` ([prompt_templates.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/prompt_templates.py)) defining strict roles, the 6 frozen `model_type` schemas (including `"box": length, width, height` separated in Day 5 `BUG-M3-006`), explicit `(x, y)` hole conventions, prohibited invention rules, and `<design_request>...</design_request>` untrusted wrapper (`build_text_to_json_prompt`).
- **Sketch Extraction**: `SKETCH_SYSTEM_INSTRUCTION` + preserved original image bytes (PNG-encoded) + non-metric pixel hints (`detected_shapes`, `detected_circles_count`, `possible_model_type`) from OpenCV (`build_sketch_prompt`), explicitly instructing never to map pixel counts to mm.
- **Contextual Modification**: `MODIFICATION_SYSTEM_INSTRUCTION` + current committed `DesignSpecification` JSON + `<modification_request>` (`ModificationPatch` structured grammar including `hole_positions` added in Day 5 `BUG-M3-002`). Notice common unambiguous edits (`±mm`, `±%`, `X% of current`, double/halve, explicit hole index or `(x,y)` moves, vague comparatives) execute deterministically in ~`2 ms` before invoking any LLM.
- **Ollama Grammar Enforcement**: `ollama_service.py` enforces JSON Schema constraints via `_VISION_OLLAMA_SCHEMA` (`DesignSpecification`) and `_MODIFICATION_PATCH_OLLAMA_SCHEMA` (`ModificationPatch`) with `temperature=0.1`, `num_predict=512`, and `think=False`.

## 3. What Exactly Comes Back?
Live raw responses conform deterministically to the schema constraints (`80/80` = `100.0%` first-pass schema validity in `day5-v2.0`). Representative synthetic benchmark extractions (`gemma4:latest`):
- Complete mounting plate: `{"schema_version":"1.0","status":"ready","model_type":"mounting_plate","units":"mm","parameters":{"length":100,"width":60,"thickness":5,"hole_count":4,"hole_diameter":8,"edge_offset":10},"material":"aluminium","missing_parameters":[],"clarification_questions":[]}`
- Unrecognizable turbine impeller sketch (`test_live_case_e`): `status="unsupported", model_type="unsupported"`.
- No-dimension sketch (`test_live_case_d`): `status="needs_clarification", length=null, width=null, thickness=null, missing=["length","thickness","width"]`.

## 4. What Does Python Do With the Response?
1. `json_parser.parse_raw_json_object` parses strict JSON (no `eval`/`exec`).
2. `sanitize_specification_payload` unwraps safe aliases (`flange -> circular_flange`, `dimensions -> parameters`, coerces numeric strings, strips `"none"` from `missing_parameters`, strips extra top-level keys) without inventing dimensions.
3. `normalize_units_to_mm` converts `cm`/`m`/`in` and mixed-unit payloads to canonical `"mm"` without double scaling (`BUG-M3-007` recovers declared top-level unit scaling on mixed prompts).
4. `normalize_material` enforces canonical material IDs and resets prompt-absent material back to `"unspecified"`.
5. `apply_missing_dimension_checks` checks inline shorthand/named conflicts (`BUG-M3-008`), semantic/alias conflicts (`BUG-M3-003`), unsupported mechanisms, negative/zero values, and required fields — downgrading optimistic `"ready"`/`"complete"` payloads cleanly to `"needs_clarification"` or `"invalid"`.
6. `_finalize_spec_for_response` runs Member 4's `validate_design_specification` as the final authoritative barrier.

## 5. What Does C# Receive?
C# (`DesignSim.Plugin` -> `DesignSim.CadEngine`) receives a validated `DesignResponse` matching [design_schema.json](file:///c:/Users/aliba/Desktop/DesignSim-AI/contracts/design_schema.json) (`schema_version`, `status`, `model_type`, `units="mm"`, `parameters`, `material`, `missing_parameters`, `clarification_questions`). Native AutoCAD execution is triggered **only** when `status == "ready"`.

## 6. What Happens When the AI Is Wrong?
- **Syntax/Schema Error**: Triggers bounded repair (`<=1` text, `<=2` vision/patch) with exact validation feedback and explicit prohibition against inventing dimensions. If still invalid, `/generate/text` & `/generate/image` fail safely (`HTTP 502` or controlled `"unsupported"` in `VisionService`) with zero CAD generation.
- **Wrong/Optimistic `ready` Status**: Downgraded by `apply_missing_dimension_checks` / `validate_design_specification` (`needs_clarification` or `invalid` / HTTP `422` on `/modify`).
- **Provider Crash / Timeout / Unavailable**: Maps cleanly to HTTP `503` (`AI_PROVIDER_UNAVAILABLE`) or `504` (`AI_PROVIDER_TIMEOUT`), preserving committed design state. CUDA `0xc0000409` runner errors auto-retry on CPU (`num_gpu=0`).

## 7. Which Model and Settings Are Used?
- Active Provider: `ollama` (`127.0.0.1:11434`, `ollama 0.40.21`), Model: `gemma4:latest` (`7.5B`, `Q4_K_M`, `131,072` ctx), `temperature=0.1`, `num_predict=512`, `think=False`, timeout `60 s` (`90 s` in benchmark), `GEMINI`: `NOT CONFIGURED`.

## 8. What Are the Measured Accuracy and Latency?
On frozen `day5-v2.0` (`80` live `gemma4:latest` cases): `100.0%` (`80/80`) final schema compliance, `100.0%` (`15/15`) exact complete text, `100.0%` (`15/15`) contextual modification with `90/90` unchanged fields preserved, `100.0%` (`5/5`) multi-round clarification, `0/13` hallucinated required dims, `8/12` digital sketches, `1/1` handwritten-style sketch, `1/29` (`3.45%`) unsafe false-ready (`V07` conflicting sketch), overall median latency `1572.6 ms` (`text=1653.8 ms`, `sketch=1576.2 ms`, `mod=2.1 ms`).

## 9. What Are the Limitations?
- Small `7.5B` Q4 vision inference remains weaker on dense bitmap dimension text (`V08` L-bracket, `V10` explicit hole coordinates, `V13` mounting holes) and once failed stochastically to notice visually contradicting labels on `V07` (`100 mm` vs `120 mm`).
- Handwritten recognition was tested on only `1` synthetic handwritten-style plate (`V05`) and must NOT be claimed reliable on arbitrary real photographed engineering drawings.
- Gemini live comparison is blocked (`NOT CONFIGURED`).

## 10. Can Invalid AI Output Generate Geometry?
At the backend/C# integration contract level: **No** — three independent deterministic barriers (`apply_missing_dimension_checks`, Member 4's `validate_design_specification`, and Member 2's `CadSpecificationMapper.TryMap` / `CadParameterMapper.TryMap`) block non-ready, invalid, incomplete, conflicting, or unsupported specifications before any `Solid3d` API executes. Live desktop AutoCAD runtime verification remains **DEFERRED TO COMBINED DAY 5 TESTING**.
