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

    [TestMethod]
    public void TestY_MountingPlateModificationCases_ABCD()
    {
        // Case A: Thickness 5 -> 8 mm (46391.5045614 mm^3)
        var caseA = MakeSpec("mounting_plate", p =>
        {
            p.Length = 100; p.Width = 60; p.Thickness = 8;
            p.HoleCount = 4; p.HoleDiameter = 8; p.EdgeOffset = 10;
        });
        var (valA, planA) = CadSpecificationMapper.TryMap(caseA);
        Assert.IsTrue(valA.IsValid && planA is not null);
        Assert.AreEqual(46_391.5045614, planA!.ExpectedVolume, VolTol);

        // Case B: Hole diameter 8 -> 10 mm (28429.2036732 mm^3)
        var caseB = MakeSpec("mounting_plate", p =>
        {
            p.Length = 100; p.Width = 60; p.Thickness = 5;
            p.HoleCount = 4; p.HoleDiameter = 10; p.EdgeOffset = 10;
        });
        var (valB, planB) = CadSpecificationMapper.TryMap(caseB);
        Assert.IsTrue(valB.IsValid && planB is not null);
        Assert.AreEqual(28_429.2036732, planB!.ExpectedVolume, VolTol);

        // Case C: Length 100 -> 150 mm (43994.6903509 mm^3, corners (10,10),(140,10),(140,50),(10,50))
        var caseC = MakeSpec("mounting_plate", p =>
        {
            p.Length = 150; p.Width = 60; p.Thickness = 5;
            p.HoleCount = 4; p.HoleDiameter = 8; p.EdgeOffset = 10;
        });
        var (valC, planC) = CadSpecificationMapper.TryMap(caseC);
        Assert.IsTrue(valC.IsValid && planC?.ResolvedHoles is not null);
        Assert.AreEqual(43_994.6903509, planC!.ExpectedVolume, VolTol);
        CollectionAssert.AreEquivalent(
            new[] { new Point2D(10, 10), new Point2D(140, 10), new Point2D(140, 50), new Point2D(10, 50) },
            planC.ResolvedHoles!.ToArray());

        // Case D: Invalid hole_diameter=30 with edge_offset=5 -> rejected
        var caseD = MakeSpec("mounting_plate", p =>
        {
            p.Length = 100; p.Width = 60; p.Thickness = 5;
            p.HoleCount = 4; p.HoleDiameter = 30; p.EdgeOffset = 5;
        });
        var valD = _validationService.Validate(caseD);
        Assert.IsFalse(valD.IsValid);
        Assert.AreEqual(CadErrorCodes.InvalidHoleGeometry, valD.ErrorCode);
    }

    [TestMethod]
    public void TestZ_AllShapeReferenceAndModifiedReferenceVolumesMatchFormulae()
    {
        // Rectangular plate 135x75x7 -> 70875 mm^3
        var (_, regenPlate) = CadSpecificationMapper.TryMap(MakeSpec("rectangular_plate", p =>
        { p.Length = 135; p.Width = 75; p.Thickness = 7; }));
        Assert.AreEqual(70_875.0, regenPlate!.ExpectedVolume, VolTol);

        // Box 100x60x40 -> 240000; modified height=50 -> 300000 mm^3
        var (_, boxOrig) = CadSpecificationMapper.TryMap(MakeSpec("box", p =>
        { p.Length = 100; p.Width = 60; p.Height = 40; }));
        var (_, boxMod) = CadSpecificationMapper.TryMap(MakeSpec("box", p =>
        { p.Length = 100; p.Width = 60; p.Height = 50; }));
        Assert.AreEqual(240_000.0, boxOrig!.ExpectedVolume, VolTol);
        Assert.AreEqual(300_000.0, boxMod!.ExpectedVolume, VolTol);

        // Cylinder R=20, H=50 -> 62831.8530718; H=75 -> 94247.7796077 mm^3
        var (_, cylOrig) = CadSpecificationMapper.TryMap(MakeSpec("cylinder", p => { p.Radius = 20; p.Height = 50; }));
        var (_, cylMod) = CadSpecificationMapper.TryMap(MakeSpec("cylinder", p => { p.Radius = 20; p.Height = 75; }));
        Assert.AreEqual(62_831.8530718, cylOrig!.ExpectedVolume, VolTol);
        Assert.AreEqual(94_247.7796077, cylMod!.ExpectedVolume, VolTol);

        // L-bracket 80x50x60 t=5 -> 33750; t=8 -> 52800 mm^3
        var (_, lbMod) = CadSpecificationMapper.TryMap(MakeSpec("l_bracket", p =>
        { p.Length = 80; p.Width = 50; p.Height = 60; p.Thickness = 8; }));
        Assert.AreEqual(52_800.0, lbMod!.ExpectedVolume, VolTol);

        // Circular flange OD=100, ID=40, t=10, 4x8 @ PCD=70 -> 63962.8264286 mm^3
        var (_, flangeRef) = CadSpecificationMapper.TryMap(MakeSpec("circular_flange", p =>
        {
            p.OuterDiameter = 100; p.InnerDiameter = 40; p.Thickness = 10;
            p.BoltHoleCount = 4; p.BoltHoleDiameter = 8; p.BoltCircleDiameter = 70;
        }));
        Assert.AreEqual(63_962.8264286, flangeRef!.ExpectedVolume, VolTol);
    }

    [TestMethod]
    public void TestZA_ExplicitHolePositionsPreservedAndBoundaryViolationsRejected()
    {
        var holes = new List<HolePosition> { new() { X = 20, Y = 20 }, new() { X = 80, Y = 40 } };
        var valid = MakeSpec("mounting_plate", p =>
        {
            p.Length = 100; p.Width = 60; p.Thickness = 8;
            p.HoleCount = 2; p.HoleDiameter = 8; p.HolePositions = holes;
        });
        var (_, plan) = CadSpecificationMapper.TryMap(valid);
        Assert.IsNotNull(plan?.ResolvedHoles);
        Assert.AreEqual(20.0, plan!.ResolvedHoles![0].X);
        Assert.AreEqual(80.0, plan.ResolvedHoles[1].X);

        // Shrinking plate length below explicit hole coordinate rejects instead of relocating
        var shrunk = MakeSpec("mounting_plate", p =>
        {
            p.Length = 60; p.Width = 60; p.Thickness = 8;
            p.HoleCount = 2; p.HoleDiameter = 8; p.HolePositions = holes;
        });
        Assert.AreEqual(CadErrorCodes.InvalidHoleGeometry, _validationService.Validate(shrunk).ErrorCode);

        // Mismatched hole_count vs explicit count rejected
        var mismatched = MakeSpec("mounting_plate", p =>
        {
            p.Length = 100; p.Width = 60; p.Thickness = 5;
            p.HoleCount = 4; p.HoleDiameter = 8; p.HolePositions = holes;
        });
        Assert.AreEqual(CadErrorCodes.ConflictingParameters, _validationService.Validate(mismatched).ErrorCode);
    }

    [TestMethod]
    public void TestZB_FlangeMissingBoltParametersAndAdjacentHoleOverlapRejected()
    {
        var missingPcd = MakeSpec("circular_flange", p =>
        {
            p.OuterDiameter = 100; p.InnerDiameter = 40; p.Thickness = 10;
            p.BoltHoleCount = 4; p.BoltHoleDiameter = 8;
        });
        Assert.AreEqual(CadErrorCodes.MissingParameters, _validationService.Validate(missingPcd).ErrorCode);

        var overlappingBolts = MakeSpec("circular_flange", p =>
        {
            p.OuterDiameter = 120; p.InnerDiameter = 30; p.Thickness = 10;
            p.BoltHoleCount = 12; p.BoltHoleDiameter = 20; p.BoltCircleDiameter = 60;
        });
        Assert.AreEqual(CadErrorCodes.InvalidHoleGeometry, _validationService.Validate(overlappingBolts).ErrorCode);
    }

    [TestMethod]
    public void TestZC_PlacementValidationTransformAndMatrixChecks()
    {
        var rigid = PlacementTransform.Rigid(new Point3D(100, 200, 5), rotationZDegrees: 90.0);
        PlacementValidator.Validate(rigid);
        Point3D transformed = PlacementValidator.TransformPoint(new Point3D(10, 0, 0), rigid);
        Assert.AreEqual(100.0, transformed.X, 1e-6);
        Assert.AreEqual(210.0, transformed.Y, 1e-6);
        Assert.AreEqual(5.0, transformed.Z, 1e-6);

        // Reject unsupported scale & mirroring
        Assert.ThrowsException<InvalidOperationException>(() =>
            PlacementValidator.Validate(new PlacementTransform(new Point3D(0, 0, 0), 0, 2.0, 2.0, 2.0, false)));
        Assert.ThrowsException<InvalidOperationException>(() =>
            PlacementValidator.Validate(new PlacementTransform(new Point3D(0, 0, 0), 0, 1.0, 1.0, 1.0, IsMirrored: true)));

        // Rigid proper matrix checks (rotation 90 deg + translation vs mirrored det = -1 vs scaled)
        double[] valid90 =
        {
            0, -1, 0, 15,
            1,  0, 0, 25,
            0,  0, 1, 0,
            0,  0, 0, 1
        };
        double[] mirrored =
        {
            -1, 0, 0, 0,
             0, 1, 0, 0,
             0, 0, 1, 0,
             0, 0, 0, 1
        };
        double[] scaled =
        {
            2, 0, 0, 0,
            0, 2, 0, 0,
            0, 0, 2, 0,
            0, 0, 0, 1
        };
        Assert.IsTrue(PlacementValidator.IsRigidProperTransformMatrix(valid90));
        Assert.IsFalse(PlacementValidator.IsRigidProperTransformMatrix(mirrored));
        Assert.IsFalse(PlacementValidator.IsRigidProperTransformMatrix(scaled));

        // Centroid metadata serialization + drift detection
        var centroid = new Point3D(50.25, 30.5, 2.5);
        string meta = PlacementValidator.SerializeCentroidMetadata(centroid, revision: 3, designId: "mp-1");
        bool parsed = PlacementValidator.TryParseCentroidMetadata(meta, out Point3D decoded, out int rev);
        Assert.IsTrue(parsed);
        Assert.AreEqual(3, rev);
        Assert.AreEqual(50.25, decoded.X, 1e-9);
        Assert.AreEqual(30.5, decoded.Y, 1e-9);
        Assert.AreEqual(2.5, decoded.Z, 1e-9);

        Point3D delta = PlacementValidator.ComputeTranslationDelta(new Point3D(250.25, 130.5, 2.5), decoded);
        Assert.AreEqual(200.0, delta.X, 1e-9);
        Assert.AreEqual(100.0, delta.Y, 1e-9);
        Assert.IsTrue(PlacementValidator.HasSignificantVolumeDrift(60000.0, 30000.0));
        Assert.IsFalse(PlacementValidator.HasSignificantVolumeDrift(30005.0, 30000.0));
    }

    [TestMethod]
    public void TestZD_HostIndependentAtomicRegenerationGuardsAndRollback()
    {
        var validSpec = MakeSpec("rectangular_plate", p => { p.Length = 100; p.Width = 60; p.Thickness = 5; });
        var sim = new HostIndependentAtomicRegenerator();

        // Unsupported placement transform rejected before any document/entity state change
        var badScale = sim.Regenerate(
            "doc-1",
            validSpec,
            previousEntityId: null,
            new CadGenerationOptions(Placement: new PlacementTransform(new Point3D(0, 0, 0), 0, 1.5, 1.5, 1.5)));
        Assert.IsFalse(badScale.Success);
        Assert.AreEqual(CadErrorCodes.UnsupportedPlacementTransform, badScale.ErrorCode);

        // Initial generation
        var r1 = sim.Generate("doc-1", validSpec);
        Assert.IsTrue(r1.Success);
        Assert.AreEqual("(1)", r1.EntityId);
        Assert.AreEqual(1, r1.Revision);

        // Invalid specification rejected without altering tracked solid
        var badSpec = MakeSpec("rectangular_plate", p => { p.Length = -10; p.Width = 60; p.Thickness = 5; });
        var rBad = sim.Regenerate("doc-1", badSpec, r1.EntityId);
        Assert.IsFalse(rBad.Success);
        Assert.IsTrue(sim.EntityExists("doc-1", r1.EntityId));

        // Simulated Boolean / transaction rollback preserves original solid
        sim.FailNextTransaction = true;
        var updatedSpec = MakeSpec("rectangular_plate", p => { p.Length = 135; p.Width = 75; p.Thickness = 7; });
        var rFailTx = sim.Regenerate("doc-1", updatedSpec, r1.EntityId);
        Assert.IsFalse(rFailTx.Success);
        Assert.AreEqual(CadErrorCodes.TransactionFailed, rFailTx.ErrorCode);
        Assert.IsTrue(sim.EntityExists("doc-1", r1.EntityId));

        // Wrong document rejected cleanly
        var rWrongDoc = sim.Regenerate("doc-2", updatedSpec, r1.EntityId);
        Assert.IsFalse(rWrongDoc.Success);
        Assert.AreEqual(CadErrorCodes.WrongDocument, rWrongDoc.ErrorCode);

        // Missing/deleted entity rejected when AllowMissingEntityRecovery=false
        var rMissing = sim.Regenerate("doc-1", updatedSpec, "(999)");
        Assert.IsFalse(rMissing.Success);
        Assert.AreEqual(CadErrorCodes.MissingEntity, rMissing.ErrorCode);

        // Valid regeneration replaces old entity atomically & increments revision
        var rOk = sim.Regenerate("doc-1", updatedSpec, r1.EntityId);
        Assert.IsTrue(rOk.Success);
        Assert.AreEqual(r1.EntityId, rOk.PreviousEntityId);
        Assert.AreNotEqual(r1.EntityId, rOk.EntityId);
        Assert.IsFalse(sim.EntityExists("doc-1", r1.EntityId));
        Assert.IsTrue(sim.EntityExists("doc-1", rOk.EntityId));
        Assert.AreEqual(70_875.0, rOk.ExpectedVolume!.Value, VolTol);
    }

    [TestMethod]
    public void TestZE_Day4SharedFixtures_AllValidAndInvalidShapesMatchReferenceExpectations()
    {
        string repoRoot = LocateRepoRoot();
        string fixturePath = Path.Combine(repoRoot, "test-data", "cad", "day4_geometry_fixtures.json");
        Assert.IsTrue(File.Exists(fixturePath), $"Missing shared fixture file: {fixturePath}");

        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(fixturePath));
        JsonElement fixtures = doc.RootElement.GetProperty("fixtures");
        int fixtureCount = 0;

        foreach (JsonProperty entry in fixtures.EnumerateObject())
        {
            fixtureCount++;
            JsonElement obj = entry.Value;
            bool expectedValid = obj.GetProperty("expected_valid").GetBoolean();
            var spec = JsonSerializer.Deserialize<DesignSpecification>(obj.GetProperty("specification").GetRawText());
            Assert.IsNotNull(spec, $"Failed to deserialize fixture '{entry.Name}'.");

            var (validation, plan) = CadSpecificationMapper.TryMap(spec);

            if (!expectedValid)
            {
                Assert.IsFalse(validation.IsValid, $"Invalid fixture '{entry.Name}' unexpectedly passed.");
                if (obj.TryGetProperty("expected_error_code", out JsonElement errEl))
                {
                    Assert.AreEqual(errEl.GetString(), validation.ErrorCode, $"Unexpected error code for '{entry.Name}'.");
                }
                continue;
            }

            Assert.IsTrue(validation.IsValid, $"Valid fixture '{entry.Name}' failed: {validation.ErrorMessage}");
            Assert.IsNotNull(plan);

            if (obj.TryGetProperty("expected_volume_mm3", out JsonElement volEl))
            {
                Assert.AreEqual(volEl.GetDouble(), plan.ExpectedVolume, 1e-4, $"Volume mismatch for '{entry.Name}'.");
            }

            if (obj.TryGetProperty("expected_mass_grams", out JsonElement massEl) &&
                string.Equals(spec.Material, "aluminium", StringComparison.OrdinalIgnoreCase))
            {
                // Independent aluminium mass check at 2700 kg/m^3 (= 2.7e-3 g/mm^3)
                double calcMassGrams = plan.ExpectedVolume * 2700.0 * 1e-6;
                Assert.AreEqual(massEl.GetDouble(), calcMassGrams, 1e-4, $"Mass mismatch for '{entry.Name}'.");
            }

            if (obj.TryGetProperty("expected_hole_centers", out JsonElement holesEl))
            {
                Assert.IsNotNull(plan.ResolvedHoles, $"Expected resolved holes for '{entry.Name}'.");
                Assert.AreEqual(holesEl.GetArrayLength(), plan.ResolvedHoles.Count);
                for (int i = 0; i < holesEl.GetArrayLength(); i++)
                {
                    Assert.AreEqual(holesEl[i].GetProperty("x").GetDouble(), plan.ResolvedHoles[i].X, 1e-4);
                    Assert.AreEqual(holesEl[i].GetProperty("y").GetDouble(), plan.ResolvedHoles[i].Y, 1e-4);
                }
            }
        }

        Assert.IsTrue(fixtureCount >= 12, $"Expected at least 12 Day 4 fixtures, verified {fixtureCount}.");
    }

    [TestMethod]
    public void TestZF_DrawingUnitsAndVolumeVerificationTolerances()
    {
        var mmResult = DrawingUnitValidator.ValidateUnitName("mm");
        Assert.IsTrue(mmResult.IsValid);
        Assert.AreEqual(0, mmResult.Warnings.Count);

        var unitlessWarn = DrawingUnitValidator.ValidateUnitName("Unitless", allowUnitless: true);
        Assert.IsTrue(unitlessWarn.IsValid);
        Assert.AreEqual(1, unitlessWarn.Warnings.Count);

        var unitlessStrict = DrawingUnitValidator.ValidateUnitName("Unitless", allowUnitless: false);
        Assert.IsFalse(unitlessStrict.IsValid);
        Assert.AreEqual(CadErrorCodes.UnsupportedUnit, unitlessStrict.ErrorCode);

        var inchesBlocked = DrawingUnitValidator.ValidateUnitName("Inches");
        Assert.IsFalse(inchesBlocked.IsValid);
        Assert.AreEqual(CadErrorCodes.UnsupportedUnit, inchesBlocked.ErrorCode);

        var metersBlocked = DrawingUnitValidator.ValidateUnitName("Meters");
        Assert.IsFalse(metersBlocked.IsValid);
        Assert.AreEqual(CadErrorCodes.UnsupportedUnit, metersBlocked.ErrorCode);

        // Suggested 0.01 mm^3 / 0.001% tolerance policy checks
        Assert.IsTrue(GeometryLimits.IsWithinVerificationVolumeTolerance(28994.695, 28994.6903509));
        Assert.IsFalse(GeometryLimits.IsWithinVerificationVolumeTolerance(28995.5, 28994.6903509));
        Assert.IsTrue(GeometryLimits.IsWithinVerificationVolumeTolerance(240002.0, 240000.0)); // <= 2.4 mm^3 (0.001%)
        Assert.IsFalse(GeometryLimits.IsWithinVerificationVolumeTolerance(240005.0, 240000.0));
    }

    [TestMethod]
    public void TestZG_HoleLayoutResolverClearanceWarningsAndConflictCases()
    {
        // Tight edge clearance (< 1.5 mm) still valid but triggers manufacturing warning
        var tightEdge = MakeSpec("mounting_plate", p =>
        {
            p.Length = 100; p.Width = 60; p.Thickness = 5;
            p.HoleDiameter = 8; p.HoleCount = 1;
            p.HolePositions = new List<HolePosition> { new() { X = 5.0, Y = 30.0 } }; // 5 - 4 = 1.0 mm < 1.5 mm
        });
        var (tightVal, _) = CadSpecificationMapper.TryMap(tightEdge);
        Assert.IsTrue(tightVal.IsValid);
        Assert.IsTrue(tightVal.Warnings.Any(w => w.Contains("edge clearance", StringComparison.OrdinalIgnoreCase)));

        // Both explicit hole_positions and edge_offset triggers precedence warning and keeps explicit coordinates
        var bothSpec = MakeSpec("mounting_plate", p =>
        {
            p.Length = 100; p.Width = 60; p.Thickness = 5;
            p.HoleDiameter = 8; p.HoleCount = 4; p.EdgeOffset = 10;
            p.HolePositions = new List<HolePosition>
            {
                new() { X = 15, Y = 15 },
                new() { X = 75, Y = 10 },
                new() { X = 40, Y = 45 },
                new() { X = 85, Y = 45 },
            };
        });
        var (bothVal, bothPlan) = CadSpecificationMapper.TryMap(bothSpec);
        Assert.IsTrue(bothVal.IsValid);
        Assert.IsTrue(bothVal.Warnings.Any(w => w.Contains("edge_offset", StringComparison.OrdinalIgnoreCase)));
        Assert.AreEqual(15.0, bothPlan!.ResolvedHoles![0].X, 1e-6);

        // Non-null empty hole_positions with hole_count=4 must fail rather than falling back to corners
        var emptyListConflict = MakeSpec("mounting_plate", p =>
        {
            p.Length = 100; p.Width = 60; p.Thickness = 5;
            p.HoleDiameter = 8; p.HoleCount = 4; p.EdgeOffset = 10;
            p.HolePositions = new List<HolePosition>();
        });
        var (emptyConflictVal, _) = CadSpecificationMapper.TryMap(emptyListConflict);
        Assert.IsFalse(emptyConflictVal.IsValid);
        Assert.AreEqual(CadErrorCodes.ConflictingParameters, emptyConflictVal.ErrorCode);

        // Reference Flange PCD 75 mm gives exact 90-degree bolt centers
        var flangeCenters = HoleLayoutResolver.ResolveFlangeBoltCenters(
            new FlangeParameters(new Point3D(0, 0, 0), 100, 40, 10, 4, 8, 75));
        Assert.AreEqual(4, flangeCenters.Count);
        Assert.AreEqual(37.5, flangeCenters[0].X, 1e-6);
        Assert.AreEqual(0.0, flangeCenters[0].Y, 1e-6);
        Assert.AreEqual(0.0, flangeCenters[1].X, 1e-6);
        Assert.AreEqual(37.5, flangeCenters[1].Y, 1e-6);
        Assert.AreEqual(-37.5, flangeCenters[2].X, 1e-6);
        Assert.AreEqual(0.0, flangeCenters[3].X, 1e-6);
        Assert.AreEqual(-37.5, flangeCenters[3].Y, 1e-6);
    }

    [TestMethod]
    public void TestZH_TransformationRotationPreservationAndOutOfPlaneDetection()
    {
        // Plate rotated 45 degrees about Z and translated by (200, 150, 10)
        var initialPlacement = PlacementTransform.Rigid(new Point3D(200, 150, 10), rotationZDegrees: 45.0);
        var canonicalCentroid = new Point3D(50, 30, 2.5);
        Point3D placedCentroid = PlacementValidator.TransformPoint(canonicalCentroid, initialPlacement);

        // User then moves the solid +50 in X and +25 in Y cleanly via AutoCAD MOVE
        var movedActualCentroid = new Point3D(placedCentroid.X + 50.0, placedCentroid.Y + 25.0, placedCentroid.Z);
        PlacementTransform recovered = PlacementValidator.ResolvePreservedPlacement(
            canonicalCentroid,
            initialPlacement,
            movedActualCentroid);

        Assert.AreEqual(45.0, recovered.RotationZDegrees, 1e-6);
        Assert.AreEqual(250.0, recovered.Translation.X, 1e-6);
        Assert.AreEqual(175.0, recovered.Translation.Y, 1e-6);
        Assert.AreEqual(10.0, recovered.Translation.Z, 1e-6);

        // Transform hole centers along with plate
        var holes = new[] { new Point2D(10, 10), new Point2D(90, 10) };
        IReadOnlyList<Point3D> worldHoles = PlacementValidator.TransformHolePositions(
            holes,
            PlacementTransform.Rigid(new Point3D(100, 50, 0), rotationZDegrees: 90.0));
        Assert.AreEqual(90.0, worldHoles[0].X, 1e-6);
        Assert.AreEqual(60.0, worldHoles[0].Y, 1e-6);
        Assert.AreEqual(90.0, worldHoles[1].X, 1e-6);
        Assert.AreEqual(140.0, worldHoles[1].Y, 1e-6);

        // Out-of-plane 3D tilt detection via Z extent change
        Assert.IsTrue(PlacementValidator.HasSignificantZExtentChange(60.0, 5.0));
        Assert.IsFalse(PlacementValidator.HasSignificantZExtentChange(5.001, 5.0));

        // Full metadata roundtrip
        string meta = PlacementValidator.SerializePlacementMetadata(
            canonicalCentroid,
            recovered,
            revision: 4,
            designId: "plate-99",
            material: "steel",
            geometrySignature: "type=mounting_plate|length=100",
            expectedExtentZ: 8.0);
        Assert.IsTrue(PlacementValidator.TryParsePlacementMetadata(
            meta,
            out Point3D cOut,
            out PlacementTransform pOut,
            out int revOut,
            out string? idOut,
            out string matOut,
            out string sigOut,
            out double bzOut));
        Assert.AreEqual(50.0, cOut.X, 1e-9);
        Assert.AreEqual(45.0, pOut.RotationZDegrees, 1e-9);
        Assert.AreEqual(250.0, pOut.Translation.X, 1e-9);
        Assert.AreEqual(4, revOut);
        Assert.AreEqual("plate-99", idOut);
        Assert.AreEqual("steel", matOut);
        Assert.AreEqual("type=mounting_plate|length=100", sigOut);
        Assert.AreEqual(8.0, bzOut, 1e-9);
    }

    [TestMethod]
    public void TestZI_MaterialOnlyFastPathRevisionRestoreUndoAndExportValidation()
    {
        // 1. Export pre-validation checks
        var emptyPath = ExportPathValidator.Validate("", CadExportFormat.Dwg, overwrite: false);
        Assert.IsFalse(emptyPath.IsValid);
        Assert.AreEqual(CadErrorCodes.ExportFailed, emptyPath.ErrorCode);

        var wrongExt = ExportPathValidator.Validate(@"C:\Temp\part.stl", CadExportFormat.Dwg, overwrite: true);
        Assert.IsFalse(wrongExt.IsValid);

        var existsBlocked = ExportPathValidator.Validate(@"C:\Temp\part.dwg", CadExportFormat.Dwg, overwrite: false, overrideTargetExists: true);
        Assert.IsFalse(existsBlocked.IsValid);

        var dxfAllowed = ExportPathValidator.Validate(@"C:\Temp\part.dxf", CadExportFormat.Dxf, overwrite: true, overrideTargetExists: true);
        Assert.IsTrue(dxfAllowed.IsValid);

        // 2. Material-only fast path + Revision restoration + Undo + Rollback simulation
        var rev1Alum = MakeSpec("mounting_plate", p =>
        {
            p.Length = 100; p.Width = 60; p.Thickness = 5;
            p.HoleCount = 4; p.HoleDiameter = 8; p.EdgeOffset = 10;
        });
        var rev1Steel = MakeSpec("mounting_plate", p =>
        {
            p.Length = 100; p.Width = 60; p.Thickness = 5;
            p.HoleCount = 4; p.HoleDiameter = 8; p.EdgeOffset = 10;
        });
        rev1Steel.Material = "steel";

        var (_, planAlum) = CadSpecificationMapper.TryMap(rev1Alum);
        var (_, planSteel) = CadSpecificationMapper.TryMap(rev1Steel);
        Assert.AreEqual(
            PlacementValidator.ComputeGeometrySignature(planAlum!),
            PlacementValidator.ComputeGeometrySignature(planSteel!));

        var sim = new HostIndependentAtomicRegenerator();
        var gen1 = sim.Generate("doc-1", rev1Alum);
        Assert.IsTrue(gen1.Success);
        Assert.AreEqual("aluminium", gen1.Material);

        // Material-only modification preserves the exact existing entityId (GeometryReplaced = false)
        var genMatOnly = sim.Regenerate("doc-1", rev1Steel, gen1.EntityId);
        Assert.IsTrue(genMatOnly.Success);
        Assert.IsFalse(genMatOnly.GeometryReplaced);
        Assert.AreEqual(gen1.EntityId, genMatOnly.EntityId);
        Assert.AreEqual("steel", genMatOnly.Material);

        // Modify thickness 5 -> 8 mm (geometry changes -> creates replacement entity)
        var rev3Thick8 = MakeSpec("mounting_plate", p =>
        {
            p.Length = 100; p.Width = 60; p.Thickness = 8;
            p.HoleCount = 4; p.HoleDiameter = 8; p.EdgeOffset = 10;
        });
        var genThick8 = sim.Regenerate("doc-1", rev3Thick8, genMatOnly.EntityId);
        Assert.IsTrue(genThick8.Success);
        Assert.IsTrue(genThick8.GeometryReplaced);
        Assert.AreEqual(46391.5046, genThick8.ExpectedVolume!.Value, VolTol);

        // Failed restore rollback keeps thickness 8 entity intact
        sim.FailNextTransaction = true;
        var failedRestore = sim.Regenerate("doc-1", rev1Alum, genThick8.EntityId);
        Assert.IsFalse(failedRestore.Success);
        Assert.IsTrue(sim.EntityExists("doc-1", genThick8.EntityId));

        // Undo / Restore to Revision 1 (thickness 5 mm) cleanly replaces thickness 8 entity
        var undoResult = sim.Regenerate("doc-1", rev1Alum, genThick8.EntityId);
        Assert.IsTrue(undoResult.Success);
        Assert.AreEqual(28994.6904, undoResult.ExpectedVolume!.Value, VolTol);
        Assert.IsFalse(sim.EntityExists("doc-1", genThick8.EntityId));
        Assert.IsTrue(sim.EntityExists("doc-1", undoResult.EntityId));
    }

    [TestMethod]
    public void TestZJ_Day5GeometryFormulasAndSupportedShapes_MatchReferencePrecision()
    {
        double plate = GeometryVolumeCalculator.RectangularPlateVolume(100, 60, 5);
        double box = GeometryVolumeCalculator.BoxVolume(120, 80, 10);
        double cylR = GeometryVolumeCalculator.CylinderVolume(20, 50);
        double cylD = GeometryVolumeCalculator.CylinderVolumeFromDiameter(40, 50);
        double mp4 = GeometryVolumeCalculator.MountingPlateVolume(100, 60, 5, 4, 8);
        double lBracket = GeometryVolumeCalculator.LBracketVolume(80, 50, 60, 5);
        double flange4 = GeometryVolumeCalculator.FlangeVolume(100, 40, 10, 4, 8);

        Assert.AreEqual(30_000.0, plate, 1e-4);
        Assert.AreEqual(96_000.0, box, 1e-4);
        Assert.AreEqual(62_831.8531, cylR, 1e-4);
        Assert.AreEqual(cylR, cylD, 1e-6);
        Assert.AreEqual(28_994.6904, mp4, 1e-4);
        Assert.AreEqual(33_750.0, lBracket, 1e-4);
        Assert.AreEqual(63_962.8264, flange4, 1e-4);
    }

    [TestMethod]
    public void TestZK_Day5AliasConflictsAndHoleCountZeroExplicit_AreRejectedCleanly()
    {
        var mpConflict = MakeSpec("mounting_plate", p =>
        {
            p.Length = 100; p.Width = 60; p.Thickness = 5; p.Height = 12;
            p.HoleCount = 0;
        });
        var (mpVal, _) = CadSpecificationMapper.TryMap(mpConflict);
        Assert.IsFalse(mpVal.IsValid);
        Assert.AreEqual(CadErrorCodes.ConflictingParameters, mpVal.ErrorCode);

        var cylConflict = MakeSpec("cylinder", p =>
        {
            p.Radius = 20; p.Height = 50; p.Thickness = 15;
        });
        var (cylVal, _) = CadSpecificationMapper.TryMap(cylConflict);
        Assert.IsFalse(cylVal.IsValid);
        Assert.AreEqual(CadErrorCodes.ConflictingParameters, cylVal.ErrorCode);

        var flangeBoreConflict = MakeSpec("circular_flange", p =>
        {
            p.OuterDiameter = 100; p.InnerDiameter = 40; p.BoreDiameter = 50; p.Thickness = 10;
        });
        var (flangeVal, _) = CadSpecificationMapper.TryMap(flangeBoreConflict);
        Assert.IsFalse(flangeVal.IsValid);
        Assert.AreEqual(CadErrorCodes.ConflictingParameters, flangeVal.ErrorCode);

        var directZeroExplicit = new MountingPlateParameters(new Point3D(0, 0, 0), 100, 60, 5, 0, 8, 0)
        {
            ExplicitHoles = new[] { new Point2D(25, 30), new Point2D(75, 30) }
        };
        Assert.ThrowsException<ArgumentException>(() => HoleLayoutResolver.ResolveMountingPlateHoles(directZeroExplicit));
    }

    [TestMethod]
    public void TestZL_Day5SignatureNoiseStabilityPlacementMatrixAndMetadataSanitization()
    {
        var clean = MakeSpec("mounting_plate", p =>
        {
            p.Length = 100.0; p.Width = 60.0; p.Thickness = 5.0;
            p.HoleCount = 4; p.HoleDiameter = 8.0; p.EdgeOffset = 10.0;
        });
        var noisy = MakeSpec("mounting_plate", p =>
        {
            p.Length = 100.00000000000001; p.Width = 59.99999999999999; p.Thickness = 5.0;
            p.HoleCount = 4; p.HoleDiameter = 8.0; p.EdgeOffset = 10.0;
        });

        var (_, cleanPlan) = CadSpecificationMapper.TryMap(clean);
        var (_, noisyPlan) = CadSpecificationMapper.TryMap(noisy);
        Assert.AreEqual(
            PlacementValidator.ComputeGeometrySignature(cleanPlan!),
            PlacementValidator.ComputeGeometrySignature(noisyPlan!));

        // Semicolon in material or designId must not break XData serialization roundtrip
        string meta = PlacementValidator.SerializePlacementMetadata(
            new Point3D(50, 30, 2.5),
            PlacementTransform.Identity,
            revision: 3,
            designId: "id;with;semi",
            material: "6061;T6",
            geometrySignature: "type=mounting_plate",
            expectedExtentZ: 5.0);
        Assert.IsTrue(PlacementValidator.TryParsePlacementMetadata(
            meta,
            out _,
            out _,
            out int revOut,
            out string? idOut,
            out string matOut,
            out string sigOut,
            out double bzOut));
        Assert.AreEqual(3, revOut);
        Assert.AreEqual("id,with,semi", idOut);
        Assert.AreEqual("6061,T6", matOut);
        Assert.AreEqual("type=mounting_plate", sigOut);
        Assert.AreEqual(5.0, bzOut, 1e-9);

        // Mirrored reflection matrix (det = -1) must be rejected by IsRigidProperTransformMatrix
        double[] reflectionMatrix =
        {
            -1, 0, 0, 0,
             0, 1, 0, 0,
             0, 0, 1, 0,
             0, 0, 0, 1
        };
        Assert.IsFalse(PlacementValidator.IsRigidProperTransformMatrix(reflectionMatrix));
    }

    [TestMethod]
    public void TestZM_Day5OperationIdDesignIdPreservationAndExportDirectoryGuard()
    {
        var customOpts = new CadGenerationOptions(
            DesignId: "dsgn-day5",
            OperationId: "op-day5-custom");
        Assert.AreEqual("op-day5-custom", customOpts.OperationId);
        Assert.AreEqual("dsgn-day5", customOpts.DesignId);

        string tempDir = Path.Combine(Path.GetTempPath(), $"ds_dir_{Guid.NewGuid():N}.dwg");
        Directory.CreateDirectory(tempDir);
        try
        {
            var dirBlocked = ExportPathValidator.Validate(tempDir, CadExportFormat.Dwg, overwrite: true);
            Assert.IsFalse(dirBlocked.IsValid);
            Assert.AreEqual(CadErrorCodes.ExportFailed, dirBlocked.ErrorCode);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir);
            }
        }

        // Verify DrawingUnitValidator rejects Imperial inches and allows Millimeters & Unitless
        Assert.AreEqual(CadErrorCodes.UnsupportedUnit, DrawingUnitValidator.ValidateUnitName("Inches").ErrorCode);
        Assert.IsTrue(DrawingUnitValidator.ValidateUnitName("Millimeters").IsValid);
        Assert.IsTrue(DrawingUnitValidator.ValidateUnitName("Unitless", allowUnitless: true).IsValid);
        Assert.IsFalse(DrawingUnitValidator.ValidateUnitName("Unitless", allowUnitless: false).IsValid);
    }

    [TestMethod]
    public void TestZN_CircularPlateHollowCylinderSquarePlateAndCenterHole_AreMappedAndRejectedCleanly()
    {
        // Valid circular plate with central 10mm hole
        var cpOk = MakeSpec("circular_plate", p =>
        {
            p.Diameter = 100; p.Thickness = 5; p.HoleDiameter = 10; p.HoleCount = 1; p.HolePosition = "center";
        });
        var (cpVal, cpPlan) = CadSpecificationMapper.TryMap(cpOk);
        Assert.IsTrue(cpVal.IsValid);
        Assert.AreEqual(GeometryVolumeCalculator.FlangeVolume(100, 10, 5, 0, 0), cpPlan!.ExpectedVolume, 1e-4);

        // Invalid circular plate: 20mm hole exceeds 10mm diameter
        var cpBad = MakeSpec("circular_plate", p =>
        {
            p.Diameter = 10; p.Thickness = 5; p.HoleDiameter = 20; p.HoleCount = 1;
        });
        var (cpBadVal, _) = CadSpecificationMapper.TryMap(cpBad);
        Assert.IsFalse(cpBadVal.IsValid);

        // Hollow cylinder 80 OD, 40 ID, 50 H
        var hcOk = MakeSpec("hollow_cylinder", p =>
        {
            p.OuterDiameter = 80; p.InnerDiameter = 40; p.Height = 50;
        });
        var (hcVal, hcPlan) = CadSpecificationMapper.TryMap(hcOk);
        Assert.IsTrue(hcVal.IsValid);
        Assert.AreEqual(GeometryVolumeCalculator.FlangeVolume(80, 40, 50, 0, 0), hcPlan!.ExpectedVolume, 1e-4);

        // Rectangular plate 100x50x5 with central 10mm hole -> routed safely to center hole plan
        var rpCenter = MakeSpec("rectangular_plate", p =>
        {
            p.Length = 100; p.Width = 50; p.Thickness = 5; p.HoleDiameter = 10; p.HoleCount = 1; p.HolePosition = "center";
        });
        var (rpVal, rpPlan) = CadSpecificationMapper.TryMap(rpCenter);
        Assert.IsTrue(rpVal.IsValid);
        Assert.AreEqual(50.0, rpPlan!.ResolvedHoles![0].X, 1e-6);
        Assert.AreEqual(25.0, rpPlan.ResolvedHoles[0].Y, 1e-6);

        // Invalid rectangular plate 100x5x3 with central 10mm hole -> rejected cleanly
        var rpInvalid = MakeSpec("rectangular_plate", p =>
        {
            p.Length = 100; p.Width = 5; p.Thickness = 3; p.HoleDiameter = 10; p.HoleCount = 1; p.HolePosition = "center";
        });
        var (rpInvalidVal, _) = CadSpecificationMapper.TryMap(rpInvalid);
        Assert.IsFalse(rpInvalidVal.IsValid);
    }

    [TestMethod]
    public void TestZN_Day6IndependentFixtures_ZeroFormulaDuplication_AndPerfBaseline()
    {
        string repoRoot = LocateRepoRoot();
        string fixturePath = Path.Combine(repoRoot, "test-data", "geometry", "day6", "day6_geometry_fixtures.json");
        Assert.IsTrue(File.Exists(fixturePath), $"Missing fixture file: {fixturePath}");

        using JsonDocument fixtureDoc = JsonDocument.Parse(File.ReadAllText(fixturePath));
        JsonElement casesEl = fixtureDoc.RootElement.GetProperty("cases");
        int validatedCount = 0;

        foreach (JsonElement item in casesEl.EnumerateArray())
        {
            string id = item.GetProperty("id").GetString()!;
            string modelType = item.GetProperty("model_type").GetString()!;
            string material = item.GetProperty("material").GetString() ?? "unspecified";
            bool expectedValid = item.GetProperty("expected_valid").GetBoolean();
            DesignParameters p = JsonSerializer.Deserialize<DesignParameters>(item.GetProperty("parameters").GetRawText())!;

            var spec = new DesignSpecification
            {
                SchemaVersion = "1.0",
                Status = "ready",
                ModelType = modelType,
                Units = "mm",
                Material = material,
                Parameters = p
            };

            var (validation, plan) = CadSpecificationMapper.TryMap(spec);
            Assert.AreEqual(expectedValid, validation.IsValid, $"Fixture '{id}' validation mismatch: {validation.ErrorMessage}");

            if (expectedValid)
            {
                Assert.IsNotNull(plan, $"Fixture '{id}' produced null plan.");
                double expectedVol = item.GetProperty("expected_volume_mm3").GetDouble();
                Assert.IsTrue(
                    GeometryLimits.IsWithinVerificationVolumeTolerance(plan.ExpectedVolume, expectedVol),
                    $"Fixture '{id}' volume {plan.ExpectedVolume} deviates from independent expected {expectedVol}");

                if (item.TryGetProperty("density_kg_m3", out JsonElement densityEl) &&
                    item.TryGetProperty("expected_mass_grams", out JsonElement massEl))
                {
                    double density = densityEl.GetDouble();
                    double massGrams = (plan.ExpectedVolume * density) / 1_000_000.0;
                    Assert.AreEqual(massEl.GetDouble(), massGrams, 1e-3, $"Fixture '{id}' nominal mass mismatch.");
                }

                if (item.TryGetProperty("expected_hole_centers", out JsonElement centersEl))
                {
                    Assert.IsNotNull(plan.ResolvedHoles, $"Fixture '{id}' expected resolved hole centers.");
                    int idx = 0;
                    foreach (JsonElement ptEl in centersEl.EnumerateArray())
                    {
                        double ex = ptEl[0].GetDouble();
                        double ey = ptEl[1].GetDouble();
                        Assert.AreEqual(ex, plan.ResolvedHoles[idx].X, 1e-6, $"Fixture '{id}' hole[{idx}].X mismatch");
                        Assert.AreEqual(ey, plan.ResolvedHoles[idx].Y, 1e-6, $"Fixture '{id}' hole[{idx}].Y mismatch");
                        idx++;
                    }
                    Assert.AreEqual(idx, plan.ResolvedHoles.Count, $"Fixture '{id}' hole count mismatch.");
                }
            }
            validatedCount++;
        }

        Assert.IsTrue(validatedCount >= 18);

        // Microbenchmark host-independent validation + signature preparation (N=200 iterations after warmup)
        var benchSpec = MakeSpec("mounting_plate", p =>
        {
            p.Length = 100; p.Width = 60; p.Thickness = 5;
            p.HoleDiameter = 8; p.HoleCount = 4; p.EdgeOffset = 10;
        });

        static (double MinMs, double MedianMs, double P95Ms, double MaxMs) BenchMs(int n, Action fn)
        {
            fn();
            var arr = new double[n];
            var sw = new System.Diagnostics.Stopwatch();
            for (int i = 0; i < n; i++)
            {
                sw.Restart();
                fn();
                sw.Stop();
                arr[i] = sw.Elapsed.TotalMilliseconds;
            }
            Array.Sort(arr);
            return (arr[0], arr[n / 2], arr[Math.Min(n - 1, (int)Math.Ceiling(n * 0.95) - 1)], arr[n - 1]);
        }

        var mapStats = BenchMs(200, () => _ = CadSpecificationMapper.TryMap(benchSpec));
        var (_, benchPlan) = CadSpecificationMapper.TryMap(benchSpec);
        var sigStats = BenchMs(500, () => _ = PlacementValidator.ComputeGeometrySignature(benchPlan!));
        Console.WriteLine($"CADENGINE_BENCH_MAP N=200 min={mapStats.MinMs:F4}ms med={mapStats.MedianMs:F4}ms p95={mapStats.P95Ms:F4}ms max={mapStats.MaxMs:F4}ms");
        Console.WriteLine($"CADENGINE_BENCH_SIG N=500 min={sigStats.MinMs:F4}ms med={sigStats.MedianMs:F4}ms p95={sigStats.P95Ms:F4}ms max={sigStats.MaxMs:F4}ms");

        Assert.IsTrue(mapStats.P95Ms <= 10.0, $"Validation/mapping P95 too slow: {mapStats.P95Ms} ms");
        Assert.IsTrue(sigStats.P95Ms <= 5.0, $"Signature computation P95 too slow: {sigStats.P95Ms} ms");
    }

    private static string LocateRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "plugin", "DesignSim.sln")))
        {
            dir = Directory.GetParent(dir)?.FullName;
        }
        return dir ?? Directory.GetCurrentDirectory();
    }

    private sealed class HostIndependentAtomicRegenerator
    {
        private readonly Dictionary<string, HashSet<string>> _docEntities = new();
        private readonly Dictionary<string, string> _entitySignatures = new();
        private int _nextId;
        private int _revision;
        public bool FailNextTransaction { get; set; }

        public bool EntityExists(string docKey, string entityId) =>
            _docEntities.TryGetValue(docKey, out var set) && set.Contains(entityId);

        public CadGenerationResult Generate(string docKey, DesignSpecification spec) =>
            Regenerate(docKey, spec, previousEntityId: null);

        public CadGenerationResult Regenerate(
            string docKey,
            DesignSpecification spec,
            string? previousEntityId,
            CadGenerationOptions? options = null)
        {
            if (options?.Placement is not null)
            {
                try
                {
                    PlacementValidator.Validate(options.Placement);
                }
                catch (Exception ex)
                {
                    return CadGenerationResult.Failed(spec.ModelType, CadErrorCodes.UnsupportedPlacementTransform, ex.Message);
                }
            }

            var (validation, plan) = CadSpecificationMapper.TryMap(spec);
            if (!validation.IsValid || plan is null)
            {
                return CadGenerationResult.Failed(spec.ModelType, validation.ErrorCode, validation.ErrorMessage ?? "Invalid");
            }

            if (previousEntityId is not null)
            {
                bool inAnyOtherDoc = _docEntities.Any(kvp => kvp.Key != docKey && kvp.Value.Contains(previousEntityId));
                if (inAnyOtherDoc)
                {
                    return CadGenerationResult.Failed(plan.ModelType, CadErrorCodes.WrongDocument, "Wrong drawing database");
                }

                if (!EntityExists(docKey, previousEntityId))
                {
                    return CadGenerationResult.Failed(plan.ModelType, CadErrorCodes.MissingEntity, "Entity deleted or missing", previousEntityId: previousEntityId, previousEntityMissing: true);
                }
            }

            if (FailNextTransaction)
            {
                FailNextTransaction = false;
                return CadGenerationResult.Failed(plan.ModelType, CadErrorCodes.TransactionFailed, "Simulated atomic rollback", originalGeometryPreserved: previousEntityId is not null);
            }

            if (!_docEntities.TryGetValue(docKey, out var set))
            {
                set = new HashSet<string>();
                _docEntities[docKey] = set;
            }

            string signature = PlacementValidator.ComputeGeometrySignature(plan);
            if (previousEntityId is not null &&
                (options?.SkipReplacementIfGeometryUnchanged ?? true) &&
                _entitySignatures.TryGetValue(previousEntityId, out string? existingSig) &&
                string.Equals(existingSig, signature, StringComparison.Ordinal))
            {
                _revision++;
                return CadGenerationResult.Succeeded(
                    plan.ModelType,
                    "Solid3d",
                    previousEntityId,
                    $"Material-only update for {plan.ModelType}",
                    plan.ExpectedVolume,
                    plan.ExpectedVolume,
                    previousEntityId: previousEntityId,
                    placementPreserved: true,
                    documentKey: docKey,
                    revision: _revision,
                    material: spec.Material,
                    geometryReplaced: false,
                    originalGeometryPreserved: true);
            }

            if (previousEntityId is not null)
            {
                set.Remove(previousEntityId);
                _entitySignatures.Remove(previousEntityId);
            }

            string newId = $"({++_nextId})";
            set.Add(newId);
            _entitySignatures[newId] = signature;
            _revision++;

            return CadGenerationResult.Succeeded(
                plan.ModelType,
                "Solid3d",
                newId,
                $"Simulated {plan.ModelType}",
                plan.ExpectedVolume,
                plan.ExpectedVolume,
                previousEntityId: previousEntityId,
                placementPreserved: previousEntityId is not null,
                documentKey: docKey,
                revision: _revision,
                material: spec.Material,
                geometryReplaced: previousEntityId is not null);
        }
    }
}
