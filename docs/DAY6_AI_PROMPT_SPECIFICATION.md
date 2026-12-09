# DesignSim AI — Day 6 Prompt Specification

**Owner**: Member 3 — Pawan Ghule  
**Source File**: [prompt_templates.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/prompt_templates.py)  

---

## 1. Prompt Templates Inventory

| Constant / Builder | Purpose | Key Invariants Enforced |
|---|---|---|
| `SYSTEM_INSTRUCTION` & `build_text_to_json_prompt` | Text-to-CAD parameter extraction (`schema_version="1.0"`) | Strict `Length x Width x Thickness` convention (2-dim plate marks `thickness=null`); no dimension invention; untrusted `<design_request>` isolation; all 9 geometry parameter contracts; inline contradiction detection |
| `SKETCH_SYSTEM_INSTRUCTION` & `build_sketch_prompt` | Multimodal 2D engineering sketch + OpenCV hint extraction | **Day 6 updates**: `100 x 60 x 5 mm` 3-number plate mapping, direct visible circle counting -> `mounting_plate`/`hole_count`, `(x,y)` hole list mapping -> `hole_positions`, L-bracket `leg1`/`leg2` label guide, mandatory opposite-edge conflicting label inspection (`status="needs_clarification"` + `missing_parameters`); explicit ban on pixel-to-mm guessing |
| `build_vision_repair_prompt` | Bounded retry (up to 2) when vision JSON violates enum or `DesignParameters` constraints | Prohibits inventing missing dimensions or using non-contract `model_type` (`null`/`unknown`) or status (`complete`/`success`) |
| `MODIFICATION_SYSTEM_INSTRUCTION` & `build_modification_prompt` | Incremental `ModificationPatch` extraction | Preserves untouched parameters by omission; supports `changes`, `relative_deltas`, `percentage_deltas`, `material`; rejects ambiguous comparatives (`"bigger"`) and unsupported features cleanly |
| `CLARIFICATION_SYSTEM_INSTRUCTION` & `build_clarification_prompt` | Safe merge of `<clarification_answer>` onto existing partial `DesignSpecification` | Preserves all prior dimensions/units/material; only updates answered fields; retains remaining nulls |

## 2. Deterministic Post-AI Safeguards

Prompts do not act alone: [text_interpreter.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/text_interpreter.py), [dimension_parser.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/dimension_parser.py), [unit_normalizer.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/unit_normalizer.py), [clarification.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/clarification.py), and Member 4's [validator.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/engineering/validator.py) deterministically enforce conventions, units (`mm`), and physical feasibility after every LLM output.
