# Seven-Day Development Roadmap

- **Day 1 — Foundation & Contracts**:
  Initialize solution (`DesignSim.sln`), `DESIGNSIM` WPF sidebar, `CREATEBOX` 3D solid command, FastAPI `/health`, mock `/generate/text`, `/validate`, Gemini PoC, shared JSON contracts, and initial tests.
- **Day 2 — Core Mounting Plate & Live Text-to-CAD**:
  Implement `mounting_plate` Boolean hole subtraction in `DesignSim.CadEngine`, wire live Gemini text interpretation in `/generate/text`, and connect sidebar Generate CAD end-to-end.
- **Day 3 — Additional Shapes, Sketch Upload & Clarification**:
  Add `l_bracket` and `circular_flange` CAD builders, OpenCV + Gemini Vision `/generate/image`, and `/clarify` loop for missing dimensions.
- **Day 4 — Conversational Modification & Engineering Analysis**:
  Implement `/modify` for natural-language parameter updates, deterministic `/analyze` (volume, mass, bounding box), and parameter regeneration in AutoCAD.
- **Day 5 — Design History & Reporting**:
  Add SQLite/SQLAlchemy persistence (`/history`), engineering report generation (`/report`), and CAD export helpers.
- **Day 6 — Integration & Edge-Case Hardening**:
  End-to-end testing with all `test-data/` prompts and sketches, error handling, and UI polish inside AutoCAD 2026.
- **Day 7 — Final QA, Demo Packaging & Documentation**:
  Regression testing, demo script rehearsal, and final documentation sign-off.

