"""Lightweight SQLite persistence engine with WAL mode, foreign keys, and safe schema migrations."""

from contextlib import contextmanager
from datetime import datetime, timezone
import logging
from pathlib import Path
import sqlite3
from typing import Iterator

from app.config import get_settings

logger = logging.getLogger("designsim.db")
CURRENT_SCHEMA_VERSION = 2


class DatabaseError(RuntimeError):
    """Controlled database error never exposing raw stack traces or credentials."""


def _utc_now_iso() -> str:
    return datetime.now(timezone.utc).isoformat()


def resolve_database_path(db_path: str | Path | None = None) -> Path:
    if db_path is not None:
        return Path(db_path).resolve()
    return get_settings().resolve_sqlite_path()


@contextmanager
def get_connection(db_path: str | Path | None = None) -> Iterator[sqlite3.Connection]:
    """Yield a configured SQLite connection with foreign keys and safe rollback on failure."""
    target = resolve_database_path(db_path)
    try:
        target.parent.mkdir(parents=True, exist_ok=True)
        conn = sqlite3.connect(str(target), timeout=10.0, check_same_thread=False)
        conn.row_factory = sqlite3.Row
        conn.execute("PRAGMA foreign_keys = ON;")
        conn.execute("PRAGMA busy_timeout = 5000;")
        try:
            yield conn
            conn.commit()
        except sqlite3.Error:
            conn.rollback()
            raise
        except Exception:
            conn.rollback()
            raise
        finally:
            conn.close()
    except DatabaseError:
        raise
    except (sqlite3.Error, OSError) as exc:
        logger.warning("database_operation_failed path=%s err=%s", target.name, type(exc).__name__)
        raise DatabaseError(f"SQLite storage operation failed: {type(exc).__name__}") from exc


def _existing_columns(conn: sqlite3.Connection, table_name: str) -> set[str]:
    rows = conn.execute(f"PRAGMA table_info({table_name});").fetchall()
    return {str(r["name"]) for r in rows}


def _apply_v1_schema(conn: sqlite3.Connection) -> None:
    conn.executescript(
        """
        CREATE TABLE IF NOT EXISTS schema_migrations (
            version INTEGER PRIMARY KEY,
            applied_at TEXT NOT NULL,
            description TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS designs (
            id TEXT PRIMARY KEY,
            name TEXT NOT NULL,
            description TEXT NOT NULL DEFAULT '',
            model_type TEXT NOT NULL,
            source_type TEXT NOT NULL,
            original_prompt TEXT NOT NULL,
            current_revision_id TEXT,
            current_revision_number INTEGER NOT NULL DEFAULT 0,
            status TEXT NOT NULL,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS design_revisions (
            id TEXT PRIMARY KEY,
            design_id TEXT NOT NULL,
            revision_number INTEGER NOT NULL,
            parent_revision_id TEXT,
            restored_from_revision_id TEXT,
            specification_json TEXT NOT NULL,
            modification_instruction TEXT,
            source_type TEXT NOT NULL,
            engineering_analysis_json TEXT,
            provider_name TEXT NOT NULL,
            model_name TEXT NOT NULL,
            revision_status TEXT NOT NULL,
            operation_id TEXT,
            cad_entity_id TEXT,
            cad_document_key TEXT,
            error_message TEXT,
            created_at TEXT NOT NULL,
            committed_at TEXT,
            UNIQUE(design_id, revision_number),
            FOREIGN KEY(design_id) REFERENCES designs(id) ON DELETE CASCADE
        );

        CREATE TABLE IF NOT EXISTS clarification_sessions (
            id TEXT PRIMARY KEY,
            design_id TEXT,
            base_revision_id TEXT,
            pending_specification_json TEXT NOT NULL,
            missing_parameters_json TEXT NOT NULL,
            clarification_questions_json TEXT NOT NULL,
            context_status TEXT NOT NULL,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL,
            FOREIGN KEY(design_id) REFERENCES designs(id) ON DELETE CASCADE
        );
        """
    )


def _apply_v2_migration(conn: sqlite3.Connection) -> None:
    # Non-destructive column additions if migrating from an older v1 schema
    design_cols = _existing_columns(conn, "designs")
    if "description" not in design_cols:
        conn.execute("ALTER TABLE designs ADD COLUMN description TEXT NOT NULL DEFAULT '';")
    if "current_revision_number" not in design_cols:
        conn.execute("ALTER TABLE designs ADD COLUMN current_revision_number INTEGER NOT NULL DEFAULT 0;")

    rev_cols = _existing_columns(conn, "design_revisions")
    for col_name, col_def in (
        ("operation_id", "TEXT"),
        ("cad_entity_id", "TEXT"),
        ("cad_document_key", "TEXT"),
        ("error_message", "TEXT"),
    ):
        if col_name not in rev_cols:
            conn.execute(f"ALTER TABLE design_revisions ADD COLUMN {col_name} {col_def};")

    conn.executescript(
        """
        CREATE TABLE IF NOT EXISTS engineering_reports (
            id TEXT PRIMARY KEY,
            design_id TEXT NOT NULL,
            revision_id TEXT NOT NULL,
            format TEXT NOT NULL DEFAULT 'json',
            report_json TEXT NOT NULL,
            created_at TEXT NOT NULL,
            FOREIGN KEY(design_id) REFERENCES designs(id) ON DELETE CASCADE,
            FOREIGN KEY(revision_id) REFERENCES design_revisions(id) ON DELETE CASCADE
        );

        CREATE TABLE IF NOT EXISTS idempotency_keys (
            operation_key TEXT PRIMARY KEY,
            design_id TEXT NOT NULL,
            revision_id TEXT,
            operation_type TEXT NOT NULL,
            response_json TEXT NOT NULL,
            created_at TEXT NOT NULL
        );

        CREATE INDEX IF NOT EXISTS idx_designs_updated_at ON designs(updated_at DESC);
        CREATE INDEX IF NOT EXISTS idx_designs_model_status ON designs(model_type, status);
        CREATE INDEX IF NOT EXISTS idx_revisions_design_num ON design_revisions(design_id, revision_number DESC);
        CREATE INDEX IF NOT EXISTS idx_reports_design_rev ON engineering_reports(design_id, revision_id);
        """
    )


def initialize_database(db_path: str | Path | None = None) -> int:
    """Safely initialize SQLite schema and apply forward non-destructive migrations."""
    with get_connection(db_path) as conn:
        try:
            conn.execute("PRAGMA journal_mode=WAL;")
        except sqlite3.Error:
            pass

        _apply_v1_schema(conn)
        applied = {
            int(r["version"])
            for r in conn.execute("SELECT version FROM schema_migrations;").fetchall()
        }
        now = _utc_now_iso()
        if 1 not in applied:
            conn.execute(
                "INSERT INTO schema_migrations (version, applied_at, description) VALUES (?, ?, ?);",
                (1, now, "Initial Day 4 designs, revisions, and clarification sessions schema"),
            )
        if 2 not in applied:
            _apply_v2_migration(conn)
            conn.execute(
                "INSERT INTO schema_migrations (version, applied_at, description) VALUES (?, ?, ?);",
                (2, now, "Add reports table, idempotency keys, indexes, and CAD metadata columns"),
            )
        else:
            # Ensure idempotency/reports tables always exist safely even if already recorded
            _apply_v2_migration(conn)

        row = conn.execute("SELECT COALESCE(MAX(version), 0) AS ver FROM schema_migrations;").fetchone()
        return int(row["ver"]) if row is not None else CURRENT_SCHEMA_VERSION


def check_database_health(db_path: str | Path | None = None) -> tuple[bool, str, int]:
    """Run a lightweight SQLite probe without mutating user records."""
    try:
        with get_connection(db_path) as conn:
            conn.execute("SELECT 1;").fetchone()
            row = conn.execute(
                "SELECT name FROM sqlite_master WHERE type='table' AND name='schema_migrations';"
            ).fetchone()
            if row is None:
                return False, "uninitialized", 0
            ver_row = conn.execute("SELECT COALESCE(MAX(version), 0) AS ver FROM schema_migrations;").fetchone()
            ver = int(ver_row["ver"]) if ver_row is not None else 0
            return True, "connected", ver
    except Exception:
        return False, "unavailable", 0
