# API Communication Contract

All communication between the AutoCAD plugin, FastAPI backend, and Gemini AI conforms to [contracts/design_schema.json](../contracts/design_schema.json).

## Canonical JSON Example

```json
{
  "schema_version": "1.0",
  "status": "ready",
  "model_type": "mounting_plate",
  "units": "mm",
  "parameters": {
    "length": 100,
    "width": 60,
    "thickness": 5,
    "hole_diameter": 8,
    "hole_count": 4,
    "edge_offset": 10
  },
  "material": "aluminium",
  "missing_parameters": [],
  "clarification_questions": []
}
```

## Day 1 Endpoints

| Method | Path | Purpose | Status |
|---|---|---|---|
| `GET` | `/health` | Service health & Gemini env readiness | Implemented |
| `POST` | `/generate/text` | Text prompt to CAD JSON (Day 1 mock) | Implemented (Mock) |
| `POST` | `/validate` | Deterministic geometric validation | Implemented |

## Planned Endpoints (Days 2–6, currently `501 Not Implemented`)

- `POST /generate/image` — Engineering sketch upload to CAD JSON
- `POST /clarify` — Answer clarification questions for missing dimensions
- `POST /modify` — Conversational parameter modification
- `POST /analyze` — Deterministic mass, volume, and bounding-box calculations
- `POST /report` — Engineering summary report export
- `GET /history` & `POST /history` — SQLite design history persistence

