# DesignSim AI — Day 6 Synchronization Recovery & Idempotency Report

**Owner**: Pushp Tandekar (Member 4)  

---

## 1. Transaction Boundary Honesty
AutoCAD `.NET` drawing transactions (`DocumentLock` + `Transaction`) and SQLite ACID transactions (`BEGIN IMMEDIATE`) are **independent systems** (not a single distributed two-phase commit). Consistency across failures is guaranteed through explicit candidate states (`validated`, `committed`, `failed`), optimistic concurrency (`expected_revision`), and durable SHA-256 `idempotency_keys`.

## 2. Verified Failure & Recovery Scenarios (`CONC-01`–`CONC-10`, `test_day5/6`)

| Scenario | Verified Backend Behavior | Evidence |
|---|---|---|
| **Relative modification retry (`+20 mm`)** | Same `operation_id` returns cached response; length becomes `120 mm` (never `140 mm`) | `CONC-01`, `test_day4` |
| **Reused `operation_id` with different payload** | Both persisted (`idempotency_keys`) and unpersisted (`_EPHEMERAL_IDEMPOTENCY` Day 6 fix) return HTTP `409 OPERATION_PAYLOAD_CONFLICT` | `CONC-02`, `CONC-09`, `test_day6` |
| **Lost `/confirm` HTTP response** | Client retries `/confirm` with same `operation_id`; returns `idempotent_replay: true` without advancing revision or duplicating geometry | `CONC-07`, `56/56` C# Plugin tests |
| **CAD failure (`succeeded=false`)** | Candidate marked `failed`, committed base preserved, re-committing failed revision blocked `409`, fresh candidate revision cleanly succeeds | `REV-07`, `REV-08`, `CONC-08` |
| **Stale `expected_revision` / concurrent writers** | `5`-worker & `10`-worker `ThreadPoolExecutor` tests: strictly `1` winner succeeds, remaining writers receive `RevisionConflictError` / `409` | `CONC-04`, `CONC-06` |
| **Pending candidate survives crash/restart** | `validated` candidate persists across process restart without auto-committing until explicit `/confirm` arrives | `CONC-05`, `task-4205` restart test |
| **Authoritative DB state on `/modify`** | Server loads latest committed spec from DB rather than trusting stale client JSON | `REV-03`, `test_bug_m4_001` |
