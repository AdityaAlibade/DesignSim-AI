# DesignSim AI — Day 6 Member 4 Manual Verification Guide (`MT-M4-01`–`MT-M4-55`)

**Owner**: Pushp Tandekar (Member 4)  
**Execution Status**: **ALL 55 CASES DEFERRED TO DAY 6 MASTER COMBINED MANUAL TESTING** *(Automated offline/live backend, DB, recovery, and packaged startup verification ran cleanly; full desktop AutoCAD 2026 E2E combined tests execute after all four members finish Day 6).*

---

## Pre-Test Setup
1. Start Ollama (`ollama list` confirms `gemma4:latest`).
2. Start packaged backend from `dist\DesignSimAI\scripts\start-backend.ps1` (or `scripts\start-backend.ps1`).
3. Verify `.\scripts\smoke-test-backend.ps1 -BaseUrl http://127.0.0.1:8000` passes cleanly.
4. Launch **AutoCAD 2026** (`acadiso.dwt`, `INSUNITS=4`), `NETLOAD` `dist\DesignSimAI\plugin\DesignSim.Plugin.dll`, open `DESIGNSIM`.

---

## 55 Deferred Combined Manual Test Cases

| Test ID | Objective | Input / Steps | Expected Output & DB/CAD State | PASS Criteria | Status |
|---|---|---|---|---|---|
| `MT-M4-01` | Verify backend env | Check Python 3.14 `.venv` + `pip check` | Clean imports & zero broken deps | `pip check` exits `0` | **DEFERRED** |
| `MT-M4-02` | Verify backend startup | Run `scripts\start-backend.ps1` | Uvicorn binds `127.0.0.1:8000`, schema `v2` | No startup tracebacks | **DEFERRED** |
| `MT-M4-03` | Verify `/health` | `GET http://127.0.0.1:8000/health` | `healthy`, `database_connected=true`, `gemma4:latest` | JSON flags accurate | **DEFERRED** |
| `MT-M4-04` | Verify Swagger/OpenAPI | Open `/docs` & `/openapi.json` | OpenAPI `3.1.0`, all 18 routes present | Swagger UI interactive | **DEFERRED** |
| `MT-M4-05` | Verify DB path | Inspect active SQLite DB path | Configured DB initialized in WAL mode | User data intact | **DEFERRED** |
| `MT-M4-06` | Verify AI provider | Confirm `ai_provider=ollama` in `/health` | `provider_ready=true`, zero API secrets exposed | Active model `gemma4:latest` | **DEFERRED** |
| `MT-M4-07` | Reference rectangular plate | Generate `100 x 60 x 5` aluminium plate | `30,000 mm³`, `81 g`, AutoCAD `Solid3d` matches | Exact dimensions & volume | **DEFERRED** |
| `MT-M4-08` | Reference mounting plate | Generate `100 x 60 x 5`, `4xØ8 @ 10 mm`, aluminium | `28,994.6904 mm³`, `78.2857 g`, 4 corner holes | Native `MASSPROP` within `0.01 mm³` | **DEFERRED** |
| `MT-M4-09` | Reference box | Generate `100 x 60 x 40 mm` box | `240,000 mm³`, `648 g` (`aluminium`) | Height distinct from thickness | **DEFERRED** |
| `MT-M4-10` | Reference cylinder | Generate `radius 20 mm, height 50 mm` cylinder | `62,831.8531 mm³`, `169.6460 g` (`aluminium`) | Solid cylinder exact | **DEFERRED** |
| `MT-M4-11` | Reference L-bracket | Generate `80 x 50 x 60 x 5 mm` L-bracket | `33,750 mm³`, `91.125 g` (`aluminium`) | Single connected `Solid3d` | **DEFERRED** |
| `MT-M4-12` | Circular flange | Generate `OD=100, ID=40, t=10, 4x8@75` | `63,962.8264 mm³`, `172.6996 g` (`aluminium`) | 4 bolt holes clear bore & rim | **DEFERRED** |
| `MT-M4-13` | Centimetre conversion | `"Create rectangular plate 10 cm x 6 cm x 0.5 cm"` | Normalized `100 x 60 x 5 mm` | Canonical `units="mm"` | **DEFERRED** |
| `MT-M4-14` | Inch conversion | `"Create cylinder diameter 2 in, height 4 in"` | `D=50.8 mm, H=101.6 mm` | Exact `25.4x` scaling | **DEFERRED** |
| `MT-M4-15` | Negative thickness rejection | `"Set thickness to -5 mm"` or `POST /analyze` `-5` | HTTP `422` (`ENGINEERING_VALIDATION_FAILED`), CAD blocked | No invalid solid created | **DEFERRED** |
| `MT-M4-16` | Hole boundary rejection | `mounting_plate` `hole_diameter=30, edge_offset=5` | HTTP `422`, boundary violation reported | No invalid solid created | **DEFERRED** |
| `MT-M4-17` | Overlapping hole rejection | Explicit holes `(20,20),(25,20)` `D=8` | HTTP `422`, hole overlap error reported | No invalid solid created | **DEFERRED** |
| `MT-M4-18` | Unsupported geometry rejection | `"Complete automobile engine assembly"` | `status="unsupported"`, zero fallback box | Clean UI notice | **DEFERRED** |
| `MT-M4-19` | Unknown material handling | Generate plate with `"material": "unspecified"` or `"unobtanium"` | Volume `30,000 mm³`, `estimated_mass_grams=null`, warning | Density never invented | **DEFERRED** |
| `MT-M4-20` | Volume calculation precision | Run `POST /analyze` across all 6 core shapes | Matches analytical formulas within `1e-4 mm³` | Zero AI dependency | **DEFERRED** |
| `MT-M4-21` | Mass calculation precision | Verify `aluminium/steel/copper/brass/titanium/abs` | `vol * rho / 1e6 g`, `/1e9 kg` | No `1000x` error | **DEFERRED** |
| `MT-M4-22` | Theoretical vs Native volume | Compare `/analyze` net volume vs AutoCAD `MASSPROP` | Delta `<= max(0.01 mm³, 0.001% * expected)` | Tolerance satisfied | **DEFERRED** |
| `MT-M4-23` | Sketch upload API | Upload `synthetic_rect_plate_100x60x5.png` via UI | `rectangular_plate`, `ready`, `100x60x5` | Valid CAD generated | **DEFERRED** |
| `MT-M4-24` | Missing sketch dimension | Upload `synthetic_rect_plate_no_thickness.png` | `needs_clarification`, `missing=["thickness"]` | Zero CAD generated | **DEFERRED** |
| `MT-M4-25` | Multi-round clarification | `"Create a rectangular plate"` -> `100` -> `60` -> `5` | Context accumulates cleanly -> `ready` | `30,000 mm³` solid | **DEFERRED** |
| `MT-M4-26` | Absolute modification | On R1 mounting plate: `"Change thickness to 8 mm."` | `thickness=8`, vol `46,391.5046 mm³`, mass `125.2571 g` | Other fields unchanged | **DEFERRED** |
| `MT-M4-27` | Relative modification | On R1 base: `"Increase length by 20 mm."` | `length=120`, vol `34,994.6904 mm³` | Exact arithmetic | **DEFERRED** |
| `MT-M4-28` | Percentage modification | On R1 base: `"Increase width by 25%."` | `width=75`, vol `36,494.6904 mm³` | Never adds `25 mm` | **DEFERRED** |
| `MT-M4-29` | Multi-param modification | `"Length 120 mm, thickness 8 mm, material steel"` | `55,991.5046 mm³`, `439.5333 g`, atomic valid | All 3 updated cleanly | **DEFERRED** |
| `MT-M4-30` | Material-only modification | `"Change material from aluminium to steel."` | Volume unchanged, mass `~2.91x`, rev updated | Geometry intact | **DEFERRED** |
| `MT-M4-31` | Invalid mod preservation | `"Change thickness to -5 mm"` or `"hole dia 100 mm"` | HTTP `422` error; committed AutoCAD solid untouched | Zero DB/CAD mutation | **DEFERRED** |
| `MT-M4-32` | Create R1 mounting plate | Generate & confirm R1 (`100x60x5` aluminium) | DB `current_revision_number=1`, `committed` | `28,994.6904 mm³` | **DEFERRED** |
| `MT-M4-33` | Create R2 thickness mod | Modify thickness `5 -> 8 mm` & confirm R2 | DB `current_revision_number=2` | `46,391.5046 mm³` | **DEFERRED** |
| `MT-M4-34` | Create R3 length mod | Modify length `+20 mm` & confirm R3 (`120x60x8`) | DB `current_revision_number=3` | `55,991.5046 mm³` | **DEFERRED** |
| `MT-M4-35` | Create R4 material mod | Change material `aluminium -> steel` & confirm R4 | DB `current_revision_number=4` | `439.5333 g` | **DEFERRED** |
| `MT-M4-36` | Restore R1 as R5 | Select R1 in Section 9 History -> Restore -> Confirm | New revision `R5` (`restored_from=R1`), solid reverts | `78.2857 g`, AI skipped | **DEFERRED** |
| `MT-M4-37` | Historical revisions intact | Inspect `/designs/{id}/revisions` after R5 | All 5 revisions (`R1..R5`) retrievable read-only | Zero history loss | **DEFERRED** |
| `MT-M4-38` | Historical engineering report | Request `/report` for R1 (`t=5`) and R4 (`steel, t=8`) | Exact snapshots (`28,994.69` vs `55,991.50 mm³`) | Snapshot never overwritten | **DEFERRED** |
| `MT-M4-39` | Backend restart persistence | Restart uvicorn on same DB -> query `/designs/{id}` | Designs & `R1..R5` intact, `current_rev=5` | Survives process restart | **DEFERRED** |
| `MT-M4-40` | Drawing reopen behavior | Reopen saved DWG & load history context in UI | Persisted entity handle / history matches doc | Document isolation safe | **DEFERRED** |
| `MT-M4-41` | Native failure recovery | Simulate CAD Boolean failure -> `/confirm succeeded=false` | R5/previous committed head preserved; candidate=`failed` | Re-commit blocked `409` | **DEFERRED** |
| `MT-M4-42` | Confirmation failure recovery | CAD succeeds -> `/confirm` network fail -> click Retry Sync | Same `operation_id` commits once without regenerating CAD | `Sync Pending` clears | **DEFERRED** |
| `MT-M4-43` | Lost confirm response recovery | Backend commits rev, client drops response -> retry `/confirm` | Returns `idempotent_replay=true`, zero duplicate rev | Safe idempotency | **DEFERRED** |
| `MT-M4-44` | Duplicate confirm prevention | Send repeat `POST /confirm` with identical payload | Returns cached response; rev number unchanged | Zero duplicate commit | **DEFERRED** |
| `MT-M4-45` | Stale revision rejection | Submit `/modify` with `expected_revision` behind head | HTTP `409 STALE_DESIGN_REVISION`, solid untouched | Safe user prompt to reload | **DEFERRED** |
| `MT-M4-46` | Unknown pending reconciliation | Kill plugin before `/confirm`, inspect DB & UI | Candidate stays `validated`/`pending`, head unchanged | Safe manual reconcile | **DEFERRED** |
| `MT-M4-47` | Cross-design isolation | Switch between Drawing A (`des-A`) and Drawing B (`des-B`) | Zero spec or revision leakage between designs | `404` on cross-rev fetch | **DEFERRED** |
| `MT-M4-48` | AI offline behavior | Stop Ollama -> verify `/validate`, `/analyze`, `/history`, `/restore` | AI endpoints return `503`; deterministic & restore work | Graceful degradation | **DEFERRED** |
| `MT-M4-49` | Backend reconnect recovery | Stop backend -> UI shows offline -> start backend -> retry | Sidebar reconnects cleanly via `/health` without CAD restart | Button re-enabled | **DEFERRED** |
| `MT-M4-50` | Live DB integrity check | Run `verify_database_integrity()` on active DB | `ok: True`, `0` FK violations, `0` orphans | Clean schema `v2` | **DEFERRED** |
| `MT-M4-51` | Online WAL DB backup | Run `backup_database(dst, src)` during active usage | Consistent readable backup file created cleanly | Source DB untouched | **DEFERRED** |
| `MT-M4-52` | Isolated backup restore | Start backend against restored backup copy | Designs, revisions & reports intact; integrity `ok=True` | Full recoverability | **DEFERRED** |
| `MT-M4-53` | Run backend benchmark runner | Execute `benchmark_backend_day6.py` | `100 / 100` pass within warm local P95 budgets | Reproducible metrics | **DEFERRED** |
| `MT-M4-54` | Run release smoke test | Run `dist\DesignSimAI\scripts\smoke-test-backend.ps1` | All 7 live checks PASS | Clean deployment ready | **DEFERRED** |
| `MT-M4-55` | Complete deployed workflow | Fresh install from `dist\DesignSimAI` -> full AutoCAD E2E demo | Text -> Sketch -> Clarify -> Modify -> Confirm -> Restore -> Report | Zero P0/P1 defects | **DEFERRED** |
