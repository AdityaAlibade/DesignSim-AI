# DesignSim AI — Day 4 Member 2 Manual Testing Guide (AutoCAD 2026)

**Status**: `NATIVE AUTOCAD MANUAL VERIFICATION: DEFERRED TO COMBINED DAY 4 TESTING`

---

## Prerequisites

1. Open **AutoCAD 2026** and start a metric millimeter drawing (`acadiso.dwt`, verify `INSUNITS = 4`).
2. Run `NETLOAD` and load:
   - `C:\Users\aliba\Desktop\DesignSim-AI\plugin\DesignSim.Plugin\bin\x64\Debug\net10.0-windows\DesignSim.Plugin.dll`
   - *(Optional for standalone CAD test commands only: `C:\Users\aliba\Desktop\DesignSim-AI\plugin\DesignSim.CadEngine\bin\x64\Debug\net10.0-windows\DesignSim.CadEngine.dll`)*
3. Ensure FastAPI backend & AI provider are running for sidebar UI-integrated CAD tests, then run `DESIGNSIM`.

---

## Deferred Native AutoCAD Manual Test Matrix (All 34 Scenarios)

### Test 1: Load Latest Verified Plugin DLL
- **Objective**: Confirm `DesignSim.Plugin.dll` (`Debug|x64`) loads cleanly without missing AutoCAD SDK assemblies.
- **Required Input**: Built x64 plugin DLL path above.
- **Steps**: Run `NETLOAD`, select `DesignSim.Plugin.dll`, then execute `DESIGNSIM`.
- **Expected Dimensions / Solid Count / Volume**: N/A (UI launch).
- **PASS Criteria**: Dark WPF PaletteSet opens with zero exceptions; `Ac*Mgd*.dll` is absent from plugin bin output.
- **FAIL Criteria**: Assembly load failure or PaletteSet initialization exception.
- **Required Dependency**: AutoCAD 2026 runtime.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 2: Load CAD Engine Assembly (Standalone Mode)
- **Objective**: Confirm standalone CAD command assembly loads cleanly when tested independently.
- **Required Input**: `DesignSim.CadEngine.dll` (`138,240` bytes).
- **Steps**: Run `NETLOAD` and select `DesignSim.CadEngine.dll`.
- **Expected Dimensions / Solid Count / Volume**: N/A.
- **PASS Criteria**: All 13 CAD diagnostic commands register without conflicts.
- **FAIL Criteria**: Command registration failure or duplicate command error.
- **Required Dependency**: AutoCAD 2026 runtime.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 3: Verify Existing Baseline Commands
- **Objective**: Regression-check `DSLINE`, `DSRECTANGLE`, `DSCIRCLE`, `CREATEBOX`, `DSCYLINDER`, `DSEXTRUDE`, `DSBOOLEAN`.
- **Required Input**: None (command defaults).
- **Steps**: Run each command on an empty metric drawing; run `LIST` / `MASSPROP`.
- **Expected Dimensions / Solid Count / Volume**:
  - `DSLINE`: length `111.8034 mm`
  - `DSRECTANGLE`: `100 x 60 mm`, area `6000 mm²`
  - `DSCIRCLE`: `R=25 mm`, area `1963.4954 mm²`
  - `CREATEBOX`: `100 x 60 x 5 mm`, 1 solid, `30000.0000 mm³`
  - `DSCYLINDER`: `R=20, H=50 mm`, 1 solid, `62831.8531 mm³`
  - `DSEXTRUDE`: `100 x 60 x 10 mm`, 1 solid, `60000.0000 mm³`
  - `DSBOOLEAN`: `100 x 60 x 5 mm` plate with centered `Ø10 mm` hole, 1 solid, `29607.3009 mm³`
- **PASS Criteria**: Every command creates native entity matching theoretical metrics within `max(0.01 mm³, 0.001%)`; no temp objects remain.
- **FAIL Criteria**: Any missing/incorrect geometry or leftover cutters.
- **Required Dependency**: AutoCAD 2026 runtime.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 4: Generate Rectangular Plate (Reference 100 x 60 x 5 mm & 135 x 75 x 7 mm)
- **Objective**: Verify arbitrary valid dimensions generate exact native `Solid3d` plates.
- **Required Input**: Prompts/specs for `100x60x5` and `135x75x7` aluminium plates.
- **Steps**: Generate via `DSPLATE` / sidebar; inspect `MASSPROP`.
- **Expected Dimensions / Solid Count / Volume**: 1 solid each; `30000.0000 mm³` (`81 g`) and `70875.0000 mm³` (`191.3625 g`).
- **PASS Criteria**: Bounding box matches `Origin (0,0,0)` to `(L,W,t)` and `MASSPROP` matches within tolerance.
- **FAIL Criteria**: Hardcoded size or incorrect orientation/volume.
- **Required Dependency**: AutoCAD 2026 + Member 1/3/4.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 5: Verify Rectangular Plate Dimensions & MASSPROP Volume
- **Objective**: Cross-check AutoCAD native `MASSPROP` against Member 4 analytical volume.
- **Required Input**: Solid from Test 4 (`100 x 60 x 5`).
- **Steps**: Execute `MASSPROP`, select plate, verify bounding box and volume.
- **Expected Dimensions / Solid Count / Volume**: `X: 0..100, Y: 0..60, Z: 0..5`, 1 solid, `30000.0000 mm³`.
- **PASS Criteria**: Native `MASSPROP` volume agrees within `max(0.01 mm³, 0.001%)`.
- **FAIL Criteria**: Discrepancy exceeding tolerance.
- **Required Dependency**: AutoCAD 2026.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 6: Generate Standard 4-Hole Mounting Plate
- **Objective**: Verify `100 x 60 x 5 mm` plate with four `Ø8 mm` holes at `edge_offset = 10 mm`.
- **Required Input**: `DSMOUNTINGPLATE` or sidebar prompt/spec.
- **Steps**: Run `DSMOUNTINGPLATE` (or generate via sidebar).
- **Expected Dimensions / Solid Count / Volume**: `100 x 60 x 5 mm`, 1 solid, `28994.6904 mm³`.
- **PASS Criteria**: Single `Solid3d` created at origin with 4 circular corner through-holes at `(10,10), (90,10), (90,50), (10,50)`.
- **FAIL Criteria**: Holes rendered as 2D circles, missing Boolean subtraction, or extra cutter solids left in ModelSpace.
- **Required Dependency**: AutoCAD 2026.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 7: Verify Four Actual Through-Holes
- **Objective**: Visually orbit (`3DORBIT`) and inspect hole penetration through top and bottom faces.
- **Required Input**: Solid from Test 6.
- **Steps**: Switch to `Conceptual` or `Shaded` visual style and orbit underneath Z=0 face.
- **Expected Dimensions / Solid Count / Volume**: 1 solid, 4 clean open cylindrical bores `Ø8 mm`.
- **PASS Criteria**: Background visible cleanly through all 4 holes with zero coplanar z-fighting caps.
- **FAIL Criteria**: Blind pockets, capped faces, or leftover cutters.
- **Required Dependency**: AutoCAD 2026.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 8: Verify Mounting Plate Volume
- **Objective**: Measure `MASSPROP` on Test 6 mounting plate.
- **Required Input**: Solid from Test 6.
- **Steps**: Run `MASSPROP` and compare to `28994.6904 mm³` (`78.2857 g`).
- **Expected Dimensions / Solid Count / Volume**: 1 solid, `28994.6904 mm³`.
- **PASS Criteria**: Matches `28994.6904 mm³` within `0.01 mm³` / `0.001%`.
- **FAIL Criteria**: Missing hole subtraction or volume drift.
- **Required Dependency**: AutoCAD 2026.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 9: Generate Plate with Explicit Hole Coordinates
- **Objective**: Verify custom hole coordinates `(15,15), (75,10), (40,45), (85,45)` with `Ø8 mm`.
- **Required Input**: Mounting plate spec (`100x60x5`, `hole_positions`).
- **Steps**: Enter coordinates in Section 4 Explicit Hole grid (or submit JSON/prompt via sidebar) and generate CAD.
- **Expected Dimensions / Solid Count / Volume**: `100 x 60 x 5 mm`, 1 solid, `28994.6904 mm³`.
- **PASS Criteria**: Through-holes positioned at supplied coordinates without falling back to corners.
- **FAIL Criteria**: Symmetric corner holes generated instead of explicit coordinates.
- **Required Dependency**: AutoCAD 2026 + Member 1.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 10: Verify Actual Hole Positions
- **Objective**: Probe hole center coordinates directly in AutoCAD using `ID` / center OSNAP (`CEN`).
- **Required Input**: Solid from Test 9.
- **Steps**: Run `ID` with `CEN` snap on each circular top edge.
- **Expected Dimensions / Solid Count / Volume**: Centers at `(15,15,5), (75,10,5), (40,45,5), (85,45,5)`, 1 solid, `28994.6904 mm³`.
- **PASS Criteria**: All 4 measured centers match within `1e-3 mm`.
- **FAIL Criteria**: Any coordinate shifted or missing.
- **Required Dependency**: AutoCAD 2026.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 11: Test Overlapping Holes Prevention
- **Objective**: Verify overlapping/tangent holes (`(30,30)` & `(35,30)`, `D=10 mm`) never reach Boolean subtraction.
- **Required Input**: Fixture `invalid_overlapping_holes` (`hole_positions`).
- **Steps**: Enter `(30,30)` and `(35,30)` with `Hole Diameter=10` in sidebar -> click Validate & Regenerate CAD.
- **Expected Dimensions / Solid Count / Volume**: 0 new solids created; existing solid (if any) unchanged.
- **PASS Criteria**: Validation error rejects overlap before CAD transaction.
- **FAIL Criteria**: Degenerate Boolean executed or existing solid lost.
- **Required Dependency**: AutoCAD 2026 + Member 1/4.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 12: Test Out-of-Bound Holes Prevention
- **Objective**: Verify hole extending past plate edge (`x=4, y=30, D=10` on `100x60`) is rejected cleanly.
- **Required Input**: Fixture `invalid_out_of_bound_holes`.
- **Steps**: Enter `Hole 1 = (4, 30)`, `D=10` -> Validate & Regenerate.
- **Expected Dimensions / Solid Count / Volume**: 0 new solids; original solid untouched.
- **PASS Criteria**: Boundary violation error displayed cleanly (`INVALID_HOLE_GEOMETRY`).
- **FAIL Criteria**: Edge-clipped solid or crash.
- **Required Dependency**: AutoCAD 2026 + Member 1/4.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 13: Verify Invalid Geometry Prevention (Negative/Zero/Missing/Status != ready)
- **Objective**: Verify `-5`, `0`, empty, or `needs_clarification` specs never invoke native geometry builders.
- **Required Input**: Invalid or incomplete inputs.
- **Steps**: Clear `Thickness` or set `-5` and attempt regeneration.
- **Expected Dimensions / Solid Count / Volume**: Existing ModelSpace solid count unchanged.
- **PASS Criteria**: Controlled UI/CAD validation error returned cleanly.
- **FAIL Criteria**: Zero-thickness crash or erased original solid.
- **Required Dependency**: AutoCAD 2026 + Member 1.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 14: Generate Box (`100 x 60 x 40 mm`)
- **Objective**: Verify `box` model generation.
- **Required Input**: `length=100, width=60, height=40`.
- **Steps**: Generate box via sidebar and check `MASSPROP`.
- **Expected Dimensions / Solid Count / Volume**: `100 x 60 x 40 mm`, 1 solid, `240000.0000 mm³`.
- **PASS Criteria**: Exact bounding dimensions and volume `240000.0000 mm³` (`648 g` aluminium).
- **FAIL Criteria**: Height ignored or wrong solid.
- **Required Dependency**: AutoCAD 2026 + Member 1/3/4.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 15: Generate Cylinder (`R=20 mm` / `D=40 mm`, `H=50 mm`)
- **Objective**: Verify cylinder generation by radius or diameter.
- **Required Input**: `radius=20, height=50`.
- **Steps**: Generate cylinder via sidebar or `DSCYLINDER`; check `MASSPROP`.
- **Expected Dimensions / Solid Count / Volume**: `D=40 mm, H=50 mm`, 1 solid, `62831.8531 mm³`.
- **PASS Criteria**: Base center at `(0,0,0)` along +Z; `MASSPROP` = `62831.8531 mm³` (`169.6460 g` aluminium).
- **FAIL Criteria**: Diameter treated as radius or off-axis.
- **Required Dependency**: AutoCAD 2026.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 16: Generate L-Bracket (`80 x 50 x 60 x 5 mm`)
- **Objective**: Verify connected 90-degree L-bracket Boolean union with no corner double-counting.
- **Required Input**: `DSLBRACKET` or `length=80, width=50, height=60, thickness=5`.
- **Steps**: Run `DSLBRACKET` and inspect `MASSPROP`.
- **Expected Dimensions / Solid Count / Volume**: Bounding `80 x 50 x 60 mm`, 1 unified `Solid3d`, `33750.0000 mm³` (`91.125 g` aluminium).
- **PASS Criteria**: Single connected solid with exact volume `33750.0000 mm³`.
- **FAIL Criteria**: Two disconnected solids or `35000 mm³` corner double-count.
- **Required Dependency**: AutoCAD 2026.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 17: Generate Circular Flange (`OD=100, ID=40, t=10, PCD=75, 4x8`)
- **Objective**: Verify annular flange with central bore and 4 equally spaced bolt holes (`PCD=75`, `Ø8`).
- **Required Input**: Circular flange spec (`100, 40, 10, 75, 8, 4`) or `DSFLANGE`.
- **Steps**: Generate flange via sidebar (with reference PCD=75) and verify `MASSPROP` and hole `CEN` coords.
- **Expected Dimensions / Solid Count / Volume**: `OD=100, ID=40, t=10`, 1 solid, `63962.8264 mm³` (`172.6996 g` aluminium).
- **PASS Criteria**: Single solid, 4 bolt holes at `(±37.5, 0)` and `(0, ±37.5)`, exact volume within tolerance.
- **FAIL Criteria**: Missing bore/bolt holes or incorrect PCD spacing.
- **Required Dependency**: AutoCAD 2026 + Member 1/3/4.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 18: Modify Mounting Plate Thickness (`5 -> 8 mm`)
- **Objective**: Verify safe regeneration replaces only tracked solid and updates volume cleanly.
- **Required Input**: Mounting plate from Test 6 edited to `thickness=8`.
- **Steps**: Change `Thickness` from `5` to `8` -> Validate & Regenerate (or `DSREGENERATE`).
- **Expected Dimensions / Solid Count / Volume**: `100 x 60 x 8 mm`, 1 solid, `46391.5046 mm³`.
- **PASS Criteria**: Old 5 mm solid erased after new 8 mm solid commits; single solid in ModelSpace; `MASSPROP = 46391.5046 mm³`.
- **FAIL Criteria**: Duplicate solids or old 5 mm solid remaining.
- **Required Dependency**: AutoCAD 2026 + Member 1/4.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 19: Modify Mounting Plate Length (`100 -> 120 mm` at `t=8`)
- **Objective**: Verify subsequent dimension edit preserves `thickness=8` and recomputes corner holes cleanly.
- **Required Input**: Solid from Test 18 edited to `length=120`.
- **Steps**: Edit `Length=120` in sidebar -> Validate & Regenerate -> run `MASSPROP`.
- **Expected Dimensions / Solid Count / Volume**: `120 x 60 x 8 mm`, 1 solid, `55991.5046 mm³` *(theoretical `57600 - 1608.4954`)*.
- **PASS Criteria**: Corner holes updated to `x=10` and `x=110`; `MASSPROP = 55991.5046 mm³`.
- **FAIL Criteria**: `thickness` lost or holes stay at `x=90`.
- **Required Dependency**: AutoCAD 2026 + Member 1/4.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 20: Verify Unchanged Parameters Preserved
- **Objective**: Confirm modifying `length` or `thickness` does not mutate unrelated parameters (`width`, `hole_count`, `hole_diameter`, `edge_offset`, `material`).
- **Required Input**: Test 18 -> Test 19 state.
- **Steps**: Inspect sidebar Section 4 fields and entity XData metadata after Test 19.
- **Expected Dimensions / Solid Count / Volume**: `width=60, hole_count=4, hole_diameter=8, edge_offset=10, material=aluminium`, 1 solid.
- **PASS Criteria**: All unchanged fields remain exact.
- **FAIL Criteria**: Any unrequested reset/drift.
- **Required Dependency**: AutoCAD 2026 + Member 1/4.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 21: Move a Generated Design (`MOVE` command)
- **Objective**: Verify pure translation applied manually in AutoCAD is tracked accurately.
- **Required Input**: Generated mounting plate at origin.
- **Steps**: Run AutoCAD `MOVE` `(0,0,0)` -> `(200,100,0)`. Inspect `Centroid` before next edit.
- **Expected Dimensions / Solid Count / Volume**: `100 x 60 x 5`, 1 solid at `(200,100,0)`, `28994.6904 mm³`.
- **PASS Criteria**: Solid remains tracked cleanly by ObjectId.
- **FAIL Criteria**: Loss of entity tracking.
- **Required Dependency**: AutoCAD 2026.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 22: Rotate a Generated Design (`PlacementTransform` Rigid Rotation / Controlled External Tilt Check)
- **Objective**: Verify tracked planar Z rotation (e.g., `45°` via `PlacementTransform`) and external 3D tilt protection.
- **Required Input**: Plate regenerated with `PlacementTransform.Rigid((200,100,0), 45)` and subsequent thickness edit `5->8`; separately test manual `ROTATE3D` out of XY plane.
- **Steps**: Regenerate with tracked rotation -> edit thickness `5->8` -> confirm 45° angle preserved. Then test manual 3D tilt -> attempt regenerate.
- **Expected Dimensions / Solid Count / Volume**: 1 solid at `(200,100,0)` rotated `45°`, `46391.5046 mm³`; 3D-tilted solid returns `UNSUPPORTED_PLACEMENT_TRANSFORM` without erasing tilted solid.
- **PASS Criteria**: Tracked rotation preserved across dimension changes; unsupported 3D tilt/scale rejected safely with original solid preserved.
- **FAIL Criteria**: Solid snaps back to 0° origin or erased on unsupported transform.
- **Required Dependency**: AutoCAD 2026 + Member 1/2 harness.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 23: Regenerate Moved/Rotated Solid & Verify Placement Preservation
- **Objective**: Verify thickness change (`5->8`) on moved solid keeps moved position rather than snapping to `(0,0,0)`.
- **Required Input**: Moved solid from Test 21.
- **Steps**: Edit `Thickness=8` in sidebar -> click **Validate & Regenerate CAD** -> inspect position (`ID`).
- **Expected Dimensions / Solid Count / Volume**: Lower-left corner stays at `(200,100,0)`, 1 solid, `46391.5046 mm³`.
- **PASS Criteria**: Corner remains at `(200,100,0)` and `PlacementPreserved=True`.
- **FAIL Criteria**: Plate resets to `(0,0,0)`.
- **Required Dependency**: AutoCAD 2026 + Member 1.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 24: Verify Unrelated Drawing Entities Remain Unchanged
- **Objective**: Confirm lines, circles, or non-DesignSim blocks in the same drawing are untouched across Generate/Regenerate/Undo.
- **Required Input**: Reference `LINE` & `CIRCLE` drawn at `(500,500)`.
- **Steps**: Draw manual entities -> generate, regenerate, and undo DesignSim mounting plate -> inspect manual entities.
- **Expected Dimensions / Solid Count / Volume**: Manual entities intact (`2` extra objects + `1` DesignSim solid).
- **PASS Criteria**: Manual entities have identical ObjectIds, positions, and properties.
- **FAIL Criteria**: Unrelated entities modified or erased.
- **Required Dependency**: AutoCAD 2026.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 25: Verify Duplicate Geometry Prevention
- **Objective**: Confirm 3 consecutive regenerations never accumulate orphan solids.
- **Required Input**: Mounting plate (`t=5 -> t=8 -> t=12`).
- **Steps**: Regenerate twice consecutively; run `QSELECT` -> `3D Solid`.
- **Expected Dimensions / Solid Count / Volume**: Exactly `1` DesignSim solid in ModelSpace.
- **PASS Criteria**: Total DesignSim solid count remains `1`.
- **FAIL Criteria**: Multiple overlapping plates remain.
- **Required Dependency**: AutoCAD 2026 + Member 1.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 26: Test Failed Regeneration and Transaction Rollback
- **Objective**: Confirm invalid modification or simulated failure aborts cleanly leaving previous solid intact.
- **Required Input**: Active 8 mm plate (`46391.5046 mm³`).
- **Steps**: Submit invalid edit (`edge_offset=35` on width `60`) or invalid backend spec -> attempt regeneration.
- **Expected Dimensions / Solid Count / Volume**: 1 solid preserved (`100 x 60 x 8`, `46391.5046 mm³`).
- **PASS Criteria**: Original solid remains unchanged; zero partial cutter cylinders left behind.
- **FAIL Criteria**: Original solid erased or partial solids remain.
- **Required Dependency**: AutoCAD 2026 + Member 1/4.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 27: Delete Tracked Geometry and Verify Safe Recovery Handling
- **Objective**: Verify manual AutoCAD `ERASE` of tracked solid is detected cleanly instead of crashing.
- **Required Input**: Active DesignSim solid.
- **Steps**: Run `ERASE` on generated solid -> attempt edit/regenerate via `DSREGENERATE` (`AllowMissingEntityRecovery=false`) and via sidebar (`AllowMissingEntityRecovery=true`).
- **Expected Dimensions / Solid Count / Volume**: `DSREGENERATE` rejects cleanly with `MISSING_ENTITY`; sidebar informs user solid was deleted before creating clean replacement (`1` solid).
- **PASS Criteria**: Zero unhandled `eWasErased` AutoCAD exceptions.
- **FAIL Criteria**: AutoCAD crash or unhandled exception.
- **Required Dependency**: AutoCAD 2026 + Member 1.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 28: Restore a Historical Revision (`Rev 3 -> Rev 1`)
- **Objective**: Confirm `RestoreRevision` restores native CAD dimensions to `Rev 1` (`t=5 mm`) cleanly.
- **Required Input**: Session history `Rev 1 (5mm)`, `Rev 2 (8mm)`, `Rev 3 (12mm)`.
- **Steps**: Select `Rev 1` in Section 6 -> click **Restore Selected** -> run `MASSPROP`.
- **Expected Dimensions / Solid Count / Volume**: `100 x 60 x 5 mm`, 1 solid, `28994.6904 mm³`.
- **PASS Criteria**: Solid replaced atomically to Rev 1 dimensions while preserving placement & visual properties.
- **FAIL Criteria**: Fails to replace or leaves Rev 3 solid.
- **Required Dependency**: AutoCAD 2026 + Member 1.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 29: Undo Last Modification (`Rev 2 t=8 -> Rev 1 t=5`)
- **Objective**: Confirm geometry-specific undo restores `t=5 mm` without invoking AutoCAD `UNDO` on unrelated entities.
- **Required Input**: Active `Rev 2 (t=8)` + manual reference `LINE` drawn after `Rev 1`.
- **Steps**: Draw manual `LINE` -> click **Undo Last Modification** -> verify plate `t=5` AND manual `LINE` still exists!
- **Expected Dimensions / Solid Count / Volume**: Plate `100 x 60 x 5 mm`, 1 solid, `28994.6904 mm³`; manual `LINE` intact.
- **PASS Criteria**: Only tracked solid reverts to `t=5 mm`; manual `LINE` is preserved.
- **FAIL Criteria**: Native `UNDO` erases manual `LINE`.
- **Required Dependency**: AutoCAD 2026 + Member 1.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 30: Change Material Without Unnecessary Geometry Replacement
- **Objective**: Verify changing `aluminium -> steel` keeps exact same `EntityId` and solid (`GeometryReplaced=false`).
- **Required Input**: Active aluminium plate (`EntityId = (X)`).
- **Steps**: Change Section 4 `Material` from `aluminium` to `steel` -> click **Validate & Regenerate CAD** -> inspect ObjectId & mass.
- **Expected Dimensions / Solid Count / Volume**: `100 x 60 x 5 mm`, 1 solid (identical ObjectId `(X)`), `28994.6904 mm³` (`227.6083 g` steel at `7850 kg/m³`).
- **PASS Criteria**: Command log confirms metadata update without rebuilding solid; EntityId unchanged; analysis mass updates.
- **FAIL Criteria**: Unnecessary erase/recreate Boolean cycle.
- **Required Dependency**: AutoCAD 2026 + Member 1/4.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 31: Verify Native CAD Export (`DSEXPORT` / Wblock DWG & Save Drawing)
- **Objective**: Confirm selected-entity Wblock DWG export isolates ONLY the generated solid into a valid metric `.dwg` file.
- **Required Input**: Drawing containing manual `LINE` + DesignSim `mounting_plate`.
- **Steps**: Run `DSEXPORT` -> select plate -> open exported `%TEMP%\designsim_export_*.dwg` in AutoCAD.
- **Expected Dimensions / Solid Count / Volume**: Exported DWG contains `1` solid (`28994.6904 mm³`), `INSUNITS = Millimeters`, and `0` unrelated `LINE` entities.
- **PASS Criteria**: Clean isolated DWG opens with exact solid & XData metadata intact.
- **FAIL Criteria**: Export fails or includes unrelated lines.
- **Required Dependency**: AutoCAD 2026.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 32: Verify Drawing-Specific Geometry Isolation
- **Objective**: Confirm generating/regenerating in `Drawing1.dwg` never queries or mutates solids in `Drawing2.dwg`.
- **Required Input**: Two open drawings (`Drawing1.dwg` plate, `Drawing2.dwg` cylinder).
- **Steps**: Generate in both drawings -> switch between tabs -> edit `Drawing1` -> inspect `Drawing2`.
- **Expected Dimensions / Solid Count / Volume**: `Drawing1` = 1 plate; `Drawing2` = 1 cylinder (`62831.8531 mm³`).
- **PASS Criteria**: Both drawings retain isolated entities and tracked IDs.
- **FAIL Criteria**: Cross-document ObjectId error or wrong-document erase.
- **Required Dependency**: AutoCAD 2026 + Member 1.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 33: Verify Drawing Unit Handling (`INSUNITS`)
- **Objective**: Confirm non-millimeter `INSUNITS` (e.g., Inches `1` or Meters `6`) is cleanly rejected without mutating `INSUNITS` or applying double scaling.
- **Required Input**: New drawing with `INSUNITS` set manually to `1` (Inches).
- **Steps**: Set `INSUNITS = 1` -> run `DSPLATE` -> inspect error and re-check `INSUNITS`.
- **Expected Dimensions / Solid Count / Volume**: 0 solids created; `INSUNITS` remains `1`.
- **PASS Criteria**: Returns controlled `UNSUPPORTED_UNIT` error; user's `INSUNITS` stays `1`.
- **FAIL Criteria**: Draws 100-inch plate silently or overwrites `INSUNITS`.
- **Required Dependency**: AutoCAD 2026.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`

### Test 34: Execute Final Native Geometry Regression Suite
- **Objective**: End-to-end smoke verification of all 6 model types + `DSEXPORT` + `DSREGENERATE` in one clean session before sign-off.
- **Required Input**: Clean `acadiso.dwt` drawing.
- **Steps**: Run `DSPLATE`, `DSMOUNTINGPLATE`, `DSCYLINDER`, `DSLBRACKET`, `DSFLANGE`, box via sidebar, `DSREGENERATE`, `DSEXPORT`, and inspect `MASSPROP` for each.
- **Expected Dimensions / Solid Count / Volume**: Exact reference volumes across all 6 shapes + clean export + zero AutoCAD crashes on `QUIT`.
- **PASS Criteria**: All 34 native checks pass within `max(0.01 mm³, 0.001%)`.
- **FAIL Criteria**: Any geometry deviation, orphan solid, or unhandled AutoCAD error.
- **Required Dependency**: AutoCAD 2026 + Members 1, 3, 4.
- **Actual Result**: `DEFERRED TO COMBINED DAY 4 TESTING`
