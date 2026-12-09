using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using DesignSim.CadEngine.Geometry;
using DesignSim.Core.Features;

namespace DesignSim.CadEngine.Features.Operations;

internal sealed class BooleanFeatureOperation : IFeatureOperation
{
    private readonly BooleanOperationType _opType;

    public string OperationType { get; }
    public string OutputKind => "solid";

    public BooleanFeatureOperation(string operationType, BooleanOperationType opType)
    {
        OperationType = operationType;
        _opType = opType;
    }

    public string Execute(FeatureDefinition feature, FeatureExecutionContext ctx)
    {
        string? targetId = FeatureParameterResolver.GetInputId(feature, "target")
            ?? FeatureParameterResolver.GetInputId(feature, "body")
            ?? FeatureParameterResolver.GetInputIdList(feature, "bodies").FirstOrDefault()
            ?? throw new InvalidOperationException($"Boolean feature '{feature.Id}' missing 'target' or 'bodies' input.");

        List<string> tools = FeatureParameterResolver.GetInputIdList(feature, "tools");
        string? singleTool = FeatureParameterResolver.GetInputId(feature, "tool");
        if (!string.IsNullOrWhiteSpace(singleTool)) tools.Add(singleTool);
        if (tools.Count == 0)
        {
            List<string> bodyList = FeatureParameterResolver.GetInputIdList(feature, "bodies");
            if (bodyList.Count > 1)
            {
                tools.AddRange(bodyList.Skip(1));
            }
        }

        if (tools.Count == 0)
        {
            throw new InvalidOperationException($"Boolean feature '{feature.Id}' requires at least one tool body.");
        }

        Solid3d target = ctx.GetRequiredBody(targetId, feature.Id);
        foreach (string toolId in tools)
        {
            Solid3d tool = ctx.GetRequiredBody(toolId, feature.Id);
            target.BooleanOperation(_opType, tool);
            ctx.DisposeConsumedBody(toolId);
        }

        if (target.IsNull || target.MassProperties.Volume <= FeatureResourceLimits.GeometryToleranceMm)
        {
            throw new InvalidOperationException($"Boolean {OperationType} '{feature.Id}' produced a degenerate/empty solid.");
        }

        // Transfer ownership cleanly from consumed targetId to output feature.Id
        ctx.Bodies.Remove(targetId);
        ctx.ConsumedBodies.Add(targetId);
        ctx.RegisterBody(feature.Id, target);
        return $"Executed {OperationType} ({targetId} with [{string.Join(",", tools)}]) -> '{feature.Id}'.";
    }
}

internal sealed class HoleFeatureOperation : IFeatureOperation
{
    public string OperationType => "hole";
    public string OutputKind => "solid";

    public string Execute(FeatureDefinition feature, FeatureExecutionContext ctx)
    {
        string bodyId = FeatureParameterResolver.GetInputId(feature, "body")
            ?? FeatureParameterResolver.GetInputId(feature, "target")
            ?? feature.DependsOn.FirstOrDefault()
            ?? throw new InvalidOperationException($"Hole feature '{feature.Id}' missing target 'body'.");

        Solid3d body = ctx.GetRequiredBody(bodyId, feature.Id);
        double diameter = ProfileBuilder.RequirePositive(feature, "diameter", ctx);
        double radius = diameter / 2.0;

        FeatureParameterResolver.GetOptionalVector(
            feature, "center", 0.0, 0.0, 0.0, ctx.NamedParameters, ctx.UnitScaleToMm,
            out double cx, out double cy, out double cz);

        bool throughAll = FeatureParameterResolver.GetOptionalBool(feature, "through_all", true);
        double overshoot = BooleanOperationService.ThroughHoleOvershootMm;

        Extents3d bounds = body.GeometricExtents;
        double minZ = bounds.MinPoint.Z;
        double maxZ = bounds.MaxPoint.Z;
        double bodyHeight = Math.Max(maxZ - minZ, 1.0);

        double cutZMin;
        double cutHeight;
        if (throughAll || !feature.Parameters.ContainsKey("depth"))
        {
            cutZMin = minZ - overshoot;
            cutHeight = bodyHeight + 2.0 * overshoot;
        }
        else
        {
            double depth = ProfileBuilder.RequirePositive(feature, "depth", ctx);
            cutZMin = maxZ - depth;
            cutHeight = depth + overshoot;
        }

        using var cutter = new Solid3d();
        cutter.SetDatabaseDefaults(ctx.Database);
        cutter.CreateFrustum(cutHeight, radius, radius, radius);
        cutter.TransformBy(Matrix3d.Displacement(new Vector3d(cx, cy, cutZMin + cutHeight / 2.0)));

        BooleanOperationService.Subtract(body, cutter);

        ctx.Bodies.Remove(bodyId);
        ctx.ConsumedBodies.Add(bodyId);
        ctx.RegisterBody(feature.Id, body);
        return $"Subtracted hole D={diameter:F2} mm at ({cx:F2}, {cy:F2}) -> '{feature.Id}'.";
    }
}

internal sealed class HolePatternFeatureOperation : IFeatureOperation
{
    public string OperationType => "hole_pattern";
    public string OutputKind => "solid";

    public string Execute(FeatureDefinition feature, FeatureExecutionContext ctx)
    {
        string bodyId = FeatureParameterResolver.GetInputId(feature, "body")
            ?? FeatureParameterResolver.GetInputId(feature, "target")
            ?? feature.DependsOn.FirstOrDefault()
            ?? throw new InvalidOperationException($"hole_pattern feature '{feature.Id}' missing target 'body'.");

        Solid3d body = ctx.GetRequiredBody(bodyId, feature.Id);
        double diameter = ProfileBuilder.RequirePositive(feature, "diameter", ctx);
        double radius = diameter / 2.0;

        Extents3d bounds = body.GeometricExtents;
        var centers = new List<(double X, double Y)>();

        string layout = (FeatureParameterResolver.GetOptionalString(feature, "layout", "explicit_centers") ?? "explicit_centers").ToLowerInvariant();
        if (layout == "four_corners")
        {
            double edgeOffset = ProfileBuilder.RequirePositive(feature, "edge_offset", ctx);
            double xMin = bounds.MinPoint.X;
            double xMax = bounds.MaxPoint.X;
            double yMin = bounds.MinPoint.Y;
            double yMax = bounds.MaxPoint.Y;
            centers.Add((xMin + edgeOffset, yMin + edgeOffset));
            centers.Add((xMax - edgeOffset, yMin + edgeOffset));
            centers.Add((xMax - edgeOffset, yMax - edgeOffset));
            centers.Add((xMin + edgeOffset, yMax - edgeOffset));
        }
        else if (layout == "circular")
        {
            int count = FeatureParameterResolver.GetOptionalInt(feature, "count", 4);
            double bcd = FeatureParameterResolver.GetOptionalDouble(feature, "bolt_circle_diameter", 0.0, ctx.NamedParameters, ctx.UnitScaleToMm);
            double circleR = bcd > 0.0 ? bcd / 2.0 : ProfileBuilder.RequirePositive(feature, "radius", ctx);
            FeatureParameterResolver.GetOptionalVector(feature, "center", 0.0, 0.0, 0.0, ctx.NamedParameters, ctx.UnitScaleToMm, out double pcx, out double pcy, out _);
            double startDeg = FeatureParameterResolver.GetOptionalDouble(feature, "start_angle_deg", 0.0, ctx.NamedParameters, 1.0);
            for (int i = 0; i < count; i++)
            {
                double a = (startDeg * Math.PI / 180.0) + (2.0 * Math.PI * i / count);
                centers.Add((pcx + circleR * Math.Cos(a), pcy + circleR * Math.Sin(a)));
            }
        }
        else if (FeatureParameterResolver.TryGetPointList2D(feature, "centers", ctx.NamedParameters, ctx.UnitScaleToMm, out List<(double X, double Y)> explicitPts, out _))
        {
            centers.AddRange(explicitPts);
        }

        if (centers.Count == 0 || centers.Count > FeatureResourceLimits.MaxPatternInstances)
        {
            throw new InvalidOperationException($"hole_pattern '{feature.Id}' produced invalid hole count {centers.Count}.");
        }

        double minZ = bounds.MinPoint.Z;
        double maxZ = bounds.MaxPoint.Z;
        double overshoot = BooleanOperationService.ThroughHoleOvershootMm;
        double cutZMin = minZ - overshoot;
        double cutHeight = Math.Max(maxZ - minZ, 1.0) + 2.0 * overshoot;

        foreach (var (hx, hy) in centers)
        {
            using var cutter = new Solid3d();
            cutter.SetDatabaseDefaults(ctx.Database);
            cutter.CreateFrustum(cutHeight, radius, radius, radius);
            cutter.TransformBy(Matrix3d.Displacement(new Vector3d(hx, hy, cutZMin + cutHeight / 2.0)));
            BooleanOperationService.Subtract(body, cutter);
        }

        ctx.Bodies.Remove(bodyId);
        ctx.ConsumedBodies.Add(bodyId);
        ctx.RegisterBody(feature.Id, body);
        return $"Subtracted {centers.Count} holes D={diameter:F2} mm ({layout}) -> '{feature.Id}'.";
    }
}

internal sealed class RectangularCutoutFeatureOperation : IFeatureOperation
{
    public string OperationType => "rectangular_cutout";
    public string OutputKind => "solid";

    public string Execute(FeatureDefinition feature, FeatureExecutionContext ctx)
    {
        string bodyId = FeatureParameterResolver.GetInputId(feature, "body")
            ?? FeatureParameterResolver.GetInputId(feature, "target")
            ?? feature.DependsOn.FirstOrDefault()
            ?? throw new InvalidOperationException($"rectangular_cutout '{feature.Id}' missing target 'body'.");

        Solid3d body = ctx.GetRequiredBody(bodyId, feature.Id);
        double w = ProfileBuilder.RequirePositive(feature, "width", ctx);
        double h = ProfileBuilder.RequirePositive(feature, "height", ctx);

        FeatureParameterResolver.GetOptionalVector(
            feature, "origin", 0.0, 0.0, 0.0, ctx.NamedParameters, ctx.UnitScaleToMm,
            out double ox, out double oy, out _);

        bool throughAll = FeatureParameterResolver.GetOptionalBool(feature, "through_all", true);
        Extents3d bounds = body.GeometricExtents;
        double overshoot = BooleanOperationService.ThroughHoleOvershootMm;
        double zMin = throughAll || !feature.Parameters.ContainsKey("depth")
            ? bounds.MinPoint.Z - overshoot
            : bounds.MaxPoint.Z - ProfileBuilder.RequirePositive(feature, "depth", ctx);
        double zHeight = throughAll || !feature.Parameters.ContainsKey("depth")
            ? Math.Max(bounds.MaxPoint.Z - bounds.MinPoint.Z, 1.0) + 2.0 * overshoot
            : ProfileBuilder.RequirePositive(feature, "depth", ctx) + overshoot;

        using var cutter = new Solid3d();
        cutter.SetDatabaseDefaults(ctx.Database);
        cutter.CreateBox(w, h, zHeight);
        cutter.TransformBy(Matrix3d.Displacement(new Vector3d(ox + w / 2.0, oy + h / 2.0, zMin + zHeight / 2.0)));

        BooleanOperationService.Subtract(body, cutter);

        ctx.Bodies.Remove(bodyId);
        ctx.ConsumedBodies.Add(bodyId);
        ctx.RegisterBody(feature.Id, body);
        return $"Subtracted rectangular_cutout {w:F2}x{h:F2} mm at ({ox:F2}, {oy:F2}) -> '{feature.Id}'.";
    }
}

internal sealed class SlotFeatureOperation : IFeatureOperation
{
    public string OperationType => "slot";
    public string OutputKind => "solid";

    public string Execute(FeatureDefinition feature, FeatureExecutionContext ctx)
    {
        string bodyId = FeatureParameterResolver.GetInputId(feature, "body")
            ?? FeatureParameterResolver.GetInputId(feature, "target")
            ?? feature.DependsOn.FirstOrDefault()
            ?? throw new InvalidOperationException($"slot '{feature.Id}' missing target 'body'.");

        Solid3d body = ctx.GetRequiredBody(bodyId, feature.Id);
        using Curve slotCurve = ProfileBuilder.BuildSlotProfile(feature, ctx);
        using Region region = ProfileBuilder.CurveToValidatedRegion(slotCurve, feature.Id);

        Extents3d bounds = body.GeometricExtents;
        double overshoot = BooleanOperationService.ThroughHoleOvershootMm;
        bool throughAll = FeatureParameterResolver.GetOptionalBool(feature, "through_all", true);
        double zMin = throughAll || !feature.Parameters.ContainsKey("depth")
            ? bounds.MinPoint.Z - overshoot
            : bounds.MaxPoint.Z - ProfileBuilder.RequirePositive(feature, "depth", ctx);
        double zHeight = throughAll || !feature.Parameters.ContainsKey("depth")
            ? Math.Max(bounds.MaxPoint.Z - bounds.MinPoint.Z, 1.0) + 2.0 * overshoot
            : ProfileBuilder.RequirePositive(feature, "depth", ctx) + overshoot;

        using var cutter = new Solid3d();
        cutter.SetDatabaseDefaults(ctx.Database);
        cutter.Extrude(region, zHeight, 0.0);
        // Align extruded slot base to zMin (CurveToValidatedRegion sits at profile elevation ~0)
        double curveZ = region.GeometricExtents.MinPoint.Z;
        cutter.TransformBy(Matrix3d.Displacement(new Vector3d(0.0, 0.0, zMin - curveZ)));

        BooleanOperationService.Subtract(body, cutter);

        ctx.Bodies.Remove(bodyId);
        ctx.ConsumedBodies.Add(bodyId);
        ctx.RegisterBody(feature.Id, body);
        return $"Subtracted slot cutter -> '{feature.Id}'.";
    }
}
