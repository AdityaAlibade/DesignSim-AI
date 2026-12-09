# DesignSim AI — Day 6 Master Performance Report

**Hardware / OS Verified**: Windows 11 (`10.0.26300`), `13th Gen Intel Core i5-13420H` (`12` cores), `15.7 GB` RAM, `NVIDIA GeForce RTX 3050 6GB Laptop GPU` (`6144 MiB` VRAM), `122.3 GB` free disk, `Python 3.14.0`, `SQLite 3.50.4`, `Ollama 0.40.21` (`gemma4:latest`), `.NET 10` (`Release|x64`).

---

## 1. Unified Performance Comparison Table

| Layer & Metric | Day 5 Baseline | Day 6 Baseline | Day 6 Post-Optimization | Delta (Day 6 Pre → Post) | Samples / Status |
|---|---:|---:|---:|---:|---|
| **Backend `GET /health`** *(Ollama probe stubbed)* | `74.41 ms` P50 (`TestClient`) | `74.409` / `278.482 ms` *(P95 FAIL)* | **`26.171` / `45.403 ms`** | **`-83.7%` P95** | `n=30` **PASS** (`<=100 ms`) |
| **Backend `POST /validate`** | — | `26.747` / `55.169 ms` | **`15.424` / `34.130 ms`** | **`-38.1%` P95** | `n=30` **PASS** (`<=100 ms`) |
| **Backend `POST /analyze`** | — | `26.613` / `53.649 ms` | **`14.067` / `31.640 ms`** | **`-41.0%` P95** | `n=30` **PASS** (`<=150 ms`) |
| **Backend `GET /history`** *(Join fix)* | `78.143 ms` P50 | `61.554` / `163.472 ms` | **`20.346` / `28.584 ms`** | **`-82.5%` P95** | `n=30` **PASS** (`<=300 ms`) |
| **Backend `GET /designs/{id}`** | — | `48.313` / `82.475 ms` | **`15.865` / `27.598 ms`** | **`-66.5%` P95** | `n=30` **PASS** (`<=200 ms`) |
| **Backend `POST .../confirm`** | `79.645 ms` P50 | `68.676` / `96.012 ms` | **`43.351` / `55.524 ms`** | **`-42.2%` P95** | `n=30` **PASS** (`<=300 ms`) |
| **Backend `POST .../restore`** | `93.58 ms` P50 | `71.346` / `95.805 ms` | **`34.900` / `42.966 ms`** | **`-55.2%` P95** | `n=30` **PASS** (`<=300 ms`) |
| **Backend `POST /report`** | `84.02 ms` P50 | `81.040` / `122.924 ms` | **`50.097` / `62.473 ms`** | **`-49.2%` P95** | `n=30` **PASS** (`<=500 ms`) |
| **Packaged Uvicorn Startup** | — | `5,377 ms` (in-repo) | **`2,880 ms`** (isolated RC1) | Measured clean | Live `:8022` **PASS** |
| **Live TCP Concurrency (`/analyze`)** | — | — | `1w` P95 `592.78 ms`; `5w` `2122.86 ms`; `10w` `3195.22 ms` | `48/48` HTTP `200 OK` | `1/5/10` workers **PASS** |
| **AI Text Inference (`gemma4:latest`)** | `~1.73 s` (Day 4) | `2,098.9 ms` P50 | **`1,933.7 ms` P50 / `3,113.3 ms` P95** | **`-7.9%` P50** | `n=56` (Cold load `21.95 s`) |
| **AI Sketch Vision (`1280px` cap)** | — | `1,518.5 ms` P50 | `1,745.1 ms` P50 / `2,986.3 ms` P95 | Enhanced accuracy `66.7->83.3%` | `n=15` (`blank 4.2 ms`) |
| **AI Deterministic Mod / Clarify** | — | `2.1` / `1.6 ms` P50 | **`2.3` / `2.5 ms` P50** | Zero-LLM fast path | `n=18` / `n=6` **PASS** |
| **CAD `ComputeGeometrySignature`** | — | `0.0070` / `0.0154 ms` | **`0.0035` / `0.0043 ms`** | **`-72.1%` P95 (~`3.6x`)** | `n=500` **PASS** |
| **C# Plugin JSON / State / History** | — | `Release\|x64` (`0.018` / `0.005` / `0.008 ms` P95) | **`0.018` / `0.004` / `0.014 ms` P95** | All `<< 50 ms` target | `n=200/200/100` (`task-4358`) |
| **Native AutoCAD `Solid3d` & E2E GUI** | `NOT MEASURED` | `NOT MEASURED` | **`NOT MEASURED`** | Pending desktop host | **PENDING (`MT-098, 099`)** |

---

## 2. Resource Management & Optimizations Verified

- Single `HttpClient` reuse + `BitmapCacheOption.OnLoad`/`Freeze()` preview release + thread-safe `MainViewModel.Dispose()` (Member 1).
- `StringBuilder` + `Array.Sort` signature caching + `using Solid3d` cutter disposal inside transactions (Member 2).
- `OLLAMA_KEEP_ALIVE=10m` default + `1280 px` vision transfer bounding + single-pass structured grammar (Member 3).
- Stat-verified `_INITIALIZED_DBS` cache, read-only SQLite URI health probing, and `LEFT JOIN` history query elimination (Member 4).
