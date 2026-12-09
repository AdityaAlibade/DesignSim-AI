# DesignSim AI — Day 6 Installation, Upgrade & Rollback Guide

**Target Platform**: Windows 11 (x64), AutoCAD 2026, Python `3.14.0` (3.12+ compatible), Ollama `0.40.21` (`gemma4:latest`)  

---

## 1. Step-by-Step Backend + Plugin Installation

1. **Prerequisites**: Verify Windows x64, AutoCAD 2026 (`acadiso.dwt`, metric `INSUNITS=4`), Python `3.12+` in `PATH`, and Ollama installed (`ollama list` includes `gemma4:latest`).
2. **Configure & Setup Backend**:
   ```powershell
   cd C:\Users\aliba\Desktop\DesignSim-AI
   .\scripts\setup-backend.ps1
   ```
   Inspect `backend\.env` (`AI_PROVIDER=ollama`, `OLLAMA_MODEL=gemma4:latest`, `BACKEND_HOST=127.0.0.1`, `BACKEND_PORT=8000`). Leave `GEMINI_API_KEY` blank unless authorized cloud usage is configured.
3. **Start Backend & Run Smoke Test**:
   ```powershell
   .\scripts\start-backend.ps1
   # In another PowerShell terminal:
   .\scripts\smoke-test-backend.ps1 -BaseUrl http://127.0.0.1:8000
   ```
4. **Load AutoCAD Plugin** (Member 1 & 2 release package):
   Open AutoCAD 2026 -> `NETLOAD` `dist\DesignSimAI\plugin\DesignSim.Plugin.dll` -> run `DESIGNSIM`.

## 2. Upgrade & Rollback Procedure

1. **Before Upgrading**: Stop `uvicorn` cleanly (`Ctrl+C`), back up `.env` and SQLite database using SQLite online backup:
   ```powershell
   cd backend
   .\.venv\Scripts\python.exe -c "from app.db.database import backup_database, verify_database_integrity; dst = backup_database('backups/pre_upgrade.db'); print(dst, verify_database_integrity(dst))"
   ```
2. **Deploy New Package**: Run `.\scripts\package-backend.ps1` / extract updated `backend\app\`, preserve `.env` and `designsim.db`, run `.\scripts\setup-backend.ps1`, start backend, and run `.\scripts\smoke-test-backend.ps1`.
3. **Rollback**: Stop backend, restore previous `backend\app\` binaries and the verified `backups\pre_upgrade.db` copy (do NOT downgrade code against an incompatible newer schema version without restoring the matching DB backup), restart, and verify `/health` schema version.
