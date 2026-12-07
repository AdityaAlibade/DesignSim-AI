# DesignSim AI — Day 4 Member 4 Combined Manual Testing Plan (Pending Combined Execution)

**Owner**: Member 4 — Pushp Tandekar (with Members 1, 2, 3 during Combined Day 4 Integration Testing)  
**Overall Native AutoCAD Status**: `NATIVE AUTOCAD MANUAL VERIFICATION: DEFERRED TO COMBINED DAY 4 TESTING`  
**Automated Backend & Live API Prerequisites**: **PASSED** (`114/114` offline pytest, `20/20` `live_ollama` pytest, `54/54` C# plugin + live HTTP checks, `35/35` C# CAD engine tests).

---

## Combined End-to-End Manual Test Matrix (35 Test Cases)

| Test # | Category | Test Scenario | Execution Status |
| :--- | :--- | :--- | :--- |
| 1 | Environment | Verify `backend/.venv` Python, dependencies, `.env`, and Uvicorn startup from repo root & `backend/` | DEFERRED TO COMBINED DAY 4 TESTING |
| 2 | Database Init | Fresh startup creates `backend/data/designsim.db` at schema version `2` with WAL mode | DEFERRED TO COMBINED DAY 4 TESTING |
| 3 | Migration | Legacy v1 SQLite database upgrades non-destructively to v2 preserving existing records | DEFERRED TO COMBINED DAY 4 TESTING |
| 4 | Health Endpoint | `GET /health` reports both `provider_available` and `database_connected` cleanly | DEFERRED TO COMBINED DAY 4 TESTING |
| 5 | Health Offline AI | Stop Ollama and confirm `/health` reports backend healthy + AI provider unreachable without leaking secrets | DEFERRED TO COMBINED DAY 4 TESTING |
| 6 | Swagger / OpenAPI | Verify `/docs` and `/openapi.json` expose all Day 4 routes cleanly | DEFERRED TO COMBINED DAY 4 TESTING |
| 7 | Text Generation | Generate plate `100x60x5` aluminium from plugin -> verify persisted `validated` Rev 1 | DEFERRED TO COMBINED DAY 4 TESTING |
| 8 | CAD Confirmation | Confirm Rev 1 inside AutoCAD 2026 -> `/confirm` (`succeeded=true`) marks `committed` with `cad_entity_id` | DEFERRED TO COMBINED DAY 4 TESTING |
| 9 | Modification Flow | Modify thickness `5 -> 8 mm` via `/modify` -> creates Rev 2, commits on CAD confirmation | DEFERRED TO COMBINED DAY 4 TESTING |
| 10 | Retry Idempotency | Resubmit same `operation_id` -> backend returns cached revision without duplicate DB row | DEFERRED TO COMBINED DAY 4 TESTING |
| 11 | Material Update | Change material `aluminium -> mild_steel` -> volume stays `46,391.5046 mm^3`, mass updates to `364.1733 g` | DEFERRED TO COMBINED DAY 4 TESTING |
| 12 | Revision Restore | Restore Rev 1 from Rev 3 -> creates new Rev 4 without deleting Rev 1–3 | DEFERRED TO COMBINED DAY 4 TESTING |
| 13 | Failed CAD Recovery | Simulate AutoCAD failure (`/confirm` `succeeded=false`) -> Rev marked `failed`, prior committed revision stays active | DEFERRED TO COMBINED DAY 4 TESTING |
| 14 | Stale Concurrency | Send outdated `expected_revision` -> verify HTTP `409 STALE_DESIGN_REVISION` cleanly surfaced | DEFERRED TO COMBINED DAY 4 TESTING |
| 15 | Restart Persistence | Stop & restart Uvicorn -> `GET /history` & `GET /designs/{id}` retain all designs/revisions | DEFERRED TO COMBINED DAY 4 TESTING |
| 16 | History Search | Filter `GET /history?q=...&model_type=...&status=...` in UI & Swagger | DEFERRED TO COMBINED DAY 4 TESTING |
| 17 | SQLi Probe | Pass SQL injection strings in `/history?q=' OR 1=1--` -> parameterized query returns empty/safe result | DEFERRED TO COMBINED DAY 4 TESTING |
| 18 | Metadata Rename | `PATCH /designs/{id}` updates name/description cleanly without modifying geometry snapshots | DEFERRED TO COMBINED DAY 4 TESTING |
| 19 | Clarification Flow | Underspecified prompt (`plate 100x60`) -> enters `needs_clarification`, resolves via `/clarify` | DEFERRED TO COMBINED DAY 4 TESTING |
| 20 | Multi-Turn Clarify | 3-step clarification preserves prior dimensions across turns and commits on final answer | DEFERRED TO COMBINED DAY 4 TESTING |
| 21 | Sketch Generation | Upload dimensioned sketch via `/generate/image` -> review parameters -> persist & commit CAD | DEFERRED TO COMBINED DAY 4 TESTING |
| 22 | Sketch Clarify | Upload undimensioned sketch -> backend blocks invalid CAD & opens clarification cleanly | DEFERRED TO COMBINED DAY 4 TESTING |
| 23 | Cross-Design Isolation | Maintain Drawing A & Drawing B concurrently -> confirm zero revision cross-contamination | DEFERRED TO COMBINED DAY 4 TESTING |
| 24 | Ownership 404 | Query `/designs/{A}/revisions/{rev_of_B}` -> verify `404 REVISION_NOT_FOUND` | DEFERRED TO COMBINED DAY 4 TESTING |
| 25 | Explicit Hole Plate | Create plate with 4 explicit `(x, y)` holes -> verify precedence warning & valid CAD holes | DEFERRED TO COMBINED DAY 4 TESTING |
| 26 | Invalid Hole Checks | Overlapping holes or out-of-bounds holes -> rejected with HTTP `422 ENGINEERING_VALIDATION_FAILED` | DEFERRED TO COMBINED DAY 4 TESTING |
| 27 | Reference Plate Mass | Verify `100x60x5` aluminium plate = `30,000.0000 mm^3`, `81.0000 g` | DEFERRED TO COMBINED DAY 4 TESTING |
| 28 | Mounting Plate Ref | Verify `100x60x5` + `4x8mm@10mm` = `28,994.6904 mm^3`, `78.2857 g` | DEFERRED TO COMBINED DAY 4 TESTING |
| 29 | Cylinder Ref | Verify `r=20, H=50` aluminium cylinder = `62,831.8531 mm^3`, `169.6460 g` | DEFERRED TO COMBINED DAY 4 TESTING |
| 30 | L-Bracket Ref | Verify `80x50x60x5` aluminium L-bracket = `33,750.0000 mm^3`, `91.1250 g` | DEFERRED TO COMBINED DAY 4 TESTING |
| 31 | Circular Flange Ref | Verify flange `OD=120, ID=40, T=12, 6x10@80 PCD` validates & calculates cleanly | DEFERRED TO COMBINED DAY 4 TESTING |
| 32 | Report Generation | `POST /report` for stored design revision returns HTTP `200` + persisted report ID | DEFERRED TO COMBINED DAY 4 TESTING |
| 33 | Report Retrieval | `GET /reports/{report_id}` returns exact persisted engineering report including limitations & history | DEFERRED TO COMBINED DAY 4 TESTING |
| 34 | Stateless Report | C# Plugin **Export Report** sends stateless `DesignSpecification` -> receives HTTP `200` cleanly | DEFERRED TO COMBINED DAY 4 TESTING |
| 35 | DB Unavailable 503 | Simulate unreadable DB path -> `/history` & `/report` return controlled HTTP `503 DATABASE_UNAVAILABLE` | DEFERRED TO COMBINED DAY 4 TESTING |
