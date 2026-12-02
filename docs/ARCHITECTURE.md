# System Architecture

## End-to-End Workflow

```text
User input inside AutoCAD (DESIGNSIM WPF Sidebar)
  -> C# WPF Plugin (DesignSim.Plugin)
  -> FastAPI REST API (backend/app/api/routes.py)
  -> Gemini AI Interpretation (backend/app/ai/)
  -> Structured JSON Contract (contracts/design_schema.json)
  -> Deterministic Backend Validation (backend/app/engineering/validator.py)
  -> AutoCAD Plugin (DesignSim.Core)
  -> Native CAD Engine (DesignSim.CadEngine)
  -> Editable Native AutoCAD 3D Solid (Solid3d)
```

## Plugin Solution Layout (`plugin/`)

- **`DesignSim.Core`**: Shared C# DTOs (`DesignSpecification`, `DesignParameters`) and REST API client (`BackendApiClient`). Zero AutoCAD UI or database dependencies.
- **`DesignSim.CadEngine`**: Pure AutoCAD geometry generation (`SolidBoxGenerator`, `CadEngineService`) using `DocumentLock`, `Transaction`, and `Solid3d`.
- **`DesignSim.Plugin`**: `IExtensionApplication` entry point (`PluginEntry`), AutoCAD commands (`DESIGNSIM`, `CREATEBOX`), and dockable WPF `PaletteSet` UI (`DesignSimSidebar.xaml`).

## Backend Layout (`backend/app/`)

- **`api/`**: FastAPI routers (`routes.py` for Day 1 endpoints, `planned.py` for Days 2–6 stubs).
- **`schemas/`**: Pydantic models mirroring `contracts/design_schema.json`.
- **`ai/`**: `google-genai` wrapper (`gemini_service.py`), prompt templates, text/vision interpreters, OpenCV preprocessing, and missing-dimension clarification logic.
- **`engineering/`**: Deterministic geometric validation and physical property calculations (no AI-guessed numbers).

