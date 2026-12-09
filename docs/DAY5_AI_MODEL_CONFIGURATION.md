# DesignSim AI — Day 5 Member 3 AI Model & Provider Configuration

**Owner**: Member 3 — Pawan Ghule (AI & Computer Vision Developer)  
**Security Note**: Verified via `app.config.Settings` runtime inspection without reading or logging secret `.env` contents or API keys.

---

## 1. Active Local Runtime Configuration (Verified)

| Parameter | Verified Setting | Source / Purpose |
|---|---|---|
| `AI_PROVIDER` | `ollama` | Configured local inference provider (`provider_factory.py`) |
| `OLLAMA_BASE_URL` | `http://127.0.0.1:11434` | Local Ollama REST endpoint (`ollama 0.40.21`) |
| `OLLAMA_MODEL` | `gemma4:latest` | Primary text & multimodal vision model |
| `AI_TIMEOUT_SECONDS` | `60` | Bounded per-request timeout (benchmark runner uses `>= 90 s`) |
| `AI_DEBUG_LOGGING` | `False` | Redacted verbose debug tracing toggle (`diagnostics.py`) |
| `MAX_UPLOAD_SIZE_MB` | `10` | Backend HTTP upload limit (`image_processing.py` enforces `20 MB` & `25 MP` max) |
| `TEMPERATURE` | `0.1` | Low-temperature extraction configured inside `OllamaService._build_chat_kwargs` & `GeminiService.generate_json` |
| `NUM_PREDICT` | `512` | Max generated tokens per request (`ollama_service.py`) |
| `THINK` | `False` | Disables extra chain-of-thought verbosity before structured JSON (`ollama_service.py`) |
| `FORMAT` / Grammar | `_VISION_OLLAMA_SCHEMA` / `_MODIFICATION_PATCH_OLLAMA_SCHEMA` / `"json"` | Strict JSON Schema enforcement on `DesignSpecification` & `ModificationPatch` |
| `MAX_RETRIES` | `1` (transport/5xx) + bounded JSON repair (`max 1–2`) | Prevents infinite loops while handling CUDA crash CPU fallback (`num_gpu=0`) cleanly |

---

## 2. Ollama Installed Models & Verified `gemma4:latest` Metadata

Verified via `ollama list` and `OllamaService.check_connectivity()`:
- **`gemma4:latest`** (ID `dc35e8d9c606`, Size `6.6 GB` / `6,583,656,505` bytes, `7.5B`, `Q4_K_M`, `llamacpp` runner, Context `131,072`):
  - **Text**: **Verified Working** (`100%` exact complete text `15/15` on `day5-v2.0`)
  - **Vision**: **Verified Working** via `ollama show` capability `"vision"` + live image inference (`supports_vision=True`)
  - **Structured Output**: **Verified Working** (`80/80` = `100%` first-pass schema validity)
  - **CUDA Crash Status**: Previous Day 4 `0xc0000409` crash did **NOT** recur on `ollama 0.40.21`; `cpu_fallback_active = False` throughout Day 5.
- Additional installed models (`qwen2.5:3b`, `llama3.1:8b`, `qwen2.5-coder:7b`) present on disk; not silently substituted.

---

## 3. Gemini Provider Status

- **Configuration Status**: **NOT CONFIGURED** (`is_gemini_configured: False`, `gemini_model: ""`, `gemini_key_present: False`).
- **Automated Error-Handling Verification**: Unit-verified via [test_day4_ai_and_cv.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/tests/ai/test_day4_ai_and_cv.py) & [test_providers.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/tests/ai/test_providers.py) (`missing credentials`, `401/403`, `429`, `404`, `timeout`, non-leaking error mapping; no paid calls executed).
