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

        DefaultSsgiGposeOnly = true;
        DefaultGodRaysGposeOnly = true;
        DefaultDofGposeOnly = true;
        DefaultColorGposeOnly = false;
        DefaultSpawnAnchorMode = 0;
        DefaultAutoSyncLens = false;
        AutoEnableShadersOnToggle = false;
    }
}
