using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using DesignSim.CadEngine.Geometry;
using DesignSim.CadEngine.Utilities;
using DesignSim.Core.Features;

namespace DesignSim.CadEngine.Features.Operations;

internal sealed class ExtrudeFeatureOperation : IFeatureOperation
{
    public string OperationType => "extrude";
    public string OutputKind => "solid";

    public string Execute(FeatureDefinition feature, FeatureExecutionContext ctx)
    {
        string? profileId = FeatureParameterResolver.GetInputId(feature, "profile")
            ?? feature.DependsOn.FirstOrDefault()
            ?? throw new InvalidOperationException($"Extrude feature '{feature.Id}' must reference a profile input.");

        Curve profile = ctx.GetRequiredProfile(profileId, feature.Id);
        double distance = ProfileBuilder.RequirePositive(feature, "distance", ctx);

        FeatureParameterResolver.GetOptionalVector(
            feature, "direction", 0.0, 0.0, 1.0, ctx.NamedParameters, 1.0,
            out double dx, out double dy, out double dz);

        double sign = dz < 0.0 ? -1.0 : 1.0;
        double taperRad = FeatureParameterResolver.GetOptionalDouble(feature, "taper_deg", 0.0, ctx.NamedParameters, 1.0) * Math.PI / 180.0;

        using Region region = ProfileBuilder.CurveToValidatedRegion(profile, feature.Id);
        var solid = new Solid3d();
        solid.SetDatabaseDefaults(ctx.Database);
        solid.Extrude(region, distance * sign, taperRad);

        if (solid.IsNull || solid.MassProperties.Volume <= FeatureResourceLimits.GeometryToleranceMm)
        {
            solid.Dispose();
            throw new InvalidOperationException($"Native AutoCAD Solid3d.Extrude produced an invalid solid for '{feature.Id}'.");
        }

        ctx.RegisterBody(feature.Id, solid);
        return $"Extruded profile '{profileId}' by {distance:F2} mm -> solid '{feature.Id}'.";
    }
}

internal sealed class RevolveFeatureOperation : IFeatureOperation
{
    public string OperationType => "revolve";
    public string OutputKind => "solid";

    public string Execute(FeatureDefinition feature, FeatureExecutionContext ctx)
    {
        string? profileId = FeatureParameterResolver.GetInputId(feature, "profile")
            ?? feature.DependsOn.FirstOrDefault()
            ?? throw new InvalidOperationException($"Revolve feature '{feature.Id}' must reference a profile input.");

        Curve profile = ctx.GetRequiredProfile(profileId, feature.Id);
        double angleDeg = feature.Parameters.ContainsKey("angle")
            ? FeatureParameterResolver.GetOptionalDouble(feature, "angle", 360.0, ctx.NamedParameters, 1.0)
            : FeatureParameterResolver.GetOptionalDouble(feature, "angle_deg", 360.0, ctx.NamedParameters, 1.0);
        if (angleDeg <= 0.0 || angleDeg > 360.0)
        {
            throw new ArgumentOutOfRangeException(nameof(angleDeg), $"Revolve angle must be in (0, 360], got {angleDeg}.");
        }

        FeatureParameterResolver.GetOptionalVector(
            feature, "axis_origin", 0.0, 0.0, 0.0, ctx.NamedParameters, ctx.UnitScaleToMm,
            out double ax, out double ay, out double az);
        FeatureParameterResolver.GetOptionalVector(
            feature, "axis_direction", 0.0, 0.0, 1.0, ctx.NamedParameters, 1.0,
            out double vx, out double vy, out double vz);

        var dir = new Vector3d(vx, vy, vz);
        if (dir.Length <= FeatureResourceLimits.GeometryToleranceMm)
        {
            throw new ArgumentException($"Revolve feature '{feature.Id}' axis_direction cannot be zero length.");
        }

        using Region region = ProfileBuilder.CurveToValidatedRegion(profile, feature.Id);
        var solid = new Solid3d();
        solid.SetDatabaseDefaults(ctx.Database);
        double angleRad = angleDeg * Math.PI / 180.0;
        solid.Revolve(region, new Point3d(ax, ay, az), dir.GetNormal(), angleRad);

        if (solid.IsNull || solid.MassProperties.Volume <= FeatureResourceLimits.GeometryToleranceMm)
        {
            solid.Dispose();
            throw new InvalidOperationException($"Native AutoCAD Solid3d.Revolve produced an invalid solid for '{feature.Id}'.");
        }

        ctx.RegisterBody(feature.Id, solid);
        return $"Revolved profile '{profileId}' by {angleDeg:F1} deg -> solid '{feature.Id}'.";
    }
}

internal sealed class BoxSolidFeatureOperation : IFeatureOperation
{
    public string OperationType => "box_solid";
    public string OutputKind => "solid";

    public string Execute(FeatureDefinition feature, FeatureExecutionContext ctx)
    {
        double length = ProfileBuilder.RequirePositive(feature, "length", ctx);
        double width = ProfileBuilder.RequirePositive(feature, "width", ctx);
        double height = ProfileBuilder.RequirePositive(feature, "height", ctx);

        FeatureParameterResolver.GetOptionalVector(
            feature, "origin", 0.0, 0.0, 0.0, ctx.NamedParameters, ctx.UnitScaleToMm,
            out double ox, out double oy, out double oz);

        var solid = new Solid3d();
        solid.SetDatabaseDefaults(ctx.Database);
        solid.CreateBox(length, width, height);
        solid.TransformBy(Matrix3d.Displacement(new Vector3d(ox + length / 2.0, oy + width / 2.0, oz + height / 2.0)));

        ctx.RegisterBody(feature.Id, solid);
        return $"Created box_solid {length:F2}x{width:F2}x{height:F2} mm -> '{feature.Id}'.";
    }
}

internal sealed class CylinderSolidFeatureOperation : IFeatureOperation
{
    public string OperationType => "cylinder_solid";
    public string OutputKind => "solid";

    public string Execute(FeatureDefinition feature, FeatureExecutionContext ctx)
    {
        double radius = feature.Parameters.ContainsKey("radius")
            ? ProfileBuilder.RequirePositive(feature, "radius", ctx)
            : ProfileBuilder.RequirePositive(feature, "diameter", ctx) / 2.0;
        double height = ProfileBuilder.RequirePositive(feature, "height", ctx);

        string cylPosKey = feature.Parameters.ContainsKey("center") ? "center" : "origin";
        FeatureParameterResolver.GetOptionalVector(
            feature, cylPosKey, 0.0, 0.0, 0.0, ctx.NamedParameters, ctx.UnitScaleToMm,
            out double cx, out double cy, out double cz);

        var solid = new Solid3d();
        solid.SetDatabaseDefaults(ctx.Database);
        solid.CreateFrustum(height, radius, radius, radius);
        solid.TransformBy(Matrix3d.Displacement(new Vector3d(cx, cy, cz + height / 2.0)));

        ctx.RegisterBody(feature.Id, solid);
        return $"Created cylinder_solid R={radius:F2}, H={height:F2} mm -> '{feature.Id}'.";
    }
}

internal sealed class ConeSolidFeatureOperation : IFeatureOperation
{
    public string OperationType => "cone_solid";
    public string OutputKind => "solid";

    public string Execute(FeatureDefinition feature, FeatureExecutionContext ctx)
    {
        double bottomRadius = ProfileBuilder.RequirePositive(feature, "bottom_radius", ctx);
        double topRadius = FeatureParameterResolver.GetOptionalDouble(feature, "top_radius", 0.0, ctx.NamedParameters, ctx.UnitScaleToMm);
        if (topRadius < 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(topRadius), "top_radius cannot be negative.");
        }
        double height = ProfileBuilder.RequirePositive(feature, "height", ctx);

        string conePosKey = feature.Parameters.ContainsKey("center") ? "center" : "origin";
        FeatureParameterResolver.GetOptionalVector(
            feature, conePosKey, 0.0, 0.0, 0.0, ctx.NamedParameters, ctx.UnitScaleToMm,
            out double cx, out double cy, out double cz);

        var solid = new Solid3d();
        solid.SetDatabaseDefaults(ctx.Database);
        // AutoCAD CreateFrustum interprets 0 topRadius gracefully, or very tiny epsilon if needed.
        double effectiveTop = Math.Max(topRadius, 1e-4);
        solid.CreateFrustum(height, bottomRadius, bottomRadius, effectiveTop);
        solid.TransformBy(Matrix3d.Displacement(new Vector3d(cx, cy, cz + height / 2.0)));

        ctx.RegisterBody(feature.Id, solid);
        return $"Created cone_solid R_bot={bottomRadius:F2}, R_top={topRadius:F2}, H={height:F2} mm -> '{feature.Id}'.";
    }
}

internal sealed class SphereSolidFeatureOperation : IFeatureOperation
{
    public string OperationType => "sphere_solid";
    public string OutputKind => "solid";

    public string Execute(FeatureDefinition feature, FeatureExecutionContext ctx)
    {
        double radius = feature.Parameters.ContainsKey("radius")
            ? ProfileBuilder.RequirePositive(feature, "radius", ctx)
            : ProfileBuilder.RequirePositive(feature, "diameter", ctx) / 2.0;

        FeatureParameterResolver.GetOptionalVector(
            feature, "center", 0.0, 0.0, 0.0, ctx.NamedParameters, ctx.UnitScaleToMm,
            out double cx, out double cy, out double cz);

        var solid = new Solid3d();
        solid.SetDatabaseDefaults(ctx.Database);
        solid.CreateSphere(radius);
        solid.TransformBy(Matrix3d.Displacement(new Vector3d(cx, cy, cz)));

        ctx.RegisterBody(feature.Id, solid);
        return $"Created sphere_solid R={radius:F2} mm -> '{feature.Id}'.";
    }
}

internal sealed class HollowBoxFeatureOperation : IFeatureOperation
{
    public string OperationType => "hollow_box";
    public string OutputKind => "solid";

    public string Execute(FeatureDefinition feature, FeatureExecutionContext ctx)
    {
        double length = ProfileBuilder.RequirePositive(feature, "length", ctx);
        double width = ProfileBuilder.RequirePositive(feature, "width", ctx);
        double height = ProfileBuilder.RequirePositive(feature, "height", ctx);
        double wall = ProfileBuilder.RequirePositive(feature, "wall_thickness", ctx);
        string? explicitFace = FeatureParameterResolver.GetOptionalString(feature, "open_face", null)?.Trim().ToLowerInvariant();
        bool topOpen = feature.Parameters.ContainsKey("open_top")
            ? FeatureParameterResolver.GetOptionalBool(feature, "open_top", true)
            : FeatureParameterResolver.GetOptionalBool(feature, "top_open", true);
        string openFace = !string.IsNullOrWhiteSpace(explicitFace)
            ? explicitFace!
            : (topOpen ? "top" : "none");

        double overshoot = BooleanOperationService.ThroughHoleOvershootMm;
        double innerL = length - 2.0 * wall;
        double innerW;
        double innerH;
        double offX = wall;
        double offY;
        double offZ = wall;

        if (openFace == "front_y")
        {
            innerW = width - wall + overshoot;
            innerH = height - 2.0 * wall;
            offY = -overshoot;
            if (innerL <= 0.0 || (width - wall) <= 0.0 || innerH <= 0.0)
            {
                throw new InvalidOperationException($"hollow_box '{feature.Id}' (open_face='front_y') wall_thickness ({wall} mm) leaves non-positive interior cavity.");
            }
        }
        else if (openFace is "top" or "none")
        {
            bool isTop = openFace == "top";
            innerW = width - 2.0 * wall;
            innerH = isTop ? (height - wall + overshoot) : (height - 2.0 * wall);
            offY = wall;
            if (innerL <= 0.0 || innerW <= 0.0 || (isTop ? (height - wall) : innerH) <= 0.0)
            {
                throw new InvalidOperationException($"hollow_box '{feature.Id}' wall_thickness ({wall} mm) leaves non-positive interior cavity.");
            }
        }
        else
        {
            throw new ArgumentException($"hollow_box '{feature.Id}' unsupported open_face '{openFace}'. Allowed: 'top', 'front_y', 'none'.");
        }

        FeatureParameterResolver.GetOptionalVector(
            feature, "origin", 0.0, 0.0, 0.0, ctx.NamedParameters, ctx.UnitScaleToMm,
            out double ox, out double oy, out double oz);

        var outer = new Solid3d();
        outer.SetDatabaseDefaults(ctx.Database);
        outer.CreateBox(length, width, height);
        outer.TransformBy(Matrix3d.Displacement(new Vector3d(ox + length / 2.0, oy + width / 2.0, oz + height / 2.0)));

        using var inner = new Solid3d();
        inner.SetDatabaseDefaults(ctx.Database);
        inner.CreateBox(innerL, innerW, innerH);
        inner.TransformBy(Matrix3d.Displacement(new Vector3d(
            ox + offX + innerL / 2.0,
            oy + offY + innerW / 2.0,
            oz + offZ + innerH / 2.0)));

        BooleanOperationService.Subtract(outer, inner);
        ctx.RegisterBody(feature.Id, outer);
        return $"Created hollow_box {length:F2}x{width:F2}x{height:F2} mm (wall={wall:F2}, open_face={openFace}) -> '{feature.Id}'.";
    }
}
