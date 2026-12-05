# DesignSim AI — Day 3 Cross-Member Integration Dependencies (Member 1 Perspective)

This document records the exact interface contracts consumed by Member 1 (`DesignSim.Plugin` and `DesignSim.Core`) across Members 2, 3, and 4 for combined Day 3 integration testing.

---

## 1. Dependencies on Member 2 (`DesignSim.CadEngine`)

| Capability | Existing Interface Used by Member 1 | Integration Status | Notes |
|---|---|---|---|
| Specification-driven CAD generation | `CadEngineService.Generate(Document? document, DesignSpecification? specification, CadGenerationOptions? options = null) -> CadGenerationResult` | Integrated in [CadIntegrationService.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.Plugin/Services/CadIntegrationService.cs) | Supports `rectangular_plate`, `box`, `mounting_plate` (0, 4 symmetric, explicit `hole_positions`), `cylinder`, `l_bracket`, `circular_flange` |
| Atomic single-transaction CAD regeneration / replacement | `CadEngineService.Regenerate(Document? document, DesignSpecification? specification, ObjectId? previousEntityId = null, CadGenerationOptions? options = null) -> CadGenerationResult` | Integrated in `CadIntegrationService.RegenerateGeometry(...)` | Constructs & verifies replacement `Solid3d`, copies translation/visual properties, appends XData, and erases `previousEntityId` inside ONE atomic transaction; rolls back cleanly on any failure |
| Entity tracking, placement preservation & document ownership | `CadGenerationResult` (`EntityId`, `PreviousEntityId`, `PlacementPreserved`, `PreviousEntityMissing`, `DocumentKey`, `Revision`) + `CadErrorCodes` (`MissingEntity`, `WrongDocument`, `UnsupportedPlacementTransform`, `TransactionFailed`) | Integrated (`AutoCadDocumentContextProvider` + `PlacementValidator`) | Verifies `candidate.Database == doc.Database && !ent.IsErased`; detects externally scaled entities and preserves rigid `MOVE` displacement, layer, color, and linetype |
| Native AutoCAD runtime verification | AutoCAD 2026 `Solid3d` creation, Boolean subtraction/union, atomic replacement erase, `DSREGENERATE` | **Pending Combined Manual Testing** | Host-independent MSTest (`30/30`) & Plugin/HTTP (`44/44`) passed; live AutoCAD runtime tests documented in [DAY3_MEMBER2_MANUAL_TESTING.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/DAY3_MEMBER2_MANUAL_TESTING.md) |

---

## 2. Dependencies on Member 3 (`backend/app/ai/`)

| Capability | Expected Behaviour for Member 1 UI | Integration Status | Notes |
|---|---|---|---|
| Contextual modification (`ModificationService`) | Preserve unchanged parameters (`length`, `width`, `hole_diameter`, `hole_count`, `edge_offset`, `material`) when modifying dimensions directly, relatively (`+20 mm`), by `%` (`+25%`), multi-field, or via natural-language `ModificationPatch` | **Verified Day 3** (`96` offline + live `gemma4:latest` Case 8 & Case 8B) | Deterministic parser + `ModificationPatch` structured schema + `SCALAR_EDITABLE_FIELDS` guard; deep-copy guarantees original `existing_spec` stays intact |
| Structured multi-round clarification (`ClarificationService`) | Accept `ClarificationRequest { specification, answers, original_prompt }` without dropping recognized dimensions or stale `missing_parameters` | **Verified Day 3** (unit multi-round test + live Case 6/7 & `test_live_backend_e2e`) | Resets `missing_parameters` from `detect_missing_parameters(spec)` so answered items cleanly transition to `status="ready"` |
| Vision sketch interpretation (`VisionService` & `image_processing.py`) | Never return invalid enum values (`status="complete"` or `"null"` string sentinels); apply non-destructive CLAHE & conservative deskew safely | **Verified Day 3** (offline + 19 live Ollama/E2E tests) | Preserves `original_bgr` unchanged; never guesses physical dimensions from pixel lengths |
| Redacted AI diagnostics (`diagnostics.py` / `AI_DEBUG_LOGGING`) | Emit safe `AIInvocationTrace` (`request_id`, `operation`, `provider`, `model`, `latency_ms`, `repair_attempts`, `final_status`) with zero secret or raw-image exposure | **Verified Day 3** (unit test + safe default `AI_DEBUG_LOGGING=false`) | Redacts `GEMINI_API_KEY`, Bearer tokens, and generic `api_key=...` patterns |

---

## 3. Dependencies on Member 4 (`backend/app/api/`, `engineering/`, `schemas/`)

| Endpoint | Request / Response Contract Verified | Integration Status | Notes |
|---|---|---|---|
| `GET /` & `GET /health` | `RootResponse` & `HealthResponse` (`status`, `version`, `ai_provider`, `configured_model`, `provider_ready`, `provider_available`, `provider_status`, `gemini_*`, `ollama_configured`) | **Verified Day 3** (`test_health.py`, `test_day3_member4_backend.py`, live Uvicorn HTTP) | Fast `0.75 s` bounded Ollama `/api/tags` reachability check; backend stays `200 healthy` when Ollama is offline |
| `POST /generate/text` | `TextGenerationRequest { prompt }` -> `DesignResponse` (`200`), or `ErrorResponse` (`422`, `502`, `503`, `504`) | **Verified Day 3** (`mock` + live `gemma4:latest` Uvicorn HTTP + C# `ApiClient`) | Enforces `_finalize_spec_for_response` deterministic engineering validation before returning `status="ready"` |
| `POST /generate/image` | Multipart `file` + optional `prompt` -> `DesignResponse` (`200`) / `ErrorResponse` (`400`, `413`, `415`, `422`, `502`, `503`) | **Verified Day 3** (live Uvicorn HTTP with Ollama Vision + corrupted/empty/oversized HTTP checks) | Preserves original BGR; never fabricates dimensions or returns raw stack traces |
| `POST /validate` | `DesignSpecification` -> `ValidationResponse { valid, errors, warnings, specification }` | **Verified Day 3** (aligned 1:1 with Member 2 `CadSpecificationMapper.cs`) | Fixed `box` `height`/`thickness` conflict & `mounting_plate` `hole_positions` count inference parity with C# |
| `POST /analyze` | `AnalysisRequest { specification }` -> `AnalysisResponse` (`area_mm2`, `gross/removed/net_volume_mm3`, additive `volume_cm3`, `material_density_kg_m3`, `estimated_mass_grams`, additive `estimated_mass_kg`, `warnings`, `assumptions`) | **Verified Day 3** (Cases A–F reference values + all 6 shapes + live Uvicorn + C# `--live-backend`) | Rejects invalid geometry with `422 ENGINEERING_VALIDATION_FAILED`; supports `abs_plastic` (`1040 kg/m³`) while leaving generic `plastic`/`unspecified` `null` |
| `POST /clarify` | `ClarificationRequest { specification, answers, original_prompt?, design_id?, expected_revision? }` -> `DesignResponse` (`200`) / `409 Conflict` | **Verified Day 3** (3-round rectangular plate -> `30000 mm³` + live Uvicorn HTTP + C# UI) | Preserves partial context & clears stale `missing_parameters`; optional `design_id`/`expected_revision` |
| `POST /modify` | `ModificationRequest { specification, instruction, design_id?, expected_revision? }` -> `DesignResponse` (`200`) / `ErrorResponse` (`409`, `422`, `502`, `503`) | **Verified Day 3** (Cases A–J + `409 STALE_DESIGN_REVISION` + live `gemma4:latest` Uvicorn + C# `ModifyAsync`) | Preserves original spec & revision on `422`/`409`; distinguishes vague comparative `needs_clarification` from missing-param `ready` |
| `GET /history`, `POST /history`, `POST /report` | Planned Days 5–6 stubs | **DEFERRED (`501 Not Implemented`)** | Explicitly returns HTTP `501` (`test_planned_future_endpoints_return_501`) |
