# DesignSim AI — Day 3 Member 3 Manual & Live Integration Testing Checklist

Use this guide to reproduce live AI verification and validate end-to-end AutoCAD sidebar + FastAPI + Ollama (`gemma4:latest`) behavior during combined Day 3 integration testing.

---

## 1. Automated Live Ollama Re-Verification (No AutoCAD Required)

From `backend\`:

```powershell
# 1. Confirm Ollama daemon and installed model
ollama list

# 2. Run Day 3 live AI + Vision + Modification + Clarification suite
.\.venv\Scripts\python.exe -m pytest -o "addopts=" -m live_ollama tests/ai/test_live_day3_member3.py -v -s

# 3. Run existing live Ollama & full backend E2E regression tests
.\.venv\Scripts\python.exe -m pytest -o "addopts=" -m live_ollama tests/ai/test_live_ollama.py tests/ai/test_live_vision_sketches.py tests/test_live_backend_e2e.py -v
```

---

## 2. Manual End-to-End Sidebar + Live AI Checklist (Pending Combined Session)

Start backend in `backend\`:

```powershell
.\.venv\Scripts\uvicorn.exe app.main:app --host 127.0.0.1 --port 8000
```

| Test ID | Action in AutoCAD WPF Sidebar / API | Expected AI Behaviour | Status |
|---|---|---|---|
| M3-1 | Submit `"Create a 120 mm x 80 mm x 6 mm aluminum rectangular plate"` | Returns `ready`, `rectangular_plate`, `120/80/6 mm`, `aluminium` | Verified at API/service layer (`test_live_day3_member3.py`) |
| M3-2 | Submit `"Create a mounting plate with four holes"` -> Answer clarification with `"100 mm x 60 mm x 5 mm, 6 mm holes, 10 mm edge offset"` | Round 1 returns `needs_clarification`; Round 2 clears stale `missing_parameters` and becomes `ready` | Verified (`Case 6 & 7` live + offline multi-round) |
| M3-3 | Follow up with `"Increase thickness to 10 mm and length by 20 mm"` via `/modify` | `thickness=10.0`, `length=120.0`, `width/holes/material` preserved; CAD regenerates atomically | Service layer verified (`Case 8` + `Case 8B`); WPF click pending combined test |
| M3-4 | Upload `test-data/sketches/synthetic_dimensioned_mounting_plate.png` | OpenCV preprocessing runs cleanly; Vision returns `mounting_plate` (`100x60x5 mm`, `4x8 mm`, `edge_offset=10`) | Verified live (`Case 9`) & offline (`test_api.py`) |
| M3-5 | Upload `test-data/sketches/synthetic_no_dimensions_sketch.png` | Returns `needs_clarification` without inventing physical dimensions from pixels | Verified live (`Case 10`) |
| M3-6 | Enable `AI_DEBUG_LOGGING=true`, send prompt containing test key string, inspect logs | Trace logs `request_id`, `operation`, `latency_ms`, and `[REDACTED]` secrets; no raw image bytes | Verified (`test_diagnostic_redaction_and_default_safe_logging`) |
