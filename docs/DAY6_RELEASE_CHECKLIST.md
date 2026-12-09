# DesignSim AI — Day 6 Master Release Checklist

| Gate Item | Status | Evidence / Action |
|---|---|---|
| Git working tree clean of destructive edits; private `backend/designsim.db` intact | `PASS` | `main @ 948b61b`; `designsim.db` (`139,264` bytes, `ok=True`) |
| `pip check` & `compileall` clean | `PASS` | Zero broken requirements, exit code `0` |
| Full Python automated tests (Offline + `live_ollama`) | `PASS` | `146` offline + `20` live Ollama (`166/166`, `0` failed) |
| C# Debug\|x64 & Release\|x64 solution builds | `PASS` | `0 Error(s)` (`5` pre-existing `MSB3277` SDK warnings) |
| C# `CadEngine.Tests` (Debug\|x64 & Release\|x64) | `PASS` | `41/41` Debug (`443 ms`) & `41/41` Release (`418 ms`) |
| C# `Plugin.Tests` (Release\|x64 + Package + Live RC1 Backend) | `PASS` | `57/57` offline+pkg & `66/66` live `--live-backend` |
| Backend 100-case & Live AI 95-case benchmarks | `PASS` | `100/100` backend; `95/95` exec live AI (`0` unsafe false-ready) |
| SQLite `ok` integrity, FK, `R1–R5` & WAL backup restore | `PASS` | Isolated `R1–R5` + restart from `rc1_bak.db` `ok=True` |
| Unified RC1 package, `RELEASE_CHECKSUMS.sha256` & `.zip` | `PASS` | `DesignSim-AI-1.0.0-RC1-win-x64.zip` (`87/87` hashes) |
| Isolated clean environment install outside repo | `PASS` | Clean `.venv` setup (`137.42 s`), `7/7` smoke, `66/66` live C# |
| Combined AutoCAD 2026 manual tests (`MT-001`–`MT-115`) | `PENDING` | Ready to run by team in [DAY6_MASTER_MANUAL_TESTING_GUIDE.md](file:///c:/Users/aliba/Desktop/DesignSim-AI/docs/DAY6_MASTER_MANUAL_TESTING_GUIDE.md) |
| Human team / mentor final sign-off | `PENDING` | Awaits combined manual verification evidence |
