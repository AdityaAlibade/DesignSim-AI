# DesignSim AI — Verified Text-to-CAD & Modification Demonstration Prompts

All prompts below were verified against live `ollama` (`gemma4:latest`) and deterministic Pydantic/engineering validation (`20/20 live_ollama`, `95/95` Day 6 benchmark).

## 1. Initial Text-to-CAD Prompts (Section 30)

1. **Rectangular Plate (`100x60x5` alu -> `30,000 mm³`, `81 g`)**:
   `Create a rectangular aluminium plate with length 100 mm, width 60 mm and thickness 5 mm. Do not add holes.`
2. **Mounting Plate (`100x60x5`, `4xØ8@10` alu -> `28,994.6904 mm³`, `78.2857 g`)**:
   `Create an aluminium mounting plate of length 100 mm, width 60 mm and thickness 5 mm, with four 8 mm diameter through-holes and a 10 mm edge offset.`
3. **Cylinder (`R=20, H=50` alu -> `62,831.8531 mm³`, `169.6460 g`)**:
   `Create a solid aluminium cylinder with radius 20 mm and height 50 mm.`
4. **L-Bracket (`80x50x60x5` alu -> `33,750 mm³`, `91.125 g`)**:
   `Create an aluminium L-bracket with overall base length 80 mm, width 50 mm, overall height 60 mm and thickness 5 mm.`
5. **Non-Default Plate (`135x75x7` alu -> `70,875 mm³`, `191.3625 g`)**:
   `Create a rectangular aluminium plate with length 135 mm, width 75 mm and thickness 7 mm. Do not add holes.`
6. **Unit Conversion (`10 cm x 6 cm x 0.5 cm` -> `100x60x5 mm`, `30,000 mm³`)**:
   `Create an aluminium rectangular plate with length 10 cm, width 6 cm and thickness 0.5 cm.`
7. **Missing Dimension Clarification**:
   - Prompt: `Create a rectangular plate with length 100 mm and width 60 mm.` -> Expect `status="needs_clarification"`, `missing_parameters=["thickness"]`.
   - Answer: `Thickness should be 5 mm.` -> Expect `status="ready"`, `30,000 mm³`.
8. **Invalid Dimension Rejection**:
   - Prompt: `Create a rectangular plate with length 100 mm, width 60 mm and thickness -5 mm.` -> Expect controlled `invalid` rejection (`0` CAD generation).

## 2. Mounting Plate Modification Sequence (Section 31)

Starting from **Mounting Plate (`R1`: `100x60x5`, alu `28,994.6904 mm³`)**:
- **Absolute**: `Change thickness to 8 mm.` -> `46,391.5046 mm³`, `125.2571 g`.
- **Relative (from R2 latest)**: `Increase length by 20 mm.` -> `55,991.5046 mm³`, `151.1771 g`.
- **Percentage (fresh R1 baseline)**: `Increase width by 25%.` -> `W=75 mm`, `36,494.6904 mm³`.
- **Material-Only (from R3 latest)**: `Change material to steel.` -> `55,991.5046 mm³`, `439.5333 g` (zero geometry duplication).
- **Hole Diameter (fresh R1 baseline)**: `Change hole diameter to 10 mm.` -> `28,429.2037 mm³`.
- **Invalid Guard (latest)**: `Change thickness to -5 mm.` -> HTTP `422`, original solid & committed revision untouched.
