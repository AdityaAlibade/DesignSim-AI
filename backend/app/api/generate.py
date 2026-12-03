"""Natural-language generation endpoint wired to Member 3's TextInterpreter and Day 3+ stubs."""

import logging
from fastapi import APIRouter, Depends, HTTPException, status
from fastapi.responses import JSONResponse

from app.ai.gemini_service import GeminiConfigurationError, GeminiProviderError
from app.ai.ollama_service import OllamaConfigurationError, OllamaProviderError
from app.ai.text_interpreter import TextInterpreter
from app.engineering.validator import validate_design_specification
from app.schemas.design import DesignSpecification
from app.schemas.requests import TextGenerationRequest
from app.schemas.responses import DesignResponse, ErrorResponse

logger = logging.getLogger("designsim.api.generate")

router = APIRouter(tags=["Generation"])


def get_text_interpreter() -> TextInterpreter:
    """FastAPI dependency factory for Member 3's TextInterpreter."""
    return TextInterpreter()


@router.post(
    "/generate/text",
    response_model=DesignResponse,
    responses={
        422: {"model": ErrorResponse},
        502: {"model": ErrorResponse},
        503: {"model": ErrorResponse},
    },
)
def generate_from_text(
    request: TextGenerationRequest,
    interpreter: TextInterpreter = Depends(get_text_interpreter),
) -> DesignResponse | JSONResponse:
    """
    Interpret a natural-language CAD prompt via Member 3's TextInterpreter,
    apply deterministic validation, and return the shared DesignResponse contract.
    """
    try:
        result = interpreter.interpret_text(request.prompt)
    except (
        GeminiConfigurationError,
        OllamaConfigurationError,
        GeminiProviderError,
        OllamaProviderError,
    ) as exc:
        logger.warning("AI provider unavailable during /generate/text: %s", type(exc).__name__)
        err = ErrorResponse(
            error_code="AI_PROVIDER_UNAVAILABLE",
            message="Configured AI provider is unavailable or failed to respond.",
            details=[str(exc)],
        )
        return JSONResponse(status_code=status.HTTP_503_SERVICE_UNAVAILABLE, content=err.model_dump())
    except ValueError as exc:
        logger.warning("Malformed AI output or invalid input during /generate/text: %s", exc)
        err = ErrorResponse(
            error_code="AI_INTERPRETATION_ERROR",
            message="AI response could not be validated against the shared CAD contract.",
            details=[str(exc)],
        )
        return JSONResponse(status_code=status.HTTP_502_BAD_GATEWAY, content=err.model_dump())

    spec: DesignSpecification = result.specification

    # Enforce deterministic validation so incomplete/invalid specs are never returned as "ready".
    if spec.status == "ready":
        validation = validate_design_specification(spec)
        if not validation.valid:
            spec = validation.specification.model_copy(
                update={
                    "status": "invalid",
                    "clarification_questions": validation.errors,
                }
            )

    return DesignResponse.model_validate(spec.model_dump())


@router.post("/generate/image", tags=["Planned (Days 2-6)"])
def generate_from_image_stub() -> None:
    raise HTTPException(
        status_code=status.HTTP_501_NOT_IMPLEMENTED,
        detail="Sketch-to-CAD endpoint (POST /generate/image) is scheduled for Day 3.",
    )


@router.post("/clarify", tags=["Planned (Days 2-6)"])
def clarify_stub() -> None:
    raise HTTPException(
        status_code=status.HTTP_501_NOT_IMPLEMENTED,
        detail="Clarification follow-up endpoint (POST /clarify) is scheduled for Day 3.",
    )


@router.post("/modify", tags=["Planned (Days 2-6)"])
def modify_stub() -> None:
    raise HTTPException(
        status_code=status.HTTP_501_NOT_IMPLEMENTED,
        detail="Conversational CAD editing endpoint (POST /modify) is scheduled for Day 4.",
    )
