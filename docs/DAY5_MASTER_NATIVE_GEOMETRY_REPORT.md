# DesignSim AI — Day 5 Master Native CAD Geometry Verification Report

**Target Engine**: `DesignSim.CadEngine` (`Debug|x64`, `net10.0-windows`, AutoCAD 2026 Managed API)  
**Test Evidence**: [CadEngineTests.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine.Tests/CadEngineTests.cs) (`39 / 39` passed, `250 ms`) & `DesignSim.Plugin.Tests` (`49 / 49` offline)

---

## 1. Supported Geometry & Tolerance Verification Matrix

| Geometry Type | Reference Dimensions (`mm`) | Analytical Volume (`mm³`) | C# Pure Math & Boundary Check | Native AutoCAD `Solid3d` / `MASSPROP` Status |
| :--- | :--- | :---: | :---: | :--- |
| `rectangular_plate` | `100 x 60 x 5` | `30,000.0000` | **PASS** (`TestA`, `TestZJ`) | **DEFERRED** (`MT-13`, `MT-14`) |
| `rectangular_plate` (non-default) | `135 x 75 x 7` | `70,875.0000` | **PASS** (`FakeCadService` / M4) | **DEFERRED** (`MT-14`) |
| `mounting_plate` (4-corner symmetric) | `100 x 60 x 5`, `4 x Ø8`, `offset=10` | `28,994.6904` | **PASS** (`TestF`, `TestZJ`) | **DEFERRED** (`MT-15`) |
| `mounting_plate` (explicit holes) | `100 x 60 x 5`, `(15,15),(75,10),(40,45),(85,45)` | `28,994.6904` | **PASS** (`HoleLayoutResolver` + bounds) | **DEFERRED** (`MT-22` / Day 5 manual) |
| `box` | `100 x 60 x 40` -> `h=50` | `240,000.0000` -> `300,000.0000` | **PASS** (`TestB`, `TestZJ`) | **DEFERRED** (`MT-16`) |
| `cylinder` | `R=20 x H=50` | `62,831.8531` | **PASS** (`TestD`, `TestE`, `TestZJ`) | **DEFERRED** (`MT-17`) |
| `l_bracket` | `L=80, W=50, H=60, t=5` | `33,750.0000` | **PASS** (`TestJ`, `TestZJ`) | **DEFERRED** (`MT-18`) |
| `circular_flange` | `OD=100, ID=40, t=10, 4xØ8 PCD=75` | `63,962.8264` | **PASS** (`TestS`, `TestZG`, `TestZJ`) | **DEFERRED** (`MT-19`) |

---

## 2. Regenerated Safety, Transform & Tracking Guards

- **Transaction Rollback & Destruction Guard**: `TransactionHelper` locks drawing and commits strictly after replacement `Solid3d` passes validation before erasing previous entity; `CadErrorCodes.MissingEntity` handled safely (`TestZL`).
- **Placement Matrix Preservation**: Supports 3D translation and Z-axis planar rotation (`TestZH`, `TestZL`), rejecting reflections (`det < 0`), non-unit scaling, and out-of-plane tilt cleanly.
- **Entity & XData Tracking**: `OperationId` and hoisted `recordedDesignId` preserved across full and material-only (`1e-6 mm` rounded signature) regenerations (`BUG-M2-002/004/005`).
- **Registered AutoCAD Commands Verified in Source (`14`)**: `DESIGNSIM`, `DSLINE`, `DSRECTANGLE`, `DSCIRCLE`, `CREATEBOX`, `DSCYLINDER`, `DSEXTRUDE`, `DSBOOLEAN`, `DSPLATE`, `DSMOUNTINGPLATE`, `DSLBRACKET`, `DSFLANGE`, `DSREGENERATE`, `DSEXPORT`.
