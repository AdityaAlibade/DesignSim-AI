"""Local Ollama provider integration with vision gating, bounded retries, and CUDA CPU fallback."""

import base64
import logging
import time
import uuid
from typing import Any

import httpx
import ollama

from app.ai.json_parser import JsonParseError, parse_raw_json_object, strip_json_fences
from app.config import Settings, get_settings

logger = logging.getLogger("designsim.ai.ollama")
LiteralOrSchema = str | dict[str, Any]

_CUDA_CRASH_MARKERS = (
    "0xc0000409",
    "cuda error",
    "shared object initialization failed",
    "llama-server process has terminated",
    "llama_init_from_model",
)


class OllamaConfigurationError(RuntimeError):
    """Raised when OLLAMA_BASE_URL or OLLAMA_MODEL is missing."""


class OllamaProviderError(RuntimeError):
    """Raised when Ollama is unreachable, the model is missing, or output is invalid."""


def _is_cuda_runner_crash(error_text: str) -> bool:
    lower = (error_text or "").lower()
    return any(marker in lower for marker in _CUDA_CRASH_MARKERS)


_VISION_OLLAMA_SCHEMA: dict[str, Any] = {
    "type": "object",
    "required": [
        "schema_version",
        "status",
        "model_type",
        "units",
        "parameters",
        "material",
        "missing_parameters",
        "clarification_questions",
    ],
    "additionalProperties": False,
    "properties": {
        "schema_version": {"type": "string", "enum": ["1.0"]},
        "status": {
            "type": "string",
            "enum": ["ready", "needs_clarification", "invalid", "unsupported", "error"],
        },
        "model_type": {
            "type": "string",
            "enum": [
                "mounting_plate",
                "rectangular_plate",
                "square_plate",
                "circular_plate",
                "box",
                "cylinder",
                "hollow_cylinder",
                "l_bracket",
                "circular_flange",
                "unsupported",
            ],
        },
        "units": {"type": "string", "enum": ["mm", "cm", "m", "in", "inch"]},
        "parameters": {"type": "object"},
        "material": {"type": "string"},
        "missing_parameters": {"type": "array", "items": {"type": "string"}},
        "clarification_questions": {"type": "array", "items": {"type": "string"}},
    },
}


_MODIFICATION_PATCH_OLLAMA_SCHEMA: dict[str, Any] = {
    "type": "object",
    "required": [
        "operation",
        "changes",
        "relative_deltas",
        "percentage_deltas",
        "units",
        "material",
        "reason",
        "clarification_questions",
    ],
    "additionalProperties": False,
    "properties": {
        "operation": {
            "type": "string",
            "enum": ["update_parameters", "clarify", "invalid", "unsupported"],
        },
        "changes": {"type": "object"},
        "relative_deltas": {"type": "object"},
        "percentage_deltas": {"type": "object"},
        "units": {"type": "string", "enum": ["mm", "cm", "m", "in", "inch"]},
        "material": {"type": ["string", "null"]},
        "hole_positions": {
            "type": ["array", "null"],
            "items": {
                "type": "object",
                "required": ["x", "y"],
                "additionalProperties": False,
                "properties": {
                    "x": {"type": "number"},
                    "y": {"type": "number"},
                },
            },
        },
        "reason": {"type": ["string", "null"]},
        "clarification_questions": {"type": "array", "items": {"type": "string"}},
    },
}


_COMPACT_PANEL_OLLAMA_SCHEMA: dict[str, Any] = {
    "type": "object",
    "required": ["component_type", "status", "name", "units", "material", "base", "cutouts", "hole_groups", "slot_patterns"],
    "additionalProperties": False,
    "properties": {
        "component_type": {"type": "string", "enum": ["control_panel", "mounting_panel", "ventilation_panel", "mounting_plate"]},
        "status": {"type": "string", "enum": ["ready", "needs_clarification", "invalid", "unsupported"]},
        "name": {"type": "string"},
        "units": {"type": "string", "enum": ["mm", "cm", "m", "in", "inch"]},
        "material": {"type": "string"},
        "base": {
            "type": ["object", "null"],
            "required": ["width", "height", "thickness"],
            "properties": {
                "width": {"type": "number"},
                "height": {"type": "number"},
                "thickness": {"type": "number"},
            },
        },
        "cutouts": {"type": "array", "items": {"type": "object"}},
        "hole_groups": {"type": "array", "items": {"type": "object"}},
        "slot_patterns": {"type": "array", "items": {"type": "object"}},
        "missing_parameters": {"type": "array", "items": {"type": "string"}},
        "clarification_questions": {"type": "array", "items": {"type": "string"}},
        "validation_errors": {"type": "array", "items": {"type": "string"}},
    },
}


_COMPACT_ENCLOSURE_OLLAMA_SCHEMA: dict[str, Any] = {
    "type": "object",
    "required": ["component_type", "status", "units", "material", "cabinet"],
    "additionalProperties": False,
    "properties": {
        "component_type": {"type": "string", "enum": ["electrical_enclosure"]},
        "status": {"type": "string", "enum": ["ready", "needs_clarification", "invalid", "unsupported"]},
        "name": {"type": "string"},
        "units": {"type": "string", "enum": ["mm", "cm", "m", "in", "inch"]},
        "material": {"type": "string"},
        "cabinet": {"type": ["object", "null"]},
        "door": {"type": ["object", "null"]},
        "hinges": {"type": ["object", "null"]},
        "lock_hole": {"type": ["object", "null"]},
        "missing_parameters": {"type": "array", "items": {"type": "string"}},
        "clarification_questions": {"type": "array", "items": {"type": "string"}},
        "validation_errors": {"type": "array", "items": {"type": "string"}},
    },
}


_COMPACT_MECHANICAL_OLLAMA_SCHEMA: dict[str, Any] = {
    "type": "object",
    "required": ["component_type", "status", "units", "material"],
    "additionalProperties": False,
    "properties": {
        "component_type": {
            "type": "string",
            "enum": [
                "hex_nut",
                "hex_bolt",
                "socket_head_cap_screw",
                "countersunk_screw",
                "flat_washer",
                "countersunk_washer",
                "spur_gear",
                "bearing_housing",
                "fastener_assembly",
            ],
        },
        "status": {"type": "string", "enum": ["ready", "needs_clarification", "invalid", "unsupported"]},
        "name": {"type": "string"},
        "units": {"type": "string", "enum": ["mm", "cm", "m", "in", "inch"]},
        "material": {"type": "string"},
        "standards_provenance": {"type": "string"},
        "standard_designation": {"type": ["string", "null"]},
        "parameters": {"type": "object"},
        "chamfer_distance": {"type": ["number", "null"]},
        "thread": {"type": ["object", "null"]},
        "gear": {"type": ["object", "null"]},
        "bearing_housing": {"type": ["object", "null"]},
        "assembly": {"type": ["object", "null"]},
        "missing_parameters": {"type": "array", "items": {"type": "string"}},
        "clarification_questions": {"type": "array", "items": {"type": "string"}},
        "validation_errors": {"type": "array", "items": {"type": "string"}},
    },
}


def _strict_ollama_schema(
    response_schema: type[Any] | None,
    has_images: bool = False,
) -> LiteralOrSchema:
    """
    Use compact flat JSON schemas for DesignSpecification, ModificationPatch, CompactPanelSpecification,
    CompactEnclosureSpecification, and CompactMechanicalSpecification so Ollama constrains enums cleanly.
    """
    schema_name = getattr(response_schema, "__name__", "")
    if schema_name == "ModificationPatch":
        return _MODIFICATION_PATCH_OLLAMA_SCHEMA
    if schema_name == "CompactPanelSpecification":
        return _COMPACT_PANEL_OLLAMA_SCHEMA
    if schema_name == "CompactEnclosureSpecification":
        return _COMPACT_ENCLOSURE_OLLAMA_SCHEMA
    if schema_name == "CompactMechanicalSpecification":
        return _COMPACT_MECHANICAL_OLLAMA_SCHEMA
    if schema_name == "DesignSpecification" or (has_images and response_schema is not None):
        return _VISION_OLLAMA_SCHEMA
    return "json"


class OllamaService:
    """Wrapper around local Ollama daemon with structured JSON, vision gating, and safe retries."""

    provider_name: str = "ollama"
    _cpu_fallback_models: set[str] = set()

    def __init__(self, settings: Settings | None = None, max_retries: int = 1) -> None:
        self._settings = settings or get_settings()
        self._max_retries = max(0, max_retries)
        self._cached_vision: dict[str, bool] = {}

    @property
    def is_configured(self) -> bool:
        return self._settings.is_ollama_configured

    @property
    def model_name(self) -> str:
        return self._settings.ollama_model

    @property
    def capabilities(self) -> dict[str, bool]:
        return {
            "text": True,
            "structured_json": True,
            "vision": self.supports_vision,
            "streaming": True,
        }

    def _build_timeout(self, read_seconds: float | None = None) -> httpx.Timeout:
        connect_s = float(max(1, min(60, getattr(self._settings, "ai_connect_timeout_seconds", 10))))
        read_s = float(max(1.0, read_seconds if read_seconds is not None else self._settings.ai_timeout_seconds))
        return httpx.Timeout(connect=connect_s, read=read_s, write=30.0, pool=connect_s)

    def _create_client(self, read_seconds: float | None = None) -> ollama.Client:
        if not self._settings.ollama_base_url:
            raise OllamaConfigurationError("OLLAMA_BASE_URL is not configured.")
        if not self._settings.ollama_model:
            raise OllamaConfigurationError("OLLAMA_MODEL is not configured.")
        return ollama.Client(
            host=self._settings.ollama_base_url,
            timeout=self._build_timeout(read_seconds),
        )

    def _create_async_client(self, read_seconds: float | None = None) -> ollama.AsyncClient:
        if not self._settings.ollama_base_url:
            raise OllamaConfigurationError("OLLAMA_BASE_URL is not configured.")
        if not self._settings.ollama_model:
            raise OllamaConfigurationError("OLLAMA_MODEL is not configured.")
        return ollama.AsyncClient(
            host=self._settings.ollama_base_url,
            timeout=self._build_timeout(read_seconds),
        )

    def _list_model_names(self, client: ollama.Client) -> list[str]:
        listed = client.list()
        models = getattr(listed, "models", None) or []
        names: list[str] = []
        for entry in models:
            name = getattr(entry, "model", None) or getattr(entry, "name", None)
            if name:
                names.append(str(name))
        return names

    @property
    def supports_vision(self) -> bool:
        """Inspect Ollama model capabilities rather than assuming vision support."""
        if not self.is_configured:
            return False
        model = self._settings.ollama_model
        if model in self._cached_vision:
            return self._cached_vision[model]
        try:
            client = self._create_client()
            info = client.show(model)
            capabilities = getattr(info, "capabilities", None) or []
            has_vision = "vision" in [str(c).lower() for c in capabilities]
            self._cached_vision[model] = has_vision
            return has_vision
        except Exception:
            return False

    def check_connectivity(self) -> dict[str, Any]:
        """Verify Ollama service reachability and configured model availability."""
        if not self.is_configured:
            return {
                "connected": False,
                "provider": self.provider_name,
                "model": self._settings.ollama_model,
                "reason": "Missing OLLAMA_BASE_URL or OLLAMA_MODEL environment variable.",
            }

        try:
            client = self._create_client()
            available = self._list_model_names(client)
            installed = self._settings.ollama_model in available
            return {
                "connected": installed,
                "provider": self.provider_name,
                "model": self._settings.ollama_model,
                "model_installed": installed,
                "available_models": available,
                "supports_vision": self.supports_vision if installed else False,
                "cpu_fallback_active": self._settings.ollama_model in self._cpu_fallback_models,
                "reason": "" if installed else f"Model '{self._settings.ollama_model}' is not installed locally.",
            }
        except (httpx.ConnectError, httpx.TimeoutException, ConnectionError, TimeoutError) as exc:
            return {
                "connected": False,
                "provider": self.provider_name,
                "model": self._settings.ollama_model,
                "reason": f"Ollama service unreachable at {self._settings.ollama_base_url}: {type(exc).__name__}",
            }
        except Exception as exc:
            return {
                "connected": False,
                "provider": self.provider_name,
                "model": self._settings.ollama_model,
                "reason": f"Ollama connectivity check failed: {type(exc).__name__}",
            }

    def _build_chat_kwargs(
        self,
        prompt: str,
        system_instruction: str,
        response_schema: type[Any] | None,
        images: list[bytes] | None,
        force_cpu: bool,
    ) -> dict[str, Any]:
        schema_format: LiteralOrSchema = _strict_ollama_schema(
            response_schema, has_images=bool(images)
        )

        user_message: dict[str, Any] = {"role": "user", "content": prompt}
        if images:
            if not self.supports_vision:
                raise OllamaProviderError(
                    f"Configured Ollama model '{self._settings.ollama_model}' does not support vision input."
                )
            user_message["images"] = [base64.b64encode(img).decode("ascii") for img in images]

        num_predict = 512 if (response_schema is not None and not images) else 1536
        options: dict[str, Any] = {"temperature": 0.1, "num_predict": num_predict}
        if force_cpu or self._settings.ollama_model in self._cpu_fallback_models:
            options["num_gpu"] = 0

        return {
            "model": self._settings.ollama_model,
            "messages": [
                {"role": "system", "content": system_instruction},
                user_message,
            ],
            "format": schema_format,
            "options": options,
            "think": False,
            "keep_alive": self._settings.ollama_keep_alive,
        }

    def _parse_chat_response(
        self,
        response: Any,
        request_id: str,
        started: float,
        retries_used: int,
        used_cpu_fallback: bool,
    ) -> dict[str, Any]:
        message = getattr(response, "message", None)
        content = getattr(message, "content", "") if message is not None else ""
        raw_text = strip_json_fences(content or "")
        if not raw_text:
            raise OllamaProviderError("Ollama returned an empty response.")

        try:
            parsed = parse_raw_json_object(raw_text)
        except JsonParseError as exc:
            raise OllamaProviderError(f"Ollama returned malformed JSON: {exc}") from exc

        elapsed_ms = (time.perf_counter() - started) * 1000.0
        logger.info(
            "ollama_success request_id=%s model=%s status=200 latency_ms=%.1f retries=%d cpu_fallback=%s",
            request_id,
            self._settings.ollama_model,
            elapsed_ms,
            retries_used,
            used_cpu_fallback,
        )
        return {
            "provider": self.provider_name,
            "model": self._settings.ollama_model,
            "is_mock": False,
            "raw_text": raw_text,
            "parsed_json": parsed,
            "latency_ms": elapsed_ms,
            "request_id": request_id,
            "cpu_fallback": used_cpu_fallback,
        }

    def generate_structured_json(
        self,
        prompt: str,
        system_instruction: str,
        response_schema: type[Any] | None = None,
        images: list[bytes] | None = None,
    ) -> dict[str, Any]:
        """Send an engineering prompt (and optional images) to Ollama with CUDA crash recovery."""
        client = self._create_client()
        request_id = uuid.uuid4().hex[:10]
        started = time.perf_counter()
        force_cpu = self._settings.ollama_model in self._cpu_fallback_models
        retries_used = 0

        for attempt in range(self._max_retries + 2):
            chat_kwargs = self._build_chat_kwargs(
                prompt=prompt,
                system_instruction=system_instruction,
                response_schema=response_schema,
                images=images,
                force_cpu=force_cpu,
            )
            try:
                response = client.chat(**chat_kwargs)
                return self._parse_chat_response(
                    response=response,
                    request_id=request_id,
                    started=started,
                    retries_used=retries_used,
                    used_cpu_fallback=force_cpu,
                )
            except ollama.ResponseError as exc:
                status_code = getattr(exc, "status_code", None)
                if status_code == 404:
                    raise OllamaProviderError(
                        f"Ollama model '{self._settings.ollama_model}' is not installed locally."
                    ) from exc
                if not force_cpu and _is_cuda_runner_crash(str(exc)):
                    logger.warning(
                        "ollama_cuda_fallback request_id=%s model=%s reason=cuda_runner_crash_retrying_cpu",
                        request_id,
                        self._settings.ollama_model,
                    )
                    self._cpu_fallback_models.add(self._settings.ollama_model)
                    force_cpu = True
                    retries_used += 1
                    continue
                if status_code in (429, 500, 502, 503, 504) and retries_used < self._max_retries:
                    retries_used += 1
                    continue
                logger.warning(
                    "ollama_error request_id=%s model=%s status=%s error_category=response_error",
                    request_id,
                    self._settings.ollama_model,
                    status_code,
                )
                raise OllamaProviderError(f"Ollama response error: {exc}") from exc
            except (httpx.TimeoutException, TimeoutError) as exc:
                elapsed = time.perf_counter() - started
                logger.warning(
                    "ollama_timeout request_id=%s model=%s retries=%d elapsed_s=%.1f timeout_s=%d",
                    request_id,
                    self._settings.ollama_model,
                    retries_used,
                    elapsed,
                    self._settings.ai_timeout_seconds,
                )
                raise OllamaProviderError(
                    f"Ollama inference timed out after {elapsed:.1f}s (configured AI timeout: {self._settings.ai_timeout_seconds}s)."
                ) from exc
            except (httpx.ConnectError, ConnectionError) as exc:
                if retries_used < self._max_retries:
                    retries_used += 1
                    continue
                raise OllamaProviderError(
                    f"Ollama service is unavailable at {self._settings.ollama_base_url}."
                ) from exc
            except OllamaProviderError:
                raise
            except Exception as exc:
                raise OllamaProviderError(f"Ollama request failed: {exc}") from exc

        raise OllamaProviderError("Ollama request exhausted retries.")

    async def agenerate_structured_json(
        self,
        prompt: str,
        system_instruction: str,
        response_schema: type[Any] | None = None,
        images: list[bytes] | None = None,
    ) -> dict[str, Any]:
        """Asynchronous counterpart using ollama.AsyncClient with CUDA crash recovery."""
        client = self._create_async_client()
        request_id = uuid.uuid4().hex[:10]
        started = time.perf_counter()
        force_cpu = self._settings.ollama_model in self._cpu_fallback_models
        retries_used = 0

        for _ in range(self._max_retries + 2):
            chat_kwargs = self._build_chat_kwargs(
                prompt=prompt,
                system_instruction=system_instruction,
                response_schema=response_schema,
                images=images,
                force_cpu=force_cpu,
            )
            try:
                response = await client.chat(**chat_kwargs)
                return self._parse_chat_response(
                    response=response,
                    request_id=request_id,
                    started=started,
                    retries_used=retries_used,
                    used_cpu_fallback=force_cpu,
                )
            except ollama.ResponseError as exc:
                status_code = getattr(exc, "status_code", None)
                if status_code == 404:
                    raise OllamaProviderError(
                        f"Ollama model '{self._settings.ollama_model}' is not installed locally."
                    ) from exc
                if not force_cpu and _is_cuda_runner_crash(str(exc)):
                    self._cpu_fallback_models.add(self._settings.ollama_model)
                    force_cpu = True
                    retries_used += 1
                    continue
                if status_code in (429, 500, 502, 503, 504) and retries_used < self._max_retries:
                    retries_used += 1
                    continue
                raise OllamaProviderError(f"Ollama response error: {exc}") from exc
            except (httpx.TimeoutException, TimeoutError) as exc:
                elapsed = time.perf_counter() - started
                raise OllamaProviderError(
                    f"Ollama async inference timed out after {elapsed:.1f}s (configured AI timeout: {self._settings.ai_timeout_seconds}s)."
                ) from exc
            except (httpx.ConnectError, ConnectionError) as exc:
                if retries_used < self._max_retries:
                    retries_used += 1
                    continue
                raise OllamaProviderError(
                    f"Ollama service is unavailable at {self._settings.ollama_base_url}."
                ) from exc
            except OllamaProviderError:
                raise
            except Exception as exc:
                raise OllamaProviderError(f"Ollama request failed: {exc}") from exc

        raise OllamaProviderError("Ollama async request exhausted retries.")
