using System.Numerics;

namespace HelestheticStudio;

public sealed class GodRaysSettings
{
    // Source & Direction Controls
    // 0 = Directional Angle (Parallel Shafts), 1 = Screen Source (2D Pad & Drag),
    // 2 = 3D World Gizmo, 3 = Link Studio Light
    public int SourceMode { get; set; } = 0;
    public float RayAngleDeg { get; set; } = 315.0f; // 0 = Top, 45 = Top-Right, 315 = Top-Left
    public bool ShowViewportHandle { get; set; } = true;
    public int LinkedLightIndex { get; set; } = 0;
    public Vector3 WorldPos { get; set; } = Vector3.Zero;
    public bool HasWorldPos { get; set; } = false;
    public bool AutoFadeOffScreen { get; set; } = true;

    // Light Source
    public float LightPosX { get; set; } = 0.50f;
    public float LightPosY { get; set; } = 0.15f;
    public bool  ShowLightPos { get; set; } = false;
    public float SourceRadius { get; set; } = 0.85f;
    public float Falloff { get; set; } = 0.60f;

    // Ray Properties
    public int   Samples { get; set; } = 48;
    public bool  UseJitter { get; set; } = true;
    public float Density { get; set; } = 0.90f;
    public float Decay { get; set; } = 0.965f;
    public float Weight { get; set; } = 0.25f;

    // Brightness & Color
    public float   Intensity { get; set; } = 1.20f;
    public Vector3 RayTint { get; set; } = new(1.00f, 0.92f, 0.75f);
    public float   CoreGradient { get; set; } = 0.25f;
    public float   Threshold { get; set; } = 0.70f;
    public float   Softness { get; set; } = 0.20f;
    public bool    ScreenBlend { get; set; } = true;
    public bool    LinearWorkflow { get; set; } = true;

    // Depth & Occlusion
    public bool  UseDepth { get; set; } = false;
    public float SkyDepth { get; set; } = 0.98f;
    public float DepthSoftness { get; set; } = 0.015f;
    public float ForegroundOcclusion { get; set; } = 0.35f;
    public float OcclusionRange { get; set; } = 0.25f;
    public float BilateralSharpness { get; set; } = 40.0f;

    public GodRaysSettings Clone() => new()
    {
        SourceMode = SourceMode,
        RayAngleDeg = RayAngleDeg,
        ShowViewportHandle = ShowViewportHandle,
        LinkedLightIndex = LinkedLightIndex,
        WorldPos = WorldPos,
        HasWorldPos = HasWorldPos,
        AutoFadeOffScreen = AutoFadeOffScreen,
        LightPosX = LightPosX,
        LightPosY = LightPosY,
        ShowLightPos = ShowLightPos,
        SourceRadius = SourceRadius,
        Falloff = Falloff,
        Samples = Samples,
        UseJitter = UseJitter,
        Density = Density,
        Decay = Decay,
        Weight = Weight,
        Intensity = Intensity,
        RayTint = RayTint,
        CoreGradient = CoreGradient,
        Threshold = Threshold,
        Softness = Softness,
        ScreenBlend = ScreenBlend,
        LinearWorkflow = LinearWorkflow,
        UseDepth = UseDepth,
        SkyDepth = SkyDepth,
        DepthSoftness = DepthSoftness,
        ForegroundOcclusion = ForegroundOcclusion,
        OcclusionRange = OcclusionRange,
        BilateralSharpness = BilateralSharpness,
    };

    private static float ClampFinite(float v, float lo, float hi, float fb)
        => float.IsFinite(v) ? Math.Clamp(v, lo, hi) : fb;

    public void Sanitize()
    {
        SourceMode = Math.Clamp(SourceMode, 0, 3);
        RayAngleDeg = float.IsFinite(RayAngleDeg) ? ((RayAngleDeg % 360f) + 360f) % 360f : 315.0f;
        LinkedLightIndex = Math.Clamp(LinkedLightIndex, 0, 19);
        if (!float.IsFinite(WorldPos.X) || !float.IsFinite(WorldPos.Y) || !float.IsFinite(WorldPos.Z))
        {
            WorldPos = Vector3.Zero;
            HasWorldPos = false;
        }
        LightPosX = ClampFinite(LightPosX, -1.5f, 1.5f, 0.50f);
        LightPosY = ClampFinite(LightPosY, -1.5f, 1.5f, 0.15f);
        SourceRadius = ClampFinite(SourceRadius, 0.05f, 2.0f, 0.85f);
        Falloff = ClampFinite(Falloff, 0.0f, 3.0f, 0.60f);

        Samples = Math.Clamp(Samples, 16, 128);
        Density = ClampFinite(Density, 0.1f, 1.5f, 0.90f);
        Decay = ClampFinite(Decay, 0.85f, 1.0f, 0.965f);
        Weight = ClampFinite(Weight, 0.0f, 1.0f, 0.25f);

        Intensity = ClampFinite(Intensity, 0.0f, 5.0f, 1.20f);
        RayTint = new Vector3(
            ClampFinite(RayTint.X, 0f, 1f, 1.00f),
            ClampFinite(RayTint.Y, 0f, 1f, 0.92f),
            ClampFinite(RayTint.Z, 0f, 1f, 0.75f));
        CoreGradient = ClampFinite(CoreGradient, 0.0f, 1.0f, 0.25f);
        Threshold = ClampFinite(Threshold, 0.0f, 1.0f, 0.70f);
        Softness = ClampFinite(Softness, 0.01f, 0.5f, 0.20f);

        SkyDepth = ClampFinite(SkyDepth, 0.5f, 1.0f, 0.98f);
        DepthSoftness = ClampFinite(DepthSoftness, 0.001f, 0.1f, 0.015f);
        ForegroundOcclusion = ClampFinite(ForegroundOcclusion, 0.0f, 1.0f, 0.35f);
        OcclusionRange = ClampFinite(OcclusionRange, 0.01f, 1.0f, 0.25f);
        BilateralSharpness = ClampFinite(BilateralSharpness, 0.0f, 100.0f, 40.0f);
    }
}

public sealed class GodRaysState
{
    public bool Enabled { get; set; } = false;
    public bool GposeOnly { get; set; } = true;
    public int DebugView { get; set; } = 0; // 0 = Normal Output, 1 = Bright Pass Mask, 2 = Rays Only
    public GodRaysSettings Settings { get; set; } = new();

    // Live runtime tracking telemetry (populated each frame in Plugin.cs)
    public Vector2 EffectiveUV { get; set; } = new(0.50f, 0.15f);
    public float EffectiveFade { get; set; } = 1.0f;
    public string TrackingLabel { get; set; } = "Manual 2D";

    public void ResetDefaults()
    {
        Settings = new GodRaysSettings();
        DebugView = 0;
    }

    public void ApplyMoodPreset(int index)
    {
        var s = Settings;
        switch (index)
        {
            case 0: // Golden Sunbeam
                s.RayTint = new Vector3(1.00f, 0.86f, 0.60f);
                s.Intensity = 1.35f;
                s.Density = 0.95f;
                s.Decay = 0.970f;
                s.Weight = 0.25f;
                s.SourceRadius = 0.90f;
                s.Falloff = 0.55f;
                s.CoreGradient = 0.30f;
                s.Threshold = 0.65f;
                s.Softness = 0.22f;
                s.ForegroundOcclusion = 0.35f;
                break;

            case 1: // Cathedral Window
                s.RayTint = new Vector3(0.95f, 0.94f, 0.88f);
                s.Intensity = 1.55f;
                s.Density = 1.10f;
                s.Decay = 0.975f;
                s.Weight = 0.26f;
                s.SourceRadius = 1.10f;
                s.Falloff = 0.50f;
                s.CoreGradient = 0.35f;
                s.Threshold = 0.68f;
                s.Softness = 0.20f;
                s.ForegroundOcclusion = 0.45f;
                break;

            case 2: // Misty Backlight
                s.RayTint = new Vector3(0.82f, 0.92f, 1.00f);
                s.Intensity = 1.15f;
                s.Density = 0.80f;
                s.Decay = 0.968f;
                s.Weight = 0.28f;
                s.SourceRadius = 1.05f;
                s.Falloff = 0.45f;
                s.CoreGradient = 0.25f;
                s.Threshold = 0.55f;
                s.Softness = 0.30f;
                s.ForegroundOcclusion = 0.30f;
                break;

            case 3: // Cyber Neon Haze
                s.RayTint = new Vector3(0.96f, 0.48f, 1.00f);
                s.Intensity = 1.40f;
                s.Density = 0.85f;
                s.Decay = 0.960f;
                s.Weight = 0.27f;
                s.SourceRadius = 0.95f;
                s.Falloff = 0.55f;
                s.CoreGradient = 0.20f;
                s.Threshold = 0.52f;
                s.Softness = 0.24f;
                s.ForegroundOcclusion = 0.20f;
                break;
        }
        s.Sanitize();
    }
}
