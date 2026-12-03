"""Google Gemini API integration via the official google-genai SDK."""

import asyncio
import json
import logging
import time
from typing import Any

from google import genai
from google.genai import errors as genai_errors
from google.genai import types
import httpx

from app.ai.json_parser import JsonParseError, parse_raw_json_object
from app.config import Settings, get_settings

logger = logging.getLogger("designsim.ai.gemini")


class GeminiConfigurationError(RuntimeError):
    """Raised when GEMINI_API_KEY or GEMINI_MODEL is missing."""


class GeminiProviderError(RuntimeError):
    """Raised when Gemini API requests fail, time out, or return malformed payloads."""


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

    @property
    def capabilities(self) -> dict[str, bool]:
        return {
            "text": True,
            "structured_json": True,
            "vision": self.supports_vision,
            "streaming": False,
        }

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
        images: list[bytes] | None = None,
    ) -> dict[str, Any]:
        """Generate structured JSON dictionary from Gemini (never leaks API credentials)."""
        client = self._create_client()

        config_kwargs: dict[str, Any] = {
            "system_instruction": system_instruction,
            "response_mime_type": "application/json",
            "temperature": 0.1,
        }
        if response_schema is not None:
            config_kwargs["response_schema"] = response_schema

        contents: Any = prompt
        if images:
            parts: list[Any] = [types.Part.from_bytes(data=img, mime_type="image/png") for img in images]
            parts.append(prompt)
            contents = parts

        try:
            response = client.models.generate_content(
                model=self._settings.gemini_model,
                contents=contents,
                config=types.GenerateContentConfig(**config_kwargs),
            )
        except genai_errors.APIError as exc:
            status_code = getattr(exc, "code", None)
            if status_code in (401, 403):
                raise GeminiProviderError("Gemini authentication failed; verify GEMINI_API_KEY.") from exc
            if status_code == 429:
                raise GeminiProviderError("Gemini quota or rate limit exceeded.") from exc
            if status_code == 404:
                raise GeminiProviderError(
                    f"Configured Gemini model '{self._settings.gemini_model}' is unavailable."
                ) from exc
            raise GeminiProviderError(f"Gemini API error (code={status_code}).") from exc
        except (httpx.TimeoutException, TimeoutError) as exc:
            raise GeminiProviderError("Gemini request timed out.") from exc
        except GeminiProviderError:
            raise
        except Exception as exc:
            raise GeminiProviderError(f"Gemini request failed ({type(exc).__name__}).") from exc

        raw_text = (getattr(response, "text", None) or "").strip()
        if not raw_text:
            raise GeminiProviderError("Gemini returned an empty response.")

        try:
            return parse_raw_json_object(raw_text)
        except JsonParseError as exc:
            raise GeminiProviderError(f"Gemini returned malformed JSON: {exc}") from exc

    def generate_structured_json(
        self,
        prompt: str,
        system_instruction: str,
        response_schema: type[Any] | None = None,
        images: list[bytes] | None = None,
    ) -> dict[str, Any]:
        """Generate normalized provider result with parsed JSON and timing metadata."""
        started = time.perf_counter()
        if images is not None:
            parsed = self.generate_json(
                prompt=prompt,
                system_instruction=system_instruction,
                response_schema=response_schema,
                images=images,
            )
        else:
            parsed = self.generate_json(
                prompt=prompt,
                system_instruction=system_instruction,
                response_schema=response_schema,
            )
        elapsed_ms = (time.perf_counter() - started) * 1000.0
        logger.info("gemini_success model=%s latency_ms=%.1f", self._settings.gemini_model, elapsed_ms)
        return {
            "provider": self.provider_name,
            "model": self._settings.gemini_model,
            "is_mock": False,
            "raw_text": json.dumps(parsed),
            "parsed_json": parsed,
            "latency_ms": elapsed_ms,
        }

    async def agenerate_structured_json(
        self,
        prompt: str,
        system_instruction: str,
        response_schema: type[Any] | None = None,
        images: list[bytes] | None = None,
    ) -> dict[str, Any]:
        """Asynchronous wrapper for Gemini structured JSON generation."""
        return await asyncio.to_thread(
            self.generate_structured_json,
            prompt,
            system_instruction,
            response_schema,
            images,
        )
