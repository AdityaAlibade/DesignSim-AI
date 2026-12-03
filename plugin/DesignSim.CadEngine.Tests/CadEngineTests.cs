using System.Text.Json;
using DesignSim.CadEngine.Models;
using DesignSim.CadEngine.Services;
using DesignSim.CadEngine.Utilities;
using DesignSim.CadEngine.Validation;
using DesignSim.Core.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DesignSim.CadEngine.Tests;

[TestClass]
public sealed class CadEngineTests
{
    private const double VolTol = 1e-3;
    private readonly GeometryValidationService _validationService = new();

    private static DesignSpecification MakeSpec(
        string modelType,
        Action<DesignParameters> configure,
        string status = "ready",
        string units = "mm")
    {
        var parameters = new DesignParameters();
        configure(parameters);
        return new DesignSpecification
        {
            SchemaVersion = "1.0",
            Status = status,
            ModelType = modelType,
            Units = units,
            Material = "aluminium",
            Parameters = parameters,
        };
    }

    [TestMethod]
    public void TestA_ValidRectangularPlate_CalculatesExpectedVolume()
    {
        var spec = MakeSpec("rectangular_plate", p =>
        {
            p.Length = 100;
            p.Width = 60;
            p.Thickness = 5;
        });

        var (validation, plan) = CadSpecificationMapper.TryMap(spec);

        Assert.IsTrue(validation.IsValid);
        Assert.IsNotNull(plan);
        Assert.AreEqual(CadModelKind.RectangularPlate, plan.ModelKind);
        Assert.AreEqual(30_000.0, plan.ExpectedVolume, VolTol);
    }

    [TestMethod]
    public void TestB_ValidBox_CalculatesExpectedVolume()
    {
        var spec = MakeSpec("box", p =>
        {
            p.Length = 120;
            p.Width = 80;
            p.Thickness = 10;
        });

        var (validation, plan) = CadSpecificationMapper.TryMap(spec);

        Assert.IsTrue(validation.IsValid);
        Assert.IsNotNull(plan);
        Assert.AreEqual(CadModelKind.Box, plan.ModelKind);
        Assert.AreEqual(96_000.0, plan.ExpectedVolume, VolTol);
    }

    [TestMethod]
    public void TestC_DynamicPlateDimensions_NotHardcoded()
    {
        var spec = MakeSpec("rectangular_plate", p =>
        {
            p.Length = 145;
            p.Width = 92;
            p.Thickness = 7.5;
        });

        var (validation, plan) = CadSpecificationMapper.TryMap(spec);

        Assert.IsTrue(validation.IsValid);
        Assert.IsNotNull(plan?.RectangularPlate);
        Assert.AreEqual(145.0, plan.RectangularPlate.Length);
        Assert.AreEqual(92.0, plan.RectangularPlate.Width);
        Assert.AreEqual(7.5, plan.RectangularPlate.Thickness);
        Assert.AreEqual(100_050.0, plan.ExpectedVolume, VolTol);
    }

    [TestMethod]
    public void TestD_ValidCylinderByRadius_CalculatesExpectedVolume()
    {
        var spec = MakeSpec("cylinder", p =>
        {
            p.Radius = 20;
            p.Height = 50;
        });

        var (validation, plan) = CadSpecificationMapper.TryMap(spec);

        Assert.IsTrue(validation.IsValid);
        Assert.IsNotNull(plan?.Cylinder);
        Assert.AreEqual(20.0, plan.Cylinder.Radius);
        Assert.AreEqual(Math.PI * 400.0 * 50.0, plan.ExpectedVolume, VolTol);
    }

    [TestMethod]
    public void TestE_ValidCylinderByDiameter_ConvertsToRadiusCorrectly()
    {
        var spec = MakeSpec("cylinder", p =>
        {
            p.Diameter = 40;
            p.Height = 50;
        });

        var (validation, plan) = CadSpecificationMapper.TryMap(spec);

        Assert.IsTrue(validation.IsValid);
        Assert.IsNotNull(plan?.Cylinder);
        Assert.AreEqual(20.0, plan.Cylinder.Radius, 1e-6);
        Assert.AreEqual(Math.PI * 400.0 * 50.0, plan.ExpectedVolume, VolTol);
    }

    [TestMethod]
    public void TestF_ValidFourHoleMountingPlate_ResolvesCornersAndVolume()
    {
        var spec = MakeSpec("mounting_plate", p =>
        {
            p.Length = 100;
            p.Width = 60;
            p.Thickness = 5;
            p.HoleCount = 4;
            p.HoleDiameter = 8;
            p.EdgeOffset = 10;
        });

        var (validation, plan) = CadSpecificationMapper.TryMap(spec);

        Assert.IsTrue(validation.IsValid);
        Assert.IsNotNull(plan?.ResolvedHoles);
        Assert.AreEqual(4, plan.ResolvedHoles.Count);
        CollectionAssert.AreEquivalent(
            new[]
            {
                new Point2D(10, 10),
                new Point2D(90, 10),
                new Point2D(90, 50),
                new Point2D(10, 50),
            },
            plan.ResolvedHoles.ToArray());

        double expectedVol = 30_000.0 - (4.0 * Math.PI * 16.0 * 5.0);
        Assert.AreEqual(expectedVol, plan.ExpectedVolume, VolTol);
        Assert.AreEqual(28_994.6904, plan.ExpectedVolume, 1e-3);
    }

    [TestMethod]
    public void TestG_ValidMountingPlateZeroHoles_SucceedsWithZeroCutters()
    {
        var spec = MakeSpec("mounting_plate", p =>
        {
            p.Length = 100;
            p.Width = 60;
            p.Thickness = 5;
            p.HoleCount = 0;
        });

        var (validation, plan) = CadSpecificationMapper.TryMap(spec);

        Assert.IsTrue(validation.IsValid);
        Assert.IsNotNull(plan?.ResolvedHoles);
        Assert.AreEqual(0, plan.ResolvedHoles.Count);
        Assert.AreEqual(30_000.0, plan.ExpectedVolume, VolTol);
    }

    [TestMethod]
    public void TestH_ValidMountingPlateExplicitPositions_ResolvesCoordinatesAndVolume()
    {
        var spec = MakeSpec("mounting_plate", p =>
        {
            p.Length = 100;
            p.Width = 60;
            p.Thickness = 5;
            p.HoleCount = 2;
            p.HoleDiameter = 8;
            p.HolePositions = new List<HolePosition>
            {
                new() { X = 25, Y = 20 },
                new() { X = 75, Y = 40 },
            };
        });

        var (validation, plan) = CadSpecificationMapper.TryMap(spec);

        Assert.IsTrue(validation.IsValid);
        Assert.IsNotNull(plan?.ResolvedHoles);
        Assert.AreEqual(2, plan.ResolvedHoles.Count);
        double expected = 30_000.0 - (2.0 * Math.PI * 16.0 * 5.0);
        Assert.AreEqual(expected, plan.ExpectedVolume, VolTol);
    }

    [TestMethod]
    public void TestI_OverlappingTangentOrDuplicateExplicitHoles_AreRejected()
    {
        var overlapping = MakeSpec("mounting_plate", p =>
        {
            p.Length = 100;
            p.Width = 60;
            p.Thickness = 5;
            p.HoleCount = 2;
            p.HoleDiameter = 8;
            p.HolePositions = new List<HolePosition>
            {
                new() { X = 50, Y = 30 },
                new() { X = 54, Y = 30 },
            };
        });

        var resOverlap = _validationService.Validate(overlapping);
        Assert.IsFalse(resOverlap.IsValid);
        Assert.AreEqual(CadErrorCodes.InvalidHoleGeometry, resOverlap.ErrorCode);

        var duplicate = MakeSpec("mounting_plate", p =>
        {
            p.Length = 100;
            p.Width = 60;
            p.Thickness = 5;
            p.HoleCount = 2;
            p.HoleDiameter = 8;
            p.HolePositions = new List<HolePosition>
            {
                new() { X = 30, Y = 30 },
                new() { X = 30, Y = 30 },
            };
        });

        var resDup = _validationService.Validate(duplicate);
        Assert.IsFalse(resDup.IsValid);
        Assert.AreEqual(CadErrorCodes.InvalidHoleGeometry, resDup.ErrorCode);
    }

    [TestMethod]
    public void TestJ_ValidLBracket_CalculatesExactVolume()
    {
        var spec = MakeSpec("l_bracket", p =>
        {
            p.Length = 80;
            p.Width = 50;
            p.Height = 60;
            p.Thickness = 5;
        });

        var (validation, plan) = CadSpecificationMapper.TryMap(spec);

        Assert.IsTrue(validation.IsValid);
        Assert.IsNotNull(plan?.LBracket);
        Assert.AreEqual(CadModelKind.LBracket, plan.ModelKind);
        Assert.AreEqual(33_750.0, plan.ExpectedVolume, VolTol);
    }

    [TestMethod]
    public void TestK_InvalidLBracketThicknessGreaterOrEqualLength_IsRejected()
    {
        var spec = MakeSpec("l_bracket", p =>
        {
            p.Length = 80;
            p.Width = 50;
            p.Height = 60;
            p.Thickness = 80;
        });

        var validation = _validationService.Validate(spec);

        Assert.IsFalse(validation.IsValid);
        Assert.AreEqual(CadErrorCodes.InvalidDimensions, validation.ErrorCode);
    }

    [TestMethod]
    public void TestL_InvalidLBracketThicknessGreaterOrEqualHeight_IsRejected()
    {
        var spec = MakeSpec("l_bracket", p =>
        {
            p.Length = 80;
            p.Width = 50;
            p.Height = 60;
            p.Thickness = 60;
        });

        var validation = _validationService.Validate(spec);

        Assert.IsFalse(validation.IsValid);
        Assert.AreEqual(CadErrorCodes.InvalidDimensions, validation.ErrorCode);
    }

    [TestMethod]
    public void TestM_ZeroNegativeNaNOrInfinityDimensions_AreRejected()
    {
        var cases = new[]
        {
            MakeSpec("rectangular_plate", p => { p.Length = 0; p.Width = 60; p.Thickness = 5; }),
            MakeSpec("rectangular_plate", p => { p.Length = 100; p.Width = 60; p.Thickness = -5; }),
            MakeSpec("cylinder", p => { p.Radius = -10; p.Height = 20; }),
            MakeSpec("l_bracket", p => { p.Length = 80; p.Width = double.NaN; p.Height = 60; p.Thickness = 5; }),
            MakeSpec("cylinder", p => { p.Radius = 20; p.Height = double.PositiveInfinity; }),
        };

        foreach (var spec in cases)
        {
            var res = _validationService.Validate(spec);
            Assert.IsFalse(res.IsValid, $"Expected rejection for {spec.ModelType}");
            Assert.AreEqual(CadErrorCodes.InvalidDimensions, res.ErrorCode);
        }
    }

    [TestMethod]
    public void TestN_MissingRequiredParameters_AreRejectedWithMissingParametersCode()
    {
        var cases = new[]
        {
            MakeSpec("rectangular_plate", p => { p.Length = 100; p.Width = 60; }),
            MakeSpec("mounting_plate", p => { p.Length = 100; p.Width = 60; p.Thickness = 5; p.HoleCount = 4; p.EdgeOffset = 10; }),
            MakeSpec("cylinder", p => { p.Height = 50; }),
            MakeSpec("l_bracket", p => { p.Length = 80; p.Width = 50; p.Thickness = 5; }),
        };

        foreach (var spec in cases)
        {
            var res = _validationService.Validate(spec);
            Assert.IsFalse(res.IsValid);
            Assert.AreEqual(CadErrorCodes.MissingParameters, res.ErrorCode);
        }
    }

    [TestMethod]
    public void TestO_HolesOutsidePlateBoundary_AreRejected()
    {
        var explicitOutside = MakeSpec("mounting_plate", p =>
        {
            p.Length = 100;
            p.Width = 60;
            p.Thickness = 5;
            p.HoleCount = 1;
            p.HoleDiameter = 10;
            p.HolePositions = new List<HolePosition> { new() { X = 98, Y = 30 } };
        });

        Assert.AreEqual(CadErrorCodes.InvalidHoleGeometry, _validationService.Validate(explicitOutside).ErrorCode);

        var edgeOffsetTooSmall = MakeSpec("mounting_plate", p =>
        {
            p.Length = 100;
            p.Width = 60;
            p.Thickness = 5;
            p.HoleCount = 4;
            p.HoleDiameter = 8;
            p.EdgeOffset = 4; // radius == 4, touches boundary!
        });

        Assert.AreEqual(CadErrorCodes.InvalidHoleGeometry, _validationService.Validate(edgeOffsetTooSmall).ErrorCode);
    }

    [TestMethod]
    public void TestP_NonReadyStatus_IsRejectedWithInvalidStatusCode()
    {
        foreach (string status in new[] { "needs_clarification", "invalid", "unsupported", "error" })
        {
            var spec = MakeSpec("rectangular_plate", p =>
            {
                p.Length = 100;
                p.Width = 60;
                p.Thickness = 5;
            }, status: status);

            var res = _validationService.Validate(spec);
            Assert.IsFalse(res.IsValid);
            Assert.AreEqual(CadErrorCodes.InvalidStatus, res.ErrorCode);
        }
    }

    [TestMethod]
    public void TestQ_UnsupportedModelType_IsRejectedWithoutSubstitutingDefaults()
    {
        var spec = MakeSpec("turbine_blade", p => { p.Length = 100; p.Width = 50; p.Thickness = 10; });

        var res = _validationService.Validate(spec);

        Assert.IsFalse(res.IsValid);
        Assert.AreEqual(CadErrorCodes.UnsupportedModelType, res.ErrorCode);
    }

    [TestMethod]
    public void TestR_EdgeOffsetOverlapAtPlateCenter_IsRejected()
    {
        var spec = MakeSpec("mounting_plate", p =>
        {
            p.Length = 100;
            p.Width = 60;
            p.Thickness = 5;
            p.HoleCount = 4;
            p.HoleDiameter = 10;
            p.EdgeOffset = 26; // 2*26 + 10 = 62 > 60 width!
        });

        var res = _validationService.Validate(spec);

        Assert.IsFalse(res.IsValid);
        Assert.AreEqual(CadErrorCodes.InvalidHoleGeometry, res.ErrorCode);
    }

    [TestMethod]
    public void TestS_ConflictingCylinderRadiusAndDiameter_IsRejected()
    {
        var spec = MakeSpec("cylinder", p =>
        {
            p.Radius = 10;
            p.Diameter = 30;
            p.Height = 50;
        });

        var res = _validationService.Validate(spec);

        Assert.IsFalse(res.IsValid);
        Assert.AreEqual(CadErrorCodes.ConflictingParameters, res.ErrorCode);
    }

    [TestMethod]
    public void TestT_NonMillimetreUnitsRejected_AndPreNormalizedMillimetresAccepted()
    {
        foreach (string nonMm in new[] { "cm", "m", "in", "inch" })
        {
            var badUnit = MakeSpec("rectangular_plate", p =>
            {
                p.Length = 20;
                p.Width = 10;
                p.Thickness = 1;
            }, units: nonMm);

            var res = _validationService.Validate(badUnit);
            Assert.IsFalse(res.IsValid);
            Assert.AreEqual(CadErrorCodes.UnsupportedUnit, res.ErrorCode);
        }

        // Pre-normalized 20 cm = 200 mm, 10 cm = 100 mm, 0.5 in = 12.7 mm
        var normalized = MakeSpec("rectangular_plate", p =>
        {
            p.Length = 200;
            p.Width = 100;
            p.Thickness = 12.7;
        }, units: "mm");

        var (okRes, plan) = CadSpecificationMapper.TryMap(normalized);
        Assert.IsTrue(okRes.IsValid);
        Assert.IsNotNull(plan);
        Assert.AreEqual(254_000.0, plan.ExpectedVolume, VolTol);
    }

    [TestMethod]
    public void TestU_FlangeVolumeAndValidationRules()
    {
        var validFlange = MakeSpec("circular_flange", p =>
        {
            p.OuterDiameter = 100;
            p.InnerDiameter = 40;
            p.Thickness = 10;
            p.BoltHoleCount = 4;
            p.BoltHoleDiameter = 8;
            p.BoltCircleDiameter = 70;
        });

        var (okRes, plan) = CadSpecificationMapper.TryMap(validFlange);
        Assert.IsTrue(okRes.IsValid);
        Assert.IsNotNull(plan);
        Assert.AreEqual(CadModelKind.CircularFlange, plan.ModelKind);

        double expectedFlangeVol = (Math.PI * (2500.0 - 400.0) * 10.0) - (4.0 * Math.PI * 16.0 * 10.0);
        Assert.AreEqual(expectedFlangeVol, plan.ExpectedVolume, VolTol);

        // Bore exceeds outer diameter
        var badBore = MakeSpec("circular_flange", p =>
        {
            p.OuterDiameter = 80;
            p.InnerDiameter = 90;
            p.Thickness = 10;
        });

        var failBore = _validationService.Validate(badBore);
        Assert.IsFalse(failBore.IsValid);
        Assert.AreEqual(CadErrorCodes.InvalidDimensions, failBore.ErrorCode);

        // Bore intersects bolt circle
        var badBoltCircle = MakeSpec("circular_flange", p =>
        {
            p.OuterDiameter = 100;
            p.InnerDiameter = 40;
            p.Thickness = 10;
            p.BoltHoleCount = 4;
            p.BoltHoleDiameter = 8;
            p.BoltCircleDiameter = 44; // 44 - 8 = 36 <= 40 bore
        });

        var failRes = _validationService.Validate(badBoltCircle);
        Assert.IsFalse(failRes.IsValid);
        Assert.AreEqual(CadErrorCodes.InvalidHoleGeometry, failRes.ErrorCode);
    }

    [TestMethod]
    public void TestV_ResourceLimitsAndThinWallWarnings()
    {
        var hugeSpec = MakeSpec("box", p =>
        {
            p.Length = GeometryLimits.MaxDimensionMm + 1.0;
            p.Width = 100;
            p.Thickness = 10;
        });

        var hugeRes = _validationService.Validate(hugeSpec);
        Assert.IsFalse(hugeRes.IsValid);
        Assert.AreEqual(CadErrorCodes.ResourceLimitExceeded, hugeRes.ErrorCode);

        var manyHolesSpec = MakeSpec("mounting_plate", p =>
        {
            p.Length = 1000;
            p.Width = 1000;
            p.Thickness = 10;
            p.HoleCount = GeometryLimits.MaxHoleCount + 1;
            p.HoleDiameter = 5;
        });

        var manyRes = _validationService.Validate(manyHolesSpec);
        Assert.IsFalse(manyRes.IsValid);
        Assert.AreEqual(CadErrorCodes.ResourceLimitExceeded, manyRes.ErrorCode);

        var thinSpec = MakeSpec("rectangular_plate", p =>
        {
            p.Length = 100;
            p.Width = 60;
            p.Thickness = 0.25;
        });

        var thinRes = _validationService.Validate(thinSpec);
        Assert.IsTrue(thinRes.IsValid);
        Assert.IsTrue(thinRes.Warnings.Count > 0);
    }

    [TestMethod]
    public void TestW_JsonContractDeserialization_MapsEndToEndToPlan()
    {
        const string json = """
        {
          "schema_version": "1.0",
          "status": "ready",
          "model_type": "l_bracket",
          "units": "mm",
          "parameters": {
            "length": 80,
            "width": 50,
            "height": 60,
            "thickness": 5
          },
          "material": "steel",
          "missing_parameters": [],
          "clarification_questions": []
        }
        """;

        var spec = JsonSerializer.Deserialize<DesignSpecification>(json);
        var (res, plan) = CadSpecificationMapper.TryMap(spec);

        Assert.IsTrue(res.IsValid);
        Assert.IsNotNull(plan);
        Assert.AreEqual(33_750.0, plan.ExpectedVolume, VolTol);
    }

    [TestMethod]
    public void TestX_SharedRepoFixtures_MatchPythonContractAndVolumes()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "contracts")))
        {
            dir = Directory.GetParent(dir)?.FullName;
        }
        Assert.IsNotNull(dir, "Could not locate DesignSim-AI repository root containing 'contracts/'.");
        string repoRoot = dir!;

        string mpJson = File.ReadAllText(Path.Combine(repoRoot, "contracts", "examples", "mounting_plate.json"));
        var mpSpec = JsonSerializer.Deserialize<DesignSpecification>(mpJson);
        var (mpVal, mpPlan) = CadSpecificationMapper.TryMap(mpSpec);
        Assert.IsTrue(mpVal.IsValid);
        Assert.IsNotNull(mpPlan);
        Assert.AreEqual(28_994.690351, mpPlan.ExpectedVolume, VolTol);

        string plateJson = File.ReadAllText(Path.Combine(repoRoot, "test-data", "backend", "valid_rectangular_plate.json"));
        var plateSpec = JsonSerializer.Deserialize<DesignSpecification>(plateJson);
        var (plateVal, platePlan) = CadSpecificationMapper.TryMap(plateSpec);
        Assert.IsTrue(plateVal.IsValid);
        Assert.IsNotNull(platePlan);
        Assert.AreEqual(30_000.0, platePlan.ExpectedVolume, VolTol);

        string cylJson = File.ReadAllText(Path.Combine(repoRoot, "test-data", "backend", "valid_cylinder.json"));
        var cylSpec = JsonSerializer.Deserialize<DesignSpecification>(cylJson);
        var (cylVal, cylPlan) = CadSpecificationMapper.TryMap(cylSpec);
        Assert.IsTrue(cylVal.IsValid);
        Assert.IsNotNull(cylPlan);
        Assert.AreEqual(62_831.853072, cylPlan.ExpectedVolume, VolTol);

        string clarJson = File.ReadAllText(Path.Combine(repoRoot, "contracts", "examples", "clarification_response.json"));
        var clarSpec = JsonSerializer.Deserialize<DesignSpecification>(clarJson);
        var clarVal = _validationService.Validate(clarSpec);
        Assert.IsFalse(clarVal.IsValid);
        Assert.AreEqual(CadErrorCodes.InvalidStatus, clarVal.ErrorCode);
    }
}
