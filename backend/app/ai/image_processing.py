"""OpenCV, NumPy, and Pillow sketch preprocessing and explainable geometric feature detection."""

from dataclasses import dataclass, field
from io import BytesIO
import math
from pathlib import Path
import tempfile
from typing import Any

import cv2
import numpy as np
from PIL import Image, ImageOps, UnidentifiedImageError

SUPPORTED_IMAGE_EXTENSIONS = {".png", ".jpg", ".jpeg"}
MAX_IMAGE_BYTES = 20 * 1024 * 1024  # 20 MB
MAX_IMAGE_PIXELS = 25_000_000


class ImageValidationError(ValueError):
    """Raised when an input sketch image is missing, unsupported, empty, or corrupted."""


@dataclass
class ImageQualityReport:
    """Deterministic OpenCV image quality indicators and actionable recovery guidance."""

    is_acceptable: bool = True
    issues: list[str] = field(default_factory=list)
    warnings: list[str] = field(default_factory=list)
    recovery_instructions: list[str] = field(default_factory=list)
    laplacian_variance: float = 0.0
    luminance_std: float = 0.0
    edge_density_pct: float = 0.0
    min_side_px: int = 0


@dataclass
class SketchFeatureObservations:
    """Non-metric visual hints extracted from OpenCV geometry contours (pixels only)."""

    detected_shapes: list[dict[str, Any]] = field(default_factory=list)
    detected_circles: list[dict[str, Any]] = field(default_factory=list)
    dominant_orientations: list[str] = field(default_factory=list)
    possible_model_type: str | None = None
    dimensions_extracted_from_pixels: bool = False
    notes: list[str] = field(default_factory=list)


@dataclass
class PreprocessedSketchResult:
    """Container preserving original BGR image alongside cleaned, threshold, and edge arrays."""

    source_name: str
    original_width: int
    original_height: int
    processed_width: int
    processed_height: int
    image_format: str
    original_bgr: np.ndarray
    grayscale: np.ndarray
    blurred: np.ndarray
    thresholded: np.ndarray
    adaptive_threshold: np.ndarray
    edges: np.ndarray
    contour_count: int
    feature_observations: SketchFeatureObservations = field(default_factory=SketchFeatureObservations)
    saved_artifacts: dict[str, str] = field(default_factory=dict)
    dimensions_extracted_from_pixels: bool = False
    contrast_enhanced: bool = False
    deskew_angle_deg: float = 0.0
    quality_report: ImageQualityReport = field(default_factory=ImageQualityReport)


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
    """Validate format, file size, pixel limits, EXIF orientation, and readability."""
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
        with Image.open(BytesIO(raw_bytes)) as pil_img:
            pil_img.verify()
        with Image.open(BytesIO(raw_bytes)) as pil_img:
            img_format = (pil_img.format or "").upper()
            if img_format not in {"PNG", "JPEG", "JPG"}:
                raise ImageValidationError(f"Unsupported decoded image format '{img_format}'.")
            w, h = pil_img.size
            if w <= 0 or h <= 0 or (w * h) > MAX_IMAGE_PIXELS:
                raise ImageValidationError(
                    f"Image dimensions ({w}x{h}) exceed safe processing limit of {MAX_IMAGE_PIXELS} pixels."
                )
            transposed = ImageOps.exif_transpose(pil_img)
            rgb = transposed.convert("RGB")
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
    if image.ndim == 2:
        return image.copy()
    return cv2.cvtColor(image, cv2.COLOR_BGR2GRAY)


def enhance_contrast_if_needed(
    grayscale: np.ndarray,
    *,
    std_threshold: float = 35.0,
) -> tuple[np.ndarray, bool]:
    """Apply mild CLAHE contrast normalization only for washed-out low-contrast sketches."""
    if float(np.std(grayscale)) >= std_threshold:
        return grayscale, False
    clahe = cv2.createCLAHE(clipLimit=2.0, tileGridSize=(8, 8))
    return clahe.apply(grayscale), True


def deskew_if_tilted(
    grayscale: np.ndarray,
    *,
    min_angle_deg: float = 0.5,
    max_angle_deg: float = 12.0,
) -> tuple[np.ndarray, float]:
    """Conservatively deskew mildly tilted line-art sketches without distorting orthogonal views."""
    inverted = cv2.bitwise_not(grayscale)
    _, mask = cv2.threshold(inverted, 0, 255, cv2.THRESH_BINARY | cv2.THRESH_OTSU)
    coords = np.column_stack(np.where(mask > 0))
    if len(coords) < 25:
        return grayscale, 0.0

    rect = cv2.minAreaRect(coords[:, ::-1].astype(np.float32))
    angle = float(rect[-1])
    if angle < -45.0:
        angle = 90.0 + angle
    elif angle > 45.0:
        angle = angle - 90.0

    if abs(angle) < min_angle_deg or abs(angle) > max_angle_deg:
        return grayscale, 0.0

    height, width = grayscale.shape[:2]
    center = (width / 2.0, height / 2.0)
    matrix = cv2.getRotationMatrix2D(center, angle, 1.0)
    rotated = cv2.warpAffine(
        grayscale,
        matrix,
        (width, height),
        flags=cv2.INTER_CUBIC,
        borderMode=cv2.BORDER_REPLICATE,
    )
    return rotated, round(angle, 2)


def reduce_noise(gray_image: np.ndarray, kernel_size: int = 5) -> np.ndarray:
    return cv2.GaussianBlur(gray_image, (kernel_size, kernel_size), 0)


def apply_threshold(blurred_gray: np.ndarray) -> np.ndarray:
    _, binary = cv2.threshold(blurred_gray, 0, 255, cv2.THRESH_BINARY + cv2.THRESH_OTSU)
    return binary


def apply_adaptive_threshold(blurred_gray: np.ndarray) -> np.ndarray:
    return cv2.adaptiveThreshold(
        blurred_gray,
        255,
        cv2.ADAPTIVE_THRESH_GAUSSIAN_C,
        cv2.THRESH_BINARY_INV,
        11,
        2,
    )


def detect_edges(blurred_gray: np.ndarray, low_threshold: int = 50, high_threshold: int = 150) -> np.ndarray:
    return cv2.Canny(blurred_gray, low_threshold, high_threshold)


def assess_image_quality(
    bgr: np.ndarray,
    gray: np.ndarray,
    edges: np.ndarray,
    *,
    contrast_enhanced: bool = False,
    deskew_angle_deg: float = 0.0,
) -> ImageQualityReport:
    """Assess sketch readability deterministically without fabricating confidence scores."""
    h, w = bgr.shape[:2]
    min_side = min(h, w)
    luminance_std = float(np.std(gray))
    lap_var = float(cv2.Laplacian(gray, cv2.CV_64F).var())
    edge_density_pct = 100.0 * float(np.mean(edges > 0)) if edges.size > 0 else 0.0

    issues: list[str] = []
    warnings: list[str] = []
    recovery: list[str] = []

    if min_side < 32:
        issues.append("very_low_resolution")
        recovery.append("Upload a higher-resolution sketch image (at least 120x120 px) with legible dimensions.")

    if luminance_std < 1.5 and edge_density_pct < 0.02:
        issues.append("blank_or_uniform_image")
        recovery.append("Uploaded image appears blank or lacks visible engineering geometry lines; upload a clear dimensioned sketch.")

    if not issues and min_side < 120:
        warnings.append(f"Low sketch resolution ({w}x{h}); small dimension numerals may be misread.")
        recovery.append("Upload a clearer high-resolution sketch if dimension numbers are misread.")

    if not issues and lap_var < 25.0 and edge_density_pct < 0.5:
        warnings.append("Sketch appears blurry or out of focus; verify extracted dimensions carefully.")
        recovery.append("Retake or upload a sharper image with legible labels.")

    if contrast_enhanced:
        warnings.append("Low initial contrast detected; applied mild CLAHE normalization.")

    if abs(deskew_angle_deg) >= 0.5:
        warnings.append(f"Detected slight sketch tilt ({deskew_angle_deg:+.2f} deg); retake from directly above for best accuracy.")

    dark_ratio = float(np.mean(gray < 40)) if gray.size > 0 else 0.0
    if not issues and dark_ratio > 0.65:
        warnings.append("Heavy dark regions/shadows detected across sketch; ensure even lighting.")

    return ImageQualityReport(
        is_acceptable=len(issues) == 0,
        issues=issues,
        warnings=warnings,
        recovery_instructions=recovery,
        laplacian_variance=round(lap_var, 2),
        luminance_std=round(luminance_std, 2),
        edge_density_pct=round(edge_density_pct, 3),
        min_side_px=min_side,
    )


def detect_contours(edge_image: np.ndarray) -> list[np.ndarray]:
    contours, _ = cv2.findContours(edge_image, cv2.RETR_LIST, cv2.CHAIN_APPROX_SIMPLE)
    return list(contours)


def detect_sketch_features(
    blurred_gray: np.ndarray,
    edge_image: np.ndarray,
) -> SketchFeatureObservations:
    """
    Detect rectangles, L-shapes, circles, and dominant edge orientations from preprocessed arrays.
    All coordinates/radii are strictly pixel units and never converted to physical millimetres.
    """
    h, w = blurred_gray.shape[:2]
    image_area = float(max(1, h * w))
    min_shape_area = max(100.0, image_area * 0.02)

    contours, _ = cv2.findContours(edge_image, cv2.RETR_TREE, cv2.CHAIN_APPROX_SIMPLE)

    detected_shapes: list[dict[str, Any]] = []
    seen_boxes: list[tuple[int, int, int, int]] = []

    for cnt in contours:
        area = cv2.contourArea(cnt)
        if area < min_shape_area:
            continue
        peri = cv2.arcLength(cnt, True)
        if peri <= 0:
            continue
        approx = cv2.approxPolyDP(cnt, 0.02 * peri, True)
        x, y, bw, bh = cv2.boundingRect(approx)

        # Deduplicate overlapping inner/outer edge rectangles
        duplicate = False
        for sx, sy, sw, sh in seen_boxes:
            if abs(sx - x) <= 6 and abs(sy - y) <= 6 and abs(sw - bw) <= 12 and abs(sh - bh) <= 12:
                duplicate = True
                break
        if duplicate:
            continue

        if len(approx) == 4:
            seen_boxes.append((x, y, bw, bh))
            detected_shapes.append({"type": "rectangle", "bounding_box": [int(x), int(y), int(bw), int(bh)]})
        elif len(approx) == 6:
            seen_boxes.append((x, y, bw, bh))
            detected_shapes.append({"type": "l_shape", "bounding_box": [int(x), int(y), int(bw), int(bh)]})

    # Circular feature detection: closed circular contours + edge-verified HoughCircles (excludes tiny text loops)
    detected_circles: list[dict[str, Any]] = []
    for cnt in contours:
        area = cv2.contourArea(cnt)
        if area < 120 or area > image_area * 0.45:
            continue
        peri = cv2.arcLength(cnt, True)
        if peri <= 0:
            continue
        circularity = (4.0 * math.pi * area) / (peri * peri)
        if circularity >= 0.80:
            (cx, cy), rad = cv2.minEnclosingCircle(cnt)
            cx_i, cy_i, rad_i = int(round(cx)), int(round(cy)), int(round(rad))
            if rad_i >= 9 and not any(
                math.hypot(c["center"][0] - cx_i, c["center"][1] - cy_i) < max(12, rad_i)
                for c in detected_circles
            ):
                detected_circles.append({"center": [cx_i, cy_i], "radius_pixels": rad_i})

    min_dist = max(16, min(h, w) // 12)
    max_radius = max(14, min(h, w) // 3)
    hough = cv2.HoughCircles(
        blurred_gray,
        cv2.HOUGH_GRADIENT,
        dp=1.2,
        minDist=min_dist,
        param1=100,
        param2=42,
        minRadius=9,
        maxRadius=max_radius,
    )
    if hough is not None:
        dilated_edges = cv2.dilate(edge_image, np.ones((5, 5), np.uint8))
        angles = np.linspace(0.0, 2.0 * math.pi, 36, endpoint=False)
        for circle in np.round(hough[0, :]).astype(int):
            cx, cy, rad = int(circle[0]), int(circle[1]), int(circle[2])
            if 0 <= cx < w and 0 <= cy < h and rad >= 9:
                xs = np.clip(np.round(cx + rad * np.cos(angles)).astype(int), 0, w - 1)
                ys = np.clip(np.round(cy + rad * np.sin(angles)).astype(int), 0, h - 1)
                edge_support = float(np.mean(dilated_edges[ys, xs] > 0))
                if edge_support >= 0.80 and not any(
                    math.hypot(c["center"][0] - cx, c["center"][1] - cy) < max(12, rad)
                    for c in detected_circles
                ):
                    detected_circles.append({"center": [cx, cy], "radius_pixels": rad})

    # Dominant line orientations via Sobel gradients
    orientations: list[str] = []
    if np.count_nonzero(edge_image) > 0:
        gx = cv2.Sobel(blurred_gray, cv2.CV_64F, 1, 0, ksize=3)
        gy = cv2.Sobel(blurred_gray, cv2.CV_64F, 0, 1, ksize=3)
        vertical_strength = float(np.mean(np.abs(gx)[edge_image > 0]))
        horizontal_strength = float(np.mean(np.abs(gy)[edge_image > 0]))
        if horizontal_strength > 5.0:
            orientations.append("horizontal")
        if vertical_strength > 5.0:
            orientations.append("vertical")

    shape_types = [s["type"] for s in detected_shapes]
    possible_model: str | None = None
    if "l_shape" in shape_types:
        possible_model = "l_bracket"
    elif "rectangle" in shape_types and len(detected_circles) >= 2:
        possible_model = "mounting_plate"
    elif "rectangle" in shape_types:
        possible_model = "rectangular_plate"
    elif len(detected_circles) >= 1:
        possible_model = "cylinder"

    notes = [
        "All bounding_box and radius_pixels values are image-space pixels only, NOT physical millimetres.",
        "Visual contour observations are preliminary hints and require explicit text/dimension confirmation.",
    ]

    return SketchFeatureObservations(
        detected_shapes=detected_shapes,
        detected_circles=detected_circles,
        dominant_orientations=orientations,
        possible_model_type=possible_model,
        dimensions_extracted_from_pixels=False,
        notes=notes,
    )


def preprocess_sketch(
    image_source: str | Path | bytes,
    output_dir: str | Path | None = None,
    max_dimension: int = 1024,
    save_outputs: bool = False,
) -> PreprocessedSketchResult:
    """Run the non-destructive Day 2 sketch preprocessing and feature detection pipeline."""
    bgr, meta = validate_and_load_image(image_source)
    resized = resize_preserving_aspect(bgr, max_dimension=max_dimension)
    gray = to_grayscale(resized)
    contrast_gray, contrast_enhanced = enhance_contrast_if_needed(gray)
    aligned_gray, deskew_angle_deg = deskew_if_tilted(contrast_gray)
    blurred = reduce_noise(aligned_gray)
    thresholded = apply_threshold(blurred)
    adaptive = apply_adaptive_threshold(blurred)
    edges = detect_edges(blurred)
    contours = detect_contours(edges)
    features = detect_sketch_features(blurred, edges)
    quality_report = assess_image_quality(
        bgr,
        aligned_gray,
        edges,
        contrast_enhanced=contrast_enhanced,
        deskew_angle_deg=deskew_angle_deg,
    )

    saved_artifacts: dict[str, str] = {}
    if save_outputs:
        target_dir = Path(output_dir) if output_dir is not None else Path(tempfile.mkdtemp(prefix="designsim_sketch_"))
        target_dir.mkdir(parents=True, exist_ok=True)
        orig_path = target_dir / "original_preserved.png"
        gray_path = target_dir / "grayscale.png"
        edges_path = target_dir / "edges.png"
        thresh_path = target_dir / "threshold.png"
        cv2.imwrite(str(orig_path), bgr)
        cv2.imwrite(str(gray_path), aligned_gray)
        cv2.imwrite(str(edges_path), edges)
        cv2.imwrite(str(thresh_path), thresholded)
        saved_artifacts = {
            "original": str(orig_path),
            "grayscale": str(gray_path),
            "edges": str(edges_path),
            "threshold": str(thresh_path),
        }

    proc_h, proc_w = aligned_gray.shape[:2]
    return PreprocessedSketchResult(
        source_name=str(meta["filename"]),
        original_width=int(meta["width"]),
        original_height=int(meta["height"]),
        processed_width=proc_w,
        processed_height=proc_h,
        image_format=str(meta["format"]),
        original_bgr=bgr,
        grayscale=aligned_gray,
        blurred=blurred,
        thresholded=thresholded,
        adaptive_threshold=adaptive,
        edges=edges,
        contour_count=len(contours),
        feature_observations=features,
        saved_artifacts=saved_artifacts,
        dimensions_extracted_from_pixels=False,
        contrast_enhanced=contrast_enhanced,
        deskew_angle_deg=deskew_angle_deg,
        quality_report=quality_report,
    )
