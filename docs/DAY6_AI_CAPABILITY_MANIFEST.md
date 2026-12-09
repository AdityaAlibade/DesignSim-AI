# DesignSim AI — Day 6 AI Capability Manifest Reference

**Machine-Readable Manifest**: [ai_capability_manifest.json](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/ai/ai_capability_manifest.json) (`manifest_version: "day6-v1.0"`)

| Capability | Ollama (`gemma4:latest`) | Gemini (`GeminiService`) | Mock (`MockAIProvider`) |
|---|---|---|---|
| **Status** | Active Default (`AI_PROVIDER=ollama`) | **NOT CONFIGURED** (`GEMINI_API_KEY` unset) | Automated Offline Test Stub Only |
| **Text Extraction** | Supported & Verified (`18/18` complete text) | SDK Ready (Not Tested Live) | Deterministic Keyword Mock |
| **Structured JSON Schema** | `_VISION_OLLAMA_SCHEMA` / `_MODIFICATION_PATCH_OLLAMA_SCHEMA` (`95/95` first-pass) | `response_schema` JSON mode | Stub JSON |
| **Multimodal Sketch Vision** | Supported & Verified (`83.33%` digital synthetic) | SDK Ready (Not Tested Live) | **Unsupported (`False`)** |
| **Streaming** | `True` (non-streaming JSON used for strict schema validation) | `False` | `False` |
| **CUDA `0xc0000409` CPU Fallback** | Automatic (`num_gpu=0` retry) | N/A | N/A |
| **Frozen `model_type` Scope** | `rectangular_plate`, `square_plate`, `circular_plate`, `mounting_plate`, `box`, `cylinder`, `hollow_cylinder`, `l_bracket`, `circular_flange` | Same | Same |
