using System.Numerics;

namespace HelestheticStudio;

/// <summary>
/// Data-driven camera sensor color science profile.
/// New brands or film simulations can be added here directly with zero shader or bridge edits.
/// </summary>
public sealed class CameraProfile
{
    public string Id { get; set; } = "neutral_bypass";
    public string Brand { get; set; } = "Neutral";
    public string Name { get; set; } = "Clean Linear (Bypass)";
    public string Description { get; set; } = "No sensor matrix — pure manual grading.";

    // 3x3 Linear Sensor Matrix
    public Vector3 MatrixRow0 { get; set; } = new(1f, 0f, 0f);
    public Vector3 MatrixRow1 { get; set; } = new(0f, 1f, 0f);
    public Vector3 MatrixRow2 { get; set; } = new(0f, 0f, 1f);

    // Core Sensor Color Science
    public float DefaultStrength { get; set; } = 0.90f;
    public float SkinProtect { get; set; } = 0.50f;         // 0..0.5 protects skin from density, >0.5 adds subtle peach warmth
    public float ColorDensity { get; set; } = 0.00f;        // Helmholtz-Kohlrausch subtractive depth (skies & foliage)
    public float CamSatScale { get; set; } = 1.00f;

    // Sensor Tone / Knee / Shadow Toe
    public float KneeStart { get; set; } = 0.65f;
    public float RollOffStrength { get; set; } = 0.00f;
    public float HighlightDesat { get; set; } = 0.00f;
    public float ShadowToe { get; set; } = 0.00f;

    // Shadow / Highlight Split Tint
    public Vector3 ShadowTint { get; set; } = Vector3.Zero;
    public Vector3 HighlightTint { get; set; } = Vector3.Zero;

    // Monochrome B&W Channel Mixer
    public float BWStrength { get; set; } = 0.00f;
    public Vector3 BWMix { get; set; } = new(0.25f, 0.62f, 0.13f);

    // Optical Lens Defaults (Linear Space)
    public float MicroContrast { get; set; } = 0.00f;
    public float VignetteStrength { get; set; } = 0.00f;
    public float VignetteRadius { get; set; } = 0.85f;
    public float HalationStrength { get; set; } = 0.00f;
    public float HalationThreshold { get; set; } = 0.75f;
    public float HalationRadius { get; set; } = 1.00f;
    public Vector3 HalationTint { get; set; } = new(1.00f, 0.36f, 0.11f);

    // 6-Band Per-Hue Sensor DNA: (HueShift, SatScale, Density/Luma)
    // 0=Red/Skin, 1=Yellow, 2=Green/Foliage, 3=Cyan, 4=Blue/Sky, 5=Magenta
    public Vector3[] CalibBands { get; set; } = new Vector3[6];

    public CameraProfile Clone()
    {
        var copy = (CameraProfile)MemberwiseClone();
        copy.CalibBands = new Vector3[6];
        for (int i = 0; i < 6 && i < CalibBands.Length; i++)
            copy.CalibBands[i] = CalibBands[i];
        return copy;
    }
}

public sealed class CameraCatalog
{
    public List<CameraProfile> Profiles { get; } = [];
    public List<string> Brands { get; } = [];

    public CameraCatalog()
    {
        AddBuiltInProfiles();
        RebuildBrands();
    }

    public CameraProfile GetById(string id)
    {
        foreach (var p in Profiles)
        {
            if (string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase))
                return p;
        }
        return Profiles[0];
    }

    private void RebuildBrands()
    {
        Brands.Clear();
        foreach (var p in Profiles)
        {
            if (!Brands.Contains(p.Brand))
                Brands.Add(p.Brand);
        }
    }

    private void AddBuiltInProfiles()
    {
        // ====================================================================
        //  NEUTRAL
        // ====================================================================
        Profiles.Add(new CameraProfile
        {
            Id = "neutral_bypass",
            Brand = "Neutral",
            Name = "None (Pure Manual Grading)",
            Description = "Bypasses camera sensor emulation for clean linear manual grading.",
            DefaultStrength = 0.0f,
            SkinProtect = 0.50f,
        });

        // ====================================================================
        //  HASSELBLAD (Exact HNCS Pro-Calibrated from HasselbladLook.fx)
        // ====================================================================
        Profiles.Add(new CameraProfile
        {
            Id = "hasselblad_x2d_portrait",
            Brand = "Hasselblad",
            Name = "X2D 100C HNCS — Studio Portrait",
            Description = "True-to-life 16-bit HNCS skin tones, smooth highlight roll-off, and clean XCD 90V micro-contrast.",
            MatrixRow0 = new(1.03f, -0.02f, -0.01f),
            MatrixRow1 = new(0.01f,  0.99f,  0.00f),
            MatrixRow2 = new(0.02f, -0.04f,  1.02f),
            DefaultStrength = 0.88f,
            SkinProtect = 0.50f,
            ColorDensity = 0.28f,
            KneeStart = 0.58f,
            RollOffStrength = 0.52f,
            HighlightDesat = 0.34f,
            ShadowToe = 0.045f,
            MicroContrast = 0.24f,
            VignetteStrength = 0.12f,
            VignetteRadius = 0.88f,
        });

        Profiles.Add(new CameraProfile
        {
            Id = "hasselblad_x2d_landscape",
            Brand = "Hasselblad",
            Name = "X2D 100C HNCS — Landscape & Arch",
            Description = "Deep Nordic cerulean skies, rich 16-bit foliage density, and crisp XCD 38V across-frame micro-contrast.",
            MatrixRow0 = new(1.03f, -0.02f, -0.01f),
            MatrixRow1 = new(0.01f,  0.99f,  0.00f),
            MatrixRow2 = new(0.02f, -0.04f,  1.02f),
            DefaultStrength = 0.94f,
            SkinProtect = 0.50f,
            ColorDensity = 0.42f,
            KneeStart = 0.55f,
            RollOffStrength = 0.58f,
            HighlightDesat = 0.28f,
            ShadowToe = 0.02f,
            MicroContrast = 0.32f,
            VignetteStrength = 0.16f,
            VignetteRadius = 0.86f,
        });

        Profiles.Add(new CameraProfile
        {
            Id = "hasselblad_x2d_golden",
            Brand = "Hasselblad",
            Name = "X2D 100C — Golden Hour Editorial",
            Description = "Warm medium-format sunlight roll-off with lush greens and luminous editorial skin.",
            MatrixRow0 = new(1.04f, -0.02f, -0.02f),
            MatrixRow1 = new(0.02f,  0.98f,  0.00f),
            MatrixRow2 = new(0.01f, -0.03f,  1.02f),
            DefaultStrength = 0.90f,
            SkinProtect = 0.58f,
            ColorDensity = 0.32f,
            KneeStart = 0.56f,
            RollOffStrength = 0.55f,
            HighlightDesat = 0.30f,
            ShadowToe = 0.03f,
            HighlightTint = new(0.025f, 0.012f, -0.015f),
            MicroContrast = 0.22f,
            VignetteStrength = 0.14f,
            VignetteRadius = 0.88f,
        });

        // ====================================================================
        //  LEICA (Exact Maestro III/IV Calibration from Leica_Color_Profile.fx)
        // ====================================================================
        Profiles.Add(new CameraProfile
        {
            Id = "leica_m11_standard",
            Brand = "Leica",
            Name = "M11 Standard (M-Color Natural)",
            Description = "Balanced Maestro IV color science with signature Leica reds and subtle 3D pop.",
            MatrixRow0 = new(1.04f, -0.02f, -0.02f),
            MatrixRow1 = new(-0.01f, 1.02f, -0.01f),
            MatrixRow2 = new(-0.02f, 0.01f,  1.01f),
            DefaultStrength = 0.90f,
            SkinProtect = 0.45f,
            CamSatScale = 1.03f,
            KneeStart = 0.62f,
            RollOffStrength = 0.35f,
            HighlightDesat = 0.15f,
            ShadowTint = new(-0.005f, 0.000f, 0.008f),
            HighlightTint = new(0.010f, 0.005f, -0.005f),
            MicroContrast = 0.22f,
            VignetteStrength = 0.20f,
            VignetteRadius = 0.85f,
            CalibBands = [new(0f, 0.08f, 0f), Vector3.Zero, new(0f, -0.06f, -0.04f), Vector3.Zero, Vector3.Zero, Vector3.Zero],
        });

        Profiles.Add(new CameraProfile
        {
            Id = "leica_noctilux_classic",
            Brand = "Leica",
            Name = "Noctilux 50 — Classic Analog Film",
            Description = "Deep Leica reds, cool subtle shadows, warm golden highlights, and dreamy optical glow.",
            MatrixRow0 = new(1.08f, -0.04f, -0.04f),
            MatrixRow1 = new(0.01f,  0.99f,  0.00f),
            MatrixRow2 = new(-0.04f, 0.03f,  1.01f),
            DefaultStrength = 0.92f,
            SkinProtect = 0.50f,
            CamSatScale = 0.96f,
            KneeStart = 0.58f,
            RollOffStrength = 0.45f,
            HighlightDesat = 0.22f,
            ShadowTint = new(-0.015f, 0.008f, 0.022f),
            HighlightTint = new(0.035f, 0.018f, -0.020f),
            MicroContrast = 0.30f,
            VignetteStrength = 0.28f,
            VignetteRadius = 0.82f,
            HalationStrength = 0.18f,
            HalationThreshold = 0.72f,
            HalationRadius = 1.15f,
            HalationTint = new(1.00f, 0.82f, 0.62f),
        });

        Profiles.Add(new CameraProfile
        {
            Id = "leica_sl3_contemporary",
            Brand = "Leica",
            Name = "SL3 — Contemporary Editorial",
            Description = "Restrained modern editorial palette with matte blacks and crisp micro-contrast.",
            MatrixRow0 = new(1.03f, -0.01f, -0.02f),
            MatrixRow1 = new(-0.02f, 0.98f,  0.04f),
            MatrixRow2 = new(-0.01f, 0.02f,  0.99f),
            DefaultStrength = 0.90f,
            CamSatScale = 0.92f,
            KneeStart = 0.60f,
            RollOffStrength = 0.40f,
            HighlightDesat = 0.18f,
            ShadowToe = 0.04f,
            ShadowTint = new(-0.010f, 0.004f, 0.015f),
            HighlightTint = new(0.012f, 0.010f, 0.005f),
            MicroContrast = 0.28f,
            VignetteStrength = 0.18f,
            VignetteRadius = 0.86f,
        });

        Profiles.Add(new CameraProfile
        {
            Id = "leica_q3_vivid",
            Brand = "Leica",
            Name = "Q3 — Vivid Reportage",
            Description = "Punchy street & travel photography look with vibrant Leica primaries and Summilux pop.",
            MatrixRow0 = new(1.10f, -0.05f, -0.05f),
            MatrixRow1 = new(-0.03f, 1.06f, -0.03f),
            MatrixRow2 = new(-0.04f,-0.02f,  1.06f),
            DefaultStrength = 0.88f,
            CamSatScale = 1.14f,
            KneeStart = 0.64f,
            RollOffStrength = 0.35f,
            HighlightDesat = 0.12f,
            ShadowTint = new(0.000f, 0.000f, 0.010f),
            HighlightTint = new(0.015f, 0.008f, -0.008f),
            MicroContrast = 0.30f,
            VignetteStrength = 0.24f,
            VignetteRadius = 0.84f,
        });

        Profiles.Add(new CameraProfile
        {
            Id = "leica_eternal_soft",
            Brand = "Leica",
            Name = "Eternal — Soft Cinematic",
            Description = "Gentle low-contrast filmic look with lifted shadows and silky highlight roll-off.",
            MatrixRow0 = new(1.02f,  0.01f, -0.03f),
            MatrixRow1 = new(0.01f,  0.98f,  0.01f),
            MatrixRow2 = new(-0.02f, 0.03f,  0.99f),
            DefaultStrength = 0.90f,
            CamSatScale = 0.86f,
            KneeStart = 0.52f,
            RollOffStrength = 0.55f,
            HighlightDesat = 0.28f,
            ShadowToe = 0.09f,
            ShadowTint = new(0.010f, 0.012f, 0.018f),
            HighlightTint = new(0.025f, 0.015f, -0.010f),
            MicroContrast = 0.15f,
            VignetteStrength = 0.20f,
            VignetteRadius = 0.86f,
        });

        Profiles.Add(new CameraProfile
        {
            Id = "leica_brass_vintage",
            Brand = "Leica",
            Name = "Brass — Warm Vintage",
            Description = "Nostalgic warm golden-amber highlights, muted saturation, and classic rangefinder vignette.",
            MatrixRow0 = new(1.12f, -0.04f, -0.08f),
            MatrixRow1 = new(0.04f,  0.96f,  0.00f),
            MatrixRow2 = new(-0.06f, 0.02f,  1.04f),
            DefaultStrength = 0.92f,
            CamSatScale = 0.74f,
            KneeStart = 0.58f,
            RollOffStrength = 0.45f,
            HighlightDesat = 0.22f,
            ShadowToe = 0.03f,
            ShadowTint = new(0.012f, 0.004f, -0.010f),
            HighlightTint = new(0.050f, 0.030f, -0.035f),
            MicroContrast = 0.34f,
            VignetteStrength = 0.36f,
            VignetteRadius = 0.80f,
        });

        Profiles.Add(new CameraProfile
        {
            Id = "leica_m11_monochrom",
            Brand = "Leica",
            Name = "M11 Monochrom — Fine Art B&W",
            Description = "Dedicated monochrome silver-gelatin channel response with crisp sculptural micro-contrast.",
            MatrixRow0 = new(1.00f, 0.00f, 0.00f),
            MatrixRow1 = new(0.00f, 1.00f, 0.00f),
            MatrixRow2 = new(0.00f, 0.00f, 1.00f),
            DefaultStrength = 1.00f,
            BWStrength = 1.00f,
            BWMix = new(0.32f, 0.56f, 0.12f), // Slightly red-weighted for glowing skin & dark skies
            KneeStart = 0.60f,
            RollOffStrength = 0.42f,
            MicroContrast = 0.38f,
            VignetteStrength = 0.30f,
            VignetteRadius = 0.82f,
        });

        // ====================================================================
        //  SONY (Exact BIONZ XR / VENICE 2 Calibration from SonyAlpha.fx)
        // ====================================================================
        Profiles.Add(new CameraProfile
        {
            Id = "sony_pp11_scinetone",
            Brand = "Sony",
            Name = "PP11: S-Cinetone (A7IV / FX3)",
            Description = "Calibrated Sony S-Cinetone — creamy peach skin, clean azure sky, and cinema highlight knee.",
            MatrixRow0 = new(0.96f,  0.05f, -0.01f),
            MatrixRow1 = new(0.01f,  0.98f,  0.01f),
            MatrixRow2 = new(-0.01f, 0.03f,  0.98f),
            DefaultStrength = 0.90f,
            SkinProtect = 0.78f, // Subtle Sony peach skin refinement
            KneeStart = 0.62f,
            RollOffStrength = 0.44f,
            HighlightDesat = 0.22f,
            MicroContrast = 0.18f,
            HalationStrength = 0.12f,
            HalationThreshold = 0.78f,
            HalationRadius = 1.00f,
            HalationTint = new(1.00f, 0.36f, 0.11f),
        });

        Profiles.Add(new CameraProfile
        {
            Id = "sony_pp4_classic",
            Brand = "Sony",
            Name = "PP4: Classic Alpha (BIONZ X)",
            Description = "Crisp Sony A7III / 50mm GM commercial-editorial digital punch.",
            MatrixRow0 = new(0.93f,  0.09f, -0.02f),
            MatrixRow1 = new(0.05f,  0.95f,  0.00f),
            MatrixRow2 = new(-0.03f, 0.06f,  0.97f),
            DefaultStrength = 0.88f,
            SkinProtect = 0.68f,
            KneeStart = 0.66f,
            RollOffStrength = 0.35f,
            HighlightDesat = 0.15f,
            MicroContrast = 0.24f,
        });

        Profiles.Add(new CameraProfile
        {
            Id = "sony_pp8_slog3",
            Brand = "Sony",
            Name = "FX3 PP8: S-Log3 Cinema Rec.709",
            Description = "Wide-latitude cinema highlight protection and clean neutral shadows ready for grading.",
            MatrixRow0 = new(0.97f,  0.04f, -0.01f),
            MatrixRow1 = new(0.01f,  0.96f,  0.03f),
            MatrixRow2 = new(-0.01f, 0.05f,  0.96f),
            DefaultStrength = 0.90f,
            SkinProtect = 0.62f,
            KneeStart = 0.52f,
            RollOffStrength = 0.62f,
            HighlightDesat = 0.30f,
            ShadowToe = 0.04f,
            MicroContrast = 0.14f,
            HalationStrength = 0.16f,
            HalationThreshold = 0.75f,
            HalationRadius = 1.10f,
            HalationTint = new(1.00f, 0.36f, 0.11f),
        });

        Profiles.Add(new CameraProfile
        {
            Id = "sony_creative_fl",
            Brand = "Sony",
            Name = "Creative Look: FL (Moody Film)",
            Description = "Sony's beloved moody film emulation with emerald-teal depth and crisp matte contrast.",
            MatrixRow0 = new(0.96f,  0.08f, -0.04f),
            MatrixRow1 = new(0.01f,  0.89f,  0.10f),
            MatrixRow2 = new(-0.03f, 0.12f,  0.91f),
            DefaultStrength = 0.92f,
            SkinProtect = 0.65f,
            ColorDensity = 0.20f,
            CamSatScale = 0.92f,
            KneeStart = 0.58f,
            RollOffStrength = 0.48f,
            HighlightDesat = 0.24f,
            ShadowToe = 0.05f,
            MicroContrast = 0.20f,
            VignetteStrength = 0.16f,
            VignetteRadius = 0.86f,
        });

        Profiles.Add(new CameraProfile
        {
            Id = "sony_venice2_cinealta",
            Brand = "Sony",
            Name = "CineAlta VENICE 2 (Anamorphic)",
            Description = "Flagship cinema sensor with rich filmic reds, subtle emerald-teal shadows, and optical halation.",
            MatrixRow0 = new(0.98f,  0.05f, -0.03f),
            MatrixRow1 = new(0.01f,  0.93f,  0.06f),
            MatrixRow2 = new(-0.02f, 0.08f,  0.94f),
            DefaultStrength = 0.94f,
            SkinProtect = 0.74f,
            ColorDensity = 0.18f,
            KneeStart = 0.50f,
            RollOffStrength = 0.64f,
            HighlightDesat = 0.32f,
            ShadowToe = 0.03f,
            ShadowTint = new(-0.008f, 0.005f, 0.010f),
            MicroContrast = 0.18f,
            VignetteStrength = 0.18f,
            VignetteRadius = 0.84f,
            HalationStrength = 0.24f,
            HalationThreshold = 0.72f,
            HalationRadius = 1.25f,
            HalationTint = new(1.00f, 0.36f, 0.11f),
        });

        Profiles.Add(new CameraProfile
        {
            Id = "sony_neutral_commercial",
            Brand = "Sony",
            Name = "FX6 — Neutral Commercial Studio",
            Description = "Ultra-clean, color-accurate commercial look with subtle G-Master clarity.",
            MatrixRow0 = new(0.99f,  0.02f, -0.01f),
            MatrixRow1 = new(0.00f,  0.98f,  0.02f),
            MatrixRow2 = new(-0.01f, 0.02f,  0.99f),
            DefaultStrength = 0.85f,
            SkinProtect = 0.60f,
            KneeStart = 0.66f,
            RollOffStrength = 0.32f,
            HighlightDesat = 0.12f,
            MicroContrast = 0.22f,
        });

        // ====================================================================
        //  FUJIFILM (X-Trans / GFX Film Simulations)
        // ====================================================================
        Profiles.Add(new CameraProfile
        {
            Id = "fujifilm_provia",
            Brand = "Fujifilm",
            Name = "Provia / Standard (X-Trans Natural)",
            Description = "Balanced everyday Fujifilm color reproduction with pleasant greens and crisp midtones.",
            MatrixRow0 = new(1.02f, -0.01f, -0.01f),
            MatrixRow1 = new(-0.01f, 1.02f, -0.01f),
            MatrixRow2 = new(-0.01f, 0.01f,  1.00f),
            DefaultStrength = 0.88f,
            SkinProtect = 0.55f,
            ColorDensity = 0.14f,
            CamSatScale = 1.03f,
            KneeStart = 0.64f,
            RollOffStrength = 0.36f,
            HighlightDesat = 0.16f,
            MicroContrast = 0.20f,
        });

        Profiles.Add(new CameraProfile
        {
            Id = "fujifilm_velvia",
            Brand = "Fujifilm",
            Name = "Velvia / Vivid (Slide Landscape)",
            Description = "Iconic slide-film richness with deep cerulean skies, lush emerald foliage, and protected skin.",
            MatrixRow0 = new(1.10f, -0.05f, -0.05f),
            MatrixRow1 = new(-0.04f, 1.08f, -0.04f),
            MatrixRow2 = new(-0.04f,-0.02f,  1.06f),
            DefaultStrength = 0.90f,
            SkinProtect = 0.50f,
            ColorDensity = 0.38f,
            CamSatScale = 1.15f,
            KneeStart = 0.62f,
            RollOffStrength = 0.40f,
            HighlightDesat = 0.14f,
            MicroContrast = 0.28f,
            VignetteStrength = 0.18f,
            VignetteRadius = 0.85f,
            CalibBands =
            [
                new(0.00f,  0.08f,  0.00f), // Red
                new(0.00f,  0.06f,  0.00f), // Yellow
                new(0.04f,  0.12f, -0.08f), // Green (lush emerald)
                new(0.00f,  0.06f, -0.04f), // Cyan
                new(-0.04f, 0.10f, -0.10f), // Blue (deep cobalt)
                new(0.00f,  0.08f,  0.00f), // Magenta
            ],
        });

        Profiles.Add(new CameraProfile
        {
            Id = "fujifilm_classic_chrome",
            Brand = "Fujifilm",
            Name = "Classic Chrome (Documentary Editorial)",
            Description = "Restrained editorial palette: muted cyan-tinted skies, earthy foliage, cool shadows, and Color Chrome depth.",
            MatrixRow0 = new(0.99f,  0.03f, -0.02f),
            MatrixRow1 = new(0.01f,  0.96f,  0.03f),
            MatrixRow2 = new(-0.02f, 0.06f,  0.96f),
            DefaultStrength = 0.92f,
            SkinProtect = 0.55f,
            ColorDensity = 0.30f,
            CamSatScale = 0.86f,
            KneeStart = 0.56f,
            RollOffStrength = 0.48f,
            HighlightDesat = 0.26f,
            ShadowToe = 0.025f,
            ShadowTint = new(-0.010f, 0.002f, 0.014f),
            HighlightTint = new(0.018f, 0.012f, -0.008f),
            MicroContrast = 0.24f,
            VignetteStrength = 0.16f,
            VignetteRadius = 0.86f,
            CalibBands =
            [
                new( 0.06f, -0.08f,  0.00f), // Red (warm muted)
                new(-0.04f, -0.10f,  0.00f), // Yellow
                new(-0.10f, -0.22f, -0.06f), // Green (earthy muted)
                new(-0.06f, -0.14f, -0.06f), // Cyan
                new(-0.16f, -0.18f, -0.12f), // Blue (Classic Chrome cyan-slate sky)
                new( 0.00f, -0.12f,  0.00f), // Magenta
            ],
        });

        Profiles.Add(new CameraProfile
        {
            Id = "fujifilm_classic_neg",
            Brand = "Fujifilm",
            Name = "Classic Negative (Nostalgic Analog)",
            Description = "Fujifilm Superia-inspired film look: warm amber skin & highlights, emerald-teal shadows, and deep moody greens.",
            MatrixRow0 = new(1.05f,  0.02f, -0.07f),
            MatrixRow1 = new(-0.02f, 0.95f,  0.07f),
            MatrixRow2 = new(-0.04f, 0.09f,  0.95f),
            DefaultStrength = 0.92f,
            SkinProtect = 0.62f,
            ColorDensity = 0.26f,
            CamSatScale = 0.94f,
            KneeStart = 0.56f,
            RollOffStrength = 0.46f,
            HighlightDesat = 0.22f,
            ShadowToe = 0.02f,
            ShadowTint = new(-0.018f, 0.012f, 0.014f),
            HighlightTint = new(0.028f, 0.016f, -0.018f),
            MicroContrast = 0.24f,
            VignetteStrength = 0.20f,
            VignetteRadius = 0.84f,
            HalationStrength = 0.10f,
            HalationThreshold = 0.78f,
            HalationRadius = 1.00f,
            HalationTint = new(1.00f, 0.45f, 0.18f),
            CalibBands =
            [
                new( 0.05f,  0.10f, -0.05f), // Red (warm punchy)
                new(-0.06f,  0.04f,  0.00f), // Yellow
                new( 0.10f, -0.14f, -0.12f), // Green (deep moody)
                new( 0.04f, -0.08f, -0.04f), // Cyan
                new(-0.08f, -0.06f, -0.06f), // Blue
                new( 0.00f, -0.06f,  0.00f), // Magenta
            ],
        });

        Profiles.Add(new CameraProfile
        {
            Id = "fujifilm_eterna",
            Brand = "Fujifilm",
            Name = "Eterna / Cinema (Soft Filmic)",
            Description = "Motion-picture film emulation with low contrast, lifted cinema shadows, and ultra-smooth highlight roll-off.",
            MatrixRow0 = new(0.98f,  0.03f, -0.01f),
            MatrixRow1 = new(0.01f,  0.96f,  0.03f),
            MatrixRow2 = new(-0.01f, 0.05f,  0.96f),
            DefaultStrength = 0.90f,
            SkinProtect = 0.60f,
            CamSatScale = 0.82f,
            KneeStart = 0.48f,
            RollOffStrength = 0.62f,
            HighlightDesat = 0.32f,
            ShadowToe = 0.075f,
            ShadowTint = new(-0.008f, 0.006f, 0.012f),
            HighlightTint = new(0.012f, 0.008f, -0.006f),
            MicroContrast = 0.12f,
            HalationStrength = 0.14f,
            HalationThreshold = 0.76f,
            HalationRadius = 1.15f,
            HalationTint = new(1.00f, 0.42f, 0.16f),
        });

        Profiles.Add(new CameraProfile
        {
            Id = "fujifilm_acros",
            Brand = "Fujifilm",
            Name = "Acros (Fine Art Monochrome)",
            Description = "Silky Fujifilm Acros B&W with luminous skin midtones, smooth highlight transitions, and crisp micro-texture.",
            MatrixRow0 = new(1.00f, 0.00f, 0.00f),
            MatrixRow1 = new(0.00f, 1.00f, 0.00f),
            MatrixRow2 = new(0.00f, 0.00f, 1.00f),
            DefaultStrength = 1.00f,
            BWStrength = 1.00f,
            BWMix = new(0.30f, 0.58f, 0.12f),
            KneeStart = 0.54f,
            RollOffStrength = 0.48f,
            ShadowToe = 0.015f,
            MicroContrast = 0.34f,
            VignetteStrength = 0.22f,
            VignetteRadius = 0.84f,
        });

        // ====================================================================
        //  CANON (EOS R5 / DIGIC X Color Science)
        // ====================================================================
        Profiles.Add(new CameraProfile
        {
            Id = "canon_eos_portrait",
            Brand = "Canon",
            Name = "EOS R5 Portrait (Warm Peach Skin)",
            Description = "Signature Canon DIGIC X portrait science: healthy warm peach skin tones and creamy highlight roll-off.",
            MatrixRow0 = new(1.03f,  0.00f, -0.03f),
            MatrixRow1 = new(0.02f,  0.98f,  0.00f),
            MatrixRow2 = new(-0.02f, 0.02f,  1.00f),
            DefaultStrength = 0.90f,
            SkinProtect = 0.85f,
            ColorDensity = 0.12f,
            CamSatScale = 1.02f,
            KneeStart = 0.58f,
            RollOffStrength = 0.46f,
            HighlightDesat = 0.24f,
            ShadowToe = 0.02f,
            MicroContrast = 0.18f,
            VignetteStrength = 0.10f,
            VignetteRadius = 0.88f,
            CalibBands =
            [
                new( 0.05f, 0.06f, 0.04f), // Red/Skin (warm healthy glow)
                new(-0.02f, 0.02f, 0.02f), // Yellow
                new( 0.00f,-0.04f, 0.00f), // Green
                new( 0.00f, 0.02f, 0.00f), // Cyan
                new(-0.02f, 0.04f, 0.00f), // Blue
                new( 0.02f, 0.02f, 0.00f), // Magenta
            ],
        });

        Profiles.Add(new CameraProfile
        {
            Id = "canon_eos_standard",
            Brand = "Canon",
            Name = "EOS R5 Standard (Natural Vivid)",
            Description = "Bright, clean, and welcoming Canon standard colors ideal for everyday gameplay and portraits.",
            MatrixRow0 = new(1.04f, -0.01f, -0.03f),
            MatrixRow1 = new(0.01f,  1.00f, -0.01f),
            MatrixRow2 = new(-0.02f, 0.01f,  1.01f),
            DefaultStrength = 0.88f,
            SkinProtect = 0.72f,
            ColorDensity = 0.15f,
            CamSatScale = 1.05f,
            KneeStart = 0.62f,
            RollOffStrength = 0.38f,
            HighlightDesat = 0.16f,
            MicroContrast = 0.22f,
        });

        Profiles.Add(new CameraProfile
        {
            Id = "canon_clog3_cinema",
            Brand = "Canon",
            Name = "Cinema EOS (C-Log3 Rec.709)",
            Description = "Modern commercial cinema profile with Canon skin warmth and wide-latitude highlight protection.",
            MatrixRow0 = new(1.01f,  0.02f, -0.03f),
            MatrixRow1 = new(0.01f,  0.97f,  0.02f),
            MatrixRow2 = new(-0.01f, 0.04f,  0.97f),
            DefaultStrength = 0.90f,
            SkinProtect = 0.75f,
            CamSatScale = 0.96f,
            KneeStart = 0.52f,
            RollOffStrength = 0.58f,
            HighlightDesat = 0.28f,
            ShadowToe = 0.04f,
            MicroContrast = 0.16f,
            HalationStrength = 0.12f,
            HalationThreshold = 0.78f,
            HalationRadius = 1.05f,
            HalationTint = new(1.00f, 0.40f, 0.14f),
        });

        // ====================================================================
        //  NIKON (Z8 / Z9 EXPEED 7 Picture Control)
        // ====================================================================
        Profiles.Add(new CameraProfile
        {
            Id = "nikon_expeed_neutral",
            Brand = "Nikon",
            Name = "Z9 EXPEED Neutral (True-to-Life)",
            Description = "Honest, color-accurate Nikon EXPEED 7 science: crisp foliage greens, pure skies, and clean whites.",
            MatrixRow0 = new(1.01f, -0.01f,  0.00f),
            MatrixRow1 = new(0.00f,  1.01f, -0.01f),
            MatrixRow2 = new(0.00f, -0.01f,  1.01f),
            DefaultStrength = 0.88f,
            SkinProtect = 0.50f,
            ColorDensity = 0.16f,
            CamSatScale = 1.00f,
            KneeStart = 0.64f,
            RollOffStrength = 0.34f,
            HighlightDesat = 0.12f,
            MicroContrast = 0.26f,
        });

        Profiles.Add(new CameraProfile
        {
            Id = "nikon_rich_tone_portrait",
            Brand = "Nikon",
            Name = "Z8 Rich Tone Portrait",
            Description = "Luminous Nikon Z8/Z9 portrait rendering that preserves fine skin highlights with natural warmth.",
            MatrixRow0 = new(1.02f,  0.00f, -0.02f),
            MatrixRow1 = new(0.01f,  1.00f, -0.01f),
            MatrixRow2 = new(-0.01f, 0.01f,  1.00f),
            DefaultStrength = 0.90f,
            SkinProtect = 0.70f,
            ColorDensity = 0.10f,
            CamSatScale = 1.02f,
            KneeStart = 0.56f,
            RollOffStrength = 0.50f,
            HighlightDesat = 0.26f,
            ShadowToe = 0.03f,
            MicroContrast = 0.18f,
            VignetteStrength = 0.10f,
            VignetteRadius = 0.88f,
        });

        Profiles.Add(new CameraProfile
        {
            Id = "nikon_vivid_landscape",
            Brand = "Nikon",
            Name = "Z9 Vivid (Crisp Landscape)",
            Description = "Punchy, ultra-clear Nikon S-Line landscape colors with deep skies and razor micro-contrast.",
            MatrixRow0 = new(1.06f, -0.03f, -0.03f),
            MatrixRow1 = new(-0.02f, 1.05f, -0.03f),
            MatrixRow2 = new(-0.03f,-0.02f,  1.05f),
            DefaultStrength = 0.90f,
            SkinProtect = 0.50f,
            ColorDensity = 0.30f,
            CamSatScale = 1.12f,
            KneeStart = 0.62f,
            RollOffStrength = 0.36f,
            HighlightDesat = 0.14f,
            MicroContrast = 0.32f,
            VignetteStrength = 0.14f,
            VignetteRadius = 0.86f,
        });

        Profiles.Add(new CameraProfile
        {
            Id = "nikon_deep_tone_mono",
            Brand = "Nikon",
            Name = "Deep Tone Monochrome (B&W)",
            Description = "Dramatic Nikon Z-series B&W with deeper velvet shadows, rich dark midtones, and crisp highlights.",
            MatrixRow0 = new(1.00f, 0.00f, 0.00f),
            MatrixRow1 = new(0.00f, 1.00f, 0.00f),
            MatrixRow2 = new(0.00f, 0.00f, 1.00f),
            DefaultStrength = 1.00f,
            BWStrength = 1.00f,
            BWMix = new(0.22f, 0.60f, 0.18f),
            KneeStart = 0.58f,
            RollOffStrength = 0.40f,
            ShadowToe = -0.025f,
            MicroContrast = 0.36f,
            VignetteStrength = 0.26f,
            VignetteRadius = 0.82f,
        });

        // ====================================================================
        //  KODAK / FILM STOCKS (Analog Portrait, Gold, Night Neon & Cinema)
        // ====================================================================
        Profiles.Add(new CameraProfile
        {
            Id = "kodak_portra_400",
            Brand = "Kodak",
            Name = "Portra 400 (Warm Pastel Portrait)",
            Description = "Legendary portrait negative film: creamy warm skin, airy pastel greens & blues, and silky film highlights.",
            MatrixRow0 = new(1.03f,  0.01f, -0.04f),
            MatrixRow1 = new(0.02f,  0.97f,  0.01f),
            MatrixRow2 = new(-0.02f, 0.04f,  0.98f),
            DefaultStrength = 0.92f,
            SkinProtect = 0.78f,
            ColorDensity = 0.10f,
            CamSatScale = 0.93f,
            KneeStart = 0.52f,
            RollOffStrength = 0.56f,
            HighlightDesat = 0.28f,
            ShadowToe = 0.045f,
            HighlightTint = new(0.026f, 0.016f, -0.014f),
            MicroContrast = 0.14f,
            VignetteStrength = 0.14f,
            VignetteRadius = 0.88f,
            HalationStrength = 0.10f,
            HalationThreshold = 0.80f,
            HalationRadius = 1.00f,
            HalationTint = new(1.00f, 0.55f, 0.28f),
            CalibBands =
            [
                new( 0.04f,  0.04f,  0.02f), // Red/Skin
                new(-0.02f,  0.04f,  0.02f), // Yellow
                new(-0.06f, -0.14f,  0.00f), // Green (pastel)
                new(-0.04f, -0.08f,  0.02f), // Cyan
                new(-0.06f, -0.06f,  0.04f), // Blue (airy)
                new( 0.00f, -0.06f,  0.00f), // Magenta
            ],
        });

        Profiles.Add(new CameraProfile
        {
            Id = "kodak_gold_200",
            Brand = "Kodak",
            Name = "Gold 200 (Warm Nostalgic Sun)",
            Description = "Sun-drenched golden consumer film with nostalgic amber highlights and warm everyday charm.",
            MatrixRow0 = new(1.06f,  0.01f, -0.07f),
            MatrixRow1 = new(0.03f,  0.96f,  0.01f),
            MatrixRow2 = new(-0.04f, 0.05f,  0.99f),
            DefaultStrength = 0.90f,
            SkinProtect = 0.65f,
            ColorDensity = 0.20f,
            CamSatScale = 1.04f,
            KneeStart = 0.56f,
            RollOffStrength = 0.46f,
            HighlightDesat = 0.20f,
            ShadowToe = 0.035f,
            HighlightTint = new(0.042f, 0.024f, -0.028f),
            MicroContrast = 0.20f,
            VignetteStrength = 0.20f,
            VignetteRadius = 0.84f,
            HalationStrength = 0.12f,
            HalationThreshold = 0.78f,
            HalationRadius = 1.05f,
            HalationTint = new(1.00f, 0.48f, 0.16f),
            CalibBands =
            [
                new( 0.04f,  0.06f,  0.00f), // Red
                new(-0.05f,  0.14f,  0.02f), // Yellow (golden)
                new(-0.06f, -0.06f, -0.04f), // Green
                new( 0.00f, -0.06f,  0.00f), // Cyan
                new(-0.04f,  0.02f, -0.04f), // Blue
                new( 0.00f, -0.04f,  0.00f), // Magenta
            ],
        });

        Profiles.Add(new CameraProfile
        {
            Id = "kodak_cinestill_800t",
            Brand = "Kodak",
            Name = "CineStill 800T (Tungsten Night & Neon)",
            Description = "Remjet-free tungsten night cinema stock: cool cyan-blue shadows and iconic crimson-orange Optical Halation on lights!",
            MatrixRow0 = new(1.01f,  0.02f, -0.03f),
            MatrixRow1 = new(-0.02f, 0.96f,  0.06f),
            MatrixRow2 = new(-0.03f, 0.05f,  0.98f),
            DefaultStrength = 0.94f,
            SkinProtect = 0.58f,
            ColorDensity = 0.22f,
            CamSatScale = 1.02f,
            KneeStart = 0.54f,
            RollOffStrength = 0.52f,
            HighlightDesat = 0.18f,
            ShadowToe = 0.02f,
            ShadowTint = new(-0.024f, 0.008f, 0.032f),
            HighlightTint = new(0.015f, 0.004f, -0.010f),
            MicroContrast = 0.22f,
            VignetteStrength = 0.24f,
            VignetteRadius = 0.82f,
            HalationStrength = 0.42f,
            HalationThreshold = 0.66f,
            HalationRadius = 1.35f,
            HalationTint = new(1.00f, 0.26f, 0.08f),
            CalibBands =
            [
                new( 0.02f,  0.12f,  0.00f), // Red (neon pop)
                new( 0.00f, -0.04f,  0.00f), // Yellow
                new( 0.06f, -0.06f, -0.04f), // Green
                new( 0.00f,  0.14f,  0.02f), // Cyan (night neon)
                new(-0.04f,  0.08f, -0.04f), // Blue
                new( 0.02f,  0.10f,  0.00f), // Magenta
            ],
        });

        Profiles.Add(new CameraProfile
        {
            Id = "kodak_vision3_2383",
            Brand = "Kodak",
            Name = "Vision3 2383 (Hollywood Cinema Print)",
            Description = "Classic 35mm theatrical print film look: rich teal-slate shadows, warm golden highlights, and deep cinematic density.",
            MatrixRow0 = new(1.05f,  0.00f, -0.05f),
            MatrixRow1 = new(-0.02f, 0.97f,  0.05f),
            MatrixRow2 = new(-0.04f, 0.06f,  0.98f),
            DefaultStrength = 0.92f,
            SkinProtect = 0.72f,
            ColorDensity = 0.26f,
            CamSatScale = 0.98f,
            KneeStart = 0.52f,
            RollOffStrength = 0.58f,
            HighlightDesat = 0.26f,
            ShadowToe = 0.015f,
            ShadowTint = new(-0.018f, 0.006f, 0.022f),
            HighlightTint = new(0.030f, 0.014f, -0.024f),
            MicroContrast = 0.24f,
            VignetteStrength = 0.20f,
            VignetteRadius = 0.84f,
            HalationStrength = 0.18f,
            HalationThreshold = 0.72f,
            HalationRadius = 1.20f,
            HalationTint = new(1.00f, 0.34f, 0.10f),
        });
    }
}
