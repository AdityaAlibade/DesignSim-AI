"""Multimodal sketch preprocessing, feature observation, normalization, bounded repair, and vision AI."""

from dataclasses import asdict
import logging
from pathlib import Path
from typing import Any
from uuid import uuid4

import cv2
from pydantic import BaseModel, Field, ValidationError

from app.ai.clarification import (
    _try_deterministic_parameter_updates,
    apply_missing_dimension_checks,
)
from app.ai.diagnostics import AIInvocationTrace, emit_ai_diagnostic_log
from app.ai.image_processing import PreprocessedSketchResult, preprocess_sketch, resize_preserving_aspect
from app.ai.json_parser import (
    JsonParseError,
    is_unresolved_model_type,
    parse_raw_json_object,
    sanitize_specification_payload,
)
from app.ai.material_normalizer import normalize_material
from app.ai.prompt_templates import (
    SKETCH_SYSTEM_INSTRUCTION,
    build_sketch_prompt,
    build_vision_repair_prompt,
)
from app.ai.provider_factory import AIProvider, get_ai_provider
from app.ai.unit_normalizer import normalize_units_to_mm
from app.schemas.design import DesignParameters, DesignSpecification

logger = logging.getLogger("designsim.ai.vision")

_ALLOWED_MODEL_TYPES: set[str] = {
    "mounting_plate",
    "rectangular_plate",
    "box",
    "cylinder",
    "l_bracket",
    "circular_flange",
    "unsupported",
}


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
    parameter_evidence: dict[str, str] = Field(default_factory=dict)
    repair_attempts: int = 0
    specification: DesignSpecification | None = None


class VisionService:
    """Prepares engineering sketches with OpenCV and interprets them with vision-capable providers."""

    def __init__(
        self,
        provider: AIProvider | None = None,
        max_repair_attempts: int = 2,
    ) -> None:
        self._provider = provider or get_ai_provider()
        self._max_repair_attempts = max(0, max_repair_attempts)

    def _call_vision_provider(
        self,
        prompt: str,
        image_bytes: bytes,
    ) -> dict[str, Any]:
        return self._provider.generate_structured_json(
            prompt=prompt,
            system_instruction=SKETCH_SYSTEM_INSTRUCTION,
            response_schema=DesignSpecification,
            images=[image_bytes],
        )

    @staticmethod
    def _extract_payload(provider_result: dict[str, Any]) -> tuple[dict[str, Any], str]:
        raw_text = str(provider_result.get("raw_text") or "")
        raw_payload = provider_result.get("parsed_json")
        if raw_payload is None:
            raw_payload = parse_raw_json_object(raw_text)
        elif not raw_text:
            raw_text = str(raw_payload)
        return raw_payload, raw_text

    def interpret_image(
        self,
        image: str | Path | bytes,
        additional_prompt: str | None = None,
    ) -> VisionInterpretationResult:
        """
        Validate & preprocess sketch image, run explainable CV feature detection,
        and either invoke a vision-capable provider (with normalization & bounded repair)
        or return an honest preprocessing-only response.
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
            "contrast_enhanced": preprocessed.contrast_enhanced,
            "deskew_angle_deg": preprocessed.deskew_angle_deg,
            "quality_assessment": asdict(preprocessed.quality_report),
        }

        request_preview = {
            "system_instruction_present": bool(SKETCH_SYSTEM_INSTRUCTION),
            "additional_prompt": (additional_prompt or "").strip(),
            "note": (
                "Unreadable dimensions must be reported as null/unknown; "
                "real-world scale is never inferred from pixel lengths alone."
            ),
        }

        if not preprocessed.quality_report.is_acceptable:
            insufficient_spec = DesignSpecification(
                schema_version="1.0",
                status="needs_clarification",
                model_type="unsupported",
                units="mm",
                material="unspecified",
                missing_parameters=[],
                clarification_questions=preprocessed.quality_report.recovery_instructions
                or ["Upload a clearer dimensioned sketch image."],
            )
            return VisionInterpretationResult(
                status="needs_clarification",
                provider=self._provider.provider_name,
                model=self._provider.model_name,
                supports_vision=bool(getattr(self._provider, "supports_vision", False)),
                image_metadata=image_meta,
                feature_observations=features_dict,
                multimodal_request_preview=request_preview,
                message="Uploaded image failed deterministic sketch readability checks.",
                warnings=list(preprocessed.quality_report.warnings),
                specification=insufficient_spec,
            )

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

        vision_bgr = resize_preserving_aspect(preprocessed.original_bgr, max_dimension=1280)
        ok, encoded = cv2.imencode(".png", vision_bgr)
        if not ok:
            raise ValueError("Failed to encode preserved original image for vision inference.")
        image_bytes = encoded.tobytes()

        cv_summary: dict[str, object] = {
            "detected_shapes": features_dict.get("detected_shapes", []),
            "detected_circles_count": len(features_dict.get("detected_circles", [])),
            "possible_model_type": features_dict.get("possible_model_type"),
        }
        prompt = build_sketch_prompt(cv_summary=cv_summary, additional_prompt=additional_prompt)

        provider_result: dict[str, Any] = {}
        last_error_detail = ""
        raw_text = ""
        spec: DesignSpecification | None = None
        repair_warnings: list[str] = []
        repair_attempts = 0

        for attempt in range(1 + self._max_repair_attempts):
            repair_attempts = attempt
            current_prompt = (
                prompt
                if attempt == 0
                else build_vision_repair_prompt(
                    raw_response=raw_text,
                    validation_errors=last_error_detail,
                    cv_summary=cv_summary,
                )
            )
            try:
                provider_result = self._call_vision_provider(current_prompt, image_bytes)
                raw_payload, raw_text = self._extract_payload(provider_result)
                sanitized = sanitize_specification_payload(raw_payload)
            except (JsonParseError, ValueError) as exc:
                last_error_detail = f"Invalid JSON response: {exc}"
                logger.warning(
                    "vision_parse_retry attempt=%d provider=%s error=%s",
                    attempt + 1,
                    self._provider.provider_name,
                    exc,
                )
                continue
            except Exception as exc:
                # Retry boundedly ONLY on malformed JSON errors from provider wrapper
                if "malformed JSON" in str(exc).lower() and attempt < self._max_repair_attempts:
                    last_error_detail = f"Malformed JSON output: {exc}"
                    raw_text = str(exc)
                    logger.warning("vision_malformed_json_retry attempt=%d", attempt + 1)
                    continue
                raise

            # If model_type is unresolved ("null", null, empty, unknown), treat as schema failure first
            raw_model_type = sanitized.get("model_type")
            if is_unresolved_model_type(raw_model_type) or str(raw_model_type) not in _ALLOWED_MODEL_TYPES:
                last_error_detail = (
                    f"model_type was '{raw_model_type}'; must be one of "
                    "mounting_plate, rectangular_plate, box, cylinder, l_bracket, circular_flange, or unsupported."
                )
                logger.warning(
                    "vision_unresolved_model attempt=%d raw_model_type=%r raw_status=%r",
                    attempt + 1,
                    raw_model_type,
                    raw_payload.get("status"),
                )
                if attempt < self._max_repair_attempts:
                    continue

                # Controlled fallback after repair attempts exhausted — never blindly guess rectangular_plate/mounting_plate!
                spec = DesignSpecification(
                    schema_version="1.0",
                    status="unsupported",
                    model_type="unsupported",
                    units="mm",
                    material="unspecified",
                    missing_parameters=[],
                    clarification_questions=[
                        "Could not reliably identify a supported CAD shape from the sketch. "
                        "Please upload a clearer dimensioned sketch or describe the part in text."
                    ],
                )
                repair_warnings.append(
                    f"Vision output could not resolve a supported model_type (received '{raw_model_type}'); returned controlled unsupported response."
                )
                break

            try:
                spec = DesignSpecification.model_validate(sanitized)
                break
            except ValidationError as exc:
                last_error_detail = str(exc)
                logger.warning(
                    "vision_validation_retry attempt=%d errors=%s",
                    attempt + 1,
                    exc.errors(),
                )

        if spec is None:
            raise ValueError(
                "Sketch interpretation output could not be validated after bounded repair attempts. "
                "Ensure dimensions and shape outlines are clearly labeled or try entering a text description."
            )

        note_text = (additional_prompt or "").strip()
        spec, warnings = normalize_units_to_mm(spec, source_prompt=note_text or None)
        if note_text:
            spec.material = normalize_material(spec.material, source_prompt=note_text)
        elif not spec.material:
            spec.material = "unspecified"

        evidence: dict[str, str] = {}
        for k, v in spec.parameters.model_dump().items():
            if v is not None:
                evidence[k] = "explicit_image_annotation"

        # Deterministic Sketch + Text combination & conflict guard:
        # Merge explicit missing scalar parameters from accompanying text while catching conflicts.
        note_warnings: list[str] = []
        note_had_conflicts = False
        if note_text:
            note_patch, note_p_warnings = _try_deterministic_parameter_updates(spec, note_text)
            note_warnings.extend(note_p_warnings)
            if note_patch is not None:
                current_params = spec.parameters.model_dump()
                conflicts: list[str] = []
                for field, note_val in note_patch.changes.items():
                    img_val = current_params.get(field)
                    if img_val is None and note_val is not None:
                        current_params[field] = note_val
                        evidence[field] = "explicit_text"
                    elif (
                        isinstance(img_val, (int, float))
                        and isinstance(note_val, (int, float))
                        and abs(float(img_val) - float(note_val)) > 1e-4
                    ):
                        conflicts.append(
                            f"Sketch annotation for '{field}' ({img_val} mm) conflicts with accompanying note ({note_val} mm). Which value should be used?"
                        )
                if conflicts:
                    note_had_conflicts = True
                    spec.status = "needs_clarification"
                    spec.clarification_questions = conflicts
                else:
                    spec.parameters = DesignParameters.model_validate(current_params)

        if not note_had_conflicts:
            spec = apply_missing_dimension_checks(spec, source_prompt=note_text or None)

        for k in spec.missing_parameters:
            evidence[k] = "missing"
        evidence["material"] = (
            "explicit_text" if note_text and spec.material != "unspecified"
            else ("explicit_image_annotation" if spec.material != "unspecified" else "missing")
        )

        all_warnings = (
            list(preprocessed.quality_report.warnings)
            + repair_warnings
            + warnings
            + note_warnings
        )
        provider_name = str(provider_result.get("provider", self._provider.provider_name))
        model_name = str(provider_result.get("model", self._provider.model_name))
        latency_ms = float(provider_result.get("latency_ms", 0.0))

        emit_ai_diagnostic_log(
            AIInvocationTrace(
                request_id=uuid4().hex[:12],
                operation="sketch_vision",
                provider=provider_name,
                model=model_name,
                latency_ms=latency_ms,
                parse_result="ok",
                schema_validation_result="ok",
                repair_attempts=repair_attempts,
                final_status=spec.status,
            ),
            system_prompt=SKETCH_SYSTEM_INSTRUCTION,
            user_prompt=prompt,
            raw_response=raw_text or provider_result.get("parsed_json"),
            final_spec=spec.model_dump(mode="json"),
        )

        return VisionInterpretationResult(
            status=spec.status,
            provider=provider_name,
            model=model_name,
            supports_vision=True,
            image_metadata=image_meta,
            feature_observations=features_dict,
            multimodal_request_preview=request_preview,
            message="Sketch validated, preprocessed, and interpreted using vision-capable provider.",
            warnings=all_warnings,
            parameter_evidence=evidence,
            repair_attempts=repair_attempts,
            specification=spec,
        )

    def interpret_sketch(self, image_bytes: bytes, mime_type: str = "image/png") -> DesignSpecification:
        """Direct DesignSpecification compatibility method when vision succeeds."""
        _ = mime_type
        result = self.interpret_image(image_bytes)
        if result.specification is None:
            raise ValueError(result.message)
        return result.specification
