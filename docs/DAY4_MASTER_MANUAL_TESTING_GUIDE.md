# DesignSim AI — Day 4 Master Combined Manual Testing Guide

**Scope**: Unified Combined Manual Verification for All Four Members (AutoCAD 2026 x64 + WPF Plugin + FastAPI + SQLite + Ollama `gemma4:latest`)  
**Current Execution Status**: **DEFERRED UNTIL TEAM COMBINED EXECUTION**

---

## Quick Launch Sequence

1. **Ollama**: Ensure Ollama service is running on `http://127.0.0.1:11434` with `gemma4:latest` pulled.
2. **Backend (`backend/`)**:
   ```powershell
   cd C:\Users\aliba\Desktop\DesignSim-AI\backend
   .\.venv\Scripts\python.exe -m uvicorn app.main:app --host 127.0.0.1 --port 8000
   ```
3. **AutoCAD 2026**: Launch AutoCAD 2026, run `NETLOAD`, select `C:\Users\aliba\Desktop\DesignSim-AI\plugin\DesignSim.Plugin\bin\x64\Debug\net10.0-windows\DesignSim.Plugin.dll`, then execute `DESIGNSIM`.

---

## Combined 43-Step Master Verification Checklist

| # | Area / Objective | Prerequisites & Input / Exact Command or UI Steps | Expected Response / Geometry / DB Behavior / Volume | PASS / FAIL Criteria | Actual Result |
|---|---|---|---|---|---|
| 1 | Environment Verification | Run `.\.venv\Scripts\python.exe --version` & `pip check` in `backend/` | `Python 3.14.0`, `No broken requirements found.` | PASS if clean; FAIL on broken packages | DEFERRED |
| 2 | Ollama Verification | Run `ollama --version`, `ollama ls`, `Invoke-RestMethod http://127.0.0.1:11434/api/tags` | `gemma4:latest` listed with `vision` & `completion` capabilities | PASS if `gemma4:latest` reachable; FAIL if 5xx/missing | DEFERRED |
| 3 | Backend Startup | Start `uvicorn app.main:app --host 127.0.0.1 --port 8000` | Starts cleanly; logs `SQLite database initialized (schema_version=2)` | PASS if port 8000 healthy; FAIL on startup exception | DEFERRED |
| 4 | Health & Swagger | Open `http://127.0.0.1:8000/health` & `/docs` & `/openapi.json` | `/health` shows `provider_available: true`, `database_connected: true`, `database_schema_version: 2` | PASS if all 16 routes present & DB v2; FAIL on missing fields | DEFERRED |
| 5 | Database Location | Check `C:\Users\aliba\Desktop\DesignSim-AI\backend\data\designsim.db` exists | WAL-mode SQLite created with `designs`, `design_revisions`, `engineering_reports`, `idempotency_keys` | PASS if file initialized; FAIL if errors | DEFERRED |
| 6 | Text Interpretation | `POST /generate/text` with `"Create an aluminium plate 145 mm x 85 mm x 6 mm"` | HTTP `200`, `status="ready"`, `model_type="rectangular_plate"` | PASS if exact params; FAIL if invented/wrong values | DEFERRED |
| 7 | Sketch Interpretation | `POST /generate/image` with `test-data/sketches/synthetic_dimensioned_mounting_plate.png` | HTTP `200`, `status="ready"`, `100x60x5`, `4` holes Ø`8` @ `10` | PASS if params extracted without hallucination | DEFERRED |
| 8 | Engineering Validation | `POST /validate` with valid plate vs `thickness=-5` | `valid=true` vs `valid=false` with clear error | PASS if deterministic reject on invalid dims | DEFERRED |
| 9 | Engineering Analysis | `POST /analyze` for `100x60x5` mounting plate `4x8@10` aluminium | `net_volume_mm3=28994.6904`, `estimated_mass_grams=78.2857` | PASS within `0.01 mm³` / `0.01 g` | DEFERRED |
| 10 | Clarification | Prompt `"Create an aluminium rectangular plate 100 mm x 60 mm."` -> `POST /clarify` answer `"thickness is 5 mm"` | Initial `needs_clarification` missing `thickness`; after `/clarify`, `status="ready"`, `100x60x5` | PASS if prior dims preserved cleanly | DEFERRED |
| 11 | Contextual Modification | `POST /modify` `"Increase thickness by 3 mm"` on 5mm mounting plate | `thickness=8.0`, unchanged length/width/holes/material preserved | PASS if deterministic merge & validation pass | DEFERRED |
| 12 | C# Build Verification | `dotnet build DesignSim.sln -c Debug -p:Platform=x64` in `plugin/` | `0 Error(s)` across `Core`, `CadEngine`, `Plugin`, `Tests` | PASS if zero errors; FAIL on compile error | DEFERRED |
| 13 | DLL Location | Check `plugin\DesignSim.Plugin\bin\x64\Debug\net10.0-windows\DesignSim.Plugin.dll` + `DesignSim.CadEngine.dll` | Both freshly compiled with `CopyLocal=False` AutoCAD refs | PASS if exact x64 plugin folder used | DEFERRED |
| 14 | NETLOAD | AutoCAD `NETLOAD` -> select `DesignSim.Plugin.dll` | Loads without security/dependency error; no duplicate load | PASS if initialization succeeds | DEFERRED |
| 15 | DESIGNSIM Sidebar | Type `DESIGNSIM` -> Inspect Section 1 badge & 11 WPF sections | Opens PaletteSet; Section 1 shows backend + AI `gemma4:latest` + `DB v2` | PASS if dark sidebar responsive `>=280px` wide | DEFERRED |
| 16 | Native Rectangular Plate | Prompt: `"Aluminium rectangular plate 100 mm x 60 mm x 5 mm"` -> **Generate CAD** | `Solid3d` plate (`100x60x5`), `MASSPROP` `30,000.00 mm³`, Rev 1 SQLite `committed` | PASS if native volume matches `30,000 mm³` within `0.01` | DEFERRED |
| 17 | Native Mounting Plate | Prompt: `"Aluminium mounting plate 100x60x5 mm, four 8 mm holes 10 mm from edges"` | `Solid3d` with 4 through-holes at `(10,10),(90,10),(90,50),(10,50)`; Vol `28,994.69 mm³` | PASS if Boolean subtraction & `MASSPROP` match | DEFERRED |
| 18 | Native Box | Prompt: `"Aluminium solid box 100 mm x 60 mm x 40 mm"` | `Solid3d` box (`240,000.00 mm³`, `648.00 g`) | PASS if box created & analyzed cleanly | DEFERRED |
| 19 | Native Cylinder | Prompt: `"Aluminium cylinder radius 20 mm height 50 mm"` | `Solid3d` cylinder (`62,831.85 mm³`, `169.65 g`) | PASS if cylinder solid & `MASSPROP` match | DEFERRED |
| 20 | Native L-Bracket | Prompt: `"Aluminium L-bracket 80 mm long, 50 mm wide, 60 mm tall, 5 mm thick"` | Single unioned `Solid3d` L-bracket (`33,750.00 mm³`, `91.125 g`) | PASS if L-section union & `MASSPROP` match | DEFERRED |
| 21 | Native Circular Flange | Prompt: `"Aluminium circular flange OD 100 mm, bore 40 mm, thickness 10 mm, 4 bolt holes dia 8 mm on 75 mm PCD"` | Flanged `Solid3d` (`63,962.83 mm³`, `172.70 g`) | PASS if center bore + 4 bolt holes match | DEFERRED |
| 22 | Flexible Hole Layout | Switch to explicit hole grid in Section 5 -> enter `(15,15),(75,10),(40,45),(85,45)` -> **Validate & Regenerate CAD** | Holes relocate to exact `(15,15),(75,10),(40,45),(85,45)` (zero default-corner fallback) | PASS if exact explicit holes cut in `Solid3d` | DEFERRED |
| 23 | Direct Parameter Editing | Edit `Thickness = 8` -> **Validate & Regenerate CAD** (check live Diff before clicking) | Live Diff shows `5 mm -> 8 mm`; old `ObjectId` replaced atomically; `46,391.50 mm³` | PASS if single updated solid, zero duplicate solids | DEFERRED |
| 24 | Safe Regeneration Rollback | Edit invalid overlapping hole or thickness `<= 0` -> click **Validate & Regenerate CAD** | UI blocks/rejects cleanly; previous valid AutoCAD `Solid3d` untouched | PASS if original geometry preserved | DEFERRED |
| 25 | Repeated Modification | Section 6: `"Increase length by 20 mm"` -> Apply -> `"Change material to steel"` -> Apply | Rev 3 length `120` (`55,991.50 mm³`); Rev 4 steel keeps geometry intact (`GeometryReplaced=false` path) & updates mass | PASS if monotonic Rev 3, Rev 4 committed cleanly | DEFERRED |
| 26 | Invalid Mod Preservation | Section 6: `"Set thickness to -5 mm"` -> **Apply Modification** | Rejected (`422`); active AutoCAD solid & committed revision unchanged | PASS if zero partial edits or lost state | DEFERRED |
| 27 | Multi-Document Isolation | Open Drawing B -> Generate Cylinder -> Switch back to Drawing A | Drawing A keeps Plate (`ObjectId` + Revs); Drawing B keeps Cylinder independently | PASS if zero cross-drawing entity leakage | DEFERRED |
| 28 | Persistent Design Creation | Inspect Section 9 `Persistence:` status line | Reads `Synced (SQLite Rev N)` | PASS if SQLite confirms persisted revision | DEFERRED |
| 29 | History Retrieval | Call `GET http://127.0.0.1:8000/history` (`Invoke-RestMethod` or `/docs`) | Lists created designs with latest status, revision count, model type | PASS if matches generated drawings | DEFERRED |
| 30 | Revision History | Open `GET /designs/{design_id}/revisions` & inspect Section 9 list in WPF | Shows chronological immutable Rev `1..N` entries | PASS if all committed revisions intact | DEFERRED |
| 31 | Revision Restoration | Select Rev 1 (`100x60x5`, `28,994.69 mm³`) in Section 9 -> click **Restore Selected** | Zero AI calls; AutoCAD solid restores to `100x60x5` (`28,994.69 mm³`); SQLite commits Rev 5 with `restored_from_revision_id` | PASS if all prior revisions Rev 1–4 preserved | DEFERRED |
| 32 | Backend Restart Persistence | Stop Uvicorn (`Ctrl+C`), restart Uvicorn, query `GET /designs/{design_id}` | Design & all committed revisions remain intact at Rev 5 | PASS if data survives full server restart | DEFERRED |
| 33 | AutoCAD Entity Recovery | Delete generated solid manually with `ERASE` in AutoCAD -> click **Validate & Regenerate CAD** | Creates fresh replacement `Solid3d` cleanly & notes missing prior entity without crash | PASS if clean recovery | DEFERRED |
| 34 | Failed Restore Rollback | Trigger invalid/locked CAD state during restore -> verify error handling | SQLite records `'failed'` candidate only; previous `current_revision_id` & AutoCAD solid intact | PASS if original geometry preserved | DEFERRED |
| 35 | Stale Revision Protection | `POST /modify` with outdated `expected_revision` (e.g. `1` when at `5`) | Returns HTTP `409 STALE_DESIGN_REVISION`; UI preserves Rev 5 | PASS if conflict blocks overwrite cleanly | DEFERRED |
| 36 | Duplicate Retry Protection | Re-send identical `operation_id` on `/modify` (`+3 mm`) or `/confirm` | Returns cached response (`idempotent_replay: true`); does NOT double-add `+6 mm` or duplicate rows | PASS if exactly single revision effect | DEFERRED |
| 37 | Engineering Report | Click **Export Report** in Section 10 -> save file & query `GET /reports/{report_id}` | HTTP `200`, contains exact design/revision IDs, parameters, material density, volume, mass, limitations | PASS if valid JSON report saved & persisted | DEFERRED |
| 38 | Export DWG / DXF | Run `DSEXPORT` on active design entity (`example.dwg` & `example.dxf`) -> reopen exported DWG | Exported file opens cleanly with isolated design solid in ModelSpace; original drawing intact | PASS if valid isolated DWG/DXF | DEFERRED |
| 39 | Backend Failure & Recovery | Stop Uvicorn -> try Generate -> restart Uvicorn -> click **Refresh Health** & retry | Displays clear Offline status without crashing; recovers cleanly when Uvicorn returns | PASS if clean offline/recovery UX | DEFERRED |
| 40 | AI Provider Failure | Stop Ollama service while Uvicorn stays up -> check Section 1 & `/generate/text` | Section 1 shows `Connected (... provider: ollama unavailable)`; `/generate/text` returns clean 503 error | PASS if clear provider-vs-backend distinction | DEFERRED |
| 41 | AI Benchmark Execution | Run `.\.venv\Scripts\python.exe .\scripts\benchmark_day4.py` in `backend/` | Completes 60 cases and writes JSON summary | PASS if reproducible JSON artifact emitted | DEFERRED |
| 42 | Day 1–3 Command Regression | Run `DSLINE`, `DSRECTANGLE`, `DSCIRCLE`, `CREATEBOX`, `DSCYLINDER`, `DSEXTRUDE`, `DSBOOLEAN` | All legacy AutoCAD commands execute cleanly in ModelSpace | PASS if all Day 1–3 commands work | DEFERRED |
| 43 | Final End-to-End Demo | Sketch upload -> Inspect Params -> Edit Hole -> Generate -> Modify -> Restore Rev 1 -> Export Report | Seamless cohesive demo across all 4 subsystems with persisted SQLite history | PASS if full prototype flow completes | DEFERRED |
