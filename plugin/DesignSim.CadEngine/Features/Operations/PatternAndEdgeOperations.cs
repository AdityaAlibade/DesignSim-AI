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
        string bodyId = FeatureParameterResolver.GetInputId(feature, "source")
            ?? FeatureParameterResolver.GetInputId(feature, "body")
            ?? feature.DependsOn.FirstOrDefault()
            ?? throw new InvalidOperationException($"linear_pattern '{feature.Id}' missing source body.");

        Solid3d source = ctx.GetRequiredBody(bodyId, feature.Id);
        int count = FeatureParameterResolver.GetOptionalInt(feature, "count", 2);
        if (count < 1 || count > FeatureResourceLimits.MaxPatternInstances)
        {
            throw new ArgumentOutOfRangeException(nameof(count), $"linear_pattern count {count} out of range 1..{FeatureResourceLimits.MaxPatternInstances}.");
        }

        double sx = 0.0, sy = 0.0, sz = 0.0;
        if (feature.Parameters.ContainsKey("step"))
        {
            FeatureParameterResolver.TryGetVector2Or3(feature, "step", ctx.NamedParameters, ctx.UnitScaleToMm, out sx, out sy, out sz, out _);
        }
        else if (feature.Parameters.ContainsKey("spacing"))
        {
            double spacing = ProfileBuilder.RequirePositive(feature, "spacing", ctx);
            FeatureParameterResolver.GetOptionalVector(feature, "direction", 1.0, 0.0, 0.0, ctx.NamedParameters, 1.0, out double dx, out double dy, out double dz);
            var dir = new Vector3d(dx, dy, dz);
            if (dir.Length > 1e-9)
            {
                dir = dir.GetNormal();
                sx = dir.X * spacing;
                sy = dir.Y * spacing;
                sz = dir.Z * spacing;
            }
        }

        // Union clones onto source body into one combined multi-lump or united Solid3d
        for (int i = 1; i < count; i++)
        {
            if (source.Clone() is not Solid3d clone) continue;
            using (clone)
            {
                clone.TransformBy(Matrix3d.Displacement(new Vector3d(i * sx, i * sy, i * sz)));
                BooleanOperationService.Union(source, clone);
            }
        }

        ctx.Bodies.Remove(bodyId);
        ctx.ConsumedBodies.Add(bodyId);
        ctx.RegisterBody(feature.Id, source);
        return $"Created linear_pattern ({count} instances) -> '{feature.Id}'.";
    }
}

internal sealed class RectangularPatternFeatureOperation : IFeatureOperation
{
    public string OperationType => "rectangular_pattern";
    public string OutputKind => "solid";

    public string Execute(FeatureDefinition feature, FeatureExecutionContext ctx)
    {
        string bodyId = FeatureParameterResolver.GetInputId(feature, "source")
            ?? FeatureParameterResolver.GetInputId(feature, "body")
            ?? feature.DependsOn.FirstOrDefault()
            ?? throw new InvalidOperationException($"rectangular_pattern '{feature.Id}' missing source body.");

        Solid3d source = ctx.GetRequiredBody(bodyId, feature.Id);
        int cx = FeatureParameterResolver.GetOptionalInt(feature, "count_x", 2);
        int cy = FeatureParameterResolver.GetOptionalInt(feature, "count_y", 2);
        if (cx < 1 || cy < 1 || cx * cy > FeatureResourceLimits.MaxPatternInstances)
        {
            throw new ArgumentOutOfRangeException(nameof(cx), $"rectangular_pattern total instances ({cx * cy}) exceeds limit {FeatureResourceLimits.MaxPatternInstances}.");
        }

        double spX = FeatureParameterResolver.GetOptionalDouble(feature, "spacing_x", 0.0, ctx.NamedParameters, ctx.UnitScaleToMm);
        double spY = FeatureParameterResolver.GetOptionalDouble(feature, "spacing_y", 0.0, ctx.NamedParameters, ctx.UnitScaleToMm);

        using Solid3d template = (Solid3d)source.Clone();
        for (int ix = 0; ix < cx; ix++)
        {
            for (int iy = 0; iy < cy; iy++)
            {
                if (ix == 0 && iy == 0) continue;
                if (template.Clone() is not Solid3d clone) continue;
                using (clone)
                {
                    clone.TransformBy(Matrix3d.Displacement(new Vector3d(ix * spX, iy * spY, 0.0)));
                    BooleanOperationService.Union(source, clone);
                }
            }
        }

        ctx.Bodies.Remove(bodyId);
        ctx.ConsumedBodies.Add(bodyId);
        ctx.RegisterBody(feature.Id, source);
        return $"Created rectangular_pattern ({cx}x{cy}) -> '{feature.Id}'.";
    }
}

internal sealed class CircularPatternFeatureOperation : IFeatureOperation
{
    public string OperationType => "circular_pattern";
    public string OutputKind => "solid";

    public string Execute(FeatureDefinition feature, FeatureExecutionContext ctx)
    {
        string bodyId = FeatureParameterResolver.GetInputId(feature, "source")
            ?? FeatureParameterResolver.GetInputId(feature, "body")
            ?? feature.DependsOn.FirstOrDefault()
            ?? throw new InvalidOperationException($"circular_pattern '{feature.Id}' missing source body.");

        Solid3d source = ctx.GetRequiredBody(bodyId, feature.Id);
        int count = FeatureParameterResolver.GetOptionalInt(feature, "instance_count",
            FeatureParameterResolver.GetOptionalInt(feature, "count", 4));
        if (count < 2 || count > FeatureResourceLimits.MaxPatternInstances)
        {
            throw new ArgumentOutOfRangeException(nameof(count), $"circular_pattern instance_count {count} out of range 2..{FeatureResourceLimits.MaxPatternInstances}.");
        }

        FeatureParameterResolver.GetOptionalVector(feature, "center", 0.0, 0.0, 0.0, ctx.NamedParameters, ctx.UnitScaleToMm, out double ox, out double oy, out double oz);
        double totalDeg = FeatureParameterResolver.GetOptionalDouble(feature, "angle_deg", 360.0, ctx.NamedParameters, 1.0);
        double stepDeg = Math.Abs(totalDeg - 360.0) < 1e-6 ? (360.0 / count) : (totalDeg / Math.Max(1, count - 1));
        var axisOrigin = new Point3d(ox, oy, oz);

        using Solid3d template = (Solid3d)source.Clone();
        for (int i = 1; i < count; i++)
        {
            if (template.Clone() is not Solid3d clone) continue;
            using (clone)
            {
                double rad = (stepDeg * i) * Math.PI / 180.0;
                clone.TransformBy(Matrix3d.Rotation(rad, Vector3d.ZAxis, axisOrigin));
                BooleanOperationService.Union(source, clone);
            }
        }

        ctx.Bodies.Remove(bodyId);
        ctx.ConsumedBodies.Add(bodyId);
        ctx.RegisterBody(feature.Id, source);
        return $"Created circular_pattern ({count} instances around ({ox:F1},{oy:F1})) -> '{feature.Id}'.";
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
        var selected = new List<SubentityId>();

        using var brep = new Brep(solid);
        foreach (Edge edge in brep.Edges)
        {
            try
            {
                Point3d p1 = edge.Vertex1.Point;
                Point3d p2 = edge.Vertex2.Point;
                bool match = selector switch
                {
                    "all_edges" => true,
                    "all_top_edges" => Math.Abs(p1.Z - maxZ) < 1e-3 && Math.Abs(p2.Z - maxZ) < 1e-3,
                    "all_bottom_edges" => Math.Abs(p1.Z - minZ) < 1e-3 && Math.Abs(p2.Z - minZ) < 1e-3,
                    "outer_perimeter_edges" =>
                        (Math.Abs(p1.Z - maxZ) < 1e-3 && Math.Abs(p2.Z - maxZ) < 1e-3) ||
                        (Math.Abs(p1.Z - minZ) < 1e-3 && Math.Abs(p2.Z - minZ) < 1e-3),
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
                SubentityId baseFace = brep.Faces.Cast<Autodesk.AutoCAD.BoundaryRepresentation.Face>()
                    .Select(f => f.SubentityPath.SubentId)
                    .FirstOrDefault();
                solid.ChamferEdges(edges, baseFace, value, value);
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
