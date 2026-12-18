using System.Text.Json;
using DesignSim.CadEngine.Features;
using DesignSim.Core.Features;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DesignSim.CadEngine.Tests;

[TestClass]
public sealed class Phase2FeatureTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "contracts", "features")) &&
                Directory.Exists(Path.Combine(dir.FullName, "test-data", "phase2")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate DesignSim-AI repository root.");
    }

    [TestMethod]
    public void ContractsOperationRegistry_Synchronizes25AllowlistedTypes()
    {
        string root = FindRepoRoot();
        string regPath = Path.Combine(root, "contracts", "features", "operation-registry.json");
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(regPath));
        JsonElement ops = doc.RootElement.GetProperty("operations");

        int count = 0;
        foreach (JsonElement entry in ops.EnumerateArray())
        {
            string opName = entry.GetProperty("type").GetString() ?? "";
            Assert.IsTrue(FeatureTypeRegistry.IsAllowlisted(opName), $"Contract op '{opName}' missing from C# allowlist.");
            count++;
        }
        Assert.AreEqual(31, count);
    }

    [TestMethod]
    public void All7DemoFeatureSpecifications_DeserializeAndResolveTopologically()
    {
        string specDir = Path.Combine(FindRepoRoot(), "test-data", "phase2", "feature-specifications");
        string[] files = Directory.GetFiles(specDir, "*.json");
        Assert.IsTrue(files.Length >= 7);

        foreach (string file in files)
        {
            var spec = JsonSerializer.Deserialize<FeatureDesignSpecification>(File.ReadAllText(file));
            Assert.IsNotNull(spec, Path.GetFileName(file));
            Assert.AreEqual("2.0", spec.SchemaVersion);
            Assert.AreEqual("feature_graph", spec.Representation);

            FeatureGraphPlan plan = FeatureDependencyResolver.Resolve(spec);
            Assert.IsTrue(plan.IsValid, $"{Path.GetFileName(file)} errors: {string.Join("; ", plan.Errors)}");
            Assert.AreEqual(spec.Features.Count, plan.ExecutionOrder.Count);
        }
    }

    [TestMethod]
    public void DependencyResolver_RejectsCyclesMissingRefsAndConsumedBodyReuse()
    {
        string invalidDir = Path.Combine(FindRepoRoot(), "test-data", "phase2", "invalid-graphs");

        var cycle = JsonSerializer.Deserialize<FeatureDesignSpecification>(
            File.ReadAllText(Path.Combine(invalidDir, "cycle_dependency.json")));
        FeatureGraphPlan cyclePlan = FeatureDependencyResolver.Resolve(cycle);
        Assert.IsFalse(cyclePlan.IsValid);

        var missing = JsonSerializer.Deserialize<FeatureDesignSpecification>(
            File.ReadAllText(Path.Combine(invalidDir, "missing_dependency.json")));
        FeatureGraphPlan missPlan = FeatureDependencyResolver.Resolve(missing);
        Assert.IsFalse(missPlan.IsValid);

        var reuse = JsonSerializer.Deserialize<FeatureDesignSpecification>(
            File.ReadAllText(Path.Combine(invalidDir, "consumed_body_reuse.json")));
        FeatureGraphPlan reusePlan = FeatureDependencyResolver.Resolve(reuse);
        Assert.IsFalse(reusePlan.IsValid);

        var disallowed = JsonSerializer.Deserialize<FeatureDesignSpecification>(
            File.ReadAllText(Path.Combine(invalidDir, "unsupported_operation_script.json")));
        FeatureGraphPlan disallowedPlan = FeatureDependencyResolver.Resolve(disallowed);
        Assert.IsFalse(disallowedPlan.IsValid);
    }

    [TestMethod]
    public void ParameterResolver_EvaluatesBoundedExpressionsAndUnitConversion()
    {
        var spec = new FeatureDesignSpecification
        {
            Units = "cm",
            Parameters = new Dictionary<string, double> { ["af"] = 1.7, ["count"] = 6 },
            Features = new List<FeatureDefinition>
            {
                new()
                {
                    Id = "hex_p",
                    Type = "polygon_profile",
                    Parameters = new Dictionary<string, JsonElement>
                    {
                        ["sides"] = JsonSerializer.SerializeToElement(6),
                        ["across_flats"] = JsonSerializer.SerializeToElement(new { parameter_ref = "af" }),
                        ["half_af"] = JsonSerializer.SerializeToElement(new { op = "div", left = new { parameter_ref = "af" }, right = 2.0 })
                    }
                }
            }
        };

        Assert.IsTrue(FeatureParameterResolver.TryGetUnitScaleToMm(spec.Units, out double scale, out _));
        Assert.AreEqual(10.0, scale, 1e-9);
        var named = FeatureParameterResolver.NormalizeNamedParameters(spec.Parameters, scale);
        Assert.AreEqual(17.0, named["af"], 1e-9);
        Assert.AreEqual(6.0, named["count"], 1e-9);

        Assert.IsTrue(FeatureParameterResolver.TryGetDouble(spec.Features[0], "half_af", named, scale, out double halfAf, out _));
        Assert.AreEqual(8.5, halfAf, 1e-9);
    }

    [TestMethod]
    public void RoundtripSerializeAndDeserializeAll25Operations()
    {
        string regPath = Path.Combine(FindRepoRoot(), "contracts", "features", "operation-registry.json");
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(regPath));
        var features = new List<FeatureDefinition>();
        int idx = 1;
        foreach (JsonElement entry in doc.RootElement.GetProperty("operations").EnumerateArray())
        {
            string opType = entry.GetProperty("type").GetString() ?? "";
            features.Add(new FeatureDefinition
            {
                Id = $"op_{idx++:D3}",
                Name = $"Op {opType}",
                Type = opType,
                Parameters = new Dictionary<string, JsonElement>
                {
                    ["sample_dim"] = JsonSerializer.SerializeToElement(10.0),
                    ["flag"] = JsonSerializer.SerializeToElement(true)
                }
            });
        }

        var spec = new FeatureDesignSpecification
        {
            SchemaVersion = "2.0",
            Representation = "feature_graph",
            Status = "ready",
            Name = "All 25 Ops Roundtrip",
            Units = "mm",
            Material = "steel",
            Parameters = new Dictionary<string, double> { ["sample_dim"] = 10.0 },
            Features = features,
            OutputBodies = new List<string> { $"op_{features.Count:D3}" }
        };

        string json = JsonSerializer.Serialize(spec);
        var roundtripped = JsonSerializer.Deserialize<FeatureDesignSpecification>(json);
        Assert.IsNotNull(roundtripped);
        Assert.AreEqual(31, roundtripped.Features.Count);
        Assert.AreEqual("2.0", roundtripped.SchemaVersion);
        foreach (FeatureDefinition f in roundtripped.Features)
        {
            Assert.IsTrue(FeatureTypeRegistry.IsAllowlisted(f.Type));
        }
    }

    [TestMethod]
    public void SubtractiveLinearPattern_SameBodyAndSeedFeature_PassesCSharpDependencyValidator()
    {
        // Reproduces exact Section 3 electrical panel structure:
        // vent_slot_1 -> vent_pattern_1 where BOTH inputs.body and inputs.seed_feature == "vent_slot_1".
        const string panelJson = """
        {
          "schema_version": "2.0",
          "representation": "feature_graph",
          "status": "ready",
          "name": "Parametric Control Panel",
          "units": "mm",
          "material": "steel",
          "parameters": { "width": 340, "height": 460, "thickness": 4, "button_holes_diameter": 24, "mounting_holes_diameter": 10 },
          "features": [
            { "id": "panel_profile", "type": "rectangle_profile", "parameters": { "origin": [0, 0], "length": { "parameter_ref": "width" }, "width": { "parameter_ref": "height" } } },
            { "id": "panel_base", "type": "extrude", "inputs": { "profile": "panel_profile" }, "parameters": { "distance": { "parameter_ref": "thickness" }, "direction": [0, 0, 1] } },
            { "id": "display_cutout", "type": "rectangular_cutout", "inputs": { "body": "panel_base" }, "parameters": { "origin": [75, 280], "width": 190, "height": 125, "through_all": true } },
            { "id": "button_holes", "type": "hole_pattern", "inputs": { "body": "display_cutout" }, "parameters": { "layout": "explicit_centers", "diameter": { "parameter_ref": "button_holes_diameter" }, "centers": [[80, 220, 0], [170, 220, 0], [260, 220, 0]], "through_all": true } },
            { "id": "mounting_holes", "type": "hole_pattern", "inputs": { "body": "button_holes" }, "parameters": { "layout": "explicit_centers", "diameter": { "parameter_ref": "mounting_holes_diameter" }, "centers": [[18, 18, 0], [322, 18, 0], [322, 442, 0], [18, 442, 0]], "through_all": true } },
            { "id": "vent_slot_1", "type": "slot", "inputs": { "body": "mounting_holes" }, "parameters": { "origin": [100, 40], "length": 140, "width": 6, "axis": "x", "slot_kind": "rectangular", "through_all": true } },
            { "id": "vent_pattern_1", "type": "linear_pattern", "inputs": { "body": "vent_slot_1", "seed_feature": "vent_slot_1" }, "parameters": { "direction": [0, 1, 0], "count": 7, "spacing": 15 } }
          ],
          "output_bodies": ["vent_pattern_1"]
        }
        """;

        var spec = JsonSerializer.Deserialize<FeatureDesignSpecification>(panelJson);
        Assert.IsNotNull(spec);
        FeatureGraphPlan plan = FeatureDependencyResolver.Resolve(spec);
        Assert.IsTrue(plan.IsValid, string.Join("; ", plan.Errors));
        CollectionAssert.AreEqual(
            new[] { "panel_profile", "panel_base", "display_cutout", "button_holes", "mounting_holes", "vent_slot_1", "vent_pattern_1" },
            plan.ExecutionOrder.ToArray());
    }

    [TestMethod]
    public void DependencyResolver_EnforcesBodyOwnershipAndSeparatesReadOnlyReferences()
    {
        // 1. Two DIFFERENT destructive consumers on same solid body must fail with offending feature metadata
        var multiConsumerSpec = JsonSerializer.Deserialize<FeatureDesignSpecification>("""
        {
          "schema_version": "2.0",
          "representation": "feature_graph",
          "status": "ready",
          "units": "mm",
          "features": [
            { "id": "p", "type": "rectangle_profile", "parameters": { "origin": [0, 0], "length": 100, "width": 100 } },
            { "id": "b", "type": "extrude", "inputs": { "profile": "p" }, "parameters": { "distance": 5 } },
            { "id": "h1", "type": "hole", "inputs": { "body": "b" }, "parameters": { "center": [20, 20], "diameter": 8 } },
            { "id": "h2", "type": "hole", "inputs": { "body": "b" }, "parameters": { "center": [70, 70], "diameter": 8 } }
          ],
          "output_bodies": ["h1", "h2"]
        }
        """)!;
        FeatureGraphPlan pMulti = FeatureDependencyResolver.Resolve(multiConsumerSpec);
        Assert.IsFalse(pMulti.IsValid);
        Assert.IsNotNull(pMulti.FailedFeatureId);
        Assert.IsTrue(pMulti.Errors.Any(e => e.Contains("consumed/modified by multiple features")));

        // 2. Boolean subtract with same solid as target AND cutter must fail
        var sameBoolSpec = JsonSerializer.Deserialize<FeatureDesignSpecification>("""
        {
          "schema_version": "2.0",
          "representation": "feature_graph",
          "status": "ready",
          "units": "mm",
          "features": [
            { "id": "b", "type": "box_solid", "parameters": { "length": 50, "width": 50, "height": 10 } },
            { "id": "bad_sub", "type": "boolean_subtract", "inputs": { "target": "b", "cutters": ["b"] } }
          ],
          "output_bodies": ["bad_sub"]
        }
        """)!;
        FeatureGraphPlan pBool = FeatureDependencyResolver.Resolve(sameBoolSpec);
        Assert.IsFalse(pBool.IsValid);
        Assert.AreEqual("bad_sub", pBool.FailedFeatureId);

        // 3. Duplicate tool in cutters array must fail
        var dupToolSpec = JsonSerializer.Deserialize<FeatureDesignSpecification>("""
        {
          "schema_version": "2.0",
          "representation": "feature_graph",
          "status": "ready",
          "units": "mm",
          "features": [
            { "id": "b", "type": "box_solid", "parameters": { "length": 50, "width": 50, "height": 10 } },
            { "id": "c", "type": "cylinder_solid", "parameters": { "origin": [25, 25, 0], "diameter": 10, "height": 10 } },
            { "id": "dup_sub", "type": "boolean_subtract", "inputs": { "target": "b", "cutters": ["c", "c"] } }
          ],
          "output_bodies": ["dup_sub"]
        }
        """)!;
        Assert.IsFalse(FeatureDependencyResolver.Resolve(dupToolSpec).IsValid);

        // 4. Missing seed_feature and cycle must fail cleanly identifying pattern feature (never '?')
        var missingSeedSpec = JsonSerializer.Deserialize<FeatureDesignSpecification>("""
        {
          "schema_version": "2.0",
          "representation": "feature_graph",
          "status": "ready",
          "units": "mm",
          "features": [
            { "id": "b", "type": "box_solid", "parameters": { "length": 100, "width": 100, "height": 5 } },
            { "id": "lp", "type": "linear_pattern", "inputs": { "target_body": "b", "seed_feature": "nope" }, "parameters": { "count": 3, "spacing": 10, "direction": [0, 1] } }
          ],
          "output_bodies": ["lp"]
        }
        """)!;
        FeatureGraphPlan pSeed = FeatureDependencyResolver.Resolve(missingSeedSpec);
        Assert.IsFalse(pSeed.IsValid);
        Assert.AreEqual("lp", pSeed.FailedFeatureId);
        Assert.AreEqual("linear_pattern", pSeed.FailedFeatureType);
        Assert.AreEqual("Dependency validation", pSeed.FailureStage);
    }

    [TestMethod]
    public void UnseenComplexPanelAndAdditivePatternContracts_ResolveTopologically()
    {
        // Section 19 unseen validation panel (420x520x5, 8 slots at x=120, y=50, spacing=16)
        const string unseenPanelJson = """
        {
          "schema_version": "2.0",
          "representation": "feature_graph",
          "status": "ready",
          "name": "Unseen Control Panel",
          "units": "mm",
          "material": "steel",
          "parameters": { "width": 420, "height": 520, "thickness": 5 },
          "features": [
            { "id": "panel_profile", "type": "rectangle_profile", "parameters": { "origin": [0, 0], "length": { "parameter_ref": "width" }, "width": { "parameter_ref": "height" } } },
            { "id": "panel_base", "type": "extrude", "inputs": { "profile": "panel_profile" }, "parameters": { "distance": { "parameter_ref": "thickness" }, "direction": [0, 0, 1] } },
            { "id": "display_cutout", "type": "rectangular_cutout", "inputs": { "body": "panel_base" }, "parameters": { "origin": [100, 320], "width": 220, "height": 140, "through_all": true } },
            { "id": "button_holes", "type": "hole_pattern", "inputs": { "body": "display_cutout" }, "parameters": { "layout": "explicit_centers", "diameter": 22, "centers": [[90, 240, 0], [170, 240, 0], [250, 240, 0], [330, 240, 0]], "through_all": true } },
            { "id": "mounting_holes", "type": "hole_pattern", "inputs": { "body": "button_holes" }, "parameters": { "layout": "explicit_centers", "diameter": 10, "centers": [[20, 20, 0], [400, 20, 0], [400, 500, 0], [20, 500, 0]], "through_all": true } },
            { "id": "vent_slot_1", "type": "slot", "inputs": { "body": "mounting_holes" }, "parameters": { "origin": [120, 50], "length": 180, "width": 6, "axis": "x", "slot_kind": "rectangular", "through_all": true } },
            { "id": "vent_pattern_1", "type": "linear_pattern", "inputs": { "body": "vent_slot_1", "seed_feature": "vent_slot_1" }, "parameters": { "direction": [0, 1, 0], "count": 8, "spacing": 16 } }
          ],
          "output_bodies": ["vent_pattern_1"]
        }
        """;

        var unseenSpec = JsonSerializer.Deserialize<FeatureDesignSpecification>(unseenPanelJson)!;
        FeatureGraphPlan unseenPlan = FeatureDependencyResolver.Resolve(unseenSpec);
        Assert.IsTrue(unseenPlan.IsValid, string.Join("; ", unseenPlan.Errors));
        Assert.AreEqual(7, unseenPlan.ExecutionOrder.Count);

        // Additive/standalone body duplication + count=1 pattern + circular & rectangular pattern target_body resolution
        const string multiPatternJson = """
        {
          "schema_version": "2.0",
          "representation": "feature_graph",
          "status": "ready",
          "units": "mm",
          "features": [
            { "id": "boss", "type": "cylinder_solid", "parameters": { "origin": [20, 20, 0], "diameter": 12, "height": 10 } },
            { "id": "boss_lin", "type": "linear_pattern", "inputs": { "source": "boss" }, "parameters": { "direction": [1, 0, 0], "count": 3, "spacing": 25 } },
            { "id": "plate", "type": "box_solid", "parameters": { "length": 200, "width": 200, "height": 6 } },
            { "id": "seed_hole", "type": "hole", "inputs": { "body": "plate" }, "parameters": { "center": [40, 40], "diameter": 8, "through_all": true } },
            { "id": "rect_pat", "type": "rectangular_pattern", "inputs": { "body": "seed_hole", "seed_feature": "seed_hole" }, "parameters": { "count_x": 1, "spacing_x": 0, "count_y": 2, "spacing_y": 40 } },
            { "id": "circ_pat", "type": "circular_pattern", "inputs": { "body": "rect_pat", "seed_feature": "seed_hole" }, "parameters": { "center": [100, 100], "count": 4, "total_angle_deg": 360 } }
          ],
          "output_bodies": ["boss_lin", "circ_pat"]
        }
        """;
        var mpSpec = JsonSerializer.Deserialize<FeatureDesignSpecification>(multiPatternJson)!;
        FeatureGraphPlan mpPlan = FeatureDependencyResolver.Resolve(mpSpec);
        Assert.IsTrue(mpPlan.IsValid, string.Join("; ", mpPlan.Errors));
        Assert.AreEqual(6, mpPlan.ExecutionOrder.Count);
    }

    [TestMethod]
    public void Phase3MechanicalOperations_HelixSweepThreadsGearsAndAssemblies_ResolveAndComputeAccurately()
    {
        // 1. ISO 68-1 M10x1.5 metric thread formulas (Sections 14, 19, 20)
        var iso = MechanicalGeometryMath.ComputeIsoThread(10.0, 1.5);
        Assert.AreEqual(10.0, iso.MajorDiameterMm, 1e-6);
        Assert.AreEqual(10.0 - 0.64951905 * 1.5, iso.PitchDiameterMm, 1e-4);
        Assert.AreEqual(10.0 - 1.08253175 * 1.5, iso.MinorDiameterMm, 1e-4);

        // 2. Involute spur gear (Z=24, m=2.0, alpha=20 deg -> dp=48, do=52, db=48*cos(20))
        List<(double X, double Y)> gearPts = MechanicalGeometryMath.ComputeInvoluteGearPoints(2.0, 24, 20.0);
        Assert.IsTrue(gearPts.Count > 300);
        Assert.IsTrue(gearPts.Count <= FeatureResourceLimits.MaxGearProfileVertices);
        double maxR = gearPts.Max(p => Math.Sqrt(p.X * p.X + p.Y * p.Y));
        double minR = gearPts.Min(p => Math.Sqrt(p.X * p.X + p.Y * p.Y));
        Assert.AreEqual(26.0, maxR, 1e-4); // outside radius = 52 / 2
        Assert.AreEqual(21.5, minR, 1e-4); // root radius = (2 * (24 - 2.5)) / 2

        // 3. Detailed threaded bolt + sweep/helix + 4-body assembly dependency resolution
        const string phase3GraphJson = """
        {
          "schema_version": "2.0",
          "representation": "feature_graph",
          "status": "ready",
          "units": "mm",
          "material": "steel",
          "parameters": { "m": 2, "z": 24, "fw": 12, "bd": 12 },
          "features": [
            { "id": "gp", "type": "involute_gear_profile", "parameters": { "module": { "parameter_ref": "m" }, "tooth_count": 24, "pressure_angle_deg": 20 } },
            { "id": "ge", "type": "extrude", "inputs": { "profile": "gp" }, "parameters": { "distance": { "parameter_ref": "fw" } } },
            { "id": "gb", "type": "cylinder_solid", "parameters": { "origin": [0, 0, 0], "diameter": { "parameter_ref": "bd" }, "height": { "parameter_ref": "fw" } } },
            { "id": "gear_out", "type": "boolean_subtract", "inputs": { "target": "ge", "cutters": ["gb"] } },
            { "id": "hx", "type": "helix_path", "parameters": { "radius": 5.0, "pitch": 1.5, "height": 15.0 } },
            { "id": "prof", "type": "circle_profile", "parameters": { "diameter": 0.8 } },
            { "id": "sw_out", "type": "sweep", "inputs": { "profile": "prof", "path": "hx" } },
            { "id": "bolt_cyl", "type": "cylinder_solid", "parameters": { "diameter": 10.0, "height": 40.0 } },
            { "id": "bolt_th", "type": "external_thread", "inputs": { "body": "bolt_cyl" }, "parameters": { "nominal_diameter": 10.0, "pitch": 1.5, "threaded_length": 25.0, "detail_level": "detailed" } },
            { "id": "bolt_xform", "type": "transform", "inputs": { "body": "bolt_th" }, "parameters": { "translation": [50, 0, 0] } }
          ],
          "output_bodies": ["gear_out", "sw_out", "bolt_xform"]
        }
        """;
        var spec = JsonSerializer.Deserialize<FeatureDesignSpecification>(phase3GraphJson)!;
        FeatureGraphPlan plan = FeatureDependencyResolver.Resolve(spec);
        Assert.IsTrue(plan.IsValid, string.Join("; ", plan.Errors));
        Assert.AreEqual(10, plan.ExecutionOrder.Count);
    }

    [TestMethod]
    public void OpenFrontEnclosure_DirectionalHoles_AndMultiBodyPlan_ValidateTopologically()
    {
        const string encJson = """
        {
          "schema_version": "2.0",
          "representation": "feature_graph",
          "status": "ready",
          "name": "Electrical Enclosure Assembly",
          "units": "mm",
          "material": "steel",
          "parameters": {
            "cabinet_width": 500, "cabinet_depth": 250, "cabinet_height": 600, "wall_thickness": 2,
            "door_width": 490, "door_height": 590, "door_thickness": 2, "lock_hole_diameter": 22
          },
          "features": [
            { "id": "enclosure_cabinet", "type": "hollow_box", "parameters": { "origin": [0,0,0], "length": { "parameter_ref": "cabinet_width" }, "width": { "parameter_ref": "cabinet_depth" }, "height": { "parameter_ref": "cabinet_height" }, "wall_thickness": { "parameter_ref": "wall_thickness" }, "open_face": "front_y", "open_top": false } },
            { "id": "enclosure_door_blank", "type": "box_solid", "parameters": { "origin": [5,0,5], "length": { "parameter_ref": "door_width" }, "width": { "parameter_ref": "door_thickness" }, "height": { "parameter_ref": "door_height" } } },
            { "id": "enclosure_door", "type": "hole", "inputs": { "body": "enclosure_door_blank" }, "parameters": { "center": [450, 0, 300], "diameter": { "parameter_ref": "lock_hole_diameter" }, "direction": "y", "through_all": true } },
            { "id": "hinge_1_barrel", "type": "cylinder_solid", "parameters": { "center": [0, -5, 125], "diameter": 10, "height": 50 } },
            { "id": "hinge_1_cabinet_leaf", "type": "box_solid", "parameters": { "origin": [-2, -5, 125], "length": 2, "width": 20, "height": 50 } },
            { "id": "hinge_1_door_leaf", "type": "box_solid", "parameters": { "origin": [0, -2, 125], "length": 20, "width": 2, "height": 50 } },
            { "id": "hinge_1", "type": "boolean_union", "inputs": { "target": "hinge_1_barrel", "tools": ["hinge_1_cabinet_leaf", "hinge_1_door_leaf"] } }
          ],
          "output_bodies": ["enclosure_cabinet", "enclosure_door", "hinge_1"]
        }
        """;
        var spec = JsonSerializer.Deserialize<FeatureDesignSpecification>(encJson)!;
        FeatureGraphPlan plan = FeatureDependencyResolver.Resolve(spec);
        Assert.IsTrue(plan.IsValid, string.Join("; ", plan.Errors));
        Assert.AreEqual(7, plan.ExecutionOrder.Count);
        Assert.AreEqual(3, spec.OutputBodies.Count);
        foreach (FeatureDefinition f in spec.Features)
        {
            Assert.IsTrue(FeatureTypeRegistry.IsAllowlisted(f.Type), $"Missing operation '{f.Type}'.");
        }
    }

    [TestMethod]
    public void BearingHousing_Cylindrical_YAxis_ValidatesTopologically()
    {
        const string housingJson = """
        {
          "schema_version": "2.0",
          "representation": "feature_graph",
          "status": "ready",
          "name": "Bearing Housing",
          "units": "mm",
          "material": "steel",
          "parameters": {
            "base_length": 140,
            "base_width": 60,
            "base_thickness": 12,
            "housing_outer_diameter": 70,
            "housing_axial_depth": 50,
            "bore_diameter": 40,
            "bore_center_height": 42,
            "mounting_hole_diameter": 12
          },
          "features": [
            { "id": "base_plate", "type": "box_solid", "parameters": { "origin": [0, 0, 0], "length": { "parameter_ref": "base_length" }, "width": { "parameter_ref": "base_width" }, "height": { "parameter_ref": "base_thickness" } } },
            { "id": "housing_outer_raw", "type": "cylinder_solid", "parameters": { "origin": [0, 0, 0], "diameter": { "parameter_ref": "housing_outer_diameter" }, "height": { "parameter_ref": "housing_axial_depth" } } },
            { "id": "housing_outer_aligned", "type": "transform", "inputs": { "body": "housing_outer_raw" }, "parameters": { "rotation_deg": 90.0, "rotation_axis": [1, 0, 0], "translation": [70, 55, 42] } },
            { "id": "housing_union", "type": "boolean_union", "inputs": { "target": "base_plate", "tools": ["housing_outer_aligned"] } },
            { "id": "bore_cyl_raw", "type": "cylinder_solid", "parameters": { "origin": [0, 0, 0], "diameter": { "parameter_ref": "bore_diameter" }, "height": 54 } },
            { "id": "bore_cyl_y", "type": "transform", "inputs": { "body": "bore_cyl_raw" }, "parameters": { "rotation_deg": 90.0, "rotation_axis": [1, 0, 0], "translation": [70, 57, 42] } },
            { "id": "housing_bored", "type": "boolean_subtract", "inputs": { "target": "housing_union", "cutters": ["bore_cyl_y"] } },
            { "id": "mounting_holes", "type": "hole_pattern", "inputs": { "body": "housing_bored" }, "parameters": { "layout": "explicit_centers", "diameter": { "parameter_ref": "mounting_hole_diameter" }, "centers": [[20, 30, 0], [120, 30, 0]], "through_all": true } }
          ],
          "output_bodies": ["mounting_holes"]
        }
        """;
        var spec = JsonSerializer.Deserialize<FeatureDesignSpecification>(housingJson)!;
        FeatureGraphPlan plan = FeatureDependencyResolver.Resolve(spec);
        Assert.IsTrue(plan.IsValid, string.Join("; ", plan.Errors));
        Assert.AreEqual(8, plan.ExecutionOrder.Count);
        Assert.AreEqual("mounting_holes", plan.ExecutionOrder.Last());
    }

    [TestMethod]
    public void BooleanSubtract_CuttersAndCutterInputAliases_ValidatePlanSuccessfully()
    {
        const string cuttersJson = """
        {
          "schema_version": "2.0",
          "representation": "feature_graph",
          "status": "ready",
          "name": "Annular Circular Plate",
          "units": "mm",
          "material": "steel",
          "features": [
            { "id": "body_001", "type": "cylinder_solid", "parameters": { "radius": 80, "height": 12 } },
            { "id": "hole_001", "type": "cylinder_solid", "parameters": { "radius": 20, "height": 14 } },
            { "id": "plate_001", "type": "boolean_subtract", "inputs": { "target": "body_001", "cutters": ["hole_001"] } }
          ],
          "output_bodies": ["plate_001"]
        }
        """;
        const string singleCutterJson = """
        {
          "schema_version": "2.0",
          "representation": "feature_graph",
          "status": "ready",
          "name": "Single Cutter Circular Plate",
          "units": "mm",
          "material": "steel",
          "features": [
            { "id": "body_001", "type": "cylinder_solid", "parameters": { "radius": 80, "height": 12 } },
            { "id": "hole_001", "type": "cylinder_solid", "parameters": { "radius": 20, "height": 14 } },
            { "id": "plate_001", "type": "boolean_subtract", "inputs": { "target": "body_001", "cutter": "hole_001" } }
          ],
          "output_bodies": ["plate_001"]
        }
        """;

        foreach (string json in new[] { cuttersJson, singleCutterJson })
        {
            var spec = JsonSerializer.Deserialize<FeatureDesignSpecification>(json)!;
            FeatureGraphPlan plan = FeatureDependencyResolver.Resolve(spec);
            Assert.IsTrue(plan.IsValid, string.Join("; ", plan.Errors));
            CollectionAssert.AreEqual(new[] { "body_001", "hole_001", "plate_001" }, plan.ExecutionOrder.ToArray());

            FeatureDefinition boolFeat = spec.Features.Single(f => f.Id == "plate_001");
            var (targetId, toolIds) = FeatureParameterResolver.ResolveBooleanInputs(boolFeat);
            Assert.AreEqual("body_001", targetId);
            CollectionAssert.AreEqual(new[] { "hole_001" }, toolIds);
        }
    }

    [TestMethod]
    public void MD23_BooleanSubtractMissingToolOrCutter_RejectedByValidatePlan()
    {
        var spec = JsonSerializer.Deserialize<FeatureDesignSpecification>("""
        {
          "schema_version": "2.0",
          "representation": "feature_graph",
          "status": "ready",
          "units": "mm",
          "features": [
            { "id": "body_001", "type": "cylinder_solid", "parameters": { "radius": 80, "height": 12 } },
            { "id": "plate_001", "type": "boolean_subtract", "inputs": { "target": "body_001" } }
          ],
          "output_bodies": ["plate_001"]
        }
        """)!;

        FeatureGraphPlan plan = FeatureDependencyResolver.Resolve(spec);
        Assert.IsFalse(plan.IsValid);
        Assert.AreEqual("plate_001", plan.FailedFeatureId);
        Assert.IsTrue(plan.Errors.Any(e => e.Contains("tool/cutter", StringComparison.OrdinalIgnoreCase)));
    }

    [TestMethod]
    public void MD24_HolePatternMissingBodyDiameterOrEdgeOffset_RejectedByValidatePlan()
    {
        var spec = JsonSerializer.Deserialize<FeatureDesignSpecification>("""
        {
          "schema_version": "2.0",
          "representation": "feature_graph",
          "status": "ready",
          "units": "mm",
          "features": [
            { "id": "base_001", "type": "box_solid", "parameters": { "length": 100, "width": 80, "height": 10 } },
            { "id": "hole_pattern_001", "type": "hole_pattern", "inputs": {}, "parameters": {} }
          ],
          "output_bodies": ["hole_pattern_001"]
        }
        """)!;

        FeatureGraphPlan plan = FeatureDependencyResolver.Resolve(spec);
        Assert.IsFalse(plan.IsValid);
        string joined = string.Join(" | ", plan.Errors);
        Assert.IsTrue(joined.Contains("valid 'body'", StringComparison.OrdinalIgnoreCase));
        Assert.IsTrue(joined.Contains("'diameter'", StringComparison.OrdinalIgnoreCase));
        Assert.IsTrue(joined.Contains("'edge_offset'", StringComparison.OrdinalIgnoreCase));

        // With valid body but missing diameter & edge_offset -> rejected before CAD
        var missingParamsSpec = JsonSerializer.Deserialize<FeatureDesignSpecification>("""
        {
          "schema_version": "2.0",
          "representation": "feature_graph",
          "status": "ready",
          "units": "mm",
          "features": [
            { "id": "base_001", "type": "box_solid", "parameters": { "length": 100, "width": 80, "height": 10 } },
            { "id": "hole_pattern_001", "type": "hole_pattern", "inputs": { "body": "base_001" }, "parameters": {} }
          ],
          "output_bodies": ["hole_pattern_001"]
        }
        """)!;
        FeatureGraphPlan paramPlan = FeatureDependencyResolver.Resolve(missingParamsSpec);
        Assert.IsFalse(paramPlan.IsValid);
        string pJoined = string.Join(" | ", paramPlan.Errors);
        Assert.IsTrue(pJoined.Contains("'diameter'", StringComparison.OrdinalIgnoreCase));
        Assert.IsTrue(pJoined.Contains("'edge_offset'", StringComparison.OrdinalIgnoreCase));
    }

    [TestMethod]
    public void CircularFlangeAndHollowBox_FeatureGraphs_ValidateCleanly()
    {
        var flange = JsonSerializer.Deserialize<FeatureDesignSpecification>("""
        {
          "schema_version": "2.0",
          "representation": "feature_graph",
          "status": "ready",
          "units": "mm",
          "material": "steel",
          "features": [
            { "id": "flange_profile", "type": "circle_profile", "parameters": { "center": [0, 0, 0], "radius": 50 } },
            { "id": "flange_base", "type": "extrude", "inputs": { "profile": "flange_profile" }, "parameters": { "distance": 10, "direction": [0, 0, 1] } },
            { "id": "flange_bore", "type": "hole", "inputs": { "body": "flange_base" }, "parameters": { "center": [0, 0, 0], "diameter": 40, "through_all": true } },
            { "id": "flange_bolt_holes", "type": "hole_pattern", "inputs": { "body": "flange_bore" }, "parameters": { "layout": "explicit_centers", "diameter": 8, "centers": [[37.5, 0], [0, 37.5], [-37.5, 0], [0, -37.5]], "through_all": true } }
          ],
          "output_bodies": ["flange_bolt_holes"]
        }
        """)!;
        var box = JsonSerializer.Deserialize<FeatureDesignSpecification>("""
        {
          "schema_version": "2.0",
          "representation": "feature_graph",
          "status": "ready",
          "units": "mm",
          "material": "steel",
          "features": [
            { "id": "enclosure_001", "type": "hollow_box", "parameters": { "origin": [0, 0, 0], "length": 100, "width": 80, "height": 60, "wall_thickness": 3, "open_top": true } }
          ],
          "output_bodies": ["enclosure_001"]
        }
        """)!;

        Assert.IsTrue(FeatureDependencyResolver.Resolve(flange).IsValid);
        Assert.IsTrue(FeatureDependencyResolver.Resolve(box).IsValid);
    }

    [TestMethod]
    public void PreVenue_EnclosureAndBearingHousing_FeatureGraphs_ValidateCleanly()
    {
        var enclosure = JsonSerializer.Deserialize<FeatureDesignSpecification>("""
        {
          "schema_version": "2.0",
          "representation": "feature_graph",
          "status": "ready",
          "units": "mm",
          "material": "steel",
          "name": "Steel Electrical Enclosure Assembly",
          "features": [
            { "id": "cabinet_001", "type": "hollow_box", "parameters": { "origin": [0, 0, 0], "length": 500, "width": 250, "height": 600, "wall_thickness": 2, "open_front": true } },
            { "id": "door_blank_001", "type": "box_solid", "parameters": { "origin": [5, 0, 5], "length": 490, "width": 2, "height": 590 } },
            { "id": "door_001", "type": "hole", "inputs": { "body": "door_blank_001" }, "parameters": { "center": [40, 1, 300], "direction": [0, 1, 0], "diameter": 22, "through_all": true } },
            { "id": "hinge_001", "type": "cylinder_solid", "parameters": { "base_center": [500, -5, 125], "axis": [0, 0, 1], "radius": 5, "height": 50 } },
            { "id": "hinge_002", "type": "cylinder_solid", "parameters": { "base_center": [500, -5, 425], "axis": [0, 0, 1], "radius": 5, "height": 50 } }
          ],
          "output_bodies": ["cabinet_001", "door_001", "hinge_001", "hinge_002"]
        }
        """)!;

        FeatureGraphPlan encPlan = FeatureDependencyResolver.Resolve(enclosure);
        Assert.IsTrue(encPlan.IsValid, string.Join(" | ", encPlan.Errors));
        Assert.AreEqual(5, encPlan.ExecutionOrder.Count);

        var bearingHousing = JsonSerializer.Deserialize<FeatureDesignSpecification>("""
        {
          "schema_version": "2.0",
          "representation": "feature_graph",
          "status": "ready",
          "units": "mm",
          "material": "steel",
          "name": "Pillow-Block Bearing Housing",
          "features": [
            { "id": "bh_base", "type": "box_solid", "parameters": { "origin": [0, 0, 0], "length": 140, "width": 60, "height": 12 } },
            { "id": "bh_ring", "type": "cylinder_solid", "parameters": { "base_center": [70, 5, 42], "axis": [0, 1, 0], "radius": 35, "height": 50 } },
            { "id": "bh_union", "type": "boolean_union", "inputs": { "target": "bh_base", "tools": ["bh_ring"] } },
            { "id": "bh_bore", "type": "hole", "inputs": { "body": "bh_union" }, "parameters": { "start": [70, 0, 42], "direction": [0, 1, 0], "diameter": 40, "through_all": true } },
            { "id": "bh_holes", "type": "hole_pattern", "inputs": { "body": "bh_bore" }, "parameters": { "layout": "explicit_centers", "diameter": 12, "centers": [[20, 30], [120, 30]], "through_all": true } }
          ],
          "output_bodies": ["bh_holes"]
        }
        """)!;

        FeatureGraphPlan bhPlan = FeatureDependencyResolver.Resolve(bearingHousing);
        Assert.IsTrue(bhPlan.IsValid, string.Join(" | ", bhPlan.Errors));
        Assert.AreEqual(5, bhPlan.ExecutionOrder.Count);
    }
}
