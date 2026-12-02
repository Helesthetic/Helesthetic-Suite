using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace HelestheticStudio.UI;

/// <summary>
/// Dedicated Studio Settings workspace (Automation, UI & Gizmo, Defaults, Bridge Diagnostics & Maintenance).
/// </summary>
public sealed class SettingsView
{
    private static readonly string[] StartupWorkspaceOptions =
    [
        "Studio Hub (Default)",
        "Lighting & GI",
        "Camera & Color",
        "Remember Last Opened Tab",
    ];

    private static readonly string[] SpawnAnchorOptions =
    [
        "Camera Focus (Recommended for Brio/Ktisis)",
        "Selected Target",
        "Local Player",
    ];

    private double _confirmResetUntil = 0;
    private string _toast = string.Empty;
    private string _shaderTargetDir = string.Empty;
    private bool   _shaderTargetInit = false;
    private bool   _forceOverwriteModified = false;

    public void DrawWorkspace(
        StudioConfig cfg,
        Action saveConfig,
        Action applyRuntimeUiSettings,
        Action applyModuleDefaultsNow,
        Action drawUnifiedStatusBar,
        Action enableAllShaders,
        SharedCameraTracker cam,
        EmbeddedBridgeLoader bridgeLoader,
        ShaderInstaller shaderInstaller,
        uint bridgeVersion,
        ShaderConnectionStatus lightStatus,
        ColorConnectionStatus colorStatus,
        ColorConnectionStatus opticsStatus,
        ShaderConnectionStatus ssgiStatus,
        string[] sceneFiles,
        string configRoot,
        string scenePresetDir,
        string lightPresetDir,
        string colorPresetDir)
    {
        if (!_shaderTargetInit)
        {
            _shaderTargetDir = shaderInstaller.DetectedTargetDir;
            _shaderTargetInit = true;
        }

        drawUnifiedStatusBar();
        ImGui.Separator();
        ImGui.Spacing();

        if (!ImGui.BeginChild("##StudioSettingsScroll", Vector2.Zero, false))
        {
            ImGui.EndChild();
            return;
        }

        Vector4 hdrCyan  = new(0.38f, 0.86f, 1.00f, 1f);
        Vector4 hdrAmber = new(1.00f, 0.80f, 0.30f, 1f);
        Vector4 hdrMint  = new(0.32f, 0.94f, 0.62f, 1f);
        bool dirty = false;

        // ====================================================================
        //  0. EMBEDDED BRIDGE & GUIDED SHADER SETUP (OPT-IN)
        // ====================================================================
        bool needsSetupAttention = bridgeLoader.State != BridgeHostState.Ready || shaderInstaller.AnyMissingOrOutdated;
        var setupFlags = needsSetupAttention ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None;
        if (ImGui.CollapsingHeader("ReShade Bridge & Guided Shader Setup", setupFlags))
        {
            ImGui.Indent(6f);

            Vector4 colG = new(0.25f, 0.95f, 0.55f, 1f);
            Vector4 colA = new(1.00f, 0.78f, 0.22f, 1f);
            Vector4 colR = new(1.00f, 0.42f, 0.35f, 1f);

            ImGui.TextColored(hdrCyan, "Embedded Bridge Auto-Loader:");
            (string bLabel, Vector4 bCol) = bridgeLoader.State switch
            {
                BridgeHostState.Ready                   => ($"Active ({EmbeddedBridgeLoader.FormatVersion(bridgeLoader.EmbeddedBridgeVersion)} — auto-loaded from plugin folder)", colG),
                BridgeHostState.UsingLegacyManualBridge => ("Active via Legacy Manual Bridge in game\\", colA),
                BridgeHostState.NoReShade               => ("ReShade Not Detected", colR),
                BridgeHostState.NoAddonSupport          => ("ReShade Without Add-on Support (or < 6.0)", colR),
                BridgeHostState.GShadeIncompatible      => ("GShade Detected (Incompatible Add-on API)", colR),
                BridgeHostState.BundledBinaryMissing    => ("Bundled Bridge Binary Missing", colA),
                _                                       => ("Bridge Load Failed", colR),
            };
            ImGui.Bullet();
            ImGui.TextUnformatted("Status:");
            ImGui.SameLine(0, 6);
            DrawColoredStatus(bLabel, bCol);

            if (!string.IsNullOrEmpty(bridgeLoader.DetailMessage))
            {
                ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.75f, 0.78f, 0.84f, 1f));
                ImGui.PushTextWrapPos(0f);
                ImGui.TextUnformatted(bridgeLoader.DetailMessage);
                ImGui.PopTextWrapPos();
                ImGui.PopStyleColor();
            }

            ImGui.Spacing();
            ImGui.TextColored(hdrMint, "Opt-In Core Shaders Installer (Zero Auto-Overwrite):");

            if (!shaderInstaller.HasBundledShaders)
            {
                ImGui.TextDisabled("BundledShaders\\ folder not present in this build.");
            }
            else
            {
                ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.72f, 0.75f, 0.82f, 1f));
                ImGui.TextUnformatted($"Path Source: {shaderInstaller.DetectionSource}");
                ImGui.PopStyleColor();

                if (shaderInstaller.CandidateDirs.Count > 1)
                {
                    int candIdx = shaderInstaller.CandidateDirs.FindIndex(d => d.Equals(_shaderTargetDir, StringComparison.OrdinalIgnoreCase));
                    if (candIdx < 0) candIdx = 0;
                    string[] cands = shaderInstaller.CandidateDirs.ToArray();
                    ImGui.SetNextItemWidth(Math.Max(260f, ImGui.GetContentRegionAvail().X - 110f));
                    if (ImGui.Combo("Detected Paths", ref candIdx, cands, cands.Length))
                    {
                        _shaderTargetDir = cands[candIdx];
                        shaderInstaller.RefreshStatuses(_shaderTargetDir);
                    }
                }

                ImGui.SetNextItemWidth(Math.Max(260f, ImGui.GetContentRegionAvail().X - 110f));
                if (ImGui.InputText("Destination", ref _shaderTargetDir, 512))
                    shaderInstaller.RefreshStatuses(_shaderTargetDir);

                ImGui.Spacing();
                foreach (var st in shaderInstaller.Statuses)
                {
                    (string tag, Vector4 tc) = st.State switch
                    {
                        ShaderInstallState.UpToDate        => ("Up-to-date", colG),
                        ShaderInstallState.UpdateAvailable => ("Update available", hdrCyan),
                        ShaderInstallState.UserModified    => ("Locally modified (protected)", colA),
                        _                                  => ("Missing", colR),
                    };
                    ImGui.Bullet();
                    ImGui.TextUnformatted(st.FileName);
                    ImGui.SameLine(0, 8);
                    DrawColoredStatus(tag, tc);
                }

                ImGui.Spacing();
                ImGui.Checkbox("Force overwrite locally modified .fx files", ref _forceOverwriteModified);
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Unchecked (Default): files you edited manually are NEVER overwritten.\nChecked: replaces all 4 core shaders with the version shipped in this plugin.");

                if (ImGui.Button("Install / Update Core Shaders"))
                {
                    var res = shaderInstaller.InstallOrUpdate(_shaderTargetDir, _forceOverwriteModified);
                    _toast = res.Message;
                }
                ImGui.SameLine(0, 6);
                if (ImGui.Button("Re-Scan"))
                {
                    shaderInstaller.DetectSearchPaths(bridgeLoader.ReShadeBasePath);
                    if (string.IsNullOrWhiteSpace(_shaderTargetDir))
                        _shaderTargetDir = shaderInstaller.DetectedTargetDir;
                    shaderInstaller.RefreshStatuses(_shaderTargetDir);
                    _toast = "Re-scanned ReShade shader folder.";
                }
                ImGui.SameLine(0, 6);
                if (ImGui.Button("Open Target"))
                    OpenFolder(_shaderTargetDir, createIfMissing: false);
            }

            ImGui.Unindent(6f);
            ImGui.Spacing();
        }

        // ====================================================================
        //  1. STARTUP & GPOSE AUTOMATION
        // ====================================================================
        if (ImGui.CollapsingHeader("Startup & GPose Automation", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent(6f);

            bool autoOpen = cfg.AutoOpenInGpose;
            if (ImGui.Checkbox("Auto-Open Helesthetic Studio when entering /gpose", ref autoOpen))
            {
                cfg.AutoOpenInGpose = autoOpen;
                dirty = true;
            }

            bool autoClose = cfg.AutoCloseOnExitGpose;
            if (ImGui.Checkbox("Auto-Close Helesthetic Studio when exiting /gpose", ref autoClose))
            {
                cfg.AutoCloseOnExitGpose = autoClose;
                dirty = true;
            }

            bool rememberStates = cfg.RememberModuleStates;
            if (ImGui.Checkbox("Remember module ON/OFF & GPose-Only states across sessions", ref rememberStates))
            {
                cfg.RememberModuleStates = rememberStates;
                dirty = true;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Restores your Light, SSGI, DoF, and Color toggles automatically when you relaunch FFXIV.");

            ImGui.Spacing();
            int startWs = Math.Clamp(cfg.StartupWorkspace, 0, StartupWorkspaceOptions.Length - 1);
            ImGui.SetNextItemWidth(250f);
            if (ImGui.Combo("Startup Workspace", ref startWs, StartupWorkspaceOptions, StartupWorkspaceOptions.Length))
            {
                cfg.StartupWorkspace = startWs;
                dirty = true;
            }

            // Auto-Load Full-Scene Presets (Gameplay & GPose)
            string[] presetNames = BuildPresetComboList(sceneFiles);

            int gpIdx = FindPresetIndex(presetNames, cfg.AutoLoadGameplayPreset);
            ImGui.SetNextItemWidth(250f);
            if (ImGui.Combo("Auto-Load Full Scene (Startup)", ref gpIdx, presetNames, presetNames.Length))
            {
                cfg.AutoLoadGameplayPreset = gpIdx == 0 ? string.Empty : presetNames[gpIdx];
                dirty = true;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Automatically loads this Full Scene preset once when Helesthetic Studio starts.");

            int gposeIdx = FindPresetIndex(presetNames, cfg.AutoLoadGposePreset);
            ImGui.SetNextItemWidth(250f);
            if (ImGui.Combo("Auto-Load Full Scene (Enter GPose)", ref gposeIdx, presetNames, presetNames.Length))
            {
                cfg.AutoLoadGposePreset = gposeIdx == 0 ? string.Empty : presetNames[gposeIdx];
                dirty = true;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Automatically loads this Full Scene preset whenever you enter /gpose.");

            ImGui.Unindent(6f);
            ImGui.Spacing();
        }

        // ====================================================================
        //  2. INTERFACE & 3D GIZMO
        // ====================================================================
        if (ImGui.CollapsingHeader("Interface & 3D Gizmo", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent(6f);

            float bgPct = Math.Clamp(cfg.WindowBgAlpha, 0.35f, 1.00f) * 100f;
            ImGui.SetNextItemWidth(220f);
            if (ImGui.SliderFloat("Window Opacity", ref bgPct, 35f, 100f, "%.0f%%", ImGuiSliderFlags.None))
            {
                cfg.WindowBgAlpha = Math.Clamp(bgPct / 100f, 0.35f, 1.00f);
                dirty = true;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Lower opacity makes it easier to frame your character behind the Studio window.");

            bool keepGpose = cfg.KeepVisibleInGpose;
            if (ImGui.Checkbox("Keep Studio visible inside GPose", ref keepGpose))
            {
                cfg.KeepVisibleInGpose = keepGpose;
                applyRuntimeUiSettings();
                dirty = true;
            }

            bool hideGameUi = cfg.HideWithGameUi;
            if (ImGui.Checkbox("Hide Studio when Game UI is hidden (Scroll Lock)", ref hideGameUi))
            {
                cfg.HideWithGameUi = hideGameUi;
                applyRuntimeUiSettings();
                dirty = true;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Recommended ON: pressing Scroll Lock cleanly hides Helesthetic Studio for screenshots.");

            ImGui.Spacing();
            float gzScale = Math.Clamp(cfg.GizmoScale, 0.50f, 1.75f);
            ImGui.SetNextItemWidth(220f);
            if (ImGui.SliderFloat("3D ImGuizmo Scale", ref gzScale, 0.50f, 1.75f, "%.2fx"))
            {
                cfg.GizmoScale = gzScale;
                dirty = true;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Adjusts the screen size of 3D light move arrows (helpful for 1080p vs 1440p / 4K monitors).");

            bool autoHideGz = cfg.AutoHideGizmosOutsideLighting;
            if (ImGui.Checkbox("Auto-hide 3D Gizmos when outside Lighting & GI tab", ref autoHideGz))
            {
                cfg.AutoHideGizmosOutsideLighting = autoHideGz;
                dirty = true;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Keeps your viewport clean while grading in Camera & Color or browsing the Hub.");

            ImGui.Unindent(6f);
            ImGui.Spacing();
        }

        // ====================================================================
        //  3. DEFAULT MODULE GUARDS & WORKFLOW
        // ====================================================================
        if (ImGui.CollapsingHeader("Default Module Guards & Workflow", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent(6f);

            ImGui.TextColored(hdrMint, "Default GPose-Only Guards (0% Gameplay GPU Cost):");
            bool defSsgi = cfg.DefaultSsgiGposeOnly;
            if (ImGui.Checkbox("SSGI GPose-Only##def", ref defSsgi)) { cfg.DefaultSsgiGposeOnly = defSsgi; dirty = true; }
            ImGui.SameLine(0, 14);
            bool defDof = cfg.DefaultDofGposeOnly;
            if (ImGui.Checkbox("DoF GPose-Only##def", ref defDof)) { cfg.DefaultDofGposeOnly = defDof; dirty = true; }
            ImGui.SameLine(0, 14);
            bool defCol = cfg.DefaultColorGposeOnly;
            if (ImGui.Checkbox("Color GPose-Only##def", ref defCol)) { cfg.DefaultColorGposeOnly = defCol; dirty = true; }

            ImGui.Spacing();
            int spawnAnchor = Math.Clamp(cfg.DefaultSpawnAnchorMode, 0, SpawnAnchorOptions.Length - 1);
            ImGui.SetNextItemWidth(280f);
            if (ImGui.Combo("Default Light Spawn Anchor", ref spawnAnchor, SpawnAnchorOptions, SpawnAnchorOptions.Length))
            {
                cfg.DefaultSpawnAnchorMode = spawnAnchor;
                dirty = true;
            }

            bool defSyncLens = cfg.DefaultAutoSyncLens;
            if (ImGui.Checkbox("Auto-Sync Sensor & Lens when changing Camera ISP (Default)", ref defSyncLens))
            {
                cfg.DefaultAutoSyncLens = defSyncLens;
                dirty = true;
            }

            bool autoEnable = cfg.AutoEnableShadersOnToggle;
            if (ImGui.Checkbox("Auto-enable ReShade shader when toggling a module ON", ref autoEnable))
            {
                cfg.AutoEnableShadersOnToggle = autoEnable;
                dirty = true;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("If a Helesthetic shader is currently OFF in ReShade, turning its toggle ON here will auto-enable it via Bridge.");

            ImGui.Spacing();
            if (ImGui.Button("Apply These Defaults to Current Session"))
            {
                applyModuleDefaultsNow();
                _toast = "Applied default guards & spawn anchor to current session.";
            }

            ImGui.Unindent(6f);
            ImGui.Spacing();
        }

        // ====================================================================
        //  4. BRIDGE DIAGNOSTICS & QUICK FOLDERS
        // ====================================================================
        if (ImGui.CollapsingHeader("Bridge Diagnostics & Quick Folders", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent(6f);

            ImGui.TextColored(hdrCyan, "Live Quad-Channel Telemetry:");
            Vector4 colGreen = new(0.25f, 0.95f, 0.55f, 1f);
            Vector4 colAmber = new(1.00f, 0.78f, 0.22f, 1f);
            Vector4 colRed   = new(1.00f, 0.42f, 0.35f, 1f);

            ImGui.Bullet();
            ImGui.TextUnformatted("Bridge Add-on:");
            ImGui.SameLine(0, 5);
            if (bridgeVersion > 0)
                ImGui.TextColored(colGreen, $"v{bridgeVersion / 10000}.{(bridgeVersion / 100) % 100}.{bridgeVersion % 100}");
            else
                ImGui.TextColored(colRed, "Not Detected");

            ImGui.Bullet();
            ImGui.TextUnformatted("Ch 1 StudioLight:");
            ImGui.SameLine(0, 5);
            DrawColoredStatus(FormatLightStatus(lightStatus), GetLightStatusColor(lightStatus, colGreen, colAmber, colRed));
            ImGui.SameLine(0, 10); ImGui.TextDisabled("|"); ImGui.SameLine(0, 10);
            ImGui.TextUnformatted("Ch 4 SSGI:");
            ImGui.SameLine(0, 5);
            DrawColoredStatus(FormatLightStatus(ssgiStatus), GetLightStatusColor(ssgiStatus, colGreen, colAmber, colRed));

            ImGui.Bullet();
            ImGui.TextUnformatted("Ch 2 ColorStudio:");
            ImGui.SameLine(0, 5);
            DrawColoredStatus(FormatColorStatus(colorStatus), GetColorStatusColor(colorStatus, colGreen, colAmber, colRed));
            ImGui.SameLine(0, 10); ImGui.TextDisabled("|"); ImGui.SameLine(0, 10);
            ImGui.TextUnformatted("Ch 3 OpticsDOF:");
            ImGui.SameLine(0, 5);
            DrawColoredStatus(FormatColorStatus(opticsStatus), GetColorStatusColor(opticsStatus, colGreen, colAmber, colRed));

            if (cam.HasCamera)
            {
                float cleanRoll = MathF.Abs(cam.RollDeg) < 0.05f ? 0f : cam.RollDeg;
                ImGui.Bullet();
                ImGui.TextUnformatted("Camera:");
                ImGui.SameLine(0, 5);
                ImGui.TextColored(colGreen, $"Live ({cam.BasisSource})");
                ImGui.SameLine(0, 6);
                ImGui.TextUnformatted($"| FOV: {cam.FovDeg:F1}° | Roll: {cleanRoll:F1}°");

                string trackInfo = cam.HasTargetTrack
                    ? $"{cam.TrackedSubjectName} ({(cam.TrackedUsingHeadBone ? "3D Head Bone j_kao" : "Actor Fallback")}, {cam.TrackedDistanceMeters:F2}m)"
                    : "No target locked";
                ImGui.BulletText($"3D Eye-AF Tracker: {trackInfo}");
            }
            else
            {
                ImGui.BulletText("Camera: Waiting for active FFXIV scene camera...");
            }

            ImGui.Spacing();
            if (ImGui.Button("1-Click Enable All Helesthetic Shaders"))
            {
                enableAllShaders();
                _toast = "Sent 1-Click Enable signal to all 4 Bridge channels.";
            }

            ImGui.Spacing();
            ImGui.TextColored(hdrAmber, "Quick Open Preset & Config Folders:");
            if (ImGui.Button("Full Scenes")) OpenFolder(scenePresetDir);
            ImGui.SameLine(0, 6);
            if (ImGui.Button("Lighting Presets")) OpenFolder(lightPresetDir);
            ImGui.SameLine(0, 6);
            if (ImGui.Button("Color Presets")) OpenFolder(colorPresetDir);
            ImGui.SameLine(0, 6);
            if (ImGui.Button("Config Root")) OpenFolder(configRoot);

            ImGui.Unindent(6f);
            ImGui.Spacing();
        }

        // ====================================================================
        //  5. MAINTENANCE
        // ====================================================================
        ImGui.Separator();
        ImGui.Spacing();

        double now = ImGui.GetTime();
        if (now < _confirmResetUntil)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.68f, 0.18f, 0.18f, 1f));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.82f, 0.24f, 0.24f, 1f));
            if (ImGui.Button("Confirm Reset Settings to Defaults?"))
            {
                cfg.ResetToDefaults();
                applyRuntimeUiSettings();
                applyModuleDefaultsNow();
                saveConfig();
                _confirmResetUntil = 0;
                _toast = "All Studio settings reset to factory defaults.";
            }
            ImGui.PopStyleColor(2);
            ImGui.SameLine();
            if (ImGui.Button("Cancel")) _confirmResetUntil = 0;
        }
        else
        {
            if (ImGui.Button("Reset Settings to Factory Defaults"))
                _confirmResetUntil = now + 5.0;
        }

        if (!string.IsNullOrEmpty(_toast))
        {
            ImGui.Spacing();
            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.45f, 0.88f, 1f, 1f));
            ImGui.TextUnformatted(_toast);
            ImGui.PopStyleColor();
        }

        if (dirty)
            saveConfig();

        ImGui.EndChild();
    }

    private static string[] BuildPresetComboList(string[] sceneFiles)
    {
        var list = new string[sceneFiles.Length + 1];
        list[0] = "(None)";
        for (int i = 0; i < sceneFiles.Length; i++)
            list[i + 1] = Path.GetFileNameWithoutExtension(sceneFiles[i]);
        return list;
    }

    private static int FindPresetIndex(string[] list, string savedName)
    {
        if (string.IsNullOrWhiteSpace(savedName)) return 0;
        for (int i = 1; i < list.Length; i++)
        {
            if (string.Equals(list[i], savedName, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return 0;
    }

    private static void DrawColoredStatus(string text, Vector4 color)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextUnformatted(text);
        ImGui.PopStyleColor();
    }

    private static Vector4 GetLightStatusColor(ShaderConnectionStatus s, Vector4 green, Vector4 amber, Vector4 red) => s switch
    {
        ShaderConnectionStatus.ShaderEnabled     => green,
        ShaderConnectionStatus.ShaderDisabled    => amber,
        ShaderConnectionStatus.ReshadeEffectsOff => amber,
        _                                        => red,
    };

    private static Vector4 GetColorStatusColor(ColorConnectionStatus s, Vector4 green, Vector4 amber, Vector4 red) => s switch
    {
        ColorConnectionStatus.ConnectedAndEnabled => green,
        ColorConnectionStatus.ShaderDisabled      => amber,
        ColorConnectionStatus.ReShadeEffectsOff   => amber,
        _                                         => red,
    };

    private static string FormatLightStatus(ShaderConnectionStatus s) => s switch
    {
        ShaderConnectionStatus.ShaderEnabled      => "ENABLED",
        ShaderConnectionStatus.ShaderDisabled     => "OFF (Click to Enable)",
        ShaderConnectionStatus.ReshadeEffectsOff  => "ReShade Global OFF",
        ShaderConnectionStatus.ShaderNotInstalled => "Not Loaded",
        _                                         => "Bridge Missing",
    };

    private static string FormatColorStatus(ColorConnectionStatus s) => s switch
    {
        ColorConnectionStatus.ConnectedAndEnabled => "ENABLED",
        ColorConnectionStatus.ShaderDisabled      => "OFF (Click to Enable)",
        ColorConnectionStatus.ReShadeEffectsOff   => "ReShade Global OFF",
        ColorConnectionStatus.ShaderNotFound      => "Not Loaded",
        _                                         => "Bridge Missing",
    };

    private void OpenFolder(string dir, bool createIfMissing = true)
    {
        if (!SafeShellHelper.TryOpenDirectory(dir, createIfMissing, out string err))
            _toast = $"Could not open folder: {err}";
    }
}
