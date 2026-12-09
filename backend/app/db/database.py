"""Lightweight SQLite persistence engine with WAL mode, foreign keys, and safe schema migrations."""

from contextlib import contextmanager
from datetime import datetime, timezone
import logging
import os
from pathlib import Path
import sqlite3
import threading
from typing import Iterator

from app.config import get_settings

logger = logging.getLogger("designsim.db")
CURRENT_SCHEMA_VERSION = 2

_INIT_CACHE_LOCK = threading.Lock()
_INITIALIZED_DBS: dict[Path, tuple[int, int, int, int]] = {}


def invalidate_database_cache(db_path: str | Path | None = None) -> None:
    """Clear cached initialization state for one or all SQLite paths."""
    with _INIT_CACHE_LOCK:
        if db_path is None:
            _INITIALIZED_DBS.clear()
        else:
            _INITIALIZED_DBS.pop(resolve_database_path(db_path), None)


class DatabaseError(RuntimeError):
    """Controlled database error never exposing raw stack traces or credentials."""


def _utc_now_iso() -> str:
    return datetime.now(timezone.utc).isoformat()


def resolve_database_path(db_path: str | Path | None = None) -> Path:
    if db_path is not None:
        return Path(db_path).resolve()
    return get_settings().resolve_sqlite_path()


@contextmanager
def get_connection(db_path: str | Path | None = None, *, read_only: bool = False) -> Iterator[sqlite3.Connection]:
    """Yield a configured SQLite connection with foreign keys and safe rollback on failure."""
    target = resolve_database_path(db_path)
    try:
        if not read_only:
            target.parent.mkdir(parents=True, exist_ok=True)
        conn = sqlite3.connect(str(target), timeout=10.0, check_same_thread=False)
        conn.row_factory = sqlite3.Row
        conn.execute("PRAGMA foreign_keys = ON;")
        conn.execute("PRAGMA busy_timeout = 5000;")
        try:
            yield conn
            if not read_only:
                conn.commit()
        except sqlite3.OperationalError:
            invalidate_database_cache(target)
            if not read_only:
                conn.rollback()
            raise
        except sqlite3.Error:
            if not read_only:
                conn.rollback()
            raise
        except Exception:
            if not read_only:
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
        ("parent_revision_id", "TEXT"),
        ("restored_from_revision_id", "TEXT"),
        ("revision_status", "TEXT NOT NULL DEFAULT 'committed'"),
        ("operation_id", "TEXT"),
        ("cad_entity_id", "TEXT"),
        ("cad_document_key", "TEXT"),
        ("error_message", "TEXT"),
        ("measured_volume_mm3", "REAL"),
        ("committed_at", "TEXT"),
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
            request_hash TEXT,
            response_json TEXT NOT NULL,
            created_at TEXT NOT NULL
        );

        CREATE INDEX IF NOT EXISTS idx_designs_updated_at ON designs(updated_at DESC);
        CREATE INDEX IF NOT EXISTS idx_designs_model_status ON designs(model_type, status);
        CREATE INDEX IF NOT EXISTS idx_revisions_design_num ON design_revisions(design_id, revision_number DESC);
        CREATE INDEX IF NOT EXISTS idx_revisions_design_status ON design_revisions(design_id, revision_status);
        CREATE INDEX IF NOT EXISTS idx_reports_design_rev ON engineering_reports(design_id, revision_id);
        """
    )

    idem_cols = _existing_columns(conn, "idempotency_keys")
    if "request_hash" not in idem_cols:
        conn.execute("ALTER TABLE idempotency_keys ADD COLUMN request_hash TEXT;")


def initialize_database(db_path: str | Path | None = None) -> int:
    """Safely initialize SQLite schema and apply forward non-destructive migrations."""
    target = resolve_database_path(db_path)
    try:
        st = target.stat()
        sig = (int(st.st_dev), int(st.st_ino), int(st.st_ctime_ns))
        with _INIT_CACHE_LOCK:
            cached = _INITIALIZED_DBS.get(target)
            if cached is not None and cached[:3] == sig:
                return cached[3]
    except OSError:
        sig = None

    with get_connection(target) as conn:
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
        ver = int(row["ver"]) if row is not None else CURRENT_SCHEMA_VERSION

    try:
        st_after = target.stat()
        with _INIT_CACHE_LOCK:
            _INITIALIZED_DBS[target] = (
                int(st_after.st_dev),
                int(st_after.st_ino),
                int(st_after.st_ctime_ns),
                ver,
            )
    except OSError:
        pass
    return ver


def check_database_health(db_path: str | Path | None = None) -> tuple[bool, str, int]:
    """Run a lightweight SQLite probe without mutating user records or opening a write transaction."""
    target = resolve_database_path(db_path)
    if not target.exists():
        return False, "uninitialized", 0
    try:
        conn = sqlite3.connect(f"file:{target.as_posix()}?mode=ro", uri=True, timeout=5.0, check_same_thread=False)
        try:
            row = conn.execute("SELECT COALESCE(MAX(version), 0) FROM schema_migrations;").fetchone()
            ver = int(row[0]) if row is not None else 0
            return True, "connected", ver
        except sqlite3.OperationalError:
            return False, "uninitialized", 0
        finally:
            conn.close()
    except Exception:
        return False, "unavailable", 0


def verify_database_integrity(db_path: str | Path | None = None) -> dict[str, object]:
    """Run SQLite PRAGMA integrity_check, foreign_key_check, and pointer invariant verification."""
    with get_connection(db_path) as conn:
        ic_rows = [str(r[0]) for r in conn.execute("PRAGMA integrity_check;").fetchall()]
        fk_rows = [dict(r) for r in conn.execute("PRAGMA foreign_key_check;").fetchall()]
        orphan_ptr_rows = conn.execute(
            """
            SELECT d.id AS design_id, d.current_revision_id
            FROM designs d
            LEFT JOIN design_revisions r
              ON d.current_revision_id = r.id AND d.id = r.design_id
            WHERE d.current_revision_id IS NOT NULL AND r.id IS NULL;
            """
        ).fetchall()
        integrity_ok = len(ic_rows) == 1 and ic_rows[0].lower() == "ok"
        return {
            "ok": bool(integrity_ok and len(fk_rows) == 0 and len(orphan_ptr_rows) == 0),
            "integrity_check": ic_rows,
            "foreign_key_violations": fk_rows,
            "orphan_current_revision_pointers": [dict(r) for r in orphan_ptr_rows],
        }


def backup_database(destination_path: str | Path, source_path: str | Path | None = None) -> Path:
    """Create a transactionally consistent backup using SQLite's online backup API (safe under WAL)."""
    src = resolve_database_path(source_path)
    dst = Path(destination_path).resolve()
    if src == dst:
        raise DatabaseError("Backup destination path cannot match the active source database.")
    dst.parent.mkdir(parents=True, exist_ok=True)
    with get_connection(src) as src_conn:
        dst_conn = sqlite3.connect(str(dst), timeout=10.0)
        try:
            src_conn.backup(dst_conn)
            dst_conn.commit()
        finally:
            dst_conn.close()
    return dst
