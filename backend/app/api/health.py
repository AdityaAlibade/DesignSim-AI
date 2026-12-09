"""Root and lightweight health-check endpoints independent of external AI inference."""

from fastapi import APIRouter
import httpx

from app.config import get_settings
from app.db.database import check_database_health
from app.schemas.responses import HealthResponse, RootResponse

router = APIRouter(tags=["System"])


def _probe_ollama_availability(base_url: str, configured_model: str) -> tuple[bool, str]:
    """Bounded, lightweight reachability probe against Ollama /api/tags without inference."""
    try:
        resp = httpx.get(f"{base_url.rstrip('/')}/api/tags", timeout=0.75)
        resp.raise_for_status()
        models = [m.get("name", "") for m in resp.json().get("models", []) if isinstance(m, dict)]
        if configured_model and configured_model not in models:
            return False, "model_not_installed"
        return True, "available"
    except Exception:
        return False, "unreachable"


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
    """Return backend availability and safe provider configuration/availability flags (no secrets or inference)."""
    settings = get_settings()
    provider = settings.ai_provider
    configured_model = (
        settings.ollama_model
        if provider == "ollama"
        else settings.gemini_model
        if provider == "gemini"
        else "deterministic-mock"
    )
    provider_configured = (
        settings.is_ollama_configured
        if provider == "ollama"
        else settings.is_gemini_configured
        if provider == "gemini"
        else provider == "mock"
    )

    if provider == "ollama":
        if not settings.is_ollama_configured:
            provider_available, provider_status = False, "not_configured"
        else:
            provider_available, provider_status = _probe_ollama_availability(
                settings.ollama_base_url, settings.ollama_model
            )
    elif provider == "gemini":
        provider_available = settings.is_gemini_configured
        provider_status = "configured" if provider_available else "not_configured"
    elif provider == "mock":
        provider_available, provider_status = True, "mock"
    else:
        provider_available, provider_status = False, "unknown_provider"

    db_connected, db_status, db_version = check_database_health()

    return HealthResponse(
        status="healthy" if db_connected else "degraded",
        service=settings.app_name,
        version=settings.app_version,
        ai_provider=provider,
        configured_model=configured_model,
        gemini_configured=bool(settings.gemini_api_key),
        gemini_model_configured=bool(settings.gemini_model),
        ollama_configured=settings.is_ollama_configured,
        provider_ready=provider_configured and bool(provider_available),
        provider_available=provider_available,
        provider_status=provider_status,
        database_connected=db_connected,
        database_status=db_status,
        database_schema_version=db_version,
        environment=settings.app_env,
    )
