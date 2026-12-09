# DesignSim AI — Day 6 Engineering Calculations Report

**Owner**: Pushp Tandekar (Member 4)  
**Source Modules**: [calculations.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/engineering/calculations.py), [materials.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/engineering/materials.py)

---

## 1. Verified Reference Formulas & Fixture Accuracy (`CALC-01`–`CALC-15`, `test_calculations.py`)

| Geometry / Fixture | Formula Verified | Reference Volume (`mm³`) | Material & Nominal Density (`kg/m³`) | Expected Mass (`g`) | Verified Result |
|---|---|---:|---|---:|---|
| **Rectangular Plate** (`100x60x5`) | `L * W * T` | `30,000.0000` | `aluminium` (`2700`) | `81.0000` | **PASS** (`< 1e-4`) |
| **Reference Plate** (`135x75x7`) | `L * W * T` | `70,875.0000` | `aluminium` (`2700`) | `191.3625` | **PASS** (`< 1e-4`) |
| **Mounting Plate** (`100x60x5, 4xØ8`) | `(L*W - n*pi*r²) * T` | `28,994.6904` | `aluminium` (`2700`) / `steel` (`7850`) | `78.2857` / `227.6083` | **PASS** (`< 1e-4`) |
| **Box** (`100x60x40`) | `L * W * H` | `240,000.0000` | `aluminium` (`2700`) | `648.0000` | **PASS** (`< 1e-4`) |
| **Cylinder** (`R=20, H=50`) | `pi * r² * H` | `62,831.8531` | `aluminium` (`2700`) | `169.6460` | **PASS** (`< 1e-4`) |
| **L-Bracket** (`80x50x60x5`) | `W * T * (L + H - T)` | `33,750.0000` | `aluminium` (`2700`) | `91.1250` | **PASS** (`< 1e-4`) |
| **Circular Flange** (`OD=100, ID=40, t=10, 4x8`) | `pi * T * (R_o² - R_i² - n*r_b²)` | `63,962.8264` | `aluminium` (`2700`) | `172.6996` | **PASS** (`< 1e-4`) |
| **Hollow Cylinder** (`60x30x50`) | `pi * H * (R_o² - R_i²)` | `106,028.7521` | `titanium` (`4500`) | `477.1294` | **PASS** (`< 1e-3`) |
| **Circular Plate** (`D=100, t=10, d=20`) | `pi * T * (R² - r_h²)` | `75,398.2237` | `stainless_steel` (`8000`) | `603.1858` | **PASS** (`< 1e-3`) |
| **Additional Materials & Unknown** | `V * rho / 1e6` (`g`), `/ 1e9` (`kg`) | `copper` (`8960`), `brass` (`8500`), `abs_plastic` (`1040`), `unspecified` -> `mass=None` | Verified | Exact | **PASS** |

*Engineering honesty guarantee*: Theoretical calculations exclude FEA, stress, fatigue, and safety-factor claims, and return `estimated_mass_grams = None` when material is unknown/unspecified.
