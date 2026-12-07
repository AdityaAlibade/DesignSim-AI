using System.Globalization;
using DesignSim.CadEngine.Models;

namespace DesignSim.CadEngine.Utilities;

/// <summary>
/// Pure C# rigid placement validation, coordinate transform math, and metadata serialization.
/// Rejects arbitrary scaling, shear, and mirroring rather than silently distorting solid geometry.
/// </summary>
public static class PlacementValidator
{
    private const double ScaleTolerance = 1e-4;
    private const double MatrixTolerance = 1e-4;

    public static void Validate(PlacementTransform placement)
    {
        ArgumentNullException.ThrowIfNull(placement);
        GeometryValidator.ValidatePoint(placement.Translation, nameof(placement.Translation));
        GeometryValidator.ValidateFinite(placement.RotationZDegrees, nameof(placement.RotationZDegrees));
        GeometryValidator.ValidateFinite(placement.ScaleX, nameof(placement.ScaleX));
        GeometryValidator.ValidateFinite(placement.ScaleY, nameof(placement.ScaleY));
        GeometryValidator.ValidateFinite(placement.ScaleZ, nameof(placement.ScaleZ));

        if (placement.IsMirrored)
        {
            throw new InvalidOperationException(
                "Mirrored placement transforms are unsupported during parametric CAD regeneration.");
        }

        if (Math.Abs(placement.ScaleX - 1.0) > ScaleTolerance ||
            Math.Abs(placement.ScaleY - 1.0) > ScaleTolerance ||
            Math.Abs(placement.ScaleZ - 1.0) > ScaleTolerance)
        {
            throw new InvalidOperationException(
                $"External scaling ({placement.ScaleX:F3}, {placement.ScaleY:F3}, {placement.ScaleZ:F3}) is unsupported; edit parametric dimensions in millimetres instead.");
        }
    }

    /// <summary>
    /// Validates a row-major 16-element 4x4 homogeneous matrix represents a rigid proper rotation + translation
    /// (orthonormal 3x3 submatrix with determinant == +1 and bottom row [0, 0, 0, 1]).
    /// </summary>
    public static bool IsRigidProperTransformMatrix(IReadOnlyList<double> matrix4x4)
    {
        ArgumentNullException.ThrowIfNull(matrix4x4);
        if (matrix4x4.Count != 16)
        {
            return false;
        }

        for (int i = 0; i < 16; i++)
        {
            if (double.IsNaN(matrix4x4[i]) || double.IsInfinity(matrix4x4[i]))
            {
                return false;
            }
        }

        if (Math.Abs(matrix4x4[12]) > MatrixTolerance ||
            Math.Abs(matrix4x4[13]) > MatrixTolerance ||
            Math.Abs(matrix4x4[14]) > MatrixTolerance ||
            Math.Abs(matrix4x4[15] - 1.0) > MatrixTolerance)
        {
            return false;
        }

        double r00 = matrix4x4[0], r01 = matrix4x4[1], r02 = matrix4x4[2];
        double r10 = matrix4x4[4], r11 = matrix4x4[5], r12 = matrix4x4[6];
        double r20 = matrix4x4[8], r21 = matrix4x4[9], r22 = matrix4x4[10];

        // Column norms == 1
        double n0 = (r00 * r00) + (r10 * r10) + (r20 * r20);
        double n1 = (r01 * r01) + (r11 * r11) + (r21 * r21);
        double n2 = (r02 * r02) + (r12 * r12) + (r22 * r22);
        if (Math.Abs(n0 - 1.0) > MatrixTolerance ||
            Math.Abs(n1 - 1.0) > MatrixTolerance ||
            Math.Abs(n2 - 1.0) > MatrixTolerance)
        {
            return false;
        }

        // Pairwise orthogonality
        double d01 = (r00 * r01) + (r10 * r11) + (r20 * r21);
        double d02 = (r00 * r02) + (r10 * r12) + (r20 * r22);
        double d12 = (r01 * r02) + (r11 * r12) + (r21 * r22);
        if (Math.Abs(d01) > MatrixTolerance ||
            Math.Abs(d02) > MatrixTolerance ||
            Math.Abs(d12) > MatrixTolerance)
        {
            return false;
        }

        // Determinant == +1 (det == -1 indicates mirroring/reflection)
        double det =
            (r00 * ((r11 * r22) - (r12 * r21))) -
            (r01 * ((r10 * r22) - (r12 * r20))) +
            (r02 * ((r10 * r21) - (r11 * r20)));

        return Math.Abs(det - 1.0) <= MatrixTolerance;
    }

    public static Point3D ComputeTranslationDelta(Point3D currentCentroid, Point3D canonicalCentroid)
    {
        GeometryValidator.ValidatePoint(currentCentroid, nameof(currentCentroid));
        GeometryValidator.ValidatePoint(canonicalCentroid, nameof(canonicalCentroid));

        return new Point3D(
            currentCentroid.X - canonicalCentroid.X,
            currentCentroid.Y - canonicalCentroid.Y,
            currentCentroid.Z - canonicalCentroid.Z);
    }

    public static Point3D TransformPoint(Point3D localPoint, PlacementTransform placement)
    {
        Validate(placement);
        GeometryValidator.ValidatePoint(localPoint, nameof(localPoint));

        double rad = placement.RotationZDegrees * (Math.PI / 180.0);
        double cos = Math.Cos(rad);
        double sin = Math.Sin(rad);

        double rx = (localPoint.X * cos) - (localPoint.Y * sin);
        double ry = (localPoint.X * sin) + (localPoint.Y * cos);

        return new Point3D(
            rx + placement.Translation.X,
            ry + placement.Translation.Y,
            localPoint.Z + placement.Translation.Z);
    }

    public static IReadOnlyList<Point3D> TransformHolePositions(
        IReadOnlyList<Point2D> localHoles,
        PlacementTransform placement,
        double zOffset = 0.0)
    {
        ArgumentNullException.ThrowIfNull(localHoles);
        Validate(placement);

        var worldPoints = new Point3D[localHoles.Count];
        for (int i = 0; i < localHoles.Count; i++)
        {
            worldPoints[i] = TransformPoint(new Point3D(localHoles[i].X, localHoles[i].Y, zOffset), placement);
        }

        return worldPoints;
    }

    public static PlacementTransform ResolvePreservedPlacement(
        Point3D canonicalCentroid,
        PlacementTransform recordedPlacement,
        Point3D actualCentroid)
    {
        Validate(recordedPlacement);
        GeometryValidator.ValidatePoint(canonicalCentroid, nameof(canonicalCentroid));
        GeometryValidator.ValidatePoint(actualCentroid, nameof(actualCentroid));

        // Canonical centroid rotated by recorded Z rotation without translation shows where
        // canonical origin's centroid lands under pure rotation. Subtracting from actualCentroid
        // preserves BOTH the tracked rotation and any subsequent AutoCAD MOVE translation.
        var rotatedCentroid = TransformPoint(
            canonicalCentroid,
            PlacementTransform.Rigid(new Point3D(0, 0, 0), recordedPlacement.RotationZDegrees));

        var translation = new Point3D(
            actualCentroid.X - rotatedCentroid.X,
            actualCentroid.Y - rotatedCentroid.Y,
            actualCentroid.Z - rotatedCentroid.Z);

        return PlacementTransform.Rigid(translation, recordedPlacement.RotationZDegrees);
    }

    public static bool HasSignificantZExtentChange(double currentExtentZ, double expectedHeightZ)
    {
        if (expectedHeightZ <= 0.0 || double.IsNaN(currentExtentZ) || double.IsInfinity(currentExtentZ))
        {
            return false;
        }

        return Math.Abs(currentExtentZ - expectedHeightZ) > Math.Max(0.05, expectedHeightZ * 0.005);
    }

    public static bool HasSignificantVolumeDrift(double currentVolume, double recordedVolume)
    {
        if (recordedVolume <= 0.0 || double.IsNaN(currentVolume) || double.IsInfinity(currentVolume))
        {
            return false;
        }

        double relError = Math.Abs(currentVolume - recordedVolume) / recordedVolume;
        return relError > GeometryLimits.VolumeRelativeTolerance;
    }

    public static string ComputeGeometrySignature(CadGenerationPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var parts = new List<string> { $"type={plan.ModelType}" };
        foreach (KeyValuePair<string, double> kv in plan.AppliedDimensions.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{kv.Key}={kv.Value:R}"));
        }

        if (plan.ResolvedHoles is { Count: > 0 } holes)
        {
            string holeSig = string.Join(
                ",",
                holes.Select(h => string.Create(CultureInfo.InvariantCulture, $"({h.X:R},{h.Y:R})")));
            parts.Add($"holes=[{holeSig}]");
        }

        return string.Join("|", parts);
    }

    public static string SerializeCentroidMetadata(Point3D centroid, int revision, string? designId) =>
        SerializePlacementMetadata(
            centroid,
            PlacementTransform.Identity,
            revision,
            designId,
            material: "unspecified",
            geometrySignature: string.Empty,
            expectedExtentZ: 0.0);

    public static string SerializePlacementMetadata(
        Point3D centroid,
        PlacementTransform placement,
        int revision,
        string? designId,
        string material,
        string geometrySignature,
        double expectedExtentZ) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"cx={centroid.X:R};cy={centroid.Y:R};cz={centroid.Z:R};" +
            $"tx={placement.Translation.X:R};ty={placement.Translation.Y:R};tz={placement.Translation.Z:R};" +
            $"rz={placement.RotationZDegrees:R};bz={expectedExtentZ:R};" +
            $"rev={revision};id={designId ?? string.Empty};mat={material};gsig={geometrySignature}");

    public static bool TryParseCentroidMetadata(string? raw, out Point3D canonicalCentroid, out int revision)
    {
        bool ok = TryParsePlacementMetadata(
            raw,
            out canonicalCentroid,
            out _,
            out revision,
            out _,
            out _,
            out _,
            out _);
        return ok;
    }

    public static bool TryParsePlacementMetadata(
        string? raw,
        out Point3D canonicalCentroid,
        out PlacementTransform placement,
        out int revision,
        out string? designId,
        out string material,
        out string geometrySignature,
        out double expectedExtentZ)
    {
        canonicalCentroid = new Point3D(0, 0, 0);
        placement = PlacementTransform.Identity;
        revision = 0;
        designId = null;
        material = "unspecified";
        geometrySignature = string.Empty;
        expectedExtentZ = 0.0;

        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        double? cx = null, cy = null, cz = null;
        double tx = 0.0, ty = 0.0, tz = 0.0, rz = 0.0;
        foreach (string part in raw.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            if (eq <= 0) continue;

            string key = part[..eq].Trim();
            string val = part[(eq + 1)..].Trim();

            switch (key)
            {
                case "cx" when double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double x):
                    cx = x;
                    break;
                case "cy" when double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double y):
                    cy = y;
                    break;
                case "cz" when double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double z):
                    cz = z;
                    break;
                case "tx" when double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double ttx):
                    tx = ttx;
                    break;
                case "ty" when double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double tty):
                    ty = tty;
                    break;
                case "tz" when double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double ttz):
                    tz = ttz;
                    break;
                case "rz" when double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double rzz):
                    rz = rzz;
                    break;
                case "bz" when double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double bzz):
                    expectedExtentZ = bzz;
                    break;
                case "rev" when int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int r):
                    revision = r;
                    break;
                case "id":
                    designId = string.IsNullOrWhiteSpace(val) ? null : val;
                    break;
                case "mat":
                    material = string.IsNullOrWhiteSpace(val) ? "unspecified" : val;
                    break;
                case "gsig":
                    geometrySignature = val;
                    break;
            }
        }

        if (cx.HasValue && cy.HasValue && cz.HasValue)
        {
            canonicalCentroid = new Point3D(cx.Value, cy.Value, cz.Value);
            placement = PlacementTransform.Rigid(new Point3D(tx, ty, tz), rz);
            return true;
        }

        return false;
    }
}
