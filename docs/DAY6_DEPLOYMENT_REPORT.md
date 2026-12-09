# DesignSim AI — Day 6 Master Deployment & Packaging Report

**Packager Script**: [package-release.ps1](file:///c:/Users/aliba/Desktop/DesignSim-AI/scripts/package-release.ps1) (orchestrating [package-plugin.ps1](file:///c:/Users/aliba/Desktop/DesignSim-AI/scripts/package-plugin.ps1) + [package-backend.ps1](file:///c:/Users/aliba/Desktop/DesignSim-AI/scripts/package-backend.ps1))  
**Release Directory**: `C:\Users\aliba\Desktop\DesignSim-AI\dist\DesignSimAI` (`87` checksummed files in `RELEASE_CHECKSUMS.sha256`)  
**Release Archive**: `C:\Users\aliba\Desktop\DesignSim-AI\dist\DesignSim-AI-1.0.0-RC1-win-x64.zip` (`482.56 KB`)  
**Archive SHA-256**: `3B53001BF6E04139F10A8F1842E678A341C9E633FCFB37CB6B7C55B350517F6E` ([.sha256](file:///c:/Users/aliba/Desktop/DesignSim-AI/dist/DesignSim-AI-1.0.0-RC1-win-x64.zip.sha256))

---

## 1. Exact Production Release DLLs & Parity Verification

All 6 files in `dist\DesignSimAI\plugin\` and `dist\DesignSimAI\DesignSimAI.bundle\Contents\Windows\` match the `Release|x64` build outputs byte-for-byte (`6/6` SHA-256 match):
- `C:\Users\aliba\Desktop\DesignSim-AI\plugin\DesignSim.Plugin\bin\x64\Release\net10.0-windows\DesignSim.Plugin.dll` (`278,016` bytes, SHA256 `2435629AF98F531A...`) — **Single `NETLOAD` Entry**
- `C:\Users\aliba\Desktop\DesignSim-AI\plugin\DesignSim.Plugin\bin\x64\Release\net10.0-windows\DesignSim.CadEngine.dll` (`137,216` bytes, SHA256 `205312CB68CE9DF2...`)
- `C:\Users\aliba\Desktop\DesignSim-AI\plugin\DesignSim.Plugin\bin\x64\Release\net10.0-windows\DesignSim.Core.dll` (`37,888` bytes, SHA256 `389880C650F57764...`)
- `DesignSim.Plugin.deps.json` (`1,972` bytes), `DesignSim.Plugin.config.json` (`167` bytes), `DesignSim.Plugin.config.example.json` (`167` bytes).

## 2. Package Closure & Upgrade/Rollback Guarantees

- Zero `.env`, zero `.db`/`.sqlite`, zero `__pycache__`/`*.pyc`, zero `*Tests*`, zero Autodesk SDK DLLs (`AcCoreMgd.dll`, `AcDbMgd.dll`, `AcMgd.dll`, `AdWindows.dll`), and zero hardcoded developer `Desktop` paths exist in `dist\DesignSimAI` (`57/57` `Plugin.Tests --verify-package` PASS).
- **Upgrade & Rollback**: Before replacing packaged binaries or backend scripts, stop AutoCAD and Uvicorn, back up existing `designsim.db` using online `sqlite3` `.backup()` ([DAY6_DATABASE_BACKUP_RECOVERY.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/DAY6_DATABASE_BACKUP_RECOVERY.md)) and back up `.env` / `DesignSim.Plugin.config.json`; to roll back, restore both prior binaries and the pre-upgrade DB backup together without running destructive downgrade scripts.
