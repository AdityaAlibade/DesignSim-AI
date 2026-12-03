"""Cross-language JSON contract and volume agreement tests using shared repo fixtures."""

import json
from pathlib import Path
import pytest

from app.engineering.calculations import analyze_design
from app.engineering.validator import validate_design_specification
from app.schemas.design import DesignSpecification

REPO_ROOT = Path(__file__).resolve().parents[2]


def test_shared_repo_fixtures_validate_and_match_cad_reference_volumes() -> None:
    fixtures = [
        (REPO_ROOT / "contracts" / "examples" / "mounting_plate.json", 28994.690351, 78.285664),
        (REPO_ROOT / "test-data" / "backend" / "valid_rectangular_plate.json", 30000.0, 81.0),
        (REPO_ROOT / "test-data" / "backend" / "valid_cylinder.json", 62831.853072, None),
    ]
    for path, exp_vol, exp_mass in fixtures:
        payload = json.loads(path.read_text(encoding="utf-8"))
        spec = DesignSpecification.model_validate(payload)
        val = validate_design_specification(spec)
        assert val.valid is True, f"Fixture failed validation: {path} -> {val.errors}"
        analysis = analyze_design(spec)
        assert analysis.net_volume_mm3 == pytest.approx(exp_vol, abs=1e-3)
        if exp_mass is not None:
            assert analysis.estimated_mass_grams == pytest.approx(exp_mass, abs=1e-3)


def test_shared_clarification_fixture_is_rejected_for_cad_and_analysis() -> None:
    path = REPO_ROOT / "contracts" / "examples" / "clarification_response.json"
    spec = DesignSpecification.model_validate(json.loads(path.read_text(encoding="utf-8")))
    assert spec.status == "needs_clarification"
    assert spec.parameters.thickness is None
    assert "thickness" in spec.missing_parameters
    val = validate_design_specification(spec)
    assert val.valid is False
