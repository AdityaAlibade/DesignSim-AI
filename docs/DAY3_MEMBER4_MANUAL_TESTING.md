# DesignSim AI — Day 3 Member 4 Combined Manual Testing Guide

Follow these steps during the combined Day 3 integration test session (Members 1–4). **All live AutoCAD / interactive WPF tests below remain DEFERRED until the combined session.**

---

## Prerequisites & Service Startup

1. **Start Ollama & Verify Configured Model**:
   ```powershell
   ollama list
   # Confirm gemma4:latest is installed (matching backend/.env OLLAMA_MODEL=gemma4:latest)
   ```
2. **Start FastAPI Backend** (in `backend\`):
   ```powershell
   .\.venv\Scripts\Activate.ps1
   uvicorn app.main:app --host 127.0.0.1 --port 8000
   ```
3. **Open Swagger Documentation**: Browse to `http://127.0.0.1:8000/docs`.

---

## Backend API & Engineering Manual Verification Steps

| Step | Scenario | Endpoint / Action | Expected Result | Combined Manual Status |
|---:|---|---|---|---|
| 1–4 | Startup, Docs, Health | Start Ollama (`gemma4:latest`), start Uvicorn on `:8000`, open `/docs`, call `GET /health` | `status="healthy"`, `ai_provider="ollama"`, `provider_available=true` | Automated Verified (`Uvicorn :8014`); Combined Manual: **DEFERRED** |
| 5 | Complete text generation | `POST /generate/text` with `"Create a 100 mm x 60 mm x 5 mm aluminium rectangular plate."` | `200`, `status="ready"`, `rectangular_plate`, `100/60/5`, `aluminium` | Automated Verified; Combined Manual: **DEFERRED** |
| 6 | Mounting plate generation | `POST /generate/text` with `"Create an aluminium mounting plate of length 100 mm, width 60 mm and thickness 5 mm with four through-holes of diameter 8 mm, with each hole centre 10 mm from its adjacent edges."` | `200`, `status="ready"`, `mounting_plate`, `hole_count=4`, `edge_offset=10` | Automated Verified; Combined Manual: **DEFERRED** |
| 7 | Missing dimension detection | `POST /generate/text` with `"Create a rectangular plate 100 mm long and 60 mm wide."` | `200`, `status="needs_clarification"`, `missing_parameters=["thickness"]` | Automated Verified; Combined Manual: **DEFERRED** |
| 8–9 | Multi-round clarification | Call `POST /clarify` round-by-round (`length: 100 mm` -> `width: 60 mm` -> `thickness: 5 mm`) | Preserves prior dimensions cleanly, transitions to `status="ready"` (`V=30000 mm³`) | Automated Verified; Combined Manual: **DEFERRED** |
| 10 | Contextual absolute edit | `POST /modify` `"Increase thickness to 8 mm."` on ref mounting plate | `200`, `thickness=8`, unchanged params preserved, `V=46391.5046 mm³` | Automated Verified; Combined Manual: **DEFERRED** |
| 11 | Relative modification | `POST /modify` `"Increase length by 20 mm."` | `200`, `length=120`, `V=34994.6904 mm³` | Automated Verified; Combined Manual: **DEFERRED** |
| 12 | Percentage modification | `POST /modify` `"Increase width by 25%."` | `200`, `width=75`, `V=36494.6904 mm³` | Automated Verified; Combined Manual: **DEFERRED** |
| 13 | Invalid modification | `POST /modify` `"Set thickness to -5 mm."` | `422 ENGINEERING_VALIDATION_FAILED`, original spec preserved | Automated Verified; Combined Manual: **DEFERRED** |
| 14 | Engineering validation | `POST /validate` with valid plate, negative dims, and `box` conflict (`height != thickness`) | Valid -> `valid=true`; invalid -> `valid=false` with explicit errors | Automated Verified; Combined Manual: **DEFERRED** |
| 15 | Invalid hole placement | `POST /validate` on `mounting_plate` with `hole_diameter=30`, `edge_offset=5` | `valid=false` (holes breach plate boundary) | Automated Verified; Combined Manual: **DEFERRED** |
| 16–18 | Analysis + Al & Steel mass | `POST /analyze` on `aluminium` vs `steel` ref mounting plate | Volume `28994.6904 mm³`; Al mass `78.2857 g`, Steel mass `227.6083 g` | Automated Verified; Combined Manual: **DEFERRED** |
| 19–21 | Sketch upload & error cases | `POST /generate/image` with `synthetic_dimensioned_mounting_plate.png`, `synthetic_no_dimensions_sketch.png`, and corrupt `.jpg` | Valid -> `ready` (`mounting_plate`); undimensioned -> `needs_clarification`; corrupt -> `422 INVALID_IMAGE` | Automated Verified; Combined Manual: **DEFERRED** |
| 22 | Deferred history/report | Call `GET /history`, `POST /history`, `POST /report` | Returns honest `501 Not Implemented` | Automated Verified; Combined Manual: **DEFERRED** |
| 23–25 | Member 1 / 2 / 3 combined AutoCAD check | Load `DesignSim.Plugin.dll` in AutoCAD 2026 (`NETLOAD` -> `DESIGNSIM`), generate mounting plate, modify thickness `5 -> 8 mm`, inspect `MASSPROP` | Atomic solid replacement preserves placement (`46391.5046 mm³`) | **DEFERRED (Native AutoCAD)** |
| 26 | Logs & redacted errors | Inspect Uvicorn terminal logs after `503`/`422`/`504` tests | Request IDs, durations, status/error codes visible; **zero** API keys or image bytes leaked | Automated Verified; Combined Manual: **DEFERRED** |
