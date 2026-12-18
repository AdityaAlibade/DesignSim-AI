"""Deterministic dependency graph validation, parameter resolution, and complexity limits for FeatureGraphs."""

from __future__ import annotations

from collections import deque
from dataclasses import dataclass
import math
from typing import Any

from app.schemas.features import ALLOWLISTED_FEATURE_TYPES, FeatureDefinition, FeatureDesignSpecification

PROFILE_TYPES: frozenset[str] = frozenset(
    {
        "rectangle_profile",
        "circle_profile",
        "polygon_profile",
        "explicit_polygon_profile",
        "rounded_rectangle_profile",
        "slot_profile",
        "involute_gear_profile",
        "helix_path",
    }
)

BODY_PRODUCING_TYPES: frozenset[str] = frozenset(ALLOWLISTED_FEATURE_TYPES - PROFILE_TYPES)


@dataclass(frozen=True)
class FeatureResourceLimits:
    max_features: int = 100
    max_polygon_vertices: int = 128
    max_gear_profile_vertices: int = 4096
    max_gear_teeth: int = 120
    max_thread_turns: int = 60
    max_pattern_instances: int = 100
    max_assembly_components: int = 16
    max_generated_bodies: int = 32
    max_dependency_depth: int = 50
    max_parameters: int = 100
    max_expression_depth: int = 6


DEFAULT_LIMITS = FeatureResourceLimits()


class ParameterResolutionError(ValueError):
    """Raised when a parameter reference or bounded expression fails evaluation."""


def resolve_numeric_value(
    raw: Any,
    named_parameters: dict[str, float],
    *,
    field_label: str = "value",
    depth: int = 0,
    limits: FeatureResourceLimits = DEFAULT_LIMITS,
) -> float:
    """Resolve scalar literal, parameter_ref, or allowlisted binary expression tree safely (no eval)."""
    if depth > limits.max_expression_depth:
        raise ParameterResolutionError(f"Expression depth exceeded ({limits.max_expression_depth}) on '{field_label}'.")
    if raw is None or isinstance(raw, bool):
        raise ParameterResolutionError(f"'{field_label}' must be numeric or a parameter reference.")
    if isinstance(raw, (int, float)):
        val = float(raw)
        if math.isnan(val) or math.isinf(val):
            raise ParameterResolutionError(f"'{field_label}' must be finite.")
        return val
    if isinstance(raw, dict):
        if "parameter_ref" in raw:
            ref_name = str(raw["parameter_ref"]).strip()
            if ref_name not in named_parameters:
                raise ParameterResolutionError(f"Referenced parameter '{ref_name}' is not defined for '{field_label}'.")
            val = float(named_parameters[ref_name])
            if math.isnan(val) or math.isinf(val):
                raise ParameterResolutionError(f"Referenced parameter '{ref_name}' is not finite.")
            return val
        if "op" in raw and "left" in raw and "right" in raw:
            op = str(raw["op"]).strip().lower()
            left = resolve_numeric_value(raw["left"], named_parameters, field_label=f"{field_label}.left", depth=depth + 1, limits=limits)
            right = resolve_numeric_value(raw["right"], named_parameters, field_label=f"{field_label}.right", depth=depth + 1, limits=limits)
            if op == "add":
                out = left + right
            elif op in ("sub", "subtract"):
                out = left - right
            elif op in ("mul", "multiply"):
                out = left * right
            elif op in ("div", "divide"):
                if abs(right) <= 1e-12:
                    raise ParameterResolutionError(f"Division by zero while resolving '{field_label}'.")
                out = left / right
            else:
                raise ParameterResolutionError(f"Unsupported arithmetic operator '{op}' in '{field_label}'.")
            if math.isnan(out) or math.isinf(out):
                raise ParameterResolutionError(f"Arithmetic overflow on '{field_label}'.")
            return out
    raise ParameterResolutionError(f"Unsupported scalar specification for '{field_label}'.")


@dataclass
class DependencyCheckResult:
    valid: bool
    errors: list[str]
    execution_order: list[str]
    max_depth: int


def _validate_single_feature_inputs(
    feat: FeatureDefinition,
    by_id: dict[str, FeatureDefinition],
    consumed_bodies: set[str],
    errors: list[str],
) -> None:
    ft = feat.type
    inp = feat.inputs
    if ft in ("extrude", "revolve"):
        prof = inp.get("profile")
        if not isinstance(prof, str) or prof not in by_id:
            errors.append(f"Feature '{feat.id}' ({ft}) requires valid input 'profile'.")
        elif by_id[prof].type not in PROFILE_TYPES:
            errors.append(f"Feature '{feat.id}' ({ft}) input 'profile' ('{prof}') is type '{by_id[prof].type}', not a profile.")
    elif ft == "sweep":
        prof = inp.get("profile") or inp.get("section")
        path = inp.get("path")
        if not isinstance(prof, str) or prof not in by_id:
            errors.append(f"Feature '{feat.id}' (sweep) requires valid input 'profile'.")
        elif by_id[prof].type not in PROFILE_TYPES:
            errors.append(f"Feature '{feat.id}' (sweep) input 'profile' ('{prof}') is not a curve/profile.")
        if not isinstance(path, str) or path not in by_id:
            errors.append(f"Feature '{feat.id}' (sweep) requires valid input 'path'.")
        elif by_id[path].type not in PROFILE_TYPES:
            errors.append(f"Feature '{feat.id}' (sweep) input 'path' ('{path}') is not a path curve.")
    elif ft in ("boolean_union", "boolean_subtract", "boolean_intersect"):
        target = inp.get("target")
        tools_key = "cutters" if ft == "boolean_subtract" else "tools"
        tools = inp.get(tools_key)
        if tools is None and ft == "boolean_subtract":
            tools = inp.get("tools")
        if not isinstance(target, str) or target not in by_id:
            errors.append(f"Feature '{feat.id}' ({ft}) requires valid 'target' body reference.")
        else:
            if by_id[target].type not in BODY_PRODUCING_TYPES:
                errors.append(f"Feature '{feat.id}' ({ft}) target '{target}' does not produce a solid body.")
            if target in consumed_bodies:
                errors.append(f"Feature '{feat.id}' ({ft}) references consumed body '{target}'.")
            else:
                consumed_bodies.add(target)
        tool_list = [tools] if isinstance(tools, str) else (list(tools) if isinstance(tools, list) else [])
        if not tool_list:
            errors.append(f"Feature '{feat.id}' ({ft}) requires at least one tool/cutter body reference.")
        seen_tools: set[str] = set()
        for t_id in tool_list:
            if not isinstance(t_id, str) or t_id not in by_id:
                errors.append(f"Feature '{feat.id}' ({ft}) references missing tool/cutter '{t_id}'.")
            else:
                if by_id[t_id].type not in BODY_PRODUCING_TYPES:
                    errors.append(f"Feature '{feat.id}' ({ft}) tool '{t_id}' does not produce a solid body.")
                if t_id == target:
                    errors.append(f"Feature '{feat.id}' ({ft}) cannot use '{t_id}' as both target and tool.")
                elif t_id in seen_tools:
                    errors.append(f"Feature '{feat.id}' ({ft}) references duplicate tool/cutter '{t_id}'.")
                elif t_id in consumed_bodies:
                    errors.append(f"Feature '{feat.id}' ({ft}) references already-consumed tool '{t_id}'.")
                else:
                    seen_tools.add(t_id)
                    consumed_bodies.add(t_id)
    elif ft in ("hole", "hole_pattern", "rectangular_cutout", "slot", "chamfer", "fillet", "external_thread", "internal_thread", "transform"):
        body = inp.get("body") or inp.get("target_body") or inp.get("target")
        if not isinstance(body, str) or body not in by_id:
            errors.append(f"Feature '{feat.id}' ({ft}) requires valid 'body' reference.")
        else:
            if by_id[body].type not in BODY_PRODUCING_TYPES:
                errors.append(f"Feature '{feat.id}' ({ft}) input '{body}' is a profile, not a solid body.")
            if body in consumed_bodies:
                errors.append(f"Feature '{feat.id}' ({ft}) references consumed body '{body}'.")
            else:
                consumed_bodies.add(body)
    elif ft in ("linear_pattern", "rectangular_pattern", "circular_pattern"):
        explicit_targets: list[str] = []
        for k in ("target_body", "body", "target", "source"):
            v = inp.get(k)
            if isinstance(v, str) and v.strip() and v.strip() not in explicit_targets:
                explicit_targets.append(v.strip())
        if len(explicit_targets) > 1:
            errors.append(
                f"Feature '{feat.id}' ({ft}) specifies conflicting target body inputs ({', '.join(explicit_targets)})."
            )
        body = explicit_targets[0] if explicit_targets else None
        seed = inp.get("seed_feature")
        if body is None and seed is None:
            errors.append(f"Feature '{feat.id}' ({ft}) requires 'target_body'/'body' or 'seed_feature' input.")
        if body is not None:
            if not isinstance(body, str) or body not in by_id:
                errors.append(f"Feature '{feat.id}' ({ft}) references missing body '{body}'.")
            elif by_id[body].type not in BODY_PRODUCING_TYPES:
                errors.append(f"Feature '{feat.id}' ({ft}) input '{body}' does not produce a solid body.")
            elif body in consumed_bodies:
                errors.append(f"Feature '{feat.id}' ({ft}) references consumed body '{body}'.")
            else:
                consumed_bodies.add(body)
        if seed is not None:
            # seed_feature is a read-only definition lookup; never mark it consumed.
            if not isinstance(seed, str) or seed not in by_id:
                errors.append(f"Feature '{feat.id}' ({ft}) references missing seed_feature '{seed}'.")


def validate_feature_dependencies(
    spec: FeatureDesignSpecification,
    *,
    limits: FeatureResourceLimits = DEFAULT_LIMITS,
) -> DependencyCheckResult:
    """Validate unique IDs, input types, cycles, depth, and produce deterministic topological order."""
    errors: list[str] = []

    if len(spec.parameters) > limits.max_parameters:
        errors.append(f"Global parameter count {len(spec.parameters)} exceeds limit ({limits.max_parameters}).")
    if len(spec.features) > limits.max_features:
        errors.append(f"Feature count {len(spec.features)} exceeds limit ({limits.max_features}).")

    by_id: dict[str, FeatureDefinition] = {}
    original_index: dict[str, int] = {}
    for idx, feat in enumerate(spec.features):
        if feat.id in by_id:
            errors.append(f"Duplicate feature id '{feat.id}'.")
        else:
            by_id[feat.id] = feat
            original_index[feat.id] = idx

    # Self-references & missing direct dependency IDs
    adj: dict[str, list[str]] = {fid: [] for fid in by_id}
    indegree: dict[str, int] = {fid: 0 for fid in by_id}
    depth_map: dict[str, int] = {fid: 1 for fid in by_id}

    for feat in by_id.values():
        seen_deps: set[str] = set()
        for ref_id in feat.referenced_feature_ids():
            if ref_id == feat.id:
                errors.append(f"Feature '{feat.id}' contains a self-reference.")
                continue
            if ref_id not in by_id:
                errors.append(f"Feature '{feat.id}' references undefined feature '{ref_id}'.")
                continue
            if ref_id not in seen_deps:
                seen_deps.add(ref_id)
                adj[ref_id].append(feat.id)
                indegree[feat.id] += 1

    # Kahn topological sort preserving original feature order cleanly
    ready_heap: list[str] = sorted([fid for fid, deg in indegree.items() if deg == 0], key=lambda k: original_index[k])
    order: list[str] = []
    q = deque(ready_heap)
    while q:
        curr = q.popleft()
        order.append(curr)
        newly_ready: list[str] = []
        for nxt in adj[curr]:
            depth_map[nxt] = max(depth_map[nxt], depth_map[curr] + 1)
            indegree[nxt] -= 1
            if indegree[nxt] == 0:
                newly_ready.append(nxt)
        if newly_ready:
            combined = list(q) + newly_ready
            combined.sort(key=lambda k: original_index[k])
            q = deque(combined)

    if len(order) != len(by_id):
        cycle_nodes = sorted([fid for fid, deg in indegree.items() if deg > 0], key=lambda k: original_index[k])
        errors.append(f"Circular dependency detected involving features: {', '.join(cycle_nodes)}.")

    max_depth = max(depth_map.values(), default=0)
    if max_depth > limits.max_dependency_depth:
        errors.append(f"Dependency graph depth {max_depth} exceeds limit ({limits.max_dependency_depth}).")

    # Single-owner solid body consumption check (distinct destructive consumers only; excludes read-only seed_feature)
    body_consumers: dict[str, set[str]] = {}
    for feat in by_id.values():
        if feat.type in ("boolean_union", "boolean_subtract", "boolean_intersect"):
            for inp_key in ("target", "tools", "cutters"):
                raw_val = feat.inputs.get(inp_key)
                ref_list = raw_val if isinstance(raw_val, list) else ([raw_val] if isinstance(raw_val, str) else [])
                for ref_id in ref_list:
                    body_consumers.setdefault(ref_id, set()).add(feat.id)
        elif feat.type in ("hole", "hole_pattern", "rectangular_cutout", "slot", "chamfer", "fillet", "external_thread", "internal_thread", "transform"):
            for inp_key in ("body", "target_body", "target", "source"):
                raw_val = feat.inputs.get(inp_key)
                if isinstance(raw_val, str) and raw_val.strip():
                    body_consumers.setdefault(raw_val.strip(), set()).add(feat.id)
                    break
        elif feat.type in ("linear_pattern", "rectangular_pattern", "circular_pattern"):
            for inp_key in ("target_body", "body", "target", "source"):
                raw_val = feat.inputs.get(inp_key)
                if isinstance(raw_val, str) and raw_val.strip():
                    body_consumers.setdefault(raw_val.strip(), set()).add(feat.id)
                    break
    for bid, users in body_consumers.items():
        if bid in by_id and by_id[bid].type in BODY_PRODUCING_TYPES and len(users) > 1:
            sorted_users = sorted(users)
            errors.append(
                f"Solid body '{bid}' is consumed/modified by multiple independent features ({', '.join(sorted_users)}); "
                "parallel consumption of the same body is invalid."
            )

    # Input type and consumed-body verification in topological order
    consumed_bodies: set[str] = set()
    for fid in order:
        _validate_single_feature_inputs(by_id[fid], by_id, consumed_bodies, errors)

    # Validate body limit and output_bodies references
    body_count = sum(1 for feat in by_id.values() if feat.type in BODY_PRODUCING_TYPES)
    if body_count > limits.max_generated_bodies:
        errors.append(f"Generated solid operation count {body_count} exceeds limit ({limits.max_generated_bodies}).")

    if spec.status == "ready" and not spec.output_bodies:
        errors.append("Ready feature specification must declare at least one output body.")
    for out_id in spec.output_bodies:
        if out_id not in by_id:
            errors.append(f"Output body '{out_id}' references an undefined feature.")
        elif by_id[out_id].type not in BODY_PRODUCING_TYPES:
            errors.append(f"Output body '{out_id}' ('{by_id[out_id].type}') is a profile, not a solid body.")
        elif out_id in consumed_bodies:
            errors.append(f"Output body '{out_id}' was consumed as a Boolean tool and cannot be emitted as final output.")

    return DependencyCheckResult(
        valid=(len(errors) == 0),
        errors=errors,
        execution_order=order,
        max_depth=max_depth,
    )
