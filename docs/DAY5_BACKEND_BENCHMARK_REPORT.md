# DesignSim AI — Day 5 Backend & Engineering Benchmark Report

**Dataset**: [backend_benchmark_dataset_v1.json](file:///c:/Users/aliba/Desktop/DesignSim-AI/test-data/benchmarks/day5/backend_benchmark_dataset_v1.json)  
**Runner**: [benchmark_day5_backend.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/scripts/benchmark_day5_backend.py)  
**Results JSON**: [day5_backend_benchmark.json](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/tests/benchmarks/results/day5_backend_benchmark.json)

---

## 1. Benchmark Summary (`60 / 60` Passed — `100.0%`)

| Category | Cases | Passed | Failed | Pass Rate |
| :--- | :---: | :---: | :---: | :---: |
| `api_contract_validation` | `10` | `10` | `0` | `100.0%` |
| `engineering_validation` | `15` | `15` | `0` | `100.0%` |
| `engineering_calculations` | `10` | `10` | `0` | `100.0%` |
| `database_persistence_integrity` | `10` | `10` | `0` | `100.0%` |
| `revision_restoration_lifecycle` | `10` | `10` | `0` | `100.0%` |
| `concurrency_failure_recovery` | `5` | `5` | `0` | `100.0%` |
| **Total** | **`60`** | **`60`** | **`0`** | **`100.0%`** |

---

## 2. Measured Operation Latencies (`ms`)

| Operation / Endpoint | Samples | Median (`ms`) | P95 (`ms`) | Max (`ms`) | Execution Context |
| :--- | :---: | :---: | :---: | :---: | :--- |
| `/validate` (1 HTTP + 15 core) | `16` | `0.020` | `24.120` | `24.120` | Deterministic rules + HTTP TestClient |
| `/analyze` (core math) | `10` | `0.034` | `0.044` | `0.044` | Deterministic volume & mass math |
| `/history` (`GET`) | `1` | `17.705` | `17.705` | `17.705` | SQLite WAL filtered list |
| `/designs/{id}` (`GET`) | `1` | `23.272` | `23.272` | `23.272` | SQLite WAL design + revisions fetch |
| `/history` (`POST`) | `1` | `27.667` | `27.667` | `27.667` | Design creation + commit |
| `/confirm` (`POST`) | `2` | `30.172` | `31.355` | `31.355` | WAL `BEGIN IMMEDIATE` commit |
| `/restore` (`POST`) | `1` | `30.537` | `30.537` | `30.537` | Zero-AI validation + snapshot append |
| `/modify` (`POST`) | `1` | `37.089` | `37.089` | `37.089` | Authoritative DB load + regex patch |
| `/report` (`POST`) | `1` | `40.485` | `40.485` | `40.485` | Analysis + report persistence |
| `sqlite_integrity_check` | `1` | `4.353` | `4.353` | `4.353` | `PRAGMA integrity_check` + FK + orphan |
| `sqlite_backup` | `1` | `17.194` | `17.194` | `17.194` | SQLite online `.backup()` |
| `/health` (`GET`, sandbox offline) | `1` | `1036.880` | `1036.880` | `1036.880` | Bounded Ollama probe timeout + DB check |

*(Honesty note: `/health` reflects sandbox socket timeout while waiting on blocked Ollama localhost probe before cleanly returning `database_connected: true`.)*
