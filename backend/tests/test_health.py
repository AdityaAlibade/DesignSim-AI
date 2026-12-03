"""Tests for FastAPI initialization, root, health, and OpenAPI schema."""

from fastapi.testclient import TestClient

from app.main import app

client = TestClient(app)


def test_root_endpoint() -> None:
    response = client.get("/")
    assert response.status_code == 200
    body = response.json()
    assert body["service"] == "DesignSim AI Backend"
    assert body["version"] == "0.1.0"
    assert body["status"] == "running"
    assert body["docs_url"] == "/docs"
    assert body["health_url"] == "/health"


def test_health_endpoint() -> None:
    response = client.get("/health")
    assert response.status_code == 200
    payload = response.json()
    assert payload["status"] == "healthy"
    assert payload["service"] == "DesignSim AI Backend"
    assert payload["version"] == "0.1.0"
    assert "gemini_configured" in payload
    assert "gemini_model_configured" in payload
    assert "ollama_configured" in payload


def test_openapi_and_docs_available() -> None:
    docs = client.get("/docs")
    assert docs.status_code == 200

    openapi = client.get("/openapi.json")
    assert openapi.status_code == 200
    spec = openapi.json()
    assert spec["info"]["title"] == "DesignSim AI Backend"
    assert "/health" in spec["paths"]
    assert "/validate" in spec["paths"]
    assert "/analyze" in spec["paths"]
    assert "/generate/text" in spec["paths"]
