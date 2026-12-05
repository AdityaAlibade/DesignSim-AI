"""Deterministic computer vision tests covering preprocessing, feature detection, and VisionService (Tests A-J)."""

from pathlib import Path
from PIL import Image, ImageDraw
import numpy as np
import pytest

from app.ai.image_processing import MAX_IMAGE_PIXELS, ImageValidationError, preprocess_sketch
from app.ai.provider_factory import MockAIProvider
from app.ai.vision_service import VisionService


def _create_rectangular_plate_png(path: Path, size: tuple[int, int] = (400, 260), add_noise: bool = False) -> Path:
    img = Image.new("RGB", size, color=(255, 255, 255))
    draw = ImageDraw.Draw(img)
    draw.rectangle([50, 40, size[0] - 50, size[1] - 40], outline=(0, 0, 0), width=4)
    if add_noise:
        arr = np.array(img, dtype=np.int16)
        rng = np.random.default_rng(42)
        noise = rng.normal(0, 12, arr.shape)
        noisy = np.clip(arr + noise, 0, 255).astype(np.uint8)
        img = Image.fromarray(noisy)
    img.save(path, format="PNG")
    return path


def _create_mounting_plate_png(path: Path) -> Path:
    img = Image.new("RGB", (500, 320), color=(255, 255, 255))
    draw = ImageDraw.Draw(img)
    draw.rectangle([40, 40, 460, 280], outline=(0, 0, 0), width=4)
    for cx, cy in ((85, 85), (415, 85), (415, 235), (85, 235)):
        draw.ellipse([cx - 18, cy - 18, cx + 18, cy + 18], outline=(0, 0, 0), width=3)
    img.save(path, format="PNG")
    return path


def _create_l_bracket_png(path: Path) -> Path:
    img = Image.new("RGB", (360, 320), color=(255, 255, 255))
    draw = ImageDraw.Draw(img)
    draw.polygon([(60, 40), (120, 40), (120, 210), (300, 210), (300, 270), (60, 270)], outline=(0, 0, 0), width=4)
    img.save(path, format="PNG")
    return path


def test_A_valid_rectangular_sketch_and_contour_detection(tmp_path: Path) -> None:
    sketch_path = _create_rectangular_plate_png(tmp_path / "rect.png")
    result = preprocess_sketch(sketch_path)

    assert result.original_width == 400
    assert result.original_height == 260
    assert result.contour_count > 0
    assert any(s["type"] == "rectangle" for s in result.feature_observations.detected_shapes)
    assert result.feature_observations.dimensions_extracted_from_pixels is False


def test_B_four_hole_mounting_plate_sketch_feature_detection(tmp_path: Path) -> None:
    sketch_path = _create_mounting_plate_png(tmp_path / "mp4.png")
    result = preprocess_sketch(sketch_path)
    obs = result.feature_observations

    assert any(s["type"] == "rectangle" for s in obs.detected_shapes)
    assert len(obs.detected_circles) >= 4
    assert obs.possible_model_type == "mounting_plate"


def test_C_noisy_sketch_and_l_shape_outline(tmp_path: Path) -> None:
    noisy_path = _create_rectangular_plate_png(tmp_path / "noisy.png", add_noise=True)
    noisy_res = preprocess_sketch(noisy_path)
    assert noisy_res.adaptive_threshold.shape == noisy_res.grayscale.shape
    assert noisy_res.contour_count > 0

    l_path = _create_l_bracket_png(tmp_path / "l_bracket.png")
    l_res = preprocess_sketch(l_path)
    assert any(s["type"] == "l_shape" for s in l_res.feature_observations.detected_shapes)


def test_D_and_E_invalid_missing_and_corrupted_images(tmp_path: Path) -> None:
    with pytest.raises(ImageValidationError, match="not found"):
        preprocess_sketch(tmp_path / "missing.png")

    empty = tmp_path / "empty.png"
    empty.write_bytes(b"")
    with pytest.raises(ImageValidationError, match="empty"):
        preprocess_sketch(empty)

    bad_ext = tmp_path / "notes.txt"
    bad_ext.write_text("not an image", encoding="utf-8")
    with pytest.raises(ImageValidationError, match="Unsupported image format"):
        preprocess_sketch(bad_ext)

    corrupt = tmp_path / "corrupt.jpg"
    corrupt.write_bytes(b"not-a-valid-jpeg")
    with pytest.raises(ImageValidationError, match="Corrupted"):
        preprocess_sketch(corrupt)


def test_F_large_image_resized_and_oversized_pixel_limit_rejected(tmp_path: Path) -> None:
    big_path = _create_rectangular_plate_png(tmp_path / "large.png", size=(2400, 1200))
    result = preprocess_sketch(big_path, max_dimension=1024)
    assert result.original_width == 2400
    assert result.processed_width == 1024
    assert result.processed_height == 512

    huge_w = 6000
    huge_h = (MAX_IMAGE_PIXELS // huge_w) + 500
    bomb_img = Image.new("1", (huge_w, huge_h), 1)
    bomb_path = tmp_path / "bomb.png"
    bomb_img.save(bomb_path, format="PNG")
    with pytest.raises(ImageValidationError, match="safe processing limit"):
        preprocess_sketch(bomb_path)


def test_G_and_H_missing_physical_scale_and_missing_thickness_under_vision(tmp_path: Path) -> None:
    sketch_path = _create_mounting_plate_png(tmp_path / "mp_top_view.png")

    class _VisionStub:
        provider_name = "vision-stub"
        supports_vision = True
        is_configured = True
        model_name = "vision-stub-model"

        def __init__(self) -> None:
            self.received_images = 0

        def check_connectivity(self) -> dict[str, object]:
            return {"connected": True}

        def generate_structured_json(self, prompt, system_instruction, response_schema=None, images=None):
            _ = (prompt, system_instruction, response_schema)
            self.received_images = len(images or [])
            return {
                "provider": self.provider_name,
                "model": self.model_name,
                "is_mock": True,
                "raw_text": "{}",
                "parsed_json": {
                    "schema_version": "1.0",
                    "status": "ready",  # Deliberately optimistic -> must be downgraded when thickness=None!
                    "model_type": "mounting_plate",
                    "units": "mm",
                    "parameters": {
                        "length": 100,
                        "width": 60,
                        "thickness": None,
                        "hole_count": 4,
                        "hole_diameter": 8,
                        "edge_offset": 10,
                    },
                    "material": "unspecified",
                    "missing_parameters": [],
                    "clarification_questions": [],
                },
                "latency_ms": 5.0,
            }

    stub = _VisionStub()
    res = VisionService(provider=stub).interpret_image(sketch_path)
    assert stub.received_images == 1
    assert res.image_metadata["dimensions_extracted_from_pixels"] is False
    assert res.specification is not None
    assert res.specification.status == "needs_clarification"
    assert "thickness" in res.specification.missing_parameters


def test_I_and_J_unsupported_vision_provider_and_original_preservation(tmp_path: Path) -> None:
    sketch_path = _create_rectangular_plate_png(tmp_path / "annotated.png")
    out_dir = tmp_path / "artifacts"

    prep = preprocess_sketch(sketch_path, output_dir=out_dir, save_outputs=True)
    assert prep.original_bgr.shape[:2] == (260, 400)
    assert Path(prep.saved_artifacts["original"]).exists()
    assert Path(prep.saved_artifacts["edges"]).exists()

    res = VisionService(provider=MockAIProvider()).interpret_image(sketch_path, additional_prompt="100 x 60 mm plate")
    assert res.status == "unsupported"
    assert res.supports_vision is False
    assert res.image_metadata["dimensions_extracted_from_pixels"] is False
    assert res.feature_observations["possible_model_type"] == "rectangular_plate"


class _SequentialVisionStub:
    def __init__(self, responses: list[str]) -> None:
        self.provider_name = "stub-vision"
        self.supports_vision = True
        self.is_configured = True
        self.model_name = "stub-vision-model"
        self._responses = list(responses)
        self.calls: list[dict[str, object]] = []

    def generate_structured_json(
        self,
        prompt: str,
        system_instruction: str,
        response_schema: object | None = None,
        images: list[bytes] | None = None,
    ) -> dict[str, object]:
        import json

        idx = min(len(self.calls), len(self._responses) - 1)
        self.calls.append(
            {
                "prompt": prompt,
                "system_instruction": system_instruction,
                "response_schema": response_schema,
                "images": images,
            }
        )
        raw = self._responses[idx]
        try:
            parsed = json.loads(raw)
        except Exception:
            parsed = None
        return {
            "provider": self.provider_name,
            "model": self.model_name,
            "is_mock": True,
            "raw_text": raw,
            "parsed_json": parsed if isinstance(parsed, dict) else None,
            "latency_ms": 1.0,
        }


@pytest.mark.parametrize("alias", ["complete", "completed", "success"])
def test_vision_normalizes_status_aliases_accurately(tmp_path: Path, alias: str) -> None:
    import json

    sketch = _create_rectangular_plate_png(tmp_path / f"plate_{alias}.png")
    valid_provider = _SequentialVisionStub(
        [
            json.dumps(
                {
                    "schema_version": "1.0",
                    "status": alias,
                    "model_type": "rectangular_plate",
                    "units": "mm",
                    "parameters": {"length": 100, "width": 60, "thickness": 5},
                    "missing_parameters": [],
                    "assumptions": [],
                    "clarifying_questions": [],
                }
            )
        ]
    )
    res_valid = VisionService(provider=valid_provider).interpret_image(sketch)
    assert res_valid.status == "ready"
    assert res_valid.specification is not None
    assert res_valid.specification.status == "ready"
    assert len(valid_provider.calls) == 1

    incomplete_provider = _SequentialVisionStub(
        [
            json.dumps(
                {
                    "schema_version": "1.0",
                    "status": alias,
                    "model_type": "rectangular_plate",
                    "units": "mm",
                    "parameters": {"length": 100, "width": 60},
                    "missing_parameters": [],
                }
            )
        ]
    )
    res_incomplete = VisionService(provider=incomplete_provider).interpret_image(sketch)
    assert res_incomplete.status == "needs_clarification"
    assert res_incomplete.specification is not None
    assert res_incomplete.specification.status == "needs_clarification"
    assert "thickness" in res_incomplete.specification.missing_parameters

    invalid_provider = _SequentialVisionStub(
        [
            json.dumps(
                {
                    "schema_version": "1.0",
                    "status": alias,
                    "model_type": "rectangular_plate",
                    "units": "mm",
                    "parameters": {"length": -10, "width": 60, "thickness": 5},
                    "missing_parameters": [],
                }
            )
        ]
    )
    res_invalid = VisionService(provider=invalid_provider).interpret_image(sketch)
    assert res_invalid.status == "invalid"
    assert res_invalid.specification is not None
    assert res_invalid.specification.status == "invalid"


@pytest.mark.parametrize("bad_model", ["null", None, "unknown"])
def test_vision_unresolved_model_type_triggers_bounded_repair_and_controlled_unsupported(
    tmp_path: Path, bad_model: object
) -> None:
    import json

    sketch = _create_rectangular_plate_png(tmp_path / "ambiguous.png")
    unresolved_payload = json.dumps(
        {
            "schema_version": "1.0",
            "status": "complete",
            "model_type": bad_model,
            "units": "null",
            "parameters": {},
            "missing_parameters": [],
        }
    )

    repaired_provider = _SequentialVisionStub(
        [
            unresolved_payload,
            json.dumps(
                {
                    "schema_version": "1.0",
                    "status": "ready",
                    "model_type": "rectangular_plate",
                    "units": "mm",
                    "parameters": {"length": 100, "width": 60, "thickness": 5},
                    "missing_parameters": [],
                }
            ),
        ]
    )
    repaired_res = VisionService(provider=repaired_provider, max_repair_attempts=2).interpret_image(sketch)
    assert len(repaired_provider.calls) == 2
    assert repaired_res.status == "ready"
    assert repaired_res.specification is not None
    assert repaired_res.specification.model_type == "rectangular_plate"

    exhausted_provider = _SequentialVisionStub([unresolved_payload])
    exhausted_res = VisionService(provider=exhausted_provider, max_repair_attempts=2).interpret_image(sketch)
    assert len(exhausted_provider.calls) == 3
    assert exhausted_res.status == "unsupported"
    assert exhausted_res.specification is not None
    assert exhausted_res.specification.status == "unsupported"
    assert exhausted_res.specification.model_type == "unsupported"
    assert exhausted_res.specification.clarification_questions


def test_vision_rescues_markdown_envelope_and_dimensions_key(tmp_path: Path) -> None:
    sketch = _create_rectangular_plate_png(tmp_path / "wrapped.png")
    raw = """Here is the CAD JSON:
```json
{
  "design_specification": {
    "schema_version": "1.0",
    "status": "complete",
    "model_type": "rectangular_plate",
    "units": "mm",
    "dimensions": {
      "length": "100",
      "width": "60",
      "thickness": "5"
    }
  }
}
```"""
    provider = _SequentialVisionStub([raw])
    res = VisionService(provider=provider).interpret_image(sketch)
    assert res.status == "ready"
    assert res.specification is not None
    assert res.specification.model_type == "rectangular_plate"
    assert res.specification.parameters.length == 100.0
    assert res.specification.parameters.width == 60.0
    assert res.specification.parameters.thickness == 5.0


def test_vision_malformed_json_bounded_repair_and_clean_error(tmp_path: Path) -> None:
    sketch = _create_rectangular_plate_png(tmp_path / "broken.png")
    broken_provider = _SequentialVisionStub(["not valid json at all"])
    with pytest.raises(ValueError) as exc_info:
        VisionService(provider=broken_provider, max_repair_attempts=2).interpret_image(sketch)

    assert len(broken_provider.calls) == 3
    msg = str(exc_info.value)
    assert "validation errors for DesignSpecification" not in msg
    assert "could not be validated" in msg


def test_sanitize_preserves_arbitrary_unknown_status_for_strict_validation() -> None:
    from app.ai.json_parser import sanitize_specification_payload

    sanitized = sanitize_specification_payload(
        {
            "schema_version": "1.0",
            "status": "unknown_status_value",
            "model_type": "box",
            "parameters": {"length": 10, "width": 10, "thickness": 10},
        }
    )
    assert sanitized["status"] == "unknown_status_value"


def test_day3_low_contrast_clahe_and_tilted_deskew_preserve_original(tmp_path: Path) -> None:
    # 1. Low-contrast washed-out sketch (pixel std < 35)
    low = Image.new("RGB", (400, 260), color=(145, 145, 145))
    draw = ImageDraw.Draw(low)
    draw.rectangle([50, 40, 350, 220], outline=(90, 90, 90), width=4)
    low_path = tmp_path / "low_contrast.png"
    low.save(low_path, format="PNG")
    low_res = preprocess_sketch(low_path)
    assert low_res.contrast_enhanced is True
    assert low_res.contour_count > 0
    # Original BGR remains unmodified washed-out values (~140 mean)
    assert float(low_res.original_bgr.mean()) > 130.0

    # 2. Tilted rectangle (~6 deg)
    base = Image.new("RGB", (440, 320), color=(255, 255, 255))
    draw_tilt = ImageDraw.Draw(base)
    draw_tilt.rectangle([80, 70, 360, 250], outline=(0, 0, 0), width=5)
    tilted = base.rotate(6.0, fillcolor=(255, 255, 255))
    tilt_path = tmp_path / "tilted.png"
    tilted.save(tilt_path, format="PNG")
    tilt_res = preprocess_sketch(tilt_path)
    assert abs(tilt_res.deskew_angle_deg) >= 0.5
    assert tilt_res.contour_count > 0


def test_day3_synthetic_l_bracket_and_conflicting_fixtures() -> None:
    sketches_dir = Path(__file__).resolve().parents[3] / "test-data" / "sketches"
    l_bracket = sketches_dir / "synthetic_l_bracket_80x50x60x5.png"
    conflicting = sketches_dir / "synthetic_conflicting_dims_sketch.png"

    assert l_bracket.exists(), f"Missing fixture: {l_bracket}"
    assert conflicting.exists(), f"Missing fixture: {conflicting}"

    res_e = preprocess_sketch(l_bracket)
    assert res_e.contour_count > 0
    assert res_e.feature_observations.dimensions_extracted_from_pixels is False

    res_h = preprocess_sketch(conflicting)
    assert res_h.contour_count > 0
    assert res_h.feature_observations.dimensions_extracted_from_pixels is False


