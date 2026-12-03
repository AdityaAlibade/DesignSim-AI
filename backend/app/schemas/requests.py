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
    """Request payload for answering clarification questions (Day 3)."""

    model_config = ConfigDict(extra="forbid")

    specification: DesignSpecification
    answers: dict[str, str] = Field(default_factory=dict)


class AnalysisRequest(BaseModel):
    """Request payload for deterministic engineering validation and property calculations."""

    model_config = ConfigDict(extra="forbid")

    specification: DesignSpecification
