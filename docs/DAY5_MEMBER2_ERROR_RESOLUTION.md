# DesignSim AI — Day 5 Member 2 Error Resolution Log

**Owner**: Member 2 — Aditya Alibade (CAD Geometry Engine Developer)  
**Scope**: Root-cause resolution of Day 5 stabilization defects and compilation errors across `DesignSim.CadEngine`, `DesignSim.Plugin`, and `DesignSim.CadEngine.Tests`.

---

## 1. Functional & Architectural Defect Resolutions

### BUG-M2-001 — Eliminate `CadParameterMapper` / `CadSpecificationMapper` Drift
- **Root Cause**: `DesignSim.Plugin.Services.CadParameterMapper.TryMap` maintained a second copy of specification parsing and validation rules, drifting from `DesignSim.CadEngine.Services.CadSpecificationMapper.TryMap` on `mounting_plate` zero-hole empty arrays, `height`/`thickness` fallback, `hole_count=0` vs non-empty `hole_positions`, and `circular_flange` missing bolt field error codes.
- **Exact Fix**: Replaced the duplicate switch block in [CadIntegrationService.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.Plugin/Services/CadIntegrationService.cs) with direct delegation to `CadSpecificationMapper.TryMap` and deterministic projection from `CadGenerationPlan` to `CadBuildPlan` (`+26/-236` lines).
- **Verification**: Verified via `DesignSim.Plugin.Tests` (`Regression 5`, `Regression 6`, `Master Audit`, `49/49` passing) and `DesignSim.CadEngine.Tests` (`39/39` passing).

### BUG-M2-002 — Preserve `recordedDesignId` During Full Solid Regeneration
- **Root Cause**: In [CadGenerationService.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/Services/CadGenerationService.cs), `recordedDesignId` was declared inline inside `TryReadMetadataXData(...)` within the `previousEntity is Solid3d` branch, so full solid replacement later wrote `options.DesignId` (`null`) instead of falling back to `recordedDesignId`.
- **Exact Fix**: Hoisted `string? recordedDesignId = null;` to transaction scope and computed `string? effectiveDesignId = string.IsNullOrWhiteSpace(options.DesignId) ? recordedDesignId : options.DesignId.Trim();` for both `AttachMetadataXData(...)` and `CadGenerationResult.Succeeded(...)`.
- **Verification**: Code inspection and `Debug|x64` compilation passed (`0 Error(s)`). Live AutoCAD XData roundtrip check recorded as **DEFERRED TO COMBINED DAY 5 TESTING**.

### BUG-M2-003 — Consistent Alias Conflict Detection Across All Parametric Shapes
- **Root Cause**: Only `MapPlateOrBox` rejected conflicting `thickness` vs `height` values beyond `GeometryLimits.ToleranceMm`; `MapMountingPlate`, `MapCylinder`, and `MapFlange` silently preferred whichever alias came first in `??`.
- **Exact Fix**: Added shared `TryResolveConsistentDouble` and `TryResolveConsistentInt` helpers in [CadSpecificationMapper.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/Services/CadSpecificationMapper.cs) and applied them uniformly to `Thickness`/`Height`, `OuterDiameter`/`Diameter`, `InnerDiameter`/`BoreDiameter`, `BoltHoleCount`/`HoleCount`/`bolt_count`, `BoltHoleDiameter`/`HoleDiameter`, and `BoltCircleDiameter`/`pcd`.
- **Verification**: Verified by `TestZK_Day5AliasConflictsAndHoleCountZeroExplicit_AreRejectedCleanly` in `CadEngine.Tests`.

### BUG-M2-004 — Propagate Caller `OperationId` Through `CadGenerationOptions`
- **Root Cause**: `CadGenerationOptions` in [CadGenerationModels.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/Models/CadGenerationModels.cs) did not accept an `OperationId`, forcing `ExecuteAtomic` to invent an uncorrelated random ID on every call.
- **Exact Fix**: Added trailing optional `string? OperationId = null` to `CadGenerationOptions` (fully backward-compatible), honored `options.OperationId` when non-whitespace inside `ExecuteAtomic`, and passed revision-prefixed correlation IDs (`gen-*`, `regen-*`, `restore-*`) from `CadIntegrationService.ExecuteSpecificationOperation`.
- **Verification**: Verified in `TestZM_Day5OperationIdDesignIdPreservationAndExportDirectoryGuard` and `Plugin.Tests`.

### BUG-M2-005 — Stabilize Geometry Signature Against Float Drift & Sanitize XData Delimiters
- **Root Cause**: `PlacementValidator.ComputeGeometrySignature` used `:R` full precision (causing spurious rebuilds after `1e-12` JSON serialization noise on material-only edits) and `SerializePlacementMetadata` did not sanitize `;` characters inside `designId` or `material`.
- **Exact Fix**: Updated [PlacementValidator.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/Utilities/PlacementValidator.cs) to round signature values cleanly to 6 decimal places (`Math.Round(..., 6, MidpointRounding.AwayFromZero)`) matching `GeometryLimits.ToleranceMm`, and sanitized `;` -> `,` in `SerializePlacementMetadata`.
- **Verification**: Verified in `TestZL_Day5SignatureNoiseStabilityPlacementMatrixAndMetadataSanitization`.

### BUG-M2-006 — Enforce `HoleCount == ExplicitHoles.Count` & Guard Directory Targets in Export Validation
- **Root Cause**: `HoleLayoutResolver.cs` line 56 checked `if (parameters.HoleCount > 0 && ...)`, allowing `HoleCount == 0` with non-empty `ExplicitHoles`; `ExportPathValidator.cs` did not reject an existing directory whose folder name ended in `.dwg` or `.dxf`.
- **Exact Fix**: Tightened [HoleLayoutResolver.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/Utilities/HoleLayoutResolver.cs) to `if (parameters.HoleCount != parameters.ExplicitHoles.Count)` and added `Directory.Exists(fullPath)` validation in [ExportPathValidator.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/Utilities/ExportPathValidator.cs).
- **Verification**: Verified in `TestZK` and `TestZM` (`39/39` passing).

---

## 2. Build Error Encountered & Resolved During Day 5 Work

| Error Code | File | Cause | Fix Applied | Final Build Result |
|---|---|---|---|---|
| `CS0103` | `CadGenerationService.cs(540,27)` | Initial edit referenced `recordedDesignId` outside the `previousEntity is Solid3d` inner scope | Hoisted `string? recordedDesignId = null;` alongside `recordedSignature` at transaction scope | `dotnet build plugin\DesignSim.sln -c Debug -p:Platform=x64` exited `0` with `0 Error(s)` |
