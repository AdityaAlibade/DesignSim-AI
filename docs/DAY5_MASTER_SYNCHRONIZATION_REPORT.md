# DesignSim AI — Day 5 Master Synchronization & Failure Recovery Report

**Verified Failure & Recovery Matrix (Automated + Cross-Member)**:

| Interruption / Conflict Scenario | Mechanisms & Modules Involved | Observed Verified Behavior | Remaining Boundary |
| :--- | :--- | :--- | :--- |
| **Identical Retry (`operation_id`)** | `idempotency_keys` + `_compute_request_hash()` | Returns cached `200`; relative delta (`+3 mm`) applied strictly once | None |
| **Conflicting Payload with Reused `operation_id`** | SHA-256 `request_hash` (`BUG-M4-002`) | Returns HTTP `409 OPERATION_PAYLOAD_CONFLICT` cleanly | None |
| **Parallel Optimistic Lock Race (`expected_revision=1`)** | SQLite `BEGIN IMMEDIATE` (`CONC-04`) | Strictly `1` writer succeeds; losing concurrent writers get `409 STALE_DESIGN_REVISION` | None |
| **CAD Success + `/confirm` Failure / Retry Sync** | `PendingSync*` + `RetryBackendSyncAsync()` (`BUG-M1-001`) | `cad.CallCount` stays `1`; Retry Sync commits SQLite cleanly via `confirm-{revId}` without regenerating CAD | Cross-restart client-side UI retry uses Section 9 Saved History if AutoCAD closed |
| **Lost Confirmation HTTP Response** | `/confirm` idempotent replay | Re-sending `/confirm` with same `operation_id` returns `idempotent_replay: true` (`200`) with zero duplicate rows | None |
| **Pending Candidate Crash Before Confirm** | Crash / fresh `DesignRepository` restart (`CONC-05`) | Committed head stays intact on prior revision; pending candidate recovers cleanly once confirmed | AutoCAD & SQLite use separate transactions (two-phase sync protocol) |
| **CAD Generation Failure** | `/confirm (succeeded=false)` + `TransactionHelper.Abort()` | Original CAD `Solid3d` & prior SQLite head preserved; `'failed'` candidate blocked from later recommit (`409`) | Native rollback pending AutoCAD session |
