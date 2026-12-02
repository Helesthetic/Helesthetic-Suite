using System.Numerics;

namespace HelestheticStudio;

public static class SplineMath
{
    public const int CurveLutSamples = 65;

    /// <summary>
    /// Evaluates a Fritsch-Carlson Monotone Cubic Hermite Spline (PCHIP) on arbitrary
    /// sorted control points (x in [0..1], y in [0..1]) with zero overshoot.
    /// </summary>
    public static void BakeChannel(IReadOnlyList<Vector2> rawPoints, Span<float> dest65)
    {
        if (rawPoints.Count < 2)
        {
            for (int i = 0; i < CurveLutSamples; i++)
                dest65[i] = i / 64f;
            return;
        }

        // Copy, sort by X ascending, and deduplicate overlapping X coordinates
        var sorted = new List<Vector2>(rawPoints);
        sorted.Sort((a, b) => a.X.CompareTo(b.X));

        var dedup = new List<Vector2>(sorted.Count);
        foreach (var pt in sorted)
        {
            Vector2 clamped = new(Math.Clamp(pt.X, 0f, 1f), Math.Clamp(pt.Y, 0f, 1f));
            if (dedup.Count == 0 || clamped.X - dedup[^1].X > 1e-3f)
                dedup.Add(clamped);
            else
                dedup[^1] = clamped; // Keep latest Y if duplicate X exists
        }

        if (dedup.Count < 2)
        {
            for (int i = 0; i < CurveLutSamples; i++)
                dest65[i] = i / 64f;
            return;
        }

        int n = dedup.Count;
        Span<float> xs = stackalloc float[n];
        Span<float> ys = stackalloc float[n];

        for (int i = 0; i < n; i++)
        {
            xs[i] = dedup[i].X;
            ys[i] = dedup[i].Y;
        }

        Span<float> h = stackalloc float[n - 1];
        Span<float> d = stackalloc float[n - 1];
        for (int i = 0; i < n - 1; i++)
        {
            h[i] = Math.Max(xs[i + 1] - xs[i], 1e-5f);
            d[i] = (ys[i + 1] - ys[i]) / h[i];
        }

        // Fritsch-Carlson weighted harmonic mean tangents
        Span<float> m = stackalloc float[n];
        m[0] = d[0];
        m[n - 1] = d[n - 2];

        for (int i = 1; i < n - 1; i++)
        {
            if (d[i - 1] * d[i] <= 0f)
            {
                m[i] = 0f;
            }
            else
            {
                float w1 = 2f * h[i] + h[i - 1];
                float w2 = h[i] + 2f * h[i - 1];
                m[i] = (w1 + w2) / (w1 / d[i - 1] + w2 / d[i]);
            }
        }

        // Clamp endpoint tangents to avoid edge overshoot
        if (n >= 3)
        {
            m[0] = ClampEndpointSlope(d[0], d[1], h[0], h[1]);
            m[n - 1] = ClampEndpointSlope(d[n - 2], d[n - 3], h[n - 2], h[n - 3]);
        }

        for (int s = 0; s < CurveLutSamples; s++)
        {
            float x = s / 64f;
            if (x <= xs[0])
            {
                dest65[s] = ys[0];
                continue;
            }
            if (x >= xs[n - 1])
            {
                dest65[s] = ys[n - 1];
                continue;
            }

            int seg = 0;
            while (seg < n - 2 && x > xs[seg + 1])
                seg++;

            float dx = h[seg];
            float t = Math.Clamp((x - xs[seg]) / dx, 0f, 1f);
            float t2 = t * t;
            float t3 = t2 * t;

            float h00 =  2f * t3 - 3f * t2 + 1f;
            float h10 =       t3 - 2f * t2 + t;
            float h01 = -2f * t3 + 3f * t2;
            float h11 =       t3 -      t2;

            float val = h00 * ys[seg] + h10 * dx * m[seg] + h01 * ys[seg + 1] + h11 * dx * m[seg + 1];
            dest65[s] = Math.Clamp(val, 0f, 1f);
        }
    }

    private static float ClampEndpointSlope(float d0, float d1, float h0, float h1)
    {
        float slope = ((2f * h0 + h1) * d0 - h0 * d1) / Math.Max(h0 + h1, 1e-5f);
        if (Math.Sign(slope) != Math.Sign(d0))
            return 0f;
        if (Math.Sign(d0) != Math.Sign(d1) && Math.Abs(slope) > 3f * Math.Abs(d0))
            return 3f * d0;
        return slope;
    }

    public static List<Vector2> CreateIdentityPoints() =>
    [
        new(0.00f, 0.00f),
        new(1.00f, 1.00f),
    ];

    public static List<Vector2> CreateParametricMaster(float contrast, float gamma, float blackFade, float whiteRoll)
    {
        float cOff = contrast * 0.16f;
        float gOff = gamma * 0.22f;
        float y0 = Math.Clamp(0.00f + blackFade * 0.40f, 0f, 1f);
        float y1 = Math.Clamp(0.25f - cOff + gOff * 0.55f + blackFade * 0.12f, 0f, 1f);
        float y2 = Math.Clamp(0.50f + gOff, 0f, 1f);
        float y3 = Math.Clamp(0.75f + cOff + gOff * 0.55f + whiteRoll * 0.12f, 0f, 1f);
        float y4 = Math.Clamp(1.00f + whiteRoll * 0.40f, 0f, 1f);
        return
        [
            new(0.00f, y0),
            new(0.25f, y1),
            new(0.50f, y2),
            new(0.75f, y3),
            new(1.00f, y4),
        ];
    }

    public static List<Vector2> CreateParametricRgb(float shadows, float midtones, float highlights, float blackTint = 0f, float whiteTint = 0f)
    {
        const float scale = 0.20f;
        float bT = blackTint * 0.40f;
        float wT = whiteTint * 0.40f;
        return
        [
            new(0.00f, Math.Clamp(0.00f + bT, 0f, 1f)),
            new(0.25f, Math.Clamp(0.25f + shadows * scale + midtones * 0.05f + bT * 0.25f, 0f, 1f)),
            new(0.50f, Math.Clamp(0.50f + midtones * scale, 0f, 1f)),
            new(0.75f, Math.Clamp(0.75f + highlights * scale + midtones * 0.05f + wT * 0.25f, 0f, 1f)),
            new(1.00f, Math.Clamp(1.00f + wT, 0f, 1f)),
        ];
    }
}
