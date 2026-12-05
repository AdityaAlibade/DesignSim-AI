# DesignSim AI — Day 3 Backend API Contract (`backend/app/api/`, `contracts/design_schema.json`)

Shared HTTP JSON contract synchronizing **Member 1 (`DesignSim.Core` / `ApiClient`)**, **Member 2 (`DesignSim.CadEngine`)**, **Member 3 (`backend/app/ai/`)**, and **Member 4 (`backend/app/api/` & `engineering/`)**.

---

## 1. Updated API Endpoint Matrix

| Endpoint | Purpose | Implementation Status | Automated Verification | Live Verification | Plugin Compatibility |
|---|---|---|---|---|---|
| `GET /` | Service metadata & discovery links | **IMPLEMENTED** | `test_health.py` (`200`) | Live Uvicorn Check `01` (`200`) | Compatible |
| `GET /health` | Backend availability & bounded `0.75 s` AI provider reachability | **IMPLEMENTED** | `test_health.py`, `test_day3_member4_backend.py` | Live Uvicorn Check `02` (`200`, `available=True`) + C# `--live-backend` | Compatible (`HealthResponse` additive fields) |
| `POST /generate/text` | NL prompt -> async AI -> normalization -> engineering validation -> `DesignResponse` | **IMPLEMENTED** | `test_api.py`, `test_day3_member4_backend.py` | Live Uvicorn Checks `03–05` (`gemma4:latest`) + C# `MainViewModel` | Compatible (`TextGenerationRequest`) |
| `POST /generate/image` | Sketch validation + OpenCV CLAHE/deskew + Vision AI -> `DesignResponse` | **IMPLEMENTED** | `test_api.py`, `test_day3_member4_backend.py` | Live Uvicorn Checks `15–17` (`gemma4:latest` Vision) | Compatible (`file` + `prompt` multipart) |
| `POST /clarify` | Multi-round clarification preserving partial context + optional `design_id`/`expected_revision` | **IMPLEMENTED** | `test_api.py`, `test_day3_member4_backend.py` | Live Uvicorn Check `06` + `test_live_backend_e2e.py` | Compatible (`ClarificationRequest`) |
| `POST /modify` | Contextual modification (absolute/relative/%/material/LLM patch) + validation + `409`/`422` guards | **IMPLEMENTED** | Cases A–J + `409` revision guard (`test_day3_member4_backend.py`) | Live Uvicorn Checks `07–08, 14` + C# `ModifyAsync` | Compatible (`ModificationRequest`, additive `design_id`/`expected_revision`) |
| `POST /validate` | Deterministic engineering & CAD-parity validation (zero AI dependency) | **IMPLEMENTED** | `test_validator.py`, `test_api.py`, `test_day3_member4_backend.py` | Live Uvicorn Checks `09–11` + C# `ValidateAsync` (`5/5` ref models) | Compatible (`ValidationResponse`) |
| `POST /analyze` | Deterministic analytical area, gross/removed/net `mm³` & `cm³` volume, nominal mass (`g` & `kg`) | **IMPLEMENTED** | `test_calculations.py`, `test_day3_member4_backend.py` | Live Uvicorn Checks `12–14` + C# `AnalyzeAsync` (`5/5` ref models) | Compatible (`AnalysisResponse` additive `volume_cm3`, `estimated_mass_kg`) |
| `POST /report` | Engineering summary report stub | **DEFERRED (`501`)** | `test_api.py` (`501`) | Live Uvicorn Check `18.3` (`501`) | Not called by plugin |
| `GET /history` | Design history listing stub | **DEFERRED (`501`)** | `test_api.py` (`501`) | Live Uvicorn Check `18.1` (`501`) | Not called by plugin |
| `POST /history` | Design history persistence stub | **DEFERRED (`501`)** | `test_api.py` (`501`) | Live Uvicorn Check `18.2` (`501`) | Not called by plugin |

---

## 2. Shared Contract (`contracts/design_schema.json` v1.0)

Aligned across `contracts/design_schema.json`, `backend/app/schemas/design.py`, and `plugin/DesignSim.Core/Models/DesignSpecification.cs`:

- `schema_version`: `"1.0"`
- `status`: `"ready" | "needs_clarification" | "invalid" | "unsupported" | "error"`
- `model_type`: `"mounting_plate" | "rectangular_plate" | "box" | "cylinder" | "l_bracket" | "circular_flange" | "unsupported"`
- `units`: `"mm" | "cm" | "m" | "in" | "inch"` (always normalized to `"mm"` by `/validate`, `/analyze`, and finalized `/generate/*`, `/clarify`, `/modify` responses)
- `parameters`: `length`, `width`, `thickness`, `height`, `radius`, `diameter`, `hole_diameter`, `hole_count`, `edge_offset`, `hole_positions`, `outer_diameter`, `inner_diameter`, `bore_diameter`, `bolt_hole_diameter`, `bolt_hole_count`, `bolt_circle_diameter`

---

## 3. Revision Management & Structured Error Envelope

- **Request-Scoped Revision Control** ([generate.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/api/generate.py), [requests.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/schemas/requests.py)):
  - `ModificationRequest` and `ClarificationRequest` accept optional `design_id` and `expected_revision`.
  - When provided, a stale `expected_revision` returns **HTTP `409 Conflict`** (`error_code="STALE_DESIGN_REVISION"`). Successful updates return `X-Design-Id` and incremented `X-Design-Revision` headers; failed (`422`) modifications never advance revisions or overwrite state.
  - Stateless callers omitting `design_id` carry full explicit specification context with zero shared mutable global state.
- **Error Envelope (`ErrorResponse`)**: `{ "status": "error", "error_code": "...", "message": "...", "details": [...] }`
  - `400`: `INVALID_IMAGE` (empty file), `INVALID_CLARIFICATION_ANSWERS`
  - `409`: `STALE_DESIGN_REVISION`
  - `413`: `PAYLOAD_TOO_LARGE` (`> max_upload_size_mb`, default 10 MB)
  - `415`: `UNSUPPORTED_MEDIA_TYPE` (non-PNG/JPG/JPEG)
  - `422`: `REQUEST_VALIDATION_ERROR`, `ENGINEERING_VALIDATION_FAILED`, `MODIFICATION_FAILED`, `CLARIFICATION_FAILED`, `INVALID_IMAGE` (corrupted/unreadable image)
  - `502`: `AI_INTERPRETATION_ERROR` (malformed/unrepairable AI JSON, truncated single-line safe summary)
  - `503`: `AI_PROVIDER_UNAVAILABLE`
  - `504`: `AI_PROVIDER_TIMEOUT`
