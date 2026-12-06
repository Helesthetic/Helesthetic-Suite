using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;

namespace HelestheticStudio.UI;

/// <summary>
/// Live 90-Degree Rotated Vertical Previewer & Composition Guide controller + fallback ImGui overlay.
/// Primary path: Drives Helesthetic_VerticalPreview.fx via Bridge Channel 6 (real-time GPU 90-degree upright
/// rotation like GShade VerticalPreviewer.fx, with native `enabled_in_screenshot = false` for 100% clean screenshots).
/// Fallback path: When the GPU shader is not loaded or ReShade is OFF, draws a clean ImGui crop/guide overlay
/// that auto-hides on Photo Mode or GShade/ReShade KeyScreenshot hotkey (e.g. Shift + Numpad +).
/// </summary>
public sealed class VerticalPreviewerOverlay : IDisposable
{
    private const int VkShift   = 0x10;
    private const int VkControl = 0x11;
    private const int VkMenu    = 0x12; // Alt

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private static readonly string[] RotationLabels =
    [
        "Auto (Follow Camera Roll)",
        "+90° CW  (Ktisis +90° Roll)",
        "-90° CCW (Ktisis -90° Roll)",
        "0°       (Crop Overlay Only)",
    ];

    private static readonly string[] AspectLabels =
    [
        "Full Rotated / 9:16 (Vertical)",
        "4:5   (Instagram Portrait)",
        "2:3   (Classic 35mm Portrait)",
        "3:4   (Medium Format Portrait)",
        "1:1   (Square)",
        "21:9  (Cinematic Ultrawide)",
        "Custom Aspect Ratio",
    ];

    private static readonly string[] GuideLabels =
    [
        "None",
        "Rule of Thirds (3x3)",
        "Golden Ratio (Phi)",
        "Center Crosshair",
        "Diagonals",
        "Thirds + Center",
        "Safe Zone (90%)",
    ];

    private static readonly string[] GuideScopeLabels =
    [
        "Inside Frame Only",
        "Full Screen Width (GShade Style)",
    ];

    private static readonly (string Name, int Vk)[] CommonScreenshotKeys =
    [
        ("Numpad +",     0x6B),
        ("PrintScreen",  0x2C),
        ("F12",          0x7B),
        ("F11",          0x7A),
        ("F10",          0x79),
        ("F9",           0x78),
        ("Insert",       0x2D),
        ("Home",         0x24),
        ("Scroll Lock",  0x91),
        ("Pause",        0x13),
        ("Numpad *",     0x6A),
        ("Numpad -",     0x6D),
    ];

    private int _detectedVk = 0x6B; // Default fallback: Shift + Numpad +
    private bool _detectedCtrl = false;
    private bool _detectedShift = true;
    private bool _detectedAlt = false;
    private string _detectedSource = "Default fallback (Shift + Numpad +)";

    private long _hiddenUntilMs = 0;
    private bool _isRecordingKey = false;
    private long _recordTimeoutMs = 0;
    private readonly ScreenshotAutoCropper _autoCropper;

    public VerticalPreviewerOverlay(string reshadeBasePath)
    {
        DetectScreenshotKey(reshadeBasePath);
        _autoCropper = new ScreenshotAutoCropper(reshadeBasePath);
    }

    public void SyncAutoCropper(StudioConfig cfg, SharedCameraTracker cam, bool inGpose)
    {
        bool active = cfg.VerticalPreviewEnabled && (!cfg.VerticalPreviewGposeOnly || inGpose);
        bool shouldWatch = active && cfg.VerticalPreviewAutoCrop;
        int effRot = ResolveEffectiveRotationMode(cfg, cam);
        float targetAr = ComputeShaderTargetAspect(cfg, effRot);
        string watchDir = _autoCropper.ResolveEffectiveWatchDir(cfg);
        _autoCropper.SyncState(
            shouldWatch,
            watchDir,
            cfg.VerticalPreviewAutoCropOverwrite,
            effRot,
            targetAr,
            cfg.VerticalPreviewOffsetX);
    }

    public void Dispose()
    {
        _autoCropper.Dispose();
    }

    public int ResolveEffectiveRotationMode(StudioConfig cfg, SharedCameraTracker cam)
    {
        switch (cfg.VerticalPreviewRotationMode)
        {
            case 1: return 1; // +90 CW
            case 2: return 2; // -90 CCW
            case 3: return 0; // 0 deg Crop Only
            default:          // 0 = Auto (Follow live FFXIV Camera Roll!)
                if (!cam.HasCamera)
                    return 1; // Safe default if camera not read yet
                if (cam.CamRight.Y < -0.55f)
                    return 1; // World +Y is on screen LEFT (Ktisis +90° Roll) -> rotate +90° CW upright!
                if (cam.CamRight.Y > 0.55f)
                    return 2; // World +Y is on screen RIGHT (Ktisis -90° Roll) -> rotate -90° CCW upright!
                return 0;     // Camera is upright -> 0° Crop Only
        }
    }

    public float ComputeShaderTargetAspect(StudioConfig cfg, int effectiveRotMode)
    {
        // When rotated and set to "Full Rotated / 9:16", pass 0 so shader uses exact BUFFER_HEIGHT / BUFFER_WIDTH
        if (cfg.VerticalPreviewAspectMode == 0 && effectiveRotMode != 0)
            return 0f;
        return GetAspectRatio(cfg);
    }

    public void DetectScreenshotKey(string reshadeBasePath)
    {
        _detectedVk = 0x6B;
        _detectedCtrl = false;
        _detectedShift = true;
        _detectedAlt = false;
        _detectedSource = "Default fallback (Shift + Numpad +)";

        if (string.IsNullOrWhiteSpace(reshadeBasePath) || !Directory.Exists(reshadeBasePath))
            return;

        string[] iniNames = ["GShade.ini", "ReShade.ini"];
        foreach (string iniName in iniNames)
        {
            string iniPath = Path.Combine(reshadeBasePath, iniName);
            if (!File.Exists(iniPath))
                continue;

            try
            {
                bool inInputSection = false;
                foreach (string rawLine in File.ReadLines(iniPath))
                {
                    string line = rawLine.Trim();
                    if (line.Length == 0 || line[0] == ';' || line[0] == '#')
                        continue;

                    if (line[0] == '[' && line[^1] == ']')
                    {
                        inInputSection = line.Equals("[INPUT]", StringComparison.OrdinalIgnoreCase);
                        continue;
                    }

                    if (!inInputSection || !line.StartsWith("KeyScreenshot=", StringComparison.OrdinalIgnoreCase))
                        continue;

                    string val = line["KeyScreenshot=".Length..].Trim();
                    string[] parts = val.Split(',', StringSplitOptions.TrimEntries);
                    if (parts.Length >= 1 && int.TryParse(parts[0], out int vk) && vk > 0 && vk <= 255)
                    {
                        _detectedVk = vk;
                        _detectedCtrl  = parts.Length >= 2 && parts[1] == "1";
                        _detectedShift = parts.Length >= 3 && parts[2] == "1";
                        _detectedAlt   = parts.Length >= 4 && parts[3] == "1";
                        _detectedSource = $"Auto-detected from {iniName}";
                        return;
                    }
                }
            }
            catch { }
        }
    }

    public string FormatActiveHotkey(StudioConfig cfg)
    {
        GetActiveHotkey(cfg, out int vk, out bool ctrl, out bool shift, out bool alt);
        return FormatKeyCombo(vk, ctrl, shift, alt);
    }

    public void GetActiveHotkey(StudioConfig cfg, out int vk, out bool ctrl, out bool shift, out bool alt)
    {
        if (cfg.VerticalPreviewUseCustomKey)
        {
            vk    = cfg.VerticalPreviewKeyVk;
            ctrl  = cfg.VerticalPreviewKeyCtrl;
            shift = cfg.VerticalPreviewKeyShift;
            alt   = cfg.VerticalPreviewKeyAlt;
        }
        else
        {
            vk    = _detectedVk;
            ctrl  = _detectedCtrl;
            shift = _detectedShift;
            alt   = _detectedAlt;
        }
    }

    /// <summary>
    /// Fallback ImGui crop/guide overlay — only draws when the GPU shader (Helesthetic_VerticalPreview.fx)
    /// is NOT currently active (e.g. before installing the shader or while ReShade is OFF).
    /// </summary>
    public void DrawFallbackOverlay(StudioConfig cfg, bool inGpose, bool hideForPhotoMode, bool gpuShaderLive)
    {
        if (gpuShaderLive)
            return; // GPU shader handles rotated image + guides + native enabled_in_screenshot = false!
        if (!cfg.VerticalPreviewEnabled)
            return;
        if (cfg.VerticalPreviewGposeOnly && !inGpose)
            return;
        if (hideForPhotoMode)
            return;

        long nowMs = Environment.TickCount64;
        if (cfg.VerticalPreviewAutoHideOnScreenshot && !_isRecordingKey)
        {
            GetActiveHotkey(cfg, out int vk, out bool reqCtrl, out bool reqShift, out bool reqAlt);
            if (vk > 0 && IsKeyComboTriggered(vk, reqCtrl, reqShift, reqAlt))
            {
                int dur = Math.Clamp(cfg.VerticalPreviewHideDurationMs, 250, 3000);
                _hiddenUntilMs = nowMs + dur;
            }
        }
        if (nowMs < _hiddenUntilMs)
            return;

        var vp = ImGui.GetMainViewport();
        Vector2 vpPos = vp.Pos;
        Vector2 vpSize = vp.Size;
        if (vpSize.X < 64f || vpSize.Y < 64f)
            return;

        // ImGui fallback is always 0-deg Crop Overlay (1:1 unscaled screen), so lock guide frame to full height/width
        float scale = 1.0f;
        float targetAspect = GetAspectRatio(cfg);
        float screenAspect = vpSize.X / vpSize.Y;

        float frameW, frameH;
        if (targetAspect < screenAspect)
        {
            frameH = vpSize.Y * scale;
            frameW = MathF.Min(vpSize.X * scale, frameH * targetAspect);
        }
        else
        {
            frameW = vpSize.X * scale;
            frameH = MathF.Min(vpSize.Y * scale, frameW / MathF.Max(targetAspect, 0.1f));
        }

        float freeX = MathF.Max(0f, vpSize.X - frameW);
        float freeY = MathF.Max(0f, vpSize.Y - frameH);
        float offsetNorm = Math.Clamp(cfg.VerticalPreviewOffsetX, -1f, 1f);

        float fx0 = MathF.Round(vpPos.X + freeX * (0.5f + 0.5f * offsetNorm));
        float fy0 = MathF.Round(vpPos.Y + freeY * 0.5f);
        float fx1 = MathF.Round(fx0 + frameW);
        float fy1 = MathF.Round(fy0 + frameH);

        var dl = ImGui.GetBackgroundDrawList();

        float maskAlpha = Math.Clamp(cfg.VerticalPreviewMaskOpacity, 0f, 1f);
        if (maskAlpha > 0.005f)
        {
            uint maskCol = U32(0.02f, 0.02f, 0.03f, maskAlpha);
            if (fx0 > vpPos.X)
                dl.AddRectFilled(vpPos, new Vector2(fx0, vpPos.Y + vpSize.Y), maskCol);
            if (fx1 < vpPos.X + vpSize.X)
                dl.AddRectFilled(new Vector2(fx1, vpPos.Y), vpPos + vpSize, maskCol);
            if (fy0 > vpPos.Y)
                dl.AddRectFilled(new Vector2(fx0, vpPos.Y), new Vector2(fx1, fy0), maskCol);
            if (fy1 < vpPos.Y + vpSize.Y)
                dl.AddRectFilled(new Vector2(fx0, fy1), new Vector2(fx1, vpPos.Y + vpSize.Y), maskCol);
        }

        float guideAlpha = Math.Clamp(cfg.VerticalPreviewGuideOpacity, 0f, 1f);
        if (cfg.VerticalPreviewGuideMode > 0 && guideAlpha > 0.01f)
        {
            uint gCol = U32(1.0f, 1.0f, 1.0f, guideAlpha);
            uint gSub = U32(0.45f, 0.88f, 1.0f, guideAlpha * 0.85f);
            float w = fx1 - fx0;
            float h = fy1 - fy0;
            float cx = fx0 + w * 0.5f;
            float cy = fy0 + h * 0.5f;
            float hx0 = cfg.VerticalPreviewGuideScope == 1 ? vpPos.X : fx0;
            float hx1 = cfg.VerticalPreviewGuideScope == 1 ? (vpPos.X + vpSize.X) : fx1;

            switch (cfg.VerticalPreviewGuideMode)
            {
                case 1:
                    DrawThirdsGrid(dl, fx0, fy0, fx1, fy1, hx0, hx1, gCol);
                    break;
                case 2:
                    DrawGoldenGrid(dl, fx0, fy0, fx1, fy1, hx0, hx1, gCol);
                    break;
                case 3:
                    dl.AddLine(new Vector2(cx, fy0), new Vector2(cx, fy1), gCol, 1f);
                    dl.AddLine(new Vector2(hx0, cy), new Vector2(hx1, cy), gCol, 1f);
                    dl.AddCircle(new Vector2(cx, cy), 10f, gSub, 24, 1.1f);
                    break;
                case 4:
                    dl.AddLine(new Vector2(fx0, fy0), new Vector2(fx1, fy1), gCol, 1f);
                    dl.AddLine(new Vector2(fx1, fy0), new Vector2(fx0, fy1), gCol, 1f);
                    break;
                case 5:
                    DrawThirdsGrid(dl, fx0, fy0, fx1, fy1, hx0, hx1, gCol);
                    dl.AddLine(new Vector2(cx - 12f, cy), new Vector2(cx + 12f, cy), gSub, 1.2f);
                    dl.AddLine(new Vector2(cx, cy - 12f), new Vector2(cx, cy + 12f), gSub, 1.2f);
                    break;
                case 6:
                    float mx = w * 0.05f;
                    float my = h * 0.05f;
                    dl.AddRect(new Vector2(fx0 + mx, fy0 + my), new Vector2(fx1 - mx, fy1 - my), gCol, 0f, ImDrawFlags.None, 1f);
                    break;
            }
        }

        float borderAlpha = Math.Clamp(cfg.VerticalPreviewBorderOpacity, 0f, 1f);
        if (borderAlpha > 0.01f)
        {
            uint borderCol = U32(0.88f, 0.94f, 1.00f, borderAlpha * 0.75f);
            dl.AddRect(new Vector2(fx0, fy0), new Vector2(fx1, fy1), borderCol, 0f, ImDrawFlags.None, 1.2f);
        }
    }

    public void DrawControls(
        StudioConfig cfg,
        Action saveConfig,
        string reshadeBasePath,
        SharedCameraTracker cam,
        ShaderConnectionStatus vpStatus,
        uint bridgeVersion,
        Action onEnableShader,
        Action onOpenSettings,
        bool compact)
    {
        bool dirty = false;
        float itemW = compact ? 195f : 240f;

        Vector4 colG = new(0.25f, 0.95f, 0.55f, 1f);
        Vector4 colA = new(1.00f, 0.78f, 0.22f, 1f);
        Vector4 colC = new(0.38f, 0.88f, 1.00f, 1f);

        // Live GPU Rotation Status Banner
        if (bridgeVersion < 10303u)
        {
            ImGui.TextColored(colA, $"Fallback ImGui Mode (Bridge {EmbeddedBridgeLoader.FormatVersion(bridgeVersion)})");
            ImGui.TextDisabled("Restart FFXIV once to load Bridge v1.3.3 for live 90° GPU rotation.");
        }
        else if (vpStatus == ShaderConnectionStatus.ShaderEnabled)
        {
            int effRot = ResolveEffectiveRotationMode(cfg, cam);
            string rotTag = effRot switch { 1 => "+90° CW Upright", 2 => "-90° CCW Upright", _ => "0° Crop Only" };
            ImGui.TextColored(colG, $"Live GPU Preview Ready • {rotTag}");
            ImGui.TextDisabled("Native enabled_in_screenshot = false (100% hidden in screenshots).");
        }
        else if (vpStatus == ShaderConnectionStatus.ShaderDisabled)
        {
            ImGui.TextColored(colA, "Helesthetic_VerticalPreview.fx is OFF in ReShade.");
            ImGui.SameLine(0, 6);
            if (ImGui.SmallButton("Enable Now##vp_en"))
                onEnableShader();
        }
        else if (vpStatus == ShaderConnectionStatus.ReshadeEffectsOff)
        {
            ImGui.TextColored(colA, "ReShade Global Effects OFF (using ImGui fallback).");
            ImGui.SameLine(0, 6);
            if (ImGui.SmallButton("Enable ReShade##vp_rs"))
                onEnableShader();
        }
        else
        {
            ImGui.TextColored(colA, "Helesthetic_VerticalPreview.fx not installed/loaded.");
            ImGui.SameLine(0, 6);
            if (ImGui.SmallButton("Install in Settings##vp_inst"))
                onOpenSettings();
            ImGui.TextDisabled("Install Core Shaders + Reload ReShade for live 90° GPU rotation.");
        }

        ImGui.Spacing();

        bool enabled = cfg.VerticalPreviewEnabled;
        if (ImGui.Checkbox("Enable Vertical Previewer", ref enabled))
        {
            cfg.VerticalPreviewEnabled = enabled;
            if (enabled && vpStatus == ShaderConnectionStatus.ShaderDisabled)
                onEnableShader();
            dirty = true;
        }
        ImGui.SameLine(0, 12);
        bool gposeOnly = cfg.VerticalPreviewGposeOnly;
        if (ImGui.Checkbox("GPose Only##vp_gp", ref gposeOnly))
        {
            cfg.VerticalPreviewGposeOnly = gposeOnly;
            dirty = true;
        }

        int rotMode = Math.Clamp(cfg.VerticalPreviewRotationMode, 0, RotationLabels.Length - 1);
        ImGui.SetNextItemWidth(itemW);
        if (ImGui.Combo("Rotation##vp_rot", ref rotMode, RotationLabels, RotationLabels.Length))
        {
            cfg.VerticalPreviewRotationMode = rotMode;
            dirty = true;
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Auto detects your live FFXIV Camera Roll (e.g. Ktisis +90° / -90°)\nand automatically rotates the preview upright like GShade VerticalPreviewer.");

        int aspectMode = Math.Clamp(cfg.VerticalPreviewAspectMode, 0, AspectLabels.Length - 1);
        ImGui.SetNextItemWidth(itemW);
        if (ImGui.Combo("Aspect Ratio##vp_ar", ref aspectMode, AspectLabels, AspectLabels.Length))
        {
            cfg.VerticalPreviewAspectMode = aspectMode;
            dirty = true;
        }

        if (aspectMode == 6)
        {
            float customAr = cfg.VerticalPreviewCustomAspect;
            ImGui.SetNextItemWidth(itemW);
            if (ImGui.SliderFloat("Custom W / H##vp_car", ref customAr, 0.35f, 2.50f, "%.3f"))
            {
                cfg.VerticalPreviewCustomAspect = Math.Clamp(customAr, 0.35f, 2.50f);
                dirty = true;
            }
        }

        int guideMode = Math.Clamp(cfg.VerticalPreviewGuideMode, 0, GuideLabels.Length - 1);
        ImGui.SetNextItemWidth(itemW);
        if (ImGui.Combo("Composition Guide##vp_gm", ref guideMode, GuideLabels, GuideLabels.Length))
        {
            cfg.VerticalPreviewGuideMode = guideMode;
            dirty = true;
        }

        if (guideMode > 0)
        {
            int guideScope = Math.Clamp(cfg.VerticalPreviewGuideScope, 0, GuideScopeLabels.Length - 1);
            ImGui.SetNextItemWidth(itemW);
            if (ImGui.Combo("Guide Lines##vp_gs", ref guideScope, GuideScopeLabels, GuideScopeLabels.Length))
            {
                cfg.VerticalPreviewGuideScope = guideScope;
                dirty = true;
            }
        }

        float sideDim = cfg.VerticalPreviewMaskOpacity * 100f;
        ImGui.SetNextItemWidth(itemW);
        if (ImGui.SliderFloat("Side Dimming##vp_mo", ref sideDim, 0f, 100f, "%.0f%%"))
        {
            cfg.VerticalPreviewMaskOpacity = Math.Clamp(sideDim / 100f, 0f, 1f);
            dirty = true;
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("0% = clear sideways background like GShade default\n35% = subtle focus dim\n100% = solid black bars.");

        int effRotForScale = ResolveEffectiveRotationMode(cfg, cam);
        bool isCropOnly = effRotForScale == 0;
        ImGui.BeginDisabled(isCropOnly);
        float prevScale = (isCropOnly ? 1.0f : cfg.VerticalPreviewScale) * 100f;
        ImGui.SetNextItemWidth(itemW);
        if (ImGui.SliderFloat("Preview Scale##vp_sc", ref prevScale, 50f, 100f, "%.0f%%"))
        {
            cfg.VerticalPreviewScale = Math.Clamp(prevScale / 100f, 0.50f, 1.0f);
            dirty = true;
        }
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled) && isCropOnly)
            ImGui.SetTooltip("0° Crop Only mode always locks guide frame to 100% full screen.\nPreview Scale applies when rotated (+90° CW / -90° CCW).");

        float offsetX = cfg.VerticalPreviewOffsetX;
        ImGui.SetNextItemWidth(itemW);
        if (ImGui.SliderFloat("Horizontal Offset##vp_ox", ref offsetX, -1f, 1f, "%+.2f"))
        {
            cfg.VerticalPreviewOffsetX = Math.Clamp(offsetX, -1f, 1f);
            dirty = true;
        }
        if (ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
        {
            cfg.VerticalPreviewOffsetX = 0f;
            dirty = true;
        }

        float borderOp = cfg.VerticalPreviewBorderOpacity * 100f;
        ImGui.SetNextItemWidth(itemW);
        if (ImGui.SliderFloat("Border Opacity##vp_bo", ref borderOp, 0f, 100f, "%.0f%%"))
        {
            cfg.VerticalPreviewBorderOpacity = Math.Clamp(borderOp / 100f, 0f, 1f);
            dirty = true;
        }

        if (guideMode > 0)
        {
            float guideOp = cfg.VerticalPreviewGuideOpacity * 100f;
            ImGui.SetNextItemWidth(itemW);
            if (ImGui.SliderFloat("Guide Opacity##vp_go", ref guideOp, 5f, 100f, "%.0f%%"))
            {
                cfg.VerticalPreviewGuideOpacity = Math.Clamp(guideOp / 100f, 0.05f, 1f);
                dirty = true;
            }
        }

        // --- Lossless Auto-Rotate & Auto-Crop Saved Screenshots ---
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        bool autoCrop = cfg.VerticalPreviewAutoCrop;
        if (ImGui.Checkbox("Auto-Rotate & Auto-Crop Screenshots (Lossless PNG)##vp_ac", ref autoCrop))
        {
            cfg.VerticalPreviewAutoCrop = autoCrop;
            dirty = true;
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Watches your ReShade / GShade screenshot folder while Vertical Previewer is active.\nAutomatically rotates (+90°/-90°) and crops saved screenshots pixel-exact to your selected Aspect Ratio!");

        if (cfg.VerticalPreviewAutoCrop)
        {
            ImGui.Indent(8f);
            int outMode = cfg.VerticalPreviewAutoCropOverwrite ? 1 : 0;
            ImGui.SetNextItemWidth(itemW);
            if (ImGui.Combo("Output Mode##vp_ac_mode", ref outMode,
                "Save to Cropped\\ Subfolder (Keep Original)\0Overwrite Original In-Place (Atomic PNG)\0"))
            {
                cfg.VerticalPreviewAutoCropOverwrite = (outMode == 1);
                dirty = true;
            }

            string curDir = cfg.VerticalPreviewScreenshotDir;
            string effectiveDir = _autoCropper.ResolveEffectiveWatchDir(cfg);
            string dirEdit = string.IsNullOrEmpty(curDir) ? effectiveDir : curDir;
            ImGui.SetNextItemWidth(itemW);
            if (ImGui.InputText("Screenshot Folder##vp_ac_dir", ref dirEdit, 260))
            {
                cfg.VerticalPreviewScreenshotDir = dirEdit.Trim();
                dirty = true;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip($"Folder watched for new ReShade/FFXIV screenshots.\nAuto-detected: {_autoCropper.DetectedSource}");

            if (ImGui.SmallButton("Re-Detect##vp_ac_redet"))
            {
                _autoCropper.DetectScreenshotDir(reshadeBasePath);
                cfg.VerticalPreviewScreenshotDir = string.Empty;
                dirty = true;
            }
            ImGui.SameLine(0, 6);
            string openTarget = !string.IsNullOrEmpty(_autoCropper.LastOutputDir)
                ? _autoCropper.LastOutputDir
                : (cfg.VerticalPreviewAutoCropOverwrite ? effectiveDir : (string.IsNullOrEmpty(effectiveDir) ? string.Empty : Path.Combine(effectiveDir, "Cropped")));
            if (ImGui.SmallButton("Open Output Folder##vp_ac_open") && !string.IsNullOrEmpty(openTarget))
                SafeShellHelper.TryOpenDirectory(openTarget, createIfMissing: true, out _);

            if (_autoCropper.IsWatching)
                ImGui.TextColored(colG, $"● Armed — Watching ({_autoCropper.ProcessedCount} saved)");
            else if (string.IsNullOrEmpty(effectiveDir) || !Directory.Exists(effectiveDir))
                ImGui.TextColored(colA, "● Folder not found — enter your ReShade screenshot path above.");
            else
                ImGui.TextDisabled("● Standby (enable Vertical Previewer in GPose to arm)");

            if (!string.IsNullOrEmpty(_autoCropper.LastStatus))
            {
                ImGui.PushStyleColor(ImGuiCol.Text, _autoCropper.LastStatusIsError ? colA : colC);
                ImGui.TextWrapped(_autoCropper.LastStatus);
                ImGui.PopStyleColor();
            }
            ImGui.Unindent(8f);
        }

        // Fallback ImGui Screenshot Hotkey settings (only needed when GPU shader isn't active)
        if (vpStatus != ShaderConnectionStatus.ShaderEnabled)
        {
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            bool autoHide = cfg.VerticalPreviewAutoHideOnScreenshot;
            if (ImGui.Checkbox("Auto-Hide Fallback on Screenshot Key", ref autoHide))
            {
                cfg.VerticalPreviewAutoHideOnScreenshot = autoHide;
                dirty = true;
            }

            if (autoHide)
            {
                ImGui.Indent(8f);
                ImGui.TextColored(colC, $"Trigger: {FormatActiveHotkey(cfg)}");
                if (!cfg.VerticalPreviewUseCustomKey)
                {
                    ImGui.SameLine(0, 8);
                    if (ImGui.SmallButton("Re-Detect##vp_redetect"))
                        DetectScreenshotKey(reshadeBasePath);
                    ImGui.TextDisabled(_detectedSource);
                }

                bool useCustom = cfg.VerticalPreviewUseCustomKey;
                if (ImGui.Checkbox("Custom Trigger##vp_ck", ref useCustom))
                {
                    cfg.VerticalPreviewUseCustomKey = useCustom;
                    _isRecordingKey = false;
                    dirty = true;
                }

                if (useCustom)
                {
                    bool sh = cfg.VerticalPreviewKeyShift;
                    bool ct = cfg.VerticalPreviewKeyCtrl;
                    bool al = cfg.VerticalPreviewKeyAlt;
                    if (ImGui.Checkbox("Shift##vp_sh", ref sh)) { cfg.VerticalPreviewKeyShift = sh; dirty = true; }
                    ImGui.SameLine(0, 8);
                    if (ImGui.Checkbox("Ctrl##vp_ct", ref ct)) { cfg.VerticalPreviewKeyCtrl = ct; dirty = true; }
                    ImGui.SameLine(0, 8);
                    if (ImGui.Checkbox("Alt##vp_al", ref al)) { cfg.VerticalPreviewKeyAlt = al; dirty = true; }

                    int curIdx = Array.FindIndex(CommonScreenshotKeys, k => k.Vk == cfg.VerticalPreviewKeyVk);
                    string preview = curIdx >= 0 ? CommonScreenshotKeys[curIdx].Name : FormatVkName(cfg.VerticalPreviewKeyVk);
                    ImGui.SetNextItemWidth(130f);
                    if (ImGui.BeginCombo("Key##vp_key", preview))
                    {
                        for (int i = 0; i < CommonScreenshotKeys.Length; i++)
                        {
                            bool sel = CommonScreenshotKeys[i].Vk == cfg.VerticalPreviewKeyVk;
                            if (ImGui.Selectable(CommonScreenshotKeys[i].Name, sel))
                            {
                                cfg.VerticalPreviewKeyVk = CommonScreenshotKeys[i].Vk;
                                dirty = true;
                            }
                        }
                        ImGui.EndCombo();
                    }

                    ImGui.SameLine(0, 6);
                    if (_isRecordingKey)
                    {
                        ImGui.TextColored(colA, "Press key...");
                        if (TryCapturePressedKey(out int capVk, out bool capCtrl, out bool capShift, out bool capAlt))
                        {
                            cfg.VerticalPreviewKeyVk = capVk;
                            cfg.VerticalPreviewKeyCtrl = capCtrl;
                            cfg.VerticalPreviewKeyShift = capShift;
                            cfg.VerticalPreviewKeyAlt = capAlt;
                            _isRecordingKey = false;
                            dirty = true;
                        }
                        else if (Environment.TickCount64 > _recordTimeoutMs)
                        {
                            _isRecordingKey = false;
                        }
                    }
                    else if (ImGui.SmallButton("Record##vp_rec"))
                    {
                        _isRecordingKey = true;
                        _recordTimeoutMs = Environment.TickCount64 + 6000;
                        for (int vk = 0x08; vk <= 0xFE; vk++)
                            _ = GetAsyncKeyState(vk);
                    }
                }
                ImGui.Unindent(8f);
            }
        }

        if (dirty)
            saveConfig();
    }

    private static float GetAspectRatio(StudioConfig cfg) => cfg.VerticalPreviewAspectMode switch
    {
        0 => 9f / 16f,
        1 => 4f / 5f,
        2 => 2f / 3f,
        3 => 3f / 4f,
        4 => 1f,
        5 => 21f / 9f,
        _ => Math.Clamp(cfg.VerticalPreviewCustomAspect, 0.35f, 2.50f),
    };

    private static void DrawThirdsGrid(ImDrawListPtr dl, float x0, float y0, float x1, float y1, float hx0, float hx1, uint col)
    {
        float w = x1 - x0;
        float h = y1 - y0;
        dl.AddLine(new Vector2(x0 + w / 3f, y0), new Vector2(x0 + w / 3f, y1), col, 1f);
        dl.AddLine(new Vector2(x0 + w * 2f / 3f, y0), new Vector2(x0 + w * 2f / 3f, y1), col, 1f);
        dl.AddLine(new Vector2(hx0, y0 + h / 3f), new Vector2(hx1, y0 + h / 3f), col, 1f);
        dl.AddLine(new Vector2(hx0, y0 + h * 2f / 3f), new Vector2(hx1, y0 + h * 2f / 3f), col, 1f);
    }

    private static void DrawGoldenGrid(ImDrawListPtr dl, float x0, float y0, float x1, float y1, float hx0, float hx1, uint col)
    {
        const float a = 0.381966f;
        const float b = 0.618034f;
        float w = x1 - x0;
        float h = y1 - y0;
        dl.AddLine(new Vector2(x0 + w * a, y0), new Vector2(x0 + w * a, y1), col, 1f);
        dl.AddLine(new Vector2(x0 + w * b, y0), new Vector2(x0 + w * b, y1), col, 1f);
        dl.AddLine(new Vector2(hx0, y0 + h * a), new Vector2(hx1, y0 + h * a), col, 1f);
        dl.AddLine(new Vector2(hx0, y0 + h * b), new Vector2(hx1, y0 + h * b), col, 1f);
    }

    private static bool IsKeyComboTriggered(int vk, bool reqCtrl, bool reqShift, bool reqAlt)
    {
        if ((GetAsyncKeyState(vk) & 0x8001) == 0)
            return false;

        bool ctrlDown  = (GetAsyncKeyState(VkControl) & 0x8000) != 0;
        bool shiftDown = (GetAsyncKeyState(VkShift)   & 0x8000) != 0;
        bool altDown   = (GetAsyncKeyState(VkMenu)    & 0x8000) != 0;

        return ctrlDown == reqCtrl && shiftDown == reqShift && altDown == reqAlt;
    }

    private static bool TryCapturePressedKey(out int vk, out bool ctrl, out bool shift, out bool alt)
    {
        vk = 0; ctrl = false; shift = false; alt = false;
        for (int code = 0x08; code <= 0xFE; code++)
        {
            if (code is 0x10 or 0x11 or 0x12 or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5)
                continue;
            if ((GetAsyncKeyState(code) & 0x0001) != 0)
            {
                vk    = code;
                ctrl  = (GetAsyncKeyState(VkControl) & 0x8000) != 0;
                shift = (GetAsyncKeyState(VkShift)   & 0x8000) != 0;
                alt   = (GetAsyncKeyState(VkMenu)    & 0x8000) != 0;
                return true;
            }
        }
        return false;
    }

    private static string FormatKeyCombo(int vk, bool ctrl, bool shift, bool alt)
    {
        var parts = new List<string>(4);
        if (ctrl)  parts.Add("Ctrl");
        if (shift) parts.Add("Shift");
        if (alt)   parts.Add("Alt");
        parts.Add(FormatVkName(vk));
        return string.Join(" + ", parts);
    }

    private static string FormatVkName(int vk) => vk switch
    {
        0x6B => "Numpad +",
        0x6A => "Numpad *",
        0x6D => "Numpad -",
        0x6F => "Numpad /",
        0x2C => "PrintScreen",
        0x2D => "Insert",
        0x2E => "Delete",
        0x24 => "Home",
        0x23 => "End",
        0x91 => "Scroll Lock",
        0x13 => "Pause",
        >= 0x70 and <= 0x87 => $"F{vk - 0x6F}",
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        >= 0x60 and <= 0x69 => $"Numpad {vk - 0x60}",
        _ => $"VK 0x{vk:X2}",
    };

    private static uint U32(float r, float g, float b, float a) =>
        ImGui.ColorConvertFloat4ToU32(new Vector4(r, g, b, a));
}
