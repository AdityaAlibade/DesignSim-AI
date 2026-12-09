"""Day 5 Member 3 AI, computer vision, and safety stabilization regression tests."""

import asyncio
import json
from pathlib import Path

from fastapi.testclient import TestClient
import pytest

from app.ai.clarification import (
    ClarificationService,
    ModificationService,
    apply_missing_dimension_checks,
)
from app.ai.ollama_service import OllamaProviderError, _strict_ollama_schema
from app.ai.text_interpreter import TextInterpreter
from app.ai.vision_service import VisionService
from app.api.generate import get_text_interpreter
from app.main import app
from app.schemas.design import DesignParameters, DesignSpecification


def _mounting_plate_explicit_holes() -> DesignSpecification:
    return DesignSpecification(
        schema_version="1.0",
        status="ready",
        model_type="mounting_plate",
        units="mm",
        material="aluminium",
        parameters=DesignParameters(
            length=100.0,
            width=60.0,
            thickness=5.0,
            hole_diameter=8.0,
            hole_count=4,
            hole_positions=[
                {"x": 15.0, "y": 15.0},
                {"x": 75.0, "y": 10.0},
                {"x": 40.0, "y": 45.0},
                {"x": 85.0, "y": 45.0},
            ],
        ),
    )


def test_day5_percent_of_current_value_not_corrupted_as_raw_mm() -> None:
    """BUG-M3-001: 'Set thickness to 50% of its current value' must yield 2.5 mm, never 50 mm."""
    svc = ModificationService(provider=None)
    base = DesignSpecification(
        schema_version="1.0",
        status="ready",
        model_type="rectangular_plate",
        units="mm",
        parameters=DesignParameters(length=100.0, width=60.0, thickness=5.0),
        material="aluminium",
    )

    halved, _ = svc.apply_modification(base, "Set thickness to 50% of its current value.")
    assert halved.status == "ready"
    assert halved.parameters.thickness == pytest.approx(2.5)
    assert halved.parameters.length == 100.0
    assert halved.parameters.width == 60.0

    scaled_len, _ = svc.apply_modification(base, "Set length to 80% of its current value.")
    assert scaled_len.status == "ready"
    assert scaled_len.parameters.length == pytest.approx(80.0)
    assert scaled_len.parameters.thickness == 5.0

    invalid_zero, _ = svc.apply_modification(base, "Set thickness to 0% of its current value.")
    assert invalid_zero.status == "invalid"


def test_day5_move_explicit_hole_at_coordinate_and_ollama_schema() -> None:
    """BUG-M3-002: Move-at-(x,y) updates matching coordinate only; Ollama schema allows hole_positions."""
    svc = ModificationService(provider=None)
    base = _mounting_plate_explicit_holes()

    moved, _ = svc.apply_modification(base, "Move the hole at (15,15) to (20,20).")
    assert moved.status == "ready"
    assert moved.parameters.hole_positions == [
        {"x": 20.0, "y": 20.0},
        {"x": 75.0, "y": 10.0},
        {"x": 40.0, "y": 45.0},
        {"x": 85.0, "y": 45.0},
    ]

    unmatched, _ = svc.apply_modification(base, "Move the hole at (99,99) to (20,20).")
    assert unmatched.status == "needs_clarification"
    assert base.parameters.hole_positions[0] == {"x": 15.0, "y": 15.0}

    mod_schema = _strict_ollama_schema(type("ModificationPatch", (), {}), has_images=False)
    assert isinstance(mod_schema, dict)
    assert "hole_positions" in mod_schema["properties"]


def test_day5_vague_modifiers_and_cross_shape_alias_conflicts() -> None:
    """BUG-M3-003: Ambiguous adverbs & un-numbered edits clarify; cross-shape alias conflicts fail."""
    svc = ModificationService(provider=None)
    base = DesignSpecification(
        schema_version="1.0",
        status="ready",
        model_type="mounting_plate",
        units="mm",
        parameters=DesignParameters(
            length=100.0, width=60.0, thickness=5.0, hole_count=4, hole_diameter=8.0, edge_offset=10.0
        ),
        material="aluminium",
    )

    for vague in ("Make the holes slightly larger.", "Increase thickness.", "Make it a little thicker."):
        res, _ = svc.apply_modification(base, vague)
        assert res.status == "needs_clarification", f"Expected clarification for '{vague}'"
        assert res.parameters.thickness == 5.0

    mp_conflict = DesignSpecification(
        status="ready",
        model_type="mounting_plate",
        units="mm",
        parameters=DesignParameters(length=100.0, width=60.0, thickness=5.0, height=12.0),
    )
    assert apply_missing_dimension_checks(mp_conflict).status == "invalid"

    flange_bore_conflict = DesignSpecification(
        status="ready",
        model_type="circular_flange",
        units="mm",
        parameters=DesignParameters(outer_diameter=100.0, inner_diameter=40.0, bore_diameter=50.0, thickness=10.0),
    )
    assert apply_missing_dimension_checks(flange_bore_conflict).status == "invalid"


def test_day5_timeout_returns_504_and_vision_repair_attempts_tracked() -> None:
    """BUG-M3-004: Provider timeout returns HTTP 504; VisionService exposes repair_attempts."""

    class _TimeoutInterpreter:
        def interpret_text(self, prompt: str):
            _ = prompt
            raise TimeoutError("Upstream AI timeout")

    app.dependency_overrides[get_text_interpreter] = lambda: _TimeoutInterpreter()
    try:
        client = TestClient(app)
        resp = client.post("/generate/text", json={"prompt": "Create plate 100x60x5 mm."})
        assert resp.status_code == 504
        assert resp.json()["error_code"] == "AI_PROVIDER_TIMEOUT"
    finally:
        app.dependency_overrides.clear()

    class _ProviderErrorInterpreter:
        def interpret_text(self, prompt: str):
            _ = prompt
            raise OllamaProviderError("Ollama request timed out.")

    app.dependency_overrides[get_text_interpreter] = lambda: _ProviderErrorInterpreter()
    try:
        client = TestClient(app)
        resp = client.post("/generate/text", json={"prompt": "Create plate 100x60x5 mm."})
        assert resp.status_code == 503
        assert resp.json()["error_code"] == "AI_PROVIDER_UNAVAILABLE"
    finally:
        app.dependency_overrides.clear()

    class _RepairingVisionProvider:
        provider_name = "stub-vision"
        model_name = "stub"
        supports_vision = True
        calls = 0

        def generate_structured_json(self, **kwargs):
            _ = kwargs
            self.calls += 1
            if self.calls == 1:
                bad = {"schema_version": "1.0", "status": "complete", "model_type": "null", "units": "mm", "parameters": {}}
                return {"provider": "stub", "model": "stub", "raw_text": json.dumps(bad), "parsed_json": bad, "latency_ms": 1.0}
            good = {
                "schema_version": "1.0",
                "status": "ready",
                "model_type": "rectangular_plate",
                "units": "mm",
                "parameters": {"length": 100.0, "width": 60.0, "thickness": 5.0},
                "material": "unspecified",
                "missing_parameters": [],
                "clarification_questions": [],
            }
            return {"provider": "stub", "model": "stub", "raw_text": json.dumps(good), "parsed_json": good, "latency_ms": 1.0}

    repo = Path(__file__).resolve().parents[3]
    res = VisionService(provider=_RepairingVisionProvider(), max_repair_attempts=2).interpret_image(
        repo / "test-data" / "sketches" / "synthetic_rect_plate_100x60x5.png"
    )
    assert res.status == "ready"
    assert res.repair_attempts == 1


def test_day5_clarification_model_switch_complete_downgrade_and_async_fallback() -> None:
    """BUG-M3-005 & incomplete 'complete' status downgrade."""

    class _ModelSwitchProvider:
        provider_name = "stub"
        model_name = "stub"
        supports_vision = False

        def generate_structured_json(self, **kwargs):
            _ = kwargs
            payload = {
                "schema_version": "1.0",
                "status": "ready",
                "model_type": "cylinder",
                "units": "mm",
                "parameters": {"radius": 20.0, "height": 50.0},
                "material": "unspecified",
                "missing_parameters": [],
                "clarification_questions": [],
            }
            return {"provider": "stub", "model": "stub", "raw_text": json.dumps(payload), "parsed_json": payload, "latency_ms": 1.0}

    base_incomplete = DesignSpecification(
        schema_version="1.0",
        status="needs_clarification",
        model_type="rectangular_plate",
        units="mm",
        parameters=DesignParameters(),
        missing_parameters=["length", "width", "thickness"],
    )
    switched, _ = ClarificationService(provider=_ModelSwitchProvider()).apply_clarification(
        "Create a rectangular plate.",
        base_incomplete,
        "Actually make it a cylinder instead, radius 20 mm and height 50 mm.",
    )
    assert switched.model_type == "cylinder"
    assert switched.status == "ready"
    assert switched.parameters.radius == 20.0

    class _SyncOnlyCompleteStub:
        provider_name = "stub"
        model_name = "stub"
        supports_vision = False
        calls = 0

        def generate_structured_json(self, **kwargs):
            _ = kwargs
            self.calls += 1
            if self.calls == 1:
                return {"provider": "stub", "model": "stub", "raw_text": "{bad", "latency_ms": 1.0}
            payload = {
                "schema_version": "1.0",
                "status": "complete",
                "model_type": "rectangular_plate",
                "units": "mm",
                "parameters": {"length": 100.0},
                "material": "unspecified",
            }
            return {"provider": "stub", "model": "stub", "raw_text": json.dumps(payload), "parsed_json": payload, "latency_ms": 1.0}

    res = asyncio.run(TextInterpreter(provider=_SyncOnlyCompleteStub()).ainterpret_text("Create plate length 100 mm."))
    # "complete" with missing width/thickness MUST downgrade cleanly to needs_clarification, NEVER ready!
    assert res.specification.status == "needs_clarification"
    assert set(res.specification.missing_parameters) == {"width", "thickness"}


def test_day5_mixed_unit_recovery_triplet_conflict_blank_canvas_and_vague_clarify() -> None:
    """BUG-M3-006..009: Mixed-unit scaling, triplet conflict, blank canvas preservation, vague answer guard."""
    from app.ai.unit_normalizer import normalize_units_to_mm
    from app.api.generate import _finalize_spec_for_response

    # Mixed-unit recovery when LLM expressed 60 mm in metres (0.06) for "0.1 m, width 60 mm, 0.005 m"
    mixed_spec = DesignSpecification(
        status="ready",
        model_type="rectangular_plate",
        units="m",
        parameters=DesignParameters(length=0.1, width=0.06, thickness=0.005),
    )
    normalized, _ = normalize_units_to_mm(
        mixed_spec,
        source_prompt="Create a brass rectangular plate length 0.1 m, width 60 mm and thickness 0.005 m.",
    )
    assert normalized.units == "mm"
    assert normalized.parameters.length == pytest.approx(100.0)
    assert normalized.parameters.width == pytest.approx(60.0)
    assert normalized.parameters.thickness == pytest.approx(5.0)

    # Shorthand triplet vs explicit parameter conflict must block unsafe false-ready
    triplet_conflict = DesignSpecification(
        status="ready",
        model_type="rectangular_plate",
        units="mm",
        parameters=DesignParameters(length=120.0, width=60.0, thickness=5.0),
    )
    checked = apply_missing_dimension_checks(
        triplet_conflict,
        source_prompt="Create a 100 x 60 x 5 mm rectangular plate with length 120 mm.",
    )
    assert checked.status == "needs_clarification"

    # Blank unreadable canvas retains status="needs_clarification" through response finalizer
    blank_raw = DesignSpecification(
        status="needs_clarification",
        model_type="unsupported",
        units="mm",
        clarification_questions=["Uploaded image appears blank."],
    )
    assert _finalize_spec_for_response(blank_raw).status == "needs_clarification"

    # Complete sketch with zero missing parameters and non-conflict advisory promotes to ready cleanly
    complete_sketch_spec = DesignSpecification(
        status="needs_clarification",
        model_type="mounting_plate",
        units="mm",
        parameters=DesignParameters(
            length=100.0, width=60.0, thickness=5.0, hole_count=4, hole_diameter=8.0, edge_offset=10.0
        ),
        missing_parameters=[],
        clarification_questions=["Confirm fillet tolerance if required."],
    )
    assert _finalize_spec_for_response(complete_sketch_spec).status == "ready"

    # Vague clarification answer must never invoke provider or overwrite existing dimensions
    class _ForbiddenCallProvider:
        calls = 0

        def generate_structured_json(self, **kwargs):
            _ = kwargs
            self.calls += 1
            raise AssertionError("Provider should not be called for vague clarification answers")

    forbidden = _ForbiddenCallProvider()
    vague_res, _ = ClarificationService(provider=forbidden).apply_clarification(
        "Create a rectangular plate.",
        DesignSpecification(
            status="needs_clarification",
            model_type="rectangular_plate",
            units="mm",
            parameters=DesignParameters(length=100.0),
            missing_parameters=["width", "thickness"],
        ),
        "make it normal size",
    )
    assert forbidden.calls == 0
    assert vague_res.status == "needs_clarification"
    assert vague_res.parameters.length == 100.0

