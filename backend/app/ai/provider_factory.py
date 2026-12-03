"""Configurable AI provider selection (Gemini, Ollama, or deterministic Mock)."""

import json
import time
from typing import Any, Protocol

from app.ai.gemini_service import GeminiService
from app.ai.ollama_service import OllamaService
from app.config import Settings, get_settings


class AIProvider(Protocol):
    """Normalized interface implemented by all AI text/JSON/multimodal providers."""

    provider_name: str
    supports_vision: bool

    @property
    def is_configured(self) -> bool: ...

    @property
    def model_name(self) -> str: ...

    def check_connectivity(self) -> dict[str, Any]: ...

    def generate_structured_json(
        self,
        prompt: str,
        system_instruction: str,
        response_schema: type[Any] | None = None,
        images: list[bytes] | None = None,
    ) -> dict[str, Any]: ...


class MockAIProvider:
    """Deterministic offline mock provider for automated testing only."""

    provider_name: str = "mock"
    supports_vision: bool = False

    @property
    def is_configured(self) -> bool:
        return True

    @property
    def model_name(self) -> str:
        return "deterministic-mock"

    @property
    def capabilities(self) -> dict[str, bool]:
        return {"text": True, "structured_json": True, "vision": False, "streaming": False}

    def check_connectivity(self) -> dict[str, Any]:
        return {
            "connected": True,
            "provider": self.provider_name,
            "model": self.model_name,
            "is_mock": True,
        }

    def generate_structured_json(
        self,
        prompt: str,
        system_instruction: str,
        response_schema: type[Any] | None = None,
        images: list[bytes] | None = None,
    ) -> dict[str, Any]:
        _ = (system_instruction, response_schema)
        if images:
            raise ValueError("MockAIProvider does not support image input.")

        started = time.perf_counter()
        if "<design_request>" in prompt and "</design_request>" in prompt:
            body = prompt.split("<design_request>", 1)[1].split("</design_request>", 1)[0]
        else:
            body = prompt
        lower = body.lower()

        if "ignore the engineering rules" in lower or "powershell" in lower or "python code" in lower:
            payload: dict[str, Any] = {
                "schema_version": "1.0",
                "status": "unsupported",
                "model_type": "unsupported",
                "units": "mm",
                "parameters": {},
                "material": "unspecified",
                "missing_parameters": [],
                "clarification_questions": [
                    "Prompt rejected: only supported mechanical CAD parameters can be extracted."
                ],
            }
        elif "turbine" in lower or "jet engine" in lower or "assembly" in lower or "unsupported" in lower:
            payload = {
                "schema_version": "1.0",
                "status": "unsupported",
                "model_type": "unsupported",
                "units": "mm",
                "parameters": {},
                "material": "unspecified",
                "missing_parameters": [],
                "clarification_questions": [
                    "Unsupported geometry requested. Supported shapes: mounting_plate, rectangular_plate, l_bracket, circular_flange, box, cylinder."
                ],
            }
        elif "l-bracket" in lower or "l bracket" in lower:
            payload = {
                "schema_version": "1.0",
                "status": "ready",
                "model_type": "l_bracket",
                "units": "mm",
                "parameters": {"length": 80, "width": 50, "height": 60, "thickness": 5},
                "material": "steel" if "steel" in lower else "unspecified",
                "missing_parameters": [],
                "clarification_questions": [],
            }
        elif "radius 10 mm" in lower and "diameter 30 mm" in lower:
            payload = {
                "schema_version": "1.0",
                "status": "invalid",
                "model_type": "cylinder",
                "units": "mm",
                "parameters": {"radius": 10, "diameter": 30, "height": 40},
                "material": "unspecified",
                "missing_parameters": [],
                "clarification_questions": ["Conflicting radius and diameter."],
            }
        elif "cylinder" in lower and "diameter 40 mm" in lower and "height" not in lower:
            payload = {
                "schema_version": "1.0",
                "status": "needs_clarification",
                "model_type": "cylinder",
                "units": "mm",
                "parameters": {"diameter": 40, "height": None},
                "material": "unspecified",
                "missing_parameters": ["height"],
                "clarification_questions": ["What should be the cylinder height (in mm)?"],
            }
        elif "cylinder" in lower and "diameter 30 mm" in lower and "height 40 mm" in lower:
            payload = {
                "schema_version": "1.0",
                "status": "ready",
                "model_type": "cylinder",
                "units": "mm",
                "parameters": {"diameter": 30, "height": 40},
                "material": "unspecified",
                "missing_parameters": [],
                "clarification_questions": [],
            }
        elif "cylinder" in lower and "radius 20 mm" in lower and "height 50 mm" in lower:
            payload = {
                "schema_version": "1.0",
                "status": "ready",
                "model_type": "cylinder",
                "units": "mm",
                "parameters": {"radius": 20, "height": 50},
                "material": "unspecified",
                "missing_parameters": [],
                "clarification_questions": [],
            }
        elif "0.1 m" in lower and "60 mm" in lower and "0.5 cm" in lower:
            payload = {
                "schema_version": "1.0",
                "status": "ready",
                "model_type": "rectangular_plate",
                "units": "mm",
                "parameters": {"length": 100, "width": 60, "thickness": 5},
                "material": "unspecified",
                "missing_parameters": [],
                "clarification_questions": [],
            }
        elif "4 inches" in lower and "2 inches" in lower and "0.25 inches" in lower:
            payload = {
                "schema_version": "1.0",
                "status": "ready",
                "model_type": "rectangular_plate",
                "units": "in",
                "parameters": {"length": 4, "width": 2, "thickness": 0.25},
                "material": "unspecified",
                "missing_parameters": [],
                "clarification_questions": [],
            }
        elif "10 cm" in lower and "6 cm" in lower and "0.5 cm" in lower:
            payload = {
                "schema_version": "1.0",
                "status": "ready",
                "model_type": "rectangular_plate",
                "units": "cm",
                "parameters": {"length": 10, "width": 6, "thickness": 0.5},
                "material": "unspecified",
                "missing_parameters": [],
                "clarification_questions": [],
            }
        elif "-5" in lower:
            payload = {
                "schema_version": "1.0",
                "status": "invalid",
                "model_type": "rectangular_plate",
                "units": "mm",
                "parameters": {"length": 100, "width": 60, "thickness": -5},
                "material": "unspecified",
                "missing_parameters": [],
                "clarification_questions": [],
            }
        elif "135 mm" in lower and "75 mm" in lower and "7 mm" in lower:
            payload = {
                "schema_version": "1.0",
                "status": "ready",
                "model_type": "rectangular_plate",
                "units": "mm",
                "parameters": {"length": 135, "width": 75, "thickness": 7},
                "material": "unspecified",
                "missing_parameters": [],
                "clarification_questions": [],
            }
        elif "100 mm" in lower and "60 mm" in lower and "5 mm" in lower and "rectangular plate" in lower:
            payload = {
                "schema_version": "1.0",
                "status": "ready",
                "model_type": "rectangular_plate",
                "units": "mm",
                "parameters": {"length": 100, "width": 60, "thickness": 5},
                "material": "unspecified",
                "missing_parameters": [],
                "clarification_questions": [],
            }
        elif "length 100, width 60 and thickness 5" in lower:
            payload = {
                "schema_version": "1.0",
                "status": "ready",
                "model_type": "rectangular_plate",
                "units": "mm",
                "parameters": {"length": 100, "width": 60, "thickness": 5},
                "material": "unspecified",
                "missing_parameters": [],
                "clarification_questions": [],
            }
        elif "120 mm" in lower and "80 mm" in lower and "15 mm" in lower:
            payload = {
                "schema_version": "1.0",
                "status": "ready",
                "model_type": "mounting_plate",
                "units": "mm",
                "parameters": {
                    "length": 120,
                    "width": 80,
                    "thickness": 8,
                    "hole_diameter": 10,
                    "hole_count": 4,
                    "edge_offset": 15,
                },
                "material": "steel",
                "missing_parameters": [],
                "clarification_questions": [],
            }
        elif "four holes" in lower and "8 mm" in lower and "10 mm" not in lower:
            payload = {
                "schema_version": "1.0",
                "status": "needs_clarification",
                "model_type": "mounting_plate",
                "units": "mm",
                "parameters": {
                    "length": 100,
                    "width": 60,
                    "thickness": 5,
                    "hole_diameter": 8,
                    "hole_count": 4,
                    "edge_offset": None,
                },
                "material": "unspecified",
                "missing_parameters": ["edge_offset"],
                "clarification_questions": ["Where should the holes be positioned (edge offset in mm)?"],
            }
        elif "length 100 mm and width 60 mm" in lower and "thickness" not in lower:
            payload = {
                "schema_version": "1.0",
                "status": "needs_clarification",
                "model_type": "rectangular_plate",
                "units": "mm",
                "parameters": {"length": 100, "width": 60, "thickness": None},
                "material": "unspecified",
                "missing_parameters": ["thickness"],
                "clarification_questions": ["What should be the thickness of the plate (in mm)?"],
            }
        else:
            payload = {
                "schema_version": "1.0",
                "status": "ready",
                "model_type": "mounting_plate",
                "units": "mm",
                "parameters": {
                    "length": 100,
                    "width": 60,
                    "thickness": 5,
                    "hole_diameter": 8,
                    "hole_count": 4,
                    "edge_offset": 10,
                },
                "material": "aluminium",
                "missing_parameters": [],
                "clarification_questions": [],
            }

        return {
            "provider": self.provider_name,
            "model": self.model_name,
            "is_mock": True,
            "raw_text": json.dumps(payload),
            "parsed_json": payload,
            "latency_ms": (time.perf_counter() - started) * 1000.0,
        }

    async def agenerate_structured_json(
        self,
        prompt: str,
        system_instruction: str,
        response_schema: type[Any] | None = None,
        images: list[bytes] | None = None,
    ) -> dict[str, Any]:
        return self.generate_structured_json(prompt, system_instruction, response_schema, images=images)


def get_ai_provider(
    provider_name: str | None = None,
    settings: Settings | None = None,
) -> AIProvider:
    """Resolve the explicitly configured AI provider without silently switching providers."""
    resolved_settings = settings or get_settings()
    selected = (provider_name or resolved_settings.ai_provider or "gemini").strip().lower()

    if selected == "gemini":
        return GeminiService(settings=resolved_settings)
    if selected == "ollama":
        return OllamaService(settings=resolved_settings)
    if selected == "mock":
        return MockAIProvider()

    raise ValueError(
        f"Unsupported AI_PROVIDER '{selected}'. Expected 'gemini', 'ollama', or 'mock'."
    )
