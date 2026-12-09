# DesignSim AI — Demonstration Engineering Sketch Fixtures

> **Integrity Notice**: All PNG fixtures in this directory are **synthetic test sketches** copied from `test-data/sketches/` and `test-data/ai/sketches/`. They must NEVER be represented as independently captured real-world photographs. Live accuracy results below reflect actual Day 6 `ollama` (`gemma4:latest`) benchmark measurements.

| Fixture | Model Expected | Dimensions Expected | Expected Status & Missing | Actual Day 6 Live `gemma4:latest` Outcome |
|---|---|---|---|---|
| [rectangular_plate_dimensioned.png](file:///c:/Users/aliba/Desktop/DesignSim-AI/examples/sketches/rectangular_plate_dimensioned.png) | `rectangular_plate` | `L=100, W=60, t=5 mm` | `ready`, `missing=[]` | **PASS** (`ready`, `100x60x5`, `30,000 mm³`) |
| [mounting_plate_dimensioned.png](file:///c:/Users/aliba/Desktop/DesignSim-AI/examples/sketches/mounting_plate_dimensioned.png) | `mounting_plate` | `L=100, W=60, t=5, 4xØ8@10` | `ready`, `missing=[]` | **PASS** (`ready`, `28,994.6904 mm³`) |
| [l_bracket_dimensioned.png](file:///c:/Users/aliba/Desktop/DesignSim-AI/examples/sketches/l_bracket_dimensioned.png) | `l_bracket` | PNG shows `leg1=80, leg2=50, W=60, t=5` | Discrepancy vs `W=50, H=60` spec | Honest `needs_clarification` (`width=60, t=5`; no guessing) |
| [missing_thickness.png](file:///c:/Users/aliba/Desktop/DesignSim-AI/examples/sketches/missing_thickness.png) | `rectangular_plate` | `L=100, W=60, t=null` | `needs_clarification`, `["thickness"]` | **PASS** (`missing=["thickness"]`, CAD blocked) |
| [handwritten_dimensions.png](file:///c:/Users/aliba/Desktop/DesignSim-AI/examples/sketches/handwritten_dimensions.png) | `rectangular_plate` | Synthetic handwritten `L=100, W=60, t=5` | `ready` | **PASS** (`ready`, `100x60x5` — synthetic handwritten) |
| [conflicting_dimensions.png](file:///c:/Users/aliba/Desktop/DesignSim-AI/examples/sketches/conflicting_dimensions.png) | `rectangular_plate` | Conflict `L=100` vs `120` | `needs_clarification`, `["length"]` | **PASS** (Fixed in Day 6: `V07` safely asks length) |
| [unsupported_geometry.png](file:///c:/Users/aliba/Desktop/DesignSim-AI/examples/sketches/unsupported_geometry.png) | `unsupported` | Unrecognizable abstract geometry | `unsupported`, `CAD blocked` | **PASS** (Zero fallback box generated) |
