# DesignSim AI — Day 5 Master Regression Verification Report (`Day 1 – Day 5`)

**Test Execution Evidence**: Verified AFTER all Day 5 & Master stabilization code edits.

---

## 1. Automated Suite Summary

| Suite / Runner | Scope | Collected | Executed | Passed | Failed | Skipped / Deselected | Duration |
| :--- | :--- | :---: | :---: | :---: | :---: | :---: | :---: |
| **Python Offline Suite** (`pytest backend\tests -q`) | AI/CV, API, Validation, Math, SQLite, Cross-Language, Day 5 M4 | `146` | `126` | **`126`** | `0` | `20` deselected (`live_ollama`) | `7.81 s` |
| **Python Live Ollama Suite** (`pytest -m live_ollama -v`) | Live `gemma4:latest` text, vision sketches, modify, clarify, E2E | `146` | `20` | **`20`** | `0` | `126` deselected | `80.12 s` |
| **C# CAD Engine Suite** (`dotnet test plugin\DesignSim.sln`) | `CadSpecificationMapper`, `HoleLayoutResolver`, `PlacementValidator`, XData, Export, Volume math | `39` | `39` | **`39`** | `0` | `0` | `250 ms` |
| **C# Plugin + Live Backend (`--live-backend`)** | `49` WPF/Sync/Doc-Isolation/Error + `9` live Uvicorn HTTP (`measured_volume_mm3`, `/history`, `/report`) | `58` | `58` | **`58`** | `0` | `0` | `~17 s` |
| **Master AI Benchmark (`day5-v2.0`)** | `80`-case live `gemma4:latest` + `66`-case deterministic mock | `80` | `80` (live) | `76` (status `78/80`) | `4` (sketches `V07/V08/V10/V13`) | `0` (`14` blocked in mock) | `~110 s` |
| **Backend Benchmark (`backend_benchmark_dataset_v1`)** | `60` cases across API, validation, math, SQLite, revisions, concurrency | `60` | `60` | **`60`** | `0` | `0` | `~2.5 s` |

---

## 2. Historical Day 1–Day 5 Regression Status

| Milestone | Automated Coverage Verified | Native AutoCAD GUI Check |
| :--- | :--- | :--- |
| **Day 1** (`DESIGNSIM`, health, text gen, shared JSON, 7 diagnostic commands math/validation) | **PASS** | `DEFERRED` (`MT-07`..`MT-12`) |
| **Day 2** (6 shapes, sketch upload/OpenCV/parse/repair, negative dims, missing params, error recovery) | **PASS** | `DEFERRED` (`MT-13`..`MT-26`) |
| **Day 3** (NL abs/rel/%/multi mod, param edit, multi-round clarify, safe regen math, doc isolation) | **PASS** | `DEFERRED` (`MT-27`..`MT-39`) |
| **Day 4** (Sketch preview, explicit holes, SQLite history, `/confirm`, `/restore`, `/report`, `.dwg`/`.dxf` validators) | **PASS** | `DEFERRED` (`MT-40`..`MT-61`) |
| **Day 5** (All `BUG-M1..M4` + `BUG-MASTER-001` fixes, SHA-256 `request_hash`, `verify_database_integrity()`, hot `.backup()`, `measured_volume_mm3`) | **PASS** (Automated) | `DEFERRED` (`MT-62`..`MT-78`) |
