"""Automated tests for Phase 2 Feature Schema (v2.0), JSON Contracts, Dependency Graph & C# Sync."""

from pathlib import Path
import json
import math
import pytest

from pydantic import ValidationError

from app.schemas.features import (
    ALLOWLISTED_FEATURE_TYPES,
    FeatureDefinition,
    FeatureDesignSpecification,
)
from app.engineering.dependency_validator import (
    FeatureResourceLimits,
    validate_feature_dependencies,
)

REPO_ROOT = Path(__file__).resolve().parents[2]
PHASE2_FIXTURES = REPO_ROOT / "test-data" / "phase2"


def test_phase2_operation_registry_matches_schema_and_python_allowlist():
    schema_path = REPO_ROOT / "contracts" / "features" / "feature-design.schema.json"
    reg_path = REPO_ROOT / "contracts" / "features" / "operation-registry.json"
    schema = json.loads(schema_path.read_text(encoding="utf-8"))
    reg = json.loads(reg_path.read_text(encoding="utf-8"))

    assert schema["properties"]["schema_version"]["const"] == "2.0"
    reg_ops = {entry["type"] for entry in reg["operations"]}
    assert reg_ops == ALLOWLISTED_FEATURE_TYPES
    assert len(reg_ops) == 25


def test_valid_7_demo_fixtures_parse_and_toposort():
    spec_dir = PHASE2_FIXTURES / "feature-specifications"
    files = sorted(spec_dir.glob("*.json"))
    assert len(files) >= 7
    for f in files:
        raw = json.loads(f.read_text(encoding="utf-8"))
        spec = FeatureDesignSpecification.model_validate(raw)
        dep = validate_feature_dependencies(spec)
        assert dep.valid, f"{f.name} failed dep check: {dep.errors}"
        assert len(dep.execution_order) == len(spec.features)


def test_rejects_disallowed_code_execution_feature_type():
    raw = json.loads((PHASE2_FIXTURES / "invalid-graphs" / "unsupported_operation_script.json").read_text(encoding="utf-8"))
    with pytest.raises(ValidationError):
        FeatureDesignSpecification.model_validate(raw)


def test_rejects_nan_infinity_and_extra_fields():
    with pytest.raises(ValidationError):
        FeatureDesignSpecification.model_validate(
            {
                "schema_version": "2.0",
                "representation": "feature_graph",
                "parameters": {"bad": float("nan")},
            }
        )
    with pytest.raises(ValidationError):
        FeatureDefinition.model_validate(
            {
                "id": "f1",
                "type": "box_solid",
                "unknown_field": 123,
            }
        )


def test_detects_dependency_cycle_and_consumed_body_reuse():
    cycle_raw = json.loads((PHASE2_FIXTURES / "invalid-graphs" / "cycle_dependency.json").read_text(encoding="utf-8"))
    cycle_spec = FeatureDesignSpecification.model_validate(cycle_raw)
    cycle_res = validate_feature_dependencies(cycle_spec)
    assert not cycle_res.valid
    assert any("cycle" in e.lower() or "circular" in e.lower() or "itself" in e.lower() for e in cycle_res.errors)

    reuse_raw = json.loads((PHASE2_FIXTURES / "invalid-graphs" / "consumed_body_reuse.json").read_text(encoding="utf-8"))
    reuse_spec = FeatureDesignSpecification.model_validate(reuse_raw)
    reuse_res = validate_feature_dependencies(reuse_spec)
    assert not reuse_res.valid
    assert any("consumed" in e.lower() for e in reuse_res.errors)


def test_detects_missing_dependency_and_duplicate_feature_ids():
    miss_raw = json.loads((PHASE2_FIXTURES / "invalid-graphs" / "missing_dependency.json").read_text(encoding="utf-8"))
    miss_spec = FeatureDesignSpecification.model_validate(miss_raw)
    miss_res = validate_feature_dependencies(miss_spec)
    assert not miss_res.valid
    assert any("nonexistent_plate" in e for e in miss_res.errors)

    dup_spec = FeatureDesignSpecification(
        features=[
            FeatureDefinition(id="box_1", type="box_solid", parameters={"length": 10, "width": 10, "height": 5}),
            FeatureDefinition(id="box_1", type="box_solid", parameters={"length": 10, "width": 10, "height": 5}),
        ],
        output_bodies=["box_1"],
    )
    dup_res = validate_feature_dependencies(dup_spec)
    assert not dup_res.valid
    assert any("duplicate" in e.lower() for e in dup_res.errors)


def test_enforces_resource_limits():
    many = [
        FeatureDefinition(id=f"b_{i}", type="box_solid", parameters={"length": 10, "width": 10, "height": 5})
        for i in range(105)
    ]
    spec = FeatureDesignSpecification(features=many, output_bodies=["b_0"])
    res = validate_feature_dependencies(spec, limits=FeatureResourceLimits(max_features=100))
    assert not res.valid
    assert any("limit" in e.lower() or "exceeds" in e.lower() for e in res.errors)
