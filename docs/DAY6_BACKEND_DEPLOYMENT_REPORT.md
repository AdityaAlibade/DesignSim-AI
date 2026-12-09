# DesignSim AI — Day 6 Backend Deployment Report

**Owner**: Pushp Tandekar (Member 4)  
**Release Candidate Location**: [dist/DesignSimAI/](file:///c:/Users/aliba/Desktop/DesignSim-AI/dist/DesignSimAI)  

---

## 1. Release Artifacts & Automation Scripts

- [scripts/setup-backend.ps1](file:///c:/Users/aliba/Desktop/DesignSim-AI/scripts/setup-backend.ps1) — Non-destructive venv creation, `pip install -r requirements.txt`, `pip check`, `.env.example -> .env` copy if missing, SQLite schema init check.
- [scripts/start-backend.ps1](file:///c:/Users/aliba/Desktop/DesignSim-AI/scripts/start-backend.ps1) — Preflight import + DB schema verification + Uvicorn launch on `127.0.0.1:8000` with Swagger URL printout.
- [scripts/smoke-test-backend.ps1](file:///c:/Users/aliba/Desktop/DesignSim-AI/scripts/smoke-test-backend.ps1) — Automated verification against running server (`/`, `/health`, `/openapi.json`, `/validate`, `/analyze`, `/history`, optional `-IncludeLiveAi`).
- [scripts/package-backend.ps1](file:///c:/Users/aliba/Desktop/DesignSim-AI/scripts/package-backend.ps1) — Stages `42` clean backend files + `contracts/` + deployment scripts + SHA-256 [BACKEND_RELEASE_MANIFEST.json](file:///c:/Users/aliba/Desktop/DesignSim-AI/dist/DesignSimAI/BACKEND_RELEASE_MANIFEST.json) without touching Member 1/2 plugin DLLs (`dist/DesignSimAI/plugin/`, `DesignSimAI.bundle/`).

## 2. Live Packaged Release Verification (`task-4205`)

- Launched `uvicorn app.main:app --host 127.0.0.1 --port 8021` directly inside **`dist\DesignSimAI\backend`** against isolated SQLite DB:
  - Cold startup readiness: **`5,377 ms`** (`5.38 s`).
  - `smoke-test-backend.ps1 -IncludeLiveAi`: **`7 / 7` checks PASSED** (`135x75x7` live `gemma4:latest` ready).
  - Full `R1 -> R2 -> R3 restore -> /report` lifecycle + stop/restart server + `backup_database`: **`3/3` revisions persisted**, backup integrity **`ok: True`**.
