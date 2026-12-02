using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Command;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using HelestheticStudio.UI;

namespace HelestheticStudio;

public sealed class Plugin : IDalamudPlugin
{
    public string Name => "Helesthetic Studio";

    private const string CmdStudio = "/hstudio";
    private const string CmdAlt    = "/helesthetic";
    private const string CmdLight  = "/hlight";
    private const string CmdColor  = "/hcolor";
    private const string CmdGrade  = "/hgrade";

    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly ICommandManager _commandManager;
    private readonly IFramework _framework;
    private readonly IObjectTable _objectTable;
    private readonly ITargetManager _targetManager;
    private readonly IClientState _clientState;
    private readonly IChatGui _chatGui;

    // Shared 3D Camera & Target Tracker (1x/frame for all 4 channels!)
    private readonly SharedCameraTracker _cam = new();

    // 4-Channel Bridge IPCs
    private readonly BridgeIpc _lightIpc;
    private readonly ColorBridgeIpc _colorIpc;
    private readonly OpticsBridgeIpc _opticsIpc;
    private readonly SsgiBridgeIpc _ssgiIpc;

    // Unified States
    private readonly StudioState _studioState = new();
    private readonly SsgiState _ssgiState = new();
    private readonly ColorState _colorState = new();
    private readonly CameraCatalog _cameraCatalog = new();

    // Modular Workspaces
    private readonly LightingView _lightingView;
    private readonly ColorView _colorView;

    // Full-Scene Presets
    private readonly string _scenePresetDir;
    private string _newSceneName = string.Empty;
    private string _sceneToast = string.Empty;
    private string[] _sceneFiles = [];

    // Live UI & Bridge Status
    private bool _windowOpen = false;
    private int _workspaceMode = 0; // 0 = Studio Hub, 1 = Lighting & GI, 2 = Camera & Color
    private int _hubSubTab = 0;     // 0 = Full Scene Presets, 1 = User Guide, 2 = Patch Notes
    private float _lastEffectiveFocalMm = 50f;
    private Vector2 _lastEffectiveFocusUV = new(0.5f, 0.45f);

    private ShaderConnectionStatus _lightStatus = ShaderConnectionStatus.BridgeNotInstalled;
    private ColorConnectionStatus _colorStatus = ColorConnectionStatus.BridgeNotInstalled;
    private ColorConnectionStatus _opticsStatus = ColorConnectionStatus.BridgeNotInstalled;
    private ShaderConnectionStatus _ssgiStatus = ShaderConnectionStatus.BridgeNotInstalled;

    private uint _lightEnableReqSeq = 0;
    private uint _colorEnableReqSeq = 0;
    private uint _opticsEnableReqSeq = 0;
    private uint _ssgiEnableReqSeq = 0;

    public Plugin(
        IDalamudPluginInterface pluginInterface,
        ICommandManager commandManager,
        IFramework framework,
        IObjectTable objectTable,
        ITargetManager targetManager,
        IClientState clientState,
        IChatGui chatGui)
    {
        _pluginInterface = pluginInterface;
        _commandManager = commandManager;
        _framework = framework;
        _objectTable = objectTable;
        _targetManager = targetManager;
        _clientState = clientState;
        _chatGui = chatGui;

        string cfgRoot = _pluginInterface.ConfigDirectory.FullName;
        string lightPresetDir = Path.Combine(cfgRoot, "Presets");
        string colorPresetDir = Path.Combine(cfgRoot, "ColorPresets");
        _scenePresetDir       = Path.Combine(cfgRoot, "FullScenePresets");
        Directory.CreateDirectory(lightPresetDir);
        Directory.CreateDirectory(colorPresetDir);
        Directory.CreateDirectory(_scenePresetDir);
        RefreshScenePresetList();

        _lightIpc  = new BridgeIpc();
        _colorIpc  = new ColorBridgeIpc();
        _opticsIpc = new OpticsBridgeIpc();
        _ssgiIpc   = new SsgiBridgeIpc();

        _lightingView = new LightingView(_studioState, _ssgiState, _cam, _clientState, _targetManager, _objectTable, lightPresetDir);
        _colorView    = new ColorView(_colorState, _cameraCatalog, _cam, _clientState, colorPresetDir);

        RegisterCommands();

        _pluginInterface.UiBuilder.DisableGposeUiHide = true;
        _pluginInterface.UiBuilder.DisableUserUiHide = false;

        _framework.Update += OnFrameworkUpdate;
        _pluginInterface.UiBuilder.Draw += OnDrawUi;
        _pluginInterface.UiBuilder.OpenMainUi += OnOpenUi;
        _pluginInterface.UiBuilder.OpenConfigUi += OnOpenUi;
    }

    private void RegisterCommands()
    {
        _commandManager.AddHandler(CmdStudio, new CommandInfo((_, _) => _windowOpen = !_windowOpen)
        {
            HelpMessage = "Toggle Helesthetic Studio v1.0 (Hub / Lighting & GI / Camera & Color)."
        });
        _commandManager.AddHandler(CmdAlt, new CommandInfo((_, _) => _windowOpen = !_windowOpen)
        {
            HelpMessage = "Toggle Helesthetic Studio v1.0."
        });
        _commandManager.AddHandler(CmdLight, new CommandInfo((_, _) =>
        {
            if (_windowOpen && _workspaceMode == 1) _windowOpen = false;
            else { _workspaceMode = 1; _windowOpen = true; }
        })
        {
            HelpMessage = "Open Helesthetic Studio directly in Lighting & GI mode."
        });
        _commandManager.AddHandler(CmdColor, new CommandInfo((_, _) =>
        {
            if (_windowOpen && _workspaceMode == 2) _windowOpen = false;
            else { _workspaceMode = 2; _windowOpen = true; }
        })
        {
            HelpMessage = "Open Helesthetic Studio directly in Camera & Color mode."
        });
        _commandManager.AddHandler(CmdGrade, new CommandInfo((_, _) =>
        {
            if (_windowOpen && _workspaceMode == 2) _windowOpen = false;
            else { _workspaceMode = 2; _windowOpen = true; }
        })
        {
            HelpMessage = "Open Helesthetic Studio directly in Camera & Color mode."
        });
    }

    private void OnOpenUi() => _windowOpen = true;

    public void Dispose()
    {
        _pluginInterface.UiBuilder.DisableGposeUiHide = false;
        _pluginInterface.UiBuilder.Draw -= OnDrawUi;
        _pluginInterface.UiBuilder.OpenMainUi -= OnOpenUi;
        _pluginInterface.UiBuilder.OpenConfigUi -= OnOpenUi;
        _framework.Update -= OnFrameworkUpdate;

        _commandManager.RemoveHandler(CmdStudio);
        _commandManager.RemoveHandler(CmdAlt);
        _commandManager.RemoveHandler(CmdLight);
        _commandManager.RemoveHandler(CmdColor);
        _commandManager.RemoveHandler(CmdGrade);

        _ssgiIpc.Dispose();
        _opticsIpc.Dispose();
        _colorIpc.Dispose();
        _lightIpc.Dispose();
    }

    // ========================================================================
    //  PER-FRAME UNIFIED 4-CHANNEL ENGINE UPDATE
    // ========================================================================
    private void OnFrameworkUpdate(IFramework framework)
    {
        bool inGpose = _clientState.IsGPosing;

        // Poll status for all 4 bridge channels
        _lightStatus  = _lightIpc.PollStatus();
        _colorStatus  = _colorIpc.PollStatus();
        _opticsStatus = _opticsIpc.PollStatus();
        _ssgiStatus   = _ssgiIpc.PollStatus();

        bool lightActive  = inGpose && _studioState.BridgeActive;
        bool colorActive  = _colorState.GradingEnabled && (!_colorState.RestrictToGposeOnly || inGpose);
        bool dofActive    = _colorState.DoFEnabled && (!_colorState.DoFGposeOnly || inGpose);
        bool ssgiActive   = _ssgiState.Enabled && (!_ssgiState.GposeOnly || inGpose);

        // Single 1x/frame FFXIVClientStructs 3D camera + target tracker update
        var opt = _colorState.ActiveLook.Optics;
        if (lightActive || dofActive || ssgiActive || _windowOpen)
            _cam.Update(_targetManager, _objectTable, opt.TargetHeadOffsetY);

        // --- Channel 1: StudioLight (GPose 8-Light World-Space Lighting) ---
        PublishStudioLightChannel(lightActive);

        // --- Channel 2: ColorStudio (Camera ISP + Color Grading + Curves) ---
        _colorIpc.Publish(_colorState, colorActive, _colorEnableReqSeq);

        // --- Channel 3: OpticsDOF (Physically-Based Bokeh + 3D Target Eye-AF) ---
        _lastEffectiveFocalMm = (opt.SyncFocalLengthToCamera && _cam.HasCamera)
            ? _cam.ComputeLiveFocalLengthMm(opt.SensorWidth)
            : opt.FocalLength;

        _lastEffectiveFocusUV = (opt.FocusMode == 0 && _cam.HasTargetTrack)
            ? _cam.TrackedScreenUV
            : new Vector2(opt.FocusPointX, opt.FocusPointY);

        _opticsIpc.Publish(opt, dofActive, _lastEffectiveFocalMm, _lastEffectiveFocusUV, _colorState.DoFDebugMode, _opticsEnableReqSeq);

        // --- Channel 4: SSGI Studio (Live-FOV & Motion-Aware GI + AO) ---
        float liveFov = _cam.HasCamera ? _cam.FovDeg : _ssgiState.Settings.ManualFovDeg;
        float camMotion = _cam.HasCamera ? _cam.CameraMotionDelta : 1.0f;
        _ssgiIpc.Publish(
            _ssgiState,
            ssgiActive,
            inGpose,
            liveFov,
            camMotion,
            _studioState.SceneDimming,
            lightActive,
            _ssgiEnableReqSeq);
    }

    private void PublishStudioLightChannel(bool lightActive)
    {
        if (!lightActive || !_cam.HasCamera)
        {
            _lightIpc.PublishStandby(_lightEnableReqSeq);
            return;
        }

        if (!_studioState.HasInitializedRig)
            _lightingView.SnapBuiltInPreset(0);

        _studioState.ClampSelection();
        var anchorView = _cam.WorldToShaderView(_studioState.SubjectAnchorWorld);
        float anchorZ = anchorView.Z > 0.1f ? anchorView.Z : Vector3.Distance(_cam.CamPos, _cam.CamLookAt);
        bool showShaderGizmos = !_studioState.PhotoModeHideGizmos && _studioState.ShowShaderWireframe;

        var data = new HSBridgeDataV4
        {
            Active = 1,
            FovDegrees = _cam.FovDeg,
            DepthScale = _cam.NearPlane * _studioState.DepthScaleMultiplier,
            SceneDimming = _studioState.SceneDimming,
            BackdropDimming = _studioState.BackdropDimming,
            BackdropStart = _studioState.BackdropStart,
            BackdropRange = _studioState.BackdropRange,
            AnchorDepth = anchorZ,
            StateHash = ComputeLightStateHash(),
            ShowShaderGizmos = showShaderGizmos ? 1f : 0f,
            MasterExposureEV = _studioState.MasterExposureEV,
            SelectedLightIdx = _studioState.SelectedLightIndex,
            LightCount = Math.Min(_studioState.Lights.Count, BridgeIpc.MaxLights),
            SpecularStrength = _studioState.SpecularStrength,
            SurfaceRoughness = _studioState.SurfaceRoughness,
            WrapDiffuse = _studioState.WrapDiffuse,
            BacklightOcclusion = _studioState.BacklightOcclusion,
            SkinSSSStrength = _studioState.SkinSSSStrength,
            SkinSSSColorR = _studioState.SkinSSSColor.X,
            SkinSSSColorG = _studioState.SkinSSSColor.Y,
            SkinSSSColorB = _studioState.SkinSSSColor.Z,
            HighlightRolloff = _studioState.HighlightRolloff,
            NormalSmoothRadius = _studioState.NormalSmoothRadius,
            NormalEdgePreserve = _studioState.NormalEdgePreserve,
            RequestEnableSeq = _lightEnableReqSeq,
            EnableProgressiveShadows = _studioState.EnableProgressiveShadows ? 1 : 0,
            MaxAccumFrames = _studioState.MaxAccumFrames,
            ShadowSteps = _studioState.ShadowSteps,
            DebugView = _studioState.DebugView,
            PenumbraScale = _studioState.PenumbraScale,
            ShadowMaxDistance = _studioState.ShadowMaxDistance,
            ShadowThickness = _studioState.ShadowThickness,
            ShadowBias = _studioState.ShadowBias,
            ShadowStrength = _studioState.ShadowStrength,
            ShadowBlurRadius = _studioState.ShadowBlurRadius,
            SkyCutoff = _studioState.SkyCutoff,
            SplitPosition = _studioState.SplitPosition,
        };

        for (int i = 0; i < data.LightCount; i++)
            data.SetLight(i, PackLight(_studioState.Lights[i]));

        _lightIpc.Publish(ref data);
    }

    private HSBridgeLightV4 PackLight(StudioLight l)
    {
        var vp = _cam.WorldToShaderView(l.WorldPos);
        var vt = _cam.WorldToShaderView(l.WorldTarget);
        if (l.Type == 3)
        {
            var dirWorld = l.WorldPos - l.WorldTarget;
            if (dirWorld.LengthSquared() < 1e-5f) dirWorld = Vector3.UnitY;
            vt = new Vector3(
                Vector3.Dot(dirWorld, _cam.CamRight),
                Vector3.Dot(dirWorld, _cam.CamUp),
                Vector3.Dot(dirWorld, _cam.CamForward));
        }

        return new HSBridgeLightV4
        {
            Enabled = _studioState.IsLightEffectivelyEnabled(l) ? 1 : 0,
            Type = l.Type,
            Gobo = l.Gobo,
            CastShadow = l.CastShadow ? 1 : 0,
            ViewPosX = vp.X, ViewPosY = vp.Y, ViewPosZ = vp.Z,
            Intensity = l.Intensity,
            ViewTargetX = vt.X, ViewTargetY = vt.Y, ViewTargetZ = vt.Z,
            Size = l.Size,
            ColorR = l.Tint.X, ColorG = l.Tint.Y, ColorB = l.Tint.Z,
            Kelvin = l.Kelvin,
            Range = l.Range,
            SpotAngle = l.SpotAngle,
            SpotSoftness = l.SpotSoftness,
            ShadowStrength = l.ShadowStrength,
            ShadowSoftness = l.ShadowSoftness,
            WrapSoftness = l.WrapSoftness,
        };
    }

    private float ComputeLightStateHash()
    {
        float h = 0f;
        h += _cam.CamPos.X * 1.13f + _cam.CamPos.Y * 2.17f + _cam.CamPos.Z * 3.31f;
        h += _cam.CamForward.X * 4.19f + _cam.CamForward.Y * 5.23f + _cam.CamForward.Z * 6.41f;
        h += _cam.CamRight.X * 7.57f + _cam.CamRight.Y * 8.63f + _cam.CamRight.Z * 9.71f;
        h += _cam.CamUp.X * 10.87f + _cam.CamUp.Y * 11.93f + _cam.CamUp.Z * 13.07f;
        h += _cam.FovRad * 17.3f + _studioState.DepthScaleMultiplier * 19.1f + _studioState.Lights.Count * 23.7f;
        h += _studioState.ShadowMaxDistance * 8.3f + _studioState.ShadowThickness * 23.1f + _studioState.ShadowBias * 41.7f
           + _studioState.PenumbraScale * 29.3f + _studioState.ShadowStrength * 31.1f + _studioState.ShadowSteps * 0.43f;

        for (int i = 0; i < _studioState.Lights.Count; i++)
        {
            var l = _studioState.Lights[i];
            float k = (i + 1) * 7.1f;
            float en = _studioState.IsLightEffectivelyEnabled(l) && l.CastShadow ? 1f : 0f;
            h += (l.WorldPos.X * 1.3f + l.WorldPos.Y * 2.7f + l.WorldPos.Z * 3.9f
                + l.Size * 5.1f + l.Type * 11f
                + l.ShadowStrength * 13.3f + l.ShadowSoftness * 17.7f) * k * en;
        }
        return h;
    }

    // ========================================================================
    //  UNIFIED STUDIO UI SHELL (HUB + PERSISTENT MODE SWITCHER)
    // ========================================================================
    private void OnDrawUi()
    {
        // Always draw 3D ImGuizmo when active in GPose (even if user swapped to Color workspace!)
        _lightingView.DrawViewportImGuizmo();

        if (!_windowOpen)
            return;

        ImGui.SetNextWindowSizeConstraints(new Vector2(460, 420), new Vector2(1400, 1400));
        ImGui.SetNextWindowSize(new Vector2(580, 790), ImGuiCond.FirstUseEver);
        var winFlags = ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
        if (!ImGui.Begin("Helesthetic Studio v1.0.1###HelestheticStudio", ref _windowOpen, winFlags))
        {
            ImGui.End();
            return;
        }

        // Persistent Top Mode Switcher (always locked at very top!)
        bool lightLive = _lightingView.GetLightVisualState() == StudioIconButtons.ToggleVisualState.Active
                      || _lightingView.GetSsgiVisualState()  == StudioIconButtons.ToggleVisualState.Active;
        bool colorLive = _colorView.GetColorVisualState() == StudioIconButtons.ToggleVisualState.Active
                      || _colorView.GetDofVisualState()   == StudioIconButtons.ToggleVisualState.Active;

        _workspaceMode = StudioIconButtons.DrawWorkspaceSwitcher(_workspaceMode, lightLive, colorLive);
        ImGui.Spacing();

        switch (_workspaceMode)
        {
            case 0:
                DrawStudioHub();
                break;
            case 1:
                _lightingView.DrawWorkspace(DrawUnifiedBridgeStatusBar);
                break;
            case 2:
                _colorView.DrawWorkspace(DrawUnifiedBridgeStatusBar, _lastEffectiveFocalMm);
                break;
        }

        ImGui.End();
    }

    // ========================================================================
    //  STUDIO HUB — CARD LAUNCHER + QUICK MODULE TOGGLES + FULL-SCENE PRESETS
    // ========================================================================
    private void DrawStudioHub()
    {
        DrawUnifiedBridgeStatusBar();
        ImGui.Separator();
        ImGui.Spacing();

        if (ImGui.BeginChild("##StudioHubScroll", Vector2.Zero, false))
        {
            float availW = ImGui.GetContentRegionAvail().X;
            const float gap = 12f;
            float cardW = MathF.Max(180f, MathF.Floor((availW - gap) * 0.5f));
            const float cardH = 205f;

            bool lightAnyLive = _lightingView.GetLightVisualState() == StudioIconButtons.ToggleVisualState.Active
                             || _lightingView.GetSsgiVisualState()  == StudioIconButtons.ToggleVisualState.Active;
            bool colorAnyLive = _colorView.GetColorVisualState() == StudioIconButtons.ToggleVisualState.Active
                             || _colorView.GetDofVisualState()   == StudioIconButtons.ToggleVisualState.Active;

            // Left Card: Lighting & GI
            ImGui.BeginGroup();
            if (StudioIconButtons.DrawHubModuleCard(
                "##hub_card_lighting",
                new Vector2(cardW, cardH),
                0,
                "LIGHTING & GI",
                "World-Space Studio Lighting",
                "8 Lights • 3D Gizmo • Shadows",
                "Darkroom • Live-FOV SSGI & AO",
                lightAnyLive,
                new Vector4(1.00f, 0.78f, 0.28f, 1f)))
            {
                _workspaceMode = 1;
            }

            ImGui.Spacing();
            DrawHubQuickToggle("Light", _studioState.BridgeActive, _lightingView.GetLightVisualState(),
                MathF.Floor((cardW - 6f) * 0.5f), () =>
                {
                    _studioState.BridgeActive = !_studioState.BridgeActive;
                    if (_studioState.BridgeActive && !_studioState.HasInitializedRig && _cam.HasCamera)
                        _lightingView.SnapBuiltInPreset(0);
                });
            ImGui.SameLine(0, 6);
            DrawHubQuickToggle("SSGI", _ssgiState.Enabled, _lightingView.GetSsgiVisualState(),
                MathF.Floor((cardW - 6f) * 0.5f), () => _ssgiState.Enabled = !_ssgiState.Enabled);
            ImGui.EndGroup();

            ImGui.SameLine(0, gap);

            // Right Card: Camera & Color
            ImGui.BeginGroup();
            if (StudioIconButtons.DrawHubModuleCard(
                "##hub_card_color",
                new Vector2(cardW, cardH),
                1,
                "CAMERA & COLOR",
                "Color Science & Lens Optics",
                "33 Camera ISP • 3D Eye-AF DoF",
                "Tone • Wheels • HSL • Curves",
                colorAnyLive,
                new Vector4(0.28f, 0.92f, 0.62f, 1f)))
            {
                _workspaceMode = 2;
            }

            ImGui.Spacing();
            DrawHubQuickToggle("Color", _colorState.GradingEnabled, _colorView.GetColorVisualState(),
                MathF.Floor((cardW - 6f) * 0.5f), () => _colorState.GradingEnabled = !_colorState.GradingEnabled);
            ImGui.SameLine(0, 6);
            DrawHubQuickToggle("DoF", _colorState.DoFEnabled, _colorView.GetDofVisualState(),
                MathF.Floor((cardW - 6f) * 0.5f), () => _colorState.DoFEnabled = !_colorState.DoFEnabled);
            ImGui.EndGroup();

            ImGui.Spacing();
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            // Hub Sub-Tabs: Full Scene Presets | User Guide | Patch Notes
            _hubSubTab = StudioIconButtons.DrawHubSubTabs(_hubSubTab);
            ImGui.Spacing();

            switch (_hubSubTab)
            {
                case 0: DrawHubFullScenePresets(availW); break;
                case 1: DrawHubUserGuide(); break;
                case 2: DrawHubPatchNotes(); break;
            }
        }
        ImGui.EndChild();
    }

    private void DrawHubFullScenePresets(float availW)
    {
        ImGui.TextUnformatted("Save / Load Everything Together (Lights + SSGI + Lens DoF + Color):");
        ImGui.SetNextItemWidth(MathF.Max(180f, availW - 220f));
        ImGui.InputTextWithHint("##fullSceneName", "Enter full scene preset name...", ref _newSceneName, 64);

        ImGui.SameLine();
        bool canSave = !string.IsNullOrWhiteSpace(_newSceneName);
        ImGui.BeginDisabled(!canSave);
        if (ImGui.Button("Save Scene"))
        {
            SaveFullScenePreset(_newSceneName);
            _newSceneName = string.Empty;
        }
        ImGui.EndDisabled();

        ImGui.SameLine();
        if (ImGui.Button("Open Folder"))
        {
            try { Directory.CreateDirectory(_scenePresetDir); Process.Start(new ProcessStartInfo("explorer.exe", _scenePresetDir) { UseShellExecute = true }); }
            catch { }
        }

        ImGui.Spacing();
        ImGui.TextDisabled($"Saved Full Scenes ({_sceneFiles.Length}):");
        ImGui.SameLine();
        if (ImGui.SmallButton("Refresh##scn")) RefreshScenePresetList();

        if (ImGui.BeginChild("FullSceneListChild", new Vector2(0, MathF.Max(130f, ImGui.GetContentRegionAvail().Y - 36f)), true))
        {
            if (_sceneFiles.Length == 0)
            {
                ImGui.TextDisabled("No full scenes saved yet. Configure Lighting + SSGI + Color & click Save Scene!");
            }
            else
            {
                foreach (string file in _sceneFiles)
                {
                    string name = Path.GetFileNameWithoutExtension(file);
                    if (ImGui.Selectable($"{name}##scn_{name}", false, ImGuiSelectableFlags.AllowDoubleClick))
                    {
                        if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                            LoadFullScenePreset(file);
                    }
                    if (ImGui.BeginPopupContextItem($"scn_ctx_{name}"))
                    {
                        if (ImGui.MenuItem("Load Full Scene")) LoadFullScenePreset(file);
                        if (ImGui.MenuItem("Delete Scene"))
                        {
                            try { File.Delete(file); RefreshScenePresetList(); _sceneToast = $"Deleted scene: {name}"; }
                            catch (Exception ex) { _sceneToast = ex.Message; }
                        }
                        ImGui.EndPopup();
                    }
                }
            }
        }
        ImGui.EndChild();
        ImGui.TextDisabled("Double-click to load a full scene, or right-click to Load / Delete.");

        if (!string.IsNullOrEmpty(_sceneToast))
            ImGui.TextColored(new Vector4(0.45f, 0.85f, 1f, 1f), _sceneToast);
    }

    private static void DrawWrappedBullet(string text)
    {
        ImGui.Bullet();
        ImGui.TextWrapped(text);
    }

    private static void DrawHubUserGuide()
    {
        Vector4 hdrCol = new(0.35f, 0.88f, 1.00f, 1f);
        Vector4 tipCol = new(0.32f, 0.94f, 0.62f, 1f);

        if (ImGui.BeginChild("HubUserGuideChild", Vector2.Zero, true))
        {
            ImGui.TextColored(hdrCol, "1. Quick Start & Commands");
            DrawWrappedBullet("/hstudio — Open this Hub (or return to your last workspace).");
            DrawWrappedBullet("/hlight — Jump straight to Lighting & GI.");
            DrawWrappedBullet("/hcolor (or /hgrade) — Jump straight to Camera, Lens & Color.");
            DrawWrappedBullet("All 4 modules (Light, SSGI, DoF, Color) run live together! Switch workspaces anytime using the top bar.");
            DrawWrappedBullet("If any shader shows amber (OFF) in the top status bar, simply click it for 1-Click Enable in ReShade.");

            ImGui.Spacing();
            ImGui.TextColored(hdrCol, "2. Lighting & GI Tips (GPose Studio)");
            DrawWrappedBullet("Spawn Lights from Camera PoV: Keep Spawn Anchor on 'Camera Focus (Brio/Ktisis)' — new lights always spawn facing from your current camera (works with Ktisis Camera #2!).");
            DrawWrappedBullet("Moved your camera to the other side? Click the crosshair 'Align to Camera' icon to swing your whole rig to face the new angle.");
            DrawWrappedBullet("Photo Mode (Eye Icon): Click to hide all 3D light gizmos & wireframes cleanly right before taking your screenshot.");
            DrawWrappedBullet("SSGI & Darkroom: SSGI syncs live to your camera FOV & motion (zero ghosting) and automatically dims outdoor sky bounce when Darkroom is active.");

            ImGui.Spacing();
            ImGui.TextColored(hdrCol, "3. Camera, Lens DoF & Color Grading Tips");
            DrawWrappedBullet("Camera ISP vs Starter Looks: Picking a Camera ISP profile changes color science ONLY (your custom DoF stays safe). Picking a Starter Look in Presets loads the full calibrated grade + signature lens!");
            DrawWrappedBullet("True 3D Head-Bone Eye-AF: Automatically locks onto your character's real 3D face bone (j_kao) in any race, emote, sitting/lying pose, or Ktisis/Brio pose.");
            DrawWrappedBullet("Right-Click Reset: Hover any Tone, Color Wheel, Vibrance/Sat, or Selective HSL box (or band name) and Right-Click to reset cleanly to 0 (with full Undo support!).");
            DrawWrappedBullet("Split-Screen Wipe: Left-click cycles Off -> Vertical -> Horizontal -> Diagonal; Right-click turns it Off immediately.");

            ImGui.Spacing();
            ImGui.TextColored(tipCol, "4. Performance Tip (0% Gameplay FPS Loss)");
            DrawWrappedBullet("Leave 'SSGI GPose' and 'DoF GPose' checked to keep 0% GPU cost during Gameplay — they activate automatically the moment you enter /gpose!");
        }
        ImGui.EndChild();
    }

    private static void DrawHubPatchNotes()
    {
        Vector4 verCol = new(1.00f, 0.80f, 0.30f, 1f);
        Vector4 subCol = new(0.32f, 0.94f, 0.62f, 1f);

        if (ImGui.BeginChild("HubPatchNotesChild", Vector2.Zero, true))
        {
            ImGui.TextColored(verCol, "v1.0.1 — UI Polish & Built-In Studio Guide");
            DrawWrappedBullet("Added proportional vector icons for Camera Sensor Formats (Medium Format 53.7mm / Full Frame 36.0mm / APS-C 23.5mm) with fixed alignment.");
            DrawWrappedBullet("Replaced Curves channel/reset buttons and Shadows/SSGI quality presets with matching vector icons.");
            DrawWrappedBullet("Added built-in User Guide and Patch Notes tabs directly inside the Studio Hub.");

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            ImGui.TextColored(subCol, "v1.0.0 — Official Unified Flagship Release");
            DrawWrappedBullet("Unified Studio Hub + 1-Click Mode Switcher combining Lighting & GI and Camera, Lens & Color into one Dalamud plugin (/hstudio).");
            DrawWrappedBullet("Quad-Channel Bridge (v1.0.0): Independent IPC channels for StudioLight, ColorStudio, OpticsDOF, and Live-FOV SSGI with 0% passthrough when OFF.");
            DrawWrappedBullet("Lighting & GI: 8 world-space lights, Camera-PoV spawning (Ktisis Camera #2 ready), Align to Camera, 40-step Undo/Redo (including 3D ImGuizmo), Micro-Contact + Binary-Search Shadows, Curved Normal Smoothing, and Live-FOV / Motion-Aware SSGI.");
            DrawWrappedBullet("Camera & Color: 33 Camera ISP Profiles & Signature-Lens Starter Looks across 7 brands, True 3D Head-Bone Eye-AF (j_kao), 2D Color Wheels, Selective HSL, Click-Drag Spline Curves, and Full-Scene Presets.");
        }
        ImGui.EndChild();
    }

    private static void DrawHubQuickToggle(string name, bool enabled, StudioIconButtons.ToggleVisualState state, float width, Action onClick)
    {
        string suffix = state switch
        {
            StudioIconButtons.ToggleVisualState.Active  => "ON",
            StudioIconButtons.ToggleVisualState.Standby => "GPOSE",
            _                                           => "OFF",
        };
        Vector4 btnCol = state switch
        {
            StudioIconButtons.ToggleVisualState.Active  => new(0.14f, 0.42f, 0.28f, 1f),
            StudioIconButtons.ToggleVisualState.Standby => new(0.42f, 0.32f, 0.12f, 1f),
            _                                           => new(0.16f, 0.17f, 0.21f, 1f),
        };
        ImGui.PushStyleColor(ImGuiCol.Button, btnCol);
        if (ImGui.Button($"{name}: {suffix}##hub_{name}", new Vector2(width, 26f)))
            onClick();
        ImGui.PopStyleColor();
    }

    // ========================================================================
    //  UNIFIED 4-CHANNEL BRIDGE STATUS BAR (UNIFORM STUDIO GREEN)
    // ========================================================================
    private void DrawUnifiedBridgeStatusBar()
    {
        bool bridgeFound = _lightStatus  != ShaderConnectionStatus.BridgeNotInstalled ||
                           _colorStatus  != ColorConnectionStatus.BridgeNotInstalled ||
                           _opticsStatus != ColorConnectionStatus.BridgeNotInstalled ||
                           _ssgiStatus   != ShaderConnectionStatus.BridgeNotInstalled;

        if (!bridgeFound)
        {
            ImGui.TextColored(new Vector4(1.00f, 0.38f, 0.38f, 1f),
                "● Quad-Channel Bridge v1.0.0 not detected (install HelestheticStudioBridge.addon64).");
            return;
        }

        bool effectsOff = _lightStatus  == ShaderConnectionStatus.ReshadeEffectsOff ||
                          _colorStatus  == ColorConnectionStatus.ReShadeEffectsOff ||
                          _opticsStatus == ColorConnectionStatus.ReShadeEffectsOff ||
                          _ssgiStatus   == ShaderConnectionStatus.ReshadeEffectsOff;
        if (effectsOff)
        {
            ImGui.TextColored(new Vector4(1.00f, 0.65f, 0.20f, 1f), "● ReShade / GShade Global Effects: OFF");
            ImGui.SameLine();
            if (ImGui.SmallButton("Enable All"))
            {
                _lightEnableReqSeq++;
                _colorEnableReqSeq++;
                _opticsEnableReqSeq++;
                _ssgiEnableReqSeq++;
            }
            return;
        }

        uint ver = Math.Max(Math.Max(_lightIpc.BridgeVersion, _colorIpc.BridgeVersion),
                            Math.Max(_opticsIpc.BridgeVersion, _ssgiIpc.BridgeVersion));
        Vector4 green = new(0.25f, 0.95f, 0.55f, 1f);
        Vector4 amber = new(1.00f, 0.78f, 0.22f, 1f);
        Vector4 red   = new(1.00f, 0.42f, 0.35f, 1f);

        ImGui.TextColored(green, $"● v{ver / 10000}.{(ver / 100) % 100}.{ver % 100}");
        ImGui.SameLine(); ImGui.TextDisabled("|"); ImGui.SameLine();

        // Compact 4-shader badges (click amber badge to 1-click enable!)
        DrawCompactShaderBadge("SSGI",
            _ssgiStatus == ShaderConnectionStatus.ShaderEnabled ? 2 : (_ssgiStatus == ShaderConnectionStatus.ShaderDisabled ? 1 : 0),
            "Helesthetic_SSGI_Studio.fx (Channel 4)", green, amber, red, () => _ssgiEnableReqSeq++);
        ImGui.SameLine(0, 8);

        DrawCompactShaderBadge("Light",
            _lightStatus == ShaderConnectionStatus.ShaderEnabled ? 2 : (_lightStatus == ShaderConnectionStatus.ShaderDisabled ? 1 : 0),
            "Helesthetic_StudioLight.fx (Channel 1)", green, amber, red, () => _lightEnableReqSeq++);
        ImGui.SameLine(0, 8);

        DrawCompactShaderBadge("DoF",
            _opticsStatus == ColorConnectionStatus.ConnectedAndEnabled ? 2 : (_opticsStatus == ColorConnectionStatus.ShaderDisabled ? 1 : 0),
            "Helesthetic_OpticsDOF.fx (Channel 3)", green, amber, red, () => _opticsEnableReqSeq++);
        ImGui.SameLine(0, 8);

        DrawCompactShaderBadge("Color",
            _colorStatus == ColorConnectionStatus.ConnectedAndEnabled ? 2 : (_colorStatus == ColorConnectionStatus.ShaderDisabled ? 1 : 0),
            "Helesthetic_ColorStudio.fx (Channel 2)", green, amber, red, () => _colorEnableReqSeq++);
    }

    private static void DrawCompactShaderBadge(
        string label, int state, string shaderDesc, Vector4 green, Vector4 amber, Vector4 red, Action onEnableClick)
    {
        if (state == 2)
        {
            ImGui.TextColored(green, $"● {label}");
            if (ImGui.IsItemHovered()) ImGui.SetTooltip($"{shaderDesc}\nStatus: ENABLED & READY");
        }
        else if (state == 1)
        {
            ImGui.TextColored(amber, $"● {label}: OFF");
            if (ImGui.IsItemHovered()) ImGui.SetTooltip($"{shaderDesc}\nStatus: Disabled in ReShade.\nClick to 1-Click Enable!");
            if (ImGui.IsItemClicked()) onEnableClick();
        }
        else
        {
            ImGui.TextColored(red, $"● {label}: ?");
            if (ImGui.IsItemHovered()) ImGui.SetTooltip($"{shaderDesc}\nStatus: Shader not loaded in active ReShade preset.");
        }
    }

    private void SaveFullScenePreset(string rawName)
    {
        try
        {
            var invalid = Path.GetInvalidFileNameChars();
            string safe = new(rawName.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray());
            if (string.IsNullOrWhiteSpace(safe)) safe = "Helesthetic_Scene";
            if (!_cam.TryGetSubjectTransform(_studioState.SpawnAnchorMode, _targetManager, _objectTable, out var cPos, out var cFwd))
            {
                cPos = Vector3.Zero;
                cFwd = Vector3.UnitZ;
            }
            string path = Path.Combine(_scenePresetDir, $"{safe}.json");
            FullScenePresetDto.SaveToFile(path, _studioState, _ssgiState, _colorState, cPos, cFwd);
            RefreshScenePresetList();
            _sceneToast = $"Saved full scene: {safe}.json";
        }
        catch (Exception ex) { _sceneToast = $"Save error: {ex.Message}"; }
    }

    private void LoadFullScenePreset(string path)
    {
        if (!_cam.TryGetSubjectTransform(_studioState.SpawnAnchorMode, _targetManager, _objectTable, out var cPos, out var cFwd))
        {
            cPos = Vector3.Zero;
            cFwd = Vector3.UnitZ;
        }
        if (FullScenePresetDto.LoadFromFile(path, _studioState, _ssgiState, _colorState, cPos, cFwd))
            _sceneToast = $"Loaded full scene: {Path.GetFileNameWithoutExtension(path)}";
        else
            _sceneToast = "Failed to load full scene preset.";
    }

    private void RefreshScenePresetList()
    {
        try
        {
            _sceneFiles = Directory.Exists(_scenePresetDir)
                ? Directory.GetFiles(_scenePresetDir, "*.json").OrderBy(Path.GetFileName).ToArray()
                : [];
        }
        catch { _sceneFiles = []; }
    }
}
