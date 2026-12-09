# DesignSim AI

**DesignSim AI** is an AI-assisted native **AutoCAD 2026** engineering prototype that converts natural-language design descriptions and dimensioned engineering sketches into validated parametric **3D `Solid3d` AutoCAD entities**, paired with deterministic engineering calculations and immutable SQLite revision history.

> **Prototype & Release Status**: Automated tests, Release builds (`x64`), AI/backend benchmarks, SQLite WAL persistence, and clean isolated package installation are verified (`1.0.0-RC2`). Combined interactive AutoCAD 2026 GUI manual verification (`MT-01`–`MT-35`) is prepared and pending execution by the team.

---

## 1. Problem Statement & Solution

- **Problem**: Manual parametric 3D CAD creation in AutoCAD involves repetitive coordinate calculation, Boolean cutting, drawing revision tracking, and engineering mass/volume verification.
- **Solution**: DesignSim AI separates **AI intent interpretation** (producing a strict `schema_version = "1.0"` JSON contract with a **strict no-assumption policy**) from **deterministic engineering validation** (Python + C#) and **native AutoCAD `Solid3d` execution** (AutoCAD .NET API). AI never generates C# code or unrestricted AutoCAD commands.

## 2. Key Features

- **Text-to-CAD (`POST /generate/text`)**: Converts explicit engineering prompts into validated native `Solid3d` entities (`rectangular_plate`, `mounting_plate`, `box`, `cylinder`, `l_bracket`, `circular_flange`).
- **Sketch-to-CAD (`POST /generate/image`)**: OpenCV preprocessing + multimodal Vision AI extraction with `<= 1280 px` bounded transfer and zero pixel-to-millimetre guessing.
- **Multi-Round Clarification (`POST /clarify`)**: Preserves previously supplied parameters across rounds and never guesses missing or conflicting dimensions.
- **Direct Parameter Editing & NL Modification (`POST /modify`)**: Industrial dark-theme WPF sidebar (`MainPalette.xaml`) for direct field edits or relative/percentage/absolute natural language updates (`Change thickness to 8 mm`, `Increase length by 20 mm`, `Increase width by 25%`, `Change material to steel`).
- **Deterministic Engineering Validation & Analysis (`POST /validate`, `POST /analyze`, `POST /report`)**: Rejects negative/zero/non-finite dimensions, invalid hole clearances/overlaps, and conflicting aliases; computes analytical net volume and nominal mass for `7` material families (`aluminium`, `steel`, `stainless_steel`, `copper`, `brass`, `titanium`, `abs_plastic`), returning `null` mass for unknown materials.
- **SQLite Design History, Restoration & Sync Recovery**: Persistent WAL `v2` database with pre-CAD operation reservation, SHA-256 idempotency, stale `409` protection, immutable `R1 → R5` restoration, and one-click `Retry Sync`.
- **Safe CAD Regeneration & Export**: Atomic `TransactionHelper` rollback preserving existing geometry on failures, rigid translation/`Z`-rotation preservation, explicit `(x, y)` hole layout support, and isolated `Wblock` `.dwg` / `.dxf` export.

## 3. Supported Geometry & Reference Conventions

| Geometry Type | Required Parameters (`mm` canonical) | Analytical Volume Formula |
|---|---|---|
| `rectangular_plate` | `length`, `width`, `thickness` *(optional center/explicit hole)* | $L \times W \times T$ |
| `mounting_plate` | `length`, `width`, `thickness`, `hole_count`, `hole_diameter`, `edge_offset` or `hole_positions` | $(L \times W - N \pi r^2) \times T$ |
| `box` | `length`, `width`, `height` | $L \times W \times H$ |
| `cylinder` | `radius` or `diameter`, `height` | $\pi r^2 H$ |
| `l_bracket` | `length`, `width`, `height`, `thickness` | $W \times T \times (L + H - T)$ |
| `circular_flange` | `outer_diameter`, `inner_diameter`/`bore_diameter`, `thickness`, `bolt_hole_*` | $\pi T (R_o^2 - R_i^2 - N r_b^2)$ |
| Strict validation models | `square_plate`, `circular_plate`, `hollow_cylinder` | Matching axial/plate formulas |

*(Unsupported inputs such as assemblies, gears, engines, blind/countersunk holes return controlled `unsupported` responses and never fall back to placeholder boxes.)*

## 4. System Architecture & Technology Stack

```mermaid
flowchart LR
    U[Engineer Prompt / Sketch] --> UI[AutoCAD 2026 WPF Sidebar<br/>DesignSim.Plugin net10.0-windows]
    UI -->|REST JSON + Multipart| API[FastAPI Backend<br/>Python 3.14 / Pydantic v2]
    API --> AI[Ollama gemma4:latest + OpenCV]
    AI -->|Strict JSON v1.0| VAL[Deterministic Engineering Validator<br/>& Calculations]
    VAL -->|Candidate Rev + Operation ID| DB[(SQLite WAL v2)]
    UI -->|Validated Spec| CAD[C# Native CAD Engine<br/>DesignSim.CadEngine Solid3d]
    CAD -->|Confirm + Measured Volume| API
```

- **AutoCAD Plugin & CAD Engine**: C# 12, WPF/XAML (`DesignSimTheme.xaml`), AutoCAD 2026 Managed .NET API (`AcMgd.dll`, `AcDbMgd.dll`, `AcCoreMgd.dll`, `CopyLocal=False`), `net10.0-windows` (auto-selected via `plugin/Directory.Build.props`) & `net8.0-windows` (`DesignSim.Core` / `DesignSim.CadEngine.Tests`).
- **Backend, AI & Storage**: Python `3.14.0`, FastAPI `0.165.0`, Uvicorn `0.55.0`, Pydantic `2.14.4`, SQLite `3.50.4` (`WAL`), OpenCV `5.1.0`, NumPy `2.5.5`, Pillow `13.0.0`, Ollama `0.40.21` (`gemma4:latest`), optional Gemini SDK (`google-genai`, unconfigured by default).

## 5. Repository Structure

```text
DesignSim-AI/
├── plugin/                  # DesignSim.sln, Plugin UI, CadEngine, Core DTOs, C# test projects
├── backend/                 # FastAPI app (ai/, api/, db/, engineering/, schemas/), scripts/, tests/
├── contracts/               # Frozen JSON Schema v1.0 & canonical fixtures
├── examples/                # Reference JSON specs, demo prompts, synthetic sketches, CAD guide
├── test-data/               # Regression & benchmark datasets (day4..day6)
├── scripts/                 # setup-backend.ps1, start-backend.ps1, smoke-test-backend.ps1, packagers
├── docs/                    # Architecture, manuals, API/DB specs, Day 1-7 reports, handover
└── README.md
```

## 6. Installation & Quick Start

### Prerequisites
- Windows 10/11 x64, Autodesk **AutoCAD 2026** (`acadiso.dwt`, metric `INSUNITS=4`)
- .NET SDK `8.0+` & `10.0`/`11.0` runtime matching AutoCAD 2026.1+
- Python `3.12+` (`3.14.0` tested)
- Ollama (`0.40.21`) with `gemma4:latest` pulled locally (`ollama ls`)

### Backend Setup & Launch
1. Configure backend environment (or let `setup-backend.ps1` create `backend\.env` safely from `backend\.env.example`):
   ```powershell
   .\scripts\setup-backend.ps1
   .\scripts\start-backend.ps1
   ```
2. Verify connectivity & health:
   ```powershell
   .\scripts\smoke-test-backend.ps1 -IncludeLiveAi
   ```
   - Backend Root: `http://127.0.0.1:8000/` | Health: `/health` | Swagger: `/docs` | OpenAPI: `/openapi.json`

### AutoCAD Plugin Loading
1. Start AutoCAD 2026 with a metric template (`acadiso.dwt`).
2. Run `NETLOAD` and select the packaged Release assembly: `dist\DesignSimAI\plugin\DesignSim.Plugin.dll` *(keep sibling DLLs & `DesignSim.Plugin.config.json` in the same folder; never disable `SECURELOAD`)*.
3. Execute `DESIGNSIM` to open the dockable sidebar.

*(Detailed steps in [docs/PLUGIN_INSTALLATION_GUIDE.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/PLUGIN_INSTALLATION_GUIDE.md) and [docs/USER_MANUAL.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/USER_MANUAL.md).)*

## 7. Example Prompts, Sketches & Revision History

- **Prompt Library**: See [examples/prompts/demonstration_prompts.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/examples/prompts/demonstration_prompts.md).
- **Synthetic Sketch Fixtures**: See [examples/sketches/README.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/examples/sketches/README.md).
- **Reference JSON Contracts**: See [examples/specifications/](file:///c:/Users/aliba/Desktop/DesignSim-AI/examples/specifications).
- **Engineering Analysis & Revision Restoration**: Every confirmed modification (`R1 → R2 → R3 → R4`) stores an immutable JSON snapshot + nominal engineering calculation; restoring `R1` appends `R5` without overwriting `R1–R4` or calling AI.

## 8. Verified Automated Test & Benchmark Summary

| Suite | Result | Notes |
|---|---|---|
| Python Offline Tests (`pytest -m "not live_ollama and not live_ai"`) | **`146 / 146` PASS** | Zero failures (`pip check` & `compileall` clean) |
| Python Live Ollama Suite (`pytest -m live_ollama`, `gemma4:latest`) | **`20 / 20` PASS** | Live text, units, clarify, modify, 5 sketches |
| C# `CadEngine.Tests` (`Debug\|x64` & `Release\|x64`) | **`41 / 41` PASS** | Host-independent geometry math, holes, 19 fixtures |
| C# `Plugin.Tests` (`Release\|x64` + `--live-backend` + `--verify-package`) | **`66 / 66` PASS** | Live HTTP `MainViewModel` + package checksum closure |
| AI Benchmark (`day6-v3.0`, live `gemma4:latest`, `n=95`) | **`95 / 95` executed** | `100%` JSON validity, `100%` class/text/mod/clarify, `83.33%` digital sketch, `0%` post-val false-ready, warm median `1,657.8 ms` |
| Backend Benchmark (`day6-backend-v2.0`, `n=100`) | **`100 / 100` PASS** | `/health` P95 `45.40 ms`, `/history` P95 `28.58 ms`, `0` SQLite integrity/FK violations |

*(Interactive AutoCAD 2026 desktop GUI tests remain `PENDING` combined manual verification in [docs/DAY7_MASTER_MANUAL_TESTING_GUIDE.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/DAY7_MASTER_MANUAL_TESTING_GUIDE.md).)*

## 9. Known Limitations & Future Scope

- Full scope boundaries are recorded in [docs/KNOWN_LIMITATIONS.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/KNOWN_LIMITATIONS.md); post-prototype extensions are outlined in [docs/FUTURE_SCOPE.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/FUTURE_SCOPE.md).
- **Quick Troubleshooting**: See [docs/PLUGIN_TROUBLESHOOTING.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/PLUGIN_TROUBLESHOOTING.md) and [docs/BACKEND_TROUBLESHOOTING.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/BACKEND_TROUBLESHOOTING.md).

## 10. Team Members

- **Aditya Bachute** — Member 1: AutoCAD Plugin & WPF UI Developer
- **Aditya Alibade** — Member 2: CAD Geometry Engine Developer
- **Pawan Ghule** — Member 3: AI & Computer Vision Developer
- **Pushp Tandekar** — Member 4: Backend & Engineering Developer

*(Project repository ownership retained by the DesignSim AI project team; no separate third-party open-source license file has been declared.)*
