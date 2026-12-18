using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using DesignSim.CadEngine.Geometry;
using DesignSim.CadEngine.Utilities;
using DesignSim.Core.Features;

namespace DesignSim.CadEngine.Features.Operations;

internal sealed class SweepFeatureOperation : IFeatureOperation
{
    public string OperationType => "sweep";
    public string OutputKind => "solid";

    public string Execute(FeatureDefinition feature, FeatureExecutionContext ctx)
    {
        string profileId = FeatureParameterResolver.GetInputId(feature, "profile")
            ?? FeatureParameterResolver.GetInputId(feature, "section")
            ?? throw new InvalidOperationException($"Sweep feature '{feature.Id}' requires an input 'profile'.");
        string pathId = FeatureParameterResolver.GetInputId(feature, "path")
            ?? throw new InvalidOperationException($"Sweep feature '{feature.Id}' requires an input 'path'.");

        Curve profileCurve = ctx.GetRequiredProfile(profileId, feature.Id);
        Curve pathCurve = ctx.GetRequiredProfile(pathId, feature.Id);

        double scaleFactor = FeatureParameterResolver.GetOptionalDouble(feature, "scale_factor", 1.0, ctx.NamedParameters, 1.0);
        if (scaleFactor <= 0.0 || double.IsNaN(scaleFactor) || double.IsInfinity(scaleFactor))
        {
            throw new ArgumentOutOfRangeException(nameof(scaleFactor), $"Sweep '{feature.Id}' scale_factor must be > 0.");
        }
        double twistDeg = FeatureParameterResolver.GetOptionalDouble(feature, "twist_deg", 0.0, ctx.NamedParameters, 1.0);
        bool bank = FeatureParameterResolver.GetOptionalBool(feature, "bank", true);

        var optsBuilder = new SweepOptionsBuilder
        {
            Align = SweepOptionsAlignOption.AlignSweepEntityToPath,
            Bank = bank,
            CheckIntersections = true,
            ScaleFactor = scaleFactor,
            TwistAngle = twistDeg * Math.PI / 180.0
        };

        using Region profileRegion = ProfileBuilder.CurveToValidatedRegion(profileCurve, feature.Id);
        var solid = new Solid3d();
        solid.SetDatabaseDefaults(ctx.Database);
        solid.CreateSweptSolid(profileRegion, pathCurve, optsBuilder.ToSweepOptions());

        if (solid.IsNull || solid.MassProperties.Volume <= FeatureResourceLimits.GeometryToleranceMm)
        {
            solid.Dispose();
            throw new InvalidOperationException($"Native AutoCAD Solid3d.CreateSweptSolid produced an invalid solid for '{feature.Id}'.");
        }

        ctx.RegisterBody(feature.Id, solid);
        return $"Swept '{profileId}' along '{pathId}' -> solid '{feature.Id}' (V={solid.MassProperties.Volume:F3} mm^3).";
    }
}

internal sealed class TransformFeatureOperation : IFeatureOperation
{
    public string OperationType => "transform";
    public string OutputKind => "solid";

    public string Execute(FeatureDefinition feature, FeatureExecutionContext ctx)
    {
        string bodyId = FeatureParameterResolver.GetInputId(feature, "body")
            ?? FeatureParameterResolver.GetInputId(feature, "target_body")
            ?? FeatureParameterResolver.GetInputId(feature, "target")
            ?? feature.DependsOn.FirstOrDefault()
            ?? throw new InvalidOperationException($"Transform feature '{feature.Id}' missing target body.");

        Solid3d body = ctx.GetRequiredBody(bodyId, feature.Id);

        double rotDeg = FeatureParameterResolver.GetOptionalDouble(feature, "rotation_deg", 0.0, ctx.NamedParameters, 1.0);
        if (Math.Abs(rotDeg) > 1e-9)
        {
            FeatureParameterResolver.GetOptionalVector(feature, "rotation_axis", 0.0, 0.0, 1.0, ctx.NamedParameters, 1.0, out double rx, out double ry, out double rz);
            FeatureParameterResolver.GetOptionalVector(feature, "rotation_origin", 0.0, 0.0, 0.0, ctx.NamedParameters, ctx.UnitScaleToMm, out double ox, out double oy, out double oz);
            var axisVec = new Vector3d(rx, ry, rz);
            if (axisVec.Length <= FeatureResourceLimits.GeometryToleranceMm)
            {
                throw new ArgumentException($"Transform '{feature.Id}' rotation_axis cannot be zero length.");
            }
            body.TransformBy(Matrix3d.Rotation(rotDeg * Math.PI / 180.0, axisVec.GetNormal(), new Point3d(ox, oy, oz)));
        }

        if (feature.Parameters.ContainsKey("translation"))
        {
            FeatureParameterResolver.GetOptionalVector(feature, "translation", 0.0, 0.0, 0.0, ctx.NamedParameters, ctx.UnitScaleToMm, out double tx, out double ty, out double tz);
            if (Math.Abs(tx) > 1e-12 || Math.Abs(ty) > 1e-12 || Math.Abs(tz) > 1e-12)
            {
                body.TransformBy(Matrix3d.Displacement(new Vector3d(tx, ty, tz)));
            }
        }

        ctx.Bodies.Remove(bodyId);
        ctx.ConsumedBodies.Add(bodyId);
        ctx.RegisterBody(feature.Id, body);
        return $"Transformed body '{bodyId}' -> '{feature.Id}'.";
    }
}

internal sealed class ExternalThreadFeatureOperation : IFeatureOperation
{
    public string OperationType => "external_thread";
    public string OutputKind => "solid";

    public string Execute(FeatureDefinition feature, FeatureExecutionContext ctx)
    {
        return ThreadHelixSweepHelper.ApplyThread(feature, ctx, isInternal: false);
    }
}

internal sealed class InternalThreadFeatureOperation : IFeatureOperation
{
    public string OperationType => "internal_thread";
    public string OutputKind => "solid";

    public string Execute(FeatureDefinition feature, FeatureExecutionContext ctx)
    {
        return ThreadHelixSweepHelper.ApplyThread(feature, ctx, isInternal: true);
    }
}

internal static class ThreadHelixSweepHelper
{
    public static string ApplyThread(FeatureDefinition feature, FeatureExecutionContext ctx, bool isInternal)
    {
        string bodyId = FeatureParameterResolver.GetInputId(feature, "body")
            ?? FeatureParameterResolver.GetInputId(feature, "target_body")
            ?? FeatureParameterResolver.GetInputId(feature, "target")
            ?? feature.DependsOn.FirstOrDefault()
            ?? throw new InvalidOperationException($"{feature.Type} '{feature.Id}' missing target body.");

        Solid3d body = ctx.GetRequiredBody(bodyId, feature.Id);
        double nominalDia = ProfileBuilder.RequirePositive(feature, "nominal_diameter", ctx);
        double pitch = ProfileBuilder.RequirePositive(feature, "pitch", ctx);
        double threadedLength = ProfileBuilder.RequirePositive(feature, "threaded_length", ctx);
        double startZ = FeatureParameterResolver.GetOptionalDouble(feature, "thread_start_z", 0.0, ctx.NamedParameters, ctx.UnitScaleToMm);

        string handed = (FeatureParameterResolver.GetOptionalString(feature, "handedness", "right") ?? "right").Trim().ToLowerInvariant();
        if (handed != "right" && handed != "left")
        {
            throw new ArgumentException($"{feature.Type} '{feature.Id}' handedness must be 'right' or 'left'.");
        }
        bool isRightHand = handed == "right";

        string detail = (FeatureParameterResolver.GetOptionalString(feature, "detail_level", "simplified") ?? "simplified").Trim().ToLowerInvariant();
        if (detail != "simplified" && detail != "detailed")
        {
            throw new ArgumentException($"{feature.Type} '{feature.Id}' detail_level must be 'simplified' or 'detailed'.");
        }

        MechanicalGeometryMath.IsoThreadDimensions iso = MechanicalGeometryMath.ComputeIsoThread(nominalDia, pitch);
        double turnsNominal = threadedLength / pitch;
        if (turnsNominal > FeatureResourceLimits.MaxThreadTurns)
        {
            throw new ArgumentOutOfRangeException(nameof(threadedLength),
                $"{feature.Type} '{feature.Id}' turn count ({turnsNominal:F1}) exceeds limit ({FeatureResourceLimits.MaxThreadTurns}).");
        }

        Extents3d ext = body.GeometricExtents;
        double bodyMinZ = ext.MinPoint.Z;
        double bodyMaxZ = ext.MaxPoint.Z;
        if (startZ < bodyMinZ - 0.5 || startZ + threadedLength > bodyMaxZ + 0.5)
        {
            throw new InvalidOperationException(
                $"{feature.Type} '{feature.Id}' Z range [{startZ:F2}, {startZ + threadedLength:F2}] exceeds host solid Z bounds [{bodyMinZ:F2}, {bodyMaxZ:F2}].");
        }

        if (detail == "simplified")
        {
            ctx.Bodies.Remove(bodyId);
            ctx.ConsumedBodies.Add(bodyId);
            ctx.RegisterBody(feature.Id, body);
            return $"Validated simplified {(isInternal ? "internal" : "external")} ISO nominal thread {iso.Designation} ({handed}-hand, L={threadedLength:F2} mm) -> '{feature.Id}'.";
        }

        // Detailed native helical thread sweep & Boolean subtraction.
        // Add 0.5*pitch run-in/run-out outside thread ends so end faces remain cleanly cut without ACIS coplanar slivers.
        double lead = 0.5 * pitch;
        double totalHelixHeight = threadedLength + 2.0 * lead;
        double helixStartZ = startZ - lead;
        double totalTurns = totalHelixHeight / pitch;

        double helixRadius = isInternal ? (iso.MinorDiameterMm / 2.0) : (iso.MajorDiameterMm / 2.0);
        double cutDepth = Math.Max(0.1, isInternal
            ? ((iso.MajorDiameterMm - iso.MinorDiameterMm) / 2.0)
            : iso.ThreadDepthMm);

        // Keep max axial cutter width strictly < 0.86*pitch so adjacent helical turns never touch/self-intersect in ACIS.
        double outerClearance = 0.12 * pitch;
        double crestAxialHalf = 0.08 * pitch;
        double openAxialHalf = Math.Min(0.41 * pitch, crestAxialHalf + (cutDepth + outerClearance) * Math.Tan(Math.PI / 6.0));

        // 2D local section rotated smoothly by SweepOptions (BasePoint = origin (0,0,0), radial direction mapped cleanly):
        // With TwistAngle=0, Bank=true, Align=AlignSweepEntityToPath, AutoCAD points local +X along Frenet normal (-radial inward).
        // Wait: to keep external vs internal radial cut sign 100% invariant, orient the trapezoid inward (-X or +X).
        // Let's draw a symmetric narrow 60-degree groove polygon centered radially around startPoint=(helixRadius,0,helixStartZ):
        // For external thread: cutter reaches inward to root (helixRadius - cutDepth) and clears outer cylinder (helixRadius + outerClearance).
        // For internal thread: cutter reaches outward to major (helixRadius + cutDepth) and clears minor bore (helixRadius - outerClearance).
        double rInner = isInternal ? (helixRadius - outerClearance) : (helixRadius - cutDepth);
        double rOuter = isInternal ? (helixRadius + cutDepth) : (helixRadius + outerClearance);
        if (rInner <= 0.05)
        {
            throw new InvalidOperationException($"{feature.Type} '{feature.Id}' root radius ({rInner:F3} mm) is non-positive.");
        }

        using var helix = new Helix();
        helix.SetDatabaseDefaults(ctx.Database);
        helix.SetAxisPoint(new Point3d(0.0, 0.0, helixStartZ), false);
        helix.AxisVector = Vector3d.ZAxis;
        helix.BaseRadius = helixRadius;
        helix.TopRadius = helixRadius;
        helix.StartPoint = new Point3d(helixRadius, 0.0, helixStartZ);
        helix.Constrain = ConstrainType.Turns;
        helix.TurnHeight = pitch;
        helix.Turns = totalTurns;
        helix.Twist = isRightHand;
        helix.CreateHelix();

        // Build closed radial-axial cutter profile centered at origin of XY so AlignSweepEntityToPath + Bank locks radially along Frenet normal.
        // Local X maps inward (toward helix axis = negative radial delta from helixRadius), local Y maps parallel to Z axis.
        double xAtRoot = isInternal ? -(rOuter - helixRadius) : (helixRadius - rInner);
        double xAtClearance = isInternal ? (helixRadius - rInner) : -(rOuter - helixRadius);

        using var cutterPoly = new Polyline(4) { Elevation = 0.0, Normal = Vector3d.ZAxis, Closed = true };
        cutterPoly.AddVertexAt(0, new Point2d(xAtRoot, -crestAxialHalf), 0.0, 0.0, 0.0);
        cutterPoly.AddVertexAt(1, new Point2d(xAtClearance, -openAxialHalf), 0.0, 0.0, 0.0);
        cutterPoly.AddVertexAt(2, new Point2d(xAtClearance, openAxialHalf), 0.0, 0.0, 0.0);
        cutterPoly.AddVertexAt(3, new Point2d(xAtRoot, crestAxialHalf), 0.0, 0.0, 0.0);

        using Region cutterRegion = ProfileBuilder.CurveToValidatedRegion(cutterPoly, feature.Id);
        var optsBuilder = new SweepOptionsBuilder
        {
            Align = SweepOptionsAlignOption.AlignSweepEntityToPath,
            Bank = true,
            BasePoint = Point3d.Origin,
            CheckIntersections = true
        };

        using var threadCutter = new Solid3d();
        threadCutter.SetDatabaseDefaults(ctx.Database);
        threadCutter.CreateSweptSolid(cutterRegion, helix, optsBuilder.ToSweepOptions());

        if (threadCutter.IsNull || threadCutter.MassProperties.Volume <= FeatureResourceLimits.GeometryToleranceMm)
        {
            throw new InvalidOperationException(
                $"Native AutoCAD helical thread sweep produced an empty cutter for '{feature.Id}' (D={nominalDia:F2}, P={pitch:F3}).");
        }

        BooleanOperationService.Subtract(body, threadCutter);
        if (body.IsNull || body.MassProperties.Volume <= FeatureResourceLimits.GeometryToleranceMm)
        {
            throw new InvalidOperationException($"Boolean subtraction of detailed thread left an invalid body for '{feature.Id}'.");
        }

        ctx.Bodies.Remove(bodyId);
        ctx.ConsumedBodies.Add(bodyId);
        ctx.RegisterBody(feature.Id, body);
        return $"Generated detailed {(isInternal ? "internal" : "external")} helical ISO thread D={nominalDia:F2} P={pitch:F3} ({handed}-hand, L={threadedLength:F2} mm) -> '{feature.Id}' (V={body.MassProperties.Volume:F3} mm^3).";
    }
}
