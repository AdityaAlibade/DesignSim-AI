# DesignSim AI — Day 6 Master Automated Regression Report

**Verification Date**: `2026-12-09` (all automated runs executed in this master session)

| Suite / Layer | Command / Environment | Collected | Passed | Failed | Skipped / Deselected | Duration | Result |
|---|---|---:|---:|---:|---:|---:|---|
| **Python Dependency Check** | `.\backend\.venv\Scripts\python.exe -m pip check` | — | Clean | `0` | `0` | `<1 s` | **PASS** |
| **Python Bytecode Check** | `.\backend\.venv\Scripts\python.exe -m compileall -q backend\app` | — | Clean | `0` | `0` | `<1 s` | **PASS** |
| **Python Offline Suite** | `pytest backend\tests -m "not live_ollama and not live_ai" -v` | `166` total | **`146`** | `0` | `20` live deselected | `14.44 s` | **PASS** |
| **Python Live Ollama Suite** | `pytest backend\tests -m live_ollama -v` (`gemma4:latest`) | `166` total | **`20`** | `0` | `146` offline deselected | `143.37 s` | **PASS** |
| **Backend Benchmark (`day6-v2.0`)** | `backend\scripts\benchmark_backend_day6.py` (`postfix`) | `100` | **`100`** | `0` | `0` | — | **PASS** (`100.0%`) |
| **Day 5 Backend Regression Benchmark** | `backend\scripts\benchmark_day5_backend.py` | `60` | **`60`** | `0` | `0` | — | **PASS** (`100.0%`) |
| **Live AI Benchmark (`day6-v3.0`)** | `backend\scripts\benchmark_day6.py` (`gemma4:latest`) | `95` | `93` exact (`95` exec) | `2` vision limits | `0` | — | **PASS (Criteria Met)** |
| **C# Solution `Debug\|x64` Build** | `dotnet build plugin\DesignSim.sln -c Debug -p:Platform=x64 --disable-build-servers -m:1 --no-restore` | `4` projects | `4` | `0` | `0` | `18.28 s` | **PASS** (`5` `MSB3277` warn) |
| **C# Solution `Release\|x64` Build** | `dotnet build plugin\DesignSim.sln -c Release -p:Platform=x64 --disable-build-servers -m:1 --no-restore` | `4` projects | `4` | `0` | `0` | `3.63 s` | **PASS** (`5` `MSB3277` warn) |
| **C# `CadEngine.Tests` (`Debug\|x64`)** | `dotnet test DesignSim.CadEngine.Tests.csproj -c Debug -p:Platform=x64 --no-build` | `41` | **`41`** | `0` | `0` | `443 ms` | **PASS** *(Host-indep.)* |
| **C# `CadEngine.Tests` (`Release\|x64`)** | `dotnet test DesignSim.CadEngine.Tests.csproj -c Release -p:Platform=x64 --no-build` | `41` | **`41`** | `0` | `0` | `418 ms` | **PASS** *(Host-indep.)* |
| **C# `Plugin.Tests` (`Debug\|x64`)** | `DesignSim.Plugin.Tests.exe` (default offline) | `51` | **`51`** | `0` | `0` | `<2 s` | **PASS** |
| **C# `Plugin.Tests` (`Release\|x64` Offline+Pkg)** | `DesignSim.Plugin.Tests.exe --verify-package=dist\DesignSimAI` | `57` | **`57`** | `0` | `0` | `<2 s` | **PASS** |
| **C# `Plugin.Tests` (`Release\|x64` Live RC1+Pkg)** | `DesignSim.Plugin.Tests.exe --live-backend --verify-package=<isolated>` (`:8022`) | **`66`** | **`66`** | `0` | `0` | `<12 s` | **PASS** *(Uses `FakeCadService`)* |
| **Gemini Live Suite** | `GEMINI_API_KEY` empty | `—` | `0` | `0` | `BLOCKED` | `—` | **BLOCKED (No Key)** |
| **Native AutoCAD Desktop Manual** | `MT-027`..`092`, `098`..`115` | `115` manual | — | — | `PENDING` | — | **PENDING MANUAL** |

- **Days 1–5 Regressions Verified**: Zero regressions across Day 1 contracts/commands, Day 2 text & malformed sketch (`complete`/`null`), Day 3 clarify/modify/edit/doc-isolation, Day 4 `R1–R5` history/restoration/explicit holes/`409` sync, and Day 5 feature-freeze idempotency/DB integrity/dark WPF UI.
