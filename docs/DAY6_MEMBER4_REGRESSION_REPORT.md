# DesignSim AI — Day 6 Member 4 Regression Report

**Owner**: Pushp Tandekar (Member 4)  
**Environment**: Windows 11, Python `3.14.0`, FastAPI `0.165.0`, Pydantic `2.14.4`, SQLite `3.50.4`, Ollama `0.40.21` (`gemma4:latest`).  

---

## 1. Automated Verification Summary (Executed After Final Code Edit)

| Check Suite | Command | Total / Outcome | Coverage |
|---|---|---|---|
| **Pip Dependency Check** | `.\backend\.venv\Scripts\python.exe -m pip check` | **PASS** (`0` broken reqs) | Runtime & test dependencies |
| **Bytecode Compilation** | `.\backend\.venv\Scripts\python.exe -m compileall -q backend\app` | **PASS** (`0` errors) | All backend packages (`api`, `db`, `engineering`, `ai`, `schemas`) |
| **Full Offline Python Suite** | `.\backend\.venv\Scripts\python.exe -m pytest backend\tests -m "not live_ollama and not live_ai" -q` | **`146 passed, 20 deselected in 15.91 s`** | Days 1–6 API, engineering math, validator, persistence, idempotency, sync recovery, cross-language JSON contracts, AI/CV offline tests |
| **Live Ollama Integration Suite** | `.\backend\.venv\Scripts\python.exe -m pytest backend\tests -m live_ollama -v` | **`20 passed, 146 deselected in 220.41 s`** | Live `/generate/text`, `/generate/image`, `/clarify`, `/modify`, `/validate`, `/analyze` end-to-end against `gemma4:latest` |
| **Combined Python Test Coverage** | Offline + Live `live_ollama` (`0` failed, `0` skipped inside each track) | **`166 / 166 (100.0%)` passed** | Zero failures across all collected Python tests |
| **Day 6 100-Case Backend Benchmark** | `.\backend\.venv\Scripts\python.exe backend\scripts\benchmark_backend_day6.py --tag postfix` | **`100 / 100 (100.0%)` passed** | API (`15/15`), Validation (`20/20`), Calculations (`15/15`), DB (`15/15`), Revisions (`15/15`), Concurrency (`10/10`), Perf & Deploy (`10/10`) |
| **Day 5 60-Case Regression Benchmark** | `.\backend\.venv\Scripts\python.exe backend\scripts\benchmark_day5_backend.py` | **`60 / 60 (100.0%)` passed** | Full apples-to-apples Day 5 regression verified faster & bug-free |
| **Packaged Clean HTTP Smoke & Lifecycle** | Live `uvicorn` (`dist\DesignSimAI\backend`) + [smoke-test-backend.ps1](file:///c:/Users/aliba/Desktop/DesignSim-AI/scripts/smoke-test-backend.ps1) | **`5.38 s` startup, `7/7` smoke PASS, `3/3` restart PASS, `backup ok=True`** | Live isolated DB init, `/history`, `/modify`, `/confirm`, `/restore`, `/report`, `CONC=1/5/10` (`48/48` `200 OK`) |
| **C# Plugin & Contract Tests** | `.\plugin\DesignSim.Plugin.Tests\bin\x64\Release\net10.0-windows\DesignSim.Plugin.Tests.exe` | **`56 / 56 (100.0%)` passed** | C# JSON DTOs, ViewModel state, HTTP client retry/recovery |
| **Live Production DB Read-Only Audit** | `verify_database_integrity('backend/designsim.db')` | **`ok=True` (`139,264` bytes)** | `PRAGMA integrity_check=['ok']`, `0` FK violations, `0` orphan pointers |

*(Note: `CadEngine` standalone `.dll` test execution via `dotnet test` requires CLI telemetry registry outside the sandbox (`DOTNET_CLI_TELEMETRY_OPTOUT` failed in restricted hive inside sandbox; Day 6 Member 2 already verified `41/41` `CadEngine.Tests` prior to packaging). Interactive AutoCAD 2026 desktop manual testing remains **DEFERRED TO DAY 6 MASTER COMBINED MANUAL TESTING**.)*
