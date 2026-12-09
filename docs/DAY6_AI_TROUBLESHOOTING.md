# DesignSim AI — Day 6 AI & Computer Vision Troubleshooting Guide

**Owner**: Member 3 — Pawan Ghule  

| Symptom | Root Cause | Verification / Fix |
|---|---|---|
| **First request after idle takes ~22 s or times out (`504`)** | `gemma4:latest` (`6.6 GB`) cold-loaded into GPU VRAM | Set `OLLAMA_KEEP_ALIVE=10m` (default in Day 6) and/or `AI_TIMEOUT_SECONDS=60` (or `90` on slower GPUs); send 1 warm-up prompt before demo |
| **HTTP `503 AI_PROVIDER_UNAVAILABLE` on Generate** | Ollama daemon not running or `OLLAMA_MODEL` not pulled | Run `ollama list` and start Ollama service; verify `http://127.0.0.1:11434/api/tags` returns `gemma4:latest` |
| **`0xc0000409` / CUDA initialization crash** | Local GPU driver / VRAM exhaustion inside `llama-server` | `OllamaService` automatically detects `_CUDA_CRASH_MARKERS` and retries the model on CPU (`num_gpu=0`) cleanly (`cpu_fallback=True` warning logged) |
| **Gemini selected cleanly without API key fails** | `GEMINI_API_KEY` or `GEMINI_MODEL` missing | By design — `provider_factory.py` never silently falls back to Ollama or mock when `gemini` is explicitly selected; configure `.env` or set `AI_PROVIDER=ollama` |
| **Sketch returns `needs_clarification` even when rectangle is visible** | Unlabeled thickness (`synthetic_rect_plate_no_thickness.png`) or conflicting edges (`V07`) | Intentional strict no-assumption guard — answer missing field via Section 7 Clarification |
| **Sketch upload rejected as blank / unreadable** | Blank canvas (`luminance_std < 1.5`), `<32 px`, non-PNG/JPG, or `>25M px` | Upload a legible PNG/JPG engineering sketch `>= 120x120 px` with clear lines and dimension labels |
| **`diameter` conflict on `circular_flange` or conflicting dimension** | E.g. two different `length` values on top vs bottom of sketch | Inspect returned `clarification_questions` and confirm explicit scalar value |
