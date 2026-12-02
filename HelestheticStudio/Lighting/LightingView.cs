using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Bindings.ImGuizmo;
using Dalamud.Plugin.Services;
using HelestheticStudio.UI;

namespace HelestheticStudio;

public sealed class LightingView
{
    private readonly StudioState _studio;
    private readonly SsgiState _ssgi;
    private readonly SharedCameraTracker _cam;
    private readonly IClientState _clientState;
    private readonly ITargetManager _targetManager;
    private readonly IObjectTable _objectTable;
    private readonly string _presetDir;
    private readonly LightingHistory _history = new();

    private int _activeTab = 0; // 0=Lights, 1=Darkroom/Material, 2=Shadows, 3=SSGI/AO, 4=Presets
    private string _newPresetName = string.Empty;
    private string _presetStatus = string.Empty;
    private string[] _presetFiles = [];
    private bool _wasGizmoUsing = false;

    private static readonly string[] LightTypes =
        ["Softbox (Area)", "Spotlight (Cone)", "Point Light", "Directional (Sun)"];
    private static readonly string[] LightTypeBadges = ["SOFT", "SPOT", "PNT", "SUN"];
    private static readonly string[] GoboTypes = ["None", "Window Blinds", "Vertical Slats", "Studio Ring"];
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
    private static readonly Vector4[] GizmoPalette =
    [
        new(1.00f, 0.78f, 0.15f, 1f),
        new(0.15f, 0.85f, 1.00f, 1f),
        new(1.00f, 0.25f, 0.85f, 1f),
        new(0.35f, 1.00f, 0.40f, 1f),
        new(1.00f, 0.48f, 0.15f, 1f),
        new(0.62f, 0.40f, 1.00f, 1f),
        new(0.20f, 0.80f, 0.80f, 1f),
        new(1.00f, 0.35f, 0.45f, 1f),
    ];

    public LightingView(
        StudioState studio,
        SsgiState ssgi,
        SharedCameraTracker cam,
        IClientState clientState,
        ITargetManager targetManager,
        IObjectTable objectTable,
        string presetDir)
    {
        _studio = studio;
        _ssgi = ssgi;
        _cam = cam;
        _clientState = clientState;
        _targetManager = targetManager;
        _objectTable = objectTable;
        _presetDir = presetDir;
        RefreshPresetList();
    }

    private void PushUndo() => _history.PushUndo(_studio, _ssgi);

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

    public void DrawWorkspace(Action drawUnifiedStatusBar)
    {
        DrawStickyHeader(drawUnifiedStatusBar);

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
                case 4: DrawPresetsTab(); break;
            }
        }
        ImGui.EndChild();
    }

    private void DrawStickyHeader(Action drawUnifiedStatusBar)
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
        if (StudioIconButtons.DrawPhotoModeToggleButton("##top_photomode", _studio.PhotoModeHideGizmos, new Vector2(34f, 34f),
            _studio.PhotoModeHideGizmos ? "Photo Mode: ON (All 3D Gizmos Hidden for Screenshot)\nClick to show gizmos."
                                        : "Photo Mode: OFF (3D Light Gizmos Visible)\nClick to hide gizmos cleanly for screenshot."))
            _studio.PhotoModeHideGizmos = !_studio.PhotoModeHideGizmos;

        float ctrlY = rowStartY + centerOffsetY;
        ImGui.SameLine(0, 12);
        ImGui.SetCursorPosY(ctrlY);
        bool ssgiGpose = _ssgi.GposeOnly;
        if (ImGui.Checkbox("SSGI GPose", ref ssgiGpose))
            _ssgi.GposeOnly = ssgiGpose;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Restrict SSGI to GPose only (0% FPS cost in Gameplay).\nUncheck to run SSGI in Gameplay too.");

        ImGui.SameLine(0, 10);
        ImGui.SetCursorPosY(ctrlY);
        ImGui.AlignTextToFramePadding();
        if (lightState == StudioIconButtons.ToggleVisualState.Active || ssgiState == StudioIconButtons.ToggleVisualState.Active)
            ImGui.TextColored(new Vector4(0.25f, 0.95f, 0.55f, 1f), _clientState.IsGPosing ? "LIVE (GPose)" : "LIVE");
        else if (lightState == StudioIconButtons.ToggleVisualState.Standby || ssgiState == StudioIconButtons.ToggleVisualState.Standby)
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
            _history.Undo(_studio, _ssgi);

        ImGui.SameLine(0, 4);
        if (StudioIconButtons.DrawToolRedoButton("##ltb_redo", _history.CanRedo, toolSize,
            _history.CanRedo ? "Redo last Lighting & GI edit" : "Redo (nothing to redo)"))
            _history.Redo(_studio, _ssgi);

        StudioIconButtons.DrawToolbarDivider(toolSize.Y);

        ImGui.SameLine(0, 6);
        if (StudioIconButtons.DrawAlignToCameraButton("##ltb_align", _studio.Lights.Count > 0, toolSize,
            "Align Existing Rig to Active Camera PoV\nRotates & re-centers your lights to face the current camera (ideal after switching to Ktisis Camera #2!)."))
            AlignExistingRigToLiveCamera();

        // Far-right isolated Reset Lighting & SSGI button (undoable)
        ImGui.SameLine(0, 8);
        float resetX = MathF.Max(ImGui.GetCursorPosX(), rightEdgeX - toolSize.X);
        ImGui.SetCursorPos(new Vector2(resetX, row2Y));
        if (StudioIconButtons.DrawToolResetButton("##ltb_reset", toolSize,
            "Reset Lighting Material, Shadows & SSGI to Defaults\n(Undoable via Undo button)"))
        {
            PushUndo();
            _studio.MasterExposureEV = 0.0f;
            _studio.SceneDimming = 0.45f;
            _studio.BackdropDimming = 0.25f;
            _studio.ResetMaterialDefaults();
            _studio.ResetShadowDefaults();
            _ssgi.ResetDefaults();
        }

        ImGui.SetCursorPosY(row2Y + toolSize.Y + ImGui.GetStyle().ItemSpacing.Y);

        // Row 3: Full-width Master Studio Exposure EV slider (Right-click to reset to 0.00 EV)
        float exp = _studio.MasterExposureEV;
        ImGui.SetNextItemWidth(-1);
        if (SliderWithUndo("##studioMasterEV", ref exp, -3.0f, 3.0f, "Studio Light Exposure: %+.2f EV", 0.0f))
            _studio.MasterExposureEV = exp;

        drawUnifiedStatusBar();

        string gposeNote = _clientState.IsGPosing ? $"Lights: {_studio.Lights.Count}/8" : "Lights: GPose Standby";
        string ssgiMode = _ssgi.Settings.QualityMode == 0 ? (_clientState.IsGPosing ? "Auto (Ultra)" : "Auto (Fast)") : $"{_ssgi.Settings.SliceCount}x{_ssgi.Settings.StepsPerDirection}";
        ImGui.TextDisabled($"{gposeNote}  |  Live FOV: {_cam.FovDeg:F1}°  |  SSGI: {ssgiMode}");
        ImGui.Separator();
    }

    // ========================================================================
    //  TAB 1 — 8 STUDIO LIGHTS & 3D GIZMO (VECTOR ICON CONTROLS)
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

        // Clean 10px gap between checkboxes above and Quick Rigs icon grid
        ImGui.Dummy(new Vector2(0f, 6f));

        // Compact Vector Icon Bar: Quick Rigs & Spawn Lights (uniform 30x25 grid!)
        Vector2 rigBtn = new(30f, 25f);
        Vector2 spBtn  = new(30f, 25f);
        float baseX    = ImGui.GetCursorPosX();
        float iconColX = baseX + 92f; // Unified left alignment column for both rows!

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

        // Row B: Spawn Light Icons (exact same column X & pixel-locked baseline!)
        bool canSpawn = _studio.Lights.Count < StudioState.MaxLights;
        float spRowY = ImGui.GetCursorPosY();
        float spRightEdge = baseX + ImGui.GetContentRegionAvail().X;
        float spTextY = spRowY + MathF.Max(0f, (spBtn.Y - ImGui.GetTextLineHeight()) * 0.5f);

        ImGui.SetCursorPos(new Vector2(baseX, spTextY));
        ImGui.TextUnformatted($"Spawn ({_studio.Lights.Count}/{StudioState.MaxLights}):");

        ImGui.SameLine();
        ImGui.SetCursorPos(new Vector2(iconColX, spRowY));
        if (StudioIconButtons.DrawSpawnSoftboxButton("##sp_soft", canSpawn, spBtn, "Spawn +Softbox (Area Light)\nSpawns in front of active Camera PoV aiming at subject."))
            SpawnNewLight(0);
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(spRowY);
        if (StudioIconButtons.DrawSpawnSpotlightButton("##sp_spot", canSpawn, spBtn, "Spawn +Spotlight (Cone + Gobo)\nSpawns in front of active Camera PoV aiming at subject."))
            SpawnNewLight(1);
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(spRowY);
        if (StudioIconButtons.DrawSpawnPointLightButton("##sp_point", canSpawn, spBtn, "Spawn +Point Light (Omnidirectional)\nSpawns in front of active Camera PoV."))
            SpawnNewLight(2);
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(spRowY);
        if (StudioIconButtons.DrawSpawnSunLightButton("##sp_sun", canSpawn, spBtn, "Spawn +Directional / Sun Light\nParallel directional rays from Camera PoV."))
            SpawnNewLight(3);

        // Far-right isolated Clear All trash icon
        ImGui.SameLine(0, 8);
        float clearX = MathF.Max(ImGui.GetCursorPosX(), spRightEdge - rigBtn.X);
        ImGui.SetCursorPos(new Vector2(clearX, spRowY));
        if (StudioIconButtons.DrawToolTrashButton("##sp_clear", _studio.Lights.Count > 0, rigBtn,
            "Clear All Lights\nRemoves all studio lights (Undoable via Undo button)."))
        {
            PushUndo();
            _studio.ClearAllLights();
        }

        // Clean 10px breathing space between Spawn icons and Light Lister box
        ImGui.SetCursorPos(new Vector2(baseX, spRowY + spBtn.Y + 10f));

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

                for (int i = 0; i < _studio.Lights.Count; i++)
                {
                    var l = _studio.Lights[i];
                    var col = GizmoPalette[i % GizmoPalette.Length];
                    bool isSel = _studio.SelectedLightIndex == i;
                    bool effOn = _studio.IsLightEffectivelyEnabled(l);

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
                        l.Solo ? "Solo: ON (Click to un-solo)" : "Solo Light (Isolate this light)"))
                    {
                        PushUndo();
                        l.Solo = !l.Solo;
                    }
                    ImGui.SameLine(0, 6);

                    float availNameW = MathF.Max(110f, ImGui.GetContentRegionAvail().X - (miniBtn.X * 2f + 10f));
                    string badge = l.Type >= 0 && l.Type < LightTypeBadges.Length ? LightTypeBadges[l.Type] : "LGT";
                    string shadTag = l.CastShadow ? " [Sh]" : "";
                    if (ImGui.Selectable($"[{badge}] {l.Name}{shadTag}##sel", isSel, ImGuiSelectableFlags.None, new Vector2(availNameW, 20)))
                        _studio.SelectedLightIndex = i;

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
        }

        // Selected Light Inspector (all edits Undo-tracked!)
        if (_studio.SelectedLightIndex >= 0 && _studio.SelectedLightIndex < _studio.Lights.Count)
        {
            var light = _studio.Lights[_studio.SelectedLightIndex];
            ImGui.Separator();

            string nameBuf = light.Name;
            if (ImGui.InputText("Light Name", ref nameBuf, 48)) light.Name = nameBuf;

            if (light.Type == 1 || light.Type == 3)
            {
                int dragMode = _studio.EditTargetMode ? 1 : 0;
                if (ImGui.RadioButton("Drag Light Origin", ref dragMode, 0)) _studio.EditTargetMode = false;
                ImGui.SameLine();
                if (ImGui.RadioButton("Drag Aim Target (+)", ref dragMode, 1)) _studio.EditTargetMode = true;
            }
            else
            {
                _studio.EditTargetMode = false;
            }

            int type = light.Type;
            if (ImGui.Combo("Light Type", ref type, LightTypes, LightTypes.Length)) { PushUndo(); light.Type = type; }

            float kelvin = light.Kelvin;
            if (SliderWithUndo("Color Temp (Kelvin)", ref kelvin, 1800f, 10000f, "%.0f K")) light.Kelvin = kelvin;

            var tint = light.Tint;
            if (ColorEdit3WithUndo("Creative Gel Tint", ref tint)) light.Tint = tint;

            float intensity = light.Intensity;
            if (SliderWithUndo("Intensity", ref intensity, 0f, 10f, "%.2f")) light.Intensity = intensity;

            float size = light.Size;
            if (SliderWithUndo("Emitter Size (m)", ref size, 0.05f, 4f, "%.2f m")) light.Size = size;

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

            bool castShadow = light.CastShadow;
            if (ImGui.Checkbox("Cast Contact-Hardening Shadows", ref castShadow)) { PushUndo(); light.CastShadow = castShadow; }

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

            var wp = light.WorldPos;
            if (DragFloat3WithUndo("World Pos (X, Y, Z)", ref wp, 0.02f)) light.WorldPos = wp;
            if (light.Type == 1 || light.Type == 3)
            {
                var wt = light.WorldTarget;
                if (DragFloat3WithUndo("World Target (X, Y, Z)", ref wt, 0.02f)) light.WorldTarget = wt;
            }
        }

        ImGui.PopItemWidth();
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
    //  TAB 5 — LIGHTING & SSGI PRESETS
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
            var safe = string.Concat(_newPresetName.Trim().Split(Path.GetInvalidFileNameChars()));
            if (!string.IsNullOrWhiteSpace(safe) && _cam.TryGetSubjectTransform(_studio.SpawnAnchorMode, _targetManager, _objectTable, out var cPos, out var cFwd))
            {
                var path = Path.Combine(_presetDir, safe + ".json");
                _studio.SavePresetToFile(path, cPos, cFwd, _ssgi.Settings);
                _newPresetName = string.Empty;
                RefreshPresetList();
                _presetStatus = $"Saved: {safe}.json";
            }
        }
        ImGui.EndDisabled();

        ImGui.SameLine();
        if (ImGui.Button("Open Folder"))
        {
            try { Directory.CreateDirectory(_presetDir); Process.Start(new ProcessStartInfo("explorer.exe", _presetDir) { UseShellExecute = true }); }
            catch { }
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
            ImGui.TextColored(new Vector4(0.45f, 0.85f, 1f, 1f), _presetStatus);
    }

    public void DrawViewportImGuizmo()
    {
        if (!_clientState.IsGPosing || !_studio.BridgeActive || _studio.PhotoModeHideGizmos || !_studio.ShowViewportGizmo || !_cam.HasCamera)
        {
            _wasGizmoUsing = false;
            return;
        }
        if (_studio.SelectedLightIndex < 0 || _studio.SelectedLightIndex >= _studio.Lights.Count)
        {
            _wasGizmoUsing = false;
            return;
        }

        var vp = ImGui.GetMainViewport();
        if (vp.Size.X < 10f || vp.Size.Y < 10f) return;

        ImGuizmo.BeginFrame();
        ImGuizmo.SetOrthographic(false);
        ImGuizmo.AllowAxisFlip(false);
        ImGuizmo.SetDrawlist(ImGui.GetBackgroundDrawList());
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

        var light = _studio.Lights[_studio.SelectedLightIndex];
        var editPos = _studio.EditTargetMode ? light.WorldTarget : light.WorldPos;
        var model = Matrix4x4.CreateTranslation(editPos);

        ImGuizmo.SetID(4200 + _studio.SelectedLightIndex * 2 + (_studio.EditTargetMode ? 1 : 0));
        bool manipulated = ImGuizmo.Manipulate(ref view, ref proj, ImGuizmoOperation.Translate, ImGuizmoMode.World, ref model);
        bool isUsing = ImGuizmo.IsUsing();

        if (isUsing && !_wasGizmoUsing)
            PushUndo();
        _wasGizmoUsing = isUsing;

        if (manipulated)
        {
            var newPos = model.Translation;
            if (_studio.EditTargetMode) light.WorldTarget = newPos;
            else light.WorldPos = newPos;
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
        }
        _studio.SubjectAnchorWorld = newChest;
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
        bool changed = ImGui.SliderFloat(label, ref val, min, max, fmt);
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
        bool changed = ImGui.SliderInt(label, ref val, min, max);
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
