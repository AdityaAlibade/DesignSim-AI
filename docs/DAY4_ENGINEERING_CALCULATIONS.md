# DesignSim AI — Day 4 Engineering Calculations & Analytical Reference

**Author**: Member 4 — Pushp Tandekar  
**Implementation**: [calculations.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/engineering/calculations.py), [materials.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/engineering/materials.py)  
**Test Verification**: [test_calculations.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/tests/test_calculations.py), [test_day4_member4_persistence.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/tests/test_day4_member4_persistence.py)

---

## 1. Closed-Form Geometric Formulas (All Units Normalized to mm)

| Model Type | Cross-Sectional / Base Area ($\text{mm}^2$) | Gross Volume ($\text{mm}^3$) | Removed Volume ($\text{mm}^3$) | Net Volume ($\text{mm}^3$) |
| :--- | :--- | :--- | :--- | :--- |
| `rectangular_plate` / `box` | $L \times W$ | $L \times W \times T$ | $0$ | $L \times W \times T$ |
| `mounting_plate` | $L \times W$ | $L \times W \times T$ | $N \times \pi \left(\frac{d}{2}\right)^2 T$ | $V_{\text{gross}} - V_{\text{removed}}$ |
| `cylinder` | $\pi r^2$ | $\pi r^2 H$ | $0$ | $\pi r^2 H$ |
| `l_bracket` | $L \times W$ | $W \times T \times (L + H - T)$ | $0$ | $V_{\text{gross}}$ |
| `circular_flange` | $\pi (R_{\text{out}}^2 - R_{\text{in}}^2)$ | $\pi R_{\text{out}}^2 T$ | $\pi R_{\text{in}}^2 T + N \pi \left(\frac{d_b}{2}\right)^2 T$ | $V_{\text{outer}} - V_{\text{removed}}$ |

Unit conversions:
- $V_{\text{cm}^3} = V_{\text{net}} / 1000.0$
- $m_{\text{grams}} = V_{\text{net}} \times \rho_{\text{kg/m}^3} \times 10^{-6}$
- $m_{\text{kg}} = m_{\text{grams}} / 1000.0$

---

## 2. Nominal Material Catalog (`materials.py`)

Only canonical engineering materials with well-defined nominal densities return non-null masses. Broad/unspecified materials (`unspecified`, `unknown`, `none`, generic `plastic`) intentionally return `estimated_mass_grams = None` with zero density invention.

| Canonical Material | Accepted Aliases | Nominal Density ($\text{kg/m}^3$) |
| :--- | :--- | :--- |
| `aluminium` | `aluminium`, `aluminum` | `2700.0` |
| `mild_steel` | `mild_steel`, `steel` | `7850.0` |
| `stainless_steel` | `stainless_steel` | `8000.0` |
| `copper` | `copper` | `8960.0` |
| `brass` | `brass` | `8500.0` |
| `titanium` | `titanium` | `4500.0` |
| `abs_plastic` | `abs_plastic`, `abs` | `1040.0` |

---

## 3. Verified Reference Test Cases (Day 3 & Day 4 Live + Offline Parity)

| Reference Design | Parameters (mm) | Material | Gross ($\text{mm}^3$) | Net ($\text{mm}^3$) | Mass ($\text{g}$) |
| :--- | :--- | :--- | :--- | :--- | :--- |
| Rectangular Plate | $100 \times 60 \times 5$ | `aluminium` | `30,000.0000` | `30,000.0000` | `81.0000` |
| Mounting Plate | $100 \times 60 \times 5$, $4 \times \varnothing 8$ @ `10` | `aluminium` | `30,000.0000` | `28,994.6904` | `78.2857` |
| Cylinder | $r=20, H=50$ | `aluminium` | `62,831.8531` | `62,831.8531` | `169.6460` |
| L-Bracket | $80 \times 50 \times 60 \times 5$ | `aluminium` | `33,750.0000` | `33,750.0000` | `91.1250` |
| Modified Plate ($t=8$) | $100 \times 60 \times 8$, $4 \times \varnothing 8$ @ `10` | `aluminium` | `48,000.0000` | `46,391.5046` | `125.2571` |
| Steel Material Update | $100 \times 60 \times 8$, $4 \times \varnothing 8$ @ `10` | `mild_steel` | `48,000.0000` | `46,391.5046` | `364.1733` |

*Scope Note*: Analytical values represent theoretical parametric volumes/masses for nominal materials; they explicitly exclude AutoCAD native B-Rep `MASSPROP` measurements and exclude structural/FEA load or fatigue certifications.
