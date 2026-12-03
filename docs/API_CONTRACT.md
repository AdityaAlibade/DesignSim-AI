# DesignSim AI — Backend API Communication Contract

- **Base URL (Development)**: `http://127.0.0.1:8000`
- **Swagger UI / OpenAPI**: `http://127.0.0.1:8000/docs` | `http://127.0.0.1:8000/openapi.json`
- **Startup Command** (from `backend/`):
  ```powershell
  .\.venv\Scripts\python.exe -m uvicorn app.main:app --host 127.0.0.1 --port 8000
  ```
- **Canonical JSON Schema**: [contracts/design_schema.json](../contracts/design_schema.json) (`schema_version = "1.0"`)

> **Contract Approval Status**: Baseline v1.0 (`mounting_plate`, `l_bracket`, `circular_flange`, `box`, `unsupported`) is active in `contracts/design_schema.json`. Additions used by Member 3 & 4 (`rectangular_plate`, `cylinder`, `error` status, `inch` unit alias) are documented below and **pending formal four-member sign-off** before updating `contracts/design_schema.json`.

---

## 1. Endpoint Implementation Status

| Method | Path | Purpose | Status |
|---|---|---|---|
| `GET` | `/` | Root discovery metadata | **Implemented** |
| `GET` | `/health` | Process health & provider config flags | **Implemented** |
| `POST` | `/validate` | Deterministic unit & geometry validation | **Implemented** |
| `POST` | `/analyze` | Deterministic area, volume & mass calculation | **Implemented** |
| `POST` | `/generate/text` | Natural-language prompt → validated CAD JSON | **Implemented (AI-backed via Member 3 `TextInterpreter`)** |
| `POST` | `/generate/image` | Sketch upload → CAD JSON | **Planned (Day 3 — returns `501`)** |
| `POST` | `/clarify` | Clarification answer loop | **Planned (Day 3 — returns `501`)** |
| `POST` | `/modify` | Conversational parameter edit | **Planned (Day 4 — returns `501`)** |
| `POST` | `/report` | Engineering summary report | **Planned (Day 5 — returns `501`)** |
| `GET` / `POST` | `/history` | SQLite design history | **Planned (Day 5 — returns `501`)** |

---

## 2. Conventions & Validation Rules

- **Units**: Internal geometry unit is **`mm`**. Inputs in `cm`, `m`, `in`, or `inch` are deterministically scaled to `mm` without double conversion.
- **Supported `model_type` & Required Parameters**:
  - `mounting_plate`: `length > 0`, `width > 0`, `thickness > 0`; if `hole_count > 0`, requires `hole_diameter > 0` and placement (`edge_offset` for `hole_count == 4`, or explicit `hole_positions` matching `hole_count`).
  - `rectangular_plate` / `box` / `l_bracket`: `length > 0`, `width > 0`, `thickness > 0`.
  - `cylinder`: `height > 0` and (`radius > 0` or `diameter > 0`).
  - `circular_flange`: `thickness > 0`.
- **Hole Placement (`edge_offset`)**: For symmetric 4-corner mounting plates (`hole_count = 4`), `edge_offset` is the perpendicular distance from each hole centre to its two adjacent plate edges:
  `(edge_offset, edge_offset)`, `(length - edge_offset, edge_offset)`, `(length - edge_offset, width - edge_offset)`, `(edge_offset, width - edge_offset)`.
  Every hole must lie strictly inside the plate (`r < x < length - r`, `r < y < width - r`) with pairwise centre distance `> 2r` (non-overlapping). Arbitrary hole counts without `hole_positions` are rejected.

---

## 3. Endpoint Contracts & Examples

### `GET /health`
- **200 OK**:
  ```json
  {
    "status": "healthy",
    "service": "DesignSim AI Backend",
    "version": "0.1.0",
    "ai_provider": "ollama",
    "gemini_configured": false,
    "gemini_model_configured": false,
    "ollama_configured": true
  }
  ```

### `POST /validate`
- **Request**: `DesignSpecification`
- **200 OK**:
  ```json
  {
    "valid": true,
    "errors": [],
    "warnings": [],
    "specification": {
      "schema_version": "1.0",
      "status": "ready",
      "model_type": "mounting_plate",
      "units": "mm",
      "parameters": {
        "length": 100.0,
        "width": 60.0,
        "thickness": 5.0,
        "hole_diameter": 8.0,
        "hole_count": 4,
        "edge_offset": 10.0
      },
      "material": "aluminium",
      "missing_parameters": [],
      "clarification_questions": []
    }
  }
  ```

### `POST /analyze`
- **Request**: `{"specification": <DesignSpecification>}`
- **200 OK** (example: 100×60×5 mm aluminium mounting plate with four Ø8 mm holes at 10 mm edge offset):
  ```json
  {
    "valid": true,
    "model_type": "mounting_plate",
    "units": "mm",
    "area_mm2": 6000.0,
    "area_meaning": "Gross rectangular XY footprint area (length * width)",
    "gross_volume_mm3": 30000.0,
    "removed_volume_mm3": 1005.309649,
    "net_volume_mm3": 28994.690351,
    "material": "aluminium",
    "material_density_kg_m3": 2700.0,
    "estimated_mass_grams": 78.285664,
    "assumptions": [
      "All linear dimensions normalized to millimetres (mm); volumes in mm^3."
    ]
  }
  ```
- **422 Unprocessable Content**: Returned when geometry fails validation (`ErrorResponse`).

### `POST /generate/text`
- **Request**: `{"prompt": "Create a plate of length 100 mm, width 60 mm and thickness 5 mm"}`
- **200 OK**: Validated `DesignResponse` (same shape as `DesignSpecification`).
- **503 Service Unavailable**: Configured AI provider unreachable/unconfigured/timed out (`AI_PROVIDER_UNAVAILABLE`).
- **502 Bad Gateway**: AI output failed JSON/contract parsing (`AI_INTERPRETATION_ERROR`).
- **422 Unprocessable Content**: Empty or oversized prompt (`REQUEST_VALIDATION_ERROR`).

---

## 4. Standard Error Envelope (`ErrorResponse`)
Used for `422`, `500`, `502`, `503` without exposing stack traces or credentials:
```json
{
  "status": "error",
  "error_code": "ENGINEERING_VALIDATION_FAILED",
  "message": "Design specification failed deterministic engineering validation.",
  "details": ["Parameter 'thickness' must be greater than 0 (got -5.0)."]
}
```
