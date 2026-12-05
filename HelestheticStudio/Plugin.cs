using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game;
using Dalamud.Game.Command;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using HelestheticStudio.Optics;
using HelestheticStudio.UI;

namespace HelestheticStudio;

public sealed class Plugin : IDalamudPlugin
{
    public string Name => "Helesthetic Studio";

    private const string CmdStudio = "/hstudio";
    private const string CmdAlt    = "/helesthetic";
    private const string CmdLight  = "/hlight";
    private const string CmdStage  = "/hstage";
    private const string CmdColor  = "/hcolor";
    private const string CmdGrade  = "/hgrade";

    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly ICommandManager _commandManager;
    private readonly IFramework _framework;
    private readonly IObjectTable _objectTable;
    private readonly ITargetManager _targetManager;
    private readonly IClientState _clientState;
    private readonly IChatGui _chatGui;
    private readonly IPluginLog _log;

    // Shared 3D Camera & Target Tracker (1x/frame for all 5 channels!)
    private readonly SharedCameraTracker _cam = new();

    // 5-Channel Bridge IPCs + Companion IES Photometric Manager + Auto-Loaded Embedded Bridge & Opt-In Shader Installer
    private readonly BridgeIpc? _lightIpc;
    private readonly ColorBridgeIpc? _colorIpc;
    private readonly OpticsBridgeIpc? _opticsIpc;
    private readonly SsgiBridgeIpc? _ssgiIpc;
    private readonly GodRaysBridgeIpc? _godRaysIpc;
    private readonly VerticalPreviewBridgeIpc? _vertPrevIpc;
    private readonly StageBridgeIpc? _stageIpc;
    private readonly EngineV2BridgeIpc? _engineV2Ipc;
    private readonly StackedDofController? _stackedDof;
    private readonly IesProfileManager? _iesManager;
    private readonly EmbeddedBridgeLoader? _bridgeLoader;
    private readonly ShaderInstaller? _shaderInstaller;
    private readonly List<string> _registeredCommands = [];
    private bool _eventsSubscribed;
    private bool _disposed;
    private long _lastUpdateErrorLogMs;
    private long _lastDrawErrorLogMs;

    // Unified States
    private readonly StudioState _studioState = new();
    private readonly SsgiState _ssgiState = new();
    private readonly GodRaysState _godRaysState = new();
    private readonly StageState _stageState = new();
    private readonly ColorState _colorState = new();
    private readonly CameraCatalog _cameraCatalog = new();

    // Persistent Config & Settings View
    private readonly StudioConfig _config;
    private readonly SettingsView _settingsView = new();
    private readonly VerticalPreviewerOverlay _verticalPreviewer;
    private readonly string _configRoot;
    private readonly string _lightPresetDir;
    private readonly string _colorPresetDir;

    // Modular Workspaces
    private readonly LightingView _lightingView;
    private readonly StageView _stageView;
    private readonly ColorView _colorView;

    // Full-Scene Presets
    private readonly string _scenePresetDir;
    private string _newSceneName = string.Empty;
    private string _sceneToast = string.Empty;
    private string[] _sceneFiles = [];

    // Live UI & Bridge Status
    private bool _windowOpen = false;
    private int _workspaceMode = 0; // 0 = Studio Hub, 1 = Lighting & GI, 2 = Camera & Color, 3 = Settings, 4 = Stage & 3D
    private int _hubSubTab = 0;     // 0 = Full Scene Presets, 1 = User Guide, 2 = Patch Notes
    private bool _popoutLighting = false;
    private bool _popoutStage = false;
    private bool _popoutColor = false;
    private int _lastFocusedGizmoWorkspace = 1; // 1 = Lighting & GI, 4 = Stage & 3D
    private bool _wasInGpose = false;
    private bool _prevLightOn, _prevSsgiOn, _prevGodRaysOn, _prevColorOn, _prevDofOn;
    private float _lastEffectiveFocalMm = 50f;
    private Vector2 _lastEffectiveFocusUV = new(0.5f, 0.45f);

    private ShaderConnectionStatus _lightStatus = ShaderConnectionStatus.BridgeNotInstalled;
    private ColorConnectionStatus _colorStatus = ColorConnectionStatus.BridgeNotInstalled;
    private ColorConnectionStatus _opticsStatus = ColorConnectionStatus.BridgeNotInstalled;
    private ShaderConnectionStatus _ssgiStatus = ShaderConnectionStatus.BridgeNotInstalled;
    private ShaderConnectionStatus _godRaysStatus = ShaderConnectionStatus.BridgeNotInstalled;
    private ShaderConnectionStatus _vertPrevStatus = ShaderConnectionStatus.BridgeNotInstalled;
    private ShaderConnectionStatus _stageStatus = ShaderConnectionStatus.BridgeNotInstalled;

    private uint _lightEnableReqSeq = 0;
    private uint _colorEnableReqSeq = 0;
    private uint _opticsEnableReqSeq = 0;
    private uint _ssgiEnableReqSeq = 0;
    private uint _godRaysEnableReqSeq = 0;
    private uint _vertPrevEnableReqSeq = 0;

    // 1-Click ReShade/GShade Reload state (Bridge v1.3.1+ full, v1.3.2+ Smart Fast Reload)
    private uint _reshadeReloadSeqCounter = 0;
    private uint _reshadeReloadReqSeq = 0;
    private bool _reshadeReloadPending = false;
    private uint _reshadeReloadBaseline = 0;
    private long _reshadeReloadCooldownUntilMs = 0;
    private long _reshadeReloadDeadlineMs = 0;
    private long _reshadeReloadNoticeUntilMs = 0;
    private string _reshadeReloadNotice = string.Empty;

    public Plugin(
        IDalamudPluginInterface pluginInterface,
        ICommandManager commandManager,
        IFramework framework,
        IObjectTable objectTable,
        ITargetManager targetManager,
        IClientState clientState,
        IChatGui chatGui,
        IKeyState keyState,
        ISigScanner sigScanner,
        IGameInteropProvider gameInterop,
        IPluginLog pluginLog)
    {
        _pluginInterface = pluginInterface;
        _commandManager = commandManager;
        _framework = framework;
        _objectTable = objectTable;
        _targetManager = targetManager;
        _clientState = clientState;
        _chatGui = chatGui;
        _log = pluginLog;

        try
        {
            _config = _pluginInterface.GetPluginConfig() as StudioConfig ?? new StudioConfig();

            _configRoot     = _pluginInterface.ConfigDirectory.FullName;
            _lightPresetDir = Path.Combine(_configRoot, "Presets");
            _colorPresetDir = Path.Combine(_configRoot, "ColorPresets");
            _scenePresetDir = Path.Combine(_configRoot, "FullScenePresets");
            Directory.CreateDirectory(_lightPresetDir);
            Directory.CreateDirectory(_colorPresetDir);
            Directory.CreateDirectory(_scenePresetDir);
            RefreshScenePresetList();

            _lightIpc   = new BridgeIpc();
            _colorIpc   = new ColorBridgeIpc();
            _opticsIpc  = new OpticsBridgeIpc();
            _ssgiIpc    = new SsgiBridgeIpc();
            _godRaysIpc = new GodRaysBridgeIpc();
            _vertPrevIpc = new VerticalPreviewBridgeIpc();
            _stageIpc = new StageBridgeIpc();
            _engineV2Ipc = new EngineV2BridgeIpc(_configRoot);
            _stackedDof = new StackedDofController(sigScanner, gameInterop, pluginLog);
            _iesManager = new IesProfileManager(Path.Combine(_configRoot, "IESProfiles"));

            // Auto-load bundled ReShade bridge from plugin folder (shadow-copied to pluginConfigs\...\bridge_cache\)
            string pluginDir = _pluginInterface.AssemblyLocation.DirectoryName
                            ?? Path.GetDirectoryName(typeof(Plugin).Assembly.Location)
                            ?? AppContext.BaseDirectory;
            _bridgeLoader = new EmbeddedBridgeLoader(pluginDir, _configRoot);
            _bridgeLoader.Initialize();
            _log.Info($"Bridge loader state: {_bridgeLoader.State} ({_bridgeLoader.DetailMessage})");
            _shaderInstaller = new ShaderInstaller(pluginDir, _configRoot, _bridgeLoader.ReShadeBasePath);
            _verticalPreviewer = new VerticalPreviewerOverlay(_bridgeLoader.ReShadeBasePath);

            _lightingView = new LightingView(_studioState, _ssgiState, _godRaysState, _cam, _clientState, _targetManager, _objectTable, _lightPresetDir, _iesManager, keyState);
            _stageView    = new StageView(_stageState, _studioState, _cam, _clientState, _targetManager, _objectTable, keyState, _stageIpc?.TextBaker);
            _colorView    = new ColorView(_colorState, _cameraCatalog, _cam, _clientState, _colorPresetDir, _stackedDof);

            ApplyConfigOnStartup();
            RegisterCommands();
            ApplyRuntimeUiSettings();

            _wasInGpose = _clientState.IsGPosing;
            _framework.Update += OnFrameworkUpdate;
            _pluginInterface.UiBuilder.Draw += OnDrawUi;
            _pluginInterface.UiBuilder.OpenMainUi += OnOpenUi;
            _pluginInterface.UiBuilder.OpenConfigUi += OnOpenConfigUi;
            _eventsSubscribed = true;
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Helesthetic Studio failed during initialization; cleaning up partial resources.");
            Dispose();
            throw;
        }
    }

    private void SaveConfig()
    {
        try { _pluginInterface.SavePluginConfig(_config); }
        catch (Exception ex) { _log.Warning(ex, "Failed to save StudioConfig."); }
    }

    private void ApplyRuntimeUiSettings()
    {
        _pluginInterface.UiBuilder.DisableGposeUiHide = _config.KeepVisibleInGpose;
        _pluginInterface.UiBuilder.DisableUserUiHide  = !_config.HideWithGameUi;
    }

    private void ApplyModuleDefaultsNow()
    {
        _ssgiState.GposeOnly = _config.DefaultSsgiGposeOnly;
        _godRaysState.GposeOnly = _config.DefaultGodRaysGposeOnly;
        _colorState.DoFGposeOnly = _config.DefaultDofGposeOnly;
        _colorState.RestrictToGposeOnly = _config.DefaultColorGposeOnly;
        _studioState.SpawnAnchorMode = Math.Clamp(_config.DefaultSpawnAnchorMode, 0, 2);
        _colorState.AutoSyncLensWithCamera = _config.DefaultAutoSyncLens;
        PersistModuleStatesIfChanged();
    }

    private void ApplyConfigOnStartup()
    {
        _workspaceMode = _config.StartupWorkspace switch
        {
            1 => 1,
            2 => 2,
            3 => Math.Clamp(_config.LastWorkspaceMode, 0, 2),
            _ => 0,
        };

        _studioState.SpawnAnchorMode = Math.Clamp(_config.DefaultSpawnAnchorMode, 0, 2);
        _colorState.AutoSyncLensWithCamera = _config.DefaultAutoSyncLens;

        if (_config.RememberModuleStates)
        {
            _studioState.BridgeActive       = _config.SavedLightActive;
            _ssgiState.Enabled              = _config.SavedSsgiEnabled;
            _ssgiState.GposeOnly            = _config.SavedSsgiGposeOnly;
            _godRaysState.Enabled           = _config.SavedGodRaysEnabled;
            _godRaysState.GposeOnly         = _config.SavedGodRaysGposeOnly;
            _colorState.GradingEnabled      = _config.SavedColorEnabled;
            _colorState.RestrictToGposeOnly = _config.SavedColorGposeOnly;
            _colorState.DoFEnabled          = _config.SavedDofEnabled;
            _colorState.DoFGposeOnly        = _config.SavedDofGposeOnly;
        }
        else
        {
            _ssgiState.GposeOnly            = _config.DefaultSsgiGposeOnly;
            _godRaysState.GposeOnly         = _config.DefaultGodRaysGposeOnly;
            _colorState.DoFGposeOnly        = _config.DefaultDofGposeOnly;
            _colorState.RestrictToGposeOnly = _config.DefaultColorGposeOnly;
        }

        if (!string.IsNullOrWhiteSpace(_config.AutoLoadGameplayPreset) &&
            SafeShellHelper.TryResolveContainedPath(_scenePresetDir, $"{_config.AutoLoadGameplayPreset}.json", out string autoPath) &&
            File.Exists(autoPath))
        {
            LoadFullScenePreset(autoPath);
        }

        _prevLightOn   = _studioState.BridgeActive;
        _prevSsgiOn    = _ssgiState.Enabled;
        _prevGodRaysOn = _godRaysState.Enabled;
        _prevColorOn   = _colorState.GradingEnabled;
        _prevDofOn     = _colorState.DoFEnabled;
    }

    private void PersistModuleStatesIfChanged()
    {
        if (!_config.RememberModuleStates) return;

        bool changed =
            _config.SavedLightActive        != _studioState.BridgeActive ||
            _config.SavedSsgiEnabled        != _ssgiState.Enabled ||
            _config.SavedSsgiGposeOnly      != _ssgiState.GposeOnly ||
            _config.SavedGodRaysEnabled     != _godRaysState.Enabled ||
            _config.SavedGodRaysGposeOnly   != _godRaysState.GposeOnly ||
            _config.SavedColorEnabled       != _colorState.GradingEnabled ||
            _config.SavedColorGposeOnly     != _colorState.RestrictToGposeOnly ||
            _config.SavedDofEnabled         != _colorState.DoFEnabled ||
            _config.SavedDofGposeOnly       != _colorState.DoFGposeOnly;

        if (!changed) return;

        _config.SavedLightActive        = _studioState.BridgeActive;
        _config.SavedSsgiEnabled        = _ssgiState.Enabled;
        _config.SavedSsgiGposeOnly      = _ssgiState.GposeOnly;
        _config.SavedGodRaysEnabled     = _godRaysState.Enabled;
        _config.SavedGodRaysGposeOnly   = _godRaysState.GposeOnly;
        _config.SavedColorEnabled       = _colorState.GradingEnabled;
        _config.SavedColorGposeOnly     = _colorState.RestrictToGposeOnly;
        _config.SavedDofEnabled         = _colorState.DoFEnabled;
        _config.SavedDofGposeOnly       = _colorState.DoFGposeOnly;
        SaveConfig();
    }

    private void TryRegisterCommand(string command, CommandInfo info)
    {
        try
        {
            if (_commandManager.AddHandler(command, info))
                _registeredCommands.Add(command);
            else
                _log.Warning($"Could not register command '{command}' (already registered by another plugin).");
        }
        catch (Exception ex)
        {
            _log.Warning(ex, $"Exception while registering command '{command}'.");
        }
    }

    private void RegisterCommands()
    {
        TryRegisterCommand(CmdStudio, new CommandInfo((_, _) => _windowOpen = !_windowOpen)
        {
            HelpMessage = "Open Helesthetic Studio (Hub / Lighting & GI / Camera & Color)."
        });
        TryRegisterCommand(CmdAlt, new CommandInfo((_, _) => _windowOpen = !_windowOpen)
        {
            HelpMessage = "Open Helesthetic Studio."
        });
        TryRegisterCommand(CmdLight, new CommandInfo((_, _) =>
        {
            if (_windowOpen && _workspaceMode == 1) _windowOpen = false;
            else { _workspaceMode = 1; _windowOpen = true; }
        })
        {
            HelpMessage = "Open Helesthetic Studio directly in Lighting & GI mode."
        });
        TryRegisterCommand(CmdStage, new CommandInfo((_, _) =>
        {
            if (_windowOpen && _workspaceMode == 4) _windowOpen = false;
            else { _workspaceMode = 4; _windowOpen = true; }
        })
        {
            HelpMessage = "Open Helesthetic Studio directly in Stage & 3D (Cyclorama / 3D Props) mode."
        });
        TryRegisterCommand(CmdColor, new CommandInfo((_, _) =>
        {
            if (_windowOpen && _workspaceMode == 2) _windowOpen = false;
            else { _workspaceMode = 2; _windowOpen = true; }
        })
        {
            HelpMessage = "Open Helesthetic Studio directly in Camera & Color mode."
        });
        TryRegisterCommand(CmdGrade, new CommandInfo((_, _) =>
        {
            if (_windowOpen && _workspaceMode == 2) _windowOpen = false;
            else { _workspaceMode = 2; _windowOpen = true; }
        })
        {
            HelpMessage = "Open Helesthetic Studio directly in Camera & Color mode."
        });
    }

    private void OnOpenUi() => _windowOpen = true;
    private void OnOpenConfigUi()
    {
        _workspaceMode = 3;
        _windowOpen = true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        static void SafeDispose(IDisposable? d) { try { d?.Dispose(); } catch { } }

        try
        {
            if (_config != null)
            {
                PersistModuleStatesIfChanged();
                SaveConfig();
            }
        }
        catch { }

        if (_eventsSubscribed)
        {
            try
            {
                _pluginInterface.UiBuilder.DisableGposeUiHide = false;
                _pluginInterface.UiBuilder.DisableUserUiHide = false;
                _pluginInterface.UiBuilder.Draw -= OnDrawUi;
                _pluginInterface.UiBuilder.OpenMainUi -= OnOpenUi;
                _pluginInterface.UiBuilder.OpenConfigUi -= OnOpenConfigUi;
                _framework.Update -= OnFrameworkUpdate;
            }
            catch { }
            _eventsSubscribed = false;
        }

        foreach (string cmd in _registeredCommands)
        {
            try { _commandManager.RemoveHandler(cmd); } catch { }
        }
        _registeredCommands.Clear();

        SafeDispose(_bridgeLoader);
        SafeDispose(_iesManager);
        SafeDispose(_stackedDof);
        SafeDispose(_engineV2Ipc);
        SafeDispose(_stageIpc);
        SafeDispose(_vertPrevIpc);
        SafeDispose(_godRaysIpc);
        SafeDispose(_ssgiIpc);
        SafeDispose(_opticsIpc);
        SafeDispose(_colorIpc);
        SafeDispose(_lightIpc);
    }

    // ========================================================================
    //  PER-FRAME UNIFIED 5-CHANNEL ENGINE UPDATE
    // ========================================================================
    private void OnFrameworkUpdate(IFramework framework)
    {
        if (_disposed || _lightIpc == null || _colorIpc == null || _opticsIpc == null || _ssgiIpc == null || _godRaysIpc == null)
            return;

        try
        {
            OnFrameworkUpdateCore();
        }
        catch (Exception ex)
        {
            long nowMs = Environment.TickCount64;
            if (nowMs - _lastUpdateErrorLogMs >= 5000)
            {
                _lastUpdateErrorLogMs = nowMs;
                _log.Error(ex, "Unhandled exception in OnFrameworkUpdate.");
            }
        }
    }

    private void OnFrameworkUpdateCore()
    {
        if (_lightIpc == null || _colorIpc == null || _opticsIpc == null || _ssgiIpc == null || _godRaysIpc == null)
            return;

        bool inGpose = _clientState.IsGPosing;

        // GPose Enter / Exit Automation
        if (inGpose && !_wasInGpose)
        {
            if (_config.AutoOpenInGpose)
                _windowOpen = true;

            if (!string.IsNullOrWhiteSpace(_config.AutoLoadGposePreset) &&
                SafeShellHelper.TryResolveContainedPath(_scenePresetDir, $"{_config.AutoLoadGposePreset}.json", out string gposePath) &&
                File.Exists(gposePath))
            {
                LoadFullScenePreset(gposePath);
            }
        }
        else if (!inGpose && _wasInGpose)
        {
            if (_config.AutoCloseOnExitGpose)
                _windowOpen = false;
        }
        _wasInGpose = inGpose;

        // Poll status for all 6 bridge channels
        _lightStatus    = _lightIpc.PollStatus();
        _colorStatus    = _colorIpc.PollStatus();
        _opticsStatus   = _opticsIpc.PollStatus();
        _ssgiStatus     = _ssgiIpc.PollStatus();
        _godRaysStatus  = _godRaysIpc.PollStatus();
        _vertPrevStatus = _vertPrevIpc?.PollStatus() ?? ShaderConnectionStatus.BridgeNotInstalled;
        _stageStatus    = _stageIpc?.PollStatus() ?? ShaderConnectionStatus.BridgeNotInstalled;
        _engineV2Ipc?.PollStatus();

        // Detect completion of a 1-Click ReShade/GShade reload triggered from the plugin
        if (_reshadeReloadPending)
        {
            long nowMs = Environment.TickCount64;
            if (_godRaysIpc.ReloadCompletedCount != _reshadeReloadBaseline)
            {
                _reshadeReloadPending = false;
                _reshadeReloadNotice = "ReShade effects reloaded!";
                _reshadeReloadNoticeUntilMs = nowMs + 4000;
                if (_shaderInstaller != null && !string.IsNullOrWhiteSpace(_shaderInstaller.DetectedTargetDir))
                    _shaderInstaller.RefreshStatuses(_shaderInstaller.DetectedTargetDir);
            }
            else if (nowMs > _reshadeReloadDeadlineMs)
            {
                _reshadeReloadPending = false;
            }
        }

        // Optional Auto-Enable ReShade Shader when toggling a module ON
        if (_config.AutoEnableShadersOnToggle)
        {
            if (_studioState.BridgeActive && !_prevLightOn && _lightStatus == ShaderConnectionStatus.ShaderDisabled)
                _lightEnableReqSeq++;
            if (_ssgiState.Enabled && !_prevSsgiOn && _ssgiStatus == ShaderConnectionStatus.ShaderDisabled)
                _ssgiEnableReqSeq++;
            if (_godRaysState.Enabled && !_prevGodRaysOn && _godRaysStatus == ShaderConnectionStatus.ShaderDisabled)
                _godRaysEnableReqSeq++;
            if (_colorState.GradingEnabled && !_prevColorOn && _colorStatus == ColorConnectionStatus.ShaderDisabled)
                _colorEnableReqSeq++;
            if (_colorState.DoFEnabled && !_prevDofOn && _opticsStatus == ColorConnectionStatus.ShaderDisabled)
                _opticsEnableReqSeq++;
        }
        _prevLightOn   = _studioState.BridgeActive;
        _prevSsgiOn    = _ssgiState.Enabled;
        _prevGodRaysOn = _godRaysState.Enabled;
        _prevColorOn   = _colorState.GradingEnabled;
        _prevDofOn     = _colorState.DoFEnabled;

        PersistModuleStatesIfChanged();

        bool lightActive   = inGpose && _studioState.BridgeActive;
        bool colorActive   = _colorState.GradingEnabled && (!_colorState.RestrictToGposeOnly || inGpose);
        bool dofActive     = _colorState.DoFEnabled && (!_colorState.DoFGposeOnly || inGpose);
        bool ssgiActive    = _ssgiState.Enabled && (!_ssgiState.GposeOnly || inGpose);
        bool godRaysActive  = _godRaysState.Enabled && (!_godRaysState.GposeOnly || inGpose);
        bool vertPrevActive = _config.VerticalPreviewEnabled
                           && (!_config.VerticalPreviewGposeOnly || inGpose);
        bool stageActive    = _stageState.Enabled && (!_stageState.GposeOnly || inGpose) && _stageState.HasActiveProps();

        // Single 1x/frame FFXIVClientStructs 3D camera + target tracker update
        var opt = _colorState.ActiveLook.Optics;
        if (lightActive || dofActive || ssgiActive || godRaysActive || vertPrevActive || stageActive || _windowOpen)
            _cam.Update(_targetManager, _objectTable, opt.TargetHeadOffsetY);

        // --- Channel 1: StudioLight (GPose 20-Light World-Space Lighting) ---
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

        uint stackMode = _stackedDof?.Update(inGpose, dofActive, opt, _lastEffectiveFocalMm, _cam) ?? 0u;
        uint stackEpoch = _stackedDof?.Epoch ?? 0u;
        _opticsIpc.Publish(opt, dofActive, _lastEffectiveFocalMm, _lastEffectiveFocusUV, _colorState.DoFDebugMode, _opticsEnableReqSeq, stackMode, stackEpoch);

        // --- Channel 4: SSGI Studio (Live-FOV & Motion-Aware GI + AO) ---
        float liveFov = _cam.HasCamera ? _cam.FovDeg : _ssgiState.Settings.ManualFovDeg;
        float camMotion = _cam.HasCamera ? _cam.CameraMotionDelta : 1.0f;
        float ssgiDepthScale = _cam.NearPlane * _studioState.DepthScaleMultiplier;
        _ssgiIpc.Publish(
            _ssgiState,
            ssgiActive,
            inGpose,
            liveFov,
            camMotion,
            _studioState.SceneDimming,
            lightActive,
            _ssgiEnableReqSeq,
            ssgiDepthScale);

        // --- Channel 5: GodRays (3D Light/Anchor-Tracked Volumetric Shafts) ---
        PublishGodRaysChannel(godRaysActive);

        // --- Channel 6: Live 90° Rotated Vertical Previewer (enabled_in_screenshot = false) ---
        if (_vertPrevIpc != null)
        {
            int effRot = _verticalPreviewer.ResolveEffectiveRotationMode(_config, _cam);
            float targetAr = _verticalPreviewer.ComputeShaderTargetAspect(_config, effRot);
            _vertPrevIpc.Publish(
                vertPrevActive,
                targetAr,
                _config.VerticalPreviewOffsetX,
                _config.VerticalPreviewMaskOpacity,
                _config.VerticalPreviewBorderOpacity,
                _config.VerticalPreviewGuideOpacity,
                _config.VerticalPreviewScale,
                effRot,
                _config.VerticalPreviewGuideMode,
                _config.VerticalPreviewGuideScope,
                _vertPrevEnableReqSeq);
        }

        // --- Channel 7: Stage & 3D Prop/SDF Engine (Virtual Cyclorama & Future 3D Props/Mist) ---
        if (_stageIpc != null)
        {
            Vector3 subjFeet = _stageView.GetSubjectFeetWorld();
            float multiActorDepth = _stageView.GetMultiActorMaxViewDepth(subjFeet);
            _stageIpc.WriteFrame(_stageState, _studioState, _cam, subjFeet, inGpose, _studioState.PhotoModeHideGizmos, multiActorDepth);
        }

        // --- Channel 8: Engine v2.0 Telemetry & 1-Frame Render Pass Logger ---
        if (_engineV2Ipc != null)
        {
            uint activeMask = 0u;
            if (_studioState.BridgeActive) activeMask |= (1u << 0);
            if (_colorState.GradingEnabled && (!_colorState.RestrictToGposeOnly || inGpose)) activeMask |= (1u << 1);
            if (_colorState.DoFEnabled && (!_colorState.DoFGposeOnly || inGpose)) activeMask |= (1u << 2);
            if (_ssgiState.Enabled && (!_ssgiState.GposeOnly || inGpose)) activeMask |= (1u << 3);
            if (_godRaysState.Enabled && (!_godRaysState.GposeOnly || inGpose)) activeMask |= (1u << 4);
            if (vertPrevActive) activeMask |= (1u << 5);
            if (_stageState.Enabled) activeMask |= (1u << 6);
            uint featureFlags = 0u;
            if (_config.EnableNativePreUi) featureFlags |= EngineV2BridgeIpc.FeatureFlagPreUi;
            if (_config.EnableGBufferCapture) featureFlags |= EngineV2BridgeIpc.FeatureFlagGBuffer;
            if (_config.GBufferUseSecondaryMrt) featureFlags |= EngineV2BridgeIpc.FeatureFlagGBufferSecondary;
            _engineV2Ipc.PublishConfig(featureFlags, activeMask, _cam);
        }
    }

    private void PublishGodRaysChannel(bool godRaysActive)
    {
        if (_godRaysIpc == null) return;

        var s = _godRaysState.Settings;
        bool directionalMode = false;
        Vector2 effUv = new(s.LightPosX, s.LightPosY);
        float effFade = 1.0f;
        float lightDepth = 0f;
        bool visible = true;
        string trackLabel = "Screen 2D Source";

        if (s.SourceMode == 0)
        {
            // Mode 0: Directional Parallel Shafts (0° = Top, 45° = Top-Right, 315° = Top-Left)
            directionalMode = true;
            float rad = s.RayAngleDeg * (MathF.PI / 180f);
            effUv = new Vector2(MathF.Sin(rad), -MathF.Cos(rad));
            effFade = 1.0f;
            visible = true;
            trackLabel = $"Directional Parallel ({s.RayAngleDeg:F0}°)";
        }
        else if (s.SourceMode == 1)
        {
            // Mode 1: Screen Source (2D Pad & Viewport Drag)
            effUv = new Vector2(s.LightPosX, s.LightPosY);
            effFade = 1.0f;
            visible = true;
            trackLabel = "Screen 2D Source";
        }
        else if (s.SourceMode == 2)
        {
            // Mode 2: 3D World Gizmo
            if (!s.HasWorldPos && _cam.HasCamera)
            {
                s.WorldPos = _cam.CamLookAt + new Vector3(0f, 2.5f, 0f);
                s.HasWorldPos = true;
            }
            if (_cam.HasCamera && s.HasWorldPos)
            {
                visible = _cam.TryProjectWorldToScreenUV(s.WorldPos, out effUv, out effFade);
                trackLabel = visible ? "3D World Gizmo" : "3D World Gizmo (Behind Cam)";
                if (!visible)
                {
                    effFade = 0f;
                }
                else
                {
                    float lightViewZ = _cam.WorldToShaderView(s.WorldPos).Z;
                    float depthDenom = 1000f * MathF.Max(_cam.NearPlane * _studioState.DepthScaleMultiplier, 0.001f);
                    if (lightViewZ > 0.05f && float.IsFinite(lightViewZ))
                        lightDepth = Math.Clamp(lightViewZ / depthDenom, 0f, 1f);
                }
            }
            else
            {
                trackLabel = "3D World Gizmo (Waiting Cam)";
            }
        }
        else if (s.SourceMode == 3 && _studioState.Lights.Count > 0)
        {
            // Mode 3: Link Studio Light
            int idx = Math.Clamp(s.LinkedLightIndex, 0, _studioState.Lights.Count - 1);
            var l = _studioState.Lights[idx];
            if (_cam.HasCamera)
            {
                Vector3? sourceWorld3D = null;
                if (l.Type == 3)
                {
                    visible = _cam.TryProjectDirectionToScreenUV(l.WorldPos - l.WorldTarget, out effUv, out effFade);
                    trackLabel = $"Light #{idx + 1} (Dir)";
                }
                else if (l.Type == 4)
                {
                    Vector3 tubeCenter = 0.5f * (l.WorldPos + l.WorldTarget);
                    sourceWorld3D = tubeCenter;
                    visible = _cam.TryProjectWorldToScreenUV(tubeCenter, out effUv, out effFade);
                    trackLabel = $"Light #{idx + 1} ({l.Name})";
                }
                else if (l.Type == 6)
                {
                    sourceWorld3D = l.WorldMid;
                    visible = _cam.TryProjectWorldToScreenUV(l.WorldMid, out effUv, out effFade);
                    trackLabel = $"Light #{idx + 1} ({l.Name})";
                }
                else
                {
                    sourceWorld3D = l.WorldPos;
                    visible = _cam.TryProjectWorldToScreenUV(l.WorldPos, out effUv, out effFade);
                    trackLabel = $"Light #{idx + 1} ({l.Name})";
                }
                if (!visible)
                {
                    effFade = 0f;
                    trackLabel = $"Light #{idx + 1} (Behind Cam)";
                }
                else if (sourceWorld3D.HasValue)
                {
                    float lightViewZ = _cam.WorldToShaderView(sourceWorld3D.Value).Z;
                    float depthDenom = 1000f * MathF.Max(_cam.NearPlane * _studioState.DepthScaleMultiplier, 0.001f);
                    if (lightViewZ > 0.05f && float.IsFinite(lightViewZ))
                        lightDepth = Math.Clamp(lightViewZ / depthDenom, 0f, 1f);
                }
            }
            else
            {
                trackLabel = $"Light #{idx + 1} (Waiting Cam)";
            }
        }

        bool uses3D = s.SourceMode == 2 || (s.SourceMode == 3 && _studioState.Lights.Count > 0);
        float appliedFade = (uses3D && s.AutoFadeOffScreen) ? effFade : (visible ? 1.0f : 0.0f);
        float effIntensity = s.Intensity * appliedFade;

        _godRaysState.EffectiveUV = effUv;
        _godRaysState.EffectiveFade = appliedFade;
        _godRaysState.TrackingLabel = trackLabel;

        _godRaysIpc.Publish(_godRaysState, godRaysActive, directionalMode, effUv, effIntensity, _godRaysEnableReqSeq, _reshadeReloadReqSeq, lightDepth);
    }

    private void PublishStudioLightChannel(bool lightActive)
    {
        if (_lightIpc == null || _iesManager == null)
            return;

        if (!lightActive || !_cam.HasCamera)
        {
            _lightIpc.PublishStandby(_lightEnableReqSeq);
            return;
        }

        if (!_studioState.HasInitializedRig)
            _lightingView.SnapBuiltInPreset(0);

        _studioState.ClampSelection();
        _iesManager.SyncAndPublish(_studioState.Lights);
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

        int nextShadowSlot = 0;
        for (int i = 0; i < data.LightCount; i++)
        {
            var l = _studioState.Lights[i];
            int shadowSlot = -1;
            if (_studioState.IsLightEffectivelyEnabled(l) && l.CastShadow && nextShadowSlot < BridgeIpc.MaxShadowSlots)
                shadowSlot = nextShadowSlot++;
            data.SetLight(i, PackLight(l, shadowSlot));
        }

        _lightIpc.Publish(ref data);
    }

    private HSBridgeLightV4 PackLight(StudioLight l, int shadowSlot)
    {
        var vp = _cam.WorldToShaderView(l.WorldPos);
        var vt = _cam.WorldToShaderView(l.WorldTarget);
        float spotAngle    = l.SpotAngle;
        float spotSoftness = l.SpotSoftness;
        float extraParam   = 0f;

        if (l.Type == 3)
        {
            var dirWorld = l.WorldPos - l.WorldTarget;
            if (dirWorld.LengthSquared() < 1e-5f) dirWorld = Vector3.UnitY;
            vt = new Vector3(
                Vector3.Dot(dirWorld, _cam.CamRight),
                Vector3.Dot(dirWorld, _cam.CamUp),
                Vector3.Dot(dirWorld, _cam.CamForward));
        }
        else if (l.Type == 5)
        {
            // Ring Light: pass neon tube thickness in ExtraParam
            extraParam = Math.Clamp(l.TubeThickness, 0.012f, 0.35f);
        }
        else if (l.Type == 9)
        {
            // Spiral Light: lock starting phase strictly in 3D World Space so orbiting the camera
            // NEVER rotates/shifts the spiral turns! Pack (worldPhaseBin [0..4095] + tubeThickness [0.012..0.30]).
            var axisW = l.WorldTarget - l.WorldPos;
            axisW = axisW.LengthSquared() > 1e-6f ? Vector3.Normalize(axisW) : Vector3.UnitY;
            var refUpW = MathF.Abs(axisW.Y) < 0.95f ? Vector3.UnitY : Vector3.UnitX;
            var uWorld = Vector3.Normalize(Vector3.Cross(refUpW, axisW));
            var uVS = _cam.WorldToShaderView(l.WorldPos + uWorld) - vp;

            var axisVS = vt - vp;
            axisVS = axisVS.LengthSquared() > 1e-6f ? Vector3.Normalize(axisVS) : Vector3.UnitY;
            var refUpVS = MathF.Abs(axisVS.Y) < 0.95f ? Vector3.UnitY : Vector3.UnitX;
            var u0VS = Vector3.Normalize(Vector3.Cross(refUpVS, axisVS));
            var v0VS = Vector3.Cross(axisVS, u0VS);

            float phaseRad = MathF.Atan2(Vector3.Dot(uVS, v0VS), Vector3.Dot(uVS, u0VS));
            float twoPi = 2f * MathF.PI;
            float phaseNorm = ((phaseRad % twoPi) + twoPi) % twoPi / twoPi;
            float phaseBin = MathF.Floor(phaseNorm * 4096f);
            float tubeR = Math.Clamp(l.TubeThickness, 0.012f, 0.30f);
            extraParam = phaseBin + tubeR;
        }
        else if (l.Type == 7)
        {
            // Plane Light: lock rectangular orientation strictly in 3D World Space!
            // Compute world-space right axis (uWorld) from WorldPos->WorldTarget & Roll (l.SpotAngle),
            // transform into Shader View Space, and encode compensating view-space roll for HLSL BuildPlaneBasis().
            extraParam = Math.Clamp(l.PlaneHeight, 0.12f, 6.0f);

            StudioState.GetPlaneWorldBasis(l.WorldPos, l.WorldTarget, l.SpotAngle, out var uWorld, out _);
            var uVS = _cam.WorldToShaderView(l.WorldPos + uWorld) - vp;

            var planeNVS = vt - vp;
            planeNVS = planeNVS.LengthSquared() > 1e-6f ? Vector3.Normalize(planeNVS) : Vector3.UnitZ;
            var vsRefUp = MathF.Abs(planeNVS.Y) < 0.95f ? Vector3.UnitY : Vector3.UnitX;
            var u0VS = Vector3.Normalize(Vector3.Cross(vsRefUp, planeNVS));
            var v0VS = Vector3.Cross(planeNVS, u0VS);

            float ux = Vector3.Dot(uVS, u0VS);
            float uy = Vector3.Dot(uVS, v0VS);
            spotAngle = MathF.Atan2(uy, ux) * (180f / MathF.PI);
        }
        else if (l.Type == 6)
        {
            // 3D Curved Spline Light: encode WorldMid in exact View-Space cylindrical coordinates around P0 -> P2
            var vm = _cam.WorldToShaderView(l.WorldMid);
            var chord = vt - vp;
            float chordLen = chord.Length();
            var dir = chordLen > 1e-4f ? chord / chordLen : Vector3.UnitX;
            var refUp = MathF.Abs(dir.Y) < 0.95f ? Vector3.UnitY : Vector3.UnitX;
            var u = Vector3.Normalize(Vector3.Cross(refUp, dir));
            var v = Vector3.Cross(dir, u);
            var d = vm - 0.5f * (vp + vt);

            spotAngle    = Vector3.Dot(d, dir);              // along-chord offset
            float bx     = Vector3.Dot(d, u);
            float by     = Vector3.Dot(d, v);
            spotSoftness = MathF.Sqrt(bx * bx + by * by);    // perpendicular bend radius
            extraParam   = MathF.Atan2(by, bx);              // cylindrical roll angle (radians)
        }

        return new HSBridgeLightV4
        {
            Enabled = _studioState.IsLightEffectivelyEnabled(l) ? 1 : 0,
            Type = l.Type,
            Gobo = l.Gobo,
            CastShadow = shadowSlot, // -1 = No Shadow, 0..7 = Dynamic Shadow Channel
            ViewPosX = vp.X, ViewPosY = vp.Y, ViewPosZ = vp.Z,
            Intensity = l.Intensity,
            ViewTargetX = vt.X, ViewTargetY = vt.Y, ViewTargetZ = vt.Z,
            Size = l.Size,
            ColorR = l.Tint.X, ColorG = l.Tint.Y, ColorB = l.Tint.Z,
            Kelvin = l.Kelvin,
            Range = l.Range,
            SpotAngle = spotAngle,
            SpotSoftness = spotSoftness,
            VisibleGlow = ((l.Type >= 4 && l.Type <= 7) || l.Type == 9) ? Math.Clamp(l.VisibleGlow, 0f, 5f) : 0f,
            ShadowStrength = l.ShadowStrength,
            ShadowSoftness = l.ShadowSoftness,
            WrapSoftness = l.WrapSoftness,
            ExtraParam = extraParam,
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
                + l.WorldTarget.X * 0.9f + l.WorldTarget.Y * 1.1f + l.WorldTarget.Z * 1.7f
                + l.WorldMid.X * 2.1f + l.WorldMid.Y * 2.3f + l.WorldMid.Z * 2.9f
                + l.Size * 5.1f + l.PlaneHeight * 4.3f + l.SpotAngle * 2.9f + l.SpotSoftness * 3.1f
                + l.Type * 11f + l.Gobo * 3.7f
                + l.ShadowStrength * 13.3f + l.ShadowSoftness * 17.7f) * k * en;
        }
        return h;
    }

    // ========================================================================
    //  UNIFIED STUDIO UI SHELL (HUB + PERSISTENT MODE SWITCHER)
    // ========================================================================
    private void OnDrawUi()
    {
        if (_disposed || _bridgeLoader == null || _shaderInstaller == null ||
            _lightIpc == null || _colorIpc == null || _opticsIpc == null || _ssgiIpc == null || _godRaysIpc == null)
            return;

        // Fallback ImGui Vertical Previewer overlay (only draws when Helesthetic_VerticalPreview.fx is NOT live;
        // when the GPU shader IS live, it renders true 90° rotated video + native enabled_in_screenshot = false)
        try
        {
            bool gpuVertPrevLive = _vertPrevStatus == ShaderConnectionStatus.ShaderEnabled && (_vertPrevIpc?.HasUniforms ?? false);
            _verticalPreviewer.DrawFallbackOverlay(_config, _clientState.IsGPosing, false, gpuVertPrevLive);
        }
        catch (Exception ex)
        {
            LogDrawException(ex);
        }

        // Draw 3D ImGuizmo when active in GPose (automatically switches between Lighting & Stage 3D props,
        // including when both modules are open side-by-side via Pop-Out Multi-Window!)
        try
        {
            bool lightingVisible = (_windowOpen && _workspaceMode == 1 && !_popoutLighting) || _popoutLighting;
            bool stageVisible    = (_windowOpen && _workspaceMode == 4 && !_popoutStage)    || _popoutStage;
            bool useStageGizmo   = stageVisible && (!lightingVisible || _lastFocusedGizmoWorkspace == 4);

            if (useStageGizmo)
            {
                _stageView.DrawViewportGizmo(_config.SnapRotation45, _config.GizmoScale);
            }
            else
            {
                bool hideGizmoForTab = _config.AutoHideGizmosOutsideLighting && !lightingVisible;
                _lightingView.DrawViewportImGuizmo(_config.GizmoScale, hideGizmoForTab, lightingVisible, _config.SnapRotation45);
            }
        }
        catch (Exception ex)
        {
            LogDrawException(ex);
        }

        if (_windowOpen)
        {
            using var theme = StudioTheme.Push(_workspaceMode, _config.WindowBgAlpha);

            ImGui.SetNextWindowSizeConstraints(new Vector2(460, 420), new Vector2(1400, 1400));
            ImGui.SetNextWindowSize(new Vector2(580, 790), ImGuiCond.FirstUseEver);
            var winFlags = ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
            bool open = ImGui.Begin("Helesthetic Studio v1.3.2###HelestheticStudio", ref _windowOpen, winFlags);
            try
            {
                if (open)
                {
                    StudioTheme.DrawWindowGlassChrome(_workspaceMode);

                    // Persistent Top Mode Switcher (always locked at very top!)
                    bool lightLive = _lightingView.GetLightVisualState()   == StudioIconButtons.ToggleVisualState.Active
                                  || _lightingView.GetSsgiVisualState()    == StudioIconButtons.ToggleVisualState.Active
                                  || _lightingView.GetGodRaysVisualState() == StudioIconButtons.ToggleVisualState.Active;
                    bool colorLive = _colorView.GetColorVisualState() == StudioIconButtons.ToggleVisualState.Active
                                  || _colorView.GetDofVisualState()   == StudioIconButtons.ToggleVisualState.Active;
                    bool stageLive = _stageView.GetStageVisualState() == StudioIconButtons.ToggleVisualState.Active
                                  && _stageState.HasActiveProps();

                    int prevMode = _workspaceMode;
                    _workspaceMode = StudioIconButtons.DrawWorkspaceSwitcher(_workspaceMode, lightLive, colorLive, stageLive);
                    if (_workspaceMode != prevMode && (_workspaceMode <= 2 || _workspaceMode == 4))
                    {
                        _config.LastWorkspaceMode = _workspaceMode;
                        if (_config.StartupWorkspace == 3) SaveConfig();
                    }
                    ImGui.Spacing();

                    switch (_workspaceMode)
                    {
                        case 0:
                            DrawStudioHub();
                            break;
                        case 1:
                            if (_popoutLighting)
                            {
                                DrawPoppedOutPlaceholder("Lighting & GI", () => { _popoutLighting = false; _lastFocusedGizmoWorkspace = 1; });
                            }
                            else
                            {
                                if (ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows))
                                    _lastFocusedGizmoWorkspace = 1;
                                _lightingView.DrawWorkspace(
                                    DrawUnifiedBridgeStatusBar,
                                    DrawVerticalPreviewToolbarButton,
                                    _godRaysStatus,
                                    _godRaysIpc.HasUniforms,
                                    s => DrawPopoutToolbarButton("##pop_light_dock", false, s, () => { _popoutLighting = true; _lastFocusedGizmoWorkspace = 1; }),
                                    _config.SnapRotation45);
                            }
                            break;
                        case 4:
                            if (_popoutStage)
                            {
                                DrawPoppedOutPlaceholder("Stage & 3D", () => { _popoutStage = false; _lastFocusedGizmoWorkspace = 4; });
                            }
                            else
                            {
                                if (ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows))
                                    _lastFocusedGizmoWorkspace = 4;
                                _stageView.DrawWorkspace(
                                    DrawUnifiedBridgeStatusBar,
                                    DrawVerticalPreviewToolbarButton,
                                    _stageStatus,
                                    s => DrawPopoutToolbarButton("##pop_stage_dock", false, s, () => { _popoutStage = true; _lastFocusedGizmoWorkspace = 4; }),
                                    _config.SnapRotation45);
                            }
                            break;
                        case 2:
                            if (_popoutColor)
                            {
                                DrawPoppedOutPlaceholder("Camera & Color", () => _popoutColor = false);
                            }
                            else
                            {
                                _colorView.DrawWorkspace(
                                    DrawUnifiedBridgeStatusBar,
                                    DrawVerticalPreviewToolbarButton,
                                    _lastEffectiveFocalMm,
                                    s => DrawPopoutToolbarButton("##pop_color_dock", false, s, () => _popoutColor = true));
                            }
                            break;
                        case 3:
                            uint bridgeVer = GetActiveBridgeVersion();
                            long nowSettingsMs = Environment.TickCount64;
                            bool canReloadNow = bridgeVer >= 10301u && nowSettingsMs >= _reshadeReloadCooldownUntilMs;
                            string reloadNote = nowSettingsMs < _reshadeReloadNoticeUntilMs ? _reshadeReloadNotice : string.Empty;
                            _settingsView.DrawWorkspace(
                                _config,
                                SaveConfig,
                                ApplyRuntimeUiSettings,
                                ApplyModuleDefaultsNow,
                                DrawUnifiedBridgeStatusBar,
                                () =>
                                {
                                    _lightEnableReqSeq++;
                                    _colorEnableReqSeq++;
                                    _opticsEnableReqSeq++;
                                    _ssgiEnableReqSeq++;
                                    _godRaysEnableReqSeq++;
                                    _stageIpc?.RequestEnable();
                                },
                                TriggerReshadeReload,
                                canReloadNow,
                                _reshadeReloadPending,
                                reloadNote,
                                _cam,
                                _bridgeLoader,
                                _shaderInstaller,
                                _verticalPreviewer,
                                bridgeVer,
                                _lightStatus,
                                _colorStatus,
                                _opticsStatus,
                                _ssgiStatus,
                                _godRaysStatus,
                                _godRaysIpc.HasUniforms,
                                _vertPrevStatus,
                                () => _vertPrevEnableReqSeq++,
                                _sceneFiles,
                                _configRoot,
                                _scenePresetDir,
                                _lightPresetDir,
                                _colorPresetDir,
                                _engineV2Ipc);
                            break;
                    }
                }
            }
            catch (Exception ex)
            {
                LogDrawException(ex);
            }
            finally
            {
                ImGui.End();
            }
        }

        // Independent Pop-Out Module Windows (stay open even if main Hub window is closed!)
        if (_popoutLighting)
        {
            DrawPopoutModuleWindow(1, "Lighting & GI", ref _popoutLighting, new Vector2(540, 760), () =>
                _lightingView.DrawWorkspace(
                    DrawUnifiedBridgeStatusBar,
                    DrawVerticalPreviewToolbarButton,
                    _godRaysStatus,
                    _godRaysIpc.HasUniforms,
                    s => DrawPopoutToolbarButton("##pop_light_float", true, s, () => _popoutLighting = false),
                    _config.SnapRotation45));
        }

        if (_popoutStage)
        {
            DrawPopoutModuleWindow(4, "Stage & 3D", ref _popoutStage, new Vector2(490, 720), () =>
                _stageView.DrawWorkspace(
                    DrawUnifiedBridgeStatusBar,
                    DrawVerticalPreviewToolbarButton,
                    _stageStatus,
                    s => DrawPopoutToolbarButton("##pop_stage_float", true, s, () => _popoutStage = false),
                    _config.SnapRotation45));
        }

        if (_popoutColor)
        {
            DrawPopoutModuleWindow(2, "Camera & Color", ref _popoutColor, new Vector2(520, 740), () =>
                _colorView.DrawWorkspace(
                    DrawUnifiedBridgeStatusBar,
                    DrawVerticalPreviewToolbarButton,
                    _lastEffectiveFocalMm,
                    s => DrawPopoutToolbarButton("##pop_color_float", true, s, () => _popoutColor = false)));
        }
    }

    private void DrawPopoutModuleWindow(int mode, string title, ref bool openFlag, Vector2 defaultSize, Action drawBody)
    {
        using var theme = StudioTheme.Push(mode, _config.WindowBgAlpha);
        ImGui.SetNextWindowSizeConstraints(new Vector2(420, 380), new Vector2(1400, 1400));
        ImGui.SetNextWindowSize(defaultSize, ImGuiCond.FirstUseEver);
        var winFlags = ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
        bool open = ImGui.Begin($"Helesthetic — {title}###HelestheticPopout_{mode}", ref openFlag, winFlags);
        try
        {
            if (open)
            {
                StudioTheme.DrawWindowGlassChrome(mode);
                if ((mode == 1 || mode == 4) && ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows))
                    _lastFocusedGizmoWorkspace = mode;
                drawBody();
            }
        }
        catch (Exception ex)
        {
            LogDrawException(ex);
        }
        finally
        {
            ImGui.End();
        }
    }

    private static void DrawPopoutToolbarButton(string id, bool isPoppedOut, Vector2 size, Action onToggle)
    {
        string tip = isPoppedOut
            ? "Dock Back into Main Window\nReturns this module to the main Helesthetic Studio window."
            : "Pop Out to Separate Window\nOpens this module in its own floating window for multi-window editing.";
        if (StudioIconButtons.DrawToolPopoutButton(id, isPoppedOut, size, tip))
            onToggle();
    }

    private static void DrawPoppedOutPlaceholder(string moduleName, Action onDock)
    {
        ImGui.Spacing();
        ImGui.Spacing();
        ImGui.TextColored(new Vector4(0.35f, 0.88f, 1.00f, 1f), $"{moduleName} is currently popped out in its own window.");
        ImGui.TextDisabled("You can work side-by-side with other modules (e.g. Lighting & GI + Stage & 3D).");
        ImGui.Spacing();
        if (ImGui.Button($"Dock {moduleName} Back Here##dock_{moduleName}", new Vector2(220f, 30f)))
            onDock();
    }

    private void LogDrawException(Exception ex)
    {
        long nowMs = Environment.TickCount64;
        if (nowMs - _lastDrawErrorLogMs >= 5000)
        {
            _lastDrawErrorLogMs = nowMs;
            _log.Error(ex, "Unhandled exception in OnDrawUi.");
        }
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
            const float gap = 8f;
            float cardW = MathF.Max(136f, MathF.Floor((availW - gap * 2f) / 3f));
            const float cardH = 168f;

            bool lightAnyLive = _lightingView.GetLightVisualState()   == StudioIconButtons.ToggleVisualState.Active
                             || _lightingView.GetSsgiVisualState()    == StudioIconButtons.ToggleVisualState.Active
                             || _lightingView.GetGodRaysVisualState() == StudioIconButtons.ToggleVisualState.Active;
            bool stageAnyLive = _stageView.GetStageVisualState() == StudioIconButtons.ToggleVisualState.Active
                             && _stageState.HasActiveProps();
            bool colorAnyLive = _colorView.GetColorVisualState() == StudioIconButtons.ToggleVisualState.Active
                             || _colorView.GetDofVisualState()   == StudioIconButtons.ToggleVisualState.Active;

            const float hubIconH = 34f;

            // Card 1: Lighting & GI
            ImGui.BeginGroup();
            if (StudioIconButtons.DrawHubModuleCard(
                "##hub_card_lighting",
                new Vector2(cardW, cardH),
                0,
                "LIGHTING & GI",
                "World-Space Studio",
                string.Empty,
                string.Empty,
                lightAnyLive,
                new Vector4(1.00f, 0.78f, 0.28f, 1f)))
            {
                _workspaceMode = 1;
            }

            ImGui.Spacing();
            float lightBtnW = MathF.Floor((cardW - 8f) / 3f);
            Vector2 lightBtnSize = new(lightBtnW, hubIconH);

            var lightState = _lightingView.GetLightVisualState();
            string lightTip = lightState switch
            {
                StudioIconButtons.ToggleVisualState.Active  => "Studio Lighting: ON (LIVE GPose)\nClick to disable.",
                StudioIconButtons.ToggleVisualState.Standby => "Studio Lighting: STANDBY (GPose Only)\nEnter /gpose to render Studio Lights.",
                _                                           => "Studio Lighting: OFF\nClick to enable 20-Light Studio Lighting.",
            };
            if (StudioIconButtons.DrawLightToggleButton("##hub_tog_light", lightState, lightBtnSize, lightTip))
            {
                _studioState.BridgeActive = !_studioState.BridgeActive;
                if (_studioState.BridgeActive && !_studioState.HasInitializedRig && _cam.HasCamera)
                    _lightingView.SnapBuiltInPreset(0);
            }

            ImGui.SameLine(0, 4);
            var ssgiState = _lightingView.GetSsgiVisualState();
            string ssgiTip = ssgiState switch
            {
                StudioIconButtons.ToggleVisualState.Active  => "SSGI & AO: ON (LIVE)\nClick to disable.",
                StudioIconButtons.ToggleVisualState.Standby => "SSGI & AO: STANDBY (GPose Only)\nClick to disable.",
                _                                           => "SSGI & AO: OFF\nClick to enable Live-FOV Global Illumination.",
            };
            if (StudioIconButtons.DrawSsgiToggleButton("##hub_tog_ssgi", ssgiState, lightBtnSize, ssgiTip))
                _ssgiState.Enabled = !_ssgiState.Enabled;

            ImGui.SameLine(0, 4);
            var raysState = _lightingView.GetGodRaysVisualState();
            string raysTip = raysState switch
            {
                StudioIconButtons.ToggleVisualState.Active  => "GodRays: ON (LIVE)\nClick to disable.",
                StudioIconButtons.ToggleVisualState.Standby => "GodRays: STANDBY (GPose Only)\nClick to disable.",
                _                                           => "GodRays: OFF\nClick to enable Volumetric GodRays.",
            };
            if (StudioIconButtons.DrawGodRaysToggleButton("##hub_tog_rays", raysState, lightBtnSize, raysTip))
                _godRaysState.Enabled = !_godRaysState.Enabled;
            ImGui.EndGroup();

            ImGui.SameLine(0, gap);

            // Card 2: Stage & 3D
            ImGui.BeginGroup();
            if (StudioIconButtons.DrawHubModuleCard(
                "##hub_card_stage",
                new Vector2(cardW, cardH),
                2,
                "STAGE & 3D",
                "Virtual Studio Stage",
                string.Empty,
                string.Empty,
                stageAnyLive,
                new Vector4(0.30f, 0.85f, 1.00f, 1f)))
            {
                _workspaceMode = 4;
            }

            ImGui.Spacing();
            Vector2 stageBtnSize = new(cardW, hubIconH);

            var stageState = _stageView.GetStageVisualState();
            string stageTip = stageState switch
            {
                StudioIconButtons.ToggleVisualState.Active  => "Stage & 3D: ON (LIVE)\nClick to disable Virtual Cyclorama & 3D Props.",
                StudioIconButtons.ToggleVisualState.Standby => "Stage & 3D: STANDBY (GPose Only)\nEnter /gpose to render 3D Stage.",
                _                                           => "Stage & 3D: OFF\nClick to enable 3D Virtual Cyclorama & Props.",
            };
            if (StudioIconButtons.DrawStageToggleButton("##hub_tog_stage", stageState, stageBtnSize, stageTip))
                _stageState.Enabled = !_stageState.Enabled;
            ImGui.EndGroup();

            ImGui.SameLine(0, gap);

            // Card 3: Camera & Color
            ImGui.BeginGroup();
            if (StudioIconButtons.DrawHubModuleCard(
                "##hub_card_color",
                new Vector2(cardW, cardH),
                1,
                "CAMERA & COLOR",
                "Color & Lens Optics",
                string.Empty,
                string.Empty,
                colorAnyLive,
                new Vector4(0.28f, 0.92f, 0.62f, 1f)))
            {
                _workspaceMode = 2;
            }

            ImGui.Spacing();
            float colorBtnW = MathF.Floor((cardW - 4f) * 0.5f);
            Vector2 colorBtnSize = new(colorBtnW, hubIconH);

            var colorState = _colorView.GetColorVisualState();
            string colorTip = colorState switch
            {
                StudioIconButtons.ToggleVisualState.Active  => "Color Grading: ON (LIVE)\nClick to disable.",
                StudioIconButtons.ToggleVisualState.Standby => "Color Grading: STANDBY (GPose Only)\nClick to disable.",
                _                                           => "Color Grading: OFF\nClick to enable RGB Color Studio.",
            };
            if (StudioIconButtons.DrawRgbGradingButton("##hub_tog_color", colorState, colorBtnSize, colorTip))
                _colorState.GradingEnabled = !_colorState.GradingEnabled;

            ImGui.SameLine(0, 4);
            var dofState = _colorView.GetDofVisualState();
            string dofTip = dofState switch
            {
                StudioIconButtons.ToggleVisualState.Active  => "Lens DoF & Eye-AF: ON (LIVE)\nClick to disable.",
                StudioIconButtons.ToggleVisualState.Standby => "Lens DoF & Eye-AF: STANDBY (GPose Only)\nClick to disable.",
                _                                           => "Lens DoF & Eye-AF: OFF\nClick to enable Camera Optics DoF.",
            };
            if (StudioIconButtons.DrawCameraDofButton("##hub_tog_dof", dofState, colorBtnSize, dofTip))
                _colorState.DoFEnabled = !_colorState.DoFEnabled;
            ImGui.EndGroup();

            if (_popoutLighting || _popoutStage || _popoutColor)
            {
                ImGui.Spacing();
                ImGui.TextColored(new Vector4(0.35f, 0.88f, 1.00f, 1f), "Multi-Window Pop-Out Active:");
                ImGui.SameLine(0, 8);
                if (ImGui.SmallButton("Dock All Pop-Out Windows##hub_dock_all"))
                {
                    _popoutLighting = false;
                    _popoutStage = false;
                    _popoutColor = false;
                }
            }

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
            if (!SafeShellHelper.TryOpenDirectory(_scenePresetDir, createIfMissing: true, out string err))
                _sceneToast = $"Could not open folder: {err}";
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
        {
            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.45f, 0.85f, 1f, 1f));
            ImGui.TextUnformatted(_sceneToast);
            ImGui.PopStyleColor();
        }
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
            DrawWrappedBullet("All 5 modules (Light, SSGI, GodRays, DoF, Color) run live together! Switch workspaces anytime using the top bar.");
            DrawWrappedBullet("If any shader shows amber (OFF) in the top status bar, simply click it for 1-Click Enable in ReShade. Use the circular Reload pill (or Shift+Click for Full Reload) to refresh shaders without opening the ReShade overlay.");

            ImGui.Spacing();
            ImGui.TextColored(hdrCol, "2. Lighting & GI Tips (GPose Studio)");
            DrawWrappedBullet("Spawn Lights from Camera PoV: Keep Spawn Anchor on 'Camera Focus (Brio/Ktisis)' — new lights always spawn facing from your current camera (works with Ktisis Camera #2!).");
            DrawWrappedBullet("Moved your camera to the other side? Click the crosshair 'Align to Camera' icon to swing your whole rig to face the new angle.");
            DrawWrappedBullet("Photo Mode (Eye Icon): Click to hide all 3D light gizmos & wireframes cleanly right before taking your screenshot.");
            DrawWrappedBullet("SSGI & Darkroom: SSGI syncs live to your camera FOV & motion (zero ghosting) and automatically dims outdoor sky bounce when Darkroom is active.");
            DrawWrappedBullet("Volumetric GodRays: Pick Directional Angle (Compass Dial for parallel shafts), Screen 2D Pad + Viewport Drag, 3D World Gizmo, or Link Studio Light.");

            ImGui.Spacing();
            ImGui.TextColored(hdrCol, "3. Camera, Lens DoF & Color Grading Tips");
            DrawWrappedBullet("Camera ISP vs Starter Looks: Picking a Camera ISP profile changes color science ONLY (your custom DoF stays safe). Picking a Starter Look in Presets loads the full calibrated grade + signature lens!");
            DrawWrappedBullet("True 3D Head-Bone Eye-AF: Automatically locks onto your character's real 3D face bone (j_kao) in any race, emote, sitting/lying pose, or Ktisis/Brio pose.");
            DrawWrappedBullet("Right-Click Reset: Hover any Tone, Color Wheel, Vibrance/Sat, or Selective HSL box (or band name) and Right-Click to reset cleanly to 0 (with full Undo support!).");
            DrawWrappedBullet("Split-Screen Wipe: Left-click cycles Off -> Vertical -> Horizontal -> Diagonal; Right-click turns it Off immediately.");

            ImGui.Spacing();
            ImGui.TextColored(tipCol, "4. Performance & Mixing with iMMERSE / GShade Shaders");
            DrawWrappedBullet("Leave 'SSGI GPose' and 'DoF GPose' checked to keep 0% GPU cost during Gameplay — they activate automatically the moment you enter /gpose!");
            DrawWrappedBullet("Mix & Match Friendly: You can freely pair Helesthetic core shaders with iMMERSE or GShade shaders! Recommended ReShade order (top -> bottom): Launchpad -> RTGI/MXAO (or Helesthetic SSGI) -> Helesthetic StudioLight -> DoF -> Bloom & Color Grading -> AA / KeepUI.");
            DrawWrappedBullet("Tip: Click the Gear icon in the top-right bar to configure Auto-Open in GPose, Window Opacity, 3D Gizmo Scale, and Persistent Defaults.");
        }
        ImGui.EndChild();
    }

    private static void DrawHubPatchNotes()
    {
        Vector4 verCol = new(1.00f, 0.80f, 0.30f, 1f);
        Vector4 subCol = new(0.32f, 0.94f, 0.62f, 1f);

        if (ImGui.BeginChild("HubPatchNotesChild", Vector2.Zero, true))
        {
            ImGui.TextColored(verCol, "v1.3.2 — Razor-Clean Neon Backlights, Smooth Zoom-Out Shadows & Synced 3D Trackball");
            DrawWrappedBullet("Crisp Backlight Silhouettes & Fine Hair Protection: Placing a glowing Plane Light or 3D Neon behind your character no longer leaves a foggy white haze around shoulders, arms, or fine 1-pixel hair tips and ear fur.");
            DrawWrappedBullet("Silky Shadows at Any Zoom: Wide and full-body shots now keep arm and body shadows just as smooth as close-up portraits, including full-resolution shadow setups — and rotating Plane Lights or Spotlights immediately clears old shadow trails.");
            DrawWrappedBullet("True Round Bokeh & Ultra 192-Sample DoF: Setting Aperture Blades to 0 now gives genuine circular bokeh instead of triangles, background neon no longer bleeds onto sharp subjects, and Bokeh Samples can now go up to 192 for ultra-creamy final screenshots.");
            DrawWrappedBullet("Cleaner Indoor GodRays, SSGI & True HDR Color Grading: 3D-linked GodRays respect foreground subjects cleanly even inside indoor studios, SSGI keeps silhouettes free of bright backdrop bleed, and Filmic Tonemapping (AgX / ACES / Neutral) now preserves rich highlight roll-off before Curves — with 4K-consistent Clarity and Halation.");
            DrawWrappedBullet("1:1 Live-Synced 3D Trackball, True World Angles & 45° Snap: The UI Trackball rings now match your live GPose camera angle and Viewport Gizmo identically (complete with a golden aim needle), Rotation inputs always show each light's real 3D tilt right from spawn, and the new 45° pill (or holding Ctrl while dragging) cleanly snaps angles to 0°/45°/90°/135°/180° — while the 90-degree Vertical Previewer uses supersampling to eliminate hair shimmering.");

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            ImGui.TextColored(subCol, "v1.3.1 — Upright Vertical Previewer, Cleaner Hub Icons & Smoother Shader Setup");
            DrawWrappedBullet("Live Upright Vertical Previewer: Roll your GPose camera 90 degrees for portrait shots without tilting your head! Just toggle the new portrait frame icon beside Reset (Right-Click it to pick 9:16, 4:5, 1:1, Rule of Thirds, or side dimming). It reads your camera roll automatically and always stays invisible in your final screenshots.");
            DrawWrappedBullet("Cleaner Hub Quick Toggles: Replaced the cramped text pills under the Studio Hub cards with the same crisp vector icon buttons used inside the workspaces.");
            DrawWrappedBullet("1-Click Master Base Presets Included: Helesthetic_Studio_Master_GPose.ini and Gameplay.ini are now bundled inside the plugin with all 6 core shaders pre-sorted in the right ReShade order — no manual dragging required.");
            DrawWrappedBullet("Works Smoothly in Program Files Too: If your FFXIV or ReShade shaders live inside a Windows-protected folder like Program Files (x86), clicking Install / Update Core Shaders or Base Presets now politely asks for Windows permission once instead of failing — plus Open Bundled buttons and properly wrapped status messages.");

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            ImGui.TextColored(subCol, "v1.3.0 — Glass UI, Volumetric GodRays, Smart Fast Reload & Shader Versioning");
            DrawWrappedBullet("Glass / Soft Accent UI Overhaul: Frosted dark glass chrome, unified status bar pills, crisp vector icon toggles, and responsive full-width slider overlays across all workspaces.");
            DrawWrappedBullet("New Volumetric GodRays Module (Bridge Channel 5): Dual-mode Helesthetic_GodRays.fx (v1.2.0) with NaN-safe passthrough and 4 intuitive source modes — Directional Angle (Compass Dial for parallel shafts), Screen 2D Pad + Viewport Drag, 3D World ImGuizmo, and Link Studio Light (including Tube/Spline centers).");
            DrawWrappedBullet("1-Click Smart Fast Reload (Bridge v1.3.2): Reload ReShade / GShade directly from the status bar or Settings without opening the ReShade overlay. Scoped per-effect reload preserves the shader cache for 100+ other shaders (< 1-2s); hold Shift+Click for a Full Reload.");
            DrawWrappedBullet("Guided Shader Setup & GShade Safety: Displays live @version tags for all 5 core shaders, blocks accidental installs into GShade's managed gshade-shaders folder, prioritizes GShade Custom Shaders\\Shaders, and detects duplicate .fx files with 1-click folder links.");
            DrawWrappedBullet("ReShade 6.0+ Compatibility: Built against ReShade Add-on API v10 (supports ReShade 6.0 through 6.7+ and GShade-on-ReShade-6).");

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            ImGui.TextColored(subCol, "v1.2.0 — Zero-Step Embedded Bridge, Guided Shader Setup & Reliability/Security Hardening");
            DrawWrappedBullet("Zero-Step Embedded ReShade Bridge: Automatically shadow-loads the bundled HelestheticStudioBridge.addon64 directly from the plugin folder — no manual copy to game\\ and no game restarts required on future updates (requires ReShade 6.0+ with full add-on support).");
            DrawWrappedBullet("Opt-In Guided Shader Setup (Settings): Automatically detects EffectSearchPaths from ReShade.ini, tracks SHA-256 hashes, uses atomic file replacement, and never overwrites user-modified shaders unless explicitly forced.");
            DrawWrappedBullet("Upgraded IPC v1.2.0 (Per-PID + Lock-Free Seqlock): Full multi-client FFXIV isolation, tear-free shared memory snapshots across all 4 channels + IES LUT, and strict GPU loop/float clamping inside the native bridge.");
            DrawWrappedBullet("Reliability & Security Hardening: Safe render-thread callback draining & swapchain runtime tracking, stricter Havok skeleton pointer validation, 60-frame IPC retry throttling, IPluginLog diagnostics, safe folder launcher (supports spaces in paths), and hardened .ies/JSON preset validation.");

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            ImGui.TextColored(subCol, "v1.1.0 — 20 Lights, Plane & .IES Import, Spline/Tube/Ring, 3D Trackball & Settings");
            DrawWrappedBullet("Upgraded to 20 World-Space Studio Lights with 8 Dynamic Shadow Slots (zero extra VRAM or GPU overhead when using fewer lights!).");
            DrawWrappedBullet("3D Software-Style Viewport & Trackball Controls: Click numbered light badges (1-20) on screen (Shift+Click for Group), full Move / Rotate / Scale 3D ImGuizmo, plus Ktisis-style 3D Rotation Trackball with selectable X/Y/Z axis rings & RGB Pos/Rot/Scale inputs!");
            DrawWrappedBullet("New V-Ray Style Light Types: Plane Light (oriented W x H rectangular softbox + rectangular catchlights), IES Photometric Light (real IESNA LM-63 .ies file import + 6 built-in studio profiles + live polar curve preview!), Tube Light, Ring Light & Curved Spline Light (Arch / S-Curve / Closed Halo Loop).");
            DrawWrappedBullet("Visible 3D Neon Glow: Depth-occluded glowing neon tubes, rings, curved splines & rectangular panels right inside GPose (requires Bridge v1.1.0 + Helesthetic_StudioLight.fx v1.5.0).");
            DrawWrappedBullet("New Quick Rigs: Dual Neon Tubes (Amber + Cyan) and Beauty Ring + Spline Halo.");
            DrawWrappedBullet("Added dedicated Settings workspace (Gear icon in top bar & Dalamud Plugin Settings) with persistent saved config: GPose Auto-Open/Close, Auto-Load Full Scenes, Window Opacity, 3D ImGuizmo Scale, Default Guards & Live Quad-Channel Telemetry.");
            DrawWrappedBullet("Added official Helesthetic Studio Dalamud icon and streamlined Plugin Installer description.");

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            ImGui.TextColored(subCol, "v1.0.1 — UI Polish & Built-In Studio Guide");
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

    // ========================================================================
    //  UNIFIED 5-CHANNEL BRIDGE STATUS BAR (UNIFORM STUDIO GREEN)
    // ========================================================================
    private void DrawUnifiedBridgeStatusBar()
    {
        if (_bridgeLoader == null || _shaderInstaller == null ||
            _lightIpc == null || _colorIpc == null || _opticsIpc == null || _ssgiIpc == null || _godRaysIpc == null)
            return;

        bool bridgeFound = _lightStatus   != ShaderConnectionStatus.BridgeNotInstalled ||
                           _colorStatus   != ColorConnectionStatus.BridgeNotInstalled ||
                           _opticsStatus  != ColorConnectionStatus.BridgeNotInstalled ||
                           _ssgiStatus    != ShaderConnectionStatus.BridgeNotInstalled ||
                           _godRaysStatus != ShaderConnectionStatus.BridgeNotInstalled;

        if (!bridgeFound)
        {
            Vector4 warnCol = _bridgeLoader.State is BridgeHostState.Ready or BridgeHostState.UsingLegacyManualBridge
                ? new Vector4(1.00f, 0.78f, 0.22f, 1f)
                : new Vector4(1.00f, 0.38f, 0.38f, 1f);
            string diagLine = _bridgeLoader.State switch
            {
                BridgeHostState.NoReShade            => "● ReShade not detected — install ReShade 6.0+ (with full add-on support).",
                BridgeHostState.NoAddonSupport       => "● ReShade without Add-on Support (or < 6.0) — ReShade 6.0+ with add-on support required.",
                BridgeHostState.GShadeIncompatible   => "● GShade detected (add-on API disabled/incompatible) — ReShade 6.0+ recommended.",
                BridgeHostState.Ready                => "● Connecting to embedded ReShade Bridge...",
                BridgeHostState.UsingLegacyManualBridge => "● Connecting to legacy manual Bridge...",
                BridgeHostState.BundledBinaryMissing => "● Bundled Bridge missing next to DLL (copy HelestheticStudioBridge.addon64 or reinstall).",
                _                                    => $"● Bridge not connected: {_bridgeLoader.DetailMessage}",
            };
            ImGui.PushStyleColor(ImGuiCol.Text, warnCol);
            ImGui.TextUnformatted(diagLine);
            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered() && !string.IsNullOrEmpty(_bridgeLoader.DetailMessage))
            {
                ImGui.BeginTooltip();
                ImGui.TextUnformatted(_bridgeLoader.DetailMessage);
                ImGui.EndTooltip();
            }
            return;
        }

        bool effectsOff = _lightStatus   == ShaderConnectionStatus.ReshadeEffectsOff ||
                          _colorStatus   == ColorConnectionStatus.ReShadeEffectsOff ||
                          _opticsStatus  == ColorConnectionStatus.ReShadeEffectsOff ||
                          _ssgiStatus    == ShaderConnectionStatus.ReshadeEffectsOff ||
                          _godRaysStatus == ShaderConnectionStatus.ReshadeEffectsOff ||
                          _stageStatus   == ShaderConnectionStatus.ReshadeEffectsOff;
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
                _godRaysEnableReqSeq++;
                _stageIpc?.RequestEnable();
            }
            return;
        }

        uint ver = GetActiveBridgeVersion();

        StudioTheme.DrawVersionPill($"v{ver / 10000}.{(ver / 100) % 100}.{ver % 100}", StudioTheme.StatusGreen, "Embedded ReShade Bridge connected");
        if (_bridgeLoader.HasLegacyManualBridge)
        {
            ImGui.SameLine(0, 5);
            StudioTheme.DrawVersionPill("Manual", StudioTheme.StatusAmber, _bridgeLoader.DetailMessage);
        }
        ImGui.SameLine(0, 6); ImGui.TextDisabled("|"); ImGui.SameLine(0, 6);

        // Compact 5-shader glass status pills (click amber pill to 1-click enable!)
        StudioTheme.DrawStatusPill("SSGI",
            _ssgiStatus == ShaderConnectionStatus.ShaderEnabled ? 2 : (_ssgiStatus == ShaderConnectionStatus.ShaderDisabled ? 1 : 0),
            "Helesthetic_SSGI_Studio.fx (Channel 4)", () => _ssgiEnableReqSeq++);
        ImGui.SameLine(0, 4);

        StudioTheme.DrawStatusPill("Light",
            _lightStatus == ShaderConnectionStatus.ShaderEnabled ? 2 : (_lightStatus == ShaderConnectionStatus.ShaderDisabled ? 1 : 0),
            "Helesthetic_StudioLight.fx (Channel 1)", () => _lightEnableReqSeq++);
        ImGui.SameLine(0, 4);

        StudioTheme.DrawStatusPill("Stage",
            _stageStatus == ShaderConnectionStatus.ShaderEnabled ? 2 : (_stageStatus == ShaderConnectionStatus.ShaderDisabled ? 1 : 0),
            "Helesthetic_Stage3D.fx (Channel 7 — 3D Virtual Stage & Cyclorama)", () => _stageIpc?.RequestEnable());
        ImGui.SameLine(0, 4);

        bool godRaysOldShader = _godRaysStatus is ShaderConnectionStatus.ShaderEnabled or ShaderConnectionStatus.ShaderDisabled
                             && !_godRaysIpc.HasUniforms;
        if (godRaysOldShader)
        {
            StudioTheme.DrawVersionPill("Rays: OLD", StudioTheme.StatusAmber,
                "Outdated Helesthetic_GodRays.fx detected (missing HGR_* Bridge uniforms).\nOpen Settings -> Guided Shader Setup -> Install / Update Core Shaders, then Reload ReShade.");
        }
        else
        {
            StudioTheme.DrawStatusPill("Rays",
                _godRaysStatus == ShaderConnectionStatus.ShaderEnabled ? 2 : (_godRaysStatus == ShaderConnectionStatus.ShaderDisabled ? 1 : 0),
                "Helesthetic_GodRays.fx (Channel 5)", () => _godRaysEnableReqSeq++);
        }
        ImGui.SameLine(0, 4);

        StudioTheme.DrawStatusPill("DoF",
            _opticsStatus == ColorConnectionStatus.ConnectedAndEnabled ? 2 : (_opticsStatus == ColorConnectionStatus.ShaderDisabled ? 1 : 0),
            "Helesthetic_OpticsDOF.fx (Channel 3)", () => _opticsEnableReqSeq++);
        ImGui.SameLine(0, 4);

        StudioTheme.DrawStatusPill("Color",
            _colorStatus == ColorConnectionStatus.ConnectedAndEnabled ? 2 : (_colorStatus == ColorConnectionStatus.ShaderDisabled ? 1 : 0),
            "Helesthetic_ColorStudio.fx (Channel 2)", () => _colorEnableReqSeq++);

        bool anyMissingShader = _ssgiStatus    == ShaderConnectionStatus.ShaderNotInstalled
                             || _lightStatus   == ShaderConnectionStatus.ShaderNotInstalled
                             || _stageStatus   == ShaderConnectionStatus.ShaderNotInstalled
                             || _godRaysStatus == ShaderConnectionStatus.ShaderNotInstalled
                             || godRaysOldShader
                             || _opticsStatus  == ColorConnectionStatus.ShaderNotFound
                             || _colorStatus   == ColorConnectionStatus.ShaderNotFound;
        if (anyMissingShader && _shaderInstaller.HasBundledShaders && _workspaceMode != 3)
        {
            ImGui.SameLine(0, 8);
            if (ImGui.SmallButton(godRaysOldShader ? "Update Shaders" : "Install Shaders"))
                _workspaceMode = 3;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Open Settings -> Guided Shader Setup to install/update the core .fx shaders.");
        }

        // Compact 1-Click ReShade / GShade Reload pill button (Bridge v1.3.1+ full, v1.3.2+ Smart Fast Reload)
        long nowBarMs = Environment.TickCount64;
        bool barReloadSupported = ver >= 10301u;
        bool barFastReload = ver >= 10302u;
        bool barReloadEnabled = barReloadSupported && nowBarMs >= _reshadeReloadCooldownUntilMs;
        string barReloadTip = _reshadeReloadPending
            ? "Reloading ReShade / GShade effects..."
            : !barReloadSupported
                ? $"Reload ReShade requires Bridge v1.3.1+ (currently v{ver / 10000}.{(ver / 100) % 100}.{ver % 100}).\nRestart FFXIV once to load the updated embedded Bridge."
                : !barReloadEnabled
                    ? "Cooldown active — please wait a moment before reloading again."
                    : barFastReload
                        ? "Click: Smart Fast Reload (Helesthetic shaders only — preserves cache for all other shaders)\nShift+Click: Full Reload all ReShade / GShade shaders"
                        : "Reload ReShade / GShade effects (Full Reload).\nTip: Restart FFXIV once to activate Bridge v1.3.2 Smart Fast Reload (< 2s).";

        ImGui.SameLine(0, 6);
        if (StudioTheme.DrawReloadPillButton("##reshade_reload_bar", barReloadEnabled, _reshadeReloadPending, barReloadTip))
            TriggerReshadeReload(ImGui.GetIO().KeyShift);

        if (nowBarMs < _reshadeReloadNoticeUntilMs && !string.IsNullOrEmpty(_reshadeReloadNotice))
        {
            ImGui.SameLine(0, 5);
            StudioTheme.DrawVersionPill("Reloaded", StudioTheme.StatusGreen, _reshadeReloadNotice);
        }
    }

    private void DrawVerticalPreviewToolbarButton(Vector2 toolSize)
    {
        if (_bridgeLoader == null)
            return;

        bool gpuReady = _vertPrevStatus == ShaderConnectionStatus.ShaderEnabled && (_vertPrevIpc?.HasUniforms ?? false);
        string modeNote = gpuReady
            ? "Live 90° GPU Preview (Auto-Hidden in Screenshots)"
            : $"ImGui Fallback (Auto-Hide Key: {_verticalPreviewer.FormatActiveHotkey(_config)})";
        string vpTip = _config.VerticalPreviewEnabled
            ? $"Vertical Previewer: ON\n{modeNote}\nLeft-Click: Turn OFF\nRight-Click: Rotation, Aspect Ratio & Guides"
            : $"Vertical Previewer: OFF\n{modeNote}\nLeft-Click: Turn ON (9:16 Upright Preview)\nRight-Click: Rotation, Aspect Ratio & Guides";

        if (StudioIconButtons.DrawToolVerticalPreviewButton("##tb_vert_preview", _config.VerticalPreviewEnabled, toolSize, vpTip, out bool vpRightClick))
        {
            _config.VerticalPreviewEnabled = !_config.VerticalPreviewEnabled;
            if (_config.VerticalPreviewEnabled && _vertPrevStatus == ShaderConnectionStatus.ShaderDisabled)
                _vertPrevEnableReqSeq++;
            SaveConfig();
        }
        if (vpRightClick)
            ImGui.OpenPopup("##VerticalPreviewerPopup");

        if (ImGui.BeginPopup("##VerticalPreviewerPopup"))
        {
            ImGui.TextColored(new Vector4(0.38f, 0.88f, 1.00f, 1f), "Vertical Previewer & Composition");
            ImGui.Separator();
            ImGui.Spacing();
            _verticalPreviewer.DrawControls(
                _config,
                SaveConfig,
                _bridgeLoader.ReShadeBasePath,
                _cam,
                _vertPrevStatus,
                GetActiveBridgeVersion(),
                () => _vertPrevEnableReqSeq++,
                () => { _workspaceMode = 3; ImGui.CloseCurrentPopup(); },
                compact: true);
            ImGui.EndPopup();
        }
    }

    private uint GetActiveBridgeVersion() =>
        Math.Max(
            Math.Max(Math.Max(_lightIpc?.BridgeVersion ?? 0u, _colorIpc?.BridgeVersion ?? 0u),
                     Math.Max(_opticsIpc?.BridgeVersion ?? 0u, _ssgiIpc?.BridgeVersion ?? 0u)),
            Math.Max(Math.Max(_stageIpc?.BridgeVersion ?? 0u, _engineV2Ipc?.BridgeVersion ?? 0u),
                     Math.Max(_godRaysIpc?.BridgeVersion ?? 0u, _vertPrevIpc?.BridgeVersion ?? 0u)));

    private string TriggerReshadeReload(bool forceFull = false)
    {
        uint ver = GetActiveBridgeVersion();
        if (ver < 10301u)
            return "Reload ReShade requires Bridge v1.3.1+. Restart FFXIV once to load the updated embedded Bridge.";

        long nowMs = Environment.TickCount64;
        if (_reshadeReloadPending)
            return "ReShade reload already in progress...";
        if (nowMs < _reshadeReloadCooldownUntilMs)
        {
            double rem = (_reshadeReloadCooldownUntilMs - nowMs) / 1000.0;
            return $"Please wait {rem:0.0}s before reloading ReShade again.";
        }

        _reshadeReloadBaseline = _godRaysIpc?.ReloadCompletedCount ?? 0u;
        _reshadeReloadPending = true;
        _reshadeReloadCooldownUntilMs = nowMs + 2000;
        _reshadeReloadDeadlineMs = nowMs + (forceFull ? 8000 : 5000);

        _reshadeReloadSeqCounter = (_reshadeReloadSeqCounter % 65535u) + 1u;
        uint targetMask = 0x7Fu;
        if (!forceFull && _shaderInstaller != null && _shaderInstaller.LastModifiedCoreMask != 0u)
        {
            targetMask = _shaderInstaller.LastModifiedCoreMask & 0x7Fu;
            _shaderInstaller.ClearLastModifiedCoreMask();
        }

        _reshadeReloadReqSeq = _reshadeReloadSeqCounter
                             | ((targetMask & 0x7Fu) << 16)
                             | (forceFull ? 0x01000000u : 0u);

        return (forceFull || ver < 10302u)
            ? "Full-reloading all ReShade / GShade shaders..."
            : "Fast-reloading Helesthetic core shaders...";
    }

    private void SaveFullScenePreset(string rawName)
    {
        try
        {
            string safe = SafeShellHelper.SanitizePresetName(rawName, "Helesthetic_Scene");
            if (!SafeShellHelper.TryResolveContainedPath(_scenePresetDir, $"{safe}.json", out string path))
            {
                _sceneToast = "Invalid scene preset name.";
                return;
            }
            if (!_cam.TryGetSubjectTransform(_studioState.SpawnAnchorMode, _targetManager, _objectTable, out var cPos, out var cFwd))
            {
                cPos = Vector3.Zero;
                cFwd = Vector3.UnitZ;
            }
            FullScenePresetDto.SaveToFile(path, _studioState, _ssgiState, _godRaysState, _colorState, cPos, cFwd);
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
        if (FullScenePresetDto.LoadFromFile(path, _studioState, _ssgiState, _godRaysState, _colorState, cPos, cFwd))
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
