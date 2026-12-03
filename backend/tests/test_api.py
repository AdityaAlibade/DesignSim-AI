"""API integration tests for /validate, /analyze, /generate/text, and planned 501 stubs."""

from fastapi.testclient import TestClient

from app.ai.gemini_service import GeminiProviderError
from app.ai.provider_factory import MockAIProvider
from app.ai.text_interpreter import TextInterpreter
from app.api.generate import get_text_interpreter
from app.main import app

client = TestClient(app)


def test_validate_endpoint_valid_and_invalid() -> None:
    valid_payload = {
        "schema_version": "1.0",
        "status": "ready",
        "model_type": "mounting_plate",
        "units": "mm",
        "parameters": {
            "length": 100,
            "width": 60,
            "thickness": 5,
            "hole_diameter": 8,
            "hole_count": 4,
            "edge_offset": 10,
        },
        "material": "aluminium",
        "missing_parameters": [],
        "clarification_questions": [],
    }
    resp_ok = client.post("/validate", json=valid_payload)
    assert resp_ok.status_code == 200
    assert resp_ok.json()["valid"] is True

    invalid_payload = {**valid_payload, "parameters": {**valid_payload["parameters"], "length": -50}}
    resp_bad = client.post("/validate", json=invalid_payload)
    assert resp_bad.status_code == 200
    assert resp_bad.json()["valid"] is False
    assert any("length" in err for err in resp_bad.json()["errors"])


def test_analyze_endpoint_valid_and_invalid() -> None:
    valid_req = {
        "specification": {
            "schema_version": "1.0",
            "status": "ready",
            "model_type": "mounting_plate",
            "units": "mm",
            "parameters": {
                "length": 100,
                "width": 60,
                "thickness": 5,
                "hole_diameter": 8,
                "hole_count": 4,
                "edge_offset": 10,
            },
            "material": "aluminium",
            "missing_parameters": [],
            "clarification_questions": [],
        }
    }
    resp = client.post("/analyze", json=valid_req)
    assert resp.status_code == 200
    body = resp.json()
    assert body["valid"] is True
    assert body["gross_volume_mm3"] == 30000.0
    assert abs(body["net_volume_mm3"] - 28994.690351) < 1e-3
    assert abs(body["estimated_mass_grams"] - 78.285664) < 1e-3

    invalid_req = {
        "specification": {
            **valid_req["specification"],
            "parameters": {**valid_req["specification"]["parameters"], "thickness": -5},
        }
    }
    resp_bad = client.post("/analyze", json=invalid_req)
    assert resp_bad.status_code == 422
    assert resp_bad.json()["error_code"] == "ENGINEERING_VALIDATION_FAILED"


def test_generate_text_with_mocked_interpreter_ready_and_missing() -> None:
    app.dependency_overrides[get_text_interpreter] = lambda: TextInterpreter(provider=MockAIProvider())
    try:
        resp_ready = client.post(
            "/generate/text",
            json={
                "prompt": (
                    "Create an aluminium mounting plate of length 100 mm, width 60 mm and thickness 5 mm "
                    "with four holes of diameter 8 mm, with hole centres 10 mm from the adjacent edges."
                )
            },
        )
        assert resp_ready.status_code == 200
        body = resp_ready.json()
        assert body["status"] == "ready"
        assert body["model_type"] == "mounting_plate"
        assert body["parameters"]["length"] == 100.0

        resp_missing = client.post(
            "/generate/text",
            json={"prompt": "Create a rectangular plate of length 100 mm and width 60 mm."},
        )
        assert resp_missing.status_code == 200
        miss_body = resp_missing.json()
        assert miss_body["status"] == "needs_clarification"
        assert miss_body["missing_parameters"] == ["thickness"]
    finally:
        app.dependency_overrides.clear()


def test_generate_text_provider_errors_and_empty_prompt() -> None:
    resp_empty = client.post("/generate/text", json={"prompt": ""})
    assert resp_empty.status_code == 422

    class _UnavailableInterpreter:
        def interpret_text(self, prompt: str):
            _ = prompt
            raise GeminiProviderError("Gemini request timed out.")

    app.dependency_overrides[get_text_interpreter] = lambda: _UnavailableInterpreter()
    try:
        resp_503 = client.post("/generate/text", json={"prompt": "Create a box 10x10x10 mm."})
        assert resp_503.status_code == 503
        assert resp_503.json()["error_code"] == "AI_PROVIDER_UNAVAILABLE"
    finally:
        app.dependency_overrides.clear()

    class _MalformedInterpreter:
        def interpret_text(self, prompt: str):
            _ = prompt
            raise ValueError("AI output failed DesignSpecification schema validation.")

    app.dependency_overrides[get_text_interpreter] = lambda: _MalformedInterpreter()
    try:
        resp_502 = client.post("/generate/text", json={"prompt": "Create a box 10x10x10 mm."})
        assert resp_502.status_code == 502
        assert resp_502.json()["error_code"] == "AI_INTERPRETATION_ERROR"
    finally:
        app.dependency_overrides.clear()


def test_planned_endpoints_return_501() -> None:
    for method, path in [
        ("POST", "/generate/image"),
        ("POST", "/clarify"),
        ("POST", "/modify"),
        ("POST", "/report"),
        ("GET", "/history"),
        ("POST", "/history"),
    ]:
        response = client.request(method, path)
        assert response.status_code == 501
