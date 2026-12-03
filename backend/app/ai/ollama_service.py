"""Local Ollama provider integration via the official ollama Python SDK."""

import json
import time
from typing import Any
import httpx
import ollama

from app.config import Settings, get_settings


class OllamaConfigurationError(RuntimeError):
    """Raised when OLLAMA_BASE_URL or OLLAMA_MODEL is missing."""


class OllamaProviderError(RuntimeError):
    """Raised when Ollama is unreachable, the model is missing, or output is invalid."""


def _strip_json_fences(raw_text: str) -> str:
    text = raw_text.strip()
    if text.startswith("```"):
        lines = text.splitlines()
        if lines and lines[0].startswith("```"):
            lines = lines[1:]
        if lines and lines[-1].strip() == "```":
            lines = lines[:-1]
        text = "\n".join(lines).strip()
    return text


class OllamaService:
    """Wrapper around a local Ollama daemon using normalized provider outputs."""

    provider_name: str = "ollama"

    def __init__(self, settings: Settings | None = None) -> None:
        self._settings = settings or get_settings()

    @property
    def is_configured(self) -> bool:
        return self._settings.is_ollama_configured

    @property
    def model_name(self) -> str:
        return self._settings.ollama_model

    def _create_client(self) -> ollama.Client:
        if not self._settings.ollama_base_url:
            raise OllamaConfigurationError("OLLAMA_BASE_URL is not configured.")
        if not self._settings.ollama_model:
            raise OllamaConfigurationError("OLLAMA_MODEL is not configured.")
        return ollama.Client(
            host=self._settings.ollama_base_url,
            timeout=float(max(1, self._settings.ai_timeout_seconds)),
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
        try:
            client = self._create_client()
            info = client.show(self._settings.ollama_model)
            capabilities = getattr(info, "capabilities", None) or []
            return "vision" in [str(c).lower() for c in capabilities]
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
                "reason": "" if installed else f"Model '{self._settings.ollama_model}' is not installed locally.",
            }
        except (httpx.ConnectError, httpx.TimeoutException, ConnectionError, TimeoutError) as exc:
            return {
                "connected": False,
                "provider": self.provider_name,
                "model": self._settings.ollama_model,
                "reason": f"Ollama service unreachable at {self._settings.ollama_base_url}: {exc}",
            }
        except Exception as exc:
            return {
                "connected": False,
                "provider": self.provider_name,
                "model": self._settings.ollama_model,
                "reason": f"Ollama connectivity check failed: {exc}",
            }

    def generate_structured_json(
        self,
        prompt: str,
        system_instruction: str,
        response_schema: type[Any] | None = None,
    ) -> dict[str, Any]:
        """Send an engineering prompt to local Ollama and parse structured JSON."""
        client = self._create_client()
        started = time.perf_counter()

        schema_format: Literal_or_schema = "json"
        if response_schema is not None and hasattr(response_schema, "model_json_schema"):
            schema_format = response_schema.model_json_schema()

        try:
            response = client.chat(
                model=self._settings.ollama_model,
                messages=[
                    {"role": "system", "content": system_instruction},
                    {"role": "user", "content": prompt},
                ],
                format=schema_format,
                options={"temperature": 0.1},
                think=False,
            )
        except ollama.ResponseError as exc:
            if getattr(exc, "status_code", None) == 404:
                raise OllamaProviderError(
                    f"Ollama model '{self._settings.ollama_model}' is not installed locally."
                ) from exc
            raise OllamaProviderError(f"Ollama response error: {exc}") from exc
        except (httpx.TimeoutException, TimeoutError) as exc:
            raise OllamaProviderError("Ollama request timed out.") from exc
        except (httpx.ConnectError, ConnectionError) as exc:
            raise OllamaProviderError(
                f"Ollama service is unavailable at {self._settings.ollama_base_url}."
            ) from exc
        except Exception as exc:
            raise OllamaProviderError(f"Ollama request failed: {exc}") from exc

        message = getattr(response, "message", None)
        content = getattr(message, "content", "") if message is not None else ""
        raw_text = _strip_json_fences(content or "")
        if not raw_text:
            raise OllamaProviderError("Ollama returned an empty response.")

        try:
            parsed = json.loads(raw_text)
        except json.JSONDecodeError as exc:
            raise OllamaProviderError(f"Ollama returned malformed JSON: {exc}") from exc

        if not isinstance(parsed, dict):
            raise OllamaProviderError("Ollama JSON response must be a JSON object.")

        elapsed_ms = (time.perf_counter() - started) * 1000.0
        return {
            "provider": self.provider_name,
            "model": self._settings.ollama_model,
            "is_mock": False,
            "raw_text": raw_text,
            "parsed_json": parsed,
            "latency_ms": elapsed_ms,
        }


Literal_or_schema = str | dict[str, Any]
