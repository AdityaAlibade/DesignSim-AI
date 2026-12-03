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
