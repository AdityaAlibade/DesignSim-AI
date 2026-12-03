# DesignSim AI

**DesignSim AI** is an AI-powered native AutoCAD 2026 plugin that converts natural-language engineering prompts and engineering sketches into editable native 2D and 3D CAD models.

## Architecture Workflow

```text
AutoCAD WPF Plugin (DesignSim.Plugin)
  -> FastAPI Backend (backend/app/api/)
  -> Gemini / Ollama AI Interpreter (backend/app/ai/)
  -> Structured JSON Contract (contracts/design_schema.json)
  -> Deterministic Engineering Validation (backend/app/engineering/)
  -> Native C# CAD Engine (DesignSim.CadEngine)
  -> Editable AutoCAD Geometry (Solid3d / Polyline / Circle / Line)
```

## Technology Stack

- **AutoCAD Plugin & CAD Engine**: C# 12, .NET (`net8.0-windows` for `DesignSim.Core`; auto-detected `net8.0-windows` / `net10.0-windows` via `Directory.Build.props` for AutoCAD 2026), WPF & XAML, AutoCAD 2026 Managed .NET API (`AcMgd.dll`, `AcDbMgd.dll`, `AcCoreMgd.dll`), Windows x64, Visual Studio Community 2026
- **Backend & Engineering**: Python (`3.14.0` verified; `3.11+` compatible), FastAPI, Uvicorn, Pydantic v2, Pydantic Settings, JSON Schema, HTTPX, Pytest
- **AI & Computer Vision**: Google Gen AI SDK (`google-genai`), local Ollama SDK (`ollama`), OpenCV, NumPy, Pillow

## Repository Structure

```text
DesignSim-AI/
├── plugin/
│   ├── DesignSim.sln
│   ├── Directory.Build.props
│   ├── DesignSim.Plugin/           # Member 1: WPF PaletteSet, DESIGNSIM, ApiClient
│   ├── DesignSim.CadEngine/        # Member 2: 2D/3D solids, Extrusion, Boolean, CadTestCommands
│   ├── DesignSim.CadEngine.Tests/  # Member 2: Standalone C# validation & volume tests
│   └── DesignSim.Core/             # Shared C# DTOs & BackendApiClient
├── backend/
│   ├── app/
│   │   ├── ai/                     # Member 3: Gemini, Ollama, Mock, TextInterpreter, Vision/OpenCV
│   │   ├── api/                    # Member 4: /, /health, /validate, /analyze, /generate/text, 501 stubs
│   │   ├── schemas/                # Shared Pydantic request/response/design models
│   │   ├── engineering/            # Member 4: validator, calculations, materials, unit_converter
│   │   ├── config.py
│   │   └── main.py
│   ├── tests/                      # 40 pytest tests (backend + tests/ai)
│   ├── requirements.txt
│   └── .env.example
├── contracts/
│   ├── design_schema.json
│   └── examples/
├── test-data/
│   ├── backend/
│   ├── cad/
│   ├── expected-results/
│   ├── prompts/
│   └── sketches/
├── docs/
│   ├── API_CONTRACT.md
│   ├── ARCHITECTURE.md
│   ├── DAY1_FINAL_VERIFICATION.md
│   ├── DAY1_INTEGRATION_REPORT.md
│   ├── DAY1_MEMBER1_REPORT.md
│   ├── DAY1_MEMBER2_REPORT.md
│   ├── DAY1_MEMBER3_REPORT.md
│   ├── DAY1_MEMBER4_REPORT.md
│   ├── DEVELOPMENT_ROADMAP.md
│   ├── SETUP.md
│   ├── TEAM_RESPONSIBILITIES.md
│   └── TESTING.md
├── .gitignore
└── README.md
```

## Software Prerequisites

- Windows 10/11 (x64)
- Autodesk AutoCAD 2026 (`C:\Program Files\Autodesk\AutoCAD 2026\`)
- Visual Studio Community 2022/2026 & .NET SDK (`8.0.428`+; `.NET 10` targeting pack / `.NET 11` SDK if AutoCAD 2026.1+ is installed)
- Python 3.11+ (`Python 3.14.0` verified)
- Optional: Gemini API key or local Ollama (`gemma4:latest` / `qwen2.5:3b`)

## Setup & Commands

### 1. AI Provider Configuration (`backend/.env`)
Copy `backend/.env.example` to `backend/.env` and configure either Gemini or local Ollama:
```env
AI_PROVIDER=ollama
OLLAMA_BASE_URL=http://127.0.0.1:11434
OLLAMA_MODEL=gemma4:latest
```
*(Or set `AI_PROVIDER=gemini` with `GEMINI_API_KEY` and `GEMINI_MODEL`.)*

### 2. Run the FastAPI Backend
```powershell
cd backend
.\.venv\Scripts\python.exe -m uvicorn app.main:app --host 127.0.0.1 --port 8000
```
- Swagger UI: `http://127.0.0.1:8000/docs`
- Health Check: `http://127.0.0.1:8000/health`

### 3. Build the C# AutoCAD Plugin & CAD Engine
```powershell
dotnet build plugin/DesignSim.sln -c Debug
```

### 4. Load into AutoCAD 2026
1. Open AutoCAD 2026 with a metric drawing (`acadiso.dwt`).
2. Run `NETLOAD` and select `plugin/DesignSim.Plugin/bin/Debug/<net8.0-windows or net10.0-windows>/DesignSim.Plugin.dll` (or `DesignSim.CadEngine.dll` for standalone CAD engine commands).
3. Run `DESIGNSIM` for the dockable WPF sidebar, or `CREATEBOX`, `DSLINE`, `DSRECTANGLE`, `DSCIRCLE`, `DSCYLINDER`, `DSEXTRUDE`, `DSBOOLEAN` for CAD engine tests.

### 5. Run Automated Tests
```powershell
# Backend & AI tests (40 tests)
cd backend
.\.venv\Scripts\python.exe -m pytest -v

# CAD Engine & Plugin C# unit tests (29 tests total)
dotnet run --project plugin/DesignSim.Plugin.Tests/DesignSim.Plugin.Tests.csproj
dotnet run --project plugin/DesignSim.CadEngine.Tests/DesignSim.CadEngine.Tests.csproj
```

## Current Supported Geometry & Known Limitations
- **Day 1 Supported Geometry**: `mounting_plate` (4-corner symmetric holes), `rectangular_plate` / `box`, `cylinder` (`Solid3d` primitives, `Extrude`, `BooleanOperation`), plus 2D `Line`, closed `Polyline`, and `Circle`.
- **Known Limitations**:
  - AutoCAD 2026.1.2 (`25.1.179.0`) targets `net10.0`, so `Directory.Build.props` selects `net10.0-windows` for AutoCAD-referencing projects (`DesignSim.Core` remains `net8.0-windows`).
  - Interactive AutoCAD GUI execution (`NETLOAD`, `DESIGNSIM`, `MASSPROP`) requires manual testing inside AutoCAD 2026.
  - Sketch-to-CAD (`POST /generate/image`), `/clarify`, `/modify`, `/report`, and `/history` return `501 Not Implemented` (scheduled for Days 3–5).
  - Live Gemini verification requires supplying `GEMINI_API_KEY` and `GEMINI_MODEL`.
