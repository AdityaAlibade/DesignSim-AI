"""Comprehensive Phase 3 automated test suite: Reference Tests 1–10, Modifications, Invalid Inputs & API/DB."""

from __future__ import annotations

import math
import pytest
from fastapi.testclient import TestClient

from app.ai.feature_modifier import FeatureModificationService
from app.ai.feature_planner import FeaturePlannerService, route_representation
from app.api.history import get_design_repository
from app.db.database import initialize_database, verify_database_integrity
from app.db.repository import DesignRepository
from app.engineering.dependency_validator import validate_feature_dependencies
from app.engineering.feature_analysis import analyze_feature_design
from app.engineering.feature_validator import validate_feature_specification
from app.engineering.standards import compute_iso_thread_profile, lookup_metric_standard
from app.main import app
from app.schemas.features import FeatureDefinition, FeatureDesignSpecification


@pytest.fixture()
def isolated_phase3_client(tmp_path):
    db_file = tmp_path / "phase3_test.db"
    initialize_database(db_file)
    repo = DesignRepository(db_path=db_file)
    app.dependency_overrides[get_design_repository] = lambda: repo
    with TestClient(app) as client:
        yield client, repo, db_file
    app.dependency_overrides.clear()


def test_phase3_automatic_routing_and_standards_registry(isolated_phase3_client):
    client, _, _ = isolated_phase3_client
    r = client.get("/features/standards")
    assert r.status_code == 200
    body = r.json()
    assert 10.0 in body["supported_metric_coarse_sizes_mm"]
    assert "nominal" in body["thread_profile"].lower()

    assert route_representation("Create a steel hexagonal nut with internal right-hand thread.", mode="auto") == "feature_graph"
    assert route_representation("Create a steel external spur gear 24 teeth module 2 mm.", mode="auto") == "feature_graph"
    assert route_representation("Create a socket-head cap screw 8 mm shaft.", mode="auto") == "feature_graph"
    assert route_representation("Create a countersunk screw 6 mm shaft.", mode="auto") == "feature_graph"
    assert route_representation("Create a bearing housing 120 x 80 x 10 mm.", mode="auto") == "feature_graph"
    assert route_representation("Create a simplified fastener assembly with M10 bolt.", mode="auto") == "feature_graph"

    std_m10 = lookup_metric_standard("M10")
    assert std_m10.is_supported and std_m10.pitch_mm == pytest.approx(1.5)
    std_m12f = lookup_metric_standard("M12 x 1.25")
    assert std_m12f.is_supported and std_m12f.pitch_mm == pytest.approx(1.25)
    iso = compute_iso_thread_profile(10.0, 1.5)
    assert iso.minor_diameter_mm == pytest.approx(10.0 - 1.08253175 * 1.5, rel=1e-4)
    assert iso.pitch_diameter_mm == pytest.approx(10.0 - 0.64951905 * 1.5, rel=1e-4)


def test_reference_1_unthreaded_nut_blank():
    prompt = "Create a steel hexagonal nut blank with across flats 19 mm, thickness 10 mm and a smooth central bore of diameter 10 mm. Do not generate threads or chamfers."
    spec, _ = FeaturePlannerService().plan_from_text(prompt)
    assert spec.status == "ready"
    assert len(spec.output_bodies) == 1
    assert not any(f.type in ("internal_thread", "chamfer") for f in spec.features)
    an = analyze_feature_design(spec)
    expected_v = ((math.sqrt(3.0) / 2.0) * (19.0 ** 2) - math.pi * (5.0 ** 2)) * 10.0
    assert an["volume_mm3"] == pytest.approx(expected_v, rel=1e-6)


def test_reference_2_detailed_threaded_nut():
    prompt = "Create a steel hexagonal nut with across flats 19 mm, thickness 10 mm and an internal right-hand metric-style thread of nominal diameter 10 mm and pitch 1.5 mm. Generate actual helical thread geometry using the supported documented thread profile."
    spec, meta = FeaturePlannerService().plan_from_text(prompt)
    assert spec.status == "ready"
    assert len(spec.output_bodies) == 1
    th = next(f for f in spec.features if f.type == "internal_thread")
    assert th.parameters["pitch"] == pytest.approx(1.5)
    assert th.parameters["detail_level"] == "detailed"
    assert th.parameters["handedness"] == "right"
    assert meta["detail_level"] == "detailed"
    an = analyze_feature_design(spec)
    assert an["volume_source"] == "analytical_unavailable"  # honest: no fake analytical thread volume!
    assert an["volume_mm3"] is None


def test_reference_3_unthreaded_bolt_blank():
    prompt = "Create a steel hex-head bolt blank with head across flats 19 mm, head height 7 mm, shaft diameter 10 mm and shaft length below the head of 40 mm. Do not generate threads or chamfers."
    spec, _ = FeaturePlannerService().plan_from_text(prompt)
    assert spec.status == "ready"
    assert not any(f.type in ("external_thread", "chamfer") for f in spec.features)
    an = analyze_feature_design(spec)
    expected_v = (math.sqrt(3.0) / 2.0) * (19.0 ** 2) * 7.0 + math.pi * (5.0 ** 2) * 40.0
    assert an["volume_mm3"] == pytest.approx(expected_v, rel=1e-6)


def test_reference_4_detailed_threaded_bolt():
    prompt = "Create a steel hex-head bolt with head across flats 19 mm, head height 7 mm, nominal shaft diameter 10 mm, length below the head 40 mm, and external right-hand threads of pitch 1.5 mm along the last 25 mm of the shaft. Generate actual helical thread geometry."
    spec, meta = FeaturePlannerService().plan_from_text(prompt)
    assert spec.status == "ready"
    th = next(f for f in spec.features if f.type == "external_thread")
    assert th.parameters["pitch"] == pytest.approx(1.5)
    assert spec.parameters["threaded_length"] == pytest.approx(25.0)
    assert th.parameters["detail_level"] == "detailed"
    assert meta["thread_metadata"]["threaded_length"] == pytest.approx(25.0)


def test_reference_5_socket_head_cap_screw():
    prompt = "Create a custom steel socket-head cap screw with shaft diameter 8 mm, shaft length below the head 30 mm, head diameter 13 mm, head height 8 mm, hexagonal socket across flats 6 mm and socket depth 4 mm. Add external right-hand threads of pitch 1.25 mm along the last 20 mm of the shaft."
    spec, meta = FeaturePlannerService().plan_from_text(prompt)
    assert spec.status == "ready"
    assert meta["component_type"] == "socket_head_cap_screw"
    assert any(f.type == "polygon_profile" for f in spec.features)
    th = next(f for f in spec.features if f.type == "external_thread")
    assert th.parameters["pitch"] == pytest.approx(1.25)
    assert spec.parameters["threaded_length"] == pytest.approx(20.0)


def test_reference_6_countersunk_screw_and_recess_validation():
    prompt = "Create a custom steel countersunk screw with nominal shaft diameter 6 mm, cylindrical shaft length 25 mm measured below the head, head diameter 12 mm and included countersink angle 90 degrees. Add a hexagonal drive recess with across flats 3 mm and depth 2 mm if geometrically feasible. Add external threads of pitch 1 mm along the last 20 mm of the shaft."
    spec, meta = FeaturePlannerService().plan_from_text(prompt)
    assert spec.status == "ready"
    assert meta["component_type"] == "countersunk_screw"
    assert any(f.type == "revolve" for f in spec.features)
    assert any(f.type == "polygon_profile" for f in spec.features)
    th = next(f for f in spec.features if f.type == "external_thread")
    assert th.parameters["pitch"] == pytest.approx(1.0)

    # Infeasible oversized recess must fail validation cleanly
    bad_recess = "Create a custom steel countersunk screw with nominal shaft diameter 6 mm, cylindrical shaft length 25 mm measured below the head, head diameter 12 mm and included countersink angle 90 degrees. Add a hexagonal drive recess with across flats 11 mm and depth 5 mm."
    bad_spec, _ = FeaturePlannerService().plan_from_text(bad_recess)
    assert bad_spec.status == "invalid"


def test_reference_7_flat_and_countersunk_washers():
    prompt = "Create a steel washer with outer diameter 24 mm, inner diameter 12 mm and thickness 2 mm."
    spec, _ = FeaturePlannerService().plan_from_text(prompt)
    assert spec.status == "ready"
    an = analyze_feature_design(spec)
    assert an["volume_mm3"] == pytest.approx(216.0 * math.pi, rel=1e-6)

    csk_w, meta_w = FeaturePlannerService().plan_from_text(
        "Create a steel countersunk washer with outer diameter 24 mm, inner diameter 10 mm, thickness 4 mm and countersink diameter 18 mm."
    )
    assert csk_w.status == "ready"
    assert meta_w["component_type"] == "countersunk_washer"
    assert any(f.type == "revolve" for f in csk_w.features)
    assert analyze_feature_design(csk_w)["volume_mm3"] > 0


def test_reference_8_involute_spur_gear():
    prompt = "Create a steel external spur gear with 24 teeth, module 2 mm, pressure angle 20 degrees, face width 12 mm and central bore diameter 12 mm. Use a standard unshifted involute tooth profile where supported."
    spec, meta = FeaturePlannerService().plan_from_text(prompt)
    assert spec.status == "ready"
    assert meta["gear_metadata"]["pitch_diameter_mm"] == pytest.approx(48.0)
    assert meta["gear_metadata"]["outside_diameter_mm"] == pytest.approx(52.0)
    assert meta["gear_metadata"]["base_diameter_mm"] == pytest.approx(48.0 * math.cos(math.radians(20.0)), rel=1e-5)
    assert any(f.type == "involute_gear_profile" for f in spec.features)
    an = analyze_feature_design(spec)
    # Approximate pitch circle annular area * 12 mm sanity bound:
    assert 18_000.0 < an["volume_mm3"] < 23_000.0


def test_reference_9_bearing_housing():
    prompt = (
        "Create a custom aluminium bearing housing with a base plate of length 120 mm, width 80 mm and thickness 10 mm. "
        "Add a centered upright housing body of width 70 mm, depth 40 mm and height 65 mm above the base. "
        "Add a horizontal through-bore of diameter 40 mm along the depth direction, centered horizontally and 35 mm above the top surface of the base. "
        "Add four vertical mounting holes of diameter 10 mm at base coordinates (15,15), (105,15), (105,65) and (15,65), using the lower-left base corner as origin. Generate one connected native solid."
    )
    spec, meta = FeaturePlannerService().plan_from_text(prompt)
    assert spec.status == "ready"
    assert len(spec.output_bodies) == 1
    assert any(f.type == "transform" for f in spec.features)
    assert any(f.type == "hole_pattern" for f in spec.features)


def test_reference_10_fastener_assembly_four_independent_solids():
    prompt = (
        "Create a simplified fastener assembly containing one M10-style bolt, one matching nominal nut and two washers. "
        "Use explicit custom dimensions: bolt head across flats 19 mm, head height 7 mm, shaft diameter 10 mm and shaft length below the head 40 mm; "
        "nut across flats 19 mm, thickness 8 mm and bore diameter 10.5 mm; "
        "each washer outer diameter 24 mm, inner diameter 11 mm and thickness 2 mm. "
        "Align all components on the same axis, place one washer below the bolt head and the second washer immediately before the nut near the shaft end. Keep all four components as separate native solids."
    )
    spec, meta = FeaturePlannerService().plan_from_text(prompt)
    assert spec.status == "ready"
    assert len(spec.output_bodies) == 4
    assert spec.output_bodies == ["asm_bolt", "asm_washer_head", "asm_washer_nut", "asm_nut"]
    assert len(meta["assembly_components"]) == 4
    an = analyze_feature_design(spec)
    assert an["assembly_component_count"] == 4
    assert an["volume_mm3"] > 0


def test_section_69_parametric_mechanical_modifications():
    planner = FeaturePlannerService()
    mod = FeatureModificationService()

    bolt, _ = planner.plan_from_text(
        "Create a steel hex-head bolt with head across flats 19 mm, head height 7 mm, nominal shaft diameter 10 mm, length below the head 40 mm, and external right-hand threads of pitch 1.5 mm along the last 25 mm of the shaft."
    )
    b1, e1 = mod.modify(bolt, "Change bolt length from 40 mm to 55 mm.")
    assert not e1 and b1.parameters["length_below_head"] == pytest.approx(55.0)
    assert b1.parameters["threaded_length"] == pytest.approx(25.0)
    assert b1.parameters["across_flats"] == pytest.approx(19.0)

    b2, e2 = mod.modify(b1, "Change threaded length from 25 mm to 30 mm.")
    assert not e2 and b2.parameters["threaded_length"] == pytest.approx(30.0)

    b3, e3 = mod.modify(b2, "Change pitch from 1.5 mm to 1.25 mm.")
    assert not e3 and b3.parameters["pitch"] == pytest.approx(1.25)

    b4, e4 = mod.modify(b3, "Change right-hand thread to left-hand thread.")
    assert not e4 and next(f for f in b4.features if f.type == "external_thread").parameters["handedness"] == "left"

    b5, e5 = mod.modify(b4, "Switch threads from detailed to simplified.")
    assert not e5 and next(f for f in b5.features if f.type == "external_thread").parameters["detail_level"] == "simplified"

    b6, e6 = mod.modify(b5, "Change material to aluminium.")
    assert not e6 and b6.material == "aluminium"

    nut, _ = planner.plan_from_text(
        "Create a steel hexagonal nut with across flats 19 mm, thickness 10 mm and an internal right-hand metric-style thread of nominal diameter 10 mm and pitch 1.5 mm."
    )
    n1, en1 = mod.modify(nut, "Change nut thickness from 10 mm to 12 mm.")
    assert not en1 and n1.parameters["thickness"] == pytest.approx(12.0)

    gear, _ = planner.plan_from_text("Create a steel external spur gear with 24 teeth, module 2 mm, pressure angle 20 degrees, face width 12 mm and central bore diameter 12 mm.")
    g1, eg1 = mod.modify(gear, "Change the gear from 24 teeth to 30 teeth, keeping module and face width unchanged.")
    assert not eg1 and next(f for f in g1.features if f.type == "involute_gear_profile").parameters["tooth_count"] == 30
    g2, eg2 = mod.modify(g1, "Change gear module from 2 mm to 2.5 mm.")
    assert not eg2 and g2.parameters["module"] == pytest.approx(2.5)


def test_section_70_invalid_mechanical_requests_and_missing_params():
    planner = FeaturePlannerService()

    # Incomplete requests must clarify, never fabricate defaults
    assert planner.plan_from_text("Create a threaded bolt.")[0].status == "needs_clarification"
    assert planner.plan_from_text("Create a spur gear.")[0].status == "needs_clarification"
    assert planner.plan_from_text("Create a steel nut with 1/2-13 UNC internal thread.")[0].status == "unsupported"

    # Invalid mechanical constraints rejected deterministically
    invalid_specs = [
        # Negative pitch
        FeatureDesignSpecification(
            parameters={"nd": 10, "tlen": 25},
            features=[
                FeatureDefinition(id="s", type="cylinder_solid", parameters={"diameter": 10.0, "height": 40.0}),
                FeatureDefinition(id="th", type="external_thread", inputs={"body": "s"}, parameters={"nominal_diameter": 10.0, "pitch": -1.5, "threaded_length": 25.0}),
            ],
            output_bodies=["th"],
        ),
        # Threaded length > shaft length
        FeatureDesignSpecification(
            features=[
                FeatureDefinition(id="s", type="cylinder_solid", parameters={"diameter": 10.0, "height": 20.0}),
                FeatureDefinition(id="th", type="external_thread", inputs={"body": "s"}, parameters={"nominal_diameter": 10.0, "pitch": 1.5, "threaded_length": 30.0}),
            ],
            output_bodies=["th"],
        ),
        # Nut internal thread exceeding across_flats wall
        FeatureDesignSpecification(
            features=[
                FeatureDefinition(id="hp", type="polygon_profile", parameters={"side_count": 6, "across_flats": 12.0}),
                FeatureDefinition(id="nb", type="extrude", inputs={"profile": "hp"}, parameters={"distance": 10.0}),
                FeatureDefinition(id="th", type="internal_thread", inputs={"body": "nb"}, parameters={"nominal_diameter": 14.0, "pitch": 1.5, "threaded_length": 10.0}),
            ],
            output_bodies=["th"],
        ),
        # Impossible chamfer >= thickness/2
        FeatureDesignSpecification(
            features=[
                FeatureDefinition(id="b", type="box_solid", parameters={"length": 50.0, "width": 50.0, "height": 4.0}),
                FeatureDefinition(id="ch", type="chamfer", inputs={"body": "b"}, parameters={"distance": 3.0, "edge_selector": "all_top_edges"}),
            ],
            output_bodies=["ch"],
        ),
        # Gear bore >= root diameter (m=2, z=24 -> root_d = 43)
        FeatureDesignSpecification(
            features=[
                FeatureDefinition(id="gp", type="involute_gear_profile", parameters={"module": 2.0, "tooth_count": 24, "pressure_angle_deg": 20.0}),
                FeatureDefinition(id="ge", type="extrude", inputs={"profile": "gp"}, parameters={"distance": 12.0}),
                FeatureDefinition(id="gb", type="cylinder_solid", parameters={"diameter": 44.0, "height": 12.0}),
                FeatureDefinition(id="out", type="boolean_subtract", inputs={"target": "ge", "cutters": ["gb"]}),
            ],
            output_bodies=["out"],
        ),
        # Resource limit exceeded (turns > 60)
        FeatureDesignSpecification(
            features=[
                FeatureDefinition(id="hx", type="helix_path", parameters={"radius": 5.0, "pitch": 1.0, "height": 80.0}),
            ],
            output_bodies=["hx"],
        ),
    ]
    for bad in invalid_specs:
        res = validate_feature_specification(bad)
        assert not res.valid, f"Expected failure for invalid mechanical spec {bad.features}"


def test_phase3_api_persistence_and_cad_confirmation(isolated_phase3_client):
    client, _, db_file = isolated_phase3_client
    r = client.post(
        "/features/plan",
        json={
            "prompt": "Create a steel hex-head bolt with head across flats 19 mm, head height 7 mm, nominal shaft diameter 10 mm, length below the head 40 mm, and external right-hand threads of pitch 1.5 mm along the last 25 mm of the shaft. Generate actual helical thread geometry.",
            "mode": "auto",
            "design_id": "phase3-bolt-1",
            "operation_id": "op-p3-bolt",
        },
    )
    assert r.status_code == 200
    body = r.json()
    assert body["status"] == "ready"
    assert body["plan_metadata"]["detail_level"] == "detailed"
    rev_id = body["revision_id"]

    # Confirm with simulated native measured volume from AutoCAD MASSPROP (verify native_cad override stored cleanly)
    rc = client.post(
        f"/designs/phase3-bolt-1/revisions/{rev_id}/confirm",
        json={
            "succeeded": True,
            "expected_base_revision": 0,
            "cad_entity_id": "acad-p3-bolt",
            "measured_volume_mm3": 4912.345,
        },
    )
    assert rc.status_code == 200
    conf_data = rc.json()
    assert conf_data["revision"]["revision_number"] == 1
    assert conf_data["revision"]["engineering_analysis"]["volume_source"] == "native_cad"
    assert conf_data["revision"]["engineering_analysis"]["volume_mm3"] == pytest.approx(4912.345)

    assert verify_database_integrity(db_file)["ok"] is True
