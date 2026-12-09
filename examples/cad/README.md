# DesignSim AI — Native AutoCAD Reference CAD Models

> **Verification Honesty Rule**: Per project rules, placeholder or empty `.dwg` files are **never** fabricated without running native AutoCAD 2026 (`acad.exe`). Target `.dwg` files (`rectangular_plate.dwg`, `mounting_plate.dwg`, `solid_box.dwg`, `cylinder.dwg`, `l_bracket.dwg`, `circular_flange.dwg`) are **PENDING** generation during the combined AutoCAD 2026 interactive session (`MT-31`).

## How to Generate the Official Reference `.dwg` Set Inside AutoCAD 2026
1. Open AutoCAD 2026 with metric template `acadiso.dwt` (`INSUNITS=4`).
2. `NETLOAD` `DesignSim.Plugin.dll` -> run `DESIGNSIM`.
3. For each validated specification in [examples/specifications/](file:///c:/Users/aliba/Desktop/DesignSim-AI/examples/specifications):
   - Generate via prompt or direct edit, run `ZOOM E`, run `MASSPROP`, verify volume within $\max(0.01\text{ mm}^3, 10^{-5} \times V_{\text{expected}})$, and run DesignSim **Export CAD (`.dwg` / `.dxf`)** (using isolated `Wblock` export) to save each file here:
     - `examples/cad/rectangular_plate.dwg` -> `30,000.0000 mm³`
     - `examples/cad/mounting_plate.dwg` -> `28,994.6903509 mm³`
     - `examples/cad/solid_box.dwg` -> `240,000.0000 mm³`
     - `examples/cad/cylinder.dwg` -> `62,831.8530718 mm³`
     - `examples/cad/l_bracket.dwg` -> `33,750.0000 mm³`
     - `examples/cad/circular_flange.dwg` -> `63,962.8264286 mm³`
4. Open each exported `.dwg` in a fresh AutoCAD tab to confirm clean geometry & layer integrity.
