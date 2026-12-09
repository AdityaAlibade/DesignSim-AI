# DesignSim AI — Day 5 Member 2 Manual AutoCAD 2026 Verification Guide

**Execution Status**: **ALL 40 NATIVE AUTOCAD TEST CASES DEFERRED TO COMBINED DAY 5 TESTING** (AutoCAD 2026 desktop GUI is not running inside this headless CI/verification environment).  
**Assembly to `NETLOAD` inside AutoCAD 2026 (`acadiso.dwt`)**:  
`C:\Users\aliba\Desktop\DesignSim-AI\plugin\DesignSim.Plugin\bin\x64\Debug\net10.0-windows\DesignSim.Plugin.dll`

---

## Pre-Test Setup Checklist
1. Launch **AutoCAD 2026** on Windows x64 and create a new metric drawing using template `acadiso.dwt` (`INSUNITS = 4` Millimeters).
2. Confirm FastAPI backend is running (`uvicorn backend.app.main:app --host 127.0.0.1 --port 8000`) for end-to-end sidebar cases (`TC-29`..`TC-40`).
3. Run `NETLOAD` and select `C:\Users\aliba\Desktop\DesignSim-AI\plugin\DesignSim.Plugin\bin\x64\Debug\net10.0-windows\DesignSim.Plugin.dll`.
4. Verify AutoCAD loads `DesignSim.CadEngine.dll` and `DesignSim.Core.dll` without binding or dependency dialogs.

---

## 40 Native AutoCAD Verification Test Cases (`DEFERRED`)

| ID | Category | Command / Action | Expected Native AutoCAD Result | Status |
|---|---|---|---|---|
| **TC-01** | Initialization | `NETLOAD` `DesignSim.Plugin.dll` | Initialization message printed without exception | **DEFERRED** |
| **TC-02** | Commands | Check command autocomplete for `DS*` & `CREATEBOX` | All 13 plugin/engine commands discoverable | **DEFERRED** |
| **TC-03** | Units | Check active drawing `INSUNITS` in `acadiso.dwt` | `INSUNITS = 4` (Millimeters), untouched by engine | **DEFERRED** |
| **TC-04** | Units | Open Imperial `acad.dwt` (`INSUNITS = 1`), run `DSPLATE` | Fails cleanly with `UnsupportedUnit` error; `INSUNITS` unchanged | **DEFERRED** |
| **TC-05** | Units | Open Unitless drawing (`INSUNITS = 0`), run `DSPLATE` | Succeeds using `1 unit = 1 mm` + emits Unitless warning | **DEFERRED** |
| **TC-06** | 2D Line | Run `DSLINE` | Line `(0,0,0) -> (100,50,0)` length `111.80 mm` created | **DEFERRED** |
| **TC-07** | 2D Rect | Run `DSRECTANGLE` | Closed planar Polyline `100 x 60 mm` created | **DEFERRED** |
| **TC-08** | 2D Circle | Run `DSCIRCLE` | Circle `R = 25 mm` centered at `(0,0,0)` created | **DEFERRED** |
| **TC-09** | Box | Run `CREATEBOX` + `MASSPROP` | Solid3d corner `(0,0,0)->(100,60,5)`, volume `30,000.0000` | **DEFERRED** |
| **TC-10** | Extrude | Run `DSEXTRUDE` + `MASSPROP` | Solid3d `100x60x10`, volume `60,000.0000`, temp regions disposed | **DEFERRED** |
| **TC-11** | Cylinder | Run `DSCYLINDER` (`R=20, H=50`) + `MASSPROP` | Base center `(0,0,0)`, volume `62,831.8531` | **DEFERRED** |
| **TC-12** | Bool 1-Hole | Run `DSBOOLEAN` (`100x60x5`, central `D=10`) + `MASSPROP` | Volume `29,607.3009 mm^3` (no coplanar end-cap face artifact) | **DEFERRED** |
| **TC-13** | Plate | Run `DSPLATE` (`100x60x5`) + `MASSPROP` | Volume `30,000.0000 mm^3`, `DesignSim` XData attached | **DEFERRED** |
| **TC-14** | Mounting Plate | Run `DSMOUNTINGPLATE` + `MASSPROP` | 4 symmetric holes at `(10,10),(90,10),(90,50),(10,50)`, vol `28,994.6904` | **DEFERRED** |
| **TC-15** | L-Bracket | Run `DSLBRACKET` (`80x50x60x5`) + `MASSPROP` | Single connected Solid3d (via `BoolUnite`), vol `33,750.0000` | **DEFERRED** |
| **TC-16** | Flange | Run `DSFLANGE` (`OD=100, ID=40, t=10, 4 bolts`) + `MASSPROP` | Central bore + 4 bolt holes cleanly subtracted, vol `63,962.8264` | **DEFERRED** |
| **TC-17** | Regenerate | Run `DSREGENERATE` on untouched `DSMOUNTINGPLATE` solid | Replaces solid (`t=8`), vol `46,391.5046`, prior entity erased cleanly | **DEFERRED** |
| **TC-18** | Move Preserve | `MOVE` solid `+250,+150,0`, then run `DSREGENERATE` | Regenerated `t=8` solid stays centered at translated position | **DEFERRED** |
| **TC-19** | Rotate Preserve | `ROTATE` solid `45 deg` around Z, then regenerate via sidebar | Both Z-rotation and XY translation preserved cleanly | **DEFERRED** |
| **TC-20** | Visual Props | Change layer & color to Red, then regenerate via sidebar | Replacement solid inherits Layer, Color, Linetype, LineWeight | **DEFERRED** |
| **TC-21** | Tilt Guard | `ROTATE3D` solid out of XY plane, try regenerating | Rejected (`UnsupportedPlacementTransform`); tilted solid preserved | **DEFERRED** |
| **TC-22** | Scale Guard | `SCALE` solid `1.5x`, try regenerating | Rejected via volume drift check; original solid preserved | **DEFERRED** |
| **TC-23** | Fast Path | Change material `aluminium -> steel` in sidebar & regenerate | Same `ObjectId` retained (`GeometryReplaced = false`); XData updated | **DEFERRED** |
| **TC-24** | Rollback | Trigger invalid edit / abort while solid exists | Original Solid3d remains intact in ModelSpace (no orphan solid) | **DEFERRED** |
| **TC-25** | Deleted Solid | Manually `ERASE` solid in viewport, then click Generate/Regen | Safely creates fresh replacement solid (`AllowMissingEntityRecovery`) | **DEFERRED** |
| **TC-26** | Multi-Doc | Generate in Drawing A, switch to Drawing B & generate Cylinder | Each solid stays in its own drawing database; zero cross-doc leak | **DEFERRED** |
| **TC-27** | DesignId Keep | Generate with UI `DesignId`, then run `DSREGENERATE` (no `DesignId`) | XData still preserves tracked `id=<designId>` (`BUG-M2-002` fix) | **DEFERRED** |
| **TC-28** | Zero Holes | Generate `mounting_plate` with `hole_count = 0` via UI | Generates unperforated `100x60x5` plate (`30,000.0000 mm^3`) | **DEFERRED** |
| **TC-29** | Explicit Holes | Generate `mounting_plate` with asymmetric `(15,15),(75,10),(40,45),(85,45)` | All 4 holes placed at exact `(x,y)` offsets (verified via `LIST`/`ID`) | **DEFERRED** |
| **TC-30** | Resize Holes | Resize plate `100 -> 140` with explicit holes via sidebar | Explicit hole coords preserved; updated solid `40,994.6904 mm^3` | **DEFERRED** |
| **TC-31** | Hole Conflict | Set `hole_count = 0` with non-empty explicit grid | Blocked pre-CAD cleanly (`BUG-M2-001` & `BUG-M2-006`) | **DEFERRED** |
| **TC-32** | Alias Conflict | Validate conflicting `thickness=5` & `height=12` payload | Blocked with `ConflictingParameters` (`BUG-M2-003`) | **DEFERRED** |
| **TC-33** | Rev Restore | Generate Rev 1 (`t=5`), modify Rev 2 (`t=8`), restore Rev 1 in Section 9 | Rev 1 solid restored in viewport (`28,994.6904 mm^3`) | **DEFERRED** |
| **TC-34** | Undo Mod | Modify Rev 2 (`t=8`), click Undo Modification | Restores Rev 1 geometry cleanly and syncs backend | **DEFERRED** |
| **TC-35** | DWG Export | Run `DSEXPORT` on selected solid -> reopen exported `.dwg` | Isolated Solid3d opens cleanly with matching `MASSPROP` volume & `INSUNITS` | **DEFERRED** |
| **TC-36** | UI DWG Export | Click `Export CAD` in Section 10 as `.dwg` | Saves isolated `.dwg` of active tracked solid (`Wblock`) | **DEFERRED** |
| **TC-37** | UI DXF Export | Click `Export CAD` in Section 10 as `.dxf` | Saves `.dxf` without error and opens cleanly in AutoCAD | **DEFERRED** |
| **TC-38** | Export Guard | Disable overwrite or target existing directory `.dwg` | Blocked cleanly without corrupting file (`BUG-M2-006`) | **DEFERRED** |
| **TC-39** | Sketch-to-CAD | Upload bracket sketch -> review -> generate CAD | Valid Solid3d appears with matching analysis mass | **DEFERRED** |
| **TC-40** | Stress Cycle | Create -> Move -> Edit Dim -> Material Fast Path -> Restore -> Export | Zero AutoCAD crash, zero leaked entities, consistent `MASSPROP` | **DEFERRED** |
