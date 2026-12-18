"""SQLite persistence repository for designs, immutable revisions, CAD confirmations, clarification sessions, and reports."""

from __future__ import annotations

from datetime import datetime, timezone
import hashlib
import json
import logging
from pathlib import Path
import sqlite3
from typing import Any
from uuid import uuid4

from app.db.database import DatabaseError, get_connection, initialize_database
from app.engineering.calculations import analyze_design
from app.engineering.feature_analysis import analyze_feature_design
from app.engineering.feature_validator import validate_feature_specification
from app.engineering.materials import lookup_material
from app.engineering.validator import EngineeringValidationError, validate_design_specification
from app.schemas.design import DesignSpecification
from app.schemas.features import FeatureDesignSpecification
from app.schemas.responses import AnalysisResponse

logger = logging.getLogger("designsim.db.repository")


class ResourceNotFoundError(LookupError):
    """Raised when a design, revision, or report record does not exist (or belongs to another design)."""

    def __init__(self, error_code: str, message: str) -> None:
        self.error_code = error_code
        super().__init__(message)


class RevisionConflictError(RuntimeError):
    """Raised on stale expected revision or conflicting state transition (HTTP 409)."""

    def __init__(self, message: str, current_revision: int, expected_revision: int) -> None:
        self.current_revision = current_revision
        self.expected_revision = expected_revision
        super().__init__(message)


def _utc_now() -> str:
    return datetime.now(timezone.utc).isoformat()


def _is_feature_spec_dict(raw: dict[str, Any]) -> bool:
    return raw.get("schema_version") == "2.0" or raw.get("representation") == "feature_graph"


def _parse_any_spec(raw: dict[str, Any]) -> DesignSpecification | FeatureDesignSpecification:
    if _is_feature_spec_dict(raw):
        return FeatureDesignSpecification.model_validate(raw)
    return DesignSpecification.model_validate(raw)


def _spec_model_label(spec: DesignSpecification | FeatureDesignSpecification) -> str:
    if isinstance(spec, FeatureDesignSpecification):
        return "feature_graph"
    return spec.model_type


def _try_compute_analysis(spec: DesignSpecification | FeatureDesignSpecification) -> dict[str, Any] | None:
    if spec.status != "ready":
        return None
    if isinstance(spec, FeatureDesignSpecification):
        out = analyze_feature_design(spec)
        if not out.get("valid"):
            return None
        vol = out.get("volume_mm3")
        return {
            "valid": True,
            "model_type": "feature_graph",
            "representation": "feature_graph",
            "units": "mm",
            "net_volume_mm3": vol,
            "volume_mm3": vol,
            "volume_source": out.get("volume_source", "analytical_unavailable"),
            "assembly_component_count": out.get("assembly_component_count", 1),
            "assembly_bodies": out.get("assembly_bodies", []),
            "material": out.get("material", spec.material),
            "material_density_kg_m3": out.get("density_kg_m3"),
            "estimated_mass_grams": out.get("mass_g"),
            "estimated_mass_kg": out.get("mass_kg"),
            "warnings": out.get("warnings", []),
            "assumptions": out.get("assumptions", []),
        }
    try:
        return analyze_design(spec).model_dump()
    except EngineeringValidationError:
        return None


def _row_to_revision_dict(row: sqlite3.Row) -> dict[str, Any]:
    spec_dict = json.loads(row["specification_json"])
    analysis_dict = json.loads(row["engineering_analysis_json"]) if row["engineering_analysis_json"] else None
    return {
        "revision_id": row["id"],
        "design_id": row["design_id"],
        "revision_number": int(row["revision_number"]),
        "parent_revision_id": row["parent_revision_id"],
        "restored_from_revision_id": row["restored_from_revision_id"],
        "specification": spec_dict,
        "modification_instruction": row["modification_instruction"],
        "source_type": row["source_type"],
        "engineering_analysis": analysis_dict,
        "provider_name": row["provider_name"],
        "model_name": row["model_name"],
        "revision_status": row["revision_status"],
        "operation_id": row["operation_id"],
        "cad_entity_id": row["cad_entity_id"],
        "cad_document_key": row["cad_document_key"],
        "measured_volume_mm3": float(row["measured_volume_mm3"]) if "measured_volume_mm3" in row.keys() and row["measured_volume_mm3"] is not None else None,
        "error_message": row["error_message"],
        "created_at": row["created_at"],
        "committed_at": row["committed_at"],
    }


def _analysis_summary_text(analysis_dict: dict[str, Any] | None) -> str | None:
    if not analysis_dict:
        return None
    net_v = analysis_dict.get("net_volume_mm3")
    mass_g = analysis_dict.get("estimated_mass_grams")
    mat = analysis_dict.get("material", "unspecified")
    if net_v is None:
        return None
    mass_part = f"{mass_g:.4f} g ({mat})" if isinstance(mass_g, (int, float)) else f"mass unavailable ({mat})"
    return f"Volume: {float(net_v):.4f} mm^3 | {mass_part}"


class DesignRepository:
    """Thread- and restart-safe SQLite repository with strict foreign-key and optimistic-revision integrity."""

    def __init__(self, db_path: str | Path | None = None) -> None:
        self._db_path = Path(db_path).resolve() if db_path is not None else None

    def ensure_initialized(self) -> int:
        return initialize_database(self._db_path)

    def create_or_append_design(
        self,
        *,
        specification: DesignSpecification | FeatureDesignSpecification,
        original_prompt: str,
        source_type: str = "text",
        design_id: str | None = None,
        name: str | None = None,
        description: str = "",
        modification_instruction: str | None = None,
        provider_name: str = "unknown",
        model_name: str = "",
        operation_id: str | None = None,
        cad_confirmed: bool = False,
        cad_entity_id: str | None = None,
        cad_document_key: str | None = None,
        expected_base_revision: int | None = None,
        restored_from_revision_id: str | None = None,
    ) -> dict[str, Any]:
        """
        Create a persistent design (or append a new revision to an existing design) atomically.
        Marks revision as 'committed' ONLY when `cad_confirmed=True`; otherwise stores 'validated' / 'pending'
        and keeps `designs.current_revision_id` unchanged until confirmation arrives.
        """
        self.ensure_initialized()
        now = _utc_now()
        clean_id = (design_id or f"des-{uuid4().hex[:12]}").strip()
        analysis_dict = _try_compute_analysis(specification)
        rev_status = "committed" if cad_confirmed else ("validated" if specification.status == "ready" else "pending")
        payload_fingerprint = hashlib.sha256(
            json.dumps(
                {
                    "spec": specification.model_dump(mode="json"),
                    "source_type": source_type,
                    "modification_instruction": modification_instruction,
                    "restored_from": restored_from_revision_id,
                },
                sort_keys=True,
            ).encode("utf-8")
        ).hexdigest()

        with get_connection(self._db_path) as conn:
            conn.execute("BEGIN IMMEDIATE;")

            if operation_id:
                existing_op = conn.execute(
                    "SELECT request_hash, response_json FROM idempotency_keys WHERE operation_key = ?;",
                    (f"{clean_id}:{operation_id}",),
                ).fetchone()
                if existing_op is not None:
                    stored_hash = existing_op["request_hash"]
                    if stored_hash and stored_hash != payload_fingerprint:
                        cur_rev = conn.execute("SELECT current_revision_number FROM designs WHERE id = ?;", (clean_id,)).fetchone()
                        cur_num = int(cur_rev["current_revision_number"] or 0) if cur_rev is not None else 0
                        raise RevisionConflictError(
                            f"Operation ID '{operation_id}' was already used on design '{clean_id}' with a different payload.",
                            current_revision=cur_num,
                            expected_revision=expected_base_revision if expected_base_revision is not None else cur_num,
                        )
                    return json.loads(existing_op["response_json"])

            existing_design = conn.execute("SELECT * FROM designs WHERE id = ?;", (clean_id,)).fetchone()

            if existing_design is None:
                if expected_base_revision is not None and expected_base_revision != 0:
                    raise RevisionConflictError(
                        f"Design '{clean_id}' does not exist; expected_revision {expected_base_revision} is stale.",
                        current_revision=0,
                        expected_revision=expected_base_revision,
                    )
                display_name = (name or (specification.name if isinstance(specification, FeatureDesignSpecification) else f"{specification.model_type.replace('_', ' ').title()} ({clean_id})")).strip()
                rev_id = f"rev-{uuid4().hex[:12]}"
                rev_number = 1
                parent_rev_id = None
                conn.execute(
                    """
                    INSERT INTO designs (
                        id, name, description, model_type, source_type, original_prompt,
                        current_revision_id, current_revision_number, status, created_at, updated_at
                    ) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?);
                    """,
                    (
                        clean_id,
                        display_name,
                        description,
                        _spec_model_label(specification),
                        source_type,
                        original_prompt,
                        rev_id if cad_confirmed else None,
                        rev_number if cad_confirmed else 0,
                        "committed" if cad_confirmed else specification.status,
                        now,
                        now,
                    ),
                )
            else:
                committed_rev_num = int(existing_design["current_revision_number"] or 0)
                if expected_base_revision is not None and expected_base_revision != committed_rev_num:
                    raise RevisionConflictError(
                        f"Design '{clean_id}' is currently at revision {committed_rev_num}; "
                        f"expected revision {expected_base_revision} is stale.",
                        current_revision=committed_rev_num,
                        expected_revision=expected_base_revision,
                    )
                max_row = conn.execute(
                    "SELECT COALESCE(MAX(revision_number), 0) AS max_num FROM design_revisions WHERE design_id = ?;",
                    (clean_id,),
                ).fetchone()
                rev_number = int(max_row["max_num"]) + 1 if max_row is not None else 1
                rev_id = f"rev-{uuid4().hex[:12]}"
                parent_rev_id = existing_design["current_revision_id"]
                if cad_confirmed:
                    conn.execute(
                        """
                        UPDATE designs
                        SET model_type = ?, current_revision_id = ?, current_revision_number = ?,
                            status = 'committed', updated_at = ?
                        WHERE id = ?;
                        """,
                        (_spec_model_label(specification), rev_id, rev_number, now, clean_id),
                    )
                else:
                    conn.execute(
                        "UPDATE designs SET updated_at = ? WHERE id = ?;",
                        (now, clean_id),
                    )

            conn.execute(
                """
                INSERT INTO design_revisions (
                    id, design_id, revision_number, parent_revision_id, restored_from_revision_id,
                    specification_json, modification_instruction, source_type, engineering_analysis_json,
                    provider_name, model_name, revision_status, operation_id, cad_entity_id,
                    cad_document_key, error_message, created_at, committed_at
                ) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?);
                """,
                (
                    rev_id,
                    clean_id,
                    rev_number,
                    parent_rev_id,
                    restored_from_revision_id,
                    specification.model_dump_json(),
                    modification_instruction,
                    source_type,
                    json.dumps(analysis_dict) if analysis_dict is not None else None,
                    provider_name,
                    model_name,
                    rev_status,
                    operation_id,
                    cad_entity_id,
                    cad_document_key,
                    None,
                    now,
                    now if cad_confirmed else None,
                ),
            )

            design_row = conn.execute("SELECT * FROM designs WHERE id = ?;", (clean_id,)).fetchone()
            rev_row = conn.execute("SELECT * FROM design_revisions WHERE id = ?;", (rev_id,)).fetchone()
            payload = {
                "design": self._design_summary_from_row(conn, design_row),
                "revision": _row_to_revision_dict(rev_row),
            }

            if operation_id:
                conn.execute(
                    """
                    INSERT OR REPLACE INTO idempotency_keys (
                        operation_key, design_id, revision_id, operation_type, request_hash, response_json, created_at
                    ) VALUES (?, ?, ?, ?, ?, ?, ?);
                    """,
                    (
                        f"{clean_id}:{operation_id}",
                        clean_id,
                        rev_id,
                        "create_or_append",
                        payload_fingerprint,
                        json.dumps(payload),
                        now,
                    ),
                )

            return payload

    def confirm_revision(
        self,
        *,
        design_id: str,
        revision_id: str,
        succeeded: bool,
        expected_base_revision: int | None = None,
        operation_id: str | None = None,
        cad_entity_id: str | None = None,
        cad_document_key: str | None = None,
        measured_volume_mm3: float | None = None,
        error_code: str | None = None,
        error_message: str | None = None,
    ) -> dict[str, Any]:
        """
        Atomically commit or fail a pending/validated CAD revision after plugin execution.
        Idempotent for repeated confirmations matching the already-committed state.
        """
        self.ensure_initialized()
        now = _utc_now()

        with get_connection(self._db_path) as conn:
            conn.execute("BEGIN IMMEDIATE;")

            design_row = conn.execute("SELECT * FROM designs WHERE id = ?;", (design_id,)).fetchone()
            if design_row is None:
                raise ResourceNotFoundError("DESIGN_NOT_FOUND", f"Design '{design_id}' was not found.")

            rev_row = conn.execute(
                "SELECT * FROM design_revisions WHERE id = ? AND design_id = ?;",
                (revision_id, design_id),
            ).fetchone()
            if rev_row is None:
                raise ResourceNotFoundError(
                    "REVISION_NOT_FOUND",
                    f"Revision '{revision_id}' does not exist for design '{design_id}'.",
                )

            current_committed_num = int(design_row["current_revision_number"] or 0)
            target_rev_num = int(rev_row["revision_number"])

            # Check out-of-order stale confirmation BEFORE idempotent replay shortcut
            if succeeded and target_rev_num < current_committed_num:
                same_op = operation_id is not None and rev_row["operation_id"] == operation_id
                if not same_op:
                    raise RevisionConflictError(
                        f"Cannot commit older revision #{target_rev_num} while design '{design_id}' is at revision #{current_committed_num}.",
                        current_revision=current_committed_num,
                        expected_revision=expected_base_revision if expected_base_revision is not None else current_committed_num,
                    )

            # Idempotent repeat of already-committed current revision (or matching operation_id replay)
            if rev_row["revision_status"] == "committed":
                if succeeded and (operation_id is None or rev_row["operation_id"] in (None, operation_id)):
                    return {
                        "idempotent_replay": True,
                        "design": self._design_summary_from_row(conn, design_row),
                        "revision": _row_to_revision_dict(rev_row),
                    }
                raise RevisionConflictError(
                    f"Revision '{revision_id}' (#{target_rev_num}) is already committed.",
                    current_revision=current_committed_num,
                    expected_revision=expected_base_revision if expected_base_revision is not None else current_committed_num,
                )

            if rev_row["revision_status"] == "failed":
                if not succeeded:
                    return {
                        "idempotent_replay": True,
                        "design": self._design_summary_from_row(conn, design_row),
                        "revision": _row_to_revision_dict(rev_row),
                    }
                raise RevisionConflictError(
                    f"Cannot commit failed revision '{revision_id}' (#{target_rev_num}); create a new validated candidate first.",
                    current_revision=current_committed_num,
                    expected_revision=expected_base_revision if expected_base_revision is not None else current_committed_num,
                )

            if succeeded and target_rev_num <= current_committed_num:
                raise RevisionConflictError(
                    f"Cannot commit older revision #{target_rev_num} while design '{design_id}' is at revision #{current_committed_num}.",
                    current_revision=current_committed_num,
                    expected_revision=expected_base_revision if expected_base_revision is not None else current_committed_num,
                )

            if expected_base_revision is not None and expected_base_revision != current_committed_num:
                raise RevisionConflictError(
                    f"Stale CAD confirmation: design '{design_id}' is at committed revision {current_committed_num}, "
                    f"expected base revision {expected_base_revision}.",
                    current_revision=current_committed_num,
                    expected_revision=expected_base_revision,
                )

            if succeeded:
                spec_obj = json.loads(rev_row["specification_json"])
                updated_analysis_json: str | None = rev_row["engineering_analysis_json"]
                if _is_feature_spec_dict(spec_obj) and measured_volume_mm3 is not None and measured_volume_mm3 > 0:
                    fspec = FeatureDesignSpecification.model_validate(spec_obj)
                    native_ana = analyze_feature_design(fspec, measured_volume_mm3=measured_volume_mm3)
                    if native_ana.get("valid"):
                        updated_analysis_json = json.dumps(
                            {
                                "valid": True,
                                "model_type": "feature_graph",
                                "representation": "feature_graph",
                                "units": "mm",
                                "net_volume_mm3": native_ana["volume_mm3"],
                                "volume_mm3": native_ana["volume_mm3"],
                                "volume_source": "native_cad",
                                "material": native_ana["material"],
                                "material_density_kg_m3": native_ana["density_kg_m3"],
                                "estimated_mass_grams": native_ana["mass_g"],
                                "estimated_mass_kg": native_ana["mass_kg"],
                                "warnings": native_ana.get("warnings", []),
                                "assumptions": native_ana.get("assumptions", []),
                            }
                        )
                conn.execute(
                    """
                    UPDATE design_revisions
                    SET revision_status = 'committed', cad_entity_id = ?, cad_document_key = ?,
                        measured_volume_mm3 = COALESCE(?, measured_volume_mm3),
                        engineering_analysis_json = ?,
                        operation_id = COALESCE(?, operation_id), committed_at = ?, error_message = NULL
                    WHERE id = ?;
                    """,
                    (cad_entity_id, cad_document_key, measured_volume_mm3, updated_analysis_json, operation_id, now, revision_id),
                )
                conn.execute(
                    """
                    UPDATE designs
                    SET model_type = ?, current_revision_id = ?, current_revision_number = ?,
                        status = 'committed', updated_at = ?
                    WHERE id = ?;
                    """,
                    (spec_obj.get("model_type", design_row["model_type"]), revision_id, target_rev_num, now, design_id),
                )
            else:
                err_text = error_message or error_code or "CAD generation failed."
                conn.execute(
                    """
                    UPDATE design_revisions
                    SET revision_status = 'failed', operation_id = COALESCE(?, operation_id),
                        error_message = ?
                    WHERE id = ?;
                    """,
                    (operation_id, err_text, revision_id),
                )
                conn.execute(
                    "UPDATE designs SET updated_at = ? WHERE id = ?;",
                    (now, design_id),
                )

            updated_design = conn.execute("SELECT * FROM designs WHERE id = ?;", (design_id,)).fetchone()
            updated_rev = conn.execute("SELECT * FROM design_revisions WHERE id = ?;", (revision_id,)).fetchone()
            return {
                "idempotent_replay": False,
                "design": self._design_summary_from_row(conn, updated_design),
                "revision": _row_to_revision_dict(updated_rev),
            }

    def prepare_restore_revision(
        self,
        *,
        design_id: str,
        target_revision_id: str,
        expected_base_revision: int | None = None,
        operation_id: str | None = None,
    ) -> dict[str, Any]:
        """
        Restore an exact historical revision snapshot safely (zero AI calls).
        Validates the historical snapshot under current engineering rules and creates a new
        'validated' restoration candidate without deleting or mutating earlier revisions.
        """
        self.ensure_initialized()
        with get_connection(self._db_path) as conn:
            design_row = conn.execute("SELECT * FROM designs WHERE id = ?;", (design_id,)).fetchone()
            if design_row is None:
                raise ResourceNotFoundError("DESIGN_NOT_FOUND", f"Design '{design_id}' was not found.")

            target_rev = conn.execute(
                "SELECT * FROM design_revisions WHERE id = ? AND design_id = ?;",
                (target_revision_id, design_id),
            ).fetchone()
            if target_rev is None:
                raise ResourceNotFoundError(
                    "REVISION_NOT_FOUND",
                    f"Revision '{target_revision_id}' does not belong to design '{design_id}'.",
                )

            raw_hist = json.loads(target_rev["specification_json"])
            if _is_feature_spec_dict(raw_hist):
                f_hist = FeatureDesignSpecification.model_validate(raw_hist)
                f_val = validate_feature_specification(f_hist)
                if not f_val.valid or f_val.normalized_spec is None:
                    raise EngineeringValidationError(f_val.errors)
                restored_spec: DesignSpecification | FeatureDesignSpecification = f_val.normalized_spec
            else:
                historical_spec = DesignSpecification.model_validate(raw_hist)
                validation = validate_design_specification(historical_spec)
                if not validation.valid:
                    raise EngineeringValidationError(validation.errors)
                restored_spec = validation.specification
            target_num = int(target_rev["revision_number"])

        return self.create_or_append_design(
            design_id=design_id,
            specification=restored_spec,
            original_prompt=design_row["original_prompt"],
            source_type="restoration",
            modification_instruction=f"Restore from Revision {target_num} ({target_revision_id})",
            provider_name="history_restore",
            model_name="immutable_snapshot",
            operation_id=operation_id,
            cad_confirmed=False,
            expected_base_revision=expected_base_revision,
            restored_from_revision_id=target_revision_id,
        )

    def get_design(self, design_id: str) -> dict[str, Any]:
        self.ensure_initialized()
        with get_connection(self._db_path, read_only=True) as conn:
            design_row = conn.execute("SELECT * FROM designs WHERE id = ?;", (design_id,)).fetchone()
            if design_row is None:
                raise ResourceNotFoundError("DESIGN_NOT_FOUND", f"Design '{design_id}' was not found.")

            rev_rows = conn.execute(
                "SELECT * FROM design_revisions WHERE design_id = ? ORDER BY revision_number DESC;",
                (design_id,),
            ).fetchall()
            revisions = [_row_to_revision_dict(r) for r in rev_rows]

            current_rev = None
            if design_row["current_revision_id"]:
                current_rev = next(
                    (r for r in revisions if r["revision_id"] == design_row["current_revision_id"]),
                    None,
                )
            if current_rev is None and revisions:
                current_rev = revisions[0]

            return {
                "design": self._design_summary_from_row(conn, design_row),
                "current_revision": current_rev,
                "current_specification": current_rev["specification"] if current_rev else None,
                "engineering_analysis": current_rev["engineering_analysis"] if current_rev else None,
                "revisions": revisions,
            }

    def update_design_metadata(
        self,
        design_id: str,
        *,
        name: str | None = None,
        description: str | None = None,
    ) -> dict[str, Any]:
        """Update design name or description cleanly without creating a geometry revision."""
        self.ensure_initialized()
        now = _utc_now()
        with get_connection(self._db_path) as conn:
            conn.execute("BEGIN IMMEDIATE;")
            design_row = conn.execute("SELECT * FROM designs WHERE id = ?;", (design_id,)).fetchone()
            if design_row is None:
                raise ResourceNotFoundError("DESIGN_NOT_FOUND", f"Design '{design_id}' was not found.")
            new_name = name.strip() if isinstance(name, str) and name.strip() else design_row["name"]
            new_desc = description.strip() if isinstance(description, str) else design_row["description"]
            conn.execute(
                "UPDATE designs SET name = ?, description = ?, updated_at = ? WHERE id = ?;",
                (new_name, new_desc, now, design_id),
            )
            updated = conn.execute("SELECT * FROM designs WHERE id = ?;", (design_id,)).fetchone()
            return self._design_summary_from_row(conn, updated)

    def list_revisions(self, design_id: str) -> list[dict[str, Any]]:
        self.ensure_initialized()
        with get_connection(self._db_path) as conn:
            design_row = conn.execute("SELECT id FROM designs WHERE id = ?;", (design_id,)).fetchone()
            if design_row is None:
                raise ResourceNotFoundError("DESIGN_NOT_FOUND", f"Design '{design_id}' was not found.")
            rows = conn.execute(
                "SELECT * FROM design_revisions WHERE design_id = ? ORDER BY revision_number DESC;",
                (design_id,),
            ).fetchall()
            return [_row_to_revision_dict(r) for r in rows]

    def get_revision(self, design_id: str, revision_id: str) -> dict[str, Any]:
        self.ensure_initialized()
        with get_connection(self._db_path) as conn:
            row = conn.execute(
                "SELECT * FROM design_revisions WHERE id = ? AND design_id = ?;",
                (revision_id, design_id),
            ).fetchone()
            if row is None:
                raise ResourceNotFoundError(
                    "REVISION_NOT_FOUND",
                    f"Revision '{revision_id}' was not found for design '{design_id}'.",
                )
            return _row_to_revision_dict(row)

    def list_designs(
        self,
        *,
        query: str | None = None,
        model_type: str | None = None,
        source_type: str | None = None,
        status: str | None = None,
        sort_by: str = "updated_at",
        sort_order: str = "desc",
        limit: int = 25,
        offset: int = 0,
    ) -> dict[str, Any]:
        self.ensure_initialized()
        safe_limit = max(1, min(int(limit), 100))
        safe_offset = max(0, int(offset))
        order_col = "created_at" if sort_by == "created_at" else "updated_at"
        order_dir = "ASC" if str(sort_order).lower() == "asc" else "DESC"

        clauses: list[str] = []
        params: list[Any] = []
        if query and query.strip():
            like_term = f"%{query.strip()}%"
            clauses.append("(d.name LIKE ? OR d.original_prompt LIKE ? OR d.id LIKE ?)")
            params.extend([like_term, like_term, like_term])
        if model_type and model_type.strip():
            clauses.append("d.model_type = ?")
            params.append(model_type.strip().lower())
        if source_type and source_type.strip():
            clauses.append("d.source_type = ?")
            params.append(source_type.strip().lower())
        if status and status.strip():
            clauses.append("d.status = ?")
            params.append(status.strip().lower())

        where_sql = f"WHERE {' AND '.join(clauses)}" if clauses else ""

        with get_connection(self._db_path, read_only=True) as conn:
            total_row = conn.execute(
                f"SELECT COUNT(*) AS cnt FROM designs d {where_sql};",
                params,
            ).fetchone()
            total = int(total_row["cnt"]) if total_row is not None else 0

            rows = conn.execute(
                f"""
                SELECT d.*, r.engineering_analysis_json AS current_analysis_json
                FROM designs d
                LEFT JOIN design_revisions r ON d.current_revision_id = r.id
                {where_sql}
                ORDER BY d.{order_col} {order_dir}
                LIMIT ? OFFSET ?;
                """,
                params + [safe_limit, safe_offset],
            ).fetchall()
            items: list[dict[str, Any]] = []
            for row in rows:
                analysis_raw = row["current_analysis_json"]
                if analysis_raw is None and not row["current_revision_id"]:
                    fallback_rev = conn.execute(
                        "SELECT engineering_analysis_json FROM design_revisions WHERE design_id = ? ORDER BY revision_number DESC LIMIT 1;",
                        (row["id"],),
                    ).fetchone()
                    analysis_raw = fallback_rev["engineering_analysis_json"] if fallback_rev is not None else None
                analysis = json.loads(analysis_raw) if analysis_raw else None
                items.append(
                    {
                        "design_id": row["id"],
                        "name": row["name"],
                        "description": row["description"],
                        "model_type": row["model_type"],
                        "source_type": row["source_type"],
                        "original_prompt": row["original_prompt"],
                        "current_revision_id": row["current_revision_id"],
                        "current_revision_number": int(row["current_revision_number"] or 0),
                        "status": row["status"],
                        "engineering_summary": _analysis_summary_text(analysis),
                        "created_at": row["created_at"],
                        "updated_at": row["updated_at"],
                    }
                )
            return {"items": items, "total": total, "limit": safe_limit, "offset": safe_offset}

    def save_clarification_session(
        self,
        *,
        session_id: str | None = None,
        design_id: str | None,
        base_revision_id: str | None,
        pending_specification: DesignSpecification,
        context_status: str = "active",
    ) -> dict[str, Any]:
        self.ensure_initialized()
        now = _utc_now()
        cid = session_id or f"clar-{uuid4().hex[:12]}"
        with get_connection(self._db_path) as conn:
            conn.execute(
                """
                INSERT OR REPLACE INTO clarification_sessions (
                    id, design_id, base_revision_id, pending_specification_json,
                    missing_parameters_json, clarification_questions_json,
                    context_status, created_at, updated_at
                ) VALUES (
                    ?, ?, ?, ?, ?, ?, ?,
                    COALESCE((SELECT created_at FROM clarification_sessions WHERE id = ?), ?),
                    ?
                );
                """,
                (
                    cid,
                    design_id,
                    base_revision_id,
                    pending_specification.model_dump_json(),
                    json.dumps(pending_specification.missing_parameters),
                    json.dumps(pending_specification.clarification_questions),
                    context_status,
                    cid,
                    now,
                    now,
                ),
            )
        return {
            "session_id": cid,
            "design_id": design_id,
            "context_status": context_status,
            "updated_at": now,
        }

    def generate_and_store_report(
        self,
        *,
        specification: DesignSpecification | None = None,
        design_id: str | None = None,
        revision_id: str | None = None,
        report_format: str = "json",
        include_history: bool = True,
    ) -> dict[str, Any]:
        """
        Generate an engineering report for a specific stored design revision (preferred)
        or a validated stateless DesignSpecification. Never regenerates snapshots via AI.
        """
        self.ensure_initialized()
        now = _utc_now()
        report_id = f"rep-{uuid4().hex[:12]}"

        design_name = "Ad-hoc Validated Design"
        input_source = "api"
        original_prompt = ""
        revision_number: int | None = None
        revision_status: str | None = None
        revision_summary_list: list[dict[str, Any]] = []
        resolved_spec: DesignSpecification

        with get_connection(self._db_path) as conn:
            if design_id:
                design_row = conn.execute("SELECT * FROM designs WHERE id = ?;", (design_id,)).fetchone()
                if design_row is None:
                    raise ResourceNotFoundError("DESIGN_NOT_FOUND", f"Design '{design_id}' was not found.")
                design_name = design_row["name"]
                input_source = design_row["source_type"]
                original_prompt = design_row["original_prompt"]

                if revision_id:
                    rev_row = conn.execute(
                        "SELECT * FROM design_revisions WHERE id = ? AND design_id = ?;",
                        (revision_id, design_id),
                    ).fetchone()
                    if rev_row is None:
                        raise ResourceNotFoundError(
                            "REVISION_NOT_FOUND",
                            f"Revision '{revision_id}' was not found for design '{design_id}'.",
                        )
                elif design_row["current_revision_id"]:
                    rev_row = conn.execute(
                        "SELECT * FROM design_revisions WHERE id = ?;",
                        (design_row["current_revision_id"],),
                    ).fetchone()
                else:
                    rev_row = conn.execute(
                        "SELECT * FROM design_revisions WHERE design_id = ? ORDER BY revision_number DESC LIMIT 1;",
                        (design_id,),
                    ).fetchone()

                if rev_row is None:
                    raise ResourceNotFoundError(
                        "REVISION_NOT_FOUND",
                        f"No revisions recorded for design '{design_id}'.",
                    )

                revision_id = rev_row["id"]
                revision_number = int(rev_row["revision_number"])
                revision_status = rev_row["revision_status"]
                input_source = rev_row["source_type"]
                resolved_spec = _parse_any_spec(json.loads(rev_row["specification_json"]))

                if include_history:
                    all_revs = conn.execute(
                        "SELECT id, revision_number, revision_status, modification_instruction, created_at, committed_at "
                        "FROM design_revisions WHERE design_id = ? ORDER BY revision_number ASC;",
                        (design_id,),
                    ).fetchall()
                    revision_summary_list = [
                        {
                            "revision_id": r["id"],
                            "revision_number": int(r["revision_number"]),
                            "revision_status": r["revision_status"],
                            "modification_instruction": r["modification_instruction"],
                            "created_at": r["created_at"],
                            "committed_at": r["committed_at"],
                        }
                        for r in all_revs
                    ]
            else:
                if specification is None:
                    raise ValueError("Provide either 'design_id' or 'specification' to generate a report.")
                resolved_spec = specification

        if isinstance(resolved_spec, FeatureDesignSpecification):
            f_val = validate_feature_specification(resolved_spec)
            if not f_val.valid or f_val.normalized_spec is None:
                raise EngineeringValidationError(f_val.errors)
            f_ana = analyze_feature_design(f_val.normalized_spec)
            mat_prop = lookup_material(f_ana["material"])
            limitations = [
                "Design passes deterministic Phase 2 feature dependency & geometry validation rules only.",
                "No finite element analysis (FEA), structural stress, factor of safety, or thread certification is established.",
            ]
            f_vol = f_ana.get("volume_mm3")
            f_mass_g = f_ana.get("mass_g")
            report_payload: dict[str, Any] = {
                "report_id": report_id,
                "design_id": design_id,
                "revision_id": revision_id,
                "revision_number": revision_number,
                "revision_status": revision_status,
                "design_name": design_name,
                "model_type": "feature_graph",
                "representation": "feature_graph",
                "input_source": input_source,
                "original_prompt": original_prompt,
                "units": "mm",
                "parameters": dict(f_val.normalized_spec.parameters),
                "feature_count": len(f_val.normalized_spec.features),
                "material": f_ana["material"],
                "nominal_density_kg_m3": mat_prop.density_kg_m3 if mat_prop is not None else None,
                "area_mm2": None,
                "gross_volume_mm3": f_vol,
                "removed_volume_mm3": None,
                "net_volume_mm3": f_vol,
                "volume_source": f_ana.get("volume_source"),
                "volume_cm3": round(f_vol / 1000.0, 6) if f_vol is not None else None,
                "estimated_mass_grams": f_mass_g,
                "estimated_mass_kg": f_ana.get("mass_kg"),
                "validation_outcome": {"valid": True, "warnings": list(f_ana.get("warnings", []))},
                "warnings": list(f_ana.get("warnings", [])),
                "revision_history_summary": revision_summary_list,
                "limitations": limitations,
                "generated_at": now,
                "format": report_format,
            }
            if report_format == "text":
                vol_str = f"{f_vol:.4f} mm^3 ({f_ana.get('volume_source')})" if f_vol is not None else "Unavailable"
                mass_str = f"{f_mass_g:.4f} g" if f_mass_g is not None else "Unavailable (density unknown)"
                report_payload["report_text"] = "\n".join(
                    [
                        f"DESIGNSIM AI FEATURE ENGINEERING REPORT ({report_id})",
                        f"Generated At: {now}",
                        f"Design: {design_name} (ID={design_id or 'stateless'}, Rev={revision_number or 'N/A'})",
                        f"Representation: feature_graph ({len(f_val.normalized_spec.features)} features) | Material: {f_ana['material']}",
                        f"Net Volume: {vol_str}",
                        f"Estimated Mass: {mass_str}",
                        "Limitations: " + " ".join(limitations),
                    ]
                )
            if design_id and revision_id:
                with get_connection(self._db_path) as conn:
                    conn.execute(
                        "INSERT INTO engineering_reports (id, design_id, revision_id, format, report_json, created_at) VALUES (?, ?, ?, ?, ?, ?);",
                        (report_id, design_id, revision_id, report_format, json.dumps(report_payload), now),
                    )
            return report_payload

        validation = validate_design_specification(resolved_spec)
        if not validation.valid:
            raise EngineeringValidationError(validation.errors)

        analysis: AnalysisResponse = analyze_design(validation.specification)
        mat_prop = lookup_material(analysis.material)
        limitations = [
            "Design passes deterministic parametric geometric validation rules only.",
            "Theoretical volumes and masses rely on canonical CAD formulas and nominal material densities.",
            "No finite element analysis (FEA), structural stress, load capacity, factor of safety, fatigue, or manufacturing certification is established.",
        ]

        report_payload: dict[str, Any] = {
            "report_id": report_id,
            "design_id": design_id,
            "revision_id": revision_id,
            "revision_number": revision_number,
            "revision_status": revision_status,
            "design_name": design_name,
            "model_type": analysis.model_type,
            "input_source": input_source,
            "original_prompt": original_prompt,
            "units": analysis.units,
            "parameters": validation.specification.parameters.model_dump(exclude_none=True),
            "material": analysis.material,
            "nominal_density_kg_m3": mat_prop.density_kg_m3 if mat_prop is not None else None,
            "area_mm2": analysis.area_mm2,
            "gross_volume_mm3": analysis.gross_volume_mm3,
            "removed_volume_mm3": analysis.removed_volume_mm3,
            "net_volume_mm3": analysis.net_volume_mm3,
            "volume_cm3": analysis.volume_cm3,
            "estimated_mass_grams": analysis.estimated_mass_grams,
            "estimated_mass_kg": analysis.estimated_mass_kg,
            "validation_outcome": {
                "valid": True,
                "warnings": list(analysis.warnings),
            },
            "warnings": list(analysis.warnings),
            "revision_history_summary": revision_summary_list,
            "limitations": limitations,
            "generated_at": now,
            "format": report_format,
        }

        if report_format == "text":
            lines = [
                f"DESIGNSIM AI ENGINEERING REPORT ({report_id})",
                f"Generated At: {now}",
                f"Design: {design_name} (ID={design_id or 'stateless'}, Rev={revision_number or 'N/A'})",
                f"Model Type: {analysis.model_type} | Material: {analysis.material}",
                f"Net Volume: {analysis.net_volume_mm3:.4f} mm^3 ({analysis.volume_cm3:.4f} cm^3)",
                f"Estimated Mass: {f'{analysis.estimated_mass_grams:.4f} g' if analysis.estimated_mass_grams is not None else 'Unavailable (density unknown)'}",
                "Limitations: " + " ".join(limitations),
            ]
            report_payload["report_text"] = "\n".join(lines)

        if design_id and revision_id:
            with get_connection(self._db_path) as conn:
                conn.execute(
                    """
                    INSERT INTO engineering_reports (id, design_id, revision_id, format, report_json, created_at)
                    VALUES (?, ?, ?, ?, ?, ?);
                    """,
                    (report_id, design_id, revision_id, report_format, json.dumps(report_payload), now),
                )

        return report_payload

    def get_report(self, report_id: str) -> dict[str, Any]:
        self.ensure_initialized()
        with get_connection(self._db_path) as conn:
            row = conn.execute(
                "SELECT report_json FROM engineering_reports WHERE id = ?;",
                (report_id,),
            ).fetchone()
            if row is None:
                raise ResourceNotFoundError("REPORT_NOT_FOUND", f"Report '{report_id}' was not found.")
            return json.loads(row["report_json"])

    def get_idempotent_operation(
        self,
        design_id: str,
        operation_id: str,
        request_hash: str | None = None,
    ) -> dict[str, Any] | None:
        self.ensure_initialized()
        with get_connection(self._db_path) as conn:
            row = conn.execute(
                "SELECT request_hash, response_json FROM idempotency_keys WHERE operation_key = ?;",
                (f"{design_id}:{operation_id}",),
            ).fetchone()
            if row is None:
                return None
            if request_hash and row["request_hash"] and row["request_hash"] != request_hash:
                design_row = conn.execute("SELECT current_revision_number FROM designs WHERE id = ?;", (design_id,)).fetchone()
                cur_num = int(design_row["current_revision_number"] or 0) if design_row is not None else 0
                raise RevisionConflictError(
                    f"Operation ID '{operation_id}' was already used on design '{design_id}' with a different payload.",
                    current_revision=cur_num,
                    expected_revision=cur_num,
                )
            return json.loads(row["response_json"])

    def save_idempotent_operation(
        self,
        *,
        design_id: str,
        operation_id: str,
        operation_type: str,
        response_payload: dict[str, Any],
        revision_id: str | None = None,
        request_hash: str | None = None,
    ) -> None:
        self.ensure_initialized()
        with get_connection(self._db_path) as conn:
            conn.execute(
                """
                INSERT OR REPLACE INTO idempotency_keys (
                    operation_key, design_id, revision_id, operation_type, request_hash, response_json, created_at
                ) VALUES (?, ?, ?, ?, ?, ?, ?);
                """,
                (
                    f"{design_id}:{operation_id}",
                    design_id,
                    revision_id,
                    operation_type,
                    request_hash,
                    json.dumps(response_payload),
                    _utc_now(),
                ),
            )

    @staticmethod
    def _design_summary_from_row(conn: sqlite3.Connection, row: sqlite3.Row) -> dict[str, Any]:
        rev_row = None
        if row["current_revision_id"]:
            rev_row = conn.execute(
                "SELECT engineering_analysis_json FROM design_revisions WHERE id = ?;",
                (row["current_revision_id"],),
            ).fetchone()
        if rev_row is None:
            rev_row = conn.execute(
                "SELECT engineering_analysis_json FROM design_revisions WHERE design_id = ? ORDER BY revision_number DESC LIMIT 1;",
                (row["id"],),
            ).fetchone()
        analysis = (
            json.loads(rev_row["engineering_analysis_json"])
            if rev_row is not None and rev_row["engineering_analysis_json"]
            else None
        )
        return {
            "design_id": row["id"],
            "name": row["name"],
            "description": row["description"],
            "model_type": row["model_type"],
            "source_type": row["source_type"],
            "original_prompt": row["original_prompt"],
            "current_revision_id": row["current_revision_id"],
            "current_revision_number": int(row["current_revision_number"] or 0),
            "status": row["status"],
            "engineering_summary": _analysis_summary_text(analysis),
            "created_at": row["created_at"],
            "updated_at": row["updated_at"],
        }
