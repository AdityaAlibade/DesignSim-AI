# DesignSim AI — Day 5 Member 1 Release Checklist

**Owner**: Member 1 — Aditya Bachute  
**Build Configuration**: `Debug|x64`  
**Release Candidate Assemblies**:
- Plugin: `C:\Users\aliba\Desktop\DesignSim-AI\plugin\DesignSim.Plugin\bin\x64\Debug\net10.0-windows\DesignSim.Plugin.dll` (`251,904` bytes, `2026-12-08 15:56:46`)
- CAD Engine: `C:\Users\aliba\Desktop\DesignSim-AI\plugin\DesignSim.Plugin\bin\x64\Debug\net10.0-windows\DesignSim.CadEngine.dll` (`138,240` bytes, `2026-12-08 15:54:18`)
- Core DTOs: `C:\Users\aliba\Desktop\DesignSim-AI\plugin\DesignSim.Plugin\bin\x64\Debug\net10.0-windows\DesignSim.Core.dll` (`38,400` bytes, `2026-12-08 15:54:15`)

---

## Feature Freeze Verification Checklist

- [x] **Plugin initialization stabilized** (`PluginEntry.Initialize`/`Terminate`, `PluginCommands.Cleanup()`) — Code & build verified; native AutoCAD load deferred.
- [x] **DESIGNSIM command preserved** (plus all `13` CAD commands across `CadTestCommands.cs` / `PluginCommands.cs`) — Verified by source command audit (`Member 2 Integration` test).
- [x] **WPF sidebar stabilized** (`MainPalette.xaml`, responsive `MinWidth="280"`, clean disabled states, tooltips) — Compiled cleanly `Debug|x64`; native AutoCAD visual inspection deferred.
- [x] **Text generation stabilized** (`GenerateFromTextAsync` w/ `design_id`, `operation_id`, empty/whitespace guard, CAD block on invalid) — Verified offline + live HTTP.
- [x] **Sketch generation stabilized** (PNG/JPEG `<=10 MB`, `MemoryStream` non-locking preview, Review stage, `CanInterpretSketch` guard) — Verified offline (`Day 4 Sketch Preview` & `Review`).
- [x] **Parameter editing stabilized** (all 6 shapes + editable explicit hole grid + live diff + `DiscardDraftEdits`) — Verified offline & live `t=5->8`.
- [x] **Natural language modification stabilized** (`POST /modify`, `expected_revision`, `operation_id`, `abs_plastic`, `409 Conflict` rollback) — Verified offline & live HTTP.
- [x] **Multi-round clarification stabilized** (`POST /clarify`, Round-2 input clear, `CancelClarification`) — Verified offline.
- [x] **Async operations stabilized** (`async`/`await`, CTS, `Timeout`, `requestGenId` stale response rejection, Dispatcher affinity) — Verified offline & live HTTP.
- [x] **Duplicate requests prevented** (`IsBusy`, `CanGenerate`, `CanInterpretSketch`, `IsIdle`, `operation_id`) — Verified in `Regression 9` & UI bindings.
- [x] **Document isolation verified at automated level** (`Drawing A <-> B`, closed drawing cleanup, `EditableHoleCoordinates` cross-doc leak fixed `BUG-M1-004`) — Verified in `Document Isolation 1–3` & `Day 5 History Hydration & Explicit Hole Doc Isolation`.
- [x] **Backend connectivity stabilized** (distinguishes Offline vs AI Unavailable vs SQLite DB Unavailable) — Verified in `Day 4 Health` & `Day 5 Health`.
- [x] **Shared DTO compatibility verified** (`HistoryListResponse`, `DesignDetailResponse`, `HistoryCreateRequest.ExpectedRevision`, `ReportRequest`, `ErrorResponse`) — Verified offline + live `--live-backend`.
- [x] **Native CAD integration verified at available level** (`CadIntegrationService.ExecuteRevisionGeometry`, `Revision` & `DesignId` & `isRestoration` forwarded cleanly) — Verified in `CadEngine.Tests` (`35/35`) + `FakeCadService` checks; AutoCAD host deferred.
- [x] **History interface stabilized** (`LoadBackendHistoryAsync`, `LoadSelectedBackendDesignAsync`, search filter) — Verified offline & live `GET /history`.
- [x] **Revision restoration stabilized** (Zero-AI `/restore` + CAD + `/confirm`) — Verified offline & live HTTP.
- [x] **Synchronization recovery stabilized** (`PendingSync*` state retained on `/confirm` 503; `RetryBackendSyncAsync()` commits without re-running CAD) — Verified in `Day 5 Sync Recovery`.
- [x] **Engineering analysis display stabilized** (refreshes after create/edit/modify/restore; handles unknown mass & analysis errors honestly) — Verified live & offline.
- [x] **Report interface verified** (`POST /report` HTTP `200` `.json`/`.txt` + offline mocked `501` handling) — Verified offline & live HTTP.
- [x] **Export interface verified** (`ExportCadGeometry` / `ExportSelectedDesign` `.dwg`/`.dxf` via `CadExportService`) — Verified in `Day 5 Export CAD` (`FakeCadService`); native `Wblock` deferred.
- [x] **Error handling & resource lifecycle reviewed** (`HttpClient`, CTS, `MemoryStream`, `PaletteSet` disposal, non-secret status messages).
- [x] **C# build & automated regression tests executed** (`0 Error(s)`, `35/35 CadEngine.Tests`, `58/58 Plugin.Tests --live-backend`, `114/114 Python pytest`).
- [ ] **Combined Native AutoCAD 2026 Manual Testing** — **DEFERRED TO COMBINED DAY 5 TESTING** ([DAY5_MEMBER1_MANUAL_TESTING.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/DAY5_MEMBER1_MANUAL_TESTING.md)).
