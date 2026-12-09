# DesignSim AI — Day 5 Member 2 Stabilization Report (CAD Geometry Engine)

**Project**: DesignSim AI  
**Member**: Member 2 — Aditya Alibade (CAD Geometry Engine Developer)  
**Target Platform**: AutoCAD 2026, Windows x64 (`net10.0-windows` CAD Engine / `net8.0-windows` Test Harness)  
**Status**: **Feature-Frozen & Stabilized for Combined Day 5 Release Candidate Testing**

---

## 1. Initial Audit Classification

| Category | Component / Behavior | Audit Finding |
|---|---|---|
| **Implemented and verified** | Analytical geometry formulas, `CadSpecificationMapper` boundary/rejection rules, `HoleLayoutResolver` (4-corner, 0-hole, explicit `(x,y)`, flange bolt PCD, ligament/clearance/max-64 checks), `PlacementValidator` matrix/rotation/tilt math, `DrawingUnitValidator`, `ExportPathValidator`, pure-C# fast-path simulation | Verified deterministically via `DesignSim.CadEngine.Tests` (`39/39` passing after final edit) and `DesignSim.Plugin.Tests` (`58/58` `--live-backend` passing against FastAPI + warm Ollama) |
| **Implemented but unverified (Native Host Deferred)** | `Geometry2D`, `Geometry3D`, `ExtrusionService`, `BooleanOperationService`, `TransactionHelper`, `RectangularPlateGenerator`, `SolidBoxGenerator`, `CylinderGenerator`, `MountingPlateGenerator`, `LBracketGenerator`, `FlangeGenerator`, `CadGenerationService.ExecuteAtomic` live AutoCAD execution, `CadExportService.Wblock` `.dwg`/`.dxf`, `CadTestCommands` (`11` diagnostic commands + `DESIGNSIM`) | Compiles cleanly (`Debug|x64`, `0 Error(s)`); runtime AutoCAD 2026 desktop execution and `MASSPROP` checks are **DEFERRED TO COMBINED DAY 5 TESTING** |
| **Partial / drifted (Fixed Day 5)** | `CadParameterMapper` in `DesignSim.Plugin` vs `CadSpecificationMapper`; inconsistent alias conflict checks across `mounting_plate`/`cylinder`/`circular_flange`; missing `OperationId` on `CadGenerationOptions` | **RESOLVED** (`BUG-M2-001`, `BUG-M2-003`, `BUG-M2-004`) |
| **Buggy / fragile (Fixed Day 5)** | Full regeneration dropped `recordedDesignId` when `options.DesignId == null`; `:R` float noise broke material-only signature match; unescaped `;` in XData metadata; `HoleCount==0` skipped explicit mismatch check; `ExportPathValidator` allowed existing `.dwg`/ directory targets | **RESOLVED** (`BUG-M2-002`, `BUG-M2-005`, `BUG-M2-006`) |

---

## 2. Code Changes Applied

| File | Change Summary | Defect(s) Addressed |
|---|---|---|
| [CadGenerationModels.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/Models/CadGenerationModels.cs) | Added trailing optional `string? OperationId = null` to `CadGenerationOptions` | `BUG-M2-004` |
| [CadGenerationService.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/Services/CadGenerationService.cs) | Honored `options.OperationId` cleanly; hoisted `recordedDesignId` to preserve `DesignId` across full regeneration | `BUG-M2-002`, `BUG-M2-004` |
| [CadSpecificationMapper.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/Services/CadSpecificationMapper.cs) | Extracted `TryResolveConsistentDouble` / `TryResolveConsistentInt` helpers and enforced conflict detection across all shapes | `BUG-M2-003` |
| [HoleLayoutResolver.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/Utilities/HoleLayoutResolver.cs) | Fixed explicit hole mismatch condition to reject `HoleCount == 0` when `ExplicitHoles.Count > 0` | `BUG-M2-006` |
| [PlacementValidator.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/Utilities/PlacementValidator.cs) | Rounded geometry signature values to 6 decimals (`1e-6 mm`) and sanitized `;` in metadata tokens | `BUG-M2-005` |
| [ExportPathValidator.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/Utilities/ExportPathValidator.cs) | Added `Directory.Exists(fullPath)` guard before `File.Exists` | `BUG-M2-006` |
| [CadIntegrationService.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.Plugin/Services/CadIntegrationService.cs) | Refactored `CadParameterMapper.TryMap` to delegate directly to `CadSpecificationMapper.TryMap` (`+26/-236` lines) and passed revision-prefixed `OperationId` | `BUG-M2-001`, `BUG-M2-004` |
| [CadEngineTests.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine.Tests/CadEngineTests.cs) | Added 4 comprehensive Day 5 stabilization tests (`TestZJ`–`TestZM`, expanding suite from `35` to `39` tests) | Day 5 regression |

---

## 3. Automated Build & Test Verification Results

- **Solution Build**: `dotnet build plugin\DesignSim.sln -c Debug -p:Platform=x64` -> `0 Error(s)` in `5.54 s`.
- **CAD Engine Unit & Stabilization Tests**: `dotnet test plugin\DesignSim.sln -c Debug -p:Platform=x64 --no-build` -> **Passed: 39, Failed: 0, Skipped: 0** (`145 ms`).
- **Plugin + Live FastAPI + SQLite + Ollama Integration**: `dotnet run --project plugin\DesignSim.Plugin.Tests\DesignSim.Plugin.Tests.csproj -c Debug -p:Platform=x64 --no-build -- --live-backend` (against isolated Uvicorn on `:8014` with warmed `gemma4:latest`) -> **58 passed, 0 failed**.
- **Python Backend Offline Regression Suite**: `.\backend\.venv\Scripts\python.exe -m pytest backend\tests -q -k "not live"` -> **113 passed, 21 deselected in 6.04s** (live-network Ollama tests deselected offline; `-m "not live_ai"` separately confirmed offline non-live-AI behavior while un-mocked `live_ollama` checks require reachable Ollama host).

---

## 4. Section 57 Acceptance Criteria Verification Matrix

| Acceptance Criterion | Status | Evidence / Notes |
|---|---|---|
| All 6 CAD shapes verified analytically & mapped cleanly | **Verified (Pure C#)** / **AutoCAD Deferred** | `CadEngineTests` (`TestA`–`TestZM`, `39/39`) |
| Plugin & CAD engine parameter mapping 100% synchronized | **Verified** | `BUG-M2-001` fixed; `CadParameterMapper` delegates to `CadSpecificationMapper` |
| Parameter alias conflicts & invalid/negative/NaN inputs rejected cleanly | **Verified** | `TestK`, `TestL`, `TestM`, `TestN`, `TestZK` (`39/39`) |
| Flexible hole positioning (4-corner, 0-hole, explicit `(x,y)`, flange PCD) | **Verified (Math/Rules)** / **AutoCAD Deferred** | `TestF`, `TestG`, `TestH`, `TestI`, `TestO`, `TestR`, `TestS`, `TestZG`, `TestZK` |
| Placement, Z-rotation, reflection & 3D tilt guards | **Verified (Math)** / **AutoCAD Deferred** | `TestZH`, `TestZL`; native `Solid3d.TransformBy` deferred |
| Material-only fast path & `DesignId`/`OperationId` preservation | **Verified (Pure C# + Build)** / **AutoCAD Deferred** | `TestZI`, `TestZL`, `TestZM`; live XData roundtrip deferred |
| DXF/DWG export path & format validation | **Verified (Pre-Validation)** / **AutoCAD Deferred** | `TestZI`, `TestZM`; live `Wblock`/`DxfOut`/`SaveAs` deferred |
| `CopyLocal=False` AutoCAD SDK hygiene | **Verified** | `0` `Ac*.dll` files copied to `bin\x64\Debug\net10.0-windows\` |
| Combined Day 5 Documentation Package (9 files) | **Completed** | All Day 5 Member 2 docs & dependency update written cleanly |
