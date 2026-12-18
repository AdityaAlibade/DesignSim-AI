"""Compact intermediate engineering specifications compiled deterministically into FeatureGraphs."""

from __future__ import annotations

import math
from typing import Literal
from pydantic import BaseModel, ConfigDict, Field, field_validator


def _check_finite_num(v: object, field_name: str) -> float:
    if isinstance(v, bool) or not isinstance(v, (int, float)):
        raise ValueError(f"'{field_name}' must be a numeric value.")
    val = float(v)
    if math.isnan(val) or math.isinf(val):
        raise ValueError(f"'{field_name}' must be a finite number.")
    return val


class CompactBasePanel(BaseModel):
    model_config = ConfigDict(extra="forbid")
    width: float
    height: float
    thickness: float

    @field_validator("width", "height", "thickness", mode="before")
    @classmethod
    def _validate_pos(cls, v: object, info) -> float:
        val = _check_finite_num(v, info.field_name)
        if val <= 0:
            raise ValueError(f"Panel '{info.field_name}' must be > 0 (got {val}).")
        return val


class CompactCutout(BaseModel):
    model_config = ConfigDict(extra="forbid")
    shape: Literal["rectangle"] = "rectangle"
    width: float
    height: float
    origin: list[float]
    through_all: bool = True

    @field_validator("width", "height", mode="before")
    @classmethod
    def _validate_dims(cls, v: object, info) -> float:
        val = _check_finite_num(v, info.field_name)
        if val <= 0:
            raise ValueError(f"Cutout '{info.field_name}' must be > 0.")
        return val


class CompactHoleGroup(BaseModel):
    model_config = ConfigDict(extra="forbid")
    name: str | None = None
    diameter: float
    layout: Literal["explicit_centers", "four_corners"] = "explicit_centers"
    centers: list[list[float]] = Field(default_factory=list)
    edge_offset: float | None = None
    through_all: bool = True

    @field_validator("diameter", mode="before")
    @classmethod
    def _validate_dia(cls, v: object) -> float:
        val = _check_finite_num(v, "diameter")
        if val <= 0:
            raise ValueError("Hole group 'diameter' must be > 0.")
        return val


class CompactSlotPattern(BaseModel):
    model_config = ConfigDict(extra="forbid")
    shape: Literal["rectangle", "rounded_end"] = "rectangle"
    width: float
    height: float
    origin: list[float]
    direction: list[float] = Field(default_factory=lambda: [0.0, 1.0])
    spacing: float = 0.0
    count: int = 1
    through_all: bool = True

    @field_validator("width", "height", mode="before")
    @classmethod
    def _validate_slot_dims(cls, v: object, info) -> float:
        val = _check_finite_num(v, info.field_name)
        if val <= 0:
            raise ValueError(f"Slot '{info.field_name}' must be > 0.")
        return val


class CompactPanelSpecification(BaseModel):
    """Compact AI intermediate representation compiled deterministically into FeatureDesignSpecification."""

    model_config = ConfigDict(extra="forbid")
    component_type: Literal["control_panel", "mounting_panel", "ventilation_panel", "mounting_plate"] = "control_panel"
    status: Literal["ready", "needs_clarification", "invalid", "unsupported"] = "ready"
    name: str = "Parametric Control Panel"
    units: Literal["mm", "cm", "m", "in", "inch"] = "mm"
    material: str = "unspecified"
    base: CompactBasePanel | None = None
    cutouts: list[CompactCutout] = Field(default_factory=list)
    hole_groups: list[CompactHoleGroup] = Field(default_factory=list)
    slot_patterns: list[CompactSlotPattern] = Field(default_factory=list)
    missing_parameters: list[str] = Field(default_factory=list)
    clarification_questions: list[str] = Field(default_factory=list)
    validation_errors: list[str] = Field(default_factory=list)
