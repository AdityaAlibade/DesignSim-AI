# DesignSim AI — Day 4 Member 4 Error Resolution Log

**Author**: Member 4 — Pushp Tandekar  
**Status**: All discovered Day 4 backend & integration defects resolved and verified.

---

## Defect 1: Working Directory Sensitive `.env` & SQLite Resolution (`config.py`)

- **Root Cause**: `SettingsConfigDict` used relative `env_file=".env"` and `database_url="sqlite:///./data/designsim.db"`, causing Uvicorn or `pytest` started from repository root instead of `backend/` to miss `backend/.env` (`ai_provider` fell back to unconfigured `"gemini"` instead of `"ollama"`).
- **Resolution**: Anchored `DEFAULT_ENV_FILE = BACKEND_DIR / ".env"` and added `Settings.resolve_sqlite_path()` in [config.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/config.py).
- **Verification**: Ran HTTP checks & `pytest` from `backend/` cleanly and verified `/health` returned `ai_provider: "ollama"`, `provider_available: true`, `database_connected: true`.

---

## Defect 2: `FastAPIError` on Union Return Annotations (`JSONResponse | dict[str, Any]`)

- **Root Cause**: Initial routes in [history.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/api/history.py) annotated `-> dict[str, Any] | JSONResponse` without `response_model=None`, causing FastAPI to fail generating a Pydantic response model for `fastapi.responses.JSONResponse` at router registration time.
- **Resolution**: Added explicit `response_model=None` to all 10 routes in `history.py`.
- **Verification**: Full FastAPI OpenAPI schema generation and `pytest` collection (`134 items` collected, `0` errors) succeeded immediately.

---

## Defect 3: HTTP Live Test Script / API Payload Field Alignment

- **Root Cause**: Initial live HTTP smoke script sent incorrect draft keys (`prompt` instead of `original_prompt`, top-level `design_id` instead of `p['design']['design_id']`, `lifecycle_status` instead of `revision_status`, `rs['analysis']` instead of `rs['revision']['engineering_analysis']`).
- **Resolution**: Verified exact field names directly in [history.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/api/history.py) and [repository.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/db/repository.py) and confirmed the documented HTTP JSON shapes work end-to-end against Uvicorn.

---

## Defect 4: C# `--live-backend` Integration Assertion Outdated After `/report` Replaced `501` Stub

- **Root Cause**: [Program.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.Plugin.Tests/Program.cs#L1172) previously asserted `!liveRepOk && liveRepMsg.Contains("501")` when `POST /report` was still a `501` placeholder. Once Member 4 implemented live `POST /report` (`HTTP 200`), that live integration assertion needed updating while keeping offline mocked `501` unit test coverage intact.
- **Resolution**: Updated `--live-backend` line 1172 in [Program.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.Plugin.Tests/Program.cs#L1172) to assert `liveRepOk && liveRepMsg.Contains("Received engineering report payload")`.
- **Verification**: Rebuilt `DesignSim.Plugin.Tests` and ran `--live-backend` against isolated live Uvicorn (`127.0.0.1:8014`): **54 passed, 0 failed** (45 offline + 9 live HTTP).

---

## Defect 5: WAL/SHM Temp SQLite Files Untracked Risk

- **Root Cause**: `.gitignore` ignored `*.db` and `backend/data/`, but SQLite WAL mode creates `*.db-wal` and `*.db-shm` sidecar files.
- **Resolution**: Added `*.db-wal` and `*.db-shm` patterns to [.gitignore](file:///c:/Users/aliba/Desktop/DesignSim-AI/.gitignore) and cleaned up temporary smoke DB artifacts.
