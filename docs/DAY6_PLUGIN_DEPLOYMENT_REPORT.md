# DesignSim AI — Plugin Deployment & Verification Report

**Build Timestamp (UTC)**: `2026-12-09T10:36:01Z`  
**Packaging Script**: [scripts/package-plugin.ps1](file:///c:/Users/aliba/Desktop/DesignSim-AI/scripts/package-plugin.ps1)  
**Portable Output**: [dist/DesignSimAI/](file:///c:/Users/aliba/Desktop/DesignSim-AI/dist/DesignSimAI)  
**Release Manifest**: [dist/DesignSimAI/RELEASE_MANIFEST.json](file:///c:/Users/aliba/Desktop/DesignSim-AI/dist/DesignSimAI/RELEASE_MANIFEST.json)

---

## 1. Dependency Closure & Hardcoded Path Audit
- Audited production C# sources (`plugin\DesignSim.Plugin`, `DesignSim.CadEngine`, `DesignSim.Core`): **0** hardcoded user directories (`C:\Users\aliba\...`), **0** secrets or AI keys, **0** test binaries in package, and **0** AutoCAD proprietary SDK redistributables (`AcCoreMgd.dll`, `AcDbMgd.dll`, `AcMgd.dll` remain `Private=False` / `CopyLocal=False`).
- Packaging output closure (`dist\DesignSimAI\plugin\`):
  - `DesignSim.Plugin.dll` (`278,016` bytes)
  - `DesignSim.CadEngine.dll` (`137,728` bytes)
  - `DesignSim.Core.dll` (`37,888` bytes)
  - `DesignSim.Plugin.deps.json` (`1,972` bytes)
  - `DesignSim.Plugin.config.json` (`167` bytes)
  - `DesignSim.Plugin.config.example.json` (`167` bytes)

## 2. Optional AutoCAD Bundle
- Generated `dist\DesignSimAI\DesignSimAI.bundle\PackageContents.xml` (`SeriesMin="R25.0"`, `SeriesMax="R25.1"`, `LoadOnCommandInvocation="True"`, command `DESIGNSIM`) alongside identical Release DLLs under `Contents\Windows\`.
- **Verification Scope**: Packaging closure verified; live native `ApplicationPlugins` autoloading requires Day 6 combined AutoCAD desktop verification (`MT-M1-04`).

## 3. Clean Staging Verification
- Executed `package-plugin.ps1`, copied `dist\DesignSimAI` to `%TEMP%\DesignSimAI_CleanStaging`, and ran `DesignSim.Plugin.Tests.dll --verify-package=...`:
  - **Result**: `[PASS] Day 6 Package Verification` (`57 passed, 0 failed`), confirming all 6 packaged files exist cleanly outside the repository, every `SHA256` hash matches `RELEASE_MANIFEST.json`, zero `.Tests` binaries exist, zero AutoCAD SDK DLLs exist, and zero development paths exist in config.
- **Limitation Stated Clearly**: Clean staging verifies portable file closure and offline configuration integrity; native AutoCAD 2026 `NETLOAD` and desktop installation tests (`MT-M1-01`..`MT-M1-04`) remain `DEFERRED TO DAY 6 MASTER COMBINED MANUAL TESTING`.
