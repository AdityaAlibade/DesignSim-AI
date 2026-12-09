"""Natural-language prompt to structured CAD JSON interpreter."""

import asyncio
import re
from typing import Any
from uuid import uuid4
from pydantic import BaseModel, Field, ValidationError

from app.ai.clarification import apply_missing_dimension_checks
from app.ai.dimension_parser import reconcile_interpretation_with_prompt
from app.ai.diagnostics import AIInvocationTrace, emit_ai_diagnostic_log
from app.ai.gemini_service import GeminiService
from app.ai.json_parser import (
    JsonParseError,
    build_json_repair_prompt,
    parse_raw_json_object,
    sanitize_specification_payload,
)
from app.ai.material_normalizer import normalize_material
from app.ai.prompt_templates import SYSTEM_INSTRUCTION, build_text_to_json_prompt
from app.ai.provider_factory import AIProvider, get_ai_provider
from app.ai.unit_normalizer import normalize_units_to_mm
from app.schemas.design import DesignParameters, DesignSpecification

MAX_PROMPT_CHARS = 4000

_BOUNDARY_CLEARANCE_PATTERN = re.compile(
    r"(?:clearance|gap)\s+(?:from|to)?\s*(?:the\s+)?(?:hole\s+(?:boundary|edge)|plate\s+edge|edge).*?(?P<val>\d+(?:\.\d+)?)\s*mm"
    r"|(?P<val2>\d+(?:\.\d+)?)\s*mm\s+(?:clearance|gap)\s+(?:from|between)",
    re.IGNORECASE,
)


class InterpretationResult(BaseModel):
    """Normalized output of natural-language CAD interpretation."""

    specification: DesignSpecification
    provider: str
    model: str
    is_mock: bool = False
    latency_ms: float = 0.0
    warnings: list[str] = Field(default_factory=list)
    request_id: str = ""
    repair_attempts: int = 0
    parameter_evidence: dict[str, str] = Field(default_factory=dict)


def _apply_hole_semantics(
    spec: DesignSpecification,
    source_prompt: str,
) -> tuple[DesignSpecification, list[str]]:
    """
    Normalize unambiguous hole radius/clearance semantics consistently with Member 2's
    center-based edge_offset convention.
    """
    warnings: list[str] = []
    if spec.model_type != "mounting_plate":
        return spec, warnings

    params = spec.parameters.model_dump()
    hole_dia = params.get("hole_diameter")
    edge_offset = params.get("edge_offset")

    # If user explicitly gave hole-boundary-to-plate-edge clearance (not center offset),
    # convert clearance -> center edge_offset = clearance + hole_diameter / 2.
    if (
        isinstance(hole_dia, (int, float))
        and hole_dia > 0
        and isinstance(edge_offset, (int, float))
        and _BOUNDARY_CLEARANCE_PATTERN.search(source_prompt)
    ):
        match = _BOUNDARY_CLEARANCE_PATTERN.search(source_prompt)
        raw_clearance = match.group("val") or match.group("val2") if match else None
        if raw_clearance is not None and abs(float(edge_offset) - float(raw_clearance)) < 1e-4:
            converted_center = round(float(raw_clearance) + (float(hole_dia) / 2.0), 6)
            params["edge_offset"] = converted_center
            spec.parameters = DesignParameters.model_validate(params)
            warnings.append(
                f"Converted boundary clearance ({raw_clearance} mm) to hole-center edge_offset ({converted_center} mm)."
            )

    return spec, warnings


class TextInterpreter:
    """Converts natural-language engineering prompts into validated DesignSpecification objects."""

    def __init__(
        self,
        provider: AIProvider | None = None,
        gemini_service: GeminiService | None = None,
    ) -> None:
        if provider is not None:
            self._provider: AIProvider = provider
        elif gemini_service is not None:
            self._provider = gemini_service
        else:
            self._provider = get_ai_provider()

    def _validate_prompt_input(self, prompt: str) -> str:
        if not isinstance(prompt, str) or not prompt.strip():
            raise ValueError("Design prompt must be a non-empty string.")
        if len(prompt) > MAX_PROMPT_CHARS:
            raise ValueError(
                f"Design prompt exceeds maximum length of {MAX_PROMPT_CHARS} characters."
            )
        return re.sub(r"[ \t]+", " ", prompt.strip())

    def _parse_and_finalize(
        self,
        provider_result: dict[str, Any],
        normalized_prompt: str,
        repaired: bool = False,
        repair_res: dict[str, Any] | None = None,
    ) -> InterpretationResult:
        request_id = uuid4().hex[:12]
        repair_attempts = 0
        final_provider_result = provider_result
        sanitized: dict[str, Any] = {}
        try:
            raw_payload = provider_result.get("parsed_json")
            if raw_payload is None and "raw_text" in provider_result:
                raw_payload = parse_raw_json_object(str(provider_result["raw_text"]))
            sanitized = sanitize_specification_payload(raw_payload)
            spec = DesignSpecification.model_validate(sanitized)
        except (ValidationError, JsonParseError) as exc:
            if not repaired and (
                repair_res is not None or hasattr(self._provider, "generate_structured_json")
            ):
                # At most 1 bounded repair request without inventing missing engineering dimensions
                repair_attempts = 1
                if repair_res is None:
                    repair_prompt = build_json_repair_prompt(
                        str(provider_result.get("raw_text") or sanitized), str(exc)
                    )
                    repair_res = self._provider.generate_structured_json(
                        prompt=repair_prompt,
                        system_instruction=SYSTEM_INSTRUCTION,
                        response_schema=DesignSpecification,
                    )
                final_provider_result = repair_res
                repair_raw = repair_res.get("parsed_json")
                if repair_raw is None and "raw_text" in repair_res:
                    repair_raw = parse_raw_json_object(str(repair_res["raw_text"]))
                repair_sanitized = sanitize_specification_payload(repair_raw or {})
                try:
                    spec = DesignSpecification.model_validate(repair_sanitized)
                except (ValidationError, JsonParseError) as repair_exc:
                    raise ValueError(
                        f"AI output failed DesignSpecification schema validation: {repair_exc}"
                    ) from repair_exc
            else:
                raise ValueError(
                    f"AI output failed DesignSpecification schema validation: {exc}"
                ) from exc

        spec, unit_warnings = normalize_units_to_mm(spec, source_prompt=normalized_prompt)
        spec, conv_warnings = reconcile_interpretation_with_prompt(spec, normalized_prompt)
        spec, hole_warnings = _apply_hole_semantics(spec, source_prompt=normalized_prompt)
        spec.material = normalize_material(spec.material, source_prompt=normalized_prompt)
        spec = apply_missing_dimension_checks(spec, source_prompt=normalized_prompt)

        evidence: dict[str, str] = {}
        converted_units = any("Normalized dimensions" in w or "mixed-unit" in w.lower() for w in unit_warnings)
        for key, val in spec.parameters.model_dump().items():
            if val is None:
                if key in spec.missing_parameters:
                    evidence[key] = "missing"
            elif key == "edge_offset" and hole_warnings:
                evidence[key] = "hole_clearance_conversion"
            elif converted_units:
                evidence[key] = "unit_conversion"
            else:
                evidence[key] = "explicit_text"
        evidence["material"] = "explicit_text" if spec.material != "unspecified" else "missing"

        warnings = unit_warnings + conv_warnings + hole_warnings
        if final_provider_result.get("is_mock"):
            warnings.append("Response generated by deterministic mock provider (not live AI).")
        if final_provider_result.get("cpu_fallback"):
            warnings.append("Ollama CUDA fallback active: executed configured model on CPU.")

        latency_ms = float(final_provider_result.get("latency_ms", provider_result.get("latency_ms", 0.0)))
        provider_name = str(final_provider_result.get("provider", self._provider.provider_name))
        model_name = str(final_provider_result.get("model", ""))
        emit_ai_diagnostic_log(
            AIInvocationTrace(
                request_id=request_id,
                operation="text_interpretation",
                provider=provider_name,
                model=model_name,
                latency_ms=latency_ms,
                parse_result="ok",
                schema_validation_result="ok",
                repair_attempts=repair_attempts,
                final_status=spec.status,
            ),
            system_prompt=SYSTEM_INSTRUCTION,
            user_prompt=normalized_prompt,
            raw_response=final_provider_result.get("raw_text") or final_provider_result.get("parsed_json"),
            final_spec=spec.model_dump(mode="json"),
        )

        return InterpretationResult(
            specification=spec,
            provider=provider_name,
            model=model_name,
            is_mock=bool(final_provider_result.get("is_mock", False)),
            latency_ms=latency_ms,
            warnings=warnings,
            request_id=request_id,
            repair_attempts=repair_attempts,
            parameter_evidence=evidence,
        )

    def interpret_text(self, prompt: str) -> InterpretationResult:
        """Validate prompt, invoke configured AI provider, normalize units, and validate contract."""
        normalized_prompt = self._validate_prompt_input(prompt)
        formatted_prompt = build_text_to_json_prompt(normalized_prompt)

        provider_result = self._provider.generate_structured_json(
            prompt=formatted_prompt,
            system_instruction=SYSTEM_INSTRUCTION,
            response_schema=DesignSpecification,
        )
        return self._parse_and_finalize(provider_result, normalized_prompt)

    async def ainterpret_text(self, prompt: str) -> InterpretationResult:
        """Asynchronous counterpart for async endpoints with bounded async repair support."""
        normalized_prompt = self._validate_prompt_input(prompt)
        formatted_prompt = build_text_to_json_prompt(normalized_prompt)

        if hasattr(self._provider, "agenerate_structured_json"):
            provider_result = await self._provider.agenerate_structured_json(
                prompt=formatted_prompt,
                system_instruction=SYSTEM_INSTRUCTION,
                response_schema=DesignSpecification,
            )
        else:
            provider_result = await asyncio.to_thread(
                self._provider.generate_structured_json,
                prompt=formatted_prompt,
                system_instruction=SYSTEM_INSTRUCTION,
                response_schema=DesignSpecification,
            )

        try:
            raw_payload = provider_result.get("parsed_json")
            if raw_payload is None and "raw_text" in provider_result:
                raw_payload = parse_raw_json_object(str(provider_result["raw_text"]))
            sanitized = sanitize_specification_payload(raw_payload)
            DesignSpecification.model_validate(sanitized)
            return self._parse_and_finalize(provider_result, normalized_prompt, repaired=True)
        except (ValidationError, JsonParseError) as exc:
            repair_prompt = build_json_repair_prompt(
                str(provider_result.get("raw_text") or ""), str(exc)
            )
            if hasattr(self._provider, "agenerate_structured_json"):
                repair_res = await self._provider.agenerate_structured_json(
                    prompt=repair_prompt,
                    system_instruction=SYSTEM_INSTRUCTION,
                    response_schema=DesignSpecification,
                )
                return self._parse_and_finalize(
                    provider_result,
                    normalized_prompt,
                    repaired=False,
                    repair_res=repair_res,
                )
            return await asyncio.to_thread(
                self._parse_and_finalize, provider_result, normalized_prompt, False
            )

    def interpret_prompt(self, prompt: str) -> DesignSpecification:
        """Compatibility wrapper returning only the validated DesignSpecification."""
        return self.interpret_text(prompt).specification
