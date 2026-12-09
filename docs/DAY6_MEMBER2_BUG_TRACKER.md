# DesignSim AI — Day 6 Member 2 Bug Tracker

**Owner**: Aditya Alibade  
**Summary**: `0` Open P0/P1 defects; `1` P2 Day 6 optimization/defect (`BUG-M2-D6-001`) resolved and verified in `Release|x64` (`41/41` `CadEngine.Tests`).

| Bug ID | Severity | Affected Area | Description | Root Cause & Affected Files | Fix Implemented | Regression Evidence | Status |
|---|---|---|---|---|---|---|---|
| `BUG-M2-D6-001` | **P2 — Medium** | Signature Computation / Material Fast-Path Performance | `ComputeGeometrySignature` showed `0.0154 ms` P95 (`5.2651 ms` max spike on cold JIT) due to multiple LINQ allocations (`OrderBy`, `Select`, `List<string>`, `string.Create`, two `string.Join` passes) | [PlacementValidator.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/Utilities/PlacementValidator.cs) lines 193–215 | Replaced LINQ pipeline with single pre-sized `StringBuilder` + `Array.Sort` retaining exact signature string parity | `CadEngineTests` `Release|x64`: `CADENGINE_BENCH_SIG` P95 dropped `0.0154 ms -> 0.0043 ms`; `41/41` pass | **RESOLVED** |
| `DEP-M2-NATIVE-01` | External Verification Scope | Live AutoCAD 2026 ACIS Kernel & `MASSPROP` | Live `Solid3d` construction, Boolean cutters, `TransformBy`, `Wblock` `.dwg`/`.dxf` reopen, and native timings not measured interactively yet | Interactive AutoCAD 2026 desktop session deferred to Day 6 master verification | Prepared `CAD_ENGINE_MANIFEST.json`, Release DLLs, `day6_geometry_fixtures.json`, and 52-test manual protocol (`MT-M2-01`–`MT-M2-52`) | `41/41` `CadEngine.Tests` & `57/57` `Plugin.Tests` passed; native checks explicitly deferred | **DEFERRED TO MASTER TESTING** |
