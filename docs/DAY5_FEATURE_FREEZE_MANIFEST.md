# DesignSim AI — Day 5 Feature Freeze Manifest (`Release Candidate`)

- **Repository Location**: `C:\Users\aliba\Desktop\DesignSim-AI`
- **Git Branch**: `main`
- **Base Commit**: `948b61bd10656c30aa179e5ed89be85575476abf` *(plus Day 5 uncommitted stabilization edits & deliverables across Members 1–4)*
- **API Contract Version**: `schema_version = "1.0"` (`18` route methods frozen)
- **Database Schema Version**: `CURRENT_SCHEMA_VERSION = 2` (SQLite WAL)
- **AI Provider & Model**: `ollama` / `gemma4:latest` (`0.40.21`) *(Gemini API: `NOT CONFIGURED`)*
- **Target CAD Host**: AutoCAD 2026, Windows x64 (`Debug|x64`)

---

## 1. Verified Production Assemblies (`CopyLocal = False` AutoCAD SDK)

Load ONLY from:
`C:\Users\aliba\Desktop\DesignSim-AI\plugin\DesignSim.Plugin\bin\x64\Debug\net10.0-windows\`

| Binary | Size (Bytes) | Build Timestamp | SHA-256 Prefix | Role |
| :--- | :---: | :---: | :---: | :--- |
| `DesignSim.Plugin.dll` | `247,296` | `2026-12-08 16:47:48` | `9C04AB7B51BFC196` | **Single `NETLOAD` Entry Assembly** |
| `DesignSim.CadEngine.dll` | `139,776` | `2026-12-08 16:47:46` | `ED94AB8B80947DA3` | AutoCAD `Solid3d` Geometry & Export Engine |
| `DesignSim.Core.dll` | `38,400` | `2026-12-08 16:47:44` | `3B5F7AABE730D6E5` | Frozen Shared JSON DTOs |

---

## 2. Frozen Feature Scope & Known Boundaries

- **Mandatory Shapes (`6` Supported)**: `rectangular_plate`, `mounting_plate`, `box`, `cylinder`, `l_bracket`, `circular_flange` (plus explicit `hole_positions`).
- **Supported Units (`5`) & Materials (`7`)**: `mm`, `cm`, `m`, `in`, `inch`; `aluminium`, `mild_steel`/`steel`, `stainless_steel`, `copper`, `brass`, `titanium`, `abs_plastic`/`abs`.
- **Verified Exports**: Native isolated `Wblock` `.dwg` / `.dxf` (source audited, native host deferred); Engineering Reports `.json`, `.txt`, `.md`; JSON spec export. *(STEP/IGES/STL intentionally unsupported.)*
- **Known Limitations**: `gemma4:latest` (`7.5B Q4`) shows `66.67%` (`8/12`) exact completion on dense digital bitmaps and `1/29` stochastic conflict miss on `V07`; FEA/stress/CFD not included; manual AutoCAD 2026 verification pending.
- **Current Freeze Gate**: **`FEATURE FREEZE CANDIDATE — NATIVE MANUAL VERIFICATION PENDING`** (`DAY 5 — AUTOMATED MASTER VERIFICATION COMPLETED — READY FOR COMBINED MANUAL TESTING`).
