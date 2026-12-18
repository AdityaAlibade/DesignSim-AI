"""Compact Phase 3 mechanical component & assembly intermediate Pydantic contracts."""

from __future__ import annotations

import math
from typing import Literal
from pydantic import BaseModel, ConfigDict, Field, field_validator


def _finite_real(value: object, name: str) -> float:
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        raise ValueError(f"'{name}' must be a numeric value.")
    val = float(value)
    if math.isnan(val) or math.isinf(val):
        raise ValueError(f"'{name}' must be a finite number.")
    return val


MechanicalComponentType = Literal[
    "hex_nut",
    "hex_bolt",
    "socket_head_cap_screw",
    "countersunk_screw",
    "flat_washer",
    "countersunk_washer",
    "spur_gear",
    "bearing_housing",
    "fastener_assembly",
]


class MechanicalThreadSpec(BaseModel):
    model_config = ConfigDict(extra="forbid")

    enabled: bool = True
    designation: str | None = None
    thread_type: Literal["external", "internal"] = "external"
    nominal_diameter: float | None = None
    pitch: float | None = None
    threaded_length: float | None = None
    handedness: Literal["right", "left"] = "right"
    detail_level: Literal["simplified", "detailed"] = "simplified"
    profile_standard: str = "ISO_68_1_nominal"

    @field_validator("nominal_diameter", "pitch", "threaded_length", mode="before")
    @classmethod
    def _check_opt_pos(cls, v: object, info) -> float | None:
        if v is None:
            return None
        val = _finite_real(v, info.field_name)
        if val <= 0:
            raise ValueError(f"Thread '{info.field_name}' must be > 0 (got {val}).")
        return val


class MechanicalGearSpec(BaseModel):
    model_config = ConfigDict(extra="forbid")

    module: float | None = None
    tooth_count: int | None = None
    pressure_angle_deg: float = 20.0
    face_width: float | None = None
    bore_diameter: float | None = None
    profile_shift: float = 0.0

    @field_validator("module", "face_width", "bore_diameter", "pressure_angle_deg", mode="before")
    @classmethod
    def _check_gear_nums(cls, v: object, info) -> float | None:
        if v is None:
            return None
        return _finite_real(v, info.field_name)


class MechanicalHousingSpec(BaseModel):
    model_config = ConfigDict(extra="forbid")

    base_length: float
    base_width: float
    base_thickness: float
    housing_shape: Literal["rectangular", "cylindrical"] = "rectangular"
    housing_width: float | None = None
    housing_depth: float | None = None
    housing_height: float | None = None
    housing_outer_diameter: float | None = None
    housing_axial_depth: float | None = None
    bore_diameter: float
    bore_center_z_above_base: float
    bore_axis: Literal["x", "y", "z"] = "y"
    bore_height_reference: Literal["base_top", "base_bottom"] = "base_top"
    mounting_hole_diameter: float | None = None
    mounting_hole_centers: list[list[float]] = Field(default_factory=list)
    fillet_radius: float | None = None

    @field_validator(
        "base_length",
        "base_width",
        "base_thickness",
        "bore_diameter",
        "bore_center_z_above_base",
        mode="before",
    )
    @classmethod
    def _check_req_pos(cls, v: object, info) -> float:
        val = _finite_real(v, info.field_name)
        if val <= 0:
            raise ValueError(f"Bearing housing '{info.field_name}' must be > 0.")
        return val

    @field_validator(
        "housing_width",
        "housing_depth",
        "housing_height",
        "housing_outer_diameter",
        "housing_axial_depth",
        mode="before",
    )
    @classmethod
    def _check_opt_housing_pos(cls, v: object, info) -> float | None:
        if v is None:
            return None
        val = _finite_real(v, info.field_name)
        if val <= 0:
            raise ValueError(f"Bearing housing '{info.field_name}' must be > 0.")
        return val


class MechanicalAssemblySpec(BaseModel):
    """Multi-body coaxial fastener assembly keeping each solid independent."""

    model_config = ConfigDict(extra="forbid")

    bolt: dict[str, float] = Field(default_factory=dict)
    nut: dict[str, float] = Field(default_factory=dict)
    washer_outer_diameter: float
    washer_inner_diameter: float
    washer_thickness: float
    washer_count: int = 2
    detail_level: Literal["simplified", "detailed"] = "simplified"


class CompactMechanicalSpecification(BaseModel):
    """Compact intermediate Phase 3 specification compiled deterministically into FeatureDesignSpecification."""

    model_config = ConfigDict(extra="forbid")

    component_type: MechanicalComponentType
    status: Literal["ready", "needs_clarification", "invalid", "unsupported"] = "ready"
    name: str = "Parametric Mechanical Component"
    units: Literal["mm", "cm", "m", "in", "inch"] = "mm"
    material: str = "unspecified"
    standards_provenance: Literal["custom_user_specified", "iso_reference_nominal"] = "custom_user_specified"
    standard_designation: str | None = None
    parameters: dict[str, float] = Field(default_factory=dict)
    thread: MechanicalThreadSpec | None = None
    gear: MechanicalGearSpec | None = None
    bearing_housing: MechanicalHousingSpec | None = None
    assembly: MechanicalAssemblySpec | None = None
    chamfer_distance: float | None = None
    fillet_radius: float | None = None
    missing_parameters: list[str] = Field(default_factory=list)
    clarification_questions: list[str] = Field(default_factory=list)
    validation_errors: list[str] = Field(default_factory=list)
    warnings: list[str] = Field(default_factory=list)
