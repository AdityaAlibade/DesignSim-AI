"""Automated pre-venue stabilization & regression suite (BUG-01..BUG-10, R01..R40)."""

from __future__ import annotations

from pathlib import Path
from typing import Any

from fastapi.testclient import TestClient

from app.ai.clarification import ClarificationService, apply_missing_dimension_checks
from app.ai.dimension_parser import parse_prompt_dimensions
from app.ai.enclosure_planner import try_plan_enclosure_prompt
from app.ai.feature_planner import FeaturePlannerService
from app.ai.mechanical_planner import try_plan_mechanical_prompt
from app.ai.ollama_service import OllamaProviderError
from app.ai.vision_service import VisionService
from app.api.features import get_feature_planner
from app.api.generate import get_clarification_service
from app.api.history import get_design_repository
from app.db.repository import DesignRepository
from app.main import app
from app.schemas.design import DesignParameters, DesignSpecification
from app.schemas.requests import FeaturePlanRequest


class _UnavailableAIProvider:
    provider_name = "stub"
    model_name = "stub-offline"
    supports_vision = True

    def generate_structured_json(self, prompt: str, system_instruction: str | None = None) -> dict[str, Any]:
        raise OllamaProviderError("Offline test stub: LLM should not be invoked for deterministic paths.")

    def generate_structured_json(
        self,
        prompt: str,
        system_instruction: str | None = None,
        **kwargs: Any,
    ) -> dict[str, Any]:
        return {
            "parsed_json": dict(self._payload),
            "raw_text": "{}",
            "provider": self.provider_name,
            "model": self.model_name,
        }

    def generate_multimodal_json(
        self,
        prompt: str,
        image_base64: str,
        mime_type: str = "image/png",
        system_instruction: str | None = None,
    ) -> dict[str, Any]:
        raise OllamaProviderError("Offline test stub.")


class _FixedVisionProvider(_UnavailableAIProvider):
    def __init__(self, payload: dict[str, Any]) -> None:
        self._payload = payload

    def generate_structured_json(
        self,
        prompt: str,
        system_instruction: str | None = None,
        **kwargs: Any,
    ) -> dict[str, Any]:
        return {
            "parsed_json": dict(self._payload),
            "raw_text": "{}",
            "provider": self.provider_name,
            "model": self.model_name,
        }

    def generate_multimodal_json(
        self,
        prompt: str,
        image_base64: str,
        mime_type: str = "image/png",
        system_instruction: str | None = None,
    ) -> dict[str, Any]:
        return {
            "parsed_json": dict(self._payload),
            "raw_text": "{}",
            "provider": self.provider_name,
            "model": self.model_name,
        }


def _make_sample_png_bytes() -> bytes:
    import cv2
    import numpy as np

    canvas = np.full((320, 480, 3), 255, dtype=np.uint8)
    cv2.rectangle(canvas, (70, 70), (410, 250), (0, 0, 0), 2)
    for cx, cy in ((105, 105), (375, 105), (105, 215), (375, 215)):
        cv2.circle(canvas, (cx, cy), 10, (0, 0, 0), 2)
    ok, buf = cv2.imencode(".png", canvas)
    assert ok
    return bytes(buf)


def _param_map(res: Any) -> dict[str, Any]:
    assert res.feature_specification is not None
    return {p.name: p.value for p in res.feature_specification.named_parameters}


def test_bug01_mounting_plate_edge_offset_original_and_unseen() -> None:
    planner = FeaturePlannerService(provider=_UnavailableAIProvider())  # type: ignore[arg-type]

    # Exact failing prompt from venue
    spec, _ = planner.plan_from_text(
        "Create a 120 x 80 x 6 mm mounting plate with four 10 mm corner mounting holes "
        "positioned 15 mm from both adjacent edges."
    )
    assert spec.status == "ready"
    assert not spec.missing_parameters
    pm = dict(spec.parameters)
    assert pm["width"] == 120.0
    assert pm["height"] == 80.0
    assert pm["thickness"] == 6.0
    assert pm["hole_diameter"] == 10.0
    assert pm["edge_offset"] == 15.0

    # Unseen dimensions & wording variations
    for edge_val, l_val, w_val, t_val, d_val, text in (
        (
            18.0,
            145.0,
            95.0,
            8.0,
            12.0,
            "Create a 145 x 95 x 8 mm mounting plate with 4 holes of 12 mm diameter located 18 mm from each edge.",
        ),
        (
            20.0,
            160.0,
            110.0,
            10.0,
            14.0,
            "Create a steel mounting plate length 160 mm, width 110 mm, thickness 10 mm with four 14 mm holes inset 20 mm from adjacent sides.",
        ),
    ):
        s2, _ = planner.plan_from_text(text)
        assert s2.status == "ready", f"Failed on: {text} -> {s2.missing_parameters} / {s2.validation_errors}"
        p2 = dict(s2.parameters)
        assert p2["width"] == l_val
        assert p2["height"] == w_val
        assert p2["thickness"] == t_val
        assert p2["hole_diameter"] == d_val
        assert p2["edge_offset"] == edge_val

    # Legacy parser must also preserve edge_offset without confusing clearance-to-edge
    parsed = parse_prompt_dimensions(
        "Create a 120 x 80 x 6 mm mounting plate with four 10 mm corner mounting holes positioned 15 mm from both adjacent edges."
    )
    assert parsed.named_values_mm.get("edge_offset") == 15.0


def test_bug02_circular_flange_pcd_original_and_unseen_without_confusing_radius() -> None:
    planner = FeaturePlannerService(provider=_UnavailableAIProvider())  # type: ignore[arg-type]

    # Exact failing prompt from venue
    spec, _ = planner.plan_from_text(
        "Create a circular flange with outer diameter 100 mm, bore diameter 40 mm, thickness 10 mm, "
        "and 6 bolt holes of 8 mm diameter arranged on a pitch circle diameter (PCD) of 75 mm."
    )
    assert spec.status == "ready"
    assert not spec.missing_parameters
    pm = dict(spec.parameters)
    assert pm["outer_diameter"] == 100.0
    assert pm["bore_diameter"] == 40.0
    assert pm["thickness"] == 10.0
    assert pm["bolt_hole_diameter"] == 8.0
    assert pm["bolt_circle_diameter"] == 75.0

    # Unseen PCD/BCD aliases
    for pcd_val, text in (
        (90.0, "Create a flange outer diameter 130 mm, bore 50 mm, thickness 14 mm with 8 bolt holes of 10 mm diameter on bolt pitch circle diameter 90 mm."),
        (85.0, "Create a circular flange OD 120 mm, bore diameter 45 mm, thickness 12 mm, 6 mounting holes of 9 mm with diameter of the mounting hole circle 85 mm."),
        (80.0, "Create a steel flange outer diameter 110 mm, inner bore diameter 35 mm, thickness 11 mm, 4 bolt holes 10 mm diameter at BCD (BCD) of 80 mm."),
    ):
        s2, _ = planner.plan_from_text(text)
        assert s2.status == "ready", f"Failed on {text}: {s2.missing_parameters} / {s2.validation_errors}"
        p2 = dict(s2.parameters)
        assert p2["bolt_circle_diameter"] == pcd_val

    # Guard: pitch circle radius must NOT be copied verbatim as diameter
    parsed_rad = parse_prompt_dimensions(
        "Create a circular flange outer diameter 100 mm, bore diameter 40 mm, thickness 10 mm with 6 bolt holes 8 mm on PCD radius 37.5 mm."
    )
    assert parsed_rad.named_values_mm.get("bolt_circle_diameter") is None


def test_bug03_multiline_enclosure_and_prose_variants() -> None:
    planner = FeaturePlannerService(provider=_UnavailableAIProvider())  # type: ignore[arg-type]
    exact_prompt = (
        "Create a steel electrical enclosure assembly using origin (0,0,0) with external dimensions:\n"
        "Cabinet:\n"
        "- External width: 500 mm\n"
        "- External depth: 250 mm\n"
        "- External height: 600 mm\n"
        "- Wall thickness: 2 mm\n"
        "- Open front face\n\n"
        "Door:\n"
        "- Separate steel door plate width 490 mm, height 590 mm, thickness 2 mm\n\n"
        "Hinges:\n"
        "- Two simplified hinge barrels on the right edge (X=500) at heights 150 mm and 450 mm\n"
        "- Hinge barrel diameter 10 mm, length 50 mm\n\n"
        "Lock opening:\n"
        "- Include a 22 mm through-hole for the lock on the left side of the door at (40,300)."
    )
    direct_tup = try_plan_enclosure_prompt(exact_prompt)
    assert direct_tup is not None
    spec, _ = planner.plan_from_text(exact_prompt)
    assert spec.status == "ready"
    assert len(spec.output_bodies) == 4
    pm = dict(spec.parameters)
    assert pm["cabinet_width"] == 500.0
    assert pm["cabinet_depth"] == 250.0
    assert pm["cabinet_height"] == 600.0
    assert pm["wall_thickness"] == 2.0
    assert pm["door_width"] == 490.0
    assert pm["door_height"] == 590.0
    assert pm["door_thickness"] == 2.0
    assert pm["hinge_barrel_diameter"] == 10.0
    assert pm["hinge_barrel_length"] == 50.0
    assert pm["lock_hole_diameter"] == 22.0
    # Verify X=500 auto-selected right side for hinge barrels
    hinges = [f for f in spec.features if f.type == "cylinder_solid"]
    assert len(hinges) == 2
    assert hinges[0].parameters["center"][0] == 500.0
    assert hinges[0].parameters["center"][2] == 125.0  # 150 - 50/2
    assert hinges[1].parameters["center"][2] == 425.0  # 450 - 50/2

    # Unseen enclosure dimensions on opposite (left) hinge side
    unseen, _ = planner.plan_from_text(
        "Cabinet: external width 400 mm, external depth 200 mm, external height 500 mm, wall thickness 3 mm, open front.\n"
        "Door: separate door plate width 392 mm, height 492 mm, thickness 3 mm.\n"
        "Hinges: 2 hinge barrels at X=0 at heights 120 mm and 380 mm, diameter 12 mm, length 40 mm.\n"
        "Lock opening: 20 mm through-hole at (350, 250)."
    )
    assert unseen.status == "ready"
    u_hinges = [f for f in unseen.features if f.type == "cylinder_solid"]
    assert len(u_hinges) == 2
    assert u_hinges[0].parameters["center"][0] == 0.0


def test_bug04_bug05_bearing_housing_exact_unseen_invalid_incomplete_and_clarified() -> None:
    planner = FeaturePlannerService(provider=_UnavailableAIProvider())  # type: ignore[arg-type]
    exact_prompt = (
        "Create a steel pillow-block bearing housing on a base plate of length 140 mm, width 60 mm, and thickness 12 mm. "
        "Center the circular bearing housing body on top of the base plate with outer diameter 70 mm, axial depth 50 mm, "
        "and a concentric bore of diameter 40 mm centered at X=70 mm and Z=42 mm. "
        "Add two 12 mm through-all mounting holes in the base plate at (20,30) and (120,30). "
        "Generate the complete geometry as one solid using boolean union and subtraction."
    )
    assert try_plan_mechanical_prompt(exact_prompt) is not None
    spec, _ = planner.plan_from_text(exact_prompt)
    assert spec.status == "ready", f"Missing: {spec.missing_parameters}, Errs: {spec.validation_errors}"
    pm = dict(spec.parameters)
    assert pm["base_length"] == 140.0
    assert pm["base_width"] == 60.0
    assert pm["base_thickness"] == 12.0
    assert pm["housing_outer_diameter"] == 70.0
    assert pm["housing_axial_depth"] == 50.0
    assert pm["bore_diameter"] == 40.0
    assert pm["bore_center_height"] == 42.0
    hole_feat = [f for f in spec.features if f.type == "hole_pattern"][0]
    assert pm["mounting_hole_diameter"] == 12.0
    assert hole_feat.parameters["diameter"] == {"parameter_ref": "mounting_hole_diameter"}
    assert len(hole_feat.parameters["centers"]) == 2
    # Z=42 must map to base_bottom (not shifted +12 to 54)
    bore_feat = [f for f in spec.features if f.id == "bore_cyl_y"][0]
    assert bore_feat.parameters["translation"][2] == 42.0

    # Unseen dimensions with height above top surface of base
    unseen, _ = planner.plan_from_text(
        "Create a bearing housing with base length 200 mm, width 90 mm, thickness 16 mm, housing OD 100 mm, "
        "axial depth 70 mm, bore diameter 60 mm centered 44 mm above top surface of base plate, "
        "and two 16 mm mounting holes at (25, 45) and (175, 45)."
    )
    assert unseen.status == "ready"
    upm = dict(unseen.parameters)
    assert upm["base_length"] == 200.0 and upm["base_width"] == 90.0 and upm["base_thickness"] == 16.0
    assert upm["bore_center_height"] == 60.0
    u_bore = [f for f in unseen.features if f.id == "bore_cyl_y"][0]
    assert u_bore.parameters["translation"][2] == 60.0  # 16 + 44

    # Invalid geometry (bore >= OD) rejected strictly
    invalid, _ = planner.plan_from_text(
        "Create a bearing housing base length 140 mm, width 60 mm, thickness 12 mm, outer diameter 50 mm, "
        "axial depth 50 mm, bore diameter 70 mm at X=70, Z=42."
    )
    assert invalid.status == "invalid"

    # Incomplete request asks missing parameters cleanly AND clarification follow-up completes without failing on canonical keys
    inc, _ = planner.plan_from_text("Create a bearing housing")
    assert inc.status == "needs_clarification"
    assert {"base_length", "base_width", "base_thickness", "housing_dimensions", "bore_diameter", "bore_center_height"}.issubset(
        set(inc.missing_parameters)
    )
    clarified, _ = planner.plan_from_text(
        "Create a bearing housing\n"
        "base_length=150 mm, base_width=70 mm, base_thickness=14 mm, housing_outer_diameter=80 mm, "
        "axial_depth=55 mm, bore_diameter=45 mm, bore_center_height=54 mm, "
        "two 12 mm mounting holes at (25, 35) and (125, 35)"
    )
    assert clarified.status == "ready", f"Errs: {clarified.validation_errors}"
    assert dict(clarified.parameters)["base_length"] == 150.0


def test_bug06_bug07_clarification_switch_preserves_extracted_params_and_vision_note() -> None:
    # BUG-07: switching from 'unsupported' to 'mounting_plate' preserves previously extracted params
    clar_service = ClarificationService(provider=_UnavailableAIProvider())  # type: ignore[arg-type]
    prev = DesignSpecification(
        schema_version="1.0",
        status="needs_clarification",
        model_type="unsupported",
        units="mm",
        material="steel",
        parameters=DesignParameters(
            length=120.0,
            width=80.0,
            thickness=6.0,
            hole_count=4,
            hole_diameter=10.0,
            edge_offset=15.0,
        ),
        missing_parameters=["model_type"],
        clarification_questions=["Please specify supported geometry type."],
    )
    updated, _ = clar_service.apply_clarification(
        previous_spec=prev,
        user_answer="mounting plate",
        original_prompt="Uploaded engineering sketch",
    )
    assert updated.model_type == "mounting_plate"
    assert updated.status == "ready"
    assert updated.parameters.length == 120.0
    assert updated.parameters.width == 80.0
    assert updated.parameters.thickness == 6.0
    assert updated.parameters.hole_diameter == 10.0
    assert updated.parameters.edge_offset == 15.0

    # Conflict check protection: if vision saw conflicting sketch values AND additional note is present,
    # apply_missing_dimension_checks must NOT flip needs_clarification back to ready.
    vision_conflict = DesignSpecification(
        schema_version="1.0",
        status="needs_clarification",
        model_type="mounting_plate",
        units="mm",
        material="steel",
        parameters=DesignParameters(length=None, width=80.0, thickness=6.0),
        missing_parameters=["length"],
        clarification_questions=["Conflicting top/bottom length labels (100 mm vs 120 mm). Which value applies?"],
    )
    checked = apply_missing_dimension_checks(
        vision_conflict,
        source_prompt="Generate a 3D CAD model from the uploaded sketch.",
    )
    assert checked.status == "needs_clarification"

    # End-to-end VisionService with generic sketch note ("Generate a 3D CAD model...")
    vs = VisionService(
        provider=_FixedVisionProvider(
            {
                "schema_version": "1.0",
                "status": "ready",
                "model_type": "mounting_plate",
                "units": "mm",
                "parameters": {
                    "length": 150,
                    "width": 100,
                    "thickness": 8,
                    "hole_count": 4,
                    "hole_diameter": 12,
                    "edge_offset": 20,
                },
                "material": "steel",
                "missing_parameters": [],
                "clarification_questions": [],
            }
        )  # type: ignore[arg-type]
    )
    v_res = vs.interpret_image(
        _make_sample_png_bytes(),
        additional_prompt=(
            "Generate a 3D CAD model from the uploaded sketch. "
            "If any dimensions or details are unclear or missing, ask clarification questions before generating geometry."
        ),
    )
    assert v_res.specification is not None
    assert v_res.specification.model_type == "mounting_plate"
    assert v_res.specification.status == "ready"
    assert v_res.specification.parameters.length == 150.0
    assert v_res.specification.parameters.width == 100.0


def test_bug10_feature_graph_history_and_report_api(tmp_path: Path) -> None:
    db_file = tmp_path / "isolated_pre_venue.db"
    repo = DesignRepository(db_file)
    repo.ensure_initialized()

    planner = FeaturePlannerService(provider=_UnavailableAIProvider())  # type: ignore[arg-type]
    clar = ClarificationService(provider=_UnavailableAIProvider())  # type: ignore[arg-type]
    app.dependency_overrides[get_design_repository] = lambda: repo
    app.dependency_overrides[get_feature_planner] = lambda: planner
    app.dependency_overrides[get_clarification_service] = lambda: clar

    try:
        client = TestClient(app)
        plan_resp = client.post(
            "/features/plan",
            json={
                "prompt": (
                    "Create a steel flange outer diameter 120 mm, bore diameter 45 mm, thickness 12 mm, "
                    "6 bolt holes 9 mm diameter on PCD 85 mm."
                ),
                "mode": "auto",
                "design_id": "doc-prevenue-flange",
                "name": "DrawingFlange.dwg",
                "operation_id": "op-pv-flange-1",
            },
        )
        assert plan_resp.status_code == 200
        plan_data = plan_resp.json()
        assert plan_data["status"] == "ready"
        feat_spec = plan_data["feature_specification"]
        rev_id = plan_data["revision_id"]
        assert rev_id

        conf_resp = client.post(
            f"/designs/doc-prevenue-flange/revisions/{rev_id}/confirm",
            json={
                "succeeded": True,
                "expected_base_revision": 0,
                "operation_id": "op-pv-conf-1",
                "cad_entity_id": "(1001)",
                "cad_document_key": "doc-prevenue-flange",
                "measured_volume_mm3": 110200.0,
            },
        )
        assert conf_resp.status_code == 200
        assert conf_resp.json()["design"]["current_revision_number"] == 1

        # Feature-graph specification accepted directly by POST /report
        rep_resp = client.post(
            "/report",
            json={
                "design_id": "doc-prevenue-flange",
                "revision_id": rev_id,
                "specification": feat_spec,
                "format": "json",
                "include_history": True,
            },
        )
        assert rep_resp.status_code == 200
        rep_data = rep_resp.json()
        assert rep_data["representation"] == "feature_graph"
        assert rep_data["validation_outcome"]["valid"] is True
        assert rep_data["design_id"] == "doc-prevenue-flange"

        # GET /designs/{id} returns feature_graph specification for Plugin hydration
        detail_resp = client.get("/designs/doc-prevenue-flange")
        assert detail_resp.status_code == 200
        detail_data = detail_resp.json()
        assert detail_data["current_specification"]["schema_version"] == "2.0"
        assert detail_data["current_specification"]["representation"] == "feature_graph"
        assert detail_data["revisions"][0]["specification"]["representation"] == "feature_graph"
    finally:
        app.dependency_overrides.clear()
