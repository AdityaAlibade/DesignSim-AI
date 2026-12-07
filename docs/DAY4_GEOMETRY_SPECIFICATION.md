# DesignSim AI — Day 4 CAD Geometry Engine Specification

**Author**: Member 2 — Aditya Alibade (CAD Geometry Engine Developer)  
**Target Environment**: AutoCAD 2026 x64, canonical engineering unit = `mm`

---

## 1. Local Coordinate Conventions & Axis Semantics

All geometry builders in `DesignSim.CadEngine` construct parts in a deterministic local reference frame before optional `PlacementTransform` (rotate about Z axis through canonical origin, then translate):

| Model Type (`model_type`) | Origin Convention | Local Axis Orientation | Native Entity |
|---|---|---|---|
| `rectangular_plate` | Lower-left-bottom corner `(0, 0, 0)` | `Length` along `+X`, `Width` along `+Y`, `Thickness` along `+Z` | `Solid3d` (`CreateBox` translated by `(+L/2, +W/2, +t/2)`) |
| `box` | Lower-left-bottom corner `(0, 0, 0)` | `Length` along `+X`, `Width` along `+Y`, `Height` (or equal `Thickness`) along `+Z` | `Solid3d` |
| `mounting_plate` | Lower-left-bottom corner `(0, 0, 0)` | Plate along `(+X, +Y, +Z)`; local hole centers `(x, y)` relative to lower-left corner | `Solid3d` (`BoolSubtract` cylinder cutters) |
| `cylinder` | Circular bottom face center `(0, 0, 0)` | Axis centered along `+Z` from `Z = 0` to `Z = Height` | `Solid3d` (`CreateFrustum(H, R, R, R)` translated `(+0, +0, +H/2)`) |
| `l_bracket` | Outer heel corner `(0, 0, 0)` | Horizontal leg `(0..L, 0..W, 0..t)`; vertical upright leg `(0..t, 0..W, 0..H)` | `Solid3d` (`BoolUnite` horizontal + vertical) |
| `circular_flange` | Bottom face center `(0, 0, 0)` | Axis along `+Z`; bolt circle centered at `(0, 0)`, bolt 0 at `+X` (`angle = 2πi / N`) | `Solid3d` (`BoolSubtract` central bore & bolt cutters) |

- Initial placement creates geometry directly in **WCS** unless `CadGenerationOptions.Placement` is supplied; it does not depend on active viewport or UCS orientation.

---

## 2. Drawing Units (`INSUNITS`) Policy ([DrawingUnitValidator.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/Utilities/DrawingUnitValidator.cs))

- **Canonical Specification Unit**: Normalized `mm` (`CadSpecificationMapper` rejects non-`mm` specs before CAD construction).
- **AutoCAD `Database.Insunits`**:
  - `Millimeters`: Accepted cleanly with 0 warnings.
  - `Undefined` (Unitless): Accepted with advisory warning (`1 drawing unit = 1 mm`) when `AllowUnitlessDrawing = true` (rejected if false).
  - Any other explicit unit (`Inches`, `Centimeters`, `Meters`, `Feet`, etc.): Rejected with `UNSUPPORTED_UNIT`. DesignSim **never** mutates the user's `INSUNITS` and **never** applies duplicate scaling.

---

## 3. Hole Layout Resolution & Validation Rules ([HoleLayoutResolver.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/Utilities/HoleLayoutResolver.cs))

1. **Resolution Precedence**:
   - Explicit `hole_positions` overrides symmetric corner `edge_offset` (emitting a warning if positive `edge_offset` was also supplied).
   - Non-null `hole_positions` length must match `hole_count` (including rejecting `[]` when `hole_count > 0`).
   - `hole_count == 0` produces `0` cutters (plain plate).
   - Without `hole_positions`, automatic symmetric corner layout is strictly defined **only** for `hole_count == 4` with `edge_offset`: `(e, e)`, `(L - e, e)`, `(L - e, W - e)`, `(e, W - e)`. Other counts require explicit coordinates.
2. **Containment, Overlap & Clearance**:
   - Containment: `x - r > 1e-6`, `x + r < L - 1e-6`, `y - r > 1e-6`, `y + r < W - 1e-6`.
   - Overlap/Duplicate: pair center distance `dist > hole_diameter + 1e-6` (`> r1 + r2 + tol`).
   - Positive Cross-Section: `(L * W) - (N * π * r²) > 1e-6`.
   - Manufacturing Advisory Warnings: edge clearance `< 1.5 mm` or hole-to-hole ligament `< 1.5 mm`.
   - Modeling Safety Caps: max linear dim `100,000 mm`, max hole count `64`.

---

## 4. Boolean Strategy & Volume Accuracy Policy

- **Through-Hole Cutters ([BooleanOperationService.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/Geometry/BooleanOperationService.cs))**: Cutters extend `ThroughHoleOvershootMm = 2.0 mm` total (`Z - 1.0` to `Z + thickness + 1.0`) to eliminate coplanar boolean face instability, followed by mandatory `ValidateSolidResult` and deterministic `using` disposal.
- **Volume Verification Policy ([GeometryLimits.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/Utilities/GeometryLimits.cs))**:
  - Build warning threshold: `abs(measured - expected) <= max(0.01 mm³, expected * 1e-5)` (`0.001%`).
  - External scaling tamper threshold: `1%` (`VolumeRelativeTolerance = 0.01`).

---

## 5. Transformations, Metadata XData & Persistence ([PlacementValidator.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/Utilities/PlacementValidator.cs))

- **XData Schema (`DESIGNSIM_AI`)**: Stores `model_type`, `schema=1.0`, `units=mm`, `expectedVolume`, `cx/cy/cz`, `tx/ty/tz`, `rz`, `bz`, `rev`, `id`, `mat`, `gsig` (zero secrets/credentials). Persists natively across `.dwg` Save/Reopen, while runtime `ObjectId` values rebind per AutoCAD session.
- **Supported Transforms**: Tracked Z rotation (`RotationZDegrees`) + Translation (`Translation`) + external pure AutoCAD `MOVE` displacement recovery (`ResolvePreservedPlacement`).
- **Unsupported Transforms (Rejected Safely with `OriginalGeometryPreserved = true`)**:
  - Non-uniform or uniform scaling (detected via explicit `Scale != 1` or live solid volume drift `> 1%`).
  - Mirroring (`IsMirrored` / matrix `det == -1`).
  - Out-of-plane 3D tilt (detected via live bounding box `Z` height drift `HasSignificantZExtentChange`).
  - Direct solid/Boolean distortion outside parametric control.
