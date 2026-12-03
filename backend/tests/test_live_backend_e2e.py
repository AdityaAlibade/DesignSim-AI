"""Live end-to-end backend integration tests (TestClient -> live Ollama gemma4:latest -> validate -> analyze -> clarify -> modify)."""

from pathlib import Path
from fastapi.testclient import TestClient
import pytest

from app.main import app


@pytest.mark.live_ollama
def test_live_backend_generate_validate_analyze_clarify_modify() -> None:
    with TestClient(app) as client:
        health = client.get("/health")
        assert health.status_code == 200
        hbody = health.json()
        assert hbody["status"] == "healthy"
        assert hbody["ai_provider"] == "ollama"
        assert hbody["ollama_configured"] is True

        # 1. Standard aluminium mounting plate
        prompt_mp = (
            "Create an aluminium mounting plate of length 100 mm, width 60 mm and thickness 5 mm "
            "with four circular through-holes of diameter 8 mm, with each hole centre 10 mm from adjacent edges."
        )
        gen1 = client.post("/generate/text", json={"prompt": prompt_mp})
        assert gen1.status_code == 200
        spec1 = gen1.json()
        assert spec1["status"] == "ready"
        assert spec1["model_type"] == "mounting_plate"
        assert spec1["units"] == "mm"
        assert spec1["material"] == "aluminium"
        assert spec1["parameters"]["length"] == 100.0
        assert spec1["parameters"]["width"] == 60.0
        assert spec1["parameters"]["thickness"] == 5.0
        assert spec1["parameters"]["hole_count"] == 4
        assert spec1["parameters"]["hole_diameter"] == 8.0
        assert spec1["parameters"]["edge_offset"] == 10.0

        val1 = client.post("/validate", json=spec1)
        assert val1.status_code == 200
        assert val1.json()["valid"] is True

        ana1 = client.post("/analyze", json={"specification": spec1})
        assert ana1.status_code == 200
        abody1 = ana1.json()
        assert abs(abody1["net_volume_mm3"] - 28994.6904) < 1e-3
        assert abs(abody1["estimated_mass_grams"] - 78.2857) < 1e-3

        # 2. Different-dimension prompt (proves non-hardcoded extraction)
        gen2 = client.post(
            "/generate/text",
            json={"prompt": "Create a steel L-bracket with base length 80 mm, width 50 mm, height 60 mm and thickness 5 mm."},
        )
        assert gen2.status_code == 200
        spec2 = gen2.json()
        assert spec2["status"] == "ready"
        assert spec2["model_type"] == "l_bracket"
        ana2 = client.post("/analyze", json={"specification": spec2})
        assert ana2.status_code == 200
        assert ana2.json()["net_volume_mm3"] == pytest.approx(33750.0, abs=1e-3)

        # 3. Missing thickness -> /clarify -> /validate -> /analyze -> /modify
        gen_miss = client.post(
            "/generate/text",
            json={"prompt": "Create a rectangular plate of length 100 mm and width 60 mm."},
        )
        assert gen_miss.status_code == 200
        miss_spec = gen_miss.json()
        assert miss_spec["status"] == "needs_clarification"
        assert "thickness" in miss_spec["missing_parameters"]

        clar = client.post(
            "/clarify",
            json={"specification": miss_spec, "answers": {"thickness": "5 mm"}},
        )
        assert clar.status_code == 200
        clar_spec = clar.json()
        assert clar_spec["status"] == "ready"
        assert clar_spec["parameters"]["thickness"] == 5.0

        mod = client.post(
            "/modify",
            json={"specification": clar_spec, "instruction": "Increase thickness to 8 mm"},
        )
        assert mod.status_code == 200
        mod_spec = mod.json()
        assert mod_spec["parameters"]["thickness"] == 8.0
        ana_mod = client.post("/analyze", json={"specification": mod_spec})
        assert ana_mod.status_code == 200
        assert ana_mod.json()["net_volume_mm3"] == pytest.approx(48000.0, abs=1e-3)

        # 4. Live image endpoint with synthetic mounting plate sketch & gemma4 vision
        sketch = Path(__file__).resolve().parents[2] / "test-data" / "sketches" / "synthetic_mounting_plate_sketch.png"
        if sketch.exists():
            img_resp = client.post(
                "/generate/image",
                files={"file": ("synthetic_mounting_plate_sketch.png", sketch.read_bytes(), "image/png")},
                data={"prompt": "Extract written dimensions; do not guess thickness if missing."},
            )
            assert img_resp.status_code == 200
