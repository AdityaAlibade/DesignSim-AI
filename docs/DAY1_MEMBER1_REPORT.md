# Day 1 Report — Member 1 (AutoCAD Plugin & UI Developer)

## 1. Member 1 Responsibilities
- AutoCAD 2026 plugin initialization and `NETLOAD` configuration
- Dockable WPF sidebar (`PaletteSet` + `MainPalette.xaml`)
- Text prompt input, sketch upload/preview, and Day 1 placeholder validation
- Design Parameters display section and status messaging
- Asynchronous REST API client (`Services/ApiClient.cs`) for backend health monitoring

---

## 2. Initial Repository Audit (Before Refactoring)
- `plugin/DesignSim.sln`, `Directory.Build.props`, `DesignSim.Core`, `DesignSim.CadEngine`, and `DesignSim.Plugin` already existed on branch `main`.
- **Gaps found in `DesignSim.Plugin`**:
  - Used `Commands/DesignSimCommands.cs` and `UI/DesignSimSidebar.xaml(.cs)` instead of `Commands/PluginCommands.cs`, `Views/MainPalette.xaml(.cs)`, `ViewModels/`, and `Services/ApiClient.cs`.
  - Subtitle read `"Prompt & Sketch to Native AutoCAD 3D"` instead of `"Intelligent CAD Assistant"`.
  - No `MainPaletteViewModel`, no image preview thumbnail, no backend connection status badge / Retry button, and default `PaletteSet` size was `360 x 640` instead of `350 x 600`.
  - `GenerateCadButton_Click` directly invoked `GenerateFromTextAsync` and modified AutoCAD's drawing from an async callback rather than using Member 1's Day 1 validation placeholder.

---

## 3. Development Environment Verification
- **OS / Architecture**: Windows 11 (`10.0.26300`), `win-x64`
- **.NET SDKs**: `8.0.428` and `11.0.100` (`Microsoft.NETCore.App.Ref` `8.0.34`, `10.0.15`, `11.0.0`)
- **Visual Studio**: Visual Studio Community 2026 (`18.12.1`) at `C:\Program Files\Microsoft Visual Studio\18\Community`
- **AutoCAD 2026**: `Autodesk AutoCAD 2026 - English` + `Autodesk AutoCAD 2026.1.2 Update` (`25.1.179.0`) at `C:\Program Files\Autodesk\AutoCAD 2026\`
  - Verified presence of `AcMgd.dll`, `AcDbMgd.dll`, and `AcCoreMgd.dll`.
- **Git**: `2.55.0.windows.5` (working branch: `feature/plugin-ui`)

---

## 4. Files Created, Modified, and Removed (on `feature/plugin-ui`)

### Created
- `plugin/DesignSim.Plugin/Commands/PluginCommands.cs`
- `plugin/DesignSim.Plugin/Views/MainPalette.xaml`
- `plugin/DesignSim.Plugin/Views/MainPalette.xaml.cs`
- `plugin/DesignSim.Plugin/ViewModels/MainPaletteViewModel.cs`
- `plugin/DesignSim.Plugin/Services/ApiClient.cs`
- `docs/DAY1_MEMBER1_REPORT.md`

### Modified
- `docs/SETUP.md` (documented exact `bin\x64\Debug\` vs `bin\Debug\` output paths)

### Removed (Superseded by refactored Member 1 structure)
- `plugin/DesignSim.Plugin/Commands/DesignSimCommands.cs`
- `plugin/DesignSim.Plugin/UI/DesignSimSidebar.xaml`
- `plugin/DesignSim.Plugin/UI/DesignSimSidebar.xaml.cs`

---

## 5. AutoCAD Assembly Configuration & Target Framework Note
- `plugin/Directory.Build.props` sets:
  - `PlatformTarget = x64`
  - `LangVersion = 12.0`, `Nullable = enable`, `ImplicitUsings = enable`
  - `AutoCADPath` defaulting to `C:\Program Files\Autodesk\AutoCAD 2026\`
- References to `AcCoreMgd.dll`, `AcDbMgd.dll`, and `AcMgd.dll` all set `<Private>False</Private>` (`Copy Local = false`).
- **Target Framework Detail**: The installed AutoCAD 2026.1.2 (`25.1.179.0`, `acdbmgd.runtimeconfig.json`) targets **`net10.0`** (`System.Runtime 10.0.0.0`). Compiling `DesignSim.Plugin` directly with `net8.0-windows` produces `CS1705`. Therefore, `DesignSim.Core` targets `net8.0-windows`, while `Directory.Build.props` sets `AutoCADTargetFramework` to `net10.0-windows` when `acdbmgd.runtimeconfig.json` targets `net10.0` (falling back to `net8.0-windows` for AutoCAD 2026.0).

---

## 6. Plugin Architecture
- **`PluginEntry`** (`IExtensionApplication`): Logs startup message to the AutoCAD editor when loaded.
- **`PluginCommands`**:
  - `DESIGNSIM`: Creates a single `Autodesk.AutoCAD.Windows.PaletteSet` (`"DesignSim AI"`, `350 x 600`, minimum `300 x 450`, dockable Left/Right, resizable), embeds `MainPalette` via `AddVisual`, and reopens the existing instance on subsequent invocations without duplicates.
  - `CREATEBOX`: Preserved Day 1 CAD engine smoke command (`100 x 60 x 5 mm` `Solid3d`).
- **`MainPalette` + `MainPaletteViewModel`**: Dark-themed WPF sidebar with heading, subtitle, backend status indicator + Retry button, multiline prompt input, Upload Sketch (`.png`, `.jpg`, `.jpeg`) with non-locking image preview, Generate CAD validation placeholder, Design Parameters inputs, and Plugin Status message box.
- **`ApiClient`**: Reuses a single `HttpClient` instance (5s timeout, configurable base URL defaulting to `http://127.0.0.1:8000`), implements non-blocking `GET /health` with full network/HTTP/JSON error handling, and declares Day 2–4 endpoint stubs.

---

## 7. Build Commands & Actual Results

```powershell
dotnet restore plugin/DesignSim.Plugin/DesignSim.Plugin.csproj
dotnet build plugin/DesignSim.Plugin/DesignSim.Plugin.csproj -c Debug --no-restore
dotnet build plugin/DesignSim.sln -c Debug --no-restore
```

- **Build Result**: **Succeeded with 0 Errors**, 5 `MSB3277` warnings (transitive `Microsoft.VisualBasic` 10.0.0.0 vs 10.1.0.0 unification inside Autodesk assemblies; non-blocking at runtime inside AutoCAD).
- **Generated DLL Paths** (verified `ProcessorArchitecture = Amd64`, `34,304` bytes, no Autodesk DLLs copied to output):
  - Project build: `C:\Users\aliba\Desktop\DesignSim-AI\plugin\DesignSim.Plugin\bin\x64\Debug\net10.0-windows\DesignSim.Plugin.dll`
  - Solution build: `C:\Users\aliba\Desktop\DesignSim-AI\plugin\DesignSim.Plugin\bin\Debug\net10.0-windows\DesignSim.Plugin.dll`

---

## 8. Backend Connectivity & Runtime Verification Results

### Backend Integration Tests (Executed)
- Verified Member 4's FastAPI backend `GET http://127.0.0.1:8000/health` returned `HTTP 200`:
  `{"status":"ok","service":"DesignSim AI Backend","version":"0.1.0","gemini_configured":false,"gemini_model_configured":false}`
- Executed `DesignSim.Plugin.Services.ApiClient.CheckHealthAsync()` and `MainPaletteViewModel` in a `.NET 10` x64 test harness:
  - **Offline mode**: `IsConnected=False`, `StatusText='Offline'`, graceful refusal message, no unhandled exception.
  - **Online mode**: `IsConnected=True`, `StatusText='Connected (v0.1.0, Gemini unconfigured)'`.
  - **Empty input validation**: Reported `"Validation error: Please enter a design prompt or upload a sketch before generating CAD."`
  - **Valid prompt placeholder**: Reported `"Day 1 placeholder: text prompt validated. Backend health check is online. AI-to-CAD generation will be integrated on Day 2."`

### AutoCAD 2026 Interactive Runtime Tests (**MANUAL VERIFICATION REQUIRED**)
AutoCAD GUI interaction (`NETLOAD`, docking/resizing `PaletteSet`, closing & reopening `DESIGNSIM`, file dialog interaction inside AutoCAD) cannot be driven from the terminal environment and remains **MANUAL VERIFICATION REQUIRED** by the developer inside AutoCAD 2026.

---

## 9. Known Limitations & Day 2 Dependencies
- **Target Framework**: Compiled as `net10.0-windows` to match the installed AutoCAD 2026.1.2 (`25.1.179.0`) runtime; teammates running unpatched AutoCAD 2026.0 will build as `net8.0-windows` automatically via `Directory.Build.props`.
- **Day 1 Placeholders**: `Generate CAD` and `Upload Sketch` validate inputs and preview images locally without invoking `POST /generate/text` or `POST /generate/image`.
- **Day 2 Dependencies**:
  - Member 2 (`DesignSim.CadEngine`): Safe main-thread dispatcher/command invocation for parametric `mounting_plate` generation from `DesignSpecification`.
  - Member 3 & 4 (`backend/`): Live Gemini-backed `POST /generate/text` returning validated `DesignSpecification` payloads.
