"""Contextual modification, feature addition, and dependency-safe removal for FeatureGraphs."""

from __future__ import annotations

import copy
import re
from typing import Any

from app.ai.unit_normalizer import UNIT_TO_MM_FACTOR as UNIT_FACTOR
from app.ai.material_normalizer import detect_material_in_text
from app.engineering.dependency_validator import validate_feature_dependencies
from app.engineering.feature_validator import validate_feature_specification
from app.schemas.features import FeatureDefinition, FeatureDesignSpecification

_REMOVE_RE = re.compile(r"\b(?:remove|delete)\s+(?:feature\s+)?([A-Za-z0-9_-]{2,64})\b", re.IGNORECASE)


class FeatureModificationService:
    """Safely updates named parameters, specific features, counts, offsets, or adds/removes features."""

    def modify(
        self,
        current_spec: FeatureDesignSpecification,
        instruction: str,
    ) -> tuple[FeatureDesignSpecification, list[str]]:
        text = (instruction or "").strip()
        if not text:
            raise ValueError("Modification instruction cannot be empty.")

        candidate = current_spec.model_copy(deep=True)
        lower = text.lower()
        changes_applied = False

        # 1. Dependency-checked feature removal (Section 59)
        m_rem = _REMOVE_RE.search(text)
        if m_rem:
            target_id = m_rem.group(1)
            by_id = {f.id: f for f in candidate.features}
            if target_id in by_id:
                dependents = [
                    f.id
                    for f in candidate.features
                    if f.id != target_id and target_id in f.referenced_feature_ids()
                ]
                if dependents:
                    candidate.status = "invalid"
                    errs = [
                        f"Cannot remove feature '{target_id}' because downstream feature(s) depend on it: {', '.join(dependents)}."
                    ]
                    candidate.validation_errors = errs
                    return candidate, errs
                candidate.features = [f for f in candidate.features if f.id != target_id]
                candidate.output_bodies = [b for b in candidate.output_bodies if b != target_id]
                changes_applied = True

        # 2. Named parameter updates: absolute, relative (+-/by X mm), and percentage (by X%)
        for pname, regex_noun in (
            ("thickness", r"(?:plate\s+)?thickness"),
            ("length", r"(?:plate\s+)?length"),
            ("width", r"(?:plate\s+)?width"),
            ("height", r"(?:box\s+|head\s+|enclosure\s+)?height"),
        ):
            m_rel = re.search(rf"\b(increase|decrease|reduce)\s+{regex_noun}\s+by\s+(-?\d+(?:\.\d+)?)\s*(%|percent|(?:mm|cm|m|in)\b)?", lower)
            if m_rel:
                verb = m_rel.group(1)
                amt = float(m_rel.group(2))
                unit = (m_rel.group(3) or "mm").lower()
                sign = 1.0 if verb == "increase" else -1.0
                cur_val = candidate.parameters.get(pname)
                if cur_val is None:
                    for f in candidate.features:
                        v = f.parameters.get("distance" if pname == "thickness" else pname)
                        if isinstance(v, (int, float)):
                            cur_val = float(v)
                            break
                if cur_val is not None:
                    if unit in ("%", "percent"):
                        new_val = float(cur_val) * (1.0 + sign * amt / 100.0)
                    else:
                        new_val = float(cur_val) + sign * amt * UNIT_FACTOR.get(unit, 1.0)
                    candidate.parameters[pname] = round(new_val, 6)
                    for f in candidate.features:
                        if f.type in ("slot", "rectangular_cutout"):
                            continue
                        tkey = "distance" if (pname == "thickness" and f.type == "extrude") else pname
                        raw_v = f.parameters.get(tkey)
                        if isinstance(raw_v, (int, float)):
                            f.parameters[tkey] = round(new_val, 6)
                        elif isinstance(raw_v, dict) and isinstance(raw_v.get("parameter_ref"), str):
                            candidate.parameters[raw_v["parameter_ref"]] = round(new_val, 6)
                    changes_applied = True

            m_abs = re.search(rf"\b{regex_noun}\s*(?:from\s+-?\d+(?:\.\d+)?\s*(?:mm|cm|m|in)?\s+)?(?:to|=)\s*(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\b", lower)
            if m_abs:
                val = float(m_abs.group(1)) * UNIT_FACTOR.get((m_abs.group(2) or "mm").lower(), 1.0)
                candidate.parameters[pname] = val
                for f in candidate.features:
                    if f.type in ("slot", "rectangular_cutout"):
                        continue
                    tkey = "distance" if (pname == "thickness" and f.type == "extrude") else pname
                    d_raw = f.parameters.get(tkey)
                    if isinstance(d_raw, (int, float)):
                        f.parameters[tkey] = val
                    elif isinstance(d_raw, dict) and isinstance(d_raw.get("parameter_ref"), str):
                        candidate.parameters[d_raw["parameter_ref"]] = val
                changes_applied = True

        # 2b. Enclosure cabinet parameter updates ("depth to 300 mm", "increase enclosure depth by 50 mm", "wall thickness to 3 mm")
        if "cabinet_depth" in candidate.parameters:
            for enc_key, enc_noun in (
                ("cabinet_depth", r"(?:enclosure\s+|cabinet\s+)?depth"),
                ("cabinet_width", r"(?:enclosure\s+|cabinet\s+)width"),
                ("cabinet_height", r"(?:enclosure\s+|cabinet\s+)height"),
                ("wall_thickness", r"(?:enclosure\s+|cabinet\s+)?wall\s+thickness"),
            ):
                m_erel = re.search(rf"\b(increase|decrease|reduce)\s+{enc_noun}\s+by\s+(-?\d+(?:\.\d+)?)\s*(%|percent|(?:mm|cm|m|in)\b)?", lower)
                if m_erel:
                    cur_v = candidate.parameters.get(enc_key)
                    if cur_v is not None:
                        sign = 1.0 if m_erel.group(1) == "increase" else -1.0
                        amt = float(m_erel.group(2))
                        unit = (m_erel.group(3) or "mm").lower()
                        new_v = float(cur_v) * (1.0 + sign * amt / 100.0) if unit in ("%", "percent") else float(cur_v) + sign * amt * UNIT_FACTOR.get(unit, 1.0)
                        candidate.parameters[enc_key] = round(new_v, 6)
                        changes_applied = True
                m_eabs = re.search(rf"\b{enc_noun}\s*(?:from\s+-?\d+(?:\.\d+)?\s*(?:mm|cm|m|in)?\s+)?(?:to|=)\s*(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\b", lower)
                if m_eabs:
                    val = float(m_eabs.group(1)) * UNIT_FACTOR.get((m_eabs.group(2) or "mm").lower(), 1.0)
                    candidate.parameters[enc_key] = round(val, 6)
                    changes_applied = True

        # Across-flats update
        m_af = re.search(r"across[- ]?flats(?:\s+dimension)?\s*(?:from\s+-?\d+(?:\.\d+)?\s*(?:mm|cm|m|in)?\s+)?(?:to|=)\s*(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?", lower)
        if m_af:
            val = float(m_af.group(1)) * UNIT_FACTOR.get((m_af.group(2) or "mm").lower(), 1.0)
            candidate.parameters["across_flats"] = val
            for f in candidate.features:
                if f.type == "polygon_profile":
                    af_raw = f.parameters.get("across_flats")
                    if isinstance(af_raw, (int, float)):
                        f.parameters["across_flats"] = val
                    elif isinstance(af_raw, dict) and isinstance(af_raw.get("parameter_ref"), str):
                        candidate.parameters[af_raw["parameter_ref"]] = val
            changes_applied = True

        # Nut thickness update ("nut thickness from 10 mm to 12 mm")
        m_nth = re.search(r"nut\s+thickness\s*(?:from\s+-?\d+(?:\.\d+)?\s*(?:mm|cm|m|in)?\s+)?(?:to|=)\s*(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?", lower)
        if m_nth:
            nval = float(m_nth.group(1)) * UNIT_FACTOR.get((m_nth.group(2) or "mm").lower(), 1.0)
            if "thickness" in candidate.parameters:
                candidate.parameters["thickness"] = nval
            for f in candidate.features:
                if f.type == "extrude" and f.id in ("nut_extrude", "body_001"):
                    if isinstance(f.parameters.get("distance"), (int, float)):
                        f.parameters["distance"] = nval
                elif f.type == "cylinder_solid" and f.id in ("nut_bore_cutter", "bore_001"):
                    if isinstance(f.parameters.get("height"), (int, float)):
                        f.parameters["height"] = nval
                elif f.type == "internal_thread":
                    tl = f.parameters.get("threaded_length")
                    if isinstance(tl, dict) and isinstance(tl.get("parameter_ref"), str):
                        candidate.parameters[tl["parameter_ref"]] = nval
                    elif isinstance(tl, (int, float)):
                        f.parameters["threaded_length"] = nval
            changes_applied = True

        # Bolt / shaft length update (to X mm OR increase/decrease by delta mm, shifting head cleanly)
        def _apply_shaft_length(new_len: float) -> None:
            old_len = candidate.parameters.get("length_below_head") or candidate.parameters.get("shaft_length")
            for k in ("length_below_head", "shaft_length"):
                if k in candidate.parameters:
                    candidate.parameters[k] = round(new_len, 6)
            for f in candidate.features:
                if f.id in ("shaft_body", "shaft_cyl"):
                    if isinstance(f.parameters.get("height"), (int, float)):
                        f.parameters["height"] = round(new_len, 6)
                elif f.id in ("hex_head_profile", "head_cyl") and f.type in ("polygon_profile", "cylinder_solid"):
                    pos_k = "center" if "center" in f.parameters else "origin"
                    vec = f.parameters.get(pos_k)
                    if isinstance(vec, list) and len(vec) >= 3 and isinstance(vec[2], (int, float)):
                        if old_len is not None and abs(float(vec[2]) - float(old_len)) < 1e-3:
                            vec[2] = round(new_len, 6)
                elif f.type == "cylinder_solid" and f.id == "shaft_body":
                    pass

        m_bl_abs = re.search(r"(?:bolt|shaft)\s+(?:length(?:\s+below\s+(?:the\s+)?head)?)\s*(?:from\s+-?\d+(?:\.\d+)?\s*(?:mm|cm|m|in)?\s+)?(?:to|=)\s*(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?", lower)
        m_bl_rel = re.search(r"\b(increase|decrease|reduce)\s+(?:the\s+)?(?:bolt|shaft)\s+(?:length(?:\s+below\s+(?:the\s+)?head)?)\s+by\s+(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?", lower)
        if m_bl_abs and ("threaded" not in m_bl_abs.group(0)):
            nl = float(m_bl_abs.group(1)) * UNIT_FACTOR.get((m_bl_abs.group(2) or "mm").lower(), 1.0)
            _apply_shaft_length(nl)
            changes_applied = True
        elif m_bl_rel:
            cur_sl = candidate.parameters.get("length_below_head") or candidate.parameters.get("shaft_length")
            if cur_sl is not None:
                sign = 1.0 if m_bl_rel.group(1) == "increase" else -1.0
                delta = sign * float(m_bl_rel.group(2)) * UNIT_FACTOR.get((m_bl_rel.group(3) or "mm").lower(), 1.0)
                _apply_shaft_length(float(cur_sl) + delta)
                changes_applied = True

        # Threaded length update
        m_tl = re.search(r"(?:threaded\s+length|thread\s+length)\s*(?:from\s+-?\d+(?:\.\d+)?\s*(?:mm|cm|m|in)?\s+)?(?:to|=)\s*(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?", lower)
        if m_tl:
            ntl = float(m_tl.group(1)) * UNIT_FACTOR.get((m_tl.group(2) or "mm").lower(), 1.0)
            if "threaded_length" in candidate.parameters:
                candidate.parameters["threaded_length"] = round(ntl, 6)
            for f in candidate.features:
                if f.type in ("external_thread", "internal_thread"):
                    raw_tl = f.parameters.get("threaded_length")
                    if isinstance(raw_tl, (int, float)):
                        f.parameters["threaded_length"] = round(ntl, 6)
                    elif isinstance(raw_tl, dict) and isinstance(raw_tl.get("parameter_ref"), str):
                        candidate.parameters[raw_tl["parameter_ref"]] = round(ntl, 6)
            changes_applied = True

        # Thread pitch update
        m_tp = re.search(r"(?:thread\s+)?pitch\s*(?:from\s+-?\d+(?:\.\d+)?\s*(?:mm|cm|m|in)?\s+)?(?:to|=)\s*(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?", lower)
        if m_tp:
            np = float(m_tp.group(1)) * UNIT_FACTOR.get((m_tp.group(2) or "mm").lower(), 1.0)
            if "pitch" in candidate.parameters:
                candidate.parameters["pitch"] = round(np, 6)
            for f in candidate.features:
                if f.type in ("external_thread", "internal_thread", "helix_path"):
                    f.parameters["pitch"] = round(np, 6)
            changes_applied = True

        # Thread handedness & detail level updates
        hand_matches = re.findall(r"\b(left[- ]hand(?:ed)?|right[- ]hand(?:ed)?)\b", lower)
        if hand_matches and any(f.type in ("external_thread", "internal_thread", "helix_path") for f in candidate.features):
            nhand = "left" if "left" in hand_matches[-1] else "right"
            for f in candidate.features:
                if f.type in ("external_thread", "internal_thread", "helix_path"):
                    f.parameters["handedness"] = nhand
            changes_applied = True

        det_matches = re.findall(r"\b(detailed|simplified)\b", lower)
        if det_matches and any(f.type in ("external_thread", "internal_thread") for f in candidate.features):
            ndet = "detailed" if "detailed" in det_matches[-1] else "simplified"
            for f in candidate.features:
                if f.type in ("external_thread", "internal_thread"):
                    f.parameters["detail_level"] = ndet
                    f.name = f"{'Internal' if f.type == 'internal_thread' else 'External'} Thread ({ndet})"
            changes_applied = True

        # Gear tooth count & module updates
        m_gt = re.search(r"(?:from\s+\d+\s+teeth\s+to\s+|tooth\s+count\s*(?:from\s+\d+\s+)?(?:to|=)\s*|teeth\s*(?:to|=)\s*)(\d+)\b", lower)
        if m_gt and any(f.type == "involute_gear_profile" for f in candidate.features):
            nz = int(m_gt.group(1))
            if "tooth_count" in candidate.parameters:
                candidate.parameters["tooth_count"] = float(nz)
            for f in candidate.features:
                if f.type == "involute_gear_profile":
                    f.parameters["tooth_count"] = nz
            changes_applied = True

        m_gm = re.search(r"(?:gear\s+)?module\s*(?:from\s+-?\d+(?:\.\d+)?\s*(?:mm|cm|m|in)?\s+)?(?:to|=)\s*(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?", lower)
        if m_gm and any(f.type == "involute_gear_profile" for f in candidate.features):
            nm = float(m_gm.group(1)) * UNIT_FACTOR.get((m_gm.group(2) or "mm").lower(), 1.0)
            if "module" in candidate.parameters:
                candidate.parameters["module"] = round(nm, 6)
            for f in candidate.features:
                if f.type == "involute_gear_profile":
                    raw_m = f.parameters.get("module")
                    if isinstance(raw_m, (int, float)):
                        f.parameters["module"] = round(nm, 6)
                    elif isinstance(raw_m, dict) and isinstance(raw_m.get("parameter_ref"), str):
                        candidate.parameters[raw_m["parameter_ref"]] = round(nm, 6)
            changes_applied = True

        # Bore diameter update (general)
        m_bore = re.search(r"\bbore(?:\s+diameter)?\s*(?:from\s+-?\d+(?:\.\d+)?\s*(?:mm|cm|m|in)?\s+)?(?:to|=)\s*(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?", lower)
        if m_bore:
            nb = float(m_bore.group(1)) * UNIT_FACTOR.get((m_bore.group(2) or "mm").lower(), 1.0)
            if "bore_diameter" in candidate.parameters:
                candidate.parameters["bore_diameter"] = round(nb, 6)
            for f in candidate.features:
                if f.type == "cylinder_solid" and "bore" in f.id:
                    raw_b = f.parameters.get("diameter")
                    if isinstance(raw_b, (int, float)):
                        f.parameters["diameter"] = round(nb, 6)
                    elif isinstance(raw_b, dict) and isinstance(raw_b.get("parameter_ref"), str):
                        candidate.parameters[raw_b["parameter_ref"]] = round(nb, 6)
                elif f.type == "hole" and "bore" in f.id:
                    f.parameters["diameter"] = round(nb, 6)
            changes_applied = True

        # Mounting / button / inner / bore hole diameter update (targeted by qualifier and/or 'from X mm')
        m_hd = re.search(
            r"(?:(?P<qual>button|mounting|corner|center|inner|bore)\s+)?holes?(?:\s+diameters?)?\s*"
            r"(?:from\s+(?P<oldv>-?\d+(?:\.\d+)?)\s*(?P<oldu>mm|cm|m|in)?\s+)?(?:to|=)\s*"
            r"(?P<newv>-?\d+(?:\.\d+)?)\s*(?P<newu>mm|cm|m|in)?\s*(?:diameters?)?",
            lower,
        )
        if m_hd:
            val = float(m_hd.group("newv")) * UNIT_FACTOR.get((m_hd.group("newu") or "mm").lower(), 1.0)
            old_val = (
                float(m_hd.group("oldv")) * UNIT_FACTOR.get((m_hd.group("oldu") or m_hd.group("newu") or "mm").lower(), 1.0)
                if m_hd.group("oldv") is not None
                else None
            )
            qual = (m_hd.group("qual") or "").lower()
            hole_feats = [f for f in candidate.features if f.type in ("hole", "hole_pattern")]
            matched_feats: list[FeatureDefinition] = []
            for f in hole_feats:
                d_raw = f.parameters.get("diameter")
                cur_d: float | None = None
                if isinstance(d_raw, (int, float)):
                    cur_d = float(d_raw)
                elif isinstance(d_raw, dict) and isinstance(d_raw.get("parameter_ref"), str):
                    pv = candidate.parameters.get(d_raw["parameter_ref"])
                    if isinstance(pv, (int, float)):
                        cur_d = float(pv)
                if old_val is not None and cur_d is not None and abs(cur_d - old_val) < 1e-4:
                    matched_feats.append(f)
                elif old_val is None and qual:
                    meta_text = f"{f.id} {f.name}".lower()
                    if qual in meta_text or (qual == "corner" and f.parameters.get("layout") == "four_corners"):
                        matched_feats.append(f)
            if not matched_feats and old_val is None and not qual:
                matched_feats = hole_feats
            elif not matched_feats and old_val is None and len(hole_feats) == 1:
                matched_feats = hole_feats

            for f in matched_feats:
                d_raw = f.parameters.get("diameter")
                if isinstance(d_raw, (int, float)):
                    f.parameters["diameter"] = val
                elif isinstance(d_raw, dict) and isinstance(d_raw.get("parameter_ref"), str):
                    candidate.parameters[d_raw["parameter_ref"]] = val
                changes_applied = True
            if not matched_feats:
                for pname in ("hole_diameter", "inner_diameter", "bore_diameter"):
                    if pname in candidate.parameters:
                        candidate.parameters[pname] = val
                        changes_applied = True

        # Relative move display/cutout ("move an opening upward by 17 mm", "move the display cutout 10 mm upward", etc.)
        m_move = re.search(
            r"move\s+(?:the\s+|an?\s+)?(?:display(?:\s+(?:opening|cutout))?|opening|cutout)\s+"
            r"(?:(\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*(upward|up|downward|down|right|left)|"
            r"(upward|up|downward|down|right|left)\s*(?:by\s+)?(\d+(?:\.\d+)?)\s*(mm|cm|m|in)?)",
            lower,
        )
        if m_move:
            raw_delta = m_move.group(1) or m_move.group(5)
            raw_unit = m_move.group(2) or m_move.group(6) or "mm"
            direction = m_move.group(3) or m_move.group(4)
            delta = float(raw_delta) * UNIT_FACTOR.get(raw_unit.lower(), 1.0)
            for f in candidate.features:
                if f.type == "rectangular_cutout" and isinstance(f.parameters.get("origin"), list):
                    orig = list(f.parameters["origin"])
                    if direction in ("upward", "up"):
                        orig[1] += delta
                    elif direction in ("downward", "down"):
                        orig[1] -= delta
                    elif direction == "right":
                        orig[0] += delta
                    elif direction == "left":
                        orig[0] -= delta
                    f.parameters["origin"] = orig
                    changes_applied = True

        # Pattern / ventilation slot count update ("from six to eight", "ventilation slots from seven to nine", or "count to 8")
        word_to_int = {"two": 2, "three": 3, "four": 4, "five": 5, "six": 6, "seven": 7, "eight": 8, "nine": 9, "ten": 10, "twelve": 12}
        m_cnt = re.search(r"(?:ventilation\s+slots?|slot\s+count|pattern\s+count|instance_count|count).*?\bto\s+(\d+|two|three|four|five|six|seven|eight|nine|ten|twelve)\b", lower)
        if m_cnt:
            raw_c = m_cnt.group(1)
            new_cnt = int(word_to_int[raw_c]) if raw_c in word_to_int else int(raw_c)
            if "slot_count" in candidate.parameters:
                candidate.parameters["slot_count"] = float(new_cnt)
            for f in candidate.features:
                if f.type in ("linear_pattern", "circular_pattern"):
                    k = "instance_count" if f.type == "circular_pattern" else "count"
                    raw_k = f.parameters.get(k)
                    if isinstance(raw_k, dict) and isinstance(raw_k.get("parameter_ref"), str):
                        candidate.parameters[raw_k["parameter_ref"]] = float(new_cnt)
                    else:
                        f.parameters[k] = new_cnt
                    if f.type == "linear_pattern" and f.name.startswith("Ventilation Slot Linear Pattern"):
                        f.name = f"Ventilation Slot Linear Pattern ({new_cnt}x)"
                    changes_applied = True
            # Also handle chained individual slot features when no pattern node exists
            slots = [f for f in candidate.features if f.type == "slot"]
            if slots and not any(f.type in ("linear_pattern", "rectangular_pattern") for f in candidate.features):
                if new_cnt > len(slots):
                    last_slot = slots[-1]
                    prev_origin = list(last_slot.parameters.get("origin", [90.0, 35.0]))
                    step_y = 12.0
                    if len(slots) >= 2 and isinstance(slots[-2].parameters.get("origin"), list):
                        step_y = max(1.0, prev_origin[1] - float(slots[-2].parameters["origin"][1]))
                    prev_id = candidate.output_bodies[-1] if candidate.output_bodies else last_slot.id
                    for idx in range(len(slots), new_cnt):
                        prev_origin = [prev_origin[0], prev_origin[1] + step_y]
                        new_sid = f"vent_slot_{idx + 1}"
                        new_params = copy.deepcopy(last_slot.parameters)
                        new_params["origin"] = list(prev_origin)
                        candidate.features.append(
                            FeatureDefinition(
                                id=new_sid,
                                name=f"Ventilation Slot {idx + 1}",
                                type="slot",
                                inputs={"body": prev_id},
                                parameters=new_params,
                            )
                        )
                        prev_id = new_sid
                    candidate.output_bodies = [prev_id]
                    changes_applied = True

        # Ventilation / pattern spacing update ("Change ventilation spacing from 15 mm to 18 mm")
        m_sp = re.search(
            r"(?:ventilation\s+|slot\s+|pattern\s+)?spacing\s*(?:from\s+-?\d+(?:\.\d+)?\s*(?:mm|cm|m|in)?\s+)?(?:to|=)\s*(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?",
            lower,
        )
        if m_sp:
            new_sp = float(m_sp.group(1)) * UNIT_FACTOR.get((m_sp.group(2) or "mm").lower(), 1.0)
            for f in candidate.features:
                if f.type == "linear_pattern":
                    raw_sp = f.parameters.get("spacing")
                    if isinstance(raw_sp, dict) and isinstance(raw_sp.get("parameter_ref"), str):
                        candidate.parameters[raw_sp["parameter_ref"]] = new_sp
                    else:
                        f.parameters["spacing"] = new_sp
                    changes_applied = True

        # Material change
        m_mat = re.search(r"\bmaterial\s+(?:from\s+\w+\s+)?to\s+(aluminium|aluminum|stainless\s+steel|mild\s+steel|steel|copper|brass|titanium|abs\s+plastic|abs)\b", lower)
        if m_mat:
            candidate.material = detect_material_in_text(m_mat.group(1)) or "unspecified"
            changes_applied = True

        # Explicit Add hole ("add a 10 mm hole at (30, 30)")
        m_add_hole = re.search(r"add\s+(?:a\s+)?(\d+(?:\.\d+)?)\s*(?:mm)?\s*(?:diameter\s*)?hole\s+at\s*\(\s*(-?\d+(?:\.\d+)?)\s*,\s*(-?\d+(?:\.\d+)?)\s*\)", lower)
        if m_add_hole and candidate.output_bodies:
            hd = float(m_add_hole.group(1))
            hx, hy = float(m_add_hole.group(2)), float(m_add_hole.group(3))
            base_body = candidate.output_bodies[-1]
            new_id = f"hole_{len(candidate.features) + 1:03d}"
            candidate.features.append(
                FeatureDefinition(
                    id=new_id,
                    name="Added Through-Hole",
                    type="hole",
                    inputs={"body": base_body},
                    parameters={"center": [hx, hy, 0.0], "diameter": hd, "through_all": True},
                )
            )
            candidate.output_bodies = [new_id]
            changes_applied = True

        if not changes_applied:
            candidate.status = "needs_clarification"
            candidate.clarification_questions = [
                f"Could not unambiguously map instruction '{text}' to an explicit feature or parameter change."
            ]
            return candidate, candidate.clarification_questions

        val = validate_feature_specification(candidate)
        if not val.valid or val.normalized_spec is None:
            candidate.status = "invalid"
            candidate.validation_errors = val.errors
            return candidate, val.errors

        return val.normalized_spec, []
