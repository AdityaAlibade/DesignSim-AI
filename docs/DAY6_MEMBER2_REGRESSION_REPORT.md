# DesignSim AI — Day 6 Member 2 Automated Regression Report

**Build Configuration**: `Release | x64`  
**Total Executed Pure-C# CAD Engine Tests (`DesignSim.CadEngine.Tests`)**: **41 collected, 41 executed, 41 passed, 0 failed, 0 skipped** (`1.0175 s`)

## Day 1–6 Regression Coverage Breakdown
1. **Day 1 Foundation (`CadTestCommands.cs` + `CopyLocal=False` + Mapping)**: Verified `12` unique registered `CommandMethod` attributes across `DesignSim.Plugin` and `DesignSim.CadEngine` (`Member 2 Integration` in `Plugin.Tests`), plus core box/cylinder/line validation rules.
2. **Day 2 Supported Geometry (`TestA`–`TestR`)**: Rectangular plates (standard + non-default `145x92x7.5`), box (`120x80x10` & ref `100x60x40`), cylinder (by radius & diameter), 4-hole mounting plate (`100x60x5`, Ø8, offset 10), L-bracket (`80x50x60x5` -> `33,750 mm³`), invalid/negative/NaN/infinite/conflict rejections.
3. **Day 3 Safe Regeneration & Placement Math (`HostIndependentAtomicRegenerator`, `TestS`–`TestZE`)**: Rejection preservation, placement translation/Z-rotation matrix math (`TestZH`), out-of-plane 3D tilt & non-uniform scaling detection, XData serialization.
4. **Day 4 Flexible Holes, Restoration & Export Guards (`TestZF`–`TestZI`)**: Explicit `(x,y)` hole arrays, `DrawingUnitValidator` (`mm`, strict vs `Unitless`, `Inches`/`Meters` rejection), `GeometryLimits` `0.01 mm³ / 0.001%` tolerance, circular flange PCD geometry (`TestZG`), material-only signature fast path (`TestZI`), `ExportPathValidator` `.dwg`/`.dxf` overwrite & dir guards.
5. **Day 5 Hardening (`TestZJ`–`TestZM`)**: Alias conflict uniformity across all models (`thickness != height`, `inner_diameter != bore_diameter`, `bolt_hole_count != hole_count`), `HoleCount == 0` with non-empty `hole_positions` rejection (`TestZK`), `:R` noise tolerance & `;` metadata escaping (`TestZL`), `OperationId` propagation & `recordedDesignId` preservation (`TestZM`).
6. **Day 6 Accuracy Fixtures, Performance & Release Deployment (`TestZN`, `Plugin.Tests #31`)**: `19` externally calculated JSON fixtures in [day6_geometry_fixtures.json](file:///c:/Users/aliba/Desktop/DesignSim-AI/test-data/geometry/day6/day6_geometry_fixtures.json), post-optimization `ComputeGeometrySignature` benchmark (`0.0043 ms` P95), and clean staging verification of `DesignSim.CadEngine.dll` + `CAD_ENGINE_MANIFEST.json`.
