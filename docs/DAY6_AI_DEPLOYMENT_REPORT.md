# DesignSim AI — Day 6 AI Deployment & Environment Readiness Report

**Owner**: Member 3 — Pawan Ghule  

---

## 1. Runtime Environment & Dependencies Verified

- **Python Virtual Environment**: `C:\Users\aliba\Desktop\DesignSim-AI\backend\.venv\Scripts\python.exe` (`Python 3.14.0`).
- **Dependency Integrity**: `pip check` -> `No broken requirements found.`
- **Compilation**: `python -m compileall -q backend\app` -> exit code `0`.
- **Ollama Daemon**: `ollama version is 0.40.21` running at `http://127.0.0.1:11434`.
- **Installed Ollama Models**: `gemma4:latest` (`6.6 GB`), `qwen2.5-coder:7b` (`4.7 GB`), `llama3.1:8b` (`4.9 GB`), `qwen2.5:3b` (`1.9 GB`). Default demo model: **`gemma4:latest`**.

## 2. Configuration Hygiene (No Exposed Secrets)

Reviewed [backend/.env.example](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/.env.example) and runtime [config.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/config.py):
- Active `.env` verified non-destructively: `AI_PROVIDER=ollama`, `OLLAMA_BASE_URL=http://127.0.0.1:11434`, `OLLAMA_MODEL=gemma4:latest`, `GEMINI_KEY_SET=False`, `AI_TIMEOUT_SECONDS=60`.
- Documented non-secret options cleanly in `.env.example`: `OLLAMA_KEEP_ALIVE=10m` and `AI_DEBUG_LOGGING=false`.
- `GEMINI_API_KEY` remains blank in `.env.example` and unconfigured locally — zero API credentials in version control or docs.

## 3. Recommended Demo Startup Procedure

```powershell
# 1. Confirm Ollama is running & pre-warm gemma4:latest (avoids 22s cold first-request delay)
ollama list
curl.exe -s http://127.0.0.1:11434/api/chat -d "{\"model\":\"gemma4:latest\",\"messages\":[{\"role\":\"user\",\"content\":\"ok\"}],\"keep_alive\":\"10m\",\"stream\":false}"

# 2. Start Backend
cd C:\Users\aliba\Desktop\DesignSim-AI\backend
.\.venv\Scripts\python.exe -m uvicorn app.main:app --host 127.0.0.1 --port 8000
```
