"""Multimodal sketch-to-JSON interpretation service (scheduled for Day 3)."""

from app.schemas.design import DesignSpecification


class VisionService:
    """Day 1 placeholder for Gemini Vision sketch interpretation."""

    def interpret_sketch(self, image_bytes: bytes, mime_type: str = "image/png") -> DesignSpecification:
        """Convert an engineering sketch image into a DesignSpecification."""
        raise NotImplementedError(
            "Sketch interpretation will be implemented in Day 3 (POST /generate/image)."
        )

