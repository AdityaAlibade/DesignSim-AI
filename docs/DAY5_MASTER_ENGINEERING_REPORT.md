# DesignSim AI — Day 5 Master Engineering Validation & Calculations Report

**Modules**: [validator.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/engineering/validator.py), [unit_converter.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/engineering/unit_converter.py), [materials.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/engineering/materials.py), [calculations.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/engineering/calculations.py)  
**Test Proof**: `15 / 15` Validation + `10 / 10` Reference Calculations passing in [day5_backend_benchmark.json](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/tests/benchmarks/results/day5_backend_benchmark.json) & `126` Pytest cases.

---

## 1. Deterministic Engineering Validation Coverage

- **Rejected Invalid Cases (`VAL-07`..`VAL-15`)**: Negative thickness/dimensions, `edge_offset` hole overlap/boundary breach, colliding `hole_positions`, `inner_diameter >= outer_diameter` on flange, `l_bracket` `thickness >= length/height`, alias contradictions (`thickness != height`, `inner_diameter != bore_diameter`, `radius*2 != diameter`), `hole_count=0` with non-empty `hole_positions`, NaN/Infinity/boolean values.
- **Unit Normalization**: Canonical conversion from `cm`, `m`, `in`, `inch` to `mm` without double-scaling (`VAL-02`: `12 cm -> 120.0 mm`).

---

## 2. Independently Verified Volume & Mass Results

| Geometry & Inputs | Material (`kg/m³`) | Analytical Net Volume (`mm³`) | Theoretical Mass (`g`) | Verification Status |
| :--- | :--- | :---: | :---: | :--- |
| Plate `100 x 60 x 5` | Aluminium (`2,700`) | `30,000.0000` | `81.0000` | **PASS** (C# Live HTTP & Pytest) |
| Mounting Plate `100 x 60 x 5`, `4xØ8@10` | Aluminium (`2,700`) | `28,994.6904` | `78.2857` | **PASS** (`CALC-10` brass / C# Live HTTP Al) |
| Mounting Plate `100 x 60 x 8`, `4xØ8@10` | Aluminium (`2,700`) | `46,391.5046` | `125.2571` | **PASS** (`CALC-03`, Day 5 M4 fixture) |
| Mounting Plate `120 x 80 x 6`, `4xØ8@10` | Aluminium (`2,700`) | `56,393.6284` | `152.2628` | **PASS** (`CALC-02`, Day 5 M4 fixture) |
| Cylinder `R=20, H=50` | Aluminium (`2,700`) | `62,831.8531` | `169.6460` | **PASS** (C# Live HTTP & `CALC-05` Cu) |
| L-Bracket `80 x 50 x 60 x 5` | Stainless Steel (`8,000`) | `33,750.0000` | `270.0000` | **PASS** (`CALC-06`, C# Live HTTP Al `91.125g`) |
| Circular Flange `OD=120, ID=40, t=10, 6xØ8` | Steel (`7,850`) | `97,515.0360` | `765.4930` | **PASS** (`CALC-07`) |

*(All analytical outputs declare non-FEA theoretical assumptions.)*
