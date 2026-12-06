namespace HelestheticStudio;

public sealed class OpticsDofSettings
{
    public string LensLabel { get; set; } = "50mm f/1.8 Standard (Full Frame)";

    // Sensor & Thin-Lens Parameters
    public float SensorWidth { get; set; } = 36.0f;    // 53.7 = Medium Format, 36.0 = Full Frame, 23.5 = APS-C
    public float FocalLength { get; set; } = 50.0f;    // mm
    public float FNumber { get; set; } = 2.0f;         // f-stop
    public float FarMeters { get; set; } = 120.0f;
    public float BlurScale { get; set; } = 0.48f;
    public float MaxBlur { get; set; } = 36.0f;
    public bool SyncFocalLengthToCamera { get; set; } = false;

    // Focus System
    // 0 = 3D Target Face/Eye-AF (GPose Target -> Local Player)
    // 1 = Screen Point AF (Custom X/Y)
    // 2 = Manual Focus Distance (Meters)
    public int FocusMode { get; set; } = 0;
    public int AutoFocusMetering { get; set; } = 0;    // 0 = Nearest Subject, 1 = Center-Weighted, 2 = 9-Point Avg
    public float TargetHeadOffsetY { get; set; } = 1.48f;
    public float FocusPointX { get; set; } = 0.50f;
    public float FocusPointY { get; set; } = 0.45f;
    public float AutoFocusRadius { get; set; } = 0.010f;
    public float FocusSpeed { get; set; } = 7.0f;
    public float ManualFocusMeters { get; set; } = 3.0f;

    // Bokeh Quality & Aperture Character
    public int Samples { get; set; } = 56;
    public bool UseJitter { get; set; } = true;
    public bool EnablePostFilter { get; set; } = true;
    public int Blades { get; set; } = 9;
    public float BladeRotation { get; set; } = 0.0f;
    public float BladeCurvature { get; set; } = 0.35f;
    public float AnamorphicRatio { get; set; } = 1.00f;
    public float HighlightBoost { get; set; } = 7.5f;
    public float HighlightThreshold { get; set; } = 0.55f;
    public float EdgeBright { get; set; } = 0.14f;
    public float CatEye { get; set; } = 0.22f;
    public float ChromaticAberration { get; set; } = 0.08f;

    // Portrait Auto-Blur (Smartphone-style Subject Keep-Sharp + Max Background Blur)
    public bool PortraitAutoBlur { get; set; } = false;
    public float PortraitSubjectZone { get; set; } = 0.75f;  // Meters around focus depth kept 100% sharp (0.15..5.0)
    public float PortraitBgFalloff { get; set; } = 0.65f;    // Smooth transition ramp behind subject to full MaxBlur (0.10..4.0)
    public bool PortraitBlurForeground { get; set; } = false; // false = keep foreground sharp too, true = blur near foreground
    public bool PortraitApplyToStack { get; set; } = true;    // Keep interior subject sharp during Stacked Optical DoF Hold

    public OpticsDofSettings Clone() => (OpticsDofSettings)MemberwiseClone();

    public void Sanitize()
    {
        static float ClampFinite(float v, float min, float max, float fallback) =>
            float.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;

        LensLabel          = string.IsNullOrWhiteSpace(LensLabel) ? "50mm f/1.8 Standard (Full Frame)" : LensLabel;
        SensorWidth        = ClampFinite(SensorWidth, 12.0f, 70.0f, 36.0f);
        FocalLength        = ClampFinite(FocalLength, 12.0f, 250.0f, 50.0f);
        FNumber            = ClampFinite(FNumber, 0.85f, 22.0f, 2.0f);
        FarMeters          = ClampFinite(FarMeters, 5.0f, 500.0f, 120.0f);
        BlurScale          = ClampFinite(BlurScale, 0.0f, 2.0f, 0.48f);
        MaxBlur            = ClampFinite(MaxBlur, 1.0f, 80.0f, 36.0f);
        FocusMode          = Math.Clamp(FocusMode, 0, 2);
        AutoFocusMetering  = Math.Clamp(AutoFocusMetering, 0, 2);
        TargetHeadOffsetY  = ClampFinite(TargetHeadOffsetY, 0.2f, 3.0f, 1.48f);
        FocusPointX        = ClampFinite(FocusPointX, 0.0f, 1.0f, 0.50f);
        FocusPointY        = ClampFinite(FocusPointY, 0.0f, 1.0f, 0.45f);
        AutoFocusRadius    = ClampFinite(AutoFocusRadius, 0.001f, 0.15f, 0.010f);
        FocusSpeed         = ClampFinite(FocusSpeed, 0.5f, 30.0f, 7.0f);
        ManualFocusMeters  = ClampFinite(ManualFocusMeters, 0.15f, 200.0f, 3.0f);
        Samples            = Math.Clamp(Samples, 16, 192);
        Blades             = Math.Clamp(Blades, 0, 12);
        BladeRotation      = ClampFinite(BladeRotation, -180.0f, 180.0f, 0.0f);
        BladeCurvature     = ClampFinite(BladeCurvature, 0.0f, 1.0f, 0.35f);
        AnamorphicRatio    = ClampFinite(AnamorphicRatio, 0.5f, 2.5f, 1.00f);
        HighlightBoost     = ClampFinite(HighlightBoost, 0.0f, 25.0f, 7.5f);
        HighlightThreshold = ClampFinite(HighlightThreshold, 0.05f, 1.0f, 0.55f);
        EdgeBright         = ClampFinite(EdgeBright, 0.0f, 1.0f, 0.14f);
        CatEye             = ClampFinite(CatEye, 0.0f, 1.0f, 0.22f);
        ChromaticAberration = ClampFinite(ChromaticAberration, 0.0f, 1.0f, 0.08f);
        PortraitSubjectZone = ClampFinite(PortraitSubjectZone, 0.15f, 5.0f, 0.75f);
        PortraitBgFalloff   = ClampFinite(PortraitBgFalloff, 0.10f, 4.0f, 0.65f);
    }

    public string SensorFormatLabel => SensorWidth switch
    {
        >= 48.0f => "Medium Format",
        >= 31.0f => "Full Frame",
        >= 20.0f => "APS-C",
        _        => "Micro 4/3",
    };
}

/// <summary>
/// Curated default Sensor Size & Signature Lens Optics paired with each Camera Profile.
/// Preserves user's Focus Mode & Quality preferences when switching cameras!
/// </summary>
public static class OpticsPresetCatalog
{
    public static OpticsDofSettings GetDefaultForCamera(string cameraId) => cameraId.ToLowerInvariant() switch
    {
        // ==================== HASSELBLAD (Medium Format 44x33 / 53.7mm) ====================
        "hasselblad_x2d_portrait" => Make("XCD 90mm f/2.5V (Medium Format)", 53.7f, 90f, 2.5f, 0.52f, 36f, 8, 12f, 0.42f, 1.00f, 7.0f, 0.10f, 0.14f, 0.05f),
        "hasselblad_x2d_landscape" => Make("XCD 38mm f/4.5V (Medium Format Wide)", 53.7f, 38f, 4.5f, 0.38f, 24f, 8, 0f, 0.35f, 1.00f, 5.0f, 0.08f, 0.10f, 0.04f),
        "hasselblad_x2d_golden" => Make("XCD 55mm f/2.5V (Medium Format Editorial)", 53.7f, 55f, 2.5f, 0.48f, 34f, 8, 10f, 0.40f, 1.00f, 8.5f, 0.12f, 0.18f, 0.06f),

        // ==================== LEICA (Full Frame 36mm) ====================
        "leica_m11_standard" => Make("Summilux-M 35mm f/1.4 ASPH", 36.0f, 35f, 1.4f, 0.48f, 34f, 11, 0f, 0.45f, 1.00f, 7.5f, 0.16f, 0.28f, 0.08f),
        "leica_noctilux_classic" => Make("Noctilux-M 50mm f/1.0 (Dreamy Swirl)", 36.0f, 50f, 1.1f, 0.56f, 42f, 11, 0f, 0.40f, 1.00f, 9.5f, 0.34f, 0.55f, 0.14f),
        "leica_sl3_contemporary" => Make("APO-Summicron-SL 50mm f/2.0", 36.0f, 50f, 2.0f, 0.46f, 32f, 11, 0f, 0.55f, 1.00f, 6.5f, 0.06f, 0.16f, 0.03f),
        "leica_q3_vivid" => Make("Summilux 28mm f/1.7 ASPH (Q3)", 36.0f, 28f, 1.7f, 0.45f, 30f, 9, 0f, 0.40f, 1.00f, 7.0f, 0.14f, 0.22f, 0.07f),
        "leica_eternal_soft" => Make("Summilux-M 50mm f/1.4 Classic", 36.0f, 50f, 1.4f, 0.50f, 38f, 11, 0f, 0.50f, 1.00f, 9.0f, 0.10f, 0.32f, 0.08f),
        "leica_brass_vintage" => Make("Vintage 50mm f/1.4 Rangefinder", 36.0f, 50f, 1.4f, 0.50f, 36f, 7, 15f, 0.10f, 1.00f, 8.5f, 0.40f, 0.48f, 0.20f),
        "leica_m11_monochrom" => Make("Summilux-M 50mm f/1.4 (Monochrom)", 36.0f, 50f, 1.4f, 0.50f, 36f, 11, 0f, 0.45f, 1.00f, 8.0f, 0.18f, 0.30f, 0.00f),

        // ==================== SONY (Full Frame 36mm / G-Master / CineAlta) ====================
        "sony_pp11_scinetone" => Make("FE 85mm f/1.4 G-Master", 36.0f, 85f, 1.4f, 0.52f, 40f, 11, 0f, 0.68f, 1.00f, 8.5f, 0.08f, 0.18f, 0.05f),
        "sony_pp4_classic" => Make("FE 50mm f/1.2 G-Master", 36.0f, 50f, 1.2f, 0.52f, 38f, 11, 0f, 0.65f, 1.00f, 8.0f, 0.08f, 0.20f, 0.05f),
        "sony_pp8_slog3" => Make("FE 35mm f/1.4 G-Master Cinema", 36.0f, 35f, 1.4f, 0.48f, 34f, 11, 0f, 0.60f, 1.00f, 8.5f, 0.10f, 0.20f, 0.06f),
        "sony_creative_fl" => Make("FE 50mm f/1.4 ZA Planar", 36.0f, 50f, 1.4f, 0.48f, 36f, 9, 0f, 0.45f, 1.00f, 7.5f, 0.16f, 0.26f, 0.08f),
        "sony_venice2_cinealta" => Make("CineAlta 50mm f/2.0 Anamorphic 1.85x", 36.0f, 50f, 2.0f, 0.54f, 42f, 7, 0f, 0.22f, 1.85f, 10.5f, 0.22f, 0.36f, 0.12f),
        "sony_neutral_commercial" => Make("FE 50mm f/2.8 Studio Clean", 36.0f, 50f, 2.8f, 0.42f, 28f, 11, 0f, 0.60f, 1.00f, 6.0f, 0.06f, 0.12f, 0.03f),

        // ==================== FUJIFILM (APS-C X-Trans 23.5mm) ====================
        "fujifilm_provia" => Make("XF 35mm f/1.4 R (APS-C)", 23.5f, 35f, 1.4f, 0.48f, 34f, 7, 0f, 0.30f, 1.00f, 7.5f, 0.16f, 0.25f, 0.08f),
        "fujifilm_velvia" => Make("XF 16mm f/4.0 Landscape (APS-C)", 23.5f, 16f, 4.0f, 0.36f, 22f, 9, 0f, 0.35f, 1.00f, 5.5f, 0.10f, 0.12f, 0.05f),
        "fujifilm_classic_chrome" => Make("XF 23mm f/1.4 R Editorial (APS-C)", 23.5f, 23f, 1.4f, 0.46f, 32f, 9, 0f, 0.38f, 1.00f, 7.0f, 0.14f, 0.24f, 0.07f),
        "fujifilm_classic_neg" => Make("XF 35mm f/1.4 Vintage Analog (APS-C)", 23.5f, 35f, 1.4f, 0.50f, 36f, 7, 10f, 0.18f, 1.00f, 8.5f, 0.30f, 0.36f, 0.14f),
        "fujifilm_eterna" => Make("MKX 50mm T2.0 Cinema (APS-C 1.33x)", 23.5f, 50f, 2.0f, 0.50f, 38f, 9, 0f, 0.45f, 1.33f, 9.5f, 0.16f, 0.28f, 0.08f),
        "fujifilm_acros" => Make("XF 56mm f/1.2 R Portrait (APS-C B&W)", 23.5f, 56f, 1.2f, 0.52f, 38f, 11, 0f, 0.50f, 1.00f, 8.0f, 0.14f, 0.24f, 0.00f),

        // ==================== CANON (Full Frame 36mm / RF L-Series) ====================
        "canon_eos_portrait" => Make("RF 85mm f/1.2L USM (Full Frame)", 36.0f, 85f, 1.2f, 0.54f, 42f, 10, 0f, 0.62f, 1.00f, 9.0f, 0.08f, 0.16f, 0.05f),
        "canon_eos_standard" => Make("RF 50mm f/1.8 STM (Full Frame)", 36.0f, 50f, 1.8f, 0.46f, 32f, 7, 0f, 0.35f, 1.00f, 7.0f, 0.15f, 0.24f, 0.08f),
        "canon_clog3_cinema" => Make("CN-E 50mm T1.5 Cinema (1.33x)", 36.0f, 50f, 1.5f, 0.50f, 38f, 11, 0f, 0.55f, 1.33f, 9.0f, 0.14f, 0.24f, 0.07f),

        // ==================== NIKON (Full Frame 36mm / NIKKOR Z S-Line) ====================
        "nikon_expeed_neutral" => Make("NIKKOR Z 50mm f/1.8 S (Full Frame)", 36.0f, 50f, 1.8f, 0.46f, 32f, 9, 0f, 0.50f, 1.00f, 7.0f, 0.08f, 0.16f, 0.04f),
        "nikon_rich_tone_portrait" => Make("NIKKOR Z 85mm f/1.2 S / Plena", 36.0f, 85f, 1.2f, 0.52f, 40f, 11, 0f, 0.72f, 1.00f, 8.5f, 0.06f, 0.08f, 0.04f),
        "nikon_vivid_landscape" => Make("NIKKOR Z 24mm f/4.0 S Landscape", 36.0f, 24f, 4.0f, 0.36f, 22f, 9, 0f, 0.45f, 1.00f, 5.5f, 0.08f, 0.10f, 0.04f),
        "nikon_deep_tone_mono" => Make("NIKKOR Z 58mm f/1.2 Noct (B&W)", 36.0f, 58f, 1.2f, 0.52f, 40f, 11, 0f, 0.58f, 1.00f, 8.5f, 0.12f, 0.22f, 0.00f),

        // ==================== KODAK / 35MM FILM (36mm) ====================
        "kodak_portra_400" => Make("35mm Classic 50mm f/1.8 (Portra)", 36.0f, 50f, 1.8f, 0.48f, 34f, 7, 12f, 0.20f, 1.00f, 8.0f, 0.24f, 0.34f, 0.12f),
        "kodak_gold_200" => Make("35mm Everyday 35mm f/2.0 (Gold)", 36.0f, 35f, 2.0f, 0.46f, 32f, 7, 8f, 0.18f, 1.00f, 8.0f, 0.28f, 0.32f, 0.14f),
        "kodak_cinestill_800t" => Make("50mm f/1.4 Night Neon (1.5x Anamorphic)", 36.0f, 50f, 1.4f, 0.54f, 44f, 9, 0f, 0.30f, 1.50f, 14.0f, 0.30f, 0.38f, 0.15f),
        "kodak_vision3_2383" => Make("Panavision 50mm T2.0 (1.8x Anamorphic)", 36.0f, 50f, 2.0f, 0.54f, 42f, 7, 0f, 0.22f, 1.80f, 11.0f, 0.22f, 0.35f, 0.12f),

        // ==================== NEUTRAL / FALLBACK ====================
        _ => Make("50mm f/1.8 Standard (Full Frame)", 36.0f, 50f, 1.8f, 0.48f, 36f, 9, 0f, 0.35f, 1.00f, 7.5f, 0.14f, 0.22f, 0.08f),
    };

    /// <summary>
    /// Applies camera-matched optical properties onto an existing OpticsDofSettings
    /// without resetting the user's Focus Mode, Head Offset, or Sample Quality.
    /// </summary>
    public static void ApplyLensToExisting(OpticsDofSettings target, string cameraId)
    {
        var src = GetDefaultForCamera(cameraId);
        target.LensLabel           = src.LensLabel;
        target.SensorWidth         = src.SensorWidth;
        target.FocalLength         = src.FocalLength;
        target.FNumber             = src.FNumber;
        target.BlurScale           = src.BlurScale;
        target.MaxBlur             = src.MaxBlur;
        target.Blades              = src.Blades;
        target.BladeRotation       = src.BladeRotation;
        target.BladeCurvature      = src.BladeCurvature;
        target.AnamorphicRatio     = src.AnamorphicRatio;
        target.HighlightBoost      = src.HighlightBoost;
        target.EdgeBright          = src.EdgeBright;
        target.CatEye              = src.CatEye;
        target.ChromaticAberration = src.ChromaticAberration;
    }

    private static OpticsDofSettings Make(
        string label, float sensorW, float focalMm, float fStop, float blurScale, float maxBlur,
        int blades, float bladeRot, float bladeCurv, float anamorphic,
        float hlBoost, float edgeBright, float catEye, float loca)
        => new()
        {
            LensLabel           = label,
            SensorWidth         = sensorW,
            FocalLength         = focalMm,
            FNumber             = fStop,
            BlurScale           = blurScale,
            MaxBlur             = maxBlur,
            Blades              = blades,
            BladeRotation       = bladeRot,
            BladeCurvature      = bladeCurv,
            AnamorphicRatio     = anamorphic,
            HighlightBoost      = hlBoost,
            EdgeBright          = edgeBright,
            CatEye              = catEye,
            ChromaticAberration = loca,
        };
}
