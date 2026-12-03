# DesignSim AI — Backend API Communication Contract

- **Base URL (Development)**: `http://127.0.0.1:8000`
- **Swagger UI / OpenAPI**: `http://127.0.0.1:8000/docs` | `http://127.0.0.1:8000/openapi.json`
- **Startup Command** (from `backend/`):
  ```powershell
  .\.venv\Scripts\python.exe -m uvicorn app.main:app --host 127.0.0.1 --port 8000
  ```
- **Canonical JSON Schema**: [contracts/design_schema.json](../contracts/design_schema.json) (`schema_version = "1.0"`)

> **Cross-Member Contract Alignment**: Compatible across Member 1 (`DesignSim.Core` / `ApiClient.cs`), Member 2 (`DesignSim.CadEngine`), Member 3 (`app/ai/`), and Member 4 (`app/api/` & `app/engineering/`). Baseline v1.0 models plus Day 2 extensions (`rectangular_plate`, `cylinder`, `inch`, nullable flange parameters) are validated consistently in both Python and C#.

---

## 1. Endpoint Implementation Status

| Method | Path | Purpose | Status |
|---|---|---|---|
| `GET` | `/` | Root discovery metadata | **Implemented** |
| `GET` | `/health` | Lightweight backend health & safe provider flags | **Implemented** |
| `POST` | `/generate/text` | Natural-language prompt → validated CAD JSON | **Implemented (AI + deterministic validation)** |
| `POST` | `/validate` | Deterministic unit & geometry validation | **Implemented** |
| `POST` | `/analyze` | Deterministic area, volume & mass calculation | **Implemented** |
| `POST` | `/clarify` | Multi-round clarification merge + revalidation | **Implemented (Day 2)** |
| `POST` | `/generate/image` | Multipart sketch upload (`.png`/`.jpg`/`.jpeg`) → CV + vision AI | **Implemented (Secondary Day 2)** |
| `POST` | `/modify` | Incremental parameter modification preserving untouched fields | **Implemented (Secondary Day 2)** |
| `POST` | `/report` | Engineering summary report | **Planned (Day 5 — returns `501`)** |
| `GET` / `POST` | `/history` | SQLite design history | **Planned (Day 5 — returns `501`)** |

---

## 2. Conventions & Validation Rules

- **Units**: Canonical internal unit is **`mm`**. Inputs in `cm`, `m`, `in`, or `inch` are deterministically scaled to `mm` once without double conversion (`1 cm = 10 mm`, `1 m = 1000 mm`, `1 in = 25.4 mm`).
- **Supported `model_type` & Required Parameters**:
  - `mounting_plate`: `length`, `width`, `thickness > 0`; if `hole_count > 0`, requires `hole_diameter > 0` and placement (`edge_offset` for `hole_count == 4`, or explicit `hole_positions` matching `hole_count`).
  - `rectangular_plate` / `box`: `length > 0`, `width > 0`, `thickness > 0`.
  - `cylinder`: `height > 0` and (`radius > 0` or `diameter > 0`); if both supplied, `diameter == 2 * radius`.
  - `l_bracket`: `length > 0`, `width > 0`, `height > 0`, `thickness > 0`, `thickness < min(length, height)`.
  - `circular_flange` *(Secondary)*: `outer_diameter > inner_diameter > 0`, `thickness > 0`, optional validated bolt circle (`bolt_hole_count`, `bolt_hole_diameter`, `bolt_circle_diameter`).
- **Safety Limits**: `MaxDimensionMm = 100,000.0`, `MaxHoleCount = 64`.

---

## 3. Endpoint Request & Response Contracts

### `GET /health`
- **200 OK**:
  ```json
  {
    "status": "healthy",
    "service": "DesignSim AI Backend",
    "version": "0.1.0",
    "ai_provider": "ollama",
    "configured_model": "gemma4:latest",
    "gemini_configured": false,
    "gemini_model_configured": false,
    "ollama_configured": true,
    "provider_ready": true,
    "environment": "development"
  }
  ```

### `POST /generate/text`
- **Request**: `{"prompt": "Create an aluminium mounting plate ..."}`
- **200 OK**: Validated `DesignResponse` (`DesignSpecification` envelope).

### `POST /validate`
- **Request**: `DesignSpecification`
- **200 OK**: `ValidationResponse` (`{"valid": true, "errors": [], "warnings": [...], "specification": {...}}`).

### `POST /analyze`
- **Request**: `{"specification": <DesignSpecification>}`
- **200 OK**: `AnalysisResponse` (`area_mm2`, `gross_volume_mm3`, `removed_volume_mm3`, `net_volume_mm3`, `material`, `material_density_kg_m3`, `estimated_mass_grams`, `warnings`, `assumptions`).
- **422 Unprocessable Content**: Returned when geometry fails validation (`ENGINEERING_VALIDATION_FAILED`).

### `POST /clarify`
- **Request**: `{"specification": <DesignSpecification>, "answers": {"thickness": "5 mm"}, "original_prompt": null}`
- **200 OK**: Updated `DesignResponse` (either `status="ready"` or `status="needs_clarification"` if more fields remain missing, or `status="invalid"` if clarified values violate geometry rules).
- **400 Bad Request**: All answers blank (`INVALID_CLARIFICATION_ANSWERS`).

### `POST /generate/image`
- **Request**: `multipart/form-data` with required `file` (`.png`/`.jpg`/`.jpeg`, `<= MAX_UPLOAD_SIZE_MB`) and optional form field `prompt`.
- **200 OK**: Validated `DesignResponse` (or controlled `status="unsupported"` if configured provider lacks vision capability).
- **400 / 413 / 415 / 422 / 503**: Empty image (`400`), oversized file (`413`), unsupported media extension/format (`415`), corrupted/invalid pixels (`422`), vision provider unavailable (`503`).

### `POST /modify`
- **Request**: `{"specification": <DesignSpecification>, "instruction": "Increase the thickness to 8 mm."}`
- **200 OK**: Updated `DesignResponse` preserving all unchanged parameters.
- **422 Unprocessable Content**: Rejected modification violating engineering rules (`ENGINEERING_VALIDATION_FAILED`), preserving caller's original specification.

---

## 4. Standard Error Envelope (`ErrorResponse`)
Used consistently across `400`, `413`, `415`, `422`, `500`, `502`, `503`, `504` without exposing credentials or stack traces:
```json
{
  "status": "error",
  "error_code": "ENGINEERING_VALIDATION_FAILED",
  "message": "Design specification failed deterministic engineering validation.",
  "details": ["Parameter 'thickness' must be greater than 0 (got -5.0)."]
}
```
