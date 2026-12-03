"""Multimodal sketch preprocessing, feature observation, and vision-provider interpretation."""

from dataclasses import asdict
from pathlib import Path
from typing import Any

import cv2
from pydantic import BaseModel, Field, ValidationError

from app.ai.clarification import apply_missing_dimension_checks
from app.ai.image_processing import PreprocessedSketchResult, preprocess_sketch
from app.ai.json_parser import sanitize_specification_payload
from app.ai.material_normalizer import normalize_material
from app.ai.prompt_templates import SKETCH_SYSTEM_INSTRUCTION, build_sketch_prompt
from app.ai.provider_factory import AIProvider, get_ai_provider
from app.ai.unit_normalizer import normalize_units_to_mm
from app.schemas.design import DesignSpecification


class VisionInterpretationResult(BaseModel):
    """Structured output from sketch validation, OpenCV feature detection, and optional vision AI."""

    status: str  # "ready", "needs_clarification", "invalid", "unsupported", "error"
    provider: str
    model: str
    supports_vision: bool
    image_metadata: dict[str, Any] = Field(default_factory=dict)
    feature_observations: dict[str, Any] = Field(default_factory=dict)
    multimodal_request_preview: dict[str, Any] = Field(default_factory=dict)
    message: str
    warnings: list[str] = Field(default_factory=list)
    specification: DesignSpecification | None = None


class VisionService:
    """Prepares engineering sketches with OpenCV and interprets them with vision-capable providers."""

    def __init__(self, provider: AIProvider | None = None) -> None:
        self._provider = provider or get_ai_provider()

    def interpret_image(
        self,
        image: str | Path | bytes,
        additional_prompt: str | None = None,
    ) -> VisionInterpretationResult:
        """
        Validate & preprocess sketch image, run explainable CV feature detection,
        and either invoke a vision-capable provider or return an honest preprocessing-only response.
        """
        preprocessed: PreprocessedSketchResult = preprocess_sketch(image, save_outputs=False)
        features_dict = asdict(preprocessed.feature_observations)

        image_meta = {
            "source_name": preprocessed.source_name,
            "format": preprocessed.image_format,
            "original_size": [preprocessed.original_width, preprocessed.original_height],
            "processed_size": [preprocessed.processed_width, preprocessed.processed_height],
            "contour_count": preprocessed.contour_count,
            "dimensions_extracted_from_pixels": False,
        }

        request_preview = {
            "system_instruction_present": bool(SKETCH_SYSTEM_INSTRUCTION),
            "additional_prompt": (additional_prompt or "").strip(),
            "note": (
                "Unreadable dimensions must be reported as null/unknown; "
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
                feature_observations=features_dict,
                multimodal_request_preview=request_preview,
                message=(
                    f"Configured provider '{self._provider.provider_name}' "
                    f"(model '{self._provider.model_name or 'unset'}') does not support vision input; "
                    "completed OpenCV preprocessing and visual feature detection only."
                ),
            )

        # Preserve original uncorrupted image (with dimension text annotations intact) for vision model!
        ok, encoded = cv2.imencode(".png", preprocessed.original_bgr)
        if not ok:
            raise ValueError("Failed to encode preserved original image for vision inference.")
        image_bytes = encoded.tobytes()

        cv_summary = {
            "detected_shapes": features_dict.get("detected_shapes", []),
            "detected_circles_count": len(features_dict.get("detected_circles", [])),
            "possible_model_type": features_dict.get("possible_model_type"),
        }
        prompt = build_sketch_prompt(cv_summary=cv_summary, additional_prompt=additional_prompt)

        provider_result = self._provider.generate_structured_json(
            prompt=prompt,
            system_instruction=SKETCH_SYSTEM_INSTRUCTION,
            response_schema=DesignSpecification,
            images=[image_bytes],
        )

        sanitized = sanitize_specification_payload(provider_result["parsed_json"])
        try:
            spec = DesignSpecification.model_validate(sanitized)
        except ValidationError as exc:
            raise ValueError(f"Vision AI output failed schema validation: {exc}") from exc

        note_text = additional_prompt or ""
        spec, warnings = normalize_units_to_mm(spec, source_prompt=note_text or None)
        if note_text:
            spec.material = normalize_material(spec.material, source_prompt=note_text)
        spec = apply_missing_dimension_checks(spec, source_prompt=note_text or None)

        return VisionInterpretationResult(
            status=spec.status,
            provider=str(provider_result.get("provider", self._provider.provider_name)),
            model=str(provider_result.get("model", self._provider.model_name)),
            supports_vision=True,
            image_metadata=image_meta,
            feature_observations=features_dict,
            multimodal_request_preview=request_preview,
            message="Sketch validated, preprocessed, and interpreted using vision-capable provider.",
            warnings=warnings,
            specification=spec,
        )

    def interpret_sketch(self, image_bytes: bytes, mime_type: str = "image/png") -> DesignSpecification:
        """Direct DesignSpecification compatibility method when vision succeeds."""
        _ = mime_type
        result = self.interpret_image(image_bytes)
        if result.specification is None:
            raise ValueError(result.message)
        return result.specification
