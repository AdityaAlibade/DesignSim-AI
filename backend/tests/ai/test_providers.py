"""Deterministic tests for Gemini, Ollama, and Mock provider selection and failures."""

import httpx
import pytest

from app.ai.gemini_service import GeminiConfigurationError, GeminiProviderError, GeminiService
from app.ai.ollama_service import OllamaConfigurationError, OllamaProviderError, OllamaService
from app.ai.provider_factory import MockAIProvider, get_ai_provider
from app.config import Settings


def test_provider_factory_selects_explicit_provider() -> None:
    gemini = get_ai_provider(settings=Settings(ai_provider="gemini"))
    ollama = get_ai_provider(settings=Settings(ai_provider="ollama"))
    mock = get_ai_provider(settings=Settings(ai_provider="mock"))

    assert isinstance(gemini, GeminiService)
    assert isinstance(ollama, OllamaService)
    assert isinstance(mock, MockAIProvider)

    with pytest.raises(ValueError, match="Unsupported AI_PROVIDER"):
        get_ai_provider(settings=Settings(ai_provider="invalid_provider"))


def test_gemini_missing_config_raises_clear_error() -> None:
    service = GeminiService(settings=Settings(gemini_api_key="", gemini_model=""))
    assert service.is_configured is False
    with pytest.raises(GeminiConfigurationError, match="GEMINI_API_KEY"):
        service.generate_structured_json("prompt", "sys")


def test_gemini_malformed_json_raises_provider_error(monkeypatch: pytest.MonkeyPatch) -> None:
    class _FakeModels:
        def generate_content(self, **kwargs):
            _ = kwargs
            return type("Resp", (), {"text": "{not-valid-json"})()

    class _FakeClient:
        models = _FakeModels()

    service = GeminiService(settings=Settings(gemini_api_key="fake-key", gemini_model="gemini-test"))
    monkeypatch.setattr(service, "_create_client", lambda: _FakeClient())

    with pytest.raises(GeminiProviderError, match="malformed JSON"):
        service.generate_structured_json("prompt", "sys")


def test_ollama_missing_config_and_unreachable_service(monkeypatch: pytest.MonkeyPatch) -> None:
    unconfigured = OllamaService(settings=Settings(ollama_base_url="http://127.0.0.1:11434", ollama_model=""))
    assert unconfigured.is_configured is False
    with pytest.raises(OllamaConfigurationError, match="OLLAMA_MODEL"):
        unconfigured.generate_structured_json("prompt", "sys")

    class _UnreachableClient:
        def list(self):
            raise httpx.ConnectError("Connection refused")

        def chat(self, **kwargs):
            _ = kwargs
            raise httpx.TimeoutException("Timed out")

    service = OllamaService(
        settings=Settings(ollama_base_url="http://127.0.0.1:11434", ollama_model="gemma4:latest")
    )
    monkeypatch.setattr(service, "_create_client", lambda: _UnreachableClient())

    conn = service.check_connectivity()
    assert conn["connected"] is False
    assert "unreachable" in conn["reason"].lower()

    with pytest.raises(OllamaProviderError, match="timed out"):
        service.generate_structured_json("prompt", "sys")
