using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Bindings.ImGuizmo;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Plugin.Services;
using HelestheticStudio.UI;

namespace HelestheticStudio;

public sealed class LightingView
{
    private readonly StudioState _studio;
    private readonly SsgiState _ssgi;
    private readonly GodRaysState _godRays;
    private readonly SharedCameraTracker _cam;
    private readonly IClientState _clientState;
    private readonly ITargetManager _targetManager;
    private readonly IObjectTable _objectTable;
    private readonly string _presetDir;
    private readonly IesProfileManager _iesManager;
    private readonly IKeyState _keyState;
    private readonly LightingHistory _history = new();
    private bool _wasDelKeyDown = false;
    private int  _lastDelCheckFrame = -1;

    private int _activeTab = 0; // 0=Lights, 1=Darkroom/Material, 2=Shadows, 3=SSGI/AO, 4=GodRays, 5=Presets
    private string _newPresetName = string.Empty;
    private string _presetStatus = string.Empty;
    private string[] _presetFiles = [];
    private bool _wasGizmoUsing = false;
    private bool _wasGodRaysGizmoUsing = false;
    private Vector3 _dragPivot = Vector3.Zero;
    private Matrix4x4 _dragModel = Matrix4x4.Identity;
    private Quaternion _dragStartBasisQ = Quaternion.Identity;
    private bool _gizmoLocalSpace = false; // false=World, true=Local
    private readonly List<(int Idx, Vector3 Pos, Vector3 Tgt, Vector3 Mid, float Size, float PlaneH, float SpotAng, Vector3 Euler)> _dragSnapshots = [];
    private readonly TransformWidget _transformWidget = new();
    private Vector3 _groupEulerDeg = Vector3.Zero;
    private Vector3 _groupDragEuler = Vector3.Zero;
    private Vector3 _groupScale3 = Vector3.One;

    private static readonly string[] LightTypes =
        ["Softbox (Area)", "Spotlight (Cone)", "Point Light", "Directional (Sun)", "Tube Light (LED Bar)", "Ring Light (Halo)", "Spline Light (3D Curve)", "Plane Light (Rect)", "IES Light (Photometric)", "Spiral Light (3D Helix)"];
    private static readonly string[] LightTypeBadges = ["SOFT", "SPOT", "PNT", "SUN", "TUBE", "RING", "SPLN", "PLN", "IES", "SPIR"];
    private static readonly string[] GoboTypes = ["None", "Window Blinds", "Vertical Slats", "Studio Ring"];
    private static readonly string[] SplineShapeTypes = ["Smooth Arch (Bezier)", "S-Curve Wave", "Closed Halo Loop"];
    private static readonly string[] SpiralStyleTypes = ["Single Helix", "Double Helix (DNA)", "Tapered Vortex"];
    private static readonly string[] SpawnAnchorModes =
        ["Camera Focus (Brio/Ktisis)", "Selected Target (GPose)", "Local Player"];
    private static readonly string[] LightDebugViews =
    [
        "Final Studio Output",
        "Studio Light Contribution Only",
        "Shadow Buffer (Lights 1-3 RGB)",
        "Reconstructed Normals",
        "Before / After Split Screen",
        "Progressive Shadow Convergence",
        "G-Buffer RT0 Inspector (RGB | Alpha)",
        "G-Buffer RT1 Inspector (RGB | Alpha)",
        "G-Buffer RT2 Inspector (RGB | Alpha)",
    ];
    private static readonly string[] SsgiQualityModes =
        ["Auto (GPose Ultra / Gameplay Fast)", "Manual Custom Sliders"];
    private static readonly string[] SsgiDebugViews =
    [
        "Normal Output",
        "Indirect GI Bounce Only",
        "AO Visibility Only",
        "Combined Lighting (GI + AO)",
        "Reconstructed Normals",
        "Before / After Split Screen",
        "Temporal History Confidence",
    ];
    private static readonly string[] GodRaysSourceModes =
        ["Directional Angle (Parallel)", "Screen Source (2D Pad + Drag)", "3D World Source (3D Gizmo)", "Link Studio Light"];
    private static readonly string[] GodRaysDebugViews =
        ["Normal Output", "Bright Pass Mask", "Rays Only"];
    private static readonly Vector4[] GizmoPalette =
    [
        new(1.00f, 0.78f, 0.15f, 1f), // Gold
        new(0.15f, 0.85f, 1.00f, 1f), // Cyan
        new(1.00f, 0.25f, 0.85f, 1f), // Magenta
        new(0.35f, 1.00f, 0.40f, 1f), // Lime
        new(1.00f, 0.48f, 0.15f, 1f), // Orange
        new(0.62f, 0.40f, 1.00f, 1f), // Violet
        new(0.20f, 1.00f, 0.80f, 1f), // Mint
        new(1.00f, 0.35f, 0.45f, 1f), // Coral
        new(0.95f, 0.92f, 0.35f, 1f), // Lemon
        new(0.45f, 0.72f, 1.00f, 1f), // Sky
        new(1.00f, 0.60f, 0.80f, 1f), // Rose
        new(0.65f, 1.00f, 0.55f, 1f), // Pistachio
    ];

    public LightingView(
        StudioState studio,
        SsgiState ssgi,
        GodRaysState godRays,
        SharedCameraTracker cam,
        IClientState clientState,
        ITargetManager targetManager,
        IObjectTable objectTable,
        string presetDir,
        IesProfileManager iesManager,
        IKeyState keyState)
    {
        _studio = studio;
        _ssgi = ssgi;
        _godRays = godRays;
        _cam = cam;
        _clientState = clientState;
        _targetManager = targetManager;
        _objectTable = objectTable;
        _presetDir = presetDir;
        _iesManager = iesManager;
        _keyState = keyState;
        RefreshPresetList();
    }

    private bool IsAltHeld()   => ImGui.GetIO().KeyAlt   || _keyState[VirtualKey.MENU];
    private bool IsShiftHeld() => ImGui.GetIO().KeyShift || _keyState[VirtualKey.SHIFT];

    private bool PollDeleteJustPressed()
    {
        int f = ImGui.GetFrameCount();
        if (f == _lastDelCheckFrame) return false;
        _lastDelCheckFrame = f;

        bool delDown = _keyState[VirtualKey.DELETE] || ImGui.IsKeyDown(ImGuiKey.Delete);
        bool justPressed = delDown && !_wasDelKeyDown;
        _wasDelKeyDown = delDown;
        return justPressed;
    }

    private void PushUndo() => _history.PushUndo(_studio, _ssgi, _godRays);

    public StudioIconButtons.ToggleVisualState GetLightVisualState()
    {
        if (!_studio.BridgeActive) return StudioIconButtons.ToggleVisualState.Off;
        if (!_clientState.IsGPosing) return StudioIconButtons.ToggleVisualState.Standby;
        return StudioIconButtons.ToggleVisualState.Active;
    }

    public StudioIconButtons.ToggleVisualState GetSsgiVisualState()
    {
        if (!_ssgi.Enabled) return StudioIconButtons.ToggleVisualState.Off;
        if (_ssgi.GposeOnly && !_clientState.IsGPosing) return StudioIconButtons.ToggleVisualState.Standby;
        return StudioIconButtons.ToggleVisualState.Active;
    }

    public StudioIconButtons.ToggleVisualState GetGodRaysVisualState()
    {
        if (!_godRays.Enabled) return StudioIconButtons.ToggleVisualState.Off;
        if (_godRays.GposeOnly && !_clientState.IsGPosing) return StudioIconButtons.ToggleVisualState.Standby;
        return StudioIconButtons.ToggleVisualState.Active;
    }

    public void DrawWorkspace(
        Action drawUnifiedStatusBar,
        Action<Vector2> drawVerticalPreviewTool,
        ShaderConnectionStatus godRaysStatus = ShaderConnectionStatus.ShaderEnabled,
        bool godRaysHasUniforms = true,
        Action<Vector2>? drawPopoutTool = null,
        bool globalSnap45 = false)
    {
        _transformWidget.Snap45Enabled = globalSnap45;
        DrawStickyHeader(drawUnifiedStatusBar, drawVerticalPreviewTool, drawPopoutTool);

        int prevTab = _activeTab;
        _activeTab = StudioIconButtons.DrawLightingTabBar(_activeTab);
        ImGui.Spacing();

        if (ImGui.BeginChild("##LightingTabScrollContent", Vector2.Zero, false))
        {
            if (_activeTab != prevTab)
                ImGui.SetScrollY(0f);

            switch (_activeTab)
            {
                case 0: DrawLightsTab(); break;
                case 1: DrawDarkroomMaterialTab(); break;
                case 2: DrawShadowsTab(); break;
                case 3: DrawSsgiTab(); break;
                case 4: DrawGodRaysTab(godRaysStatus, godRaysHasUniforms); break;
                case 5: DrawPresetsTab(); break;
            }
        }
        ImGui.EndChild();
    }

    private void DrawStickyHeader(Action drawUnifiedStatusBar, Action<Vector2> drawVerticalPreviewTool, Action<Vector2>? drawPopoutTool)
    {
        Vector2 iconSize = new(40f, 34f);
        float rowStartY = ImGui.GetCursorPosY();
        float centerOffsetY = MathF.Max(0f, (iconSize.Y - ImGui.GetFrameHeight()) * 0.5f);

        var lightState = GetLightVisualState();
        string lightTip = lightState switch
        {
            StudioIconButtons.ToggleVisualState.Active  => "Studio Lighting: ON (LIVE GPose)\nClick to disable (0% GPU Passthrough).",
            StudioIconButtons.ToggleVisualState.Standby => "Studio Lighting: STANDBY (GPose Only)\nEnter /gpose to render 8-Light Studio Lighting.",
            _                                           => "Studio Lighting: OFF\nClick to enable 8-Light GPose Studio Lighting.",
        };
        if (StudioIconButtons.DrawLightToggleButton("##top_light_toggle", lightState, iconSize, lightTip))
        {
            _studio.BridgeActive = !_studio.BridgeActive;
            if (_studio.BridgeActive && !_studio.HasInitializedRig && _cam.HasCamera)
                SnapBuiltInPreset(0, pushUndo: false);
        }

        ImGui.SameLine(0, 6);
        ImGui.SetCursorPosY(rowStartY);

        var ssgiState = GetSsgiVisualState();
        string ssgiTip = ssgiState switch
        {
            StudioIconButtons.ToggleVisualState.Active  => "SSGI & AO Engine: ON (LIVE)\nLive-FOV & Motion-Aware Global Illumination.\nClick to disable.",
            StudioIconButtons.ToggleVisualState.Standby => "SSGI & AO Engine: STANDBY (GPose Only)\nClick to disable.",
            _                                           => "SSGI & AO Engine: OFF\nClick to enable Live-FOV Global Illumination & AO.",
        };
        if (StudioIconButtons.DrawSsgiToggleButton("##top_ssgi_toggle", ssgiState, iconSize, ssgiTip))
            _ssgi.Enabled = !_ssgi.Enabled;

        ImGui.SameLine(0, 6);
        ImGui.SetCursorPosY(rowStartY);

        var raysState = GetGodRaysVisualState();
        string raysTip = raysState switch
        {
            StudioIconButtons.ToggleVisualState.Active  => "GodRays Engine: ON (LIVE)\n3D-Tracked Volumetric Light Shafts.\nClick to disable.",
            StudioIconButtons.ToggleVisualState.Standby => "GodRays Engine: STANDBY (GPose Only)\nClick to disable.",
            _                                           => "GodRays Engine: OFF\nClick to enable 3D-Tracked Volumetric GodRays.",
        };
        if (StudioIconButtons.DrawGodRaysToggleButton("##top_godrays_toggle", raysState, iconSize, raysTip))
            _godRays.Enabled = !_godRays.Enabled;

        ImGui.SameLine(0, 6);
        ImGui.SetCursorPosY(rowStartY);
        if (StudioIconButtons.DrawPhotoModeToggleButton("##top_photomode", _studio.PhotoModeHideGizmos, new Vector2(34f, 34f),
            _studio.PhotoModeHideGizmos ? "Photo Mode: ON (All 3D Gizmos Hidden for Screenshot)\nClick to show gizmos."
                                        : "Photo Mode: OFF (3D Light Gizmos Visible)\nClick to hide gizmos cleanly for screenshot."))
            _studio.PhotoModeHideGizmos = !_studio.PhotoModeHideGizmos;

        float ctrlY = rowStartY + centerOffsetY;
        ImGui.SameLine(0, 10);
        ImGui.SetCursorPosY(ctrlY);
        bool ssgiGpose = _ssgi.GposeOnly;
        if (ImGui.Checkbox("SSGI GPose", ref ssgiGpose))
            _ssgi.GposeOnly = ssgiGpose;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Restrict SSGI to GPose only (0% FPS cost in Gameplay).\nUncheck to run SSGI in Gameplay too.");

        ImGui.SameLine(0, 10);
        ImGui.SetCursorPosY(ctrlY);
        ImGui.AlignTextToFramePadding();
        if (lightState == StudioIconButtons.ToggleVisualState.Active || ssgiState == StudioIconButtons.ToggleVisualState.Active || raysState == StudioIconButtons.ToggleVisualState.Active)
            ImGui.TextColored(new Vector4(0.25f, 0.95f, 0.55f, 1f), _clientState.IsGPosing ? "LIVE (GPose)" : "LIVE");
        else if (lightState == StudioIconButtons.ToggleVisualState.Standby || ssgiState == StudioIconButtons.ToggleVisualState.Standby || raysState == StudioIconButtons.ToggleVisualState.Standby)
            ImGui.TextColored(new Vector4(1.00f, 0.78f, 0.25f, 1f), "STANDBY");
        else
            ImGui.TextDisabled("OFF");

        ImGui.SetCursorPosY(rowStartY + iconSize.Y + ImGui.GetStyle().ItemSpacing.Y);

        // Row 2: Compact Studio Vector Utility Toolbar (Undo / Redo | Align to Camera | ... Reset All)
        Vector2 toolSize = new(28f, 24f);
        float row2Y = ImGui.GetCursorPosY();
        float rightEdgeX = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;

        if (StudioIconButtons.DrawToolUndoButton("##ltb_undo", _history.CanUndo, toolSize,
            _history.CanUndo ? "Undo last Lighting & GI edit" : "Undo (nothing to undo)"))
            _history.Undo(_studio, _ssgi, _godRays);

        ImGui.SameLine(0, 4);
        if (StudioIconButtons.DrawToolRedoButton("##ltb_redo", _history.CanRedo, toolSize,
            _history.CanRedo ? "Redo last Lighting & GI edit" : "Redo (nothing to redo)"))
            _history.Redo(_studio, _ssgi, _godRays);

        StudioIconButtons.DrawToolbarDivider(toolSize.Y);

        ImGui.SameLine(0, 6);
        if (StudioIconButtons.DrawAlignToCameraButton("##ltb_align", _studio.Lights.Count > 0, toolSize,
            "Align Existing Rig to Active Camera PoV\nRotates & re-centers your lights to face the current camera (ideal after switching to Ktisis Camera #2!)."))
            AlignExistingRigToLiveCamera();

        // Far-right: Pop-Out + Vertical Previewer + Reset Lighting, SSGI & GodRays button (undoable)
        ImGui.SameLine(0, 8);
        int rightBtnCount = drawPopoutTool != null ? 3 : 2;
        float rightGroupW = toolSize.X * rightBtnCount + 4f * (rightBtnCount - 1);
        float curRightX = MathF.Max(ImGui.GetCursorPosX(), rightEdgeX - rightGroupW);
        if (drawPopoutTool != null)
        {
            ImGui.SetCursorPos(new Vector2(curRightX, row2Y));
            drawPopoutTool(toolSize);
            curRightX += toolSize.X + 4f;
        }
        ImGui.SetCursorPos(new Vector2(curRightX, row2Y));
        drawVerticalPreviewTool(toolSize);

        float resetX = curRightX + toolSize.X + 4f;
        ImGui.SetCursorPos(new Vector2(resetX, row2Y));
        if (StudioIconButtons.DrawToolResetButton("##ltb_reset", toolSize,
            "Reset Lighting Material, Shadows, SSGI & GodRays to Defaults\n(Undoable via Undo button)"))
        {
            PushUndo();
            _studio.MasterExposureEV = 0.0f;
            _studio.SceneDimming = 0.45f;
            _studio.BackdropDimming = 0.25f;
            _studio.ResetMaterialDefaults();
            _studio.ResetShadowDefaults();
            _ssgi.ResetDefaults();
            _godRays.ResetDefaults();
        }

        ImGui.SetCursorPosY(row2Y + toolSize.Y + ImGui.GetStyle().ItemSpacing.Y);

        // Row 3: Full-width Master Studio Exposure EV slider (Right-click to reset to 0.00 EV)
        float exp = _studio.MasterExposureEV;
        ImGui.SetNextItemWidth(-1);
        if (SliderWithUndo("##studioMasterEV", ref exp, -3.0f, 3.0f, "Studio Light Exposure: %+.2f EV", 0.0f))
            _studio.MasterExposureEV = exp;

        drawUnifiedStatusBar();

        int activeShadows = 0;
        for (int s = 0; s < _studio.Lights.Count; s++)
            if (_studio.IsLightEffectivelyEnabled(_studio.Lights[s]) && _studio.Lights[s].CastShadow)
                activeShadows++;
        int usedShadowSlots = Math.Min(activeShadows, BridgeIpc.MaxShadowSlots);
        string gposeNote = _clientState.IsGPosing
            ? $"Lights: {_studio.Lights.Count}/{StudioState.MaxLights}  |  Shadows: {usedShadowSlots}/{BridgeIpc.MaxShadowSlots}"
            : "Lights: GPose Standby";
        string ssgiMode = _ssgi.Settings.QualityMode == 0 ? (_clientState.IsGPosing ? "Auto (Ultra)" : "Auto (Fast)") : $"{_ssgi.Settings.SliceCount}x{_ssgi.Settings.StepsPerDirection}";
        ImGui.TextDisabled($"{gposeNote}  |  FOV: {_cam.FovDeg:F1}°  |  SSGI: {ssgiMode}");
        ImGui.Separator();
    }

    // ========================================================================
    //  TAB 1 — 20 STUDIO LIGHTS & 3D GIZMO (VECTOR ICON CONTROLS)
    // ========================================================================
    private void DrawLightsTab()
    {
        if (!_clientState.IsGPosing)
        {
            ImGui.TextColored(new Vector4(1.00f, 0.78f, 0.25f, 1f),
                "Enter /gpose to position and render 3D World-Space Studio Lights.");
            ImGui.Spacing();
        }

        ImGui.PushItemWidth(Math.Max(180f, ImGui.GetContentRegionAvail().X * 0.56f));

        int anchor = _studio.SpawnAnchorMode;
        if (ImGui.Combo("Spawn Anchor", ref anchor, SpawnAnchorModes, SpawnAnchorModes.Length))
            _studio.SpawnAnchorMode = anchor;

        bool showGz = _studio.ShowViewportGizmo;
        if (ImGui.Checkbox("3D ImGuizmo", ref showGz)) _studio.ShowViewportGizmo = showGz;
        ImGui.SameLine();
        bool showWf = _studio.ShowShaderWireframe;
        if (ImGui.Checkbox("Shader Wireframe", ref showWf)) _studio.ShowShaderWireframe = showWf;

        // Clean 8px gap between checkboxes above and uniform 30x25 icon grid
        ImGui.Dummy(new Vector2(0f, 5f));

        // Compact Vector Icon Bar: 3D Gizmo Tools, Quick Rigs & Spawn Lights (uniform 28x25 grid!)
        Vector2 rigBtn = new(28f, 25f);
        Vector2 spBtn  = new(28f, 25f);
        float baseX    = ImGui.GetCursorPosX();
        float iconColX = baseX + MathF.Max(88f, ImGui.CalcTextSize($"Spawn ({StudioState.MaxLights}/{StudioState.MaxLights}):").X + 8f); // Unified left alignment column for all 3 rows!

        // Row 0: 3D Gizmo Mode (Move | Rotate | Scale  |  Whole Object | Edit Points  |  Select All)
        float gzRowY  = ImGui.GetCursorPosY();
        float gzTextY = gzRowY + MathF.Max(0f, (rigBtn.Y - ImGui.GetTextLineHeight()) * 0.5f);
        ImGui.SetCursorPos(new Vector2(baseX, gzTextY));
        ImGui.TextDisabled("3D Gizmo:");

        ImGui.SameLine();
        ImGui.SetCursorPos(new Vector2(iconColX, gzRowY));
        if (StudioIconButtons.DrawGizmoOpButton("##gz_move", 0, _studio.GizmoOperationMode == 0, rigBtn,
            $"3D Gizmo: Move (Translate)\nClick badge (1-{StudioState.MaxLights}) to select | Alt+Click or Alt+Drag gizmo to duplicate!"))
            _studio.GizmoOperationMode = 0;
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(gzRowY);
        if (StudioIconButtons.DrawGizmoOpButton("##gz_rot", 1, _studio.GizmoOperationMode == 1, rigBtn,
            "3D Gizmo: Rotate\nSpin/tilt LED Tubes, Spline Curves, Ring/Spot aim, or a selected group in 3D."))
        {
            _studio.GizmoOperationMode = 1;
            _studio.GizmoWholeObject = true;
        }
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(gzRowY);
        if (StudioIconButtons.DrawGizmoOpButton("##gz_scl", 2, _studio.GizmoOperationMode == 2, rigBtn,
            "3D Gizmo: Scale\nResize Tube/Spline length & arch, Ring/Softbox emitter size, or scale a whole group!"))
        {
            _studio.GizmoOperationMode = 2;
            _studio.GizmoWholeObject = true;
        }

        ImGui.SameLine(0, 6); ImGui.SetCursorPosY(gzRowY);
        {
            Vector2 dp = ImGui.GetCursorScreenPos();
            ImGui.Dummy(new Vector2(2f, rigBtn.Y));
            ImGui.GetWindowDrawList().AddLine(
                new Vector2(dp.X + 1f, dp.Y + 4f),
                new Vector2(dp.X + 1f, dp.Y + rigBtn.Y - 4f),
                ImGui.ColorConvertFloat4ToU32(new Vector4(0.45f, 0.48f, 0.56f, 0.38f)), 1.0f);
        }

        ImGui.SameLine(0, 6); ImGui.SetCursorPosY(gzRowY);
        if (StudioIconButtons.DrawGizmoScopeButton("##gz_obj", true, _studio.GizmoWholeObject, rigBtn,
            "Whole-Object Mode (Uniform)\nMove, Rotate, or Scale the entire light (or selected group) as one 3D object."))
            _studio.GizmoWholeObject = true;
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(gzRowY);
        if (StudioIconButtons.DrawGizmoScopeButton("##gz_pts", false, !_studio.GizmoWholeObject, rigBtn,
            "Edit Points Mode\nDrag individual Tube endpoints (A/B), Spline curve points (P0/P1/P2), or Aim Target."))
        {
            _studio.GizmoWholeObject = false;
            _studio.GizmoOperationMode = 0; // Individual points use Move gizmo
            if (_studio.SelectedLightIndex >= 0 && _studio.SelectedLightIndex < _studio.Lights.Count)
                _studio.SelectSingleLight(_studio.SelectedLightIndex);
        }

        ImGui.SameLine(0, 6); ImGui.SetCursorPosY(gzRowY);
        bool allSelected = _studio.Lights.Count > 1 && _studio.GetEffectiveSelectedIndices().Count == _studio.Lights.Count;
        if (StudioIconButtons.DrawSelectAllLightsButton("##gz_all", allSelected, _studio.Lights.Count > 1, rigBtn,
            allSelected
                ? "Group Selected: All Lights\nClick to return to single light selection (or Shift+Click any light on screen)."
                : "Select All Lights as Group\nMove, Rotate, or Scale your entire rig uniformly! (Tip: Shift+Click on screen to pick specific lights.)"))
        {
            if (allSelected) _studio.SelectSingleLight(Math.Clamp(_studio.SelectedLightIndex, 0, Math.Max(0, _studio.Lights.Count - 1)));
            else _studio.SelectAllLights();
        }

        ImGui.SameLine(0, 6); ImGui.SetCursorPosY(gzRowY);
        if (StudioIconButtons.DrawGizmoSpaceButton("##lgt_gz_space", _gizmoLocalSpace, new Vector2(58f, rigBtn.Y),
            _gizmoLocalSpace
                ? "Gizmo Orientation: LOCAL\nMove & Rotate axes follow the selected light's aim orientation.\nClick to switch to World axes."
                : "Gizmo Orientation: WORLD\nMove & Rotate axes stay aligned to World X/Y/Z.\nClick to switch to Local light axes."))
            _gizmoLocalSpace = !_gizmoLocalSpace;

        ImGui.SetCursorPos(new Vector2(baseX, gzRowY + rigBtn.Y + 5f));

        // Row A: Quick Rigs
        float rigRowY  = ImGui.GetCursorPosY();
        float rigTextY = rigRowY + MathF.Max(0f, (rigBtn.Y - ImGui.GetTextLineHeight()) * 0.5f);

        ImGui.SetCursorPos(new Vector2(baseX, rigTextY));
        ImGui.TextDisabled("Quick Rigs:");

        ImGui.SameLine();
        ImGui.SetCursorPos(new Vector2(iconColX, rigRowY));
        if (StudioIconButtons.DrawRigThreePointButton("##rig_3pt", rigBtn, "Quick Rig: Classic 3-Point Studio\nKey Softbox + Fill + Rim aligned to Camera PoV."))
            SnapBuiltInPreset(0);
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(rigRowY);
        if (StudioIconButtons.DrawRigRembrandtButton("##rig_rem", rigBtn, "Quick Rig: Dramatic Rembrandt\nHigh-contrast sculptural key + cool fill + warm rim."))
            SnapBuiltInPreset(1);
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(rigRowY);
        if (StudioIconButtons.DrawRigClamshellButton("##rig_clam", rigBtn, "Quick Rig: Clamshell Beauty\nSilky overhead key + under-chin fill + dual rims."))
            SnapBuiltInPreset(2);
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(rigRowY);
        if (StudioIconButtons.DrawRigGoboButton("##rig_gobo", rigBtn, "Quick Rig: Window Gobo Editorial\nCrisp window-blinds shadow projection + hair rim."))
            SnapBuiltInPreset(3);
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(rigRowY);
        if (StudioIconButtons.DrawRigNeonTubesButton("##rig_tubes", rigBtn, "Quick Rig: Dual Neon Tubes\nVisible 3D Amber & Cyan LED bars flanking your character + soft face fill."))
            SnapBuiltInPreset(4);
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(rigRowY);
        if (StudioIconButtons.DrawRigRingHaloButton("##rig_ring", rigBtn, "Quick Rig: Beauty Ring + Spline Halo\nFront 3D Ring Light catchlight + glowing curved Spline Arch behind subject."))
            SnapBuiltInPreset(5);

        ImGui.SameLine(0, 6); ImGui.SetCursorPosY(rigRowY);
        {
            Vector2 dp = ImGui.GetCursorScreenPos();
            ImGui.Dummy(new Vector2(2f, rigBtn.Y));
            ImGui.GetWindowDrawList().AddLine(
                new Vector2(dp.X + 1f, dp.Y + 4f),
                new Vector2(dp.X + 1f, dp.Y + rigBtn.Y - 4f),
                ImGui.ColorConvertFloat4ToU32(new Vector4(0.45f, 0.48f, 0.56f, 0.38f)), 1.0f);
        }
        ImGui.SameLine(0, 6); ImGui.SetCursorPosY(rigRowY);
        if (StudioIconButtons.DrawAlignToCameraButton("##rig_align", _studio.Lights.Count > 0, rigBtn,
            "Align Existing Rig to Active Camera PoV"))
            AlignExistingRigToLiveCamera();

        ImGui.SetCursorPos(new Vector2(baseX, rigRowY + rigBtn.Y + 5f));

        // Row B1 (Non-Visible Studio Lights) + Row B2 (Visible 3D Neon Lights)
        // Single "Lighting:" label vertically centered between both rows, with Clear All aligned to bottom row.
        bool canSpawn = _studio.Lights.Count < StudioState.MaxLights;
        float spRowY = ImGui.GetCursorPosY();
        float neonRowY = spRowY + spBtn.Y + 4f;
        float spRightEdge = baseX + ImGui.GetContentRegionAvail().X;
        float twoRowH = spBtn.Y * 2f + 4f;
        float lightingTextY = spRowY + MathF.Max(0f, (twoRowH - ImGui.GetTextLineHeight()) * 0.5f);

        ImGui.SetCursorPos(new Vector2(baseX, lightingTextY));
        ImGui.TextUnformatted("Lighting:");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"Spawn Studio & 3D Neon Lights ({_studio.Lights.Count}/{StudioState.MaxLights})\nTop Row: Non-Visible Studio Lights (Softbox, Spot, Point, Sun, IES)\nBottom Row: Visible 3D Neon Lights (Tube, Ring, Spline, Plane, Spiral)");

        // Row B1: Non-Visible Studio Lights (Softbox, Spotlight, Point, Sun, IES)
        ImGui.SetCursorPos(new Vector2(iconColX, spRowY));
        if (StudioIconButtons.DrawSpawnSoftboxButton("##sp_soft", canSpawn, spBtn, "Spawn +Softbox (Area Light)\nNon-visible studio light aiming at subject."))
            SpawnNewLight(0);
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(spRowY);
        if (StudioIconButtons.DrawSpawnSpotlightButton("##sp_spot", canSpawn, spBtn, "Spawn +Spotlight (Cone + Gobo)\nNon-visible directional cone aiming at subject."))
            SpawnNewLight(1);
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(spRowY);
        if (StudioIconButtons.DrawSpawnPointLightButton("##sp_point", canSpawn, spBtn, "Spawn +Point Light (Omnidirectional)\nNon-visible 360° point light."))
            SpawnNewLight(2);
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(spRowY);
        if (StudioIconButtons.DrawSpawnSunLightButton("##sp_sun", canSpawn, spBtn, "Spawn +Directional / Sun Light\nParallel directional rays from Camera PoV."))
            SpawnNewLight(3);
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(spRowY);
        if (StudioIconButtons.DrawSpawnIesLightButton("##sp_ies", canSpawn, spBtn, "Spawn +IES Photometric Light\nReal IESNA LM-63 .ies files + 6 built-in studio photometric profiles!"))
            SpawnNewLight(8);

        // Row B2: Visible 3D Neon-Capable Lights (Tube, Ring, Spline, Plane, Spiral) + Far-right Clear All
        ImGui.SetCursorPos(new Vector2(iconColX, neonRowY));
        if (StudioIconButtons.DrawSpawnTubeLightButton("##sp_tube", canSpawn, spBtn, "Spawn +Tube Light (3D LED Bar)\nSupports Visible 3D Neon + elongated reflections."))
            SpawnNewLight(4);
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(neonRowY);
        if (StudioIconButtons.DrawSpawnRingLightButton("##sp_ring", canSpawn, spBtn, "Spawn +Ring Light (3D Halo)\nSupports Visible 3D Neon + circular catchlight."))
            SpawnNewLight(5);
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(neonRowY);
        if (StudioIconButtons.DrawSpawnSplineLightButton("##sp_spline", canSpawn, spBtn, "Spawn +Spline Light (3D Curve)\nSupports Visible 3D Neon (Arch / S-Curve / Halo Loop)."))
            SpawnNewLight(6);
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(neonRowY);
        if (StudioIconButtons.DrawSpawnPlaneLightButton("##sp_plane", canSpawn, spBtn, "Spawn +Plane Light (V-Ray Rect Softbox)\nSupports Visible 3D Panel + rectangular catchlights."))
            SpawnNewLight(7);
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(neonRowY);
        if (StudioIconButtons.DrawSpawnSpiralLightButton("##sp_spiral", canSpawn, spBtn, "Spawn +3D Spiral / Helix Neon\nSupports Visible 3D Neon (Single / Double DNA / Tapered Vortex)."))
            SpawnNewLight(9);

        // Far-right isolated Clear All trash icon aligned with the bottom (3D Neon) row
        ImGui.SameLine(0, 8);
        float clearX = MathF.Max(ImGui.GetCursorPosX(), spRightEdge - rigBtn.X);
        ImGui.SetCursorPos(new Vector2(clearX, neonRowY));
        if (StudioIconButtons.DrawToolTrashButton("##sp_clear", _studio.Lights.Count > 0, rigBtn,
            "Clear All Lights\nRemoves all studio lights (Undoable via Undo button)."))
        {
            PushUndo();
            _studio.ClearAllLights();
        }

        // Clean 10px breathing space between Spawn icons and Light Lister box
        ImGui.SetCursorPos(new Vector2(baseX, neonRowY + spBtn.Y + 10f));

        // Light Lister with Crisp Vector Icons (Power, Solo Star, Duplicate, Delete)
        if (_studio.Lights.Count == 0)
        {
            ImGui.TextDisabled("No lights spawned. Click a Spawn icon or Quick Rig above.");
        }
        else
        {
            if (ImGui.BeginChild("LightLister", new Vector2(0, Math.Min(180, _studio.Lights.Count * 26 + 12)), true))
            {
                int deleteIdx = -1;
                int dupIdx = -1;
                Vector2 miniBtn = new(22f, 20f);

                int shadowAssigned = 0;
                for (int i = 0; i < _studio.Lights.Count; i++)
                {
                    var l = _studio.Lights[i];
                    var col = GizmoPalette[i % GizmoPalette.Length];
                    bool isSel = _studio.IsLightSelected(i);
                    bool effOn = _studio.IsLightEffectivelyEnabled(l);
                    bool getsShadowSlot = false;
                    if (effOn && l.CastShadow)
                    {
                        if (shadowAssigned < BridgeIpc.MaxShadowSlots)
                        {
                            getsShadowSlot = true;
                            shadowAssigned++;
                        }
                    }

                    ImGui.PushID(i);
                    ImGui.ColorButton("##col", col, ImGuiColorEditFlags.NoTooltip | ImGuiColorEditFlags.NoPicker, new Vector2(10, 20));
                    ImGui.SameLine(0, 4);

                    if (StudioIconButtons.DrawMiniPowerButton("##pwr", l.Enabled, effOn, miniBtn,
                        l.Enabled ? "Light: ON (Click to mute)" : "Light: OFF (Click to enable)"))
                    {
                        PushUndo();
                        l.Enabled = !l.Enabled;
                    }
                    ImGui.SameLine(0, 3);

                    if (StudioIconButtons.DrawMiniSoloButton("##solo", l.Solo, miniBtn,
                        l.Solo ? "Solo: ON (Click to un-solo)\nShift+Click: Multi-Solo" : "Solo Light (Isolate only this light)\nShift+Click: Multi-Solo"))
                    {
                        PushUndo();
                        if (IsShiftHeld())
                        {
                            l.Solo = !l.Solo;
                        }
                        else
                        {
                            bool hadOtherSolos = false;
                            for (int si = 0; si < _studio.Lights.Count; si++)
                            {
                                if (si != i && _studio.Lights[si].Solo)
                                {
                                    _studio.Lights[si].Solo = false;
                                    hadOtherSolos = true;
                                }
                            }
                            l.Solo = hadOtherSolos ? true : !l.Solo;
                        }
                    }
                    ImGui.SameLine(0, 6);

                    float availNameW = MathF.Max(110f, ImGui.GetContentRegionAvail().X - (miniBtn.X * 2f + 10f));
                    string badge = l.Type >= 0 && l.Type < LightTypeBadges.Length ? LightTypeBadges[l.Type] : "LGT";
                    string shadTag = !l.CastShadow ? "" : (effOn && !getsShadowSlot ? " [Sh:Full]" : " [Sh]");
                    if (ImGui.Selectable($"{i + 1}. [{badge}] {l.Name}{shadTag}##sel", isSel, ImGuiSelectableFlags.None, new Vector2(availNameW, 20)))
                    {
                        if (IsAltHeld() && canSpawn)
                            dupIdx = i;
                        else if (IsShiftHeld())
                            _studio.ToggleMultiSelectLight(i);
                        else
                            _studio.SelectSingleLight(i);
                    }
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip("Click: Select | Shift+Click: Group | Alt+Click: Duplicate | Del: Delete\nTip: Hold Alt + Drag on the 3D Gizmo to duplicate while moving/rotating/scaling!");

                    ImGui.SameLine(0, 4);
                    if (StudioIconButtons.DrawMiniDuplicateButton("##dup", canSpawn, miniBtn, "Duplicate Light"))
                        dupIdx = i;

                    ImGui.SameLine(0, 3);
                    if (StudioIconButtons.DrawMiniDeleteButton("##del", miniBtn, "Delete Light (Undoable)"))
                        deleteIdx = i;

                    ImGui.PopID();
                }

                if (dupIdx >= 0) { PushUndo(); _studio.DuplicateLight(dupIdx); }
                if (deleteIdx >= 0) { PushUndo(); _studio.DeleteLight(deleteIdx); }
            }
            ImGui.EndChild();

            // Support Delete key inside Light Lister even when 3D Viewport Gizmo is turned off
            if (!_studio.ShowViewportGizmo && _clientState.IsGPosing && _studio.Lights.Count > 0
                && !ImGui.GetIO().WantTextInput && !ImGui.IsAnyItemActive()
                && ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows)
                && PollDeleteJustPressed())
            {
                PushUndo();
                _studio.DeleteSelectedLights();
            }
        }

        // Selected Light Inspector (all edits Undo-tracked!)
        if (_studio.SelectedLightIndex >= 0 && _studio.SelectedLightIndex < _studio.Lights.Count)
        {
            var light = _studio.Lights[_studio.SelectedLightIndex];
            ImGui.Separator();

            string nameBuf = light.Name;
            if (ImGui.InputText("Light Name", ref nameBuf, 48)) light.Name = nameBuf;

            // Ktisis / Brio-Style 3D Transform Panel (Interactive Trackball Sphere + Color-Coded Pos / Rot / Scale)
            var selGroup = _studio.GetEffectiveSelectedIndices();
            bool isGroupSel = selGroup.Count > 1;
            bool editWhole = _studio.GizmoWholeObject || isGroupSel;

            Vector3 activePos;
            string badgeTxt;
            if (isGroupSel)
            {
                Vector3 sum = Vector3.Zero;
                foreach (int gi in selGroup) sum += StudioState.GetLightPivot(_studio.Lights[gi]);
                activePos = sum / selGroup.Count;
                badgeTxt = $"Group ({selGroup.Count} Lights)";
            }
            else if (!editWhole)
            {
                int hm = ResolveHandleMode(light);
                activePos = hm == 1 ? light.WorldTarget : (hm == 2 ? light.WorldMid : light.WorldPos);
                badgeTxt = hm == 2 ? "Point: Mid P1" : (hm == 1 ? "Point: End / Aim" : "Point: Origin / Start");
            }
            else
            {
                activePos = StudioState.GetLightPivot(light);
                badgeTxt = $"{_studio.SelectedLightIndex + 1}: {light.Name}";
            }

            Vector3 curEuler;
            if (!isGroupSel && StudioState.HasDirectionalOrientation(light))
            {
                // Always display the true 3D World orientation (Pitch / Yaw / Roll) from live light geometry!
                curEuler = TransformWidget.QuatToEulerDeg(StudioState.ComputeLightWorldRotation(light));
                light.GizmoEulerDeg = curEuler;
            }
            else
            {
                curEuler = isGroupSel ? _groupEulerDeg : light.GizmoEulerDeg;
            }
            Vector3 curScale = isGroupSel ? _groupScale3 : light.GizmoScale3;

            Vector3? aimDirWorld = null;
            if (!isGroupSel && light.Type != 2)
            {
                Vector3 rawAim = light.WorldTarget - light.WorldPos;
                if (rawAim.LengthSquared() > 1e-6f)
                    aimDirWorld = Vector3.Normalize(rawAim);
            }

            var tr = _transformWidget.Draw(
                "light_transform",
                activePos,
                curEuler,
                curScale,
                _studio.GizmoOperationMode,
                _cam.HasCamera ? _cam.CamRight : Vector3.UnitX,
                _cam.HasCamera ? _cam.CamUp : Vector3.UnitY,
                _cam.HasCamera ? _cam.CamForward : Vector3.UnitZ,
                badgeTxt,
                _cam.HasCamera,
                aimDirWorld);

            if (tr.BeginUndo) PushUndo();
            if (tr.RequestedGizmoOp >= 0)
            {
                _studio.GizmoOperationMode = tr.RequestedGizmoOp;
                if (tr.RequestedGizmoOp != 0) _studio.GizmoWholeObject = true;
            }

            // Apply Position Delta
            if (tr.PositionDelta.LengthSquared() > 1e-10f)
            {
                if (!editWhole && !isGroupSel)
                {
                    int hm = ResolveHandleMode(light);
                    if (hm == 1) light.WorldTarget += tr.PositionDelta;
                    else if (hm == 2) light.WorldMid += tr.PositionDelta;
                    else light.WorldPos += tr.PositionDelta;
                }
                else
                {
                    foreach (int gi in selGroup)
                    {
                        var gl = _studio.Lights[gi];
                        gl.WorldPos    += tr.PositionDelta;
                        gl.WorldTarget += tr.PositionDelta;
                        gl.WorldMid    += tr.PositionDelta;
                    }
                }
            }

            // Apply Rotation Delta (or Reset Rotation)
            if (tr.ResetRotation)
            {
                Quaternion invQ = (!isGroupSel && StudioState.HasDirectionalOrientation(light))
                    ? Quaternion.Inverse(StudioState.ComputeLightWorldRotation(light))
                    : Quaternion.Inverse(TransformWidget.EulerDegToQuat(curEuler));
                foreach (int gi in selGroup)
                {
                    var gl = _studio.Lights[gi];
                    gl.WorldPos    = activePos + Vector3.Transform(gl.WorldPos - activePos, invQ);
                    gl.WorldTarget = activePos + Vector3.Transform(gl.WorldTarget - activePos, invQ);
                    gl.WorldMid    = activePos + Vector3.Transform(gl.WorldMid - activePos, invQ);
                    if (gl.Type == 7) gl.SpotAngle = 0f;
                    if (!isGroupSel) gl.GizmoEulerDeg = Vector3.Zero;
                }
                if (isGroupSel) _groupEulerDeg = Vector3.Zero;
            }
            else if (tr.RotationChanged)
            {
                foreach (int gi in selGroup)
                {
                    var gl = _studio.Lights[gi];
                    Vector3 oldPlaneU = Vector3.Zero;
                    if (gl.Type == 7)
                        StudioState.GetPlaneWorldBasis(gl.WorldPos, gl.WorldTarget, gl.SpotAngle, out oldPlaneU, out _);

                    gl.WorldPos    = activePos + Vector3.Transform(gl.WorldPos - activePos, tr.RotationDelta);
                    gl.WorldTarget = activePos + Vector3.Transform(gl.WorldTarget - activePos, tr.RotationDelta);
                    gl.WorldMid    = activePos + Vector3.Transform(gl.WorldMid - activePos, tr.RotationDelta);

                    if (gl.Type == 7)
                    {
                        var newPlaneU = Vector3.Transform(oldPlaneU, tr.RotationDelta);
                        gl.SpotAngle = StudioState.ComputePlaneRollDeg(gl.WorldPos, gl.WorldTarget, newPlaneU);
                    }
                }
                if (isGroupSel) _groupEulerDeg = tr.NewEulerDeg;
                else light.GizmoEulerDeg = StudioState.HasDirectionalOrientation(light)
                    ? TransformWidget.QuatToEulerDeg(StudioState.ComputeLightWorldRotation(light))
                    : tr.NewEulerDeg;
            }

            // Apply Scale Ratio (or Reset Scale)
            if (tr.ResetScale)
            {
                Vector3 invS = new(1f / MathF.Max(curScale.X, 0.05f), 1f / MathF.Max(curScale.Y, 0.05f), 1f / MathF.Max(curScale.Z, 0.05f));
                ApplyScaleToSelection(selGroup, activePos, invS);
                if (isGroupSel) _groupScale3 = Vector3.One;
                else light.GizmoScale3 = Vector3.One;
            }
            else if (tr.ScaleChanged)
            {
                ApplyScaleToSelection(selGroup, activePos, tr.ScaleRatio);
                if (isGroupSel) _groupScale3 = tr.NewScale;
                else light.GizmoScale3 = tr.NewScale;
            }

            ImGui.Spacing();

            if (light.Type == 6)
            {
                int dragMode = _studio.GizmoWholeObject ? -1 : Math.Clamp(_studio.GizmoHandleMode, 0, 2);
                if (ImGui.RadioButton("Whole Spline", ref dragMode, -1)) { _studio.GizmoWholeObject = true; }
                ImGui.SameLine();
                if (ImGui.RadioButton("Start P0", ref dragMode, 0)) { _studio.GizmoWholeObject = false; _studio.GizmoHandleMode = 0; _studio.GizmoOperationMode = 0; }
                ImGui.SameLine();
                if (ImGui.RadioButton("Mid P1", ref dragMode, 2)) { _studio.GizmoWholeObject = false; _studio.GizmoHandleMode = 2; _studio.GizmoOperationMode = 0; }
                ImGui.SameLine();
                if (ImGui.RadioButton("End P2", ref dragMode, 1)) { _studio.GizmoWholeObject = false; _studio.GizmoHandleMode = 1; _studio.GizmoOperationMode = 0; }
            }
            else if (light.Type == 4 || light.Type == 9)
            {
                int dragMode = _studio.GizmoWholeObject ? -1 : (_studio.GizmoHandleMode == 1 ? 1 : 0);
                string wholeLbl = light.Type == 9 ? "Whole Spiral" : "Whole Tube";
                string ptALbl   = light.Type == 9 ? "Base" : "End A";
                string ptBLbl   = light.Type == 9 ? "Top"  : "End B";
                if (ImGui.RadioButton(wholeLbl, ref dragMode, -1)) { _studio.GizmoWholeObject = true; }
                ImGui.SameLine();
                if (ImGui.RadioButton(ptALbl, ref dragMode, 0)) { _studio.GizmoWholeObject = false; _studio.GizmoHandleMode = 0; _studio.GizmoOperationMode = 0; }
                ImGui.SameLine();
                if (ImGui.RadioButton(ptBLbl, ref dragMode, 1)) { _studio.GizmoWholeObject = false; _studio.GizmoHandleMode = 1; _studio.GizmoOperationMode = 0; }
            }
            else if (light.Type == 1 || light.Type == 3 || light.Type == 5 || light.Type == 7 || light.Type == 8)
            {
                int dragMode = _studio.GizmoWholeObject ? -1 : (_studio.GizmoHandleMode == 1 ? 1 : 0);
                string wholeLbl = light.Type == 5 ? "Whole Ring" : (light.Type == 7 ? "Whole Plane" : (light.Type == 8 ? "Whole IES" : "Whole Light"));
                if (ImGui.RadioButton(wholeLbl, ref dragMode, -1)) { _studio.GizmoWholeObject = true; }
                ImGui.SameLine();
                if (ImGui.RadioButton("Origin", ref dragMode, 0)) { _studio.GizmoWholeObject = false; _studio.GizmoHandleMode = 0; _studio.GizmoOperationMode = 0; }
                ImGui.SameLine();
                if (ImGui.RadioButton("Aim (+)", ref dragMode, 1)) { _studio.GizmoWholeObject = false; _studio.GizmoHandleMode = 1; _studio.GizmoOperationMode = 0; }
            }
            else
            {
                _studio.GizmoWholeObject = true;
                _studio.GizmoHandleMode = 0;
            }

            int type = Math.Clamp(light.Type, 0, LightTypes.Length - 1);
            if (ImGui.Combo("Light Type", ref type, LightTypes, LightTypes.Length))
            {
                PushUndo();
                light.Type = type;
                if (type == 4 && Vector3.Distance(light.WorldPos, light.WorldTarget) < 0.25f)
                    light.WorldTarget = light.WorldPos + new Vector3(0f, 1.5f, 0f);
                if (type == 6 && Vector3.Distance(light.WorldMid, 0.5f * (light.WorldPos + light.WorldTarget)) < 0.05f)
                    light.WorldMid = 0.5f * (light.WorldPos + light.WorldTarget) + new Vector3(0f, 0.85f, 0f);
                if (type == 4 || type == 6) light.Size = Math.Clamp(light.Size, 0.02f, 0.12f);
                if (type == 5) light.Size = Math.Clamp(light.Size, 0.35f, 1.25f);
                if (type == 9)
                {
                    if (Vector3.Distance(light.WorldPos, light.WorldTarget) < 0.35f)
                        light.WorldTarget = light.WorldPos + new Vector3(0f, 2.0f, 0f);
                    light.Size = Math.Clamp(light.Size, 0.25f, 1.50f);
                    light.SpotAngle = Math.Clamp(light.SpotAngle, 0.5f, 8.0f);
                    if (light.SpotAngle > 8.0f) light.SpotAngle = 3.0f;
                    light.SpotSoftness = Math.Clamp(light.SpotSoftness, 0.15f, 2.0f);
                    if (light.VisibleGlow < 0.05f) light.VisibleGlow = 0.95f;
                }
            }

            float kelvin = light.Kelvin;
            if (SliderWithUndo("Color Temp (Kelvin)", ref kelvin, 1800f, 10000f, "%.0f K")) light.Kelvin = kelvin;

            var tint = light.Tint;
            if (ColorEdit3WithUndo("Creative Gel Tint", ref tint)) light.Tint = tint;

            float intensity = light.Intensity;
            if (SliderWithUndo("Intensity", ref intensity, 0f, 10f, "%.2f")) light.Intensity = intensity;

            float size = light.Size;
            if (light.Type == 4 || light.Type == 6)
            {
                if (SliderWithUndo("Tube Radius (m)", ref size, 0.015f, 0.40f, "%.3f m")) light.Size = size;
            }
            else if (light.Type == 5)
            {
                if (SliderWithUndo("Ring Radius (m)", ref size, 0.15f, 2.50f, "%.2f m")) light.Size = size;
                float thick = light.TubeThickness;
                if (SliderWithUndo("Ring Thickness (m)", ref thick, 0.015f, 0.25f, "%.3f m")) light.TubeThickness = thick;
            }
            else if (light.Type == 7)
            {
                if (SliderWithUndo("Plane Width (m)", ref size, 0.12f, 6.00f, "%.2f m")) light.Size = size;
                float ph = light.PlaneHeight;
                if (SliderWithUndo("Plane Height (m)", ref ph, 0.12f, 6.00f, "%.2f m")) light.PlaneHeight = ph;
                float roll = light.SpotAngle;
                if (SliderWithUndo("Plane Roll (Deg)", ref roll, -180f, 180f, "%.1f°")) light.SpotAngle = roll;
                bool dbl = light.Gobo == 1;
                if (ImGui.Checkbox("Double-Sided Emission (Plane)", ref dbl)) { PushUndo(); light.Gobo = dbl ? 1 : 0; }
            }
            else if (light.Type == 9)
            {
                int style = Math.Clamp(light.Gobo, 0, SpiralStyleTypes.Length - 1);
                if (ImGui.Combo("Spiral Style", ref style, SpiralStyleTypes, SpiralStyleTypes.Length))
                {
                    PushUndo();
                    light.Gobo = style;
                    if (style == 2 && light.SpotSoftness > 0.75f)
                        light.SpotSoftness = 0.25f;
                    else if (style != 2 && MathF.Abs(light.SpotSoftness - 0.25f) < 0.05f)
                        light.SpotSoftness = 1.0f;
                }
                if (SliderWithUndo("Spiral Radius (m)", ref size, 0.10f, 3.00f, "%.2f m")) light.Size = size;
                float turns = Math.Clamp(light.SpotAngle, 0.5f, 8.0f);
                if (SliderWithUndo("Spiral Turns", ref turns, 0.5f, 8.0f, "%.1f turns")) light.SpotAngle = turns;
                float taper = Math.Clamp(light.SpotSoftness, 0.05f, 2.50f);
                if (SliderWithUndo("Top Taper Ratio", ref taper, 0.05f, 2.50f, "%.2fx")) light.SpotSoftness = taper;
                float thick = light.TubeThickness;
                if (SliderWithUndo("Neon Tube Thickness", ref thick, 0.012f, 0.25f, "%.3f m")) light.TubeThickness = thick;
            }
            else
            {
                if (SliderWithUndo("Emitter Size (m)", ref size, 0.05f, 4f, "%.2f m")) light.Size = size;
            }

            float range = light.Range;
            if (SliderWithUndo("Falloff Range (m)", ref range, 1f, 30f, "%.1f m")) light.Range = range;

            if (light.Type == 1)
            {
                float angle = light.SpotAngle;
                if (SliderWithUndo("Cone Angle (Deg)", ref angle, 5f, 85f, "%.1f°")) light.SpotAngle = angle;
                float soft = light.SpotSoftness;
                if (SliderWithUndo("Cone Softness", ref soft, 0.05f, 1f, "%.2f")) light.SpotSoftness = soft;
                int gobo = light.Gobo;
                if (ImGui.Combo("Gobo Pattern", ref gobo, GoboTypes, GoboTypes.Length)) { PushUndo(); light.Gobo = gobo; }
            }
            else if (light.Type == 6)
            {
                int shape = Math.Clamp(light.Gobo, 0, SplineShapeTypes.Length - 1);
                if (ImGui.Combo("Spline Shape", ref shape, SplineShapeTypes, SplineShapeTypes.Length))
                {
                    PushUndo();
                    light.Gobo = shape;
                }
            }
            else if (light.Type == 8)
            {
                DrawIesInspectorSection(light);
            }

            if ((light.Type >= 4 && light.Type <= 7) || light.Type == 9)
            {
                float vGlow = light.VisibleGlow;
                if (SliderWithUndo("Visible 3D Neon (0=Off)", ref vGlow, 0f, 4f, "%.2f"))
                    light.VisibleGlow = vGlow;
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("0.00 = Invisible studio light (lighting & reflections only).\n> 0.00 = Renders a glowing depth-occluded 3D neon tube/ring/spline/plane right in the frame!");
            }

            int activeShadows = _studio.Lights.Count(l => _studio.IsLightEffectivelyEnabled(l) && l.CastShadow);
            bool castShadow = light.CastShadow;
            if (ImGui.Checkbox($"Cast Contact-Hardening Shadows ({Math.Min(activeShadows, BridgeIpc.MaxShadowSlots)}/{BridgeIpc.MaxShadowSlots} Slots)", ref castShadow))
            {
                PushUndo();
                light.CastShadow = castShadow;
            }
            if (light.CastShadow && activeShadows > BridgeIpc.MaxShadowSlots)
            {
                ImGui.TextColored(new Vector4(1.00f, 0.78f, 0.24f, 1f),
                    $"Note: Max {BridgeIpc.MaxShadowSlots} shadow slots active — lights beyond the first {BridgeIpc.MaxShadowSlots} shadow-casters illuminate without shadows.");
            }

            if (light.CastShadow)
            {
                Vector2 shBtn = new(28f, 24f);
                float shBaseX = ImGui.GetCursorPosX();
                float shRowY  = ImGui.GetCursorPosY();
                float shTextY = shRowY + MathF.Max(0f, (shBtn.Y - ImGui.GetTextLineHeight()) * 0.5f);

                bool isHard = light.ShadowSoftness < 0.30f;
                bool isBal  = light.ShadowSoftness >= 0.30f && light.ShadowSoftness <= 1.15f;
                bool isSilk = light.ShadowSoftness > 1.15f;

                ImGui.SetCursorPos(new Vector2(shBaseX, shTextY));
                ImGui.TextDisabled("Shadow Style:");

                ImGui.SameLine(0, 8); ImGui.SetCursorPosY(shRowY);
                if (StudioIconButtons.DrawShadowStyleButton("##sh_hard", 0, isHard, shBtn,
                    "Shadow Style: Hard / Crisp\nRazor-sharp shadow edge (Strength 1.00, Softness 0.12)."))
                { PushUndo(); light.ShadowStrength = 1.0f; light.ShadowSoftness = 0.12f; light.WrapSoftness = 0.12f; }

                ImGui.SameLine(0, 4); ImGui.SetCursorPosY(shRowY);
                if (StudioIconButtons.DrawShadowStyleButton("##sh_bal", 1, isBal, shBtn,
                    "Shadow Style: Balanced\nNatural studio penumbra (Strength 0.90, Softness 0.75)."))
                { PushUndo(); light.ShadowStrength = 0.90f; light.ShadowSoftness = 0.75f; light.WrapSoftness = 0.48f; }

                ImGui.SameLine(0, 4); ImGui.SetCursorPosY(shRowY);
                if (StudioIconButtons.DrawShadowStyleButton("##sh_silk", 2, isSilk, shBtn,
                    "Shadow Style: Silky / Soft\nDiffused softbox penumbra (Strength 0.70, Softness 1.50)."))
                { PushUndo(); light.ShadowStrength = 0.70f; light.ShadowSoftness = 1.50f; light.WrapSoftness = 0.85f; }

                ImGui.SetCursorPos(new Vector2(shBaseX, shRowY + shBtn.Y + 5f));

                float ss = light.ShadowStrength;
                if (SliderWithUndo("Shadow Strength", ref ss, 0f, 1f, "%.2f")) light.ShadowStrength = ss;
                float ssoft = light.ShadowSoftness;
                if (SliderWithUndo("Shadow Softness", ref ssoft, 0f, 2f, "%.2f")) light.ShadowSoftness = ssoft;
            }

            float wrapSoft = light.WrapSoftness;
            if (SliderWithUndo("Terminator Softness", ref wrapSoft, 0f, 1f, "%.2f")) light.WrapSoftness = wrapSoft;

            if (ImGui.TreeNode("Exact Control Point Coordinates"))
            {
                var wp = light.WorldPos;
                string posLabel = light.Type == 4 ? "End A (X, Y, Z)" : (light.Type == 6 ? "Start P0 (X, Y, Z)" : "World Pos (X, Y, Z)");
                if (DragFloat3WithUndo(posLabel, ref wp, 0.02f)) light.WorldPos = wp;
                if (light.Type == 6)
                {
                    var wm = light.WorldMid;
                    if (DragFloat3WithUndo("Mid Bend P1 (X, Y, Z)", ref wm, 0.02f)) light.WorldMid = wm;
                }
                if (light.Type == 1 || light.Type == 3 || light.Type >= 4)
                {
                    var wt = light.WorldTarget;
                    string tgtLabel = light.Type == 4 ? "End B (X, Y, Z)" : (light.Type == 6 ? "End P2 (X, Y, Z)" : "World Target (X, Y, Z)");
                    if (DragFloat3WithUndo(tgtLabel, ref wt, 0.02f)) light.WorldTarget = wt;
                }
                ImGui.TreePop();
            }
        }

        ImGui.PopItemWidth();
    }

    private void DrawIesInspectorSection(StudioLight light)
    {
        var profiles = _iesManager.Profiles;
        if (profiles.Count == 0) return;

        int curIdx = profiles.FindIndex(p => string.Equals(p.Id, light.IesProfileId, StringComparison.OrdinalIgnoreCase));
        if (curIdx < 0) curIdx = 0;

        string[] names = profiles.Select(p => p.DisplayName).ToArray();
        if (ImGui.Combo("IES Profile", ref curIdx, names, names.Length))
        {
            PushUndo();
            light.IesProfileId = profiles[curIdx].Id;
        }

        if (ImGui.Button("Open IES Folder"))
        {
            SafeShellHelper.TryOpenDirectory(_iesManager.IesDirectory, createIfMissing: true, out _);
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Drop any standard IESNA LM-63 (.ies) file into this folder, then click Refresh .IES!");

        ImGui.SameLine(0, 6);
        if (ImGui.Button("Refresh .IES"))
            _iesManager.RefreshProfiles();

        // Live Photometric Polar Beam Curve Preview (shows exact candela distribution 0..180 deg)
        var prof = profiles[curIdx];
        float prevW = MathF.Max(180f, ImGui.GetContentRegionAvail().X);
        float prevH = 74f;
        Vector2 pMin = ImGui.GetCursorScreenPos();
        Vector2 pMax = new(pMin.X + prevW, pMin.Y + prevH);
        ImGui.Dummy(new Vector2(prevW, prevH));
        var dl = ImGui.GetWindowDrawList();

        dl.AddRectFilled(pMin, pMax, ImGui.ColorConvertFloat4ToU32(new Vector4(0.10f, 0.11f, 0.14f, 0.95f)), 4f);
        dl.AddRect(pMin, pMax, ImGui.ColorConvertFloat4ToU32(new Vector4(0.32f, 0.34f, 0.40f, 0.55f)), 4f);

        Vector2 origin = new(pMin.X + prevW * 0.5f, pMin.Y + 12f);
        float maxRad = prevH - 18f;
        uint gridCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.45f, 0.48f, 0.56f, 0.22f));
        dl.AddLine(new Vector2(origin.X, pMin.Y + 4f), new Vector2(origin.X, pMax.Y - 4f), gridCol, 1f);
        dl.AddLine(new Vector2(pMin.X + 8f, origin.Y), new Vector2(pMax.X - 8f, origin.Y), gridCol, 1f);
        dl.AddCircle(origin, maxRad * 0.5f, gridCol, 24, 1f);
        dl.AddCircle(origin, maxRad, gridCol, 32, 1f);

        uint beamCol = ImGui.ColorConvertFloat4ToU32(new Vector4(1.00f, 0.78f, 0.30f, 0.95f));
        uint fillCol = ImGui.ColorConvertFloat4ToU32(new Vector4(1.00f, 0.78f, 0.30f, 0.18f));
        Vector2 prevR = origin, prevL = origin;
        for (int k = 0; k < IesProfileManager.SampleCount; k++)
        {
            float ang = (k / (float)(IesProfileManager.SampleCount - 1)) * MathF.PI; // 0 = straight down
            float rad = prof.PolarLut32[k] * maxRad;
            Vector2 ptR = origin + new Vector2( MathF.Sin(ang) * rad, MathF.Cos(ang) * rad);
            Vector2 ptL = origin + new Vector2(-MathF.Sin(ang) * rad, MathF.Cos(ang) * rad);
            if (k > 0)
            {
                dl.AddTriangleFilled(origin, prevR, ptR, fillCol);
                dl.AddTriangleFilled(origin, prevL, ptL, fillCol);
                dl.AddLine(prevR, ptR, beamCol, 1.7f);
                dl.AddLine(prevL, ptL, beamCol, 1.7f);
            }
            prevR = ptR;
            prevL = ptL;
        }
        dl.AddCircleFilled(origin, 2.6f, beamCol, 10);
        dl.AddText(pMin + new Vector2(7f, 5f), ImGui.ColorConvertFloat4ToU32(new Vector4(0.70f, 0.74f, 0.82f, 0.85f)),
            prof.IsCustomFile ? "Custom .IES Polar Curve" : "Built-in IES Polar Curve");
    }

    private void ApplyScaleToSelection(List<int> selGroup, Vector3 pivot, Vector3 ratio)
    {
        int changedAxes = (MathF.Abs(ratio.X - 1f) > 1e-4f ? 1 : 0)
                        + (MathF.Abs(ratio.Y - 1f) > 1e-4f ? 1 : 0)
                        + (MathF.Abs(ratio.Z - 1f) > 1e-4f ? 1 : 0);
        float uRatio = changedAxes == 1 ? (ratio.X * ratio.Y * ratio.Z) : MathF.Cbrt(MathF.Max(ratio.X * ratio.Y * ratio.Z, 1e-5f));

        foreach (int gi in selGroup)
        {
            if (gi < 0 || gi >= _studio.Lights.Count) continue;
            var gl = _studio.Lights[gi];
            if (selGroup.Count == 1 && (gl.Type == 4 || gl.Type == 6 || gl.Type == 9))
            {
                gl.WorldPos    = pivot + (gl.WorldPos - pivot) * ratio;
                gl.WorldTarget = pivot + (gl.WorldTarget - pivot) * ratio;
                gl.WorldMid    = pivot + (gl.WorldMid - pivot) * ratio;
            }
            else if (selGroup.Count == 1 && gl.Type == 7)
            {
                gl.Size        = Math.Clamp(gl.Size * ratio.X, 0.12f, 6.00f);
                gl.PlaneHeight = Math.Clamp(gl.PlaneHeight * ratio.Y, 0.12f, 6.00f);
            }
            else if (selGroup.Count == 1)
            {
                float minSz = gl.Type == 5 ? 0.15f : 0.05f;
                float maxSz = gl.Type == 5 ? 2.50f : 4.00f;
                gl.Size = Math.Clamp(gl.Size * uRatio, minSz, maxSz);
            }
            else
            {
                gl.WorldPos    = pivot + (gl.WorldPos - pivot) * ratio;
                gl.WorldTarget = pivot + (gl.WorldTarget - pivot) * ratio;
                gl.WorldMid    = pivot + (gl.WorldMid - pivot) * ratio;
                if (gl.Type != 4 && gl.Type != 6)
                    gl.Size = Math.Clamp(gl.Size * uRatio, gl.Type == 5 ? 0.15f : 0.05f, gl.Type == 5 ? 2.50f : 4.00f);
            }
        }
    }

    // ========================================================================
    //  TAB 2 — DARKROOM, MATERIAL & SKIN SSS
    // ========================================================================
    private void DrawDarkroomMaterialTab()
    {
        ImGui.PushItemWidth(Math.Max(180f, ImGui.GetContentRegionAvail().X * 0.56f));

        if (ImGui.CollapsingHeader("Studio Darkroom & Backdrop Falloff", ImGuiTreeNodeFlags.DefaultOpen))
        {
            float dim = _studio.SceneDimming;
            if (SliderWithUndo("Studio Darkroom (Dim Scene)", ref dim, 0f, 0.95f, "%.2f", 0.45f)) _studio.SceneDimming = dim;
            float bgDim = _studio.BackdropDimming;
            if (SliderWithUndo("Backdrop Falloff (Darken BG)", ref bgDim, 0f, 1f, "%.2f", 0.25f)) _studio.BackdropDimming = bgDim;
            float bgStart = _studio.BackdropStart;
            if (SliderWithUndo("Backdrop Start (m)", ref bgStart, 0.2f, 15f, "%.2f m", 1.5f)) _studio.BackdropStart = bgStart;
            float bgRange = _studio.BackdropRange;
            if (SliderWithUndo("Backdrop Fade Range (m)", ref bgRange, 0.5f, 30f, "%.2f m", 4.0f)) _studio.BackdropRange = bgRange;

            bool autoDim = _ssgi.Settings.AutoDimSkyInDarkroom;
            if (ImGui.Checkbox("Auto-Dim SSGI Sky Bounce in Darkroom", ref autoDim)) { PushUndo(); _ssgi.Settings.AutoDimSkyInDarkroom = autoDim; }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Automatically reduces SSGI outdoor sky bounce as Darkroom dimming increases for deep studio blacks.");

            float dScale = _studio.DepthScaleMultiplier;
            if (SliderWithUndo("Depth Scale Calibration", ref dScale, 0.1f, 5f, "%.2fx", 1.0f)) _studio.DepthScaleMultiplier = dScale;
        }

        if (ImGui.CollapsingHeader("Material Response & Skin SSS", ImGuiTreeNodeFlags.DefaultOpen))
        {
            float spec = _studio.SpecularStrength;
            if (SliderWithUndo("Specular Sheen", ref spec, 0f, 2f, "%.2f", 0.45f)) _studio.SpecularStrength = spec;
            float rough = _studio.SurfaceRoughness;
            if (SliderWithUndo("Surface Roughness", ref rough, 0.10f, 0.95f, "%.2f", 0.48f)) _studio.SurfaceRoughness = rough;
            float wrap = _studio.WrapDiffuse;
            if (SliderWithUndo("Global Wrap Diffuse", ref wrap, 0f, 0.65f, "%.2f", 0.22f)) _studio.WrapDiffuse = wrap;
            float backOcc = _studio.BacklightOcclusion;
            if (SliderWithUndo("Backlight Self-Occlusion", ref backOcc, 0f, 1f, "%.2f", 0.80f)) _studio.BacklightOcclusion = backOcc;

            float sssStr = _studio.SkinSSSStrength;
            if (SliderWithUndo("Skin SSS Warmth", ref sssStr, 0f, 1f, "%.2f", 0.28f)) _studio.SkinSSSStrength = sssStr;
            var sssCol = _studio.SkinSSSColor;
            if (ColorEdit3WithUndo("Skin SSS Color", ref sssCol)) _studio.SkinSSSColor = sssCol;
            float rolloff = _studio.HighlightRolloff;
            if (SliderWithUndo("Filmic Highlight Roll-Off", ref rolloff, 0f, 1f, "%.2f", 0.65f)) _studio.HighlightRolloff = rolloff;
            float nRadius = _studio.NormalSmoothRadius;
            if (SliderWithUndo("Normal Smooth Scale", ref nRadius, 0f, 3f, "%.2f", 1.40f)) _studio.NormalSmoothRadius = nRadius;
            float nEdge = _studio.NormalEdgePreserve;
            if (SliderWithUndo("Normal Edge Preserve", ref nEdge, 0.5f, 8f, "%.2f", 2.00f)) _studio.NormalEdgePreserve = nEdge;

            if (ImGui.SmallButton("Reset Material Defaults")) { PushUndo(); _studio.ResetMaterialDefaults(); }
        }

        if (ImGui.CollapsingHeader("Lighting Debug View"))
        {
            int dbg = _studio.DebugView;
            if (ImGui.Combo("Debug Mode", ref dbg, LightDebugViews, LightDebugViews.Length)) _studio.DebugView = dbg;
            if (_studio.DebugView == 4)
            {
                float sp = _studio.SplitPosition;
                if (ImGui.SliderFloat("Split Position", ref sp, 0f, 1f, "%.2f")) _studio.SplitPosition = sp;
            }
        }

        ImGui.PopItemWidth();
    }

    // ========================================================================
    //  TAB 3 — CONTACT-HARDENING SHADOWS
    // ========================================================================
    private void DrawShadowsTab()
    {
        ImGui.PushItemWidth(Math.Max(180f, ImGui.GetContentRegionAvail().X * 0.56f));

        bool prog = _studio.EnableProgressiveShadows;
        if (ImGui.Checkbox("Enable Progressive Area Shadows", ref prog)) { PushUndo(); _studio.EnableProgressiveShadows = prog; }

        ImGui.Dummy(new Vector2(0f, 4f));
        Vector2 qBtn = new(30f, 24f);
        float qBaseX = ImGui.GetCursorPosX();
        float qRowY  = ImGui.GetCursorPosY();
        float qTextY = qRowY + MathF.Max(0f, (qBtn.Y - ImGui.GetTextLineHeight()) * 0.5f);
        float qRightX = qBaseX + ImGui.GetContentRegionAvail().X;

        bool shFast = _studio.ShadowSteps <= 14;
        bool shBal  = _studio.ShadowSteps > 14 && _studio.ShadowSteps <= 24;
        bool shUlt  = _studio.ShadowSteps > 24;

        ImGui.SetCursorPos(new Vector2(qBaseX, qTextY));
        ImGui.TextDisabled("Quality:");

        ImGui.SameLine(); ImGui.SetCursorPos(new Vector2(qBaseX + 92f, qRowY));
        if (StudioIconButtons.DrawQualityTierButton("##shq_fast", 0, shFast, qBtn,
            "Shadow Quality: Fast Setup\n16 Samples, 12 Steps, Blur 1.8 — silky fast preview."))
        { PushUndo(); _studio.EnableProgressiveShadows = true; _studio.MaxAccumFrames = 16; _studio.ShadowSteps = 12; _studio.ShadowBlurRadius = 1.8f; }

        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(qRowY);
        if (StudioIconButtons.DrawQualityTierButton("##shq_bal", 1, shBal, qBtn,
            "Shadow Quality: Balanced\n32 Samples, 18 Steps, Blur 1.5 — recommended everyday GPose."))
        { PushUndo(); _studio.EnableProgressiveShadows = true; _studio.MaxAccumFrames = 32; _studio.ShadowSteps = 18; _studio.ShadowBlurRadius = 1.5f; }

        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(qRowY);
        if (StudioIconButtons.DrawQualityTierButton("##shq_ult", 2, shUlt, qBtn,
            "Shadow Quality: Ultra Portrait\n48 Samples, 32 Steps, Blur 1.1 — maximum crisp studio detail."))
        { PushUndo(); _studio.EnableProgressiveShadows = true; _studio.MaxAccumFrames = 48; _studio.ShadowSteps = 32; _studio.ShadowBlurRadius = 1.1f; }

        ImGui.SameLine(0, 10); ImGui.SetCursorPosY(qTextY);
        ImGui.TextDisabled(shUlt ? "Ultra Portrait" : (shFast ? "Fast" : "Balanced"));

        ImGui.SameLine(0, 8);
        float shRstX = MathF.Max(ImGui.GetCursorPosX(), qRightX - qBtn.X);
        ImGui.SetCursorPos(new Vector2(shRstX, qRowY));
        if (StudioIconButtons.DrawToolResetButton("##shq_rst", qBtn, "Reset Shadow Settings to Defaults (Undoable)"))
        { PushUndo(); _studio.ResetShadowDefaults(); }

        ImGui.SetCursorPos(new Vector2(qBaseX, qRowY + qBtn.Y + 6f));
        ImGui.Separator();

        int maxAcc = _studio.MaxAccumFrames;
        if (SliderIntWithUndo("Convergence Samples", ref maxAcc, 4, 64)) _studio.MaxAccumFrames = maxAcc;
        float pen = _studio.PenumbraScale;
        if (SliderWithUndo("Penumbra Spread", ref pen, 0f, 2f, "%.2fx", 1.0f)) _studio.PenumbraScale = pen;
        int steps = _studio.ShadowSteps;
        if (SliderIntWithUndo("Raymarch Steps", ref steps, 8, 48)) _studio.ShadowSteps = steps;
        float maxDist = _studio.ShadowMaxDistance;
        if (SliderWithUndo("Ray Length (m)", ref maxDist, 0.2f, 6f, "%.2f m", 1.60f)) _studio.ShadowMaxDistance = maxDist;
        float thick = _studio.ShadowThickness;
        if (SliderWithUndo("Surface Thickness (m)", ref thick, 0.02f, 0.8f, "%.2f m", 0.16f)) _studio.ShadowThickness = thick;
        float bias = _studio.ShadowBias;
        if (SliderWithUndo("Shadow Normal Bias", ref bias, 0.002f, 0.15f, "%.3f", 0.022f)) _studio.ShadowBias = bias;
        float str = _studio.ShadowStrength;
        if (SliderWithUndo("Global Shadow Opacity", ref str, 0f, 1f, "%.2f", 0.92f)) _studio.ShadowStrength = str;
        float blur = _studio.ShadowBlurRadius;
        if (SliderWithUndo("Spatial Denoise Radius", ref blur, 0f, 4f, "%.2f", 1.50f)) _studio.ShadowBlurRadius = blur;
        float sky = _studio.SkyCutoff;
        if (SliderWithUndo("Sky Depth Cutoff", ref sky, 0.5f, 1f, "%.3f", 0.985f)) _studio.SkyCutoff = sky;

        ImGui.Spacing();
        if (ImGui.SmallButton("Reset Shadow Defaults")) { PushUndo(); _studio.ResetShadowDefaults(); }

        ImGui.PopItemWidth();
    }

    // ========================================================================
    //  TAB 4 — LIVE-FOV & MOTION-AWARE SSGI / AO ENGINE (CHANNEL 4)
    // ========================================================================
    private void DrawSsgiTab()
    {
        var s = _ssgi.Settings;
        ImGui.PushItemWidth(Math.Max(180f, ImGui.GetContentRegionAvail().X * 0.56f));

        bool steady = _cam.CameraMotionDelta < 0.04f;
        ImGui.TextColored(steady ? new Vector4(0.25f, 0.95f, 0.55f, 1f) : new Vector4(1.00f, 0.78f, 0.28f, 1f),
            $"Live FOV: {_cam.FovDeg:F1}°  |  Camera: {(steady ? "Steady (Clean Accumulation)" : "Moving (Anti-Ghosting Active)")}");

        int qm = s.QualityMode;
        if (ImGui.Combo("Quality Mode", ref qm, SsgiQualityModes, SsgiQualityModes.Length)) { PushUndo(); s.QualityMode = qm; }

        ImGui.Dummy(new Vector2(0f, 3f));
        Vector2 gBtn = new(30f, 24f);
        float gBaseX = ImGui.GetCursorPosX();
        float gRowY  = ImGui.GetCursorPosY();
        float gTextY = gRowY + MathF.Max(0f, (gBtn.Y - ImGui.GetTextLineHeight()) * 0.5f);
        float gRightX = gBaseX + ImGui.GetContentRegionAvail().X;

        bool gManual = s.QualityMode == 1;
        bool gFast   = gManual && s.SliceCount <= 3;
        bool gBal    = gManual && s.SliceCount == 4;
        bool gUlt    = gManual && s.SliceCount >= 5;

        ImGui.SetCursorPos(new Vector2(gBaseX, gTextY));
        ImGui.TextDisabled("Quick Preset:");

        ImGui.SameLine(); ImGui.SetCursorPos(new Vector2(gBaseX + 92f, gRowY));
        if (StudioIconButtons.DrawQualityTierButton("##ssgi_fast", 0, gFast, gBtn,
            "SSGI Preset: Fast Gameplay\n3 Slices x 6 Steps, high anti-ghosting — smooth FPS."))
        { PushUndo(); _ssgi.ApplyQualityPreset(0); }

        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(gRowY);
        if (StudioIconButtons.DrawQualityTierButton("##ssgi_bal", 1, gBal, gBtn,
            "SSGI Preset: Balanced\n4 Slices x 8 Steps — clean everyday GI & AO."))
        { PushUndo(); _ssgi.ApplyQualityPreset(1); }

        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(gRowY);
        if (StudioIconButtons.DrawQualityTierButton("##ssgi_ult", 2, gUlt, gBtn,
            "SSGI Preset: Ultra GPose\n6 Slices x 12 Steps — cinema-grade multi-bounce GI."))
        { PushUndo(); _ssgi.ApplyQualityPreset(2); }

        ImGui.SameLine(0, 10); ImGui.SetCursorPosY(gTextY);
        ImGui.TextDisabled(!gManual ? "Auto" : (gUlt ? "Ultra GPose" : (gFast ? "Fast Gameplay" : "Balanced")));

        ImGui.SameLine(0, 8);
        float gRstX = MathF.Max(ImGui.GetCursorPosX(), gRightX - gBtn.X);
        ImGui.SetCursorPos(new Vector2(gRstX, gRowY));
        if (StudioIconButtons.DrawToolResetButton("##ssgi_rst", gBtn, "Reset SSGI & AO to Defaults (Undoable)"))
        { PushUndo(); _ssgi.ResetDefaults(); }

        ImGui.SetCursorPos(new Vector2(gBaseX, gRowY + gBtn.Y + 6f));
        ImGui.Separator();

        if (ImGui.CollapsingHeader("Global Illumination (Indirect Bounce)", ImGuiTreeNodeFlags.DefaultOpen))
        {
            float v = s.GIIntensity;
            if (SliderWithUndo("GI Bounce Intensity", ref v, 0f, 4.0f, "%.2f", 1.35f)) s.GIIntensity = v;
            v = s.GISaturation;
            if (SliderWithUndo("GI Bounce Saturation", ref v, 0f, 2.0f, "%.2f", 1.15f)) s.GISaturation = v;
            v = s.SkyBounceIntensity;
            if (SliderWithUndo("Sky Ambient Bounce", ref v, 0f, 1.5f, "%.2f", 0.30f)) s.SkyBounceIntensity = v;
            v = s.EmissiveBoost;
            if (SliderWithUndo("Emissive / Lamp Boost", ref v, 0f, 3.0f, "%.2f", 0.85f)) s.EmissiveBoost = v;
            v = s.HighlightClamp;
            if (SliderWithUndo("Anti-Firefly Clamp", ref v, 0.5f, 8.0f, "%.1f", 3.0f)) s.HighlightClamp = v;
        }

        if (ImGui.CollapsingHeader("Ambient Occlusion (Contact Shadows)", ImGuiTreeNodeFlags.DefaultOpen))
        {
            float v = s.AOIntensity;
            if (SliderWithUndo("AO Intensity", ref v, 0f, 2.5f, "%.2f", 0.85f)) s.AOIntensity = v;
            v = s.AOPower;
            if (SliderWithUndo("AO Contrast (Power)", ref v, 0.5f, 3.0f, "%.2f", 1.20f)) s.AOPower = v;
            v = s.MultiBounceAOStrength;
            if (SliderWithUndo("Multi-Bounce AO Color", ref v, 0f, 1.0f, "%.2f", 0.75f)) s.MultiBounceAOStrength = v;
        }

        if (ImGui.CollapsingHeader("Ray & 3D Geometry Physics"))
        {
            bool syncFov = s.SyncLiveCameraFov;
            if (ImGui.Checkbox("Sync 3D Projection to Live Camera FOV", ref syncFov)) { PushUndo(); s.SyncLiveCameraFov = syncFov; }
            if (!s.SyncLiveCameraFov)
            {
                float mfov = s.ManualFovDeg;
                if (SliderWithUndo("Manual Vertical FOV", ref mfov, 20f, 110f, "%.0f°", 60f)) s.ManualFovDeg = mfov;
            }

            float v = s.RayRadius;
            if (SliderWithUndo("GI Ray Radius (m)", ref v, 0.5f, 15.0f, "%.1f m", 4.5f)) s.RayRadius = v;
            v = s.AORadius;
            if (SliderWithUndo("AO Contact Radius (m)", ref v, 0.1f, 5.0f, "%.2f m", 0.75f)) s.AORadius = v;
            v = s.MaxScreenRadius;
            if (SliderWithUndo("Max Screen Radius", ref v, 0.05f, 0.50f, "%.3f", 0.24f)) s.MaxScreenRadius = v;

            ImGui.BeginDisabled(s.QualityMode == 0);
            int sl = s.SliceCount;
            if (SliderIntWithUndo("Slice Directions", ref sl, 2, 8)) s.SliceCount = sl;
            int st = s.StepsPerDirection;
            if (SliderIntWithUndo("Steps Per Direction", ref st, 4, 16)) s.StepsPerDirection = st;
            ImGui.EndDisabled();

            v = s.Thickness;
            if (SliderWithUndo("Surface Thickness", ref v, 0.05f, 1.0f, "%.2f", 0.45f)) s.Thickness = v;
            v = s.NormalBias;
            if (SliderWithUndo("Normal Offset Bias", ref v, 0.0f, 0.25f, "%.3f", 0.035f)) s.NormalBias = v;
        }

        if (ImGui.CollapsingHeader("Motion-Aware Temporal & Spatial Denoise"))
        {
            bool enT = s.EnableTemporal;
            if (ImGui.Checkbox("Enable SVGF-Lite Temporal", ref enT)) { PushUndo(); s.EnableTemporal = enT; }
            ImGui.SameLine();
            bool mot = s.UseCameraMotionRejection;
            if (ImGui.Checkbox("3D Motion Anti-Ghost", ref mot)) { PushUndo(); s.UseCameraMotionRejection = mot; }

            float v = s.TemporalStrength;
            if (SliderWithUndo("Temporal Strength", ref v, 0f, 0.97f, "%.2f", 0.90f)) s.TemporalStrength = v;
            v = s.AntiGhosting;
            if (SliderWithUndo("Anti-Ghosting Strictness", ref v, 0f, 1.0f, "%.2f", 0.55f)) s.AntiGhosting = v;
            v = s.DenoiseRadius;
            if (SliderWithUndo("Bilateral Denoise Radius", ref v, 0f, 4.0f, "%.2f", 1.75f)) s.DenoiseRadius = v;
            v = s.EdgeSharpness;
            if (SliderWithUndo("Depth Edge Sharpness", ref v, 1f, 100f, "%.0f", 35.0f)) s.EdgeSharpness = v;
            v = s.HighlightProtection;
            if (SliderWithUndo("Highlight Protection", ref v, 0f, 1.0f, "%.2f", 0.55f)) s.HighlightProtection = v;
            v = s.FadeOutStart;
            if (SliderWithUndo("Distance Fade Start", ref v, 0f, 1.0f, "%.2f", 0.45f)) s.FadeOutStart = v;
            v = s.FadeOutEnd;
            if (SliderWithUndo("Distance Fade End (Sky)", ref v, 0.05f, 1.0f, "%.2f", 0.96f)) s.FadeOutEnd = v;
        }

        if (ImGui.CollapsingHeader("SSGI Debug & Split Preview"))
        {
            int dbg = _ssgi.DebugView;
            if (ImGui.Combo("View Mode", ref dbg, SsgiDebugViews, SsgiDebugViews.Length)) _ssgi.DebugView = dbg;
            if (_ssgi.DebugView == 5)
            {
                float sp = _ssgi.SplitPos;
                if (ImGui.SliderFloat("Split Line", ref sp, 0f, 1f, "%.2f")) _ssgi.SplitPos = sp;
            }
        }

        ImGui.PopItemWidth();
    }

    // ========================================================================
    //  TAB 4 — VOLUMETRIC GODRAYS (3D TRACKED + MOOD PRESETS)
    // ========================================================================
    private void DrawGodRaysTab(ShaderConnectionStatus godRaysStatus, bool godRaysHasUniforms)
    {
        var s = _godRays.Settings;
        Vector4 hdrGold  = new(1.00f, 0.84f, 0.42f, 1f);
        Vector4 hdrMint  = new(0.32f, 0.92f, 0.62f, 1f);
        Vector4 hdrCyan  = new(0.35f, 0.86f, 1.00f, 1f);
        Vector4 warnCol  = new(1.00f, 0.75f, 0.25f, 1f);
        Vector4 errCol   = new(1.00f, 0.42f, 0.36f, 1f);

        // Live Diagnostic Guard Banner
        if (godRaysStatus == ShaderConnectionStatus.BridgeNotInstalled)
        {
            ImGui.TextColored(errCol, "● Channel 5 (GodRays) not found on active Bridge (update Bridge to v1.3.0 / remove old game\\ addon).");
            ImGui.Spacing();
        }
        else if (godRaysStatus == ShaderConnectionStatus.ReshadeEffectsOff)
        {
            ImGui.TextColored(warnCol, "● ReShade Global Effects are OFF — click 'Enable All' in the top status bar.");
            ImGui.Spacing();
        }
        else if (godRaysStatus == ShaderConnectionStatus.ShaderNotInstalled)
        {
            ImGui.TextColored(errCol, "● Helesthetic_GodRays.fx is not loaded in ReShade — install via Settings & click Reload in ReShade.");
            ImGui.Spacing();
        }
        else if (!godRaysHasUniforms)
        {
            ImGui.TextColored(warnCol, "● Old standalone Helesthetic_GodRays.fx active (missing Bridge uniforms) — Update Shaders in Settings & Reload ReShade!");
            ImGui.Spacing();
        }
        else if (godRaysStatus == ShaderConnectionStatus.ShaderDisabled)
        {
            ImGui.TextColored(warnCol, "● GodRays technique is disabled in ReShade — click the amber 'Rays: OFF' pill above to enable.");
            ImGui.Spacing();
        }
        else if (!_godRays.Enabled)
        {
            ImGui.TextColored(warnCol, "● GodRays module is OFF — click the sunburst icon at the top to activate.");
            ImGui.Spacing();
        }
        else if (_godRays.GposeOnly && !_clientState.IsGPosing)
        {
            ImGui.TextColored(warnCol, "● GodRays is in STANDBY (GPose Only) — enter /gpose or uncheck 'GodRays GPose-Only' below.");
            ImGui.Spacing();
        }

        // Top controls: GPose-Only + Debug View
        bool grGpose = _godRays.GposeOnly;
        if (ImGui.Checkbox("GodRays GPose-Only", ref grGpose))
            _godRays.GposeOnly = grGpose;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Restrict GodRays to GPose only (0% GPU cost in Gameplay).\nUncheck to run volumetric rays in Gameplay too.");

        ImGui.SameLine(0, 14);
        ImGui.SetNextItemWidth(160f);
        int dbg = _godRays.DebugView;
        if (ImGui.Combo("Debug View##gr", ref dbg, GodRaysDebugViews, GodRaysDebugViews.Length))
            _godRays.DebugView = dbg;

        // Live 3D Tracking Telemetry Pill
        float fadePct = Math.Clamp(_godRays.EffectiveFade, 0f, 1f) * 100f;
        Vector4 trackCol = fadePct > 5f ? hdrMint : new Vector4(1.00f, 0.72f, 0.25f, 1f);
        ImGui.TextColored(trackCol,
            $"Tracking: {_godRays.TrackingLabel}  |  UV ({_godRays.EffectiveUV.X:F2}, {_godRays.EffectiveUV.Y:F2})  |  Fade {fadePct:F0}%");

        ImGui.Spacing();

        // Quick Mood Presets + Reset
        ImGui.TextDisabled("Mood Presets:");
        ImGui.SameLine(0, 8);
        string[] moodNames = ["Golden Sunbeam", "Cathedral", "Misty Backlight", "Cyber Neon"];
        for (int i = 0; i < moodNames.Length; i++)
        {
            if (i > 0) ImGui.SameLine(0, 4);
            if (ImGui.SmallButton($"{moodNames[i]}##gr_mood_{i}"))
            {
                PushUndo();
                _godRays.ApplyMoodPreset(i);
            }
        }
        ImGui.SameLine(0, 8);
        if (ImGui.SmallButton("Reset##gr_rst"))
        {
            PushUndo();
            _godRays.ResetDefaults();
        }

        ImGui.Spacing();
        ImGui.PushItemWidth(MathF.Max(150f, ImGui.GetContentRegionAvail().X - 185f));

        // 1. Light Source & Ray Direction
        if (StudioTheme.GlassCollapsingHeader("Light Source & Ray Direction", hdrGold, ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent(6f);

            int mode = Math.Clamp(s.SourceMode, 0, GodRaysSourceModes.Length - 1);
            if (ImGui.Combo("Source Mode##gr", ref mode, GodRaysSourceModes, GodRaysSourceModes.Length))
            {
                PushUndo();
                s.SourceMode = mode;
                if (mode == 2 && !s.HasWorldPos && _cam.HasCamera)
                {
                    s.WorldPos = _cam.CamLookAt + new Vector3(0f, 2.5f, 0f);
                    s.HasWorldPos = true;
                }
            }

            ImGui.Spacing();

            if (s.SourceMode == 0)
            {
                // Mode 0: Interactive Compass Direction Dial + Quick Angle Buttons + Angle Slider
                DrawGodRaysAngleDial(s, hdrGold);

                ImGui.SameLine(0, 12);
                ImGui.BeginGroup();
                ImGui.TextDisabled("Quick Incoming Direction:");
                (string Label, float Deg)[] quickAngles =
                [
                    ("Top-Left",  315f),
                    ("Top",         0f),
                    ("Top-Right",  45f),
                    ("Left",      270f),
                    ("Right",      90f),
                    ("Bot-Left",  225f),
                ];
                for (int i = 0; i < quickAngles.Length; i++)
                {
                    if (i % 3 != 0) ImGui.SameLine(0, 4);
                    if (ImGui.SmallButton($"{quickAngles[i].Label}##gr_ang_{i}"))
                    {
                        PushUndo();
                        s.RayAngleDeg = quickAngles[i].Deg;
                    }
                }
                ImGui.Spacing();
                ImGui.TextDisabled("Shafts fall parallel from the sun dot");
                ImGui.TextDisabled("direction across the whole scene.");
                ImGui.EndGroup();

                ImGui.Spacing();
                float ang = s.RayAngleDeg;
                if (SliderWithUndo("Incoming Angle##gr", ref ang, 0f, 360f, "%.0f°", 315f))
                    s.RayAngleDeg = ang;
            }
            else if (s.SourceMode == 1)
            {
                // Mode 1: Interactive 2D Screen Position Pad + Viewport Drag Toggle + XY Sliders
                DrawGodRays2DPad(s, hdrGold);

                ImGui.SameLine(0, 12);
                ImGui.BeginGroup();
                bool vpHandle = s.ShowViewportHandle;
                if (ImGui.Checkbox("Drag Handle on Screen##gr", ref vpHandle))
                {
                    PushUndo();
                    s.ShowViewportHandle = vpHandle;
                }
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Shows a draggable sun handle right on the game viewport while this tab is open.\nAutomatically hidden in Photo Mode.");

                if (ImGui.SmallButton("Top-Left##gr2d_tl"))  { PushUndo(); s.LightPosX = 0.15f; s.LightPosY = 0.12f; }
                ImGui.SameLine(0, 4);
                if (ImGui.SmallButton("Top##gr2d_t"))        { PushUndo(); s.LightPosX = 0.50f; s.LightPosY = 0.10f; }
                ImGui.SameLine(0, 4);
                if (ImGui.SmallButton("Top-Right##gr2d_tr")) { PushUndo(); s.LightPosX = 0.85f; s.LightPosY = 0.12f; }

                if (ImGui.SmallButton("Center##gr2d_c"))     { PushUndo(); s.LightPosX = 0.50f; s.LightPosY = 0.48f; }
                ImGui.SameLine(0, 4);
                if (ImGui.SmallButton("Off-Top##gr2d_ot"))   { PushUndo(); s.LightPosX = 0.50f; s.LightPosY = -0.20f; }
                ImGui.Spacing();
                ImGui.TextDisabled("Inner box = visible screen.");
                ImGui.TextDisabled("Outer margin = off-screen sun.");
                ImGui.EndGroup();

                ImGui.Spacing();
                float px = s.LightPosX;
                if (SliderWithUndo("Source X##gr", ref px, -0.50f, 1.50f, "%.3f", 0.50f)) s.LightPosX = px;
                float py = s.LightPosY;
                if (SliderWithUndo("Source Y##gr", ref py, -0.50f, 1.50f, "%.3f", 0.15f)) s.LightPosY = py;
            }
            else if (s.SourceMode == 2)
            {
                // Mode 2: 3D World Source with real 3D ImGuizmo Move handle in viewport!
                bool vpGizmo = s.ShowViewportHandle;
                if (ImGui.Checkbox("Show 3D Move Gizmo in Viewport##gr", ref vpGizmo))
                {
                    PushUndo();
                    s.ShowViewportHandle = vpGizmo;
                }
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Displays a 3D XYZ Move gizmo in the viewport so you can drag the sun point directly in 3D space.\nAutomatically hidden in Photo Mode or when leaving the GodRays tab.");

                if (ImGui.Button("Above Subject##gr"))
                {
                    if (_cam.TryGetSubjectTransform(_studio.SpawnAnchorMode, _targetManager, _objectTable, out var cPos, out _))
                    {
                        PushUndo();
                        s.WorldPos = cPos + new Vector3(0f, 3.0f, 0f);
                        s.HasWorldPos = true;
                    }
                }
                ImGui.SameLine(0, 6);
                if (ImGui.Button("Behind Subject##gr"))
                {
                    if (_cam.TryGetSubjectTransform(_studio.SpawnAnchorMode, _targetManager, _objectTable, out var cPos, out _))
                    {
                        PushUndo();
                        s.WorldPos = cPos + _cam.CamForward * 3.5f + new Vector3(0f, 1.4f, 0f);
                        s.HasWorldPos = true;
                    }
                }
                ImGui.SameLine(0, 6);
                if (ImGui.Button("Camera Look##gr") && _cam.HasCamera)
                {
                    PushUndo();
                    s.WorldPos = _cam.CamLookAt + new Vector3(0f, 1.6f, 0f);
                    s.HasWorldPos = true;
                }

                Vector3 wp = s.WorldPos;
                if (DragFloat3WithUndo("3D World Pos##gr", ref wp, 0.05f))
                {
                    s.WorldPos = wp;
                    s.HasWorldPos = true;
                }
            }
            else
            {
                // Mode 3: Link Studio Light
                if (_studio.Lights.Count == 0)
                {
                    ImGui.TextDisabled("No Studio Lights in scene — falling back to Screen 2D UV.");
                }
                else
                {
                    int idx = Math.Clamp(s.LinkedLightIndex, 0, _studio.Lights.Count - 1);
                    string[] lightNames = new string[_studio.Lights.Count];
                    for (int i = 0; i < _studio.Lights.Count; i++)
                    {
                        var l = _studio.Lights[i];
                        string badge = l.Type >= 0 && l.Type < LightTypeBadges.Length ? LightTypeBadges[l.Type] : "LGT";
                        lightNames[i] = $"#{i + 1} [{badge}] {l.Name}";
                    }
                    if (ImGui.Combo("Linked Light##gr", ref idx, lightNames, lightNames.Length))
                    {
                        PushUndo();
                        s.LinkedLightIndex = idx;
                    }
                }
            }

            if (s.SourceMode == 2 || s.SourceMode == 3)
            {
                bool autoFade = s.AutoFadeOffScreen;
                if (ImGui.Checkbox("Auto-Fade Off-Screen / Behind Camera##gr", ref autoFade))
                {
                    PushUndo();
                    s.AutoFadeOffScreen = autoFade;
                }
                ImGui.SameLine(0, 12);
            }

            bool showCross = s.ShowLightPos;
            if (ImGui.Checkbox("Show Overlay Guide (Crosshair / Radius)##gr", ref showCross))
            {
                PushUndo();
                s.ShowLightPos = showCross;
            }

            ImGui.Unindent(6f);
            ImGui.Spacing();
        }

        // 2. Volumetric Shafts & Color (Core Sliders)
        if (StudioTheme.GlassCollapsingHeader("Volumetric Shafts & Color", hdrMint, ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent(6f);

            float v = s.Intensity;
            if (SliderWithUndo("Intensity##gr", ref v, 0.00f, 5.00f, "%.2f", 1.20f)) s.Intensity = v;
            v = s.Density;
            if (SliderWithUndo("Ray Length (Density)##gr", ref v, 0.10f, 1.50f, "%.2f", 0.90f)) s.Density = v;
            v = s.Decay;
            if (SliderWithUndo("Ray Decay##gr", ref v, 0.850f, 1.000f, "%.3f", 0.965f)) s.Decay = v;
            v = s.SourceRadius;
            if (SliderWithUndo("Source Radius##gr", ref v, 0.05f, 2.00f, "%.2f", 0.85f)) s.SourceRadius = v;
            v = s.Falloff;
            if (SliderWithUndo("Distance Falloff##gr", ref v, 0.00f, 3.00f, "%.2f", 0.60f)) s.Falloff = v;
            v = s.Threshold;
            if (SliderWithUndo("Brightness Threshold##gr", ref v, 0.00f, 1.00f, "%.3f", 0.70f)) s.Threshold = v;
            v = s.Softness;
            if (SliderWithUndo("Threshold Softness##gr", ref v, 0.01f, 0.50f, "%.3f", 0.20f)) s.Softness = v;

            Vector3 tint = s.RayTint;
            if (ColorEdit3WithUndo("Ray Color Tint##gr", ref tint)) s.RayTint = tint;
            v = s.CoreGradient;
            if (SliderWithUndo("Core Color Gradient##gr", ref v, 0.00f, 1.00f, "%.2f", 0.25f)) s.CoreGradient = v;

            bool useDepth = s.UseDepth;
            if (ImGui.Checkbox("Use Depth Mask (Sky / Horizon Only)##gr", ref useDepth))
            {
                PushUndo();
                s.UseDepth = useDepth;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("OFF (Recommended indoors/studio): Any bright pixel or light casts shafts.\nON (Outdoors): Restricts emission strictly to sky/far depth & enables foreground occlusion.");

            ImGui.Unindent(6f);
            ImGui.Spacing();
        }

        // 3. Advanced Depth, Occlusion & Quality (Collapsed by default)
        if (StudioTheme.GlassCollapsingHeader("Advanced Depth, Occlusion & Quality", hdrCyan))
        {
            ImGui.Indent(6f);

            ImGui.BeginDisabled(!s.UseDepth);
            float v = s.SkyDepth;
            if (SliderWithUndo("Sky Depth Threshold##gr", ref v, 0.500f, 1.000f, "%.3f", 0.980f)) s.SkyDepth = v;
            v = s.DepthSoftness;
            if (SliderWithUndo("Depth Mask Softness##gr", ref v, 0.001f, 0.100f, "%.3f", 0.015f)) s.DepthSoftness = v;
            v = s.ForegroundOcclusion;
            if (SliderWithUndo("Foreground Occlusion##gr", ref v, 0.00f, 1.00f, "%.2f", 0.35f)) s.ForegroundOcclusion = v;
            v = s.OcclusionRange;
            if (SliderWithUndo("Occlusion Range##gr", ref v, 0.01f, 1.00f, "%.3f", 0.25f)) s.OcclusionRange = v;
            v = s.BilateralSharpness;
            if (SliderWithUndo("Bilateral Edge Preserve##gr", ref v, 0.0f, 100.0f, "%.0f", 40.0f)) s.BilateralSharpness = v;
            ImGui.EndDisabled();

            ImGui.Separator();

            int smp = s.Samples;
            if (SliderIntWithUndo("Sample Count##gr", ref smp, 16, 128)) s.Samples = smp;
            v = s.Weight;
            if (SliderWithUndo("Sample Weight##gr", ref v, 0.00f, 1.00f, "%.3f", 0.25f)) s.Weight = v;

            bool jit = s.UseJitter;
            if (ImGui.Checkbox("Ray Jitter (IGN)##gr", ref jit)) { PushUndo(); s.UseJitter = jit; }
            ImGui.SameLine(0, 12);
            bool scr = s.ScreenBlend;
            if (ImGui.Checkbox("Screen Blend##gr", ref scr)) { PushUndo(); s.ScreenBlend = scr; }
            ImGui.SameLine(0, 12);
            bool lin = s.LinearWorkflow;
            if (ImGui.Checkbox("Linear Color Space##gr", ref lin)) { PushUndo(); s.LinearWorkflow = lin; }

            ImGui.Unindent(6f);
        }

        ImGui.PopItemWidth();
    }

    private void DrawGodRaysAngleDial(GodRaysSettings s, Vector4 accent)
    {
        const float dialSize = 96f;
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 size = new(dialSize, dialSize);
        Vector2 center = origin + size * 0.5f;
        float radius = dialSize * 0.42f;

        ImGui.InvisibleButton("##gr_angle_dial", size);
        bool hov = ImGui.IsItemHovered();
        bool act = ImGui.IsItemActive();

        if (ImGui.IsItemActivated())
            PushUndo();

        if (act)
        {
            Vector2 m = ImGui.GetIO().MousePos - center;
            if (m.LengthSquared() > 4f)
            {
                // 0° = Top (0, -1), clockwise positive
                float deg = MathF.Atan2(m.X, -m.Y) * (180f / MathF.PI);
                if (deg < 0f) deg += 360f;
                s.RayAngleDeg = deg;
            }
        }

        var dl = ImGui.GetWindowDrawList();
        StudioTheme.DrawGlassCardBackground(dl, origin, origin + size, accent, 10f, act, hov);

        uint ringCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.75f, 0.82f, 0.96f, 0.25f));
        uint tickCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.75f, 0.82f, 0.96f, 0.42f));
        uint goldCol = ImGui.ColorConvertFloat4ToU32(accent);
        uint shaftCol = ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.72f));

        dl.AddCircle(center, radius, ringCol, 32, 1.3f);
        for (int k = 0; k < 8; k++)
        {
            float a = (k / 8f) * MathF.PI * 2f;
            Vector2 d = new(MathF.Sin(a), -MathF.Cos(a));
            dl.AddLine(center + d * (radius - 4f), center + d * radius, tickCol, 1.1f);
        }

        float rad = s.RayAngleDeg * (MathF.PI / 180f);
        Vector2 dirToSun = new(MathF.Sin(rad), -MathF.Cos(rad));
        Vector2 sunPt = center + dirToSun * radius;
        Vector2 rayEnd = center - dirToSun * (radius * 0.62f);

        // Volumetric incoming arrow across dial
        Vector2 perp = new(-dirToSun.Y, dirToSun.X);
        dl.AddLine(sunPt - dirToSun * 6f, rayEnd, shaftCol, 2.0f);
        dl.AddLine(sunPt - dirToSun * 8f + perp * 6f, rayEnd + perp * 9f, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.32f)), 1.2f);
        dl.AddLine(sunPt - dirToSun * 8f - perp * 6f, rayEnd - perp * 9f, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.32f)), 1.2f);
        // Arrowhead at rayEnd
        dl.AddLine(rayEnd, rayEnd + dirToSun * 7f + perp * 4f, goldCol, 1.8f);
        dl.AddLine(rayEnd, rayEnd + dirToSun * 7f - perp * 4f, goldCol, 1.8f);

        // Glowing sun dot on rim
        dl.AddCircleFilled(sunPt, 8.5f, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.28f)), 16);
        dl.AddCircleFilled(sunPt, 4.5f, goldCol, 16);
        dl.AddCircleFilled(sunPt, 2.0f, ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 0.95f)), 12);

        if (hov)
            ImGui.SetTooltip($"Click & drag to aim incoming ray direction ({s.RayAngleDeg:F0}°)");
    }

    private void DrawGodRays2DPad(GodRaysSettings s, Vector4 accent)
    {
        const float padW = 176f;
        const float padH = 99f; // 16:9 preview with off-screen margin [-0.25 .. 1.25]
        const float minUv = -0.25f;
        const float maxUv =  1.25f;
        const float span = maxUv - minUv;

        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 size = new(padW, padH);

        ImGui.InvisibleButton("##gr_2d_pad", size);
        bool hov = ImGui.IsItemHovered();
        bool act = ImGui.IsItemActive();

        if (ImGui.IsItemActivated())
            PushUndo();

        if (act)
        {
            Vector2 rel = (ImGui.GetIO().MousePos - origin) / size;
            s.LightPosX = Math.Clamp(minUv + rel.X * span, -0.50f, 1.50f);
            s.LightPosY = Math.Clamp(minUv + rel.Y * span, -0.50f, 1.50f);
        }

        var dl = ImGui.GetWindowDrawList();
        StudioTheme.DrawGlassCardBackground(dl, origin, origin + size, accent, 8f, act, hov);

        // Inner visible screen [0..1] rectangle
        Vector2 screenMin = origin + new Vector2((0f - minUv) / span * padW, (0f - minUv) / span * padH);
        Vector2 screenMax = origin + new Vector2((1f - minUv) / span * padW, (1f - minUv) / span * padH);
        dl.AddRectFilled(screenMin, screenMax, ImGui.ColorConvertFloat4ToU32(new Vector4(0.16f, 0.19f, 0.26f, 0.35f)), 2f);
        dl.AddRect(screenMin, screenMax, ImGui.ColorConvertFloat4ToU32(new Vector4(0.75f, 0.84f, 1.0f, 0.42f)), 2f, ImDrawFlags.None, 1.0f);

        // Subtle center crosshairs
        Vector2 scCenter = (screenMin + screenMax) * 0.5f;
        uint gridCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.75f, 0.84f, 1.0f, 0.14f));
        dl.AddLine(new Vector2(scCenter.X, screenMin.Y), new Vector2(scCenter.X, screenMax.Y), gridCol, 1f);
        dl.AddLine(new Vector2(screenMin.X, scCenter.Y), new Vector2(screenMax.X, scCenter.Y), gridCol, 1f);

        // Current source dot + SourceRadius preview ring (clipped inside pad)
        float nx = Math.Clamp((s.LightPosX - minUv) / span, 0.02f, 0.98f);
        float ny = Math.Clamp((s.LightPosY - minUv) / span, 0.02f, 0.98f);
        Vector2 dotPos = origin + new Vector2(nx * padW, ny * padH);

        dl.PushClipRect(origin + new Vector2(2f, 2f), origin + size - new Vector2(2f, 2f), true);
        float previewR = s.SourceRadius * (screenMax.Y - screenMin.Y);
        dl.AddCircle(dotPos, previewR, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.28f)), 28, 1.0f);
        dl.AddCircleFilled(dotPos, 9f, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.26f)), 16);
        dl.AddCircleFilled(dotPos, 4.5f, ImGui.ColorConvertFloat4ToU32(accent), 16);
        dl.AddCircleFilled(dotPos, 2.0f, ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 0.95f)), 12);
        dl.PopClipRect();

        if (hov)
            ImGui.SetTooltip($"Click & drag to move GodRays origin\nUV ({s.LightPosX:F2}, {s.LightPosY:F2})");
    }

    // ========================================================================
    //  TAB 5 — LIGHTING, SSGI & GODRAYS PRESETS
    // ========================================================================
    private void DrawPresetsTab()
    {
        ImGui.TextUnformatted("Save Lighting + SSGI Preset (Character-Relative):");
        ImGui.SetNextItemWidth(220);
        ImGui.InputTextWithHint("##lightPresetName", "Enter lighting preset name...", ref _newPresetName, 64);

        ImGui.SameLine();
        bool canSave = !string.IsNullOrWhiteSpace(_newPresetName);
        ImGui.BeginDisabled(!canSave);
        if (ImGui.Button("Save Preset"))
        {
            string safe = SafeShellHelper.SanitizePresetName(_newPresetName, "Helesthetic_Light");
            if (SafeShellHelper.TryResolveContainedPath(_presetDir, safe + ".json", out string path) &&
                _cam.TryGetSubjectTransform(_studio.SpawnAnchorMode, _targetManager, _objectTable, out var cPos, out var cFwd))
            {
                if (_studio.SavePresetToFile(path, cPos, cFwd, _ssgi.Settings))
                {
                    _newPresetName = string.Empty;
                    RefreshPresetList();
                    _presetStatus = $"Saved: {safe}.json";
                }
                else
                {
                    _presetStatus = $"Save failed: {safe}.json";
                }
            }
        }
        ImGui.EndDisabled();

        ImGui.SameLine();
        if (ImGui.Button("Open Folder"))
        {
            if (!SafeShellHelper.TryOpenDirectory(_presetDir, createIfMissing: true, out string err))
                _presetStatus = $"Could not open folder: {err}";
        }

        ImGui.Spacing();
        ImGui.TextUnformatted($"Saved Lighting Presets ({_presetFiles.Length}):");
        ImGui.SameLine();
        if (ImGui.SmallButton("Refresh")) RefreshPresetList();

        if (ImGui.BeginChild("LightPresetsChild", new Vector2(0, 260), true))
        {
            foreach (string file in _presetFiles)
            {
                string name = Path.GetFileNameWithoutExtension(file);
                if (ImGui.Selectable($"{name}##lp_{name}", false, ImGuiSelectableFlags.AllowDoubleClick))
                {
                    if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                        LoadPreset(file);
                }
                if (ImGui.BeginPopupContextItem($"lctx_{name}"))
                {
                    if (ImGui.MenuItem("Load Preset")) LoadPreset(file);
                    if (ImGui.MenuItem("Delete Preset"))
                    {
                        try { File.Delete(file); RefreshPresetList(); _presetStatus = $"Deleted: {name}"; }
                        catch (Exception ex) { _presetStatus = ex.Message; }
                    }
                    ImGui.EndPopup();
                }
            }
        }
        ImGui.EndChild();
        ImGui.TextDisabled("Double-click to load, or right-click to Load / Delete.");

        if (!string.IsNullOrEmpty(_presetStatus))
        {
            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.45f, 0.85f, 1f, 1f));
            ImGui.TextUnformatted(_presetStatus);
            ImGui.PopStyleColor();
        }
    }

    private bool DrawGodRaysViewportHandle(float gizmoScale)
    {
        var vp = ImGui.GetMainViewport();
        if (vp.Size.X < 10f || vp.Size.Y < 10f)
            return false;

        var s = _godRays.Settings;

        // Mode 1: Direct 2D Draggable Sun Handle on Viewport (tiny 38x38 hit window — never blocks other clicks!)
        if (s.SourceMode == 1)
        {
            _wasGodRaysGizmoUsing = false;
            float clampedX = Math.Clamp(s.LightPosX, 0.02f, 0.98f);
            float clampedY = Math.Clamp(s.LightPosY, 0.02f, 0.98f);
            Vector2 handleCenter = vp.Pos + new Vector2(clampedX * vp.Size.X, clampedY * vp.Size.Y);
            const float winSz = 40f;

            ImGui.SetNextWindowPos(handleCenter - new Vector2(winSz * 0.5f, winSz * 0.5f), ImGuiCond.Always);
            ImGui.SetNextWindowSize(new Vector2(winSz, winSz), ImGuiCond.Always);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
            var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground |
                        ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing |
                        ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove;

            if (ImGui.Begin("##HelestheticGodRays2DHandle", flags))
            {
                ImGui.InvisibleButton("##gr_vp_drag", new Vector2(winSz, winSz));
                bool hov = ImGui.IsItemHovered();
                bool act = ImGui.IsItemActive();

                if (ImGui.IsItemActivated())
                    PushUndo();

                if (act)
                {
                    Vector2 mp = ImGui.GetIO().MousePos;
                    s.LightPosX = Math.Clamp((mp.X - vp.Pos.X) / vp.Size.X, -0.50f, 1.50f);
                    s.LightPosY = Math.Clamp((mp.Y - vp.Pos.Y) / vp.Size.Y, -0.50f, 1.50f);
                }

                var dl = ImGui.GetWindowDrawList();
                Vector2 c = ImGui.GetWindowPos() + new Vector2(winSz * 0.5f, winSz * 0.5f);
                uint glowCol = ImGui.ColorConvertFloat4ToU32(new Vector4(1.00f, 0.84f, 0.40f, act ? 0.42f : (hov ? 0.30f : 0.18f)));
                uint rimCol  = ImGui.ColorConvertFloat4ToU32(new Vector4(1.00f, 0.88f, 0.48f, act || hov ? 1.0f : 0.82f));
                uint coreCol = ImGui.ColorConvertFloat4ToU32(new Vector4(1.00f, 0.96f, 0.78f, 1.0f));

                dl.AddCircleFilled(c, 16f, glowCol, 24);
                dl.AddCircle(c, 11f, rimCol, 24, act || hov ? 2.0f : 1.5f);
                dl.AddCircleFilled(c, 4.2f, coreCol, 16);
                for (int k = 0; k < 4; k++)
                {
                    float a = (k / 4f) * MathF.PI * 2f;
                    Vector2 d = new(MathF.Cos(a), MathF.Sin(a));
                    dl.AddLine(c + d * 12.5f, c + d * 17.5f, rimCol, 1.4f);
                }

                if (hov && !act)
                    ImGui.SetTooltip($"Drag GodRays Origin\nUV ({s.LightPosX:F2}, {s.LightPosY:F2})");
            }
            ImGui.End();
            ImGui.PopStyleVar(2);
            return false;
        }

        // Mode 2: Real 3D ImGuizmo Move (X/Y/Z) Handle for 3D World Anchor!
        if (s.SourceMode == 2 && _cam.HasCamera)
        {
            if (!s.HasWorldPos)
            {
                s.WorldPos = _cam.CamLookAt + new Vector3(0f, 2.5f, 0f);
                s.HasWorldPos = true;
            }

            var dl = ImGui.GetBackgroundDrawList();
            ImGuizmo.BeginFrame();
            ImGuizmo.SetOrthographic(false);
            ImGuizmo.AllowAxisFlip(false);
            ImGuizmo.SetGizmoSizeClipSpace(0.14f * Math.Clamp(gizmoScale, 0.50f, 1.75f));
            ImGuizmo.SetDrawlist(dl);
            ImGuizmo.SetRect(vp.Pos.X, vp.Pos.Y, vp.Size.X, vp.Size.Y);

            var view = new Matrix4x4(
                _cam.CamRight.X, _cam.CamUp.X, -_cam.CamForward.X, 0f,
                _cam.CamRight.Y, _cam.CamUp.Y, -_cam.CamForward.Y, 0f,
                _cam.CamRight.Z, _cam.CamUp.Z, -_cam.CamForward.Z, 0f,
                -Vector3.Dot(_cam.CamPos, _cam.CamRight),
                -Vector3.Dot(_cam.CamPos, _cam.CamUp),
                Vector3.Dot(_cam.CamPos, _cam.CamForward),
                1f);
            var proj = Matrix4x4.CreatePerspectiveFieldOfView(_cam.FovRad, _cam.Aspect, MathF.Max(_cam.NearPlane, 0.05f), 1000f);

            if (TryProjectWorldToScreen(s.WorldPos, vp.Pos, vp.Size, out Vector2 badgePos))
            {
                uint goldFill = ImGui.ColorConvertFloat4ToU32(new Vector4(1.00f, 0.84f, 0.36f, 0.25f));
                uint goldRim  = ImGui.ColorConvertFloat4ToU32(new Vector4(1.00f, 0.88f, 0.45f, 0.95f));
                dl.AddCircleFilled(badgePos, 13f, goldFill, 20);
                dl.AddCircle(badgePos, 13f, goldRim, 20, 1.6f);
                dl.AddText(badgePos + new Vector2(-11f, -25f), goldRim, "RAY");
            }

            Matrix4x4 model = Matrix4x4.CreateTranslation(s.WorldPos);
            ImGuizmo.SetID(9950);
            bool manipulated = ImGuizmo.Manipulate(ref view, ref proj, ImGuizmoOperation.Translate, ImGuizmoMode.World, ref model);
            bool isUsing = ImGuizmo.IsUsing();

            if (isUsing && !_wasGodRaysGizmoUsing)
                PushUndo();
            _wasGodRaysGizmoUsing = isUsing;

            if (manipulated)
            {
                Vector3 nextPos = new(model.M41, model.M42, model.M43);
                if (float.IsFinite(nextPos.X) && float.IsFinite(nextPos.Y) && float.IsFinite(nextPos.Z))
                    s.WorldPos = nextPos;
            }
            return true;
        }

        return false;
    }

    private bool TryProjectWorldToScreen(Vector3 worldPos, Vector2 vpPos, Vector2 vpSize, out Vector2 screenPos)
    {
        var v = _cam.WorldToShaderView(worldPos);
        if (v.Z <= 0.12f)
        {
            screenPos = Vector2.Zero;
            return false;
        }
        float tanHalf = MathF.Tan(_cam.FovRad * 0.5f);
        float aspect = MathF.Max(_cam.Aspect, 0.1f);
        float ndcX =  v.X / (aspect * tanHalf * v.Z);
        float ndcY = -v.Y / (tanHalf * v.Z);
        screenPos = new Vector2(
            vpPos.X + (ndcX * 0.5f + 0.5f) * vpSize.X,
            vpPos.Y + (ndcY * 0.5f + 0.5f) * vpSize.Y);
        return screenPos.X >= vpPos.X - 32f && screenPos.X <= vpPos.X + vpSize.X + 32f
            && screenPos.Y >= vpPos.Y - 32f && screenPos.Y <= vpPos.Y + vpSize.Y + 32f;
    }

    public void DrawViewportImGuizmo(float gizmoScale = 1.0f, bool suppressed = false, bool onLightingWorkspace = false, bool globalSnap45 = false)
    {
        _transformWidget.Snap45Enabled = globalSnap45;
        // Optional GodRays interactive viewport handles (2D Screen Drag or 3D Move ImGuizmo)
        // Strictly active only while Studio window is open on Lighting & GI -> GodRays tab, and hidden in Photo Mode!
        if (onLightingWorkspace && _activeTab == 4 && !_studio.PhotoModeHideGizmos &&
            _godRays.Enabled && (!_godRays.GposeOnly || _clientState.IsGPosing) &&
            _godRays.Settings.ShowViewportHandle &&
            (_godRays.Settings.SourceMode == 1 || _godRays.Settings.SourceMode == 2))
        {
            if (DrawGodRaysViewportHandle(gizmoScale))
                return;
        }
        else
        {
            _wasGodRaysGizmoUsing = false;
        }

        if (suppressed || !_clientState.IsGPosing || !_studio.BridgeActive || _studio.PhotoModeHideGizmos || !_studio.ShowViewportGizmo || !_cam.HasCamera)
        {
            if (!_clientState.IsGPosing || !_studio.BridgeActive)
                _wasDelKeyDown = _keyState[VirtualKey.DELETE];
            _wasGizmoUsing = false;
            return;
        }
        if (_studio.Lights.Count == 0)
        {
            _wasDelKeyDown = _keyState[VirtualKey.DELETE];
            _wasGizmoUsing = false;
            return;
        }

        // Delete key shortcut via Dalamud IKeyState (works even when Studio UI is collapsed & viewport has focus!)
        bool delPressed = PollDeleteJustPressed();
        if (delPressed && !_wasGizmoUsing && !ImGui.GetIO().WantTextInput && !ImGui.IsAnyItemActive())
        {
            PushUndo();
            _studio.DeleteSelectedLights();
            if (_studio.Lights.Count == 0)
            {
                _wasGizmoUsing = false;
                return;
            }
        }

        var vp = ImGui.GetMainViewport();
        if (vp.Size.X < 10f || vp.Size.Y < 10f) return;

        var dl = ImGui.GetBackgroundDrawList();
        ImGuizmo.BeginFrame();
        ImGuizmo.SetOrthographic(false);
        ImGuizmo.AllowAxisFlip(false);
        ImGuizmo.SetGizmoSizeClipSpace(0.14f * Math.Clamp(gizmoScale, 0.50f, 1.75f));
        ImGuizmo.SetDrawlist(dl);
        ImGuizmo.SetRect(vp.Pos.X, vp.Pos.Y, vp.Size.X, vp.Size.Y);

        var view = new Matrix4x4(
            _cam.CamRight.X, _cam.CamUp.X, -_cam.CamForward.X, 0f,
            _cam.CamRight.Y, _cam.CamUp.Y, -_cam.CamForward.Y, 0f,
            _cam.CamRight.Z, _cam.CamUp.Z, -_cam.CamForward.Z, 0f,
            -Vector3.Dot(_cam.CamPos, _cam.CamRight),
            -Vector3.Dot(_cam.CamPos, _cam.CamUp),
            Vector3.Dot(_cam.CamPos, _cam.CamForward),
            1f);
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(_cam.FovRad, _cam.Aspect, MathF.Max(_cam.NearPlane, 0.05f), 1000f);

        // --------------------------------------------------------------------
        //  1. ON-SCREEN DIRECT LIGHT BADGES & CLICK-TO-SELECT (REAL IMGUI HIT TARGETS)
        // --------------------------------------------------------------------
        // Pre-compute active gizmo screen center so click overlays never steal clicks from ImGuizmo handles!
        var selectedPre = _studio.GetEffectiveSelectedIndices();
        Vector2 activeGizmoScreen = new(-9999f, -9999f);
        if (selectedPre.Count > 0)
        {
            bool preWhole = _studio.GizmoWholeObject || selectedPre.Count > 1;
            Vector3 gPivot;
            if (!preWhole)
            {
                var l0 = _studio.Lights[selectedPre[0]];
                int hm = (l0.Type == 6) ? Math.Clamp(_studio.GizmoHandleMode, 0, 2)
                       : ((l0.Type == 1 || l0.Type == 3 || l0.Type == 4 || l0.Type == 5 || l0.Type == 7 || l0.Type == 8) && _studio.GizmoHandleMode == 1 ? 1 : 0);
                gPivot = hm == 1 ? l0.WorldTarget : (hm == 2 ? l0.WorldMid : l0.WorldPos);
            }
            else
            {
                Vector3 s = Vector3.Zero;
                foreach (int gi in selectedPre) s += StudioState.GetLightPivot(_studio.Lights[gi]);
                gPivot = s / selectedPre.Count;
            }
            if (TryProjectWorldToScreen(gPivot, vp.Pos, vp.Size, out var gsp))
                activeGizmoScreen = gsp;
        }

        const ImGuiWindowFlags pickFlags =
            ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove |
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoCollapse |
            ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoFocusOnAppearing;

        bool canSpawnPickers = !_wasGizmoUsing && !ImGuizmo.IsUsing() && !ImGuizmo.IsOver();

        // Draw & click-enable sub-handles (P0/P1/P2, A/B, +) of primary selected light
        if (_studio.SelectedLightIndex >= 0 && _studio.SelectedLightIndex < _studio.Lights.Count && selectedPre.Count == 1)
        {
            var selL = _studio.Lights[_studio.SelectedLightIndex];
            if (_studio.IsLightEffectivelyEnabled(selL) && (selL.Type == 1 || selL.Type == 3 || selL.Type >= 4))
            {
                var subPts = new List<(int Handle, Vector3 World, string Tag)>();
                if (selL.Type == 4 || selL.Type == 9)
                {
                    subPts.Add((0, selL.WorldPos, selL.Type == 9 ? "Base" : "A"));
                    subPts.Add((1, selL.WorldTarget, selL.Type == 9 ? "Top" : "B"));
                }
                else if (selL.Type == 6)
                {
                    subPts.Add((0, selL.WorldPos, "P0"));
                    subPts.Add((2, selL.WorldMid, "P1"));
                    subPts.Add((1, selL.WorldTarget, "P2"));
                }
                else
                {
                    subPts.Add((1, selL.WorldTarget, "+"));
                }

                foreach (var (hMode, wPt, tag) in subPts)
                {
                    if (!TryProjectWorldToScreen(wPt, vp.Pos, vp.Size, out var sp)) continue;
                    bool isActivePt = !_studio.GizmoWholeObject && _studio.GizmoHandleMode == hMode;
                    bool isHov = false;

                    // Spawn real transparent 22x22 click window when not overlapping active ImGuizmo pivot
                    if (canSpawnPickers && Vector2.Distance(sp, activeGizmoScreen) > 22f)
                    {
                        ImGui.SetNextWindowPos(sp - new Vector2(11f, 11f), ImGuiCond.Always);
                        ImGui.SetNextWindowSize(new Vector2(22f, 22f), ImGuiCond.Always);
                        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
                        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
                        if (ImGui.Begin($"##hs_sub_{_studio.SelectedLightIndex}_{hMode}", pickFlags))
                        {
                            if (ImGui.InvisibleButton($"##btn_sub_{hMode}", new Vector2(22f, 22f)))
                            {
                                _studio.SelectSingleLight(_studio.SelectedLightIndex);
                                _studio.GizmoWholeObject = false;
                                _studio.GizmoHandleMode = hMode;
                                _studio.GizmoOperationMode = 0;
                            }
                            isHov = ImGui.IsItemHovered();
                            if (isHov) ImGui.SetTooltip($"{selL.Name} — Point {tag}\nClick to drag this control point.");
                        }
                        ImGui.End();
                        ImGui.PopStyleVar(2);
                    }

                    float r = isActivePt ? 8.5f : (isHov ? 8.5f : 6.8f);
                    uint fill = ImGui.ColorConvertFloat4ToU32(isActivePt ? new Vector4(0.95f, 0.56f, 1.00f, 0.95f) : new Vector4(0.14f, 0.16f, 0.22f, 0.90f));
                    uint rim  = ImGui.ColorConvertFloat4ToU32(isHov || isActivePt ? new Vector4(1f, 1f, 1f, 1f) : new Vector4(0.85f, 0.65f, 1.00f, 0.88f));
                    dl.AddCircleFilled(sp, r, fill, 16);
                    dl.AddCircle(sp, r, rim, 16, isActivePt ? 1.8f : 1.3f);
                    var ts = ImGui.CalcTextSize(tag);
                    dl.AddText(sp - ts * 0.5f, ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 0.96f)), tag);
                }
            }
        }

        // Draw & click-enable numbered light pivot badges (1..20) for all enabled lights
        for (int i = 0; i < _studio.Lights.Count; i++)
        {
            var l = _studio.Lights[i];
            if (!_studio.IsLightEffectivelyEnabled(l)) continue;

            Vector3 pivotW = StudioState.GetLightPivot(l);
            if (!TryProjectWorldToScreen(pivotW, vp.Pos, vp.Size, out var sp)) continue;

            bool isSel = _studio.IsLightSelected(i);
            bool isPrimary = _studio.SelectedLightIndex == i;
            bool isHov = false;

            // Spawn real transparent 26x26 click target (never stolen by Ktisis/Brio or FFXIV!)
            bool overlapGizmo = isPrimary && _studio.GizmoWholeObject && Vector2.Distance(sp, activeGizmoScreen) < 20f;
            if (canSpawnPickers && !overlapGizmo)
            {
                ImGui.SetNextWindowPos(sp - new Vector2(13f, 13f), ImGuiCond.Always);
                ImGui.SetNextWindowSize(new Vector2(26f, 26f), ImGuiCond.Always);
                ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
                ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
                if (ImGui.Begin($"##hs_lgt_{i}", pickFlags))
                {
                    if (ImGui.InvisibleButton($"##btn_lgt_{i}", new Vector2(26f, 26f)))
                    {
                        if (IsAltHeld() && _studio.Lights.Count < StudioState.MaxLights)
                        {
                            PushUndo();
                            _studio.DuplicateLight(i);
                            _studio.GizmoWholeObject = true;
                        }
                        else if (IsShiftHeld())
                            _studio.ToggleMultiSelectLight(i);
                        else
                        {
                            _studio.SelectSingleLight(i);
                            _studio.GizmoWholeObject = true;
                        }
                    }
                    isHov = ImGui.IsItemHovered();
                    if (isHov) ImGui.SetTooltip($"{i + 1}: {l.Name}\nClick: Select | Shift+Click: Group | Alt+Click: Duplicate | Del: Delete\nTip: Hold Alt + Drag 3D Gizmo to duplicate in-place!");
                }
                ImGui.End();
                ImGui.PopStyleVar(2);
            }

            var pCol = GizmoPalette[i % GizmoPalette.Length];
            float rad = isPrimary ? 11.5f : (isSel ? 10.5f : (isHov ? 11.0f : 9.2f));
            if (isSel || isHov)
                dl.AddCircleFilled(sp, rad + 4.5f, ImGui.ColorConvertFloat4ToU32(new Vector4(pCol.X, pCol.Y, pCol.Z, 0.28f)), 20);

            dl.AddCircleFilled(sp, rad, ImGui.ColorConvertFloat4ToU32(new Vector4(0.08f, 0.09f, 0.13f, isSel ? 0.92f : 0.80f)), 20);
            dl.AddCircle(sp, rad, ImGui.ColorConvertFloat4ToU32(isHov ? new Vector4(1f, 1f, 1f, 1f) : pCol), 20, isSel ? 2.2f : 1.5f);

            string numStr = (i + 1).ToString();
            var ns = ImGui.CalcTextSize(numStr);
            dl.AddText(sp - ns * 0.5f, ImGui.ColorConvertFloat4ToU32(isSel ? new Vector4(1f, 1f, 1f, 1f) : pCol), numStr);
        }

        // --------------------------------------------------------------------
        //  2. 3D IMGUIZMO MANIPULATOR (MOVE / ROTATE / SCALE — OBJECT OR POINT)
        // --------------------------------------------------------------------
        var selectedList = _studio.GetEffectiveSelectedIndices();
        if (selectedList.Count == 0)
        {
            _wasGizmoUsing = false;
            return;
        }

        bool isGroupOrWhole = _studio.GizmoWholeObject || selectedList.Count > 1;
        int opMode = isGroupOrWhole ? Math.Clamp(_studio.GizmoOperationMode, 0, 2) : 0;
        var gzOp = opMode switch
        {
            1 => ImGuizmoOperation.Rotate,
            2 => ImGuizmoOperation.Scale,
            _ => ImGuizmoOperation.Translate,
        };

        int singleHandleMode = 0;
        Vector3 livePivot;
        if (!isGroupOrWhole)
        {
            var l = _studio.Lights[selectedList[0]];
            singleHandleMode = ResolveHandleMode(l);
            livePivot = singleHandleMode switch
            {
                1 => l.WorldTarget,
                2 => l.WorldMid,
                _ => l.WorldPos,
            };
        }
        else
        {
            Vector3 sum = Vector3.Zero;
            foreach (int idx in selectedList)
                sum += StudioState.GetLightPivot(_studio.Lights[idx]);
            livePivot = sum / selectedList.Count;
        }

        Quaternion localBasisQ = (_gizmoLocalSpace && selectedList.Count > 0)
            ? StudioState.ComputeLightWorldRotation(_studio.Lights[selectedList[0]])
            : Quaternion.Identity;

        if (!_wasGizmoUsing)
            _dragModel = Matrix4x4.CreateFromQuaternion(localBasisQ) * Matrix4x4.CreateTranslation(livePivot);

        if (isGroupOrWhole && IsAltHeld() && !_wasGizmoUsing && _studio.Lights.Count + selectedList.Count <= StudioState.MaxLights
            && TryProjectWorldToScreen(livePivot, vp.Pos, vp.Size, out var altSp))
        {
            const string altTag = "ALT + Drag: Duplicate";
            var ts = ImGui.CalcTextSize(altTag);
            var pillMin = new Vector2(altSp.X - ts.X * 0.5f - 6f, altSp.Y + 18f);
            var pillMax = new Vector2(altSp.X + ts.X * 0.5f + 6f, altSp.Y + 18f + ts.Y + 4f);
            dl.AddRectFilled(pillMin, pillMax, ImGui.ColorConvertFloat4ToU32(new Vector4(0.08f, 0.10f, 0.14f, 0.88f)), 4f);
            dl.AddRect(pillMin, pillMax, ImGui.ColorConvertFloat4ToU32(new Vector4(0.95f, 0.78f, 0.25f, 0.90f)), 4f, ImDrawFlags.None, 1.1f);
            dl.AddText(new Vector2(pillMin.X + 6f, pillMin.Y + 2f), ImGui.ColorConvertFloat4ToU32(new Vector4(1.00f, 0.88f, 0.45f, 1f)), altTag);
        }

        int gzId = 4200 + selectedList[0] * 12 + (isGroupOrWhole ? 8 : singleHandleMode) + opMode;
        ImGuizmo.SetID(gzId);
        var gzMode = _gizmoLocalSpace ? ImGuizmoMode.Local : ImGuizmoMode.World;
        bool manipulated = ImGuizmo.Manipulate(ref view, ref proj, gzOp, gzMode, ref _dragModel);
        bool isUsing = ImGuizmo.IsUsing();

        if (isUsing && !_wasGizmoUsing)
        {
            PushUndo();
            if (isGroupOrWhole && IsAltHeld())
                _studio.DuplicateInPlaceForDrag(selectedList);

            _dragPivot = livePivot;
            _dragStartBasisQ = localBasisQ;
            _groupDragEuler = _groupEulerDeg;
            _dragSnapshots.Clear();
            foreach (int idx in selectedList)
            {
                var sl = _studio.Lights[idx];
                Vector3 startEuler = StudioState.HasDirectionalOrientation(sl)
                    ? TransformWidget.QuatToEulerDeg(StudioState.ComputeLightWorldRotation(sl))
                    : sl.GizmoEulerDeg;
                _dragSnapshots.Add((idx, sl.WorldPos, sl.WorldTarget, sl.WorldMid, sl.Size, sl.PlaneHeight, sl.SpotAngle, startEuler));
            }
        }
        _wasGizmoUsing = isUsing;

        if (manipulated && _dragSnapshots.Count > 0)
        {
            if (!isGroupOrWhole && _dragSnapshots.Count == 1)
            {
                var l = _studio.Lights[_dragSnapshots[0].Idx];
                var newPos = _dragModel.Translation;
                if (singleHandleMode == 1) l.WorldTarget = newPos;
                else if (singleHandleMode == 2) l.WorldMid = newPos;
                else l.WorldPos = newPos;
            }
            else if (opMode == 0) // Translate whole light / group uniformly
            {
                Vector3 delta = _dragModel.Translation - _dragPivot;
                foreach (var snap in _dragSnapshots)
                {
                    if (snap.Idx < 0 || snap.Idx >= _studio.Lights.Count) continue;
                    var l = _studio.Lights[snap.Idx];
                    l.WorldPos    = snap.Pos + delta;
                    l.WorldTarget = snap.Tgt + delta;
                    l.WorldMid    = snap.Mid + delta;
                }
            }
            else if (opMode == 1) // Rotate whole light / group around pivot (supports World/Local + 45° snap!)
            {
                Quaternion curQ = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(_dragModel));
                Quaternion dragRotDelta = Quaternion.Normalize(curQ * Quaternion.Inverse(_dragStartBasisQ));
                bool snap45 = _transformWidget.IsSnap45Active;

                if (_dragSnapshots.Count == 1)
                {
                    var snap = _dragSnapshots[0];
                    if (snap.Idx >= 0 && snap.Idx < _studio.Lights.Count)
                    {
                        var l = _studio.Lights[snap.Idx];
                        Quaternion effDelta = dragRotDelta;
                        if (snap45)
                        {
                            Quaternion startQ = TransformWidget.EulerDegToQuat(snap.Euler);
                            Vector3 rawEuler  = TransformWidget.QuatToEulerDeg(Quaternion.Normalize(dragRotDelta * startQ));
                            Vector3 snapEuler = TransformWidget.SnapChangedAxes45(snap.Euler, rawEuler);
                            effDelta = Quaternion.Normalize(TransformWidget.EulerDegToQuat(snapEuler) * Quaternion.Inverse(startQ));
                        }

                        l.WorldPos    = _dragPivot + Vector3.Transform(snap.Pos - _dragPivot, effDelta);
                        l.WorldTarget = _dragPivot + Vector3.Transform(snap.Tgt - _dragPivot, effDelta);
                        l.WorldMid    = _dragPivot + Vector3.Transform(snap.Mid - _dragPivot, effDelta);
                        if (l.Type == 7)
                        {
                            StudioState.GetPlaneWorldBasis(snap.Pos, snap.Tgt, snap.SpotAng, out var oldU, out _);
                            var newU = Vector3.Transform(oldU, effDelta);
                            l.SpotAngle = StudioState.ComputePlaneRollDeg(l.WorldPos, l.WorldTarget, newU);
                        }
                        l.GizmoEulerDeg = StudioState.HasDirectionalOrientation(l)
                            ? TransformWidget.QuatToEulerDeg(StudioState.ComputeLightWorldRotation(l))
                            : TransformWidget.QuatToEulerDeg(Quaternion.Normalize(effDelta * TransformWidget.EulerDegToQuat(snap.Euler)));
                    }
                }
                else
                {
                    Quaternion effDelta = dragRotDelta;
                    if (snap45)
                    {
                        Vector3 dEuler = TransformWidget.QuatToEulerDeg(dragRotDelta);
                        Vector3 snappedDelta = new(
                            TransformWidget.SnapAngle45(dEuler.X),
                            TransformWidget.SnapAngle45(dEuler.Y),
                            TransformWidget.SnapAngle45(dEuler.Z));
                        effDelta = TransformWidget.EulerDegToQuat(snappedDelta);
                    }

                    foreach (var snap in _dragSnapshots)
                    {
                        if (snap.Idx < 0 || snap.Idx >= _studio.Lights.Count) continue;
                        var l = _studio.Lights[snap.Idx];
                        l.WorldPos    = _dragPivot + Vector3.Transform(snap.Pos - _dragPivot, effDelta);
                        l.WorldTarget = _dragPivot + Vector3.Transform(snap.Tgt - _dragPivot, effDelta);
                        l.WorldMid    = _dragPivot + Vector3.Transform(snap.Mid - _dragPivot, effDelta);
                        if (l.Type == 7)
                        {
                            StudioState.GetPlaneWorldBasis(snap.Pos, snap.Tgt, snap.SpotAng, out var oldU, out _);
                            var newU = Vector3.Transform(oldU, effDelta);
                            l.SpotAngle = StudioState.ComputePlaneRollDeg(l.WorldPos, l.WorldTarget, newU);
                        }
                        l.GizmoEulerDeg = StudioState.HasDirectionalOrientation(l)
                            ? TransformWidget.QuatToEulerDeg(StudioState.ComputeLightWorldRotation(l))
                            : TransformWidget.QuatToEulerDeg(Quaternion.Normalize(effDelta * TransformWidget.EulerDegToQuat(snap.Euler)));
                    }
                    _groupEulerDeg = TransformWidget.QuatToEulerDeg(
                        Quaternion.Normalize(effDelta * TransformWidget.EulerDegToQuat(_groupDragEuler)));
                }
            }
            else // Scale whole light / group
            {
                float sx = new Vector3(_dragModel.M11, _dragModel.M12, _dragModel.M13).Length();
                float sy = new Vector3(_dragModel.M21, _dragModel.M22, _dragModel.M23).Length();
                float sz = new Vector3(_dragModel.M31, _dragModel.M32, _dragModel.M33).Length();
                int movedAxes = (MathF.Abs(sx - 1f) > 1e-3f ? 1 : 0)
                              + (MathF.Abs(sy - 1f) > 1e-3f ? 1 : 0)
                              + (MathF.Abs(sz - 1f) > 1e-3f ? 1 : 0);
                float uScale = movedAxes == 1 ? (sx * sy * sz) : MathF.Cbrt(MathF.Max(sx * sy * sz, 1e-5f));
                uScale = Math.Clamp(uScale, 0.08f, 8.0f);

                foreach (var snap in _dragSnapshots)
                {
                    if (snap.Idx < 0 || snap.Idx >= _studio.Lights.Count) continue;
                    var l = _studio.Lights[snap.Idx];
                    if (_dragSnapshots.Count == 1 && (l.Type == 4 || l.Type == 6 || l.Type == 9))
                    {
                        // Stretch/scale Tube length or Spline curve geometry directly in 3D!
                        l.WorldPos    = Vector3.Transform(snap.Pos - _dragPivot, _dragModel);
                        l.WorldTarget = Vector3.Transform(snap.Tgt - _dragPivot, _dragModel);
                        l.WorldMid    = Vector3.Transform(snap.Mid - _dragPivot, _dragModel);
                    }
                    else if (_dragSnapshots.Count == 1 && l.Type == 7)
                    {
                        l.Size        = Math.Clamp(snap.Size * sx, 0.12f, 6.00f);
                        l.PlaneHeight = Math.Clamp(snap.PlaneH * sy, 0.12f, 6.00f);
                    }
                    else if (_dragSnapshots.Count == 1)
                    {
                        float minSz = l.Type == 5 ? 0.15f : 0.05f;
                        float maxSz = l.Type == 5 ? 2.50f : 4.00f;
                        l.Size = Math.Clamp(snap.Size * uScale, minSz, maxSz);
                    }
                    else
                    {
                        // Multi-select group scale: expand/contract entire rig around shared center + scale emitters
                        l.WorldPos    = Vector3.Transform(snap.Pos - _dragPivot, _dragModel);
                        l.WorldTarget = Vector3.Transform(snap.Tgt - _dragPivot, _dragModel);
                        l.WorldMid    = Vector3.Transform(snap.Mid - _dragPivot, _dragModel);
                        if (l.Type != 4 && l.Type != 6)
                            l.Size = Math.Clamp(snap.Size * uScale, l.Type == 5 ? 0.15f : 0.05f, l.Type == 5 ? 2.50f : 4.00f);
                    }
                }
            }
        }
    }

    public void SnapBuiltInPreset(int presetIndex, bool pushUndo = true)
    {
        if (_cam.TryGetSubjectTransform(_studio.SpawnAnchorMode, _targetManager, _objectTable, out var chestPos, out var forward))
        {
            if (pushUndo) PushUndo();
            _studio.ApplyBuiltInPreset(chestPos, forward, presetIndex);
        }
    }

    private void AlignExistingRigToLiveCamera()
    {
        if (_studio.Lights.Count == 0 || !_cam.TryGetCameraFocusTransform(_targetManager, _objectTable, out var newChest, out var newFwd))
            return;

        PushUndo();

        Vector3 oldAnchor = _studio.SubjectAnchorWorld;
        Vector3 oldFwd = _studio.Lights[0].WorldPos - oldAnchor;
        oldFwd.Y = 0f;
        if (oldFwd.LengthSquared() < 1e-4f) oldFwd = Vector3.UnitZ;
        oldFwd = Vector3.Normalize(oldFwd);

        Vector3 targetFwd = newFwd;
        targetFwd.Y = 0f;
        if (targetFwd.LengthSquared() < 1e-4f) targetFwd = Vector3.UnitZ;
        targetFwd = Vector3.Normalize(targetFwd);

        float oldAng = MathF.Atan2(oldFwd.X, oldFwd.Z);
        float newAng = MathF.Atan2(targetFwd.X, targetFwd.Z);
        Quaternion rotY = Quaternion.CreateFromAxisAngle(Vector3.UnitY, newAng - oldAng);

        foreach (var l in _studio.Lights)
        {
            l.WorldPos    = newChest + Vector3.Transform(l.WorldPos - oldAnchor, rotY);
            l.WorldTarget = newChest + Vector3.Transform(l.WorldTarget - oldAnchor, rotY);
            l.WorldMid    = newChest + Vector3.Transform(l.WorldMid - oldAnchor, rotY);
        }
        _studio.SubjectAnchorWorld = newChest;
    }

    private int ResolveHandleMode(StudioLight l)
    {
        if (l.Type == 6)
            return Math.Clamp(_studio.GizmoHandleMode, 0, 2);
        return (l.Type != 0 && l.Type != 2 && _studio.GizmoHandleMode == 1) ? 1 : 0;
    }

    private void SpawnNewLight(int lightType)
    {
        if (_cam.TryGetSubjectTransform(_studio.SpawnAnchorMode, _targetManager, _objectTable, out var chestPos, out var forward))
        {
            PushUndo();
            _studio.SpawnLight(lightType, chestPos, forward);
        }
    }

    private void LoadPreset(string file)
    {
        if (_cam.TryGetSubjectTransform(_studio.SpawnAnchorMode, _targetManager, _objectTable, out var cPos, out var cFwd))
        {
            PushUndo();
            if (_studio.LoadPresetFromFile(file, cPos, cFwd, _ssgi))
                _presetStatus = $"Loaded: {Path.GetFileNameWithoutExtension(file)}";
            else
                _presetStatus = $"Invalid preset: {Path.GetFileName(file)}";
        }
    }

    public void RefreshPresetList()
    {
        try
        {
            _presetFiles = Directory.Exists(_presetDir)
                ? Directory.GetFiles(_presetDir, "*.json").OrderBy(Path.GetFileName).ToArray()
                : [];
        }
        catch { _presetFiles = []; }
    }

    // Undo-aware slider/drag helpers (optional right-click reset where sensible)
    private bool SliderWithUndo(string label, ref float val, float min, float max, string fmt, float? rightClickResetVal = null)
    {
        bool changed = StudioTheme.SliderFloatGlass(label, ref val, min, max, fmt);
        if (ImGui.IsItemActivated()) PushUndo();

        if (rightClickResetVal.HasValue && ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
        {
            float resetVal = Math.Clamp(rightClickResetVal.Value, min, max);
            if (MathF.Abs(val - resetVal) > 1e-6f)
            {
                PushUndo();
                val = resetVal;
                changed = true;
            }
        }
        return changed;
    }

    private bool SliderIntWithUndo(string label, ref int val, int min, int max)
    {
        bool changed = StudioTheme.SliderIntGlass(label, ref val, min, max);
        if (ImGui.IsItemActivated()) PushUndo();
        return changed;
    }

    private bool DragFloat3WithUndo(string label, ref Vector3 val, float speed)
    {
        bool changed = ImGui.DragFloat3(label, ref val, speed);
        if (ImGui.IsItemActivated()) PushUndo();
        return changed;
    }

    private bool ColorEdit3WithUndo(string label, ref Vector3 val)
    {
        bool changed = ImGui.ColorEdit3(label, ref val);
        if (ImGui.IsItemActivated()) PushUndo();
        return changed;
    }
}
