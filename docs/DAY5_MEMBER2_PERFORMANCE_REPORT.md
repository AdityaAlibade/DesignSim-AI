# DesignSim AI — Day 5 Member 2 Performance & Resource Report

**Owner**: Member 2 — Aditya Alibade (CAD Geometry Engine Developer)  
**Target Build**: `Debug|x64` (`net10.0-windows` CAD Engine / `net8.0-windows` Test Harness)

---

## 1. Measured Build & Automated Verification Timings

| Metric / Run | Measured Value | Notes |
|---|---|---|
| `dotnet build plugin\DesignSim.sln -c Debug -p:Platform=x64` | `5.54 s` (`0 Error(s)`) | Compiles `DesignSim.Core`, `DesignSim.CadEngine`, `DesignSim.CadEngine.Tests`, `DesignSim.Plugin`, and `DesignSim.Plugin.Tests` |
| `dotnet test plugin\DesignSim.sln -c Debug -p:Platform=x64 --no-build` | `145 ms` (`39 passed, 0 failed`) | Covers mapping, geometry formulas, boundary/conflict/hole/overlap checks, transformation math, XData serialization, export & unit validation |
| `DesignSim.Plugin.Tests` (Offline Suite) | `49 passed, 0 failed` | Covers plugin-to-CadEngine integration, `CadParameterMapper`, `ICadIntegrationService`, and mock lifecycle |

*Note*: Per-shape native AutoCAD `Solid3d` creation and Boolean subtraction elapsed times inside the live AutoCAD host are **DEFERRED TO COMBINED DAY 5 TESTING**.

---

## 2. Algorithmic & Resource Stabilization Improvements

1. **Zero Unnecessary Native Rebuilds on Material-Only Updates (`BUG-M2-005`)**:
   - `PlacementValidator.ComputeGeometrySignature` now normalizes numeric dimension and hole coordinates to 6 decimal places (`1e-6 mm`), eliminating `1e-12` floating-point representation jitter from FastAPI/Pydantic JSON roundtrips.
   - Material-only changes cleanly remain on `CadGenerationService`'s non-replacement fast path (updating `DesignSim` XData and `CadGenerationResult` without tearing down/re-subtracting `Solid3d` bodies).
2. **Eliminated Duplicated Pre-Mapping Allocations & Logic (`BUG-M2-001`)**:
   - Unified `CadParameterMapper.TryMap` (`DesignSim.Plugin`) to delegate directly to `CadSpecificationMapper.TryMap` (`DesignSim.CadEngine`), removing `236` lines of redundant switch/validation code.
3. **Deterministic Native Memory & Transaction Safety**:
   - `BooleanOperationService.SubtractThroughHoles` uses `using Solid3d cutter` so every Boolean cutter solid is deterministically disposed immediately after subtraction.
   - `ExtrusionService` disposes all temporary `Region` and `DBObjectCollection` allocations in `finally`.
   - `TransactionHelper.ExecuteInModelSpace` locks the document and wraps native operations in a single atomic transaction (`Commit()` on success, `Abort()` on any exception), preventing orphaned intermediate solids.
   - `GeometryLimits.MaxHoleCount = 64` and `MaxDimensionMm = 100,000.0 mm` enforce hard upper bounds against runaway Boolean loops.
