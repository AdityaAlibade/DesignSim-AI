# DesignSim AI — Day 6 CAD Engine Troubleshooting Guide

1. **CAD engine DLL fails to load / missing dependency**: Ensure `DesignSim.CadEngine.dll` and `DesignSim.Core.dll` from the exact same `Release` build sit alongside `DesignSim.Plugin.dll`. Verify SHA-256 hashes against `CAD_ENGINE_MANIFEST.json`.
2. **Incorrect AutoCAD version / target framework / x64 mismatch**: Built for x64 AutoCAD 2026 (`net10.0-windows`). Do not mix Debug/Release builds or 32-bit hosts. Verify `acdbmgd.runtimeconfig.json`.
3. **Unsupported model (`UNSUPPORTED_MODEL_TYPE`)**: Check model type against `CAD_ENGINE_MANIFEST.json`; arbitrary or unrecognized types are intentionally blocked rather than approximated.
4. **Invalid dimensions (`INVALID_DIMENSIONS` / `INVALID_STATUS`)**: Ensure positive finite millimetres `<= 100,000 mm`, `status='ready'`, and non-conflicting aliases (`thickness` vs `height`, `diameter` vs `radius`).
5. **Incorrect drawing units (`UNSUPPORTED_UNIT`)**: Convert the active AutoCAD drawing to millimetres (`INSUNITS = 4`). Do not silently alter `INSUNITS` mid-operation without user intent.
6. **Hole boundary or overlap failure (`INVALID_HOLE_GEOMETRY`)**: Verify every hole (`x ± d/2`, `y ± d/2`) stays strictly inside `[0, L] × [0, W]` and pairwise center distance `> d`. Reduce hole diameter or widen plate before regenerating.
7. **Boolean operation failure (`BOOLEAN_OPERATION_FAILED`)**: `CadGenerationService` aborts the transaction cleanly and preserves the previous solid. Check for thin edge ligaments `< 1.5 mm` or intersecting cutters.
8. **Missing / erased tracked entity (`MISSING_ENTITY`)**: If the user manually erased the tracked `Solid3d`, use UI regeneration (`AllowMissingEntityRecovery`) or Revision Restore to rebuild cleanly instead of guessing another entity.
9. **Wrong document context (`WRONG_DOCUMENT`)**: Returned if the active AutoCAD document changed mid-request. Switch back to the originating drawing tab and retry safely.
10. **Unsupported transformation (`UNSUPPORTED_PLACEMENT_TRANSFORM`)**: Non-uniform `SCALE`, `MIRROR`, or 3D out-of-plane rotation was applied externally. Undo the scaling/mirror in AutoCAD or generate fresh geometry rather than forcing corrupted parametric edits.
11. **Regeneration / restoration / stale revision failure**: Original ModelSpace geometry remains untouched. Refresh revision history (`Saved Designs`) and ensure backend SQLite confirmation is synchronized (`Retry Sync` if pending).
12. **Native export failure (`Wblock` `.dwg`/`.dxf`)**: Verify a valid non-existing target path (or confirm overwrite), writable folder permissions, and a live tracked `Solid3d` handle in the active document.
13. **Native volume discrepancy**: Run `MASSPROP` selecting **only** the tracked DesignSim solid, confirm `INSUNITS = 4`, and verify tolerance (`max(0.01 mm³, 0.00001 × V_expected)`). Never compare raw ACIS `Mass` against backend nominal steel/aluminium density mass.
