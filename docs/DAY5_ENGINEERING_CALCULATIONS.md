# DesignSim AI — Day 5 Deterministic Engineering Calculations & Material Reference

**Modules**: [calculations.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/engineering/calculations.py), [materials.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/engineering/materials.py)  
**Precondition**: Invokes `validate_design_specification(spec)` first; invalid specs raise `EngineeringValidationError` (HTTP `422 ENGINEERING_VALIDATION_FAILED`).

---

## 1. Material Density Registry

| Material Key / Alias | Nominal Density (`kg/m³`) | Conversion Factor to `g/cm³` (`mm³ → g`) |
| :--- | :---: | :---: |
| `aluminium` / `aluminum` | `2,700` | `0.00270` |
| `mild_steel` / `steel` | `7,850` | `0.00785` |
| `stainless_steel` | `8,000` | `0.00800` |
| `copper` | `8,960` | `0.00896` |
| `brass` | `8,500` | `0.00850` |
| `titanium` | `4,500` | `0.00450` |
| `abs_plastic` / `abs` | `1,040` | `0.00104` |

*(Unknown materials yield `material_density_kg_m3 = null`, `estimated_mass_grams = null`, and a clear assumption note instead of fabricating density.)*

---

## 2. Analytical Formulas & Verified Fixtures

- **`rectangular_plate` / `box`**: $V_{\text{net}} = L \cdot W \cdot T$ (or $L \cdot W \cdot H$).
- **`mounting_plate`**: $V_{\text{net}} = L \cdot W \cdot T - n \cdot \pi \cdot (d_h/2)^2 \cdot T$.
- **`cylinder`**: $V_{\text{net}} = \pi \cdot (d/2)^2 \cdot H$.
- **`l_bracket`**: Extruded L-profile area $((L \cdot T) + (H - T) \cdot T) \cdot W$.
- **`circular_flange`**: $\pi \cdot ((OD/2)^2 - (ID/2)^2) \cdot T - n_{\text{bolt}} \cdot \pi \cdot (d_{\text{bolt}}/2)^2 \cdot T$.

### Observed Reference Test Results (Verified via Pytest & Benchmark)

| Fixture | Model Type & Inputs (mm) | Material | Analytical Net Volume (`mm³`) | Estimated Mass (`g`) |
| :--- | :--- | :--- | :---: | :---: |
| `CALC-02` | `mounting_plate` $120 \times 80 \times 6$, 4×$\varnothing 8$ | `aluminium` | `56,393.6284` | `152.26` |
| `CALC-03` | `mounting_plate` $100 \times 60 \times 8$, 4×$\varnothing 8$ | `aluminium` | `46,391.5046` | `125.26` |
| `CALC-05` | `cylinder` $\varnothing 40 \times 50$ | `copper` | `62,831.8531` | `562.97` |
| `CALC-06` | `l_bracket` $80 \times 50 \times 60$, $t=5$ | `stainless_steel` | `33,750.0000` | `270.00` |
| `CALC-07` | `circular_flange` $OD=120, ID=40, t=10$, 6×$\varnothing 8$ | `steel` | `97,515.0360` | `765.49` |

All analytical results match mathematical exactness within floating-point tolerance (`< 1e-4 mm³`) and explicitly document scope boundaries (**no FEA, no stress/deflection, no thermal simulation**).
