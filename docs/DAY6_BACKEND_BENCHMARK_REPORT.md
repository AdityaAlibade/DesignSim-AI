# DesignSim AI — Day 6 Backend & Engineering Benchmark Report

**Owner**: Pushp Tandekar (Member 4)  
**Dataset**: [backend_benchmark_dataset_v2.json](file:///c:/Users/aliba/Desktop/DesignSim-AI/test-data/benchmarks/day6/backend_benchmark_dataset_v2.json) (`100` independent cases)  
**Runner**: [benchmark_backend_day6.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/scripts/benchmark_backend_day6.py)  
**Environment**: Windows 11, AMD64, Python `3.14.0`, SQLite `3.50.4`, schema `v2`

---

## 1. Benchmark Results Comparison (`100 / 100` Passed — `100.0%`)

| Category | Day 5 Baseline (`60` cases) | Day 6 Baseline (`100` cases) | Day 6 Post-Fix (`100` cases) | Pass Rate |
|---|---:|---:|---:|---:|
| `api_contract_validation` | `10/10` | `15/15` | **`15/15`** | **`100.0%`** |
| `engineering_validation` | `15/15` | `20/20` | **`20/20`** | **`100.0%`** |
| `engineering_calculations` | `10/10` | `15/15` | **`15/15`** | **`100.0%`** |
| `database_persistence_integrity` | `10/10` | `15/15` | **`15/15`** | **`100.0%`** |
| `revision_restoration_lifecycle` | `10/10` | `15/15` | **`15/15`** | **`100.0%`** |
| `concurrency_failure_recovery` | `5/5` | `10/10` | **`10/10`** | **`100.0%`** |
| `performance_and_deployment` | N/A | `9/10` (`PERF-01` failed) | **`10/10`** | **`100.0%`** |
| **Total** | **`60/60` (`100.0%`)** | `99/100` (`99.0%`) | **`100/100` (`100.0%`)** | **`100.0%`** |

*(Also re-verified Day 5 60-case runner post-fix: **`60 / 60 (100.0%)` passed** in [day5_backend_benchmark.json](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/tests/benchmarks/results/day5_backend_benchmark.json)).*
