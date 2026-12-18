"""Regression tests for Bearing Housing extraction (Sections 9-12), Yin-Yang (Section 13), and empty clarification."""

from __future__ import annotations

import pytest
from fastapi.testclient import TestClient

from app.ai.feature_planner import FeaturePlannerService, route_representation
from app.api.history import get_design_repository
from app.db.database import initialize_database, verify_database_integrity
from app.db.repository import DesignRepository
from app.engineering.feature_validator import validate_feature_specification
from app.main import app
from app.schemas.features import FeatureDesignSpecification


@pytest.fixture()
def isolated_clar_client(tmp_path):
    db_file = tmp_path / "clar_housing_test.db"
    initialize_database(db_file)
    repo = DesignRepository(db_path=db_file)
    app.dependency_overrides[get_design_repository] = lambda: repo
    with TestClient(app) as client:
        yield client, repo, db_file
    app.dependency_overrides.clear()


def test_bearing_housing_test_a_and_test_b_dynamic_extraction(isolated_clar_client):
    client, _, db_file = isolated_clar_client

    prompt_a = (
        "Create a simplified steel bearing housing with a rectangular mounting base of length 140 mm, "
        "width 60 mm and thickness 12 mm. Add a centered cylindrical housing with outer diameter 70 mm, "
        "bore diameter 40 mm and axial depth 50 mm. Orient the bearing bore along the Y axis and place its "
        "center 42 mm above the bottom of the base. Add two vertical mounting through-holes of diameter 12 mm "
        "at coordinates (20,30) and (120,30). Generate one connected housing solid."
    )
    ra = client.post("/features/plan", json={"prompt": prompt_a, "mode": "auto", "design_id": "bh-a-1"}).json()
    assert ra["status"] == "ready"
    assert ra["representation"] == "feature_graph"
    assert not ra["missing_parameters"]
    fs_a = ra["feature_specification"]
    assert fs_a["parameters"]["base_length"] == pytest.approx(140.0)
    assert fs_a["parameters"]["base_width"] == pytest.approx(60.0)
    assert fs_a["parameters"]["base_thickness"] == pytest.approx(12.0)
    assert fs_a["parameters"]["housing_outer_diameter"] == pytest.approx(70.0)
    assert fs_a["parameters"]["housing_axial_depth"] == pytest.approx(50.0)
    assert fs_a["parameters"]["bore_diameter"] == pytest.approx(40.0)
    assert fs_a["parameters"]["bore_center_height"] == pytest.approx(42.0)
    assert len(fs_a["output_bodies"]) == 1
    mh_a = next(f for f in fs_a["features"] if f["id"] == "mounting_holes")
    assert len(mh_a["parameters"]["centers"]) == 2
    assert validate_feature_specification(FeatureDesignSpecification.model_validate(fs_a)).valid

    prompt_b = (
        "Create a steel bearing housing with a mounting base of length 200 mm, width 90 mm and thickness 16 mm. "
        "Add a centered cylindrical housing with outer diameter 100 mm, bore diameter 60 mm and axial depth 70 mm. "
        "Orient the bore along Y with its center 60 mm above the bottom of the base. "
        "Add two vertical mounting through-holes of diameter 16 mm at coordinates (25,45) and (175,45). "
        "Generate one connected solid."
    )
    rb = client.post("/features/plan", json={"prompt": prompt_b, "mode": "auto", "design_id": "bh-b-1"}).json()
    assert rb["status"] == "ready"
    fs_b = rb["feature_specification"]
    assert fs_b["parameters"]["base_length"] == pytest.approx(200.0)
    assert fs_b["parameters"]["housing_outer_diameter"] == pytest.approx(100.0)
    assert fs_b["parameters"]["bore_diameter"] == pytest.approx(60.0)
    assert fs_b["parameters"]["bore_center_height"] == pytest.approx(60.0)
    assert fs_b["parameters"]["mounting_hole_diameter"] == pytest.approx(16.0)
    assert fs_b["parameters"]["base_length"] != fs_a["parameters"]["base_length"]

    assert verify_database_integrity(db_file)["ok"] is True


def test_bearing_housing_invalid_and_genuine_clarification(isolated_clar_client):
    client, _, db_file = isolated_clar_client

    prompt_invalid = (
        "Create a bearing housing with base length 140 mm, width 60 mm and thickness 12 mm. "
        "Use housing outer diameter 50 mm, bore diameter 70 mm and axial depth 40 mm."
    )
    ri = client.post("/features/plan", json={"prompt": prompt_invalid, "mode": "auto"}).json()
    assert ri["status"] == "invalid"
    assert len(ri["errors"]) >= 1
    assert "70" in ri["errors"][0] and "50" in ri["errors"][0]

    prompt_clar = "Create a bearing housing."
    rc = client.post("/features/plan", json={"prompt": prompt_clar, "mode": "auto", "design_id": "bh-clar-1"}).json()
    assert rc["status"] == "needs_clarification"
    assert len(rc["missing_parameters"]) >= 4
    assert len(rc["clarification_questions"]) >= 1
    assert "base_length" in rc["missing_parameters"]
    assert "bore_diameter" in rc["missing_parameters"]

    # Completing clarification via follow-up combined prompt succeeds cleanly
    prompt_clar_done = (
        prompt_clar
        + " Base length 140 mm, width 60 mm and thickness 12 mm. Centered cylindrical housing with outer diameter 70 mm, "
        + "bore diameter 40 mm and axial depth 50 mm centered 42 mm above the bottom of the base along Y."
    )
    rc2 = client.post(
        "/features/plan",
        json={"prompt": prompt_clar_done, "mode": "auto", "design_id": "bh-clar-1"},
    ).json()
    assert rc2["status"] == "ready"
    assert rc2["feature_specification"]["parameters"]["bore_diameter"] == pytest.approx(40.0)
    assert verify_database_integrity(db_file)["ok"] is True


def test_yinyang_engraved_plate_rejected_honestly_as_unsupported(isolated_clar_client):
    client, _, _ = isolated_clar_client

    prompt_yy = (
        "Create a circular aluminum plate of diameter 120 mm and thickness 10 mm with a partial-depth "
        "engraved Yin-Yang symbol on the top face, centered cleanly."
    )
    assert route_representation(prompt_yy, "auto") == "feature_graph"
    ry = client.post("/features/plan", json={"prompt": prompt_yy, "mode": "auto"}).json()
    assert ry["status"] == "unsupported"
    assert ry["errors"]
    assert "yin-yang" in ry["errors"][0].lower() or "engraving" in ry["errors"][0].lower()
    # Must never emit plain blank ready circular plate silently dropping Yin-Yang
    assert ry["feature_specification"]["features"] == []
