# DesignSim AI — Day 6 AI Provider Comparison

**Owner**: Member 3 — Pawan Ghule  

| Criterion | Ollama (`gemma4:latest`) | Google Gemini (`GeminiService`) | Mock (`MockAIProvider`) |
|---|---|---|---|
| **Day 6 Configuration State** | **ACTIVE DEFAULT** (`AI_PROVIDER=ollama`) | **NOT CONFIGURED** (`GEMINI_API_KEY` & `GEMINI_MODEL` empty) | Test-only offline stub (`pytest` / mock benchmark) |
| **Network / Secret Exposure** | 100% localhost (`127.0.0.1:11434`), offline private | Cloud HTTPS (`google-genai`), requires external API key | Zero network, in-memory deterministic rules |
| **Multimodal Vision (`supports_vision`)** | `True` (verified live via `ollama.show("gemma4:latest")`) | Supported by SDK when configured (`NOT VERIFIED LIVE`) | `False` (OpenCV contour/circle preview only) |
| **Day 6 Benchmark Schema Compliance** | `95/95` (`100.0%` first-pass & final) | Blocked (`NOT CONFIGURED`) | `81/81` (`100.0%` schema on non-vision; `14` vision blocked) |
| **Complete Text-to-CAD Accuracy** | **`100.0%` (`18/18`)** | Blocked | `38.89%` (`7/18`) |
| **Geometry Classification Accuracy** | **`100.0%` (`76/76`)** | Blocked | `58.06%` (`36/62`) |
| **Digital Sketch Accuracy** | **`83.33%` (`10/12`)** | Blocked | N/A (`0/0`) |
| **Median Latency (`ms`)** | `1933.7` text / `1745.1` sketch / `2.3` mod | Blocked | `1.8` text / `1.7` mod |
| **CUDA Runner Safety** | Auto-recovers `0xc0000409` on CPU (`num_gpu=0`) | N/A | N/A |
| **Recommendation for Demo** | **Primary Demo Runtime** (zero external quota, private sketches, fast warm inference) | Optional fallback only when explicitly configured with user-owned credentials | Automated CI / offline unit tests only (`is_mock=True` flagged cleanly) |
