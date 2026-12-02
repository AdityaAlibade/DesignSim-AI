"""Unit tests for AI configuration, missing-dimension checks, and mocked Gemini PoC."""

from app.ai.clarification import apply_missing_dimension_checks
from app.ai.gemini_service import GeminiService
from app.ai.text_interpreter import TextInterpreter
from app.config import Settings
from app.schemas.design import DesignParameters, DesignSpecification


def test_gemini_connectivity_reports_unconfigured_without_env() -> None:
    service = GeminiService(settings=Settings(gemini_api_key="", gemini_model=""))
    result = service.check_connectivity()
    assert result["connected"] is False
    assert "Missing GEMINI_API_KEY or GEMINI_MODEL" in result["reason"]


def test_missing_dimensions_sets_needs_clarification_without_inventing() -> None:
    spec = DesignSpecification(
        status="ready",
        model_type="mounting_plate",
        units="mm",
        parameters=DesignParameters(length=100, width=None, thickness=None),
    )
    checked = apply_missing_dimension_checks(spec)
    assert checked.status == "needs_clarification"
    assert checked.missing_parameters == ["thickness", "width"]
    assert checked.parameters.width is None
    assert checked.parameters.thickness is None
    assert len(checked.clarification_questions) == 2


def test_text_interpreter_poc_with_mocked_gemini() -> None:
    class StubGeminiService(GeminiService):
        def generate_json(self, prompt: str, system_instruction: str, response_schema=None):
            return {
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

    interpreter = TextInterpreter(gemini_service=StubGeminiService())
    spec = interpreter.interpret_prompt("Create an aluminium mounting plate 100x60x5 mm.")
    assert spec.status == "ready"
    assert spec.model_type == "mounting_plate"
    assert spec.parameters.length == 100

