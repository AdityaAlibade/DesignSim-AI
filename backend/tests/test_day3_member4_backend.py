"""Day 3 Member 4 automated backend, engineering, revision, and API integration tests."""

import json
import math
from pathlib import Path
from unittest.mock import patch

from fastapi.testclient import TestClient
import jsonschema
import pytest

from app.ai.clarification import ClarificationService, ModificationService
from app.ai.ollama_service import OllamaProviderError
from app.api.generate import (
    _DESIGN_REVISIONS,
    get_clarification_service,
    get_modification_service,
    get_text_interpreter,
)
from app.engineering.calculations import analyze_design
from app.engineering.materials import get_material_density
from app.engineering.validator import validate_design_specification
from app.main import app
from app.schemas.design import DesignParameters, DesignSpecification

client = TestClient(app)
REPO_ROOT = Path(__file__).resolve().parents[2]


def _base_mounting_plate() -> dict:
    return {
        "schema_version": "1.0",
        "status": "ready",
        "model_type": "mounting_plate",
        "units": "mm",
        "parameters": {
            "length": 100.0,
            "width": 60.0,
            "thickness": 5.0,
            "hole_diameter": 8.0,
            "hole_count": 4,
            "edge_offset": 10.0,
        },
        "material": "aluminium",
        "missing_parameters": [],
        "clarification_questions": [],
    }


def test_health_distinguishes_unreachable_ollama_without_exposing_secrets(monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.setenv("AI_PROVIDER", "ollama")
    monkeypatch.setenv("OLLAMA_MODEL", "gemma4:latest")
    monkeypatch.setenv("GEMINI_API_KEY", "AIzaSySecretDoNotLeak99999")

    with patch("app.api.health.httpx.get", side_effect=OSError("connection refused")):
        resp = client.get("/health")
    assert resp.status_code == 200
    body = resp.json()
    assert body["status"] == "healthy"
    assert body["ai_provider"] == "ollama"
    assert body["ollama_configured"] is True
    assert body["provider_available"] is False
    assert body["provider_ready"] is False
    assert body["provider_status"] == "unreachable"
    assert "AIzaSySecretDoNotLeak" not in resp.text


def test_day3_modify_cases_A_to_J_and_engineering_analysis() -> None:
    app.dependency_overrides[get_modification_service] = lambda: ModificationService()
    try:
        base = _base_mounting_plate()

        # Baseline volume & mass (28994.6903509 mm^3, aluminium 78.285664 g / steel 227.608319 g)
        base_an = client.post("/analyze", json={"specification": base})
        assert base_an.status_code == 200
        base_an_body = base_an.json()
        assert base_an_body["net_volume_mm3"] == pytest.approx(28994.6903509, abs=1e-4)
        assert base_an_body["volume_cm3"] == pytest.approx(28.994690, abs=1e-4)
        assert base_an_body["estimated_mass_grams"] == pytest.approx(78.285664, abs=1e-4)
        assert base_an_body["estimated_mass_kg"] == pytest.approx(0.078285664, abs=1e-6)

        # Case A: Absolute thickness -> 8 mm (volume 46391.5045614 mm^3)
        resp_a = client.post("/modify", json={"specification": base, "instruction": "Increase thickness to 8 mm."})
        assert resp_a.status_code == 200
        spec_a = resp_a.json()
        assert spec_a["status"] == "ready"
        assert spec_a["parameters"]["thickness"] == 8.0
        assert spec_a["parameters"]["length"] == 100.0
        assert client.post("/analyze", json={"specification": spec_a}).json()["net_volume_mm3"] == pytest.approx(46391.5045614, abs=1e-4)

        # Case B: Relative length +20 mm -> 120 mm (volume 34994.6903509 mm^3)
        resp_b = client.post("/modify", json={"specification": base, "instruction": "Increase length by 20 mm."})
        assert resp_b.status_code == 200
        spec_b = resp_b.json()
        assert spec_b["parameters"]["length"] == 120.0
        assert spec_b["parameters"]["width"] == 60.0
        assert client.post("/analyze", json={"specification": spec_b}).json()["net_volume_mm3"] == pytest.approx(34994.6903509, abs=1e-4)

        # Case C: Percentage width +25% -> 75 mm (volume 36494.6903509 mm^3)
        resp_c = client.post("/modify", json={"specification": base, "instruction": "Increase width by 25%."})
        assert resp_c.status_code == 200
        spec_c = resp_c.json()
        assert spec_c["parameters"]["width"] == pytest.approx(75.0)
        assert client.post("/analyze", json={"specification": spec_c}).json()["net_volume_mm3"] == pytest.approx(36494.6903509, abs=1e-4)

        # Case D: Multi-parameter 150 mm long and 80 mm wide (volume 58994.6903509 mm^3)
        resp_d = client.post("/modify", json={"specification": base, "instruction": "Make the plate 150 mm long and 80 mm wide."})
        assert resp_d.status_code == 200
        spec_d = resp_d.json()
        assert (spec_d["parameters"]["length"], spec_d["parameters"]["width"]) == (150.0, 80.0)
        assert client.post("/analyze", json={"specification": spec_d}).json()["net_volume_mm3"] == pytest.approx(58994.6903509, abs=1e-4)

        # Case E: Hole diameter -> 10 mm (volume 28429.2036732 mm^3)
        resp_e = client.post("/modify", json={"specification": base, "instruction": "Change hole diameter to 10 mm."})
        assert resp_e.status_code == 200
        spec_e = resp_e.json()
        assert spec_e["parameters"]["hole_diameter"] == 10.0
        assert client.post("/analyze", json={"specification": spec_e}).json()["net_volume_mm3"] == pytest.approx(28429.2036732, abs=1e-4)

        # Case F: Material -> steel (volume unchanged, mass recalculated with 7850 kg/m^3 -> 227.608319 g)
        resp_f = client.post("/modify", json={"specification": base, "instruction": "Change the material to steel."})
        assert resp_f.status_code == 200
        spec_f = resp_f.json()
        assert spec_f["material"] == "steel"
        an_f = client.post("/analyze", json={"specification": spec_f}).json()
        assert an_f["net_volume_mm3"] == pytest.approx(28994.6903509, abs=1e-4)
        assert an_f["material_density_kg_m3"] == 7850.0
        assert an_f["estimated_mass_grams"] == pytest.approx(227.6083192546, abs=1e-4)
        assert an_f["estimated_mass_kg"] == pytest.approx(0.227608319, abs=1e-6)

        # Case G: Invalid negative thickness -> 422 controlled rejection
        resp_g = client.post("/modify", json={"specification": base, "instruction": "Set thickness to -5 mm."})
        assert resp_g.status_code == 422
        assert resp_g.json()["error_code"] == "ENGINEERING_VALIDATION_FAILED"

        # Case H: Ambiguous comparative -> needs_clarification without inventing scale
        resp_h = client.post("/modify", json={"specification": base, "instruction": "Make the plate bigger."})
        assert resp_h.status_code == 200
        assert resp_h.json()["status"] == "needs_clarification"
        assert resp_h.json()["parameters"]["length"] == 100.0

        # Case I: Unsupported complex gear assembly
        resp_i = client.post("/modify", json={"specification": base, "instruction": "Add a complex gear assembly to the plate."})
        assert resp_i.status_code == 200
        assert resp_i.json()["status"] == "unsupported"

        # Case J: Missing design context -> 422 REQUEST_VALIDATION_ERROR
        resp_j = client.post("/modify", json={"instruction": "Increase thickness to 8 mm."})
        assert resp_j.status_code == 422
        assert resp_j.json()["error_code"] == "REQUEST_VALIDATION_ERROR"
    finally:
        app.dependency_overrides.clear()


def test_day3_multi_round_clarification_three_steps_to_ready() -> None:
    app.dependency_overrides[get_clarification_service] = lambda: ClarificationService()
    try:
        step0 = {
            "schema_version": "1.0",
            "status": "needs_clarification",
            "model_type": "rectangular_plate",
            "units": "mm",
            "parameters": {},
            "material": "unspecified",
            "missing_parameters": ["length", "width", "thickness"],
            "clarification_questions": [],
        }

        r1 = client.post("/clarify", json={"specification": step0, "answers": {"length": "100 mm"}, "original_prompt": "Create a rectangular plate."})
        assert r1.status_code == 200
        b1 = r1.json()
        assert b1["status"] == "needs_clarification"
        assert b1["parameters"]["length"] == 100.0
        assert set(b1["missing_parameters"]) == {"width", "thickness"}

        r2 = client.post("/clarify", json={"specification": b1, "answers": {"width": "60 mm"}, "original_prompt": "Create a rectangular plate."})
        assert r2.status_code == 200
        b2 = r2.json()
        assert b2["status"] == "needs_clarification"
        assert b2["parameters"]["length"] == 100.0
        assert b2["parameters"]["width"] == 60.0
        assert b2["missing_parameters"] == ["thickness"]

        r3 = client.post("/clarify", json={"specification": b2, "answers": {"thickness": "5 mm"}, "original_prompt": "Create a rectangular plate."})
        assert r3.status_code == 200
        b3 = r3.json()
        assert b3["status"] == "ready"
        assert b3["missing_parameters"] == []

        an = client.post("/analyze", json={"specification": b3})
        assert an.status_code == 200
        assert an.json()["net_volume_mm3"] == pytest.approx(30000.0, abs=1e-6)
    finally:
        app.dependency_overrides.clear()


def test_design_revision_guard_rejects_stale_and_preserves_on_failure() -> None:
    app.dependency_overrides[get_modification_service] = lambda: ModificationService()
    _DESIGN_REVISIONS.pop("doc-test-rev", None)
    try:
        base = _base_mounting_plate()

        ok1 = client.post(
            "/modify",
            json={
                "specification": base,
                "instruction": "Increase thickness to 8 mm.",
                "design_id": "doc-test-rev",
                "expected_revision": 0,
            },
        )
        assert ok1.status_code == 200
        assert ok1.headers.get("X-Design-Id") == "doc-test-rev"
        assert ok1.headers.get("X-Design-Revision") == "1"

        # Invalid modification must NOT advance revision
        bad = client.post(
            "/modify",
            json={
                "specification": ok1.json(),
                "instruction": "Set thickness to -2 mm.",
                "design_id": "doc-test-rev",
                "expected_revision": 1,
            },
        )
        assert bad.status_code == 422

        # Stale expected_revision=0 now rejected with 409 STALE_DESIGN_REVISION
        stale = client.post(
            "/modify",
            json={
                "specification": base,
                "instruction": "Increase length by 10 mm.",
                "design_id": "doc-test-rev",
                "expected_revision": 0,
            },
        )
        assert stale.status_code == 409
        assert stale.json()["error_code"] == "STALE_DESIGN_REVISION"
    finally:
        _DESIGN_REVISIONS.pop("doc-test-rev", None)
        app.dependency_overrides.clear()


def test_box_validation_analysis_and_mounting_plate_edge_cases() -> None:
    box_spec = DesignSpecification(
        model_type="box",
        units="mm",
        parameters=DesignParameters(length=100, width=60, height=40),
        material="abs_plastic",
    )
    assert validate_design_specification(box_spec).valid is True
    box_an = analyze_design(box_spec)
    assert box_an.net_volume_mm3 == pytest.approx(240000.0)
    assert box_an.material_density_kg_m3 == 1040.0

    box_mod = DesignSpecification(
        model_type="box",
        units="mm",
        parameters=DesignParameters(length=100, width=60, height=50),
    )
    assert analyze_design(box_mod).net_volume_mm3 == pytest.approx(300000.0)

    box_conflict = DesignSpecification(
        model_type="box",
        units="mm",
        parameters=DesignParameters(length=100, width=60, height=40, thickness=5),
    )
    assert validate_design_specification(box_conflict).valid is False

    # Invalid reference mounting plate: 30 mm hole diameter at 5 mm edge offset breaches boundary
    bad_mp = DesignSpecification(
        model_type="mounting_plate",
        units="mm",
        parameters=DesignParameters(
            length=100, width=60, thickness=5, hole_diameter=30, hole_count=4, edge_offset=5
        ),
    )
    assert validate_design_specification(bad_mp).valid is False

    # Explicit hole_positions without hole_count matches Member 2 parity
    explicit_mp = DesignSpecification(
        model_type="mounting_plate",
        units="mm",
        parameters=DesignParameters(
            length=100,
            width=60,
            thickness=5,
            hole_diameter=8,
            hole_positions=[{"x": 20, "y": 20}, {"x": 80, "y": 40}],
        ),
    )
    assert validate_design_specification(explicit_mp).valid is True
    exp_vol = (100 * 60 * 5) - (2 * math.pi * 16 * 5)
    assert analyze_design(explicit_mp).net_volume_mm3 == pytest.approx(exp_vol, abs=1e-4)

    # Generic 'plastic' stays unmapped (does not invent density), while explicit 'abs_plastic' is 1040 kg/m^3
    assert get_material_density("plastic") is None
    assert get_material_density("abs_plastic") == 1040.0


def test_shared_json_schema_and_upload_timeout_error_contracts() -> None:
    schema = json.loads((REPO_ROOT / "contracts" / "design_schema.json").read_text(encoding="utf-8"))
    for model_type, params in (
        ("rectangular_plate", {"length": 100, "width": 60, "thickness": 5}),
        ("box", {"length": 100, "width": 60, "thickness": 40}),
        ("cylinder", {"radius": 20, "height": 50}),
        ("l_bracket", {"length": 80, "width": 50, "height": 60, "thickness": 5}),
    ):
        payload = {
            "schema_version": "1.0",
            "status": "ready",
            "model_type": model_type,
            "units": "mm",
            "parameters": params,
            "material": "aluminium",
            "missing_parameters": [],
            "clarification_questions": [],
        }
        jsonschema.validate(instance=payload, schema=schema)

    # Oversized upload -> 413 PAYLOAD_TOO_LARGE, Empty -> 400 INVALID_IMAGE
    empty_resp = client.post("/generate/image", files={"file": ("empty.png", b"", "image/png")})
    assert empty_resp.status_code == 400
    assert empty_resp.json()["error_code"] == "INVALID_IMAGE"

    huge_resp = client.post(
        "/generate/image",
        files={"file": ("huge.png", b"0" * (10 * 1024 * 1024 + 8), "image/png")},
    )
    assert huge_resp.status_code == 413
    assert huge_resp.json()["error_code"] == "PAYLOAD_TOO_LARGE"

    # Provider timeout (504) & Ollama unavailable (503)
    class _TimeoutInterpreter:
        async def ainterpret_text(self, prompt: str):
            _ = prompt
            raise TimeoutError("timed out")

    app.dependency_overrides[get_text_interpreter] = lambda: _TimeoutInterpreter()
    try:
        r_504 = client.post("/generate/text", json={"prompt": "Create a plate 100x60x5 mm"})
        assert r_504.status_code == 504
        assert r_504.json()["error_code"] == "AI_PROVIDER_TIMEOUT"
    finally:
        app.dependency_overrides.clear()

    class _OllamaDownInterpreter:
        async def ainterpret_text(self, prompt: str):
            _ = prompt
            raise OllamaProviderError("Cannot connect to Ollama daemon.")

    app.dependency_overrides[get_text_interpreter] = lambda: _OllamaDownInterpreter()
    try:
        r_503 = client.post("/generate/text", json={"prompt": "Create a plate 100x60x5 mm"})
        assert r_503.status_code == 503
        assert r_503.json()["error_code"] == "AI_PROVIDER_UNAVAILABLE"
    finally:
        app.dependency_overrides.clear()
