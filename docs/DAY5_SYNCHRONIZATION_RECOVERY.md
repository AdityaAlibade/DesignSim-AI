# DesignSim AI — Day 5 Synchronization, Idempotency & Failure Recovery

**Modules**: [repository.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/db/repository.py), [generate.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/api/generate.py), [database.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/db/database.py)  
**Member**: Member 4 — Pushp Tandekar

---

## 1. Two-Phase Generation & CAD Confirmation Protocol

1. **Phase 1 (Backend Prepare / Validate)**: `/generate/text`, `/clarify`, `/modify`, or `/restore` validates geometry and stores a `'validated'` candidate revision in `design_revisions` without mutating `designs.current_revision_id`.
2. **Phase 2 (CAD Commit / Rollback)**: AutoCAD plugin builds native `Solid3d` geometry and calls `POST /designs/{id}/revisions/{rev_id}/confirm`:
   - `succeeded=true`: transitions revision to `'committed'`, updates `designs.current_revision_id` and `current_revision_number`, and records `cad_entity_id`, `cad_document_key`, and optional `measured_volume_mm3`.
   - `succeeded=false`: transitions revision to `'failed'`, keeps committed head untouched on last good revision, and blocks later re-commits (`409`).

---

## 2. Idempotency & Payload Fingerprint Protection (`BUG-M4-002`)

- `_compute_request_hash()` hashes normalized operation inputs (prompt/answers/instruction + expected revision + specification) with SHA-256 and persists `request_hash` in `idempotency_keys`.
- **Safe Retry**: Identical `operation_id` + matching `request_hash` returns cached HTTP `200` without re-applying relative arithmetic (`+3 mm` stays `+3 mm`).
- **Conflicting Reuse**: Identical `operation_id` + mismatched `request_hash` returns HTTP `409 OPERATION_PAYLOAD_CONFLICT`.

---

## 3. Crash, Timeout & Concurrency Recovery

- **Pending Crash Recovery**: If client/backend crashes after Phase 1 before Phase 2 finishes, a new `DesignRepository` instance after restart reads the committed head cleanly while allowing Member 1's **Retry Sync** to invoke `/confirm` idempotently without rebuilding CAD geometry.
- **Parallel Writer Serialization**: SQLite `BEGIN IMMEDIATE` write transactions serialize concurrent modifications on the same design, awarding commit ownership strictly to the writer matching `expected_base_revision` and returning `409 STALE_DESIGN_REVISION` to losing writers (`CONC-04`: `1` winner, `4` conflicts out of `5` concurrent workers).
