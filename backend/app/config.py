"""Centralized environment-based configuration using Pydantic Settings."""

from functools import lru_cache
from pathlib import Path
from pydantic import AliasChoices, Field, field_validator
from pydantic_settings import BaseSettings, SettingsConfigDict

BACKEND_DIR = Path(__file__).resolve().parents[1]
DEFAULT_ENV_FILE = BACKEND_DIR / ".env"
DEFAULT_SQLITE_URL = "sqlite:///./data/designsim.db"


class Settings(BaseSettings):
    """Runtime configuration for the DesignSim AI backend."""

    model_config = SettingsConfigDict(
        env_file=str(DEFAULT_ENV_FILE),
        env_file_encoding="utf-8",
        extra="ignore",
        case_sensitive=False,
    )

    app_name: str = Field(default="DesignSim AI Backend")
    app_version: str = Field(default="0.1.0")
    app_env: str = Field(default="development")
    backend_host: str = Field(default="127.0.0.1")
    backend_port: int = Field(default=8000, ge=1, le=65535)
    log_level: str = Field(default="INFO")
    max_upload_size_mb: int = Field(default=10, ge=1, le=100)
    database_url: str = Field(default=DEFAULT_SQLITE_URL)

    ai_provider: str = Field(default="gemini")
    gemini_api_key: str = Field(default="")
    gemini_model: str = Field(default="")
    ollama_base_url: str = Field(default="http://127.0.0.1:11434")
    ollama_model: str = Field(default="")
    ollama_keep_alive: str = Field(default="10m")
    ai_connect_timeout_seconds: int = Field(default=10, ge=1, le=60)
    ai_timeout_seconds: int = Field(
        default=180,
        ge=1,
        le=600,
        validation_alias=AliasChoices("ai_timeout_seconds", "ai_inference_timeout_seconds"),
    )
    generation_deadline_seconds: int = Field(default=210, ge=5, le=600)
    ai_debug_logging: bool = Field(default=False)

    @field_validator("ai_provider", mode="before")
    @classmethod
    def _normalize_provider(cls, value: object) -> str:
        text = str(value or "gemini").strip().lower()
        return text or "gemini"

    @field_validator("log_level", mode="before")
    @classmethod
    def _normalize_log_level(cls, value: object) -> str:
        level = str(value or "INFO").strip().upper()
        allowed = {"CRITICAL", "ERROR", "WARNING", "INFO", "DEBUG"}
        if level not in allowed:
            raise ValueError(f"LOG_LEVEL must be one of {sorted(allowed)} (got '{level}').")
        return level

    @field_validator("gemini_api_key", "gemini_model", "ollama_base_url", "ollama_model", mode="before")
    @classmethod
    def _strip_string(cls, value: object) -> str:
        return str(value or "").strip()

    @property
    def host(self) -> str:
        return self.backend_host

    @property
    def port(self) -> int:
        return self.backend_port

    @property
    def is_gemini_configured(self) -> bool:
        """Return True when both a Gemini API key and model name are provided."""
        return bool(self.gemini_api_key and self.gemini_model)

    @property
    def is_ollama_configured(self) -> bool:
        """Return True when an Ollama base URL and model identifier are provided."""
        return bool(self.ollama_base_url and self.ollama_model)

    def resolve_sqlite_path(self) -> Path:
        """Resolve configured SQLite DATABASE_URL deterministically relative to backend/."""
        raw = (self.database_url or DEFAULT_SQLITE_URL).strip()
        if raw.startswith("sqlite:///"):
            sub = raw[len("sqlite:///") :]
            candidate = Path(sub)
            return candidate if candidate.is_absolute() else (BACKEND_DIR / candidate).resolve()
        candidate = Path(raw)
        return candidate if candidate.is_absolute() else (BACKEND_DIR / candidate).resolve()


@lru_cache(maxsize=1)
def get_cached_settings() -> Settings:
    return Settings()


def get_settings() -> Settings:
    """Return current Settings loaded from environment and .env."""
    return Settings()
