"""Application configuration loaded from environment variables."""

from dataclasses import dataclass
import os
from dotenv import load_dotenv

load_dotenv()


def _parse_int(value: str | None, default: int) -> int:
    try:
        return int(value) if value is not None and value.strip() else default
    except ValueError:
        return default


@dataclass(frozen=True)
class Settings:
    """Runtime configuration for the DesignSim AI backend."""

    app_name: str = "DesignSim AI Backend"
    app_version: str = "0.1.0"
    app_env: str = os.getenv("APP_ENV", "development")
    host: str = os.getenv("APP_HOST", "127.0.0.1")
    port: int = _parse_int(os.getenv("APP_PORT"), 8000)
    database_url: str = os.getenv("DATABASE_URL", "sqlite:///./designsim.db")
    ai_provider: str = os.getenv("AI_PROVIDER", "gemini").strip().lower() or "gemini"
    gemini_api_key: str = os.getenv("GEMINI_API_KEY", "").strip()
    gemini_model: str = os.getenv("GEMINI_MODEL", "").strip()
    ollama_base_url: str = os.getenv("OLLAMA_BASE_URL", "http://127.0.0.1:11434").strip()
    ollama_model: str = os.getenv("OLLAMA_MODEL", "").strip()
    ai_timeout_seconds: int = _parse_int(os.getenv("AI_TIMEOUT_SECONDS"), 60)

    @property
    def is_gemini_configured(self) -> bool:
        """Return True when both a Gemini API key and model name are provided."""
        return bool(self.gemini_api_key and self.gemini_model)

    @property
    def is_ollama_configured(self) -> bool:
        """Return True when an Ollama base URL and model identifier are provided."""
        return bool(self.ollama_base_url and self.ollama_model)


def get_settings() -> Settings:
    """Return a fresh Settings instance reflecting current environment variables."""
    load_dotenv(override=False)
    return Settings(
        app_env=os.getenv("APP_ENV", "development"),
        host=os.getenv("APP_HOST", "127.0.0.1"),
        port=_parse_int(os.getenv("APP_PORT"), 8000),
        database_url=os.getenv("DATABASE_URL", "sqlite:///./designsim.db"),
        ai_provider=os.getenv("AI_PROVIDER", "gemini").strip().lower() or "gemini",
        gemini_api_key=os.getenv("GEMINI_API_KEY", "").strip(),
        gemini_model=os.getenv("GEMINI_MODEL", "").strip(),
        ollama_base_url=os.getenv("OLLAMA_BASE_URL", "http://127.0.0.1:11434").strip(),
        ollama_model=os.getenv("OLLAMA_MODEL", "").strip(),
        ai_timeout_seconds=_parse_int(os.getenv("AI_TIMEOUT_SECONDS"), 60),
    )
