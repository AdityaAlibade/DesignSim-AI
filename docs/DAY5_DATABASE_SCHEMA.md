# DesignSim AI — Day 5 SQLite Database Schema

**Member**: Member 4 — Pushp Tandekar  
**Engine**: SQLite 3 (`PRAGMA journal_mode=WAL`, `PRAGMA foreign_keys=ON`)  
**Schema Version**: `CURRENT_SCHEMA_VERSION = 2` (with Day 5 non-destructive additive columns & indexes)

---

## 1. Entity-Relationship Model

- **`schema_migrations`**: `(version INTEGER PRIMARY KEY, applied_at TEXT NOT NULL, description TEXT NOT NULL)`
- **`designs`**:
  - `id TEXT PRIMARY KEY`
  - `name TEXT NOT NULL`, `description TEXT NOT NULL DEFAULT ''`
  - `model_type TEXT NOT NULL`, `source_type TEXT NOT NULL`, `original_prompt TEXT NOT NULL`
  - `current_revision_id TEXT` (points strictly to committed active revision once CAD confirms)
  - `current_revision_number INTEGER NOT NULL DEFAULT 0`
  - `status TEXT NOT NULL`, `created_at TEXT NOT NULL`, `updated_at TEXT NOT NULL`
- **`design_revisions`**:
  - `id TEXT PRIMARY KEY`, `design_id TEXT NOT NULL REFERENCES designs(id) ON DELETE CASCADE`
  - `revision_number INTEGER NOT NULL` (`UNIQUE(design_id, revision_number)`)
  - `parent_revision_id TEXT`, `restored_from_revision_id TEXT`
  - `specification_json TEXT NOT NULL`, `modification_instruction TEXT`, `source_type TEXT NOT NULL`
  - `engineering_analysis_json TEXT`
  - `provider_name TEXT NOT NULL`, `model_name TEXT NOT NULL`
  - `revision_status TEXT NOT NULL DEFAULT 'committed'` (`pending`, `validated`, `committed`, `failed`)
  - `operation_id TEXT`, `cad_entity_id TEXT`, `cad_document_key TEXT`, `error_message TEXT`
  - `measured_volume_mm3 REAL` *(Day 5 additive column — persisted on `/confirm`)*
  - `created_at TEXT NOT NULL`, `committed_at TEXT`
- **`engineering_reports`**:
  - `id TEXT PRIMARY KEY`, `design_id TEXT NOT NULL REFERENCES designs(id) ON DELETE CASCADE`
  - `revision_id TEXT NOT NULL REFERENCES design_revisions(id) ON DELETE CASCADE`
  - `format TEXT NOT NULL DEFAULT 'json'`, `report_json TEXT NOT NULL`, `created_at TEXT NOT NULL`
- **`idempotency_keys`**:
  - `operation_key TEXT PRIMARY KEY` (`"{design_id}:{operation_id}"`)
  - `design_id TEXT NOT NULL`, `revision_id TEXT`, `operation_type TEXT NOT NULL`
  - `request_hash TEXT` *(Day 5 additive column — SHA-256 request fingerprint)*
  - `response_json TEXT NOT NULL`, `created_at TEXT NOT NULL`
- **`clarification_sessions`**:
  - `id TEXT PRIMARY KEY`, `design_id TEXT REFERENCES designs(id) ON DELETE CASCADE`, `base_revision_id TEXT`
  - `pending_specification_json TEXT NOT NULL`, `missing_parameters_json TEXT NOT NULL`
  - `clarification_questions_json TEXT NOT NULL`, `context_status TEXT NOT NULL`
  - `created_at TEXT NOT NULL`, `updated_at TEXT NOT NULL`

---

## 2. Indexes & Non-Destructive Migration Guarantees

- `idx_designs_updated_at ON designs(updated_at DESC)`
- `idx_designs_model_status ON designs(model_type, status)`
- `idx_revisions_design_num ON design_revisions(design_id, revision_number DESC)`
- `idx_revisions_design_status ON design_revisions(design_id, revision_status)` *(Day 5 performance index)*
- `idx_reports_design_rev ON engineering_reports(design_id, revision_id)`

**Day 5 Migration Order Hardening**: During benchmark verification (`DB-09`), legacy stripped `v1` schemas missing `revision_status` were found to require `ALTER TABLE design_revisions ADD COLUMN ...` *before* `CREATE INDEX idx_revisions_design_status`. `_apply_v2_migration()` in [database.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/db/database.py) now adds all missing columns (`parent_revision_id`, `restored_from_revision_id`, `revision_status`, `operation_id`, `cad_entity_id`, `cad_document_key`, `error_message`, `measured_volume_mm3`, `committed_at`) before index creation.
