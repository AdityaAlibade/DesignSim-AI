"""OpenCV / NumPy / Pillow preprocessing utilities for engineering sketches (Day 3)."""

from pathlib import Path
from PIL import Image


def load_sketch_metadata(image_path: str | Path) -> dict[str, int | str]:
    """Read basic image dimensions and format without modifying the input file."""
    path = Path(image_path)
    with Image.open(path) as img:
        width, height = img.size
        return {
            "filename": path.name,
            "format": img.format or "UNKNOWN",
            "width": width,
            "height": height,
        }

