# DesignSim AI — Day 5 Member 4 Manual & Combined System Testing Plan

**Member**: Member 4 — Pushp Tandekar  
**Status**: **DEFERRED TO COMBINED DAY 5 TESTING** (AutoCAD 2026 desktop manual validation intentionally deferred per workflow policy)

---

## 1. Combined End-to-End Verification Matrix (`35` Scenarios)

| ID Range | Scenarios | Execution Status | Notes |
| :--- | :--- | :--- | :--- |
| `MAN-M4-01` .. `06` | Live Uvicorn startup, `/health` with running Ollama + SQLite v2, `/` service info | **Automated HTTP Verified / Full GUI Deferred** | `/health`, `/openapi.json`, and 9 live HTTP tests verified via `127.0.0.1:8015` |
| `MAN-M4-07` .. `14` | Full AutoCAD 2026 generation across all 6 shapes (`rectangular_plate`, `mounting_plate`, `box`, `cylinder`, `l_bracket`, `circular_flange`) + `MASSPROP` `measured_volume_mm3` round-trip to `/confirm` | `DEFERRED TO COMBINED DAY 5 TESTING` | Schema persistence tested automatically; live AutoCAD `MASSPROP` pending GUI session |
| `MAN-M4-15` .. `20` | Interactive AutoCAD edits (`MOVE`/`ROTATE`) → WPF `/modify` → authoritative SQLite update → `/confirm` | `DEFERRED TO COMBINED DAY 5 TESTING` | Backend authoritative state & transform signature covered by unit/HTTP suites |
| `MAN-M4-21` .. `26` | AutoCAD CAD failure rollback (`succeeded=false`), Retry Sync after disconnect, out-of-order `/confirm` conflict UI prompt | `DEFERRED TO COMBINED DAY 5 TESTING` | HTTP 409 & retry paths verified in offline/live integration tests |
| `MAN-M4-27` .. `31` | Historical timeline browsing (`GET /history`), zero-AI revision restoration (`POST .../restore`), JSON & Text report export (`POST /report`) from inside AutoCAD | `DEFERRED TO COMBINED DAY 5 TESTING` | Live C# `MainViewModel` -> Uvicorn test #9 verified API flow |
| `MAN-M4-32` .. `35` | Server restart mid-session, `verify_database_integrity` post-demo check, `backup_database` snapshot creation & restore drill | **Automated Verified / Live Demo Deferred** | Verified on isolated WAL DBs (`BUG-M4-004`, `DB-06`, `DB-07`) |
