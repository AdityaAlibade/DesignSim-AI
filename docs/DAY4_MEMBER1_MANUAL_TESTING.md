# DesignSim AI — Day 4 Member 1 Manual Testing Guide (AutoCAD 2026)

**Status**: `NATIVE AUTOCAD MANUAL VERIFICATION: DEFERRED TO COMBINED DAY 4 TESTING AFTER ALL FOUR MEMBERS COMPLETE DEVELOPMENT`

---

## Prerequisites & Startup

1. **Start Ollama** (or configured AI provider) and verify model readiness:
   - `ollama list`
2. **Start the FastAPI Backend**:
   ```powershell
   cd C:\Users\aliba\Desktop\DesignSim-AI\backend
   .\.venv\Scripts\python.exe -m uvicorn app.main:app --host 127.0.0.1 --port 8014
   ```
   *(Use `--port 8000` if targeting default port `8000` in [ApiClient.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.Plugin/Services/ApiClient.cs).)*
3. **Open AutoCAD 2026** (metric template `acadiso.dwt`).
4. **Load Built x64 Debug Plugin DLL**:
   - Run `NETLOAD` and select:
     `C:\Users\aliba\Desktop\DesignSim-AI\plugin\DesignSim.Plugin\bin\x64\Debug\net10.0-windows\DesignSim.Plugin.dll`
   - *(Note: `DesignSim.CadEngine.dll` and `DesignSim.Core.dll` reside in the same output directory. Load `DesignSim.CadEngine.dll` separately only if running standalone CAD test commands such as `CREATEBOX` or `DSFLANGE` directly.)*
5. **Open Sidebar**: Run `DESIGNSIM`.

---

## Combined Day 4 Manual Test Checklist (All 29 Steps)

| # | Test Action | Expected AutoCAD / Sidebar Result | Status |
|---|---|---|---|
| 1 | Run `DESIGNSIM` inside AutoCAD 2026 | Dark-themed DesignSim AI PaletteSet opens cleanly without WPF/XAML exceptions | DEFERRED |
| 2 | Close sidebar (`X`), then run `DESIGNSIM` again | Reopens the same PaletteSet (zero duplicate palettes); preserves current drawing session | DEFERRED |
| 3 | Resize docked/floating palette down to `280 px` width | All 11 sections scroll vertically without clipped buttons or unusable overlap | DEFERRED |
| 4 | Inspect Section 1 Backend & AI Provider status indicators | Shows Backend `Connected` separately from AI Provider availability & model name | DEFERRED |
| 5 | Test standalone AutoCAD baseline commands (`DSLINE`, `DSRECTANGLE`, `DSCIRCLE`, `CREATEBOX`, `DSCYLINDER`) | Baseline commands execute and produce geometry cleanly | DEFERRED |
| 6 | Section 1: Generate rectangular plate (`100 x 60 x 5 mm`, aluminium) | Creates single solid; Section 9 displays `Net Volume: 30,000.0000 mm³`, `Est. Mass: 81.0000 g` | DEFERRED |
| 7 | Reset Design -> Generate 4-hole mounting plate (`100 x 60 x 5 mm`, four `8 mm` holes, `10 mm` from edges) | Creates 4-hole plate; Section 9 shows `28,994.6904 mm³` & `78.2857 g` | DEFERRED |
| 8 | Verify Section 4 dynamic fields match active model type | Displays `Length`, `Width`, `Thickness`, `Hole Count`, `Hole Diameter`, `Edge Offset`, `Material`; hides unused flange/cylinder inputs | DEFERRED |
| 9 | Toggle between Corner Pattern vs Explicit Coordinates in Section 4; add/edit hole `(x, y)` coordinates | Hole grid enables adding/removing/editing `(x, y)` coordinates cleanly without losing geometry spec | DEFERRED |
| 10 | Enter invalid scalar parameter (blank `Thickness`, `-5`, or `1.5` holes) and click **Validate & Regenerate CAD** | Red validation message appears inline in Section 4; neither `/validate` nor CAD regeneration runs | DEFERRED |
| 11 | Edit `Thickness` from `5` to `8`, observe live Parameter Diff panel (`5 -> 8`), click **Discard Edits** | Parameter Diff accurately shows pending change; **Discard Edits** restores committed `5 mm` value cleanly | DEFERRED |
| 12 | Edit `Thickness` from `5` to `8` -> click **Validate & Regenerate CAD** | Validates via `/validate`, replaces previous solid at origin (`Revision 2`), updates analysis to `46,391.5046 mm³` / `125.2571 g` | DEFERRED |
| 13 | Verify `MASSPROP` in AutoCAD matches `46,391.5046 mm³` and only one solid exists | Single ModelSpace solid matches reported net volume | DEFERRED |
| 14 | Section 2: Upload a sketch PNG (`test-data\sketches\synthetic_dimensioned_mounting_plate.png`), confirm preview thumbnail appears, delete or rename original temp copy after preview load | Preview renders cleanly from memory stream without locking the sketch file on disk | DEFERRED |
| 15 | Click **Inspect Sketch Params (No CAD)** | Calls `/generate/image` & `/validate`; enters `Parameters Extracted — Review Before CAD`; populates editable Section 4 fields with yellow Review banner without creating CAD yet | DEFERRED |
| 16 | Adjust a parameter in Section 4 during Review stage and click **Validate & Regenerate CAD** (or **Generate CAD**) | Generates validated 3D solid from reviewed parameters | DEFERRED |
| 17 | Section 5: Enter `Increase the thickness to 10 mm.` -> click **Apply Modification** | Calls `/modify` -> `/validate` -> regenerates CAD -> refreshes analysis; adds `Rev 3` to Session History | DEFERRED |
| 18 | Verify Section 6 **Undo Last Modification** | Re-validates & regenerates prior revision (`8 mm`), preserves solid integrity, and appends restoration entry cleanly | DEFERRED |
| 19 | Select `Rev 1` (`5 mm`) in Section 6 Session History list -> click **Restore Selected** | Validates & regenerates `5 mm` plate cleanly (`28,994.6904 mm³`) | DEFERRED |
| 20 | Verify Section 6 shows `"Session-Only — Backend Persistence Deferred (HTTP 501)"` notice | Clearly informs user session history is not saved on backend yet | DEFERRED |
| 21 | Generate incomplete prompt (`Create a plate of length 100 mm`) -> triggers Section 7 **Clarification Required** -> click **Cancel Clarification** | Returns cleanly to Draft/ready state without overwriting prior committed CAD solid | DEFERRED |
| 22 | Re-trigger Clarification -> answer missing parameters (`width 60 mm, thickness 5 mm`) -> click **Submit Clarification** | Completes `/clarify`, validates, and creates 3D solid cleanly | DEFERRED |
| 23 | Click **Clear Inputs** in Section 1 | Clears prompt/sketch/clarification/modification text while preserving active tracked design & Entity ID | DEFERRED |
| 24 | Click **Export JSON** in Section 10 | Saves validated `"ready"` `DesignSpecification` `.json` file containing zero credentials/secrets | DEFERRED |
| 25 | Click **Export Report** in Section 10 | Calls `POST /report` and handles backend HTTP `501 Not Implemented` cleanly without crashing or faking a PDF/HTML report | DEFERRED |
| 26 | Manually erase the active AutoCAD solid (`ERASE`), then click **Validate & Regenerate CAD** | Detects erased ObjectId safely, regenerates replacement solid cleanly, and notifies user | DEFERRED |
| 27 | Open a second drawing (`Drawing2.dwg`), generate a `cylinder`, switch back to `Drawing1.dwg` | Drawing contexts remain isolated; switching back restores `Drawing1` mounting plate session without touching `Drawing2` geometry | DEFERRED |
| 28 | Stop FastAPI backend -> click **Generate CAD** -> restart backend -> click **Retry** | Status transitions to Disconnected (`IsBusy` unlocked), recovers cleanly to Connected on **Retry** | DEFERRED |
| 29 | Close AutoCAD 2026 cleanly (`QUIT`) | `PluginEntry.Terminate()` disposes PaletteSet cleanly with zero unhandled shutdown exceptions | DEFERRED |
