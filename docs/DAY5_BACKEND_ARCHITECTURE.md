# DesignSim AI — Day 5 Backend Architecture & Design Defense

**Member**: Member 4 — Pushp Tandekar (Backend & Engineering Developer)  
**Stage**: Day 5 Feature Freeze & Product Stabilization  
**Runtime Stack**: Python 3.14, FastAPI, Uvicorn, Pydantic, SQLite (WAL mode), HTTPX, Pytest

---

## 1. System Architecture & Cross-Member Boundaries

DesignSim AI separates UI presentation, native CAD kernel execution, multimodal AI interpretation, and authoritative engineering persistence into four decoupled modules communicating over frozen JSON/HTTP contracts:

```
+------------------------------------+       HTTP/JSON (Frozen Day 5 Contracts)       +----------------------------------------+
| Member 1: AutoCAD WPF Plugin       | <===========================================> | Member 4: FastAPI Backend               |
| (DesignSim.Plugin)                 |   X-Request-Id, X-Design-Id, X-Revision-Id     | (backend/app/main.py)                  |
|                                    |                                               |  |- API Layer (health, generate,        |
|  |- Member 2: CAD Engine           |   POST /history, /modify, /restore, /confirm  |  |  validate, analyze, history, report)  |
|     (Solid3d, Boolean, XData,      |   CAD confirmation + measured_volume_mm3      |  |- Engineering Layer (0% AI)          |
|      MASSPROP, Wblock Export)      | --------------------------------------------> |  |  unit_converter, materials,          |
+------------------------------------+                                               |  |  validator, calculations             |
                                                                                     |  |- DB Layer (SQLite WAL + Online Bak) |
                                                                                     |  |- Member 3: AI & CV Pipeline         |
                                                                                     |     (Text, Vision, Clarification, Mod) |
                                                                                     +----------------------------------------+
```

---

## 2. Mentor Defense Q&A (Backend & Engineering)

1. **Why is SQLite the single source of truth instead of the AutoCAD drawing or client payload?**  
   AutoCAD entities can be undone, deleted, or modified interactively in memory, and client UI state can go stale across retries. SQLite holds immutable JSON snapshots per revision in `design_revisions`, and `designs.current_revision_id` / `current_revision_number` advance strictly upon `/confirm` success.
2. **How did Day 5 harden authoritative state during `/modify`?**  
   In `backend/app/api/generate.py`, when `design_id` resolves to a committed design record, `/modify` loads `persisted["current_revision"]["specification"]` from SQLite before calling `ModificationService`, ignoring stale geometry dimensions sent in `request.specification`.
3. **Why are engineering validation and calculations strictly deterministic with zero LLM usage?**  
   LLMs excel at extracting intent from noisy natural language and sketches, not guaranteeing physical consistency or exact solid volume/mass arithmetic. Keeping `validator.py`, `unit_converter.py`, `materials.py`, and `calculations.py` 100% mathematical prevents fabricated dimensions or hallucinated mass values.
4. **How are unit conversions protected from double conversion?**  
   `normalize_specification_to_mm()` checks `specification.units == "mm"` and returns early without rescaling when already canonical, converting linear parameters (`length`, `width`, `thickness`, `height`, `radius`, `diameter`, `hole_diameter`, `edge_offset`, `outer_diameter`, `inner_diameter`, `bore_diameter`, `bolt_hole_diameter`, `bolt_circle_diameter`, `hole_positions`) in one pass and updating `units = "mm"`.
5. **What prevents conflicting parameter aliases from silently shadowing each other?**  
   Day 5 extended `_check_alias_conflict()` in `validator.py` across `rectangular_plate`, `mounting_plate` (`thickness` vs `height`), `cylinder` (`height` vs `thickness`, plus `diameter != 2*radius`), and `circular_flange` (`outer_diameter` vs `diameter`, `inner_diameter` vs `bore_diameter`, `thickness` vs `height`, `bolt_hole_count` vs `hole_count`, `bolt_hole_diameter` vs `hole_diameter`), as well as blocking `hole_count=0` combined with non-empty `hole_positions`.
6. **How does the backend guarantee idempotency across network retries?**  
   `operation_id` requests compute a canonical SHA-256 `request_hash` stored in `idempotency_keys`. Exact retries return the cached HTTP 200 payload without re-executing relative edits (e.g., `+3 mm` applied once), whereas reusing an `operation_id` with a different payload raises HTTP `409 OPERATION_PAYLOAD_CONFLICT` (`BUG-M4-002`).
7. **How are concurrent edits on the same design serialized?**  
   Mutating repository methods (`create_or_append_design`, `confirm_revision`, `update_design_metadata`) acquire SQLite write locks immediately via `BEGIN IMMEDIATE` and validate `expected_base_revision` / `expected_revision` inside the write lock, returning HTTP `409 STALE_DESIGN_REVISION` to losing concurrent writers.
8. **What stops out-of-order CAD confirmation from corrupting active state?**  
   `confirm_revision()` in `repository.py` rejects committing any `'failed'` revision (409) and checks `target_rev_num < current_committed_num` before the idempotent replay path so older revisions (e.g., R1) cannot overwrite newer committed revisions (e.g., R2) unless carrying an exact replay `operation_id` (`BUG-M4-001`).
9. **How does non-destructive revision restoration work without AI calls?**  
   `POST /designs/{design_id}/revisions/{revision_id}/restore` loads the frozen `specification_json` snapshot, re-validates it with `validate_design_specification()`, creates a new `'validated'` revision linked via `restored_from_revision_id`, keeps `current_revision_id` on the prior head until CAD execution confirms, and leaves all intermediate revisions intact.
10. **What happens if CAD execution fails or crashes mid-operation?**  
    Failed generation triggers `POST .../confirm` with `succeeded=false`, recording `'failed'` and `error_message` on the candidate revision while leaving `designs.current_revision_id` unchanged on the last valid revision. Pending revisions created before a crash remain recoverable after backend restart via idempotent `/confirm`.
11. **How are SQLite database schema upgrades kept non-destructive?**  
    `initialize_database()` inspects live columns via `PRAGMA table_info(...)`, runs missing `ALTER TABLE ADD COLUMN` statements (`measured_volume_mm3`, `request_hash`, legacy v1 columns) before creating indexes (`idx_revisions_design_status`), and preserves `CURRENT_SCHEMA_VERSION = 2` with zero table drops.
12. **How are SQLite corruption detection and hot WAL backups supported?**  
    `verify_database_integrity()` executes `PRAGMA integrity_check`, `PRAGMA foreign_key_check`, and orphan `current_revision_id` checks; `backup_database()` uses SQLite's online `Connection.backup()` API so active WAL databases snapshot safely without copying partial `-wal` frames (`BUG-M4-004`).
13. **How do engineering reports preserve historical fidelity?**  
    `POST /report` binds to an explicit `revision_id` (or the current head) and computes/persists `engineering_reports` against that exact revision snapshot, explicitly listing analytical assumptions and boundaries (no FEA, nominal handbook densities).
14. **How is operational telemetry traced without exposing secrets?**  
    HTTP middleware in `main.py` attaches `X-Request-Id` and logs method/path/status/latency while returning sanitized `ErrorResponse` JSON objects (`REQUEST_VALIDATION_ERROR`, `ENGINEERING_VALIDATION_FAILED`, `OPERATION_PAYLOAD_CONFLICT`, `STALE_DESIGN_REVISION`) with zero API keys or raw tracebacks exposed.
15. **How does `/health` isolate SQLite availability from AI provider downtime?**  
    `/health` probes Ollama with a bounded timeout (~0.75s) and executes `check_database_health()` independently so engineering validation, calculation, and SQLite history/restoration remain healthy even when AI providers are offline.
16. **How are C# plugin and Python contracts verified continuously?**  
    Shared schemas (`DesignSpecification`, `ErrorResponse`, `AnalysisResponse`, revision headers, `measured_volume_mm3`) are tested both by offline Python contract suites (`test_cross_language_contract.py`) and live HTTP integration runs (`DesignSim.Plugin.Tests --live-backend`).
