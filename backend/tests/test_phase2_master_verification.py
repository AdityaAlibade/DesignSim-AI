"""Phase 2 Master Verification automated suite covering Sections D, E, I, J, K, L, M, and N."""

import math
from pathlib import Path
import sqlite3
import time
import pytest
from fastapi.testclient import TestClient

from app.ai.feature_modifier import FeatureModificationService
from app.api.history import get_design_repository
from app.db.database import backup_database, get_connection, initialize_database, verify_database_integrity
from app.db.repository import DesignRepository
from app.engineering.feature_analysis import analyze_feature_design
from app.engineering.feature_validator import validate_feature_specification
from app.main import app
from app.schemas.features import FeatureDefinition, FeatureDesignSpecification


@pytest.fixture()
def master_client(tmp_path):
    db_file = tmp_path / "phase2_master.db"
    initialize_database(db_file)
    repo = DesignRepository(db_path=db_file)
    app.dependency_overrides[get_design_repository] = lambda: repo
    with TestClient(app) as client:
        yield client, repo, db_file
    app.dependency_overrides.clear()


def test_section_e_reference_geometry_volumes():
    # Sec 25: Revolve R_in=5, R_out=10, H=8, 360 deg -> 1884.9555922 mm^3
    rev_spec = FeatureDesignSpecification(
        material="steel",
        features=[
            FeatureDefinition(id="p", type="rectangle_profile", parameters={"origin": [5.0, 0.0], "length": 5.0, "width": 8.0}),
            FeatureDefinition(id="r", type="revolve", inputs={"profile": "p"}, parameters={"axis_origin": [0, 0, 0], "axis_direction": [0, 1, 0], "angle": 360.0}),
        ],
        output_bodies=["r"],
    )
    assert analyze_feature_design(rev_spec)["net_volume_mm3"] == pytest.approx(1884.9555922, rel=1e-6)

    # Sec 31 & 32: Rectangular slot vs Rounded-end slot on 100x60x5 plate
    rect_slot = FeatureDesignSpecification(
        material="aluminium",
        features=[
            FeatureDefinition(id="rp", type="rectangle_profile", parameters={"origin": [0, 0], "length": 100, "width": 60}),
            FeatureDefinition(id="base", type="extrude", inputs={"profile": "rp"}, parameters={"distance": 5}),
            FeatureDefinition(id="s", type="slot", inputs={"body": "base"}, parameters={"origin": [30, 25], "length": 40, "width": 10, "slot_kind": "rectangular", "through_all": True}),
        ],
        output_bodies=["s"],
    )
    assert analyze_feature_design(rect_slot)["net_volume_mm3"] == pytest.approx(28000.0, rel=1e-6)

    round_slot = rect_slot.model_copy(deep=True)
    round_slot.features[2].parameters["slot_kind"] = "rounded_end"
    assert analyze_feature_design(round_slot)["net_volume_mm3"] == pytest.approx(28107.3009183, rel=1e-6)

    # Sec 33: Linear pattern of 4 D6mm holes on 100x60x5 plate -> 30000 - 180*pi
    lin_pat = FeatureDesignSpecification(
        material="aluminium",
        features=[
            FeatureDefinition(id="rp", type="rectangle_profile", parameters={"origin": [0, 0], "length": 100, "width": 60}),
            FeatureDefinition(id="base", type="extrude", inputs={"profile": "rp"}, parameters={"distance": 5}),
            FeatureDefinition(id="seed_h", type="hole", inputs={"body": "base"}, parameters={"center": [20, 30, 0], "diameter": 6, "through_all": True}),
            FeatureDefinition(id="lp", type="linear_pattern", inputs={"body": "seed_h", "seed_feature": "seed_h"}, parameters={"count": 4, "spacing": 20, "direction": [1, 0, 0]}),
        ],
        output_bodies=["lp"],
    )
    assert analyze_feature_design(lin_pat)["net_volume_mm3"] == pytest.approx(30000.0 - 180.0 * math.pi, rel=1e-6)

    # Sec 34: Rectangular pattern 3x2 of D5mm holes on 100x60x5 -> 30000 - 187.5*pi
    rect_pat = FeatureDesignSpecification(
        material="aluminium",
        features=[
            FeatureDefinition(id="rp", type="rectangle_profile", parameters={"origin": [0, 0], "length": 100, "width": 60}),
            FeatureDefinition(id="base", type="extrude", inputs={"profile": "rp"}, parameters={"distance": 5}),
            FeatureDefinition(id="seed_h", type="hole", inputs={"body": "base"}, parameters={"center": [20, 20, 0], "diameter": 5, "through_all": True}),
            FeatureDefinition(id="rpat", type="rectangular_pattern", inputs={"body": "seed_h", "seed_feature": "seed_h"}, parameters={"count_x": 3, "count_y": 2, "spacing_x": 30, "spacing_y": 20}),
        ],
        output_bodies=["rpat"],
    )
    assert analyze_feature_design(rect_pat)["net_volume_mm3"] == pytest.approx(30000.0 - 187.5 * math.pi, rel=1e-6)

    # Sec 35: Circular plate D100x10, D40 center bore, 4x D8mm holes on BCD 75mm -> 63962.8264286
    circ_pat = FeatureDesignSpecification(
        material="steel",
        features=[
            FeatureDefinition(id="disc", type="cylinder_solid", parameters={"center": [0, 0, 0], "diameter": 100, "height": 10}),
            FeatureDefinition(id="bore", type="hole", inputs={"body": "disc"}, parameters={"center": [0, 0, 0], "diameter": 40, "through_all": True}),
            FeatureDefinition(id="bolts", type="hole_pattern", inputs={"body": "bore"}, parameters={"layout": "circular", "count": 4, "bolt_circle_diameter": 75, "diameter": 8, "start_angle": 0}),
        ],
        output_bodies=["bolts"],
    )
    assert analyze_feature_design(circ_pat)["net_volume_mm3"] == pytest.approx(63962.8264286, rel=1e-6)


def test_section_l_complex_control_panel_and_enclosure_exact_math():
    # Model F (Sec 82): 300x400x3mm, 180x120 cutout at (60,230), 3x D22mm holes, 4x D8mm holes, 6x 120x5mm rectangular slots
    panel = FeatureDesignSpecification(
        material="steel",
        features=[
            FeatureDefinition(id="rp", type="rectangle_profile", parameters={"origin": [0, 0], "length": 300, "width": 400}),
            FeatureDefinition(id="base", type="extrude", inputs={"profile": "rp"}, parameters={"distance": 3}),
            FeatureDefinition(id="disp", type="rectangular_cutout", inputs={"body": "base"}, parameters={"origin": [60, 230], "width": 180, "height": 120, "through_all": True}),
            FeatureDefinition(id="pb_holes", type="hole_pattern", inputs={"body": "disp"}, parameters={"layout": "explicit_centers", "diameter": 22, "centers": [[80, 175, 0], [150, 175, 0], [220, 175, 0]]}),
            FeatureDefinition(id="mnt_holes", type="hole_pattern", inputs={"body": "pb_holes"}, parameters={"layout": "explicit_centers", "diameter": 8, "centers": [[15, 15, 0], [285, 15, 0], [285, 385, 0], [15, 385, 0]]}),
            FeatureDefinition(id="s1", type="slot", inputs={"body": "mnt_holes"}, parameters={"origin": [90, 35], "length": 120, "width": 5, "slot_kind": "rectangular"}),
            FeatureDefinition(id="s2", type="slot", inputs={"body": "s1"}, parameters={"origin": [90, 47], "length": 120, "width": 5, "slot_kind": "rectangular"}),
            FeatureDefinition(id="s3", type="slot", inputs={"body": "s2"}, parameters={"origin": [90, 59], "length": 120, "width": 5, "slot_kind": "rectangular"}),
            FeatureDefinition(id="s4", type="slot", inputs={"body": "s3"}, parameters={"origin": [90, 71], "length": 120, "width": 5, "slot_kind": "rectangular"}),
            FeatureDefinition(id="s5", type="slot", inputs={"body": "s4"}, parameters={"origin": [90, 83], "length": 120, "width": 5, "slot_kind": "rectangular"}),
            FeatureDefinition(id="s6", type="slot", inputs={"body": "s5"}, parameters={"origin": [90, 95], "length": 120, "width": 5, "slot_kind": "rectangular"}),
        ],
        output_bodies=["s6"],
    )
    ana_f = analyze_feature_design(panel)
    assert ana_f["valid"] is True
    assert ana_f["net_volume_mm3"] == pytest.approx(284400.0 - 1281.0 * math.pi, rel=1e-6)

    # Model G (Sec 83): Open-top 100x80x60mm wall=3mm aluminium -> 83508 mm^3, 225.4716 g
    enc = FeatureDesignSpecification(
        material="aluminium",
        features=[FeatureDefinition(id="box", type="hollow_box", parameters={"length": 100, "width": 80, "height": 60, "wall_thickness": 3, "open_top": True})],
        output_bodies=["box"],
    )
    ana_g = analyze_feature_design(enc)
    assert ana_g["net_volume_mm3"] == pytest.approx(83508.0, rel=1e-6)
    assert ana_g["estimated_mass_grams"] == pytest.approx(225.4716, rel=1e-5)


def test_section_51_relative_percentage_and_slot_modifications():
    panel = FeatureDesignSpecification(
        material="aluminium",
        parameters={"length": 200.0, "width": 150.0, "thickness": 4.0, "hole_diameter": 6.0},
        features=[
            FeatureDefinition(id="rp", type="rectangle_profile", parameters={"origin": [0, 0], "length": {"parameter_ref": "length"}, "width": {"parameter_ref": "width"}}),
            FeatureDefinition(id="base", type="extrude", inputs={"profile": "rp"}, parameters={"distance": {"parameter_ref": "thickness"}}),
            FeatureDefinition(id="holes", type="hole_pattern", inputs={"body": "base"}, parameters={"layout": "four_corners", "diameter": {"parameter_ref": "hole_diameter"}, "edge_offset": 12.0}),
            FeatureDefinition(id="disp", type="rectangular_cutout", inputs={"body": "holes"}, parameters={"origin": [30, 55], "width": 60, "height": 40}),
            FeatureDefinition(id="vent_slot_1", type="slot", inputs={"body": "disp"}, parameters={"origin": [120, 20], "length": 40, "width": 6, "slot_kind": "rectangular"}),
            FeatureDefinition(id="vent_slot_2", type="slot", inputs={"body": "vent_slot_1"}, parameters={"origin": [120, 32], "length": 40, "width": 6, "slot_kind": "rectangular"}),
            FeatureDefinition(id="vent_slot_3", type="slot", inputs={"body": "vent_slot_2"}, parameters={"origin": [120, 44], "length": 40, "width": 6, "slot_kind": "rectangular"}),
            FeatureDefinition(id="vent_slot_4", type="slot", inputs={"body": "vent_slot_3"}, parameters={"origin": [120, 56], "length": 40, "width": 6, "slot_kind": "rectangular"}),
            FeatureDefinition(id="vent_slot_5", type="slot", inputs={"body": "vent_slot_4"}, parameters={"origin": [120, 68], "length": 40, "width": 6, "slot_kind": "rectangular"}),
            FeatureDefinition(id="vent_slot_6", type="slot", inputs={"body": "vent_slot_5"}, parameters={"origin": [120, 80], "length": 40, "width": 6, "slot_kind": "rectangular"}),
        ],
        output_bodies=["vent_slot_6"],
    )
    mod = FeatureModificationService()
    s1, _ = mod.modify(panel, "Increase length by 20 mm")
    assert s1.parameters["length"] == pytest.approx(220.0)
    s2, _ = mod.modify(s1, "Increase width by 25%")
    assert s2.parameters["width"] == pytest.approx(187.5)
    s3, _ = mod.modify(s2, "Move the display opening upward by 20 mm")
    assert next(f for f in s3.features if f.id == "disp").parameters["origin"][1] == pytest.approx(75.0)
    s4, _ = mod.modify(s3, "Increase ventilation slot count from six to eight")
    assert sum(1 for f in s4.features if f.type == "slot") == 8
    s5, _ = mod.modify(s4, "Change material to steel")
    assert s5.material == "steel"


def test_section_67_68_71_sqlite_pragmas_r1_to_r5_and_backup(master_client, tmp_path):
    client, repo, db_file = master_client

    # Sec 68: R1 -> R2 -> R3 -> R4 -> Restore R1 as R5
    r1_spec = FeatureDesignSpecification(
        material="aluminium",
        parameters={"length": 100.0, "width": 60.0, "thickness": 5.0, "hole_diameter": 8.0, "edge_offset": 10.0},
        features=[
            FeatureDefinition(id="rp", type="rectangle_profile", parameters={"origin": [0, 0], "length": {"parameter_ref": "length"}, "width": {"parameter_ref": "width"}}),
            FeatureDefinition(id="base", type="extrude", inputs={"profile": "rp"}, parameters={"distance": {"parameter_ref": "thickness"}}),
            FeatureDefinition(id="holes", type="hole_pattern", inputs={"body": "base"}, parameters={"layout": "four_corners", "diameter": {"parameter_ref": "hole_diameter"}, "edge_offset": {"parameter_ref": "edge_offset"}}),
        ],
        output_bodies=["holes"],
    )

    h1 = client.post("/history", json={"design_id": "des-r15", "specification": r1_spec.model_dump(), "cad_confirmed": True, "cad_entity_id": "(E1)"}).json()
    r1_id = h1["revision"]["revision_id"]
    assert analyze_feature_design(r1_spec)["net_volume_mm3"] == pytest.approx(28994.6903509, rel=1e-6)

    mod = FeatureModificationService()
    r2_spec, _ = mod.modify(r1_spec, "Increase thickness to 8 mm")
    assert analyze_feature_design(r2_spec)["net_volume_mm3"] == pytest.approx(46391.5045614, rel=1e-6)
    h2 = client.post("/history", json={"design_id": "des-r15", "specification": r2_spec.model_dump(), "expected_revision": 1, "cad_confirmed": True, "cad_entity_id": "(E2)"}).json()

    r3_spec, _ = mod.modify(r2_spec, "Increase length by 20 mm")
    assert analyze_feature_design(r3_spec)["net_volume_mm3"] == pytest.approx(55991.5045614, rel=1e-6)
    h3 = client.post("/history", json={"design_id": "des-r15", "specification": r3_spec.model_dump(), "expected_revision": 2, "cad_confirmed": True, "cad_entity_id": "(E3)"}).json()

    r4_spec, _ = mod.modify(r3_spec, "Change material to steel")
    assert analyze_feature_design(r4_spec)["estimated_mass_grams"] == pytest.approx(55991.5045614 * 7850.0 / 1_000_000.0, rel=1e-5)
    h4 = client.post("/history", json={"design_id": "des-r15", "specification": r4_spec.model_dump(), "expected_revision": 3, "cad_confirmed": True, "cad_entity_id": "(E4)"}).json()

    # R5 = Restore R1 as validated candidate, then confirm native CAD -> commits as Revision 5 without invoking AI
    rest_resp = client.post(f"/designs/des-r15/revisions/{r1_id}/restore", json={"expected_base_revision": 4, "operation_id": "op-r5"})
    assert rest_resp.status_code == 200
    assert rest_resp.json()["design"]["current_revision_number"] == 4
    r5_id = rest_resp.json()["revision"]["revision_id"]
    assert rest_resp.json()["revision"]["revision_number"] == 5
    conf5 = client.post(f"/designs/des-r15/revisions/{r5_id}/confirm", json={"succeeded": True, "expected_base_revision": 4, "cad_entity_id": "(E5)"}).json()
    assert conf5["design"]["current_revision_number"] == 5
    assert rest_resp.json()["revision"]["specification"]["parameters"]["thickness"] == pytest.approx(5.0)
    detail = client.get("/designs/des-r15").json()
    assert len(detail["revisions"]) == 5

    # Sec 67: SQLite PRAGMA integrity_check, foreign_key_check, foreign_keys=1
    with get_connection(db_file) as conn:
        assert conn.execute("PRAGMA integrity_check").fetchone()[0] == "ok"
        assert conn.execute("PRAGMA foreign_key_check").fetchall() == []
        assert conn.execute("PRAGMA foreign_keys").fetchone()[0] == 1

    # Sec 71: Safe online SQLite backup & restored DB integrity
    backup_path = tmp_path / "backup_phase2.db"
    backup_database(backup_path, source_path=db_file)
    report = verify_database_integrity(backup_path)
    assert report["ok"] is True
    with get_connection(backup_path) as bconn:
        assert bconn.execute("PRAGMA integrity_check").fetchone()[0] == "ok"


def test_section_88_backend_performance_targets(master_client):
    client, _, _ = master_client
    spec_payload = {
        "schema_version": "2.0",
        "representation": "feature_graph",
        "status": "ready",
        "material": "aluminium",
        "features": [{"id": "b1", "type": "box_solid", "parameters": {"length": 100, "width": 60, "height": 5}}],
        "output_bodies": ["b1"],
    }
    timings = []
    for _ in range(30):
        t0 = time.perf_counter()
        r = client.post("/features/validate", json={"specification": spec_payload})
        assert r.status_code == 200
        timings.append((time.perf_counter() - t0) * 1000.0)
    timings.sort()
    p95 = timings[int(0.95 * len(timings))]
    assert p95 < 200.0
