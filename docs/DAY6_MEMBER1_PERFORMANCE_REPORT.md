# DesignSim AI — Day 6 Member 1 Performance & Resource Report

**Developer**: Aditya Bachute  
**Build Configuration**: `Release | x64` (`net10.0-windows` / `net8.0-windows`)  
**Hardware / Host**: Windows x64 Workstation (host-independent `.NET 10` microbenchmark inside [Program.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.Plugin.Tests/Program.cs) Test `#30`)

---

## 1. Host-Independent Performance Measurements (Measured `Release|x64`)

*(Each benchmark executes a JIT warmup pass followed by measured `Stopwatch` iterations. AI provider network latency and native AutoCAD `Solid3d` rendering latency are tracked separately.)*

| Workload Category | Sample Count (`N`) | Min (ms) | Median (ms) | P95 (ms) | Max (ms) | Day 6 Target (P95) | Status |
|---|---:|---:|---:|---:|---:|---:|---|
| Configuration Loading (`PluginConfiguration.Load`) | `200` | `0.100` | `0.182` | `0.342` | `0.676` | Prompt, zero blocking HTTP | `PASS` |
| JSON Roundtrip (`DesignSpecification` Deserialize + Serialize) | `200` | `0.012` | `0.013` | `0.019` | `8.845` | `<= 50.0 ms` | `PASS` |
| ViewModel State + `CadParameterMapper.TryMap` Transitions | `200` | `0.002` | `0.002` | `0.003` | `0.017` | `<= 50.0 ms` | `PASS` |
| History UI Data Hydration (`25` `HistoryItemDto` items) | `100` | `0.005` | `0.006` | `0.009` | `0.052` | `<= 100.0 ms` | `PASS` |
| Pure C# CAD Engine Regression Suite (`DesignSim.CadEngine.Tests`, 40 tests) | `40 tests` | — | Total `128 ms` | — | — | `0` failed | `PASS` |

---

## 2. Implemented Optimizations & Resource Management

1. **Scoped Property Notifications ([MainViewModel.UiState.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.Plugin/ViewModels/MainViewModel.UiState.cs))**: Replaced blanket 30-property notifications on `StatusMessage`, `ValidationErrorsText`, and `SelectedRevisionEntry` updates with `NotifyStatusToneChanged()` and targeted property updates, eliminating redundant WPF binding evaluations.
2. **Thread-Safe & Bounded Logging ([PluginLogger.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.Plugin/Services/PluginLogger.cs))**: Enforces a `1 MB` rotation cap (`.log.1`) and skips `Debug`-level file writes under default `Info` log level.
3. **Single `HttpClient` + Image Memory Control**: `ApiClient` reuses a single `_httpClient` with per-request `using` disposal; `SelectSketch()` decodes preview bitmaps once at `320 px` (`BitmapCacheOption.OnLoad`, `Freeze()`), releasing the underlying file handle immediately.
4. **Thread-Safe Cleanup (`MainViewModel.Dispose`)**: Eliminated cross-thread `ObservableCollection.Clear()` calls during teardown while still cancelling CTS, unsubscribing document events, clearing `_sessions`, releasing `_sketchPreviewImage`, and disposing `_apiClient`.

---

## 3. Native UI Performance Status

- **Offline STA WPF Measure/Arrange (`MainPalette`, `300..600 px`)**: Completed cleanly across all 4 responsive widths without horizontal overflow (`Test #25`).
- **Live AutoCAD Desktop PaletteSet UI Timing**: `NOT MEASURED` — **DEFERRED TO DAY 6 MASTER COMBINED MANUAL TESTING** (`MT-M1-07`, `MT-M1-08`, `MT-M1-09`, `MT-M1-33`).
