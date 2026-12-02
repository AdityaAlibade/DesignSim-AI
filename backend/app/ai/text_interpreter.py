"""Natural-language prompt to structured CAD JSON proof of concept."""

from app.ai.clarification import apply_missing_dimension_checks
from app.ai.gemini_service import GeminiService
from app.ai.prompt_templates import SYSTEM_INSTRUCTION, build_text_to_json_prompt
from app.schemas.design import DesignSpecification


class TextInterpreter:
    """Converts natural-language engineering prompts into DesignSpecification objects."""

    def __init__(self, gemini_service: GeminiService | None = None) -> None:
        self._gemini = gemini_service or GeminiService()

    def interpret_prompt(self, prompt: str) -> DesignSpecification:
        """Interpret a text prompt via Gemini and apply deterministic clarification checks."""
        formatted_prompt = build_text_to_json_prompt(prompt)
        raw_payload = self._gemini.generate_json(
            prompt=formatted_prompt,
            system_instruction=SYSTEM_INSTRUCTION,
            response_schema=DesignSpecification,
        )
        spec = DesignSpecification.model_validate(raw_payload)
        return apply_missing_dimension_checks(spec)

