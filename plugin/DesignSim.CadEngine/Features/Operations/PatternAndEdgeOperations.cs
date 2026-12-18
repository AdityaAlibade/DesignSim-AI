using Autodesk.AutoCAD.BoundaryRepresentation;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using DesignSim.CadEngine.Geometry;
using DesignSim.CadEngine.Utilities;
using DesignSim.Core.Features;

namespace DesignSim.CadEngine.Features.Operations;

internal sealed class LinearPatternFeatureOperation : IFeatureOperation
{
    public string OperationType => "linear_pattern";
    public string OutputKind => "solid";

    public string Execute(FeatureDefinition feature, FeatureExecutionContext ctx)
    {
        string bodyId = FeatureParameterResolver.GetInputId(feature, "target_body")
            ?? FeatureParameterResolver.GetInputId(feature, "body")
            ?? FeatureParameterResolver.GetInputId(feature, "target")
            ?? FeatureParameterResolver.GetInputId(feature, "source")
            ?? feature.DependsOn.FirstOrDefault()
            ?? throw new InvalidOperationException($"linear_pattern '{feature.Id}' missing body input.");

        Solid3d target = ctx.GetRequiredBody(bodyId, feature.Id);
        int count = FeatureParameterResolver.GetOptionalInt(feature, "count", 2);
        if (count < 1 || count > FeatureResourceLimits.MaxPatternInstances)
        {
            throw new ArgumentOutOfRangeException(nameof(count), $"linear_pattern count {count} out of range 1..{FeatureResourceLimits.MaxPatternInstances}.");
        }

        double sx = 0.0, sy = 0.0, sz = 0.0;
        if (feature.Parameters.ContainsKey("step"))
        {
            FeatureParameterResolver.TryGetVector2Or3(feature, "step", ctx.NamedParameters, ctx.UnitScaleToMm, out sx, out sy, out sz, out _);
            if (count > 1 && Math.Sqrt(sx * sx + sy * sy + sz * sz) <= 1e-9)
            {
                throw new ArgumentOutOfRangeException(nameof(count), $"linear_pattern '{feature.Id}' requires non-zero step when count > 1.");
            }
        }
        else if (feature.Parameters.ContainsKey("spacing"))
        {
            double spacing = count > 1
                ? ProfileBuilder.RequirePositive(feature, "spacing", ctx)
                : FeatureParameterResolver.GetOptionalDouble(feature, "spacing", 0.0, ctx.NamedParameters, ctx.UnitScaleToMm);
            if (spacing < 0.0)
            {
                throw new ArgumentOutOfRangeException("spacing", $"linear_pattern '{feature.Id}' spacing cannot be negative ({spacing}).");
            }
            FeatureParameterResolver.GetOptionalVector(feature, "direction", 1.0, 0.0, 0.0, ctx.NamedParameters, 1.0, out double dx, out double dy, out double dz);
            var dir = new Vector3d(dx, dy, dz);
            if (dir.Length <= 1e-9 && count > 1)
            {
                throw new ArgumentException($"linear_pattern '{feature.Id}' direction cannot be zero when count > 1.");
            }
            if (dir.Length > 1e-9)
            {
                dir = dir.GetNormal();
                sx = dir.X * spacing;
                sy = dir.Y * spacing;
                sz = dir.Z * spacing;
            }
        }

        string? seedId = FeatureParameterResolver.GetInputId(feature, "seed_feature");
        string mode = (FeatureParameterResolver.GetOptionalString(feature, "mode", string.Empty) ?? string.Empty).Trim().ToLowerInvariant();
        bool includeSeed = FeatureParameterResolver.GetOptionalBool(feature, "include_seed", true);

        if (!string.IsNullOrWhiteSpace(seedId))
        {
            FeatureDefinition seed = ctx.Specification.Features.FirstOrDefault(f => string.Equals(f.Id, seedId, StringComparison.Ordinal))
                ?? throw new InvalidOperationException($"linear_pattern '{feature.Id}' references missing seed_feature '{seedId}'.");

            bool seedEqualsBody = string.Equals(seedId, bodyId, StringComparison.Ordinal);
            int startIdx = (!seedEqualsBody && !includeSeed) ? 0 : 1;
            bool isAdditive = mode == "additive_feature" ||
                (string.IsNullOrEmpty(mode) && seed.Type is "box_solid" or "cylinder_solid" or "cone_solid" or "sphere_solid" or "extrude");

            for (int i = startIdx; i < count; i++)
            {
                if (isAdditive)
                {
                    using Solid3d addTool = SeedCutterHelper.BuildAdditiveSeedSolid(seed, ctx);
                    addTool.TransformBy(Matrix3d.Displacement(new Vector3d(i * sx, i * sy, i * sz)));
                    BooleanOperationService.Union(target, addTool);
                }
                else
                {
                    using Solid3d cutter = SeedCutterHelper.BuildSeedCutter(seed, target, ctx);
                    cutter.TransformBy(Matrix3d.Displacement(new Vector3d(i * sx, i * sy, i * sz)));
                    BooleanOperationService.Subtract(target, cutter);
                }
            }
        }
        else if (count > 1)
        {
            using Solid3d template = (Solid3d)target.Clone();
            for (int i = 1; i < count; i++)
            {
                if (template.Clone() is not Solid3d clone) continue;
                using (clone)
                {
                    clone.TransformBy(Matrix3d.Displacement(new Vector3d(i * sx, i * sy, i * sz)));
                    BooleanOperationService.Union(target, clone);
                }
            }
        }

        ctx.Bodies.Remove(bodyId);
        ctx.ConsumedBodies.Add(bodyId);
        ctx.RegisterBody(feature.Id, target);
        return $"Created linear_pattern ({count} instances) -> '{feature.Id}'.";
    }
}

internal sealed class RectangularPatternFeatureOperation : IFeatureOperation
{
    public string OperationType => "rectangular_pattern";
    public string OutputKind => "solid";

    public string Execute(FeatureDefinition feature, FeatureExecutionContext ctx)
    {
        string bodyId = FeatureParameterResolver.GetInputId(feature, "target_body")
            ?? FeatureParameterResolver.GetInputId(feature, "body")
            ?? FeatureParameterResolver.GetInputId(feature, "target")
            ?? FeatureParameterResolver.GetInputId(feature, "source")
            ?? feature.DependsOn.FirstOrDefault()
            ?? throw new InvalidOperationException($"rectangular_pattern '{feature.Id}' missing body input.");

        Solid3d target = ctx.GetRequiredBody(bodyId, feature.Id);
        int cx = FeatureParameterResolver.GetOptionalInt(feature, "count_x", 2);
        int cy = FeatureParameterResolver.GetOptionalInt(feature, "count_y", 2);
        if (cx < 1 || cy < 1 || cx * cy > FeatureResourceLimits.MaxPatternInstances)
        {
            throw new ArgumentOutOfRangeException(nameof(cx), $"rectangular_pattern total instances ({cx * cy}) exceeds limit {FeatureResourceLimits.MaxPatternInstances}.");
        }

        double spX = FeatureParameterResolver.GetOptionalDouble(feature, "spacing_x", 0.0, ctx.NamedParameters, ctx.UnitScaleToMm);
        double spY = FeatureParameterResolver.GetOptionalDouble(feature, "spacing_y", 0.0, ctx.NamedParameters, ctx.UnitScaleToMm);

        string? seedId = FeatureParameterResolver.GetInputId(feature, "seed_feature");
        if (!string.IsNullOrWhiteSpace(seedId))
        {
            FeatureDefinition seed = ctx.Specification.Features.FirstOrDefault(f => string.Equals(f.Id, seedId, StringComparison.Ordinal))
                ?? throw new InvalidOperationException($"rectangular_pattern '{feature.Id}' references missing seed_feature '{seedId}'.");

            for (int ix = 0; ix < cx; ix++)
            {
                for (int iy = 0; iy < cy; iy++)
                {
                    if (ix == 0 && iy == 0) continue;
                    using Solid3d cutter = SeedCutterHelper.BuildSeedCutter(seed, target, ctx);
                    cutter.TransformBy(Matrix3d.Displacement(new Vector3d(ix * spX, iy * spY, 0.0)));
                    BooleanOperationService.Subtract(target, cutter);
                }
            }
        }
        else
        {
            using Solid3d template = (Solid3d)target.Clone();
            for (int ix = 0; ix < cx; ix++)
            {
                for (int iy = 0; iy < cy; iy++)
                {
                    if (ix == 0 && iy == 0) continue;
                    if (template.Clone() is not Solid3d clone) continue;
                    using (clone)
                    {
                        clone.TransformBy(Matrix3d.Displacement(new Vector3d(ix * spX, iy * spY, 0.0)));
                        BooleanOperationService.Union(target, clone);
                    }
                }
            }
        }

        ctx.Bodies.Remove(bodyId);
        ctx.ConsumedBodies.Add(bodyId);
        ctx.RegisterBody(feature.Id, target);
        return $"Created rectangular_pattern ({cx}x{cy}) -> '{feature.Id}'.";
    }
}

internal sealed class CircularPatternFeatureOperation : IFeatureOperation
{
    public string OperationType => "circular_pattern";
    public string OutputKind => "solid";

    public string Execute(FeatureDefinition feature, FeatureExecutionContext ctx)
    {
        string bodyId = FeatureParameterResolver.GetInputId(feature, "target_body")
            ?? FeatureParameterResolver.GetInputId(feature, "body")
            ?? FeatureParameterResolver.GetInputId(feature, "target")
            ?? FeatureParameterResolver.GetInputId(feature, "source")
            ?? feature.DependsOn.FirstOrDefault()
            ?? throw new InvalidOperationException($"circular_pattern '{feature.Id}' missing body input.");

        Solid3d target = ctx.GetRequiredBody(bodyId, feature.Id);
        int count = FeatureParameterResolver.GetOptionalInt(feature, "instance_count",
            FeatureParameterResolver.GetOptionalInt(feature, "count", 4));
        if (count < 2 || count > FeatureResourceLimits.MaxPatternInstances)
        {
            throw new ArgumentOutOfRangeException(nameof(count), $"circular_pattern instance_count {count} out of range 2..{FeatureResourceLimits.MaxPatternInstances}.");
        }

        FeatureParameterResolver.GetOptionalVector(feature, "center", 0.0, 0.0, 0.0, ctx.NamedParameters, ctx.UnitScaleToMm, out double ox, out double oy, out double oz);
        double totalDeg = feature.Parameters.ContainsKey("angular_span")
            ? FeatureParameterResolver.GetOptionalDouble(feature, "angular_span", 360.0, ctx.NamedParameters, 1.0)
            : FeatureParameterResolver.GetOptionalDouble(feature, "angle_deg", 360.0, ctx.NamedParameters, 1.0);
        double stepDeg = Math.Abs(totalDeg - 360.0) < 1e-6 ? (360.0 / count) : (totalDeg / Math.Max(1, count - 1));
        var axisOrigin = new Point3d(ox, oy, oz);

        string? seedId = FeatureParameterResolver.GetInputId(feature, "seed_feature");
        if (!string.IsNullOrWhiteSpace(seedId))
        {
            FeatureDefinition seed = ctx.Specification.Features.FirstOrDefault(f => string.Equals(f.Id, seedId, StringComparison.Ordinal))
                ?? throw new InvalidOperationException($"circular_pattern '{feature.Id}' references missing seed_feature '{seedId}'.");

            for (int i = 1; i < count; i++)
            {
                using Solid3d cutter = SeedCutterHelper.BuildSeedCutter(seed, target, ctx);
                double rad = (stepDeg * i) * Math.PI / 180.0;
                cutter.TransformBy(Matrix3d.Rotation(rad, Vector3d.ZAxis, axisOrigin));
                BooleanOperationService.Subtract(target, cutter);
            }
        }
        else
        {
            using Solid3d template = (Solid3d)target.Clone();
            for (int i = 1; i < count; i++)
            {
                if (template.Clone() is not Solid3d clone) continue;
                using (clone)
                {
                    double rad = (stepDeg * i) * Math.PI / 180.0;
                    clone.TransformBy(Matrix3d.Rotation(rad, Vector3d.ZAxis, axisOrigin));
                    BooleanOperationService.Union(target, clone);
                }
            }
        }

        ctx.Bodies.Remove(bodyId);
        ctx.ConsumedBodies.Add(bodyId);
        ctx.RegisterBody(feature.Id, target);
        return $"Created circular_pattern ({count} instances around ({ox:F1},{oy:F1})) -> '{feature.Id}'.";
    }
}

internal static class SeedCutterHelper
{
    public static Solid3d BuildSeedCutter(FeatureDefinition seed, Solid3d body, FeatureExecutionContext ctx)
    {
        Extents3d bounds = body.GeometricExtents;
        double minZ = bounds.MinPoint.Z;
        double maxZ = bounds.MaxPoint.Z;
        double overshoot = BooleanOperationService.ThroughHoleOvershootMm;
        double cutZMin = minZ - overshoot;
        double cutHeight = Math.Max(maxZ - minZ, 1.0) + 2.0 * overshoot;

        if (seed.Type == "hole")
        {
            double diameter = ProfileBuilder.RequirePositive(seed, "diameter", ctx);
            double radius = diameter / 2.0;
            FeatureParameterResolver.GetOptionalVector(seed, "center", 0.0, 0.0, 0.0, ctx.NamedParameters, ctx.UnitScaleToMm, out double cx, out double cy, out _);
            var cyl = new Solid3d();
            cyl.SetDatabaseDefaults(ctx.Database);
            cyl.CreateFrustum(cutHeight, radius, radius, radius);
            cyl.TransformBy(Matrix3d.Displacement(new Vector3d(cx, cy, cutZMin + cutHeight / 2.0)));
            return cyl;
        }
        if (seed.Type == "rectangular_cutout")
        {
            double w = ProfileBuilder.RequirePositive(seed, "width", ctx);
            double h = ProfileBuilder.RequirePositive(seed, "height", ctx);
            FeatureParameterResolver.GetOptionalVector(seed, "origin", 0.0, 0.0, 0.0, ctx.NamedParameters, ctx.UnitScaleToMm, out double ox, out double oy, out _);
            var box = new Solid3d();
            box.SetDatabaseDefaults(ctx.Database);
            box.CreateBox(w, h, cutHeight);
            box.TransformBy(Matrix3d.Displacement(new Vector3d(ox + w / 2.0, oy + h / 2.0, cutZMin + cutHeight / 2.0)));
            return box;
        }
        if (seed.Type == "slot")
        {
            using Curve slotCurve = ProfileBuilder.BuildSlotProfile(seed, ctx);
            using Region region = ProfileBuilder.CurveToValidatedRegion(slotCurve, seed.Id);
            var slotSolid = new Solid3d();
            slotSolid.SetDatabaseDefaults(ctx.Database);
            slotSolid.Extrude(region, cutHeight, 0.0);
            double curveZ = region.GeometricExtents.MinPoint.Z;
            slotSolid.TransformBy(Matrix3d.Displacement(new Vector3d(0.0, 0.0, cutZMin - curveZ)));
            return slotSolid;
        }
        throw new InvalidOperationException($"Unsupported seed_feature type '{seed.Type}' for subtractive pattern.");
    }

    public static Solid3d BuildAdditiveSeedSolid(FeatureDefinition seed, FeatureExecutionContext ctx)
    {
        if (seed.Type == "box_solid")
        {
            double l = ProfileBuilder.RequirePositive(seed, "length", ctx);
            double w = ProfileBuilder.RequirePositive(seed, "width", ctx);
            double h = ProfileBuilder.RequirePositive(seed, "height", ctx);
            FeatureParameterResolver.GetOptionalVector(seed, "origin", 0.0, 0.0, 0.0, ctx.NamedParameters, ctx.UnitScaleToMm, out double ox, out double oy, out double oz);
            var box = new Solid3d();
            box.SetDatabaseDefaults(ctx.Database);
            box.CreateBox(l, w, h);
            box.TransformBy(Matrix3d.Displacement(new Vector3d(ox + l / 2.0, oy + w / 2.0, oz + h / 2.0)));
            return box;
        }
        if (seed.Type == "cylinder_solid")
        {
            double radius = seed.Parameters.ContainsKey("radius")
                ? ProfileBuilder.RequirePositive(seed, "radius", ctx)
                : ProfileBuilder.RequirePositive(seed, "diameter", ctx) / 2.0;
            double h = ProfileBuilder.RequirePositive(seed, "height", ctx);
            string baseKey = seed.Parameters.ContainsKey("center") ? "center" : "origin";
            FeatureParameterResolver.GetOptionalVector(seed, baseKey, 0.0, 0.0, 0.0, ctx.NamedParameters, ctx.UnitScaleToMm, out double cx, out double cy, out double cz);
            var cyl = new Solid3d();
            cyl.SetDatabaseDefaults(ctx.Database);
            cyl.CreateFrustum(h, radius, radius, radius);
            cyl.TransformBy(Matrix3d.Displacement(new Vector3d(cx, cy, cz + h / 2.0)));
            return cyl;
        }
        throw new InvalidOperationException($"Unsupported seed_feature type '{seed.Type}' for additive pattern.");
    }
}

internal sealed class ChamferFeatureOperation : IFeatureOperation
{
    public string OperationType => "chamfer";
    public string OutputKind => "solid";

    public string Execute(FeatureDefinition feature, FeatureExecutionContext ctx)
    {
        string bodyId = FeatureParameterResolver.GetInputId(feature, "body")
            ?? FeatureParameterResolver.GetInputId(feature, "target")
            ?? feature.DependsOn.FirstOrDefault()
            ?? throw new InvalidOperationException($"chamfer '{feature.Id}' missing target body.");

        Solid3d body = ctx.GetRequiredBody(bodyId, feature.Id);
        double distance = ProfileBuilder.RequirePositive(feature, "distance", ctx);
        string selector = FeatureParameterResolver.GetOptionalString(feature, "edge_selector", "all_top_edges") ?? "all_top_edges";

        SubentityId[] edges = EdgeSelectionHelper.SelectEdges(body, selector);
        if (edges.Length == 0)
        {
            throw new InvalidOperationException($"Chamfer '{feature.Id}' found no edges matching selector '{selector}'.");
        }

        // Chamfer via semantic surface + edge set cleanly when supported by DB-resident Brep, otherwise graceful diagnostic error.
        EdgeSelectionHelper.ApplyChamferOrFillet(ctx, body, edges, isFillet: false, distance);

        ctx.Bodies.Remove(bodyId);
        ctx.ConsumedBodies.Add(bodyId);
        ctx.RegisterBody(feature.Id, body);
        return $"Applied {distance:F2} mm chamfer to {edges.Length} edge(s) ({selector}) -> '{feature.Id}'.";
    }
}

internal sealed class FilletFeatureOperation : IFeatureOperation
{
    public string OperationType => "fillet";
    public string OutputKind => "solid";

    public string Execute(FeatureDefinition feature, FeatureExecutionContext ctx)
    {
        string bodyId = FeatureParameterResolver.GetInputId(feature, "body")
            ?? FeatureParameterResolver.GetInputId(feature, "target")
            ?? feature.DependsOn.FirstOrDefault()
            ?? throw new InvalidOperationException($"fillet '{feature.Id}' missing target body.");

        Solid3d body = ctx.GetRequiredBody(bodyId, feature.Id);
        double radius = ProfileBuilder.RequirePositive(feature, "radius", ctx);
        string selector = FeatureParameterResolver.GetOptionalString(feature, "edge_selector", "all_top_edges") ?? "all_top_edges";

        SubentityId[] edges = EdgeSelectionHelper.SelectEdges(body, selector);
        if (edges.Length == 0)
        {
            throw new InvalidOperationException($"Fillet '{feature.Id}' found no edges matching selector '{selector}'.");
        }

        EdgeSelectionHelper.ApplyChamferOrFillet(ctx, body, edges, isFillet: true, radius);

        ctx.Bodies.Remove(bodyId);
        ctx.ConsumedBodies.Add(bodyId);
        ctx.RegisterBody(feature.Id, body);
        return $"Applied R={radius:F2} mm fillet to {edges.Length} edge(s) ({selector}) -> '{feature.Id}'.";
    }
}

internal static class EdgeSelectionHelper
{
    public static SubentityId[] SelectEdges(Solid3d solid, string selector)
    {
        Extents3d ext = solid.GeometricExtents;
        double minZ = ext.MinPoint.Z;
        double maxZ = ext.MaxPoint.Z;
        double cx = (ext.MinPoint.X + ext.MaxPoint.X) * 0.5;
        double cy = (ext.MinPoint.Y + ext.MaxPoint.Y) * 0.5;
        double outerRadiusEst = Math.Max(ext.MaxPoint.X - cx, ext.MaxPoint.Y - cy);
        var selected = new List<SubentityId>();

        using var brep = new Brep(solid);
        foreach (Edge edge in brep.Edges)
        {
            try
            {
                Point3d p1 = edge.Vertex1.Point;
                Point3d p2 = edge.Vertex2.Point;
                bool onTop = Math.Abs(p1.Z - maxZ) < 1e-3 && Math.Abs(p2.Z - maxZ) < 1e-3;
                bool onBot = Math.Abs(p1.Z - minZ) < 1e-3 && Math.Abs(p2.Z - minZ) < 1e-3;
                bool isVertical = Math.Abs(p1.X - p2.X) < 1e-3 && Math.Abs(p1.Y - p2.Y) < 1e-3 && Math.Abs(p1.Z - p2.Z) > 1e-3;

                double r1 = Math.Sqrt((p1.X - cx) * (p1.X - cx) + (p1.Y - cy) * (p1.Y - cy));
                double r2 = Math.Sqrt((p2.X - cx) * (p2.X - cx) + (p2.Y - cy) * (p2.Y - cy));
                bool nearOuter = outerRadiusEst > 1e-3 && Math.Min(r1, r2) >= 0.72 * outerRadiusEst;
                bool nearBore = outerRadiusEst > 1e-3 && Math.Max(r1, r2) < 0.72 * outerRadiusEst;

                bool match = selector switch
                {
                    "all_edges" => true,
                    "all_top_edges" => onTop,
                    "all_bottom_edges" => onBot,
                    "outer_perimeter_edges" => onTop || onBot,
                    "top_outer_edges" or "fastener_head_top_edges" => onTop && nearOuter,
                    "bottom_outer_edges" or "shaft_tip_edges" => onBot && nearOuter,
                    "top_bore_edges" => onTop && nearBore,
                    "bottom_bore_edges" => onBot && nearBore,
                    "circular_bore_edges" => (onTop || onBot) && nearBore,
                    "vertical_edges" => isVertical,
                    _ => false
                };

                if (match)
                {
                    selected.Add(edge.SubentityPath.SubentId);
                }
            }
            catch
            {
                // Skip degenerate edges
            }
        }

        return selected.ToArray();
    }

    public static void ApplyChamferOrFillet(
        FeatureExecutionContext ctx,
        Solid3d solid,
        SubentityId[] edges,
        bool isFillet,
        double value)
    {
        bool temporarilyAppended = false;
        if (solid.ObjectId.IsNull)
        {
            TransactionHelper.AppendToModelSpace(ctx.Transaction, ctx.ModelSpace, solid);
            temporarilyAppended = true;
        }

        try
        {
            if (isFillet)
            {
                var radii = new DoubleCollection();
                var startSetbacks = new DoubleCollection();
                var endSetbacks = new DoubleCollection();
                foreach (SubentityId _ in edges)
                {
                    radii.Add(value);
                    startSetbacks.Add(0.0);
                    endSetbacks.Add(0.0);
                }
                solid.FilletEdges(edges, radii, startSetbacks, endSetbacks);
            }
            else
            {
                using var brep = new Brep(solid);
                SubentityId targetEdgeId = edges[0];
                SubentityId baseFace = SubentityId.Null;
                Autodesk.AutoCAD.BoundaryRepresentation.Face? firstFace = null;

                foreach (Autodesk.AutoCAD.BoundaryRepresentation.Face face in brep.Faces)
                {
                    firstFace ??= face;
                    foreach (Autodesk.AutoCAD.BoundaryRepresentation.BoundaryLoop loop in face.Loops)
                    {
                        foreach (Edge e in loop.Edges)
                        {
                            if (e.SubentityPath.SubentId == targetEdgeId)
                            {
                                baseFace = face.SubentityPath.SubentId;
                                break;
                            }
                        }
                        if (baseFace != SubentityId.Null) break;
                    }
                    if (baseFace != SubentityId.Null) break;
                }

                if (baseFace == SubentityId.Null && firstFace is not null)
                {
                    baseFace = firstFace.SubentityPath.SubentId;
                }
                solid.ChamferEdges(edges, baseFace, value, value);
            }

            if (solid.IsNull || solid.MassProperties.Volume <= FeatureResourceLimits.GeometryToleranceMm)
            {
                throw new InvalidOperationException($"{(isFillet ? "Fillet" : "Chamfer")} operation left an empty or invalid solid.");
            }
        }
        finally
        {
            if (temporarilyAppended && !solid.IsErased && solid.ObjectId.IsValid)
            {
                // Leave ownership tracked; context registers final output_bodies cleanly
            }
        }
    }
}
