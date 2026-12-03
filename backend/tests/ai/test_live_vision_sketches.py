"""Live Ollama Vision API end-to-end verification against synthetic engineering sketches."""

from pathlib import Path
from fastapi.testclient import TestClient
import pytest

from app.main import app
from app.schemas.design import DesignSpecification

REPO_ROOT = Path(__file__).resolve().parents[3]
SKETCH_DIR = REPO_ROOT / "test-data" / "sketches"

client = TestClient(app)


def _to_spec_dict(design_response_body: dict) -> dict:
    filtered = {k: design_response_body[k] for k in DesignSpecification.model_fields if k in design_response_body}
    return DesignSpecification.model_validate(filtered).model_dump(mode="json")


@pytest.mark.live_ollama
def test_live_case_a_dimensioned_rectangular_plate_ready_and_analyzed() -> None:
    sketch = SKETCH_DIR / "synthetic_rect_plate_100x60x5.png"
    assert sketch.exists(), f"Missing fixture: {sketch}"

    with sketch.open("rb") as fh:
        resp = client.post(
            "/generate/image",
            files={"file": (sketch.name, fh.read(), "image/png")},
            data={"prompt": "100 x 60 x 5 mm rectangular plate"},
        )

    assert resp.status_code == 200, resp.text
    body = resp.json()
    print(f"CASE_A_LIVE: status={body['status']} model_type={body['model_type']} params={body['parameters']}")
    assert body["status"] == "ready"
    assert body["model_type"] in {"rectangular_plate", "box"}
    assert body["parameters"]["length"] == pytest.approx(100.0)
    assert body["parameters"]["width"] == pytest.approx(60.0)
    assert body["parameters"]["thickness"] == pytest.approx(5.0)

    spec = _to_spec_dict(body)
    val_resp = client.post("/validate", json=spec)
    assert val_resp.status_code == 200, val_resp.text
    assert val_resp.json()["valid"] is True

    ana_resp = client.post("/analyze", json={"specification": spec})
    assert ana_resp.status_code == 200, ana_resp.text
    assert ana_resp.json()["net_volume_mm3"] == pytest.approx(30000.0, rel=1e-4)


@pytest.mark.live_ollama
def test_live_case_b_dimensioned_mounting_plate() -> None:
    sketch = SKETCH_DIR / "synthetic_dimensioned_mounting_plate.png"
    assert sketch.exists(), f"Missing fixture: {sketch}"

    with sketch.open("rb") as fh:
        resp = client.post(
            "/generate/image",
            files={"file": (sketch.name, fh.read(), "image/png")},
        )

    assert resp.status_code == 200, resp.text
    body = resp.json()
    print(f"CASE_B_LIVE: status={body['status']} model_type={body['model_type']} params={body['parameters']}")
    assert body["status"] in {"ready", "needs_clarification"}
    assert body["model_type"] == "mounting_plate"
    if body["status"] == "ready":
        spec = _to_spec_dict(body)
        val_resp = client.post("/validate", json=spec)
        assert val_resp.status_code == 200, val_resp.text
        assert val_resp.json()["valid"] is True

        spec_al = {**spec, "material": spec.get("material") if spec.get("material") != "unspecified" else "aluminium"}
        ana_resp = client.post("/analyze", json={"specification": spec_al})
        assert ana_resp.status_code == 200, ana_resp.text
        analysis = ana_resp.json()
        print(
            f"CASE_B_ANALYSIS: gross={analysis['gross_volume_mm3']} net={analysis['net_volume_mm3']} "
            f"mass_g={analysis['estimated_mass_grams']}"
        )
        assert analysis["gross_volume_mm3"] == pytest.approx(30000.0, rel=1e-3)
        assert analysis["net_volume_mm3"] == pytest.approx(28994.6904, rel=1e-3)
        assert analysis["estimated_mass_grams"] == pytest.approx(78.2857, rel=1e-3)


@pytest.mark.live_ollama
def test_live_case_c_plate_missing_thickness_needs_clarification() -> None:
    sketch = SKETCH_DIR / "synthetic_rect_plate_no_thickness.png"
    assert sketch.exists(), f"Missing fixture: {sketch}"

    with sketch.open("rb") as fh:
        resp = client.post(
            "/generate/image",
            files={"file": (sketch.name, fh.read(), "image/png")},
        )

    assert resp.status_code == 200, resp.text
    body = resp.json()
    print(
        f"CASE_C_LIVE: status={body['status']} model_type={body['model_type']} "
        f"params={body['parameters']} missing={body['missing_parameters']}"
    )
    assert body["status"] in {"needs_clarification", "unsupported"}
    assert body["status"] != "ready"
    assert body["parameters"].get("thickness") in (None, 0)
    if body["status"] == "needs_clarification":
        assert "thickness" in body["missing_parameters"]


@pytest.mark.live_ollama
def test_live_case_d_no_dimensions_sketch_does_not_hallucinate_or_crash() -> None:
    sketch = SKETCH_DIR / "synthetic_no_dimensions_sketch.png"
    assert sketch.exists(), f"Missing fixture: {sketch}"

    with sketch.open("rb") as fh:
        resp = client.post(
            "/generate/image",
            files={"file": (sketch.name, fh.read(), "image/png")},
        )

    assert resp.status_code == 200, resp.text
    body = resp.json()
    print(
        f"CASE_D_LIVE: status={body['status']} model_type={body['model_type']} "
        f"params={body['parameters']} missing={body['missing_parameters']}"
    )
    assert body["status"] in {"needs_clarification", "unsupported"}
    assert body["status"] != "ready"


@pytest.mark.live_ollama
def test_live_case_e_unrecognizable_sketch_returns_controlled_status() -> None:
    sketch = SKETCH_DIR / "synthetic_unrecognizable_sketch.png"
    assert sketch.exists(), f"Missing fixture: {sketch}"

    with sketch.open("rb") as fh:
        resp = client.post(
            "/generate/image",
            files={"file": (sketch.name, fh.read(), "image/png")},
        )

    assert resp.status_code == 200, resp.text
    body = resp.json()
    print(f"CASE_E_LIVE: status={body['status']} model_type={body['model_type']} questions={body.get('clarification_questions')}")
    assert body["status"] in {"needs_clarification", "unsupported"}
    assert body["model_type"] in {
        "mounting_plate",
        "rectangular_plate",
        "box",
        "cylinder",
        "l_bracket",
        "circular_flange",
        "unsupported",
    }
    assert body["status"] != "ready"
