# Day 4 Integration Dependencies — Member 1 Handoff

**Reporter**: Member 1 — Aditya Bachute (AutoCAD Plugin & UI Developer)  
**Target Branch**: `main`

---

## 1. Dependencies on Member 2 (CAD Geometry Engine)

- **Required Interfaces Preserved**:
  - `CadEngineService.Generate(Document, DesignSpecification)`
  - `CadEngineService.Regenerate(Document, DesignSpecification, ObjectId)`
  - Consumed exclusively via [CadIntegrationService.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.Plugin/Services/CadIntegrationService.cs).
- **Explicit Hole Coordinates & Rollback**:
  - Section 4 now lets the user edit `HolePositions` (`ExplicitHoleCoordinateItem`) directly in WPF or toggle corner-vs-explicit patterns; `CadParameterMapper` prioritizes `HolePositions` cleanly.
  - Member 1 `RestoreSelectedRevisionAsync` depends on `CadEngineService.Regenerate` preserving or safely replacing `previousEntityId` and returning structured errors without partially corrupting ModelSpace when regeneration fails.

---

## 2. Dependencies on Member 3 (AI & Computer Vision)

- **Clarification & Natural Language Modification**:
  - Member 1 preserves `original_prompt` across `POST /clarify` and sends full current `DesignSpecification` + instruction to `POST /modify`.
  - When Member 3 tightens `POST /generate/image` accuracy or multi-turn clarification prompts, **Inspect Sketch Params (No CAD)** in Member 1's UI will immediately populate the extracted fields for user review prior to CAD generation.
- **Health Provider Reporting**:
  - UI now displays `configured_model` and `provider_available` / `provider_ready` separately from FastAPI connectivity.

---

## 3. Dependencies on Member 4 (Backend & Engineering Validation)

- **Deferred Endpoints Currently Returning HTTP `501`**:
  - Inspection of `backend/app/api/planned.py` confirms `GET /history`, `POST /history`, and `POST /report` currently return HTTP `501 Not Implemented`.
  - **Member 1 Mitigation**:
    - Section 6 Revision History is explicitly labeled **"Session-Only — Backend Persistence Deferred (HTTP 501)"**.
    - Section 10 **Export Report** calls `POST /report` via `ApiClient.RequestReportAsync()` and handles HTTP `501` honestly without faking exported PDF/HTML reports.
  - When Member 4 implements `/history` or `/report` in Day 5–6, Member 1 can bind persistent history hydration and report file saving directly onto the existing hooks without breaking Day 4 contracts.
- **Optimistic Concurrency Headers/Fields**:
  - Member 1 already transmits `design_id` and `expected_revision` in `ClarificationRequest` / `ModificationRequest`, parses `X-Design-Revision` response headers, and cleanly handles HTTP `409 Conflict` rollbacks.

---

## 4. Member 2 (CAD Geometry Engine) Integration Notes & Dependencies

- **Member 2 -> Member 1 Interface Contracts**:
  - Preserved `CadEngineService.Generate` / `Regenerate` and `CadGenerationOutcome` cleanly while adding `GeometryReplaced` (false on material-only XData updates) and new facade methods on `CadEngineService` / `ICadGenerationService`:
    - `RestoreRevision(doc, historicalSpec, currentEntityId, targetRevision, options)`
    - `UndoLastGeometryChange(doc, previousSpec, currentEntityId, targetRevision, options)`
    - `ExportDesign(doc, entityId, outputPath, format, overwrite)` (`Wblock` `.dwg` / `.dxf`) & `SaveDrawingAs(doc, outputPath, overwrite)`
    - `TryReadEntityMetadata(doc, entityId)`
- **Member 2 <-> Member 3 / Member 4 Shared Contract & Validation Parity**:
  - Parameter semantics, explicit `hole_positions` precedence warning, `hole_positions: []` conflict error, `1.5 mm` tight edge/ligament warnings, positive remaining area guard, and all 6 shape volume formulas match Member 4 (`validator.py` / `calculations.py`) and shared `contracts/design_schema.json`.
  - Material-only updates intentionally preserve existing `Solid3d` geometry without Boolean rebuild while Member 4 remains the sole authoritative source for material densities and theoretical mass calculations.
  - Persistent backend revision storage (`/history` currently HTTP `501`) and PDF/HTML engineering reports (`/report` currently HTTP `501`) remain owned by Member 4 for Day 5–6; Member 2 tracks only local entity identity, XData metadata, and atomic ModelSpace replacement.

---

## 5. Member 3 (AI & Computer Vision) Integration Notes & Dependencies

- **Provider Configuration & Working Directory Behavior**:
  - `backend/app/config.py` currently reads `env_file=".env"` relative to the current working directory. Member 4 should resolve `.env` relative to `backend/` (e.g., `Path(__file__).resolve().parents[1] / ".env"`) in Day 4 backend work so launching Uvicorn or pytest from repo root never falls back silently to unconfigured `ai_provider="gemini"`.
- **Gemini Live Verification Status**:
  - Only local Ollama (`gemma4:latest`, `supports_vision=True`) is configured in `.env`. Live Gemini API comparison remains **NOT CONFIGURED** unless valid `GEMINI_API_KEY` and `GEMINI_MODEL` are supplied externally during combined testing.
- **Vision Handwritten / Dense-Label Sketch Limits**:
  - On `gemma4:latest`, clean synthetic digital & synthetic handwritten-style plates achieved `100%` model classification and `80%` required parameter extraction with `0%` hallucination (`V08_l_bracket_sketch` and `V10_explicit_holes_sketch` safely returned `needs_clarification`). Combined UI/manual testing should use Member 1's new **Inspect Sketch Params (No CAD)** review workflow for user verification prior to CAD generation.
- **Deferred Persistence & Reports (`/history`, `/report`)**:
  - Member 3 does not maintain backend session databases or commit revisions; Member 4 owns authoritative `/validate`, `/analyze`, and upcoming Day 5–6 `/history` and `/report` persistence.

---

## 6. Member 4 (Backend & Persistence) Final Day 4 Handoff

- **Working-Directory `.env` & SQLite Storage Resolved**:
  - `backend/app/config.py` now resolves `DEFAULT_ENV_FILE = BACKEND_DIR / ".env"` and `sqlite:///./data/designsim.db` cleanly regardless of working directory.
  - `GET /health` now exposes `database_connected`, `database_status`, and `database_schema_version` (`2`) alongside AI provider readiness.
- **Previously Deferred `501` Endpoints Are Now LIVE**:
  - Replaced legacy `501` placeholders in `planned.py` with live SQLite-backed routes in [history.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/api/history.py):
    - `GET /history` (search/filter/sort/pagination), `POST /history` (HTTP `201`), `GET /designs/{design_id}`, `PATCH /designs/{design_id}`
    - `GET /designs/{design_id}/revisions`, `GET /designs/{design_id}/revisions/{revision_id}`
    - `POST /designs/{design_id}/revisions/{revision_id}/restore` (zero-AI snapshot restoration)
    - `POST /designs/{design_id}/revisions/{revision_id}/confirm` (atomic CAD commit/fail state update + idempotency)
    - `POST /report` (HTTP `200`, supports both persisted `design_id`/`revision_id` and stateless `DesignSpecification` from `ApiClient.RequestReportAsync`) and `GET /reports/{report_id}`
  - Updated live backend check in `plugin/DesignSim.Plugin.Tests/Program.cs` (`--live-backend`) to assert HTTP `200` on `POST /report` (**54 passed, 0 failed** against live Day 4 Uvicorn).
  - *Note for Combined Team Sync*: Offline unit test `"Day 4 Report & ClearInputs"` in `Program.cs` uses a mocked `StubHttpHandler` returning `501`; combined UI enhancements can now bind directly to live `/history` and `/report` responses cleanly.

---

## 7. Shared Combined Day 4 Manual Verification

- Native AutoCAD 2026 UI, ModelSpace geometry, end-to-end AI, and persistent backend verification tests ([DAY4_MEMBER1_MANUAL_TESTING.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/DAY4_MEMBER1_MANUAL_TESTING.md), [DAY4_MEMBER2_MANUAL_TESTING.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/DAY4_MEMBER2_MANUAL_TESTING.md), [DAY4_MEMBER3_MANUAL_TESTING.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/DAY4_MEMBER3_MANUAL_TESTING.md), and [DAY4_MEMBER4_MANUAL_TESTING.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/DAY4_MEMBER4_MANUAL_TESTING.md)) are deferred until combined Day 4 integration testing.
