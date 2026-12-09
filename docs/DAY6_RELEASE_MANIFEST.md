# DesignSim AI — Day 6 Backend Release Manifest & Troubleshooting Handover

**Package Manifest File**: [BACKEND_RELEASE_MANIFEST.json](file:///c:/Users/aliba/Desktop/DesignSim-AI/dist/DesignSimAI/BACKEND_RELEASE_MANIFEST.json)  
**Git Commit**: `948b61b` (+ verified Day 4/5/6 workspace stabilization files)  
**Version**: `0.1.0` | **API Schema**: `1.0` (`OpenAPI 3.1.0`) | **DB Schema**: `v2` (`CURRENT_SCHEMA_VERSION=2`)  
**Tested Stack**: Python `3.14.0`, FastAPI `0.165.0`, Pydantic `2.14.4`, Uvicorn `0.55.0`, SQLite `3.50.4`, Ollama `0.40.21` (`gemma4:latest`)

---

## 1. Evidence-Based Troubleshooting Guide

| Failure Scenario | Cause | Verified Resolution |
|---|---|---|
| `setup-backend.ps1` reports missing Python | Python not in `PATH` | Install Python 3.12+ (`3.14.0` tested) with `Add to PATH` enabled and re-run setup |
| Backend startup port conflict (`Errno 10048`) | Another process holds `:8000` | Check `netstat -ano \| findstr :8000` or start with `.\scripts\start-backend.ps1 -Port 8001` (update plugin config URL to match) |
| `/health` returns `status="degraded"` & `database_connected=false` | Invalid `DATABASE_URL` or read-only directory | Verify `DATABASE_URL` in `backend\.env` points to a writable directory; NEVER delete existing `designsim.db` |
| `/health` shows `provider_available=false` | Ollama service stopped or model absent | Start Ollama daemon & check `ollama list` shows `gemma4:latest`; deterministic `/validate`, `/analyze`, `/history`, `/restore` keep working |
| `409 STALE_DESIGN_REVISION` on `/modify` or `/confirm` | Client `expected_revision` behind DB head | Reload design via `GET /designs/{id}` in plugin sidebar and retry cleanly against current revision |
| `409 OPERATION_PAYLOAD_CONFLICT` | Same `operation_id` reused for different edit | Generate a fresh `operation_id` for new edits; reserve same `operation_id` only for idempotent retries |
| `503 DATABASE_UNAVAILABLE` | Locked/inaccessible SQLite file | Close competing DB viewers (`DB Browser`), confirm WAL `-shm`/`-wal` permissions, run `verify_database_integrity()` |
| Sync pending after CAD succeeded | `/confirm` network blip after CAD regen | Click Retry Sync in plugin (`POST /confirm` with saved `operation_id` commits idempotently without regenerating CAD) |
