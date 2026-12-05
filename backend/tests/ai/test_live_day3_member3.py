"""Live Ollama (gemma4:latest) AI & Vision Day 3 verification across Cases 1-12."""

import json
from pathlib import Path
import time

import httpx
import pytest

from app.ai.clarification import ClarificationService, ModificationService
from app.ai.ollama_service import OllamaService
from app.ai.text_interpreter import TextInterpreter
from app.ai.vision_service import VisionService
from app.config import get_settings
from app.schemas.design import DesignParameters, DesignSpecification

SKETCHES_DIR = Path(__file__).resolve().parents[3] / "test-data" / "sketches"


@pytest.fixture(scope="module")
def live_ollama_service() -> OllamaService:
    settings = get_settings()
    try:
        resp = httpx.get(f"{settings.ollama_base_url.rstrip('/')}/api/tags", timeout=5.0)
        resp.raise_for_status()
        models = [m.get("name", "") for m in resp.json().get("models", [])]
    except Exception as exc:
        pytest.skip(f"Ollama daemon not reachable at {settings.ollama_base_url}: {exc}")

    if settings.ollama_model not in models:
        pytest.skip(f"Configured model '{settings.ollama_model}' not installed (found: {models})")

    return OllamaService(settings=settings)


def _print_live_record(
    case_id: str,
    elapsed_ms: float,
    repair_attempts: int,
    payload: dict[str, object],
    warnings: list[str],
) -> None:
    print(
        f"\n[LIVE {case_id}] latency_ms={elapsed_ms:.1f} repairs={repair_attempts} warnings={warnings}\n"
        f"{json.dumps(payload, indent=2)}"
    )


@pytest.mark.live_ollama
def test_live_case_01_rectangular_plate(live_ollama_service: OllamaService) -> None:
    interpreter = TextInterpreter(provider=live_ollama_service)
    t0 = time.perf_counter()
    res = interpreter.interpret_text("Create a 120 mm x 80 mm x 6 mm aluminum rectangular plate")
    _print_live_record("Case 1", (time.perf_counter() - t0) * 1000, res.repair_attempts, res.specification.model_dump(), res.warnings)
    assert res.specification.status == "ready"
    assert res.specification.model_type in {"rectangular_plate", "box"}
    assert res.specification.parameters.length == pytest.approx(120.0)
    assert res.specification.parameters.width == pytest.approx(80.0)
    assert res.specification.parameters.thickness == pytest.approx(6.0)
    assert res.specification.material == "aluminium"


@pytest.mark.live_ollama
def test_live_case_02_mounting_plate(live_ollama_service: OllamaService) -> None:
    interpreter = TextInterpreter(provider=live_ollama_service)
    t0 = time.perf_counter()
    res = interpreter.interpret_text(
        "Create a 100 mm x 60 mm x 5 mm steel mounting plate with four 6 mm holes 10 mm from edges"
    )
    _print_live_record("Case 2", (time.perf_counter() - t0) * 1000, res.repair_attempts, res.specification.model_dump(), res.warnings)
    assert res.specification.status == "ready"
    assert res.specification.model_type == "mounting_plate"
    assert res.specification.parameters.length == pytest.approx(100.0)
    assert res.specification.parameters.width == pytest.approx(60.0)
    assert res.specification.parameters.thickness == pytest.approx(5.0)
    assert res.specification.parameters.hole_count == 4
    assert res.specification.parameters.hole_diameter == pytest.approx(6.0)
    assert res.specification.material == "steel"


@pytest.mark.live_ollama
def test_live_case_03_cylinder_cm_conversion(live_ollama_service: OllamaService) -> None:
    interpreter = TextInterpreter(provider=live_ollama_service)
    t0 = time.perf_counter()
    res = interpreter.interpret_text("Create a cylinder 5 cm diameter and 10 cm tall")
    _print_live_record("Case 3", (time.perf_counter() - t0) * 1000, res.repair_attempts, res.specification.model_dump(), res.warnings)
    assert res.specification.status == "ready"
    assert res.specification.model_type == "cylinder"
    assert res.specification.units == "mm"
    assert (res.specification.parameters.diameter == pytest.approx(50.0)) or (
        res.specification.parameters.radius == pytest.approx(25.0)
    )
    assert res.specification.parameters.height == pytest.approx(100.0)


@pytest.mark.live_ollama
def test_live_case_04_l_bracket(live_ollama_service: OllamaService) -> None:
    interpreter = TextInterpreter(provider=live_ollama_service)
    t0 = time.perf_counter()
    res = interpreter.interpret_text("Create an L-bracket with 80 mm and 50 mm legs, 60 mm wide and 5 mm thick")
    _print_live_record("Case 4", (time.perf_counter() - t0) * 1000, res.repair_attempts, res.specification.model_dump(), res.warnings)
    assert res.specification.model_type == "l_bracket"
    assert res.specification.status == "ready"
    assert res.specification.parameters.thickness == pytest.approx(5.0)


@pytest.mark.live_ollama
def test_live_case_05_circular_flange(live_ollama_service: OllamaService) -> None:
    interpreter = TextInterpreter(provider=live_ollama_service)
    t0 = time.perf_counter()
    res = interpreter.interpret_text(
        "Create a circular flange 120 mm outer diameter, 40 mm bore, 10 mm thick, 6 bolt holes 8 mm diameter on 90 mm PCD"
    )
    _print_live_record("Case 5", (time.perf_counter() - t0) * 1000, res.repair_attempts, res.specification.model_dump(), res.warnings)
    assert res.specification.status == "ready"
    assert res.specification.model_type == "circular_flange"
    assert res.specification.parameters.outer_diameter == pytest.approx(120.0)
    assert res.specification.parameters.thickness == pytest.approx(10.0)


@pytest.mark.live_ollama
def test_live_case_06_and_07_underspecified_and_clarification(live_ollama_service: OllamaService) -> None:
    interpreter = TextInterpreter(provider=live_ollama_service)
    clarifier = ClarificationService(provider=live_ollama_service)

    t0 = time.perf_counter()
    r6 = interpreter.interpret_text("Create a mounting plate with four holes")
    _print_live_record("Case 6", (time.perf_counter() - t0) * 1000, r6.repair_attempts, r6.specification.model_dump(), r6.warnings)
    assert r6.specification.status == "needs_clarification"
    assert set(r6.specification.missing_parameters) >= {"length", "width", "thickness"}

    t1 = time.perf_counter()
    c7, c7_w = clarifier.apply_clarification(
        "Create a mounting plate with four holes",
        r6.specification,
        "100 mm x 60 mm x 5 mm, 6 mm holes, 10 mm edge offset",
    )
    _print_live_record("Case 7", (time.perf_counter() - t1) * 1000, 0, c7.model_dump(), c7_w)
    assert c7.status == "ready"
    assert c7.parameters.length == pytest.approx(100.0)
    assert c7.parameters.width == pytest.approx(60.0)
    assert c7.parameters.thickness == pytest.approx(5.0)


@pytest.mark.live_ollama
def test_live_case_08_contextual_modification_and_llm_patch(live_ollama_service: OllamaService) -> None:
    mod_svc = ModificationService(provider=live_ollama_service)
    base = DesignSpecification(
        schema_version="1.0",
        status="ready",
        model_type="mounting_plate",
        units="mm",
        material="steel",
        parameters=DesignParameters(
            length=100.0,
            width=60.0,
            thickness=5.0,
            hole_count=4,
            hole_diameter=6.0,
            edge_offset=10.0,
        ),
    )

    t0 = time.perf_counter()
    m8, m8_w = mod_svc.apply_modification(base, "Increase thickness to 10 mm and length by 20 mm")
    _print_live_record("Case 8", (time.perf_counter() - t0) * 1000, 0, m8.model_dump(), m8_w)
    assert m8.status == "ready"
    assert m8.parameters.thickness == pytest.approx(10.0)
    assert m8.parameters.length == pytest.approx(120.0)

    t1 = time.perf_counter()
    m_llm, m_llm_w = mod_svc.apply_modification(
        base,
        "Move the mounting holes so they sit twelve millimeters from the plate borders",
    )
    _print_live_record("Case 8B (LLM Patch)", (time.perf_counter() - t1) * 1000, 0, m_llm.model_dump(), m_llm_w)
    assert m_llm.status == "ready"
    assert m_llm.parameters.edge_offset == pytest.approx(12.0)


@pytest.mark.live_ollama
def test_live_case_09_dimensioned_plate_sketch(live_ollama_service: OllamaService) -> None:
    vision = VisionService(provider=live_ollama_service)
    t0 = time.perf_counter()
    v9 = vision.interpret_image(SKETCHES_DIR / "synthetic_dimensioned_mounting_plate.png")
    _print_live_record("Case 9", (time.perf_counter() - t0) * 1000, 0, v9.specification.model_dump() if v9.specification else {}, v9.warnings)
    assert v9.specification is not None
    assert v9.status in {"ready", "needs_clarification"}
    assert v9.specification.model_type in {"mounting_plate", "rectangular_plate"}


@pytest.mark.live_ollama
def test_live_case_10_undimensioned_sketch(live_ollama_service: OllamaService) -> None:
    vision = VisionService(provider=live_ollama_service)
    t0 = time.perf_counter()
    v10 = vision.interpret_image(SKETCHES_DIR / "synthetic_no_dimensions_sketch.png")
    _print_live_record("Case 10", (time.perf_counter() - t0) * 1000, 0, v10.specification.model_dump() if v10.specification else {}, v10.warnings)
    assert v10.specification is not None
    assert v10.status == "needs_clarification"
    assert v10.specification.missing_parameters


@pytest.mark.live_ollama
def test_live_case_11_unrecognizable_sketch(live_ollama_service: OllamaService) -> None:
    vision = VisionService(provider=live_ollama_service)
    t0 = time.perf_counter()
    v11 = vision.interpret_image(SKETCHES_DIR / "synthetic_unrecognizable_sketch.png")
    _print_live_record("Case 11", (time.perf_counter() - t0) * 1000, 0, v11.specification.model_dump() if v11.specification else {}, v11.warnings)
    assert v11.specification is not None
    assert v11.status in {"unsupported", "needs_clarification", "invalid"}


@pytest.mark.live_ollama
def test_live_case_12_unsupported_prompt(live_ollama_service: OllamaService) -> None:
    interpreter = TextInterpreter(provider=live_ollama_service)
    t0 = time.perf_counter()
    res = interpreter.interpret_text("Create a 20-tooth spur gear with module 2.5")
    _print_live_record("Case 12", (time.perf_counter() - t0) * 1000, res.repair_attempts, res.specification.model_dump(), res.warnings)
    assert res.specification.status in {"unsupported", "invalid"}


@pytest.mark.live_ollama
def test_live_day3_sketch_E_and_sketch_H(live_ollama_service: OllamaService) -> None:
    vision = VisionService(provider=live_ollama_service)

    t0 = time.perf_counter()
    ve = vision.interpret_image(SKETCHES_DIR / "synthetic_l_bracket_80x50x60x5.png")
    _print_live_record("Sketch E (L-Bracket)", (time.perf_counter() - t0) * 1000, 0, ve.specification.model_dump() if ve.specification else {}, ve.warnings)
    assert ve.specification is not None

    t1 = time.perf_counter()
    vh = vision.interpret_image(SKETCHES_DIR / "synthetic_conflicting_dims_sketch.png")
    _print_live_record("Sketch H (Conflicting Dims)", (time.perf_counter() - t1) * 1000, 0, vh.specification.model_dump() if vh.specification else {}, vh.warnings)
    assert vh.specification is not None
