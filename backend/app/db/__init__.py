"""SQLite persistence, schema initialization, migrations, and repository package."""

from app.db.database import (
    CURRENT_SCHEMA_VERSION,
    DatabaseError,
    check_database_health,
    get_connection,
    initialize_database,
)

__all__ = [
    "CURRENT_SCHEMA_VERSION",
    "DatabaseError",
    "check_database_health",
    "get_connection",
    "initialize_database",
]
