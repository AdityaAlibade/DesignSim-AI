# DesignSim AI — Day 6 Member 2 Performance & Optimization Report

**Owner**: Aditya Alibade (Member 2 — CAD Geometry Engine Developer)  
**Environment**: Windows x64, `.NET 10` (`DesignSim.CadEngine`), `.NET 8` (`DesignSim.CadEngine.Tests`), `Release | x64`

---

## 1. Benchmark Methodology
- **Runner**: `dotnet test plugin\DesignSim.sln -c Release -p:Platform=x64` executing `TestZN_Day6IndependentFixtures_ZeroFormulaDuplication_AndPerfBaseline`.
- **Warm-up**: `1` warm-up execution prior to `N=200` (`TryMap`) and `N=500` (`ComputeGeometrySignature`) `Stopwatch` iterations (`0` failures).
- **Important Boundary**: These metrics measure pure C# host-independent parameter validation, hole layout math, analytical volume computation, and geometry signature generation. Native AutoCAD `Solid3d` creation and ACIS Boolean latencies are **NOT MEASURED** here (`DEFERRED TO DAY 6 MASTER COMBINED MANUAL TESTING`).

---

## 2. Measured Before vs. After Results (`Release|x64`)

| Operation | Phase | Samples (`N`) | Min (ms) | Median (ms) | P95 (ms) | Max (ms) | Notes |
|---|---|---:|---:|---:|---:|---:|---|
| `CadSpecificationMapper.TryMap` (4-hole mounting plate) | Baseline Run 1 | `200` | `0.0021` | `0.0029` | `0.0078` | `0.0396` | Full boundary/clearances |
| `CadSpecificationMapper.TryMap` (4-hole mounting plate) | Post-Optimization Run | `200` | `0.0015` | `0.0017` | `0.0024` | `0.0044` | Clean Release JIT warm |
| `PlacementValidator.ComputeGeometrySignature` | **Before (`LINQ + List`)** | `500` | `0.0046` | `0.0070` | `0.0154` | `5.2651` | Extra GC allocations |
| `PlacementValidator.ComputeGeometrySignature` | **After (`StringBuilder + Array.Sort`)** | `500` | **`0.0032`** | **`0.0035`** | **`0.0043`** | **`0.0197`** | **`~3.6x` faster P95** |

---

## 3. Preserved Architectural Efficiency Guarantees
1. **Material-Only Non-Replacement Fast Path**: `CadGenerationService` skips native `Solid3d` recreation and Boolean subtraction whenever `ComputeGeometrySignature` matches within `1e-6 mm`, updating only `DESIGNSIM_AI` XData metadata.
2. **Deterministic Cutter Disposal**: `BooleanOperationService.SubtractThroughHoles` uses `using Solid3d cutter` per hole inside single-transaction `TransactionHelper.ExecuteInModelSpace`.
3. **Bounded Loops**: `GeometryLimits.MaxHoleCount = 64` and `GeometryLimits.MaxDimensionMm = 100,000.0 mm`.
4. **Native Operations Pending Timing**: Native `Generate`, `Regenerate`, `RestoreRevision`, `BooleanSubtract`, `Wblock` export -> `MT-M2-48`, `MT-M2-49`, `MT-M2-50`.
