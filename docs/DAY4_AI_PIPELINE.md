# DesignSim AI — Day 4 AI Pipeline & Mentor Technical Reference

**Author**: Master Verification Lead (with Member 3 — Pawan Ghule)  
**Key Source Files**: [text_interpreter.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/text_interpreter.py), [vision_service.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/vision_service.py), [clarification.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/clarification.py), [prompt_templates.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/prompt_templates.py), [ollama_service.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/ollama_service.py), [validator.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/engineering/validator.py), [CadEngineService.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/CadEngineService.cs)

---

## 1. End-to-End Pipeline Architecture

```text
AutoCAD WPF Sidebar (MainPalette.xaml / MainViewModel)
  └─> REST Client (ApiClient.cs) over http://127.0.0.1:8000
        ├─> POST /generate/text   ──> TextInterpreter ──> Ollama (gemma4:latest) + Structured JSON Grammar
        ├─> POST /generate/image  ──> OpenCV ImageQuality + Preprocessing ──> VisionService ──> Ollama Vision
        ├─> POST /clarify         ──> ClarificationService (Context Merge)
        ├─> POST /modify          ──> ModificationService (Deterministic Patch / LLM Patch)
        └─> Deterministic Guard   ──> unit_normalizer -> material_normalizer -> apply_missing_dimension_checks -> validator.py
  └─> Confirmed CAD Execution (MainViewModel -> CadIntegrationService -> CadEngineService)
        ├─> Solid3d / Booleans / XData / Transaction inside DocumentLock
        └─> POST /designs/{id}/revisions/{rev}/confirm  ──> SQLite (designsim.db)
```

---

## 2. Mentor Technical Q&A (Evidence-Based Reference)

1. **What exactly does the user enter?**
   - Either a natural-language engineering prompt (`prompt`, `<= 4000` chars), a `.png`/`.jpg`/`.jpeg` sketch upload (`file`, optional `prompt`), parameter edits in WPF textboxes/hole grid, clarification answers (`POST /clarify`), or modification instructions (`POST /modify`).

2. **What full system prompt is sent to the AI?**
   - Defined verbatim in [prompt_templates.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/prompt_templates.py): `SYSTEM_INSTRUCTION` (text/clarification extraction rules, strict zero-hallucination constraints, explicit supported `model_type` & flange bolt fields), `VISION_SYSTEM_INSTRUCTION` (image analysis without pixel-distance fabrication), and `MODIFICATION_SYSTEM_INSTRUCTION` (strict patch schema).

3. **Is the JSON schema included in the prompt or provider structured-output configuration?**
   - **Both**: concise canonical schema conventions & examples are included in the system prompt, **and** [ollama_service.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/ollama_service.py) supplies explicit Ollama `format` JSON Schema grammars (`_VISION_OLLAMA_SCHEMA` for text/vision `DesignSpecification`, and `_MODIFICATION_PATCH_OLLAMA_SCHEMA` for `ModificationPatch`).

4. **What raw response comes from the AI?**
   - Strictly a JSON string matching the constrained grammar (e.g. `{"schema_version":"1.0","status":"ready","model_type":"mounting_plate","units":"mm","material":"aluminium","parameters":{"length":100,"width":60,"thickness":5,"hole_diameter":8,"hole_count":4,"edge_offset":10},...}`). The AI **never** returns C# code or AutoCAD commands.

5. **What does Python do with the response?**
   - Parses raw JSON (`parse_raw_json_object`), rejects executable/multi-JSON injections, normalizes aliases safely (`sanitize_specification_payload`, keeping `"unknown"` / ambiguous values strict), validates against Pydantic (`DesignSpecification`, `extra="forbid"`), normalizes units -> `mm`, resolves materials, applies hole semantics, and runs `apply_missing_dimension_checks` + deterministic engineering validation before returning JSON + `X-Revision-Id` headers.

6. **Where does deterministic engineering validation occur?**
   - Zero-LLM rules run inside [validator.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/engineering/validator.py) (`validate_design_specification`), invoked on `/validate`, `/analyze`, `/generate/text`, `/generate/image`, `/clarify`, `/modify`, `/history`, `/restore`, and `/report`, and mirrored identically in C# [GeometryValidator.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/Utilities/GeometryValidator.cs) and [HoleLayoutResolver.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/Utilities/HoleLayoutResolver.cs).

7. **What values are rejected?**
   - Negative or zero linear/hole dimensions, `NaN`/`Infinity`, booleans, dimensions `> 100,000 mm`, hole counts `> 64` or fractional counts, overlapping/out-of-bounds holes, duplicate explicit `(x,y)` coordinates, L-bracket `thickness >= length/height`, flange `inner_diameter >= outer_diameter` or overlapping bolt holes, conflicting cylinder `radius` vs `diameter`, unsupported geometries (`gear`, `cone`, `assembly`), and missing required fields.

8. **What exact JSON reaches C#?**
   - Exact canonical `DesignSpecification` / `ValidationResponse` / `AnalysisResponse` / `PersistenceMutationResponse` / `ErrorResponse` JSON matching [contracts/design_schema.json](file:///c:/Users/aliba/Desktop/DesignSim-AI/contracts/design_schema.json) (`snake_case` properties deserialized via `System.Text.Json`).

9. **Which C# service generates native geometry?**
   - `MainViewModel` -> [CadIntegrationService.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.Plugin/Services/CadIntegrationService.cs) -> [CadEngineService.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/CadEngineService.cs) -> [CadGenerationService.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/Services/CadGenerationService.cs).

10. **Which AutoCAD APIs construct the geometry?**
    - `DocumentLock`, `Database.TransactionManager.StartTransaction()`, `BlockTable` / `BlockTableRecord` (ModelSpace), native `Autodesk.AutoCAD.DatabaseServices.Solid3d` primitives (`CreateBox`, `CreateFrustum`), `BooleanOperation(BooleanOperationType.Subtract / Unite)`, `Matrix3d` transformations, and `RegAppTableRecord` / `XData` (`DESIGNSIM_AI`) for persistent entity metadata.

11. **How are invalid AI responses handled?**
    - If raw JSON fails parsing or schema validation, at most **1 bounded repair** attempt runs cleanly; otherwise `POST /generate/*` returns controlled HTTP `502 AI_INTERPRETATION_ERROR` (never raw tracebacks to UI). If valid JSON contains missing or invalid dimensions, deterministic checks set `status="needs_clarification"`, `"invalid"`, or `"unsupported"` — blocking CAD creation.

12. **What happens when geometry generation fails?**
    - [CadGenerationService.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.CadEngine/Services/CadGenerationService.cs) aborts the AutoCAD transaction (`tr.Abort()` — preserving existing solids untouched), `MainViewModel` notifies `/confirm` (`succeeded=false`) so SQLite marks the candidate revision `'failed'` without advancing `current_revision_id`, and UI rolls back cleanly to `LastSuccessfulSpecification`.

13. **How are previous revisions preserved?**
    - Every `design_revisions` row in SQLite ([database.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/db/database.py)) is immutable (`UNIQUE(design_id, revision_number)`); edits and restorations always append a new monotonic revision number.

14. **How does revision restoration work?**
    - `MainViewModel.RestoreSelectedRevisionAsync` calls `POST /designs/{id}/revisions/{rev_id}/restore` (zero AI calls). SQLite loads the historical `specification_json`, re-validates under `validator.py`, creates a `'validated'` candidate revision with `restored_from_revision_id`, AutoCAD regenerates natively, and `/confirm` commits the restored revision.

15. **What happens if database confirmation fails?**
    - Native AutoCAD geometry stays intact locally while `MainViewModel.BackendSyncStatusText` reports `"CAD succeeded locally; backend sync pending (...)"` with `PendingBackendRevisionId` preserved rather than fabricating SQLite sync.

16. **Which AI model and settings are used?**
    - `AI_PROVIDER=ollama`, `OLLAMA_BASE_URL=http://127.0.0.1:11434`, `OLLAMA_MODEL=gemma4:latest` (`dc35e8d9c606`, `7.5B Q4_K_M`, `capabilities: completion, vision, audio, tools, thinking`). `GEMINI_API_KEY` is not configured (`NOT CONFIGURED`).

17. **What actual benchmark accuracy has been measured?**
    - On the 60-case `day4-master-v1.0` benchmark (`gemma4:latest`): `60/60 (100%)` schema validity (first-attempt & final), `60/60 (100%)` status accuracy, `148/148 (100%)` parameter accuracy, `15/15 (100%)` whole-case parameter correctness, `54/60 (90.0%)` end-to-end semantic success (see [DAY4_AI_BENCHMARK_REPORT.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/DAY4_AI_BENCHMARK_REPORT.md)), `0/10 (0%)` invalid-ready rate, median LLM latency `1734.5 ms`.

18. **What limitations remain?**
    - Synthetic benchmark sketches do not measure real scanned hand-drawn paper CAD sheets; Gemini live comparison is blocked without credentials; AutoCAD native 2026 runtime tests (`MASSPROP`, `NETLOAD`, visual WPF, `Wblock`) remain deferred to Combined Day 4 Manual Testing.
