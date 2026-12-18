"""Deterministic compiler turning CompactEnclosureSpecification into a multi-body FeatureDesignSpecification."""

from __future__ import annotations

import math
from typing import Any

from app.ai.unit_normalizer import UNIT_TO_MM_FACTOR
from app.engineering.feature_validator import validate_feature_specification
from app.schemas.enclosure_spec import CompactEnclosureSpecification
from app.schemas.features import FeatureDefinition, FeatureDesignSpecification


def _incomplete(
    compact: CompactEnclosureSpecification,
    missing: list[str],
    questions: list[str],
    params: dict[str, float],
    meta: dict[str, Any],
) -> tuple[FeatureDesignSpecification, dict[str, Any]]:
    return (
        FeatureDesignSpecification(
            status="needs_clarification",
            name=compact.name,
            units="mm",
            material=compact.material or "unspecified",
            parameters=params,
            missing_parameters=list(dict.fromkeys(missing)),
            clarification_questions=list(dict.fromkeys(questions)),
            warnings=list(dict.fromkeys(compact.warnings)),
        ),
        meta,
    )


def _invalid(
    compact: CompactEnclosureSpecification,
    errors: list[str],
    params: dict[str, float],
    meta: dict[str, Any],
) -> tuple[FeatureDesignSpecification, dict[str, Any]]:
    clean_errs = list(dict.fromkeys(errors))
    return (
        FeatureDesignSpecification(
            status="invalid",
            name=compact.name,
            units="mm",
            material=compact.material or "unspecified",
            parameters=params,
            validation_errors=clean_errs,
            clarification_questions=clean_errs,
            warnings=list(dict.fromkeys(compact.warnings)),
        ),
        meta,
    )


def compile_enclosure_specification(
    compact: CompactEnclosureSpecification,
) -> tuple[FeatureDesignSpecification, dict[str, Any]]:
    """Compile a validated CompactEnclosureSpecification into a multi-body schema_version=2.0 FeatureGraph."""
    meta: dict[str, Any] = {
        "component_type": compact.component_type,
        "enclosure_assembly": True,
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
    params: dict[str, float] = {}
    missing: list[str] = list(compact.missing_parameters)
    questions: list[str] = list(compact.clarification_questions)
    errors: list[str] = list(compact.validation_errors)
    warnings: list[str] = list(compact.warnings)

    cab = compact.cabinet
    if cab is None:
        return _incomplete(
            compact,
            ["cabinet_width", "cabinet_depth", "cabinet_height", "wall_thickness"],
            ["Please specify enclosure cabinet width, depth, height, and wall thickness (mm)."],
            params,
            meta,
        )

    cw = round(cab.width * scale, 6)
    cd = round(cab.depth * scale, 6)
    ch = round(cab.height * scale, 6)
    wt = round(cab.wall_thickness * scale, 6)
    ox = round(float(cab.origin[0]) * scale, 6) if len(cab.origin) >= 1 else 0.0
    oy = round(float(cab.origin[1]) * scale, 6) if len(cab.origin) >= 2 else 0.0
    oz = round(float(cab.origin[2]) * scale, 6) if len(cab.origin) >= 3 else 0.0

    params.update(
        {
            "cabinet_width": cw,
            "cabinet_depth": cd,
            "cabinet_height": ch,
            "wall_thickness": wt,
        }
    )

    # Validate cabinet wall cavity (Strict rule: 2*wt < min(W, D, H))
    if 2.0 * wt >= min(cw, cd, ch):
        errors.append(
            f"Wall thickness ({wt:g} mm) leaves non-positive internal cavity: "
            f"2 * wall_thickness ({2.0 * wt:g} mm) must be < min({cw:g}, {cd:g}, {ch:g})."
        )

    # Door checks
    door = compact.door
    has_door = bool(door is not None and door.enabled)
    dw = dh = dt = dx = dy = dz = 0.0
    if has_door:
        assert door is not None
        if door.width is None:
            missing.append("door_width")
        if door.height is None:
            missing.append("door_height")
        if door.thickness is None:
            missing.append("door_thickness")
        if any(k in missing for k in ("door_width", "door_height", "door_thickness")):
            questions.append("Please specify front door width, height, and thickness (mm).")
        else:
            assert door.width is not None and door.height is not None and door.thickness is not None
            dw = round(door.width * scale, 6)
            dh = round(door.height * scale, 6)
            dt = round(door.thickness * scale, 6)
            params.update({"door_width": dw, "door_height": dh, "door_thickness": dt})
            if door.origin is not None and len(door.origin) >= 3:
                dx = round(float(door.origin[0]) * scale, 6)
                dy = round(float(door.origin[1]) * scale, 6)
                dz = round(float(door.origin[2]) * scale, 6)
            else:
                # Default inset closed-door centering inside front opening, outer face at Y=oy
                dx = round(ox + (cw - dw) / 2.0, 6)
                dy = oy
                dz = round(oz + (ch - dh) / 2.0, 6)

            if cab.open_face != "front_y":
                errors.append("An electrical enclosure with a front door requires an open front (-Y) cabinet opening.")
            opening_w = cw - 2.0 * wt
            opening_h = ch - 2.0 * wt
            if dw > opening_w + 1e-6 or dh > opening_h + 1e-6:
                errors.append(
                    f"Door dimensions ({dw:g} x {dh:g} mm) exceed front cabinet opening ({opening_w:g} x {opening_h:g} mm)."
                )
            if dt >= cd - wt - 1e-6:
                errors.append(
                    f"Door thickness ({dt:g} mm) collides with cabinet interior/back wall (available depth={cd - wt:g} mm)."
                )
            if dx < ox + wt - 1e-6 or dx + dw > ox + cw - wt + 1e-6 or dz < oz + wt - 1e-6 or dz + dh > oz + ch - wt + 1e-6:
                errors.append(
                    f"Door origin/extents X=[{dx:g}, {dx + dw:g}], Z=[{dz:g}, {dz + dh:g}] protrude outside front opening."
                )

    # Lock-hole checks
    lh = compact.lock_hole
    has_lock = bool(lh is not None and lh.enabled)
    lock_d = lock_x = lock_z = 0.0
    if has_lock:
        assert lh is not None
        if not has_door:
            errors.append("A lock hole was requested on the door, but door specifications are disabled.")
        if lh.diameter is None:
            missing.append("lock_hole_diameter")
            questions.append("What is the circular lock-hole diameter (mm)?")
        if lh.center_xz is None or len(lh.center_xz) < 2:
            missing.append("lock_hole_center")
            questions.append("What is the lock-hole center coordinate (X, Z) in mm?")
        if lh.diameter is not None and lh.center_xz is not None and len(lh.center_xz) >= 2 and has_door and "door_width" not in missing:
            lock_d = round(lh.diameter * scale, 6)
            lock_x = round(float(lh.center_xz[0]) * scale, 6)
            lock_z = round(float(lh.center_xz[1]) * scale, 6)
            lock_r = lock_d / 2.0
            params.update({"lock_hole_diameter": lock_d, "lock_hole_x": lock_x, "lock_hole_z": lock_z})
            if lh.direction != "y":
                errors.append(f"Front door lock hole must cut along the Y axis (got direction='{lh.direction}').")
            if (
                lock_x - lock_r < dx + 1e-6
                or lock_x + lock_r > dx + dw - 1e-6
                or lock_z - lock_r < dz + 1e-6
                or lock_z + lock_r > dz + dh - 1e-6
            ):
                errors.append(
                    f"Lock hole D={lock_d:g} mm at ({lock_x:g}, {lock_z:g}) falls outside door bounds X=[{dx:g}, {dx + dw:g}], Z=[{dz:g}, {dz + dh:g}]."
                )

    # Hinge checks
    hg = compact.hinges
    has_hinges = bool(hg is not None and (hg.enabled or hg.count > 0))
    hinge_z_centers: list[float] = []
    barrel_d = barrel_l = leaf_t = cab_leaf_depth = door_leaf_reach = 0.0
    if has_hinges:
        assert hg is not None
        if hg.count < 1:
            missing.append("hinge_count")
            questions.append("How many external hinges are required?")
        if hg.barrel_diameter is None:
            missing.append("hinge_barrel_diameter")
        if hg.barrel_length is None:
            missing.append("hinge_barrel_length")
        if not hg.z_centers:
            missing.append("hinge_z_positions")
        elif hg.count > 0 and len(hg.z_centers) != hg.count:
            errors.append(f"Specified {hg.count} hinges but provided {len(hg.z_centers)} vertical center positions.")
        if any(k in missing for k in ("hinge_barrel_diameter", "hinge_barrel_length", "hinge_z_positions")):
            questions.append("Please specify hinge barrel diameter, barrel length, and vertical center positions (Z in mm).")

        if (
            hg.count >= 1
            and hg.barrel_diameter is not None
            and hg.barrel_length is not None
            and len(hg.z_centers) == hg.count
        ):
            barrel_d = round(hg.barrel_diameter * scale, 6)
            barrel_l = round(hg.barrel_length * scale, 6)
            hinge_z_centers = [round(float(z) * scale, 6) for z in hg.z_centers]
            params.update({"hinge_barrel_diameter": barrel_d, "hinge_barrel_length": barrel_l})

            sorted_z = sorted(hinge_z_centers)
            half_bl = barrel_l / 2.0
            span_min = dz if has_door and "door_height" not in missing else oz
            span_max = (dz + dh) if has_door and "door_height" not in missing else (oz + ch)
            for idx_z, zc in enumerate(sorted_z):
                if zc - half_bl < oz - 1e-6 or zc + half_bl > oz + ch + 1e-6:
                    errors.append(f"Hinge barrel at Z={zc:g} mm (L={barrel_l:g} mm) extends outside cabinet height [{oz:g}, {oz + ch:g}].")
                elif has_door and "door_height" not in missing and (zc - half_bl < span_min - 1e-6 or zc + half_bl > span_max + 1e-6):
                    warnings.append(f"Hinge barrel at Z={zc:g} mm extends slightly past door vertical span [{span_min:g}, {span_max:g}].")
                if idx_z > 0 and (sorted_z[idx_z] - sorted_z[idx_z - 1]) <= barrel_l + 1e-3:
                    errors.append(
                        f"Hinge barrels centered at Z={sorted_z[idx_z - 1]:g} and Z={sorted_z[idx_z]:g} mm overlap (length={barrel_l:g} mm)."
                    )

            leaf_t = round((hg.leaf_thickness * scale) if hg.leaf_thickness is not None else min(wt, max(1.0, barrel_d * 0.25)), 6)
            cab_leaf_depth = round((hg.leaf_width * scale) if hg.leaf_width is not None else max(12.0, barrel_d * 1.5), 6)
            door_leaf_reach = round((hg.leaf_width * scale) if hg.leaf_width is not None else max(12.0, barrel_d * 1.5), 6)

            if hg.representation == "simplified_barrel_with_leaves":
                warnings.append(
                    f"Simplified static hinges ({hg.count}x cylindrical barrels Ø{barrel_d:g}x{barrel_l:g} mm with "
                    f"{leaf_t:g} mm mounting leaves on {hg.side} side): non-articulating static geometry only."
                )
            else:
                warnings.append(
                    f"Simplified barrel-only hinges ({hg.count}x cylinders Ø{barrel_d:g}x{barrel_l:g} mm on {hg.side} side): "
                    "non-articulating simplified representation."
                )

    if errors:
        return _invalid(compact, errors, params, meta)
    if missing:
        return _incomplete(compact, missing, questions, params, meta)

    # Build deterministic FeatureGraph
    feats: list[FeatureDefinition] = [
        FeatureDefinition(
            id="enclosure_cabinet",
            name=f"Open-Front Cabinet ({cw:g}x{cd:g}x{ch:g}, wall {wt:g} mm)",
            type="hollow_box",
            parameters={
                "origin": [ox, oy, oz],
                "length": {"parameter_ref": "cabinet_width"},
                "width": {"parameter_ref": "cabinet_depth"},
                "height": {"parameter_ref": "cabinet_height"},
                "wall_thickness": {"parameter_ref": "wall_thickness"},
                "open_face": cab.open_face,
                "open_top": cab.open_face == "top",
            },
        )
    ]
    output_bodies: list[str] = ["enclosure_cabinet"]

    if has_door:
        feats.append(
            FeatureDefinition(
                id="enclosure_door_blank",
                name=f"Inset Front Door ({dw:g}x{dh:g}x{dt:g} mm)",
                type="box_solid",
                parameters={
                    "origin": [dx, dy, dz],
                    "length": {"parameter_ref": "door_width"},
                    "width": {"parameter_ref": "door_thickness"},
                    "height": {"parameter_ref": "door_height"},
                },
            )
        )
        if has_lock:
            feats.append(
                FeatureDefinition(
                    id="enclosure_door",
                    name=f"Door Lock Hole (D={lock_d:g} mm along Y)",
                    type="hole",
                    inputs={"body": "enclosure_door_blank"},
                    parameters={
                        "center": [lock_x, dy, lock_z],
                        "diameter": {"parameter_ref": "lock_hole_diameter"},
                        "direction": "y",
                        "through_all": True,
                    },
                )
            )
            output_bodies.append("enclosure_door")
        else:
            output_bodies.append("enclosure_door_blank")

    if has_hinges:
        assert hg is not None
        barrel_r = barrel_d / 2.0
        bx = ox if hg.side == "left" else (ox + cw)
        by = round(oy - barrel_r, 6)

        for idx, zc in enumerate(hinge_z_centers, start=1):
            z0 = round(zc - barrel_l / 2.0, 6)
            barrel_id = f"hinge_{idx}_barrel"
            feats.append(
                FeatureDefinition(
                    id=barrel_id,
                    name=f"Hinge {idx} Barrel (D={barrel_d:g}, Z={zc:g})",
                    type="cylinder_solid",
                    parameters={
                        "center": [bx, by, z0],
                        "diameter": {"parameter_ref": "hinge_barrel_diameter"},
                        "height": {"parameter_ref": "hinge_barrel_length"},
                    },
                )
            )

            if hg.representation == "simplified_barrel_with_leaves":
                cab_leaf_id = f"hinge_{idx}_cabinet_leaf"
                door_leaf_id = f"hinge_{idx}_door_leaf"
                hinge_id = f"hinge_{idx}"

                cab_leaf_x0 = round(ox - leaf_t, 6) if hg.side == "left" else round(ox + cw, 6)
                cab_leaf_y0 = by

                # Door leaf runs wholly in Y <= oy to avoid interfering with cabinet or door solids,
                # spanning from barrel center onto door outer face [dx..dx+door_leaf_reach] (or right equivalent).
                if hg.side == "left":
                    d_leaf_x0 = ox
                    d_leaf_len = round((dx - ox) + min(door_leaf_reach, dw * 0.25), 6) if has_door else barrel_d
                else:
                    d_leaf_end = ox + cw
                    d_leaf_start = round((dx + dw) - min(door_leaf_reach, dw * 0.25), 6) if has_door else (ox + cw - barrel_d)
                    d_leaf_x0 = d_leaf_start
                    d_leaf_len = round(d_leaf_end - d_leaf_start, 6)

                feats.extend(
                    [
                        FeatureDefinition(
                            id=cab_leaf_id,
                            name=f"Hinge {idx} Cabinet Leaf",
                            type="box_solid",
                            parameters={
                                "origin": [cab_leaf_x0, cab_leaf_y0, z0],
                                "length": leaf_t,
                                "width": round(barrel_r + cab_leaf_depth, 6),
                                "height": {"parameter_ref": "hinge_barrel_length"},
                            },
                        ),
                        FeatureDefinition(
                            id=door_leaf_id,
                            name=f"Hinge {idx} Door Leaf",
                            type="box_solid",
                            parameters={
                                "origin": [d_leaf_x0, round(oy - leaf_t, 6), z0],
                                "length": d_leaf_len,
                                "width": leaf_t,
                                "height": {"parameter_ref": "hinge_barrel_length"},
                            },
                        ),
                        FeatureDefinition(
                            id=hinge_id,
                            name=f"Simplified Hinge {idx} ({hg.side.title()})",
                            type="boolean_union",
                            inputs={"target": barrel_id, "tools": [cab_leaf_id, door_leaf_id]},
                        ),
                    ]
                )
                output_bodies.append(hinge_id)
            else:
                output_bodies.append(barrel_id)

    spec = FeatureDesignSpecification(
        name=compact.name,
        units="mm",
        material=compact.material or "unspecified",
        parameters=params,
        features=feats,
        output_bodies=output_bodies,
        warnings=list(dict.fromkeys(warnings)),
    )
    val = validate_feature_specification(spec)
    meta["enclosure_summary"] = {
        "cabinet_width_mm": cw,
        "cabinet_depth_mm": cd,
        "cabinet_height_mm": ch,
        "wall_thickness_mm": wt,
        "open_face": cab.open_face,
        "door_width_mm": dw if has_door else None,
        "door_height_mm": dh if has_door else None,
        "door_thickness_mm": dt if has_door else None,
        "hinge_count": hg.count if has_hinges and hg is not None else 0,
        "hinge_representation": hg.representation if has_hinges and hg is not None else None,
        "lock_hole_diameter_mm": lock_d if has_lock else None,
        "output_body_count": len(output_bodies),
        "output_bodies": output_bodies,
    }
    if not val.valid or val.normalized_spec is None:
        return _invalid(compact, val.errors, params, meta)
    return val.normalized_spec, meta
