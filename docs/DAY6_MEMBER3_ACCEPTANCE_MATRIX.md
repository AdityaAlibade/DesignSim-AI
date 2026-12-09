# DesignSim AI — Day 6 Member 3 Acceptance Matrix

**Owner**: Member 3 — Pawan Ghule  
**Verification Date**: 2026-12-09  

| Req ID | Requirement Description | Verification Method | Evidence | Status |
|---|---|---|---|---|
| `M3-D6-01` | Local Ollama (`gemma4:latest`) runtime & `/api/tags` + `/api/chat` live connectivity | Live Python probe (`ollama_service.check_connectivity()`, reference `135x75x7` prompt) | `connected=True`, `supports_vision=True`, `cpu_fallback=False`, `0xc0000409` absent | **PASSED** |
| `M3-D6-02` | Text-to-CAD accuracy & strict no-assumption contract (`18` complete + `38` edge/unit/invalid/missing text cases) | Live `gemma4:latest` `day6-v3.0` benchmark (`T01`–`T15`, `U01`–`U10`, `A01`–`A10`, `I01`–`I10`, `D6-T01`–`D6-T11`) + `pytest -m live_ollama` | `100.0%` (`18/18`) exact complete text; `0.0%` (`0/16`) hallucinated dims; `20/20` `live_ollama` pass | **PASSED** |
| `M3-D6-03` | Contextual natural-language modification & untouched field preservation | Offline unit suite + Live `day6-v3.0` `M01`–`M15`, `D6-M01`–`D6-M03` | `100.0%` (`18/18`) exact mod; `100.0%` (`108/108`) preserved; median `2.3 ms` | **PASSED** |
| `M3-D6-04` | Multi-round clarification state preservation without AI assumption | Live `day6-v3.0` `MC01`–`MC05`, `D6-C01` + `test_day5_ai_stabilization.py` | `100.0%` (`6/6`) pass; median `2.5 ms` | **PASSED** |
| `M3-D6-05` | OpenCV sketch preprocessing, hybrid circle detection & blank/blur guards | `test_image_processing.py` + `test_day6_ai_stabilization.py` | `12/12` PNG fixtures exact hole count (`0` false text circles); `0` pixel-to-mm leakage | **PASSED** |
| `M3-D6-06` | Live multimodal sketch interpretation & conflicting sketch detection | Live `day6-v3.0` `V01`–`V15` on `gemma4:latest` + `test_live_vision_sketches.py` | `83.33%` (`10/12`) digital sketch (up from `66.67%`), `1/1` synthetic handwritten, `0%` post-val false-ready | **PASSED (with documented V08/V10 notes)** |
| `M3-D6-07` | JSON Schema strictness, bounded repair & prompt-injection defense | `test_day4_ai_and_cv.py` + `test_day6_ai_stabilization.py` + live benchmark | `95/95` (`100.0%`) first-pass & final schema validity; `0` repairs triggered; `0` code execution | **PASSED** |
| `M3-D6-08` | Configuration hygiene, AI capability manifest & deployment readiness | `.env.example` audit + `ai_capability_manifest.json` + `pip check` + `compileall` | Zero committed keys, `OLLAMA_KEEP_ALIVE=10m`, `pip check` clean, `142/142` offline pass | **PASSED** |
| `M3-D6-09` | Gemini cloud provider comparison & live verification | Runtime config check | `GEMINI_API_KEY` empty, `GEMINI_MODEL` empty (`GEMINI_KEY_SET=False`) | **NOT CONFIGURED / BLOCKED** |
| `M3-D6-10` | User-driven AutoCAD 2026 desktop manual tests (`MT-M3-01`–`MT-M3-45`) | Combined Day 6 master verification | Documented in [DAY6_MEMBER3_MANUAL_TESTING.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/DAY6_MEMBER3_MANUAL_TESTING.md) | **DEFERRED TO COMBINED TESTING** |
