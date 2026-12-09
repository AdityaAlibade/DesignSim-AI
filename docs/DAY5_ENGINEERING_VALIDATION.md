# DesignSim AI — Day 5 Deterministic Engineering Validation

**Module**: [validator.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/engineering/validator.py) & [unit_converter.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/engineering/unit_converter.py)  
**Zero-AI Policy**: All normalization and physical checks are 100% deterministic Python math.

---

## 1. Unit Normalization Pipeline

- Canonical unit: `mm` (`UNIT_TO_MM_FACTOR`: `mm=1.0`, `cm=10.0`, `m=1000.0`, `in=25.4`, `inch=25.4`).
- Unsupported units raise `ValueError` → structured validation error (`valid=false`).
- Already-canonical (`units == "mm"`) returns early to eliminate double-scaling risk.
- Both scalar linear fields and explicit `hole_positions[{x, y}]` arrays are scaled in one atomic pass.

---

## 2. Global & Per-Shape Engineering Rules

- **Finite & Bounds Guards**: Rejects `NaN`, `±inf`, `<= 0`, and values exceeding `MAX_DIMENSION_MM = 100,000.0` mm (`MAX_HOLE_COUNT = 64`).
- **Day 5 Parameter Alias Conflict Guards (`BUG-M4-003`)**:
  - `rectangular_plate` & `mounting_plate`: rejects `thickness != height` when both supplied (`GEOMETRY_TOLERANCE_MM = 1e-6`).
  - `cylinder`: rejects `height != thickness` AND `diameter != 2 * radius` (`1e-4` tol).
  - `circular_flange`: rejects `outer_diameter != diameter`, `inner_diameter != bore_diameter`, `thickness != height`, `bolt_hole_count != hole_count`, `bolt_hole_diameter != hole_diameter`.
  - `mounting_plate` holes: rejects `hole_count = 0` paired with non-empty `hole_positions`, mismatched `len(hole_positions) != hole_count`, missing placement rules (`hole_count = 1` without `hole_positions` or `hole_count = 4` without `edge_offset`/`hole_positions`), out-of-bounds holes, overlapping holes, and negative `edge_offset`.
- **Wall/Geometric Bounds**:
  - `l_bracket`: `thickness < length` and `thickness < height`.
  - `circular_flange`: `inner_diameter < outer_diameter`; bolt circle (`bolt_circle_diameter ± bolt_hole_diameter`) must stay strictly inside `(inner_diameter, outer_diameter)` and maintain non-overlapping inter-hole spacing around the bolt circle.
- **Advisory Non-Blocking Warnings**: Thin wall `< 0.5 mm`, high aspect ratio `> 50:1`, tight clearance `< 1.5 mm`, or unknown custom materials.
