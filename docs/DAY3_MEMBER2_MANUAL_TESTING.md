# DesignSim AI — Day 3 Member 2 Manual Testing Guide (Native AutoCAD 2026)

**Status**: `DEFERRED — COMBINED DAY 3 MANUAL TESTING (EXECUTE AFTER ALL 4 MEMBERS COMPLETE DAY 3)`

---

## Startup & Assembly Loading

1. **Start the FastAPI Backend**:
   ```powershell
   cd C:\Users\aliba\Desktop\DesignSim-AI\backend
   .\.venv\Scripts\python.exe -m uvicorn app.main:app --host 127.0.0.1 --port 8000
   ```
2. **Open AutoCAD 2026** and create a new **metric** drawing from `acadiso.dwt`.
3. **Verify Units**: Ensure `UNITS` / `INSUNITS` is Millimeters (`4`).
4. **Load Compiled Assemblies**:
   - Run `NETLOAD` -> select `C:\Users\aliba\Desktop\DesignSim-AI\plugin\DesignSim.Plugin\bin\x64\Debug\net10.0-windows\DesignSim.Plugin.dll` (brings `DESIGNSIM` and co-located `DesignSim.CadEngine.dll` / `DesignSim.Core.dll`).
   - Run `NETLOAD` -> select `C:\Users\aliba\Desktop\DesignSim-AI\plugin\DesignSim.CadEngine\bin\x64\Debug\net10.0-windows\DesignSim.CadEngine.dll` (registers standalone diagnostic commands `DSLINE`, `DSRECTANGLE`, `DSCIRCLE`, `CREATEBOX`, `DSCYLINDER`, `DSEXTRUDE`, `DSBOOLEAN`, `DSPLATE`, `DSMOUNTINGPLATE`, `DSLBRACKET`, `DSFLANGE`, `DSREGENERATE`).
5. **Launch Sidebar**: Run `DESIGNSIM` and confirm green connected backend status.

---

## Native AutoCAD Verification Steps (All Deferred)

| # | Test Action | Theoretical Expected Result / Volume | Status |
|---|---|---|---|
| 6 | Section 1: Generate rectangular plate (`100 × 60 × 5 mm`) -> **Generate CAD** | Single native `Solid3d`; `MASSPROP` Volume = `30000 mm³` | DEFERRED |
| 7 | Select plate -> run `MASSPROP` & inspect bounding box (`100 × 60 × 5`) | Extents `(0,0,0)` to `(100,60,5)`, Volume = `30000.0000 mm³` | DEFERRED |
| 8 | Reset (`Reset Design`) -> generate 4-hole mounting plate (`100 × 60 × 5 mm`, `4 × Ø8`, `edge_offset=10 mm`) -> **Generate CAD** | Single `Solid3d` with 4 clean corner holes at `(10,10)`, `(90,10)`, `(90,50)`, `(10,50)` | DEFERRED |
| 9 | Orbit / visual style `Shaded` -> verify all 4 holes cut cleanly through thickness with zero leftover cutter cylinders | 4 through-holes, 1 solid entity in ModelSpace | DEFERRED |
| 10 | Section 3: Edit `Thickness (mm)` from `5` to `8` -> click **Validate & Regenerate CAD** | Calls `POST /validate` then atomic `CadEngineService.Regenerate` | DEFERRED |
| 11 | Run `MASSPROP` on regenerated mounting plate | Updated Volume = `46391.5046 mm³` | DEFERRED |
| 12 | Verify ModelSpace entity count / `ObjectId` | Prior `ObjectId` erased inside same transaction; only ONE mounting plate exists | DEFERRED |
| 13 | Section 3 or Section 4: Change hole diameter from `8 mm` to `10 mm` -> **Validate & Regenerate CAD** or **Apply Modification** | Updated `Solid3d` with Ø10 mm holes at same centers; Volume = `28429.2037 mm³` (at `t=5 mm`) | DEFERRED |
| 14 | Verify length change (`100 -> 150 mm` at `t=5, D=8`) updates symmetric corners & volume | Corners `(10,10), (140,10), (140,50), (10,50)`; Volume = `43994.6904 mm³` | DEFERRED |
| 15 | Generate `box` (`100 × 60 × 40 mm`) -> regenerate `Height=50 mm` | `240000 mm³` -> `300000 mm³` | DEFERRED |
| 16 | Generate `cylinder` (`R=20, H=50 mm`) -> regenerate `H=75 mm` | `62831.8531 mm³` -> `94247.7796 mm³` | DEFERRED |
| 17 | Generate `l_bracket` (`80 × 50 × 60, t=5 mm`) -> regenerate `t=8 mm` | Connected single `Solid3d`; `33750 mm³` -> `52800 mm³` | DEFERRED |
| 18 | Generate `circular_flange` (`OD=100, ID=40, t=10, 4 × Ø8 @ PCD=70`) or run `DSFLANGE` | Annular solid with 4 bolt holes; `MASSPROP` = `63962.8264 mm³` | DEFERRED |
| 19 | Test invalid thickness (`-5 mm`) in Section 3 -> **Validate & Regenerate CAD** | UI rejects cleanly before AutoCAD database touched | DEFERRED |
| 20 | Test invalid hole placement (`hole_diameter=30, edge_offset=5`) | Backend/CAD engine rejects with hole clearance error | DEFERRED |
| 21 | Verify original valid solid remains in ModelSpace after failed regeneration | `MASSPROP` and `ObjectId` unchanged | DEFERRED |
| 22 | Manually `ERASE` the generated `Solid3d` in AutoCAD -> click **Validate & Regenerate CAD** (UI) AND test `DSREGENERATE` behavior | UI recovers safely with notification (`AllowMissingEntityRecovery=true`), creates replacement solid cleanly | DEFERRED |
| 23 | Switch between `Drawing1.dwg` and `Drawing2.dwg` | Each drawing preserves its own tracked `EntityId` and specification; zero cross-drawing modification | DEFERRED |
| 24 | Run `MOVE` on generated plate (`0,0,0 -> +200,+100,0`), change its layer/color, then regenerate (`Thickness 5 -> 8`) | Replacement solid preserves displaced `(200,100,0)` anchor, layer, and color; test `SCALE 2x` -> regeneration safely refuses with `UNSUPPORTED_PLACEMENT_TRANSFORM` keeping original intact | DEFERRED |
| 25 | Draw an unrelated reference Circle/Line nearby -> regenerate DesignSim solid | Unrelated Circle/Line remain untouched | DEFERRED |
| 26 | Run Day 1–3 diagnostic commands (`DSLINE`, `DSRECTANGLE`, `DSCIRCLE`, `CREATEBOX`, `DSCYLINDER`, `DSEXTRUDE`, `DSBOOLEAN`, `DSPLATE`, `DSMOUNTINGPLATE`, `DSLBRACKET`, `DSFLANGE`, `DSREGENERATE`) | All commands create valid entities and report volumes | DEFERRED |
| 27 | Verify Member 1 Engineering Analysis panel & Export JSON match `MASSPROP` net volume | Sidebar metrics match AutoCAD `MASSPROP` within `< 0.01%` | DEFERRED |
