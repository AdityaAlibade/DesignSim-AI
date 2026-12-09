# DesignSim AI — Day 6 Combined Master Manual Testing Guide (`MT-001`–`MT-115`)

**Release Candidate Archive**: `C:\Users\aliba\Desktop\DesignSim-AI\dist\DesignSim-AI-1.0.0-RC1-win-x64.zip`  
**Archive SHA-256**: `3B53001BF6E04139F10A8F1842E678A341C9E633FCFB37CB6B7C55B350517F6E`  
**Release `NETLOAD` Entry DLL**: `<EXTRACTED_RC>\plugin\DesignSim.Plugin.dll` *(co-located with `DesignSim.CadEngine.dll`, `DesignSim.Core.dll`, `DesignSim.Plugin.deps.json`, `DesignSim.Plugin.config.json`)*

> Execute this single combined team session against an extracted RC1 directory outside the development repository using an isolated SQLite database and clean `acadiso.dwt` (`INSUNITS=4`, mm) drawings. Record findings in [DAY6_MASTER_MANUAL_TEST_RESULTS.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/DAY6_MASTER_MANUAL_TEST_RESULTS.md).

---

## Group 1 — Environment & Release Installation (`MT-001`–`MT-012`)

- **`MT-001` Verify Release Archive**: Extract `dist\DesignSim-AI-1.0.0-RC1-win-x64.zip` to e.g. `C:\Temp\DesignSim RC1 Manual`. Confirm `plugin\`, `backend\`, `scripts\`, `contracts\`, `examples\`, `docs\`, manifests, zero `.env`/`.db`/`__pycache__`.
- **`MT-002` Verify Checksums**: Run PowerShell `Get-FileHash` compare against `RELEASE_CHECKSUMS.sha256` (`87/87` match) and archive `.sha256`.
- **`MT-003` Verify Python**: Confirm `python --version` (`3.12+` / `3.14.0`).
- **`MT-004` Clean Backend Setup**: Run `.\scripts\setup-backend.ps1` inside extracted folder; verify clean `.venv`, `pip check` `0`, `.env` from `.env.example`, schema `v2`.
- **`MT-005` Verify Ollama**: Run `ollama --version` (`0.40.21`) and `ollama ls` (`gemma4:latest` present).
- **`MT-006` Verify Provider Config**: Inspect `backend\.env` (`AI_PROVIDER=ollama`, `OLLAMA_MODEL=gemma4:latest`, isolated `DATABASE_URL`, zero exposed secrets).
- **`MT-007` Start Packaged Backend**: Run `.\scripts\start-backend.ps1`; confirm `http://127.0.0.1:8000` startup cleanly.
- **`MT-008` Verify `/health`**: Probe `GET http://127.0.0.1:8000/health`; verify `status="healthy"`, `database_connected=true`, `provider_ready=true`.
- **`MT-009` Verify Swagger**: Open `http://127.0.0.1:8000/docs`; confirm OpenAPI `3.1.0` interactive docs.
- **`MT-010` Execute Smoke Test**: Run `.\scripts\smoke-test-backend.ps1 -IncludeLiveAi`; confirm `7/7 PASS`.
- **`MT-011` Verify DB Init**: Inspect isolated SQLite file (`WAL` mode, clean tables, zero dev production history).
- **`MT-012` Portable Installation**: Confirm extraction & execution works outside `C:\Users\aliba\Desktop\DesignSim-AI` (including paths with spaces).

## Group 2 — Live AI & API Verification (`MT-013`–`MT-026`)

- **`MT-013` Non-Default Text Generation**: `"Create a rectangular aluminium plate with length 135 mm, width 75 mm and thickness 7 mm. Do not add holes."` -> `135x75x7`, `70,875 mm³`, `191.3625 g`.
- **`MT-014` Actual Provider Logs**: Verify backend terminal logs confirm Ollama `gemma4:latest` HTTP response.
- **`MT-015` cm Conversion**: `"10 cm, 6 cm, 0.5 cm aluminium plate"` -> `100x60x5 mm`, `30,000 mm³`.
- **`MT-016` Inch Conversion**: `"4 inches, 2 inches, 0.25 inches"` -> `101.6x50.8x6.35 mm`, `32,774.128 mm³`.
- **`MT-017` Missing Thickness**: `"plate of length 100 mm and width 60 mm"` -> `needs_clarification` (`thickness`), CAD blocked.
- **`MT-018` Conflicting Dimensions**: `"length 100 mm and length 120 mm..."` -> conflict flagged, zero silent pick.
- **`MT-019` Negative Thickness**: `"thickness -5 mm"` -> rejected `invalid`, zero CAD.
- **`MT-020` Zero Box Height**: `"height 0 mm"` -> controlled rejection.
- **`MT-021` Unsupported Geometry**: `"automobile engine assembly"` -> `status="unsupported"`, no fallback box.
- **`MT-022` Unknown Material**: `"unspecified experimental material"` -> `mass=null`, no invented density.
- **`MT-023` `/validate` Direct Check**: Valid mounting plate -> `valid=true`; negative thickness -> `valid=false`.
- **`MT-024` `/analyze` Reference Check**: Reference mounting plate -> `28,994.6903509 mm³`, `78.2856639474 g`.
- **`MT-025` Invalid Hole Boundary**: `100x60x5`, `Ø30` @ `offset=5` -> rejected `422`.
- **`MT-026` Overlapping Explicit Holes**: Overlapping hole centers -> rejected before CAD.

## Group 3 — AutoCAD Plugin Loading & WPF UI (`MT-027`–`MT-032`)

- **`MT-027`** Start AutoCAD 2026 (`acadiso.dwt`, verify `INSUNITS=4`).
- **`MT-028`** Run `NETLOAD` -> select `<EXTRACTED_RC>\plugin\DesignSim.Plugin.dll` (Accept Load Once / Always Load cleanly; do NOT disable `SECURELOAD`).
- **`MT-029`** Run `DESIGNSIM` -> dark WPF PaletteSet opens without exceptions.
- **`MT-030`** Verify live connection status pill (`http://127.0.0.1:8000`, `gemma4:latest`).
- **`MT-031`** Inspect all 11 logical sidebar sections & dark-theme disabled buttons (`#273344`, readable text).
- **`MT-032`** Resize sidebar across `300..600 px` & DPI scaling -> responsive scroll/layout, zero clipping.

## Group 4 — Native CAD Geometry (`MT-033`–`MT-042`)

*(For every solid: `ZOOM E` -> Shaded style -> `Ctrl+1` confirm `3D Solid` -> `MASSPROP` record volume vs $\text{Tol}=\max(0.01\text{ mm}^3, 10^{-5}V)$ -> measure overall dims & holes)*
- **`MT-033`** Rectangular Plate `100x60x5` alu -> `30,000 mm³`, `81 g`.
- **`MT-034`** Mounting Plate `100x60x5, 4xØ8@10` alu -> `28,994.6903509 mm³`, `78.2856639 g`.
- **`MT-035`** Box `100x60x40` alu -> `240,000 mm³`, `648 g`.
- **`MT-036`** Cylinder `R=20, H=50` alu -> `62,831.8530718 mm³`, `169.6460 g`.
- **`MT-037`** L-Bracket `80x50x60x5` alu -> `33,750 mm³`, `91.125 g`.
- **`MT-038`** Circular Flange `OD=100, ID=40, t=10, 4xØ8@PCD75` alu -> `63,962.8264 mm³`, `172.6996 g`.
- **`MT-039`** Verify entity type (`Solid3d` single connected solid, no surface/mesh shells).
- **`MT-040`** Verify default mounting plate hole centers `(10,10), (90,10), (90,50), (10,50)`.
- **`MT-041`** Verify explicit holes `(15,15), (75,10), (40,45), (85,45)` -> `28,994.6904 mm³`.
- **`MT-042`** Verify native `MASSPROP` vs backend `/analyze` across all 6 reference models within tolerance.

## Group 5 — Modification & Safe Regeneration (`MT-043`–`MT-057`)

*(Start each from reference `100x60x5` mounting plate unless noted)*
- **`MT-043`** `"Change thickness to 8 mm."` -> `46,391.5046 mm³`, `125.2571 g`.
- **`MT-044`** `"Increase length by 20 mm."` -> `L=120`, `34,994.6904 mm³`.
- **`MT-045`** `"Increase width by 25%."` -> `W=75`, `36,494.6904 mm³`.
- **`MT-046`** `"Change hole diameter to 10 mm."` -> `28,429.2037 mm³`.
- **`MT-047`** `"Length 120 mm, thickness 8 mm, material steel"` -> `55,991.5046 mm³`, `439.5333 g`.
- **`MT-048`** `"Change material to steel."` -> solid geometry & volume unchanged, `227.6083 g`.
- **`MT-049`** Direct parameter edit `Thickness = 10` -> `57,989.3807 mm³`.
- **`MT-050`–`MT-051`** Invalid mods (`thickness -5 mm`, `hole diameter 100 mm`) -> rejected, original solid & committed rev untouched.
- **`MT-052`** Repeated thickness changes -> strictly `1` design solid, `0` leftover cutter solids.
- **`MT-053`** Create unrelated box nearby -> modify DesignSim solid -> unrelated box untouched.
- **`MT-054`–`MT-055`** `MOVE` & 2D `ROTATE` tracked solid -> modify -> translation & Z-rotation preserved.
- **`MT-056`** Test external non-uniform `SCALE` -> controlled rejection without deleting unrelated entities.
- **`MT-057`** Resize length on explicit-hole design -> explicit `(x,y)` coordinates preserved; out-of-bounds resize rejected.

## Group 6 — Sketch Upload & Clarification (`MT-058`–`MT-066`)

- **`MT-058`** Upload `examples\sketches\synthetic_rect_plate_100x60x5.png` -> `100x60x5` preview & `Solid3d`.
- **`MT-059`** Upload `examples\sketches\synthetic_dimensioned_mounting_plate.png` -> 4-hole plate & `Solid3d`.
- **`MT-060`–`MT-061`** Upload `synthetic_rect_plate_no_thickness.png` -> missing `thickness` -> answer `"5 mm"` -> `100x60x5` solid cleanly without re-upload.
- **`MT-062`** Upload handwritten fixture (`test-data\ai\sketches\synthetic_handwritten_style_plate.png`) -> honest extraction/clarification.
- **`MT-063`** Upload `synthetic_conflicting_dims_sketch.png` -> conflict detected, CAD blocked.
- **`MT-064`–`MT-065`** Corrupted `.png` / unsupported `.txt` file -> clean error banner, no crash.
- **`MT-066`** Multi-round text clarification (`Create a rectangular plate` -> `100` -> `60` -> `5`) -> `30,000 mm³` solid.

## Group 7 — Design History & Revision Restoration (`MT-067`–`MT-078`)

- **`MT-067`–`MT-071`** Execute `R1` (`100x60x5` alu `28,994.6904`) -> `R2` (`t=8` `46,391.5046`) -> `R3` (`L=120` `55,991.5046`) -> `R4` (`steel` `439.5333 g`) -> Restore `R1` as `R5` (`restored_from=R1`, `parent=R4`, `28,994.6904 mm³`, `78.2857 g`, AI skipped).
- **`MT-072`–`MT-073`** Verify `R1..R5` intact, `R5` current, historical `R4` `/report` shows `120 x 60 x 8 steel 439.5333 g`.
- **`MT-074`** Controlled failed restore -> base solid & committed head preserved.
- **`MT-075`** Stop & restart Uvicorn on same DB -> reload `R1..R5` cleanly (`R5` current).
- **`MT-076`–`MT-078`** Save & reopen DWG, verify geometry & independent second design isolation.

## Group 8 — Failure Recovery, Sync & Multi-Drawing (`MT-079`–`MT-092`)

- **`MT-079`–`MT-080`** Stop backend -> error UI responsive -> restart backend -> Reconnect succeeds.
- **`MT-081`–`MT-082`** Stop/restart Ollama -> controlled `503` while history/validate work -> resumes cleanly.
- **`MT-083`** Double-click Generate rapidly -> `IsBusy` / `operation_id` blocks duplicate solid.
- **`MT-084`–`MT-089`** Fault-test native fail, confirmation fail + **Retry Sync** (no CAD regen), lost `/confirm` response idempotency, stale `409`, unknown outcome reconciliation.
- **`MT-090`–`MT-092`** Two open drawings A & B -> separate contexts; switch during pending request; close disposable drawing during pending request -> zero cross-document leakage or crash.

## Group 9 — Database, Benchmarks & Export (`MT-093`–`MT-102`)

- **`MT-093`–`MT-095`** Run `verify_database_integrity()`, online WAL `backup_database()`, and restart verification against backup copy.
- **`MT-096`–`MT-097`** Run `benchmark_day6.py` & `benchmark_backend_day6.py`.
- **`MT-098`–`MT-099`** Measure desktop native AutoCAD generation/regeneration & E2E user-visible timings.
- **`MT-100`–`MT-102`** Export `.dwg`, `.dxf`, verify overwrite prompt/protection, reopen exported files cleanly.

## Group 10 — Final Regression & End-to-End Demo (`MT-103`–`MT-115`)

- **`MT-103`–`MT-109`** Verify Day 1 commands (`DSLINE`, `DSRECTANGLE`, `DSCIRCLE`, `CREATEBOX`, `DSCYLINDER`, `DSEXTRUDE`, `DSBOOLEAN` `29,607.3009 mm³`).
- **`MT-110`–`MT-112`** Confirm final pytest, C# Debug/Release tests, and packaged DLL SHA-256 parity.
- **`MT-113`–`MT-115`** Follow [DAY6_INSTALLATION_GUIDE.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/DAY6_INSTALLATION_GUIDE.md), confirm [DAY6_KNOWN_LIMITATIONS.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/DAY6_KNOWN_LIMITATIONS.md), and execute the complete 18-step live product demonstration cleanly.
