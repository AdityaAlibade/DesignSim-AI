"""Application configuration loaded from environment variables."""

from dataclasses import dataclass
import os
from dotenv import load_dotenv

load_dotenv()


@dataclass(frozen=True)
class Settings:
    """Runtime configuration for the DesignSim AI backend."""

    app_name: str = "DesignSim AI Backend"
    app_version: str = "0.1.0"
    app_env: str = os.getenv("APP_ENV", "development")
    host: str = os.getenv("APP_HOST", "127.0.0.1")
    port: int = int(os.getenv("APP_PORT", "8000"))
    database_url: str = os.getenv("DATABASE_URL", "sqlite:///./designsim.db")
    gemini_api_key: str = os.getenv("GEMINI_API_KEY", "").strip()
    gemini_model: str = os.getenv("GEMINI_MODEL", "").strip()

    @property
    def is_gemini_configured(self) -> bool:
        """Return True when both a Gemini API key and model name are provided."""
        return bool(self.gemini_api_key and self.gemini_model)


def get_settings() -> Settings:
    """Return a fresh Settings instance reflecting current environment variables."""
    return Settings(
        app_env=os.getenv("APP_ENV", "development"),
        host=os.getenv("APP_HOST", "127.0.0.1"),
        port=int(os.getenv("APP_PORT", "8000")),
        database_url=os.getenv("DATABASE_URL", "sqlite:///./designsim.db"),
        gemini_api_key=os.getenv("GEMINI_API_KEY", "").strip(),
        gemini_model=os.getenv("GEMINI_MODEL", "").strip(),
    )

