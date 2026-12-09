# DesignSim AI — Day 5 Cross-Member Integration Dependencies

**Status**: Member 1 (AutoCAD Plugin & UI) Feature Freeze Ready for Day 5 Master Integration.

---

## 1. Member 1 (Aditya Bachute) ↔ Member 2 (Aditya Alibade — CAD Engine)

- **Consumed Facade & Preserved Contracts**:
  - `CadIntegrationService` (`DesignSim.Plugin`) wraps `CadEngineService` and `CadExportService` (`DesignSim.CadEngine`).
  - Preserved unambiguous `ICadIntegrationService.RegenerateGeometry(spec, docKey, prevId)` alongside new Day 5 `ExecuteRevisionGeometry(spec, docKey, prevId, revision, designId, isRestoration)` so Member 2's `CadGenerationOptions.Revision`, `DesignId`, and `CadEngineService.RestoreRevision(...)` now receive real UI revision & design IDs (`BUG-M1-002`, `BUG-M1-006`).
  - Wired `ExportSelectedDesign(docKey, entityId, outputPath, overwrite)` on AutoCAD `Dispatcher` directly to `CadEngineService.ExportDesign(...)` (`Wblock` `.dwg` / `.dxf`), validating active document ownership and live entity handle before export.
- **Remaining Member 2 Dependency**: Native AutoCAD 2026 execution (`Solid3d`, `MASSPROP`, `Wblock` `.dwg`/`.dxf`, `INsunits`) scheduled for Combined Day 5 Manual Testing.

---

## 2. Member 1 (Aditya Bachute) ↔ Member 3 (Pawan Ghule — AI & CV via Backend)

- **Consumed Contracts & Status Mapping**:
  - Plugin consumes `/generate/text`, `/generate/image` (`file` multipart + `prompt`), `/clarify`, and `/modify` through Member 4 FastAPI.
  - Added `"abs_plastic"` to `MainViewModel.StandardMaterials` to match Day 4 `material_normalizer.py` & Member 4 `materials.py`.
  - Section 1 connectivity badge reflects `provider_available` & `configured_model` (`gemma4:latest`) independently from FastAPI & SQLite status.
  - Section 7 Clarification clears stale previous-round answer text cleanly (`BUG-M1-004`).

---

## 3. Member 1 (Aditya Bachute) ↔ Member 4 (Pushp Tandekar — Backend, SQLite & Engineering)

- **Verified Live REST Contracts**:
  - `/health`: Checks `database_connected` & `database_schema_version` (`IsDatabaseAvailable` badge in Section 1).
  - `/generate/text`, `/clarify`, `/modify`: Transmits `design_id`, `name`, `expected_revision`, `operation_id`; parses `X-Design-Id`, `X-Revision-Id`, `X-Design-Revision`, `X-Revision-Status`.
  - `/history`, `/designs/{design_id}`: Section 9 **Saved Designs (SQLite History)** searches & loads designs and immutable revision history without AI calls (`BUG-M1-003`).
  - `/designs/{design_id}/revisions/{revision_id}/confirm` & `POST /history`: Records `cad_confirmed`, `cad_entity_id`, `cad_document_key`. On confirmation failure after CAD success, `PendingSync*` metadata enables idempotent **Retry Sync** without regenerating CAD geometry (`BUG-M1-001`).
  - `/designs/{design_id}/revisions/{revision_id}/restore`: Executes zero-AI historical restoration followed by CAD regeneration and `/confirm`.
  - `/report`: Supports `.json`, `.txt`, and `.md` formats via `ReportRequest` (`Format = "text"|"json"`, `DesignId`, `RevisionId`, `IncludeHistory = true`) with HTTP `501` backward compatibility for offline mocks.


---

## 4. Member 2 (Aditya Alibade — CAD Engine) Stabilization & Cross-Member Dependencies

- **Resolved Cross-Member Alignment (`BUG-M2-001` .. `BUG-M2-006`)**:
  - Unified `DesignSim.Plugin.Services.CadParameterMapper.TryMap` with `DesignSim.CadEngine.Services.CadSpecificationMapper.TryMap` (`BUG-M2-001`), ensuring identical pre-dispatch validation across Member 1's UI adapter and Member 2's CAD engine for all 6 shapes, parameter aliases (`thickness`/`height`, `inner_diameter`/`bore_diameter`, `outer_diameter`/`diameter`), explicit `hole_positions`, and zero-hole empty arrays.
  - Added `OperationId` propagation via `CadGenerationOptions` (`BUG-M2-004`) and fixed `recordedDesignId` preservation across full solid regeneration (`BUG-M2-002`), keeping SQLite `design_id` and AutoCAD XData `id=` tokens aligned with Member 4.
  - Applied uniform alias conflict rejection across `mounting_plate`, `cylinder`, and `circular_flange` (`BUG-M2-003`) to prevent contradictory Member 3/4 schema payloads from silently shadowing values.
  - Stabilized `PlacementValidator.ComputeGeometrySignature` to 6-decimal rounding (`1e-6 mm`) so JSON float jitter never breaks Member 1/2's material-only non-replacement fast path (`BUG-M2-005`).
- **Remaining Native AutoCAD Host Dependency**: Combined Day 5 manual execution inside AutoCAD 2026 desktop GUI is required to confirm live `Solid3d` `MASSPROP`, interactive `MOVE`/`ROTATE`/`SCALE`/`ROTATE3D` preservation, `Wblock` `.dwg`/`.dxf` export reopen, and `INSUNITS` checks.


---

## 5. Member 3 (Pawan Ghule — AI & Computer Vision) Stabilization & Cross-Member Dependencies

- **Resolved Cross-Member Contracts (`BUG-M3-001` .. `BUG-M3-009`)**:
  - **Member 3 ↔ Member 1 (UI / Clarification / Errors)**: Fixed vague clarification interception (`BUG-M3-005`), geometry-type switching during clarification, blank-canvas `needs_clarification` status preservation (`BUG-M3-008`), deterministic `±mm` / `±%` / `X% of current` arithmetic (`BUG-M3-001`), and HTTP `504` (`AI_PROVIDER_TIMEOUT`) vs HTTP `503` (`AI_PROVIDER_UNAVAILABLE`) status clarity (`BUG-M3-004`).
  - **Member 3 ↔ Member 2 (Shared CAD Geometry & Explicit Holes)**: Fixed `"box"` `height` mapping (`BUG-M3-006`), enabled `"hole_positions"` in Ollama `ModificationPatch` schema + added `"Move the hole at (x,y) to (nx,ny)"` deterministic support (`BUG-M3-002`), and aligned `thickness != height` / `inner_diameter != bore_diameter` conflict checks cleanly with Member 2's `CadSpecificationMapper`.
  - **Member 3 ↔ Member 4 (Validation, Unit Conversion & Security)**: Fixed mixed-unit `m -> mm` scaling (`BUG-M3-007`), added shorthand `L x W x T` vs explicit dimension conflict detection (`BUG-M3-008`), preserved Member 4's authoritative `validate_design_specification` final barrier, and maintained `AI_PROVIDER` non-secret logging guarantees (`diagnostics.py`).
- **Remaining Cross-Member / Runtime Dependency**:
  - Local `gemma4:latest` (`7.5B Q4`) shows `66.67%` (`8/12`) exact completion on dense digital bitmaps (`needs_clarification` safely on `V08`, `V10`, `V13`) and `1/29` stochastic conflict miss (`V07`); Gemini live parity remains unverified (`NOT CONFIGURED`); combined AutoCAD 2026 desktop E2E testing (`33` scenarios) is deferred.


---

## 6. Member 4 (Pushp Tandekar — Backend, SQLite & Engineering) Stabilization & Cross-Member Dependencies

- **Resolved Cross-Member Stabilization Guarantees (`BUG-M4-001` .. `BUG-M4-005`)**:
  - **Member 4 ↔ Member 1 (WPF Plugin / HTTP Sync)**: Enforced chronological/status guards in `/confirm` (`409 STALE_DESIGN_REVISION` for recommitting failed revisions or out-of-order older revisions), persisted `measured_volume_mm3` from Member 2 CAD execution, added SHA-256 `request_hash` payload conflict protection (`409 OPERATION_PAYLOAD_CONFLICT`) across `/generate/text`, `/clarify`, and `/modify`, and verified `58/58` C# plugin + live HTTP Uvicorn integration checks (`DesignSim.Plugin.Tests --live-backend`).
  - **Member 4 ↔ Member 2 (CAD Engine Contracts)**: Synchronized conflicting alias checks (`thickness != height`, `inner_diameter != bore_diameter`, `outer_diameter != diameter`, `bolt_hole_count != hole_count`, `hole_count=0` with non-empty `hole_positions`) between Python `validator.py` and C# `CadSpecificationMapper`.
  - **Member 4 ↔ Member 3 (AI / Modification Pipelines)**: Hardened `/modify` to always load committed SQLite `persisted["current_revision"]["specification"]` as the authoritative geometry source before invoking `ModificationService`.
- **Database Integrity & Combined Testing Status**:
  - Existing workspace DB (`backend/designsim.db`) verified untouched at schema `v2` (`PRAGMA integrity_check = ok`, `0` FK/orphan violations); `verify_database_integrity()` and `backup_database()` added for hot WAL backup/recovery.
  - Full automated backend suite (`126 passed, 20 deselected`) and 60-case Backend Benchmark (`60/60`, `100.0%`) passed; Combined AutoCAD 2026 desktop E2E testing (`35` Member 4 scenarios) is scheduled (`DEFERRED TO COMBINED DAY 5 TESTING`).


---

## 7. Master Verification Cross-Member Contract Closure (`BUG-MASTER-001`)

- **Closed Live Contract Gap (`M1 ↔ M2 ↔ M4`)**: Wired `MeasuredVolumeMm3` (`"measured_volume_mm3"`) across [ApiModels.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.Core/Models/ApiModels.cs), [DesignSessionState.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.Plugin/ViewModels/DesignSessionState.cs), and [MainViewModel.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.Plugin/ViewModels/MainViewModel.cs), and verified live SQLite persistence of CAD volume telemetry via [Program.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.Plugin.Tests/Program.cs) (`58/58` passing against Uvicorn).
- **Master Readiness Verdict**: All automated unit, contract, HTTP, benchmark, and SQLite persistence dependencies across Members 1–4 pass (`0` unresolved P0/P1 automated defects); only native AutoCAD 2026 desktop combined verification (`MT-01`–`MT-78`) remains pending before final Feature Freeze approval.
