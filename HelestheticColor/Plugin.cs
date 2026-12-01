using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Command;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using HelestheticColor.UI;
using Newtonsoft.Json;

namespace HelestheticColor;

public sealed class Plugin : IDalamudPlugin
{
    public string Name => "Helesthetic Color Studio";

    private const string CommandMain = "/hcolor";
    private const string CommandAlt  = "/hgrade";

    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly ICommandManager _commandManager;
    private readonly IFramework _framework;
    private readonly IClientState _clientState;
    private readonly IChatGui _chatGui;

    private readonly ColorBridgeIpc _ipc;
    private readonly ColorState _state = new();
    private readonly CameraCatalog _cameraCatalog;
    private readonly CurveEditorWidget _curveEditor = new();

    private readonly string _presetDir;

    private bool _windowOpen = false;
    private ColorConnectionStatus _status = ColorConnectionStatus.BridgeNotInstalled;
    private uint _requestEnableSeq = 0;

    // UI local selections
    private int _activeCurveChannel = 0; // 0=Master, 1=R, 2=G, 3=B
    private string _newPresetName = string.Empty;
    private string _statusToast = string.Empty;
    private string[] _presetFiles = [];

    private static readonly string[] SplitModes = ["Off", "Vertical", "Horizontal", "Diagonal"];
    private static readonly string[] CurveModes = ["Master Only", "RGB Channels Only", "Master + RGB"];
    private static readonly string[] MasterBlendModes =
    [
        "Normal (RGB Linked)",
        "Luminosity Classic (sRGB)",
        "Perceptual Luminosity (Oklab L)",
    ];
    private static readonly string[] TonemapModes =
    [
        "None (Passthrough)",
        "AgX Filmic (Natural Skin & Highlights)",
        "ACES Filmic (Punchy Cinema)",
        "Neutral Highlight Roll-Off",
        "Soft Film Print (Matte & Smooth)",
    ];
    private static readonly string[] HslBandNames =
    [
        "Red / Skin", "Yellow / Gold", "Green / Foliage",
        "Cyan / Water", "Blue / Sky", "Magenta / Purple",
    ];
    private static readonly Vector4[] HslBandColors =
    [
        new(1.00f, 0.42f, 0.42f, 1f),
        new(1.00f, 0.86f, 0.35f, 1f),
        new(0.40f, 0.92f, 0.48f, 1f),
        new(0.35f, 0.88f, 0.96f, 1f),
        new(0.45f, 0.65f, 1.00f, 1f),
        new(0.92f, 0.48f, 0.96f, 1f),
    ];

    public Plugin(
        IDalamudPluginInterface pluginInterface,
        ICommandManager commandManager,
        IFramework framework,
        IClientState clientState,
        IChatGui chatGui)
    {
        _pluginInterface = pluginInterface;
        _commandManager = commandManager;
        _framework = framework;
        _clientState = clientState;
        _chatGui = chatGui;

        _presetDir = Path.Combine(_pluginInterface.ConfigDirectory.FullName, "Presets");
        Directory.CreateDirectory(_presetDir);

        _cameraCatalog = new CameraCatalog();
        _ipc = new ColorBridgeIpc();

        // Start cleanly disabled (zero visual change until user explicitly toggles Enable)
        _state.GradingEnabled = false;
        RefreshPresetList();

        _commandManager.AddHandler(CommandMain, new CommandInfo(OnCommand)
        {
            HelpMessage = "Toggle Helesthetic Color Studio v1.0 (Gameplay & GPose)."
        });
        _commandManager.AddHandler(CommandAlt, new CommandInfo(OnCommand)
        {
            HelpMessage = "Toggle Helesthetic Color Studio v1.0 (Gameplay & GPose)."
        });

        _pluginInterface.UiBuilder.DisableGposeUiHide = true;
        _pluginInterface.UiBuilder.DisableUserUiHide = false;
        _pluginInterface.UiBuilder.Draw += OnDraw;
        _pluginInterface.UiBuilder.OpenMainUi += OnOpenUi;
        _pluginInterface.UiBuilder.OpenConfigUi += OnOpenUi;
        _framework.Update += OnFrameworkUpdate;
    }

    private void OnCommand(string command, string args)
    {
        string arg = args.Trim().ToLowerInvariant();
        if (arg == "on" || arg == "enable")
        {
            _state.GradingEnabled = true;
            _chatGui.Print("[HelestheticColor] Grading ENABLED.");
            return;
        }
        if (arg == "off" || arg == "disable")
        {
            _state.GradingEnabled = false;
            _chatGui.Print("[HelestheticColor] Grading DISABLED (Passthrough).");
            return;
        }
        if (arg == "toggle")
        {
            _state.GradingEnabled = !_state.GradingEnabled;
            _chatGui.Print($"[HelestheticColor] Grading {(_state.GradingEnabled ? "ENABLED" : "DISABLED")}.");
            return;
        }

        _windowOpen = !_windowOpen;
    }

    private void OnOpenUi() => _windowOpen = true;

    private void OnFrameworkUpdate(IFramework framework)
    {
        _status = _ipc.PollStatus();
        bool allowedNow = !_state.RestrictToGposeOnly || _clientState.IsGPosing;
        bool active = _state.GradingEnabled && allowedNow;
        _ipc.Publish(_state, active, _requestEnableSeq);
    }

    private void OnDraw()
    {
        if (!_windowOpen)
            return;

        ImGui.SetNextWindowSize(new Vector2(540, 740), ImGuiCond.FirstUseEver);
        if (!ImGui.Begin("Helesthetic Color Studio v1.0  (/hcolor)", ref _windowOpen))
        {
            ImGui.End();
            return;
        }

        DrawTopControlBar();
        DrawBridgeStatusBar();
        DrawActiveSensorIndicator();
        ImGui.Separator();

        if (ImGui.BeginTabBar("HelestheticColorTabs"))
        {
            if (ImGui.BeginTabItem("1. Camera ISP"))
            {
                DrawCameraTab();
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem("2. Tone & Finish"))
            {
                DrawToneTab();
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem("3. Wheels & HSL"))
            {
                DrawWheelsAndHslTab();
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem("4. Curves"))
            {
                DrawCurvesTab();
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem("5. Presets"))
            {
                DrawPresetsTab();
                ImGui.EndTabItem();
            }
            ImGui.EndTabBar();
        }

        ImGui.End();
    }

    // ========================================================================
    //  TOP WORKFLOW & STATUS BARS
    // ========================================================================
    private void DrawTopControlBar()
    {
        bool enabled = _state.GradingEnabled;
        if (enabled)
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.18f, 0.62f, 0.34f, 1f));
        else
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.42f, 0.24f, 0.22f, 1f));

        if (ImGui.Button(enabled ? "Grading: ON  (Click to Disable)" : "Grading: OFF (Click to Enable)", new Vector2(225, 26)))
            _state.GradingEnabled = !enabled;
        ImGui.PopStyleColor();

        ImGui.SameLine();
        bool gposeOnly = _state.RestrictToGposeOnly;
        if (ImGui.Checkbox("GPose Only", ref gposeOnly))
            _state.RestrictToGposeOnly = gposeOnly;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("When checked, grading auto-pauses outside GPose.\nUnchecked = active in both Gameplay & GPose.");

        ImGui.SameLine();
        if (_state.GradingEnabled && _state.RestrictToGposeOnly && !_clientState.IsGPosing)
            ImGui.TextColored(new Vector4(1.0f, 0.78f, 0.25f, 1f), "(Standby)");
        else if (_state.GradingEnabled)
            ImGui.TextColored(new Vector4(0.25f, 0.95f, 0.55f, 1f), _clientState.IsGPosing ? "LIVE (GPose)" : "LIVE");
        else
            ImGui.TextDisabled("PASSTHROUGH");

        // Row 2: Undo / Redo / A-B / Split / Clipping / Reset
        ImGui.BeginDisabled(!_state.CanUndo);
        if (ImGui.Button("Undo")) _state.Undo();
        ImGui.EndDisabled();

        ImGui.SameLine();
        ImGui.BeginDisabled(!_state.CanRedo);
        if (ImGui.Button("Redo")) _state.Redo();
        ImGui.EndDisabled();

        ImGui.SameLine();
        if (ImGui.Button("Store B")) _state.CaptureSnapshotB();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Store current look into Snapshot B for A/B comparison.");

        ImGui.SameLine();
        bool viewingB = _state.ViewingSnapshotB;
        if (viewingB) ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.25f, 0.50f, 0.85f, 1f));
        if (ImGui.Button(viewingB ? "Viewing: B" : "A / B"))
            _state.SwapWithSnapshotB();
        if (viewingB) ImGui.PopStyleColor();

        ImGui.SameLine();
        ImGui.SetNextItemWidth(92);
        int split = _state.SplitMode;
        if (ImGui.Combo("##split", ref split, SplitModes, SplitModes.Length))
            _state.SplitMode = split;
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Before / After Split-Screen mode.");

        ImGui.SameLine();
        bool clip = _state.ShowClipping;
        if (ImGui.Checkbox("Clip", ref clip))
            _state.ShowClipping = clip;
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Highlight clipped whites (Red) and crushed blacks (Blue).");

        ImGui.SameLine();
        if (ImGui.Button("Reset All"))
        {
            _state.ResetAll();
            _statusToast = "Applied starter look: None (Reset to Neutral)";
        }

        // Master strength & split position
        var look = _state.Current;
        float masterStr = look.MasterStrength;
        ImGui.SetNextItemWidth(_state.SplitMode > 0 ? 250 : -1);
        if (SliderWithUndo("##masterStr", ref masterStr, 0f, 1f, "Master Strength: %.2f"))
            look.MasterStrength = masterStr;

        if (_state.SplitMode > 0)
        {
            ImGui.SameLine();
            ImGui.SetNextItemWidth(-1);
            float sp = _state.SplitPos;
            if (ImGui.SliderFloat("##splitpos", ref sp, 0f, 1f, "Split %.2f"))
                _state.SplitPos = sp;
        }
    }

    private void DrawBridgeStatusBar()
    {
        switch (_status)
        {
            case ColorConnectionStatus.ConnectedAndEnabled:
                ImGui.TextColored(new Vector4(0.25f, 0.95f, 0.55f, 1f),
                    $"● Bridge v{_ipc.BridgeVersion / 10000}.{(_ipc.BridgeVersion / 100) % 100}.{_ipc.BridgeVersion % 100} Connected  |  Helesthetic_ColorStudio.fx: ENABLED");
                break;

            case ColorConnectionStatus.ShaderDisabled:
                ImGui.TextColored(new Vector4(1.00f, 0.78f, 0.22f, 1f), "● Helesthetic_ColorStudio.fx: DISABLED");
                ImGui.SameLine();
                if (ImGui.SmallButton("1-Click Enable"))
                    _requestEnableSeq++;
                break;

            case ColorConnectionStatus.ReShadeEffectsOff:
                ImGui.TextColored(new Vector4(1.00f, 0.65f, 0.20f, 1f), "● ReShade / GShade Global Effects: OFF");
                ImGui.SameLine();
                if (ImGui.SmallButton("Enable Effects"))
                    _requestEnableSeq++;
                break;

            case ColorConnectionStatus.ShaderNotFound:
                ImGui.TextColored(new Vector4(1.00f, 0.42f, 0.35f, 1f),
                    "● Bridge OK, but Helesthetic_ColorStudio.fx not found in active ReShade shaders.");
                break;

            default:
                ImGui.TextColored(new Vector4(1.00f, 0.38f, 0.38f, 1f),
                    "● Unified Bridge v1.3.0+ not detected (install HelestheticStudioBridge.addon64).");
                break;
        }
    }

    private void DrawActiveSensorIndicator()
    {
        var look = _state.ActiveLook;
        var cam = look.Camera;

        ImGui.TextDisabled("Active Sensor Profile:");
        ImGui.SameLine();
        if (look.ProfileStrength <= 0.001f || string.Equals(cam.Brand, "Neutral", StringComparison.OrdinalIgnoreCase))
        {
            ImGui.TextDisabled($"[{cam.Brand}] {cam.Name}");
        }
        else
        {
            ImGui.TextColored(new Vector4(1.00f, 0.86f, 0.36f, 1f),
                $"[{cam.Brand}] {cam.Name}  ({look.ProfileStrength * 100f:F0}%)");
        }
    }

    // ========================================================================
    //  TAB 1 — DATA-DRIVEN UNIVERSAL CAMERA ISP ENGINE
    // ========================================================================
    private void DrawCameraTab()
    {
        var look = _state.Current;
        var cam = look.Camera;

        // Full-width Grouped Camera Brand Dropdown with Yellow Brand Separators
        ImGui.SetNextItemWidth(-1);
        string comboPreview = $"[{cam.Brand}] {cam.Name}";
        if (ImGui.BeginCombo("##cameraProfileDropdown", comboPreview, ImGuiComboFlags.HeightLarge))
        {
            Vector4 yellowHeader = new(1.00f, 0.85f, 0.25f, 1f);

            foreach (string brand in _cameraCatalog.Brands)
            {
                ImGui.TextColored(yellowHeader, "=========");
                ImGui.TextColored(yellowHeader, brand.ToUpperInvariant());
                ImGui.TextColored(yellowHeader, "=========");

                foreach (var p in _cameraCatalog.Profiles)
                {
                    if (!string.Equals(p.Brand, brand, StringComparison.OrdinalIgnoreCase))
                        continue;

                    bool isCur = string.Equals(look.CameraProfileId, p.Id, StringComparison.OrdinalIgnoreCase);
                    if (ImGui.Selectable($"  {p.Name}##{p.Id}", isCur))
                        _state.ApplyCameraProfile(p);

                    if (isCur)
                        ImGui.SetItemDefaultFocus();

                    if (ImGui.IsItemHovered() && !string.IsNullOrEmpty(p.Description))
                        ImGui.SetTooltip(p.Description);
                }
                ImGui.Spacing();
            }
            ImGui.EndCombo();
        }

        ImGui.Spacing();

        // Keep right-hand slider labels cleanly readable without clipping
        ImGui.PushItemWidth(Math.Max(180f, ImGui.GetContentRegionAvail().X * 0.56f));

        float pStr = look.ProfileStrength;
        if (SliderWithUndo("Camera Profile Intensity", ref pStr, 0f, 1f, "%.2f"))
            look.ProfileStrength = pStr;

        if (ImGui.CollapsingHeader("Optical Lens Character (Linear Space)", ImGuiTreeNodeFlags.DefaultOpen))
        {
            float mc = cam.MicroContrast;
            if (SliderWithUndo("8-Tap Micro-Contrast (3D Pop)", ref mc, 0f, 1f, "%.2f")) cam.MicroContrast = mc;

            float vig = cam.VignetteStrength;
            if (SliderWithUndo("Linear Cos^4 Vignette", ref vig, 0f, 1f, "%.2f")) cam.VignetteStrength = vig;

            float vigR = cam.VignetteRadius;
            if (SliderWithUndo("Vignette Radius", ref vigR, 0.35f, 1.50f, "%.2f")) cam.VignetteRadius = vigR;

            float hal = cam.HalationStrength;
            if (SliderWithUndo("12-Tap Optical Halation", ref hal, 0f, 1f, "%.2f")) cam.HalationStrength = hal;

            if (cam.HalationStrength > 0.001f)
            {
                float ht = cam.HalationThreshold;
                if (SliderWithUndo("Halation Threshold", ref ht, 0.40f, 1.00f, "%.2f")) cam.HalationThreshold = ht;
                float hr = cam.HalationRadius;
                if (SliderWithUndo("Halation Radius", ref hr, 0.40f, 2.50f, "%.2f")) cam.HalationRadius = hr;
                Vector3 hTint = cam.HalationTint;
                if (ColorEdit3WithUndo("Halation Tint", ref hTint)) cam.HalationTint = hTint;
            }
        }

        if (ImGui.CollapsingHeader("Sensor Color Science & Tone Tuning (Data-Driven ISP)"))
        {
            float dens = cam.ColorDensity;
            if (SliderWithUndo("16-Bit Color Density (Sky/Foliage)", ref dens, 0f, 1f, "%.2f")) cam.ColorDensity = dens;

            float skin = cam.SkinProtect;
            if (SliderWithUndo("Skin Protect / Warmth", ref skin, 0f, 1f, "%.2f")) cam.SkinProtect = skin;

            float csat = cam.CamSatScale;
            if (SliderWithUndo("Sensor Saturation Scale", ref csat, 0f, 1.5f, "%.2f")) cam.CamSatScale = csat;

            float knee = cam.KneeStart;
            if (SliderWithUndo("Highlight Knee Start", ref knee, 0.30f, 0.90f, "%.2f")) cam.KneeStart = knee;

            float roll = cam.RollOffStrength;
            if (SliderWithUndo("Highlight Roll-Off", ref roll, 0f, 1f, "%.2f")) cam.RollOffStrength = roll;

            float hdes = cam.HighlightDesat;
            if (SliderWithUndo("Highlight Desaturation", ref hdes, 0f, 1f, "%.2f")) cam.HighlightDesat = hdes;

            float toe = cam.ShadowToe;
            if (SliderWithUndo("Shadow Toe / Matte Lift", ref toe, -0.20f, 0.30f, "%+.3f")) cam.ShadowToe = toe;

            float bw = cam.BWStrength;
            if (SliderWithUndo("Monochrome B&W Strength", ref bw, 0f, 1f, "%.2f")) cam.BWStrength = bw;

            if (cam.BWStrength > 0.001f)
            {
                Vector3 bwMix = cam.BWMix;
                if (DragFloat3WithUndo("B&W Channel Mix (R, G, B)", ref bwMix, 0.01f, 0f, 1f))
                    cam.BWMix = bwMix;
            }

            if (ImGui.TreeNode("3x3 Sensor Color Matrix (Advanced)"))
            {
                Vector3 r0 = cam.MatrixRow0, r1 = cam.MatrixRow1, r2 = cam.MatrixRow2;
                if (DragFloat3WithUndo("Red Row", ref r0, 0.005f, -0.5f, 1.5f)) cam.MatrixRow0 = r0;
                if (DragFloat3WithUndo("Green Row", ref r1, 0.005f, -0.5f, 1.5f)) cam.MatrixRow1 = r1;
                if (DragFloat3WithUndo("Blue Row", ref r2, 0.005f, -0.5f, 1.5f)) cam.MatrixRow2 = r2;
                ImGui.TreePop();
            }
        }

        ImGui.PopItemWidth();

        if (!string.IsNullOrEmpty(_statusToast))
            ImGui.TextColored(new Vector4(0.45f, 0.85f, 1f, 1f), _statusToast);
    }

    // ========================================================================
    //  TAB 2 — PRIMARY TONE, CLARITY, TONEMAP & SOFT LIGHT POP
    // ========================================================================
    private void DrawToneTab()
    {
        var look = _state.Current;

        if (ImGui.CollapsingHeader("White Balance & Exposure", ImGuiTreeNodeFlags.DefaultOpen))
        {
            float v = look.Temperature;
            if (SliderWithUndo("Temperature (Cool <-> Warm)", ref v, -1f, 1f, "%+.3f")) look.Temperature = v;
            v = look.Tint;
            if (SliderWithUndo("Tint (Green <-> Magenta)", ref v, -1f, 1f, "%+.3f")) look.Tint = v;
            v = look.Exposure;
            if (SliderWithUndo("Exposure (EV)", ref v, -3f, 3f, "%+.2f EV")) look.Exposure = v;
            v = look.Contrast;
            if (SliderWithUndo("Contrast (Pivot)", ref v, -1f, 1f, "%+.2f")) look.Contrast = v;
            v = look.ContrastPivot;
            if (SliderWithUndo("Contrast Pivot", ref v, 0.05f, 0.85f, "%.3f")) look.ContrastPivot = v;
        }

        if (ImGui.CollapsingHeader("Lightroom Tone Zones", ImGuiTreeNodeFlags.DefaultOpen))
        {
            float v = look.Highlights;
            if (SliderWithUndo("Highlights", ref v, -1f, 1f, "%+.2f")) look.Highlights = v;
            v = look.Shadows;
            if (SliderWithUndo("Shadows", ref v, -1f, 1f, "%+.2f")) look.Shadows = v;
            v = look.Whites;
            if (SliderWithUndo("Whites", ref v, -1f, 1f, "%+.2f")) look.Whites = v;
            v = look.Blacks;
            if (SliderWithUndo("Blacks (Crush / Matte)", ref v, -1f, 1f, "%+.2f")) look.Blacks = v;
        }

        if (ImGui.CollapsingHeader("Local Contrast (Half-Res Bilateral Clarity)", ImGuiTreeNodeFlags.DefaultOpen))
        {
            float v = look.Clarity;
            if (SliderWithUndo("Clarity Strength", ref v, -1f, 1f, "%+.2f")) look.Clarity = v;
            v = look.ClarityRadius;
            if (SliderWithUndo("Clarity Radius", ref v, 0.5f, 4.0f, "%.2f")) look.ClarityRadius = v;
            v = look.ClarityEdgeProtect;
            if (SliderWithUndo("Anti-Halo Edge Protect", ref v, 0f, 1f, "%.2f")) look.ClarityEdgeProtect = v;
        }

        if (ImGui.CollapsingHeader("Filmic Tonemap & Soft Light Pop", ImGuiTreeNodeFlags.DefaultOpen))
        {
            int tm = look.TonemapMode;
            if (ImGui.Combo("Filmic Tonemapper", ref tm, TonemapModes, TonemapModes.Length))
            {
                _state.PushUndo();
                look.TonemapMode = tm;
            }
            if (look.TonemapMode > 0)
            {
                float tb = look.TonemapBlend;
                if (SliderWithUndo("Tonemap Blend", ref tb, 0f, 1f, "%.2f")) look.TonemapBlend = tb;
            }

            float sl = look.SoftLightOpacity;
            if (SliderWithUndo("Photoshop Soft Light Pop", ref sl, 0f, 1f, "%.2f")) look.SoftLightOpacity = sl;
            if (look.SoftLightOpacity > 0.001f)
            {
                float s1 = look.SoftLightShadowProtect;
                if (SliderWithUndo("Soft Light Shadow Protect", ref s1, 0f, 1f, "%.2f")) look.SoftLightShadowProtect = s1;
                float s2 = look.SoftLightHighlightProtect;
                if (SliderWithUndo("Soft Light Highlight Protect", ref s2, 0f, 1f, "%.2f")) look.SoftLightHighlightProtect = s2;
                float s3 = look.SoftLightChromaControl;
                if (SliderWithUndo("Soft Light Color Boost", ref s3, 0f, 1f, "%.2f")) look.SoftLightChromaControl = s3;
            }

            bool dither = look.EnableDithering;
            if (ImGui.Checkbox("8-Bit Triangular IGN Dithering (Anti-Banding)", ref dither))
                look.EnableDithering = dither;
        }
    }

    // ========================================================================
    //  TAB 3 — 2D COLOR WHEELS, VIBRANCE/SAT & 6-BAND SELECTIVE HSL
    // ========================================================================
    private void DrawWheelsAndHslTab()
    {
        var look = _state.Current;

        if (ImGui.CollapsingHeader("3-Way Color Wheels (Lift / Gamma / Gain)", ImGuiTreeNodeFlags.DefaultOpen))
        {
            float ws = look.WheelsStrength;
            if (SliderWithUndo("Wheels Sensitivity", ref ws, 0f, 1f, "%.2f"))
                look.WheelsStrength = ws;

            float availW = ImGui.GetContentRegionAvail().X;
            float wheelR = Math.Clamp((availW - 36f) / 6f, 52f, 76f);

            Vector3 lift = look.LiftColor;
            if (ColorWheelWidget.Draw("lift", "Lift (Shadows)", ref lift, wheelR, _state.PushUndo))
                look.LiftColor = lift;

            ImGui.SameLine(0, 14);
            Vector3 gamma = look.GammaColor;
            if (ColorWheelWidget.Draw("gamma", "Gamma (Mids)", ref gamma, wheelR, _state.PushUndo))
                look.GammaColor = gamma;

            ImGui.SameLine(0, 14);
            Vector3 gain = look.GainColor;
            if (ColorWheelWidget.Draw("gain", "Gain (Highlights)", ref gain, wheelR, _state.PushUndo))
                look.GainColor = gain;

            if (ImGui.SmallButton("Reset All Wheels"))
            {
                _state.PushUndo();
                look.LiftColor = new Vector3(0.5f);
                look.GammaColor = new Vector3(0.5f);
                look.GainColor = new Vector3(0.5f);
            }
        }

        if (ImGui.CollapsingHeader("Oklab Vibrance & Saturation", ImGuiTreeNodeFlags.DefaultOpen))
        {
            float v = look.Vibrance;
            if (SliderWithUndo("Vibrance (Skin-Tone Safe)", ref v, -1f, 1f, "%+.2f")) look.Vibrance = v;
            v = look.Saturation;
            if (SliderWithUndo("Saturation (Oklab)", ref v, -1f, 1f, "%+.2f")) look.Saturation = v;
        }

        if (ImGui.CollapsingHeader("6-Band Selective HSL", ImGuiTreeNodeFlags.DefaultOpen))
        {
            bool enHsl = look.EnableUserHSL;
            if (ImGui.Checkbox("Enable 6-Band Selective HSL", ref enHsl))
            {
                _state.PushUndo();
                look.EnableUserHSL = enHsl;
            }
            ImGui.SameLine();
            if (ImGui.SmallButton("Reset HSL"))
            {
                _state.PushUndo();
                for (int i = 0; i < 6; i++) look.UserHSL[i] = Vector3.Zero;
            }

            if (look.EnableUserHSL)
            {
                ImGui.TextDisabled("Drag (Hue, Saturation, Luminance) per color band:");
                for (int i = 0; i < 6; i++)
                {
                    ImGui.PushStyleColor(ImGuiCol.Text, HslBandColors[i]);
                    ImGui.TextUnformatted(HslBandNames[i]);
                    ImGui.PopStyleColor();

                    ImGui.SameLine(140);
                    ImGui.SetNextItemWidth(-1);
                    Vector3 hsl = look.UserHSL[i];
                    if (DragFloat3WithUndo($"##hsl_{i}", ref hsl, 0.008f, -1f, 1f, "%+.2f"))
                        look.UserHSL[i] = hsl;
                }
            }
        }
    }

    // ========================================================================
    //  TAB 4 — INTERACTIVE CLICK-DRAG SPLINE CURVES
    // ========================================================================
    private void DrawCurvesTab()
    {
        var look = _state.Current;

        int cm = look.CurveMode;
        if (ImGui.Combo("Active Channels", ref cm, CurveModes, CurveModes.Length))
        {
            _state.PushUndo();
            look.CurveMode = cm;
        }

        int mb = look.MasterBlendMode;
        if (ImGui.Combo("Master Blend Mode", ref mb, MasterBlendModes, MasterBlendModes.Length))
        {
            _state.PushUndo();
            look.MasterBlendMode = mb;
        }

        ImGui.Spacing();

        // Channel selector tabs
        string[] chLabels = ["Master (Luma)", "Red", "Green", "Blue"];
        Vector4[] chBg =
        [
            new(0.38f, 0.38f, 0.42f, 1f),
            new(0.68f, 0.22f, 0.22f, 1f),
            new(0.20f, 0.58f, 0.28f, 1f),
            new(0.22f, 0.42f, 0.78f, 1f),
        ];

        for (int c = 0; c < 4; c++)
        {
            if (c > 0) ImGui.SameLine();
            bool sel = (_activeCurveChannel == c);
            if (sel) ImGui.PushStyleColor(ImGuiCol.Button, chBg[c]);
            if (ImGui.Button(chLabels[c]))
                _activeCurveChannel = c;
            if (sel) ImGui.PopStyleColor();
        }

        ImGui.SameLine();
        if (ImGui.Button("Reset Channel"))
        {
            _state.PushUndo();
            var id = SplineMath.CreateIdentityPoints();
            if (_activeCurveChannel == 0) look.MasterCurve = id;
            else if (_activeCurveChannel == 1) look.RedCurve = id;
            else if (_activeCurveChannel == 2) look.GreenCurve = id;
            else look.BlueCurve = id;
            _state.RebakeCurves();
        }

        float graphW = Math.Max(260f, ImGui.GetContentRegionAvail().X);
        float graphH = Math.Clamp(graphW * 0.58f, 220f, 320f);
        _curveEditor.Draw(_state, _activeCurveChannel, graphW, graphH);

        ImGui.TextDisabled("Click & drag: Add / Move point  |  Right-click interior point: Delete  (Default: 2 endpoints)");

        ImGui.Separator();
        ImGui.TextUnformatted("Quick Curve Recipes:");

        if (ImGui.SmallButton("Linear (Reset All)"))
        {
            _state.PushUndo();
            look.MasterCurve = SplineMath.CreateIdentityPoints();
            look.RedCurve = SplineMath.CreateIdentityPoints();
            look.GreenCurve = SplineMath.CreateIdentityPoints();
            look.BlueCurve = SplineMath.CreateIdentityPoints();
            _state.RebakeCurves();
        }
        ImGui.SameLine();
        if (ImGui.SmallButton("Punchy S-Curve"))
        {
            _state.PushUndo();
            look.MasterCurve = SplineMath.CreateParametricMaster(0.45f, 0.0f, 0.0f, 0.0f);
            _state.RebakeCurves();
        }
        ImGui.SameLine();
        if (ImGui.SmallButton("Matte Film Fade"))
        {
            _state.PushUndo();
            look.MasterCurve = SplineMath.CreateParametricMaster(0.25f, 0.05f, 0.18f, -0.15f);
            look.RedCurve = SplineMath.CreateParametricRgb(-0.04f, 0.04f, 0.05f);
            look.GreenCurve = SplineMath.CreateParametricRgb(-0.04f, 0.0f, 0.0f);
            look.BlueCurve = SplineMath.CreateParametricRgb(0.05f, -0.04f, -0.10f);
            _state.RebakeCurves();
        }
        ImGui.SameLine();
        if (ImGui.SmallButton("Teal & Orange"))
        {
            _state.PushUndo();
            look.MasterCurve = SplineMath.CreateParametricMaster(0.25f, 0f, 0f, 0f);
            look.RedCurve = SplineMath.CreateParametricRgb(-0.20f, 0.10f, 0.25f);
            look.GreenCurve = SplineMath.CreateParametricRgb(0.05f, 0.0f, -0.08f);
            look.BlueCurve = SplineMath.CreateParametricRgb(0.30f, -0.10f, -0.35f);
            _state.RebakeCurves();
        }
    }

    // ========================================================================
    //  TAB 5 — PRESETS (STARTER LOOKS DROPDOWN + USER PRESET MANAGER)
    // ========================================================================
    private void DrawPresetsTab()
    {
        string activeStarter = string.IsNullOrWhiteSpace(_state.ActiveLook.ActiveStarterLook)
            ? "None"
            : _state.ActiveLook.ActiveStarterLook;

        ImGui.TextUnformatted($"Built-in Starter Looks ({StarterLooks.All.Count} Camera Recipes):");
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##starterLookDropdown", activeStarter, ImGuiComboFlags.HeightLarge))
        {
            Vector4 yellowHeader = new(1.00f, 0.85f, 0.25f, 1f);

            bool isNone = string.Equals(activeStarter, "None", StringComparison.OrdinalIgnoreCase);
            if (ImGui.Selectable("None (Reset to Neutral)##sl_none", isNone))
            {
                _state.ResetAll();
                _statusToast = "Applied starter look: None";
            }
            if (isNone)
                ImGui.SetItemDefaultFocus();
            ImGui.Spacing();

            foreach (string brand in StarterLooks.BrandOrder)
            {
                ImGui.TextColored(yellowHeader, "=========");
                ImGui.TextColored(yellowHeader, brand.ToUpperInvariant());
                ImGui.TextColored(yellowHeader, "=========");

                foreach (var recipe in StarterLooks.All)
                {
                    if (!string.Equals(recipe.Brand, brand, StringComparison.OrdinalIgnoreCase))
                        continue;

                    string display = $"[{recipe.Brand}] {recipe.Name}";
                    bool isSel = string.Equals(activeStarter, display, StringComparison.Ordinal);
                    if (ImGui.Selectable($"  {recipe.Name}##sl_{recipe.CameraId}", isSel))
                    {
                        var snap = recipe.BuildSnapshot(_cameraCatalog);
                        _state.LoadSnapshot(snap);
                        _state.GradingEnabled = true;
                        _statusToast = $"Applied starter look: {display}";
                    }

                    if (isSel)
                        ImGui.SetItemDefaultFocus();

                    if (ImGui.IsItemHovered() && !string.IsNullOrEmpty(recipe.Description))
                        ImGui.SetTooltip(recipe.Description);
                }
                ImGui.Spacing();
            }
            ImGui.EndCombo();
        }
        ImGui.TextDisabled("Applies full calibrated recipe (Camera ISP + Tone + Clarity + Curves + Finish).");

        ImGui.Separator();
        ImGui.TextUnformatted("Save Current Look as Preset (.json):");
        ImGui.SetNextItemWidth(260);
        ImGui.InputTextWithHint("##presetName", "Enter preset name...", ref _newPresetName, 64);
        ImGui.SameLine();
        bool canSave = !string.IsNullOrWhiteSpace(_newPresetName);
        ImGui.BeginDisabled(!canSave);
        if (ImGui.Button("Save Preset"))
        {
            SavePreset(_newPresetName);
            _newPresetName = string.Empty;
        }
        ImGui.EndDisabled();

        ImGui.SameLine();
        if (ImGui.Button("Open Folder"))
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", _presetDir) { UseShellExecute = true }); }
            catch { }
        }

        ImGui.Spacing();
        ImGui.TextUnformatted($"Saved User Presets ({_presetFiles.Length}):");
        ImGui.SameLine();
        if (ImGui.SmallButton("Refresh"))
            RefreshPresetList();

        if (ImGui.BeginChild("UserPresetsChild", new Vector2(0, 260), true))
        {
            foreach (string file in _presetFiles)
            {
                string name = Path.GetFileNameWithoutExtension(file);
                if (ImGui.Selectable($"{name}##p_{name}", false, ImGuiSelectableFlags.AllowDoubleClick))
                {
                    if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                        LoadPreset(file);
                }

                if (ImGui.BeginPopupContextItem($"ctx_{name}"))
                {
                    if (ImGui.MenuItem("Load Preset")) LoadPreset(file);
                    if (ImGui.MenuItem("Delete Preset"))
                    {
                        try { File.Delete(file); RefreshPresetList(); _statusToast = $"Deleted preset: {name}"; }
                        catch (Exception ex) { _statusToast = ex.Message; }
                    }
                    ImGui.EndPopup();
                }
            }
            ImGui.EndChild();
        }
        ImGui.TextDisabled("Double-click a preset to load, or right-click to Load / Delete.");

        if (!string.IsNullOrEmpty(_statusToast))
            ImGui.TextColored(new Vector4(0.45f, 0.85f, 1f, 1f), _statusToast);
    }

    private void SavePreset(string rawName)
    {
        try
        {
            Directory.CreateDirectory(_presetDir);
            var invalid = Path.GetInvalidFileNameChars();
            string safe = new(rawName.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray());
            if (string.IsNullOrWhiteSpace(safe)) safe = "Helesthetic_Preset";
            string path = Path.Combine(_presetDir, $"{safe}.json");
            File.WriteAllText(path, JsonConvert.SerializeObject(_state.Current, ColorGradingSnapshot.JsonSettings));
            RefreshPresetList();
            _statusToast = $"Saved preset: {safe}.json";
        }
        catch (Exception ex)
        {
            _statusToast = $"Save error: {ex.Message}";
        }
    }

    private void LoadPreset(string path)
    {
        try
        {
            var snap = JsonConvert.DeserializeObject<ColorGradingSnapshot>(
                File.ReadAllText(path), ColorGradingSnapshot.JsonSettings);
            if (snap != null)
            {
                _state.LoadSnapshot(snap);
                _statusToast = $"Loaded preset: {Path.GetFileNameWithoutExtension(path)}";
            }
        }
        catch (Exception ex)
        {
            _statusToast = $"Load error: {ex.Message}";
        }
    }

    private void RefreshPresetList()
    {
        _presetFiles = Directory.Exists(_presetDir)
            ? Directory.GetFiles(_presetDir, "*.json").OrderBy(Path.GetFileName).ToArray()
            : [];
    }

    private bool SliderWithUndo(string label, ref float val, float min, float max, string fmt)
    {
        bool changed = ImGui.SliderFloat(label, ref val, min, max, fmt);
        if (ImGui.IsItemActivated())
            _state.PushUndo();
        return changed;
    }

    private bool DragFloat3WithUndo(string label, ref Vector3 val, float speed, float min, float max, string fmt = "%.3f")
    {
        bool changed = ImGui.DragFloat3(label, ref val, speed, min, max, fmt);
        if (ImGui.IsItemActivated())
            _state.PushUndo();
        return changed;
    }

    private bool ColorEdit3WithUndo(string label, ref Vector3 val)
    {
        bool changed = ImGui.ColorEdit3(label, ref val);
        if (ImGui.IsItemActivated())
            _state.PushUndo();
        return changed;
    }

    public void Dispose()
    {
        _framework.Update -= OnFrameworkUpdate;
        _pluginInterface.UiBuilder.Draw -= OnDraw;
        _pluginInterface.UiBuilder.OpenMainUi -= OnOpenUi;
        _pluginInterface.UiBuilder.OpenConfigUi -= OnOpenUi;
        _commandManager.RemoveHandler(CommandMain);
        _commandManager.RemoveHandler(CommandAlt);
        _ipc.Dispose();
    }
}
