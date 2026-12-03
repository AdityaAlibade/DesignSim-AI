# Setup Guide

## 1. Software Requirements

- **OS**: Windows 10/11 (x64)
- **CAD**: Autodesk AutoCAD 2026
- **IDE**: Visual Studio 2022 Community (with *.NET desktop development* workload)
- **.NET SDK**: .NET 8 SDK (`8.0.428` recommended)
- **Python**: Python 3.11 (recommended for full package compatibility)
- **Git**: Git for Windows

## 2. AutoCAD 2026 DLL Configuration

The C# solution references Autodesk assemblies using the configurable MSBuild property `AutoCADPath` defined in `plugin/Directory.Build.props`:

```xml
<AutoCADPath Condition="'$(AutoCADPath)' == ''">C:\Program Files\Autodesk\AutoCAD 2026\</AutoCADPath>
```

Referenced assemblies (`Copy Local` / `<Private>False</Private>`):
- `AcMgd.dll`
- `AcDbMgd.dll`
- `AcCoreMgd.dll`

If AutoCAD 2026 is installed in a non-default location, build with:

```bash
dotnet build plugin/DesignSim.sln -p:AutoCADPath="D:\Autodesk\AutoCAD 2026\\"
```

`plugin/Directory.Build.props` automatically detects whether your installed AutoCAD 2026 targets `net8.0-windows` (2026.0) or `net10.0-windows` (2026.1+ via `acdbmgd.runtimeconfig.json`), while `DesignSim.Core` targets `net8.0-windows`. You can override this explicitly with `-p:AutoCADTargetFramework=net8.0-windows`.

> **Note**: Never copy or commit Autodesk DLLs into the repository.

## 3. Building and Loading the AutoCAD Plugin (`NETLOAD`)

1. Open `plugin/DesignSim.sln` in Visual Studio (select **x64** platform) or run:
   ```bash
   dotnet build plugin/DesignSim.sln -c Debug
   ```
2. Launch **AutoCAD 2026** and open a drawing (use millimeters / `acadiso.dwt`).
3. Type `NETLOAD` on the AutoCAD command line and press **Enter**.
4. Browse to:
   - `plugin/DesignSim.Plugin/bin/x64/Debug/<net8.0-windows or net10.0-windows>/DesignSim.Plugin.dll` (when building `DesignSim.Plugin.csproj`)
   - or `plugin/DesignSim.Plugin/bin/Debug/<net8.0-windows or net10.0-windows>/DesignSim.Plugin.dll` (when building `DesignSim.sln`)
   (matching your installed AutoCAD 2026 target framework).
5. Run commands:
   - `DESIGNSIM` — opens the dockable WPF sidebar.
   - `CREATEBOX` — creates a `100 x 60 x 5 mm` native `Solid3d` box.

## 4. Python Backend Setup

1. Create and activate a virtual environment inside `backend/`:
   ```bash
   cd backend
   python -m venv .venv
   .venv\Scripts\activate
   ```
2. Install dependencies:
   ```bash
   pip install -r requirements.txt
   ```
3. Configure environment variables:
   ```bash
   copy .env.example .env
   ```
   Edit `.env` and supply your own `GEMINI_API_KEY` and `GEMINI_MODEL`.
4. Run the FastAPI server:
   ```bash
   python -m uvicorn app.main:app --reload
   ```
5. Verify Swagger UI at `http://127.0.0.1:8000/docs`.

