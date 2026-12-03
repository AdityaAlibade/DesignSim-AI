"""Multimodal sketch-to-JSON service foundation (full sketch inference on Day 3)."""

from pathlib import Path
from typing import Any
from pydantic import BaseModel, Field

from app.ai.image_processing import PreprocessedSketchResult, preprocess_sketch
from app.ai.prompt_templates import SYSTEM_INSTRUCTION
from app.ai.provider_factory import AIProvider, get_ai_provider
from app.schemas.design import DesignSpecification


class VisionInterpretationResult(BaseModel):
    """Day 1 structured output from sketch validation, preprocessing, and provider check."""

    status: str  # "pending", "unsupported", or "ready"/"needs_clarification" on Day 3+
    provider: str
    model: str
    supports_vision: bool
    image_metadata: dict[str, Any] = Field(default_factory=dict)
    multimodal_request_preview: dict[str, Any] = Field(default_factory=dict)
    message: str
    specification: DesignSpecification | None = None


class VisionService:
    """Prepares engineering sketches for multimodal AI interpretation without guessing scale."""

    def __init__(self, provider: AIProvider | None = None) -> None:
        self._provider = provider or get_ai_provider()

    def interpret_image(
        self,
        image: str | Path | bytes,
        additional_prompt: str | None = None,
    ) -> VisionInterpretationResult:
        """Validate and preprocess sketch image, inspect vision capability, and return Day 1 status."""
        preprocessed: PreprocessedSketchResult = preprocess_sketch(image, save_outputs=False)

        image_meta = {
            "source_name": preprocessed.source_name,
            "format": preprocessed.image_format,
            "original_size": [preprocessed.original_width, preprocessed.original_height],
            "processed_size": [preprocessed.processed_width, preprocessed.processed_height],
            "contour_count": preprocessed.contour_count,
            "dimensions_extracted_from_pixels": False,
        }

        request_preview = {
            "system_instruction_present": bool(SYSTEM_INSTRUCTION),
            "additional_prompt": (additional_prompt or "").strip(),
            "note": (
                "Unreadable dimensions must be reported as unknown; "
                "real-world scale is never inferred from pixel lengths alone."
            ),
        }

        supports_vision = bool(getattr(self._provider, "supports_vision", False))
        if not supports_vision:
            return VisionInterpretationResult(
                status="unsupported",
                provider=self._provider.provider_name,
                model=self._provider.model_name,
                supports_vision=False,
                image_metadata=image_meta,
                multimodal_request_preview=request_preview,
                message=(
                    f"Configured provider '{self._provider.provider_name}' "
                    f"(model '{self._provider.model_name or 'unset'}') does not support vision input."
                ),
            )

        return VisionInterpretationResult(
            status="pending",
            provider=self._provider.provider_name,
            model=self._provider.model_name,
            supports_vision=True,
            image_metadata=image_meta,
            multimodal_request_preview=request_preview,
            message=(
                "Sketch validated and preprocessed successfully. "
                "Full multimodal sketch-to-CAD interpretation is scheduled for Day 3."
            ),
        )

    def interpret_sketch(self, image_bytes: bytes, mime_type: str = "image/png") -> DesignSpecification:
        """Compatibility stub retained for Day 3 endpoint integration."""
        _ = (image_bytes, mime_type)
        raise NotImplementedError(
            "Full sketch interpretation will be implemented in Day 3 (POST /generate/image)."
        )
