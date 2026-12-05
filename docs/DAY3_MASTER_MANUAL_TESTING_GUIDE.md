# DesignSim AI — Day 3 Master Combined Manual Testing Guide

Consolidated step-by-step manual QA script covering **Backend API, Ollama (`gemma4:latest`), Sketch Vision, WPF Sidebar UI, and Native AutoCAD 2026 Solid3d Generation/Regeneration**.

---

## Phase 1 — Environment Setup

1. Open PowerShell in `C:\Users\aliba\Desktop\DesignSim-AI\backend`.
2. Activate virtual environment & verify dependencies:
   ```powershell
   .\.venv\Scripts\Activate.ps1
   python --version
   python -m pip check
   ```
3. Verify Ollama daemon & configured model:
   ```powershell
   ollama --version
   ollama ls
   # Confirm gemma4:latest is present (matching backend/.env OLLAMA_MODEL=gemma4:latest)
   ```
4. Start the FastAPI backend:
   ```powershell
   uvicorn app.main:app --host 127.0.0.1 --port 8000
   ```
5. Open Swagger UI in browser: `http://127.0.0.1:8000/docs`.

---

## Phase 2 — Backend API & Engineering Baseline

- **M-01 Health Check (`GET /health`)**: Click Try it out -> Execute.  
  *PASS*: `200 OK`, `"status": "healthy"`, `"ai_provider": "ollama"`, `"configured_model": "gemma4:latest"`, `"provider_available": true`. Actual: `[PENDING]`
- **M-02 Text Generation (`POST /generate/text`)**: Prompt `"Create an aluminium mounting plate of length 100 mm, width 60 mm and thickness 5 mm with four through-holes of diameter 8 mm, with each hole centre 10 mm from its adjacent edges."`  
  *PASS*: `status="ready"`, `model_type="mounting_plate"`, `100/60/5`, `4x8`, `edge_offset=10`, `material="aluminium"`. Actual: `[PENDING]`
- **M-03 Engineering Validation & Analysis (`POST /validate`, `POST /analyze`)**: Submit specification from M-02.  
  *PASS*: `/validate` `valid=true`; `/analyze` `net_volume_mm3=28994.690351`, `estimated_mass_grams=78.285664`. Actual: `[PENDING]`
- **M-04 Invalid & Unsupported Guard (`POST /validate`, `POST /generate/text`)**: Test `"Create a 20-tooth spur gear"` and `hole_diameter=30, edge_offset=5`.  
  *PASS*: Gear returns `unsupported`; oversized holes rejected (`valid=false`, never `ready`). Actual: `[PENDING]`

---

## Phase 3 — Modification & Multi-Round Clarification (Swagger or Sidebar)

- **M-05 Multi-Round Clarification (`POST /clarify`)**: Start with `"Create a rectangular plate."` -> Round 1 `{"length":"100 mm"}` -> Round 2 `{"width":"60 mm"}` -> Round 3 `{"thickness":"5 mm"}`.  
  *PASS*: Preserves prior fields, transitions to `ready`, `/analyze` volume `30000.0 mm³`. Actual: `[PENDING]`
- **M-06 Contextual Modifications (`POST /modify`)**: On M-02 plate run `"Increase thickness to 8 mm."` (`V=46391.5046`), `"Increase length by 20 mm."` (`V=34994.6904`), `"Increase width by 25%."` (`V=36494.6904`), `"Change material to steel."` (`mass=227.6083 g`), `"Set thickness to -5 mm."` (`422`), `"Make the plate bigger."` (`needs_clarification`).  
  *PASS*: Unchanged params preserved; negative rejected `422`. Actual: `[PENDING]`

---

## Phase 4 — Sketch Verification (`POST /generate/image`)

- **M-07 Dimensioned Sketch**: Upload `test-data/sketches/synthetic_dimensioned_mounting_plate.png` -> `ready` (`mounting_plate`). Actual: `[PENDING]`
- **M-08 Incomplete Sketch**: Upload `test-data/sketches/synthetic_no_dimensions_sketch.png` -> `needs_clarification` (no invented mm dimensions). Actual: `[PENDING]`
- **M-09 Corrupted & Unrecognizable**: Upload `synthetic_unrecognizable_sketch.png` -> `unsupported`; invalid `.txt`/corrupt `.jpg` -> `415`/`422`. Actual: `[PENDING]`

---

## Phase 5 — AutoCAD 2026 Setup & Plugin Load

1. Build C# solution in `plugin\`:
   ```powershell
   dotnet build DesignSim.sln -c Debug -p:Platform=x64
   ```
2. Target plugin DLL to load via AutoCAD `NETLOAD`:
   `C:\Users\aliba\Desktop\DesignSim-AI\plugin\DesignSim.Plugin\bin\x64\Debug\net10.0-windows\DesignSim.Plugin.dll`
   *(CAD Engine DLL alongside it: `C:\Users\aliba\Desktop\DesignSim-AI\plugin\DesignSim.CadEngine\bin\x64\Debug\net10.0-windows\DesignSim.CadEngine.dll`)*
3. Launch **AutoCAD 2026**, open a new drawing (`Drawing1.dwg`), run `NETLOAD`, select `DesignSim.Plugin.dll`.
4. Run **`DESIGNSIM`** at command line -> Verify dockable WPF PaletteSet opens cleanly and backend badge displays `Connected (v0.1.0, provider: ollama)`. Actual: `[PENDING]`

---

## Phase 6 — Native CAD Verification (`Solid3d` & `MASSPROP`)

- **M-10 All 6 Shapes**: Generate via WPF prompt or test commands (`DSPLATE`, `DSMOUNTINGPLATE`, `CREATEBOX`, `DSCYLINDER`, `DSLBRACKET`, `DSFLANGE`).  
  *PASS*: Every object selects in ModelSpace as native `3D Solid (Solid3d)`; run AutoCAD `MASSPROP` and confirm volumes match backend `net_volume_mm3` (`30000`, `28994.6904`, `240000`, `62831.8531`, `33750`, `63962.8264`). Actual: `[PENDING]`

---

## Phase 7 — Native CAD Modification & Placement Preservation

- **M-11 Move + Atomic Regeneration (`DESIGNSIM` & `DSREGENERATE`)**: Generate M-02 plate (`5 mm`), run AutoCAD `MOVE` `(0,0,0) -> (200,150,0)`, change solid Color to Red, then submit `"Increase thickness to 8 mm."` in **Natural Language Modification**.  
  *PASS*: Old `5 mm` solid replaced cleanly in-place at `(200,150,0)` in Red color; zero duplicate solids (`SELECT ALL` count stays 1); `MASSPROP` volume reads `46391.5046 mm³`; Sidebar shows `46,391.5046 mm³` & `125.2571 g`. Actual: `[PENDING]`
- **M-12 Direct Parameter Edit & Invalid Rollback**: Edit Width `60 -> 75 mm` and click **Validate & Regenerate CAD** (succeeds); then enter `-5` (rejected in UI/backend before touching CAD; original solid intact). Actual: `[PENDING]`

---

## Phase 8 — Complete Multi-Document & Error Recovery Integration

- **M-13 Multi-Document Isolation**: Open `Drawing2.dwg`, generate Cylinder (`R=20, H=50`). Switch back to `Drawing1.dwg`.  
  *PASS*: Sidebar switches cleanly between `Drawing1` mounting plate and `Drawing2` cylinder; neither drawing's geometry is modified by the other. Actual: `[PENDING]`
- **M-14 Failure & Recovery**: Stop Uvicorn (`Ctrl+C`), click Generate -> displays `Offline` cleanly without crashing; restart Uvicorn, click Reconnect -> recovers cleanly. Run legacy Day 1 commands (`DSLINE`, `DSRECTANGLE`, `DSCIRCLE`, `DSEXTRUDE`, `DSBOOLEAN`). Actual: `[PENDING]`
