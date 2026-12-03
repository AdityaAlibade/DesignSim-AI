"""FastAPI application entrypoint for DesignSim AI."""

from contextlib import asynccontextmanager
import logging
from fastapi import FastAPI, Request, status
from fastapi.exceptions import RequestValidationError
from fastapi.responses import JSONResponse

from app.api.planned import planned_router
from app.api.routes import router
from app.config import get_settings
from app.schemas.responses import ErrorResponse


def _configure_logging(level_name: str) -> None:
    logging.basicConfig(
        level=getattr(logging, level_name.upper(), logging.INFO),
        format="%(asctime)s | %(levelname)s | %(name)s | %(message)s",
    )


@asynccontextmanager
async def lifespan(application: FastAPI):
    settings = get_settings()
    _configure_logging(settings.log_level)
    logger = logging.getLogger("designsim.app")
    logger.info(
        "Starting %s v%s (env=%s, provider=%s)",
        settings.app_name,
        settings.app_version,
        settings.app_env,
        settings.ai_provider,
    )
    try:
        yield
    finally:
        logger.info("Shutting down %s", settings.app_name)


def create_app() -> FastAPI:
    """Build and configure the FastAPI application instance."""
    settings = get_settings()
    _configure_logging(settings.log_level)

    application = FastAPI(
        title=settings.app_name,
        version=settings.app_version,
        description="AI-powered natural-language and sketch-to-CAD backend for AutoCAD 2026.",
        docs_url="/docs",
        redoc_url="/redoc",
        lifespan=lifespan,
    )

    @application.exception_handler(RequestValidationError)
    async def validation_exception_handler(
        request: Request,
        exc: RequestValidationError,
    ) -> JSONResponse:
        _ = request
        details = [
            f"{'.'.join(str(loc) for loc in err.get('loc', ()))}: {err.get('msg', 'Invalid input')}"
            for err in exc.errors()
        ]
        payload = ErrorResponse(
            error_code="REQUEST_VALIDATION_ERROR",
            message="Request payload failed schema validation.",
            details=details,
        )
        return JSONResponse(
            status_code=status.HTTP_422_UNPROCESSABLE_CONTENT,
            content=payload.model_dump(),
        )

    @application.exception_handler(Exception)
    async def unhandled_exception_handler(request: Request, exc: Exception) -> JSONResponse:
        _ = request
        logging.getLogger("designsim.app").exception("Unhandled server exception: %s", type(exc).__name__)
        payload = ErrorResponse(
            error_code="INTERNAL_SERVER_ERROR",
            message="An unexpected internal error occurred.",
            details=[],
        )
        return JSONResponse(
            status_code=status.HTTP_500_INTERNAL_SERVER_ERROR,
            content=payload.model_dump(),
        )

    application.include_router(router)
    application.include_router(planned_router)
    return application


app = create_app()
