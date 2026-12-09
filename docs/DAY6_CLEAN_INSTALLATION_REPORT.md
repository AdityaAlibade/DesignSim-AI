# DesignSim AI — Day 6 Clean Environment & Portable Installation Report

**Test Date**: `2026-12-09`  
**Isolated Test Path (Outside Repo, Containing Spaces)**: `C:\Users\aliba\AppData\Local\Temp\DesignSim RC1 Isolated` (plus backup restart check in `DesignSim RC1 Restore Check`)  
**Archive Verified**: `dist\DesignSim-AI-1.0.0-RC1-win-x64.zip` (`482.56 KB`, SHA256 `3B53001BF6E04139F10A8F1842E678A341C9E633FCFB37CB6B7C55B350517F6E`)

---

## 1. Executed Verification Steps (Non-AutoCAD Scope Completed Cleanly)

| Step | Action Executed Outside Development Repo | Actual Result | Duration / Evidence |
|---|---|---|---|
| `1` | Extracted `.zip` archive into `...\Temp\DesignSim RC1 Isolated` | **PASS** | `87 / 87` files matched `RELEASE_CHECKSUMS.sha256` (`mismatch = 0`) |
| `2` | Ran `.\scripts\setup-backend.ps1` creating fresh `.venv` & running `pip install -r requirements.txt` + `pip check` + SQLite `v2` init | **PASS** | `137.42 s` (`No broken requirements found.`, `OK schema_version=2`) |
| `3` | Started isolated Uvicorn (`:8022`) against fresh `data\designsim_rc1.db` | **PASS** | Startup ready in `2,880 ms`; `status=healthy`, `database_connected=true`, `provider_ready=true` (`ollama gemma4:latest`) |
| `4` | Executed `.\scripts\smoke-test-backend.ps1 -BaseUrl http://127.0.0.1:8022 -IncludeLiveAi` | **PASS** (`7/7`) | `/`, `/health`, `/openapi.json` (`3.1.0`), `/validate`, `/analyze` (`28,994.69 mm³`), `/history`, live `135x75x7` plate |
| `5` | Ran C# `DesignSim.Plugin.Tests.exe --live-backend --verify-package="..."` targeting `:8022` | **PASS** (`66/66`) | `0` failed; verified live HTTP `MainViewModel` flow + `RELEASE_MANIFEST.json` SHA-256 closure |
| `6` | Executed `R1–R5` REST lifecycle + online WAL backup (`rc1_bak.db`, `106,496` bytes) + server stop/restart from `rc1_bak.db` | **PASS** | `RESTART_FROM_BACKUP=OK current_rev=5 total_revs=5 integrity_ok=True` |
| `7` | Second physical machine installation & AutoCAD `NETLOAD` GUI check | **NOT MEASURED / PENDING** | Single workstation verified; AutoCAD desktop install pending (`MT-027..032, 113`) |
