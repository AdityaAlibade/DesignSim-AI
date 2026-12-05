"""Day 3 Member 3 automated verification for modification, multi-round clarification, async repair, and redacted diagnostics."""

import asyncio
import logging
from typing import Any

import pytest

from app.ai.clarification import ClarificationService, ModificationService
from app.ai.diagnostics import AIInvocationTrace, emit_ai_diagnostic_log, redact_sensitive_text
from app.ai.text_interpreter import TextInterpreter
from app.schemas.design import DesignParameters, DesignSpecification


def _mounting_plate_100x60x5() -> DesignSpecification:
    return DesignSpecification(
        schema_version="1.0",
        status="ready",
        model_type="mounting_plate",
        units="mm",
        material="aluminum",
        parameters=DesignParameters(
            length=100.0,
            width=60.0,
            thickness=5.0,
            hole_count=4,
            hole_diameter=6.0,
            edge_offset=10.0,
        ),
    )


class _SequentialStubProvider:
    provider_name = "stub"
    model_name = "stub-model"
    supports_vision = False

    def __init__(self, responses: list[dict[str, Any]]) -> None:
        self._responses = list(responses)
        self.calls: list[dict[str, Any]] = []

    def generate_structured_json(
        self,
        prompt: str,
        system_instruction: str | None = None,
        response_schema: Any = None,
    ) -> dict[str, Any]:
        self.calls.append(
            {
                "prompt": prompt,
                "system_instruction": system_instruction,
                "schema": getattr(response_schema, "__name__", None),
            }
        )
        idx = min(len(self.calls) - 1, len(self._responses) - 1)
        return self._responses[idx]

    async def agenerate_structured_json(
        self,
        prompt: str,
        system_instruction: str | None = None,
        response_schema: Any = None,
    ) -> dict[str, Any]:
        return self.generate_structured_json(
            prompt=prompt,
            system_instruction=system_instruction,
            response_schema=response_schema,
        )


def test_modification_cases_A_to_J() -> None:
    svc = ModificationService()
    base = _mounting_plate_100x60x5()

    # Case A: Direct scalar edit ("Increase thickness to 8 mm")
    res_a, _ = svc.apply_modification(base, "Increase thickness to 8 mm")
    assert res_a.status == "ready"
    assert res_a.model_type == "mounting_plate"
    assert res_a.parameters.thickness == 8.0
    assert res_a.parameters.length == 100.0
    assert res_a.parameters.width == 60.0
    assert res_a.parameters.hole_count == 4

    # Case B: Relative length increase (+20 mm)
    res_b, _ = svc.apply_modification(base, "Increase the length by 20 mm")
    assert res_b.status == "ready"
    assert res_b.parameters.length == 120.0
    assert res_b.parameters.width == 60.0

    # Case C: Relative percentage width increase (+25%)
    res_c, _ = svc.apply_modification(base, "Increase the width by 25%")
    assert res_c.status == "ready"
    assert res_c.parameters.width == pytest.approx(75.0)
    assert res_c.parameters.length == 100.0

    # Case D: Multi-parameter ("150 mm long and 80 mm wide")
    res_d, _ = svc.apply_modification(base, "Make it 150 mm long and 80 mm wide")
    assert res_d.status == "ready"
    assert res_d.parameters.length == 150.0
    assert res_d.parameters.width == 80.0
    assert res_d.parameters.thickness == 5.0
    assert res_d.parameters.hole_diameter == 6.0

    # Case E: Hole modification ("Make the plate hole diameter 10 mm")
    res_e, _ = svc.apply_modification(base, "Make the plate hole diameter 10 mm")
    assert res_e.status == "ready"
    assert res_e.parameters.hole_diameter == 10.0
    assert res_e.parameters.hole_count == 4

    # Case F: Material update ("Change the material to steel")
    res_f, _ = svc.apply_modification(base, "Change the material to steel")
    assert res_f.status == "ready"
    assert res_f.material == "steel"
    assert res_f.parameters.length == 100.0
    assert res_f.parameters.thickness == 5.0

    # Case G: Unit conversion during modification ("Change thickness to 0.8 cm")
    res_g, _ = svc.apply_modification(base, "Change thickness to 0.8 cm")
    assert res_g.status == "ready"
    assert res_g.units == "mm"
    assert res_g.parameters.thickness == pytest.approx(8.0)

    # Case H: Ambiguous comparative ("Make the plate bigger")
    res_h, _ = svc.apply_modification(base, "Make the plate bigger")
    assert res_h.status == "needs_clarification"
    assert res_h.parameters.length == 100.0
    assert res_h.clarification_questions

    # Case I: Invalid modification ("Set thickness to -5 mm")
    res_i, _ = svc.apply_modification(base, "Set thickness to -5 mm")
    assert res_i.status == "invalid"
    assert res_i.clarification_questions
    # Original remains uncorrupted
    assert base.status == "ready"
    assert base.parameters.thickness == 5.0

    # Case J: Unsupported modification ("Add a gear mechanism on top")
    res_j, _ = svc.apply_modification(base, "Add a gear mechanism on top")
    assert res_j.status == "unsupported"
    assert res_j.clarification_questions


def test_modification_ai_patch_bounded_repair_and_strict_field_guard() -> None:
    base = _mounting_plate_100x60x5()
    # First LLM response returns malformed patch JSON; second succeeds cleanly via ModificationPatch
    provider = _SequentialStubProvider(
        [
            {"raw_text": "{not valid json", "provider": "stub", "model": "stub-model"},
            {
                "parsed_json": {
                    "operation": "update_parameters",
                    "changes": {"edge_offset": 12.0},
                    "relative_deltas": {},
                    "percentage_deltas": {},
                    "units": "mm",
                    "material": None,
                    "reason": "Move mounting holes further from plate edges.",
                    "clarification_questions": [],
                },
                "provider": "stub",
                "model": "stub-model",
            },
        ]
    )
    svc = ModificationService(provider=provider, max_repair_attempts=2)
    res, _ = svc.apply_modification(base, "Please place the holes twelve millimeters from the plate borders")
    assert len(provider.calls) == 2
    assert provider.calls[0]["schema"] == "ModificationPatch"
    assert res.status == "ready"
    assert res.parameters.edge_offset == 12.0
    assert res.parameters.length == 100.0

    # Reject hallucinated unknown fields cleanly even inside AI patch output
    bad_field_provider = _SequentialStubProvider(
        [
            {
                "parsed_json": {
                    "operation": "update_parameters",
                    "changes": {"thread_pitch": 1.5},
                    "relative_deltas": {},
                    "percentage_deltas": {},
                    "units": "mm",
                    "material": None,
                    "reason": None,
                    "clarification_questions": [],
                }
            }
        ]
    )
    with pytest.raises(ValueError, match="failed structured patch validation"):
        ModificationService(provider=bad_field_provider, max_repair_attempts=1).apply_modification(
            base, "Adjust flange thread pitch nicely"
        )
    # Repair bounded to 1 + 1 = 2 calls and original unchanged
    assert len(bad_field_provider.calls) == 2
    assert base.parameters.thickness == 5.0


def test_modification_context_isolation_between_designs() -> None:
    svc = ModificationService()
    design_a = _mounting_plate_100x60x5()
    design_b = DesignSpecification(
        schema_version="1.0",
        status="ready",
        model_type="cylinder",
        units="mm",
        material="steel",
        parameters=DesignParameters(diameter=40.0, height=70.0),
    )

    updated_b, _ = svc.apply_modification(design_b, "Increase height to 90 mm")
    assert updated_b.parameters.height == 90.0
    assert updated_b.parameters.diameter == 40.0
    # Design A completely unaffected, original design_b unchanged
    assert design_a.model_type == "mounting_plate"
    assert design_a.parameters.length == 100.0
    assert design_b.parameters.height == 70.0


def test_multi_round_clarification_flow() -> None:
    clarifier = ClarificationService()
    step0 = DesignSpecification(
        schema_version="1.0",
        status="needs_clarification",
        model_type="rectangular_plate",
        units="mm",
        material="unspecified",
        parameters=DesignParameters(),
        missing_parameters=["length", "thickness", "width"],
    )

    # Round 1: answer only length -> remaining missing parameters stay tracked
    step1, _ = clarifier.apply_clarification("Create a rectangular plate", step0, "length is 100 mm")
    assert step1.status == "needs_clarification"
    assert step1.parameters.length == 100.0
    assert set(step1.missing_parameters) == {"width", "thickness"}

    # Round 2: supply width + thickness -> transitions to ready with length preserved
    step2, _ = clarifier.apply_clarification(
        "Create a rectangular plate", step1, "width 60 mm and thickness 5 mm"
    )
    assert step2.status == "ready"
    assert step2.parameters.length == 100.0
    assert step2.parameters.width == 60.0
    assert step2.parameters.thickness == 5.0
    assert step2.missing_parameters == []


def test_async_text_interpreter_bounded_repair_and_trace() -> None:
    provider = _SequentialStubProvider(
        [
            {"raw_text": "{broken", "provider": "stub", "model": "stub-model"},
            {
                "parsed_json": {
                    "schema_version": "1.0",
                    "status": "ready",
                    "model_type": "box",
                    "units": "mm",
                    "material": "aluminum",
                    "parameters": {"length": 40, "width": 30, "thickness": 20},
                },
                "provider": "stub",
                "model": "stub-model",
                "latency_ms": 12.5,
            },
        ]
    )
    interp = TextInterpreter(provider=provider)
    result = asyncio.run(interp.ainterpret_text("Create a 40x30x20 mm aluminum box"))
    assert len(provider.calls) == 2
    assert result.repair_attempts == 1
    assert result.request_id
    assert result.specification.status == "ready"
    assert result.specification.model_type == "box"


def test_diagnostic_redaction_and_default_safe_logging(caplog: pytest.LogCaptureFixture, monkeypatch: pytest.MonkeyPatch) -> None:
    raw = "GEMINI_API_KEY=AIzaSyDummySecretValue1234567890 Authorization: Bearer top-secret-token"
    redacted = redact_sensitive_text(raw)
    assert "AIzaSyDummySecretValue" not in redacted
    assert "top-secret-token" not in redacted
    assert "[REDACTED]" in redacted

    monkeypatch.setenv("AI_DEBUG_LOGGING", "true")
    with caplog.at_level(logging.DEBUG, logger="designsim.ai.diagnostics"):
        emit_ai_diagnostic_log(
            AIInvocationTrace(
                request_id="req123",
                operation="text_interpretation",
                provider="ollama",
                model="gemma4:latest",
                latency_ms=42.0,
                parse_result="ok",
                schema_validation_result="ok",
                repair_attempts=0,
                final_status="ready",
            ),
            user_prompt="Create plate; key AIzaSyDummySecretValue1234567890",
            raw_response='{"token":"Bearer secret-abc"}',
        )
    joined = "\n".join(caplog.messages)
    assert "req123" in joined
    assert "AIzaSyDummySecretValue" not in joined
    assert "secret-abc" not in joined
