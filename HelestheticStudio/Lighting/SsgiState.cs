namespace HelestheticStudio;

public sealed class SsgiSettings
{
    // Global Illumination (Bounce)
    public float GIIntensity { get; set; } = 1.35f;
    public float GISaturation { get; set; } = 1.15f;
    public float SkyBounceIntensity { get; set; } = 0.30f;
    public float EmissiveBoost { get; set; } = 0.85f;
    public float HighlightClamp { get; set; } = 3.00f;

    // Ambient Occlusion
    public float AOIntensity { get; set; } = 0.85f;
    public float AOPower { get; set; } = 1.20f;
    public float MultiBounceAOStrength { get; set; } = 0.75f;

    // Ray & Geometry
    public float RayRadius { get; set; } = 4.50f;
    public float AORadius { get; set; } = 0.75f;
    public float MaxScreenRadius { get; set; } = 0.24f;
    public int SliceCount { get; set; } = 4;
    public int StepsPerDirection { get; set; } = 8;
    public float Thickness { get; set; } = 0.45f;
    public float NormalBias { get; set; } = 0.035f;
    public bool SyncLiveCameraFov { get; set; } = true;
    public float ManualFovDeg { get; set; } = 60.0f;

    // Temporal & Spatial Denoise
    public bool EnableTemporal { get; set; } = true;
    public float TemporalStrength { get; set; } = 0.90f;
    public float AntiGhosting { get; set; } = 0.55f;
    public bool UseCameraMotionRejection { get; set; } = true;
    public float DenoiseRadius { get; set; } = 1.75f;
    public float EdgeSharpness { get; set; } = 35.0f;

    // Fade & Protection
    public float HighlightProtection { get; set; } = 0.55f;
    public float FadeOutStart { get; set; } = 0.45f;
    public float FadeOutEnd { get; set; } = 0.96f;

    // Auto-Synergy & Quality Profile
    // 0 = Auto (GPose Ultra / Gameplay Fast), 1 = Custom Manual Sliders
    public int QualityMode { get; set; } = 0;
    public bool AutoDimSkyInDarkroom { get; set; } = true;

    public SsgiSettings Clone() => (SsgiSettings)MemberwiseClone();

    public void Sanitize()
    {
        static float ClampFinite(float v, float min, float max, float fallback) =>
            float.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;

        GIIntensity            = ClampFinite(GIIntensity, 0f, 4.0f, 1.35f);
        GISaturation           = ClampFinite(GISaturation, 0f, 2.0f, 1.15f);
        SkyBounceIntensity     = ClampFinite(SkyBounceIntensity, 0f, 1.5f, 0.30f);
        EmissiveBoost          = ClampFinite(EmissiveBoost, 0f, 3.0f, 0.85f);
        HighlightClamp         = ClampFinite(HighlightClamp, 0.5f, 8.0f, 3.00f);
        AOIntensity            = ClampFinite(AOIntensity, 0f, 2.5f, 0.85f);
        AOPower                = ClampFinite(AOPower, 0.5f, 3.0f, 1.20f);
        MultiBounceAOStrength  = ClampFinite(MultiBounceAOStrength, 0f, 1.0f, 0.75f);
        RayRadius              = ClampFinite(RayRadius, 0.5f, 15.0f, 4.50f);
        AORadius               = ClampFinite(AORadius, 0.1f, 5.0f, 0.75f);
        MaxScreenRadius        = ClampFinite(MaxScreenRadius, 0.05f, 0.50f, 0.24f);
        SliceCount             = Math.Clamp(SliceCount, 2, 8);
        StepsPerDirection      = Math.Clamp(StepsPerDirection, 4, 16);
        Thickness              = ClampFinite(Thickness, 0.05f, 1.0f, 0.45f);
        NormalBias             = ClampFinite(NormalBias, 0.0f, 0.25f, 0.035f);
        ManualFovDeg           = ClampFinite(ManualFovDeg, 20.0f, 110.0f, 60.0f);
        TemporalStrength       = ClampFinite(TemporalStrength, 0.0f, 0.97f, 0.90f);
        AntiGhosting           = ClampFinite(AntiGhosting, 0.0f, 1.0f, 0.55f);
        DenoiseRadius          = ClampFinite(DenoiseRadius, 0.0f, 4.0f, 1.75f);
        EdgeSharpness          = ClampFinite(EdgeSharpness, 1.0f, 100.0f, 35.0f);
        HighlightProtection    = ClampFinite(HighlightProtection, 0.0f, 1.0f, 0.55f);
        FadeOutStart           = ClampFinite(FadeOutStart, 0.0f, 1.0f, 0.45f);
        FadeOutEnd             = ClampFinite(FadeOutEnd, Math.Max(FadeOutStart + 0.01f, 0.05f), 1.0f, 0.96f);
        QualityMode            = Math.Clamp(QualityMode, 0, 1);
    }
}

public sealed class SsgiState
{
    public bool Enabled { get; set; } = false;      // Safe OFF by default
    public bool GposeOnly { get; set; } = true;     // 0% FPS hit in Gameplay by default
    public int DebugView { get; set; } = 0;         // 0=Final, 1=GI, 2=AO, 3=Combined, 4=Normals, 5=Split, 6=Confidence
    public float SplitPos { get; set; } = 0.50f;
    public SsgiSettings Settings { get; set; } = new();

    public void ResetDefaults()
    {
        Settings = new SsgiSettings();
        DebugView = 0;
        SplitPos = 0.50f;
    }

    public void ApplyQualityPreset(int preset)
    {
        Settings.QualityMode = 1; // Switch to Custom so user's explicit choice sticks
        switch (preset)
        {
            case 0: // Fast Gameplay
                Settings.SliceCount = 3;
                Settings.StepsPerDirection = 6;
                Settings.MaxScreenRadius = 0.18f;
                Settings.TemporalStrength = 0.84f;
                Settings.AntiGhosting = 0.78f;
                Settings.DenoiseRadius = 1.90f;
                break;
            case 1: // Balanced
                Settings.SliceCount = 4;
                Settings.StepsPerDirection = 8;
                Settings.MaxScreenRadius = 0.24f;
                Settings.TemporalStrength = 0.90f;
                Settings.AntiGhosting = 0.55f;
                Settings.DenoiseRadius = 1.75f;
                break;
            case 2: // Ultra GPose
                Settings.SliceCount = 6;
                Settings.StepsPerDirection = 12;
                Settings.MaxScreenRadius = 0.30f;
                Settings.TemporalStrength = 0.94f;
                Settings.AntiGhosting = 0.35f;
                Settings.DenoiseRadius = 1.45f;
                break;
        }
    }
}
