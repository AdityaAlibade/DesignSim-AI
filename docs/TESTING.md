# Testing Guide

## 1. Backend Automated Tests (`pytest`)

Run from `backend/`:

```bash
cd backend
python -m pytest -v
```

What is covered on Day 1:
- `GET /health` response and Gemini configuration status flags
- `POST /generate/text` mock mounting plate contract verification
- `POST /validate` valid mounting plate and negative-dimension rejection
- Missing-dimension clarification logic (verifying `None` values are never invented)
- Mocked Gemini `TextInterpreter` structured JSON parsing
- Planned Days 2–6 endpoints returning `501 Not Implemented`

## 2. Plugin Build Verification (`dotnet build`)

Run from the repository root:

```bash
dotnet build plugin/DesignSim.sln -c Debug
```

## 3. Manual AutoCAD 2026 Verification

1. Start the FastAPI backend (`python -m uvicorn app.main:app --reload`).
2. `NETLOAD` `DesignSim.Plugin.dll` in AutoCAD 2026.
3. Run `CREATEBOX` and verify a `100 x 60 x 5 mm` `Solid3d` exists in ModelSpace (`LIST` or `PROPERTIES`).
4. Run `DESIGNSIM`, click **Generate CAD**, and confirm parameters populate from the backend and create the native solid.

