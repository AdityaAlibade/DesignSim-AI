# DesignSim AI — Day 6 Native Geometry Verification & Reference Matrix

**Owner**: Member 2 (Aditya Alibade) & Master Geometry Audit  
**Detailed Engine Report**: [DAY6_GEOMETRY_VERIFICATION_REPORT.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/DAY6_GEOMETRY_VERIFICATION_REPORT.md)

---

## 1. Frozen Reference Geometry Formulas & Tolerance

Agreed engineering tolerance: $\text{Tol} = \max(0.01\text{ mm}^3, V_{\text{expected}} \times 0.00001)$.

| Reference Part | Canonical Dimensions | Independent Expected Volume (`mm³`) | Expected Aluminium Mass (`g`, `2700 kg/m³`) | Host-Independent `CadEngine.Tests` | Native AutoCAD `Solid3d` & `MASSPROP` |
|---|---|---:|---:|---|---|
| **Rectangular Plate** | `100 x 60 x 5 mm` | `30,000.0000` | `81.0000` | **PASS** | `PENDING MANUAL` (`MT-033`) |
| **Ref 135x75x7 Plate** | `135 x 75 x 7 mm` | `70,875.0000` | `191.3625` | **PASS** | `PENDING MANUAL` (`MT-013`) |
| **Mounting Plate** | `100 x 60 x 5 mm`, `4xØ8 @ 10 mm` (`(10,10),(90,10),(90,50),(10,50)`) | `28,994.6903509` | `78.2856639` | **PASS** | `PENDING MANUAL` (`MT-034, 040`) |
| **Explicit-Hole Plate** | `100 x 60 x 5 mm`, `4xØ8 @ (15,15),(75,10),(40,45),(85,45)` | `28,994.6903509` | `78.2856639` | **PASS** (`TestZF`) | `PENDING MANUAL` (`MT-041`) |
| **Box** | `100 x 60 x 40 mm` | `240,000.0000` | `648.0000` | **PASS** | `PENDING MANUAL` (`MT-035`) |
| **Cylinder** | `R = 20 mm, H = 50 mm` | `62,831.8530718` | `169.6460033` | **PASS** | `PENDING MANUAL` (`MT-036`) |
| **L-Bracket** | `L = 80, W = 50, H = 60, T = 5 mm` | `33,750.0000` | `91.1250` | **PASS** | `PENDING MANUAL` (`MT-037`) |
| **Circular Flange** | `OD = 100, ID = 40, t = 10 mm, 4xØ8 @ PCD 75 mm` | `63,962.8264286` | `172.6996314` | **PASS** (`TestZG`) | `PENDING MANUAL` (`MT-038`) |

- **Regeneration, Placement, Identity & Export**: Atomic rollback on invalid specs (`TransactionHelper`), rigid `Z`-rotation & translation preservation + tilt/scale rejection (`PlacementValidator`), durable AutoCAD handle tracking (`ObjectId` not stored cross-session), and isolated `Wblock` `.dwg`/`.dxf` path guards (`ExportPathValidator`) are **verified in C# source & `41/41` `CadEngine.Tests`** (`Release|x64`). Day 1 regression commands (`DSLINE`, `DSRECTANGLE`, `DSCIRCLE`, `CREATEBOX`, `DSCYLINDER`, `DSEXTRUDE`, `DSBOOLEAN`, `DESIGNSIM`) remain intact (`12` unique `[CommandMethod]`s audited) and are scheduled for native desktop verification (`MT-103`–`MT-109`).
