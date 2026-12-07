# DesignSim AI — Day 4 Engineering Validation Specification

**Author**: Member 4 — Pushp Tandekar  
**Implementation**: [validator.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/engineering/validator.py), [unit_converter.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/engineering/unit_converter.py)  
**Shared Parity**: Matches C# Member 2 (`DesignSpecification`, `CadParameterMapper`) and Member 3 schema sanitizer rules.

---

## 1. Zero-LLM Deterministic Validation Guarantee

All geometry checks run strictly in Python without calling any LLM. Invalid, non-finite, or physically impossible parameters are rejected before persistence, CAD generation, or report generation (`HTTP 422 ENGINEERING_VALIDATION_FAILED`).

### Global Numeric & Modeling Bounds
- **Supported model types** (`SUPPORTED_MODEL_TYPES`): `rectangular_plate`, `mounting_plate`, `box`, `cylinder`, `l_bracket`, `circular_flange`.
- **Upper modeling limit**: `MAX_DIMENSION_MM = 100,000.0` mm (`100 m`).
- **Maximum holes**: `MAX_HOLE_COUNT = 64` per plate/flange.
- **Geometric tolerance**: `GEOMETRY_TOLERANCE_MM = 1e-6` mm.
- **Type & finiteness guards**: Booleans, `NaN`, `+Inf`, `-Inf`, `<= 0` linear/diameter values, extra fields, and fractional hole counts are rejected at schema/validator boundary.
- **Unit normalization** ([unit_converter.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/engineering/unit_converter.py)): `cm` (`x10`), `m` (`x1000`), `in`/`inch`/`inches` (`x25.4`), `ft` (`x304.8`) convert cleanly to `mm`. Unrecognized units reject safely.

---

## 2. Model-Specific Geometric Rules & Manufacturability Warnings

### Plates (`rectangular_plate`, `mounting_plate`) & `box`
- Requires `length > 0`, `width > 0`, `thickness > 0` (note: `box` supports canonical `height` -> normalized alongside `thickness`).
- **Hole resolution** (`resolve_hole_centers`):
  - If `hole_positions` is supplied AND `hole_count > 0`, `len(hole_positions)` must equal `hole_count`. Precedence overrides `edge_offset` with an explicit warning: `"Both explicit 'hole_positions' and 'edge_offset' were provided; used explicit 'hole_positions'."`
  - Empty `hole_positions: []` with `hole_count > 0` fails cleanly.
  - Symmetric 4-corner pattern (`hole_count == 4` without explicit `hole_positions`) requires `0 < edge_offset < min(length, width) / 2.0`.
  - Non-4-corner holes without explicit `hole_positions` require explicit `hole_positions` (zero arbitrary hole placement invention).
  - **Hole containment**: Every hole must keep positive radial clearance inside plate boundaries (`x - r > 0`, `x + r < length`, `y - r > 0`, `y + r < width` in origin-centered or plate coordinates matching shared contract).
  - **Overlap / duplicate guard**: Distinct hole center distances must exceed `hole_diameter` (no overlapping or duplicate hole coordinates).
  - **Positive remaining area**: Removed circular hole area must be strictly less than plate gross area.
- **Warnings**:
  - `thickness < 0.5 mm` -> Thin-wall warning (`THIN_WALL_WARNING_MM = 0.5`).
  - `edge_clearance < 1.5 mm` or hole-to-hole ligament `< 1.5 mm` -> Tight-clearance warning (`TIGHT_CLEARANCE_WARNING_MM = 1.5`).
  - `max_dim / thickness > 50.0` -> High aspect-ratio warning (`HIGH_ASPECT_RATIO_THRESHOLD = 50.0`).

### `cylinder`
- Requires `height > 0` and either `radius > 0` or `diameter > 0`.
- If both `radius` and `diameter` are provided, validates consistency (`abs(diameter - 2 * radius) <= 1e-6`), rejecting conflicts.

### `l_bracket`
- Requires `length > 0`, `width > 0`, `height > 0`, `thickness > 0`.
- Enforces `thickness < length` and `thickness < height` so both bracket legs remain physically valid.

### `circular_flange`
- Requires `outer_diameter > 0`, `inner_diameter > 0`, `thickness > 0`, with `inner_diameter < outer_diameter` (`wall_width = (OD - ID)/2 > 0`).
- When bolt holes are present (`hole_count > 0`): requires positive `hole_diameter`, positive `bolt_circle_diameter` (`pcd`), `inner_diameter + hole_diameter < pcd < outer_diameter - hole_diameter`, and non-overlapping adjacent holes around the pitch circle (`chord_distance > hole_diameter`).

---

## 3. Honest Validation Failures vs Clarification

- Incomplete specs (`status == "needs_clarification"`, missing parameters, unsupported geometry) cannot pass `POST /validate`, `POST /analyze`, `POST /history`, or `POST /report`.
- Previously persisted historical revisions are re-validated inside `POST /designs/{id}/revisions/{rev_id}/restore` so stale or relaxed legacy data cannot silently bypass current engineering constraints.
