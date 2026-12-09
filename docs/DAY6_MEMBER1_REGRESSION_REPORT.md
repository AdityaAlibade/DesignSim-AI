# DesignSim AI — Day 6 Member 1 Automated Regression Report

**Configuration Verified**: `Release | x64` (`net10.0-windows` plugin + `net8.0-windows` core/CAD tests)

| Suite | Command Executed | Collected / Run | Passed | Failed | Skipped / Deselected | Duration | Result |
|---|---|---|---|---|---|---|---|
| Solution Build (`Release|x64`) | `dotnet build plugin\DesignSim.sln -c Release -p:Platform=x64` | 4 projects | 4 | 0 | 0 | ~2–4 s | **PASS** (`0` errors, `5` SDK `MSB3277` warnings) |
| `DesignSim.CadEngine.Tests` | `dotnet test plugin\DesignSim.sln -c Release -p:Platform=x64 --no-build` | 40 | 40 | 0 | 0 | `128 ms` | **PASS** |
| `DesignSim.Plugin.Tests` (Offline + Staging) | `dotnet plugin\DesignSim.Plugin.Tests\bin\x64\Release\net10.0-windows\DesignSim.Plugin.Tests.dll --verify-package=<staging>` | 57 | 57 | 0 | 0 | ~2 s | **PASS** (`57/57`) |
| Python Backend Offline Suite | `.\backend\.venv\Scripts\python.exe -m pytest backend\tests -m "not live_ollama and not live_ai" -q` | 157 total | 137 | 0 | 20 deselected (live AI markers) | `8.01 s` | **PASS** |

## Day 1–6 Regression Breakdown (`DesignSim.Plugin.Tests` — `57/57`)
- **Day 1**: JSON contract nullable deserialization, `DESIGNSIM` command / `CopyLocal=False` / 12 unique command methods audit (`PASS`).
- **Day 2**: Text-to-CAD validation, malformed backend JSON/HTTP 503/timeout handling, invalid sketch extension/size rejection (`PASS`).
- **Day 3**: Multi-round clarification (`original_prompt` preserved), dynamic parameter editing & invalid rejection before HTTP/CAD, natural language modification failure preservation (`422`), document isolation + stale switch guard, separated geometry vs analysis failure, JSON export (`PASS`).
- **Day 4**: Health AI/DB distinction, sketch preview memory load, sketch review pause, explicit hole coordinate editing & diff preview, `409 Conflict` preservation, undo modification, historical revision restore + CAD failure rollback, `/report` handling & `ClearInputs` (`PASS`).
- **Day 5**: SQLite `/history` hydration & zero-AI restore, `RetryBackendSyncAsync` without CAD regeneration, isolated DWG export delegation, strict no-assumption `"Incorrect Dimensions"` banner & `409` revision recovery (`PASS`).
- **Day 6**: STA WPF dark theme (`DesignSimTheme.xaml`, disabled button `#273344` Chrome, dark `ComboBox`, amber `"Not synced"` tone, `300..600 px` responsiveness), portable config loading & error fallbacks (`#26`), bounded `1 MB` rolling logger (`#27`), read-only GET retry vs POST non-retry & lost confirmation recovery (`#28`), background drawing closure with pending sync (`#29`), Release performance baselines (`#30`), clean staging package SHA-256 & closure verification (`#31`) (`PASS`).
