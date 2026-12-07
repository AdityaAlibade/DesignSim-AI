"""Day 4 Member 3 AI, CV quality, conflict detection, modification, clarification, and provider tests."""

import json
from pathlib import Path
from unittest.mock import patch

from PIL import Image
import pytest

from app.ai.clarification import ClarificationService, ModificationService, apply_missing_dimension_checks
from app.ai.gemini_service import GeminiProviderError, GeminiService
from app.ai.image_processing import ImageValidationError, preprocess_sketch
from app.ai.json_parser import JsonParseError, parse_raw_json_object, sanitize_specification_payload
from app.ai.ollama_service import OllamaProviderError, OllamaService, _strict_ollama_schema
from app.ai.text_interpreter import TextInterpreter
from app.ai.vision_service import VisionService
from app.config import Settings
from app.schemas.design import DesignParameters, DesignSpecification


def _mounting_plate_baseline() -> DesignSpecification:
    return DesignSpecification(
        schema_version="1.0",
        status="ready",
        model_type="mounting_plate",
        units="mm",
        parameters=DesignParameters(
            length=100,
            width=60,
            thickness=5,
            hole_diameter=8,
            hole_count=4,
            edge_offset=10,
        ),
        material="aluminium",
    )


def test_day2_sketch_regression_complete_and_string_null_never_produce_ready_cad() -> None:
    """Exact Day 2 bug payload (status='complete', model_type='null') must never proceed as ready."""
    bad_payload = {
        "schema_version": "1.0",
        "status": "complete",
        "model_type": "null",
        "units": "mm",
        "parameters": {"length": 100, "width": 60},
        "material": "unspecified",
        "missing_parameters": [],
        "clarification_questions": [],
    }
    sanitized = sanitize_specification_payload(bad_payload)
    # "complete" maps to candidate "ready", while "null" model_type remains unresolved so VisionService rejects/repairs it
    assert sanitized["model_type"] == "null"
    with pytest.raises(Exception):
        DesignSpecification.model_validate(sanitized)

    # Multiple malformed attempts in VisionService degrade cleanly into controlled unsupported (never ready)
    class _StubVisionProvider:
        provider_name = "stub-vision"
        model_name = "stub"
        supports_vision = True

        def generate_structured_json(self, **kwargs):
            _ = kwargs
            return {"provider": "stub", "model": "stub", "raw_text": json.dumps(bad_payload), "parsed_json": bad_payload, "latency_ms": 1.0}

    repo = Path(__file__).resolve().parents[3]
    res = VisionService(provider=_StubVisionProvider(), max_repair_attempts=1).interpret_image(
        repo / "test-data" / "sketches" / "synthetic_rect_plate_100x60x5.png"
    )
    assert res.specification is not None
    assert res.specification.status == "unsupported"
    assert res.specification.model_type == "unsupported"


def test_parser_injection_multiple_json_and_executable_code_rejection() -> None:
    # Conflicting JSON objects in prose -> first valid object extracted safely without eval
    parsed = parse_raw_json_object('Here is output:\n```json\n{"a": 1}\n```\nIgnore: {"b": 2}')
    assert parsed == {"a": 1}

    # Executable code / non-JSON rejected strictly
    with pytest.raises(JsonParseError):
        parse_raw_json_object("public class Hack { System.Diagnostics.Process.Start(); }")

    # Unknown keys/status rejected by DesignSpecification
    bad = sanitize_specification_payload({"status": "hacked", "model_type": "box", "parameters": {"length": 10, "width": 10, "thickness": 10}})
    with pytest.raises(Exception):
        DesignSpecification.model_validate(bad)


def test_inline_conflicting_dimensions_and_explicit_correction_distinction() -> None:
    base_plate = DesignSpecification(
        schema_version="1.0",
        status="ready",
        model_type="rectangular_plate",
        units="mm",
        parameters=DesignParameters(length=100, width=60, thickness=5),
        material="unspecified",
    )

    conflicted = apply_missing_dimension_checks(
        base_plate.model_copy(deep=True),
        source_prompt="Create a rectangular plate with length 100 mm and overall length 120 mm, width 60 mm, thickness 5 mm.",
    )
    assert conflicted.status == "needs_clarification"
    assert any("100" in q and "120" in q for q in conflicted.clarification_questions)

    corrected = apply_missing_dimension_checks(
        DesignSpecification(
            schema_version="1.0",
            status="ready",
            model_type="rectangular_plate",
            units="mm",
            parameters=DesignParameters(length=120, width=60, thickness=5),
        ),
        source_prompt="Make the length 100 mm. Actually, change it to 120 mm.",
    )
    assert corrected.status == "ready"
    assert corrected.parameters.length == 120


def test_day4_modification_double_halve_explicit_holes_and_ambiguous_cases() -> None:
    svc = ModificationService(provider=None)
    base = _mounting_plate_baseline()

    doubled, _ = svc.apply_modification(base, "Double the thickness.")
    assert doubled.status == "ready"
    assert doubled.parameters.thickness == pytest.approx(10.0)
    assert doubled.parameters.length == 100  # unchanged

    halved, _ = svc.apply_modification(base, "Reduce thickness by half.")
    assert halved.status == "ready"
    assert halved.parameters.thickness == pytest.approx(2.5)

    # Vague engineering instructions must request clarification instead of guessing
    for vague in ("Make it stronger.", "Improve the design.", "Move the holes outward."):
        res, _ = svc.apply_modification(base, vague)
        assert res.status == "needs_clarification", f"Expected clarification for '{vague}'"

    # Explicit hole coordinate update preserves remaining hole coordinates cleanly
    explicit_base = DesignSpecification(
        schema_version="1.0",
        status="ready",
        model_type="mounting_plate",
        units="mm",
        parameters=DesignParameters(
            length=100,
            width=60,
            thickness=5,
            hole_diameter=8,
            hole_count=4,
            hole_positions=[
                {"x": 15, "y": 15},
                {"x": 75, "y": 10},
                {"x": 40, "y": 45},
                {"x": 85, "y": 45},
            ],
        ),
        material="aluminium",
    )
    moved_hole, _ = svc.apply_modification(explicit_base, "Move hole 1 to (20, 20).")
    assert moved_hole.status == "ready"
    assert moved_hole.parameters.hole_positions[0] == {"x": 20.0, "y": 20.0}
    assert moved_hole.parameters.hole_positions[1] == {"x": 75.0, "y": 10.0}


def test_multi_round_clarification_sequential_merge() -> None:
    clar = ClarificationService(provider=None)
    s0 = DesignSpecification(
        schema_version="1.0",
        status="needs_clarification",
        model_type="rectangular_plate",
        units="mm",
        parameters=DesignParameters(),
        material="unspecified",
        missing_parameters=["length", "width", "thickness"],
    )
    s1, _ = clar.apply_clarification("Create a rectangular plate.", s0, "Length is 100 mm.")
    assert s1.status == "needs_clarification"
    assert s1.parameters.length == 100
    assert set(s1.missing_parameters) == {"width", "thickness"}

    s2, _ = clar.apply_clarification("Create a rectangular plate.", s1, "Width is 60 mm.")
    assert s2.status == "needs_clarification"
    assert s2.parameters.length == 100 and s2.parameters.width == 60
    assert s2.missing_parameters == ["thickness"]

    s3, _ = clar.apply_clarification("Create a rectangular plate.", s2, "Thickness is 5 mm.")
    assert s3.status == "ready"
    assert (s3.parameters.length, s3.parameters.width, s3.parameters.thickness) == (100, 60, 5)


def test_image_quality_blank_detection_and_sketch_plus_text_combination(tmp_path: Path) -> None:
    blank = tmp_path / "blank.png"
    Image.new("RGB", (200, 200), (255, 255, 255)).save(blank)

    class _CountingVision:
        provider_name = "stub-vision"
        model_name = "stub"
        supports_vision = True
        calls = 0

        def generate_structured_json(self, **kwargs):
            _ = kwargs
            self.calls += 1
            return {}

    stub = _CountingVision()
    blank_res = VisionService(provider=stub).interpret_image(blank)
    assert blank_res.status == "needs_clarification"
    assert stub.calls == 0  # Blank image intercepted BEFORE paying provider inference cost!

    # Sketch missing thickness + additional prompt providing "Thickness is 5 mm, material aluminium" -> becomes ready!
    repo = Path(__file__).resolve().parents[3]
    sketch_no_t = repo / "test-data" / "sketches" / "synthetic_rect_plate_no_thickness.png"

    class _PlateNoThicknessVision:
        provider_name = "stub-vision"
        model_name = "stub"
        supports_vision = True

        def generate_structured_json(self, **kwargs):
            _ = kwargs
            payload = {
                "schema_version": "1.0",
                "status": "needs_clarification",
                "model_type": "rectangular_plate",
                "units": "mm",
                "parameters": {"length": 100, "width": 60, "thickness": None},
                "material": "unspecified",
                "missing_parameters": ["thickness"],
                "clarification_questions": ["What is thickness?"],
            }
            return {"provider": "stub", "model": "stub", "raw_text": json.dumps(payload), "parsed_json": payload, "latency_ms": 1.0}

    combined = VisionService(provider=_PlateNoThicknessVision()).interpret_image(
        sketch_no_t,
        additional_prompt="Thickness is 5 mm and material is aluminium.",
    )
    assert combined.status == "ready"
    assert combined.specification.parameters.thickness == 5.0
    assert combined.specification.material == "aluminium"
    assert combined.parameter_evidence["length"] == "explicit_image_annotation"
    assert combined.parameter_evidence["thickness"] == "explicit_text"


def test_ollama_strict_schema_selection_and_provider_error_paths() -> None:
    assert isinstance(_strict_ollama_schema(DesignSpecification, has_images=False), dict)
    assert isinstance(_strict_ollama_schema(DesignSpecification, has_images=True), dict)
    mod_schema = _strict_ollama_schema(type("ModificationPatch", (), {}), has_images=False)
    assert isinstance(mod_schema, dict)
    assert "operation" in mod_schema["required"]

    # Mocked Ollama transient 503 retry exhausted cleanly without crashing
    svc = OllamaService(Settings(ai_provider="ollama", ollama_model="gemma4:latest"), max_retries=1)
    import ollama as _ollama
    with patch.object(svc, "_create_client") as mock_client:
        mock_client.return_value.chat.side_effect = _ollama.ResponseError("service busy", status_code=503)
        with pytest.raises(OllamaProviderError, match="Ollama response error"):
            svc.generate_structured_json("p", "s")
        assert mock_client.return_value.chat.call_count == 2  # 1 initial + 1 bounded retry

    # Gemini missing creds / 429 safe error
    gem = GeminiService(Settings(ai_provider="gemini", gemini_api_key="", gemini_model="gemini-2.5-flash"))
    assert gem.check_connectivity()["connected"] is False


def test_benchmark_runner_executes_cleanly_in_mock_mode() -> None:
    from tests.benchmarks.run_ai_benchmark import run_benchmark

    res = run_benchmark(provider_name="mock", categories={"text", "modification"}, write_results=False)
    assert res["provider"] == "mock"
    assert res["text"]["executed"] == 12
    assert res["modification"]["executed"] == 14
    assert res["text"]["final_schema_compliance_pct"] >= 90.0
