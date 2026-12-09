# DesignSim AI — Day 5 Member 1 Error Resolution Log

**Member**: Aditya Bachute (AutoCAD Plugin & UI Developer)  
**Verified Against**: `DesignSim.sln` (`Debug|x64`) + Isolated FastAPI Uvicorn (`http://127.0.0.1:8014`, SQLite schema v2, Ollama `gemma4:latest`)

---

## Errors Caught & Fixed During Day 5 Stabilization

1. **Compile Error (`CS0103`) in [CadIntegrationService.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.Plugin/Services/CadIntegrationService.cs)**:
   - *Failure*: `The name 'Path' does not exist in the current context` and `_exportService` unresolved when adding `ExportSelectedDesign`.
   - *Fix*: Added `using System.IO;` and delegated to existing `_cadEngine.ExportDesign(doc, liveId, outputPath, fmt, overwrite)`.
   - *Result*: Clean build with `0 Error(s)`.

2. **Compile Error (`CS9007`) in [Program.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.Plugin.Tests/Program.cs)**:
   - *Failure*: `$$"""...{{plateRev1Json}}}"""` raw interpolated string ambiguous brace count on Day 5 `/designs/des-hist-99` mock JSON.
   - *Fix*: Replaced raw interpolation with clean `.Replace("__P__", ...).Replace("__E__", ...)` tokens.
   - *Result*: Clean build (`0 Error(s)`).

3. **Runtime Reflection Crash (`AmbiguousMatchException`) on `ICadIntegrationService.RegenerateGeometry`**:
   - *Failure*: Overloading `RegenerateGeometry` with a 6-parameter signature broke `typeof(ICadIntegrationService).GetMethod(nameof(ICadIntegrationService.RegenerateGeometry))` in existing `Member 2 Integration` regression test (`Program.cs:907`).
   - *Fix*: Renamed the new method to `ExecuteRevisionGeometry(...)` on `ICadIntegrationService`, `CadIntegrationService`, and `FakeCadService`, keeping `RegenerateGeometry(spec, docKey, prevId)` singular and binary-compatible.
   - *Result*: `[PASS] Member 2 Integration` + all 4 Day 5 tests passed (`58/58` total live + offline).

4. **Cross-Document Explicit Hole Leak & Round-2 Clarification Input Carryover (`BUG-M1-004`)**:
   - *Root Cause*: `LoadSessionIntoProperties` left `EditableHoleCoordinates` populated when switching from an explicit-hole drawing to a second drawing with a non-null corner-hole spec; `EnterClarificationMode` did not clear `ClarificationAnswerText`.
   - *Fix*: Scoped `UpdateShapeEditorVisibility(DesignSessionState, ...)` to active session and unconditionally reset `EditableHoleCoordinates` + `HasExplicitHolePositions` when `HolePositionTextPairs.Count == 0`, plus cleared `ClarificationAnswerText` in `EnterClarificationMode`.
   - *Result*: Verified in `[PASS] Day 5 History Hydration, Zero-AI Restore & Explicit Hole Doc Isolation`.

5. **Unrecoverable Sync After CAD Success + `/confirm` 503 (`BUG-M1-001`)**:
   - *Root Cause*: `PendingBackendRevisionId` was cleared before checking `ConfirmRevisionAsync` result, leaving no state or UI path to retry backend confirmation without re-generating CAD geometry.
   - *Fix*: Saved full `PendingSync*` payload on `DesignSessionState`, added `RetryBackendSyncAsync()` + `Retry Sync` button in Section 9, and verified idempotent recovery (`cad.CallCount` unchanged).
