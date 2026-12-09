# DesignSim AI — Day 6 Combined Master Manual Test Results

**Execution Status**: **PENDING COMBINED MANUAL SESSION**  
**Valid Result Codes**: `PASS` | `FAIL` | `BLOCKED` | `NOT APPLICABLE` | `PENDING`  
**Important Notice**: Pre-session automated & isolated clean-install CLI verifications completed prior to pausing for desktop GUI verification are noted strictly as `Pre-Verified via CLI`; interactive GUI / AutoCAD 2026 execution rows remain **`PENDING`** until executed by the team.

| Test Range | Description | Automated CLI Pre-Check Status | Interactive Manual GUI Result | Assigned Owner(s) |
|---|---|---|---|---|
| `MT-001`–`MT-012` | Clean Archive Extraction, Checksums, Setup, Startup, Health, Smoke Test | Isolated RC1 `.zip` verified (`87/87` hashes, `137.42 s` setup, `7/7` smoke) | **PENDING** | Member 4 / Team |
| `MT-013`–`MT-026` | Live AI Text/Units/Clarify/Conflict/Invalid & `/validate`/`/analyze` | `20/20` `live_ollama`, `100/100` backend & `95/95` AI benchmarks passed | **PENDING** | Member 3 & Member 4 |
| `MT-027`–`MT-032` | AutoCAD 2026 Start, `NETLOAD`, `DESIGNSIM`, Dark WPF UI, Resize | STA WPF `MainPalette` (`300..600 px`) & `12` `[CommandMethod]`s verified offline | **PENDING** | Member 1 |
| `MT-033`–`MT-042` | Native 3D Solids (`Rect/Mount/Box/Cyl/L-Bkt/Flange`), Holes, `MASSPROP` | `41/41` host-independent `CadEngine.Tests` passed; native ACIS not run | **PENDING** | Member 2 |
| `MT-043`–`MT-057` | NL Mod, Direct Edit, Rollback, Duplicate/Unrelated Guard, Placement/Orient | Host-independent regenerator & validator tests passed | **PENDING** | Member 1 & Member 2 |
| `MT-058`–`MT-066` | Sketch Upload, Missing/Conflict/Handwritten/Corrupt Sketches, Multi-Clarify | `5/5` live vision & `10/12` digital sketch benchmark passed | **PENDING** | Member 1 & Member 3 |
| `MT-067`–`MT-078` | `R1–R5` Restoration Lifecycle, Historical Report, Restart, DWG Reopen | Isolated HTTP `R1–R5` + backup restart `ok=True` verified without GUI | **PENDING** | Member 4 & Member 1 |
| `MT-079`–`MT-092` | Backend/AI Recovery, Duplicate Click, Sync Retry, Stale `409`, Multi-DWG | Live `--live-backend` (`66/66`) & concurrency `CONC-01..10` passed | **PENDING** | Member 1 & Member 4 |
| `MT-093`–`MT-102` | SQLite Integrity/Backup/Restore, Benchmarks, Native Perf, `.dwg`/`.dxf` Export | DB integrity/backup & offline perf passed; native timings & `Wblock` pending | **PENDING** | Member 4 & Member 2 |
| `MT-103`–`MT-115` | Day 1 CAD Commands, Final Regression Parity, Guide Walkthrough & Full Demo | Automated Python (`166/166`), C# (`41/41`, `66/66`), hashes (`87/87`) passed | **PENDING** | All 4 Members |

- **Counts Summary**: `115` Planned | `115` Applicable | `0` Executed interactively | `0` Passed interactively | `0` Failed | `0` Blocked *(interactive)* | **`115` `PENDING`** | `0` `NOT APPLICABLE`.
