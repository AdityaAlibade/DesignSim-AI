# DesignSim AI — Plugin Installation Guide (Day 6 Release Package)

**Supported Target**: Windows 10/11 (x64), **AutoCAD 2026** (x64, .NET 10 managed host runtime)

---

## 1. Prerequisites
1. **AutoCAD 2026** installed on Windows x64 (`acdbmgd.runtimeconfig.json` indicating `net10.0`).
2. **DesignSim AI Backend** running locally (`http://127.0.0.1:8000` default) via Uvicorn (`backend\app\main.py`) with configured SQLite and Ollama (`gemma4:latest`) / Gemini on the backend host.
3. No Visual Studio or source repository checkout is required on the target machine.

---

## 2. Package Contents (`dist\DesignSimAI\`)
- `plugin\DesignSim.Plugin.dll` — Main AutoCAD `.NET` UI plugin (`IExtensionApplication` + `DESIGNSIM` command)
- `plugin\DesignSim.CadEngine.dll` — Native AutoCAD `Solid3d` geometry engine
- `plugin\DesignSim.Core.dll` — Shared API DTOs and engineering specification contracts
- `plugin\DesignSim.Plugin.deps.json` — Managed dependency graph
- `plugin\DesignSim.Plugin.config.json` — Active portable runtime configuration
- `plugin\DesignSim.Plugin.config.example.json` — Default clean configuration reference
- `DesignSimAI.bundle\` — Optional AutoCAD `ApplicationPlugins` bundle (`PackageContents.xml` + `Contents\Windows\`)
- `INSTALL.md`, `CONFIGURATION.md`, `TROUBLESHOOTING.md`, `RELEASE_MANIFEST.json`

---

## 3. Recommended Installation (`NETLOAD`)
1. Copy the complete `dist\DesignSimAI\plugin\` folder to a local directory on the target workstation (e.g., `C:\ProgramData\DesignSimAI\plugin\`).
   - Keep **all files together** inside the same folder (`DesignSim.CadEngine.dll` and `DesignSim.Core.dll` must remain next to `DesignSim.Plugin.dll`).
2. Configure `DesignSim.Plugin.config.json` if the FastAPI server URL or timeouts differ from `http://127.0.0.1:8000`.
3. Launch **AutoCAD 2026** and open a metric drawing (`INSUNITS = 4` / millimeters recommended).
4. Type `NETLOAD` on the AutoCAD command line and select `C:\ProgramData\DesignSimAI\plugin\DesignSim.Plugin.dll`.
5. If AutoCAD prompts for unsigned assembly confirmation (`SECURELOAD`), review the file path and click **Load Once** (or **Always Load** only for verified builds). Do **not** set `SECURELOAD = 0`.
6. Confirm the command line prints:
   `[DesignSim AI] Plugin loaded. Run DESIGNSIM for the sidebar or CREATEBOX for a 100x60x5 mm test solid.`
7. Type `DESIGNSIM` to open the dockable **DesignSim AI** sidebar and verify the header pill shows **Online** (green).

---

## 4. Safe Update, Rollback & Uninstallation
- **Update / Rollback**: Save all open drawings and **close AutoCAD 2026 completely** (`NETLOAD` cannot unload an already-loaded .NET assembly in a running session). Back up `DesignSim.Plugin.config.json`, replace the `plugin\` folder contents from the target/previous release package, restore your config file, and restart AutoCAD (`DesignSim` backend SQLite data under `backend\` is unaffected).
- **Uninstall**: Close AutoCAD 2026 cleanly and delete the deployed `C:\ProgramData\DesignSimAI\` directory (and optionally `%LOCALAPPDATA%\DesignSimAI\logs\` logs).
