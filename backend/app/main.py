"""FastAPI application entrypoint for DesignSim AI."""

from fastapi import FastAPI

from app.api.planned import planned_router
from app.api.routes import router
from app.config import get_settings


def create_app() -> FastAPI:
    """Build and configure the FastAPI application instance."""
    settings = get_settings()
    application = FastAPI(
        title=settings.app_name,
        version=settings.app_version,
        description="AI-powered natural-language and sketch-to-CAD backend for AutoCAD 2026.",
        docs_url="/docs",
        redoc_url="/redoc",
    )
    application.include_router(router)
    application.include_router(planned_router)
    return application


app = create_app()

