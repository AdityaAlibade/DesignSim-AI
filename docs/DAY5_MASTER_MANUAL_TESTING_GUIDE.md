# DesignSim AI — Day 5 Master Combined Manual Testing Guide (`MT-01` – `MT-78`)

**Scope**: Unified Combined Manual Verification for All Four Members (AutoCAD 2026 x64 desktop host + WPF Plugin + FastAPI + SQLite + Ollama `gemma4:latest`).  
**Current Execution Status**: **READY FOR COMBINED EXECUTION (`0 / 78` Native GUI Tests Executed Yet)**

---

## Quick Start Sequence & Production Assembly Loading

1. **Ensure Ollama (`0.40.21`) is serving `gemma4:latest`**:
   ```powershell
   ollama list
   Invoke-RestMethod -Uri "http://127.0.0.1:11434/api/tags"
   ```
2. **Start FastAPI Backend**:
   ```powershell
   cd C:\Users\aliba\Desktop\DesignSim-AI\backend
   .\.venv\Scripts\python.exe -m uvicorn app.main:app --host 127.0.0.1 --port 8000
   ```
3. **Open AutoCAD 2026 (`x64`) on a disposable `.dwg` (`INSUNITS = 4` Millimeters)**:
   - Run `NETLOAD` and select **ONLY**:
     `C:\Users\aliba\Desktop\DesignSim-AI\plugin\DesignSim.Plugin\bin\x64\Debug\net10.0-windows\DesignSim.Plugin.dll`
   - Run `DESIGNSIM` to open the WPF sidebar. *(Do NOT load DLLs from `bin\Debug\` or `Tests\bin\`.)*

---

## Verification Evidence Commands Inside AutoCAD 2026
For every solid test (`MT-07`–`MT-78`), isolate selection cleanly to the single generated solid and inspect via:
- `ZOOM` → `E`
- `VSCURRENT` → `Conceptual`
- `MASSPROP` (record native `Volume`)
- `CTRL+1` (Properties) / `DIST` (verify dimensions & hole centers)

---

## Phase A — Environment (`MT-01` – `MT-06`)

| ID | Objective | Exact Command / Input | Expected Result & Criteria | Actual |
| :--- | :--- | :--- | :--- | :---: |
| `MT-01` | Python & deps | `.\backend\.venv\Scripts\python.exe -m pip check` | `Python 3.14.0`, `No broken requirements found.` | `DEFERRED` |
| `MT-02` | Backend & `/health` | `Invoke-RestMethod http://127.0.0.1:8000/health` | `status="ok"`, `provider_available=true`, `database_connected=true`, `database_schema_version=2` | `DEFERRED` |
| `MT-03` | Swagger & OpenAPI | Open `http://127.0.0.1:8000/docs` | Exposes all 18 endpoints (`/generate/text`, `/generate/image`, `/clarify`, `/modify`, `/validate`, `/analyze`, `/history`, `/designs/{id}`, `/revisions`, `/restore`, `/confirm`, `/report`) | `DEFERRED` |
| `MT-04` | Ollama live model | `ollama ps` & `Invoke-RestMethod -Method Post http://127.0.0.1:8000/generate/text -ContentType "application/json" -Body '{"prompt":"Create a 100x60x5 mm aluminium rectangular plate"}'` | `status="ready"`, `model_type="rectangular_plate"`, `100,60,5` | `DEFERRED` |
| `MT-05` | Build & DLL hashes | `dotnet build plugin\DesignSim.sln -c Debug -p:Platform=x64` | `0 Error(s)`; `DesignSim.Plugin.dll` in `plugin\DesignSim.Plugin\bin\x64\Debug\net10.0-windows\` | `DEFERRED` |
| `MT-06` | `NETLOAD` & `DESIGNSIM` | Run `NETLOAD` -> `DESIGNSIM` in AutoCAD | 11-section WPF sidebar opens; Section 1 badge green (`Backend + Ollama gemma4:latest + DB v2`) | `DEFERRED` |

---

## Phase B — Basic Native Diagnostic Commands (`MT-07` – `MT-12`)

| ID | Command | Expected Reference Output | Actual |
| :--- | :--- | :--- | :---: |
| `MT-07` | `DSLINE` | Reference line length `111.8034 mm` | `DEFERRED` |
| `MT-08` | `DSRECTANGLE` | `100 x 60 mm` (`Area = 6000 mm²`) | `DEFERRED` |
| `MT-09` | `DSCIRCLE` | Radius `25 mm` | `DEFERRED` |
| `MT-10` | `CREATEBOX` | Solid box `100 x 60 x 5 mm` (`Volume = 30,000 mm³`) | `DEFERRED` |
| `MT-11` | `DSCYLINDER`, `DSEXTRUDE` | Cylinder `R20 x H50` (`62,831.85 mm³`), Extrusion `100 x 60 x 10` (`60,000 mm³`) | `DEFERRED` |
| `MT-12` | `DSBOOLEAN` | `100x60x5` plate with center `Ø10` hole (`29,607.30 mm³`) | `DEFERRED` |

---

## Phase C — Text-to-CAD (`MT-13` – `MT-20`)

| ID | Prompt / Input | Expected `model_type` & `MASSPROP` Volume / Mass (`mm³` / `g`) | Actual |
| :--- | :--- | :--- | :---: |
| `MT-13` | `"Create a rectangular aluminium plate 100 mm long, 60 mm wide and 5 mm thick."` | `rectangular_plate` / `30,000.00 mm³` / `81.00 g` | `DEFERRED` |
| `MT-14` | `"Create a rectangular plate 135 mm long, 75 mm wide and 7 mm thick."` | `rectangular_plate` / `70,875.00 mm³` | `DEFERRED` |
| `MT-15` | `"Create an aluminium mounting plate 100 mm long, 60 mm wide and 5 mm thick, with four 8 mm diameter through-holes positioned 10 mm from the adjacent edges."` | `mounting_plate`, holes at `(10,10),(90,10),(90,50),(10,50)` / `28,994.69 mm³` / `78.29 g` | `DEFERRED` |
| `MT-16` | `"Create a box of length 100 mm, width 60 mm and height 40 mm."` | `box` / `240,000.00 mm³` | `DEFERRED` |
| `MT-17` | `"Create a cylinder with radius 20 mm and height 50 mm."` | `cylinder` / `62,831.85 mm³` | `DEFERRED` |
| `MT-18` | `"Create an L-bracket with overall base length 80 mm, width 50 mm, overall height 60 mm and thickness 5 mm."` | `l_bracket` / `33,750.00 mm³` (single Boolean union) | `DEFERRED` |
| `MT-19` | `"Create an aluminium circular flange OD 100 mm, inner diameter 40 mm, thickness 10 mm, 4 bolt holes 8 mm diameter on 75 mm bolt circle."` | `circular_flange` / `63,962.83 mm³` | `DEFERRED` |
| `MT-20` | `"Create a rectangular plate 10 cm long, 60 mm wide and 0.005 m thick."` | Normalized `100 x 60 x 5 mm` / `30,000.00 mm³` | `DEFERRED` |

---

## Phase D & E — Validation & Clarification (`MT-21` – `MT-29`)

- **`MT-21`–`MT-26`**: Negative thickness (`-5`), zero radius, overlapping holes (`Ø30, offset=5`), missing thickness (`100 x 60`), contradictory `R20 + D50`, and unsupported shapes (e.g., spur gear) → UI blocks CAD generation, preserves prior solid, enters `needs_clarification` / `invalid` / `unsupported`. *(Status: `DEFERRED`)*
- **`MT-27`–`MT-29`**: Sequential plate clarification (`100` → `60` → `5` -> `30,000 mm³`), answer correction mid-session, and clarification switch between Drawing A & Drawing B without leaking parameters. *(Status: `DEFERRED`)*

---

## Phase F — Contextual & Direct Modifications (`MT-30` – `MT-39`)

Base Solid: Mounting Plate `100 x 60 x 5 mm`, `4 x Ø8`, `offset=10`, Aluminium (`28,994.69 mm³`, `78.29 g`).

- **`MT-30`**: `"Change thickness to 8 mm."` -> `46,391.50 mm³` (`DEFERRED`)
- **`MT-31`**: `"Increase length by 20 mm."` -> `34,994.69 mm³` (`DEFERRED`)
- **`MT-32`**: `"Increase width by 25%."` -> `36,494.69 mm³` (`DEFERRED`)
- **`MT-33`**: `"Double the thickness."` -> `57,989.38 mm³` (`DEFERRED`)
- **`MT-34`**: `"Change hole diameter to 10 mm."` -> `28,429.20 mm³` (`DEFERRED`)
- **`MT-35`**: `"Change material to steel."` -> `GeometryReplaced=false`, mass updates to `227.61 g` (`DEFERRED`)
- **`MT-36`**: `"Increase length by 20 mm and change thickness to 8 mm."` -> `55,991.50 mm³` (`DEFERRED`)
- **`MT-37`–`MT-39`**: Section 5 direct field editing + explicit hole coords `(15,15),(75,10),(40,45),(85,45)` (`28,994.69 mm³`), invalid negative edit preservation, and 10 consecutive edits with zero duplicate solids. (`DEFERRED`)

---

## Phase G — Sketch-to-CAD (`MT-40` – `MT-47`)

| ID | Fixture Path | Expected Outcome | Actual |
| :--- | :--- | :--- | :---: |
| `MT-40` | `test-data/sketches/synthetic_rect_plate_100x60x5.png` | `rectangular_plate` `100x60x5` (`30,000 mm³`) | `DEFERRED` |
| `MT-41` | `test-data/sketches/synthetic_dimensioned_mounting_plate.png` | `mounting_plate` `100x60x5`, `4xØ8@10` (`28,994.69 mm³`) | `DEFERRED` |
| `MT-42` | `test-data/sketches/synthetic_l_bracket_80x50x60x5.png` | Inspect extracted params (note known VLM `8/12` ceiling on small labels) | `DEFERRED` |
| `MT-43` | `test-data/sketches/synthetic_rect_plate_no_thickness.png` | `needs_clarification` missing `thickness` | `DEFERRED` |
| `MT-44` | `test-data/ai/sketches/synthetic_handwritten_style_plate.png` | Synthetic handwritten `rectangular_plate` | `DEFERRED` |
| `MT-45` | `test-data/sketches/synthetic_no_dimensions_sketch.png` | `needs_clarification`, zero fabricated dims | `DEFERRED` |
| `MT-46` | `test-data/sketches/synthetic_unrecognizable_sketch.png` | `unsupported` / `needs_clarification` safely | `DEFERRED` |
| `MT-47` | `test-data/sketches/synthetic_conflicting_dims_sketch.png` | Conflict flagged or user rejects pre-CAD (watch for known V07 `1/29` VLM read) | `DEFERRED` |

---

## Phase H, I, J, K & L — Safety, Persistence, Sync, Reliability & Full Demo (`MT-48` – `MT-78`)

- **`MT-48`–`MT-54`**: Unrelated solid preservation, `MOVE` & planar `ROTATE` retention across regeneration, manual `ERASE` recovery, transaction rollback, Drawing A ↔ B isolation, and mid-request drawing switch guard. (`DEFERRED`)
- **`MT-55`–`MT-61`**: Reference `R1 (5mm Al) -> R2 (8mm Al) -> R3 (8mm Steel) -> R4 (Restore R1)` SQLite persistence across backend restart, failed revision preservation, and `R1` historical report isolation (`78.29 g`). (`DEFERRED`)
- **`MT-62`–`MT-67`**: Duplicate button guard, `operation_id` retry idempotency (`+2 mm` applied once), `409` stale revision guard, `/confirm` failure Retry Sync (`BUG-M1-001`), lost confirmation retry, and server restart recovery. (`DEFERRED`)
- **`MT-68`–`MT-73`**: Backend stop/reconnect, Ollama stop (`503`) with `/validate`+`/history` staying alive, repeated palette open/close, 10x stability run. (`DEFERRED`)
- **`MT-74`–`MT-78`**: Complete Text-to-CAD, Sketch-to-CAD, Modify+Restore, Save `.dwg` & Reopen + `DSEXPORT` isolated `.dwg`/`.dxf`, and Engineering Report `.json`/`.txt`/`.md` export. (`DEFERRED`)
