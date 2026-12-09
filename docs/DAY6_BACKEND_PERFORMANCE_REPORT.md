# DesignSim AI — Day 6 Backend Performance Report

**Owner**: Pushp Tandekar (Member 4)  
**Measurement Methodology**: `n = 30` measured sequential requests per lightweight endpoint in isolated temp WAL SQLite DB via `TestClient` ([day6_backend_benchmark_baseline.json](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/tests/benchmarks/results/day6_backend_benchmark_baseline.json) vs [day6_backend_benchmark_postfix.json](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/tests/benchmarks/results/day6_backend_benchmark_postfix.json)), plus live TCP Uvicorn `1/5/10` worker concurrency measurements (`task-4205`). AI inference & native AutoCAD calls are reported separately.

---

## 1. Before vs After Endpoint Latency Comparison (`n = 30` Samples Each)

| Endpoint / Operation | Day 6 Baseline Median (`ms`) | Day 6 Post-Fix Median (`ms`) | Day 6 Baseline P95 (`ms`) | Day 6 Post-Fix P95 (`ms`) | Target P95 | P95 Delta |
|---|---:|---:|---:|---:|---:|---:|
| **`GET /health`** *(Ollama probe stubbed 0ms)* | `74.409` | **`26.171`** | `278.482` *(FAIL)* | **`45.403`** | `<= 100 ms` | **`-83.7%`** |
| **`POST /validate`** | `26.747` | **`15.424`** | `55.169` | **`34.130`** | `<= 100 ms` | **`-38.1%`** |
| **`POST /analyze`** | `26.613` | **`14.067`** | `53.649` | **`31.640`** | `<= 150 ms` | **`-41.0%`** |
| **`GET /history`** | `61.554` | **`20.346`** | `163.472` | **`28.584`** | `<= 300 ms` | **`-82.5%`** |
| **`GET /designs/{id}`** | `48.313` | **`15.865`** | `82.475` | **`27.598`** | `<= 200 ms` | **`-66.5%`** |
| **`POST .../confirm`** | `68.676` | **`43.351`** | `96.012` | **`55.524`** | `<= 300 ms` | **`-42.2%`** |
| **`POST .../restore`** | `71.346` | **`34.900`** | `95.805` | **`42.966`** | `<= 300 ms` | **`-55.2%`** |
| **`POST /report`** | `81.040` | **`50.097`** | `122.924` | **`62.473`** | `<= 500 ms` | **`-49.2%`** |
| `sqlite_integrity_check` (`n=1`) | `33.132` | **`13.253`** | `33.132` | **`13.253`** | — | **`-60.0%`** |
| `sqlite_backup` (`n=1`) | `95.081` | **`27.520`** | `95.081` | **`27.520`** | — | **`-71.1%`** |

## 2. Live TCP HTTP Concurrency Test (Packaged Uvicorn on `127.0.0.1:8021`)

Executed `httpx.post("/analyze")` across `1`, `5`, and `10` concurrent worker threads:
- **`1` worker (`n=3`)**: `3/3` HTTP 200 (`0` failures), median `456.54 ms`, P95 `592.78 ms` *(short-lived non-pooled Windows TCP socket setup overhead included)*.
- **`5` workers (`n=15`)**: `15/15` HTTP 200 (`0` failures), median `2008.63 ms`, P95 `2122.86 ms`.
- **`10` workers (`n=30`)**: `30/30` HTTP 200 (`0` failures), median `3110.64 ms`, P95 `3195.22 ms`.
- **Day 5 Benchmark Direct Comparison (`benchmark_day5_backend.py`)**: `/history_get` `78.14 -> 24.76 ms` (`-68.3%`), `/confirm` `79.65 -> 36.20 ms` (`-54.6%`), `/restore` `93.58 -> 48.54 ms` (`-48.1%`), `/report` `84.02 -> 46.21 ms` (`-45.0%`).
