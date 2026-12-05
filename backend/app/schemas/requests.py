"""API request Pydantic models."""

from pydantic import BaseModel, ConfigDict, Field, field_validator

from app.schemas.design import DesignSpecification


class TextGenerationRequest(BaseModel):
    """Request payload for natural-language CAD generation."""

    model_config = ConfigDict(extra="forbid")

    prompt: str = Field(
        ...,
        min_length=1,
        max_length=4000,
        description="Natural-language engineering design prompt.",
    )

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
