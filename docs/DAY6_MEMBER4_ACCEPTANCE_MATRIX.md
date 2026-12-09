# DesignSim AI — Day 6 Member 4 Acceptance Matrix

**Owner**: Pushp Tandekar (Member 4)  

| Feature ID | Feature Name | Priority | Day 5 Baseline | Implementation Status | Automated Test Status | Live HTTP Verification | Database Verification | Cross-Member Status | Deployment Status | Remaining Blocker |
|---|---|---|---|---|---|---|---|---|---|---|
| `M4-F01` | FastAPI Startup & Lifespan DB Init | P0 | PASS | PASS | PASS (`146/146` offline) | PASS (`5.38 s` pkg startup) | PASS | PASS (`DEP-M1-M4-01`) | PASS | None |
| `M4-F02` | Lightweight `/health` & Degraded Detection | P0 | PASS | PASS | PASS (`test_health`, `test_day6`) | PASS (HTTP 200 live) | PASS | PASS (Member 1 `MainViewModel`) | PASS | None |
| `M4-F03` | Frozen REST & Shared JSON v1.0 Contract | P0 | PASS | PASS | PASS (`test_cross_language_contract`) | PASS (`/openapi.json` 3.1.0, `20` schemas) | N/A | PASS (`56/56` C# Plugin tests) | PASS | Native AutoCAD E2E deferred |
| `M4-F04` | Text-to-CAD Backend (`/generate/text`) | P0 | PASS | PASS | PASS (`20/20` `live_ollama`) | PASS (Smoke test live AI) | PASS (Pending rev stored) | PASS (Member 3) | PASS | None |
| `M4-F05` | Sketch-to-CAD Upload (`/generate/image`) | P0 | PASS | PASS | PASS (`test_live_vision_sketches`) | PARTIAL (`400`/`415` HTTP verified) | N/A | PASS (Member 3) | PASS | Desktop UI upload deferred |
| `M4-F06` | Multi-Round Clarification (`/clarify`) | P0 | PASS | PASS | PASS (`test_api`, `test_day5`, `REV-15`) | PASS (`live_ollama`) | PASS | PASS (Member 1/3) | PASS | None |
| `M4-F07` | Contextual Modification (`/modify`) | P0 | PASS | PASS | PASS (`test_day4/5/6`) | PASS (live HTTP pkg test) | PASS (Authoritative load) | PASS (Member 1/3) | PASS | None |
| `M4-F08` | Deterministic Engineering Validation (`/validate`) | P0 | PASS | PASS | PASS (`VAL-01..20`, `146` tests) | PASS (`smoke-test`) | N/A | PASS (Member 2 parity) | PASS | None |
| `M4-F09` | Engineering Volume & Mass Math (`/analyze`) | P0 | PASS | PASS | PASS (`CALC-01..15`, `test_calculations`) | PASS (`CONC=1/5/10` live) | N/A | PASS (Member 2 parity) | PASS | Desktop `MASSPROP` deferred |
| `M4-F10` | SQLite WAL Schema, Foreign Keys & Migrations | P0 | PASS | PASS | PASS (`DB-01..15`, `test_day4/5/6`) | PASS (isolated pkg DB) | PASS (`ok=True`, `0` FK/orphans) | N/A | PASS | None |
| `M4-F11` | Design History, Search & Revisions (`/history`, `/designs/*`) | P0 | PASS | PASS | PASS (`test_day4/5/6`) | PASS (restart `3` revs) | PASS (`LEFT JOIN` verified) | PASS (Member 1) | PASS | None |
| `M4-F12` | Immutable Restoration (`/restore`) | P0 | PASS | PASS | PASS (`R1..R5` seq verified) | PASS (live pkg restore) | PASS | PASS (Member 1/2) | PASS | Native restore deferred |
| `M4-F13` | CAD Confirm & Idempotency Sync (`/confirm`) | P0 | PASS | PASS | PASS (`CONC-01..10`) | PASS (live pkg confirm) | PASS (`idempotency_keys`) | PASS (`56/56` C# sync mocks) | PASS | Native sync retry deferred |
| `M4-F14` | Engineering Reports (`/report`, `/reports/{id}`) | P1 | PASS | PASS | PASS (`R1` vs `R4` historical) | PASS (live pkg report) | PASS | PASS (Member 1) | PASS | None |
| `M4-F15` | Online WAL Backup & Isolated Restore | P0 | PASS | PASS | PASS (`test_bug_m4_004`) | PASS (`backup_database` on pkg DB) | PASS (`ok=True`) | N/A | PASS | None |
| `M4-F16` | Performance Targets & Optimizations | P1 | PARTIAL | PASS | PASS (`100/100` benchmark `PERF-01..10`) | PASS (`CONC=1/5/10` ok) | PASS (`EXPLAIN QUERY PLAN` indexes) | N/A | PASS | None |
| `M4-F17` | Deployment Scripts, Clean Package & Manifest | P0 | MISSING | PASS | PASS (`smoke-test-backend.ps1`) | PASS (`5.38 s` pkg startup) | PASS | PASS (`dist/DesignSimAI/`) | PASS | None |
| `M4-F18` | User-Driven AutoCAD 2026 Combined Tests (`MT-M4-01..55`) | P0 | DEFERRED | PASS | N/A | N/A | N/A | **DEFERRED TO MASTER TESTING** | PASS | Requires native AutoCAD 2026 session |
