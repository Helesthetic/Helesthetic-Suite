namespace HelestheticStudio.Optics;

/// <summary>
/// Pure-math physical thin-lens aperture sampler for GPose Stacked Optical DoF.
/// Maps Vogel Sunflower (golden angle) / R2 Kronecker samples onto polygonal curved
/// aperture blades with optional soap-bubble edge brightness and anamorphic squeeze.
/// </summary>
public sealed class ApertureSampler
{
    private const double GoldenTurn = 0.38196601125010515; // 2 - phi (golden angle in turns)
    private const int NumAngleBins = 1024;
    private const int NumRadiusBins = 512;

    private readonly double[] _angCdf = new double[NumAngleBins + 1];
    private readonly double[] _radCdf = new double[NumRadiusBins + 1];

    public int Blades { get; }
    public double RotationDeg { get; }
    public double Curvature { get; }
    public double EdgeBright { get; }
    public double Anamorphic { get; }

    public ApertureSampler(int blades, double rotationDeg, double curvature, double edgeBright, double anamorphic)
    {
        Blades = blades is >= 3 and <= 16 ? blades : 0;
        RotationDeg = double.IsFinite(rotationDeg) ? rotationDeg : 0.0;
        Curvature = double.IsFinite(curvature) ? Math.Clamp(curvature, 0.0, 1.0) : 0.35;
        EdgeBright = double.IsFinite(edgeBright) ? Math.Clamp(edgeBright, 0.0, 1.0) : 0.0;
        Anamorphic = double.IsFinite(anamorphic) ? Math.Clamp(anamorphic, 1.0, 3.0) : 1.0;

        _angCdf[0] = 0.0;
        for (int k = 0; k < NumAngleBins; k++)
        {
            double phi = (k + 0.5) / NumAngleBins * (2.0 * Math.PI);
            double r = BladeRadius(phi);
            _angCdf[k + 1] = _angCdf[k] + r * r;
        }
        double angNorm = Math.Max(_angCdf[NumAngleBins], 1e-9);
        for (int k = 0; k <= NumAngleBins; k++)
            _angCdf[k] /= angNorm;

        _radCdf[0] = 0.0;
        for (int k = 0; k < NumRadiusBins; k++)
        {
            double q = (k + 0.5) / NumRadiusBins;
            _radCdf[k + 1] = _radCdf[k] + Math.Max(RimWeight(q), 1e-6) * q;
        }
        double radNorm = Math.Max(_radCdf[NumRadiusBins], 1e-9);
        for (int k = 0; k <= NumRadiusBins; k++)
            _radCdf[k] /= radNorm;
    }

    private double BladeRadius(double phi)
    {
        if (Blades < 3) return 1.0;
        double seg = 2.0 * Math.PI / Blades;
        double t = phi - RotationDeg * (Math.PI / 180.0);
        double a = t - seg * Math.Floor(t / seg) - 0.5 * seg;
        double straight = Math.Cos(0.5 * seg) / Math.Max(Math.Cos(a), 1e-4);
        return straight + (1.0 - straight) * Curvature;
    }

    private double RimWeight(double q)
    {
        if (EdgeBright <= 0.001) return 1.0;
        double q2 = q * q;
        double q6 = q2 * q2 * q2;
        return 1.0 + (0.35 + 2.4 * q6 - 1.0) * EdgeBright;
    }

    private static double InvertCdf(double[] cdf, double u)
    {
        int n = cdf.Length - 1;
        int lo = 0, hi = n;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) >> 1;
            if (cdf[mid] <= u) lo = mid; else hi = mid;
        }
        double span = cdf[hi] - cdf[lo];
        double frac = span > 0.0 ? Math.Clamp((u - cdf[lo]) / span, 0.0, 1.0) : 0.5;
        return (lo + frac) / n;
    }

    private static double Frac(double x) => x - Math.Floor(x);

    /// <summary>
    /// Computes the i-th Vogel Sunflower point inside the unit aperture shape.
    /// Any contiguous run of <paramref name="totalFrames"/> frames covers the entire aperture evenly.
    /// </summary>
    public void SamplePoint(long index, int totalFrames, out double x, out double y)
    {
        int n = Math.Max(totalFrames, 1);
        long k = ((index % n) + n) % n;
        double u = (k + 0.5) / n;
        double v = Frac(0.5 + GoldenTurn * k);

        double phi = InvertCdf(_angCdf, v) * (2.0 * Math.PI);
        double q = InvertCdf(_radCdf, u);
        double r = q * BladeRadius(phi);

        x = r * Math.Cos(phi);
        y = r * Math.Sin(phi);
    }

    /// <summary>
    /// Physical entrance pupil radius in meters for a camera lens, scaled by BlurScale (neutral at 0.50).
    /// Clamped safely so extreme values cannot clip the camera into nearby geometry.
    /// </summary>
    public static double ComputeApertureRadiusMeters(float focalLengthMm, float fNumber, float blurScale)
    {
        double f = Math.Clamp(focalLengthMm, 12.0, 250.0);
        double n = Math.Clamp(fNumber, 0.85, 22.0);
        double scale = Math.Clamp(blurScale / 0.50, 0.10, 3.00);
        double radiusM = (f / (2.0 * n)) * 0.001 * scale;
        return Math.Clamp(radiusM, 0.001, 0.35);
    }

    /// <summary>
    /// Converts unit aperture point to camera-space (Right, Up) offset in meters.
    /// </summary>
    public void ComputeCameraOffset(double px, double py, double radiusMeters, out float ax, out float ay)
    {
        ax = (float)(radiusMeters * px / Math.Max(Anamorphic, 1.0));
        ay = (float)(-radiusMeters * py);
    }

    /// <summary>
    /// Validates that a 4x4 row-vector FFXIV DX11 projection matrix is a standard perspective matrix (w = -z).
    /// </summary>
    public static unsafe bool IsShiftablePerspective(float* p) =>
        float.IsFinite(p[0]) && float.IsFinite(p[5]) &&
        p[0] > 1e-4f && p[5] > 1e-4f &&
        MathF.Abs(p[11] + 1f) < 1e-3f &&
        p[3] == 0f && p[7] == 0f && p[15] == 0f;

    /// <summary>
    /// Applies the off-center frustum shear to FFXIV's row-vector projection matrix so the focal plane at
    /// distance <paramref name="focusMeters"/> stays 100% locked on screen while shifting the camera by (ax, ay).
    /// </summary>
    public static unsafe void ShiftProjection(float* p, float ax, float ay, float focusMeters)
    {
        float invS = 1f / MathF.Max(focusMeters, 0.15f);
        p[8] += ax * p[0] * p[11] * invS; // M31 += ax * M11 * M34 / S
        p[9] += ay * p[5] * p[11] * invS; // M32 += ay * M22 * M34 / S
    }
}
