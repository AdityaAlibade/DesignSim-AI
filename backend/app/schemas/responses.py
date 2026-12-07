"""API response Pydantic models."""

from pydantic import BaseModel, Field

from app.schemas.design import DesignSpecification


class RootResponse(BaseModel):
    """Root service discovery payload."""

    service: str
    version: str
    status: str
    docs_url: str
    health_url: str


class HealthResponse(BaseModel):
    """Health check response payload compatible with Member 1's C# ApiClient."""

    status: str
    service: str
    version: str
    ai_provider: str = "gemini"
    configured_model: str = ""
    gemini_configured: bool = False
    gemini_model_configured: bool = False
    ollama_configured: bool = False
    provider_ready: bool | None = None
    provider_available: bool | None = None
    provider_status: str = ""
    database_connected: bool | None = None
    database_status: str = ""
    database_schema_version: int | None = None
    environment: str = "development"


class ValidationResponse(BaseModel):
    """Result of deterministic CAD specification validation."""

    valid: bool
    errors: list[str] = Field(default_factory=list)
    warnings: list[str] = Field(default_factory=list)
    specification: DesignSpecification


class DesignResponse(DesignSpecification):
    """Design generation response extending the shared DesignSpecification contract."""


class AnalysisResponse(BaseModel):
    """Deterministic engineering calculation summary (no FEA or AI estimates)."""

    valid: bool
    model_type: str
    units: str = "mm"
    area_mm2: float
    area_meaning: str
    gross_volume_mm3: float
    removed_volume_mm3: float
    net_volume_mm3: float
    volume_cm3: float | None = None
    material: str
    material_density_kg_m3: float | None = None
    estimated_mass_grams: float | None = None
    estimated_mass_kg: float | None = None
    warnings: list[str] = Field(default_factory=list)
    assumptions: list[str] = Field(default_factory=list)


class ErrorResponse(BaseModel):
    """Consistent error envelope safe for display in AutoCAD without leaking internals."""

    status: str = "error"
    error_code: str
    message: str
    details: list[str] = Field(default_factory=list)
