"""Deterministic compiler turning CompactPanelSpecification into validated FeatureDesignSpecification."""

from __future__ import annotations

from app.ai.unit_normalizer import UNIT_TO_MM_FACTOR
from app.engineering.feature_validator import DEFAULT_LIMITS, validate_feature_specification
from app.schemas.compact_spec import CompactPanelSpecification
from app.schemas.features import FeatureDefinition, FeatureDesignSpecification


def compile_compact_panel(compact: CompactPanelSpecification) -> FeatureDesignSpecification:
    """Compile arbitrary valid compact panel specs dynamically into reusable FeatureGraphs."""
    if compact.status in ("needs_clarification", "invalid", "unsupported"):
        return FeatureDesignSpecification(
            status=compact.status,
            name=compact.name,
            units="mm",
            material=compact.material or "unspecified",
            missing_parameters=list(compact.missing_parameters),
            clarification_questions=list(compact.clarification_questions),
            validation_errors=list(compact.validation_errors),
        )

    if compact.base is None:
        return FeatureDesignSpecification(
            status="needs_clarification",
            name=compact.name,
            units="mm",
            material=compact.material or "unspecified",
            missing_parameters=["width", "height", "thickness"],
            clarification_questions=["Please specify panel width, height, and thickness (mm)."],
        )

    scale = UNIT_TO_MM_FACTOR.get(compact.units.lower(), 1.0)
    pw = round(compact.base.width * scale, 6)
    ph = round(compact.base.height * scale, 6)
    pt = round(compact.base.thickness * scale, 6)

    params: dict[str, float] = {"width": pw, "height": ph, "thickness": pt}
    feats: list[FeatureDefinition] = [
        FeatureDefinition(
            id="panel_profile",
            name="Base Panel Profile",
            type="rectangle_profile",
            parameters={"origin": [0.0, 0.0], "length": {"parameter_ref": "width"}, "width": {"parameter_ref": "height"}},
        ),
        FeatureDefinition(
            id="panel_base",
            name="Base Panel Solid",
            type="extrude",
            inputs={"profile": "panel_profile"},
            parameters={"distance": {"parameter_ref": "thickness"}, "direction": [0, 0, 1]},
        ),
    ]
    cur_body = "panel_base"
    compile_errors: list[str] = []

    for idx, c in enumerate(compact.cutouts, start=1):
        ox = round(float(c.origin[0]) * scale, 6) if len(c.origin) >= 1 else 0.0
        oy = round(float(c.origin[1]) * scale, 6) if len(c.origin) >= 2 else 0.0
        cw = round(c.width * scale, 6)
        ch = round(c.height * scale, 6)
        fid = "display_cutout" if idx == 1 else f"cutout_{idx}"
        feats.append(
            FeatureDefinition(
                id=fid,
                name="Display Through-Cutout" if idx == 1 else f"Rectangular Cutout {idx}",
                type="rectangular_cutout",
                inputs={"body": cur_body},
                parameters={"origin": [ox, oy], "width": cw, "height": ch, "through_all": bool(c.through_all)},
            )
        )
        cur_body = fid

    for idx, hg in enumerate(compact.hole_groups, start=1):
        dia = round(hg.diameter * scale, 6)
        glabel = (hg.name or f"hole_group_{idx}").strip().lower().replace(" ", "_")
        if hg.layout == "four_corners":
            eo = round(float(hg.edge_offset or 0.0) * scale, 6)
            pname_d = f"{glabel}_diameter" if idx > 1 or len(compact.hole_groups) > 1 else "hole_diameter"
            pname_e = f"{glabel}_edge_offset" if idx > 1 or len(compact.hole_groups) > 1 else "edge_offset"
            params[pname_d] = dia
            params[pname_e] = eo
            feats.append(
                FeatureDefinition(
                    id=glabel,
                    name=f"Corner Mounting Holes ({dia:g} mm)",
                    type="hole_pattern",
                    inputs={"body": cur_body},
                    parameters={
                        "layout": "four_corners",
                        "diameter": {"parameter_ref": pname_d},
                        "edge_offset": {"parameter_ref": pname_e},
                        "through_all": bool(hg.through_all),
                    },
                )
            )
            cur_body = glabel
        else:
            centers_mm = [
                [round(float(pt_xy[0]) * scale, 6), round(float(pt_xy[1]) * scale, 6), 0.0]
                for pt_xy in hg.centers
                if len(pt_xy) >= 2
            ]
            if not centers_mm:
                compile_errors.append(f"Hole group '{glabel}' has no valid centers.")
                continue
            pname_d = f"{glabel}_diameter"
            params[pname_d] = dia
            feats.append(
                FeatureDefinition(
                    id=glabel,
                    name=f"Through-Holes ({len(centers_mm)}x D={dia:g} mm)",
                    type="hole_pattern",
                    inputs={"body": cur_body},
                    parameters={
                        "layout": "explicit_centers",
                        "diameter": {"parameter_ref": pname_d},
                        "centers": centers_mm,
                        "through_all": bool(hg.through_all),
                    },
                )
            )
            cur_body = glabel

    for idx, sp in enumerate(compact.slot_patterns, start=1):
        if sp.count < 1 or sp.count > DEFAULT_LIMITS.max_pattern_instances:
            compile_errors.append(
                f"Slot pattern {idx} count ({sp.count}) must be between 1 and {DEFAULT_LIMITS.max_pattern_instances}."
            )
            continue
        if sp.count > 1 and sp.spacing <= 0:
            compile_errors.append(
                f"Slot pattern {idx} spacing ({sp.spacing}) must be strictly positive when count > 1."
            )
            continue

        ox = round(float(sp.origin[0]) * scale, 6) if len(sp.origin) >= 1 else 0.0
        oy = round(float(sp.origin[1]) * scale, 6) if len(sp.origin) >= 2 else 0.0
        sw = round(sp.width * scale, 6)
        sh = round(sp.height * scale, 6)
        spacing_mm = round(sp.spacing * scale, 6)
        slot_kind = "rectangular" if sp.shape == "rectangle" else "rounded_end"

        seed_id = f"vent_slot_{idx}"
        feats.append(
            FeatureDefinition(
                id=seed_id,
                name="Ventilation Slot Seed",
                type="slot",
                inputs={"body": cur_body},
                parameters={
                    "origin": [ox, oy],
                    "length": sw,
                    "width": sh,
                    "axis": "x",
                    "slot_kind": slot_kind,
                    "through_all": bool(sp.through_all),
                },
            )
        )
        cur_body = seed_id
        if sp.count > 1:
            pat_id = f"vent_pattern_{idx}"
            dx = float(sp.direction[0]) if len(sp.direction) >= 1 else 0.0
            dy = float(sp.direction[1]) if len(sp.direction) >= 2 else 1.0
            feats.append(
                FeatureDefinition(
                    id=pat_id,
                    name=f"Ventilation Slot Linear Pattern ({sp.count}x)",
                    type="linear_pattern",
                    inputs={"body": cur_body, "seed_feature": seed_id},
                    parameters={
                        "direction": [dx, dy, 0.0],
                        "count": int(sp.count),
                        "spacing": spacing_mm,
                    },
                )
            )
            cur_body = pat_id

    spec = FeatureDesignSpecification(
        name=compact.name or "Parametric Control Panel",
        units="mm",
        material=compact.material or "unspecified",
        parameters=params,
        features=feats,
        output_bodies=[cur_body],
    )
    if compile_errors:
        spec.status = "invalid"
        spec.validation_errors = compile_errors
        spec.clarification_questions = compile_errors
        return spec

    val = validate_feature_specification(spec)
    if not val.valid or val.normalized_spec is None:
        spec.status = "invalid"
        spec.validation_errors = val.errors
        spec.clarification_questions = val.errors
        return spec
    return val.normalized_spec
