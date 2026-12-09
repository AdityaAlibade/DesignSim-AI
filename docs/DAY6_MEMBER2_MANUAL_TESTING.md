# DesignSim AI — Day 6 Member 2 Native Manual Testing Handover (`MT-M2-01` – `MT-M2-52`)

**Verification Status of All 52 Native Tests**: **`DEFERRED TO DAY 6 MASTER COMBINED MANUAL TESTING`** (`0 / 52` executed interactively; zero native AutoCAD measurements fabricated).

**Native Measurement Protocol (Section P.96)**:
1. Load packaged Release DLLs via `NETLOAD` -> `<staging>\plugin\DesignSim.Plugin.dll`.
2. Open a metric AutoCAD drawing (`INSUNITS = 4`), run `VSCURRENT Conceptual`, `ZOOM E`.
3. For every part check, run `MASSPROP`, select **only** the intended solid, confirm selection, record actual native `Volume`, compare against `Expected volume ± max(0.01 mm³, 0.00001 × Expected)`, and inspect solid count/hole alignment. Do **not** treat AutoCAD `MASSPROP` mass as nominal engineering material mass.

---

| Test ID | Objective | AutoCAD Command / UI Input | Expected Dims (mm) / Output | Expected Vol (mm³) & Entity Count | PASS Criteria | FAIL Criteria | Evidence | Owner |
|---|---|---|---|---|---|---|---|---|
| `MT-M2-01` | Load packaged Release DLL | `NETLOAD` `<staging>\plugin\DesignSim.Plugin.dll` | Assembly loads cleanly | `0` extra entities | Command completes without exception | Missing DLL / BadImageFormat | Screenshot | M1/M2 |
| `MT-M2-02` | Verify CAD engine load | `DESIGNSIM` + check command line | `DesignSim.CadEngine.dll` resolves | `0` extra entities | Mapper & commands resolve cleanly | `FileNotFoundException` | Command text | M2 |
| `MT-M2-03` | Production dispatch check | Run `DESIGNSIM`, generate ref plate | Production factory runs `CadGenerationService` | `1` `Solid3d` | Identical semantics vs spec | Missing solid / error | Screenshot | M1/M2 |
| `MT-M2-04` | `DSLINE` diagnostic | Command: `DSLINE` | `(0,0,0)` to `(100,50,0)` line | `1` `Line` | Line created accurately | Exception / wrong coords | Screenshot | M2 |
| `MT-M2-05` | `DSRECTANGLE` diagnostic | Command: `DSRECTANGLE` | `100 × 60` rectangle polyline | `1` closed `Polyline` | Exact bounds | Open / wrong size | Screenshot | M2 |
| `MT-M2-06` | `DSCIRCLE` diagnostic | Command: `DSCIRCLE` | Center `(0,0,0)`, `R=25` | `1` `Circle` | Radius `25 mm` | Wrong radius | Properties | M2 |
| `MT-M2-07` | `CREATEBOX` diagnostic | Command: `CREATEBOX` | `100 × 60 × 5` box | `30000.0` mm³, `1` `Solid3d` | `MASSPROP` matches | Wrong volume | `MASSPROP` | M2 |
| `MT-M2-08` | `DSCYLINDER` diagnostic | Command: `DSCYLINDER` | `R=20`, `H=50` cylinder | `62831.8531` mm³, `1` `Solid3d` | `MASSPROP` matches | Wrong volume | `MASSPROP` | M2 |
| `MT-M2-09` | `DSEXTRUDE` diagnostic | Command: `DSEXTRUDE` | Extruded `100 × 60 × 10` | `60000.0` mm³, `1` `Solid3d` | `MASSPROP` matches | Non-solid / wrong vol | `MASSPROP` | M2 |
| `MT-M2-10` | `DSBOOLEAN` diagnostic | Command: `DSBOOLEAN` | Subtracted solid | Positive verified vol, `1` `Solid3d` | Single clean `Solid3d` | `Null` solid / leftover cutter | `MASSPROP` | M2 |
| `MT-M2-11` | Rectangular plate ref | Prompt/JSON: `100 × 60 × 5`, alu | `100 × 60 × 5` | `30000.0` mm³, `1` `Solid3d` | Within tolerance (`81 g` in UI) | Holes added / wrong dim | `MASSPROP` | M2 |
| `MT-M2-12` | Non-default plate | `135 × 75 × 7`, alu | `135 × 75 × 7` | `70875.0` mm³, `1` `Solid3d` | No hardcoded `100x60x5` | Clamped or hardcoded | `MASSPROP` | M2 |
| `MT-M2-13` | Ref mounting plate | `100 × 60 × 5`, 4×Ø8, offset `10`, alu | `100 × 60 × 5`, 4 holes | `28994.6904` mm³, `1` `Solid3d` | Single pierced `Solid3d` | Missing holes / `30000` | `MASSPROP` | M2 |
| `MT-M2-14` | Default corner centers | Inspect holes of `MT-M2-13` (`ID`/`DIM`) | `(10,10),(90,10),(90,50),(10,50)` | `1` `Solid3d` | Exact centers & Ø8 | Shifted / wrong Ø | Coord readout | M2 |
| `MT-M2-15` | Explicit hole coords | `(15,15),(75,10),(40,45),(85,45)` Ø8 | 4 explicit centers intact | `28994.6904` mm³, `1` `Solid3d` | Explicit coords preserved | Reset to corners | Coord readout | M2 |
| `MT-M2-16` | Ref Box | `100 × 60 × 40`, alu | `Z=40` height | `240000.0` mm³, `1` `Solid3d` | `MASSPROP` matches (`648 g` UI) | Wrong axis/height | `MASSPROP` | M2 |
| `MT-M2-17` | Ref Cylinder | `R=20, H=50`, alu | Axis +Z cylinder | `62831.8531` mm³, `1` `Solid3d` | `MASSPROP` matches (`169.65 g` UI) | Wrong radius/dia | `MASSPROP` | M2 |
| `MT-M2-18` | Ref L-Bracket | `L=80, W=50, H=60, T=5`, alu | L-section joined seamlessly | `33750.0` mm³, `1` `Solid3d` | Union volume `33750` (`91.125 g` UI) | Double overlap / 2 solids | `MASSPROP` | M2 |
| `MT-M2-19` | Ref Circular Flange | `OD=100, ID=40, T=10, 4xØ8@PCD=75` | Concentric bore + 4 holes | `63962.8264` mm³, `1` `Solid3d` | Bolt holes `(±37.5,0),(0,±37.5)` | Wrong PCD / overlapping bore | `MASSPROP` | M2 |
| `MT-M2-20` | Native `Solid3d` verify | `LIST` generated entities | `3DSOLID` (`Solid3d`) | `1` per generated part | No proxy/mesh/wireframe only | Block/Mesh/Surface only | `LIST` output | M2 |
| `MT-M2-21` | Native tolerance gate | Measure `MT-M2-11..19` via `MASSPROP` | `|V_meas - V_exp| <= max(0.01, 1e-5*V)` | `1` solid each | All within `0.001%` | Tolerance exceeded | CSV/table log | M2 |
| `MT-M2-22` | Thickness modification | Change `MT-M2-13` `t: 5 -> 8` | `100 × 60 × 8`, Ø8 holes | `46391.5046` mm³, `1` `Solid3d` | Single updated `Solid3d` (`125.26 g`) | Duplicate solids | `MASSPROP` | M2 |
| `MT-M2-23` | Relative length mod | `"Increase length by 20 mm"` (`120x60x5`) | Corners adjust to `110` on X | `34994.6904` mm³, `1` `Solid3d` | Matches `94.49 g` analysis | Applied `+20` twice | `MASSPROP` | M2 |
| `MT-M2-24` | Percentage width mod | `"Increase width by 25%"` (`100x75x5`) | Corners adjust to `65` on Y | `36494.6904` mm³, `1` `Solid3d` | Matches `98.54 g` analysis | Wrong percentage math | `MASSPROP` | M2 |
| `MT-M2-25` | Hole diameter mod | Modify `hole_diameter: 8 -> 10` | Same 4 centers, Ø10 holes | `28429.2037` mm³, `1` `Solid3d` | Matches `76.76 g` analysis | Extra cutters left | `MASSPROP` | M2 |
| `MT-M2-26` | Multi-param mod | `L=120, T=8` simultaneously | Both applied atomically | `55991.5046` mm³, `1` `Solid3d` | `151.18 g` alu / `439.53 g` steel | Partial update | `MASSPROP` | M2 |
| `MT-M2-27` | Material-only mod | `aluminium -> steel` | Volume & EntityId unchanged | `28994.6904` mm³, `1` `Solid3d` | `GeometryReplaced=false`, mass `227.61 g` | Unnecessary delete/recreate | EntityId check | M2 |
| `MT-M2-28` | Negative dim reject | Submit `thickness = -5` or `length = 0` | Error returned; no CAD call | Original solid preserved | Vol/Handle identical before & after | Original erased | Screenshot | M2 |
| `MT-M2-29` | Boundary hole reject | `100x60x5`, `Ø=30`, `edge_offset=5` | Validation rejects (`Hole boundary`) | Original solid preserved | Zero new CAD entities | Partial solid built | Screenshot | M2 |
| `MT-M2-30` | Overlap hole reject | `(20,20)` and `(24,20)` with `Ø=8` | Validation rejects overlap | Original solid preserved | Error mentions overlap | Self-intersecting solid | Screenshot | M2 |
| `MT-M2-31` | Controlled Boolean failure | Test impossible Boolean edge case safely | Error propagated cleanly | Original solid preserved | No partial cutter left in ModelSpace | Unhandled crash / orphaned cutter | `LIST` | M2 |
| `MT-M2-32` | Failed regen preserves | Trigger failed regen on active solid | Failure returned cleanly | `1` original `Solid3d` intact | Original handle valid & untouched | Blank ModelSpace | Handle check | M2 |
| `MT-M2-33` | Repeated regen duplicates | Regenerate 5x cleanly | Old replaced atomically | Always `1` tracked `Solid3d` | Total ModelSpace solid count = `1` | `2..5` solids left behind | Selection count | M2 |
| `MT-M2-34` | Preserve unrelated geometry | Draw custom circle/line -> regen plate | Plate replaced; user line untouched | Plate + user circle intact | User circle handle/coords unchanged | Unrelated entity erased | Selection check | M2 |
| `MT-M2-35` | Translation preservation | `MOVE` ref plate by `(200,100,50)` -> set `t=8` | New plate stays at `(200,100,50)` | `46391.5046` mm³, `1` `Solid3d` | Does not snap back to `(0,0,0)` | Snaps to origin | `MASSPROP` centroid | M2 |
| `MT-M2-36` | Rotation preservation | `ROTATE` ref plate `45°` -> set `t=8` | Rotated `45°` in XY preserved | `46391.5046` mm³, `1` `Solid3d` | Local dims `100x60x8` rotated `45°` | Axis-aligned reset or distorted | Screenshot + Vol | M2 |
| `MT-M2-37` | Unsupported transform guard | `SCALE` solid `1.5x` externally -> attempt regen | Rejects (`UnsupportedPlacementTransform`) | Scaled solid preserved untouched | Explicit error returned | Silent overwrite | Command log | M2 |
| `MT-M2-38` | Multi-drawing isolation | `Drawing1` (plate) vs `Drawing2` (cylinder) | Separate handles & EntityIds | `1` solid per drawing | Editing `Drawing1` never touches `Drawing2` | Cross-doc overwrite | Dual window | M2 |
| `MT-M2-39` | Stale switch protection | Start gen in `D1` -> switch to `D2` -> wait | Aborts or preserves `D2` | `D2` untouched | WriteMessage confirms abort | Wrong doc geometry | Command log | M1/M2 |
| `MT-M2-40` | Missing/erased recovery | `ERASE` tracked plate -> regen/modify | Warns missing & creates clean replacement | `1` `Solid3d` | Controlled recovery without crash | Exception on `IsErased` | Screenshot | M2 |
| `MT-M2-41` | `R1–R5` restore sequence | `R1` alu `t5` -> `R2 t8` -> `R3 L120` -> `R4 steel` -> `Restore R1` | `R5` matches `R1` (`100x60x5`, alu) | `28994.6904` mm³, `1` `Solid3d` | Preserves placement; zero AI calls | Wrong dimensions / duplicate solid | `MASSPROP` | M2/M4 |
| `MT-M2-42` | Stale revision block | Submit conflicting older base revision | HTTP `409` caught before CAD change | Committed geometry unchanged | Refreshes revision cleanly | Overwrites newer rev | Screenshot | M2/M4 |
| `MT-M2-43` | Pending sync recovery | Drop backend DB during `/confirm` after CAD succeeds | CAD kept; `Retry Sync` shown | `1` valid `Solid3d` | Reports pending sync truthfully | Claims false success | Screenshot | M1/M2/M4 |
| `MT-M2-44` | Confirm retry no-rebuild | Click `Retry Sync` from `MT-M2-43` | `Handle` & `EntityId` unchanged | `1` valid `Solid3d` | `0` extra `ExecuteAtomic` rebuilds | Rebuilds solid again | Handle compare | M1/M2 |
| `MT-M2-45` | DWG save & reopen | `QSAVE`, close AutoCAD, reopen `.dwg`, `NETLOAD` | DWG geometry opens cleanly | `1` `Solid3d` + `DESIGNSIM_AI` XData | SQLite history reload works via `Saved Designs` | Corrupt DWG / lost solid | `OPEN` + `LIST` | M2 |
| `MT-M2-46` | DWG `Wblock` export | Draw unrelated line + plate -> `Export Selected CAD (.dwg)` | Only DesignSim solid exported | `1` `Solid3d` in new `.dwg` | Reopening `.dwg` has `1` solid & `0` extra lines | Unrelated line included | Reopen DWG | M2 |
| `MT-M2-47` | DXF export & reopen | `Export Selected CAD (.dxf)` -> open exported `.dxf` | Clean DXF in mm units | Valid geometry in reopened `.dxf` | Reopens cleanly without error | Empty/invalid DXF | Reopen DXF | M2 |
| `MT-M2-48` | Native creation timing | Time `Generate` across 10 runs of each shape | Record min/med/p95 ms in AutoCAD | `1` solid per run | Stable bounded latencies | Runaway hang | Timing table | M2 |
| `MT-M2-49` | Native regen/restore timing | Time `Regenerate` & `Restore` across 10 runs | Record min/med/p95 ms | `1` solid per run | Material edit skips ACIS rebuild | Unnecessary rebuild | Timing table | M2 |
| `MT-M2-50` | Repeated op cleanup | Run `Generate -> Modify -> Restore -> Modify` x5 | Memory & entity count stable | `1` ModelSpace solid at end | `0` temporary cutters in DB | Leaked entities / crash | `QSELECT` | M2 |
| `MT-M2-51` | Native vs Backend parity | Compare `MASSPROP` vol vs `/analyze` `net_volume_mm3` | `|V_acis - V_api| <= tol` | All shapes agree | Within `0.001%` | Systematic drift | Parity sheet | M2/M4 |
| `MT-M2-52` | Full Release workflow | Run end-to-end demo solely using `dist\DesignSimAI` | Zero P0/P1 defects | Exact target parts | Full demonstration ready | Any blocker failure | Demo video | M1–M4 |
