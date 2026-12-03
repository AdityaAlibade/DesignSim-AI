# DesignSim AI — Combined Day 2 Manual AutoCAD Verification Checklist

Use this single combined checklist after merging Day 2 Member 1 (`feature/plugin-ui`) and Member 2 (`feature/cad-engine`) work to verify live **AutoCAD 2026** runtime behavior (`NETLOAD`, diagnostic CAD commands, WPF sidebar flow, and `MASSPROP`).

---

## 1. Prerequisites
1. Start the FastAPI backend (from `backend/`):
   ```powershell
   .\.venv\Scripts\python.exe -m uvicorn app.main:app --host 127.0.0.1 --port 8000
   ```
2. Open **AutoCAD 2026** with metric template **`acadiso.dwt`** (`INSUNITS = 4` / millimetres).
3. Run `NETLOAD` and load:
   - `C:\Users\aliba\Desktop\DesignSim-AI\plugin\DesignSim.Plugin\bin\x64\Debug\net10.0-windows\DesignSim.Plugin.dll`
   *(Note: `DesignSim.CadEngine.dll` and `DesignSim.Core.dll` reside in the same folder and load automatically.)*

---

## 2. Member 2 Standalone CAD Engine Diagnostic Commands
Run each command in a clean area or separate drawing and verify with `MASSPROP` + `3DORBIT`:

- [ ] **`DSPLATE`** (Rectangular Plate `100 × 60 × 5 mm`)
  - Verify `Solid3d` created cleanly and AutoCAD command-line output shows ObjectId & volume.
  - Run `MASSPROP` -> expected volume: **`30,000.00 mm³`**.
- [ ] **`DSMOUNTINGPLATE`** (Mounting Plate `100 × 60 × 5 mm`, 4 × Ø`8 mm` holes, `edge_offset = 10 mm`)
  - Verify all 4 through-holes cleanly pierce top & bottom faces with zero stray cutter solids left behind.
  - Run `MASSPROP` -> expected volume: **`28,994.69 mm³`**.
- [ ] **`DSLBRACKET`** (L-Bracket `80 × 50 × 60 × 5 mm`)
  - Verify single unified connected `Solid3d` L-shape (select it as one object) in isometric view (`SE Isometric`).
  - Run `MASSPROP` -> expected volume: **`33,750.00 mm³`**.
- [ ] **`DSFLANGE`** (Circular Flange OD `100 mm`, ID `40 mm`, thickness `10 mm`, 4 × Ø`8 mm` holes on PCD `70 mm`)
  - Verify single perforated circular flange `Solid3d` with clean center bore and 4 bolt holes.
  - Run `MASSPROP` -> expected volume: **`63,962.83 mm³`**.
- [ ] **Day 1 Regression Commands**: `DSLINE`, `DSRECTANGLE`, `DSCIRCLE`, `CREATEBOX`, `DSCYLINDER` (`62,831.85 mm³`), `DSEXTRUDE` (`60,000.00 mm³`), `DSBOOLEAN` (`29,607.30 mm³`).

---

## 3. Member 1 + Backend Combined WPF Sidebar Verification (`DESIGNSIM`)
- [ ] Run `DESIGNSIM` and confirm green backend connected status.
- [ ] Submit empty prompt -> UI blocks without backend call or crash.
- [ ] Prompt: `Create a rectangular plate of length 135 mm, width 75 mm and thickness 7 mm.` -> verify `Solid3d` in AutoCAD & `MASSPROP` = **`70,875.00 mm³`**.
- [ ] Prompt: `Create an aluminium mounting plate of length 100 mm, width 60 mm and thickness 5 mm with four circular through-holes of diameter 8 mm. Position each hole centre 10 mm from its adjacent edges.` -> verify `MASSPROP` ≈ **`28,994.69 mm³`** and `/analyze` displays net volume & mass (`~78.29 g`).
- [ ] Prompt with missing thickness -> confirm **Clarification Required** panel appears, submit `5 mm`, confirm generation completes cleanly.
- [ ] Unsupported prompt (`jet engine`) & invalid dimension (`-5 mm`) -> confirm clean warning/error state with zero partial AutoCAD entities created.
- [ ] Stop FastAPI backend and test offline detection -> restart backend and verify automatic recovery.

---

## 4. Member 3 AI Engine, Computer Vision & Integration Cases (`DEFERRED — COMBINED DAY 2 MANUAL TESTING`)
*(Live Ollama `gemma4:latest` automated tests already passed `22/22` in Python; interactive sidebar/Swagger end-to-end checks below are deferred to Combined Day 2 Manual Testing.)*

- [ ] **Live Ollama Text Interpretation via Sidebar** (`AI_PROVIDER=ollama`, `OLLAMA_MODEL=gemma4:latest`)
  - Verify rectangular plate (`100 × 60 × 5 mm`), mounting plate (`100 × 60 × 5 mm`, 4 × Ø`8 mm`, `10 mm` offset), solid cylinder (`radius 20 mm, height 50 mm`), and 90° L-bracket (`80 × 50 × 60 × 5 mm`).
- [ ] **Missing-Parameter Clarification Flow**
  - Prompt `Create a rectangular plate of length 100 mm and width 60 mm.` -> `needs_clarification` missing `thickness`.
  - Prompt `Create a mounting plate of length 100 mm, width 60 mm and thickness 5 mm with four holes of diameter 8 mm.` -> `needs_clarification` missing `edge_offset`.
- [ ] **Unit Normalization Flow**
  - Prompt `Create a rectangular plate of length 10 cm, width 6 cm and thickness 0.5 cm.` -> normalized to `100 × 60 × 5 mm` (`units="mm"`).
- [ ] **Provider Offline & Recovery Handling**
  - Stop Ollama service -> trigger prompt -> verify clean `503` message in UI without raw stack trace -> restart Ollama -> re-trigger and verify recovery.
- [ ] **Sketch Upload & Preprocessing (`test-data/sketches/synthetic_mounting_plate_sketch.png`)**
  - Upload valid `.png`/`.jpg` sketch -> verify OpenCV preprocessing, feature detection, pixel-vs-mm boundary, and controlled `501` / Day 3 `POST /generate/image` status until Member 4 wires endpoint.
- [ ] **Cross-Member Contract Compatibility**
  - Verify `DesignSpecification` JSON matches Member 1 C# models (`ApiModels.cs`), Member 2 CAD parameters (`CadSpecificationMapper.cs`), and Member 4 validation/analysis (`validator.py`, `calculations.py`).

