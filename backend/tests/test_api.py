"""Comprehensive FastAPI API integration tests for Day 2 endpoints and error handling."""

from io import BytesIO
from fastapi.testclient import TestClient
from PIL import Image, ImageDraw

from app.ai.clarification import ClarificationService, ModificationService
from app.ai.gemini_service import GeminiProviderError
from app.ai.provider_factory import MockAIProvider
from app.ai.text_interpreter import TextInterpreter
from app.ai.vision_service import VisionService
from app.api.generate import (
    get_clarification_service,
    get_modification_service,
    get_text_interpreter,
    get_vision_service,
)
from app.main import app

client = TestClient(app)


def _sample_plate_png_bytes() -> bytes:
    img = Image.new("RGB", (320, 200), color=(255, 255, 255))
    draw = ImageDraw.Draw(img)
    draw.rectangle([30, 30, 290, 170], outline=(0, 0, 0), width=4)
    buf = BytesIO()
    img.save(buf, format="PNG")
    return buf.getvalue()


def test_validate_endpoint_valid_and_invalid() -> None:
    valid_payload = {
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
    resp_ok = client.post("/validate", json=valid_payload)
    assert resp_ok.status_code == 200
    assert resp_ok.json()["valid"] is True

    invalid_payload = {**valid_payload, "parameters": {**valid_payload["parameters"], "length": -50}}
    resp_bad = client.post("/validate", json=invalid_payload)
    assert resp_bad.status_code == 200
    assert resp_bad.json()["valid"] is False
    assert any("length" in err for err in resp_bad.json()["errors"])


def test_analyze_endpoint_valid_l_bracket_and_invalid() -> None:
    valid_req = {
        "specification": {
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
    }
    resp = client.post("/analyze", json=valid_req)
    assert resp.status_code == 200
    body = resp.json()
    assert body["valid"] is True
    assert body["gross_volume_mm3"] == 30000.0
    assert abs(body["net_volume_mm3"] - 28994.690351) < 1e-3
    assert abs(body["estimated_mass_grams"] - 78.285664) < 1e-3

    l_bracket_req = {
        "specification": {
            "schema_version": "1.0",
            "status": "ready",
            "model_type": "l_bracket",
            "units": "mm",
            "parameters": {"length": 80, "width": 50, "height": 60, "thickness": 5},
            "material": "aluminium",
            "missing_parameters": [],
            "clarification_questions": [],
        }
    }
    resp_lb = client.post("/analyze", json=l_bracket_req)
    assert resp_lb.status_code == 200
    assert resp_lb.json()["net_volume_mm3"] == 33750.0
    assert abs(resp_lb.json()["estimated_mass_grams"] - 91.125) < 1e-4

    invalid_req = {
        "specification": {
            **valid_req["specification"],
            "parameters": {**valid_req["specification"]["parameters"], "thickness": -5},
        }
    }
    resp_bad = client.post("/analyze", json=invalid_req)
    assert resp_bad.status_code == 422
    assert resp_bad.json()["error_code"] == "ENGINEERING_VALIDATION_FAILED"


def test_generate_text_with_mocked_interpreter_ready_and_missing() -> None:
    app.dependency_overrides[get_text_interpreter] = lambda: TextInterpreter(provider=MockAIProvider())
    try:
        for prompt, expected_model in (
            (
                "Create an aluminium mounting plate of length 100 mm, width 60 mm and thickness 5 mm "
                "with four holes of diameter 8 mm, with hole centres 10 mm from the adjacent edges.",
                "mounting_plate",
            ),
            ("Create a 90-degree L-bracket with base length 80 mm, width 50 mm, overall vertical height 60 mm and uniform thickness 5 mm.", "l_bracket"),
            ("Create a solid cylinder with radius 20 mm and height 50 mm.", "cylinder"),
        ):
            resp_ready = client.post("/generate/text", json={"prompt": prompt})
            assert resp_ready.status_code == 200
            body = resp_ready.json()
            assert body["status"] == "ready"
            assert body["model_type"] == expected_model

        resp_missing = client.post(
            "/generate/text",
            json={"prompt": "Create a rectangular plate of length 100 mm and width 60 mm."},
        )
        assert resp_missing.status_code == 200
        miss_body = resp_missing.json()
        assert miss_body["status"] == "needs_clarification"
        assert miss_body["missing_parameters"] == ["thickness"]

        resp_invalid = client.post(
            "/generate/text",
            json={"prompt": "Create a rectangular plate of length 100 mm, width 60 mm and thickness -5 mm."},
        )
        assert resp_invalid.status_code == 200
        assert resp_invalid.json()["status"] == "invalid"
    finally:
        app.dependency_overrides.clear()


def test_generate_text_provider_errors_and_empty_prompt() -> None:
    resp_empty = client.post("/generate/text", json={"prompt": ""})
    assert resp_empty.status_code == 422

    class _UnavailableInterpreter:
        def interpret_text(self, prompt: str):
            _ = prompt
            raise GeminiProviderError("Gemini request timed out.")

    app.dependency_overrides[get_text_interpreter] = lambda: _UnavailableInterpreter()
    try:
        resp_503 = client.post("/generate/text", json={"prompt": "Create a box 10x10x10 mm."})
        assert resp_503.status_code == 503
        assert resp_503.json()["error_code"] == "AI_PROVIDER_UNAVAILABLE"
    finally:
        app.dependency_overrides.clear()

    class _MalformedInterpreter:
        def interpret_text(self, prompt: str):
            _ = prompt
            raise ValueError("AI output failed DesignSpecification schema validation.")

    app.dependency_overrides[get_text_interpreter] = lambda: _MalformedInterpreter()
    try:
        resp_502 = client.post("/generate/text", json={"prompt": "Create a box 10x10x10 mm."})
        assert resp_502.status_code == 502
        assert resp_502.json()["error_code"] == "AI_INTERPRETATION_ERROR"
    finally:
        app.dependency_overrides.clear()


def test_clarify_endpoint_single_multi_and_invalid() -> None:
    app.dependency_overrides[get_clarification_service] = lambda: ClarificationService()
    try:
        incomplete = {
            "schema_version": "1.0",
            "status": "needs_clarification",
            "model_type": "rectangular_plate",
            "units": "mm",
            "parameters": {"length": 100, "width": None, "thickness": None},
            "material": "steel",
            "missing_parameters": ["width", "thickness"],
            "clarification_questions": ["Width?", "Thickness?"],
        }

        # Partial answer -> stays needs_clarification for remaining missing param
        partial_resp = client.post(
            "/clarify",
            json={"specification": incomplete, "answers": {"thickness": "5 mm"}},
        )
        assert partial_resp.status_code == 200
        partial_body = partial_resp.json()
        assert partial_body["status"] == "needs_clarification"
        assert partial_body["parameters"]["thickness"] == 5.0
        assert partial_body["missing_parameters"] == ["width"]

        # Second clarification completes it cleanly
        complete_resp = client.post(
            "/clarify",
            json={"specification": partial_body, "answers": {"width": "60 mm"}},
        )
        assert complete_resp.status_code == 200
        complete_body = complete_resp.json()
        assert complete_body["status"] == "ready"
        assert (complete_body["parameters"]["length"], complete_body["parameters"]["width"], complete_body["parameters"]["thickness"]) == (100.0, 60.0, 5.0)
        assert complete_body["material"] == "steel"

        # Invalid answer (negative thickness) cannot become ready
        invalid_resp = client.post(
            "/clarify",
            json={"specification": incomplete, "answers": {"width": "60 mm", "thickness": "-5 mm"}},
        )
        assert invalid_resp.status_code == 200
        assert invalid_resp.json()["status"] == "invalid"

        # Blank answers rejected 400
        blank_resp = client.post(
            "/clarify",
            json={"specification": incomplete, "answers": {"thickness": "   "}},
        )
        assert blank_resp.status_code == 400
    finally:
        app.dependency_overrides.clear()


def test_generate_image_endpoint_valid_unsupported_and_invalid() -> None:
    # Non-vision provider returns controlled unsupported status without fabricating
    app.dependency_overrides[get_vision_service] = lambda: VisionService(provider=MockAIProvider())
    try:
        png_bytes = _sample_plate_png_bytes()
        resp = client.post(
            "/generate/image",
            files={"file": ("plate.png", png_bytes, "image/png")},
            data={"prompt": "Rectangular plate 100x60 mm"},
        )
        assert resp.status_code == 200
        assert resp.json()["status"] == "unsupported"

        # Invalid extension -> 415
        bad_ext = client.post(
            "/generate/image",
            files={"file": ("notes.txt", b"hello", "text/plain")},
        )
        assert bad_ext.status_code == 415

        # Corrupted JPEG -> 422
        corrupt = client.post(
            "/generate/image",
            files={"file": ("bad.jpg", b"not-a-jpeg", "image/jpeg")},
        )
        assert corrupt.status_code == 422
    finally:
        app.dependency_overrides.clear()

    # Vision-capable stub returns validated DesignResponse
    class _VisionStub:
        provider_name = "vision-stub"
        supports_vision = True
        is_configured = True
        model_name = "vision-stub"

        def check_connectivity(self):
            return {"connected": True}

        def generate_structured_json(self, prompt, system_instruction, response_schema=None, images=None):
            _ = (prompt, system_instruction, response_schema, images)
            return {
                "provider": self.provider_name,
                "model": self.model_name,
                "is_mock": True,
                "raw_text": "{}",
                "parsed_json": {
                    "schema_version": "1.0",
                    "status": "ready",
                    "model_type": "rectangular_plate",
                    "units": "mm",
                    "parameters": {"length": 100, "width": 60, "thickness": None},
                    "material": "unspecified",
                    "missing_parameters": ["thickness"],
                    "clarification_questions": [],
                },
                "latency_ms": 2.0,
            }

    app.dependency_overrides[get_vision_service] = lambda: VisionService(provider=_VisionStub())
    try:
        vis_resp = client.post(
            "/generate/image",
            files={"file": ("plate.png", _sample_plate_png_bytes(), "image/png")},
        )
        assert vis_resp.status_code == 200
        assert vis_resp.json()["status"] == "needs_clarification"
        assert "thickness" in vis_resp.json()["missing_parameters"]
    finally:
        app.dependency_overrides.clear()


def test_modify_endpoint_valid_and_invalid_rejected() -> None:
    app.dependency_overrides[get_modification_service] = lambda: ModificationService()
    try:
        base_spec = {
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

        mod_ok = client.post(
            "/modify",
            json={"specification": base_spec, "instruction": "Increase the thickness to 8 mm."},
        )
        assert mod_ok.status_code == 200
        body = mod_ok.json()
        assert body["status"] == "ready"
        assert body["parameters"]["thickness"] == 8.0
        assert body["parameters"]["length"] == 100.0
        assert body["parameters"]["hole_count"] == 4

        mod_bad = client.post(
            "/modify",
            json={"specification": base_spec, "instruction": "Change thickness to -5 mm."},
        )
        assert mod_bad.status_code == 422
        assert mod_bad.json()["error_code"] == "ENGINEERING_VALIDATION_FAILED"
    finally:
        app.dependency_overrides.clear()


def test_generate_image_contract_normalization_unsupported_and_sanitized_502() -> None:
    import json

    class _DynamicVisionStub:
        def __init__(self, responses: list[str]) -> None:
            self.provider_name = "stub-vision"
            self.supports_vision = True
            self.is_configured = True
            self.model_name = "stub-vision-model"
            self._responses = responses
            self._idx = 0

        def generate_structured_json(
            self,
            prompt: str,
            system_instruction: str,
            response_schema: object | None = None,
            images: list[bytes] | None = None,
        ) -> dict[str, object]:
            out = self._responses[min(self._idx, len(self._responses) - 1)]
            self._idx += 1
            try:
                parsed = json.loads(out)
            except Exception:
                parsed = None
            return {
                "provider": self.provider_name,
                "model": self.model_name,
                "is_mock": True,
                "raw_text": out,
                "parsed_json": parsed if isinstance(parsed, dict) else None,
                "latency_ms": 1.0,
            }

    # 1. Status='complete' normalized to ready when all parameters are present
    complete_json = json.dumps(
        {
            "schema_version": "1.0",
            "status": "complete",
            "model_type": "rectangular_plate",
            "units": "mm",
            "parameters": {"length": 100, "width": 60, "thickness": 5},
            "missing_parameters": [],
        }
    )
    app.dependency_overrides[get_vision_service] = lambda: VisionService(provider=_DynamicVisionStub([complete_json]))
    try:
        resp_ok = client.post(
            "/generate/image",
            files={"file": ("plate.png", _sample_plate_png_bytes(), "image/png")},
        )
        assert resp_ok.status_code == 200
        body_ok = resp_ok.json()
        assert body_ok["status"] == "ready"
        assert body_ok["model_type"] == "rectangular_plate"
        assert body_ok["parameters"]["length"] == 100.0
    finally:
        app.dependency_overrides.clear()

    # 2. model_type='null' after repair retries resolves to controlled status='unsupported'
    null_model_json = json.dumps(
        {
            "schema_version": "1.0",
            "status": "complete",
            "model_type": "null",
            "units": "mm",
            "parameters": {},
            "missing_parameters": [],
        }
    )
    app.dependency_overrides[get_vision_service] = lambda: VisionService(
        provider=_DynamicVisionStub([null_model_json]),
        max_repair_attempts=1,
    )
    try:
        resp_unsup = client.post(
            "/generate/image",
            files={"file": ("unclear.png", _sample_plate_png_bytes(), "image/png")},
        )
        assert resp_unsup.status_code == 200
        body_unsup = resp_unsup.json()
        assert body_unsup["status"] == "unsupported"
        assert body_unsup["model_type"] == "unsupported"
        assert body_unsup["clarification_questions"]
    finally:
        app.dependency_overrides.clear()

    # 3. Exhausted malformed JSON returns sanitized 502 ErrorResponse without raw Pydantic tracebacks
    app.dependency_overrides[get_vision_service] = lambda: VisionService(
        provider=_DynamicVisionStub(["not-json-at-all"]),
        max_repair_attempts=1,
    )
    try:
        resp_err = client.post(
            "/generate/image",
            files={"file": ("bad.png", _sample_plate_png_bytes(), "image/png")},
        )
        assert resp_err.status_code == 502
        err_body = resp_err.json()
        assert err_body["error_code"] == "AI_INTERPRETATION_ERROR"
        assert "validation errors for DesignSpecification" not in err_body["details"]
    finally:
        app.dependency_overrides.clear()


def test_day4_history_and_report_endpoints_are_live() -> None:
    hist_resp = client.get("/history")
    assert hist_resp.status_code == 200
    assert "items" in hist_resp.json()

    empty_post_hist = client.post("/history", json={})
    assert empty_post_hist.status_code == 422

    report_resp = client.post(
        "/report",
        json={
            "specification": {
                "schema_version": "1.0",
                "status": "ready",
                "model_type": "rectangular_plate",
                "units": "mm",
                "parameters": {"length": 100, "width": 60, "thickness": 5},
                "material": "aluminium",
            }
        },
    )
    assert report_resp.status_code == 200
    rep = report_resp.json()
    assert rep["net_volume_mm3"] == 30000.0
    assert rep["estimated_mass_grams"] == 81.0
    assert rep["limitations"]
