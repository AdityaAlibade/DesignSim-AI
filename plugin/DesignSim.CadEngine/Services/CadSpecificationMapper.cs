using System.Text.Json;
using DesignSim.CadEngine.Models;
using DesignSim.CadEngine.Utilities;
using DesignSim.Core.Models;

namespace DesignSim.CadEngine.Services;

/// <summary>
/// Pure C# specification-to-CAD mapper and validator.
/// Validates status, units, model_type, required fields, physical bounds, hole clearances,
/// and returns deterministic CadGenerationPlan instances without calling AutoCAD APIs.
/// </summary>
public static class CadSpecificationMapper
{
    public static (GeometryValidationResult Validation, CadGenerationPlan? Plan) TryMap(DesignSpecification? specification)
    {
        if (specification is null)
        {
            return (
                GeometryValidationResult.Fail(
                    CadErrorCodes.NullSpecification,
                    "Design specification is null."),
                null);
        }

        string status = specification.Status?.Trim() ?? string.Empty;
        if (!string.Equals(status, "ready", StringComparison.OrdinalIgnoreCase))
        {
            return (
                GeometryValidationResult.Fail(
                    CadErrorCodes.InvalidStatus,
                    $"CAD generation requires status='ready' (received '{specification.Status}')."),
                null);
        }

        string units = specification.Units?.Trim() ?? string.Empty;
        if (!string.Equals(units, "mm", StringComparison.OrdinalIgnoreCase))
        {
            return (
                GeometryValidationResult.Fail(
                    CadErrorCodes.UnsupportedUnit,
                    $"CAD engine requires normalized 'mm' units (received '{specification.Units}')."),
                null);
        }

        string rawModelType = specification.ModelType?.Trim() ?? string.Empty;
        string normalizedModelType = rawModelType.ToLowerInvariant();
        DesignParameters p = specification.Parameters ?? new DesignParameters();
        var warnings = new List<string>();

        try
        {
            switch (normalizedModelType)
            {
                case "rectangular_plate":
                case "box":
                    return MapPlateOrBox(normalizedModelType, p, warnings);

                case "square_plate":
                    return MapSquarePlate(p, warnings);

                case "circular_plate":
                    return MapCircularPlate(p, warnings);

                case "mounting_plate":
                    return MapMountingPlate(p, warnings);

                case "cylinder":
                    return MapCylinder(p, warnings);

                case "hollow_cylinder":
                    return MapHollowCylinder(p, warnings);

                case "l_bracket":
                    return MapLBracket(p, warnings);

                case "circular_flange":
                case "flange":
                    return MapFlange(normalizedModelType, p, warnings);

                default:
                    return (
                        GeometryValidationResult.Fail(
                            CadErrorCodes.UnsupportedModelType,
                            $"Model type '{rawModelType}' is not supported by the DesignSim CAD engine."),
                        null);
            }
        }
        catch (ArgumentOutOfRangeException ex) when (ex.Message.Contains("limit", StringComparison.OrdinalIgnoreCase))
        {
            return (GeometryValidationResult.Fail(CadErrorCodes.ResourceLimitExceeded, ex.Message, warnings), null);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            return (GeometryValidationResult.Fail(CadErrorCodes.InvalidDimensions, ex.Message, warnings), null);
        }
        catch (InvalidOperationException ex)
        {
            return (GeometryValidationResult.Fail(CadErrorCodes.ConflictingParameters, ex.Message, warnings), null);
        }
        catch (ArgumentException ex)
        {
            string code = ex.Message.Contains("hole", StringComparison.OrdinalIgnoreCase)
                ? CadErrorCodes.InvalidHoleGeometry
                : CadErrorCodes.InvalidDimensions;
            return (GeometryValidationResult.Fail(code, ex.Message, warnings), null);
        }
    }

    private static (GeometryValidationResult, CadGenerationPlan?) MapPlateOrBox(
        string normalizedModelType,
        DesignParameters p,
        List<string> warnings)
    {
        if (!TryResolveConsistentDouble(p.Thickness, p.Height, "thickness", "height", out double? heightOrThickness, out var conflict))
        {
            return (conflict!, null);
        }

        if (p.Length is not double length || p.Width is not double width || heightOrThickness is not double zDim)
        {
            return (
                GeometryValidationResult.Fail(
                    CadErrorCodes.MissingParameters,
                    $"'{normalizedModelType}' requires length, width, and thickness (or height) in mm."),
                null);
        }

        if (zDim < GeometryLimits.ThinWallWarningThresholdMm)
        {
            warnings.Add($"Thin plate thickness ({zDim} mm) may require stiffeners or careful manufacturing tolerances.");
        }

        var origin = new Point3D(0, 0, 0);
        double expectedVolume = GeometryVolumeCalculator.BoxVolume(length, width, zDim);
        var dims = new Dictionary<string, double>
        {
            ["length"] = length,
            ["width"] = width,
            ["thickness"] = zDim,
        };

        if (normalizedModelType == "box")
        {
            var box = new BoxParameters(origin, length, width, zDim);
            GeometryValidator.ValidateBox(box);
            return (
                GeometryValidationResult.Ok(warnings),
                new CadGenerationPlan(CadModelKind.Box, "box", expectedVolume, warnings, dims, Box: box));
        }

        if ((p.HoleCount ?? 0) > 0 || p.HoleDiameter.HasValue || p.HolePositions is { Count: > 0 } ||
            string.Equals(p.HolePosition?.Trim(), "center", StringComparison.OrdinalIgnoreCase))
        {
            return MapMountingPlate(p, warnings);
        }

        var plate = new RectangularPlateParameters(origin, length, width, zDim);
        GeometryValidator.ValidateRectangularPlate(plate);
        return (
            GeometryValidationResult.Ok(warnings),
            new CadGenerationPlan(CadModelKind.RectangularPlate, "rectangular_plate", expectedVolume, warnings, dims, RectangularPlate: plate));
    }

    private static (GeometryValidationResult, CadGenerationPlan?) MapSquarePlate(
        DesignParameters p,
        List<string> warnings)
    {
        if (!TryResolveConsistentDouble(p.Length, p.Width, "length", "width", out double? lw, out var lwConflict))
        {
            return (lwConflict!, null);
        }
        if (!TryResolveConsistentDouble(p.Side, lw, "side", "length", out double? sideOpt, out var sideConflict))
        {
            return (sideConflict!, null);
        }
        if (!TryResolveConsistentDouble(p.Thickness, p.Height, "thickness", "height", out double? thkOpt, out var thkConflict))
        {
            return (thkConflict!, null);
        }
        if (sideOpt is not double side || thkOpt is not double thk)
        {
            return (
                GeometryValidationResult.Fail(
                    CadErrorCodes.MissingParameters,
                    "'square_plate' requires side (or length) and thickness in mm."),
                null);
        }

        var normalizedParams = p.DeepClone();
        normalizedParams.Length = side;
        normalizedParams.Width = side;
        normalizedParams.Thickness = thk;
        return MapPlateOrBox("rectangular_plate", normalizedParams, warnings);
    }

    private static (GeometryValidationResult, CadGenerationPlan?) MapCircularPlate(
        DesignParameters p,
        List<string> warnings)
    {
        if (!TryResolveConsistentDouble(p.Thickness, p.Height, "thickness", "height", out double? thkOpt, out var thkConflict))
        {
            return (thkConflict!, null);
        }
        if (!TryResolveConsistentDouble(p.OuterDiameter, p.Diameter, "outer_diameter", "diameter", out double? diaOpt, out var diaConflict))
        {
            return (diaConflict!, null);
        }
        double? radiusOrDia = diaOpt ?? (p.Radius.HasValue ? p.Radius.Value * 2.0 : null);
        if (radiusOrDia is not double plateDia || thkOpt is not double thickness)
        {
            return (
                GeometryValidationResult.Fail(
                    CadErrorCodes.MissingParameters,
                    "'circular_plate' requires diameter (or radius) and thickness in mm."),
                null);
        }
        if (p.Radius.HasValue && diaOpt.HasValue && Math.Abs(diaOpt.Value - 2.0 * p.Radius.Value) > GeometryLimits.ToleranceMm)
        {
            return (
                GeometryValidationResult.Fail(
                    CadErrorCodes.ConflictingParameters,
                    $"Conflicting dimensions: radius={p.Radius.Value} mm conflicts with diameter={diaOpt.Value} mm."),
                null);
        }

        if (!TryResolveConsistentDouble(p.InnerDiameter, p.BoreDiameter, "inner_diameter", "bore_diameter", out double? boreOpt, out var boreConflict))
        {
            return (boreConflict!, null);
        }
        double? holeDiaOpt = p.HoleDiameter ?? boreOpt;

        if (holeDiaOpt is double holeDia && holeDia > 0)
        {
            var flange = new FlangeParameters(new Point3D(0, 0, 0), plateDia, holeDia, thickness, 0, 0, 0);
            GeometryValidator.ValidateFlange(flange);
            double vol = GeometryVolumeCalculator.FlangeVolume(plateDia, holeDia, thickness, 0, 0);
            return (
                GeometryValidationResult.Ok(warnings),
                new CadGenerationPlan(
                    CadModelKind.CircularFlange,
                    "circular_plate",
                    vol,
                    warnings,
                    new Dictionary<string, double>
                    {
                        ["diameter"] = plateDia,
                        ["thickness"] = thickness,
                        ["hole_diameter"] = holeDia,
                    },
                    Flange: flange));
        }

        double rad = plateDia / 2.0;
        var cyl = new CylinderParameters(new Point3D(0, 0, 0), rad, thickness);
        GeometryValidator.ValidateCylinder(cyl);
        return (
            GeometryValidationResult.Ok(warnings),
            new CadGenerationPlan(
                CadModelKind.Cylinder,
                "circular_plate",
                GeometryVolumeCalculator.CylinderVolume(rad, thickness),
                warnings,
                new Dictionary<string, double>
                {
                    ["diameter"] = plateDia,
                    ["thickness"] = thickness,
                },
                Cylinder: cyl));
    }

    private static (GeometryValidationResult, CadGenerationPlan?) MapHollowCylinder(
        DesignParameters p,
        List<string> warnings)
    {
        if (!TryResolveConsistentDouble(p.Height, p.Thickness, "height", "thickness", out double? hOpt, out var hConflict))
        {
            return (hConflict!, null);
        }
        if (!TryResolveConsistentDouble(p.InnerDiameter, p.BoreDiameter, "inner_diameter", "bore_diameter", out double? idOpt, out var idConflict))
        {
            return (idConflict!, null);
        }
        if (p.OuterDiameter is not double od || idOpt is not double id || hOpt is not double height)
        {
            return (
                GeometryValidationResult.Fail(
                    CadErrorCodes.MissingParameters,
                    "'hollow_cylinder' requires outer_diameter, inner_diameter, and height in mm."),
                null);
        }

        var flange = new FlangeParameters(new Point3D(0, 0, 0), od, id, height, 0, 0, 0);
        GeometryValidator.ValidateFlange(flange);
        double vol = GeometryVolumeCalculator.FlangeVolume(od, id, height, 0, 0);
        return (
            GeometryValidationResult.Ok(warnings),
            new CadGenerationPlan(
                CadModelKind.CircularFlange,
                "hollow_cylinder",
                vol,
                warnings,
                new Dictionary<string, double>
                {
                    ["outer_diameter"] = od,
                    ["inner_diameter"] = id,
                    ["height"] = height,
                },
                Flange: flange));
    }

    private static (GeometryValidationResult, CadGenerationPlan?) MapMountingPlate(
        DesignParameters p,
        List<string> warnings)
    {
        if (!TryResolveConsistentDouble(p.Thickness, p.Height, "thickness", "height", out double? thk, out var conflict))
        {
            return (conflict!, null);
        }

        if (p.Length is not double length || p.Width is not double width || thk is not double thickness)
        {
            return (
                GeometryValidationResult.Fail(
                    CadErrorCodes.MissingParameters,
                    "'mounting_plate' requires length, width, and thickness in mm."),
                null);
        }

        int? explicitCount = p.HolePositions?.Count;
        int holeCount = p.HoleCount ?? explicitCount ?? 0;

        if (holeCount < 0)
        {
            return (
                GeometryValidationResult.Fail(
                    CadErrorCodes.InvalidDimensions,
                    $"hole_count cannot be negative (received {holeCount})."),
                null);
        }

        if (holeCount > GeometryLimits.MaxHoleCount)
        {
            return (
                GeometryValidationResult.Fail(
                    CadErrorCodes.ResourceLimitExceeded,
                    $"hole_count ({holeCount}) exceeds safe modeling limit of {GeometryLimits.MaxHoleCount}."),
                null);
        }

        if (p.HolePositions is not null)
        {
            if (p.HolePositions.Count == 0)
            {
                if (holeCount > 0)
                {
                    return (
                        GeometryValidationResult.Fail(
                            CadErrorCodes.ConflictingParameters,
                            $"hole_count ({holeCount}) does not match hole_positions count (0)."),
                        null);
                }

                var zeroExplicitMp = new MountingPlateParameters(new Point3D(0, 0, 0), length, width, thickness, 0, 0, 0);
                IReadOnlyList<Point2D> resolvedEmpty = HoleLayoutResolver.ResolveMountingPlateHoles(zeroExplicitMp, warnings);
                double expectedEmptyVol = GeometryVolumeCalculator.BoxVolume(length, width, thickness);

                return (
                    GeometryValidationResult.Ok(warnings),
                    new CadGenerationPlan(
                        CadModelKind.MountingPlate,
                        "mounting_plate",
                        expectedEmptyVol,
                        warnings,
                        new Dictionary<string, double>
                        {
                            ["length"] = length,
                            ["width"] = width,
                            ["thickness"] = thickness,
                            ["hole_count"] = 0,
                        },
                        MountingPlate: zeroExplicitMp,
                        ResolvedHoles: resolvedEmpty));
            }

            if (p.HoleDiameter is not double holeDia)
            {
                return (
                    GeometryValidationResult.Fail(
                        CadErrorCodes.MissingParameters,
                        "'mounting_plate' with hole_positions requires 'hole_diameter' in mm."),
                    null);
            }

            if (p.HoleCount.HasValue && p.HoleCount.Value != p.HolePositions.Count)
            {
                return (
                    GeometryValidationResult.Fail(
                        CadErrorCodes.ConflictingParameters,
                        $"hole_count ({p.HoleCount.Value}) does not match hole_positions count ({p.HolePositions.Count})."),
                    null);
            }

            var points = new Point2D[p.HolePositions.Count];
            for (int i = 0; i < p.HolePositions.Count; i++)
            {
                points[i] = new Point2D(p.HolePositions[i].X, p.HolePositions[i].Y);
            }

            double providedEdgeOffset = p.EdgeOffset ?? 0.0;
            if (p.EdgeOffset.HasValue && p.EdgeOffset.Value < 0.0)
            {
                return (
                    GeometryValidationResult.Fail(
                        CadErrorCodes.InvalidDimensions,
                        $"edge_offset cannot be negative (received {p.EdgeOffset.Value})."),
                    null);
            }

            var mpExplicit = new MountingPlateParameters(
                new Point3D(0, 0, 0),
                length,
                width,
                thickness,
                points.Length,
                holeDia,
                providedEdgeOffset)
            {
                ExplicitHoles = points
            };

            IReadOnlyList<Point2D> resolved = HoleLayoutResolver.ResolveMountingPlateHoles(mpExplicit, warnings);
            double expectedVolume = GeometryVolumeCalculator.MountingPlateVolume(length, width, thickness, resolved.Count, holeDia);

            if (thickness < GeometryLimits.ThinWallWarningThresholdMm)
            {
                warnings.Add($"Thin mounting plate thickness ({thickness} mm) detected.");
            }

            return (
                GeometryValidationResult.Ok(warnings),
                new CadGenerationPlan(
                    CadModelKind.MountingPlate,
                    "mounting_plate",
                    expectedVolume,
                    warnings,
                    new Dictionary<string, double>
                    {
                        ["length"] = length,
                        ["width"] = width,
                        ["thickness"] = thickness,
                        ["hole_count"] = resolved.Count,
                        ["hole_diameter"] = holeDia,
                    },
                    MountingPlate: mpExplicit,
                    ResolvedHoles: resolved));
        }

        if (holeCount == 0)
        {
            var zeroHoleMp = new MountingPlateParameters(new Point3D(0, 0, 0), length, width, thickness, 0, 0, 0);
            IReadOnlyList<Point2D> resolved = GeometryValidator.ResolveMountingPlateHoles(zeroHoleMp);
            double expectedVolume = GeometryVolumeCalculator.BoxVolume(length, width, thickness);

            return (
                GeometryValidationResult.Ok(warnings),
                new CadGenerationPlan(
                    CadModelKind.MountingPlate,
                    "mounting_plate",
                    expectedVolume,
                    warnings,
                    new Dictionary<string, double>
                    {
                        ["length"] = length,
                        ["width"] = width,
                        ["thickness"] = thickness,
                        ["hole_count"] = 0,
                    },
                    MountingPlate: zeroHoleMp,
                    ResolvedHoles: resolved));
        }

        if (p.HoleDiameter is not double symmetricHoleDia)
        {
            return (
                GeometryValidationResult.Fail(
                    CadErrorCodes.MissingParameters,
                    "'mounting_plate' with holes requires 'hole_diameter' in mm."),
                null);
        }

        bool isCenterSingleHole =
            holeCount == 1 &&
            p.HolePositions is null &&
            string.Equals(p.HolePosition?.Trim(), "center", StringComparison.OrdinalIgnoreCase);

        if (isCenterSingleHole)
        {
            if (p.HoleDiameter is not double centerHoleDia)
            {
                return (
                    GeometryValidationResult.Fail(
                        CadErrorCodes.MissingParameters,
                        "'mounting_plate' with central hole requires 'hole_diameter' in mm."),
                    null);
            }

            var centerPoint = new Point2D[] { new(length / 2.0, width / 2.0) };
            var centerMp = new MountingPlateParameters(
                new Point3D(0, 0, 0),
                length,
                width,
                thickness,
                1,
                centerHoleDia,
                0.0)
            {
                ExplicitHoles = centerPoint
            };

            IReadOnlyList<Point2D> resolvedCenter = HoleLayoutResolver.ResolveMountingPlateHoles(centerMp, warnings);
            double centerVol = GeometryVolumeCalculator.MountingPlateVolume(length, width, thickness, 1, centerHoleDia);
            return (
                GeometryValidationResult.Ok(warnings),
                new CadGenerationPlan(
                    CadModelKind.MountingPlate,
                    "mounting_plate",
                    centerVol,
                    warnings,
                    new Dictionary<string, double>
                    {
                        ["length"] = length,
                        ["width"] = width,
                        ["thickness"] = thickness,
                        ["hole_count"] = 1,
                        ["hole_diameter"] = centerHoleDia,
                    },
                    MountingPlate: centerMp,
                    ResolvedHoles: resolvedCenter));
        }

        if (holeCount != 4)
        {
            return (
                GeometryValidationResult.Fail(
                    CadErrorCodes.InvalidHoleGeometry,
                    $"Symmetric corner layout requires hole_count == 4 (received {holeCount}); supply explicit 'hole_positions' for other hole counts."),
                null);
        }

        if (p.EdgeOffset is not double edgeOffset)
        {
            return (
                GeometryValidationResult.Fail(
                    CadErrorCodes.MissingParameters,
                    "4-corner mounting plate requires 'edge_offset' in mm when 'hole_positions' is not specified."),
                null);
        }

        var mp = new MountingPlateParameters(
            new Point3D(0, 0, 0),
            length,
            width,
            thickness,
            holeCount,
            symmetricHoleDia,
            edgeOffset);

        IReadOnlyList<Point2D> corners = HoleLayoutResolver.ResolveMountingPlateHoles(mp, warnings);
        double vol = GeometryVolumeCalculator.MountingPlateVolume(length, width, thickness, holeCount, symmetricHoleDia);

        if (thickness < GeometryLimits.ThinWallWarningThresholdMm)
        {
            warnings.Add($"Thin mounting plate thickness ({thickness} mm) detected.");
        }

        return (
            GeometryValidationResult.Ok(warnings),
            new CadGenerationPlan(
                CadModelKind.MountingPlate,
                "mounting_plate",
                vol,
                warnings,
                new Dictionary<string, double>
                {
                    ["length"] = length,
                    ["width"] = width,
                    ["thickness"] = thickness,
                    ["hole_count"] = holeCount,
                    ["hole_diameter"] = symmetricHoleDia,
                    ["edge_offset"] = edgeOffset,
                },
                MountingPlate: mp,
                ResolvedHoles: corners));
    }

    private static (GeometryValidationResult, CadGenerationPlan?) MapCylinder(
        DesignParameters p,
        List<string> warnings)
    {
        if (!TryResolveConsistentDouble(p.Height, p.Thickness, "height", "thickness", out double? zDim, out var conflict))
        {
            return (conflict!, null);
        }

        if (zDim is not double height)
        {
            return (
                GeometryValidationResult.Fail(
                    CadErrorCodes.MissingParameters,
                    "'cylinder' requires 'height' in mm."),
                null);
        }

        if (!p.Radius.HasValue && !p.Diameter.HasValue)
        {
            return (
                GeometryValidationResult.Fail(
                    CadErrorCodes.MissingParameters,
                    "'cylinder' requires either 'radius' or 'diameter' in mm."),
                null);
        }

        double radius = GeometryValidator.ResolveConsistentCylinderRadius(p.Radius, p.Diameter);
        var cylinder = new CylinderParameters(new Point3D(0, 0, 0), radius, height);
        GeometryValidator.ValidateCylinder(cylinder);

        double expectedVolume = GeometryVolumeCalculator.CylinderVolume(radius, height);
        return (
            GeometryValidationResult.Ok(warnings),
            new CadGenerationPlan(
                CadModelKind.Cylinder,
                "cylinder",
                expectedVolume,
                warnings,
                new Dictionary<string, double>
                {
                    ["radius"] = radius,
                    ["diameter"] = radius * 2.0,
                    ["height"] = height,
                },
                Cylinder: cylinder));
    }

    private static (GeometryValidationResult, CadGenerationPlan?) MapLBracket(
        DesignParameters p,
        List<string> warnings)
    {
        if (p.Length is not double length ||
            p.Width is not double width ||
            p.Height is not double height ||
            p.Thickness is not double thickness)
        {
            return (
                GeometryValidationResult.Fail(
                    CadErrorCodes.MissingParameters,
                    "'l_bracket' requires length, width, height, and thickness in mm."),
                null);
        }

        var lBracket = new LBracketParameters(new Point3D(0, 0, 0), length, width, height, thickness);
        GeometryValidator.ValidateLBracket(lBracket);

        if (thickness < GeometryLimits.ThinWallWarningThresholdMm)
        {
            warnings.Add($"Thin L-bracket wall thickness ({thickness} mm) detected.");
        }

        double expectedVolume = GeometryVolumeCalculator.LBracketVolume(length, width, height, thickness);
        return (
            GeometryValidationResult.Ok(warnings),
            new CadGenerationPlan(
                CadModelKind.LBracket,
                "l_bracket",
                expectedVolume,
                warnings,
                new Dictionary<string, double>
                {
                    ["length"] = length,
                    ["width"] = width,
                    ["height"] = height,
                    ["thickness"] = thickness,
                },
                LBracket: lBracket));
    }

    private static (GeometryValidationResult, CadGenerationPlan?) MapFlange(
        string modelType,
        DesignParameters p,
        List<string> warnings)
    {
        if (!TryResolveConsistentDouble(p.OuterDiameter, p.Diameter, "outer_diameter", "diameter", out double? outerDiameter, out var odConflict))
        {
            return (odConflict!, null);
        }
        outerDiameter ??= GetExtraDouble(p, "od");

        if (!TryResolveConsistentDouble(p.InnerDiameter, p.BoreDiameter, "inner_diameter", "bore_diameter", out double? innerDiameter, out var idConflict))
        {
            return (idConflict!, null);
        }
        innerDiameter ??= GetExtraDouble(p, "bore") ?? GetExtraDouble(p, "id");

        if (!TryResolveConsistentDouble(p.Thickness, p.Height, "thickness", "height", out double? thickness, out var thkConflict))
        {
            return (thkConflict!, null);
        }

        if (outerDiameter is not double od || innerDiameter is not double id || thickness is not double thk)
        {
            return (
                GeometryValidationResult.Fail(
                    CadErrorCodes.MissingParameters,
                    $"'{modelType}' requires outer_diameter, inner_diameter (or bore_diameter), and thickness in mm."),
                null);
        }

        if (!TryResolveConsistentInt(p.BoltHoleCount, p.HoleCount, "bolt_hole_count", "hole_count", out int? boltCountOpt, out var bcConflict))
        {
            return (bcConflict!, null);
        }

        int? extraBoltCount = GetExtraInt(p, "bolt_count");
        if (!TryResolveConsistentInt(boltCountOpt, extraBoltCount, "bolt_hole_count", "bolt_count", out int? mergedBoltCount, out var ebcConflict))
        {
            return (ebcConflict!, null);
        }
        int boltCount = mergedBoltCount ?? 0;

        if (!TryResolveConsistentDouble(p.BoltHoleDiameter, p.HoleDiameter, "bolt_hole_diameter", "hole_diameter", out double? boltDiameterOpt, out var bdConflict))
        {
            return (bdConflict!, null);
        }

        double? pcdAlias = GetExtraDouble(p, "pcd") ?? GetExtraDouble(p, "pitch_circle_diameter");
        if (!TryResolveConsistentDouble(p.BoltCircleDiameter, pcdAlias, "bolt_circle_diameter", "pcd", out double? boltCircleDiameterOpt, out var pcdConflict))
        {
            return (pcdConflict!, null);
        }

        if (boltCount > 0)
        {
            if (!boltDiameterOpt.HasValue)
            {
                return (
                    GeometryValidationResult.Fail(
                        CadErrorCodes.MissingParameters,
                        "'circular_flange' requires 'bolt_hole_diameter' when bolt_hole_count > 0."),
                    null);
            }

            if (!boltCircleDiameterOpt.HasValue)
            {
                return (
                    GeometryValidationResult.Fail(
                        CadErrorCodes.MissingParameters,
                        "'circular_flange' requires 'bolt_circle_diameter' when bolt_hole_count > 0."),
                    null);
            }
        }

        double boltDiameter = boltDiameterOpt ?? 0.0;
        double boltCircleDiameter = boltCircleDiameterOpt ?? 0.0;

        var flange = new FlangeParameters(
            new Point3D(0, 0, 0),
            od,
            id,
            thk,
            boltCount,
            boltDiameter,
            boltCircleDiameter);

        GeometryValidator.ValidateFlange(flange);
        IReadOnlyList<Point2D> boltOffsets = HoleLayoutResolver.ResolveFlangeBoltCenters(flange);

        double expectedVolume = GeometryVolumeCalculator.FlangeVolume(od, id, thk, boltCount, boltDiameter);
        var dims = new Dictionary<string, double>
        {
            ["outer_diameter"] = od,
            ["inner_diameter"] = id,
            ["thickness"] = thk,
            ["bolt_hole_count"] = boltCount,
        };
        if (boltCount > 0)
        {
            dims["bolt_hole_diameter"] = boltDiameter;
            dims["bolt_circle_diameter"] = boltCircleDiameter;
        }

        return (
            GeometryValidationResult.Ok(warnings),
            new CadGenerationPlan(
                CadModelKind.CircularFlange,
                "circular_flange",
                expectedVolume,
                warnings,
                dims,
                Flange: flange,
                ResolvedHoles: boltOffsets));
    }

    private static bool TryResolveConsistentDouble(
        double? primary,
        double? alias,
        string primaryName,
        string aliasName,
        out double? resolved,
        out GeometryValidationResult? conflict)
    {
        if (primary.HasValue && alias.HasValue &&
            Math.Abs(primary.Value - alias.Value) > GeometryLimits.ToleranceMm)
        {
            resolved = null;
            conflict = GeometryValidationResult.Fail(
                CadErrorCodes.ConflictingParameters,
                $"Conflicting dimensions: {primaryName}={primary.Value} mm conflicts with {aliasName}={alias.Value} mm.");
            return false;
        }

        resolved = primary ?? alias;
        conflict = null;
        return true;
    }

    private static bool TryResolveConsistentInt(
        int? primary,
        int? alias,
        string primaryName,
        string aliasName,
        out int? resolved,
        out GeometryValidationResult? conflict)
    {
        if (primary.HasValue && alias.HasValue && primary.Value != alias.Value)
        {
            resolved = null;
            conflict = GeometryValidationResult.Fail(
                CadErrorCodes.ConflictingParameters,
                $"Conflicting parameters: {primaryName}={primary.Value} conflicts with {aliasName}={alias.Value}.");
            return false;
        }

        resolved = primary ?? alias;
        conflict = null;
        return true;
    }

    private static double? GetExtraDouble(DesignParameters p, string key)
    {
        if (p.AdditionalParameters is null || !p.AdditionalParameters.TryGetValue(key, out JsonElement el))
        {
            return null;
        }

        return el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out double v) ? v : null;
    }

    private static int? GetExtraInt(DesignParameters p, string key)
    {
        if (p.AdditionalParameters is null || !p.AdditionalParameters.TryGetValue(key, out JsonElement el))
        {
            return null;
        }

        return el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out int v) ? v : null;
    }
}
