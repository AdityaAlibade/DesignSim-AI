# DesignSim AI — Day 6 End-to-End AI & Computer Vision Pipeline (With Captured Live Evidence)

**Owner**: Member 3 — Pawan Ghule  

---

## 1. End-to-End Dataflow Architecture

1. **Ingress Validation**: FastAPI ([generate.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/api/generate.py)) enforces upload size/extension checks (`.png`, `.jpg`, `.jpeg`), prompt length (`<= 4000` chars), and SQLite revision/idempotency rules.
2. **Computer Vision Gate**: [image_processing.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/image_processing.py) decodes via Pillow/OpenCV, checks readability (`min_side >= 32 px`, blank/blur thresholds), runs CLAHE/deskew/Gaussian/Canny on working arrays only, detects shapes (`rectangle`, `l_shape`) + hybrid circles (closed circularity `>= 0.80, rad >= 9` + edge-verified HoughCircles `>= 0.80`), and passes ONLY `non-metric pixel hints` (`dimensions_extracted_from_pixels=False`).
3. **Structured Inference**: [ollama_service.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/ollama_service.py) sends constrained JSON schemas (`_VISION_OLLAMA_SCHEMA` / `_MODIFICATION_PATCH_OLLAMA_SCHEMA`, `temperature=0.1`, `think=False`, `keep_alive="10m"`) with `1280 px` bounded vision image payloads and `0xc0000409` CPU fallback safety.
4. **Parsing, Normalization & Validation**: [json_parser.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/json_parser.py) -> [unit_normalizer.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/unit_normalizer.py) -> [dimension_parser.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/dimension_parser.py) -> [material_normalizer.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/material_normalizer.py) -> [clarification.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/clarification.py) -> [validator.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/engineering/validator.py). Non-`ready` specs NEVER trigger AutoCAD geometry creation.

---

## 2. Section 121 — Captured Live Raw AI Evidence (`ollama` / `gemma4:latest`)

### Evidence A — Reference Text-to-CAD Prompt (`task-3899`, `task-3913`)
- **User Prompt**: `"Create a rectangular aluminium plate with length 135 mm, width 75 mm and thickness 7 mm."`
- **Connectivity**: `{"connected": true, "provider": "ollama", "model": "gemma4:latest", "supports_vision": true, "cpu_fallback_active": false}`
- **Captured Raw Ollama JSON (`raw_text`)**:
```json
{
  "schema_version": "1.0",
  "status": "ready",
  "model_type": "rectangular_plate",
  "units": "mm",
  "parameters": {
    "length": 135,
    "width": 75,
    "thickness": 7
  },
  "material": "aluminium",
  "missing_parameters": [],
  "clarification_questions": []
}
```
- **Timings & Downstream Analysis**: Cold first-load call `21,953.32 ms` (subsequent warm call **`1,323.02 ms`**), `repair_attempts: 0`, `net_volume_mm3 = 70875.0`, `estimated_mass_grams = 191.3625`.

### Evidence B — Live Contextual Modification (`ModificationService`)
- **Base**: `135 x 75 x 7 mm` aluminium `rectangular_plate` -> Instruction: `"Increase length by 20 mm and change material to steel."`
- **Actual Result**: `{"status": "ready", "material": "steel", "params": {"length": 155.0, "width": 75.0, "thickness": 7.0}}` (unchanged `width` & `thickness` preserved cleanly).

### Evidence C — Live Sketch Vision Results (`V07` & `V13`, Post-Fix)
- **`V07` (`synthetic_conflicting_dims_sketch.png`)**: `circles: 0` (down from `74`), `"status": "needs_clarification"`, `"model_type": "rectangular_plate"`, `"params": {"width": 60.0, "thickness": 5.0}`, `"missing": ["length"]`, `"questions": ["What should be the length (in mm)?"]`. Conflicting `100 mm` vs `120 mm` length safely blocked before CAD.
- **`V13` (`synthetic_mounting_plate_sketch.png`)**: `circles: 4` (down from `27`), `"status": "needs_clarification"`, `"model_type": "mounting_plate"`, `"params": {"length": 100.0, "width": 60.0, "thickness": 5.0, "hole_count": 4}`, `"missing": ["edge_offset", "hole_diameter"]`.
