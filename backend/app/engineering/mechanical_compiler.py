"""Deterministic compiler turning CompactMechanicalSpecification into validated FeatureDesignSpecification."""

from __future__ import annotations

import math
from typing import Any

from app.ai.unit_normalizer import UNIT_TO_MM_FACTOR
from app.engineering.feature_validator import validate_feature_specification
from app.engineering.standards import (
    STANDARDS_REGISTRY_VERSION,
    compute_iso_thread_profile,
    lookup_metric_standard,
)
from app.schemas.features import FeatureDefinition, FeatureDesignSpecification
from app.schemas.mechanical_spec import CompactMechanicalSpecification


def _req(params: dict[str, float], key: str, scale: float, missing: list[str], label: str) -> float | None:
    if key not in params or params[key] is None:
        missing.append(key)
        return None
    val = round(float(params[key]) * scale, 6)
    if val <= 0:
        raise ValueError(f"{label} must be > 0 (got {val}).")
    return val


def compile_mechanical_specification(
    compact: CompactMechanicalSpecification,
) -> tuple[FeatureDesignSpecification, dict[str, Any]]:
    """Compile a compact mechanical component spec into a schema_version=2.0 FeatureGraph + metadata."""
    meta: dict[str, Any] = {
        "component_type": compact.component_type,
        "standards_provenance": compact.standards_provenance,
        "standard_designation": compact.standard_designation,
        "standards_registry_version": STANDARDS_REGISTRY_VERSION,
        "detail_level": compact.thread.detail_level if compact.thread and compact.thread.enabled else "simplified",
        "compact_specification": compact.model_dump(mode="json"),
    }

    if compact.status in ("needs_clarification", "invalid", "unsupported"):
        return (
            FeatureDesignSpecification(
                status=compact.status,
                name=compact.name,
                units="mm",
                material=compact.material or "unspecified",
                missing_parameters=list(compact.missing_parameters),
                clarification_questions=list(compact.clarification_questions),
                validation_errors=list(compact.validation_errors),
                warnings=list(compact.warnings),
            ),
            meta,
        )

    scale = UNIT_TO_MM_FACTOR.get(compact.units.lower(), 1.0)
    raw = compact.parameters
    missing: list[str] = []
    questions: list[str] = []
    errors: list[str] = list(compact.validation_errors)
    warnings: list[str] = list(compact.warnings)
    if compact.standards_provenance == "iso_reference_nominal":
        warnings.append(
            f"Using nominal ISO reference geometry ({STANDARDS_REGISTRY_VERSION}); not tolerance- or manufacturing-certified."
        )

    params: dict[str, float] = {}
    feats: list[FeatureDefinition] = []
    output_bodies: list[str] = []
    ctype = compact.component_type

    try:
        if ctype == "hex_nut":
            af = _req(raw, "across_flats", scale, missing, "across_flats")
            thk = _req(raw, "thickness", scale, missing, "thickness")
            bore = raw.get("bore_diameter")
            bore_mm = round(float(bore) * scale, 6) if bore is not None else None
            t = compact.thread

            if t is not None and t.enabled:
                td = round(float(t.nominal_diameter) * scale, 6) if t.nominal_diameter else None
                tp = round(float(t.pitch), 6) if t.pitch else None
                if td is None:
                    missing.append("nominal_diameter")
                if tp is None:
                    missing.append("pitch")
                if missing:
                    return _incomplete_spec(compact, missing, meta)
                assert af is not None and thk is not None and td is not None and tp is not None
                tlen = round(float(t.threaded_length) * scale, 6) if t.threaded_length else thk
                prof = compute_iso_thread_profile(td, tp, designation=t.designation)
                if bore_mm is None:
                    bore_mm = prof.minor_diameter_mm if t.detail_level == "detailed" else td
                meta["thread_metadata"] = {
                    "type": "internal",
                    "designation": prof.designation,
                    "nominal_diameter": td,
                    "pitch": tp,
                    "threaded_length": tlen,
                    "handedness": t.handedness,
                    "detail_level": t.detail_level,
                    "minor_diameter_mm": prof.minor_diameter_mm,
                    "pitch_diameter_mm": prof.pitch_diameter_mm,
                    "major_diameter_mm": prof.major_diameter_mm,
                }
                params.update(
                    {
                        "across_flats": af,
                        "thickness": thk,
                        "bore_diameter": bore_mm,
                        "nominal_diameter": td,
                        "pitch": tp,
                        "threaded_length": tlen,
                    }
                )
            else:
                if bore_mm is None:
                    missing.append("bore_diameter")
                if missing:
                    return _incomplete_spec(compact, missing, meta)
                assert af is not None and thk is not None and bore_mm is not None
                params.update({"across_flats": af, "thickness": thk, "bore_diameter": bore_mm})

            feats.extend(
                [
                    FeatureDefinition(
                        id="hex_profile",
                        name="Hexagonal Profile",
                        type="polygon_profile",
                        parameters={"center": [0.0, 0.0, 0.0], "side_count": 6, "across_flats": {"parameter_ref": "across_flats"}},
                    ),
                    FeatureDefinition(
                        id="nut_extrude",
                        name="Hex Nut Solid Extrusion",
                        type="extrude",
                        inputs={"profile": "hex_profile"},
                        parameters={"distance": {"parameter_ref": "thickness"}, "direction": [0, 0, 1]},
                    ),
                    FeatureDefinition(
                        id="nut_bore_cutter",
                        name="Nut Bore Cylinder",
                        type="cylinder_solid",
                        parameters={"origin": [0.0, 0.0, 0.0], "diameter": {"parameter_ref": "bore_diameter"}, "height": {"parameter_ref": "thickness"}},
                    ),
                    FeatureDefinition(
                        id="nut_body",
                        name="Nut Bore Subtraction",
                        type="boolean_subtract",
                        inputs={"target": "nut_extrude", "cutters": ["nut_bore_cutter"]},
                    ),
                ]
            )
            cur = "nut_body"
            if compact.chamfer_distance is not None and compact.chamfer_distance > 0:
                cd = round(float(compact.chamfer_distance) * scale, 6)
                params["chamfer_distance"] = cd
                feats.append(
                    FeatureDefinition(
                        id="nut_chamfer",
                        name="Nut Top Chamfer",
                        type="chamfer",
                        inputs={"body": cur},
                        parameters={"distance": {"parameter_ref": "chamfer_distance"}, "edge_selector": "all_top_edges"},
                    )
                )
                cur = "nut_chamfer"
            if t is not None and t.enabled:
                feats.append(
                    FeatureDefinition(
                        id="internal_thread_1",
                        name=f"Internal Thread ({t.detail_level})",
                        type="internal_thread",
                        inputs={"body": cur},
                        parameters={
                            "nominal_diameter": {"parameter_ref": "nominal_diameter"},
                            "pitch": params["pitch"],
                            "threaded_length": {"parameter_ref": "threaded_length"},
                            "handedness": t.handedness,
                            "detail_level": t.detail_level,
                            "thread_start_z": 0.0,
                            "designation": meta["thread_metadata"]["designation"],
                        },
                    )
                )
                cur = "internal_thread_1"
            output_bodies = [cur]

        elif ctype == "hex_bolt":
            af = _req(raw, "across_flats", scale, missing, "across_flats")
            hh = _req(raw, "head_height", scale, missing, "head_height")
            sd = _req(raw, "shaft_diameter", scale, missing, "shaft_diameter")
            sl = _req(raw, "length_below_head", scale, missing, "length_below_head")
            if missing:
                return _incomplete_spec(compact, missing, meta)
            assert af is not None and hh is not None and sd is not None and sl is not None
            params.update({"across_flats": af, "head_height": hh, "shaft_diameter": sd, "length_below_head": sl})

            feats.extend(
                [
                    FeatureDefinition(
                        id="hex_head_profile",
                        name="Bolt Head Hexagonal Profile",
                        type="polygon_profile",
                        parameters={"center": [0.0, 0.0, sl], "side_count": 6, "across_flats": {"parameter_ref": "across_flats"}},
                    ),
                    FeatureDefinition(
                        id="head_extrude",
                        name="Bolt Head",
                        type="extrude",
                        inputs={"profile": "hex_head_profile"},
                        parameters={"distance": {"parameter_ref": "head_height"}, "direction": [0, 0, 1]},
                    ),
                    FeatureDefinition(
                        id="shaft_body",
                        name="Shaft",
                        type="cylinder_solid",
                        parameters={"origin": [0.0, 0.0, 0.0], "diameter": {"parameter_ref": "shaft_diameter"}, "height": {"parameter_ref": "length_below_head"}},
                    ),
                    FeatureDefinition(
                        id="bolt_body",
                        name="Bolt Blank Union",
                        type="boolean_union",
                        inputs={"target": "head_extrude", "tools": ["shaft_body"]},
                    ),
                ]
            )
            cur = "bolt_body"
            if compact.chamfer_distance is not None and compact.chamfer_distance > 0:
                cd = round(float(compact.chamfer_distance) * scale, 6)
                params["chamfer_distance"] = cd
                feats.append(
                    FeatureDefinition(
                        id="head_chamfer",
                        name="Head Chamfer",
                        type="chamfer",
                        inputs={"body": cur},
                        parameters={"distance": {"parameter_ref": "chamfer_distance"}, "edge_selector": "all_top_edges"},
                    )
                )
                cur = "head_chamfer"

            t = compact.thread
            if t is not None and t.enabled:
                td = round(float(t.nominal_diameter) * scale, 6) if t.nominal_diameter else sd
                tp = round(float(t.pitch), 6) if t.pitch else None
                tlen = round(float(t.threaded_length) * scale, 6) if t.threaded_length else sl
                if tp is None:
                    return _incomplete_spec(compact, ["pitch"], meta)
                prof = compute_iso_thread_profile(td, tp, designation=t.designation)
                params["nominal_diameter"] = td
                params["pitch"] = tp
                params["threaded_length"] = tlen
                meta["thread_metadata"] = {
                    "type": "external",
                    "designation": prof.designation,
                    "nominal_diameter": td,
                    "pitch": tp,
                    "threaded_length": tlen,
                    "handedness": t.handedness,
                    "detail_level": t.detail_level,
                    "major_diameter_mm": prof.major_diameter_mm,
                    "pitch_diameter_mm": prof.pitch_diameter_mm,
                    "minor_diameter_mm": prof.minor_diameter_mm,
                }
                feats.append(
                    FeatureDefinition(
                        id="external_thread_1",
                        name=f"External Thread ({t.detail_level})",
                        type="external_thread",
                        inputs={"body": cur},
                        parameters={
                            "nominal_diameter": {"parameter_ref": "nominal_diameter"},
                            "pitch": params["pitch"],
                            "threaded_length": {"parameter_ref": "threaded_length"},
                            "handedness": t.handedness,
                            "detail_level": t.detail_level,
                            "thread_start_z": 0.0,
                            "designation": prof.designation,
                        },
                    )
                )
                cur = "external_thread_1"
            output_bodies = [cur]

        elif ctype == "socket_head_cap_screw":
            hd = _req(raw, "head_diameter", scale, missing, "head_diameter")
            hh = _req(raw, "head_height", scale, missing, "head_height")
            saf = _req(raw, "socket_across_flats", scale, missing, "socket_across_flats")
            sdep = _req(raw, "socket_depth", scale, missing, "socket_depth")
            sd = _req(raw, "shaft_diameter", scale, missing, "shaft_diameter")
            sl = _req(raw, "length_below_head", scale, missing, "length_below_head")
            if missing:
                return _incomplete_spec(compact, missing, meta)
            assert hd is not None and hh is not None and saf is not None and sdep is not None and sd is not None and sl is not None

            if sdep >= hh - 0.5:
                errors.append(f"Socket depth ({sdep} mm) must leave at least 0.5 mm wall under head height ({hh} mm).")
            if saf / math.cos(math.pi / 6.0) >= hd - 0.5:
                errors.append(f"Socket across-flats ({saf} mm) circumdiameter leaves insufficient cylindrical head wall inside {hd} mm head.")
            if errors:
                return _invalid_spec(compact, errors, meta)

            params.update(
                {
                    "head_diameter": hd,
                    "head_height": hh,
                    "socket_across_flats": saf,
                    "socket_depth": sdep,
                    "shaft_diameter": sd,
                    "length_below_head": sl,
                }
            )
            feats.extend(
                [
                    FeatureDefinition(
                        id="head_cyl",
                        name="Cylindrical Head",
                        type="cylinder_solid",
                        parameters={"origin": [0.0, 0.0, sl], "diameter": {"parameter_ref": "head_diameter"}, "height": {"parameter_ref": "head_height"}},
                    ),
                    FeatureDefinition(
                        id="shaft_cyl",
                        name="Screw Shaft",
                        type="cylinder_solid",
                        parameters={"origin": [0.0, 0.0, 0.0], "diameter": {"parameter_ref": "shaft_diameter"}, "height": {"parameter_ref": "length_below_head"}},
                    ),
                    FeatureDefinition(
                        id="screw_blank",
                        name="Socket Screw Blank",
                        type="boolean_union",
                        inputs={"target": "head_cyl", "tools": ["shaft_cyl"]},
                    ),
                    FeatureDefinition(
                        id="socket_hex_profile",
                        name="Hexagonal Socket Profile",
                        type="polygon_profile",
                        parameters={"center": [0.0, 0.0, sl + hh - sdep], "side_count": 6, "across_flats": {"parameter_ref": "socket_across_flats"}},
                    ),
                    FeatureDefinition(
                        id="socket_cutter",
                        name="Socket Recess Solid",
                        type="extrude",
                        inputs={"profile": "socket_hex_profile"},
                        parameters={"distance": sdep + 0.5, "direction": [0, 0, 1]},
                    ),
                    FeatureDefinition(
                        id="screw_socketed",
                        name="Socket Recess Subtraction",
                        type="boolean_subtract",
                        inputs={"target": "screw_blank", "cutters": ["socket_cutter"]},
                    ),
                ]
            )
            cur = "screw_socketed"
            t = compact.thread
            if t is not None and t.enabled:
                td = round(float(t.nominal_diameter) * scale, 6) if t.nominal_diameter else sd
                tp = round(float(t.pitch), 6) if t.pitch else None
                tlen = round(float(t.threaded_length) * scale, 6) if t.threaded_length else sl
                if tp is None:
                    return _incomplete_spec(compact, ["pitch"], meta)
                prof = compute_iso_thread_profile(td, tp, designation=t.designation)
                params["nominal_diameter"] = td
                params["pitch"] = tp
                params["threaded_length"] = tlen
                meta["thread_metadata"] = {
                    "type": "external",
                    "designation": prof.designation,
                    "nominal_diameter": td,
                    "pitch": tp,
                    "threaded_length": tlen,
                    "handedness": t.handedness,
                    "detail_level": t.detail_level,
                    "major_diameter_mm": prof.major_diameter_mm,
                    "pitch_diameter_mm": prof.pitch_diameter_mm,
                    "minor_diameter_mm": prof.minor_diameter_mm,
                }
                feats.append(
                    FeatureDefinition(
                        id="external_thread_1",
                        name=f"External Thread ({t.detail_level})",
                        type="external_thread",
                        inputs={"body": cur},
                        parameters={
                            "nominal_diameter": {"parameter_ref": "nominal_diameter"},
                            "pitch": params["pitch"],
                            "threaded_length": {"parameter_ref": "threaded_length"},
                            "handedness": t.handedness,
                            "detail_level": t.detail_level,
                            "thread_start_z": 0.0,
                            "designation": prof.designation,
                        },
                    )
                )
                cur = "external_thread_1"
            output_bodies = [cur]

        elif ctype == "countersunk_screw":
            hd = _req(raw, "head_diameter", scale, missing, "head_diameter")
            sd = _req(raw, "shaft_diameter", scale, missing, "shaft_diameter")
            sl = _req(raw, "shaft_length", scale, missing, "shaft_length")
            ang = raw.get("included_angle_deg")
            if ang is None:
                missing.append("included_angle_deg")
            if missing:
                return _incomplete_spec(compact, missing, meta)
            assert hd is not None and sd is not None and sl is not None and ang is not None
            ang_val = float(ang)
            if ang_val <= 10.0 or ang_val >= 170.0:
                errors.append(f"Countersink included angle must be in (10, 170) degrees (got {ang_val}).")
            if hd <= sd:
                errors.append(f"Countersunk head diameter ({hd} mm) must exceed shaft diameter ({sd} mm).")
            if errors:
                return _invalid_spec(compact, errors, meta)

            half_rad = math.radians(ang_val / 2.0)
            r_head = hd / 2.0
            r_shaft = sd / 2.0
            csk_h = round((r_head - r_shaft) / math.tan(half_rad), 6)
            params.update(
                {
                    "head_diameter": hd,
                    "shaft_diameter": sd,
                    "shaft_length": sl,
                    "included_angle_deg": ang_val,
                    "head_height": csk_h,
                }
            )
            # Closed R-Z cross-section on XZ plane revolved 360° around Z-axis (head sits above Z=sl)
            revolve_pts = [
                [0.0, sl],
                [r_shaft, sl],
                [r_head, round(sl + csk_h, 6)],
                [0.0, round(sl + csk_h, 6)],
            ]
            feats.extend(
                [
                    FeatureDefinition(
                        id="csk_head_profile",
                        name="Countersunk Head Half-Profile",
                        type="explicit_polygon_profile",
                        parameters={"points": revolve_pts, "plane": "xz"},
                    ),
                    FeatureDefinition(
                        id="csk_head",
                        name="Revolved Countersunk Head",
                        type="revolve",
                        inputs={"profile": "csk_head_profile"},
                        parameters={"axis_origin": [0.0, 0.0, 0.0], "axis_direction": [0.0, 0.0, 1.0], "angle": 360.0},
                    ),
                    FeatureDefinition(
                        id="shaft_cyl",
                        name="Cylindrical Shaft",
                        type="cylinder_solid",
                        parameters={"origin": [0.0, 0.0, 0.0], "diameter": {"parameter_ref": "shaft_diameter"}, "height": {"parameter_ref": "shaft_length"}},
                    ),
                    FeatureDefinition(
                        id="csk_blank",
                        name="Countersunk Screw Blank",
                        type="boolean_union",
                        inputs={"target": "csk_head", "tools": ["shaft_cyl"]},
                    ),
                ]
            )
            cur = "csk_blank"
            drive_af = raw.get("drive_across_flats")
            drive_dep = raw.get("drive_depth")
            if drive_af is not None and drive_dep is not None:
                daf = round(float(drive_af) * scale, 6)
                ddep = round(float(drive_dep) * scale, 6)
                # Verify tapered cone radius at recess floor (z = sl + csk_h - ddep) exceeds socket circumradius
                r_cone_at_floor = r_head - ddep * math.tan(half_rad)
                r_sock_circum = daf / (2.0 * math.cos(math.pi / 6.0))
                if ddep >= csk_h + sl * 0.5 or r_sock_circum >= r_cone_at_floor - 0.15:
                    return _invalid_spec(
                        compact,
                        [
                            f"Hex drive recess ({daf} mm AF x {ddep} mm deep) breaks out of or weakens {hd} mm / {ang_val} deg countersunk head "
                            f"(cone radius at recess bottom={r_cone_at_floor:.3f} mm vs hex circumradius={r_sock_circum:.3f} mm)."
                        ],
                        meta,
                    )
                params["drive_across_flats"] = daf
                params["drive_depth"] = ddep
                feats.extend(
                    [
                        FeatureDefinition(
                            id="drive_profile",
                            name="Hex Drive Recess Profile",
                            type="polygon_profile",
                            parameters={"center": [0.0, 0.0, sl + csk_h - ddep], "side_count": 6, "across_flats": {"parameter_ref": "drive_across_flats"}},
                        ),
                        FeatureDefinition(
                            id="drive_cutter",
                            name="Hex Drive Recess Cutter",
                            type="extrude",
                            inputs={"profile": "drive_profile"},
                            parameters={"distance": ddep + 0.5, "direction": [0, 0, 1]},
                        ),
                        FeatureDefinition(
                            id="csk_recessed",
                            name="Drive Recess Subtraction",
                            type="boolean_subtract",
                            inputs={"target": cur, "cutters": ["drive_cutter"]},
                        ),
                    ]
                )
                cur = "csk_recessed"

            t = compact.thread
            if t is not None and t.enabled:
                td = round(float(t.nominal_diameter) * scale, 6) if t.nominal_diameter else sd
                tp = round(float(t.pitch), 6) if t.pitch else None
                tlen = round(float(t.threaded_length) * scale, 6) if t.threaded_length else sl
                if tp is None:
                    return _incomplete_spec(compact, ["pitch"], meta)
                prof = compute_iso_thread_profile(td, tp, designation=t.designation)
                params["nominal_diameter"] = td
                params["pitch"] = tp
                params["threaded_length"] = tlen
                meta["thread_metadata"] = {
                    "type": "external",
                    "designation": prof.designation,
                    "nominal_diameter": td,
                    "pitch": tp,
                    "threaded_length": tlen,
                    "handedness": t.handedness,
                    "detail_level": t.detail_level,
                    "major_diameter_mm": prof.major_diameter_mm,
                    "pitch_diameter_mm": prof.pitch_diameter_mm,
                    "minor_diameter_mm": prof.minor_diameter_mm,
                }
                feats.append(
                    FeatureDefinition(
                        id="external_thread_1",
                        name=f"External Thread ({t.detail_level})",
                        type="external_thread",
                        inputs={"body": cur},
                        parameters={
                            "nominal_diameter": {"parameter_ref": "nominal_diameter"},
                            "pitch": params["pitch"],
                            "threaded_length": {"parameter_ref": "threaded_length"},
                            "handedness": t.handedness,
                            "detail_level": t.detail_level,
                            "thread_start_z": 0.0,
                            "designation": prof.designation,
                        },
                    )
                )
                cur = "external_thread_1"
            output_bodies = [cur]

        elif ctype == "flat_washer":
            od = _req(raw, "outer_diameter", scale, missing, "outer_diameter")
            id_mm = _req(raw, "inner_diameter", scale, missing, "inner_diameter")
            thk = _req(raw, "thickness", scale, missing, "thickness")
            if missing:
                return _incomplete_spec(compact, missing, meta)
            assert od is not None and id_mm is not None and thk is not None
            if id_mm >= od:
                return _invalid_spec(compact, [f"Washer inner_diameter ({id_mm} mm) must be < outer_diameter ({od} mm)."], meta)
            params.update({"outer_diameter": od, "inner_diameter": id_mm, "thickness": thk})
            feats.extend(
                [
                    FeatureDefinition(
                        id="washer_profile",
                        name="Washer Outer Profile",
                        type="circle_profile",
                        parameters={"center": [0.0, 0.0, 0.0], "diameter": {"parameter_ref": "outer_diameter"}},
                    ),
                    FeatureDefinition(
                        id="washer_extrude",
                        name="Washer Blank",
                        type="extrude",
                        inputs={"profile": "washer_profile"},
                        parameters={"distance": {"parameter_ref": "thickness"}, "direction": [0, 0, 1]},
                    ),
                    FeatureDefinition(
                        id="washer_bore",
                        name="Washer Bore Cutter",
                        type="cylinder_solid",
                        parameters={"origin": [0.0, 0.0, 0.0], "diameter": {"parameter_ref": "inner_diameter"}, "height": {"parameter_ref": "thickness"}},
                    ),
                    FeatureDefinition(
                        id="washer_body",
                        name="Washer Bore Subtraction",
                        type="boolean_subtract",
                        inputs={"target": "washer_extrude", "cutters": ["washer_bore"]},
                    ),
                ]
            )
            output_bodies = ["washer_body"]

        elif ctype == "countersunk_washer":
            od = _req(raw, "outer_diameter", scale, missing, "outer_diameter")
            id_mm = _req(raw, "inner_diameter", scale, missing, "inner_diameter")
            thk = _req(raw, "thickness", scale, missing, "thickness")
            csk_d = round(float(raw.get("countersink_diameter", od * 0.85 if od else 10.0)) * scale, 6)
            if missing:
                return _incomplete_spec(compact, missing, meta)
            assert od is not None and id_mm is not None and thk is not None
            if id_mm >= csk_d or csk_d > od:
                return _invalid_spec(compact, ["Countersunk washer requires inner_diameter < countersink_diameter <= outer_diameter."], meta)
            params.update({"outer_diameter": od, "inner_diameter": id_mm, "thickness": thk, "countersink_diameter": csk_d})
            pts = [
                [id_mm / 2.0, 0.0],
                [od / 2.0, 0.0],
                [od / 2.0, thk],
                [csk_d / 2.0, thk],
            ]
            feats.extend(
                [
                    FeatureDefinition(
                        id="csk_washer_profile",
                        name="Countersunk Washer Cross-Section",
                        type="explicit_polygon_profile",
                        parameters={"points": pts, "plane": "xz"},
                    ),
                    FeatureDefinition(
                        id="csk_washer_body",
                        name="Revolved Countersunk Washer",
                        type="revolve",
                        inputs={"profile": "csk_washer_profile"},
                        parameters={"axis_origin": [0.0, 0.0, 0.0], "axis_direction": [0.0, 0.0, 1.0], "angle": 360.0},
                    ),
                ]
            )
            output_bodies = ["csk_washer_body"]

        elif ctype == "spur_gear":
            g = compact.gear
            if g is None:
                return _incomplete_spec(compact, ["module", "tooth_count", "face_width", "bore_diameter"], meta)
            if g.module is None or g.module <= 0:
                missing.append("module")
            if g.tooth_count is None or g.tooth_count <= 0:
                missing.append("tooth_count")
            if g.face_width is None or g.face_width <= 0:
                missing.append("face_width")
            if g.bore_diameter is None or g.bore_diameter <= 0:
                missing.append("bore_diameter")
            if missing:
                return _incomplete_spec(compact, missing, meta)
            assert g.module is not None and g.tooth_count is not None and g.face_width is not None and g.bore_diameter is not None

            mod = round(float(g.module) * scale, 6)
            z = int(g.tooth_count)
            alpha = float(g.pressure_angle_deg)
            fw = round(float(g.face_width) * scale, 6)
            bd = round(float(g.bore_diameter) * scale, 6)
            pitch_d = mod * z
            outside_d = mod * (z + 2.0)
            base_d = pitch_d * math.cos(math.radians(alpha))
            root_d = mod * (z - 2.5)
            if root_d <= 0:
                errors.append(f"Gear root diameter ({root_d:.3f} mm) is non-positive for tooth_count={z}, module={mod}.")
            if bd >= root_d - 1.0:
                errors.append(f"Gear bore diameter ({bd} mm) must leave >= 0.5 mm radial wall inside root diameter ({root_d:.3f} mm).")
            if errors:
                return _invalid_spec(compact, errors, meta)
            min_no_undercut = 2.0 / (math.sin(math.radians(alpha)) ** 2)
            if z < min_no_undercut:
                warnings.append(
                    f"Gear tooth_count={z} is below standard undercut limit ({min_no_undercut:.1f}) at {alpha:g} deg pressure angle."
                )
            params.update(
                {
                    "module": mod,
                    "tooth_count": float(z),
                    "pressure_angle_deg": alpha,
                    "face_width": fw,
                    "bore_diameter": bd,
                }
            )
            meta["gear_metadata"] = {
                "tooth_count": z,
                "module_mm": mod,
                "pressure_angle_deg": alpha,
                "face_width_mm": fw,
                "bore_diameter_mm": bd,
                "pitch_diameter_mm": round(pitch_d, 6),
                "outside_diameter_mm": round(outside_d, 6),
                "base_diameter_mm": round(base_d, 6),
                "root_diameter_mm": round(root_d, 6),
                "tooth_profile": "standard_unshifted_involute",
            }
            feats.extend(
                [
                    FeatureDefinition(
                        id="gear_tooth_profile",
                        name="Gear Tooth Profile",
                        type="involute_gear_profile",
                        parameters={
                            "module": {"parameter_ref": "module"},
                            "tooth_count": z,
                            "pressure_angle_deg": alpha,
                            "center": [0.0, 0.0, 0.0],
                        },
                    ),
                    FeatureDefinition(
                        id="gear_extrude",
                        name="Gear Body Extrusion",
                        type="extrude",
                        inputs={"profile": "gear_tooth_profile"},
                        parameters={"distance": {"parameter_ref": "face_width"}, "direction": [0, 0, 1]},
                    ),
                    FeatureDefinition(
                        id="gear_bore_cutter",
                        name="Gear Bore",
                        type="cylinder_solid",
                        parameters={"origin": [0.0, 0.0, 0.0], "diameter": {"parameter_ref": "bore_diameter"}, "height": {"parameter_ref": "face_width"}},
                    ),
                    FeatureDefinition(
                        id="gear_body",
                        name="Gear Bore Subtraction",
                        type="boolean_subtract",
                        inputs={"target": "gear_extrude", "cutters": ["gear_bore_cutter"]},
                    ),
                ]
            )
            output_bodies = ["gear_body"]

        elif ctype == "bearing_housing":
            bh = compact.bearing_housing
            if bh is None:
                return _incomplete_spec(compact, ["base_length", "base_width", "base_thickness", "bore_diameter"], meta)
            bl = round(bh.base_length * scale, 6)
            bw = round(bh.base_width * scale, 6)
            bt = round(bh.base_thickness * scale, 6)
            bd = round(bh.bore_diameter * scale, 6)
            bzc_raw = round(bh.bore_center_z_above_base * scale, 6)
            bore_z_abs = round(bzc_raw if bh.bore_height_reference == "base_bottom" else (bt + bzc_raw), 6)
            bzc_above_top = round(bore_z_abs - bt, 6)
            bore_r = bd / 2.0
            is_cyl = bh.housing_shape == "cylindrical" or (bh.housing_outer_diameter is not None and bh.housing_width is None)

            if is_cyl:
                if bh.housing_outer_diameter is None or (bh.housing_axial_depth is None and bh.housing_depth is None):
                    return _incomplete_spec(compact, ["housing_outer_diameter", "housing_axial_depth"], meta)
                od = round(bh.housing_outer_diameter * scale, 6)
                ax_d = round((bh.housing_axial_depth if bh.housing_axial_depth is not None else bh.housing_depth) * scale, 6)
                if bd >= od:
                    errors.append(
                        f"Invalid bearing housing: bore diameter ({bd:g} mm) cannot equal or exceed housing outer diameter ({od:g} mm)."
                    )
                elif (od - bd) / 2.0 < 2.0:
                    errors.append(
                        f"Insufficient housing wall thickness ({(od - bd) / 2.0:g} mm radial wall < 2 mm minimum)."
                    )
                if bh.bore_axis == "x":
                    if ax_d > bl + 1e-6 or od > bw + 1e-6:
                        errors.append("Cylindrical housing footprint exceeds base plate dimensions.")
                else:
                    if od > bl + 1e-6 or ax_d > bw + 1e-6:
                        errors.append("Cylindrical housing footprint exceeds base plate dimensions.")
                if bore_z_abs - bore_r < 2.0:
                    errors.append(
                        f"Horizontal bearing bore (D={bd:g} mm at Z={bore_z_abs:g} mm) breaks through the bottom base thickness ({bt:g} mm)."
                    )
                if bore_z_abs < bt - 1e-6:
                    errors.append(
                        f"Bearing bore center (Z={bore_z_abs:g} mm) lies below the top of the base plate ({bt:g} mm)."
                    )
                if errors:
                    return _invalid_spec(compact, errors, meta)

                warnings.append("Nominal bearing housing geometry; precision fit tolerances (e.g. H7) require explicit manufacturing drawing review.")
                params.update(
                    {
                        "base_length": bl,
                        "base_width": bw,
                        "base_thickness": bt,
                        "housing_outer_diameter": od,
                        "housing_axial_depth": ax_d,
                        "bore_diameter": bd,
                        "bore_center_height": bore_z_abs,
                    }
                )

                rot_axis = [0.0, 1.0, 0.0] if bh.bore_axis == "x" else [1.0, 0.0, 0.0]
                rot_deg = -90.0 if bh.bore_axis == "x" else 90.0
                if bh.bore_axis == "x":
                    outer_trans = [bl / 2.0 + ax_d / 2.0, bw / 2.0, bore_z_abs]
                    bore_trans = [bl / 2.0 + (ax_d + 4.0) / 2.0, bw / 2.0, bore_z_abs]
                else:
                    outer_trans = [bl / 2.0, bw / 2.0 + ax_d / 2.0, bore_z_abs]
                    bore_trans = [bl / 2.0, bw / 2.0 + (ax_d + 4.0) / 2.0, bore_z_abs]

                feats.append(
                    FeatureDefinition(
                        id="base_plate",
                        name="Bearing Housing Base Plate",
                        type="box_solid",
                        parameters={"origin": [0.0, 0.0, 0.0], "length": {"parameter_ref": "base_length"}, "width": {"parameter_ref": "base_width"}, "height": {"parameter_ref": "base_thickness"}},
                    )
                )
                union_tools = ["housing_outer_aligned"]
                if bore_z_abs - (od / 2.0) > bt - 0.5:
                    ped_w = od if bh.bore_axis != "x" else ax_d
                    ped_d = ax_d if bh.bore_axis != "x" else od
                    feats.append(
                        FeatureDefinition(
                            id="housing_pedestal",
                            name="Housing Pedestal Web",
                            type="box_solid",
                            parameters={"origin": [round((bl - ped_w) / 2.0, 6), round((bw - ped_d) / 2.0, 6), bt], "length": ped_w, "width": ped_d, "height": round(bore_z_abs - bt, 6)},
                        )
                    )
                    union_tools.insert(0, "housing_pedestal")

                feats.extend(
                    [
                        FeatureDefinition(
                            id="housing_outer_raw",
                            name="Cylindrical Housing Barrel (Raw)",
                            type="cylinder_solid",
                            parameters={"origin": [0.0, 0.0, 0.0], "diameter": {"parameter_ref": "housing_outer_diameter"}, "height": {"parameter_ref": "housing_axial_depth"}},
                        ),
                        FeatureDefinition(
                            id="housing_outer_aligned",
                            name="Cylindrical Housing Alignment",
                            type="transform",
                            inputs={"body": "housing_outer_raw"},
                            parameters={"rotation_deg": rot_deg, "rotation_axis": rot_axis, "translation": outer_trans},
                        ),
                        FeatureDefinition(
                            id="housing_union",
                            name="Base & Cylindrical Housing Union",
                            type="boolean_union",
                            inputs={"target": "base_plate", "tools": union_tools},
                        ),
                        FeatureDefinition(
                            id="bore_cyl_raw",
                            name="Bearing Bore Cylinder (Raw)",
                            type="cylinder_solid",
                            parameters={"origin": [0.0, 0.0, 0.0], "diameter": {"parameter_ref": "bore_diameter"}, "height": ax_d + 4.0},
                        ),
                        FeatureDefinition(
                            id="bore_cyl_y",
                            name="Bearing Bore Alignment",
                            type="transform",
                            inputs={"body": "bore_cyl_raw"},
                            parameters={"rotation_deg": rot_deg, "rotation_axis": rot_axis, "translation": bore_trans},
                        ),
                        FeatureDefinition(
                            id="housing_bored",
                            name="Central Bearing Bore Subtraction",
                            type="boolean_subtract",
                            inputs={"target": "housing_union", "cutters": ["bore_cyl_y"]},
                        ),
                    ]
                )
            else:
                if bh.housing_width is None or bh.housing_depth is None or bh.housing_height is None:
                    return _incomplete_spec(compact, ["housing_width", "housing_depth", "housing_height"], meta)
                hw = round(bh.housing_width * scale, 6)
                hd_y = round(bh.housing_depth * scale, 6)
                hh = round(bh.housing_height * scale, 6)
                hx = round((bl - hw) / 2.0, 6)
                hy = round((bw - hd_y) / 2.0, 6)
                if hw > bl or hd_y > bw:
                    errors.append("Housing body footprint exceeds base plate dimensions.")
                if bzc_above_top - bore_r <= 2.0 or bzc_above_top + bore_r >= hh - 2.0 or (hw / 2.0) - bore_r <= 2.0:
                    errors.append(
                        f"Horizontal bearing bore (D={bd} mm at Z_above_base={bzc_above_top} mm) leaves insufficient housing wall inside {hw}x{hh} mm upright block."
                    )
                if errors:
                    return _invalid_spec(compact, errors, meta)

                warnings.append("Nominal bearing housing geometry; precision fit tolerances (e.g. H7) require explicit manufacturing drawing review.")
                params.update(
                    {
                        "base_length": bl,
                        "base_width": bw,
                        "base_thickness": bt,
                        "housing_width": hw,
                        "housing_depth": hd_y,
                        "housing_height": hh,
                        "bore_diameter": bd,
                        "bore_center_z_above_base": bzc_above_top,
                    }
                )
                feats.extend(
                    [
                        FeatureDefinition(
                            id="base_plate",
                            name="Bearing Housing Base Plate",
                            type="box_solid",
                            parameters={"origin": [0.0, 0.0, 0.0], "length": {"parameter_ref": "base_length"}, "width": {"parameter_ref": "base_width"}, "height": {"parameter_ref": "base_thickness"}},
                        ),
                        FeatureDefinition(
                            id="upright_body",
                            name="Upright Bearing Block",
                            type="box_solid",
                            parameters={"origin": [hx, hy, bt], "length": {"parameter_ref": "housing_width"}, "width": {"parameter_ref": "housing_depth"}, "height": {"parameter_ref": "housing_height"}},
                        ),
                        FeatureDefinition(
                            id="housing_union",
                            name="Base & Upright Union",
                            type="boolean_union",
                            inputs={"target": "base_plate", "tools": ["upright_body"]},
                        ),
                        # Build vertical cutter then rotate +90° around X axis to align horizontally along Y depth direction
                        FeatureDefinition(
                            id="bore_cyl_raw",
                            name="Bearing Bore Cylinder (Raw)",
                            type="cylinder_solid",
                            parameters={"origin": [0.0, 0.0, 0.0], "diameter": {"parameter_ref": "bore_diameter"}, "height": hd_y + 4.0},
                        ),
                        FeatureDefinition(
                            id="bore_cyl_y",
                            name="Bearing Bore Alignment",
                            type="transform",
                            inputs={"body": "bore_cyl_raw"},
                            parameters={
                                "rotation_deg": 90.0,
                                "rotation_axis": [1.0, 0.0, 0.0],
                                "translation": [bl / 2.0, bw / 2.0 + (hd_y + 4.0) / 2.0, bore_z_abs],
                            },
                        ),
                        FeatureDefinition(
                            id="housing_bored",
                            name="Central Bearing Bore Subtraction",
                            type="boolean_subtract",
                            inputs={"target": "housing_union", "cutters": ["bore_cyl_y"]},
                        ),
                    ]
                )
            cur = "housing_bored"
            if bh.mounting_hole_diameter and bh.mounting_hole_centers:
                mdia = round(float(bh.mounting_hole_diameter) * scale, 6)
                mcenters = [[round(pt[0] * scale, 6), round(pt[1] * scale, 6), 0.0] for pt in bh.mounting_hole_centers]
                params["mounting_hole_diameter"] = mdia
                feats.append(
                    FeatureDefinition(
                        id="mounting_holes",
                        name=f"Base Mounting Holes ({len(mcenters)}x D={mdia:g} mm)",
                        type="hole_pattern",
                        inputs={"body": cur},
                        parameters={
                            "layout": "explicit_centers",
                            "diameter": {"parameter_ref": "mounting_hole_diameter"},
                            "centers": mcenters,
                            "through_all": True,
                        },
                    )
                )
                cur = "mounting_holes"
            if bh.fillet_radius and bh.fillet_radius > 0:
                fr = round(float(bh.fillet_radius) * scale, 6)
                params["fillet_radius"] = fr
                feats.append(
                    FeatureDefinition(
                        id="housing_fillet",
                        name="Housing Fillet",
                        type="fillet",
                        inputs={"body": cur},
                        parameters={"radius": {"parameter_ref": "fillet_radius"}, "edge_selector": "all_top_edges"},
                    )
                )
                cur = "housing_fillet"
            output_bodies = [cur]

        elif ctype == "fastener_assembly":
            asm = compact.assembly
            if asm is None:
                return _incomplete_spec(compact, ["bolt", "nut", "washer_outer_diameter"], meta)
            b_af = round(float(asm.bolt["across_flats"]) * scale, 6)
            b_hh = round(float(asm.bolt["head_height"]) * scale, 6)
            b_sd = round(float(asm.bolt["shaft_diameter"]) * scale, 6)
            b_sl = round(float(asm.bolt["length_below_head"]) * scale, 6)
            n_af = round(float(asm.nut["across_flats"]) * scale, 6)
            n_thk = round(float(asm.nut["thickness"]) * scale, 6)
            n_bore = round(float(asm.nut["bore_diameter"]) * scale, 6)
            w_od = round(float(asm.washer_outer_diameter) * scale, 6)
            w_id = round(float(asm.washer_inner_diameter) * scale, 6)
            w_thk = round(float(asm.washer_thickness) * scale, 6)

            if n_thk + 2.0 * w_thk >= b_sl:
                return _invalid_spec(compact, ["Bolt shaft length below head must exceed nut thickness + two washer thicknesses."], meta)

            nut_z = 2.0
            washer_nut_z = nut_z + n_thk
            washer_head_z = b_sl - w_thk
            params.update(
                {
                    "bolt_across_flats": b_af,
                    "bolt_head_height": b_hh,
                    "bolt_shaft_diameter": b_sd,
                    "bolt_length_below_head": b_sl,
                    "nut_across_flats": n_af,
                    "nut_thickness": n_thk,
                    "nut_bore_diameter": n_bore,
                    "washer_outer_diameter": w_od,
                    "washer_inner_diameter": w_id,
                    "washer_thickness": w_thk,
                }
            )
            feats.extend(
                [
                    # Component 1: Bolt (separate output body)
                    FeatureDefinition(
                        id="asm_bolt_head_prof",
                        name="Bolt Head Profile",
                        type="polygon_profile",
                        parameters={"center": [0.0, 0.0, b_sl], "side_count": 6, "across_flats": {"parameter_ref": "bolt_across_flats"}},
                    ),
                    FeatureDefinition(
                        id="asm_bolt_head",
                        name="Bolt Head",
                        type="extrude",
                        inputs={"profile": "asm_bolt_head_prof"},
                        parameters={"distance": {"parameter_ref": "bolt_head_height"}, "direction": [0, 0, 1]},
                    ),
                    FeatureDefinition(
                        id="asm_bolt_shaft",
                        name="Bolt Shaft",
                        type="cylinder_solid",
                        parameters={"origin": [0.0, 0.0, 0.0], "diameter": {"parameter_ref": "bolt_shaft_diameter"}, "height": {"parameter_ref": "bolt_length_below_head"}},
                    ),
                    FeatureDefinition(
                        id="asm_bolt",
                        name="Assembly Bolt (Hex)",
                        type="boolean_union",
                        inputs={"target": "asm_bolt_head", "tools": ["asm_bolt_shaft"]},
                    ),
                    # Component 2: Washer below bolt head
                    FeatureDefinition(
                        id="asm_w1_prof",
                        name="Head Washer Profile",
                        type="circle_profile",
                        parameters={"center": [0.0, 0.0, 0.0], "diameter": {"parameter_ref": "washer_outer_diameter"}},
                    ),
                    FeatureDefinition(
                        id="asm_w1_ext",
                        name="Head Washer Solid",
                        type="extrude",
                        inputs={"profile": "asm_w1_prof"},
                        parameters={"distance": {"parameter_ref": "washer_thickness"}, "direction": [0, 0, 1]},
                    ),
                    FeatureDefinition(
                        id="asm_w1_bore",
                        name="Head Washer Bore",
                        type="cylinder_solid",
                        parameters={"origin": [0.0, 0.0, 0.0], "diameter": {"parameter_ref": "washer_inner_diameter"}, "height": {"parameter_ref": "washer_thickness"}},
                    ),
                    FeatureDefinition(
                        id="asm_w1_cut",
                        name="Head Washer Cut",
                        type="boolean_subtract",
                        inputs={"target": "asm_w1_ext", "cutters": ["asm_w1_bore"]},
                    ),
                    FeatureDefinition(
                        id="asm_washer_head",
                        name="Under-Head Washer Placement",
                        type="transform",
                        inputs={"body": "asm_w1_cut"},
                        parameters={"translation": [0.0, 0.0, washer_head_z], "component_id": "washer_head"},
                    ),
                    # Component 3: Washer near shaft end immediately before nut
                    FeatureDefinition(
                        id="asm_w2_prof",
                        name="Nut Washer Profile",
                        type="circle_profile",
                        parameters={"center": [0.0, 0.0, 0.0], "diameter": {"parameter_ref": "washer_outer_diameter"}},
                    ),
                    FeatureDefinition(
                        id="asm_w2_ext",
                        name="Nut Washer Solid",
                        type="extrude",
                        inputs={"profile": "asm_w2_prof"},
                        parameters={"distance": {"parameter_ref": "washer_thickness"}, "direction": [0, 0, 1]},
                    ),
                    FeatureDefinition(
                        id="asm_w2_bore",
                        name="Nut Washer Bore",
                        type="cylinder_solid",
                        parameters={"origin": [0.0, 0.0, 0.0], "diameter": {"parameter_ref": "washer_inner_diameter"}, "height": {"parameter_ref": "washer_thickness"}},
                    ),
                    FeatureDefinition(
                        id="asm_w2_cut",
                        name="Nut Washer Cut",
                        type="boolean_subtract",
                        inputs={"target": "asm_w2_ext", "cutters": ["asm_w2_bore"]},
                    ),
                    FeatureDefinition(
                        id="asm_washer_nut",
                        name="Pre-Nut Washer Placement",
                        type="transform",
                        inputs={"body": "asm_w2_cut"},
                        parameters={"translation": [0.0, 0.0, washer_nut_z], "component_id": "washer_nut"},
                    ),
                    # Component 4: Nut near shaft end
                    FeatureDefinition(
                        id="asm_nut_prof",
                        name="Nut Hex Profile",
                        type="polygon_profile",
                        parameters={"center": [0.0, 0.0, 0.0], "side_count": 6, "across_flats": {"parameter_ref": "nut_across_flats"}},
                    ),
                    FeatureDefinition(
                        id="asm_nut_ext",
                        name="Nut Extrusion",
                        type="extrude",
                        inputs={"profile": "asm_nut_prof"},
                        parameters={"distance": {"parameter_ref": "nut_thickness"}, "direction": [0, 0, 1]},
                    ),
                    FeatureDefinition(
                        id="asm_nut_bore",
                        name="Nut Bore Cutter",
                        type="cylinder_solid",
                        parameters={"origin": [0.0, 0.0, 0.0], "diameter": {"parameter_ref": "nut_bore_diameter"}, "height": {"parameter_ref": "nut_thickness"}},
                    ),
                    FeatureDefinition(
                        id="asm_nut_cut",
                        name="Nut Bore Cut",
                        type="boolean_subtract",
                        inputs={"target": "asm_nut_ext", "cutters": ["asm_nut_bore"]},
                    ),
                    FeatureDefinition(
                        id="asm_nut",
                        name="Assembly Hex Nut Placement",
                        type="transform",
                        inputs={"body": "asm_nut_cut"},
                        parameters={"translation": [0.0, 0.0, nut_z], "component_id": "nut"},
                    ),
                ]
            )
            output_bodies = ["asm_bolt", "asm_washer_head", "asm_washer_nut", "asm_nut"]
            meta["assembly_components"] = [
                {"body_id": "asm_bolt", "component_type": "hex_bolt", "z_range_mm": [0.0, b_sl + b_hh]},
                {"body_id": "asm_washer_head", "component_type": "flat_washer", "z_range_mm": [washer_head_z, washer_head_z + w_thk]},
                {"body_id": "asm_washer_nut", "component_type": "flat_washer", "z_range_mm": [washer_nut_z, washer_nut_z + w_thk]},
                {"body_id": "asm_nut", "component_type": "hex_nut", "z_range_mm": [nut_z, nut_z + n_thk]},
            ]
            warnings.append("Simplified nominal fastener assembly; components are aligned coaxially as 4 independent solids and do not represent threaded tolerance fit.")
    except ValueError as exc:
        return _invalid_spec(compact, [str(exc)], meta)

    spec = FeatureDesignSpecification(
        status="ready",
        name=compact.name,
        units="mm",
        material=compact.material or "unspecified",
        parameters=params,
        features=feats,
        output_bodies=output_bodies,
        missing_parameters=missing,
        clarification_questions=questions,
        validation_errors=[],
        warnings=warnings,
    )
    val = validate_feature_specification(spec)
    if not val.valid or val.normalized_spec is None:
        return (
            FeatureDesignSpecification(
                status="invalid",
                name=compact.name,
                units="mm",
                material=compact.material or "unspecified",
                parameters=params,
                features=feats,
                output_bodies=output_bodies,
                validation_errors=val.errors,
                warnings=list(dict.fromkeys(warnings + val.warnings)),
            ),
            meta,
        )

    return val.normalized_spec, meta


def _incomplete_spec(
    compact: CompactMechanicalSpecification,
    missing: list[str],
    meta: dict[str, Any],
) -> tuple[FeatureDesignSpecification, dict[str, Any]]:
    dedup = list(dict.fromkeys(missing))
    qs = [f"Please provide {m.replace('_', ' ')} (mm)." for m in dedup]
    return (
        FeatureDesignSpecification(
            status="needs_clarification",
            name=compact.name,
            units="mm",
            material=compact.material or "unspecified",
            missing_parameters=dedup,
            clarification_questions=qs,
            warnings=list(compact.warnings),
        ),
        meta,
    )


def _invalid_spec(
    compact: CompactMechanicalSpecification,
    errors: list[str],
    meta: dict[str, Any],
) -> tuple[FeatureDesignSpecification, dict[str, Any]]:
    return (
        FeatureDesignSpecification(
            status="invalid",
            name=compact.name,
            units="mm",
            material=compact.material or "unspecified",
            validation_errors=list(dict.fromkeys(errors)),
            warnings=list(compact.warnings),
        ),
        meta,
    )
