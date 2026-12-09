"""Shared Pydantic CAD specification schemas aligned with contracts/design_schema.json."""

import math
from typing import Literal
from pydantic import BaseModel, ConfigDict, Field, field_validator

DesignStatus = Literal["ready", "needs_clarification", "invalid", "unsupported", "error"]
SupportedModelType = Literal[
    "mounting_plate",
    "rectangular_plate",
    "square_plate",
    "circular_plate",
    "box",
    "cylinder",
    "hollow_cylinder",
    "l_bracket",
    "circular_flange",
    "unsupported",
]
SupportedUnit = Literal["mm", "cm", "m", "in", "inch"]


def _ensure_finite_number(value: object, field_name: str) -> object:
    if value is None:
        return None
    if isinstance(value, bool):
        raise ValueError(f"Parameter '{field_name}' must be a number, not a boolean.")
    if isinstance(value, (int, float)):
        if math.isnan(float(value)) or math.isinf(float(value)):
            raise ValueError(f"Parameter '{field_name}' must be a finite number.")
    return value


class DesignParameters(BaseModel):
    """Parametric dimensions for supported CAD models."""

    model_config = ConfigDict(extra="allow")

    length: float | None = None
    width: float | None = None
    side: float | None = None
    thickness: float | None = None
    height: float | None = None
    radius: float | None = None
    diameter: float | None = None
    hole_diameter: float | None = None
    hole_count: int | None = None
    hole_position: str | None = None
    edge_offset: float | None = None
    hole_positions: list[dict[str, float]] | None = None
    outer_diameter: float | None = None
    inner_diameter: float | None = None
    bore_diameter: float | None = None
    bolt_hole_diameter: float | None = None
    bolt_hole_count: int | None = None
    bolt_circle_diameter: float | None = None

    @field_validator(
        "length",
        "width",
        "side",
        "thickness",
        "height",
        "radius",
        "diameter",
        "hole_diameter",
        "edge_offset",
        "outer_diameter",
        "inner_diameter",
        "bore_diameter",
        "bolt_hole_diameter",
        "bolt_circle_diameter",
        mode="before",
    )
    @classmethod
    def _validate_finite_float(cls, value: object, info) -> object:
        return _ensure_finite_number(value, info.field_name)

    @field_validator("hole_count", "bolt_hole_count", mode="before")
    @classmethod
    def _validate_hole_count_type(cls, value: object, info) -> object:
        if isinstance(value, bool):
            raise ValueError(f"Parameter '{info.field_name}' must be an integer, not a boolean.")
        if isinstance(value, float) and (math.isnan(value) or math.isinf(value) or not value.is_integer()):
            raise ValueError(f"Parameter '{info.field_name}' must be a finite integer.")
        return value


class DesignSpecification(BaseModel):
    """Structured CAD contract returned by AI and consumed by the AutoCAD plugin."""

    model_config = ConfigDict(extra="forbid")

    schema_version: Literal["1.0"] = Field(default="1.0")
    status: DesignStatus = "ready"
    model_type: SupportedModelType = Field(default="mounting_plate")
    units: SupportedUnit = "mm"
    parameters: DesignParameters = Field(default_factory=DesignParameters)
    material: str = Field(default="unspecified", min_length=1)
    missing_parameters: list[str] = Field(default_factory=list)
    validation_errors: list[str] = Field(default_factory=list)
    error_title: str | None = None
    clarification_questions: list[str] = Field(default_factory=list)
