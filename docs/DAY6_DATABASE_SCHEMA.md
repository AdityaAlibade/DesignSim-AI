# DesignSim AI — Day 6 SQLite Database Schema

**Owner**: Pushp Tandekar (Member 4)  
**Engine**: SQLite `3.50.4` (`PRAGMA journal_mode=WAL`, `PRAGMA foreign_keys=ON`, `PRAGMA busy_timeout=5000`, `CURRENT_SCHEMA_VERSION=2`)  

---

## 1. Tables, Constraints & Indexes

- `schema_migrations`: `(version INTEGER PRIMARY KEY, applied_at TEXT, description TEXT)`
- `designs`: `(id PK, name, description, model_type, source_type, original_prompt, current_revision_id, current_revision_number, status, created_at, updated_at)`
- `design_revisions`: `(id PK, design_id FK->designs(id) ON DELETE CASCADE, revision_number, ..., UNIQUE(design_id, revision_number), measured_volume_mm3, operation_id, cad_entity_id, cad_document_key, revision_status, created_at, committed_at)`
- `engineering_reports`: `(id PK, design_id FK, revision_id FK, format, report_json, created_at)`
- `idempotency_keys`: `(operation_key PK, design_id, revision_id, operation_type, request_hash, response_json, created_at)`
- `clarification_sessions`: `(id PK, design_id FK, base_revision_id, pending_specification_json, missing_parameters_json, clarification_questions_json, context_status, created_at, updated_at)`

**Indexes Verified via `EXPLAIN QUERY PLAN` (`PERF-09`)**:
- `idx_designs_updated_at ON designs(updated_at DESC)` (used by `ORDER BY d.updated_at DESC` scan-free pagination)
- `idx_designs_model_status ON designs(model_type, status)`
- `idx_revisions_design_num ON design_revisions(design_id, revision_number DESC)` (used by revision timeline lookup)
- `idx_revisions_design_status ON design_revisions(design_id, revision_status)`
- `idx_reports_design_rev ON engineering_reports(design_id, revision_id)`
