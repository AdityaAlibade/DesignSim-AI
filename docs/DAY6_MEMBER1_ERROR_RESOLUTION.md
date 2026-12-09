# DesignSim AI — Day 6 Member 1 Error Resolution Log

**Execution Loop**: `Reproduce → Capture Evidence → Isolate Root Cause → Minimal Fix → Regression Test → Rebuild Release|x64 → Repackage`

## 1. `BUG-M1-D6-001` — `PluginLogger` TypeInitializer Failure Outside AutoCAD
- **Evidence**: Running `DesignSim.Plugin.Tests` (`Release|x64`) threw `System.TypeInitializationException: The type initializer for 'DesignSim.Plugin.Services.PluginLogger' threw an exception ---> FileNotFoundException: Could not load file or assembly 'accoremgd, Version=25.1.0.0'`.
- **Root Cause**: `typeof(PluginLogger).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()` scans all assembly custom attributes in `.NET 10`, forcing resolution of AutoCAD's `[assembly: ExtensionApplication]` (`accoremgd.dll`), which uses `CopyLocal=False`.
- **Resolution**: Updated [PluginLogger.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.Plugin/Services/PluginLogger.cs) to read `Assembly.GetName().Version` inside `ResolvePluginVersion()` with `try/catch`, and wrapped `Write()` configuration read cleanly.
- **Verification**: Rebuilt `Release|x64` and ran `DesignSim.Plugin.Tests` -> `57/57` passed with active rolling log rotation test (`Test #27`).

## 2. `BUG-M1-D6-002` — Cross-Thread `ObservableCollection.Clear()` Crash on `MainViewModel.Dispose()`
- **Evidence**: Unhandled `System.NotSupportedException: This type of CollectionView does not support changes to its SourceCollection from a thread different from the Dispatcher thread` raised at `MainViewModel.Dispose()` line 3353 when disposing `uiVmInit` bound inside WPF STA test.
- **Root Cause**: Calling `.Clear()` on `ObservableCollection<T>` inside `Dispose()` notifies bound WPF `CollectionView`s even when `Dispose()` runs off the WPF `Dispatcher` thread (e.g., background teardown or test cleanup).
- **Resolution**: Removed `ObservableCollection.Clear()` mutations from `MainViewModel.Dispose()` ([MainViewModel.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.Plugin/ViewModels/MainViewModel.cs)) while preserving `_documentContextProvider` event unsubscription, `CancellationTokenSource` cancellation/disposal, `_sessions.Clear()`, `_sketchPreviewImage = null`, and `_apiClient.Dispose()`.
- **Verification**: Rebuilt `Release|x64`, re-ran `DesignSim.Plugin.Tests` -> clean exit code `0`, `57 passed, 0 failed`.

## 3. `BUG-M1-D6-003` — Test Mock Missing Correlation Headers & Redundant Property Notifications
- **Evidence**: Mock `/generate/text` stubs in Day 6 recovery/closure tests (`Tests 28–29`) lacked `X-Design-Id`/`X-Revision-Id` response headers emitted by FastAPI, and `StatusMessage` changes unnecessarily triggered all 30+ `UiState` property bindings.
- **Resolution**: Added explicit FastAPI header emission in `Program.cs` `Tests 28–29` matching live backend contracts, and scoped `StatusMessage`/`ValidationErrorsText`/`SelectedRevisionEntry` notifications in `MainViewModel.cs` & `MainViewModel.UiState.cs`.
- **Verification**: Verified live header/recovery behavior and measured `Release|x64` microbenchmarks (`57/57` passing).
