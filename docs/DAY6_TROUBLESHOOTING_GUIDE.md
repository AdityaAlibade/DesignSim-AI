# DesignSim AI — Day 6 Consolidated Troubleshooting Guide

Consolidated operational troubleshooting across Plugin UI ([DAY6_PLUGIN_TROUBLESHOOTING.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/DAY6_PLUGIN_TROUBLESHOOTING.md)), CAD Engine ([DAY6_CAD_ENGINE_TROUBLESHOOTING.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/DAY6_CAD_ENGINE_TROUBLESHOOTING.md)), AI Pipeline ([DAY6_AI_TROUBLESHOOTING.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/DAY6_AI_TROUBLESHOOTING.md)), and Backend/Database ([DAY6_RELEASE_MANIFEST.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/DAY6_RELEASE_MANIFEST.md)):

| Category | Symptom | Cause | Actionable Resolution |
|---|---|---|---|
| **Plugin Load** | `DESIGNSIM` unknown or `FileNotFoundException` | Wrong folder or missing sibling DLLs | Ensure `NETLOAD` targets `plugin\DesignSim.Plugin.dll` with `DesignSim.CadEngine.dll`, `DesignSim.Core.dll`, `deps.json`, and `config.json` in the same folder |
| **Plugin Update** | Old plugin behavior persists after rebuild | .NET assembly loaded in running `acad.exe` | Save drawing, close AutoCAD completely, replace DLLs, reopen AutoCAD (do NOT disable `SECURELOAD`) |
| **Units / Solids** | Drawing unit rejection or Boolean failure | `INSUNITS` incompatible or invalid hole clearance | Use metric `acadiso.dwt` (`INSUNITS=4` mm) and supply clearances `>= hole_diameter` apart and inside plate bounds |
| **Backend Offline** | Sidebar red/amber, `/health` fails | Uvicorn not running or wrong `backend_url` | Run `.\scripts\start-backend.ps1`; verify `http://127.0.0.1:8000/health`; click **Reconnect** |
| **AI Unavailable** | `provider_ready=false` or HTTP `503` | Ollama daemon stopped or `gemma4:latest` absent | Start Ollama and confirm `ollama ls` includes `gemma4:latest`; deterministic `/validate`, `/analyze`, `/history`, `/restore` stay online |
| **Sync / 409 Conflict** | `STALE_DESIGN_REVISION` or `Sync Pending` | Client base behind DB or `/confirm` dropped | Click **Retry Sync** for pending confirm, or reload design via History before retrying modification |
| **Plugin Logs** | Need HTTP correlation / stack diagnosis | Runtime diagnostic trace needed | Inspect `%LOCALAPPDATA%\DesignSimAI\logs\designsim-plugin.log` (`1 MB` rotating, secret-redacted) |
