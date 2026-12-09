# DesignSim AI — Day 6 Engineering Validation Report

**Owner**: Pushp Tandekar (Member 4)  
**Source Module**: [validator.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/engineering/validator.py) & [unit_converter.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/engineering/unit_converter.py)

---

## 1. Frozen Deterministic Coverage (`9` Shapes, `20` Benchmark Cases `VAL-01`–`VAL-20`)

- **Canonical Units**: Normalizes `mm`, `cm` (`10x`), `m` (`1000x`), `in` / `inch` (`25.4x`) to canonical `mm` without double-converting.
- **Numeric Bounds & Type Guards**: Rejects `<= 0` dimensions, `> 100,000 mm` dimensions, `NaN`, `+/-Inf`, booleans, non-integer/negative hole counts, and `> 64` holes (`VAL-16`–`VAL-18`, `test_day6_all_material_densities_and_numeric_edge_guards`).
- **Contradictory Alias Checks**: Rejects `thickness != height` on plates/cylinders/hollow_cylinders, `bore_diameter != inner_diameter`, `diameter != outer_diameter`, `diameter != 2 * radius`, and `hole_count=0` paired with explicit `hole_positions`.
- **Hole Boundary & Overlap Checks (`resolve_hole_centers`)**:
  - Explicit `hole_positions` (`(15,15),(75,10),(40,45),(85,45)`) take precedence over `edge_offset`.
  - Rejects holes breaching/touching plate perimeter (`clearance <= 1e-6`) or overlapping (`center_dist <= 2 * radius`).
  - L-bracket enforces `thickness < length` and `thickness < height`; `circular_flange` enforces `inner < outer`, bore clearance, outer rim clearance, and chord spacing (`pcd * sin(pi / n) > bolt_dia`).
- **Invalid CAD Authorization Rate**: **`0 / 20`** (`0.0%` — zero invalid specs allowed to return `valid=True` or `status="ready"`).
