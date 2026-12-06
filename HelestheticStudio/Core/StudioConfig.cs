using Dalamud.Configuration;

namespace HelestheticStudio;

/// <summary>
/// Persistent Dalamud configuration for Helesthetic Studio (auto-saved via SavePluginConfig).
/// Covers GPose automation, window opacity & UI hide behavior, 3D ImGuizmo scale,
/// module defaults, and remembered toggle states across game sessions.
/// </summary>
[Serializable]
public sealed class StudioConfig : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    // --- 1. Startup & GPose Automation ---
    public bool AutoOpenInGpose { get; set; } = false;
    public bool AutoCloseOnExitGpose { get; set; } = false;
    public int StartupWorkspace { get; set; } = 0; // 0 = Hub, 1 = Lighting & GI, 2 = Camera & Color, 3 = Remember Last
    public int LastWorkspaceMode { get; set; } = 0;
    public string AutoLoadGameplayPreset { get; set; } = string.Empty;
    public string AutoLoadGposePreset { get; set; } = string.Empty;
    public bool RememberModuleStates { get; set; } = true;

    // --- 2. Interface & 3D Gizmo ---
    public float WindowBgAlpha { get; set; } = 0.94f;
    public bool KeepVisibleInGpose { get; set; } = true;
    public bool HideWithGameUi { get; set; } = true; // Scroll Lock hides window cleanly for screenshots
    public float GizmoScale { get; set; } = 1.00f;   // 0.50 .. 1.75
    public bool AutoHideGizmosOutsideLighting { get; set; } = false;
    public bool SnapRotation45 { get; set; } = false; // Global 45-deg rotation snap (Lighting & GI)

    // --- 3. Default Module Guards & Behavior ---
    public bool DefaultSsgiGposeOnly { get; set; } = true;
    public bool DefaultGodRaysGposeOnly { get; set; } = true;
    public bool DefaultDofGposeOnly { get; set; } = true;
    public bool DefaultColorGposeOnly { get; set; } = false;
    public int DefaultSpawnAnchorMode { get; set; } = 0; // 0=Camera Focus, 1=Target, 2=Local Player
    public bool DefaultAutoSyncLens { get; set; } = false;
    public bool AutoEnableShadersOnToggle { get; set; } = false;

    // --- 4. Persisted Session Module States (used when RememberModuleStates == true) ---
    public bool SavedLightActive { get; set; } = false;
    public bool SavedSsgiEnabled { get; set; } = false;
    public bool SavedSsgiGposeOnly { get; set; } = true;
    public bool SavedGodRaysEnabled { get; set; } = false;
    public bool SavedGodRaysGposeOnly { get; set; } = true;
    public bool SavedColorEnabled { get; set; } = false;
    public bool SavedColorGposeOnly { get; set; } = false;
    public bool SavedDofEnabled { get; set; } = false;
    public bool SavedDofGposeOnly { get; set; } = true;

    // --- 5. Vertical Previewer & Composition Guide ---
    public bool VerticalPreviewEnabled { get; set; } = false;
    public bool VerticalPreviewGposeOnly { get; set; } = true;
    public int VerticalPreviewRotationMode { get; set; } = 0; // 0=Auto (Camera Roll), 1=+90 CW, 2=-90 CCW, 3=0 Crop Only
    public int VerticalPreviewAspectMode { get; set; } = 0;   // 0=Full Rotated / 9:16, 1=4:5, 2=2:3, 3=3:4, 4=1:1, 5=21:9, 6=Custom
    public float VerticalPreviewCustomAspect { get; set; } = 0.5625f;
    public float VerticalPreviewScale { get; set; } = 1.00f;  // 0.45 .. 1.00
    public float VerticalPreviewMaskOpacity { get; set; } = 0.35f; // Side dimming opacity (0 = GShade clear sides, 1 = solid black)
    public float VerticalPreviewBorderOpacity { get; set; } = 0.65f;
    public float VerticalPreviewOffsetX { get; set; } = 0.0f; // -1.0 .. +1.0
    public int VerticalPreviewGuideMode { get; set; } = 1;    // 0=None, 1=Rule of Thirds, 2=Golden Ratio, 3=Center Cross, 4=Diagonals, 5=Thirds+Center, 6=Safe Zone
    public int VerticalPreviewGuideScope { get; set; } = 1;   // 0=Inside Frame Only, 1=Full Screen Width (GShade Style)
    public float VerticalPreviewGuideOpacity { get; set; } = 0.45f;
    public bool VerticalPreviewAutoHideOnScreenshot { get; set; } = true;
    public int VerticalPreviewHideDurationMs { get; set; } = 800;
    public bool VerticalPreviewUseCustomKey { get; set; } = false;
    public int VerticalPreviewKeyVk { get; set; } = 0x6B; // VK_ADD (Numpad +)
    public bool VerticalPreviewKeyShift { get; set; } = true;
    public bool VerticalPreviewKeyCtrl { get; set; } = false;
    public bool VerticalPreviewKeyAlt { get; set; } = false;
    public bool VerticalPreviewAutoCrop { get; set; } = false;          // Opt-in lossless Auto-Rotate & Auto-Crop saved screenshots
    public bool VerticalPreviewAutoCropOverwrite { get; set; } = false; // false = safe Cropped\ subfolder, true = atomic overwrite
    public string VerticalPreviewScreenshotDir { get; set; } = string.Empty; // Empty = auto-detect from ReShade.ini / GShade.ini

    // --- 6. Engine v2.0 Features ---
    public bool EnableNativePreUi { get; set; } = false; // Renders ReShade before FFXIV Nameplates & HUD (replaces FFKeepUI)
    public bool EnableGBufferCapture { get; set; } = false; // Captures FFXIV G-Buffer RT0..RT2 (Phase 3A)
    public bool GBufferUseSecondaryMrt { get; set; } = false; // false = Primary MRT (#1), true = Secondary MRT (#2)
    public bool EnablePreTonemapHdr { get; set; } = false; // Captures FFXIV Linear HDR Float RT (Phase 4 HS_HDR_SCENE)
    public bool HdrUsePostVfxCapture { get; set; } = false; // false = Scene HDR w/ Depth, true = Last Scene-Res Float RT
    public bool AutoRestackOnUpscale { get; set; } = false; // Auto-triggers 4K/8K Optical Stack when XIVWindowResizer upscales in GPose

    public void ResetToDefaults()
    {
        AutoOpenInGpose = false;
        AutoCloseOnExitGpose = false;
        StartupWorkspace = 0;
        LastWorkspaceMode = 0;
        AutoLoadGameplayPreset = string.Empty;
        AutoLoadGposePreset = string.Empty;
        RememberModuleStates = true;

        WindowBgAlpha = 0.94f;
        KeepVisibleInGpose = true;
        HideWithGameUi = true;
        GizmoScale = 1.00f;
        AutoHideGizmosOutsideLighting = false;
        SnapRotation45 = false;

        DefaultSsgiGposeOnly = true;
        DefaultGodRaysGposeOnly = true;
        DefaultDofGposeOnly = true;
        DefaultColorGposeOnly = false;
        DefaultSpawnAnchorMode = 0;
        DefaultAutoSyncLens = false;
        AutoEnableShadersOnToggle = false;

        VerticalPreviewEnabled = false;
        VerticalPreviewGposeOnly = true;
        VerticalPreviewRotationMode = 0;
        VerticalPreviewAspectMode = 0;
        VerticalPreviewCustomAspect = 0.5625f;
        VerticalPreviewScale = 1.00f;
        VerticalPreviewMaskOpacity = 0.35f;
        VerticalPreviewBorderOpacity = 0.65f;
        VerticalPreviewOffsetX = 0.0f;
        VerticalPreviewGuideMode = 1;
        VerticalPreviewGuideScope = 1;
        VerticalPreviewGuideOpacity = 0.45f;
        VerticalPreviewAutoHideOnScreenshot = true;
        VerticalPreviewHideDurationMs = 800;
        VerticalPreviewUseCustomKey = false;
        VerticalPreviewKeyVk = 0x6B;
        VerticalPreviewKeyShift = true;
        VerticalPreviewKeyCtrl = false;
        VerticalPreviewKeyAlt = false;

        EnableNativePreUi = false;
        EnableGBufferCapture = false;
        GBufferUseSecondaryMrt = false;
    }
}
