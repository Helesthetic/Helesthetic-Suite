using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Bindings.ImGuizmo;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Game.ClientState.Objects;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using HelestheticStudio.UI;

namespace HelestheticStudio;

public sealed class StageView
{
    private readonly StageState _stage;
    private readonly StudioState _studio;
    private readonly SharedCameraTracker _cam;
    private readonly IClientState _clientState;
    private readonly ITargetManager _targetManager;
    private readonly IObjectTable _objectTable;
    private readonly IKeyState _keyState;
    private readonly StageTextBaker? _textBaker;
    private readonly IReadOnlyList<string> _installedFonts;
    private readonly StageHistory _history = new();

    private int _gizmoOp = 0; // 0=Translate, 1=Rotate, 2=Scale
    private bool _gizmoLocalSpace = false; // false=World, true=Local
    private bool _globalSnap45 = false;
    private bool _wasGizmoUsing = false;
    private bool _sliderDragActive = false;
    private string _fontSearch = string.Empty;

    // Multi-Select Group Drag State (for moving/rotating/scaling split letters like L-E-O-N together!)
    private Vector3 _grpPivotStart;
    private Vector3 _grpPrevEulerDeg;
    private Quaternion _grpStartBasisQ = Quaternion.Identity;
    private readonly List<(int Index, Vector3 Pos, Vector3 EulerDeg, float TextH, float ExtDepth)> _grpDragStarts = [];

    private static readonly string[] ShapeNames =
    [
        "Virtual Cyclorama (3D Cove)",
        "Flat Studio Backdrop",
        "3D Extruded Text (HD Font SDF)",
    ];

    private static readonly string[] CycloramaStyles =
    [
        "Seamless 3D Cove (Recommended)",
        "2-Tone Editorial Gradient",
        "Infinite Solid Backdrop",
        "Chroma Key (Pure Flat Screen)",
    ];

    private static readonly string[] TextMaterialStyles =
    [
        "Editorial Matte (Magazine Cover)",
        "Brushed Metallic (Gold / Chrome)",
        "Glowing 3D Neon Sign",
        "Two-Tone Bevel (Face + 3D Side)",
    ];

    private static readonly string[] DebugViews =
    [
        "Final Composite",
        "Subject Cutout Mask",
        "3D Stage Normals",
        "3D Stage Depth",
    ];

    public StageView(
        StageState stage,
        StudioState studio,
        SharedCameraTracker cam,
        IClientState clientState,
        ITargetManager targetManager,
        IObjectTable objectTable,
        IKeyState keyState,
        StageTextBaker? textBaker = null)
    {
        _stage = stage;
        _studio = studio;
        _cam = cam;
        _clientState = clientState;
        _targetManager = targetManager;
        _objectTable = objectTable;
        _keyState = keyState;
        _textBaker = textBaker;
        _installedFonts = textBaker?.InstalledFonts ?? ["Georgia", "Impact", "Segoe UI", "Times New Roman", "Arial"];
    }

    public StudioIconButtons.ToggleVisualState GetStageVisualState()
    {
        if (!_stage.Enabled) return StudioIconButtons.ToggleVisualState.Off;
        if (_stage.GposeOnly && !_clientState.IsGPosing) return StudioIconButtons.ToggleVisualState.Standby;
        return StudioIconButtons.ToggleVisualState.Active;
    }

    public Vector3 GetSubjectFeetWorld()
    {
        if (_targetManager.GPoseTarget != null)
            return _targetManager.GPoseTarget.Position;
        if (_targetManager.Target != null)
            return _targetManager.Target.Position;
        if (_objectTable.LocalPlayer != null)
            return _objectTable.LocalPlayer.Position;
        if (_cam.TryGetSubjectTransform(_studio.SpawnAnchorMode, _targetManager, _objectTable, out var chest, out _))
            return chest - new Vector3(0f, 1.15f, 0f);
        return _cam.CamLookAt - new Vector3(0f, 1.0f, 0f);
    }

    /// <summary>
    /// Scans all active GPose actors (ObjectTable slots 200..244 — including Ktisis/Brio spawned actors like Actor #202!)
    /// within 10m of the primary subject so Multi-Actor GPose shoots are automatically protected from Cyclorama cutout!
    /// </summary>
    public float GetMultiActorMaxViewDepth(Vector3 primaryFeetWorld)
    {
        if (!_clientState.IsGPosing || !_cam.HasCamera)
            return 0f;

        float maxDepth = 0f;
        int len = _objectTable.Length;
        int end = Math.Min(len, 245);
        for (int idx = 200; idx < end; idx++)
        {
            var obj = _objectTable[idx];
            if (obj == null) continue;
            Vector3 p = obj.Position;
            if (p.LengthSquared() < 1e-4f) continue;
            if (Vector3.DistanceSquared(p, primaryFeetWorld) > 100f) continue; // Within 10m of primary subject

            float zFeet = _cam.WorldToShaderView(p).Z;
            float zHead = _cam.WorldToShaderView(p + new Vector3(0f, 1.85f, 0f)).Z;
            float zActor = MathF.Max(zFeet, zHead);
            if (float.IsFinite(zActor) && zActor > 0.2f && zActor < 40f && zActor > maxDepth)
                maxDepth = zActor;
        }
        return maxDepth;
    }

    public void DrawWorkspace(
        Action drawUnifiedStatusBar,
        Action<Vector2> drawVerticalPreviewTool,
        ShaderConnectionStatus stageStatus,
        Action<Vector2>? drawPopoutTool = null,
        bool globalSnap45 = false)
    {
        _globalSnap45 = globalSnap45;
        DrawStickyHeader(drawUnifiedStatusBar, drawVerticalPreviewTool, drawPopoutTool);

        if (ImGui.BeginChild("##StageTabScrollContent", Vector2.Zero, false))
        {
            if (!_clientState.IsGPosing && _stage.GposeOnly)
            {
                ImGui.TextColored(new Vector4(1.00f, 0.78f, 0.25f, 1f),
                    "Enter /gpose (or uncheck Stage GPose) to render 3D Virtual Stage Props.");
                ImGui.Spacing();
            }

            if (stageStatus == ShaderConnectionStatus.ShaderNotInstalled)
            {
                ImGui.TextColored(new Vector4(1.00f, 0.55f, 0.25f, 1f),
                    "Helesthetic_Stage3D.fx not loaded yet -> Go to Settings -> Guided Shader Setup -> Update Core Shaders.");
                ImGui.Spacing();
            }
            else if (stageStatus == ShaderConnectionStatus.ShaderDisabled)
            {
                ImGui.TextColored(new Vector4(1.00f, 0.78f, 0.25f, 1f),
                    "Click the amber 'Stage' pill above to 1-Click Enable Helesthetic_Stage3D.fx in ReShade.");
                ImGui.Spacing();
            }

            DrawSpawnerAndPropList();
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            var prop = _stage.SelectedProp;
            if (prop != null)
            {
                DrawSelectedPropInspector(prop);
            }
            else
            {
                ImGui.TextDisabled("No 3D Stage Prop spawned yet.");
                ImGui.TextWrapped("Spawn a Virtual Cyclorama above to instantly replace any room or dungeon background with a 3D curved studio backdrop lit by your 20 Studio Lights.");
                ImGui.Spacing();
                ImGui.TextDisabled("Foundation ready for Fase 2 (3D Floor Mist) & v1.5 (3D SDF Shapes & 3D Text).");
            }
        }
        ImGui.EndChild();
    }

    private void DrawStickyHeader(Action drawUnifiedStatusBar, Action<Vector2> drawVerticalPreviewTool, Action<Vector2>? drawPopoutTool)
    {
        Vector2 iconSize = new(40f, 34f);
        float rowStartY = ImGui.GetCursorPosY();
        float centerOffsetY = (iconSize.Y - ImGui.GetFrameHeight()) * 0.5f;

        var stState = GetStageVisualState();
        string stageTip = stState switch
        {
            StudioIconButtons.ToggleVisualState.Active  => "Stage & 3D Engine: ON (LIVE)\nClick to disable all 3D Stage Props (0.00 ms).",
            StudioIconButtons.ToggleVisualState.Standby => "Stage & 3D Engine: STANDBY (GPose Only)\nEnter /gpose to render Virtual Cyclorama & 3D Props.",
            _                                           => "Stage & 3D Engine: OFF\nClick to enable Virtual Cyclorama & 3D Props.",
        };
        if (StudioIconButtons.DrawStageToggleButton("##stage_master_btn", stState, iconSize, stageTip))
        {
            _history.PushUndo(_stage);
            _stage.Enabled = !_stage.Enabled;
        }

        ImGui.SameLine(0, 6);
        ImGui.SetCursorPosY(rowStartY);
        if (StudioIconButtons.DrawPhotoModeToggleButton("##stage_photomode", _studio.PhotoModeHideGizmos, new Vector2(34f, 34f),
            _studio.PhotoModeHideGizmos ? "Photo Mode: ON (All 3D Gizmos Hidden)" : "Photo Mode: OFF (Click to hide 3D gizmos for screenshot)"))
            _studio.PhotoModeHideGizmos = !_studio.PhotoModeHideGizmos;

        float ctrlY = rowStartY + centerOffsetY;
        ImGui.SameLine(0, 10);
        ImGui.SetCursorPosY(ctrlY);
        bool gposeOnly = _stage.GposeOnly;
        if (ImGui.Checkbox("Stage GPose", ref gposeOnly))
            _stage.GposeOnly = gposeOnly;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Restrict Stage 3D Props to GPose only (0% FPS cost in gameplay).");

        ImGui.SameLine(0, 10);
        ImGui.SetCursorPosY(ctrlY);
        ImGui.AlignTextToFramePadding();
        if (stState == StudioIconButtons.ToggleVisualState.Active)
            ImGui.TextColored(new Vector4(0.25f, 0.95f, 0.55f, 1f), _clientState.IsGPosing ? "LIVE (GPose)" : "LIVE");
        else if (stState == StudioIconButtons.ToggleVisualState.Standby)
            ImGui.TextColored(new Vector4(1.00f, 0.78f, 0.25f, 1f), "STANDBY");
        else
            ImGui.TextDisabled("OFF");

        ImGui.SetCursorPosY(rowStartY + iconSize.Y + ImGui.GetStyle().ItemSpacing.Y);

        Vector2 toolSize = new(28f, 24f);
        float row2Y = ImGui.GetCursorPosY();
        float rightEdgeX = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;

        if (StudioIconButtons.DrawToolUndoButton("##stg_undo", _history.CanUndo, toolSize, "Undo last Stage 3D edit"))
            _history.Undo(_stage);
        ImGui.SameLine(0, 4);
        if (StudioIconButtons.DrawToolRedoButton("##stg_redo", _history.CanRedo, toolSize, "Redo last Stage 3D edit"))
            _history.Redo(_stage);

        StudioIconButtons.DrawToolbarDivider(toolSize.Y);
        ImGui.SameLine(0, 6);
        bool hasSel = _stage.SelectedProp != null;
        if (StudioIconButtons.DrawAlignToCameraButton("##stg_align", hasSel, toolSize,
            "Snap Selected Prop to Character Feet & Face Active Camera"))
        {
            if (_stage.SelectedProp != null)
            {
                _history.PushUndo(_stage);
                SnapPropToCharacterAndCamera(_stage.SelectedProp);
            }
        }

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
        if (StudioIconButtons.DrawToolResetButton("##stg_reset", toolSize, "Clear all Stage 3D Props (Undoable)"))
        {
            _history.PushUndo(_stage);
            _stage.ResetDefaults();
        }

        ImGui.SetCursorPosY(row2Y + toolSize.Y + ImGui.GetStyle().ItemSpacing.Y);
        drawUnifiedStatusBar();

        ImGui.TextDisabled($"Stage Props: {_stage.Props.Count}/{StageState.MaxProps}  |  Pipeline: Stage3D -> StudioLight -> DoF -> Color");
        ImGui.Separator();
    }

    private void DrawSpawnerAndPropList()
    {
        bool showGz = _stage.ShowViewportGizmo;
        if (ImGui.Checkbox("3D ImGuizmo##stg", ref showGz)) _stage.ShowViewportGizmo = showGz;
        ImGui.SameLine(0, 10);
        bool showWf = _stage.ShowWireframes;
        if (ImGui.Checkbox("Stage Guide Wireframe", ref showWf)) _stage.ShowWireframes = showWf;

        ImGui.Spacing();

        // Uniform 3D Gizmo toolbar (identical to Lighting & GI)
        Vector2 gzBtn = new(28f, 24f);
        float baseX = ImGui.GetCursorPosX();
        float rightEdge = baseX + ImGui.GetContentRegionAvail().X;
        float iconColX = baseX + 86f;

        float gzRowY = ImGui.GetCursorPosY();
        float gzTextY = gzRowY + MathF.Max(0f, (gzBtn.Y - ImGui.GetTextLineHeight()) * 0.5f);
        ImGui.SetCursorPos(new Vector2(baseX, gzTextY));
        ImGui.TextDisabled("3D Gizmo:");

        ImGui.SameLine();
        ImGui.SetCursorPos(new Vector2(iconColX, gzRowY));
        if (StudioIconButtons.DrawGizmoOpButton("##stg_gz_mov", 0, _gizmoOp == 0, gzBtn,
            "3D Gizmo: Move\nDrag RGB arrows or planes to reposition the selected 3D Stage Prop."))
            _gizmoOp = 0;
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(gzRowY);
        if (StudioIconButtons.DrawGizmoOpButton("##stg_gz_rot", 1, _gizmoOp == 1, gzBtn,
            "3D Gizmo: Rotate\nDrag RGB rings to rotate the Virtual Cyclorama or Backdrop.\nTip: Enable 45° Snap in Settings (or hold Ctrl)."))
            _gizmoOp = 1;
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(gzRowY);
        if (StudioIconButtons.DrawGizmoOpButton("##stg_gz_scl", 2, _gizmoOp == 2, gzBtn,
            "3D Gizmo: Scale\nDrag handles to resize 3D Text Height/Depth or Stage Width & Wall Distance."))
            _gizmoOp = 2;

        ImGui.SameLine(0, 6); ImGui.SetCursorPosY(gzRowY);
        if (StudioIconButtons.DrawGizmoSpaceButton("##stg_gz_space", _gizmoLocalSpace, new Vector2(58f, gzBtn.Y),
            _gizmoLocalSpace
                ? "Gizmo Orientation: LOCAL\nMove & Rotate axes follow the selected letter/prop's own rotation.\nClick to switch to World axes."
                : "Gizmo Orientation: WORLD\nMove & Rotate axes stay aligned to World X/Y/Z.\nClick to switch to Local object axes."))
            _gizmoLocalSpace = !_gizmoLocalSpace;

        int activeTextCount = CountTextProps();
        var curSelList = _stage.GetEffectiveSelectedIndices();
        bool allTextSelected = activeTextCount > 1 && curSelList.Count >= activeTextCount && curSelList.All(idx => _stage.Props[idx].ShapeType == 2);
        ImGui.SameLine(0, 6); ImGui.SetCursorPosY(gzRowY);
        if (StudioIconButtons.DrawSelectAllLightsButton("##stg_gz_alltxt", allTextSelected, activeTextCount > 1, gzBtn,
            allTextSelected
                ? "Group Selected: All 3D Text / Letters\nClick to return to single selection (or Shift+Click any letter in the viewport)."
                : "Select All 3D Text / Letters as Group\nMove, Rotate, or Scale all split letters (e.g. L-E-O-N) together!"))
        {
            if (allTextSelected)
                _stage.SelectSingleProp(Math.Clamp(_stage.SelectedPropIndex, 0, Math.Max(0, _stage.Props.Count - 1)));
            else
                _stage.SelectAllTextProps();
        }

        // Far-right Clear All trash icon
        ImGui.SameLine(0, 8);
        float clearX = MathF.Max(ImGui.GetCursorPosX(), rightEdge - gzBtn.X);
        ImGui.SetCursorPos(new Vector2(clearX, gzRowY));
        if (StudioIconButtons.DrawToolTrashButton("##stg_clear", _stage.Props.Count > 0, gzBtn,
            "Clear All Stage 3D Props\nRemoves all spawned backdrops/props (Undoable)."))
        {
            _history.PushUndo(_stage);
            _stage.ResetDefaults();
        }

        // Spawn Row
        float spRowY = gzRowY + gzBtn.Y + 6f;
        float spTextY = spRowY + MathF.Max(0f, (ImGui.GetFrameHeight() - ImGui.GetTextLineHeight()) * 0.5f);
        ImGui.SetCursorPos(new Vector2(baseX, spTextY));
        ImGui.TextColored(new Vector4(0.35f, 0.88f, 1.00f, 0.95f), $"Stage ({_stage.Props.Count}/{StageState.MaxProps}):");

        bool canSpawn = _stage.Props.Count < StageState.MaxProps;
        bool canSpawnText = canSpawn && activeTextCount < StageTextBaker.TotalSlots;

        ImGui.SameLine();
        ImGui.SetCursorPos(new Vector2(iconColX, spRowY));
        ImGui.BeginDisabled(!canSpawn);
        if (ImGui.Button("+ Cyclorama##stg_sp_cyc"))
            SpawnProp(0);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Spawn +Virtual Cyclorama (Seamless 3D Studio Cove)");
        ImGui.SameLine(0, 5);
        if (ImGui.Button("+ Backdrop##stg_sp_bgd"))
            SpawnProp(1);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Spawn +Flat Studio Backdrop / Chroma Screen");
        ImGui.EndDisabled();

        ImGui.SameLine(0, 5);
        ImGui.BeginDisabled(!canSpawnText);
        if (ImGui.Button("+ 3D Text##stg_sp_txt"))
            SpawnProp(2);
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip($"Spawn +3D Extruded Text ({activeTextCount}/{StageTextBaker.TotalSlots} Dual-Zone 16-bit SDF slots)\nSupports 4 wide phrases + 12 Ultra-HD single letters (Split Into Letters!), 3D cast shadows, Alt+Drag duplicate & viewport click-select!");
        ImGui.EndDisabled();

        ImGui.SetCursorPos(new Vector2(baseX, spRowY + ImGui.GetFrameHeight() + 8f));

        if (_stage.Props.Count > 0)
        {
            if (ImGui.BeginChild("StagePropLister", new Vector2(0, Math.Min(170, _stage.Props.Count * 26 + 12)), true))
            {
                int dupIdx = -1;
                int delIdx = -1;
                Vector2 miniBtn = new(22f, 20f);

                for (int i = 0; i < _stage.Props.Count; i++)
                {
                    var p = _stage.Props[i];
                    bool isSel = _stage.IsPropSelected(i);
                    ImGui.PushID(i);

                    Vector4 swatchCol = p.ShapeType == 2
                        ? new Vector4(p.BaseColor.X, p.BaseColor.Y, p.BaseColor.Z, 1f)
                        : (p.ShapeType == 0
                            ? new Vector4(0.24f, 0.84f, 1.00f, 1f)
                            : new Vector4(0.42f, 0.72f, 0.98f, 1f));
                    ImGui.ColorButton("##col", swatchCol, ImGuiColorEditFlags.NoTooltip | ImGuiColorEditFlags.NoPicker, new Vector2(10, 20));
                    ImGui.SameLine(0, 4);

                    if (StudioIconButtons.DrawMiniPowerButton("##pwr", p.Enabled, p.Enabled && _stage.Enabled, miniBtn,
                        p.Enabled ? "Prop: ON (Click to hide)" : "Prop: OFF (Click to show)"))
                    {
                        _history.PushUndo(_stage);
                        p.Enabled = !p.Enabled;
                    }
                    ImGui.SameLine(0, 6);

                    float availNameW = MathF.Max(110f, ImGui.GetContentRegionAvail().X - (miniBtn.X * 2f + 10f));
                    string tag = p.ShapeType switch { 0 => "[CYC]", 1 => "[BGD]", 2 => "[TXT]", _ => "[3D]" };
                    string displayLabel = p.ShapeType == 2
                        ? $"{i + 1}. {tag} \"{(string.IsNullOrWhiteSpace(p.TextContent) ? p.Name : p.TextContent)}\""
                        : $"{i + 1}. {tag} {p.Name}";
                    if (ImGui.Selectable($"{displayLabel}##sel", isSel, ImGuiSelectableFlags.None, new Vector2(availNameW, 20)))
                    {
                        var ioList = ImGui.GetIO();
                        if ((ioList.KeyAlt || _keyState[VirtualKey.MENU]) && canSpawn)
                            dupIdx = i;
                        else if (ioList.KeyShift || _keyState[VirtualKey.SHIFT])
                            _stage.ToggleMultiSelectProp(i);
                        else
                            _stage.SelectSingleProp(i);
                    }
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip("Click: Select | Shift+Click: Group Multi-Select | Alt+Click: Duplicate\nTip: Click letters directly in the 3D viewport, or Alt+Drag on the 3D Gizmo to duplicate!");

                    bool canDupThis = canSpawn && (p.ShapeType != 2 || activeTextCount < StageTextBaker.TotalSlots);
                    ImGui.SameLine(0, 4);
                    if (StudioIconButtons.DrawMiniDuplicateButton("##dup", canDupThis, miniBtn, "Duplicate Stage Prop"))
                        dupIdx = i;

                    ImGui.SameLine(0, 3);
                    if (StudioIconButtons.DrawMiniDeleteButton("##del", miniBtn, "Delete Stage Prop (Undoable)"))
                        delIdx = i;

                    ImGui.PopID();
                }

                if (dupIdx >= 0 && canSpawn)
                {
                    _history.PushUndo(_stage);
                    var copy = _stage.Props[dupIdx].Clone($"{_stage.Props[dupIdx].Name} Copy");
                    if (copy.ShapeType == 2) copy.WorldPos += new Vector3(0f, -copy.TextHeight * 0.85f, 0f);
                    _stage.Props.Add(copy);
                    _stage.SelectSingleProp(_stage.Props.Count - 1);
                }
                if (delIdx >= 0)
                {
                    _history.PushUndo(_stage);
                    _stage.Props.RemoveAt(delIdx);
                    _stage.SelectSingleProp(Math.Min(_stage.SelectedPropIndex, _stage.Props.Count - 1));
                }
            }
            ImGui.EndChild();
        }
    }

    private void DrawSelectedPropInspector(StageProp prop)
    {
        ImGui.PushItemWidth(MathF.Max(180f, ImGui.GetContentRegionAvail().X * 0.56f));

        string name = prop.Name;
        if (ImGui.InputText("Prop Name", ref name, 48))
            prop.Name = name;

        int shape = Math.Clamp(prop.ShapeType, 0, ShapeNames.Length - 1);
        if (ImGui.Combo("3D Prop Shape", ref shape, ShapeNames, ShapeNames.Length))
        {
            _history.PushUndo(_stage);
            prop.ShapeType = shape;
            if (shape == 2)
                SnapTextBehindCharacter(prop, behind: true);
        }

        if (prop.ShapeType == 2)
        {
            DrawTextPropInspector(prop);
            ImGui.PopItemWidth();
            return;
        }

        // Quick 1-Click Studio Backdrop Presets
        ImGui.Spacing();
        ImGui.TextColored(new Vector4(0.30f, 0.85f, 1.00f, 1f), "Quick Studio Backdrop Presets");
        if (ImGui.SmallButton("High-Key White")) { _history.PushUndo(_stage); StageState.ApplyCycloramaPreset(prop, 0); }
        ImGui.SameLine();
        if (ImGui.SmallButton("Editorial Grey")) { _history.PushUndo(_stage); StageState.ApplyCycloramaPreset(prop, 1); }
        ImGui.SameLine();
        if (ImGui.SmallButton("Darkroom")) { _history.PushUndo(_stage); StageState.ApplyCycloramaPreset(prop, 2); }
        ImGui.SameLine();
        if (ImGui.SmallButton("Warm Paper")) { _history.PushUndo(_stage); StageState.ApplyCycloramaPreset(prop, 3); }

        if (ImGui.SmallButton("Pastel Gradient")) { _history.PushUndo(_stage); StageState.ApplyCycloramaPreset(prop, 4); }
        ImGui.SameLine();
        if (ImGui.SmallButton("Chroma Green")) { _history.PushUndo(_stage); StageState.ApplyCycloramaPreset(prop, 5); }
        ImGui.SameLine();
        if (ImGui.SmallButton("Chroma Blue")) { _history.PushUndo(_stage); StageState.ApplyCycloramaPreset(prop, 6); }

        // 3D Transform Controls (Snap to Feet + Position/Rotation)
        ImGui.Spacing();
        if (ImGui.CollapsingHeader("3D Transform & Placement", ImGuiTreeNodeFlags.DefaultOpen))
        {
            if (ImGui.Button("Snap to Character Feet & Camera"))
            {
                _history.PushUndo(_stage);
                SnapPropToCharacterAndCamera(prop);
            }

            Vector3 pos = prop.WorldPos;
            if (DragFloat3WithUndo("Position (X/Y/Z)", ref pos, 0.02f))
                prop.WorldPos = pos;

            bool effSnap = _globalSnap45 || ImGui.GetIO().KeyCtrl || _keyState[VirtualKey.CONTROL];
            Vector3 rot = prop.EulerDeg;
            if (DragFloat3WithUndo("Rotation (P/Y/R)", ref rot, effSnap ? 15f : 0.5f))
            {
                if (effSnap)
                {
                    rot = new Vector3(
                        MathF.Round(rot.X / 45f) * 45f,
                        MathF.Round(rot.Y / 45f) * 45f,
                        MathF.Round(rot.Z / 45f) * 45f);
                }
                prop.EulerDeg = rot;
            }
        }

        // Cyclorama Geometry & Hair-Safe Cutout
        if (ImGui.CollapsingHeader("Cyclorama Geometry & Cutout", ImGuiTreeNodeFlags.DefaultOpen))
        {
            int style = Math.Clamp(prop.StyleMode, 0, CycloramaStyles.Length - 1);
            if (ImGui.Combo("Backdrop Style", ref style, CycloramaStyles, CycloramaStyles.Length))
            {
                _history.PushUndo(_stage);
                prop.StyleMode = style;
            }

            bool autoCut = prop.UseAutoCutoff;
            if (ImGui.Checkbox("Auto-Lock Cutout Behind Subject", ref autoCut))
            {
                _history.PushUndo(_stage);
                prop.UseAutoCutoff = autoCut;
            }

            if (prop.UseAutoCutoff)
            {
                bool incActors = prop.IncludeAllGposeActors;
                if (ImGui.Checkbox("Protect All GPose Actors (Ktisis / Brio Multi-Actor)", ref incActors))
                {
                    _history.PushUndo(_stage);
                    prop.IncludeAllGposeActors = incActors;
                }
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Automatically keeps all GPose actors within 10m (e.g. Actor #202 spawned in Ktisis/Brio) in front of the Cyclorama!");

                float off = prop.AutoCutoffOffset;
                if (SliderFloatWithUndo("Cutout Offset Behind Subject", ref off, 0.05f, 6.0f, "%.2f m"))
                    prop.AutoCutoffOffset = off;
            }
            else
            {
                float man = prop.ManualCutoffDist;
                if (SliderFloatWithUndo("Manual Depth Cutoff", ref man, 0.30f, 30.0f, "%.2f m"))
                    prop.ManualCutoffDist = man;
            }

            float feather = prop.EdgeFeather;
            if (SliderFloatWithUndo("Edge Feather (Hair-Safe)", ref feather, 0.005f, 0.50f, "%.3f m"))
                prop.EdgeFeather = feather;

            bool repFloor = prop.ReplaceFloor;
            if (ImGui.Checkbox("Replace Real Floor Around Feet", ref repFloor))
            {
                _history.PushUndo(_stage);
                prop.ReplaceFloor = repFloor;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Seamlessly replaces dungeon/housing floor tiles right beneath your character with the virtual studio floor.");

            float floorY = prop.FloorOffsetY;
            if (SliderFloatWithUndo("Floor Height Offset (Y)", ref floorY, -0.50f, 0.50f, "%+.3f m"))
                prop.FloorOffsetY = floorY;

            float wallD = prop.WallDist;
            if (SliderFloatWithUndo("Backdrop Wall Distance", ref wallD, 0.60f, 12.0f, "%.2f m"))
                prop.WallDist = wallD;

            if (prop.ShapeType == 0)
            {
                float coveR = prop.CoveRadius;
                if (SliderFloatWithUndo("Cove Curve Radius", ref coveR, 0.15f, 5.0f, "%.2f m"))
                    prop.CoveRadius = coveR;
            }

            float width = prop.Width;
            if (SliderFloatWithUndo("Stage Width (Vignette)", ref width, 2.0f, 20.0f, "%.1f m"))
                prop.Width = width;
        }

        // Material, Studio Light Response & Grounding Shadow
        if (ImGui.CollapsingHeader("Surface Material & Studio Lighting", ImGuiTreeNodeFlags.DefaultOpen))
        {
            Vector3 cA = prop.BaseColor;
            if (ImGui.ColorEdit3("Primary Color", ref cA))
                prop.BaseColor = cA;

            if (prop.StyleMode != 3 && prop.StyleMode != 2)
            {
                Vector3 cB = prop.AccentColor;
                if (ImGui.ColorEdit3("Floor / Gradient Color", ref cB))
                    prop.AccentColor = cB;
            }

            if (prop.StyleMode != 3)
            {
                bool recvLight = prop.ReceiveLighting;
                if (ImGui.Checkbox("Receive 20 Studio Lights", ref recvLight))
                {
                    _history.PushUndo(_stage);
                    prop.ReceiveLighting = recvLight;
                }

                if (prop.ReceiveLighting)
                {
                    float resp = prop.LightResponse;
                    if (SliderFloatWithUndo("Studio Light Response", ref resp, 0.0f, 1.5f, "%.2f"))
                        prop.LightResponse = resp;

                    float rough = prop.Roughness;
                    if (SliderFloatWithUndo("Surface Roughness (Matte <-> Satin)", ref rough, 0.15f, 1.0f, "%.2f"))
                        prop.Roughness = rough;

                    float amb = prop.AmbientLift;
                    if (SliderFloatWithUndo("Backdrop Base Brightness", ref amb, 0.0f, 1.5f, "%.2f"))
                        prop.AmbientLift = amb;
                }

                bool gnd = prop.CastGroundShadow;
                if (ImGui.Checkbox("Virtual Ground Contact Shadow", ref gnd))
                {
                    _history.PushUndo(_stage);
                    prop.CastGroundShadow = gnd;
                }

                if (prop.CastGroundShadow)
                {
                    float gs = prop.GroundShadow;
                    if (SliderFloatWithUndo("Ground Shadow Opacity", ref gs, 0.0f, 1.0f, "%.2f"))
                        prop.GroundShadow = gs;

                    float gsr = prop.GroundShadowRadius;
                    if (SliderFloatWithUndo("Ground Shadow Spread", ref gsr, 0.25f, 3.0f, "%.2f m"))
                        prop.GroundShadowRadius = gsr;
                }
            }
        }

        if (ImGui.CollapsingHeader("Stage Diagnostics"))
        {
            int dbg = Math.Clamp(_stage.DebugView, 0, DebugViews.Length - 1);
            if (ImGui.Combo("Debug View", ref dbg, DebugViews, DebugViews.Length))
                _stage.DebugView = dbg;
            ImGui.TextDisabled("Tip: Place Helesthetic_Stage3D.fx right BEFORE Helesthetic_StudioLight.fx so 3D Neon & Light Wireframes stay 100% visible over your backdrop.");
        }

        ImGui.PopItemWidth();
    }

    private void DrawTextPropInspector(StageProp prop)
    {
        // Typography Input + Live 32-char counter
        ImGui.Spacing();
        ImGui.TextColored(new Vector4(0.30f, 0.85f, 1.00f, 1f), "Typography & Windows Font");

        string txt = prop.TextContent ?? string.Empty;
        if (ImGui.InputText("3D Text##txt_content", ref txt, StageTextBaker.MaxTextLength))
        {
            if (txt.Length > StageTextBaker.MaxTextLength)
                txt = txt[..StageTextBaker.MaxTextLength];
            prop.TextContent = txt;
        }
        ImGui.SameLine(0, 6);
        int len = (prop.TextContent ?? string.Empty).Length;
        Vector4 cntCol = len <= 16
            ? new Vector4(0.28f, 0.92f, 0.58f, 1f)
            : new Vector4(1.00f, 0.78f, 0.30f, 1f);
        ImGui.TextColored(cntCol, $"{len}/{StageTextBaker.MaxTextLength}");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Dual-Zone 16-bit Smooth SDF: Up to 4 wide phrases + 12 Ultra-HD single letters.\nClick 'Split Into Letters' below to Move, Rotate, Scale or recolor each letter independently!");

        // Per-Character 3D Split Button (e.g. "LEON" -> "L", "E", "O", "N" with exact kerning!)
        int nonSpaceChars = 0;
        string rawTxt = prop.TextContent ?? string.Empty;
        for (int c = 0; c < rawTxt.Length; c++)
            if (!char.IsWhiteSpace(rawTxt[c])) nonSpaceChars++;

        if (nonSpaceChars >= 2)
        {
            int slotsNeeded = nonSpaceChars - 1; // Replaces current prop with N individual letters
            int freeProps = StageState.MaxProps - _stage.Props.Count;
            int freeTextSlots = StageTextBaker.TotalSlots - CountTextProps();
            bool canSplit = nonSpaceChars <= StageTextBaker.LetterSlotCount && slotsNeeded <= freeProps && slotsNeeded <= freeTextSlots;

            ImGui.BeginDisabled(!canSplit);
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.12f, 0.42f, 0.56f, 0.90f));
            if (ImGui.Button($"Split \"{rawTxt}\" Into {nonSpaceChars} Individual 3D Letters (Per-Char)##txt_split"))
                SplitTextPropIntoLetters(_stage.SelectedPropIndex);
            ImGui.PopStyleColor();
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            {
                ImGui.SetTooltip(canSplit
                    ? $"Breaks \"{rawTxt}\" into {nonSpaceChars} Ultra-HD 512x512 individual 3D letter props at exact kerning!\nEach letter can be Moved, Rotated, Scaled, or Colored separately (Shift+Click to move all together)."
                    : $"Need {nonSpaceChars} letter slots (max {StageTextBaker.LetterSlotCount} individual letters, {StageState.MaxProps} total Stage props).");
            }
        }

        // Searchable Installed Windows Font Combo
        if (ImGui.BeginCombo("Font Family##txt_font", prop.FontFamily, ImGuiComboFlags.HeightLarge))
        {
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##txt_font_search", "Search installed Windows fonts...", ref _fontSearch, 48);
            ImGui.Separator();

            for (int i = 0; i < _installedFonts.Count; i++)
            {
                string f = _installedFonts[i];
                if (!string.IsNullOrWhiteSpace(_fontSearch) &&
                    !f.Contains(_fontSearch, StringComparison.OrdinalIgnoreCase))
                    continue;

                bool selected = string.Equals(f, prop.FontFamily, StringComparison.OrdinalIgnoreCase);
                if (ImGui.Selectable(f, selected))
                {
                    _history.PushUndo(_stage);
                    prop.FontFamily = f;
                }
                if (selected)
                    ImGui.SetItemDefaultFocus();
            }
            ImGui.EndCombo();
        }

        bool bold = prop.FontBold;
        if (ImGui.Checkbox("Bold##txt", ref bold))
        {
            _history.PushUndo(_stage);
            prop.FontBold = bold;
        }
        ImGui.SameLine(0, 12);
        bool italic = prop.FontItalic;
        if (ImGui.Checkbox("Italic##txt", ref italic))
        {
            _history.PushUndo(_stage);
            prop.FontItalic = italic;
        }

        float spacing = prop.LetterSpacing;
        if (SliderFloatWithUndo("Letter Spacing (Tracking)", ref spacing, -10f, 40f, "%+.0f px"))
            prop.LetterSpacing = spacing;

        // Quick 1-Click 3D Typography Presets
        ImGui.Spacing();
        ImGui.TextColored(new Vector4(0.30f, 0.85f, 1.00f, 1f), "Quick 3D Text Presets");
        if (ImGui.SmallButton("Magazine White")) { _history.PushUndo(_stage); StageState.ApplyTextPreset(prop, 0); }
        ImGui.SameLine();
        if (ImGui.SmallButton("Brushed Gold")) { _history.PushUndo(_stage); StageState.ApplyTextPreset(prop, 1); }
        ImGui.SameLine();
        if (ImGui.SmallButton("Cyber Neon")) { _history.PushUndo(_stage); StageState.ApplyTextPreset(prop, 2); }
        if (ImGui.SmallButton("Liquid Chrome")) { _history.PushUndo(_stage); StageState.ApplyTextPreset(prop, 3); }
        ImGui.SameLine();
        if (ImGui.SmallButton("Two-Tone Editorial")) { _history.PushUndo(_stage); StageState.ApplyTextPreset(prop, 4); }

        // 3D Transform & Placement
        ImGui.Spacing();
        if (ImGui.CollapsingHeader("3D Transform & Placement##txt", ImGuiTreeNodeFlags.DefaultOpen))
        {
            if (ImGui.Button("Snap Behind Character (Cover)##txt_beh"))
            {
                _history.PushUndo(_stage);
                SnapTextBehindCharacter(prop, behind: true);
            }
            ImGui.SameLine(0, 6);
            if (ImGui.Button("Snap In Front##txt_frt"))
            {
                _history.PushUndo(_stage);
                SnapTextBehindCharacter(prop, behind: false);
            }

            Vector3 pos = prop.WorldPos;
            if (DragFloat3WithUndo("Position (X/Y/Z)##txt", ref pos, 0.015f))
                prop.WorldPos = pos;

            bool effSnap = _globalSnap45 || ImGui.GetIO().KeyCtrl || _keyState[VirtualKey.CONTROL];
            Vector3 rot = prop.EulerDeg;
            if (DragFloat3WithUndo("Rotation (P/Y/R)##txt", ref rot, effSnap ? 15f : 0.5f))
            {
                if (effSnap)
                {
                    rot = new Vector3(
                        MathF.Round(rot.X / 45f) * 45f,
                        MathF.Round(rot.Y / 45f) * 45f,
                        MathF.Round(rot.Z / 45f) * 45f);
                }
                prop.EulerDeg = rot;
            }
        }

        // 3D Extrusion, Bevel, Arc Wrap & Depth Occlusion
        if (ImGui.CollapsingHeader("3D Extrusion, Curve & Depth##txt", ImGuiTreeNodeFlags.DefaultOpen))
        {
            float th = prop.TextHeight;
            if (SliderFloatWithUndo("Text Height (3D Scale)", ref th, 0.15f, 6.00f, "%.2f m"))
                prop.TextHeight = th;

            float ext = prop.ExtrudeDepth;
            if (SliderFloatWithUndo("3D Extrusion Depth", ref ext, 0.005f, 0.60f, "%.3f m"))
                prop.ExtrudeDepth = ext;

            float bev = prop.BevelRadius;
            if (SliderFloatWithUndo("Bevel Roundness", ref bev, 0.000f, 0.050f, "%.3f"))
                prop.BevelRadius = bev;

            float crv = prop.CurveAngleDeg;
            if (SliderFloatWithUndo("Arc Wrap Curve (Bend)", ref crv, -160f, 160f, "%+.0f deg"))
                prop.CurveAngleDeg = crv;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Positive (+deg): curves concavely around your character!\nNegative (-deg): curves outward like a 3D billboard.\n0 deg: flat extruded typography.");

            bool occ = prop.DepthOcclude;
            if (ImGui.Checkbox("Depth Occlusion (Tuck Behind Character)", ref occ))
            {
                _history.PushUndo(_stage);
                prop.DepthOcclude = occ;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("When enabled, your character naturally overlaps 3D text placed behind them (magazine cover effect!).");

            if (prop.DepthOcclude)
            {
                float fth = prop.EdgeFeather;
                if (SliderFloatWithUndo("Hair-Safe Edge Feather##txt", ref fth, 0.005f, 0.25f, "%.3f m"))
                    prop.EdgeFeather = fth;
            }
        }

        // Material & 20-Light PBR Shading
        if (ImGui.CollapsingHeader("Material, Glow & Studio Lighting##txt", ImGuiTreeNodeFlags.DefaultOpen))
        {
            int st = Math.Clamp(prop.StyleMode, 0, TextMaterialStyles.Length - 1);
            if (ImGui.Combo("Material Style##txt", ref st, TextMaterialStyles, TextMaterialStyles.Length))
            {
                _history.PushUndo(_stage);
                prop.StyleMode = st;
            }

            Vector3 cA = prop.BaseColor;
            if (ImGui.ColorEdit3("Front Face Color##txt", ref cA))
                prop.BaseColor = cA;

            Vector3 cB = prop.AccentColor;
            if (ImGui.ColorEdit3("3D Side / Bevel Color##txt", ref cB))
                prop.AccentColor = cB;

            float glow = prop.EmissiveGlow;
            if (SliderFloatWithUndo("Neon Glow / Emissive", ref glow, 0.0f, 3.0f, "%.2f"))
                prop.EmissiveGlow = glow;

            float rough = prop.Roughness;
            if (SliderFloatWithUndo("Surface Roughness##txt", ref rough, 0.06f, 1.0f, "%.2f"))
                prop.Roughness = rough;

            bool rx = prop.ReceiveLighting;
            if (ImGui.Checkbox("React to 20 Studio Lights##txt", ref rx))
            {
                _history.PushUndo(_stage);
                prop.ReceiveLighting = rx;
            }
            if (prop.ReceiveLighting)
            {
                float resp = prop.LightResponse;
                if (SliderFloatWithUndo("Studio Light Intensity##txt", ref resp, 0.0f, 2.0f, "%.2f"))
                    prop.LightResponse = resp;
            }

            float amb = prop.AmbientLift;
            if (SliderFloatWithUndo("Ambient Lift##txt", ref amb, 0.0f, 1.5f, "%.2f"))
                prop.AmbientLift = amb;
        }
    }

    public void DrawViewportGizmo(bool globalSnap45 = false, float uiGizmoScale = 1.0f)
    {
        _globalSnap45 = globalSnap45;
        if (!_stage.Enabled || !_stage.ShowViewportGizmo || _studio.PhotoModeHideGizmos || !_cam.HasCamera)
            return;
        if (_stage.GposeOnly && !_clientState.IsGPosing)
            return;
        if (_stage.Props.Count == 0)
            return;

        var io = ImGui.GetIO();
        var vp = ImGui.GetMainViewport();
        if (vp.Size.X < 64f || vp.Size.Y < 64f)
            return;

        Matrix4x4 view = Matrix4x4.CreateLookAt(_cam.CamPos, _cam.CamPos + _cam.CamForward, _cam.CamUp);
        Matrix4x4 proj = Matrix4x4.CreatePerspectiveFieldOfView(_cam.FovRad, _cam.Aspect, 0.1f, 500f);

        ImGuizmo.BeginFrame();
        ImGuizmo.SetOrthographic(false);
        ImGuizmo.AllowAxisFlip(false);
        ImGuizmo.SetGizmoSizeClipSpace(0.14f * Math.Clamp(uiGizmoScale, 0.50f, 1.75f));
        ImGuizmo.SetDrawlist(ImGui.GetBackgroundDrawList());
        ImGuizmo.SetRect(vp.Pos.X, vp.Pos.Y, vp.Size.X, vp.Size.Y);

        // Compute current gizmo screen center so click pickers never overlap active gizmo handle
        var preSel = _stage.GetEffectiveSelectedIndices();
        preSel.RemoveAll(idx => idx < 0 || idx >= _stage.Props.Count || !_stage.Props[idx].Enabled);
        Vector2 activeGizmoScr = new(-9999f, -9999f);
        if (preSel.Count > 0)
        {
            Vector3 gPivot = Vector3.Zero;
            for (int k = 0; k < preSel.Count; k++) gPivot += _stage.Props[preSel[k]].WorldPos;
            gPivot /= preSel.Count;
            if (TryProjectWorldToScreen(gPivot, vp.Pos, vp.Size, out var gsp))
                activeGizmoScr = gsp;
        }

        // 1. Direct Viewport Click-to-Select (Transparent ImGui click target windows — never stolen by FFXIV/Ktisis!)
        DrawViewportPropPickers(vp.Pos, vp.Size, activeGizmoScr, io);

        // Support Delete key for quick removal of selected prop(s)
        if (!io.WantTextInput && !ImGui.IsAnyItemActive() && ImGui.IsKeyPressed(ImGuiKey.Delete))
        {
            var toDel = _stage.GetEffectiveSelectedIndices();
            if (toDel.Count > 0)
            {
                _history.PushUndo(_stage);
                for (int k = toDel.Count - 1; k >= 0; k--)
                    _stage.Props.RemoveAt(toDel[k]);
                _stage.SelectSingleProp(Math.Min(_stage.SelectedPropIndex, _stage.Props.Count - 1));
                return;
            }
        }

        var selIndices = _stage.GetEffectiveSelectedIndices();
        selIndices.RemoveAll(idx => idx < 0 || idx >= _stage.Props.Count || !_stage.Props[idx].Enabled);
        if (selIndices.Count == 0)
            return;

        bool isGroup = selIndices.Count > 1;
        var primary = _stage.Props[selIndices[0]];

        const float d2r = MathF.PI / 180f;
        Quaternion primaryQ = Quaternion.CreateFromYawPitchRoll(primary.EulerDeg.Y * d2r, primary.EulerDeg.X * d2r, primary.EulerDeg.Z * d2r);
        Matrix4x4 model;
        if (isGroup)
        {
            Vector3 centroid = Vector3.Zero;
            for (int k = 0; k < selIndices.Count; k++)
                centroid += _stage.Props[selIndices[k]].WorldPos;
            centroid /= selIndices.Count;

            Quaternion basisQ = _gizmoLocalSpace
                ? (_wasGizmoUsing ? _grpStartBasisQ : primaryQ)
                : Quaternion.Identity;

            if (_wasGizmoUsing && _grpDragStarts.Count > 0)
            {
                var qDelta = Quaternion.CreateFromYawPitchRoll(_grpPrevEulerDeg.Y * d2r, _grpPrevEulerDeg.X * d2r, _grpPrevEulerDeg.Z * d2r);
                model = Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(qDelta * basisQ)) * Matrix4x4.CreateTranslation(centroid);
            }
            else
            {
                model = Matrix4x4.CreateFromQuaternion(basisQ) * Matrix4x4.CreateTranslation(centroid);
            }
        }
        else
        {
            Vector3 gizmoScale = primary.ShapeType == 2
                ? new Vector3(primary.TextHeight / 0.68f, primary.TextHeight / 0.68f, primary.ExtrudeDepth / 0.08f)
                : new Vector3(primary.Width / 8.0f, primary.CoveRadius / 1.65f, primary.WallDist / 2.65f);
            model = Matrix4x4.CreateScale(gizmoScale)
                  * Matrix4x4.CreateFromQuaternion(primaryQ)
                  * Matrix4x4.CreateTranslation(primary.WorldPos);
        }

        var op = _gizmoOp switch
        {
            1 => ImGuizmoOperation.Rotate,
            2 => ImGuizmoOperation.Scale,
            _ => ImGuizmoOperation.Translate,
        };
        var gzMode = _gizmoLocalSpace ? ImGuizmoMode.Local : ImGuizmoMode.World;

        // Isolate Stage 3D ImGuizmo ID (7900+) from Ktisis/Brio (ID 0/-1) and LightingView (4200+)!
        int gzId = 7900 + selIndices[0] * 16 + (isGroup ? 8 : 0) + _gizmoOp;
        ImGuizmo.SetID(gzId);
        bool manipulated = ImGuizmo.Manipulate(ref view.M11, ref proj.M11, op, gzMode, ref model.M11);
        bool isUsing = ImGuizmo.IsUsing();
        ImGuizmo.SetID(-1);

        // Start of Gizmo Drag: Push Undo + Optional Alt+Drag Instant Duplication!
        if (isUsing && !_wasGizmoUsing)
        {
            _history.PushUndo(_stage);

            bool altHeld = io.KeyAlt || _keyState[VirtualKey.MENU];
            if (altHeld)
            {
                int textNeeded = selIndices.Count(idx => _stage.Props[idx].ShapeType == 2);
                bool hasSpace = (_stage.Props.Count + selIndices.Count <= StageState.MaxProps)
                             && (CountTextProps() + textNeeded <= StageTextBaker.TotalSlots);
                if (hasSpace)
                {
                    var newIndices = new List<int>(selIndices.Count);
                    foreach (int idx in selIndices)
                    {
                        var orig = _stage.Props[idx];
                        var copy = orig.Clone($"{orig.Name} Copy");
                        _stage.Props.Add(copy);
                        newIndices.Add(_stage.Props.Count - 1);
                    }
                    _stage.SelectPropGroup(newIndices);
                    selIndices = newIndices;
                    isGroup = selIndices.Count > 1;
                    primary = _stage.Props[selIndices[0]];
                }
            }

            // Capture group drag starts
            _grpDragStarts.Clear();
            Vector3 cStart = Vector3.Zero;
            for (int k = 0; k < selIndices.Count; k++)
            {
                var sp = _stage.Props[selIndices[k]];
                cStart += sp.WorldPos;
                _grpDragStarts.Add((selIndices[k], sp.WorldPos, sp.EulerDeg, sp.TextHeight, sp.ExtrudeDepth));
            }
            _grpPivotStart = cStart / Math.Max(1, selIndices.Count);
            _grpPrevEulerDeg = Vector3.Zero;
            _grpStartBasisQ = _gizmoLocalSpace
                ? Quaternion.CreateFromYawPitchRoll(primary.EulerDeg.Y * d2r, primary.EulerDeg.X * d2r, primary.EulerDeg.Z * d2r)
                : Quaternion.Identity;
        }
        _wasGizmoUsing = isUsing;

        if (manipulated && Matrix4x4.Decompose(model, out var sc, out var rotQ, out var trans))
        {
            if (isGroup && _grpDragStarts.Count > 0)
            {
                if (_gizmoOp == 0)
                {
                    Vector3 delta = trans - _grpPivotStart;
                    foreach (var s in _grpDragStarts)
                        if (s.Index < _stage.Props.Count)
                            _stage.Props[s.Index].WorldPos = s.Pos + delta;
                }
                else if (_gizmoOp == 1)
                {
                    Quaternion relQ = Quaternion.Normalize(rotQ * Quaternion.Inverse(_grpStartBasisQ));
                    Vector3 euler = TransformWidget.QuatToEulerDeg(relQ);
                    bool doSnap = _globalSnap45 || io.KeyCtrl || _keyState[VirtualKey.CONTROL];
                    if (doSnap)
                        euler = TransformWidget.SnapChangedAxes45(euler, _grpPrevEulerDeg);
                    _grpPrevEulerDeg = euler;

                    var qDelta = Quaternion.CreateFromYawPitchRoll(euler.Y * d2r, euler.X * d2r, euler.Z * d2r);
                    foreach (var s in _grpDragStarts)
                    {
                        if (s.Index >= _stage.Props.Count) continue;
                        var sp = _stage.Props[s.Index];
                        sp.WorldPos = _grpPivotStart + Vector3.Transform(s.Pos - _grpPivotStart, qDelta);
                        var qOrig = Quaternion.CreateFromYawPitchRoll(s.EulerDeg.Y * d2r, s.EulerDeg.X * d2r, s.EulerDeg.Z * d2r);
                        sp.EulerDeg = TransformWidget.QuatToEulerDeg(Quaternion.Normalize(qDelta * qOrig));
                    }
                }
                else if (_gizmoOp == 2)
                {
                    float sUni = MathF.Max(0.15f, (MathF.Abs(sc.X) + MathF.Abs(sc.Y)) * 0.5f);
                    float sZ = MathF.Max(0.15f, MathF.Abs(sc.Z));
                    foreach (var s in _grpDragStarts)
                    {
                        if (s.Index >= _stage.Props.Count) continue;
                        var sp = _stage.Props[s.Index];
                        sp.WorldPos = _grpPivotStart + (s.Pos - _grpPivotStart) * sUni;
                        if (sp.ShapeType == 2)
                        {
                            sp.TextHeight = Math.Clamp(s.TextH * sUni, 0.15f, 6.00f);
                            sp.ExtrudeDepth = Math.Clamp(s.ExtDepth * sZ, 0.005f, 0.80f);
                        }
                    }
                }
            }
            else
            {
                if (_gizmoOp == 0)
                {
                    primary.WorldPos = trans;
                }
                else if (_gizmoOp == 1)
                {
                    Vector3 euler = TransformWidget.QuatToEulerDeg(rotQ);
                    bool doSnap = _globalSnap45 || io.KeyCtrl || _keyState[VirtualKey.CONTROL];
                    if (doSnap)
                        euler = TransformWidget.SnapChangedAxes45(euler, primary.EulerDeg);
                    primary.EulerDeg = euler;
                }
                else if (_gizmoOp == 2)
                {
                    if (primary.ShapeType == 2)
                    {
                        float sXY = MathF.Max(MathF.Abs(sc.X), MathF.Abs(sc.Y));
                        primary.TextHeight = Math.Clamp(sXY * 0.68f, 0.15f, 6.00f);
                        primary.ExtrudeDepth = Math.Clamp(MathF.Abs(sc.Z) * 0.08f, 0.005f, 0.80f);
                    }
                    else
                    {
                        primary.Width = Math.Clamp(MathF.Abs(sc.X) * 8.0f, 2.0f, 20.0f);
                        primary.CoveRadius = Math.Clamp(MathF.Abs(sc.Y) * 1.65f, 0.15f, 5.0f);
                        primary.WallDist = Math.Clamp(MathF.Abs(sc.Z) * 2.65f, 0.60f, 12.0f);
                    }
                }
            }
        }
    }

    private void DrawViewportPropPickers(Vector2 vpPos, Vector2 vpSize, Vector2 activeGizmoScr, ImGuiIOPtr io)
    {
        var dl = ImGui.GetBackgroundDrawList();
        bool canSpawnPickers = !_wasGizmoUsing && !ImGuizmo.IsUsing() && !ImGuizmo.IsOver();
        var pickFlags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove
                      | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoSavedSettings
                      | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoFocusOnAppearing
                      | ImGuiWindowFlags.NoBringToFrontOnFocus;

        for (int i = 0; i < _stage.Props.Count; i++)
        {
            var p = _stage.Props[i];
            if (!p.Enabled) continue;

            if (!TryProjectWorldToScreen(p.WorldPos, vpPos, vpSize, out Vector2 sp))
                continue;

            bool isSel = _stage.IsPropSelected(i);
            bool isPrimary = (_stage.SelectedPropIndex == i);
            bool isHov = false;

            // Real transparent 28x28 click target window (identical to LightingView — never stolen by FFXIV/Ktisis!)
            bool overlapGizmo = isSel && Vector2.Distance(sp, activeGizmoScr) < 22f;
            if (canSpawnPickers && !overlapGizmo)
            {
                ImGui.SetNextWindowPos(sp - new Vector2(14f, 14f), ImGuiCond.Always);
                ImGui.SetNextWindowSize(new Vector2(28f, 28f), ImGuiCond.Always);
                ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
                ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
                if (ImGui.Begin($"##hs_stg_pick_{i}", pickFlags))
                {
                    if (ImGui.InvisibleButton($"##btn_stg_{i}", new Vector2(28f, 28f)))
                    {
                        bool altHeld = io.KeyAlt || _keyState[VirtualKey.MENU];
                        bool shiftHeld = io.KeyShift || _keyState[VirtualKey.SHIFT];
                        if (altHeld && _stage.Props.Count < StageState.MaxProps && (p.ShapeType != 2 || CountTextProps() < StageTextBaker.TotalSlots))
                        {
                            _history.PushUndo(_stage);
                            var copy = p.Clone($"{p.Name} Copy");
                            if (copy.ShapeType == 2) copy.WorldPos += new Vector3(0f, -copy.TextHeight * 0.85f, 0f);
                            _stage.Props.Add(copy);
                            _stage.SelectSingleProp(_stage.Props.Count - 1);
                        }
                        else if (shiftHeld)
                        {
                            _stage.ToggleMultiSelectProp(i);
                        }
                        else
                        {
                            _stage.SelectSingleProp(i);
                        }
                    }
                    isHov = ImGui.IsItemHovered();
                    if (isHov)
                    {
                        string title = p.ShapeType == 2 ? $"3D Text: \"{p.TextContent}\"" : p.Name;
                        ImGui.SetTooltip($"{i + 1}: {title}\nClick: Select | Shift+Click: Group Multi-Select | Alt+Click: Duplicate | Del: Delete\nTip: Hold Alt + Drag on the 3D Gizmo to duplicate in-place!");
                    }
                }
                ImGui.End();
                ImGui.PopStyleVar(2);
            }

            // Crisp cyan studio badge on every 3D Text / Letter & Stage prop (always visible on split letters!)
            Vector4 pCol = p.ShapeType == 2
                ? new Vector4(0.32f, 0.90f, 1.00f, 1f)
                : new Vector4(0.45f, 0.78f, 0.98f, 1f);
            float rad = isPrimary ? 12.0f : (isSel ? 11.0f : (isHov ? 11.5f : 9.5f));
            if (isSel || isHov)
                dl.AddCircleFilled(sp, rad + 4.5f, ImGui.ColorConvertFloat4ToU32(new Vector4(pCol.X, pCol.Y, pCol.Z, 0.26f)), 20);

            dl.AddCircleFilled(sp, rad, ImGui.ColorConvertFloat4ToU32(new Vector4(0.06f, 0.09f, 0.13f, isSel ? 0.92f : 0.78f)), 20);
            dl.AddCircle(sp, rad, ImGui.ColorConvertFloat4ToU32(isHov ? new Vector4(1f, 1f, 1f, 1f) : pCol), 20, isSel ? 2.1f : 1.4f);

            string badgeTxt = p.ShapeType == 2
                ? (string.IsNullOrWhiteSpace(p.TextContent) ? "T" : p.TextContent.Trim())
                : (p.ShapeType == 0 ? "C" : "B");
            if (badgeTxt.Length > 2) badgeTxt = badgeTxt[..2];
            Vector2 ts = ImGui.CalcTextSize(badgeTxt);
            dl.AddText(sp - ts * 0.5f, ImGui.ColorConvertFloat4ToU32(isSel || isHov ? new Vector4(1f, 1f, 1f, 1f) : pCol), badgeTxt);
        }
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

    private void SplitTextPropIntoLetters(int propIdx)
    {
        if (propIdx < 0 || propIdx >= _stage.Props.Count || _textBaker == null)
            return;

        var src = _stage.Props[propIdx];
        if (src.ShapeType != 2 || string.IsNullOrWhiteSpace(src.TextContent))
            return;

        var offsets = _textBaker.MeasureSplitLetterOffsets(
            src.TextContent, src.FontFamily, src.FontBold, src.FontItalic, src.LetterSpacing, src.TextHeight);
        if (offsets.Count < 2)
            return;

        int slotsNeeded = offsets.Count - 1;
        if (_stage.Props.Count + slotsNeeded > StageState.MaxProps ||
            CountTextProps() + slotsNeeded > StageTextBaker.TotalSlots)
            return;

        _history.PushUndo(_stage);
        src.GetWorldBasis(out var wR, out _, out _);

        _stage.Props.RemoveAt(propIdx);
        var newIndices = new List<int>(offsets.Count);
        for (int k = 0; k < offsets.Count; k++)
        {
            var (ch, localX) = offsets[k];
            var letterProp = src.Clone($"Letter '{ch}'");
            letterProp.TextContent = ch;
            letterProp.LetterSpacing = 0f;
            letterProp.CurveAngleDeg = 0f; // Individual letters can now be positioned/rotated freely in 3D!
            letterProp.WorldPos = src.WorldPos + wR * localX;
            int insertIdx = propIdx + k;
            _stage.Props.Insert(insertIdx, letterProp);
            newIndices.Add(insertIdx);
        }

        _stage.SelectPropGroup(newIndices);
    }

    private int CountTextProps()
    {
        int n = 0;
        for (int i = 0; i < _stage.Props.Count; i++)
            if (_stage.Props[i].ShapeType == 2) n++;
        return n;
    }

    private void SpawnProp(int shapeType)
    {
        if (_stage.Props.Count >= StageState.MaxProps)
            return;
        if (shapeType == 2 && CountTextProps() >= StageTextBaker.TotalSlots)
            return;

        _history.PushUndo(_stage);
        var p = new StageProp
        {
            Name = shapeType switch
            {
                0 => $"Studio Cyclorama {_stage.Props.Count + 1}",
                1 => $"Flat Backdrop {_stage.Props.Count + 1}",
                _ => $"3D Text {CountTextProps() + 1}",
            },
            ShapeType = shapeType,
        };

        if (shapeType == 2)
        {
            p.TextContent = CountTextProps() == 0 ? "STUDIO" : $"TEXT {CountTextProps() + 1}";
            p.FontFamily = _installedFonts.Count > 0 ? _installedFonts[0] : "Georgia";
            StageState.ApplyTextPreset(p, 0);
            SnapTextBehindCharacter(p, behind: true);
        }
        else
        {
            StageState.ApplyCycloramaPreset(p, 0);
            SnapPropToCharacterAndCamera(p);
        }

        _stage.Props.Add(p);
        _stage.SelectSingleProp(_stage.Props.Count - 1);
        _stage.Enabled = true;
    }

    private void SnapPropToCharacterAndCamera(StageProp prop)
    {
        if (prop.ShapeType == 2)
        {
            SnapTextBehindCharacter(prop, behind: true);
            return;
        }

        Vector3 feet = GetSubjectFeetWorld();
        prop.WorldPos = feet;

        // Orient backdrop wall directly behind the character relative to active camera horizontal look direction
        Vector3 flatFwd = new(_cam.CamForward.X, 0f, _cam.CamForward.Z);
        if (flatFwd.LengthSquared() < 1e-4f)
            flatFwd = Vector3.UnitZ;
        else
            flatFwd = Vector3.Normalize(flatFwd);

        float yawDeg = MathF.Atan2(flatFwd.X, flatFwd.Z) * (180f / MathF.PI);
        prop.EulerDeg = new Vector3(0f, yawDeg, 0f);
    }

    private void SnapTextBehindCharacter(StageProp prop, bool behind)
    {
        Vector3 feet = GetSubjectFeetWorld();
        Vector3 flatFwd = new(_cam.CamForward.X, 0f, _cam.CamForward.Z);
        if (flatFwd.LengthSquared() < 1e-4f)
            flatFwd = Vector3.UnitZ;
        else
            flatFwd = Vector3.Normalize(flatFwd);

        // Place behind character's head/shoulders (magazine cover!) or floating in front of subject
        float zOffset = behind ? 0.65f : -0.65f;
        float yOffset = behind ? 1.55f : 1.15f;
        prop.WorldPos = feet + new Vector3(0f, yOffset, 0f) + flatFwd * zOffset;

        // Face TOWARD active camera (-flatFwd) so local +X == +CamRight (100% left-to-right, non-mirrored!)
        float yawDeg = MathF.Atan2(-flatFwd.X, -flatFwd.Z) * (180f / MathF.PI);
        prop.EulerDeg = new Vector3(0f, yawDeg, 0f);
    }

    private bool SliderFloatWithUndo(string label, ref float v, float min, float max, string fmt)
    {
        bool changed = ImGui.SliderFloat(label, ref v, min, max, fmt);
        TrackDragUndo();
        return changed;
    }

    private bool DragFloat3WithUndo(string label, ref Vector3 v, float speed)
    {
        bool changed = ImGui.DragFloat3(label, ref v, speed, -500f, 500f, "%.2f");
        TrackDragUndo();
        return changed;
    }

    private void TrackDragUndo()
    {
        if (ImGui.IsItemActivated() && !_sliderDragActive)
        {
            _sliderDragActive = true;
            _history.PushUndo(_stage);
        }
        if (ImGui.IsItemDeactivatedAfterEdit() || !ImGui.IsMouseDown(ImGuiMouseButton.Left))
            _sliderDragActive = false;
    }
}
