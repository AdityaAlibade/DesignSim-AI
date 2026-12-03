"""Root and lightweight health-check endpoints independent of external AI inference."""

from fastapi import APIRouter

from app.config import get_settings
from app.schemas.responses import HealthResponse, RootResponse

router = APIRouter(tags=["System"])


@router.get("/", response_model=RootResponse)
def read_root() -> RootResponse:
    """Return service metadata and discovery links."""
    settings = get_settings()
    return RootResponse(
        service=settings.app_name,
        version=settings.app_version,
        status="running",
        docs_url="/docs",
        health_url="/health",
    )


@router.get("/health", response_model=HealthResponse)
def health_check() -> HealthResponse:
    """Return backend availability and safe provider configuration flags (no secrets or heavy model load)."""
    settings = get_settings()
    provider = settings.ai_provider
    configured_model = (
        settings.ollama_model
        if provider == "ollama"
        else settings.gemini_model
        if provider == "gemini"
        else "deterministic-mock"
    )
    provider_ready = (
        settings.is_ollama_configured
        if provider == "ollama"
        else settings.is_gemini_configured
        if provider == "gemini"
        else provider == "mock"
    )

    return HealthResponse(
        status="healthy",
        service=settings.app_name,
        version=settings.app_version,
        ai_provider=provider,
        configured_model=configured_model,
        gemini_configured=bool(settings.gemini_api_key),
        gemini_model_configured=bool(settings.gemini_model),
        ollama_configured=settings.is_ollama_configured,
        provider_ready=provider_ready,
        environment=settings.app_env,
    )
