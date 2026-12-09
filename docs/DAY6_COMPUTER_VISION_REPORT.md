# DesignSim AI — Day 6 Computer Vision & Sketch Interpretation Report

**Owner**: Member 3 — Pawan Ghule  
**Core Modules**: [image_processing.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/image_processing.py), [vision_service.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/vision_service.py)

---

## 1. Hybrid Circle & Feature Detection Fix (`BUG-M3-601`)

Before Day 6, `cv2.HoughCircles(..., param2=28, minRadius=4, maxRadius=min(h,w)//2)` emitted `27–117` false circles on bitmap dimension text characters (`0`, `6`, `8`) and border edges, causing `possible_model_type` to wrongly suggest `mounting_plate` on plain rectangular plates (`synthetic_conflicting_dims_sketch.png`, `synthetic_rect_plate_100x60x5.png`).

Day 6 replaces this with a two-stage pixel detector in `detect_sketch_features`:
1. **Closed Circular Contours**: `area >= 120`, `circularity >= 0.80`, `radius >= 9 px` (cleanly skips small text glyphs).
2. **Edge-Verified HoughCircles Complement**: `param2=42`, `minRadius=9`, accepting only candidates with `>= 80%` perimeter support on `5x5` dilated Canny edges and center deduplication (`>= max(12, rad)` px).

### Verified Feature Extraction Table (`12/12` PNG Fixtures)

| Fixture | Baseline Circles Detected | Day 6 Post-Fix Circles | `possible_model_type` | Pixel-to-mm Guessing |
|---|---:|---:|---|---|
| `synthetic_rect_plate_100x60x5.png` | `40` | **`0`** | `rectangular_plate` | `False` |
| `synthetic_rect_plate_no_thickness.png` | `42` | **`0`** | `rectangular_plate` | `False` |
| `synthetic_conflicting_dims_sketch.png` | `74` | **`0`** | `rectangular_plate` | `False` |
| `synthetic_l_bracket_80x50x60x5.png` | `75` | **`0`** | `l_bracket` | `False` |
| `synthetic_mounting_plate_sketch.png` | `27` | **`4`** | `mounting_plate` | `False` |
| `synthetic_dimensioned_mounting_plate.png` | `117` | **`4`** | `mounting_plate` | `False` |
| `synthetic_explicit_holes_mounting_plate.png` | `51` | **`4`** | `mounting_plate` | `False` |
| `synthetic_no_dimensions_sketch.png` | `12` | **`4`** | `mounting_plate` | `False` |
| `synthetic_handwritten_style_plate.png` | `2` | **`0`** | `rectangular_plate` | `False` |
| `synthetic_ambiguous_thickness_blur.png` | `2` | **`0`** | `rectangular_plate` | `False` |
| `synthetic_blank_canvas.png` | `0` | **`0`** | `None` (blank reject) | `False` |
| `synthetic_unrecognizable_sketch.png` | `43` | **`0`** | `None` | `False` |

---

## 2. Live Multimodal Sketch Results (`day6-v3.0`, `gemma4:latest`)

- **Digital Sketches (`n=12`)**: **`83.33%` (`10/12`)** (improved from Day 5 `66.67%` `8/12`; `V07` conflicting edge dims & `V13` mounting plate both passed).
- **Synthetic Handwritten-Style (`n=1`)**: `100.0%` (`1/1`, `V05`) — *strictly synthetic fixture baseline; unconstrained camera photos still require manual AutoCAD verification*.
- **Degraded Blur & Blank Canvas Guards (`n=2`)**: `100.0%` (`2/2`; blank canvas rejected in `4.2 ms`).
- **Multimodal Transfer Bound**: `VisionService` bounds longest edge at `1280 px` for vision transfer (`2400x1600 -> 1280x853` verified) while keeping `preprocessed.original_bgr` bit-identical.
