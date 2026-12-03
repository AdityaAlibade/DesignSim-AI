# DesignSim AI — Deterministic Engineering Validation & Calculation Rules

**Source Modules**: `backend/app/engineering/validator.py`, `backend/app/engineering/calculations.py`, `backend/app/engineering/materials.py`, `backend/app/engineering/unit_converter.py`  
**Alignment**: Identical conventions to Member 2 (`plugin/DesignSim.CadEngine/Utilities/GeometryValidator.cs` & `GeometryVolumeCalculator`).

---

## 1. Coordinate & Unit Conventions
- **Canonical Unit**: All validated dimensions and analytical calculations use **millimetres ($\text{mm}$)**, areas in **$\text{mm}^2$**, volumes in **$\text{mm}^3$**, densities in **$\text{kg/m}^3$**, and masses in **$\text{g}$**.
- **Conversion Factors**: `mm = 1.0`, `cm = 10.0`, `m = 1000.0`, `in` / `inch = 25.4`. Double conversion is prevented when `units == "mm"`.
- **Plate / L-Bracket Origin**: Corner at $(0, 0, 0)$ extending along $+X$ (`length`), $+Y$ (`width`), and $+Z$ (`thickness` / `height`).
- **Cylinder / Flange Origin**: Bottom circular face center at $(0, 0, 0)$ extending upward along $+Z$.

---

## 2. Modeling Limits & Validation Constraints
- **General Constraints**: All dimensions must be finite, non-boolean numbers strictly $> 0\text{ mm}$ and $\le 100,000.0\text{ mm}$ (`MAX_DIMENSION_MM`), with `MAX_HOLE_COUNT = 64` and `GEOMETRY_TOLERANCE_MM = 1e-6`.
- **`rectangular_plate` / `box`**: Requires `length`, `width`, `thickness`.
- **`mounting_plate`**:
  - Requires `length`, `width`, `thickness`.
  - When `hole_count > 0`, requires `hole_diameter > 0`.
  - **`hole_positions` Precedence**: If explicit `[{"x": x, "y": y}]` points are given, count must match `hole_count`; if `edge_offset` is also present, `hole_positions` takes precedence with a non-blocking warning.
  - **4-Corner Symmetric Layout**: For `hole_count == 4` without `hole_positions`, requires $0 < \text{edge\_offset} < \min(\text{length}, \text{width}) / 2$ generating $(d, d)$, $(L - d, d)$, $(L - d, W - d)$, $(d, W - d)$ where $d$ is distance from hole **centre** to adjacent edges.
  - **Boundary & Overlap**: Every hole center $(x, y)$ with radius $r$ must satisfy $x - r > 0$, $x + r < L$, $y - r > 0$, $y + r < W$; every pair must have center distance $> r_i + r_j + \text{tol}$ (rejects duplicates, tangent holes, and overlapping holes).
- **`cylinder`**: Requires `height > 0` and (`radius > 0` or `diameter > 0`). If both `radius` and `diameter` are supplied, requires $|\text{diameter} - 2 \cdot \text{radius}| \le 10^{-4}\text{ mm}$.
- **`l_bracket`**: Requires `length`, `width`, `height`, `thickness > 0` with `thickness < length` and `thickness < height`.
- **`circular_flange`**: Requires $0 < D_{\text{inner}} < D_{\text{outer}}$ and $t > 0$. With bolt holes ($N > 0$): $D_{\text{pcd}} - D_b > D_{\text{inner}}$, $D_{\text{pcd}} + D_b < D_{\text{outer}}$, and chord $D_{\text{pcd}} \sin(\pi / N) > D_b$.

---

## 3. Analytical Volume & Mass Equations

- **Rectangular Plate / Box**: $V = L \cdot W \cdot T$
- **Mounting Plate ($N$ through-holes)**: $V_{\text{net}} = L W T - N \pi \left(\frac{D_h}{2}\right)^2 T$
- **Cylinder**: $V = \pi r^2 H$ (where $r = D / 2$ if diameter given)
- **90° L-Bracket**: $V = L W T + H W T - T^2 W = W \cdot T \cdot (L + H - T)$
- **Circular Flange**: $V_{\text{net}} = \pi (R_o^2 - R_i^2) T - N \pi \left(\frac{D_b}{2}\right)^2 T$
- **Physical Mass**:
  $$M_{\text{g}} = \frac{V_{\text{net, mm}^3} \cdot \rho_{\text{kg/m}^3}}{1,000,000}, \qquad M_{\text{kg}} = \frac{M_{\text{g}}}{1000}$$

### Nominal Material Density Reference Catalog (`materials.py`)
| Identifier | Normalized Name | Nominal Density ($\text{kg/m}^3$) |
|---|---|---:|
| `aluminium`, `aluminum` | `aluminium` | `2,700` |
| `steel`, `mild_steel` | `mild_steel` | `7,850` |
| `stainless_steel` | `stainless_steel` | `8,000` |
| `copper` | `copper` | `8,960` |
| `brass` | `brass` | `8,500` |
| `titanium` | `titanium` | `4,500` |

- `unspecified`, `plastic`, and unknown alloys return `density = null` and `estimated_mass_grams = null` with a non-blocking warning (no invented density).

---

## 4. Reference Test Cases
- Plate `100 × 60 × 5 mm`: `30,000.0 mm³` | Plate `135 × 75 × 7 mm`: `70,875.0 mm³`
- Mounting Plate `100 × 60 × 5 mm`, 4×Ø`8 mm` @ `10 mm` (aluminium): `28,994.690351 mm³`, `78.285664 g`
- Mounting Plate `120 × 80 × 8 mm`, 4×Ø`10 mm` @ `15 mm` (steel): `74,286.725877 mm³`, `583.150798 g`
- Cylinder `R=20, H=50 mm`: `62,831.853072 mm³` | Cylinder `D=30, H=40 mm`: `28,274.333882 mm³`
- L-Bracket `80 × 50 × 60 × 5 mm` (aluminium): `33,750.0 mm³`, `91.125 g`

---

## 5. Non-Blocking Warnings & Engineering Limitations
- Non-blocking warnings surface for: `thickness < 0.5 mm`, plate/cylinder aspect ratio `> 50:1`, tight edge clearance `< 1.5 mm`, both `hole_positions` and `edge_offset` supplied, and missing/unknown material density.
- **Explicit Scope Boundary**: Geometric feasibility and nominal-density mass calculations do **not** constitute FEA, stress/load-bearing verification, fatigue analysis, or CAM/manufacturing certification.
