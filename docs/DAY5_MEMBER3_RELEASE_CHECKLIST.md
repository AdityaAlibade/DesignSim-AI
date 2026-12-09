# DesignSim AI — Day 5 Member 3 Release Checklist

**Owner**: Member 3 — Pawan Ghule (AI & Computer Vision Developer)  
**Active Local Stack**: Python `3.14.0`, Ollama `0.40.21` (`gemma4:latest`), Gemini `NOT CONFIGURED`.

---

- [x] AI provider factory (`ollama`, `gemini`, `mock`) reviewed — zero silent switching (`provider_factory.py`).
- [x] Ollama config & runtime verified (`ollama --version`, `ollama list`, `check_connectivity()`, `0xc0000409` crash did not recur).
- [x] Gemini error handling verified via unit mocks; live Gemini status documented cleanly (**NOT CONFIGURED**).
- [x] Model capabilities verified via runtime metadata + live vision tests (`supports_vision=True`, text/vision/JSON).
- [x] System prompts stabilized (`box` `height` separation `BUG-M3-006`, explicit holes, anti-injection, anti-invention).
- [x] Structured JSON generation, strict parsing, safe normalization & bounded repair verified (`80/80` = `100%` compliance).
- [x] Previous `complete + model_type="null"` & `complete + missing dims` regressions verified (`test_day4_ai_and_cv.py`, `test_day5_ai_stabilization.py`).
- [x] Text-to-CAD across all 6 shapes verified (`15/15` = `100.0%` on `day5-v2.0` live `gemma4:latest`).
- [x] Unit & material normalization verified (`10/10` = `100.0%` live `gemma4:latest`, `BUG-M3-007` mixed-unit recovery fixed).
- [x] Missing parameter, ambiguous comparative & shorthand triplet conflict detection verified (`10/10` live; `0` text/mod hallucinations).
- [x] Multi-round clarification (`5/5` = `100%` live & mock, including model switches `BUG-M3-005` & vague-answer guard).
- [x] Contextual modification verified (`15/15` = `100%`, `90/90` preserved fields, including `50% of current` `BUG-M3-001` & `(x,y)` hole move `BUG-M3-002`).
- [x] OpenCV image validation, preprocessing, blank/blur quality gate & zero pixel-to-mm rule verified.
- [x] Digital (`8/12` `66.67%`) & handwritten-style (`1/1` synthetic) sketch accuracy & `V07`/`V08`/`V10`/`V13` vision limits documented honestly.
- [x] Prompt injection, secret redaction, timeout `504` vs provider `503` handling & retry bounds verified.
- [x] Complete automated suites passed AFTER final edits (`120/120` offline pytest + `20/20` live Ollama pytest).
- [x] Mentor AI pipeline, benchmark report, model config & cross-member dependencies documented (`11` docs).
- [ ] User-driven & native AutoCAD desktop E2E verification — **DEFERRED TO COMBINED DAY 5 TESTING** ([DAY5_MEMBER3_MANUAL_TESTING.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/DAY5_MEMBER3_MANUAL_TESTING.md)).
