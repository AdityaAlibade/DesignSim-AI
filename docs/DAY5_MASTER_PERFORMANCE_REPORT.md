# DesignSim AI — Day 5 Master Performance Benchmark Report

**Hardware / Runtime**: Windows (`10.0.26300`, x64), Python `3.14.0`, `.NET 10.0`, SQLite WAL, Ollama `0.40.21` (`gemma4:latest` GPU `4096` ctx warm).  
*(AI inference, backend processing, and native CAD execution timings are kept strictly separated.)*

---

## 1. AI Inference Latency (`day5-v2.0`, Live `gemma4:latest`)

| Category | Samples (`n`) | Median (`ms`) | P95 (`ms`) | Max (`ms`) | Reference Target |
| :--- | :---: | :---: | :---: | :---: | :--- |
| **Warm Text Inference** | `45` | `1653.8` | `2932.2` | `3387.6` | Measured baseline (cold load Day 4 `20.9 s`) |
| **Warm Vision + OpenCV Sketch** | `15` | `1576.2` | `2488.5` | `2488.5` | Includes `3.4 ms` blank PNG fast-reject |
| **Deterministic Modification Fast Path** | `15` | `2.1` | `2.6` | `2.6` | Sub-5ms regex/arithmetic bypass |

---

## 2. Backend & SQLite Latency (`backend_benchmark_dataset_v1`, 60 Cases)

| Operation / Endpoint | Samples (`n`) | Median (`ms`) | P95 (`ms`) | Day 5 Target | Target Status |
| :--- | :---: | :---: | :---: | :---: | :--- |
| `/validate` (1 HTTP + 15 core) | `16` | `0.020` | `24.120` | `<= 100 ms` | **PASS** |
| `/analyze` (core math) | `10` | `0.034` | `0.044` | `<= 150 ms` | **PASS** |
| `/history` (`GET`) | `1` | `17.705` | `17.705` | `<= 300 ms` | **PASS** |
| `/designs/{id}` (`GET`) | `1` | `23.272` | `23.272` | `<= 200 ms` | **PASS** |
| `/confirm` (`POST`) | `2` | `30.172` | `31.355` | `<= 300 ms` | **PASS** |
| `/restore` (`POST`) | `1` | `30.537` | `30.537` | `<= 300 ms` | **PASS** |
| `/report` (`POST`) | `1` | `40.485` | `40.485` | `<= 300 ms` | **PASS** |
| `sqlite_integrity_check` / `sqlite_backup` | `1` / `1` | `4.353` / `17.194` | — | — | **PASS** |
| `/health` (Sandbox offline socket probe) | `1` | `1036.880` | `1036.880` | `<= 100 ms` (when online) | **NOTE**: Wait on blocked localhost Ollama probe in sandbox |

---

## 3. Native CAD & Build Execution

- **C# Solution Build (`Debug|x64`)**: `6.53 s` (`0 Error(s)`).
- **`DesignSim.CadEngine.Tests` (`39` pure-C# tests)**: `250 ms`.
- **Live Native AutoCAD `Solid3d` / Boolean / Regeneration Timings**: **`DEFERRED TO COMBINED DAY 5 TESTING`** (`NOT MEASURED`).
