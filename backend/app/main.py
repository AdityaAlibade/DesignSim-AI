"""FastAPI application entrypoint, request diagnostics middleware, and error handlers."""

from contextlib import asynccontextmanager
import logging
import time
import uuid
from fastapi import FastAPI, Request, status
from fastapi.exceptions import RequestValidationError
from fastapi.responses import JSONResponse

from app.api.routes import router
from app.config import get_settings
from app.db.database import DatabaseError, initialize_database
from app.schemas.responses import ErrorResponse


def _configure_logging(level_name: str) -> None:
    logging.basicConfig(
        level=getattr(logging, level_name.upper(), logging.INFO),
        format="%(asctime)s | %(levelname)s | %(name)s | %(message)s",
    )


@asynccontextmanager
async def lifespan(application: FastAPI):
    _ = application
    settings = get_settings()
    _configure_logging(settings.log_level)
    logger = logging.getLogger("designsim.app")
    logger.info(
        "Starting %s v%s (env=%s, provider=%s, model=%s)",
        settings.app_name,
        settings.app_version,
        settings.app_env,
        settings.ai_provider,
        settings.ollama_model if settings.ai_provider == "ollama" else settings.gemini_model,
    )
    try:
        schema_ver = initialize_database()
        logger.info("SQLite database initialized (schema_version=%d)", schema_ver)
    except DatabaseError as exc:
        logger.error("SQLite initialization warning: %s", exc)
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

    @application.middleware("http")
    async def request_diagnostics_middleware(request: Request, call_next):
        request_id = uuid.uuid4().hex[:10]
        started = time.perf_counter()
        response = await call_next(request)
        duration_ms = (time.perf_counter() - started) * 1000.0
        response.headers["X-Request-Id"] = request_id
        logging.getLogger("designsim.http").info(
            "request_id=%s method=%s path=%s status=%d duration_ms=%.1f",
            request_id,
            request.method,
            request.url.path,
            response.status_code,
            duration_ms,
        )
        return response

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
    return application


app = create_app()
