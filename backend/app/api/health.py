"""Root and health-check endpoints independent of external AI availability."""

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
    """Return backend process health and provider configuration flags (no secrets exposed)."""
    settings = get_settings()
    return HealthResponse(
        status="healthy",
        service=settings.app_name,
        version=settings.app_version,
        ai_provider=settings.ai_provider,
        gemini_configured=bool(settings.gemini_api_key),
        gemini_model_configured=bool(settings.gemini_model),
        ollama_configured=settings.is_ollama_configured,
    )
