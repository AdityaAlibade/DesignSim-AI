# Team Responsibilities

## Member 1 — AutoCAD Plugin & UI Developer (`feature/plugin-ui`)
- Plugin initialization, `Directory.Build.props`, and `NETLOAD` packaging
- WPF dockable `PaletteSet` sidebar (`DesignSimSidebar.xaml`)
- Text prompt interface and sketch file upload workflow
- Editable parameter panel and status/clarification display
- REST API integration via `DesignSim.Core.Services.BackendApiClient`

## Member 2 — CAD Engine Developer (`feature/cad-engine`)
- Native AutoCAD 2D profile and 3D `Solid3d` generation (`DesignSim.CadEngine`)
- Extrusion, cylinder hole creation, and Boolean subtraction operations
- Parameter-based regeneration and feature history tracking
- Native DWG/STEP/STL CAD export support

## Member 3 — AI & Computer Vision Developer (`feature/ai-vision`)
- Natural-language prompt interpretation with `google-genai` (`text_interpreter.py`)
- Engineering sketch preprocessing (`image_processing.py`) and vision parsing (`vision_service.py`)
- Strict missing-dimension detection (`clarification.py`) — never invent dimensions
- Conversational parameter editing prompts

## Member 4 — Backend & Engineering Analysis Developer (`feature/backend-analysis`)
- FastAPI REST endpoints and Pydantic schema enforcement
- Deterministic geometric validation (`validator.py`) and material/mass/volume calculations (`calculator.py`)
- SQLite + SQLAlchemy design history persistence
- Integration test suite (`pytest`) and engineering report generation

