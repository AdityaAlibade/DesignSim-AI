namespace DesignSim.CadEngine.Features;

/// <summary>
/// Deterministic, host-independent mechanical geometry math (ISO 68-1 nominal thread geometry
/// and unshifted involute spur gear tooth curve generation).
/// </summary>
public static class MechanicalGeometryMath
{
    public sealed record IsoThreadDimensions(
        double NominalDiameterMm,
        double PitchMm,
        double MajorDiameterMm,
        double PitchDiameterMm,
        double MinorDiameterMm,
        double ExternalRootDiameterMm,
        double FundamentalHeightMm,
        double ThreadDepthMm)
    {
        public string Designation => $"M{NominalDiameterMm:0.##}x{PitchMm:0.###}";
    }

    public static IsoThreadDimensions ComputeIsoThread(double nominalDiameterMm, double pitchMm)
    {
        if (nominalDiameterMm <= 0.0) throw new ArgumentOutOfRangeException(nameof(nominalDiameterMm));
        if (pitchMm <= 0.0 || pitchMm >= nominalDiameterMm * 0.45)
        {
            throw new ArgumentOutOfRangeException(nameof(pitchMm), $"Pitch {pitchMm} is invalid for diameter {nominalDiameterMm} mm.");
        }

        double h = (Math.Sqrt(3.0) / 2.0) * pitchMm;
        double major = nominalDiameterMm;
        double pitchD = major - (2.0 * 3.0 / 8.0) * h;      // d - 0.64951905 * P
        double minorD = major - (2.0 * 5.0 / 8.0) * h;      // d - 1.08253175 * P
        double extRootD = major - (17.0 / 12.0) * h;        // d - 1.226869 * P
        double depth = (major - extRootD) / 2.0;

        return new IsoThreadDimensions(
            Math.Round(nominalDiameterMm, 6),
            Math.Round(pitchMm, 6),
            Math.Round(major, 6),
            Math.Round(pitchD, 6),
            Math.Round(minorD, 6),
            Math.Round(extRootD, 6),
            Math.Round(h, 6),
            Math.Round(depth, 6));
    }

    public static List<(double X, double Y)> ComputeInvoluteGearPoints(
        double moduleMm,
        int toothCount,
        double pressureAngleDeg = 20.0,
        double centerX = 0.0,
        double centerY = 0.0,
        double rotationDeg = 0.0,
        int involuteSamples = 8)
    {
        if (moduleMm <= 0.0) throw new ArgumentOutOfRangeException(nameof(moduleMm));
        if (toothCount < 6 || toothCount > FeatureResourceLimits.MaxGearTeeth)
        {
            throw new ArgumentOutOfRangeException(nameof(toothCount), $"Tooth count {toothCount} must be in [6, {FeatureResourceLimits.MaxGearTeeth}].");
        }
        if (pressureAngleDeg < 10.0 || pressureAngleDeg > 35.0)
        {
            throw new ArgumentOutOfRangeException(nameof(pressureAngleDeg));
        }

        double alpha = pressureAngleDeg * Math.PI / 180.0;
        double invAlpha = Math.Tan(alpha) - alpha;
        double dp = moduleMm * toothCount;
        double rp = dp / 2.0;
        double ra = rp + moduleMm;
        double rb = rp * Math.Cos(alpha);
        double rf = Math.Max(0.05 * moduleMm, rp - 1.25 * moduleMm);

        double halfToothPitchAngle = Math.PI / (2.0 * toothCount);
        double halfToothBaseAngle = halfToothPitchAngle + invAlpha;

        double tMax = Math.Sqrt(Math.Max(0.0, Math.Pow(ra / rb, 2.0) - 1.0));
        double tMin = rf > rb ? Math.Sqrt(Math.Max(0.0, Math.Pow(rf / rb, 2.0) - 1.0)) : 0.0;

        double rot0 = rotationDeg * Math.PI / 180.0;
        double pitchStep = 2.0 * Math.PI / toothCount;
        var pts = new List<(double X, double Y)>(toothCount * (2 * involuteSamples + 4));

        for (int k = 0; k < toothCount; k++)
        {
            double toothCenter = rot0 + k * pitchStep;
            double rootStartAng = toothCenter - halfToothBaseAngle;
            if (rf < rb)
            {
                pts.Add((centerX + rf * Math.Cos(rootStartAng), centerY + rf * Math.Sin(rootStartAng)));
            }

            for (int i = 0; i <= involuteSamples; i++)
            {
                double t = tMin + (tMax - tMin) * (i / (double)involuteSamples);
                double r = rb * Math.Sqrt(1.0 + t * t);
                double invPhi = t - Math.Atan(t);
                double ang = toothCenter - (halfToothBaseAngle - invPhi);
                pts.Add((centerX + r * Math.Cos(ang), centerY + r * Math.Sin(ang)));
            }

            for (int i = involuteSamples; i >= 0; i--)
            {
                double t = tMin + (tMax - tMin) * (i / (double)involuteSamples);
                double r = rb * Math.Sqrt(1.0 + t * t);
                double invPhi = t - Math.Atan(t);
                double ang = toothCenter + (halfToothBaseAngle - invPhi);
                pts.Add((centerX + r * Math.Cos(ang), centerY + r * Math.Sin(ang)));
            }

            double rootEndAng = toothCenter + halfToothBaseAngle;
            if (rf < rb)
            {
                pts.Add((centerX + rf * Math.Cos(rootEndAng), centerY + rf * Math.Sin(rootEndAng)));
            }
        }

        return pts;
    }

    public static double ComputePolygonArea(IReadOnlyList<(double X, double Y)> pts)
    {
        double area2 = 0.0;
        for (int i = 0; i < pts.Count; i++)
        {
            var (x1, y1) = pts[i];
            var (x2, y2) = pts[(i + 1) % pts.Count];
            area2 += (x1 * y2) - (x2 * y1);
        }
        return Math.Abs(area2) * 0.5;
    }
}
