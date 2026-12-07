# Day 4 Member 2 — Error Resolution & Debugging Log

**Member**: Aditya Alibade (CAD Geometry Engine Developer)

---

## 1. Errors & Gaps Resolved During Day 4 Development

### Issue 1: Tracked Z-Rotation Was Lost on `Regenerate`
- **Root Cause**: Entity XData (`DESIGNSIM_AI`) previously serialized only the canonical centroid `(cx, cy, cz)`, so `CadGenerationService.ExecuteAtomic` computed a pure displacement vector and dropped any prior `RotationZDegrees` when `options.Placement` was null (e.g., sidebar parameter edits / NL modification / revision restore).
- **Fix Applied**: Extended XData payload (`SerializePlacementMetadata` / `TryParsePlacementMetadata`) in [PlacementValidator.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/Utilities/PlacementValidator.cs) and [CadGenerationService.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/Services/CadGenerationService.cs) to persist full rigid `(tx, ty, tz, rz)` and canonical Z extent `bz`, computing exact preserved placement via `ResolvePreservedPlacement` + rejecting out-of-plane 3D tilt (`HasSignificantZExtentChange`).
- **Verification**: Passed `TestZH_TransformationRotationPreservationAndOutOfPlaneDetection`.

### Issue 2: Non-Null Empty `hole_positions: []` With `hole_count > 0` Fell Through to Corner Layout
- **Root Cause**: Both [CadSpecificationMapper.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/Services/CadSpecificationMapper.cs) and [CadIntegrationService.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.Plugin/Services/CadIntegrationService.cs) checked `p.HolePositions is { Count: > 0 }`, causing `hole_positions = []` with `hole_count = 4, edge_offset = 10` to ignore the empty array and construct 4 corner holes (diverging from Member 4 `validator.py`).
- **Fix Applied**: Changed both mappers and [HoleLayoutResolver.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/Utilities/HoleLayoutResolver.cs) to inspect `is not null`, returning `CONFLICTING_PARAMETERS` when explicit array length mismatches `hole_count`.
- **Verification**: Passed `TestZG_HoleLayoutResolverClearanceWarningsAndConflictCases`.

### Issue 3: Missing `INSUNITS` Validation Against AutoCAD Database Units
- **Root Cause**: `CadGenerationService` verified `specification.Units == "mm"` but did not check `document.Database.Insunits`.
- **Fix Applied**: Implemented [DrawingUnitValidator.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/Utilities/DrawingUnitValidator.cs) and wired it into `ExecuteAtomic` (`UNSUPPORTED_UNIT` for non-mm drawings, advisory warning on `Undefined`, silent acceptance for `Millimeters`).
- **Verification**: Passed `TestZF_DrawingUnitsAndVolumeVerificationTolerances`.

### Issue 4: Unnecessary Solid Rebuild on Material-Only Modifications
- **Root Cause**: Changing `material` (`aluminium -> steel`) triggered full `BuildSolidForPlan` + Boolean cuts + entity erase/recreate.
- **Fix Applied**: Added canonical `ComputeGeometrySignature(plan)` comparison in `CadGenerationService.ExecuteAtomic` so unchanged geometry signatures update XData metadata in-place (`GeometryReplaced = false`) while preserving the exact `EntityId`.
- **Verification**: Passed `TestZI_MaterialOnlyFastPathRevisionRestoreUndoAndExportValidation`.

### Issue 5: `CS0103` Build Errors in `DesignSim.CadEngine.Tests.csproj` (Pure-C# Source Linking)
- **Symptom**: Initial build after adding `HoleLayoutResolver`, `DrawingUnitValidator`, and `CadExportService` produced 16 `CS0103` errors in `DesignSim.CadEngine.Tests.csproj`.
- **Root Cause**: `DesignSim.CadEngine.Tests.csproj` targets `net8.0-windows` with zero AutoCAD SDK references and explicitly compiles individual `.cs` files via `<Compile Include=... />`. Furthermore, `DrawingUnitValidator` initially referenced `Autodesk.AutoCAD.DatabaseServices.UnitsValue` and `ExportPathValidator` lived inside AutoCAD-dependent `CadExportService.cs`.
- **Fix Applied**: Refactored [DrawingUnitValidator.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/Utilities/DrawingUnitValidator.cs) and [ExportPathValidator.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/Utilities/ExportPathValidator.cs) as pure C# utilities without AutoCAD SDK imports, linked `HoleLayoutResolver.cs`, `DrawingUnitValidator.cs`, and `ExportPathValidator.cs` in [DesignSim.CadEngine.Tests.csproj](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine.Tests/DesignSim.CadEngine.Tests.csproj), and rebuilt cleanly (`0 Error(s)`).

### Issue 6: Fixture Arithmetic Discrepancy Discovered by `TestZE` (`120 x 60 x 8 mm` Mounting Plate)
- **Symptom**: `TestZE` failed on `modified_mounting_plate_length120_thickness8`: expected `53591.5046 mm³`, CAD engine calculated `55991.5046 mm³`.
- **Root Cause**: Independent verification confirms: `(120 * 60 * 8) - 4 * pi * 4^2 * 8 = 57600 - 1608.4954386 = 55991.5045614 mm³` (`53591.5046` in Day 4 prompt Section 22 had subtracted `4008.4954` instead of `1608.4954`).
- **Resolution**: Kept the exact geometry engine formula intact and updated [day4_geometry_fixtures.json](file:///c:/Users/aliba/Desktop/DesignSim-AI/test-data/cad/day4_geometry_fixtures.json) to `55991.504561362026 mm³` (`151.1770623 g` aluminium). Reran MSTest -> `35/35 passed`.
