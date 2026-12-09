# DesignSim AI — Day 5 Member 2 Geometry Verification Report

**Owner**: Member 2 — Aditya Alibade (CAD Geometry Engine Developer)  
**Contract Reference**: `1 AutoCAD drawing unit = 1 mm` (millimetres)  
**Tolerances**: Linear/Geometric `1e-6 mm`; Analytical-vs-Measured `max(0.01 mm^3, 1e-5 * V_expected)`; Warning Drift `1%`.

---

## 1. Automated Pure-C# Geometric Plan & Analytical Volume Verification

All reference shapes and formulas below were verified directly via [CadEngineTests.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine.Tests/CadEngineTests.cs) (`39/39` passing after final Day 5 edits) and live/offline integration mapping in `DesignSim.Plugin.Tests` (`49/49` passing offline).

| Shape / Case | Parameters (mm) | Resolved Coordinates / Features | Analytical Volume (`mm^3`) | Automated Test Status | Native AutoCAD `MASSPROP` Status |
|---|---|---|---|---|---|
| `rectangular_plate` | `100 x 60 x 5` | Corner `(0,0,0)` to `(100,60,5)` | `30,000.0000` | **PASS** (`TestA`, `TestZJ`) | **DEFERRED TO COMBINED DAY 5 TESTING** |
| `box` (with `height` & alias check) | `120 x 80 x 10` (`height` or `thickness`) | Corner `(0,0,0)` to `(120,80,10)` | `96,000.0000` | **PASS** (`TestB`, `TestZJ`) | **DEFERRED TO COMBINED DAY 5 TESTING** |
| `cylinder` (by radius) | `R = 20, H = 50` | Base center `(0,0,0)`, height `+50` | `62,831.8531` | **PASS** (`TestD`, `TestZJ`) | **DEFERRED TO COMBINED DAY 5 TESTING** |
| `cylinder` (by diameter) | `D = 40, H = 50` | Converted `R = 20.0`, matches radius formula | `62,831.8531` | **PASS** (`TestE`, `TestZJ`) | **DEFERRED TO COMBINED DAY 5 TESTING** |
| `mounting_plate` (4-corner symmetric) | `100 x 60 x 5`, `4 x D=8`, `edge_offset=10` | `(10,10)`, `(90,10)`, `(90,50)`, `(10,50)` | `28,994.6904` | **PASS** (`TestF`, `TestZJ`) | **DEFERRED TO COMBINED DAY 5 TESTING** |
| `mounting_plate` (modified `t=8`) | `100 x 60 x 8`, `4 x D=8`, `edge_offset=10` | `(10,10)`, `(90,10)`, `(90,50)`, `(10,50)` | `46,391.5046` | **PASS** (`TestZI`) | **DEFERRED TO COMBINED DAY 5 TESTING** |
| `mounting_plate` (0 holes / empty `hole_positions`) | `100 x 60 x 5`, `hole_count = 0` | Zero cutters (`0` holes) | `30,000.0000` | **PASS** (`TestG`) | **DEFERRED TO COMBINED DAY 5 TESTING** |
| `mounting_plate` (2 explicit holes) | `100 x 60 x 5`, `D=8`, `(25,20), (75,40)` | Explicit centers retained; priority warning if `edge_offset` also present | `29,497.3452` | **PASS** (`TestH`, `TestZG`) | **DEFERRED TO COMBINED DAY 5 TESTING** |
| `l_bracket` | `L = 80, W = 50, H = 60, t = 5` | Base `(80x50x5)` + Upright `(5x50x60)` union; single overlap zone subtracted once: `W*t*(L+H-t)` | `33,750.0000` | **PASS** (`TestJ`, `TestZJ`) | **DEFERRED TO COMBINED DAY 5 TESTING** |
| `circular_flange` (4-bolt PCD) | `OD = 100, ID = 40, t = 10`, `4 x D=8`, `PCD = 70` (and `75` angle test) | `OD` cyl `- ID` bore `- 4` bolt cutters at `(R_pcd, 0/90/180/270 deg)` | `63,962.8264` | **PASS** (`TestS`, `TestZG`, `TestZJ`) | **DEFERRED TO COMBINED DAY 5 TESTING** |

---

## 2. Boundary, Rejection & Rigid Transformation Verification

- **Negative / Zero / NaN / Infinity Rejection**: Verified (`TestM`, `CadErrorCodes.InvalidDimensions`).
- **Missing Required Parameters**: Verified across shapes (`TestN`, `CadErrorCodes.MissingParameters`).
- **Conflicting Alias Parameters**: Verified (`Thickness` vs `Height` on `box`/`rectangular_plate`/`mounting_plate`/`cylinder`; `InnerDiameter` vs `BoreDiameter` on `circular_flange`; `Radius` vs `Diameter` on `cylinder`; `HoleCount` vs `HolePositions.Count` including `0` vs non-empty — `TestZK`, `CadErrorCodes.ConflictingParameters`).
- **Hole Boundary, Overlap, Duplicate & Exhausted Cross-Section**: Verified (`TestI`, `TestO`, `TestR`, `CadErrorCodes.InvalidHoleGeometry`).
- **Max Hole Count Resource Guard (`> 64`)**: Verified (`CadErrorCodes.ResourceLimitExceeded`).
- **Non-Ready Status & Unsupported Model Type Guard**: Verified (`TestP`, `TestQ`, no silent fallback defaults).
- **Rigid Matrix, Reflection (`det=-1`), Scaling & Out-of-Plane Tilt Rejection**: Verified (`TestZH`, `TestZL`, `PlacementValidator`).
- **Material-Only Signature Noise Immunity (`1e-12` JSON jitter)**: Verified (`TestZL`, rounded to 6 decimal places matching `1e-6 mm` tolerance).
- **Unit Contract Guard (`Inches` rejected, `Millimeters` & `Unitless` honored cleanly)**: Verified (`TestZM`, `DrawingUnitValidator`).
