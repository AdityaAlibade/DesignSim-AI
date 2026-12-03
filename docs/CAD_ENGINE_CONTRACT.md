# DesignSim AI — Native CAD Engine Contract (`DesignSim.CadEngine`)

**Version**: Day 2 (`1.0` + Flange contract extension)  
**Target Environment**: Windows x64, AutoCAD 2026 (`net10.0-windows` auto-detected / `net8.0-windows` fallback), `Copy Local = False` for Autodesk assemblies (`AcMgd.dll`, `AcDbMgd.dll`, `AcCoreMgd.dll`)

---

## 1. Purpose & Architectural Boundary

`DesignSim.CadEngine` converts validated `DesignSpecification` payloads (`DesignSim.Core.Models`) into native AutoCAD `Solid3d` entities inside `ModelSpace`.

- **Strict Single-Source-of-Truth Rule**: All units MUST be normalized to `"mm"` before calling `CadGenerationService.Generate(...)`. The CAD engine does **not** perform unit conversion and rejects non-`mm` payloads with `UNSUPPORTED_UNIT`.
- **No Silent Defaults Rule**: Missing, zero, negative, `NaN`, `Infinity`, conflicting, overlapping, or out-of-bounds dimensions fail validation with a deterministic `CadErrorCodes` value without substituting fallback numbers.

---

## 2. Entry Points (`CadGenerationService` / `CadEngineService`)

| Method | Input | Output | Purpose |
|---|---|---|---|
| `ValidateSpecification(spec)` | `DesignSpecification?` | `GeometryValidationResult` | Pre-CAD validation returning `IsValid`, `ErrorCode`, `Errors`, `Warnings` |
| `Generate(doc, spec)` | `Document?`, `DesignSpecification?` | `CadGenerationResult` | Validates spec, dispatches generator in transaction, attaches `DESIGNSIM_AI` XData, verifies volume |
| `Regenerate(doc, spec, prevId)` | `Document?`, `DesignSpecification?`, `ObjectId?` | `CadGenerationResult` | Generates new `Solid3d` first; only erases `prevId` if new generation succeeds |
| `GenerateFromSpecification(doc, spec)` | `Document`, `DesignSpecification` | `ObjectId` | Direct Day 1 compatible `ObjectId` entry point (throws `InvalidOperationException` on failure) |

---

## 3. Supported Model Types & Parameters

| `model_type` | Required Parameters (`mm`) | Optional Parameters | Origin / Coordinate Convention | Analytical Volume Formula ($\text{mm}^3$) |
|---|---|---|---|---|
| `rectangular_plate` / `box` | `length`, `width`, `thickness` (or `height`) | — | Lower-left-bottom corner at `(0, 0, 0)`, extending `+X`, `+Y`, `+Z` | $L \cdot W \cdot T$ |
| `mounting_plate` | `length`, `width`, `thickness` (or `height`) | `hole_count`, `hole_diameter`, `edge_offset`, `hole_positions` (`[{x, y}]`) | Plate corner `(0, 0, 0)`; holes `(x, y)` relative to plate origin, subtracted full depth (`thickness + 2 mm` overshoot) | $L \cdot W \cdot T - N \cdot \pi \left(\frac{D_h}{2}\right)^2 T$ |
| `cylinder` | `height` (or `thickness`), plus `radius` **or** `diameter` | Both `radius` & `diameter` only if `diameter == 2 * radius` | Bottom circular face center at `(0, 0, 0)`, extending `+Z` | $\pi \cdot R^2 \cdot H$ |
| `l_bracket` | `length`, `width`, `height`, `thickness` | — | Outer corner at `(0, 0, 0)`: horizontal leg `[0..L] x [0..W] x [0..t]`, vertical leg `[0..t] x [0..W] x [0..H]` joined via `BoolUnite` | $W \cdot t \cdot (L + H - t)$ |
| `circular_flange` (`flange`) *(Secondary / Extension)* | `outer_diameter`, `inner_diameter` (or `bore_diameter`), `thickness` | `bolt_hole_count`, `bolt_hole_diameter`, `bolt_circle_diameter` | Bottom disc center at `(0, 0, 0)`; bolt holes spaced uniformly on `bolt_circle_diameter` at $\theta_i = \frac{2\pi i}{N}$ | $\pi(R_o^2 - R_i^2)t - N\pi r_b^2 t$ |

### Notes for Cross-Team Coordination
1. **Member 1 (`CadIntegrationService.cs`)**: Currently handles `rectangular_plate`, `box`, `mounting_plate` (0, 1, or 4 holes), and `cylinder`, while explicitly holding `l_bracket` and `circular_flange` pending Day 2/3 integration (verified by `DesignSim.Plugin.Tests`). Member 1 can route all model types directly to `CadEngineService.Generate(doc, spec)` during combined plugin integration.
2. **Member 3 & Member 4 (`contracts/design_schema.json` & backend schemas)**:
   - Backend Pydantic `DesignParameters` allows `extra="allow"`; `DesignSim.Core` now includes optional typed flange fields (`outer_diameter`, `inner_diameter`, `bore_diameter`, `bolt_hole_diameter`, `bolt_hole_count`, `bolt_circle_diameter`).
   - Backend must reject conflicting `radius` and `diameter` and convert `cm`/`m`/`in` to `mm` before returning a `"ready"` payload to the plugin.

---

## 4. Validation Rules & Safety Limits (`GeometryLimits`)

- **`ToleranceMm`**: `1e-6` mm
- **`MaxDimensionMm`**: `100,000.0` mm (rejects oversized values with `RESOURCE_LIMIT_EXCEEDED`)
- **`MaxHoleCount`**: `64` holes per feature (rejects excess Boolean operations with `RESOURCE_LIMIT_EXCEEDED`)
- **`ThinWallWarningThresholdMm`**: `0.5` mm (surfaces non-blocking warning)
- **`VolumeRelativeTolerance`**: `0.01` (1% analytical vs AutoCAD `MassProperties.Volume` check; surfaces non-blocking warning on drift)
- **Mounting Plate Holes**:
  - `hole_count == 0` -> valid solid plate (0 cutters).
  - `hole_count == 4` without `hole_positions` -> symmetric corners `(offset, offset)`, `(L - offset, offset)`, `(L - offset, W - offset)`, `(offset, W - offset)`; rejects `edge_offset <= hole_diameter / 2` and `2 * edge_offset + hole_diameter >= min(L, W)`.
  - Explicit `hole_positions` -> validates each hole strictly inside `(0..L, 0..W)` with radius clearance, rejects exact duplicates, tangent holes, and overlapping holes ($\text{dist} \le D_h + \text{tol}$).
- **L-Bracket**: Requires `thickness < length` and `thickness < height` (rejects degenerate solid block with `INVALID_DIMENSIONS`).
- **Circular Flange**: Requires `0 < inner_diameter < outer_diameter`; when `bolt_hole_count > 0`, requires `(bolt_circle_diameter - bolt_hole_diameter) > inner_diameter`, `(bolt_circle_diameter + bolt_hole_diameter) < outer_diameter`, and adjacent bolt hole chord distance $D_{pcd} \sin(\pi / N) > D_{bolt}$.

---

## 5. `CadGenerationResult` & `CadErrorCodes`

`CadGenerationResult` fields:
- `Success` (`bool`)
- `ModelType` (`string`)
- `EntityType` (`string`, e.g. `"Solid3d"`)
- `EntityId` (`string`) & `EntityIds` (`IReadOnlyList<string>`)
- `Summary` (`string`)
- `ErrorCode` (`string?`) & `ErrorMessage` (`string?`)
- `Warnings` (`IReadOnlyList<string>`)
- `ExpectedVolume` (`double?`) & `MeasuredVolume` (`double?`)
- `AppliedDimensions` (`IReadOnlyDictionary<string, double>`)

Standard error codes (`CadErrorCodes`):
- `NULL_SPECIFICATION`
- `INVALID_STATUS`
- `UNSUPPORTED_UNIT`
- `UNSUPPORTED_MODEL_TYPE`
- `MISSING_PARAMETERS`
- `INVALID_DIMENSIONS`
- `CONFLICTING_PARAMETERS`
- `INVALID_HOLE_GEOMETRY`
- `RESOURCE_LIMIT_EXCEEDED`
- `NO_ACTIVE_DOCUMENT`
- `EXTRUSION_FAILED`
- `BOOLEAN_OPERATION_FAILED`
- `CAD_OPERATION_FAILED`
