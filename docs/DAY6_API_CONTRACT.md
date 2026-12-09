# DesignSim AI — Day 6 Frozen REST API & C# Integration Contract

**Owner**: Pushp Tandekar (Member 4)  
**OpenAPI Spec**: `3.1.0` (`20` schemas, `18` path-method endpoints, `schema_version = "1.0"`)  

---

## 1. Verified Endpoints Summary

| Route | Method | AI Req | DB Write | Key Status Codes |
|---|---|:---:|:---:|---|
| `/` | `GET` | No | No | `200 OK` |
| `/health` | `GET` | Probe (`0.75s`) | Read-only URI | `200 OK` (`status="healthy"` if DB connected else `"degraded"`) |
| `/generate/text` | `POST` | Yes | Optional candidate | `200`, `409`, `422`, `502`, `503`, `504` |
| `/generate/image` | `POST` | Vision AI | No | `200`, `400`, `413`, `415`, `422`, `502`, `503` |
| `/clarify` | `POST` | Fallback | Optional candidate | `200`, `400`, `409`, `422`, `502`, `503` |
| `/modify` | `POST` | Fallback | Optional candidate | `200`, `409`, `422`, `502`, `503` |
| `/validate` | `POST` | No | No | `200`, `422` (`REQUEST_VALIDATION_ERROR`) |
| `/analyze` | `POST` | No | No | `200`, `422` (`ENGINEERING_VALIDATION_FAILED`) |
| `/history` | `GET` / `POST` | No | No / Yes | `200` / `201`, `409`, `422`, `503` |
| `/designs/{design_id}` | `GET` / `PATCH` | No | No / Metadata | `200`, `404`, `503` |
| `/designs/{design_id}/revisions` | `GET` | No | No | `200`, `404`, `503` |
| `/designs/{design_id}/revisions/{revision_id}` | `GET` | No | No | `200`, `404`, `503` |
| `/designs/{design_id}/revisions/{revision_id}/restore` | `POST` | No | Candidate `rev` | `200`, `404`, `409`, `422`, `503` |
| `/designs/{design_id}/revisions/{revision_id}/confirm` | `POST` | No | Atomic commit/fail | `200`, `404`, `409`, `503` |
| `/report` / `/reports/{report_id}` | `POST` / `GET` | No | Store report / No | `200`, `404`, `422`, `503` |

## 2. Python–C# Contract Compatibility

Verified cleanly against [test_cross_language_contract.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/tests/test_cross_language_contract.py) and `56/56` tests in `DesignSim.Plugin.Tests.exe`:
- `DesignStatus`: `"ready" | "needs_clarification" | "invalid" | "unsupported" | "error"`
- `Units`: Canonical `"mm"` after normalization (`cm`, `m`, `in`, `inch` accepted on input)
- `ErrorResponse`: `{"status": "error", "error_code": "...", "message": "...", "details": [...]}` (zero tracebacks or secrets)
- Headers: `X-Request-Id`, `X-Design-Id`, `X-Revision-Id`, `X-Design-Revision`, `X-Candidate-Revision`, `X-Revision-Status`
