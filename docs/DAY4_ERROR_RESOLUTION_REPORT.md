# DesignSim AI — Day 4 Master Error Resolution Report

**Author**: Master Verification Lead  
**Scope**: Consolidated defect resolution across Member 1, Member 2, Member 3, Member 4, and Master Integration.

---

## 1. Master Cross-Member Integration Fixes

### Issue M-01: C# Plugin Disconnected from Member 4 Live `/history`, `/confirm`, `/restore`, and `/report` Persistence
- **Root Cause**: Member 1 completed Day 4 before Member 4 replaced the HTTP `501` placeholders in `planned.py`. Consequently, `MainViewModel` never transmitted `design_id` / `operation_id` on `/generate/text`, never confirmed CAD execution via `/designs/{id}/revisions/{rev}/confirm`, never persisted manual/sketch edits via `POST /history`, and restored revisions via `/validate` only.
- **Resolution**:
  - Updated [ApiModels.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.Core/Models/ApiModels.cs), [ApiClient.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.Plugin/Services/ApiClient.cs), [DesignSessionState.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.Plugin/ViewModels/DesignSessionState.cs), [MainViewModel.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.Plugin/ViewModels/MainViewModel.cs), and [MainPalette.xaml](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.Plugin/Views/MainPalette.xaml) to confirm CAD outcomes in SQLite, persist sketch/manual edits, execute zero-AI backend `/restore`, and save persisted `/report` payloads while degrading gracefully on mocked `404`/`501` offline tests.
  - Added `operation_id` idempotency caching on `POST /generate/text` in [generate.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/api/generate.py) and [requests.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/schemas/requests.py).

### Issue M-02: Cross-Language Schema Mismatch (`expected_base_revision` vs `expected_revision` on `POST /history`)
- **Root Cause**: During live `--live-backend` testing after wiring Member 1 -> Member 4 persistence, `POST /history` returned HTTP `422` (`body.expected_base_revision: Extra inputs are not permitted`) because Pydantic `HistoryCreateRequest` (`extra="forbid"`) defined `expected_revision` while C# `HistoryCreateRequest` serialized `expected_base_revision` (and `requests.py` also contained a duplicate `operation_id` attribute line).
- **Resolution**: Aligned [ApiModels.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.Core/Models/ApiModels.cs) (`ExpectedRevision`), [MainViewModel.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.Plugin/ViewModels/MainViewModel.cs), and cleaned duplicate `operation_id` in [requests.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/schemas/requests.py). Rebuilt and re-verified (`54/54` live C# plugin tests passed; `GET /history` confirmed Revisions `1..4` `committed` in SQLite).

---

## 2. AI & Normalization Defects Discovered During 60-Case Master Benchmark

### Issue M-03: False Inline Conflict on `circular_flange` Prompts (`outer diameter` vs `inner bore diameter`)
- **Root Cause**: `_INLINE_CONFLICT_DIM_PATTERN` in [clarification.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/clarification.py#L81-L86) lacked multi-word tokens (`outer_diameter`, `inner_bore_diameter`, `bore_diameter`, `bolt_hole_diameter`, `bolt_circle_diameter`), causing valid flange prompts (`T11`, `T12`) to match both outer and bore values as `"diameter"` and falsely fail with `status="needs_clarification"`.
- **Resolution**: Expanded `_INLINE_CONFLICT_DIM_PATTERN` to match full qualified field names first and normalize `inner_bore_diameter` cleanly in `_canonical_param_name()`.

### Issue M-04: Spurious Clarification Lock-in When All Required Dimensions Exist
- **Root Cause**: When `gemma4:latest` returned `status="needs_clarification"` with `missing_parameters=[]` and non-empty advisory text on complete non-vague prompts (`T11`, `U04`), `apply_missing_dimension_checks` in [clarification.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/clarification.py) preserved `needs_clarification`.
- **Resolution**: Promoted concrete non-vague prompts with zero conflicts, zero invalid parameters, and zero missing required fields safely to `status="ready"`, lifting 60-case `status_accuracy` from `57/60 (95.0%)` to **`60/60 (100.0%)`**.

### Issue M-05: Loss of ABS Plastic Mass Density (`abs` -> `plastic`)
- **Root Cause**: [material_normalizer.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/material_normalizer.py) collapsed `"abs"` / `"abs_plastic"` into generic `"plastic"`, causing Member 4 `lookup_material("plastic")` to return `None` instead of ABS nominal density (`1040.0 kg/m³`).
- **Resolution**: Preserved `"abs"` / `"abs plastic"` as `"abs_plastic"` while keeping generic `"plastic"` / `"nylon"` / `"pla"` un-densified.

---

## 3. Member-Level Resolutions Preserved & Verified

- **Member 1** ([DAY4_MEMBER1_ERROR_RESOLUTION.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/DAY4_MEMBER1_ERROR_RESOLUTION.md)): Non-locking `MemoryStream` sketch preview, `IExtensionApplication.Terminate()` Win32/WPF cleanup, explicit hole coordinate editor validation, HTTP `409 Conflict` handling, and `--live-backend` HTTP `200 /report` alignment.
- **Member 2** ([DAY4_MEMBER2_ERROR_RESOLUTION.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/DAY4_MEMBER2_ERROR_RESOLUTION.md)): Rejected `hole_positions: []` fallback-to-corner bug, fixed unit scaling double-conversion, added out-of-plane 3D tilt protection (`HasSignificantZExtentChange`), and unified all tests cleanly on `Debug|x64`.
- **Member 3** ([DAY4_MEMBER3_ERROR_RESOLUTION.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/DAY4_MEMBER3_ERROR_RESOLUTION.md)): Switched text & modification calls to Ollama structured grammar schemas (`format`), fixed transient HTTP 5xx retries, added blank-canvas OpenCV rejection, and preserved exact `needs_clarification` / `model_type="null"` regression guards.
- **Member 4** ([DAY4_MEMBER4_ERROR_RESOLUTION.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/DAY4_MEMBER4_ERROR_RESOLUTION.md)): Fixed working-directory-sensitive `.env` loading, fixed FastAPI `response_model=None` union route registration errors on `history.py`, added SQLite WAL sidecars to `.gitignore`, and aligned HTTP test schemas.
