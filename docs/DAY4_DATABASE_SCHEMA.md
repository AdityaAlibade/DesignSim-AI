# DesignSim AI — Day 4 Database Schema & Migration Architecture

**Author**: Member 4 — Pushp Tandekar (Backend & Engineering Developer)  
**Target Engine**: SQLite 3 (Python `sqlite3`, WAL Mode, Strict Foreign Keys)  
**Default Database Path**: [backend/data/designsim.db](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/config.py) (`sqlite:///./data/designsim.db`)  
**Implementation**: [database.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/db/database.py), [repository.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/db/repository.py)

---

## 1. Configuration & Storage Hardening

- `Settings` in [config.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/config.py) anchors `DEFAULT_ENV_FILE = BACKEND_DIR / ".env"` so running Uvicorn or `pytest` from either the repository root or `backend/` resolves the exact same `.env` and SQLite location.
- `resolve_sqlite_path()` handles `:memory:` overrides cleanly or resolves relative `./data/designsim.db` paths relative to `backend/`.
- Every connection via `get_connection()` enables:
  - `PRAGMA foreign_keys = ON;`
  - `PRAGMA busy_timeout = 5000;`
  - `PRAGMA journal_mode = WAL;` (during `initialize_database()`)
  - Automatic `commit()` on success, `rollback()` on SQL/application exceptions, and controlled `DatabaseError` wrapping so raw driver tracebacks are never leaked to HTTP clients.
- [`.gitignore`](file:///c:/Users/aliba/Desktop/DesignSim-AI/.gitignore) ignores `*.db`, `*.db-wal`, `*.db-shm`, and `backend/data/` runtime artifacts.

---

## 2. Schema Version & Migrations

`CURRENT_SCHEMA_VERSION = 2`

| Version | Trigger / Description | Non-Destructive Guarantee |
| :--- | :--- | :--- |
| **v1** | Creates `schema_migrations`, `designs`, `design_revisions`, and `clarification_sessions`. | `CREATE TABLE IF NOT EXISTS` preserves existing user data. |
| **v2** | Adds `designs.description`, `designs.current_revision_number`, CAD confirmation metadata columns on `design_revisions` (`operation_id`, `cad_entity_id`, `cad_document_key`, `error_message`), creates `engineering_reports` & `idempotency_keys`, and adds query indexes. | Checks `PRAGMA table_info(...)` and runs `ALTER TABLE ... ADD COLUMN` only for missing columns; verified in `test_sqlite_initialization_and_legacy_v1_to_v2_migration`. |

---

## 3. Tables & Relationships

### `schema_migrations`
| Column | Type | Constraints | Purpose |
| :--- | :--- | :--- | :--- |
| `version` | `INTEGER` | `PRIMARY KEY` | Applied schema revision (`1`, `2`) |
| `applied_at` | `TEXT` | `NOT NULL` | UTC ISO-8601 timestamp |
| `description` | `TEXT` | `NOT NULL` | Human-readable migration summary |

### `designs`
| Column | Type | Constraints | Purpose |
| :--- | :--- | :--- | :--- |
| `id` | `TEXT` | `PRIMARY KEY` | Canonical design ID (`des-...`) |
| `name` | `TEXT` | `NOT NULL` | Editable display name |
| `description` | `TEXT` | `NOT NULL DEFAULT ''` | User notes/description (added v2) |
| `model_type` | `TEXT` | `NOT NULL` | Canonical shape key (`mounting_plate`, etc.) |
| `source_type` | `TEXT` | `NOT NULL` | Initial creation source (`text`, `image`, `api`, etc.) |
| `original_prompt` | `TEXT` | `NOT NULL` | Initial engineering prompt |
| `current_revision_id` | `TEXT` | Nullable | Pointer to the latest active/committed revision |
| `current_revision_number` | `INTEGER` | `NOT NULL DEFAULT 0` | Active revision integer (`>= 0`) for optimistic concurrency |
| `status` | `TEXT` | `NOT NULL` | Design lifecycle status (`validated`, `committed`, etc.) |
| `created_at` | `TEXT` | `NOT NULL` | UTC ISO-8601 timestamp |
| `updated_at` | `TEXT` | `NOT NULL` | UTC ISO-8601 timestamp |

### `design_revisions`
Immutable snapshot history per design. Existing committed revision snapshots are never overwritten by modifications or restores.

| Column | Type | Constraints | Purpose |
| :--- | :--- | :--- | :--- |
| `id` | `TEXT` | `PRIMARY KEY` | Unique revision identifier (`rev-...`) |
| `design_id` | `TEXT` | `NOT NULL`, `FK -> designs(id) ON DELETE CASCADE` | Owning design |
| `revision_number` | `INTEGER` | `NOT NULL`, `UNIQUE(design_id, revision_number)` | Independent monotonic counter (`1, 2, 3...`) per design |
| `parent_revision_id` | `TEXT` | Nullable | Immediate parent revision ID |
| `restored_from_revision_id` | `TEXT` | Nullable | Historical source revision ID when created via `/restore` |
| `specification_json` | `TEXT` | `NOT NULL` | Exact canonical `DesignSpecification` snapshot |
| `modification_instruction` | `TEXT` | Nullable | User modification or restoration audit text |
| `source_type` | `TEXT` | `NOT NULL` | `text`, `image`, `modification`, `clarification`, `restoration` |
| `engineering_analysis_json` | `TEXT` | Nullable | Deterministic `AnalysisResponse` snapshot |
| `provider_name` | `TEXT` | `NOT NULL` | `ollama`, `gemini`, `history_restore`, etc. |
| `model_name` | `TEXT` | `NOT NULL` | Configured model or `immutable_snapshot` |
| `revision_status` | `TEXT` | `NOT NULL` | `pending`, `validated`, `committed`, `failed`, `cancelled` |
| `operation_id` | `TEXT` | Nullable | Client retry idempotency token |
| `cad_entity_id` | `TEXT` | Nullable | AutoCAD entity handle recorded on `/confirm` |
| `cad_document_key` | `TEXT` | Nullable | AutoCAD document isolation key recorded on `/confirm` |
| `error_message` | `TEXT` | Nullable | Failure reason when `revision_status = 'failed'` |
| `created_at` | `TEXT` | `NOT NULL` | UTC ISO-8601 timestamp |
| `committed_at` | `TEXT` | Nullable | UTC ISO-8601 timestamp upon CAD confirmation |

### `clarification_sessions`
| Column | Type | Constraints | Purpose |
| :--- | :--- | :--- | :--- |
| `id` | `TEXT` | `PRIMARY KEY` | Clarification session ID (`clar-...`) |
| `design_id` | `TEXT` | Nullable, `FK -> designs(id) ON DELETE CASCADE` | Linked design if registered |
| `base_revision_id` | `TEXT` | Nullable | Prior revision before clarification |
| `pending_specification_json` | `TEXT` | `NOT NULL` | Unfinished `needs_clarification` specification |
| `missing_parameters_json` | `TEXT` | `NOT NULL` | Missing field keys |
| `clarification_questions_json` | `TEXT` | `NOT NULL` | Exact user-facing questions |
| `context_status` | `TEXT` | `NOT NULL` | `active`, `resolved`, etc. |
| `created_at` | `TEXT` | `NOT NULL` | UTC ISO-8601 timestamp |
| `updated_at` | `TEXT` | `NOT NULL` | UTC ISO-8601 timestamp |

### `engineering_reports`
| Column | Type | Constraints | Purpose |
| :--- | :--- | :--- | :--- |
| `id` | `TEXT` | `PRIMARY KEY` | Report ID (`rep-...`) |
| `design_id` | `TEXT` | `NOT NULL`, `FK -> designs(id) ON DELETE CASCADE` | Target design |
| `revision_id` | `TEXT` | `NOT NULL`, `FK -> design_revisions(id) ON DELETE CASCADE` | Target immutable revision snapshot |
| `format` | `TEXT` | `NOT NULL DEFAULT 'json'` | `json` or `text` |
| `report_json` | `TEXT` | `NOT NULL` | Full engineering report JSON document |
| `created_at` | `TEXT` | `NOT NULL` | UTC ISO-8601 timestamp |

### `idempotency_keys`
| Column | Type | Constraints | Purpose |
| :--- | :--- | :--- | :--- |
| `operation_key` | `TEXT` | `PRIMARY KEY` | Composite scope key (`{design_id}:{operation_type}:{operation_id}`) |
| `design_id` | `TEXT` | `NOT NULL` | Target design scope |
| `revision_id` | `TEXT` | Nullable | Resulting revision ID |
| `operation_type` | `TEXT` | `NOT NULL` | Endpoint operation (`generate_text`, `modify`, `clarify`, etc.) |
| `response_json` | `TEXT` | `NOT NULL` | Cached deterministic HTTP response JSON |
| `created_at` | `TEXT` | `NOT NULL` | UTC ISO-8601 timestamp |

### Indexes
- `idx_designs_updated_at` on `designs(updated_at DESC)`
- `idx_designs_model_status` on `designs(model_type, status)`
- `idx_revisions_design_num` on `design_revisions(design_id, revision_number DESC)`
- `idx_reports_design_rev` on `engineering_reports(design_id, revision_id)`
