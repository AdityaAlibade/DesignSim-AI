"""Compact typed engineering specification for open-front electrical enclosures (door, hinges, lock hole)."""

from __future__ import annotations

import math
from typing import Literal
from pydantic import BaseModel, ConfigDict, Field, field_validator


def _check_finite(v: object, field_name: str) -> float:
    if isinstance(v, bool) or not isinstance(v, (int, float)):
        raise ValueError(f"'{field_name}' must be a finite numeric value.")
    val = float(v)
    if math.isnan(val) or math.isinf(val):
        raise ValueError(f"'{field_name}' must be finite.")
    return val


class CompactEnclosureCabinet(BaseModel):
    model_config = ConfigDict(extra="forbid")
    width: float
    depth: float
    height: float
    wall_thickness: float
    origin: list[float] = Field(default_factory=lambda: [0.0, 0.0, 0.0])
    open_face: Literal["front_y", "top", "none"] = "front_y"

    @field_validator("width", "depth", "height", "wall_thickness", mode="before")
    @classmethod
    def _validate_positive(cls, v: object, info) -> float:
        val = _check_finite(v, info.field_name)
        if val <= 0.0:
            raise ValueError(f"Enclosure cabinet '{info.field_name}' must be > 0 (got {val}).")
        return val


class CompactEnclosureDoor(BaseModel):
    model_config = ConfigDict(extra="forbid")
    enabled: bool = True
    width: float | None = None
    height: float | None = None
    thickness: float | None = None
    origin: list[float] | None = None
    clearance_mm: float | None = None

    @field_validator("width", "height", "thickness", mode="before")
    @classmethod
    def _validate_opt_pos(cls, v: object, info) -> float | None:
        if v is None:
            return None
        val = _check_finite(v, info.field_name)
        if val <= 0.0:
            raise ValueError(f"Enclosure door '{info.field_name}' must be > 0 (got {val}).")
        return val


class CompactEnclosureHinges(BaseModel):
    model_config = ConfigDict(extra="forbid")
    enabled: bool = False
    count: int = 0
    side: Literal["left", "right"] = "left"
    barrel_diameter: float | None = None
    barrel_length: float | None = None
    z_centers: list[float] = Field(default_factory=list)
    representation: Literal["simplified_barrel_with_leaves", "simplified_barrel"] = "simplified_barrel_with_leaves"
    leaf_thickness: float | None = None
    leaf_width: float | None = None

    @field_validator("count", mode="before")
    @classmethod
    def _validate_count(cls, v: object) -> int:
        if isinstance(v, bool) or not isinstance(v, int):
            raise ValueError("Hinge 'count' must be an integer.")
        if v < 0:
            raise ValueError("Hinge 'count' cannot be negative.")
        return v

    @field_validator("barrel_diameter", "barrel_length", "leaf_thickness", "leaf_width", mode="before")
    @classmethod
    def _validate_pos(cls, v: object, info) -> float | None:
        if v is None:
            return None
        val = _check_finite(v, info.field_name)
        if val <= 0.0:
            raise ValueError(f"Hinge '{info.field_name}' must be > 0 (got {val}).")
        return val


class CompactEnclosureLockHole(BaseModel):
    model_config = ConfigDict(extra="forbid")
    enabled: bool = False
    diameter: float | None = None
    center_xz: list[float] | None = None
    direction: Literal["y", "x", "z"] = "y"
    through_all: bool = True

    @field_validator("diameter", mode="before")
    @classmethod
    def _validate_dia(cls, v: object) -> float | None:
        if v is None:
            return None
        val = _check_finite(v, "lock_hole.diameter")
        if val <= 0.0:
            raise ValueError(f"Lock-hole diameter must be > 0 (got {val}).")
        return val


class CompactEnclosureSpecification(BaseModel):
    """Typed specification for an open-front electrical enclosure assembly."""

    model_config = ConfigDict(extra="forbid")
    component_type: Literal["electrical_enclosure"] = "electrical_enclosure"
    status: Literal["ready", "needs_clarification", "invalid", "unsupported"] = "ready"
    name: str = "Electrical Enclosure Assembly"
    units: Literal["mm", "cm", "m", "in", "inch"] = "mm"
    material: str = "unspecified"
    cabinet: CompactEnclosureCabinet | None = None
    door: CompactEnclosureDoor | None = None
    hinges: CompactEnclosureHinges | None = None
    lock_hole: CompactEnclosureLockHole | None = None
    missing_parameters: list[str] = Field(default_factory=list)
    clarification_questions: list[str] = Field(default_factory=list)
    validation_errors: list[str] = Field(default_factory=list)
    warnings: list[str] = Field(default_factory=list)
