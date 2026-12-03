"""Google Gemini API integration via the official google-genai SDK."""

import json
import time
from typing import Any
from google import genai
from google.genai import errors as genai_errors
from google.genai import types
import httpx

from app.config import Settings, get_settings


class GeminiConfigurationError(RuntimeError):
    """Raised when GEMINI_API_KEY or GEMINI_MODEL is missing."""


class GeminiProviderError(RuntimeError):
    """Raised when Gemini API requests fail, time out, or return malformed payloads."""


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


class GeminiService:
    """Thin wrapper around google-genai configured strictly via environment variables."""

    provider_name: str = "gemini"
    supports_vision: bool = True

    def __init__(self, settings: Settings | None = None) -> None:
        self._settings = settings or get_settings()

    @property
    def is_configured(self) -> bool:
        return self._settings.is_gemini_configured

    @property
    def model_name(self) -> str:
        return self._settings.gemini_model

    def _create_client(self) -> genai.Client:
        if not self._settings.gemini_api_key:
            raise GeminiConfigurationError("GEMINI_API_KEY is not configured.")
        if not self._settings.gemini_model:
            raise GeminiConfigurationError("GEMINI_MODEL is not configured.")

        timeout_ms = max(1, self._settings.ai_timeout_seconds) * 1000
        return genai.Client(
            api_key=self._settings.gemini_api_key,
            http_options=types.HttpOptions(timeout=timeout_ms),
        )

    def check_connectivity(self) -> dict[str, Any]:
        """Verify Gemini configuration and run a minimal connectivity check."""
        if not self.is_configured:
            return {
                "connected": False,
                "provider": self.provider_name,
                "model": self._settings.gemini_model,
                "reason": "Missing GEMINI_API_KEY or GEMINI_MODEL environment variable.",
            }

        try:
            client = self._create_client()
            response = client.models.generate_content(
                model=self._settings.gemini_model,
                contents="Reply with the single word: OK",
            )
            return {
                "connected": True,
                "provider": self.provider_name,
                "model": self._settings.gemini_model,
                "response": (response.text or "").strip(),
            }
        except (genai_errors.APIError, httpx.TimeoutException, TimeoutError, Exception) as exc:
            return {
                "connected": False,
                "provider": self.provider_name,
                "model": self._settings.gemini_model,
                "reason": f"Gemini connectivity check failed: {type(exc).__name__}",
            }

    def generate_json(
        self,
        prompt: str,
        system_instruction: str,
        response_schema: type[Any] | None = None,
    ) -> dict[str, Any]:
        """Generate structured JSON dictionary from Gemini."""
        client = self._create_client()

        config_kwargs: dict[str, Any] = {
            "system_instruction": system_instruction,
            "response_mime_type": "application/json",
            "temperature": 0.1,
        }
        if response_schema is not None:
            config_kwargs["response_schema"] = response_schema

        try:
            response = client.models.generate_content(
                model=self._settings.gemini_model,
                contents=prompt,
                config=types.GenerateContentConfig(**config_kwargs),
            )
        except genai_errors.APIError as exc:
            status_code = getattr(exc, "code", None)
            if status_code in (401, 403):
                raise GeminiProviderError("Gemini authentication failed; verify GEMINI_API_KEY.") from exc
            if status_code == 429:
                raise GeminiProviderError("Gemini quota or rate limit exceeded.") from exc
            raise GeminiProviderError(f"Gemini API error (code={status_code}): {exc}") from exc
        except (httpx.TimeoutException, TimeoutError) as exc:
            raise GeminiProviderError("Gemini request timed out.") from exc
        except Exception as exc:
            raise GeminiProviderError(f"Gemini request failed: {exc}") from exc

        raw_text = _strip_json_fences(response.text or "")
        if not raw_text:
            raise GeminiProviderError("Gemini returned an empty response.")

        try:
            parsed = json.loads(raw_text)
        except json.JSONDecodeError as exc:
            raise GeminiProviderError(f"Gemini returned malformed JSON: {exc}") from exc

        if not isinstance(parsed, dict):
            raise GeminiProviderError("Gemini JSON response must be a JSON object.")

        return parsed

    def generate_structured_json(
        self,
        prompt: str,
        system_instruction: str,
        response_schema: type[Any] | None = None,
    ) -> dict[str, Any]:
        """Generate normalized provider result with parsed JSON and timing metadata."""
        started = time.perf_counter()
        parsed = self.generate_json(prompt, system_instruction, response_schema)
        elapsed_ms = (time.perf_counter() - started) * 1000.0
        return {
            "provider": self.provider_name,
            "model": self._settings.gemini_model,
            "is_mock": False,
            "raw_text": json.dumps(parsed),
            "parsed_json": parsed,
            "latency_ms": elapsed_ms,
        }
