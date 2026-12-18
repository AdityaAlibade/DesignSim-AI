using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using DesignSim.CadEngine.Utilities;
using DesignSim.Core.Features;

namespace DesignSim.CadEngine.Features;

/// <summary>
/// Deterministic native AutoCAD closed 2D planar profile builders supporting rectangles,
/// circles, regular polygons (hexagon via across-flats), explicit polygons, rounded rectangles, and slots.
/// </summary>
public static class ProfileBuilder
{
    public static Curve BuildRectangle(FeatureDefinition feature, FeatureExecutionContext ctx)
    {
        double length = RequirePositive(feature, "length", ctx);
        double width = RequirePositive(feature, "width", ctx);

        double ox = 0.0, oy = 0.0, oz = 0.0;
        if (feature.Parameters.ContainsKey("origin"))
        {
            if (!FeatureParameterResolver.TryGetVector2Or3(feature, "origin", ctx.NamedParameters, ctx.UnitScaleToMm, out ox, out oy, out oz, out string? err))
            {
                throw new ArgumentException(err);
            }
        }
        else if (feature.Parameters.ContainsKey("center"))
        {
            if (!FeatureParameterResolver.TryGetVector2Or3(feature, "center", ctx.NamedParameters, ctx.UnitScaleToMm, out double cx, out double cy, out oz, out string? err))
            {
                throw new ArgumentException(err);
            }
            ox = cx - length / 2.0;
            oy = cy - width / 2.0;
        }
        else if (FeatureParameterResolver.GetOptionalBool(feature, "centered", false))
        {
            ox = -length / 2.0;
            oy = -width / 2.0;
        }

        var poly = new Polyline(4)
        {
            Elevation = oz,
            Normal = Vector3d.ZAxis,
            Closed = true
        };
        poly.AddVertexAt(0, new Point2d(ox, oy), 0.0, 0.0, 0.0);
        poly.AddVertexAt(1, new Point2d(ox + length, oy), 0.0, 0.0, 0.0);
        poly.AddVertexAt(2, new Point2d(ox + length, oy + width), 0.0, 0.0, 0.0);
        poly.AddVertexAt(3, new Point2d(ox, oy + width), 0.0, 0.0, 0.0);
        return poly;
    }

    public static Curve BuildCircle(FeatureDefinition feature, FeatureExecutionContext ctx)
    {
        double radius;
        if (feature.Parameters.ContainsKey("radius"))
        {
            radius = RequirePositive(feature, "radius", ctx);
        }
        else
        {
            radius = RequirePositive(feature, "diameter", ctx) / 2.0;
        }

        FeatureParameterResolver.GetOptionalVector(
            feature, "center", 0.0, 0.0, 0.0, ctx.NamedParameters, ctx.UnitScaleToMm,
            out double cx, out double cy, out double cz);

        return new Circle(new Point3d(cx, cy, cz), Vector3d.ZAxis, radius);
    }

    public static Curve BuildRegularPolygon(FeatureDefinition feature, FeatureExecutionContext ctx)
    {
        int sides = feature.Parameters.ContainsKey("sides")
            ? FeatureParameterResolver.GetOptionalInt(feature, "sides", 6)
            : FeatureParameterResolver.GetOptionalInt(feature, "side_count", 6);
        if (sides < 3 || sides > 64)
        {
            throw new ArgumentException($"Polygon sides must be between 3 and 64 (got {sides}).");
        }

        double circumradius;
        if (feature.Parameters.ContainsKey("across_flats"))
        {
            double af = RequirePositive(feature, "across_flats", ctx);
            circumradius = af / (2.0 * Math.Cos(Math.PI / sides));
        }
        else if (feature.Parameters.ContainsKey("circumradius"))
        {
            circumradius = RequirePositive(feature, "circumradius", ctx);
        }
        else if (feature.Parameters.ContainsKey("radius"))
        {
            circumradius = RequirePositive(feature, "radius", ctx);
        }
        else
        {
            throw new ArgumentException($"Polygon profile '{feature.Id}' requires 'across_flats' or 'circumradius'.");
        }

        FeatureParameterResolver.GetOptionalVector(
            feature, "center", 0.0, 0.0, 0.0, ctx.NamedParameters, ctx.UnitScaleToMm,
            out double cx, out double cy, out double cz);

        double rotDeg = feature.Parameters.ContainsKey("rotation_deg")
            ? FeatureParameterResolver.GetOptionalDouble(feature, "rotation_deg", 0.0, ctx.NamedParameters, 1.0)
            : FeatureParameterResolver.GetOptionalDouble(feature, "rotation", 0.0, ctx.NamedParameters, 1.0);
        double rotRad = rotDeg * Math.PI / 180.0;

        var poly = new Polyline(sides)
        {
            Elevation = cz,
            Normal = Vector3d.ZAxis,
            Closed = true
        };

        for (int i = 0; i < sides; i++)
        {
            double angle = rotRad + (2.0 * Math.PI * i / sides);
            double x = cx + circumradius * Math.Cos(angle);
            double y = cy + circumradius * Math.Sin(angle);
            poly.AddVertexAt(i, new Point2d(x, y), 0.0, 0.0, 0.0);
        }

        return poly;
    }

    public static Curve BuildExplicitPolygon(FeatureDefinition feature, FeatureExecutionContext ctx)
    {
        if (!FeatureParameterResolver.TryGetPointList2D(
                feature, "points", ctx.NamedParameters, ctx.UnitScaleToMm,
                out List<(double X, double Y)> pts, out string? err))
        {
            throw new ArgumentException(err);
        }

        if (pts.Count < 3 || pts.Count > FeatureResourceLimits.MaxPolygonVertices)
        {
            throw new ArgumentException($"Explicit polygon requires 3..{FeatureResourceLimits.MaxPolygonVertices} vertices.");
        }

        double signedArea = 0.0;
        for (int i = 0; i < pts.Count; i++)
        {
            var (x1, y1) = pts[i];
            var (x2, y2) = pts[(i + 1) % pts.Count];
            signedArea += (x1 * y2) - (x2 * y1);
        }
        if (Math.Abs(signedArea * 0.5) <= FeatureResourceLimits.GeometryToleranceMm)
        {
            throw new ArgumentException($"Explicit polygon '{feature.Id}' is degenerate (zero area).");
        }

        double elevation = FeatureParameterResolver.GetOptionalDouble(feature, "elevation", 0.0, ctx.NamedParameters, ctx.UnitScaleToMm);
        var poly = new Polyline(pts.Count)
        {
            Elevation = elevation,
            Normal = Vector3d.ZAxis,
            Closed = true
        };
        for (int i = 0; i < pts.Count; i++)
        {
            poly.AddVertexAt(i, new Point2d(pts[i].X, pts[i].Y), 0.0, 0.0, 0.0);
        }

        string plane = (FeatureParameterResolver.GetOptionalString(feature, "plane", "xy") ?? "xy").Trim().ToLowerInvariant();
        if (plane == "xz")
        {
            poly.TransformBy(Matrix3d.Rotation(Math.PI / 2.0, Vector3d.XAxis, Point3d.Origin));
        }
        else if (plane == "yz")
        {
            poly.TransformBy(Matrix3d.Rotation(Math.PI / 2.0, Vector3d.XAxis, Point3d.Origin));
            poly.TransformBy(Matrix3d.Rotation(Math.PI / 2.0, Vector3d.ZAxis, Point3d.Origin));
        }
        return poly;
    }

    public static Curve BuildRoundedRectangle(FeatureDefinition feature, FeatureExecutionContext ctx)
    {
        double length = RequirePositive(feature, "length", ctx);
        double width = RequirePositive(feature, "width", ctx);
        double r = RequirePositive(feature, "corner_radius", ctx);
        if (r >= Math.Min(length, width) / 2.0 - FeatureResourceLimits.GeometryToleranceMm)
        {
            throw new ArgumentException($"corner_radius ({r} mm) must be strictly less than min(length, width) / 2.");
        }

        FeatureParameterResolver.GetOptionalVector(
            feature, "origin", 0.0, 0.0, 0.0, ctx.NamedParameters, ctx.UnitScaleToMm,
            out double x0, out double y0, out double z0);

        // 90-degree CCW quarter arc bulge = tan(pi / 8) = sqrt(2) - 1
        double bulge = Math.Sqrt(2.0) - 1.0;
        var poly = new Polyline(8)
        {
            Elevation = z0,
            Normal = Vector3d.ZAxis,
            Closed = true
        };
        poly.AddVertexAt(0, new Point2d(x0 + r, y0), 0.0, 0.0, 0.0);
        poly.AddVertexAt(1, new Point2d(x0 + length - r, y0), bulge, 0.0, 0.0);
        poly.AddVertexAt(2, new Point2d(x0 + length, y0 + r), 0.0, 0.0, 0.0);
        poly.AddVertexAt(3, new Point2d(x0 + length, y0 + width - r), bulge, 0.0, 0.0);
        poly.AddVertexAt(4, new Point2d(x0 + length - r, y0 + width), 0.0, 0.0, 0.0);
        poly.AddVertexAt(5, new Point2d(x0 + r, y0 + width), bulge, 0.0, 0.0);
        poly.AddVertexAt(6, new Point2d(x0, y0 + width - r), 0.0, 0.0, 0.0);
        poly.AddVertexAt(7, new Point2d(x0, y0 + r), bulge, 0.0, 0.0);
        return poly;
    }

    public static Curve BuildSlotProfile(FeatureDefinition feature, FeatureExecutionContext ctx)
    {
        double length = RequirePositive(feature, "length", ctx);
        double width = RequirePositive(feature, "width", ctx);
        if (length < width - FeatureResourceLimits.GeometryToleranceMm)
        {
            throw new ArgumentException($"Slot length ({length} mm) must be >= slot width ({width} mm).");
        }

        double cx, cy, cz;
        if (feature.Parameters.ContainsKey("center"))
        {
            FeatureParameterResolver.GetOptionalVector(feature, "center", 0.0, 0.0, 0.0, ctx.NamedParameters, ctx.UnitScaleToMm, out cx, out cy, out cz);
        }
        else if (feature.Parameters.ContainsKey("origin"))
        {
            FeatureParameterResolver.GetOptionalVector(feature, "origin", 0.0, 0.0, 0.0, ctx.NamedParameters, ctx.UnitScaleToMm, out double ox, out double oy, out cz);
            cx = ox + length / 2.0;
            cy = oy + width / 2.0;
        }
        else
        {
            cx = cy = cz = 0.0;
        }

        double radius = width / 2.0;
        double halfSpan = (length - width) / 2.0;
        string slotKind = (FeatureParameterResolver.GetOptionalString(feature, "slot_kind", "rounded_end") ?? "rounded_end").ToLowerInvariant();
        if (slotKind != "rectangular" && halfSpan <= 1e-6)
        {
            return new Circle(new Point3d(cx, cy, cz), Vector3d.ZAxis, radius);
        }

        double angleDeg = feature.Parameters.ContainsKey("angle_deg")
            ? FeatureParameterResolver.GetOptionalDouble(feature, "angle_deg", 0.0, ctx.NamedParameters, 1.0)
            : FeatureParameterResolver.GetOptionalDouble(feature, "rotation", 0.0, ctx.NamedParameters, 1.0);
        string? axis = FeatureParameterResolver.GetOptionalString(feature, "axis");
        if (string.Equals(axis, "y", StringComparison.OrdinalIgnoreCase) && Math.Abs(angleDeg) < 1e-9)
        {
            angleDeg = 90.0;
        }
        double rad = angleDeg * Math.PI / 180.0;
        double cos = Math.Cos(rad);
        double sin = Math.Sin(rad);

        Point2d TransformPt(double lx, double ly) =>
            new(cx + (lx * cos) - (ly * sin), cy + (lx * sin) + (ly * cos));

        if (slotKind == "rectangular")
        {
            double hl = length / 2.0;
            double hw = width / 2.0;
            var rectPoly = new Polyline(4) { Elevation = cz, Normal = Vector3d.ZAxis, Closed = true };
            rectPoly.AddVertexAt(0, TransformPt(-hl, -hw), 0.0, 0.0, 0.0);
            rectPoly.AddVertexAt(1, TransformPt(hl, -hw), 0.0, 0.0, 0.0);
            rectPoly.AddVertexAt(2, TransformPt(hl, hw), 0.0, 0.0, 0.0);
            rectPoly.AddVertexAt(3, TransformPt(-hl, hw), 0.0, 0.0, 0.0);
            return rectPoly;
        }

        // CCW stadium polyline with 180-degree semicircular end caps (bulge = tan(pi/4) = 1.0)
        var poly = new Polyline(4)
        {
            Elevation = cz,
            Normal = Vector3d.ZAxis,
            Closed = true
        };
        poly.AddVertexAt(0, TransformPt(-halfSpan, -radius), 0.0, 0.0, 0.0);
        poly.AddVertexAt(1, TransformPt(halfSpan, -radius), 1.0, 0.0, 0.0);
        poly.AddVertexAt(2, TransformPt(halfSpan, radius), 0.0, 0.0, 0.0);
        poly.AddVertexAt(3, TransformPt(-halfSpan, radius), 1.0, 0.0, 0.0);
        return poly;
    }

    public static Curve BuildInvoluteGearProfile(FeatureDefinition feature, FeatureExecutionContext ctx)
    {
        double moduleMm = RequirePositive(feature, "module", ctx);
        int toothCount = feature.Parameters.ContainsKey("tooth_count")
            ? FeatureParameterResolver.GetOptionalInt(feature, "tooth_count", 0)
            : (int)Math.Round(RequirePositive(feature, "tooth_count", ctx));
        if (feature.Parameters.TryGetValue("tooth_count", out var tcEl) && tcEl.ValueKind == System.Text.Json.JsonValueKind.Object)
        {
            toothCount = (int)Math.Round(RequirePositive(feature, "tooth_count", ctx));
        }
        double pressureAngleDeg = FeatureParameterResolver.GetOptionalDouble(feature, "pressure_angle_deg", 20.0, ctx.NamedParameters, 1.0);
        double rotationDeg = FeatureParameterResolver.GetOptionalDouble(feature, "rotation_deg", 0.0, ctx.NamedParameters, 1.0);

        FeatureParameterResolver.GetOptionalVector(
            feature, "center", 0.0, 0.0, 0.0, ctx.NamedParameters, ctx.UnitScaleToMm,
            out double cx, out double cy, out double cz);

        List<(double X, double Y)> pts = MechanicalGeometryMath.ComputeInvoluteGearPoints(
            moduleMm, toothCount, pressureAngleDeg, cx, cy, rotationDeg);
        if (pts.Count > FeatureResourceLimits.MaxGearProfileVertices)
        {
            throw new InvalidOperationException($"Gear '{feature.Id}' profile vertex count ({pts.Count}) exceeds limit {FeatureResourceLimits.MaxGearProfileVertices}.");
        }

        var poly = new Polyline(pts.Count)
        {
            Elevation = cz,
            Normal = Vector3d.ZAxis,
            Closed = true
        };
        for (int i = 0; i < pts.Count; i++)
        {
            poly.AddVertexAt(i, new Point2d(pts[i].X, pts[i].Y), 0.0, 0.0, 0.0);
        }
        return poly;
    }

    public static Curve BuildHelixPath(FeatureDefinition feature, FeatureExecutionContext ctx)
    {
        double radius = RequirePositive(feature, "radius", ctx);
        double pitch = RequirePositive(feature, "pitch", ctx);
        double height = RequirePositive(feature, "height", ctx);

        double computedTurns = height / pitch;
        if (computedTurns <= 0.0 || computedTurns > FeatureResourceLimits.MaxThreadTurns)
        {
            throw new ArgumentOutOfRangeException(nameof(feature),
                $"Helix '{feature.Id}' turns ({computedTurns:F2}) must be in (0, {FeatureResourceLimits.MaxThreadTurns}].");
        }
        if (feature.Parameters.ContainsKey("turns"))
        {
            double suppliedTurns = FeatureParameterResolver.GetOptionalDouble(feature, "turns", computedTurns, ctx.NamedParameters, 1.0);
            if (Math.Abs(suppliedTurns - computedTurns) > 1e-2)
            {
                throw new ArgumentException($"Helix '{feature.Id}' turns ({suppliedTurns}) conflicts with height/pitch ({computedTurns:F4}).");
            }
        }

        FeatureParameterResolver.GetOptionalVector(
            feature, "axis_origin", 0.0, 0.0, 0.0, ctx.NamedParameters, ctx.UnitScaleToMm,
            out double ax, out double ay, out double az);
        FeatureParameterResolver.GetOptionalVector(
            feature, "axis_direction", 0.0, 0.0, 1.0, ctx.NamedParameters, 1.0,
            out double vx, out double vy, out double vz);

        var axisVec = new Vector3d(vx, vy, vz);
        if (axisVec.Length <= FeatureResourceLimits.GeometryToleranceMm)
        {
            throw new ArgumentException($"Helix '{feature.Id}' axis_direction cannot be zero.");
        }
        Vector3d unitAxis = axisVec.GetNormal();

        string handed = (FeatureParameterResolver.GetOptionalString(feature, "handedness", "right") ?? "right").Trim().ToLowerInvariant();
        if (handed != "right" && handed != "left")
        {
            throw new ArgumentException($"Helix '{feature.Id}' handedness must be 'right' or 'left'.");
        }
        bool isRightHand = handed == "right";

        double startAngleRad = FeatureParameterResolver.GetOptionalDouble(feature, "start_angle_deg", 0.0, ctx.NamedParameters, 1.0) * Math.PI / 180.0;
        Vector3d refX = Math.Abs(unitAxis.DotProduct(Vector3d.ZAxis)) < 0.99
            ? Vector3d.ZAxis.CrossProduct(unitAxis).GetNormal()
            : Vector3d.XAxis;
        Vector3d refY = unitAxis.CrossProduct(refX).GetNormal();
        Vector3d radialDir = (refX * Math.Cos(startAngleRad)) + (refY * Math.Sin(startAngleRad));

        var originPt = new Point3d(ax, ay, az);
        var startPt = originPt + radialDir * radius;

        var helix = new Helix();
        helix.SetDatabaseDefaults(ctx.Database);
        helix.SetAxisPoint(originPt, false);
        helix.AxisVector = unitAxis;
        helix.BaseRadius = radius;
        helix.TopRadius = radius;
        helix.StartPoint = startPt;
        helix.Constrain = ConstrainType.Turns;
        helix.TurnHeight = pitch;
        helix.Turns = computedTurns;
        helix.Twist = isRightHand;
        helix.CreateHelix();
        return helix;
    }

    internal static Region CurveToValidatedRegion(Curve curve, string featureId)
    {
        if (!curve.Closed || !curve.IsPlanar)
        {
            throw new InvalidOperationException($"Profile for feature '{featureId}' must be closed and planar.");
        }
        var curves = new DBObjectCollection { curve };
        using var regions = Region.CreateFromCurves(curves);
        if (regions is null || regions.Count == 0 || regions[0] is not Region reg)
        {
            throw new InvalidOperationException($"Failed to generate planar Region from profile for '{featureId}'.");
        }
        if (reg.Area <= FeatureResourceLimits.GeometryToleranceMm)
        {
            reg.Dispose();
            throw new InvalidOperationException($"Profile for '{featureId}' produced a zero-area Region.");
        }
        return reg;
    }

    internal static double RequirePositive(FeatureDefinition feature, string key, FeatureExecutionContext ctx)
    {
        if (!FeatureParameterResolver.TryGetDouble(feature, key, ctx.NamedParameters, ctx.UnitScaleToMm, out double val, out string? err))
        {
            throw new ArgumentException(err);
        }
        if (double.IsNaN(val) || double.IsInfinity(val) || val <= FeatureResourceLimits.MinDimensionMm || val > FeatureResourceLimits.MaxDimensionMm)
        {
            throw new ArgumentOutOfRangeException(key, $"Feature '{feature.Id}' parameter '{key}'={val} is outside valid bounds (0, {FeatureResourceLimits.MaxDimensionMm}].");
        }
        return val;
    }
}
