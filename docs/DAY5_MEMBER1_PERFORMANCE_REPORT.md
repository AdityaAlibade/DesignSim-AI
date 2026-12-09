# DesignSim AI — Day 5 Member 1 Performance & Resource Report

**Owner**: Member 1 — Aditya Bachute  
**Environment**: Windows x64, `.NET 10.0` (`DesignSim.Plugin`), FastAPI Uvicorn (`127.0.0.1:8014`), SQLite 3 (WAL)

---

## 1. Resource Lifecycle & Bottleneck Review

| Resource / Component | Stabilization Audit & Ownership | Optimization / Fix Applied |
|---|---|---|
| **`HttpClient` & Responses** | Single `_httpClient` owned by `ApiClient` (disposed once in `MainViewModel.Dispose()`); every `HttpRequestMessage` and `HttpResponseMessage` wrapped in `using`. | Zero per-request socket exhaustion; clamped `GetHistoryAsync` limit (`1..100`) to avoid unbounded list deserialization. |
| **Sketch Image Previews** | `SelectSketch()` reads bytes (`<= 10 MB`), creates `BitmapImage` with `DecodePixelWidth = 320` and `BitmapCacheOption.OnLoad` from a disposed `MemoryStream`, and calls `bitmap.Freeze()`. | Zero source file locking + low WPF memory footprint (`320 px` preview decode width). |
| **Duplicate Request Suppression** | Added `IsIdle`, `CanInterpretSketch`, `CanRemoveSketch`, `CanRetryBackendSync` alongside `IsBusy` guard in `ExecuteWithBusyGuardAsync`. | Blocks double-clicks across ALL primary/secondary action buttons (`Generate`, `Interpret Sketch`, `Remove`, `Edit Holes`, `Restore`, `Retry Sync`, `Refresh History`, `Reset`). |
| **CAD Regeneration Avoidance** | `RetryBackendSyncAsync()` replays only `/confirm` or `/history` using stored `operation_id` and `PendingSync*` metadata; Member 2 `Material` edits skip Solid3d replacement (`GeometryReplaced = false`). | Avoids redundant AutoCAD Boolean rebuilds during backend sync recovery and material updates. |
| **Multi-Document Cleanup** | `OnProviderDrawingClosed` removes closed drawings from `_sessions`; `Dispose()` unsubscribes `DocumentActivated` / `DrawingClosed`, cancels active CTS, and disposes `PaletteSet`. | Prevents unbounded session accumulation across multi-drawing sessions. |

---

## 2. Measured Non-Native Automated & Live HTTP Timing Indicators

*(Native AutoCAD WPF UI rendering & ModelSpace timings remain **DEFERRED TO COMBINED DAY 5 TESTING**.)*

| Metric / Workload | Measured Timing / Result | Measurement Method |
|---|---|---|
| **`DesignSim.CadEngine.Tests` (35 pure C# geometry/validation tests)** | `179 ms` (`0` failed, `0` skipped) | `dotnet test DesignSim.CadEngine.Tests.csproj -c Debug -p:Platform=x64 --no-build` |
| **Complete C# Build (`DesignSim.Plugin` + `Tests` incremental)** | `~2.2 s – 4.3 s` (`0 Error(s)`) | `dotnet build DesignSim.Plugin.Tests.csproj -c Debug -p:Platform=x64` |
| **Live FastAPI + C# Integration (`58` assertions: `49` offline + `9` live HTTP w/ Ollama `gemma4:latest` & SQLite sync)** | `~35 s` total (build + 49 offline + 9 live HTTP incl. `/generate/text` & `/modify`) | `task-2574` (`DesignSim.Plugin.Tests -- --live-backend`) |
| **Live Backend REST Endpoints (`http_master_check.py`, Day 4/5 parity)** | `/` `35.7 ms`, `/health` `352.6 ms`, `/history` DB write `22.4 ms`, `GET /history` `12.0 ms` | Isolated Uvicorn + SQLite schema v2 |
