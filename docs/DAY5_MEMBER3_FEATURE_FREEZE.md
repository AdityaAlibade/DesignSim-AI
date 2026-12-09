# DesignSim AI — Day 5 Member 3 Feature Freeze Statement

**Owner**: Member 3 — Pawan Ghule (AI & Computer Vision Developer)  
**Target Branch**: `main` (Feature Freeze Candidate for Combined Day 5 Master Integration)  
**Frozen AI Provider**: `ollama` / `gemma4:latest` (`Gemini` code complete, `NOT CONFIGURED` at runtime; `mock` for deterministic offline tests only)

---

## 1. Frozen Capabilities

| Capability | Status |
|---|---|
| Natural-language Text-to-CAD across 6 frozen geometries (`rectangular_plate`, `mounting_plate`, `box`, `cylinder`, `l_bracket`, `circular_flange`) | **FROZEN & VERIFIED** (`15/15` exact complete text accuracy on `gemma4:latest`) |
| Unit extraction & normalization (`mm`, `cm`, `m`, `in`, mixed units without double scaling or under-scaling) | **FROZEN & VERIFIED** (`10/10` unit & material variations on `gemma4:latest`) |
| Canonical Material Alias Normalization (`aluminium`, `steel`, `stainless_steel`, `copper`, `brass`, `titanium`, `plastic`, `abs_plastic`, `unspecified`) | **FROZEN & VERIFIED** (anti-hallucination prompt check enforced) |
| Missing Parameter, Inline Conflict & Vague Input Detection (`needs_clarification` / `invalid` / `unsupported`) | **FROZEN & VERIFIED** (`10/10` missing/ambiguous + `10/10` invalid/unsupported on `gemma4:latest`) |
| Multi-round Clarification (context preservation, correction, vague-answer guard, explicit geometry-type switch) | **FROZEN & VERIFIED** (`5/5` on both `mock` and `gemma4:latest`) |
| Contextual Modification (absolute, relative `±mm`, percentage `±%` & `X% of current`, double/halve, multi-param, material-only, explicit hole coordinate & index moves) | **FROZEN & VERIFIED** (`15/15` exact modification accuracy, `90/90` preserved fields) |
| OpenCV Sketch Validation & Preprocessing (PNG/JPG verification, pixel/byte limits, CLAHE, conservative deskew, blank/blur quality gate, zero pixel-to-mm conversion) | **FROZEN & VERIFIED** |
| Multimodal Sketch-to-CAD (`VisionService` + `gemma4:latest` vision capability check + bounded repair) | **FROZEN** (`8/12` digital, `1/1` handwritten-style, `2/2` blank/combined on `day5-v2.0`; small bitmap OCR limits documented) |
| Structured JSON Parsing, Bounded Repair & Redacted Diagnostics (`json_parser.py`, `diagnostics.py`) | **FROZEN & VERIFIED** (`80/80` `100.0%` schema compliance) |
| Reproducible 80-Case Day 5 Benchmark Runner (`benchmark_day5.py`) | **FROZEN & VERIFIED** |

## 2. Explicit Day 5 Exclusions

- No new CAD shapes beyond the 6 frozen types (`circular_flange` conditionally enabled and verified across contract, Member 2 CAD engine, and Member 4 validator).
- No gears, threads, bearings, blind/countersunk holes, fillets/chamfers, spline surfaces, or multi-part assemblies.
- No generation or execution of C#, Python, AutoLISP, or arbitrary AutoCAD command strings.
- No automatic model downloads, paid cloud API fallback without user configuration, or silent provider switching.
