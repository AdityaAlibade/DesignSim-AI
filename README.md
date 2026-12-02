# DesignSim AI

**DesignSim AI** is an AI-powered native AutoCAD 2026 plugin that converts natural-language engineering prompts and hand-drawn sketches into editable native 2D and 3D CAD models.

## Key Features (Day 1 Foundation)

- **Native AutoCAD 2026 Integration**: C# 12 / .NET 8 (`net8.0-windows`, x64) plugin with a dockable WPF sidebar (`DESIGNSIM`) and native `Solid3d` geometry generation (`CREATEBOX`).
- **Modular CAD Architecture**: Strict separation between UI (`DesignSim.Plugin`), geometry engine (`DesignSim.CadEngine`), and shared contracts (`DesignSim.Core`).
- **FastAPI REST Backend**: Python backend with Swagger UI (`/docs`), `/health`, mock `/generate/text`, deterministic `/validate`, and stubs for Days 2–6 endpoints.
- **Gemini AI Integration**: Environment-configured `google-genai` module (`GEMINI_API_KEY`, `GEMINI_MODEL`) enforcing strict JSON output without inventing missing dimensions.
- **Shared JSON Contract**: Canonical schema in [contracts/design_schema.json](contracts/design_schema.json) and example in [contracts/examples/mounting_plate.json](contracts/examples/mounting_plate.json).

## Quick Start

1. **Start the Python Backend** (from `backend/`):
   ```bash
   python -m uvicorn app.main:app --reload
   ```
   Open Swagger docs at http://127.0.0.1:8000/docs

2. **Build & Load the AutoCAD Plugin**:
   ```bash
   dotnet build plugin/DesignSim.sln -c Debug
   ```
   Inside AutoCAD 2026, run `NETLOAD` and select `DesignSim.Plugin.dll` from `plugin/DesignSim.Plugin/bin/Debug/<net8.0-windows or net10.0-windows>/`.
   - Run `DESIGNSIM` to open the dockable WPF sidebar.
   - Run `CREATEBOX` to create a `100 x 60 x 5 mm` native 3D solid.

## Documentation

- [Setup Guide](docs/SETUP.md)
- [Architecture](docs/ARCHITECTURE.md)
- [API Contract](docs/API_CONTRACT.md)
- [Team Responsibilities](docs/TEAM_RESPONSIBILITIES.md)
- [Seven-Day Development Roadmap](docs/DEVELOPMENT_ROADMAP.md)
- [Testing Guide](docs/TESTING.md)

