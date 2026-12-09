# DesignSim AI — Day 5 Member 4 Error Resolution & Edge-Case Hardening

**Member**: Member 4 — Pushp Tandekar  
**Verification Evidence**: `126 passed, 20 deselected` (`pytest`), `60/60` Backend Benchmark, `58/58` C# Plugin + Live HTTP checks.

---

## 1. Error Codes & Recovery Contracts

| Error Code | HTTP Status | Trigger Condition | Safe Client Behavior (Member 1 / CAD) |
| :--- | :---: | :--- | :--- |
| `REQUEST_VALIDATION_ERROR` | `422` | Malformed JSON or Pydantic type violation | Display field error; do not call CAD |
| `ENGINEERING_VALIDATION_FAILED` | `422` | Physical rule, alias contradiction, bounds, or hole clearance violation | Reject change; preserve committed CAD entity & UI state |
| `INVALID_CLARIFICATION_ANSWERS` | `400` | `/clarify` submitted with blank/empty answers | Keep clarification prompt active |
| `STALE_DESIGN_REVISION` | `409` | Concurrent edit mismatch (`expected_revision != current_revision_number`), out-of-order confirm, or recommitting a `'failed'` revision | Prompt `/designs/{id}` refresh without overwriting active CAD solid |
| `OPERATION_PAYLOAD_CONFLICT` | `409` | Same `operation_id` reused with different SHA-256 request payload | Reject conflicting retry cleanly with new `operation_id` guidance |
| `DESIGN_NOT_FOUND` / `REVISION_NOT_FOUND` / `REPORT_NOT_FOUND` | `404` | Unknown resource ID or cross-design revision probe (`rev_b` requested under `des-A`) | Inform user; cross-design leakage blocked |
| `AI_PROVIDER_UNAVAILABLE` / `AI_PROVIDER_TIMEOUT` | `503` / `504` | AI backend offline or exceeded timeout | Engineering `/validate`, `/analyze`, SQLite `/history`, `/restore`, `/report` stay operational |

---

## 2. Subtle Runtime Fixes Resolved During Stabilization

1. **Legacy v1 SQLite Migration Ordering**: Added non-destructive `ALTER TABLE` guards for `parent_revision_id`, `restored_from_revision_id`, `revision_status`, and `committed_at` inside `_apply_v2_migration` prior to creating `idx_revisions_design_status` (resolved `DB-09 OperationalError`).
2. **Authoritative `/modify` Input Protection**: Prevented client-supplied stale specs from drifting away from committed SQLite reality by overriding `authoritative_spec` from `persisted["current_revision"]["specification"]` whenever `current_revision_id` matches.
3. **Out-of-Order Commit Ordering (`BUG-M4-001`)**: Moved chronological revision check (`target_rev_num < current_committed_num`) ahead of already-committed replay shortcut so historical revisions cannot bypass optimistic ordering via generic `confirm(R1)` calls.
