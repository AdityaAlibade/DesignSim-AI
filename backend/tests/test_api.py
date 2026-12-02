"""Day 1 REST API tests for health, mock text generation, and deterministic validation."""

from fastapi.testclient import TestClient

from app.main import app

client = TestClient(app)


def test_health_endpoint() -> None:
    response = client.get("/health")
    assert response.status_code == 200
    payload = response.json()
    assert payload["status"] == "ok"
    assert payload["service"] == "DesignSim AI Backend"
    assert "gemini_configured" in payload
    assert "gemini_model_configured" in payload


def test_generate_text_mock_mounting_plate() -> None:
    response = client.post(
        "/generate/text",
        json={"prompt": "Create a 100x60x5 mm aluminium mounting plate with 4 holes."},
    )
    assert response.status_code == 200
    payload = response.json()
    assert payload["schema_version"] == "1.0"
    assert payload["status"] == "ready"
    assert payload["model_type"] == "mounting_plate"
    assert payload["units"] == "mm"
    assert payload["material"] == "aluminium"
    assert payload["parameters"] == {
        "length": 100.0,
        "width": 60.0,
        "thickness": 5.0,
        "hole_diameter": 8.0,
        "hole_count": 4,
        "edge_offset": 10.0,
    }
    assert payload["missing_parameters"] == []
    assert payload["clarification_questions"] == []


def test_generate_text_rejects_empty_prompt() -> None:
    response = client.post("/generate/text", json={"prompt": ""})
    assert response.status_code == 422


def test_validate_valid_mounting_plate() -> None:
    payload = {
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
    response = client.post("/validate", json=payload)
    assert response.status_code == 200
    body = response.json()
    assert body["valid"] is True
    assert body["errors"] == []


def test_validate_rejects_invalid_dimensions() -> None:
    payload = {
        "schema_version": "1.0",
        "status": "ready",
        "model_type": "mounting_plate",
        "units": "mm",
        "parameters": {
            "length": -50,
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
    response = client.post("/validate", json=payload)
    assert response.status_code == 200
    body = response.json()
    assert body["valid"] is False
    assert any("length" in err for err in body["errors"])


def test_planned_endpoints_return_501() -> None:
    for method, path in [
        ("POST", "/generate/image"),
        ("POST", "/clarify"),
        ("POST", "/modify"),
        ("POST", "/analyze"),
        ("POST", "/report"),
        ("GET", "/history"),
        ("POST", "/history"),
    ]:
        response = client.request(method, path)
        assert response.status_code == 501

