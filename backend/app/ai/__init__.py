"""AI and computer vision services for DesignSim AI."""

from app.ai.clarification import (
    ClarificationService,
    ModificationService,
    apply_missing_dimension_checks,
    detect_invalid_parameters,
    detect_missing_parameters,
    detect_semantic_conflicts,
)
from app.ai.gemini_service import GeminiConfigurationError, GeminiProviderError, GeminiService
from app.ai.image_processing import (
    ImageValidationError,
    PreprocessedSketchResult,
    SketchFeatureObservations,
    detect_sketch_features,
    preprocess_sketch,
)
from app.ai.json_parser import (
    JsonParseError,
    extract_first_json_object,
    parse_raw_json_object,
    sanitize_specification_payload,
)
from app.ai.material_normalizer import normalize_material
from app.ai.ollama_service import OllamaConfigurationError, OllamaProviderError, OllamaService
from app.ai.provider_factory import MockAIProvider, get_ai_provider
from app.ai.text_interpreter import InterpretationResult, TextInterpreter
from app.ai.unit_normalizer import normalize_units_to_mm
from app.ai.vision_service import VisionInterpretationResult, VisionService

__all__ = [
    "ClarificationService",
    "GeminiConfigurationError",
    "GeminiProviderError",
    "GeminiService",
    "ImageValidationError",
    "InterpretationResult",
    "JsonParseError",
    "MockAIProvider",
    "ModificationService",
    "OllamaConfigurationError",
    "OllamaProviderError",
    "OllamaService",
    "PreprocessedSketchResult",
    "SketchFeatureObservations",
    "TextInterpreter",
    "VisionInterpretationResult",
    "VisionService",
    "apply_missing_dimension_checks",
    "detect_invalid_parameters",
    "detect_missing_parameters",
    "detect_semantic_conflicts",
    "detect_sketch_features",
    "extract_first_json_object",
    "get_ai_provider",
    "normalize_material",
    "normalize_units_to_mm",
    "parse_raw_json_object",
    "preprocess_sketch",
    "sanitize_specification_payload",
]
