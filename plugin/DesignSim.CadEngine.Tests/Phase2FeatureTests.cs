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
        Assert.AreEqual(25, count);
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
}
