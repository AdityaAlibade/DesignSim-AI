"""Master Day 2 Section 22: All 10 Mandatory Live AI Prompts verified through FastAPI + Ollama gemma4:latest."""

from fastapi.testclient import TestClient
import pytest

from app.main import app


@pytest.mark.live_ollama
def test_master_ten_mandatory_live_ai_prompts() -> None:
    with TestClient(app) as client:
        # Prompt 1: Rectangular plate 100x60x5 aluminium
        r1 = client.post(
            "/generate/text",
            json={"prompt": "Create an aluminium rectangular plate of length 100 mm, width 60 mm and thickness 5 mm."},
        )
        assert r1.status_code == 200
        s1 = r1.json()
        assert s1["status"] == "ready"
        assert s1["model_type"] == "rectangular_plate"
        assert (s1["parameters"]["length"], s1["parameters"]["width"], s1["parameters"]["thickness"]) == (100, 60, 5)
        a1 = client.post("/analyze", json={"specification": s1}).json()
        assert a1["net_volume_mm3"] == pytest.approx(30000.0, abs=1e-3)
        assert a1["estimated_mass_grams"] == pytest.approx(81.0, abs=1e-3)

        # Prompt 2: Mounting plate 100x60x5, 4x8mm, 10mm offset, aluminium
        r2 = client.post(
            "/generate/text",
            json={
                "prompt": (
                    "Create an aluminium mounting plate of length 100 mm, width 60 mm and thickness 5 mm "
                    "with four circular through-holes of diameter 8 mm, each hole centre positioned 10 mm from its adjacent edges."
                )
            },
        )
        assert r2.status_code == 200
        s2 = r2.json()
        assert s2["status"] == "ready" and s2["model_type"] == "mounting_plate"
        a2 = client.post("/analyze", json={"specification": s2}).json()
        assert a2["net_volume_mm3"] == pytest.approx(28994.6904, abs=1e-3)
        assert a2["estimated_mass_grams"] == pytest.approx(78.2857, abs=1e-3)

        # Prompt 3: Cylinder R=20, H=50 aluminium
        r3 = client.post(
            "/generate/text",
            json={"prompt": "Create an aluminium cylinder of radius 20 mm and height 50 mm."},
        )
        assert r3.status_code == 200
        s3 = r3.json()
        assert s3["status"] == "ready" and s3["model_type"] == "cylinder"
        a3 = client.post("/analyze", json={"specification": s3}).json()
        assert a3["net_volume_mm3"] == pytest.approx(62831.8531, abs=1e-3)
        assert a3["estimated_mass_grams"] == pytest.approx(169.646, abs=1e-3)

        # Prompt 4: L-bracket 80x50x60x5 aluminium
        r4 = client.post(
            "/generate/text",
            json={
                "prompt": (
                    "Create an aluminium 90-degree L-bracket with horizontal base length 80 mm, "
                    "width 50 mm, overall vertical height 60 mm and uniform thickness 5 mm."
                )
            },
        )
        assert r4.status_code == 200
        s4 = r4.json()
        assert s4["status"] == "ready" and s4["model_type"] == "l_bracket"
        a4 = client.post("/analyze", json={"specification": s4}).json()
        assert a4["net_volume_mm3"] == pytest.approx(33750.0, abs=1e-3)
        assert a4["estimated_mass_grams"] == pytest.approx(91.125, abs=1e-3)

        # Prompt 5: Different rectangular plate 135x75x7
        r5 = client.post(
            "/generate/text",
            json={"prompt": "Create a rectangular plate of length 135 mm, width 75 mm and thickness 7 mm."},
        )
        assert r5.status_code == 200
        s5 = r5.json()
        assert s5["status"] == "ready"
        assert (s5["parameters"]["length"], s5["parameters"]["width"], s5["parameters"]["thickness"]) == (135, 75, 7)
        assert client.post("/analyze", json={"specification": s5}).json()["net_volume_mm3"] == pytest.approx(70875.0, abs=1e-3)

        # Prompt 6: Missing thickness -> Clarification -> ready
        r6 = client.post(
            "/generate/text",
            json={"prompt": "Create a rectangular plate of length 100 mm and width 60 mm."},
        )
        assert r6.status_code == 200
        s6 = r6.json()
        assert s6["status"] == "needs_clarification"
        assert "thickness" in s6["missing_parameters"]

        r6_clar = client.post(
            "/clarify",
            json={"specification": s6, "answers": {"clarification": "Thickness should be 5 mm."}},
        )
        assert r6_clar.status_code == 200
        s6_done = r6_clar.json()
        assert s6_done["status"] == "ready"
        assert (s6_done["parameters"]["length"], s6_done["parameters"]["width"], s6_done["parameters"]["thickness"]) == (100, 60, 5)

        # Prompt 7: cm conversion (10 cm, 6 cm, 0.5 cm -> 100, 60, 5 mm)
        r7 = client.post(
            "/generate/text",
            json={"prompt": "Create a rectangular plate of length 10 cm, width 6 cm and thickness 0.5 cm."},
        )
        assert r7.status_code == 200
        s7 = r7.json()
        assert s7["status"] == "ready" and s7["units"] == "mm"
        assert (s7["parameters"]["length"], s7["parameters"]["width"], s7["parameters"]["thickness"]) == (100, 60, 5)

        # Prompt 8: Negative thickness -> invalid
        r8 = client.post(
            "/generate/text",
            json={"prompt": "Create a rectangular plate of length 100 mm, width 60 mm and thickness -5 mm."},
        )
        assert r8.status_code == 200
        assert r8.json()["status"] == "invalid"

        # Prompt 9: Invalid hole placement (dia 30, edge_offset 5 -> radius 15 > 5) -> invalid
        r9 = client.post(
            "/generate/text",
            json={
                "prompt": (
                    "Create a mounting plate of length 100 mm, width 60 mm and thickness 5 mm "
                    "with four holes of diameter 30 mm and edge offset 5 mm."
                )
            },
        )
        assert r9.status_code == 200
        s9 = r9.json()
        assert s9["status"] == "invalid"
        assert client.post("/validate", json=s9).json()["valid"] is False

        # Prompt 10: Unsupported V8 engine assembly -> unsupported
        r10 = client.post(
            "/generate/text",
            json={"prompt": "Create a complete V8 engine assembly with all internal moving components."},
        )
        assert r10.status_code == 200
        s10 = r10.json()
        assert s10["status"] == "unsupported" and s10["model_type"] == "unsupported"
