"""Deterministic tests for Gemini, Ollama, CUDA recovery, capability gating, and Mock provider."""

from types import SimpleNamespace
from google.genai import errors as genai_errors
import httpx
import ollama
import pytest

from app.ai.gemini_service import GeminiConfigurationError, GeminiProviderError, GeminiService
from app.ai.ollama_service import OllamaConfigurationError, OllamaProviderError, OllamaService
from app.ai.provider_factory import MockAIProvider, get_ai_provider
from app.config import Settings


def test_provider_factory_selects_explicit_provider() -> None:
    gemini = get_ai_provider(settings=Settings(ai_provider="gemini"))
    ollama_svc = get_ai_provider(settings=Settings(ai_provider="ollama"))
    mock = get_ai_provider(settings=Settings(ai_provider="mock"))

    assert isinstance(gemini, GeminiService)
    assert isinstance(ollama_svc, OllamaService)
    assert isinstance(mock, MockAIProvider)

    with pytest.raises(ValueError, match="Unsupported AI_PROVIDER"):
        get_ai_provider(settings=Settings(ai_provider="invalid_provider"))


def test_gemini_error_handling_and_no_credential_leakage(monkeypatch: pytest.MonkeyPatch) -> None:
    unconfigured = GeminiService(settings=Settings(gemini_api_key="", gemini_model=""))
    assert unconfigured.is_configured is False
    with pytest.raises(GeminiConfigurationError, match="GEMINI_API_KEY"):
        unconfigured.generate_structured_json("prompt", "sys")

    secret_key = "SUPER-SECRET-GEMINI-KEY-12345"
    service = GeminiService(settings=Settings(gemini_api_key=secret_key, gemini_model="gemini-test"))

    class _MalformedModels:
        def generate_content(self, **kwargs):
            _ = kwargs
            return type("Resp", (), {"text": "{not-valid-json"})()

    monkeypatch.setattr(service, "_create_client", lambda: SimpleNamespace(models=_MalformedModels()))
    with pytest.raises(GeminiProviderError, match="malformed JSON") as exc_info:
        service.generate_structured_json("prompt", "sys")
    assert secret_key not in str(exc_info.value)

    class _AuthFailModels:
        def generate_content(self, **kwargs):
            _ = kwargs
            raise genai_errors.APIError(401, {"error": {"message": f"Invalid key {secret_key}"}}, None)

    monkeypatch.setattr(service, "_create_client", lambda: SimpleNamespace(models=_AuthFailModels()))
    with pytest.raises(GeminiProviderError, match="authentication failed") as auth_exc:
        service.generate_structured_json("prompt", "sys")
    assert secret_key not in str(auth_exc.value)

    class _RateLimitModels:
        def generate_content(self, **kwargs):
            _ = kwargs
            raise genai_errors.APIError(429, {"error": {"message": "Quota exceeded"}}, None)

    monkeypatch.setattr(service, "_create_client", lambda: SimpleNamespace(models=_RateLimitModels()))
    with pytest.raises(GeminiProviderError, match="rate limit"):
        service.generate_structured_json("prompt", "sys")


def test_ollama_errors_vision_gating_and_cuda_cpu_fallback(monkeypatch: pytest.MonkeyPatch) -> None:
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
        settings=Settings(ollama_base_url="http://127.0.0.1:11434", ollama_model="qwen2.5:3b"),
        max_retries=1,
    )
    monkeypatch.setattr(service, "_create_client", lambda: _UnreachableClient())

    conn = service.check_connectivity()
    assert conn["connected"] is False
    assert "unreachable" in conn["reason"].lower()

    with pytest.raises(OllamaProviderError, match="timed out"):
        service.generate_structured_json("prompt", "sys")

    # Vision gating on non-vision model
    monkeypatch.setattr(OllamaService, "supports_vision", property(lambda self: False))
    with pytest.raises(OllamaProviderError, match="does not support vision"):
        service.generate_structured_json("prompt", "sys", images=[b"fake-png"])

    # Missing model 404 handling
    class _MissingModelClient:
        def show(self, model):
            _ = model
            return SimpleNamespace(capabilities=["completion"])

        def chat(self, **kwargs):
            _ = kwargs
            raise ollama.ResponseError("model 'missing-model' not found", status_code=404)

    missing_svc = OllamaService(
        settings=Settings(ollama_base_url="http://127.0.0.1:11434", ollama_model="missing-model"),
    )
    monkeypatch.setattr(missing_svc, "_create_client", lambda: _MissingModelClient())
    with pytest.raises(OllamaProviderError, match="not installed locally"):
        missing_svc.generate_structured_json("prompt", "sys")

    # CUDA 0xc0000409 crash automatically triggers CPU fallback (num_gpu=0) cleanly
    seen_options: list[dict] = []

    class _CudaCrashThenCpuClient:
        def show(self, model):
            _ = model
            return SimpleNamespace(capabilities=["completion", "vision"])

        def chat(self, **kwargs):
            opts = dict(kwargs.get("options") or {})
            seen_options.append(opts)
            if opts.get("num_gpu") != 0:
                raise ollama.ResponseError(
                    "llama-server process has terminated: exit status 0xc0000409 CUDA error",
                    status_code=500,
                )
            return SimpleNamespace(message=SimpleNamespace(content='{"ok": true}'))

    cuda_svc = OllamaService(
        settings=Settings(ollama_base_url="http://127.0.0.1:11434", ollama_model="test-cuda-fallback-model"),
    )
    OllamaService._cpu_fallback_models.discard("test-cuda-fallback-model")
    monkeypatch.setattr(cuda_svc, "_create_client", lambda: _CudaCrashThenCpuClient())
    result = cuda_svc.generate_structured_json("prompt", "sys")
    assert result["parsed_json"] == {"ok": True}
    assert result["cpu_fallback"] is True
    assert len(seen_options) == 2
    assert seen_options[1].get("num_gpu") == 0
    OllamaService._cpu_fallback_models.discard("test-cuda-fallback-model")
