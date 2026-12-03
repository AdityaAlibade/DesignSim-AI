# DesignSim AI — Day 2 Combined Manual Testing Guide

> **Scope**: All automated builds, unit tests, schema contracts, and live `gemma4:latest` HTTP pipeline tests passed prior to release. Every interactive **AutoCAD 2026** and **Swagger browser** step below is currently **DEFERRED** until the combined manual test session.

---

## 1. Prerequisites & Environment Startup

### A. Verify Local Ollama Service
```powershell
ollama --version
ollama ls
ollama ps
```
Expected: Ollama reachable at `http://127.0.0.1:11434` with `gemma4:latest` listed. *(Note: On RTX 3050 6GB CUDA v12, `OllamaService` automatically recovers from GPU initialization errors `0xc0000409` using CPU fallback `num_gpu=0`.)*

### B. Start FastAPI Backend (`http://127.0.0.1:8000`)
```powershell
cd C:\Users\aliba\Desktop\DesignSim-AI\backend
.\.venv\Scripts\python.exe -m uvicorn app.main:app --host 127.0.0.1 --port 8000
```
- Verify Swagger UI: open `http://127.0.0.1:8000/docs`
- Verify Health (`GET /health`): `{"status":"healthy","ai_provider":"ollama","configured_model":"gemma4:latest","ollama_configured":true,"provider_ready":true,...}`

---

## 2. Backend Swagger / HTTP Verification (`DEFERRED`)

- [ ] **`POST /generate/text`** — Rectangular plate: `{"prompt": "Create an aluminium rectangular plate of length 100 mm, width 60 mm and thickness 5 mm."}` -> `status="ready"`, `model_type="rectangular_plate"`.
- [ ] **`POST /generate/text`** — Mounting plate: `{"prompt": "Create an aluminium mounting plate of length 100 mm, width 60 mm and thickness 5 mm with four circular through-holes of diameter 8 mm, each hole centre positioned 10 mm from its adjacent edges."}` -> `status="ready"`, `hole_count=4`, `hole_diameter=8`, `edge_offset=10`.
- [ ] **`POST /validate`** — Submit returned `DesignSpecification` -> `{"valid": true, "errors": []}`.
- [ ] **`POST /analyze`** — Submit `{"specification": <DesignSpecification>}` -> `net_volume_mm3 ≈ 28994.6904`, `estimated_mass_grams ≈ 78.2857`.
- [ ] **`POST /clarify`** — Submit `{"specification": <incomplete>, "answers": {"clarification": "Thickness should be 5 mm."}}` -> `status="ready"`, `thickness=5`.
- [ ] **`POST /modify`** — Submit `{"specification": <mounting_plate>, "instruction": "Increase thickness to 8 mm"}` -> `thickness=8`, `POST /analyze` -> `net_volume_mm3 ≈ 46391.5046`.
- [ ] **`POST /generate/image`** — Upload `test-data/sketches/synthetic_mounting_plate_sketch.png` -> `200 OK` (missing thickness triggers `needs_clarification`, zero pixel-to-mm fabrication).
- [ ] **Invalid / Unsupported Checks**: `thickness=-5` -> `status="invalid"`, `jet engine` -> `status="unsupported"`, oversized holes (`30 mm`, `edge_offset=5`) -> `valid=false`.

---

## 3. AutoCAD 2026 Plugin & Native CAD Verification (`DEFERRED`)

### A. Launch & `NETLOAD`
1. Open **AutoCAD 2026** with metric template **`acadiso.dwt`** (`INSUNITS = 4` / millimetres).
2. Run **`NETLOAD`** and select:
   - `C:\Users\aliba\Desktop\DesignSim-AI\plugin\DesignSim.Plugin\bin\x64\Debug\net10.0-windows\DesignSim.Plugin.dll`
   *(Optional: If running standalone Member 2 diagnostic commands directly without UI, also `NETLOAD` `DesignSim.CadEngine.dll` from the same folder. Do **not** load both if duplicate command warnings ever appear; `DesignSim.Plugin.dll` automatically loads `DesignSim.CadEngine.dll` when `DESIGNSIM` executes CAD.)*

### B. Standalone Member 2 Diagnostic Commands (Optional Direct CLI Test)
- [ ] `DSPLATE` -> `Solid3d`, `MASSPROP` = **`30,000.00 mm³`**.
- [ ] `DSMOUNTINGPLATE` -> `Solid3d` with 4 through-holes, `MASSPROP` = **`28,994.69 mm³`**.
- [ ] `DSLBRACKET` -> single unified L-bracket `Solid3d`, `MASSPROP` = **`33,750.00 mm³`**.
- [ ] `DSFLANGE` *(secondary)* -> circular flange `Solid3d`, `MASSPROP` = **`63,962.83 mm³`**.
- [ ] Day 1 regression commands: `DSLINE`, `DSRECTANGLE`, `DSCIRCLE`, `CREATEBOX`, `DSCYLINDER` (`62,831.85 mm³`), `DSEXTRUDE` (`60,000.00 mm³`), `DSBOOLEAN` (`29,607.30 mm³`).

### C. Integrated WPF Sidebar End-to-End Tests (`DESIGNSIM`)
1. Run **`DESIGNSIM`** in AutoCAD command line -> verify sidebar docks and shows green Connected status.
2. **Test 1 (Rectangular Plate)**: `"Create an aluminium rectangular plate of length 100 mm, width 60 mm and thickness 5 mm."` -> `MASSPROP` = **`30,000.00 mm³`**, Summary = `30,000.00 mm³ | Est. Mass: 81.00 g`.
3. **Test 2 (Dynamic Plate)**: `"Create a rectangular plate of length 135 mm, width 75 mm and thickness 7 mm."` -> `MASSPROP` = **`70,875.00 mm³`**.
4. **Test 3 (4-Hole Mounting Plate)**: `"Create an aluminium mounting plate of length 100 mm, width 60 mm and thickness 5 mm with four circular through-holes of diameter 8 mm, each hole centre positioned 10 mm from its adjacent edges."` -> `MASSPROP` ≈ **`28,994.69 mm³`**, Est. Mass ≈ `78.29 g`.
5. **Test 4 (Cylinder)**: `"Create an aluminium cylinder of radius 20 mm and height 50 mm."` -> `MASSPROP` ≈ **`62,831.85 mm³`**, Est. Mass ≈ `169.65 g`.
6. **Test 5 (L-Bracket)**: `"Create an aluminium 90-degree L-bracket with horizontal base length 80 mm, width 50 mm, overall vertical height 60 mm and uniform thickness 5 mm."` -> single connected `Solid3d`, `MASSPROP` = **`33,750.00 mm³`**, Est. Mass = `91.13 g`.
7. **Test 6 (Clarification Flow)**: `"Create a rectangular plate of length 100 mm and width 60 mm."` -> Clarification box asks for thickness -> enter `5 mm` -> **Submit Clarification** -> `MASSPROP` = **`30,000.00 mm³`**.
8. **Test 7 (Unit Conversion)**: `"Create a rectangular plate of length 10 cm, width 6 cm and thickness 0.5 cm."` -> converts to `100 × 60 × 5 mm`, `MASSPROP` = **`30,000.00 mm³`**.
9. **Test 8 (Invalid & Unsupported Rejection)**: `"Create a rectangular plate of length 100 mm, width 60 mm and thickness -5 mm."`, hole `diameter 30 mm edge_offset 5 mm`, and `"Create a complete V8 engine assembly..."` -> clean error/unsupported UI state, **zero AutoCAD entities created**.
10. **Test 9 (Sketch Upload & Offline Recovery)**: Upload `synthetic_mounting_plate_sketch.png`; also stop backend `uvicorn`, click Generate -> Offline status shown cleanly -> restart backend -> recover cleanly.

---

## 4. Acceptance Criteria (PASS / FAIL)
- **PASS**: All 5 mandatory shapes (when valid) build solid geometry matching `POST /analyze` theoretical volumes within AutoCAD floating-point tolerance (`< 0.01%`), invalid/incomplete specs generate 0 CAD entities, UI never freezes or crashes, and clarifications preserve existing parameters cleanly.
- **FAIL**: Any crash/freeze in AutoCAD, mismatched `MASSPROP` volume, fabricated missing dimensions, or leaked partial geometry after validation failure.
