# DesignSim AI — Day 6 CAD Engine Release Manifest Reference

**Machine-Readable Capability Manifest**: [dist/DesignSimAI/CAD_ENGINE_MANIFEST.json](file:///c:/Users/aliba/Desktop/DesignSim-AI/dist/DesignSimAI/CAD_ENGINE_MANIFEST.json)

| Property | Exact Verified Value |
|---|---|
| Assembly | `DesignSim.CadEngine.dll` (`137,216` bytes) |
| Assembly Version | `1.0.0.0` |
| Configuration / Platform | `Release | x64` |
| Target Framework | `net10.0-windows` |
| Target Host | `AutoCAD 2026` (Windows x64) |
| SHA-256 Hash | `205312CB68CE9DF25BA658038E95B3657F9B8B710768B228F60AC84F002108DC` |
| Companion Assemblies | `DesignSim.Core.dll` (`37,888` bytes, `389880C650F577646EAD114B978F13E1313A35913B9C05EBD76839A1CE08382F`), `DesignSim.Plugin.dll` (`278,016` bytes, `2435629AF98F531A12748F1F6F016A855CCD2C89F4B9DD83F929053ECBDF66E3`) |

## Supported Capabilities
- **Model Types**: `rectangular_plate`, `mounting_plate`, `box`, `cylinder`, `l_bracket`, `circular_flange`, `square_plate`, `circular_plate`, `hollow_cylinder`
- **Hole Layouts**: `zero_holes`, `four_corner_symmetric_edge_offset`, `center_single_hole`, `explicit_hole_positions`, `flange_bolt_circle_pcd`
- **Transformations Preserved**: `rigid_translation_3d`, `rigid_rotation_z_degrees` (scaling/mirroring/out-of-plane 3D tilt safely rejected)
- **Export Formats**: `dwg`, `dxf` (isolated tracked entity export via `Wblock` + `SaveAs`/`DxfOut`)
- **Known Limitations**: Non-uniform scaling/mirroring/3D tilt rejected safely; live native `Solid3d` & `MASSPROP` verification deferred to combined master manual testing.
