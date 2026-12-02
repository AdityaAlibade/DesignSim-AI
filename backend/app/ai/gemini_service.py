"""Google Gemini API integration via the official google-genai SDK."""

import json
from typing import Any
from google import genai
from google.genai import types

from app.config import Settings, get_settings


class GeminiConfigurationError(RuntimeError):
    """Raised when GEMINI_API_KEY or GEMINI_MODEL is missing."""


class GeminiService:
    """Thin wrapper around google-genai configured strictly via environment variables."""

    def __init__(self, settings: Settings | None = None) -> None:
        self._settings = settings or get_settings()

    @property
    def is_configured(self) -> bool:
        return self._settings.is_gemini_configured

    def _create_client(self) -> genai.Client:
        if not self._settings.gemini_api_key:
            raise GeminiConfigurationError("GEMINI_API_KEY is not configured.")
        if not self._settings.gemini_model:
            raise GeminiConfigurationError("GEMINI_MODEL is not configured.")
        return genai.Client(api_key=self._settings.gemini_api_key)

    def check_connectivity(self) -> dict[str, Any]:
        """Verify Gemini configuration and run a minimal connectivity check."""
        if not self.is_configured:
            return {
                "connected": False,
                "reason": "Missing GEMINI_API_KEY or GEMINI_MODEL environment variable.",
            }

        client = self._create_client()
        response = client.models.generate_content(
            model=self._settings.gemini_model,
            contents="Reply with the single word: OK",
        )
        return {
            "connected": True,
            "model": self._settings.gemini_model,
            "response": (response.text or "").strip(),
        }

    def generate_json(self, prompt: str, system_instruction: str, response_schema: type[Any] | None = None) -> dict[str, Any]:
        """Generate structured JSON from Gemini using the configured model."""
        client = self._create_client()

        config_kwargs: dict[str, Any] = {
            "system_instruction": system_instruction,
            "response_mime_type": "application/json",
            "temperature": 0.1,
        }
        if response_schema is not None:
            config_kwargs["response_schema"] = response_schema

        response = client.models.generate_content(
            model=self._settings.gemini_model,
            contents=prompt,
            config=types.GenerateContentConfig(**config_kwargs),
        )

        raw_text = (response.text or "").strip()
        if not raw_text:
            raise ValueError("Gemini returned an empty response.")

        return json.loads(raw_text)

