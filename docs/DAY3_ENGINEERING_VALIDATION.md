# DesignSim AI — Day 3 Deterministic Engineering Validation & Analysis

Reference specification for **Member 4 ([validator.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/engineering/validator.py), [calculations.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/engineering/calculations.py), [materials.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/engineering/materials.py))** synchronized with Member 2's C# CAD engine ([CadSpecificationMapper.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/Services/CadSpecificationMapper.cs)).

---

## 1. Deterministic Geometry Validation Rules

All inputs are normalized from `mm`/`cm`/`m`/`in`/`inch` to canonical millimetres via [unit_converter.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/engineering/unit_converter.py). Non-finite values (`NaN`, `Infinity`), booleans, `<= 0` linear dimensions, and values exceeding `MAX_DIMENSION_MM = 100000.0` or `MAX_HOLE_COUNT = 64` are strictly rejected (`GEOMETRY_TOLERANCE_MM = 1e-6`).

| Model Type | Required Parameters | Specific Geometric Rules | Volume Formula |
|---|---|---|---|
| `rectangular_plate` | `length`, `width`, `thickness` | All > 0 and finite | $V = L \times W \times t$ (`100×60×5 -> 30,000 mm³`) |
| `box` | `length`, `width`, `height` (or `thickness` fallback; conflict if both differ `> 1e-6`) | Aligns 1:1 with Member 2 `MapPlateOrBox` | $V = L \times W \times H$ (`100×60×40 -> 240,000 mm³`, `H=50 -> 300,000 mm³`) |
| `mounting_plate` | `length`, `width`, `thickness`, optional `hole_count`/`hole_diameter`/`edge_offset`/`hole_positions` | Supports `0` holes, `4` symmetric corners with `edge_offset`, or explicit `hole_positions` (infers `hole_count = len(hole_positions)` if `hole_count` omitted); rejects boundary breaches, duplicates, overlapping holes, `remaining_area <= 1e-6` | $V = L \cdot W \cdot t - N \cdot \pi \cdot (D_h/2)^2 \cdot t$ (`100×60×5, 4×Ø8@10 -> 28,994.690351 mm³`) |
| `cylinder` | `height`, (`radius` or `diameter`) | If both `radius` and `diameter` given, requires $\|D - 2R\| \le 10^{-4}$ mm | $V = \pi \cdot R^2 \cdot H$ (`R=20, H=50 -> 62,831.853072 mm³`) |
| `l_bracket` | `length`, `width`, `height`, `thickness` | `thickness < length - 1e-6` and `thickness < height - 1e-6` | $V = W \cdot t \cdot (L + H - t)$ (`80×50×60, t=5 -> 33,750 mm³`) |
| `circular_flange` | `outer_diameter`, `inner_diameter`/`bore_diameter`, `thickness`, optional bolt pattern | `inner_diameter < outer_diameter - 1e-6`; if `bolt_hole_count > 0`, requires positive `bolt_hole_diameter` & `bolt_circle_diameter` (`pcd - D_b > ID`, `pcd + D_b < OD`, chord clearance `> D_b`) | $V = \pi t (R_o^2 - R_i^2 - N_b r_b^2)$ (`100/40/10, 4×Ø8@70 -> 63,962.826429 mm³`) |

---

## 2. Nominal Material Density & Unit Conversion Assumptions

| Canonical Key | Aliases | Nominal Density ($\text{kg/m}^3$) | Notes |
|---|---|---:|---|
| `aluminium` | `aluminum` | `2700.0` | Nominal engineering estimate |
| `mild_steel` | `steel` | `7850.0` | Nominal carbon/mild steel |
| `stainless_steel` | `stainless steel` | `8000.0` | Nominal austenitic stainless steel |
| `copper` | — | `8960.0` | Nominal pure copper |
| `brass` | — | `8500.0` | Nominal brass alloys |
| `titanium` | — | `4500.0` | Nominal titanium alloys |
| `abs_plastic` | `abs` | `1040.0` | Explicit ABS thermoplastic |
| `unspecified` / `plastic` / unknown | — | `None` | Never fabricated; `estimated_mass_grams = None`, warning added |

**Exact Conversion Formulae**:
- $\text{volume\_cm}^3 = \text{net\_volume\_mm}^3 / 1000$
- $\text{mass\_grams} = \text{net\_volume\_mm}^3 \times \rho_{\text{kg/m}^3} \times 10^{-6}$
- $\text{mass\_kg} = \text{net\_volume\_mm}^3 \times \rho_{\text{kg/m}^3} \times 10^{-9}$
- Analytical values are explicitly labeled as theoretical CAD approximations—**never** as FEA structural safety certification.
