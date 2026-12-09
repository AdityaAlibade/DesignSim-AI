# DesignSim AI — Day 5 Master Acceptance Matrix

**Allowed Statuses**: `PASS` | `FAIL` | `PARTIAL` | `BLOCKED` | `NOT CONFIGURED` | `NOT MEASURED` | `NOT APPLICABLE` | `DEFERRED`  
*(No `PARTIAL` or `DEFERRED` item is counted as `PASS`.)*

---

| ID | Feature | Member | Prio | Impl. | Unit Tests | Integration | Live Backend | Live AI | Native AutoCAD | Database | Perf | Blocker / Gap | Final Status |
| :--- | :--- | :---: | :---: | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| `F-01` | AutoCAD `NETLOAD`, `DESIGNSIM` & `PaletteSet` | M1 | P0 | `PASS` | `PARTIAL` | `PASS` | `NOT APPLICABLE` | `NOT APPLICABLE` | `DEFERRED` | `NOT APPLICABLE` | `NOT MEASURED` | Combined AutoCAD host | `DEFERRED` |
| `F-02` | WPF 11-Section Sidebar, Busy Locks & UI Recovery | M1 | P0 | `PASS` | `PASS` | `PASS` | `PASS` | `PASS` | `DEFERRED` | `NOT APPLICABLE` | `PARTIAL` | Live desktop UI visual check | `DEFERRED` |
| `F-03` | Multi-Drawing Context Isolation & Cancel Guard | M1 | P0 | `PASS` | `PASS` | `PASS` | `PASS` | `NOT APPLICABLE` | `DEFERRED` | `PASS` | `PASS` | Multi-tab AutoCAD check | `DEFERRED` |
| `F-04` | Text-to-CAD (6 Frozen Shapes & Structured JSON) | M3/M4 | P0 | `PASS` | `PASS` | `PASS` | `PASS` | `PASS` (`15/15`) | `DEFERRED` | `PASS` | `PASS` | Native CAD step deferred | `PASS` (Backend/AI) / `DEFERRED` (CAD) |
| `F-05` | Sketch-to-CAD (OpenCV + Vision `gemma4:latest`) | M3/M1 | P0 | `PASS` | `PASS` | `PASS` | `PASS` | `PARTIAL` (`8/12` digital, `V07` `1/29`) | `DEFERRED` | `NOT APPLICABLE` | `PASS` | VLM OCR ceiling on dense bitmaps | `PARTIAL` |
| `F-06` | Missing Parameter Detection & Multi-Round Clarification | M3/M1 | P0 | `PASS` | `PASS` | `PASS` | `PASS` | `PASS` (`5/5`) | `DEFERRED` | `PASS` | `PASS` | Live AutoCAD clarify check | `PASS` (AI/API) / `DEFERRED` (CAD) |
| `F-07` | Contextual NL Modification & Direct Param Edit | M3/M1/M4 | P0 | `PASS` | `PASS` | `PASS` | `PASS` | `PASS` (`15/15`) | `DEFERRED` | `PASS` | `PASS` | Native CAD step deferred | `PASS` (AI/API) / `DEFERRED` (CAD) |
| `F-08` | Rectangular Plate (`100x60x5`, `135x75x7`) | M2 | P0 | `PASS` | `PASS` | `PASS` | `PASS` | `PASS` | `DEFERRED` | `PASS` | `NOT MEASURED` | Native AutoCAD `MASSPROP` | `DEFERRED` |
| `F-09` | Mounting Plate & Boolean Through-Holes (`4-corner`) | M2 | P0 | `PASS` | `PASS` | `PASS` | `PASS` | `PASS` | `DEFERRED` | `PASS` | `NOT MEASURED` | Native AutoCAD Boolean check | `DEFERRED` |
| `F-10` | Flexible Explicit Hole Positions (`(x,y)`) | M2/M1/M4 | P1 | `PASS` | `PASS` | `PASS` | `PASS` | `PASS` | `DEFERRED` | `PASS` | `NOT MEASURED` | Native AutoCAD Boolean check | `DEFERRED` |
| `F-11` | Solid Box, Cylinder & L-Bracket | M2 | P0 | `PASS` | `PASS` | `PASS` | `PASS` | `PASS` | `DEFERRED` | `PASS` | `NOT MEASURED` | Native AutoCAD `MASSPROP` | `DEFERRED` |
| `F-12` | Circular Flange (Bolt Circle PCD + Bore) | M2 | P1 | `PASS` | `PASS` | `PASS` | `PASS` | `PASS` | `DEFERRED` | `PASS` | `NOT MEASURED` | Native AutoCAD Boolean check | `DEFERRED` |
| `F-13` | Safe Regeneration, Placement & Transaction Rollback | M2 | P0 | `PASS` | `PASS` | `PASS` | `PASS` | `NOT APPLICABLE` | `DEFERRED` | `PASS` | `NOT MEASURED` | Live AutoCAD `MOVE`/`ROTATE` | `DEFERRED` |
| `F-14` | Native `.dwg`/`.dxf` Wblock & Report Export | M2/M1/M4 | P1 | `PASS` | `PASS` | `PASS` | `PASS` | `NOT APPLICABLE` | `DEFERRED` | `PASS` | `PASS` | Native `.dwg`/`.dxf` reopen | `DEFERRED` |
| `F-15` | Deterministic Engineering Validation & Units (`mm/cm/m/in`) | M4/M2 | P0 | `PASS` | `PASS` (`15/15`) | `PASS` | `PASS` | `NOT APPLICABLE` | `DEFERRED` | `PASS` | `PASS` | None (Automated) | `PASS` |
| `F-16` | Deterministic Engineering Volume & Mass Analysis | M4 | P0 | `PASS` | `PASS` (`10/10`) | `PASS` | `PASS` | `NOT APPLICABLE` | `DEFERRED` | `PASS` | `PASS` | Native `MASSPROP` compare | `PASS` (Math) / `DEFERRED` (`MASSPROP`) |
| `F-17` | SQLite WAL Persistence, Integrity Check & Online Backup | M4 | P0 | `PASS` | `PASS` (`10/10`) | `PASS` | `PASS` | `NOT APPLICABLE` | `NOT APPLICABLE` | `PASS` | `PASS` | None | `PASS` |
| `F-18` | Immutable Revisions, History UI & Zero-AI Restore | M4/M1 | P0 | `PASS` | `PASS` (`10/10`) | `PASS` | `PASS` | `NOT APPLICABLE` | `DEFERRED` | `PASS` | `PASS` | Live AutoCAD restore check | `PASS` (Backend/UI) / `DEFERRED` (CAD) |
| `F-19` | Idempotency (`request_hash`), `409` Guard & Sync Recovery | M4/M1 | P0 | `PASS` | `PASS` (`5/5`) | `PASS` | `PASS` | `NOT APPLICABLE` | `DEFERRED` | `PASS` | `PASS` | Native retry sync check | `PASS` (Automated) / `DEFERRED` (CAD) |
| `F-20` | Gemini API Provider | M3 | P2 | `PASS` | `PASS` (Mock) | `PASS` (Mock) | `NOT CONFIGURED` | `NOT CONFIGURED` | `NOT APPLICABLE` | `NOT APPLICABLE` | `NOT MEASURED` | No API key configured | `NOT CONFIGURED` |
