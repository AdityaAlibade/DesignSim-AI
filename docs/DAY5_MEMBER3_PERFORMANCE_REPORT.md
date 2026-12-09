# DesignSim AI — Day 5 Member 3 Performance & Inference Report

**Owner**: Member 3 — Pawan Ghule (AI & Computer Vision Developer)  
**Benchmark Dataset**: [benchmark_dataset_v2.json](file:///c:/Users/aliba/Desktop/DesignSim-AI/test-data/benchmarks/day5/benchmark_dataset_v2.json) (`day5-v2.0`, `80` cases)  
**Hardware / Runtime**: Local Ollama `0.40.21` (`http://127.0.0.1:11434`), model `gemma4:latest` (`7.5B`, `Q4_K_M`, GPU runner when warm).

---

## 1. Measured Latency Breakdown (`day5_benchmark_ollama_gemma4_latest.json`)

| Category | Sample Count (`n`) | Min (`ms`) | Median (`ms`) | Mean (`ms`) | P95 (`ms`) | Max (`ms`) | First Call in Run (`ms`) | Warm Mean (`ms`) |
|---|---|---|---|---|---|---|---|---|
| **Text Interpretation** (`complete_text`, `unit_and_material`, `missing_ambiguous`, `invalid_unsupported`) | `45` | `1293.2` | `1653.8` | `1875.5` | `2932.2` | `3387.6` | `1734.7` | `1878.7` |
| **Sketch Preprocessing + Vision** (includes 1 blank quality rejection at `3.4 ms`) | `15` | `3.4` | `1576.2` | `1668.4` | `2488.5` | `2488.5` | `1576.2` | `1675.0` |
| **Contextual Modification** (`ModificationService` deterministic fast path) | `15` | `0.1` | `2.1` | `1.9` | `2.6` | `2.6` | `2.3` | `1.9` |
| **Overall 80-Case Suite** (includes 5 deterministic multi-round clarification cases) | `80` | `0.1` | `1572.6` | `1368.3` | `2724.6` | `3387.6` | `1734.7` | `1363.7` |

- **Mock Deterministic Provider Latency** (`day5_benchmark_mock_deterministic-mock.json`, `N = 66` non-vision cases): Overall median `1.7 ms`, P95 `2.6 ms`, max `31.6 ms` (blank PNG OpenCV check).
- **Cold Model Load Note**: When `gemma4:latest` (`6.6 GB`) is completely unloaded from Ollama VRAM (`ollama ps` empty), cold model loading observed in Day 4 `task-2079` took `20.9 s` (and in an earlier Day 5 C# test timed out the client's 45–60 s HTTP request once before warm-up). Once loaded in Ollama memory (`keep_alive`), inference settles to **~1.65 s median text / ~1.58 s median vision**.

---

## 2. Implemented Optimization Wins Verified in Day 5

1. **Zero Repair Overhead (`0 / 80` repair calls)**: Compact JSON schema constraints (`_strict_ollama_schema`) + `think=False` + `num_predict=512` + `temperature=0.1` delivered **80/80 (`100.0%`) first-pass schema validity**, eliminating multi-second repair roundtrips.
2. **Pre-Inference Deterministic Interception**:
   - Blank canvases (`V11`, `3.4 ms`) fail fast in OpenCV quality assessment before invoking Ollama vision.
   - Vague comparative modifications (`Make it bigger`, `Make the holes slightly larger`, `Increase thickness`, `make it normal size`), relative/percentage/`X% of current` arithmetic, and explicit `(x,y)` hole moves (`M01`–`M15`) execute deterministically in `0.1–2.6 ms` median `2.1 ms` instead of ~`1.8 s` LLM calls.
3. **Non-Blocking Async Thread Offload (`ainterpret_text`)**: Synchronous provider repair fallbacks now execute via `asyncio.to_thread` so FastAPI's event loop remains unblocked.
