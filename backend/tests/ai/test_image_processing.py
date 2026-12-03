"""Deterministic tests for OpenCV / Pillow sketch preprocessing and VisionService."""

from pathlib import Path
from PIL import Image
import pytest

from app.ai.image_processing import ImageValidationError, preprocess_sketch
from app.ai.provider_factory import MockAIProvider
from app.ai.vision_service import VisionService


def _create_sample_png(path: Path) -> Path:
    img = Image.new("RGB", (320, 200), color=(255, 255, 255))
    # Draw a dark rectangle border to produce real edges and contours.
    for x in range(40, 280):
        img.putpixel((x, 40), (0, 0, 0))
        img.putpixel((x, 160), (0, 0, 0))
    for y in range(40, 161):
        img.putpixel((40, y), (0, 0, 0))
        img.putpixel((280, y), (0, 0, 0))
    img.save(path, format="PNG")
    return path


def test_preprocess_sketch_produces_grayscale_threshold_and_edges(tmp_path: Path) -> None:
    sketch_path = _create_sample_png(tmp_path / "plate.png")
    out_dir = tmp_path / "processed"

    result = preprocess_sketch(sketch_path, output_dir=out_dir, save_outputs=True)

    assert result.original_width == 320
    assert result.original_height == 200
    assert result.grayscale.ndim == 2
    assert result.edges.shape == result.grayscale.shape
    assert result.contour_count > 0
    assert result.dimensions_extracted_from_pixels is False
    assert Path(result.saved_artifacts["edges"]).exists()
    assert sketch_path.exists()


def test_preprocess_rejects_missing_and_invalid_images(tmp_path: Path) -> None:
    with pytest.raises(ImageValidationError, match="not found"):
        preprocess_sketch(tmp_path / "does_not_exist.png")

    empty_file = tmp_path / "empty.png"
    empty_file.write_bytes(b"")
    with pytest.raises(ImageValidationError, match="empty"):
        preprocess_sketch(empty_file)

    bad_ext = tmp_path / "notes.txt"
    bad_ext.write_text("not an image", encoding="utf-8")
    with pytest.raises(ImageValidationError, match="Unsupported image format"):
        preprocess_sketch(bad_ext)

    corrupt = tmp_path / "corrupt.jpg"
    corrupt.write_bytes(b"not-a-valid-jpeg-stream")
    with pytest.raises(ImageValidationError, match="Corrupted"):
        preprocess_sketch(corrupt)


def test_vision_service_reports_unsupported_for_non_vision_provider(tmp_path: Path) -> None:
    sketch_path = _create_sample_png(tmp_path / "plate.png")
    service = VisionService(provider=MockAIProvider())
    result = service.interpret_image(sketch_path, additional_prompt="100 x 60 mm plate")
    assert result.status == "unsupported"
    assert result.supports_vision is False
    assert result.image_metadata["dimensions_extracted_from_pixels"] is False
