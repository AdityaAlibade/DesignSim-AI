"""AI observability, structured modification patch contracts, and redacted debug diagnostics."""

import logging
import re
from typing import Any, Literal
from pydantic import BaseModel, ConfigDict, Field

from app.config import get_settings

logger = logging.getLogger("designsim.ai.diagnostics")

_SECRET_REDACTION_PATTERNS: tuple[re.Pattern[str], ...] = (
    re.compile(r"AIza[0-9A-Za-z\-_]{10,}"),
    re.compile(r"Bearer\s+[A-Za-z0-9\-._~+/]+=*", re.IGNORECASE),
    re.compile(r"(api[_-]?key\s*[:=]\s*['\"]?)([^'\"\s]+)", re.IGNORECASE),
)


class ModificationPatch(BaseModel):
    """
    Internal structured patch contract returned by AI modification prompts
    and deterministically merged over an existing validated DesignSpecification.
    """

    model_config = ConfigDict(extra="forbid")

    operation: Literal["update_parameters", "clarify", "invalid", "unsupported"] = "update_parameters"
    changes: dict[str, float | int | None] = Field(default_factory=dict)
    relative_deltas: dict[str, float] = Field(default_factory=dict)
    percentage_deltas: dict[str, float] = Field(default_factory=dict)
    units: str = "mm"
    material: str | None = None
    hole_positions: list[dict[str, float]] | None = None
    reason: str | None = None
    clarification_questions: list[str] = Field(default_factory=list)


class AIInvocationTrace(BaseModel):
    """Structured per-call diagnostic metadata safe for logs without exposing secrets or raw image bytes."""

    request_id: str
    operation: str
    provider: str
    model: str
    latency_ms: float = 0.0
    parse_result: str = "unknown"
    schema_validation_result: str = "unknown"
    repair_attempts: int = 0
    final_status: str = "unknown"
    error: str | None = None


def redact_sensitive_text(text: str, max_len: int = 800) -> str:
    """Strip credential-like tokens and cap length for safe diagnostic logging."""
    cleaned = text or ""
    for pat in _SECRET_REDACTION_PATTERNS:
        cleaned = pat.sub("[REDACTED]", cleaned)
    if len(cleaned) > max_len:
        return cleaned[: max_len - 3] + "..."
    return cleaned


def emit_ai_diagnostic_log(
    trace: AIInvocationTrace,
    *,
    system_prompt: str | None = None,
    user_prompt: str | None = None,
    raw_response: str | None = None,
    final_spec: Any | None = None,
) -> None:
    """Emit concise structured INFO diagnostics and optional verbose redacted debug traces."""
    logger.info(
        "ai_trace request_id=%s op=%s provider=%s model=%s latency_ms=%.1f parse=%s schema=%s repairs=%d status=%s%s",
        trace.request_id,
        trace.operation,
        trace.provider,
        trace.model,
        trace.latency_ms,
        trace.parse_result,
        trace.schema_validation_result,
        trace.repair_attempts,
        trace.final_status,
        f" error={redact_sensitive_text(trace.error, 160)}" if trace.error else "",
    )

    try:
        settings = get_settings()
        debug_enabled = bool(settings.ai_debug_logging)
    except Exception:
        debug_enabled = False

    if debug_enabled:
        logger.debug(
            "ai_debug request_id=%s system_len=%d user_prompt=%r raw_response=%r final_spec=%r",
            trace.request_id,
            len(system_prompt or ""),
            redact_sensitive_text(user_prompt or "", 600),
            redact_sensitive_text(raw_response or "", 800),
            redact_sensitive_text(str(final_spec) if final_spec is not None else "", 800),
        )
