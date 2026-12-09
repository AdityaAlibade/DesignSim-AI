# DesignSim AI — Day 6 AI Performance & Latency Report

**Owner**: Member 3 — Pawan Ghule  
**Runtime**: Ollama `0.40.21` (`http://127.0.0.1:11434`), `gemma4:latest` (`6.6 GB` `Q4_K_M`), Windows 11, Python `3.14.0`

---

## 1. Before vs After Latency Summary (`day6-v3.0`, `95` Cases)

| Category (`n`) | Baseline Median (`ms`) | Post-Fix Median (`ms`) | Post-Fix Mean (`ms`) | Post-Fix P95 (`ms`) | Post-Fix Min–Max (`ms`) | Cold Load / First Call (`ms`) |
|---|---:|---:|---:|---:|---:|---:|
| **Text Interpretation** (`56`) | `2098.9` | **`1933.7`** | `2048.7` | `3113.3` | `1496.4 – 3416.4` | `1687.8` |
| **Sketch Vision** (`15`, incl. blank `4.2 ms` fast-reject) | `1518.5` | `1745.1` | `1756.4` | `2986.3` | `4.2 – 2986.3` | `1426.5` |
| **Contextual Modification** (`18`) | `2.1` | **`2.3`** | `2.1` | `3.6` | `0.1 – 3.6` | `2.0` |
| **Multi-Round Clarification** (`6`) | `1.6` | **`2.5`** | `3.1` | `6.4` | `0.1 – 6.4` | `6.4` |
| **Overall 95-Case Suite** (`95`) | `1719.7` | **`1657.8`** | `1485.6` | `2976.4` | `0.1 – 3416.4` | `1687.8` (warm avg `1483.4`) |

- **Mock Deterministic Provider (`81` executed)**: Overall median `1.8 ms`, mean `2.4 ms`, P95 `3.6 ms`, max `34.9 ms` (OpenCV blank PNG analysis).
- **Cold VRAM Load Observation**: When `ollama ps` is empty (`gemma4:latest` unloaded from VRAM), initial load-plus-inference observed on `task-3899` took **`21,953.32 ms` (`21.95 s`)**, dropping immediately to **`1,323.02 ms`** on the subsequent warm call (`gpu` runner, `cpu_fallback=false`).

---

## 2. Implemented Performance & Reliability Optimizations

1. **`OLLAMA_KEEP_ALIVE=10m` Default** ([config.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/config.py), [ollama_service.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/ollama_service.py)): Retains `gemma4:latest` resident in VRAM for 10 minutes between interactive AutoCAD sessions, avoiding repeated `~22 s` cold reloads without bloating startup.
2. **Multimodal Transfer Bounding at `1280 px`** ([vision_service.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/vision_service.py)): Caps uploaded image longest edge to `1280 px` before base64 PNG encoding (`2400x1600 -> 1280x853` verified), keeping crisp `<1280 px` sketches untouched and preserving `original_bgr`.
3. **Zero-Repair Structured Grammar**: `_strict_ollama_schema` + `temperature=0.1` + `think=False` + `num_predict=512` achieved **`95/95` (`100.0%`) first-pass JSON compliance** with **`0` extra LLM roundtrips**.
4. **Deterministic Fast Paths**: Clear modifications (`18/18` in median `2.3 ms`), clarifications (`6/6` in median `2.5 ms`), and blank sketches (`4.2 ms`) bypass LLM inference entirely.
