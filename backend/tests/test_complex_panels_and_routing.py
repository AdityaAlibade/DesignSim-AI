"""Tests for automatic CAD engine routing, compact hybrid AI compiler, complex panels, sequential mods, and strict validation."""

from __future__ import annotations

import json
import math
import time
from typing import Any

import pytest
from fastapi.testclient import TestClient

from app.ai.feature_modifier import FeatureModificationService
from app.ai.feature_planner import FeaturePlannerService, route_representation
from app.engineering.feature_analysis import analyze_feature_design
from app.engineering.feature_compiler import compile_compact_panel
from app.engineering.feature_validator import validate_feature_specification
from app.main import app
from app.schemas.compact_spec import (
    CompactBasePanel,
    CompactCutout,
    CompactHoleGroup,
    CompactPanelSpecification,
    CompactSlotPattern,
)

PANEL_1_PROMPT = (
    "Create an electrical control panel 340 mm width x 460 mm height x 4 mm thickness "
    "with four 10 mm corner mounting holes whose centers are 20 mm from the adjacent panel edges, "
    "a rectangular display through-cutout 190 mm width x 125 mm height starting at (75, 290), "
    "three 24 mm diameter through-holes at: (100, 210), (170, 210), (240, 210), "
    "and seven rectangular ventilation slots each 140 mm width x 6 mm height where slot 1 starts at (100, 40) "
    "with vertical spacing 18 mm."
)

PANEL_2_PROMPT = (
    "Create a ventilation panel 420 mm width x 520 mm height x 5 mm thickness "
    "with four 12 mm corner mounting holes offset 25 mm from adjacent edges, "
    "one rectangular cutout 220 mm width x 140 mm height at (100, 330), "
    "four 28 mm diameter through-holes at: (90, 240), (170, 240), (250, 240), (330, 240), "
    "and eight rectangular ventilation slots each 180 mm width x 7 mm height starting at (120, 40) "
    "with vertical spacing 18 mm."
)


class _StubCompactOllamaProvider:
    provider_name = "ollama"
    model_name = "gemma4:latest"
    supports_vision = True
    is_configured = True

    def check_connectivity(self) -> dict[str, Any]:
        return {"connected": True, "provider": self.provider_name, "model": self.model_name}

    def generate_structured_json(
        self,
        prompt: str,
        system_instruction: str,
        response_schema: type[Any] | None = None,
        images: list[bytes] | None = None,
    ) -> dict[str, Any]:
        _ = (prompt, system_instruction, response_schema, images)
        compact_payload = {
            "component_type": "control_panel",
            "status": "ready",
            "name": "Custom Instrumentation Panel",
            "units": "mm",
            "material": "aluminium",
            "base": {"width": 360, "height": 480, "thickness": 5},
            "cutouts": [{"shape": "rectangle", "width": 160, "height": 110, "origin": [100, 320], "through_all": True}],
            "hole_groups": [
                {"name": "corner_holes", "diameter": 8, "layout": "four_corners", "edge_offset": 20, "through_all": True},
                {"name": "button_holes", "diameter": 22, "layout": "explicit_centers", "centers": [[120, 230], [240, 230]], "through_all": True},
            ],
            "slot_patterns": [
                {"shape": "rectangle", "width": 150, "height": 6, "origin": [105, 45], "direction": [0, 1], "spacing": 16, "count": 5, "through_all": True}
            ],
            "missing_parameters": [],
            "clarification_questions": [],
            "validation_errors": [],
        }
        return {"provider": "ollama", "model": "gemma4:latest", "raw_text": json.dumps(compact_payload), "is_mock": False}


def test_section_8_automatic_routing_examples():
    assert route_representation("Create an aluminium plate 100 x 80 x 5 mm.", mode="auto") == "legacy"
    assert route_representation(
        "Create a mounting plate 200 x 150 x 5 mm with four 8 mm corner mounting holes offset 12 mm.",
        mode="auto",
    ) == "feature_graph"
    assert route_representation(
        "Create an unthreaded M10 hex nut blank AF 17 mm thickness 8 mm bore 10 mm.",
        mode="auto",
    ) == "feature_graph"
    assert route_representation(
        "Create an unthreaded hex bolt blank AF 17 mm head height 6 mm shaft diameter 10 mm length 30 mm.",
        mode="auto",
    ) == "feature_graph"
    assert route_representation(PANEL_1_PROMPT, mode="auto") == "feature_graph"
    assert route_representation(
        "Create a hollow enclosure 120 x 90 x 60 mm with wall thickness 4 mm.",
        mode="auto",
    ) == "feature_graph"


def test_section_27_reference_complex_panel_1_and_volume():
    t0 = time.perf_counter()
    spec, meta = FeaturePlannerService().plan_from_text(PANEL_1_PROMPT)
    elapsed_s = time.perf_counter() - t0

    assert elapsed_s < 2.0
    assert meta["response_source"] == "deterministic"
    assert spec.status == "ready"
    assert spec.parameters["width"] == pytest.approx(340.0)
    assert spec.parameters["height"] == pytest.approx(460.0)
    assert spec.parameters["thickness"] == pytest.approx(4.0)

    val = validate_feature_specification(spec)
    assert val.valid, f"Unexpected validation errors: {val.errors}"

    # Verify compact representation uses linear_pattern rather than 7 explicit slot clones
    assert sum(1 for f in spec.features if f.type == "slot") == 1
    lp = next(f for f in spec.features if f.type == "linear_pattern")
    assert lp.parameters["count"] == 7
    assert lp.parameters["spacing"] == pytest.approx(18.0)

    analysis = analyze_feature_design(spec)
    assert analysis["valid"] is True
    expected_volume = 507080.0 - 2128.0 * math.pi  # 500394.690833... mm^3
    assert analysis["net_volume_mm3"] == pytest.approx(expected_volume, rel=1e-6)
    assert analysis["volume_mm3"] == pytest.approx(500394.6908, abs=1e-3)


def test_section_28_novel_complex_panel_2_generalization():
    t0 = time.perf_counter()
    spec, _ = FeaturePlannerService().plan_from_text(PANEL_2_PROMPT)
    elapsed_s = time.perf_counter() - t0

    assert elapsed_s < 2.0
    assert spec.status == "ready"
    assert spec.parameters["width"] == pytest.approx(420.0)
    assert spec.parameters["height"] == pytest.approx(520.0)
    assert spec.parameters["thickness"] == pytest.approx(5.0)

    val = validate_feature_specification(spec)
    assert val.valid, f"Unexpected validation errors: {val.errors}"

    lp = next(f for f in spec.features if f.type == "linear_pattern")
    assert lp.parameters["count"] == 8

    expected_vol = (
        420.0 * 520.0 * 5.0
        - 220.0 * 140.0 * 5.0
        - 4 * math.pi * (6.0 ** 2) * 5.0
        - 4 * math.pi * (14.0 ** 2) * 5.0
        - 8 * 180.0 * 7.0 * 5.0
    )
    analysis = analyze_feature_design(spec)
    assert analysis["net_volume_mm3"] == pytest.approx(expected_vol, rel=1e-6)


def test_section_29_sequential_modifications_on_complex_panel_1():
    planner = FeaturePlannerService()
    mod = FeatureModificationService()
    spec, _ = planner.plan_from_text(PANEL_1_PROMPT)
    assert spec.status == "ready"

    # 1. Thickness 4 mm -> 6 mm
    s1, errs1 = mod.modify(spec, "Change panel thickness from 4 mm to 6 mm")
    assert s1.status == "ready", errs1
    assert s1.parameters["thickness"] == pytest.approx(6.0)

    # 2. Targeted button hole diameter 24 mm -> 26 mm (corner mounting holes stay 10 mm!)
    s2, errs2 = mod.modify(s1, "Change button hole diameter from 24 mm to 26 mm")
    assert s2.status == "ready", errs2
    corner = next(f for f in s2.features if f.id == "corner_holes")
    buttons = next(f for f in s2.features if f.id == "button_holes")
    assert s2.parameters[corner.parameters["diameter"]["parameter_ref"]] == pytest.approx(10.0)
    assert s2.parameters[buttons.parameters["diameter"]["parameter_ref"]] == pytest.approx(26.0)

    # 3. Move display cutout 15 mm left (x: 75 -> 60)
    s3, errs3 = mod.modify(s2, "Move display cutout 15 mm left")
    assert s3.status == "ready", errs3
    cut = next(f for f in s3.features if f.id == "display_cutout")
    assert cut.parameters["origin"] == pytest.approx([60.0, 290.0])

    # 4. Increase ventilation slots from seven to nine
    s4, errs4 = mod.modify(s3, "Increase ventilation slots from seven to nine")
    assert s4.status == "ready", errs4
    lp = next(f for f in s4.features if f.type == "linear_pattern")
    assert lp.parameters["count"] == 9

    # 5. Change material from steel to aluminum
    s5, errs5 = mod.modify(s4, "Change material from steel to aluminum")
    assert s5.status == "ready", errs5
    assert s5.material in ("aluminum", "aluminium")

    ana = analyze_feature_design(s5)
    assert ana["valid"] is True
    assert ana["estimated_mass_grams"] is not None and ana["estimated_mass_grams"] > 0
    expected_final_vol = (
        340.0 * 460.0 * 6.0
        - 190.0 * 125.0 * 6.0
        - 4 * math.pi * (5.0 ** 2) * 6.0
        - 3 * math.pi * (13.0 ** 2) * 6.0
        - 9 * 140.0 * 6.0 * 6.0
    )
    assert ana["net_volume_mm3"] == pytest.approx(expected_final_vol, rel=1e-6)


def test_section_30_invalid_complex_panel_rejections():
    planner = FeaturePlannerService()

    # 1. Missing thickness + hole wider than width
    r1, _ = planner.plan_from_text("Create a panel 100 mm x 5 mm with one 10 mm hole.")
    assert r1.status in ("invalid", "needs_clarification")
    assert "thickness" in r1.missing_parameters

    # 2. Hole diameter exceeding plate width
    r2, _ = planner.plan_from_text("Create a plate 100 mm x 5 mm x 3 mm with one 10 mm center hole.")
    assert r2.status == "invalid"

    # 3. Overlapping cutouts and slots
    r3, _ = planner.plan_from_text(
        "Create a control panel 300 mm width x 300 mm height x 4 mm thickness "
        "with a rectangular cutout 100 mm x 100 mm at (50, 50) "
        "and two rectangular ventilation slots each 100 mm x 20 mm starting at (60, 60) with vertical spacing 30 mm."
    )
    assert r3.status == "invalid"
    assert any("overlap" in e.lower() for e in r3.validation_errors)

    # 4. Slot outside plate bounds
    r4, _ = planner.plan_from_text(
        "Create a control panel 200 mm width x 200 mm height x 4 mm thickness "
        "with three rectangular ventilation slots each 150 mm width x 10 mm height starting at (100, 40) with vertical spacing 20 mm."
    )
    assert r4.status == "invalid"

    # 5. Pattern count exceeding panel height
    r5, _ = planner.plan_from_text(
        "Create a control panel 300 mm width x 200 mm height x 4 mm thickness "
        "with 12 rectangular ventilation slots each 100 mm width x 8 mm height starting at (50, 20) with vertical spacing 20 mm."
    )
    assert r5.status == "invalid"

    # 6. Negative dimensions
    r6, _ = planner.plan_from_text("Create a control panel -340 mm x 460 mm x 4 mm.")
    assert r6.status == "invalid"

    # 7. Zero ventilation slot spacing
    r7, _ = planner.plan_from_text(
        "Create a control panel 340 mm width x 460 mm height x 4 mm thickness "
        "with seven rectangular ventilation slots each 140 mm width x 6 mm height starting at (100, 40) with vertical spacing 0 mm."
    )
    assert r7.status == "invalid"

    # 8. Unsupported geometric mechanism
    r8, _ = planner.plan_from_text("Create a control panel 340 x 460 x 4 mm with helical bevel gear and impeller loft.")
    assert r8.status == "unsupported"


def test_compact_ai_hybrid_compilation_and_api():
    # Verify CompactPanelSpecification compiles any valid compact JSON to valid FeatureDesignSpecification
    compact = CompactPanelSpecification(
        material="steel",
        base=CompactBasePanel(width=280, height=360, thickness=5),
        cutouts=[CompactCutout(width=120, height=80, origin=[80, 220])],
        hole_groups=[CompactHoleGroup(name="corner_holes", diameter=8, layout="four_corners", edge_offset=16)],
        slot_patterns=[CompactSlotPattern(width=120, height=6, origin=[80, 35], spacing=15, count=4)],
    )
    compiled = compile_compact_panel(compact)
    assert compiled.status == "ready"
    assert validate_feature_specification(compiled).valid

    # Verify FeaturePlannerService routes non-regex novel panel phrasing to compact AI hybrid path
    novel_prompt = "Construct a custom control panel fascia 360 mm horizontal span, 480 mm vertical rise, 5 mm plate stock with display aperture and louvers."
    planner = FeaturePlannerService(provider=_StubCompactOllamaProvider())
    spec, meta = planner.plan_from_text(novel_prompt)
    assert spec.status == "ready"
    assert meta["response_source"] == "hybrid"
    assert spec.parameters["width"] == pytest.approx(360.0)
    assert any(f.type == "linear_pattern" for f in spec.features)


def test_api_auto_routing_for_panel_and_legacy(tmp_path, monkeypatch):
    monkeypatch.setenv("DATABASE_URL", f"sqlite:///{(tmp_path / 'routing_test.db').as_posix()}")
    with TestClient(app) as client:
        # 1. Complex panel via mode="auto" -> feature_graph ready in <2s
        r_panel = client.post("/features/plan", json={"prompt": PANEL_1_PROMPT, "mode": "auto"})
        assert r_panel.status_code == 200
        d_panel = r_panel.json()
        assert d_panel["representation"] == "feature_graph"
        assert d_panel["feature_specification"]["status"] == "ready"
        assert d_panel["response_source"] == "deterministic"
        assert d_panel["plan_metadata"]["response_source"] == "deterministic"

        # 2. Invalid complex panel fails strictly without fallback
        r_bad = client.post(
            "/features/plan",
            json={
                "prompt": "Create a control panel 100 mm x 5 mm x 3 mm with one 10 mm center hole.",
                "mode": "auto",
            },
        )
        assert r_bad.status_code == 200
        assert r_bad.json()["representation"] == "feature_graph"
        assert r_bad.json()["feature_specification"]["status"] == "invalid"
