# DesignSim AI — Day 5 Member 2 Release Checklist

**Owner**: Member 2 — Aditya Alibade (CAD Geometry Engine Developer)  
**Build Configuration**: `Debug|x64`  
**Verified Production Assemblies**:
- `C:\Users\aliba\Desktop\DesignSim-AI\plugin\DesignSim.CadEngine\bin\x64\Debug\net10.0-windows\DesignSim.CadEngine.dll` (`139,776` bytes, `2026-12-08 16:04:01`)
- `C:\Users\aliba\Desktop\DesignSim-AI\plugin\DesignSim.Plugin\bin\x64\Debug\net10.0-windows\DesignSim.Plugin.dll` (`246,784` bytes, `2026-12-08 16:04:03`)
- `C:\Users\aliba\Desktop\DesignSim-AI\plugin\DesignSim.Plugin\bin\x64\Debug\net10.0-windows\DesignSim.CadEngine.dll` (`139,776` bytes, `2026-12-08 16:04:01`)
- `C:\Users\aliba\Desktop\DesignSim-AI\plugin\DesignSim.Plugin\bin\x64\Debug\net10.0-windows\DesignSim.Core.dll` (`38,400` bytes, `2026-12-08 15:54:15`)
- AutoCAD SDK `CopyLocal` Check (`Ac*.dll` in bin): Empty (`0` files copied cleanly).

---

## Feature Freeze Verification Checklist

- [x] **All 6 baseline shapes stabilized** (`rectangular_plate`, `box`, `cylinder`, `mounting_plate`, `l_bracket`, `circular_flange` / `flange`) — Verified by `CadEngine.Tests` (`39/39`) + `Debug|x64` build (`0 Error(s)`).
- [x] **Plugin/Engine mapper parity unified (`BUG-M2-001`)** (`CadParameterMapper.TryMap` delegates directly to `CadSpecificationMapper.TryMap`) — Verified (`49/49` offline Plugin.Tests + `58/58` `--live-backend`).
- [x] **Uniform alias conflict detection (`BUG-M2-003`)** (`Thickness` vs `Height`, `InnerDiameter` vs `BoreDiameter`, `OuterDiameter` vs `Diameter`, `BoltHoleCount` vs `HoleCount`, `BoltHoleDiameter` vs `HoleDiameter`, `BoltCircleDiameter` vs `pcd`) — Verified (`TestZK`).
- [x] **Flexible hole positioning & boundary/overlap/ligament safety (`BUG-M2-006`)** (`HoleLayoutResolver` enforces `HoleCount == ExplicitHoles.Count` including `0` vs non-empty) — Verified (`TestZG`, `TestZK`).
- [x] **Rigid placement, rotation preservation, reflection & 3D tilt guards** (`PlacementValidator` rejects `det=-1` reflection matrices, external scaling, out-of-plane Z extent changes) — Verified (`TestZH`, `TestZL`).
- [x] **Material-only fast-path stability (`BUG-M2-005`)** (6-decimal signature normalization avoids spurious rebuilds; `;` sanitized in XData tokens) — Verified (`TestZL`).
- [x] **Tracked `DesignId` & `OperationId` propagation (`BUG-M2-002`, `BUG-M2-004`)** (`CadGenerationOptions.OperationId` & `recordedDesignId` fallback on full replacement) — Code verified & compiled cleanly; live AutoCAD XData roundtrip deferred.
- [x] **Unit & Export path safety guards (`BUG-M2-006`)** (`DrawingUnitValidator` rejects Imperial; `ExportPathValidator` rejects empty, wrong extension, overwrite-blocked, and existing directory `.dwg`/`.dxf` targets) — Verified (`TestZI`, `TestZM`).
- [x] **Diagnostic & integration command set intact** (`CadTestCommands`: `DSLINE`, `DSRECTANGLE`, `DSCIRCLE`, `CREATEBOX`, `DSCYLINDER`, `DSEXTRUDE`, `DSBOOLEAN`, `DSPLATE`, `DSMOUNTINGPLATE`, `DSLBRACKET`, `DSFLANGE`, `DSREGENERATE`, `DSEXPORT` + UI `DESIGNSIM`).
- [ ] **Native AutoCAD 2026 Desktop Runtime Verification** — **DEFERRED TO COMBINED DAY 5 TESTING** ([DAY5_MEMBER2_MANUAL_TESTING.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/DAY5_MEMBER2_MANUAL_TESTING.md)).
