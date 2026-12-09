# DesignSim AI — Day 5 Master AI & Computer Vision Benchmark Report

**Authoritative Benchmark Artifact**: [day5_benchmark_ollama_gemma4_latest.json](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/tests/benchmarks/results/day5_benchmark_ollama_gemma4_latest.json) (`day5-v2.0`, `80` unique cases)  
**Active Provider / Model**: `ollama` / `gemma4:latest` (`0.40.21`, vision enabled) | **Gemini API**: `NOT CONFIGURED`

---

## 1. Accuracy Metrics Summary (`80` Live Inference Cases)

| Metric | Observed Result | Acceptance Target | Status |
| :--- | :---: | :---: | :--- |
| **Executed Live Cases** | `80 / 80` (`100.0%`) | `>= 95%` | `PASS` |
| **First-Pass Schema Compliance** | `80 / 80` (`100.0%`) | `>= 95%` | `PASS` |
| **Final Structured Schema Compliance** | `80 / 80` (`100.0%`) | `100%` | `PASS` |
| **Repair Invocations Needed** | `0` repairs triggered | Bounded `<= 2` | `PASS` |
| **Geometry Model Classification** | `63 / 64` (`98.44%`) | `>= 90%` | `PASS` |
| **Required Parameter Field Extraction** | `148 / 152` (`97.37%`) | `>= 90%` | `PASS` |
| **Exact Complete Text Spec Accuracy** | `15 / 15` (`100.0%`) | `>= 90%` | `PASS` |
| **Contextual Modification Accuracy** | `15 / 15` (`100.0%`) | `>= 90%` | `PASS` |
| **Unchanged Parameter Preservation** | `90 / 90` (`100.0%`) | `100%` | `PASS` |
| **Multi-Round Clarification Accuracy** | `5 / 5` (`100.0%`) | `100%` | `PASS` |
| **Hallucinated Mandatory Dimensions** | `0 / 13` (`0.0%`) | `0` observed | `PASS` |
| **Invalid / Unsupported Text/Mod Reached Ready** | `0 / 20` (`0.0%`) | `0` observed | `PASS` |
| **Digital Sketch Accuracy** | `8 / 12` (`66.67%`) | `>= 80%` | **`PARTIAL` (Unmet OCR ceiling on `V08,V10,V13`)** |
| **Handwritten-Style Synthetic Sketch** | `1 / 1` (`100.0%`) *(synthetic `n=1` only)* | Reported separately | `PASS` (synthetic) |
| **Unsafe False-Ready Rate Overall** | `1 / 29` (`3.45%` — conflicting bitmap `V07`) | `0` observed | **`PARTIAL` (Known VLM conflict read `V07`)** |

---

## 2. Live Inference Latency Breakdown (`ms`)

- **Overall (`n = 80`)**: Median `1572.6 ms`, Mean `1368.3 ms`, P95 `2724.6 ms`, Max `3387.6 ms`
- **Text Prompts (`n = 45`)**: Min `1293.2 ms`, Median `1653.8 ms`, Mean `1875.5 ms`, P95 `2932.2 ms`, Max `3387.6 ms`
- **Sketches (`n = 15`)**: Min `3.4 ms` (blank canvas early reject), Median `1576.2 ms`, Mean `1668.4 ms`, P95 `2488.5 ms`
- **Contextual Modifications (`n = 15`, deterministic fast-path)**: Min `0.1 ms`, Median `2.1 ms`, Mean `1.9 ms`, P95 `2.6 ms`
- **Deterministic Mock Run (`n = 66` non-vision)**: `14` vision sketches deterministically blocked (`supports_vision=False`); `15/15` modification exact, median `1.7 ms`.
