# DesignSim AI — Day 5 Revision Lifecycle & Non-Destructive Restoration

**Modules**: [repository.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/db/repository.py), [history.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/api/history.py)  
**Member**: Member 4 — Pushp Tandekar

---

## 1. Revision State Machine

```
[Initial / Modify / Clarify] ---> revision_status = 'validated' (or 'pending')
                                      |
                                      |---> AutoCAD succeeds -> POST /confirm (succeeded=true)
                                      |       `--> revision_status = 'committed'
                                      |       `--> designs.current_revision_id = rev_id
                                      |       `--> designs.current_revision_number = rev_number
                                      |       `--> measured_volume_mm3 saved (if supplied)
                                      |
                                      `---> AutoCAD fails -> POST /confirm (succeeded=false)
                                              `--> revision_status = 'failed', error_message set
                                              `--> designs.current_revision_id UNCHANGED
                                              `--> subsequent confirm(succeeded=true) BLOCKED (409)
```

---

## 2. Day 5 Stabilized Guarantees

1. **Non-Destructive Historical Chain**: Every revision (`R1, R2, ..., Rn`) is stored immutably in `design_revisions` with `UNIQUE(design_id, revision_number)` and `parent_revision_id`. Updating metadata (`PATCH /designs/{id}`) never appends a synthetic geometry revision.
2. **Zero-AI Restoration (`POST .../restore`)**:
   - Validates `target_revision_id` belongs to `design_id` (cross-design probes return `404`).
   - Re-validates stored `specification_json` against Day 5 deterministic validation rules (`validate_design_specification`).
   - Appends a new `'validated'` revision (`Rn+1`) with `restored_from_revision_id = target_revision_id`.
   - Preserves `designs.current_revision_id` on `Rn` until CAD execution completes and confirms `Rn+1`.
3. **Chronological & Status Integrity (`BUG-M4-001`)**:
   - Out-of-order confirmation of an older committed revision (`target_rev_num < current_committed_num`) without a replay `operation_id` is rejected with HTTP `409 STALE_DESIGN_REVISION`.
   - Re-confirming an already-`'failed'` revision returns `409 STALE_DESIGN_REVISION`.
4. **Historical Report Isolation**: `POST /report` computes engineering quantities from the exact requested `revision_id` snapshot (`R1` yields 5 mm metrics even after `R2` or `R4` is committed).
