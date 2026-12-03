"""Tests for Pydantic schemas and contracts/design_schema.json compatibility."""

import json
from pathlib import Path
import jsonschema
from pydantic import ValidationError
import pytest

from app.schemas.design import DesignParameters, DesignSpecification
from app.schemas.requests import TextGenerationRequest

CONTRACTS_DIR = Path(__file__).resolve().parents[2] / "contracts"


def test_canonical_contract_examples_match_json_schema_and_pydantic() -> None:
    schema = json.loads((CONTRACTS_DIR / "design_schema.json").read_text(encoding="utf-8"))

    for example_file in (CONTRACTS_DIR / "examples").glob("*.json"):
        payload = json.loads(example_file.read_text(encoding="utf-8"))
        jsonschema.validate(instance=payload, schema=schema)
        model = DesignSpecification.model_validate(payload)
        assert model.schema_version == "1.0"


def test_schema_rejects_non_finite_invalid_types_and_extra_fields() -> None:
    with pytest.raises(ValidationError):
        DesignParameters(length=float("nan"), width=60, thickness=5)

    with pytest.raises(ValidationError):
        DesignParameters(length=float("inf"), width=60, thickness=5)

    with pytest.raises(ValidationError):
        DesignParameters(length=100, width=60, thickness=5, hole_count=True)  # type: ignore[arg-type]

    with pytest.raises(ValidationError):
        DesignSpecification.model_validate(
            {
                "schema_version": "1.0",
                "status": "ready",
                "model_type": "unknown_shape",
                "units": "mm",
                "parameters": {},
                "material": "aluminium",
            }
        )

    with pytest.raises(ValidationError):
        DesignSpecification.model_validate(
            {
                "schema_version": "1.0",
                "status": "ready",
                "model_type": "mounting_plate",
                "units": "mm",
                "parameters": {},
                "material": "aluminium",
                "unexpected_field": 123,
            }
        )


def test_text_generation_request_rejects_empty_and_oversized_prompts() -> None:
    with pytest.raises(ValidationError):
        TextGenerationRequest(prompt="   ")

    with pytest.raises(ValidationError):
        TextGenerationRequest(prompt="x" * 4001)
