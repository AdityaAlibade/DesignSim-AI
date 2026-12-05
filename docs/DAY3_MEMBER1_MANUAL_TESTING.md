# DesignSim AI — Day 3 Member 1 Manual Testing Guide (AutoCAD 2026)

**Status**: `DEFERRED — FOR COMBINED DAY 3 MANUAL TESTING AFTER ALL FOUR MEMBERS COMPLETE DEVELOPMENT`

---

## Prerequisites & Startup

1. **Start the FastAPI Backend**:
   ```powershell
   cd C:\Users\aliba\Desktop\DesignSim-AI\backend
   .\.venv\Scripts\python.exe -m uvicorn app.main:app --host 127.0.0.1 --port 8000
   ```
2. **Open AutoCAD 2026** (create a metric drawing using `acadiso.dwt`).
3. **Load the Latest Plugin DLL**:
   - Run `NETLOAD` and select:  
     `C:\Users\aliba\Desktop\DesignSim-AI\plugin\DesignSim.Plugin\bin\x64\Debug\net10.0-windows\DesignSim.Plugin.dll`
   - *(Note)*: `DesignSim.CadEngine.dll` and `DesignSim.Core.dll` are co-located in the same folder and load automatically for `DESIGNSIM`. Only load `DesignSim.CadEngine.dll` separately if you want to invoke standalone command-line test commands (`CREATEBOX`, `DSLINE`, `DSRECTANGLE`, `DSCIRCLE`, `DSCYLINDER`, `DSEXTRUDE`, `DSBOOLEAN`).
4. **Open Sidebar**: Execute `DESIGNSIM`.

---

## Combined Manual Test Checklist

| # | Test Step & Action | Expected Sidebar / AutoCAD Behaviour | Execution Status |
|---|---|---|---|
| 5 | Inspect Section 7 (**Backend:** status indicator) | Shows green dot and `Connected (v..., provider: ...)` | DEFERRED |
| 6 | Section 1: Enter `Create an aluminium rectangular plate of length 100 mm, width 60 mm and thickness 5 mm.` -> click **Generate CAD** | Section 2 shows `Rectangular Plate`, `Revision: 1`, `Entity ID`; Section 3 shows `Length=100`, `Width=60`, `Thickness=5`, `Material=aluminium`; Section 6 shows `Net Volume: 30,000.0000 mm³`, `Est. Mass: 81.0000 g` | DEFERRED |
| 7 | Reset (`Reset Design`) -> enter `Create an aluminium mounting plate of length 100 mm, width 60 mm and thickness 5 mm with four circular through-holes of diameter 8 mm positioned 10 mm from adjacent edges.` -> click **Generate CAD** | Generates 3D solid with 4 holes; Section 6 shows `28,994.6904 mm³` & `78.2857 g` | DEFERRED |
| 8 | Verify Section 3 dynamic parameter visibility | Shows `Length`, `Width`, `Thickness`, `Hole Count`, `Hole Diameter`, `Edge Offset`, `Material`; hides Cylinder & Flange fields | DEFERRED |
| 9 | Edit `Thickness (mm)` from `5` to `8` | Section 2 stage updates to `Modified (Awaiting Validation)` | DEFERRED |
| 10 | Click **Validate & Regenerate CAD** | Calls `POST /validate`, regenerates CAD solid safely replacing prior Entity ID, increments `Revision` | DEFERRED |
| 11 | Inspect ModelSpace | Only ONE updated mounting plate solid exists at origin (original 5 mm solid safely erased after replacement) | DEFERRED |
| 12 | Run AutoCAD `MASSPROP` on generated solid | Reported volume matches `46,391.5046 mm³`; Section 6 shows `46,391.5046 mm³` & `125.2571 g` | DEFERRED |
| 13 | Section 4: Enter `Increase the thickness to 10 mm.` (or `Change the material to steel.`) -> click **Apply Modification** | Calls `POST /modify` -> `/validate` -> regenerates CAD -> refreshes `/analyze` | DEFERRED |
| 14 | Verify unchanged parameters preserved | Length (`100`), Width (`60`), Hole Count (`4`), Hole Diameter (`8`), Edge Offset (`10`) stay identical | DEFERRED |
| 15 | Section 3: Set `Thickness` to `-5` or clear it blank -> click **Validate & Regenerate CAD** | Shows red validation error banner inside Section 3; does NOT call `/validate` or erase existing AutoCAD solid | DEFERRED |
| 16 | Click **Reset Design** -> enter `Create a rectangular plate of length 100 mm and width 60 mm.` -> click **Generate CAD** -> enter `Thickness should be 5 mm.` -> click **Submit Clarification** | Enters Section 5 (`Clarification Required`), preserves `Length=100` & `Width=60`, accepts `5 mm`, validates & generates 100×60×5 mm solid | DEFERRED |
| 17 | Click **Reset Design** -> click **Upload Sketch** -> select `test-data\sketches\synthetic_dimensioned_mounting_plate.png` -> click **Generate CAD** | Interprets sketch cleanly via `POST /generate/image`, populates parameters, generates 4-hole mounting plate | DEFERRED |
| 18 | Verify Section 6 updates automatically after every generation, clarification, edit regeneration, and modification | Area, Gross Volume, Net Volume, Density, and Mass refresh immediately with no stale prior-design metrics | DEFERRED |
| 19 | Click **Reset Design** | Clears prompt, draft inputs, clarification panel, modification box, and analysis display; **does NOT erase AutoCAD solid** | DEFERRED |
| 20 | Stop FastAPI server -> click **Generate CAD** or **Apply Modification** | Status changes cleanly to `Backend Disconnected`, re-enables buttons (`IsBusy = false`), displays connection message | DEFERRED |
| 21 | Restart FastAPI server -> click **Retry** | Status returns cleanly to connected (`Ready`) | DEFERRED |
| 22 | Open a second drawing (`Drawing2.dwg`), generate a `cylinder`, switch back to `Drawing1.dwg` | Sidebar switches per-drawing context cleanly (shows `Drawing1` mounting plate + entity ID); regenerating `Drawing1` never touches `Drawing2` entities | DEFERRED |
| 23 | Verify Day 2 & standalone CAD commands (`CREATEBOX`, `DSLINE`, `DSRECTANGLE`, `DSCIRCLE`, `DSCYLINDER`, `DSEXTRUDE`, `DSBOOLEAN`) & optional **Export JSON** | Standalone CAD commands succeed in ModelSpace; **Export JSON** saves valid `.json` spec without secrets | DEFERRED |
