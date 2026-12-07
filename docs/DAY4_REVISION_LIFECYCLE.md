# DesignSim AI — Day 4 Revision Lifecycle, Concurrency & Restoration Rules

**Author**: Member 4 — Pushp Tandekar  
**Implementation**: [repository.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/db/repository.py), [history.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/api/history.py), [generate.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/api/generate.py)

---

## 1. Revision State Machine

Every `design_revisions` record tracks an explicit `revision_status`:

```mermaid
flowchart LR
    P["pending (AI draft / clarification)"] --> V["validated (passed engineering rules)"]
    V --> C["committed (CAD confirmed succeeded=true)"]
    V --> F["failed (CAD failed succeeded=false)"]
    V --> X["cancelled (abandoned draft)"]
    C --> R["validated (new revision from /modify or /restore)"]
    R --> C
```

- Initial persistence via `/generate/text`, `/modify`, `/history`, or `/restore` (when `cad_confirmed=False`) creates a **`validated`** candidate revision without moving `designs.current_revision_id` until AutoCAD execution is confirmed via `POST /designs/{design_id}/revisions/{revision_id}/confirm` (`succeeded=True`).
- On `succeeded=False`, ONLY the candidate revision transitions to `failed` (with `error_message` saved); `designs.current_revision_id` and `current_revision_number` remain locked on the previous committed revision.

---

## 2. Monotonic Revision Numbering & Immutability

- Each design maintains an independent monotonic `revision_number` sequence (`1, 2, 3, ...`) guarded by `UNIQUE(design_id, revision_number)`.
- Historical snapshots (`specification_json`, `engineering_analysis_json`) are **never mutated**.
- Restoring Revision `1` after committing Revision `2` appends a brand-new Revision `3` (with `restored_from_revision_id = rev1_id`), preserving Revision `2` in full history.

---

## 3. Safe Zero-AI Revision Restoration (`POST /designs/{design_id}/revisions/{revision_id}/restore`)

1. Loads the exact immutable `specification_json` for `(design_id, revision_id)` (`404` if missing or cross-design).
2. Re-validates it deterministically using `validate_design_specification()` (`422` if invalid under current engineering checks).
3. Computes deterministic engineering analysis with zero LLM calls (`provider_name="history_restore"`, `model_name="immutable_snapshot"`).
4. Checks `expected_base_revision` against `current_revision_number` (`409 STALE_DESIGN_REVISION` if stale).
5. Appends the restoration revision as `validated` so Member 1 / Member 2 can regenerate AutoCAD geometry safely and call `/confirm`.

---

## 4. Optimistic Concurrency & Idempotent Retry Handling

- **Optimistic locking**: Passing `expected_revision` (on `/clarify`, `/modify`) or `expected_base_revision` (on `/history`, `/restore`, `/confirm`) validates against the active SQLite revision. Mismatches fail cleanly with HTTP `409 Conflict` (`error_code: "STALE_DESIGN_REVISION"`).
- **Idempotency (`operation_id`)**: Retrying the same request (`generate/text`, `/clarify`, `/modify`, `/restore`, `/confirm`) with the same `(design_id, operation_type, operation_id)` replays the exact stored response from `idempotency_keys` (or returns `idempotent_replay: true` on `/confirm`) without duplicating revision rows.
- **Cross-design isolation**: Foreign keys, scoped SQL `WHERE design_id = ?`, and strict `design_id` ownership checks guarantee Design B never mutates or reads Design A revisions.
