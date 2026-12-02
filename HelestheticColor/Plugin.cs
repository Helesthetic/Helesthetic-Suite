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
    private readonly IObjectTable _objectTable;
    private readonly ITargetManager _targetManager;
    private readonly IChatGui _chatGui;

    private readonly ColorBridgeIpc _ipc;
    private readonly OpticsBridgeIpc _opticsIpc;
    private readonly CameraTracker _cameraTracker = new();
    private readonly ColorState _state = new();
    private readonly CameraCatalog _cameraCatalog;
    private readonly CurveEditorWidget _curveEditor = new();

    private readonly string _presetDir;

    private bool _windowOpen = false;
    private ColorConnectionStatus _status = ColorConnectionStatus.BridgeNotInstalled;
    private ColorConnectionStatus _opticsStatus = ColorConnectionStatus.BridgeNotInstalled;
    private uint _requestEnableSeq = 0;
    private uint _opticsEnableReqSeq = 0;
    private float _lastEffectiveFocalMm = 50f;
    private Vector2 _lastEffectiveFocusUV = new(0.5f, 0.45f);

    // UI local selections
    private int _activeTab = 0;          // 0=Camera, 1=Lens/DoF, 2=Tone, 3=Wheels/HSL, 4=Curves, 5=Presets
    private int _activeCurveChannel = 0; // 0=Master, 1=R, 2=G, 3=B
    private string _newPresetName = string.Empty;
    private string _statusToast = string.Empty;
    private string[] _presetFiles = [];

    private static readonly string[] SplitModes = ["Off", "Vertical", "Horizontal", "Diagonal"];
    private static readonly string[] FocusModes =
    [
        "3D Target Face/Eye-AF (Auto-Track)",
        "Screen Point AF (Custom X/Y)",
        "Manual Focus Distance (Meters)",
    ];
    private static readonly string[] AfMeteringModes =
    [
        "Nearest Subject (Recommended)",
        "Center-Weighted (Sky-Safe)",
        "Classic 9-Point Average",
    ];
    private static readonly string[] DofDebugModes =
    [
        "Off (Final Bokeh Output)",
        "CoC Depth Map (Red=Near, Green=Focus, Blue=Far)",
        "AF Target Reticle Overlay",
        "Focus Peaking (Sharp Edge Highlight)",
    ];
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
        IObjectTable objectTable,
        ITargetManager targetManager,
        IChatGui chatGui)
    {
        _pluginInterface = pluginInterface;
        _commandManager = commandManager;
        _framework = framework;
        _clientState = clientState;
        _objectTable = objectTable;
        _targetManager = targetManager;
        _chatGui = chatGui;

        _presetDir = Path.Combine(_pluginInterface.ConfigDirectory.FullName, "Presets");
        Directory.CreateDirectory(_presetDir);

        _cameraCatalog = new CameraCatalog();
        _ipc = new ColorBridgeIpc();
        _opticsIpc = new OpticsBridgeIpc();

        // Start cleanly disabled (zero visual change until user explicitly toggles Enable)
        _state.GradingEnabled = false;
        _state.DoFEnabled = false;
        _state.DoFGposeOnly = true;
        RefreshPresetList();

        _commandManager.AddHandler(CommandMain, new CommandInfo(OnCommand)
        {
            HelpMessage = "Toggle Helesthetic Color Studio v1.1 (Camera ISP, Lens DoF & Grading)."
        });
        _commandManager.AddHandler(CommandAlt, new CommandInfo(OnCommand)
        {
            HelpMessage = "Toggle Helesthetic Color Studio v1.1 (Camera ISP, Lens DoF & Grading)."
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
        if (arg == "dof on")
        {
            _state.DoFEnabled = true;
            _chatGui.Print("[HelestheticColor] Lens DoF ENABLED.");
            return;
        }
        if (arg == "dof off")
        {
            _state.DoFEnabled = false;
            _chatGui.Print("[HelestheticColor] Lens DoF DISABLED (Passthrough).");
            return;
        }
        if (arg == "dof" || arg == "dof toggle")
        {
            _state.DoFEnabled = !_state.DoFEnabled;
            _chatGui.Print($"[HelestheticColor] Lens DoF {(_state.DoFEnabled ? "ENABLED" : "DISABLED")}.");
            return;
        }

        _windowOpen = !_windowOpen;
    }

    private void OnOpenUi() => _windowOpen = true;

    private void OnFrameworkUpdate(IFramework framework)
    {
        bool inGpose = _clientState.IsGPosing;

        // Channel 2: Color Studio IPC
        _status = _ipc.PollStatus();
        bool colorAllowed = !_state.RestrictToGposeOnly || inGpose;
        bool colorActive = _state.GradingEnabled && colorAllowed;
        _ipc.Publish(_state, colorActive, _requestEnableSeq);

        // Channel 3: Camera Optics / DoF IPC
        _opticsStatus = _opticsIpc.PollStatus();
        bool dofAllowed = !_state.DoFGposeOnly || inGpose;
        bool dofActive = _state.DoFEnabled && dofAllowed;

        var opt = _state.ActiveLook.Optics;
        if (dofActive || _windowOpen)
            _cameraTracker.Update(_targetManager, _objectTable, opt.TargetHeadOffsetY);

        _lastEffectiveFocalMm = (opt.SyncFocalLengthToCamera && _cameraTracker.HasCamera)
            ? _cameraTracker.ComputeLiveFocalLengthMm(opt.SensorWidth)
            : opt.FocalLength;

        _lastEffectiveFocusUV = (opt.FocusMode == 0 && _cameraTracker.HasTargetTrack)
            ? _cameraTracker.TrackedScreenUV
            : new Vector2(opt.FocusPointX, opt.FocusPointY);

        _opticsIpc.Publish(opt, dofActive, _lastEffectiveFocalMm, _lastEffectiveFocusUV, _state.DoFDebugMode, _opticsEnableReqSeq);
    }

    private void OnDraw()
    {
        if (!_windowOpen)
            return;

        ImGui.SetNextWindowSizeConstraints(new Vector2(380, 360), new Vector2(1400, 1400));
        ImGui.SetNextWindowSize(new Vector2(560, 760), ImGuiCond.FirstUseEver);
        var winFlags = ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
        if (!ImGui.Begin("Helesthetic Color Studio v1.1###HelestheticColorStudio", ref _windowOpen, winFlags))
        {
            ImGui.End();
            return;
        }

        // Sticky top area (locked; never scrolls away)
        DrawTopControlBar();
        DrawBridgeStatusBar();
        DrawActiveSensorIndicator();
        ImGui.Separator();

        int prevTab = _activeTab;
        _activeTab = StudioIconButtons.DrawStudioTabBar(_activeTab);
        ImGui.Spacing();

        // Scrollable content area strictly below the tab bar
        if (ImGui.BeginChild("##StudioTabScrollContent", Vector2.Zero, false))
        {
            if (_activeTab != prevTab)
                ImGui.SetScrollY(0f);

            switch (_activeTab)
            {
                case 0: DrawCameraTab(); break;
                case 1: DrawLensDofTab(); break;
                case 2: DrawToneTab(); break;
                case 3: DrawWheelsAndHslTab(); break;
                case 4: DrawCurvesTab(); break;
                case 5: DrawPresetsTab(); break;
            }
        }
        ImGui.EndChild();

        ImGui.End();
    }

    // ========================================================================
    //  TOP WORKFLOW & STATUS BARS
    // ========================================================================
    private StudioIconButtons.ToggleVisualState GetColorVisualState()
    {
        if (!_state.GradingEnabled)
            return StudioIconButtons.ToggleVisualState.Off;
        if (_state.RestrictToGposeOnly && !_clientState.IsGPosing)
            return StudioIconButtons.ToggleVisualState.Standby;
        return StudioIconButtons.ToggleVisualState.Active;
    }

    private StudioIconButtons.ToggleVisualState GetDofVisualState()
    {
        if (!_state.DoFEnabled)
            return StudioIconButtons.ToggleVisualState.Off;
        if (_state.DoFGposeOnly && !_clientState.IsGPosing)
            return StudioIconButtons.ToggleVisualState.Standby;
        return StudioIconButtons.ToggleVisualState.Active;
    }

    private void DrawTopControlBar()
    {
        Vector2 iconSize = new(40f, 34f);
        float rowStartY = ImGui.GetCursorPosY();
        float centerOffsetY = MathF.Max(0f, (iconSize.Y - ImGui.GetFrameHeight()) * 0.5f);

        var colorState = GetColorVisualState();
        string colorTip = colorState switch
        {
            StudioIconButtons.ToggleVisualState.Active  => "Color Grading: ON (LIVE)\nClick to disable (Passthrough).",
            StudioIconButtons.ToggleVisualState.Standby => "Color Grading: STANDBY (GPose Only)\nClick to disable.",
            _                                           => "Color Grading: OFF (Passthrough)\nClick to enable RGB Color Studio.",
        };
        if (StudioIconButtons.DrawRgbGradingButton("##top_rgb_toggle", colorState, iconSize, colorTip))
            _state.GradingEnabled = !_state.GradingEnabled;

        ImGui.SameLine(0, 6);
        ImGui.SetCursorPosY(rowStartY);

        var dofState = GetDofVisualState();
        var opt = _state.ActiveLook.Optics;
        string dofTip = dofState switch
        {
            StudioIconButtons.ToggleVisualState.Active  => $"Lens Optics DoF: ON (LIVE)\n{opt.LensLabel} ({_lastEffectiveFocalMm:F0}mm f/{opt.FNumber:F1})\nClick to disable.",
            StudioIconButtons.ToggleVisualState.Standby => $"Lens Optics DoF: STANDBY (GPose Only)\n{opt.LensLabel}\nClick to disable.",
            _                                           => $"Lens Optics DoF: OFF\n{opt.LensLabel}\nClick to enable Camera Depth of Field.",
        };
        if (StudioIconButtons.DrawCameraDofButton("##top_dof_toggle", dofState, iconSize, dofTip))
            _state.DoFEnabled = !_state.DoFEnabled;

        // Pixel-exact vertical alignment for Color GPose, DoF GPose, and LIVE status badge
        float ctrlY = rowStartY + centerOffsetY;

        ImGui.SameLine(0, 12);
        ImGui.SetCursorPosY(ctrlY);
        bool gposeOnly = _state.RestrictToGposeOnly;
        if (ImGui.Checkbox("Color GPose", ref gposeOnly))
            _state.RestrictToGposeOnly = gposeOnly;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Restrict Color Grading to GPose only.\nUnchecked = active in both Gameplay & GPose.");

        ImGui.SameLine(0, 10);
        ImGui.SetCursorPosY(ctrlY);
        bool dofGpose = _state.DoFGposeOnly;
        if (ImGui.Checkbox("DoF GPose", ref dofGpose))
            _state.DoFGposeOnly = dofGpose;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Restrict Lens DoF to GPose only (recommended: 0% FPS cost in Gameplay).");

        ImGui.SameLine(0, 10);
        ImGui.SetCursorPosY(ctrlY);
        ImGui.AlignTextToFramePadding();
        if (colorState == StudioIconButtons.ToggleVisualState.Active || dofState == StudioIconButtons.ToggleVisualState.Active)
            ImGui.TextColored(new Vector4(0.25f, 0.95f, 0.55f, 1f), _clientState.IsGPosing ? "LIVE (GPose)" : "LIVE");
        else if (colorState == StudioIconButtons.ToggleVisualState.Standby || dofState == StudioIconButtons.ToggleVisualState.Standby)
            ImGui.TextColored(new Vector4(1.00f, 0.78f, 0.25f, 1f), "STANDBY");
        else
            ImGui.TextDisabled("OFF");

        // Advance cleanly below the 34px icon buttons
        ImGui.SetCursorPosY(rowStartY + iconSize.Y + ImGui.GetStyle().ItemSpacing.Y);

        // Row 2: Compact Studio Vector Utility Toolbar
        Vector2 toolSize = new(28f, 24f);
        float row2Y = ImGui.GetCursorPosY();
        float rightEdgeX = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;

        if (StudioIconButtons.DrawToolUndoButton("##tb_undo", _state.CanUndo, toolSize,
            _state.CanUndo ? "Undo last edit" : "Undo (nothing to undo)"))
            _state.Undo();

        ImGui.SameLine(0, 4);
        if (StudioIconButtons.DrawToolRedoButton("##tb_redo", _state.CanRedo, toolSize,
            _state.CanRedo ? "Redo last edit" : "Redo (nothing to redo)"))
            _state.Redo();

        StudioIconButtons.DrawToolbarDivider(toolSize.Y);

        ImGui.SameLine(0, 6);
        bool hasB = _state.SnapshotB != null;
        if (StudioIconButtons.DrawToolStoreBButton("##tb_storeb", hasB, toolSize,
            hasB ? "Store Snapshot B (Slot B populated)\nClick to overwrite Slot B with current look."
                 : "Store Snapshot B\nCapture current look for A/B comparison."))
            _state.CaptureSnapshotB();

        ImGui.SameLine(0, 4);
        bool viewingB = _state.ViewingSnapshotB;
        if (StudioIconButtons.DrawToolCompareABButton("##tb_ab", viewingB, hasB, toolSize,
            viewingB ? "A / B Compare: VIEWING SLOT B\nClick to return to live Look A."
                     : "A / B Compare: Viewing Look A\nClick to toggle Snapshot B."))
            _state.SwapWithSnapshotB();

        StudioIconButtons.DrawToolbarDivider(toolSize.Y);

        ImGui.SameLine(0, 6);
        int splitIdx = Math.Clamp(_state.SplitMode, 0, SplitModes.Length - 1);
        string splitTip = $"Before / After Split-Screen: {SplitModes[splitIdx]}\nLeft-click: cycle Off / Vertical / Horizontal / Diagonal\nRight-click: turn Off.";
        if (StudioIconButtons.DrawToolSplitWipeButton("##tb_split", splitIdx, toolSize, splitTip, out bool splitReset))
            _state.SplitMode = (_state.SplitMode + 1) % SplitModes.Length;
        else if (splitReset)
            _state.SplitMode = 0;

        ImGui.SameLine(0, 4);
        bool clip = _state.ShowClipping;
        if (StudioIconButtons.DrawToolClipWarningButton("##tb_clip", clip, toolSize,
            clip ? "Clipping Warning: ON\nRed = Clipped Whites, Blue = Crushed Blacks.\nClick to hide."
                 : "Clipping Warning: OFF\nHighlight clipped whites (Red) and crushed blacks (Blue)."))
            _state.ShowClipping = !clip;

        // Subtle live badge in the open center space when B / Split / Clip is active
        float badgeTextY = row2Y + MathF.Max(0f, (toolSize.Y - ImGui.GetTextLineHeight()) * 0.5f);
        if (viewingB)
        {
            ImGui.SameLine(0, 10);
            ImGui.SetCursorPosY(badgeTextY);
            ImGui.TextColored(new Vector4(1.00f, 0.78f, 0.28f, 1f), "VIEWING B");
        }
        else if (_state.SplitMode > 0)
        {
            ImGui.SameLine(0, 10);
            ImGui.SetCursorPosY(badgeTextY);
            ImGui.TextColored(new Vector4(0.32f, 0.88f, 1.00f, 1f), $"SPLIT: {SplitModes[splitIdx].ToUpperInvariant()}");
        }
        else if (_state.ShowClipping)
        {
            ImGui.SameLine(0, 10);
            ImGui.SetCursorPosY(badgeTextY);
            ImGui.TextColored(new Vector4(1.00f, 0.44f, 0.36f, 1f), "CLIPPING");
        }

        // Far-right isolated Reset All button (prevents accidental clicks)
        ImGui.SameLine(0, 8);
        float resetX = MathF.Max(ImGui.GetCursorPosX(), rightEdgeX - toolSize.X);
        ImGui.SetCursorPos(new Vector2(resetX, row2Y));
        if (StudioIconButtons.DrawToolResetButton("##tb_reset", toolSize,
            "Reset All Grading & Optics to Neutral\n(Undoable via Undo button)"))
        {
            _state.ResetAll();
            _statusToast = "Applied starter look: None (Reset to Neutral)";
        }

        ImGui.SetCursorPosY(row2Y + toolSize.Y + ImGui.GetStyle().ItemSpacing.Y);

        // Row 3: Full-width Master Strength (& Split slider when Split-Screen is active)
        var look = _state.Current;
        float masterStr = look.MasterStrength;
        ImGui.SetNextItemWidth(_state.SplitMode > 0 ? 250 : -1);
        if (SliderWithUndo("##masterStr", ref masterStr, 0f, 1f, "Master Strength: %.2f", 1.0f))
            look.MasterStrength = masterStr;

        if (_state.SplitMode > 0)
        {
            ImGui.SameLine();
            ImGui.SetNextItemWidth(-1);
            float sp = _state.SplitPos;
            if (ImGui.SliderFloat("##splitpos", ref sp, 0f, 1f, "Split %.2f"))
                _state.SplitPos = sp;
            if (ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
                _state.SplitPos = 0.50f;
        }
    }

    private void DrawBridgeStatusBar()
    {
        bool bridgeFound = _status != ColorConnectionStatus.BridgeNotInstalled ||
                           _opticsStatus != ColorConnectionStatus.BridgeNotInstalled;

        if (!bridgeFound)
        {
            ImGui.TextColored(new Vector4(1.00f, 0.38f, 0.38f, 1f),
                "● Unified Bridge v1.4.0+ not detected (install HelestheticStudioBridge.addon64).");
            return;
        }

        if (_status == ColorConnectionStatus.ReShadeEffectsOff || _opticsStatus == ColorConnectionStatus.ReShadeEffectsOff)
        {
            ImGui.TextColored(new Vector4(1.00f, 0.65f, 0.20f, 1f), "● ReShade / GShade Global Effects: OFF");
            ImGui.SameLine();
            if (ImGui.SmallButton("Enable Effects"))
            {
                _requestEnableSeq++;
                _opticsEnableReqSeq++;
            }
            return;
        }

        uint ver = Math.Max(_ipc.BridgeVersion, _opticsIpc.BridgeVersion);
        ImGui.TextColored(new Vector4(0.25f, 0.95f, 0.55f, 1f),
            $"● Bridge v{ver / 10000}.{(ver / 100) % 100}.{ver % 100}");

        ImGui.SameLine();
        ImGui.TextDisabled("|");
        ImGui.SameLine();

        // ColorStudio shader badge
        switch (_status)
        {
            case ColorConnectionStatus.ConnectedAndEnabled:
                ImGui.TextColored(new Vector4(0.25f, 0.95f, 0.55f, 1f), "● ColorStudio: ON");
                break;
            case ColorConnectionStatus.ShaderDisabled:
                ImGui.TextColored(new Vector4(1.00f, 0.78f, 0.22f, 1f), "● ColorStudio: OFF");
                ImGui.SameLine();
                if (ImGui.SmallButton("Enable##color"))
                    _requestEnableSeq++;
                break;
            default:
                ImGui.TextColored(new Vector4(1.00f, 0.42f, 0.35f, 1f), "● ColorStudio: Missing");
                break;
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("ReShade shader: Helesthetic_ColorStudio.fx (Channel 2)");

        ImGui.SameLine();
        ImGui.TextDisabled("|");
        ImGui.SameLine();

        // OpticsDOF shader badge
        switch (_opticsStatus)
        {
            case ColorConnectionStatus.ConnectedAndEnabled:
                ImGui.TextColored(new Vector4(0.25f, 0.95f, 0.55f, 1f), "● OpticsDOF: ON");
                break;
            case ColorConnectionStatus.ShaderDisabled:
                ImGui.TextColored(new Vector4(1.00f, 0.78f, 0.22f, 1f), "● OpticsDOF: OFF");
                ImGui.SameLine();
                if (ImGui.SmallButton("Enable##dof"))
                    _opticsEnableReqSeq++;
                break;
            case ColorConnectionStatus.BridgeNotInstalled:
                ImGui.TextColored(new Vector4(1.00f, 0.42f, 0.35f, 1f), "● OpticsDOF: Need Bridge v1.4+");
                break;
            default:
                ImGui.TextColored(new Vector4(1.00f, 0.42f, 0.35f, 1f), "● OpticsDOF: Missing");
                break;
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("ReShade shader: Helesthetic_OpticsDOF.fx (Channel 3)");
    }

    private void DrawActiveSensorIndicator()
    {
        var look = _state.ActiveLook;
        var cam = look.Camera;
        var opt = look.Optics;

        ImGui.TextDisabled("Sensor:");
        ImGui.SameLine();
        if (look.ProfileStrength <= 0.001f || string.Equals(cam.Brand, "Neutral", StringComparison.OrdinalIgnoreCase))
        {
            ImGui.TextDisabled($"[{cam.Brand}] {cam.Name}");
        }
        else
        {
            ImGui.TextColored(new Vector4(1.00f, 0.86f, 0.36f, 1f),
                $"[{cam.Brand}] {cam.Name} ({look.ProfileStrength * 100f:F0}%)");
        }

        ImGui.TextDisabled($"Lens: {opt.LensLabel} ({opt.SensorWidth:F1}mm)  |  DoF:");
        ImGui.SameLine();
        if (_state.DoFEnabled && (!_state.DoFGposeOnly || _clientState.IsGPosing))
            ImGui.TextColored(new Vector4(0.25f, 0.95f, 0.55f, 1f), $"ON ({_lastEffectiveFocalMm:F0}mm f/{opt.FNumber:F1})");
        else if (_state.DoFEnabled && _state.DoFGposeOnly)
            ImGui.TextColored(new Vector4(1.00f, 0.78f, 0.25f, 1f), "STANDBY (GPose)");
        else
            ImGui.TextDisabled("OFF");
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
            if (SliderWithUndo("Vignette Radius", ref vigR, 0.35f, 1.50f, "%.2f", 0.85f)) cam.VignetteRadius = vigR;

            float hal = cam.HalationStrength;
            if (SliderWithUndo("12-Tap Optical Halation", ref hal, 0f, 1f, "%.2f")) cam.HalationStrength = hal;

            if (cam.HalationStrength > 0.001f)
            {
                float ht = cam.HalationThreshold;
                if (SliderWithUndo("Halation Threshold", ref ht, 0.40f, 1.00f, "%.2f", 0.75f)) cam.HalationThreshold = ht;
                float hr = cam.HalationRadius;
                if (SliderWithUndo("Halation Radius", ref hr, 0.40f, 2.50f, "%.2f", 1.10f)) cam.HalationRadius = hr;
                Vector3 hTint = cam.HalationTint;
                if (ColorEdit3WithUndo("Halation Tint", ref hTint)) cam.HalationTint = hTint;
            }
        }

        if (ImGui.CollapsingHeader("Sensor Color Science & Tone Tuning (Data-Driven ISP)"))
        {
            float dens = cam.ColorDensity;
            if (SliderWithUndo("16-Bit Color Density (Sky/Foliage)", ref dens, 0f, 1f, "%.2f")) cam.ColorDensity = dens;

            float skin = cam.SkinProtect;
            if (SliderWithUndo("Skin Protect / Warmth", ref skin, 0f, 1f, "%.2f", 0.50f)) cam.SkinProtect = skin;

            float csat = cam.CamSatScale;
            if (SliderWithUndo("Sensor Saturation Scale", ref csat, 0f, 1.5f, "%.2f", 1.00f)) cam.CamSatScale = csat;

            float knee = cam.KneeStart;
            if (SliderWithUndo("Highlight Knee Start", ref knee, 0.30f, 0.90f, "%.2f", 0.65f)) cam.KneeStart = knee;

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
    //  TAB 2 — PHYSICALLY-BASED LENS OPTICS & 3D TARGET-AF DOF
    // ========================================================================
    private void DrawLensDofTab()
    {
        var opt = _state.Current.Optics;

        bool autoSync = _state.AutoSyncLensWithCamera;
        if (ImGui.Checkbox("Auto-Sync Sensor & Default Lens on Camera Change", ref autoSync))
            _state.AutoSyncLensWithCamera = autoSync;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("OFF (Default): Switching Camera ISP in Tab 1 leaves your current Lens & DoF unchanged.\nStarter Looks in the Presets tab always apply their signature Lens & DoF.");
        ImGui.SameLine();
        if (ImGui.SmallButton("Reset to Camera Lens"))
            _state.ResetOpticsToCurrentCamera();

        ImGui.Separator();
        ImGui.PushItemWidth(Math.Max(180f, ImGui.GetContentRegionAvail().X * 0.56f));

        // 1. Focus Engine (3D Target Eye-AF / Screen Point / Manual)
        if (ImGui.CollapsingHeader("Focus & 3D Target Eye-AF", ImGuiTreeNodeFlags.DefaultOpen))
        {
            int fm = opt.FocusMode;
            if (ImGui.Combo("Focus Mode", ref fm, FocusModes, FocusModes.Length))
            {
                _state.PushUndo();
                opt.FocusMode = fm;
            }

            if (opt.FocusMode == 0)
            {
                if (_cameraTracker.HasTargetTrack)
                {
                    ImGui.TextColored(new Vector4(0.35f, 0.92f, 0.62f, 1f),
                        $"Tracking: {_cameraTracker.TrackedSubjectName} ({_cameraTracker.TrackedDistanceMeters:F2}m) @ UV ({_cameraTracker.TrackedScreenUV.X:F2}, {_cameraTracker.TrackedScreenUV.Y:F2})");
                }
                else
                {
                    ImGui.TextColored(new Vector4(1.00f, 0.75f, 0.30f, 1f),
                        "Target off-screen or unavailable — falling back to Screen Point AF.");
                }

                float headY = opt.TargetHeadOffsetY;
                if (SliderWithUndo("Face / Eye Height Offset (m)", ref headY, 0.20f, 2.20f, "%.2f m", 1.48f))
                    opt.TargetHeadOffsetY = headY;
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Adjust height to lock cleanly onto eyes (Lalafell ~0.85m, Miqo'te/Au Ra ~1.45m, Elezen/Viera ~1.70m, Roe/Hrothgar ~1.95m).\nRight-click slider to reset.");
            }
            else if (opt.FocusMode == 1)
            {
                float fx = opt.FocusPointX;
                if (SliderWithUndo("Focus Point X", ref fx, 0.0f, 1.0f, "%.3f", 0.50f)) opt.FocusPointX = fx;
                float fy = opt.FocusPointY;
                if (SliderWithUndo("Focus Point Y", ref fy, 0.0f, 1.0f, "%.3f", 0.45f)) opt.FocusPointY = fy;
            }
            else
            {
                float md = opt.ManualFocusMeters;
                if (SliderWithUndo("Manual Focus Distance (m)", ref md, 0.30f, 150.0f, "%.2f m", 3.0f))
                    opt.ManualFocusMeters = md;
            }

            if (opt.FocusMode != 2)
            {
                int afm = opt.AutoFocusMetering;
                if (ImGui.Combo("AF Metering Mode", ref afm, AfMeteringModes, AfMeteringModes.Length))
                {
                    _state.PushUndo();
                    opt.AutoFocusMetering = afm;
                }

                float afr = opt.AutoFocusRadius;
                if (SliderWithUndo("AF Zone Radius", ref afr, 0.002f, 0.060f, "%.3f", 0.010f)) opt.AutoFocusRadius = afr;

                float fspd = opt.FocusSpeed;
                if (SliderWithUndo("Focus Pull Speed", ref fspd, 0.5f, 20.0f, "%.1f", 7.0f)) opt.FocusSpeed = fspd;
            }
        }

        // 2. Sensor & Lens Parameters
        if (ImGui.CollapsingHeader("Camera Sensor & Lens Optics", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.TextDisabled($"Quick Sensor Format ({opt.SensorFormatLabel}):");
            ImGui.SameLine();
            if (ImGui.SmallButton("MedFmt 53.7")) { _state.PushUndo(); opt.SensorWidth = 53.7f; }
            ImGui.SameLine();
            if (ImGui.SmallButton("FF 36.0")) { _state.PushUndo(); opt.SensorWidth = 36.0f; }
            ImGui.SameLine();
            if (ImGui.SmallButton("APS-C 23.5")) { _state.PushUndo(); opt.SensorWidth = 23.5f; }

            float sw = opt.SensorWidth;
            if (SliderWithUndo("Sensor Width (mm)", ref sw, 8.0f, 70.0f, "%.1f mm", 36.0f)) opt.SensorWidth = sw;

            bool syncFov = opt.SyncFocalLengthToCamera;
            if (ImGui.Checkbox("Sync Focal Length to Live GPose Zoom / FOV", ref syncFov))
            {
                _state.PushUndo();
                opt.SyncFocalLengthToCamera = syncFov;
            }

            if (opt.SyncFocalLengthToCamera && _cameraTracker.HasCamera)
            {
                ImGui.TextColored(new Vector4(0.45f, 0.85f, 1.0f, 1f),
                    $"Live Camera FOV: {_cameraTracker.LiveFovDeg:F1}°  ->  Effective Focal Length: {_lastEffectiveFocalMm:F1} mm");
            }
            else
            {
                float fl = opt.FocalLength;
                if (SliderWithUndo("Focal Length (mm)", ref fl, 14.0f, 200.0f, "%.0f mm", 50.0f)) opt.FocalLength = fl;
            }

            float fn = opt.FNumber;
            if (SliderWithUndo("Aperture (f-stop)", ref fn, 0.95f, 16.0f, "f/%.2f", 2.0f)) opt.FNumber = fn;

            float bs = opt.BlurScale;
            if (SliderWithUndo("Blur Strength Multiplier", ref bs, 0.05f, 1.50f, "%.2f", 0.48f)) opt.BlurScale = bs;

            float mb = opt.MaxBlur;
            if (SliderWithUndo("Max Blur Radius (px)", ref mb, 6.0f, 72.0f, "%.0f px", 36.0f)) opt.MaxBlur = mb;

            float fmDist = opt.FarMeters;
            if (SliderWithUndo("Depth Scale (Far Meters)", ref fmDist, 20.0f, 500.0f, "%.0f m", 120.0f)) opt.FarMeters = fmDist;
        }

        // 3. Bokeh Character & Anamorphic Geometry
        if (ImGui.CollapsingHeader("Bokeh Geometry & Vintage Character"))
        {
            int bl = opt.Blades;
            if (SliderIntWithUndo("Aperture Blades (0 = Round)", ref bl, 0, 12, 9))
                opt.Blades = bl;

            float bc = opt.BladeCurvature;
            if (SliderWithUndo("Blade Roundness", ref bc, 0.0f, 1.0f, "%.2f", 0.35f)) opt.BladeCurvature = bc;

            float br = opt.BladeRotation;
            if (SliderWithUndo("Blade Rotation (deg)", ref br, 0.0f, 360.0f, "%.0f°", 0.0f)) opt.BladeRotation = br;

            float ana = opt.AnamorphicRatio;
            if (SliderWithUndo("Anamorphic Squeeze", ref ana, 1.0f, 2.2f, "%.2fx", 1.00f)) opt.AnamorphicRatio = ana;

            float hlb = opt.HighlightBoost;
            if (SliderWithUndo("Bokeh Highlight Boost", ref hlb, 0.0f, 25.0f, "%.1f", 7.5f)) opt.HighlightBoost = hlb;

            float hlt = opt.HighlightThreshold;
            if (SliderWithUndo("Highlight Threshold", ref hlt, 0.10f, 1.0f, "%.2f", 0.55f)) opt.HighlightThreshold = hlt;

            float eb = opt.EdgeBright;
            if (SliderWithUndo("Bokeh Edge Ring (Spherical)", ref eb, 0.0f, 1.0f, "%.2f", 0.14f)) opt.EdgeBright = eb;

            float ce = opt.CatEye;
            if (SliderWithUndo("Cat-Eye Vignetting", ref ce, 0.0f, 1.0f, "%.2f", 0.22f)) opt.CatEye = ce;

            float ca = opt.ChromaticAberration;
            if (SliderWithUndo("Longitudinal CA (LoCA)", ref ca, 0.0f, 0.60f, "%.2f", 0.08f)) opt.ChromaticAberration = ca;
        }

        // 4. Quality & Diagnostics (Focus Peaking / CoC Map)
        if (ImGui.CollapsingHeader("Quality & Focus Diagnostics"))
        {
            int smp = opt.Samples;
            if (SliderIntWithUndo("Bokeh Samples", ref smp, 24, 128, 56))
                opt.Samples = smp;

            bool jit = opt.UseJitter;
            if (ImGui.Checkbox("IGN Spiral Jitter", ref jit)) opt.UseJitter = jit;
            ImGui.SameLine();
            bool pf = opt.EnablePostFilter;
            if (ImGui.Checkbox("4-Tap Tent Post-Filter", ref pf)) opt.EnablePostFilter = pf;

            int dbg = _state.DoFDebugMode;
            if (ImGui.Combo("DoF Debug View", ref dbg, DofDebugModes, DofDebugModes.Length))
                _state.DoFDebugMode = dbg;
        }

        ImGui.PopItemWidth();
    }

    // ========================================================================
    //  TAB 2 — PRIMARY TONE, CLARITY, TONEMAP & SOFT LIGHT POP
    // ========================================================================
    private void DrawToneTab()
    {
        var look = _state.Current;
        ImGui.PushItemWidth(Math.Max(180f, ImGui.GetContentRegionAvail().X * 0.56f));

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
            if (SliderWithUndo("Contrast Pivot", ref v, 0.05f, 0.85f, "%.3f", 0.435f)) look.ContrastPivot = v;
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
            if (SliderWithUndo("Clarity Radius", ref v, 0.5f, 4.0f, "%.2f", 1.75f)) look.ClarityRadius = v;
            v = look.ClarityEdgeProtect;
            if (SliderWithUndo("Anti-Halo Edge Protect", ref v, 0f, 1f, "%.2f", 0.65f)) look.ClarityEdgeProtect = v;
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
                if (SliderWithUndo("Tonemap Blend", ref tb, 0f, 1f, "%.2f", 1.0f)) look.TonemapBlend = tb;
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
                if (SliderWithUndo("Soft Light Color Boost", ref s3, 0f, 1f, "%.2f", 1.0f)) look.SoftLightChromaControl = s3;
            }

            bool dither = look.EnableDithering;
            if (ImGui.Checkbox("8-Bit Triangular IGN Dithering (Anti-Banding)", ref dither))
                look.EnableDithering = dither;
        }

        ImGui.PopItemWidth();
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
            if (SliderWithUndo("Wheels Sensitivity", ref ws, 0f, 1f, "%.2f", 0.35f))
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
                const float labelColW = 132f;
                const float gap = 4f;
                float availCells = MathF.Max(150f, ImGui.GetContentRegionAvail().X - labelColW);
                float cellW = MathF.Floor((availCells - gap * 2f) / 3f);

                ImGui.TextDisabled("Color Band");
                ImGui.SameLine(labelColW + 8f);
                ImGui.TextDisabled("Hue");
                ImGui.SameLine(labelColW + 8f + cellW + gap);
                ImGui.TextDisabled("Saturation");
                ImGui.SameLine(labelColW + 8f + (cellW + gap) * 2f);
                ImGui.TextDisabled("Luminance");

                for (int i = 0; i < 6; i++)
                {
                    ImGui.AlignTextToFramePadding();
                    ImGui.PushStyleColor(ImGuiCol.Text, HslBandColors[i]);
                    ImGui.TextUnformatted(HslBandNames[i]);
                    ImGui.PopStyleColor();
                    if (ImGui.IsItemHovered())
                    {
                        ImGui.SetTooltip($"{HslBandNames[i]} — Right-click label to reset entire band to 0.");
                        if (ImGui.IsMouseClicked(ImGuiMouseButton.Right) && look.UserHSL[i] != Vector3.Zero)
                        {
                            _state.PushUndo();
                            look.UserHSL[i] = Vector3.Zero;
                        }
                    }

                    Vector3 hsl = look.UserHSL[i];
                    bool bandChanged = false;

                    ImGui.SameLine(labelColW + 8f);
                    ImGui.SetNextItemWidth(cellW);
                    float h = hsl.X;
                    if (DragFloatWithUndo($"##hsl_h_{i}", ref h, 0.008f, -1f, 1f, "%+.2f")) { hsl.X = h; bandChanged = true; }

                    ImGui.SameLine(0, gap);
                    ImGui.SetNextItemWidth(cellW);
                    float s = hsl.Y;
                    if (DragFloatWithUndo($"##hsl_s_{i}", ref s, 0.008f, -1f, 1f, "%+.2f")) { hsl.Y = s; bandChanged = true; }

                    ImGui.SameLine(0, gap);
                    ImGui.SetNextItemWidth(cellW);
                    float l = hsl.Z;
                    if (DragFloatWithUndo($"##hsl_l_{i}", ref l, 0.008f, -1f, 1f, "%+.2f")) { hsl.Z = l; bandChanged = true; }

                    if (bandChanged)
                        look.UserHSL[i] = hsl;
                }
                ImGui.TextDisabled("Tip: Right-click any Hue/Sat/Luma cell (or band name) to reset to 0.");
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
                        // Apply the Starter Look's signature Lens & DoF while preserving Eye-AF calibration & quality
                        snap.Optics = _state.Current.Optics.Clone();
                        OpticsPresetCatalog.ApplyLensToExisting(snap.Optics, recipe.CameraId);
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

    private bool SliderWithUndo(string label, ref float val, float min, float max, string fmt, float defaultVal = 0f)
    {
        bool changed = ImGui.SliderFloat(label, ref val, min, max, fmt);
        if (ImGui.IsItemActivated())
            _state.PushUndo();

        if (ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
        {
            float resetVal = Math.Clamp(defaultVal, min, max);
            if (MathF.Abs(val - resetVal) > 1e-6f)
            {
                _state.PushUndo();
                val = resetVal;
                changed = true;
            }
        }
        return changed;
    }

    private bool SliderIntWithUndo(string label, ref int val, int min, int max, int defaultVal)
    {
        bool changed = ImGui.SliderInt(label, ref val, min, max);
        if (ImGui.IsItemActivated())
            _state.PushUndo();

        if (ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
        {
            int resetVal = Math.Clamp(defaultVal, min, max);
            if (val != resetVal)
            {
                _state.PushUndo();
                val = resetVal;
                changed = true;
            }
        }
        return changed;
    }

    private bool DragFloatWithUndo(string label, ref float val, float speed, float min, float max, string fmt = "%+.2f", float defaultVal = 0f)
    {
        bool changed = ImGui.DragFloat(label, ref val, speed, min, max, fmt);
        if (ImGui.IsItemActivated())
            _state.PushUndo();

        if (ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
        {
            float resetVal = Math.Clamp(defaultVal, min, max);
            if (MathF.Abs(val - resetVal) > 1e-6f)
            {
                _state.PushUndo();
                val = resetVal;
                changed = true;
            }
        }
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
        _opticsIpc.Dispose();
        _ipc.Dispose();
    }
}
