"""Shared Pydantic models for Phase 2 Feature-Based Parametric CAD (schema_version 2.0)."""

from __future__ import annotations

import math
import re
from typing import Any, Literal

from pydantic import BaseModel, ConfigDict, Field, field_validator, model_validator

FeatureStatus = Literal["ready", "needs_clarification", "invalid", "unsupported", "error"]
SupportedRepresentation = Literal["feature_graph"]
SupportedFeatureUnit = Literal["mm", "cm", "m", "in", "inch"]
SupportedFeatureType = Literal[
    "rectangle_profile",
    "circle_profile",
    "polygon_profile",
    "explicit_polygon_profile",
    "rounded_rectangle_profile",
    "slot_profile",
    "involute_gear_profile",
    "helix_path",
    "extrude",
    "revolve",
    "sweep",
    "box_solid",
    "cylinder_solid",
    "cone_solid",
    "sphere_solid",
    "hollow_box",
    "boolean_union",
    "boolean_subtract",
    "boolean_intersect",
    "hole",
    "hole_pattern",
    "rectangular_cutout",
    "slot",
    "linear_pattern",
    "rectangular_pattern",
    "circular_pattern",
    "chamfer",
    "fillet",
    "external_thread",
    "internal_thread",
    "transform",
]

FEATURE_ID_PATTERN = re.compile(r"^[A-Za-z0-9_-]{1,64}$")
PARAM_NAME_PATTERN = re.compile(r"^[A-Za-z_][A-Za-z0-9_]{0,63}$")

ALLOWLISTED_FEATURE_TYPES: frozenset[str] = frozenset(
    {
        "rectangle_profile",
        "circle_profile",
        "polygon_profile",
        "explicit_polygon_profile",
        "rounded_rectangle_profile",
        "slot_profile",
        "involute_gear_profile",
        "helix_path",
        "extrude",
        "revolve",
        "sweep",
        "box_solid",
        "cylinder_solid",
        "cone_solid",
        "sphere_solid",
        "hollow_box",
        "boolean_union",
        "boolean_subtract",
        "boolean_intersect",
        "hole",
        "hole_pattern",
        "rectangular_cutout",
        "slot",
        "linear_pattern",
        "rectangular_pattern",
        "circular_pattern",
        "chamfer",
        "fillet",
        "external_thread",
        "internal_thread",
        "transform",
    }
)


def ensure_finite_real(value: Any, label: str) -> float:
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        raise ValueError(f"'{label}' must be a real number.")
    f = float(value)
    if math.isnan(f) or math.isinf(f):
        raise ValueError(f"'{label}' must be finite.")
    return f


def _validate_nested_value(val: Any, key: str, depth: int = 0) -> Any:
    if depth > 8:
        raise ValueError(f"Parameter '{key}' exceeds maximum nesting depth (8).")
    if val is None or isinstance(val, bool) or isinstance(val, str):
        return val
    if isinstance(val, (int, float)):
        return ensure_finite_real(val, key)
    if isinstance(val, list):
        return [_validate_nested_value(item, f"{key}[{idx}]", depth + 1) for idx, item in enumerate(val)]
    if isinstance(val, dict):
        return {str(k): _validate_nested_value(v, f"{key}.{k}", depth + 1) for k, v in val.items()}
    raise ValueError(f"Unsupported value type for '{key}'.")


class LocalCoordinateSystem(BaseModel):
    """Right-handed local coordinate system in millimetres."""

    model_config = ConfigDict(extra="forbid")

    origin: list[float] = Field(default_factory=lambda: [0.0, 0.0, 0.0], min_length=3, max_length=3)
    x_axis: list[float] = Field(default_factory=lambda: [1.0, 0.0, 0.0], min_length=3, max_length=3)
    y_axis: list[float] = Field(default_factory=lambda: [0.0, 1.0, 0.0], min_length=3, max_length=3)
    z_axis: list[float] = Field(default_factory=lambda: [0.0, 0.0, 1.0], min_length=3, max_length=3)

    @field_validator("origin", "x_axis", "y_axis", "z_axis")
    @classmethod
    def _check_vectors(cls, vec: list[float], info) -> list[float]:
        return [ensure_finite_real(v, f"{info.field_name}[{i}]") for i, v in enumerate(vec)]


class FeatureDefinition(BaseModel):
    """Single allowlisted parametric CAD operation."""

    model_config = ConfigDict(extra="forbid")

    id: str = Field(..., min_length=1, max_length=64)
    name: str | None = Field(default=None, max_length=128)
    type: SupportedFeatureType
    inputs: dict[str, str | list[str]] = Field(default_factory=dict)
    parameters: dict[str, Any] = Field(default_factory=dict)
    depends_on: list[str] = Field(default_factory=list)

    @field_validator("id")
    @classmethod
    def _check_id(cls, value: str) -> str:
        clean = value.strip()
        if not FEATURE_ID_PATTERN.match(clean):
            raise ValueError(f"Feature ID '{value}' must match {FEATURE_ID_PATTERN.pattern}.")
        return clean

    @field_validator("parameters")
    @classmethod
    def _check_parameters(cls, params: dict[str, Any]) -> dict[str, Any]:
        return {str(k): _validate_nested_value(v, str(k)) for k, v in params.items()}

    def referenced_feature_ids(self) -> list[str]:
        refs: list[str] = list(self.depends_on)
        for v in self.inputs.values():
            if isinstance(v, str):
                refs.append(v)
            elif isinstance(v, list):
                refs.extend(v)
        return refs


class FeatureDesignSpecification(BaseModel):
    """Versioned schema_version=2.0 parametric feature graph contract."""

    model_config = ConfigDict(extra="forbid")

    schema_version: Literal["2.0"] = Field(default="2.0")
    representation: SupportedRepresentation = Field(default="feature_graph")
    status: FeatureStatus = Field(default="ready")
    design_id: str | None = Field(default=None, max_length=128)
    name: str = Field(default="Parametric Feature Design", min_length=1, max_length=200)
    units: SupportedFeatureUnit = Field(default="mm")
    material: str = Field(default="unspecified", min_length=1, max_length=64)
    coordinate_system: LocalCoordinateSystem = Field(default_factory=LocalCoordinateSystem)
    parameters: dict[str, float] = Field(default_factory=dict)
    features: list[FeatureDefinition] = Field(default_factory=list)
    output_bodies: list[str] = Field(default_factory=list)
    missing_parameters: list[str] = Field(default_factory=list)
    validation_errors: list[str] = Field(default_factory=list)
    clarification_questions: list[str] = Field(default_factory=list)
    warnings: list[str] = Field(default_factory=list)

    @field_validator("parameters", mode="before")
    @classmethod
    def _check_global_parameters(cls, value: Any) -> dict[str, float]:
        if value is None:
            return {}
        if not isinstance(value, dict):
            raise ValueError("'parameters' must be an object mapping parameter names to finite numbers.")
        out: dict[str, float] = {}
        for k, v in value.items():
            key = str(k).strip()
            if not PARAM_NAME_PATTERN.match(key):
                raise ValueError(f"Global parameter name '{key}' is invalid.")
            out[key] = ensure_finite_real(v, f"parameters.{key}")
        return out

    @model_validator(mode="after")
    def _normalize_material(self) -> "FeatureDesignSpecification":
        self.material = (self.material or "unspecified").strip().lower() or "unspecified"
        return self
