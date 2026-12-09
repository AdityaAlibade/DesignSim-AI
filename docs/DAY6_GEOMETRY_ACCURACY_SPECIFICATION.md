# DesignSim AI — Day 6 Geometry Accuracy Specification

## 1. Canonical Units & Coordinate Conventions
- **Engineering Contract Units**: Millimetres (`mm`). `DrawingUnitValidator` requires metric AutoCAD `INSUNITS` compatible with `mm` (strictly rejecting `Inches`, `Meters`, etc., with explicit `AllowUnitlessDrawing` guard).
- **Local Origins**:
  - `rectangular_plate`, `mounting_plate`, `box`, `l_bracket`: Lower-left base origin `(0, 0, 0)` with `+X = Length`, `+Y = Width`, `+Z = Thickness / Height`.
  - `cylinder`, `hollow_cylinder`, `circular_plate`, `circular_flange`: Base center `(0, 0, 0)` with `+Z = Height / Thickness`; bolt-circle holes at `θ_i = 2πi / N`.
- **Material-Mass Formula**: `Mass (g) = Volume (mm³) × Nominal Density (kg/m³) / 1,000,000` (computed authoritatively on the backend, never conflated with AutoCAD `MASSPROP` raw mass).

## 2. Numerical Bounds & Tolerances ([GeometryLimits.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/Utilities/GeometryLimits.cs))
| Constraint / Tolerance | Exact Value | Engineering Justification |
|---|---|---|
| `ToleranceMm` | `1e-6` mm | Geometric floating-point equality & signature rounding (`0.######`) |
| `MinDimensionMm` | `1e-4` mm | Minimum non-zero engineering dimension |
| `MaxDimensionMm` | `100,000.0` mm (`100 m`) | Protects ACIS Solid3d kernel from extreme coordinate overflow |
| `MaxHoleCount` | `64` holes | Bounds Boolean subtraction loop execution time & memory |
| `ThroughHoleOvershootMm` | `2.0` mm (`±1.0 mm` Z) | Eliminates coincident-face ACIS Boolean subtraction failures cleanly |
| `VolumeVerificationAbsoluteToleranceMm3` | `0.01` mm³ | Fixed floor for small parts (`max(0.01, 1e-5 * ExpectedVolume)`) |
| `VolumeVerificationRelativeTolerance` | `1e-5` (`0.001%`) | Proportional tolerance matching ACIS `Solid3d.MassProperties.Volume` |
| `TightClearanceWarningMm` | `1.5` mm | Surfaces thin ligament / near-edge warnings cleanly without false errors |
| `PlacementValidator` Matrix & Scale Tolerance | `1e-4` | Distinguishes rigid translation + Z-rotation from unsupported scaling/mirroring/tilt |
