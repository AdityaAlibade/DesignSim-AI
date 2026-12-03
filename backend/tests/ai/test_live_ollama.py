"""Live Ollama integration tests (run explicitly with: pytest -m live_ollama)."""

from pathlib import Path
import pytest

from app.ai.ollama_service import OllamaService
from app.ai.text_interpreter import TextInterpreter
from app.ai.vision_service import VisionService
from app.config import get_settings


@pytest.mark.live_ollama
def test_live_ollama_configured_model_text_and_vision() -> None:
    settings = get_settings()
    service = OllamaService(settings=settings)
    connectivity = service.check_connectivity()
    assert connectivity["connected"] is True, f"Ollama unavailable: {connectivity}"

    interpreter = TextInterpreter(provider=service)

    # 1. Mounting plate
    mp = interpreter.interpret_text(
        "Create an aluminium mounting plate of length 100 mm, width 60 mm and thickness 5 mm "
        "with four circular through-holes of diameter 8 mm, with each hole centre 10 mm from adjacent edges."
    )
    assert mp.is_mock is False
    assert mp.specification.model_type == "mounting_plate"
    assert mp.specification.parameters.length == 100
    assert mp.specification.parameters.width == 60
    assert mp.specification.parameters.thickness == 5

    # 2. Rectangular plate dynamic
    rp = interpreter.interpret_text(
        "Create a rectangular plate of length 135 mm, width 75 mm and thickness 7 mm."
    )
    assert rp.specification.model_type == "rectangular_plate"
    assert (rp.specification.parameters.length, rp.specification.parameters.width, rp.specification.parameters.thickness) == (
        135,
        75,
        7,
    )

    # 3. Missing thickness
    missing = interpreter.interpret_text("Create a rectangular plate of length 100 mm and width 60 mm.")
    assert missing.specification.status == "needs_clarification"
    assert "thickness" in missing.specification.missing_parameters

    # 4. Unsupported geometry
    unsup = interpreter.interpret_text("Create a complete jet engine assembly.")
    assert unsup.specification.status == "unsupported"

    # 5. Live vision test if configured model supports vision
    sketch = Path(__file__).resolve().parents[3] / "test-data" / "sketches" / "synthetic_mounting_plate_sketch.png"
    if service.supports_vision and sketch.exists():
        vision_res = VisionService(provider=service).interpret_image(
            sketch,
            additional_prompt="Extract all written dimensions from this 2D mounting plate sketch.",
        )
        assert vision_res.supports_vision is True
        assert vision_res.specification is not None
