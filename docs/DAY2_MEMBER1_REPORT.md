# Day 2 Report — Member 1 (AutoCAD Plugin & UI Developer)

**Branch**: `feature/plugin-ui`

---

## 1. Initial Audit (Before Day 2 Implementation)
- **Existing Day 1 Functionality (Preserved)**: `DesignSim.sln`, `Directory.Build.props`, `DesignSim.Core` DTOs, `DesignSim.CadEngine` (`CreateBox`, `CreateCylinder`, `CreateMountingPlate`, `CreatePlateWithHole`), `PluginEntry`, `PluginCommands` (`DESIGNSIM`), `PaletteSet`, `MainPalette.xaml(.cs)`, and `ApiClient` (`GET /health`).
- **Missing Day 2 Functionality Identified**:
  - `ApiClient` threw `NotImplementedException` on `POST /generate/text`, `/analyze`, `/clarify`, `/generate/image`, `/modify`, and lacked `POST /validate`, cancellation distinction, and structured `ErrorResponse` extraction.
  - `MainPaletteViewModel` only had a Day 1 placeholder `HandleGenerateCad()` with hardcoded parameter text boxes (`100`, `60`, `5`, `8`, `4`, `10`, `aluminium`), no loading indicator, no request cancellation, no clarification UI, and no CAD engine invocation.
  - No `CadIntegrationService` / `CadParameterMapper` or `BackendConnectionService` existed.
  - No `DesignSim.Plugin.Tests` automated C# unit test project existed.

---

## 2. Newly Implemented Functionality
- **`DesignSim.Core` Shared Models**: Added `TextGenerationRequest`, `DesignResponse`, `ClarificationRequest`, `AnalysisRequest`, `AnalysisResponse` in `ApiModels.cs` with `[JsonPropertyName]` snake_case mappings preserving nullable fields (never defaulting `null` to `0`).
- **`Services/ApiClient.cs` & `BackendConnectionService.cs`**:
  - Reusable single `HttpClient` (60s timeout for AI, 5s linked timeout for `/health`).
  - Full async `GET /health`, `POST /generate/text`, `POST /validate`, `POST /analyze`, multipart `POST /generate/image`, `POST /clarify`, and `POST /modify` with `CancellationToken` support and clean `ErrorResponse` handling (`400`, `422`, `500`, `501`, `502`, `503`, `504`, timeout, cancellation, offline).
- **`Services/CadIntegrationService.cs`**:
  - Pure `CadParameterMapper` mapping `rectangular_plate`/`box`, `mounting_plate` (0, 1, or 4 symmetric corner holes), and `cylinder` to Member 2's `CadEngineService` parameter types, while rejecting `needs_clarification`, `invalid`, `unsupported`, and Day 3+ shapes (`l_bracket`, `circular_flange`).
  - Thread-safe WPF `Dispatcher` invocation ensuring drawing modifications never execute from background HTTP continuations.
- **`ViewModels/MainViewModel.cs` & `Views/MainPalette.xaml(.cs)`**:
  - Full 12-state `SidebarState` machine (`Ready`, `BackendDisconnected`, `ProcessingRequest`, `WaitingForAiResponse`, `ParametersExtracted`, `ClarificationRequired`, `ValidationFailed`, `UnsupportedGeometry`, `GeneratingCad`, `CadGeneratedSuccessfully`, `RequestCancelled`, `ErrorOccurred`).
  - Indeterminate `ProgressBar`, **Cancel** button, duplicate-click prevention (`IsBusy` / `CanGenerate`), formatted parameter display (`Not specified` for null fields, never `0`), `/analyze` net volume & mass summary, collapsible **Raw JSON Preview**, **Clarification Required** panel with `POST /clarify` + safe prompt-continuation fallback when `501` is returned, and `.png`/`.jpg`/`.jpeg` sketch validation (`<= 10 MB`) with **Remove** button.

---

## 3. Files Created & Modified

### Created
- `plugin/DesignSim.Plugin/Services/BackendConnectionService.cs`
- `plugin/DesignSim.Plugin/Services/CadIntegrationService.cs`
- `plugin/DesignSim.Plugin/ViewModels/MainViewModel.cs`
- `plugin/DesignSim.Plugin.Tests/DesignSim.Plugin.Tests.csproj`
- `plugin/DesignSim.Plugin.Tests/Program.cs`
- `docs/DAY2_MEMBER1_REPORT.md`

### Modified
- `plugin/DesignSim.Core/Models/ApiModels.cs`
- `plugin/DesignSim.Core/Models/DesignSpecification.cs`
- `plugin/DesignSim.Plugin/Services/ApiClient.cs`
- `plugin/DesignSim.Plugin/Views/MainPalette.xaml`
- `plugin/DesignSim.Plugin/Views/MainPalette.xaml.cs`
- `README.md`

### Removed (Superseded)
- `plugin/DesignSim.Plugin/ViewModels/MainPaletteViewModel.cs`

---

## 4. Build, Automated Tests & Integration Results
- **Solution Build (`dotnet build plugin/DesignSim.sln -c Debug`)**: **0 Error(s)**, 5 `MSB3277` warnings (transitive Autodesk `Microsoft.VisualBasic` version unification; non-blocking).
- **Generated Plugin DLL Paths** (`92,672` bytes; zero Autodesk DLLs copied to output):
  - `C:\Users\aliba\Desktop\DesignSim-AI\plugin\DesignSim.Plugin\bin\Debug\net10.0-windows\DesignSim.Plugin.dll`
  - `C:\Users\aliba\Desktop\DesignSim-AI\plugin\DesignSim.Plugin\bin\x64\Debug\net10.0-windows\DesignSim.Plugin.dll`
- **`DesignSim.Plugin.Tests`**: **14 passed, 0 failed** (Day 1 JSON deserialization, nullable check, empty prompt, dynamic dimensions `135×75×7`, 4-hole mounting plate mapping, `l_bracket` pending check, missing-dimension clarification & `501` fallback, unsupported geometry, backend offline/recovery, duplicate request & cancellation guard, invalid sketch extension, `503` `ErrorResponse`).
- **`DesignSim.CadEngine.Tests`**: **15 passed, 0 failed**.
- **Live FastAPI Integration (`Day2LiveVerify` against `uvicorn`)**:
  - `AI_PROVIDER=mock`: `/health` connected, 4-hole mounting plate (`100×60×5 mm`, `28,994.69 mm³`, `78.29 g`), missing thickness → `ClarificationRequired`, unsupported turbine → `UnsupportedGeometry`, sketch upload → `501` handled cleanly.
  - `AI_PROVIDER=ollama` (`qwen2.5:3b`): `/health` connected (`provider: ollama`), extracted `100×60×5 mm` & `4×8 mm @ 10 mm`, and safely entered `ClarificationRequired` because `qwen2.5:3b` returned `missing_parameters: ["none"]`.
- **Native AutoCAD 2026 GUI Runtime**: **MANUAL VERIFICATION REQUIRED** (interactive AutoCAD GUI unavailable from CLI).

---

## 5. Errors Identified & Fixed During Verification
1. `DesignSim.Plugin.Tests` & `Day2LiveVerify` initially failed to compile `Path`/`File` because `<UseWPF>true</UseWPF>` omits `System.IO` from implicit usings → added explicit `using System.IO;` and `async Task<int> RunAsync()`.
2. Split `MainViewModel` constructors so unit tests inject `(IApiClient, ICadIntegrationService)` without JIT-compiling AutoCAD-dependent `CadIntegrationService`.

---

## 6. Remaining Dependencies & Manual AutoCAD Verification Steps
- **Remaining Member Dependencies**:
  - Member 2: `l_bracket` and `circular_flange` CAD engine builders (Day 3).
  - Member 4: Live `POST /clarify` and `POST /generate/image` endpoints (Day 3; currently `501`).
- **Manual Steps Inside AutoCAD 2026**:
  1. Start FastAPI backend: `cd backend` → `.\.venv\Scripts\python.exe -m uvicorn app.main:app --host 127.0.0.1 --port 8000`
  2. Open **AutoCAD 2026** (`acadiso.dwt`), run `NETLOAD`, and select `C:\Users\aliba\Desktop\DesignSim-AI\plugin\DesignSim.Plugin\bin\Debug\net10.0-windows\DesignSim.Plugin.dll`.
  3. Run `DESIGNSIM`, verify backend status is connected, and test:
     - Empty prompt validation
     - `Create a rectangular plate of length 135 mm, width 75 mm and thickness 7 mm.` (`MASSPROP` = `70,875 mm³`)
     - `Create an aluminium mounting plate of length 100 mm, width 60 mm and thickness 5 mm with four circular through-holes of diameter 8 mm. Position each hole centre 10 mm from its adjacent edges.` (`MASSPROP` ≈ `28,994.69 mm³`)
     - Missing thickness prompt + **Submit Clarification** (`5 mm`)
     - Invalid (`-5 mm`) & unsupported (`jet engine`) prompts, backend stop/restart recovery, and sketch upload.

---

## 7. Master Day 2 Integration Update
- Updated `CadIntegrationService.cs` (`CadParameterMapper.TryMap` and `ExecuteBuildPlan`) to bridge completed Member 2 `LBracketParameters`, `FlangeParameters` (secondary), multi-hole `HolePositions`, and consistent cylinder radius/diameter validation cleanly into `CadEngineService`.
- Updated `DesignSim.Plugin.Tests/Program.cs` to validate both complete `l_bracket` mapping and missing-`height` rejection (`15 passed, 0 failed`).
- Rebuilt `DesignSim.Plugin.dll` (`95,744` bytes) under `plugin/DesignSim.Plugin/bin/x64/Debug/net10.0-windows/` with `0 Error(s)`.

