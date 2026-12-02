"""Shared Pydantic schemas matching contracts/design_schema.json."""

from typing import Literal
from pydantic import BaseModel, ConfigDict, Field


class DesignParameters(BaseModel):
    """Parametric dimensions for supported CAD models."""

    model_config = ConfigDict(extra="allow")

    length: float | None = None
    width: float | None = None
    thickness: float | None = None
    hole_diameter: float | None = None
    hole_count: int | None = None
    edge_offset: float | None = None


class DesignSpecification(BaseModel):
    """Structured CAD contract returned by AI and consumed by the AutoCAD plugin."""

    schema_version: str = Field(default="1.0")
    status: Literal["ready", "needs_clarification", "invalid", "unsupported"] = "ready"
    model_type: str = Field(default="mounting_plate")
    units: Literal["mm", "cm", "m", "in"] = "mm"
    parameters: DesignParameters = Field(default_factory=DesignParameters)
    material: str = Field(default="aluminium")
    missing_parameters: list[str] = Field(default_factory=list)
    clarification_questions: list[str] = Field(default_factory=list)


class TextGenerateRequest(BaseModel):
    """Request payload for natural-language CAD generation."""

    prompt: str = Field(..., min_length=1, description="Natural-language CAD prompt.")


class HealthResponse(BaseModel):
    """Health check response payload."""

    status: str
    service: str
    version: str
    gemini_configured: bool
    gemini_model_configured: bool


class ValidationResponse(BaseModel):
    """Result of deterministic CAD specification validation."""

    valid: bool
    errors: list[str] = Field(default_factory=list)
    warnings: list[str] = Field(default_factory=list)
    specification: DesignSpecification

