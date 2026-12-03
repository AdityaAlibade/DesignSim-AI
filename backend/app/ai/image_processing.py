"""OpenCV, NumPy, and Pillow image preprocessing utilities for engineering sketches."""

from dataclasses import dataclass, field
from pathlib import Path
import tempfile
import cv2
import numpy as np
from PIL import Image, UnidentifiedImageError

SUPPORTED_IMAGE_EXTENSIONS = {".png", ".jpg", ".jpeg"}
MAX_IMAGE_BYTES = 20 * 1024 * 1024  # 20 MB


class ImageValidationError(ValueError):
    """Raised when an input sketch image is missing, unsupported, empty, or corrupted."""


@dataclass
class PreprocessedSketchResult:
    """Container holding preprocessed OpenCV arrays and metadata."""

    source_name: str
    original_width: int
    original_height: int
    processed_width: int
    processed_height: int
    image_format: str
    grayscale: np.ndarray
    blurred: np.ndarray
    thresholded: np.ndarray
    edges: np.ndarray
    contour_count: int
    saved_artifacts: dict[str, str] = field(default_factory=dict)
    dimensions_extracted_from_pixels: bool = False


def load_sketch_metadata(image_path: str | Path) -> dict[str, int | str]:
    """Read basic image dimensions and format without modifying the input file."""
    path = Path(image_path)
    if not path.exists() or not path.is_file():
        raise ImageValidationError(f"Sketch file does not exist: {path}")
    with Image.open(path) as img:
        width, height = img.size
        return {
            "filename": path.name,
            "format": img.format or "UNKNOWN",
            "width": width,
            "height": height,
        }


def validate_and_load_image(image_source: str | Path | bytes) -> tuple[np.ndarray, dict[str, int | str]]:
    """Validate format, file size, and readability, returning a BGR OpenCV ndarray and metadata."""
    if isinstance(image_source, (str, Path)):
        path = Path(image_source)
        if not path.exists() or not path.is_file():
            raise ImageValidationError(f"Image file not found: {path}")
        if path.suffix.lower() not in SUPPORTED_IMAGE_EXTENSIONS:
            raise ImageValidationError(
                f"Unsupported image format '{path.suffix}'. Allowed: PNG, JPG, JPEG."
            )
        size = path.stat().st_size
        if size == 0:
            raise ImageValidationError("Image file is empty.")
        if size > MAX_IMAGE_BYTES:
            raise ImageValidationError(f"Image exceeds maximum size of {MAX_IMAGE_BYTES} bytes.")
        raw_bytes = path.read_bytes()
        source_name = path.name
    elif isinstance(image_source, (bytes, bytearray)):
        raw_bytes = bytes(image_source)
        if not raw_bytes:
            raise ImageValidationError("Image byte payload is empty.")
        if len(raw_bytes) > MAX_IMAGE_BYTES:
            raise ImageValidationError(f"Image exceeds maximum size of {MAX_IMAGE_BYTES} bytes.")
        source_name = "in_memory_sketch"
    else:
        raise ImageValidationError("Image input must be a file path or bytes.")

    try:
        from io import BytesIO

        with Image.open(BytesIO(raw_bytes)) as pil_img:
            pil_img.verify()
        with Image.open(BytesIO(raw_bytes)) as pil_img:
            img_format = (pil_img.format or "").upper()
            if img_format not in {"PNG", "JPEG", "JPG"}:
                raise ImageValidationError(f"Unsupported decoded image format '{img_format}'.")
            rgb = pil_img.convert("RGB")
            orig_w, orig_h = rgb.size
            bgr = cv2.cvtColor(np.array(rgb), cv2.COLOR_RGB2BGR)
    except ImageValidationError:
        raise
    except (UnidentifiedImageError, OSError, ValueError) as exc:
        raise ImageValidationError(f"Corrupted or unreadable image data: {exc}") from exc

    return bgr, {
        "filename": source_name,
        "format": img_format,
        "width": orig_w,
        "height": orig_h,
    }


def resize_preserving_aspect(image: np.ndarray, max_dimension: int = 1024) -> np.ndarray:
    """Resize an image so its longest side is at most max_dimension while keeping aspect ratio."""
    h, w = image.shape[:2]
    longest = max(h, w)
    if longest <= max_dimension:
        return image.copy()
    scale = max_dimension / float(longest)
    new_w = max(1, int(round(w * scale)))
    new_h = max(1, int(round(h * scale)))
    return cv2.resize(image, (new_w, new_h), interpolation=cv2.INTER_AREA)


def to_grayscale(image: np.ndarray) -> np.ndarray:
    """Convert BGR image to single-channel grayscale."""
    if image.ndim == 2:
        return image.copy()
    return cv2.cvtColor(image, cv2.COLOR_BGR2GRAY)


def reduce_noise(gray_image: np.ndarray, kernel_size: int = 5) -> np.ndarray:
    """Apply Gaussian blur to suppress scan/photo noise prior to thresholding or Canny."""
    return cv2.GaussianBlur(gray_image, (kernel_size, kernel_size), 0)


def apply_threshold(blurred_gray: np.ndarray) -> np.ndarray:
    """Apply Otsu binary thresholding suitable for high-contrast line sketches."""
    _, binary = cv2.threshold(blurred_gray, 0, 255, cv2.THRESH_BINARY + cv2.THRESH_OTSU)
    return binary


def detect_edges(blurred_gray: np.ndarray, low_threshold: int = 50, high_threshold: int = 150) -> np.ndarray:
    """Run Canny edge detection on a denoised grayscale image."""
    return cv2.Canny(blurred_gray, low_threshold, high_threshold)


def detect_contours(edge_image: np.ndarray) -> list[np.ndarray]:
    """Find external contours from an edge map (for visual inspection only, not metrology)."""
    contours, _ = cv2.findContours(edge_image, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
    return list(contours)


def preprocess_sketch(
    image_source: str | Path | bytes,
    output_dir: str | Path | None = None,
    max_dimension: int = 1024,
    save_outputs: bool = False,
) -> PreprocessedSketchResult:
    """Run the full Day 1 non-destructive sketch preprocessing pipeline."""
    bgr, meta = validate_and_load_image(image_source)
    resized = resize_preserving_aspect(bgr, max_dimension=max_dimension)
    gray = to_grayscale(resized)
    blurred = reduce_noise(gray)
    thresholded = apply_threshold(blurred)
    edges = detect_edges(blurred)
    contours = detect_contours(edges)

    saved_artifacts: dict[str, str] = {}
    if save_outputs:
        target_dir = Path(output_dir) if output_dir is not None else Path(tempfile.mkdtemp(prefix="designsim_sketch_"))
        target_dir.mkdir(parents=True, exist_ok=True)
        gray_path = target_dir / "grayscale.png"
        edges_path = target_dir / "edges.png"
        thresh_path = target_dir / "threshold.png"
        cv2.imwrite(str(gray_path), gray)
        cv2.imwrite(str(edges_path), edges)
        cv2.imwrite(str(thresh_path), thresholded)
        saved_artifacts = {
            "grayscale": str(gray_path),
            "edges": str(edges_path),
            "threshold": str(thresh_path),
        }

    proc_h, proc_w = gray.shape[:2]
    return PreprocessedSketchResult(
        source_name=str(meta["filename"]),
        original_width=int(meta["width"]),
        original_height=int(meta["height"]),
        processed_width=proc_w,
        processed_height=proc_h,
        image_format=str(meta["format"]),
        grayscale=gray,
        blurred=blurred,
        thresholded=thresholded,
        edges=edges,
        contour_count=len(contours),
        saved_artifacts=saved_artifacts,
        dimensions_extracted_from_pixels=False,
    )
