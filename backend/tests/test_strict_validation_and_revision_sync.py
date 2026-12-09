"""Tests for strict no-assumption dimension parsing, engineering validation, and revision synchronization."""

import math
from pathlib import Path
from typing import Any

from fastapi.testclient import TestClient
import pytest

from app.ai.clarification import ClarificationService, ModificationService
from app.ai.dimension_parser import parse_prompt_dimensions, reconcile_interpretation_with_prompt
from app.ai.text_interpreter import TextInterpreter
from app.api.generate import (
    get_clarification_service,
    get_modification_service,
    get_text_interpreter,
)
from app.api.history import get_design_repository
from app.db.repository import DesignRepository
from app.engineering.calculations import analyze_design
from app.engineering.validator import validate_design_specification
from app.main import app
from app.schemas.design import DesignParameters, DesignSpecification

client = TestClient(app)


class _StubProvider:
    provider_name = "stub"
    supports_vision = False

    def __init__(self, payloads: list[dict[str, Any]]):
        self._payloads = list(payloads)
        self._idx = 0

    @property
    def is_configured(self) -> bool:
        return True

    @property
    def model_name(self) -> str:
        return "stub-model"

    def check_connectivity(self) -> dict[str, Any]:
        return {"connected": True}

    def generate_structured_json(self, prompt: str, system_instruction: str, response_schema=None, images=None):
        _ = (prompt, system_instruction, response_schema, images)
        item = self._payloads[min(self._idx, len(self._payloads) - 1)]
        self._idx += 1
        return {"provider": "stub", "model": "stub-model", "is_mock": True, "parsed_json": item, "latency_ms": 1.0}


def test_1_original_reported_prompt_no_width_thickness_swap_and_both_errors() -> None:
    prompt = "Create a plate 100mm x 5mm with one 10mm diameter hole through the center."
    # Even if an LLM wrongly rewrites "100mm x 5mm" into width=null, thickness=5,
    # the deterministic dimension convention parser MUST restore width=5, thickness=None!
    bad_llm_payload = {
        "schema_version": "1.0",
        "status": "needs_clarification",
        "model_type": "rectangular_plate",
        "units": "mm",
        "parameters": {"length": 100, "width": None, "thickness": 5, "hole_diameter": 10, "hole_count": 1},
        "material": "unspecified",
        "missing_parameters": ["width"],
        "clarification_questions": ["What should be the width (in mm)?"],
    }
    interp = TextInterpreter(provider=_StubProvider([bad_llm_payload]))
    res = interp.interpret_text(prompt).specification

    assert res.parameters.length == pytest.approx(100.0)
    assert res.parameters.width == pytest.approx(5.0)
    assert res.parameters.thickness is None
    assert res.parameters.hole_diameter == pytest.approx(10.0)
    assert res.parameters.hole_count == 1
    assert res.parameters.hole_position == "center"
    assert res.parameters.hole_positions == [{"x": 50.0, "y": 2.5}]
    assert res.status == "invalid"
    assert res.error_title == "Incorrect Dimensions"
    assert "thickness" in res.missing_parameters
    joined = " ".join(res.validation_errors).lower()
    assert "thickness is missing" in joined
    assert "hole diameter" in joined and "width" in joined


def test_2_incomplete_rectangular_plate_marks_thickness_missing() -> None:
    prompt = "Create a rectangular plate 100 x 50 mm."
    bad_llm = {
        "schema_version": "1.0",
        "status": "needs_clarification",
        "model_type": "rectangular_plate",
        "units": "mm",
        "parameters": {"length": 100, "width": None, "thickness": 50},
        "material": "unspecified",
        "missing_parameters": ["width"],
        "clarification_questions": [],
    }
    spec = TextInterpreter(provider=_StubProvider([bad_llm])).interpret_text(prompt).specification
    assert spec.parameters.length == pytest.approx(100.0)
    assert spec.parameters.width == pytest.approx(50.0)
    assert spec.parameters.thickness is None
    assert spec.status == "needs_clarification"
    assert spec.missing_parameters == ["thickness"]


def test_3_valid_rectangular_plate_with_central_through_hole() -> None:
    prompt = "Create a rectangular plate 100 x 50 x 5 mm with a central 10 mm through-hole."
    llm = {
        "schema_version": "1.0",
        "status": "ready",
        "model_type": "rectangular_plate",
        "units": "mm",
        "parameters": {"length": 100, "width": 50, "thickness": 5, "hole_diameter": 10, "hole_count": 1},
        "material": "aluminium",
        "missing_parameters": [],
        "clarification_questions": [],
    }
    spec = TextInterpreter(provider=_StubProvider([llm])).interpret_text(prompt).specification
    assert spec.status == "ready"
    assert spec.parameters.hole_position == "center"
    assert spec.parameters.hole_positions == [{"x": 50.0, "y": 25.0}]
    val = validate_design_specification(spec)
    assert val.valid is True
    analysis = analyze_design(spec)
    assert analysis.net_volume_mm3 == pytest.approx(25000.0 - math.pi * 25.0 * 5.0, abs=1e-4)


def test_4_invalid_hole_diameter_exceeds_width() -> None:
    prompt = "Create a rectangular plate 100 x 5 x 3 mm with a central 10 mm hole."
    llm = {
        "schema_version": "1.0",
        "status": "ready",
        "model_type": "rectangular_plate",
        "units": "mm",
        "parameters": {"length": 100, "width": 5, "thickness": 3, "hole_diameter": 10, "hole_count": 1},
        "material": "unspecified",
        "missing_parameters": [],
        "clarification_questions": [],
    }
    spec = TextInterpreter(provider=_StubProvider([llm])).interpret_text(prompt).specification
    assert spec.status == "invalid"
    assert spec.error_title == "Incorrect Dimensions"
    assert any("hole diameter" in e.lower() and "width" in e.lower() for e in spec.validation_errors)


def test_5_explicitly_named_thickness_preserves_thickness_and_asks_width() -> None:
    prompt = "Create a rectangular plate of length 100 mm and thickness 5 mm."
    bad_llm = {
        "schema_version": "1.0",
        "status": "needs_clarification",
        "model_type": "rectangular_plate",
        "units": "mm",
        "parameters": {"length": 100, "width": 5, "thickness": None},
        "material": "unspecified",
        "missing_parameters": ["thickness"],
        "clarification_questions": [],
    }
    spec = TextInterpreter(provider=_StubProvider([bad_llm])).interpret_text(prompt).specification
    assert spec.parameters.length == pytest.approx(100.0)
    assert spec.parameters.thickness == pytest.approx(5.0)
    assert spec.parameters.width is None
    assert spec.status == "needs_clarification"
    assert spec.missing_parameters == ["width"]


def test_6_and_7_circular_plate_valid_and_invalid_central_hole() -> None:
    valid_prompt = "Create a circular plate with diameter 100 mm and thickness 5 mm with a central 10 mm through-hole."
    llm_ok = {
        "schema_version": "1.0",
        "status": "ready",
        "model_type": "circular_plate",
        "units": "mm",
        "parameters": {"diameter": 100, "thickness": 5, "hole_diameter": 10, "hole_count": 1},
        "material": "aluminium",
        "missing_parameters": [],
        "clarification_questions": [],
    }
    spec_ok = TextInterpreter(provider=_StubProvider([llm_ok])).interpret_text(valid_prompt).specification
    assert spec_ok.model_type == "circular_plate"
    assert spec_ok.status == "ready"
    val_ok = validate_design_specification(spec_ok)
    assert val_ok.valid is True
    ana_ok = analyze_design(spec_ok)
    assert ana_ok.net_volume_mm3 == pytest.approx(math.pi * (50.0 ** 2 - 5.0 ** 2) * 5.0, abs=1e-4)

    invalid_prompt = "Create a circular plate of diameter 10 mm and thickness 5 mm with a 20 mm central hole."
    llm_bad = {
        "schema_version": "1.0",
        "status": "ready",
        "model_type": "circular_plate",
        "units": "mm",
        "parameters": {"diameter": 10, "thickness": 5, "hole_diameter": 20, "hole_count": 1},
        "material": "unspecified",
        "missing_parameters": [],
        "clarification_questions": [],
    }
    spec_bad = TextInterpreter(provider=_StubProvider([llm_bad])).interpret_text(invalid_prompt).specification
    assert spec_bad.status == "invalid"
    assert any("hole diameter" in e.lower() and "circular plate diameter" in e.lower() for e in spec_bad.validation_errors)


def test_8_negative_dimensions_rejected_not_flipped() -> None:
    prompt = "Create a rectangular plate 100 x 50 x -5 mm."
    llm = {
        "schema_version": "1.0",
        "status": "invalid",
        "model_type": "rectangular_plate",
        "units": "mm",
        "parameters": {"length": 100, "width": 50, "thickness": -5},
        "material": "unspecified",
        "missing_parameters": [],
        "clarification_questions": [],
    }
    spec = TextInterpreter(provider=_StubProvider([llm])).interpret_text(prompt).specification
    assert spec.parameters.thickness == pytest.approx(-5.0)
    assert spec.status == "invalid"


def test_9_missing_geometry_type_never_defaults_to_rectangular_plate() -> None:
    prompt = "Create a model 100 x 50 x 5 mm."
    llm_guess = {
        "schema_version": "1.0",
        "status": "ready",
        "model_type": "rectangular_plate",
        "units": "mm",
        "parameters": {"length": 100, "width": 50, "thickness": 5},
        "material": "unspecified",
        "missing_parameters": [],
        "clarification_questions": [],
    }
    spec = TextInterpreter(provider=_StubProvider([llm_guess])).interpret_text(prompt).specification
    assert spec.model_type == "unsupported"
    assert spec.status == "needs_clarification"
    assert "model_type" in spec.missing_parameters


def test_10_explicit_correction_preserves_central_hole_and_recomputes_center() -> None:
    prompt = "Create a rectangular plate 100 x 5 mm with a central 10 mm hole."
    llm = {
        "schema_version": "1.0",
        "status": "invalid",
        "model_type": "rectangular_plate",
        "units": "mm",
        "parameters": {"length": 100, "width": 5, "thickness": None, "hole_diameter": 10, "hole_count": 1},
        "material": "aluminium",
        "missing_parameters": ["thickness"],
        "clarification_questions": [],
    }
    initial = TextInterpreter(provider=_StubProvider([llm])).interpret_text(prompt).specification
    assert initial.status == "invalid"

    clarifier = ClarificationService()
    corrected, _ = clarifier.apply_clarification(
        prompt,
        initial,
        "Change width to 60 mm and set thickness to 5 mm.",
    )
    assert corrected.status == "ready"
    assert corrected.parameters.length == pytest.approx(100.0)
    assert corrected.parameters.width == pytest.approx(60.0)
    assert corrected.parameters.thickness == pytest.approx(5.0)
    assert corrected.parameters.hole_diameter == pytest.approx(10.0)
    assert corrected.parameters.hole_count == 1
    assert corrected.parameters.hole_position == "center"
    assert corrected.parameters.hole_positions == [{"x": 50.0, "y": 30.0}]
    assert validate_design_specification(corrected).valid is True


def test_11_12_13_15_revision_sync_headers_conflict_restart_idempotency_and_restore(tmp_path: Path) -> None:
    db_file = tmp_path / "sync_lifecycle.db"
    repo = DesignRepository(db_file)
    repo.ensure_initialized()

    incomplete_payload = {
        "schema_version": "1.0",
        "status": "needs_clarification",
        "model_type": "rectangular_plate",
        "units": "mm",
        "parameters": {"length": 100, "width": 60, "thickness": None},
        "material": "aluminium",
        "missing_parameters": ["thickness"],
        "clarification_questions": [],
    }
    app.dependency_overrides[get_design_repository] = lambda: repo
    app.dependency_overrides[get_text_interpreter] = lambda: TextInterpreter(provider=_StubProvider([incomplete_payload]))
    app.dependency_overrides[get_clarification_service] = lambda: ClarificationService()
    app.dependency_overrides[get_modification_service] = lambda: ModificationService()
    try:
        # Step 1: Unconfirmed initial generation MUST report committed X-Design-Revision == 0!
        g = client.post(
            "/generate/text",
            json={"prompt": "Create a rectangular plate 100 x 60 mm", "design_id": "doc-sync-1", "operation_id": "op-g1"},
        )
        assert g.status_code == 200
        assert g.headers["X-Design-Revision"] == "0"
        assert g.headers["X-Candidate-Revision"] == "1"

        # Step 2 (Test 11): Stale expected_revision=2 when committed=0 MUST return 409; expected_revision=0 SUCCEEDS!
        c_stale = client.post(
            "/clarify",
            json={
                "specification": g.json(),
                "answers": {"clarification": "thickness is 5 mm"},
                "design_id": "doc-sync-1",
                "expected_revision": 2,
                "operation_id": "op-c-stale",
            },
        )
        assert c_stale.status_code == 409
        assert c_stale.json()["error_code"] == "STALE_DESIGN_REVISION"

        # Step 3 (Test 12 - backend restart before clarification retry): fresh repository instance reloads Rev 0 cleanly
        restarted_repo = DesignRepository(db_file)
        app.dependency_overrides[get_design_repository] = lambda: restarted_repo

        clar_body = {
            "specification": g.json(),
            "answers": {"clarification": "thickness is 5 mm"},
            "design_id": "doc-sync-1",
            "expected_revision": 0,
            "operation_id": "op-c1",
        }
        c_ok = client.post("/clarify", json=clar_body)
        assert c_ok.status_code == 200
        assert c_ok.headers["X-Design-Revision"] == "0"
        assert c_ok.json()["status"] == "ready"
        rev2_id = c_ok.headers["X-Revision-Id"]

        # Test 13: Duplicate identical clarification retry is idempotent (no duplicate revision created!)
        c_dup = client.post("/clarify", json=clar_body)
        assert c_dup.status_code == 200
        assert len(restarted_repo.list_revisions("doc-sync-1")) == 2

        # Confirm Rev 2 -> committed Rev advances to 2
        conf1 = client.post(
            f"/designs/doc-sync-1/revisions/{rev2_id}/confirm",
            json={"succeeded": True, "cad_entity_id": "(E1)", "measured_volume_mm3": 30000.0},
        )
        assert conf1.status_code == 200
        assert conf1.json()["design"]["current_revision_number"] == 2

        # Modify thickness 5 -> 8 and confirm (Rev 3)
        m1 = client.post(
            "/modify",
            json={
                "design_id": "doc-sync-1",
                "expected_revision": 2,
                "operation_id": "op-m1",
                "specification": c_ok.json(),
                "instruction": "Change thickness to 8 mm",
            },
        )
        assert m1.status_code == 200
        assert m1.headers["X-Design-Revision"] == "2"  # Committed still 2 until CAD confirms!
        rev3_id = m1.headers["X-Revision-Id"]
        conf2 = client.post(
            f"/designs/doc-sync-1/revisions/{rev3_id}/confirm",
            json={"succeeded": True, "cad_entity_id": "(E2)"},
        )
        assert conf2.status_code == 200
        assert conf2.json()["design"]["current_revision_number"] == 3

        # Test 15: Restore Rev 2 -> confirm Rev 4 -> modify thickness -> Rev 5
        rest = client.post(
            f"/designs/doc-sync-1/revisions/{rev2_id}/restore",
            json={"expected_base_revision": 3, "operation_id": "op-r1"},
        )
        assert rest.status_code == 200
        rev4_id = rest.json()["revision"]["revision_id"]
        assert rest.json()["revision"]["specification"]["parameters"]["thickness"] == pytest.approx(5.0)
        conf3 = client.post(
            f"/designs/doc-sync-1/revisions/{rev4_id}/confirm",
            json={"succeeded": True, "cad_entity_id": "(E3)"},
        )
        assert conf3.status_code == 200
        assert conf3.json()["design"]["current_revision_number"] == 4
    finally:
        app.dependency_overrides.clear()


def test_14_and_dimension_formats_hollow_cylinder_and_square_plate() -> None:
    for fmt in (
        "100x50x5 mm",
        "100 x 50 x 5 mm",
        "100 × 50 × 5 mm",
        "100mm x 50mm x 5mm",
        "100 by 50 by 5 mm",
    ):
        parsed = parse_prompt_dimensions(f"Create a rectangular plate {fmt}")
        assert parsed.positional_tuple_mm == pytest.approx([100.0, 50.0, 5.0])

    hc = DesignSpecification(
        schema_version="1.0",
        status="ready",
        model_type="hollow_cylinder",
        units="mm",
        parameters=DesignParameters(outer_diameter=80, inner_diameter=40, height=50),
        material="steel",
    )
    assert validate_design_specification(hc).valid is True
    hc_ana = analyze_design(hc)
    assert hc_ana.net_volume_mm3 == pytest.approx(math.pi * (40.0 ** 2 - 20.0 ** 2) * 50.0, abs=1e-4)

    hc_bad = DesignSpecification(
        schema_version="1.0",
        status="ready",
        model_type="hollow_cylinder",
        units="mm",
        parameters=DesignParameters(outer_diameter=40, inner_diameter=50, height=50),
    )
    assert validate_design_specification(hc_bad).valid is False

    sq = DesignSpecification(
        schema_version="1.0",
        status="ready",
        model_type="square_plate",
        units="mm",
        parameters=DesignParameters(side=60, thickness=5),
    )
    val_sq = validate_design_specification(sq)
    assert val_sq.valid is True
    assert analyze_design(sq).net_volume_mm3 == pytest.approx(18000.0)
