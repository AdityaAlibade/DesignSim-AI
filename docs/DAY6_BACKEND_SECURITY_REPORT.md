# DesignSim AI — Day 6 Backend Security & Reliability Report

**Owner**: Pushp Tandekar (Member 4)  

---

## 1. Security Controls Verified

1. **Secrets & Environment Hygiene**: [backend/.env.example](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/.env.example) contains zero API credentials (`GEMINI_API_KEY=` blank); [BACKEND_RELEASE_MANIFEST.json](file:///c:/Users/aliba/Desktop/DesignSim-AI/dist/DesignSimAI/BACKEND_RELEASE_MANIFEST.json) confirms `secrets_excluded: true` (real `.env` and `designsim.db` excluded from `dist/`).
2. **Network Binding**: Default bind restricted cleanly to `127.0.0.1:8000` (`scripts/start-backend.ps1`, `config.py`).
3. **SQL Injection Defense**: All SQLite queries in [repository.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/db/repository.py) use parameterized `?` bindings (`DB-13` verified `q="' OR 1=1; DROP TABLE designs; --"` returns `0` matches without error).
4. **Input & Image Upload Limits**:
   - Request bodies use `ConfigDict(extra="forbid")` rejecting unknown fields with `422`.
   - `/generate/image` checks allowed extensions (`.png/.jpg/.jpeg`, `415`), non-empty body (`400`), size limit (`10 MB`, `413`), and Pillow/OpenCV decompression/pixel caps (`25M px`) prior to calling Vision AI.
5. **Error Sanitization & Safe Execution**: Global handlers in [main.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/main.py) return structured `ErrorResponse` without internal stack traces (`API-15`); zero `eval()`/`exec()` or AI code execution paths exist.
6. **Logging Hygiene**: HTTP & diagnostic loggers emit `request_id`, `method`, `path`, `status`, `duration_ms`, and `model_type` without logging API keys or credentials.
