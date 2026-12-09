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

        # 2. Named parameter updates: thickness / length / width / height / across_flats / hole_diameter / wall_thickness / pattern counts
        # Plate thickness (and parameter_ref resolution)
        m_th = re.search(r"(?:plate\s+)?thickness\s*(?:to|=)\s*(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?", lower)
        if m_th:
            val = float(m_th.group(1)) * UNIT_FACTOR.get((m_th.group(2) or "mm").lower(), 1.0)
            candidate.parameters["thickness"] = val
            for f in candidate.features:
                if f.type == "extrude":
                    d_raw = f.parameters.get("distance")
                    if isinstance(d_raw, (int, float)):
                        f.parameters["distance"] = val
                    elif isinstance(d_raw, dict) and isinstance(d_raw.get("parameter_ref"), str):
                        candidate.parameters[d_raw["parameter_ref"]] = val
            changes_applied = True

        # Across-flats update
        m_af = re.search(r"across[- ]?flats(?:\s+dimension)?\s*(?:to|=)\s*(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?", lower)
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

        # Mounting holes / hole / inner bore diameter update
        m_hd = re.search(r"(?:mounting\s+|inner\s+|bore\s+)?holes?(?:\s+diameter)?\s*(?:to|=)\s*(-?\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*(?:diameter)?", lower)
        if m_hd:
            val = float(m_hd.group(1)) * UNIT_FACTOR.get((m_hd.group(2) or "mm").lower(), 1.0)
            for pname in ("hole_diameter", "inner_diameter", "bore_diameter"):
                if pname in candidate.parameters:
                    candidate.parameters[pname] = val
            for f in candidate.features:
                if f.type in ("hole", "hole_pattern"):
                    d_raw = f.parameters.get("diameter")
                    if isinstance(d_raw, (int, float)):
                        f.parameters["diameter"] = val
                    elif isinstance(d_raw, dict) and isinstance(d_raw.get("parameter_ref"), str):
                        candidate.parameters[d_raw["parameter_ref"]] = val
            changes_applied = True

        # Relative move display/cutout upward/downward/right/left
        m_move = re.search(r"move\s+(?:the\s+)?(?:display(?:\s+(?:opening|cutout))?|cutout)\s+(\d+(?:\.\d+)?)\s*(mm|cm|m|in)?\s*(upward|up|downward|down|right|left)", lower)
        if m_move:
            delta = float(m_move.group(1)) * UNIT_FACTOR.get((m_move.group(2) or "mm").lower(), 1.0)
            direction = m_move.group(3)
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

        # Pattern / ventilation slot count update ("from six to eight" or "count to 8")
        word_to_int = {"two": 2, "three": 3, "four": 4, "five": 5, "six": 6, "seven": 7, "eight": 8, "nine": 9, "ten": 10, "twelve": 12}
        m_cnt = re.search(r"(?:slot\s+count|pattern\s+count|instance_count|count).*?\bto\s+(\d+|two|three|four|five|six|seven|eight|nine|ten|twelve)\b", lower)
        if m_cnt:
            raw_c = m_cnt.group(1)
            new_cnt = int(word_to_int[raw_c]) if raw_c in word_to_int else int(raw_c)
            if "slot_count" in candidate.parameters:
                candidate.parameters["slot_count"] = float(new_cnt)
            for f in candidate.features:
                if f.type in ("linear_pattern", "circular_pattern"):
                    k = "instance_count" if f.type == "circular_pattern" else "count"
                    f.parameters[k] = new_cnt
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
