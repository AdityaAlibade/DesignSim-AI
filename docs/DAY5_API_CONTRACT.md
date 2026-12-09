# DesignSim AI — Day 5 Frozen REST API Contract

**Member**: Member 4 — Pushp Tandekar  
**Contract Status**: **FROZEN FOR DAY 5 RELEASE** (`schema_version = "1.0"`)

---

## 1. Endpoints Inventory

| Endpoint | Method | Purpose | Request Schema | Response Schema / Status Codes |
| :--- | :--- | :--- | :--- | :--- |
| `/` | `GET` | Service metadata probe | — | `200 OK` (`service`, `status`, `schema_version`) |
| `/health` | `GET` | Subsystem health (Ollama probe + SQLite connectivity & schema version) | — | `200 OK` (`HealthResponse`) |
| `/generate/text` | `POST` | Text prompt → AI/deterministic spec + validation + optional DB persist | `TextGenerationRequest` | `200 OK` (`DesignResponse`), `409`, `422`, `502`, `503`, `504` |
| `/generate/image` | `POST` | Multipart `.png/.jpg/.jpeg` sketch + optional prompt → spec + validation | Multipart `file`, `prompt` | `200 OK` (`DesignResponse`), `400`, `413`, `415`, `422`, `503` |
| `/clarify` | `POST` | Merge user clarification answers with context + validation | `ClarificationRequest` | `200 OK` (`DesignResponse`), `400`, `409`, `422`, `502`, `503` |
| `/modify` | `POST` | Authoritative DB load + delta/patch modification + validation | `ModificationRequest` | `200 OK` (`DesignResponse`), `409`, `422`, `502`, `503` |
| `/validate` | `POST` | Deterministic engineering validation & mm unit normalization | `DesignSpecification` | `200 OK` (`ValidationResponse`), `422` (`REQUEST_VALIDATION_ERROR`) |
| `/analyze` | `POST` | Deterministic engineering area, gross/removed/net volume, mass estimate | `AnalysisRequest` (`{"specification": ...}`) | `200 OK` (`AnalysisResponse`), `422` (`ENGINEERING_VALIDATION_FAILED`) |
| `/history` | `GET` | Paginated & searchable saved design list (`limit`, `offset`, `search`) | Query params | `200 OK` (`DesignHistoryListResponse`) |
| `/history` | `POST` | Direct design/revision persistence | `DesignHistorySaveRequest` | `201 Created`, `409`, `422` |
| `/designs/{design_id}` | `GET` | Full design summary + committed/current spec + full revision history | Path param | `200 OK` (`DesignDetailResponse`), `404` (`DESIGN_NOT_FOUND`) |
| `/designs/{design_id}` | `PATCH` | Metadata rename/description update (does NOT create geometry revision) | `DesignMetadataUpdateRequest` | `200 OK` (`DesignSummary`), `404` |
| `/designs/{design_id}/revisions` | `GET` | Revision timeline ordered descending (`revision_number DESC`) | Path param | `200 OK`, `404` |
| `/designs/{design_id}/revisions/{revision_id}` | `GET` | Specific immutable revision snapshot (cross-design leakage rejected) | Path params | `200 OK`, `404` (`REVISION_NOT_FOUND`) |
| `/designs/{design_id}/revisions/{revision_id}/restore` | `POST` | Zero-AI validated restoration candidate from historical snapshot | `RevisionRestoreRequest` | `200 OK`, `404`, `409`, `422` |
| `/designs/{design_id}/revisions/{revision_id}/confirm` | `POST` | Atomic CAD commit/fail state transition (`measured_volume_mm3`, entity ID) | `RevisionConfirmRequest` | `200 OK`, `404`, `409` (`STALE_DESIGN_REVISION`) |
| `/report` | `POST` | Generate & persist JSON or text engineering report for target revision | `EngineeringReportRequest` | `200 OK`, `404`, `422` |
| `/reports/{report_id}` | `GET` | Retrieve persisted engineering report | Path param | `200 OK`, `404` (`REPORT_NOT_FOUND`) |

---

## 2. Standard Headers & Error Envelope

- **Response Headers**:
  - Every response includes `X-Request-Id` and timing logs (`duration_ms`).
  - Persisted `/generate/text`, `/clarify`, and `/modify` responses emit `X-Design-Id`, `X-Revision-Id`, `X-Design-Revision`, and `X-Revision-Status`.
- **Standard Error Envelope (`ErrorResponse`)**:
  ```json
  {
    "status": "error",
    "error_code": "STALE_DESIGN_REVISION | OPERATION_PAYLOAD_CONFLICT | ENGINEERING_VALIDATION_FAILED | REQUEST_VALIDATION_ERROR | DESIGN_NOT_FOUND | ...",
    "message": "Safe human-readable explanation without internal tracebacks or secrets.",
    "details": ["..."]
  }
  ```

---

## 3. Day 5 Stabilized Contract Behavior

1. **Payload Conflict Guard (`OPERATION_PAYLOAD_CONFLICT`, HTTP 409)**: Reusing an `operation_id` on `/generate/text`, `/clarify`, or `/modify` with a different request payload (computed via SHA-256 `request_hash`) returns HTTP `409` rather than returning an unrelated cached revision.
2. **Stale Commit Guard (`STALE_DESIGN_REVISION`, HTTP 409)**: Calling `/confirm` with `succeeded=true` on a previously `'failed'` revision or an out-of-order older revision returns HTTP `409`.
3. **CAD Volume Telemetry**: `RevisionConfirmRequest.measured_volume_mm3` (optional float) is persisted on `design_revisions.measured_volume_mm3` for CAD-to-backend analytical reconciliation.
