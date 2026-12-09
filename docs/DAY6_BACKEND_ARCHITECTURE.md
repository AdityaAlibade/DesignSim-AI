# DesignSim AI — Day 6 Backend Architecture & Mentor-Ready Evidence

**Owner**: Pushp Tandekar (Member 4)  
**Entry Point**: [main.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/main.py) (`app = create_app()`)  

---

## 1. Module Boundaries

- **API Layer (`backend/app/api/`)**: [routes.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/api/routes.py) mounts [health.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/api/health.py), [generate.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/api/generate.py), [validate.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/api/validate.py), [analyze.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/api/analyze.py), and [history.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/api/history.py) (`18` total route methods). Experimental [planned.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/api/planned.py) stubs are NOT mounted.
- **Deterministic Engineering Engine (`backend/app/engineering/`)**: [validator.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/engineering/validator.py), [calculations.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/engineering/calculations.py), [materials.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/engineering/materials.py), [unit_converter.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/engineering/unit_converter.py). Zero LLM dependencies.
- **Persistence Layer (`backend/app/db/`)**: [database.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/db/database.py) (WAL SQLite, FK enforcement, v1->v2 non-destructive migrations, stat-cached init, `.backup()`), [repository.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/db/repository.py) (`DesignRepository` with `BEGIN IMMEDIATE` optimistic revision control, SHA-256 idempotency keys, immutable revision snapshots, and engineering reports).

---

## 2. Section 127 — Captured Mentor-Ready End-to-End Trace (Verified Against Live Packaged Backend)

1. **HTTP Request (`POST /generate/text`)**: `{"prompt": "Create a rectangular aluminium plate with length 135 mm, width 75 mm and thickness 7 mm."}` -> Pydantic `TextGenerationRequest`.
2. **AI Invocation & Raw Response (`ollama` / `gemma4:latest`)**:
   `{"schema_version":"1.0","status":"ready","model_type":"rectangular_plate","units":"mm","parameters":{"length":135,"width":75,"thickness":7},"material":"aluminium","missing_parameters":[],"clarification_questions":[]}`.
3. **Deterministic Validation & Calculations (`POST /validate` & `POST /analyze`)**:
   Validated `rectangular_plate` `135 x 75 x 7 mm` -> `net_volume_mm3 = 70875.0`, `estimated_mass_grams = 191.3625` (`aluminium` `2700 kg/m³`).
4. **Candidate Creation -> Native Confirmation -> Immutable Commit (Verified Live HTTP on Port `8021`)**:
   - `POST /history` persisted `pkg-live-1` (`R1` mounting plate `28994.6904 mm³`, `78.2857 g`, `cad_confirmed=True`).
   - `POST /modify` (`"Increase thickness to 8 mm."`) created `validated` candidate `R2` (`46391.5046 mm³`) without moving `current_revision_number` (`1`); `POST /designs/pkg-live-1/revisions/{r2}/confirm` *(simulated native CAD confirmation `(E2)`)* advanced `current_revision_number = 2`.
   - `POST /designs/pkg-live-1/revisions/{r1}/restore` (zero AI calls) created candidate `R3` (`restored_from_revision_id = r1`) -> `/confirm` committed `R3`; `POST /report` on `r1_id` returned exact `28994.690351 mm³`.
   - Restarted `uvicorn` on same SQLite DB -> `GET /designs/pkg-live-1` confirmed `current_revision_number = 3`, `len(revisions) = 3`; online `backup_database` & `verify_database_integrity` passed (`ok: True`). *(Actual native AutoCAD `Solid3d` verification deferred to Master Integration).*
