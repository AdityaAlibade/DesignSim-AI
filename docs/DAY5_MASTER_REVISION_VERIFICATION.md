# DesignSim AI — Day 5 Master Revision Lifecycle & Restoration Verification

**Verified Across**: [test_day4_member4_persistence.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/tests/test_day4_member4_persistence.py), [test_day5_member4_stabilization.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/tests/test_day5_member4_stabilization.py), and [benchmark_day5_backend.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/scripts/benchmark_day5_backend.py) (`REV-01`..`REV-10`).

---

## 1. Verified Lifecycle Sequence (`R1 → R2 → R3 → R4 (Restore R1) → Failed R5`)

1. **`R1` Initial Commit**: `100x60x5` aluminium (`28,994.6904 mm³`) → `committed`.
2. **`R2` Modification**: `thickness -> 8 mm` (`46,391.5046 mm³`) creates `validated` pending candidate leaving `current_revision_number = 1` until `/confirm` commits `R2` (`measured_volume_mm3` persisted).
3. **Authoritative DB Enforcement (`REV-03`)**: Submitting stale client `request.specification` (`t=5, L=40`) on `/modify` against committed `R2` modifies the authoritative `R2` (`100x60x8 -> 100x60x10`) from SQLite.
4. **`R4` Zero-AI Restoration (`REV-04/05`)**: `POST .../revisions/{R1}/restore` re-validates `R1` deterministically without AI, appends `R4` (`restored_from_revision_id = R1`), and advances `current_revision_number -> 4` only after `/confirm` succeeds.
5. **Immutable History & Isolated Reports (`REV-06`)**: `POST /report` on `R1` after `R4` still computes exact `R1` metrics (`t=5 mm`).
6. **Failure Preservation & Chronological Block (`REV-07/08/09`)**: Failed CAD confirmation (`succeeded=false`) records `'failed'` preserving committed head; later `confirm(succeeded=true)` on `'failed'` or older `R1` raises `409 STALE_DESIGN_REVISION`.
