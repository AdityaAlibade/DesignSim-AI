# DesignSim AI — Day 4 Backend API Contract

**Author**: Member 4 — Pushp Tandekar  
**FastAPI App**: [main.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/main.py)  
**Routers**: [routes.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/api/routes.py), [health.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/api/health.py), [generate.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/api/generate.py), [validate.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/api/validate.py), [analyze.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/api/analyze.py), [history.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/api/history.py)  
**Shared Contract**: [design_schema.json](file:///c:/Users/aliba/Desktop/DesignSim-AI/contracts/design_schema.json)

---

## 1. Health & Observability

### `GET /health`
Returns both AI provider readiness and SQLite storage readiness without leaking environment secrets:
- `status`: `"healthy"`
- `ai_provider`: configured AI provider (`ollama` / `gemini`)
- `configured_model`: active text/vision model name
- `provider_ready` / `provider_available` / `provider_status`: distinct live availability status (`available` / `unreachable` / `unconfigured`)
- `database_connected` (`bool`), `database_status` (`"connected"` / `"uninitialized"` / `"unavailable"`), `database_schema_version` (`2`)

---

## 2. Core AI & Engineering Pipeline Endpoints

| Endpoint | Method | Purpose & Day 4 Persistence Behavior |
| :--- | :--- | :--- |
| `/generate/text` | `POST` | Extracts structured `DesignSpecification` from text prompt, validates deterministically, computes analysis if ready. Supports optional `design_id`, `name`, `operation_id` (idempotent replay when persisted). |
| `/generate/image` | `POST` | Multimodal vision extraction from uploaded sketch + optional prompt. Validates parameters, blocks CAD on `needs_clarification` / `unsupported`. Returns `X-Design-*` and sanitized `502`/`504` errors on provider failure. |
| `/clarify` | `POST` | Merges user clarification answers onto `current_specification` + `original_prompt`. Enforces optimistic `expected_revision` against SQLite (HTTP `409 STALE_DESIGN_REVISION`) and caches `operation_id` responses. |
| `/modify` | `POST` | Contextual natural-language design modification preserving unchanged dimensions. Validates against SQLite optimistic revision (`409` on mismatch), rolls back on failure, supports `operation_id` idempotency. |
| `/validate` | `POST` | Zero-AI deterministic engineering validator (`ValidationResponse`: `valid`, normalized `specification`, `errors`, `warnings`). |
| `/analyze` | `POST` | Zero-AI deterministic mass/area/volume calculator (`AnalysisResponse`, HTTP `422` when geometry is invalid or incomplete). |

---

## 3. Day 4 Live Persistent History, Revisions, Confirmation & Reports

Previously deferred HTTP `501` endpoints are now **LIVE** in [history.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/api/history.py):

### `GET /history`
Paginated, SQL-injection-safe design list via parameterized queries.
- Query params: `q` (matches `name`, `original_prompt`, or `id`), `model_type`, `source_type`, `status`, `sort_by` (`updated_at` \| `created_at`), `sort_order` (`asc` \| `desc`), `limit` (`1..100`), `offset` (`>= 0`).
- Response: `{"items": [...], "total": int, "limit": int, "offset": int}`.

### `POST /history` (HTTP `201 Created`)
Persists a validated design/revision record (`HistoryCreateRequest`: `specification`, `original_prompt`, `source_type`, optional `design_id`, `name`, `description`, `modification_instruction`, `provider_name`, `model_name`, `expected_base_revision`, `operation_id`, `cad_confirmed`, `cad_entity_id`, `cad_document_key`).
- Rejects invalid specs with `422 ENGINEERING_VALIDATION_FAILED`.
- Enforces stale base revision with `409 STALE_DESIGN_REVISION`.

### `GET /designs/{design_id}` & `PATCH /designs/{design_id}`
- `GET`: Returns full `design` summary, `current_revision`, `current_specification`, `engineering_analysis`, and ordered `revisions` list (or `404 DESIGN_NOT_FOUND`).
- `PATCH`: Updates editable metadata (`name` and/or `description`) cleanly (`DesignMetadataUpdateRequest`).

### `GET /designs/{design_id}/revisions` & `GET /designs/{design_id}/revisions/{revision_id}`
- Lists all immutable revisions for `design_id`, or retrieves one exact revision (`404 REVISION_NOT_FOUND` if missing or owned by a different `design_id`).

### `POST /designs/{design_id}/revisions/{revision_id}/restore`
**Zero-AI Safe Revision Restoration** (`RevisionRestoreRequest`: optional `expected_base_revision`, `operation_id`).
- Loads historical `specification_json`, re-validates under current engineering rules (`422` if obsolete/invalid), and appends a new monotonic revision with `source_type="restoration"`, `provider_name="history_restore"`, `model_name="immutable_snapshot"`, `restored_from_revision_id`, and `revision_status="validated"`.
- Preserves earlier revisions and keeps `current_revision_id` pointing at the previous committed revision until CAD confirmation succeeds.

### `POST /designs/{design_id}/revisions/{revision_id}/confirm`
**Atomic CAD Execution Commit / Failure Recording** (`RevisionConfirmRequest`: `succeeded`, optional `expected_base_revision`, `operation_id`, `cad_entity_id`, `cad_document_key`, `error_code`, `error_message`).
- `succeeded=True`: transitions revision to `committed`, records `committed_at`, updates `designs.current_revision_id` and `current_revision_number`.
- `succeeded=False`: marks only the candidate revision as `failed`, recording `error_message` while keeping the prior committed revision intact on `designs`.
- Replaying the same request or matching `operation_id` returns `idempotent_replay: true` cleanly.

### `POST /report` & `GET /reports/{report_id}`
**Deterministic Engineering Report Generation & Retrieval** (`ReportRequest`: optional `design_id`, `revision_id`, `specification`, `format` (`"json"` \| `"text"`), `include_history`).
- Compatible both with persisted designs (`design_id` / `revision_id`, storing the generated report in `engineering_reports` for retrieval via `GET /reports/{report_id}`) and stateless `DesignSpecification` payloads (matching C# `ApiClient.RequestReportAsync` in [ApiClient.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.Plugin/Services/ApiClient.cs) with HTTP `200`).
- Includes `report_id`, `design_name`, `model_type`, `parameters`, `material`, `nominal_density_kg_m3`, `area_mm2`, `gross_volume_mm3`, `removed_volume_mm3`, `net_volume_mm3`, `volume_cm3`, `estimated_mass_grams`, `estimated_mass_kg`, `validation_outcome`, `warnings`, `revision_history_summary`, `limitations`, `generated_at`, `format`, and optional `report_text`.
