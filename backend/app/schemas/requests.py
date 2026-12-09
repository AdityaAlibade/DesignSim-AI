"""API request Pydantic models."""

from typing import Any, Literal
from pydantic import BaseModel, ConfigDict, Field, field_validator

from app.schemas.design import DesignSpecification
from app.schemas.features import FeatureDesignSpecification


class TextGenerationRequest(BaseModel):
    """Request payload for natural-language CAD generation."""

    model_config = ConfigDict(extra="forbid")

    prompt: str = Field(
        ...,
        min_length=1,
        max_length=4000,
        description="Natural-language engineering design prompt.",
    )
    design_id: str | None = Field(default=None, max_length=128)
    name: str | None = Field(default=None, max_length=200)
    operation_id: str | None = Field(default=None, max_length=128)

    @field_validator("prompt")
    @classmethod
    def _strip_and_validate_non_blank(cls, value: str) -> str:
        cleaned = value.strip()
        if not cleaned:
            raise ValueError("Prompt must not be empty or whitespace only.")
        return cleaned


# Backward-compatible alias
TextGenerateRequest = TextGenerationRequest


class ClarificationRequest(BaseModel):
    """Request payload for answering clarification questions (compatible with Member 1 C# ApiClient)."""

    model_config = ConfigDict(extra="forbid")

    specification: DesignSpecification
    answers: dict[str, str] = Field(default_factory=dict)
    original_prompt: str | None = Field(default=None, max_length=4000)
    design_id: str | None = Field(default=None, max_length=128)
    expected_revision: int | None = Field(default=None, ge=0)
    operation_id: str | None = Field(default=None, max_length=128)


class ModificationRequest(BaseModel):
    """Request payload for modifying an existing design specification (compatible with Member 1 C# ModifyAsync)."""

    model_config = ConfigDict(extra="forbid")

    specification: DesignSpecification
    instruction: str = Field(
        ...,
        min_length=1,
        max_length=2000,
        description="Explicit engineering parameter modification instruction.",
    )
    design_id: str | None = Field(default=None, max_length=128)
    expected_revision: int | None = Field(default=None, ge=0)
    operation_id: str | None = Field(default=None, max_length=128)

    @field_validator("instruction")
    @classmethod
    def _strip_and_validate_instruction(cls, value: str) -> str:
        cleaned = value.strip()
        if not cleaned:
            raise ValueError("Modification instruction must not be empty.")
        return cleaned


class AnalysisRequest(BaseModel):
    """Request payload for deterministic engineering validation and property calculations."""

    model_config = ConfigDict(extra="forbid")

    specification: DesignSpecification


class HistoryCreateRequest(BaseModel):
    """Create or persist a design snapshot into SQLite storage."""

    model_config = ConfigDict(extra="forbid")

    design_id: str | None = Field(default=None, max_length=128)
    name: str | None = Field(default=None, max_length=200)
    description: str = Field(default="", max_length=1000)
    source_type: str = Field(default="text", max_length=64)
    original_prompt: str = Field(default="", max_length=4000)
    specification: DesignSpecification | FeatureDesignSpecification
    modification_instruction: str | None = Field(default=None, max_length=2000)
    provider_name: str = Field(default="unknown", max_length=64)
    model_name: str = Field(default="", max_length=128)
    operation_id: str | None = Field(default=None, max_length=128)
    cad_confirmed: bool = False
    cad_entity_id: str | None = Field(default=None, max_length=128)
    cad_document_key: str | None = Field(default=None, max_length=128)
    expected_revision: int | None = Field(default=None, ge=0)


class DesignMetadataUpdateRequest(BaseModel):
    """Update design metadata without mutating geometry parameters or creating revisions."""

    model_config = ConfigDict(extra="forbid")

    name: str | None = Field(default=None, min_length=1, max_length=200)
    description: str | None = Field(default=None, max_length=1000)


class RevisionConfirmRequest(BaseModel):
    """Record native CAD generation/regeneration confirmation from AutoCAD plugin."""

    model_config = ConfigDict(extra="forbid")

    succeeded: bool
    expected_base_revision: int | None = Field(default=None, ge=0)
    operation_id: str | None = Field(default=None, max_length=128)
    cad_entity_id: str | None = Field(default=None, max_length=128)
    cad_document_key: str | None = Field(default=None, max_length=128)
    measured_volume_mm3: float | None = Field(default=None, ge=0)
    error_code: str | None = Field(default=None, max_length=128)
    error_message: str | None = Field(default=None, max_length=1000)


class RevisionRestoreRequest(BaseModel):
    """Request restoration of a previous immutable revision snapshot."""

    model_config = ConfigDict(extra="forbid")

    expected_base_revision: int | None = Field(default=None, ge=0)
    operation_id: str | None = Field(default=None, max_length=128)


class ReportRequest(BaseModel):
    """Request an engineering report from either stored design/revision or stateless specification (Member 1 compatible)."""

    model_config = ConfigDict(extra="forbid")

    specification: DesignSpecification | FeatureDesignSpecification | None = None
    design_id: str | None = Field(default=None, max_length=128)
    revision_id: str | None = Field(default=None, max_length=128)
    format: Literal["json", "text"] = "json"
    include_history: bool = True


class FeaturePlanRequest(BaseModel):
    """Request payload for Phase 2 feature-based CAD planning (`POST /features/plan`)."""

    model_config = ConfigDict(extra="forbid")

    prompt: str = Field(..., min_length=1, max_length=4000)
    mode: Literal["legacy", "feature_graph", "auto"] = "auto"
    design_id: str | None = Field(default=None, max_length=128)
    name: str | None = Field(default=None, max_length=200)
    operation_id: str | None = Field(default=None, max_length=128)
    expected_revision: int | None = Field(default=None, ge=0)

    @field_validator("prompt")
    @classmethod
    def _strip_prompt(cls, value: str) -> str:
        cleaned = value.strip()
        if not cleaned:
            raise ValueError("Prompt must not be empty or whitespace only.")
        return cleaned


class FeatureValidateRequest(BaseModel):
    """Request payload for deterministic feature-graph validation (`POST /features/validate`)."""

    model_config = ConfigDict(extra="forbid")

    specification: FeatureDesignSpecification


class FeatureModifyRequest(BaseModel):
    """Request payload for contextual feature-graph modification (`POST /features/modify`)."""

    model_config = ConfigDict(extra="forbid")

    specification: FeatureDesignSpecification
    instruction: str = Field(..., min_length=1, max_length=2000)
    design_id: str | None = Field(default=None, max_length=128)
    expected_revision: int | None = Field(default=None, ge=0)
    operation_id: str | None = Field(default=None, max_length=128)

    @field_validator("instruction")
    @classmethod
    def _strip_instruction(cls, value: str) -> str:
        cleaned = value.strip()
        if not cleaned:
            raise ValueError("Modification instruction must not be empty.")
        return cleaned


class FeatureAnalyzeRequest(BaseModel):
    """Request payload for feature-graph engineering analysis (`POST /features/analyze`)."""

    model_config = ConfigDict(extra="forbid")

    specification: FeatureDesignSpecification
    measured_volume_mm3: float | None = Field(default=None, ge=0)
