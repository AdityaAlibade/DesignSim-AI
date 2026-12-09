# DesignSim AI — Day 6 Revision Lifecycle Report

**Owner**: Pushp Tandekar (Member 4)  

---

## 1. Immutable State Machine Verified

1. **Candidate Creation (`/history` `cad_confirmed=false`, `/modify`, `/restore`)**: Creates revision `R(N+1)` with `revision_status = "validated"` while keeping `designs.current_revision_id` pointing strictly to the committed head revision.
2. **Atomic Confirmation (`POST /designs/{id}/revisions/{rev_id}/confirm`)**: Executes inside `BEGIN IMMEDIATE`:
   - `succeeded=true` -> marks revision `"committed"`, records `cad_entity_id`, `cad_document_key`, `measured_volume_mm3`, `committed_at`, and updates `designs.current_revision_id` / `current_revision_number`.
   - `succeeded=false` -> marks candidate `"failed"`, stores `error_message`, preserves previous committed revision cleanly.
3. **Immutability & Historical Restoration**:
   - Historical snapshots (`specification_json`, `engineering_analysis_json`, timestamps, lineage) are never edited in place.
   - `POST .../restore` validates historical snapshots deterministically (zero AI calls) and records `restored_from_revision_id`.

## 2. Reference 5-Revision Sequence Verified (`test_day6_full_r1_to_r5_restoration_and_historical_report_accuracy`)

| Revision | Operation | Spec / Material | Analytical Volume (`mm³`) | Estimated Mass (`g`) | Committed Head |
|---|---|---|---:|---:|---|
| **R1** | Initial mounting plate | `100 x 60 x 5`, `4xØ8 @ 10`, `aluminium` | `28,994.690351` | `78.285664` | `R1` |
| **R2** | Absolute thickness edit | `thickness = 8 mm` | `46,391.5045614` | `125.2570623` | `R2` |
| **R3** | Relative length edit (`+20 mm`) | `length = 120 mm` | `55,991.5045614` | `151.1770623` | `R3` |
| **R4** | Material change | `material = steel` | `55,991.5045614` | `439.5333108` | `R4` |
| **R5** | Restore R1 (zero AI) | `100 x 60 x 5`, `aluminium` (`restored_from=R1`) | `28,994.690351` | `78.285664` | `R5` |

*Note: Backend automated tests use simulated native `/confirm` payloads; actual AutoCAD 2026 `Solid3d` execution & `MASSPROP` verification are deferred to Master Combined Manual Testing.*
