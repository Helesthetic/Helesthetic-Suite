using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Bindings.ImGuizmo;
using Dalamud.Game.Command;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using GameControl = FFXIVClientStructs.FFXIV.Client.Game.Control.Control;
using SceneCameraManager = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CameraManager;

namespace HelestheticStudio;

public sealed unsafe class Plugin : IDalamudPlugin
{
    public string Name => "Helesthetic Studio Light";

    private const string CommandMain = "/hstudio";
    private const string CommandAlt  = "/helesthetic";

    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly ICommandManager _commandManager;
    private readonly IFramework _framework;
    private readonly IObjectTable _objectTable;
    private readonly ITargetManager _targetManager;
    private readonly IClientState _clientState;
    private readonly IChatGui _chatGui;

    private readonly BridgeIpc _ipc;
    private readonly StudioState _state = new();
    private readonly string _presetDir;

    private bool _windowOpen = false;
    private bool _autoOpenInGpose = true;
    private bool _wasInGpose = false;
    private ShaderConnectionStatus _shaderStatus = ShaderConnectionStatus.BridgeNotInstalled;
    private uint _requestEnableSeq = 0;

    private string _newPresetName = "My_Studio_Rig";
    private string _presetStatus = string.Empty;
    private string[] _presetFiles = [];

    // Live camera snapshot
    private bool _hasCamera;
    private Vector3 _camPos;
    private Vector3 _camLookAt;
    private Vector3 _camUp = Vector3.UnitY;
    private Vector3 _camRight = Vector3.UnitX;
    private Vector3 _camForward = Vector3.UnitZ;
    private float _camFovRad = 0.785398f;
    private float _camAspect = 16f / 9f;
    private float _camNear = 0.1f;
    private float _camRollDeg = 0f;
    private string _camBasisSource = "VP";

    private static readonly string[] LightTypes =
        ["Softbox (Area)", "Spotlight (Cone)", "Point Light", "Directional (Sun)"];

    private static readonly string[] LightTypeBadges =
        ["SOFT", "SPOT", "PNT", "SUN"];

    private static readonly string[] GoboTypes =
        ["None", "Window Blinds", "Vertical Slats", "Studio Ring"];

    private static readonly string[] SpawnAnchorModes =
        ["Camera Focus (Brio/Ktisis)", "Selected Target (GPose)", "Local Player"];

    private static readonly string[] DebugViews =
    [
        "Final Studio Output",
        "Studio Light Contribution Only",
        "Shadow Buffer (Lights 1-3 RGB)",
        "Reconstructed Normals",
        "Before / After Split Screen",
        "Progressive Shadow Convergence",
    ];

    private static readonly Vector4[] GizmoPalette =
    [
        new(1.00f, 0.78f, 0.15f, 1f), // 0 Gold
        new(0.15f, 0.85f, 1.00f, 1f), // 1 Cyan
        new(1.00f, 0.25f, 0.85f, 1f), // 2 Magenta
        new(0.35f, 1.00f, 0.40f, 1f), // 3 Lime
        new(1.00f, 0.48f, 0.15f, 1f), // 4 Orange
        new(0.62f, 0.40f, 1.00f, 1f), // 5 Violet
        new(0.20f, 1.00f, 0.80f, 1f), // 6 Mint
        new(1.00f, 0.35f, 0.45f, 1f), // 7 Coral
    ];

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

        _presetDir = Path.Combine(_pluginInterface.ConfigDirectory.FullName, "Presets");
        RefreshPresetList();

        _ipc = new BridgeIpc();

        _commandManager.AddHandler(CommandMain, new CommandInfo(OnCommand)
        {
            HelpMessage = "Toggle Helesthetic Studio Light v1.2.3 (GPose only)."
        });
        _commandManager.AddHandler(CommandAlt, new CommandInfo(OnCommand)
        {
            HelpMessage = "Toggle Helesthetic Studio Light v1.2.3 (GPose only)."
        });

        _pluginInterface.UiBuilder.DisableGposeUiHide = true;
        _pluginInterface.UiBuilder.DisableUserUiHide = false;

        _framework.Update += OnFrameworkUpdate;
        _pluginInterface.UiBuilder.Draw += OnDrawUi;
        _pluginInterface.UiBuilder.OpenMainUi += OnOpenUi;
        _pluginInterface.UiBuilder.OpenConfigUi += OnOpenUi;
    }

    public void Dispose()
    {
        _pluginInterface.UiBuilder.DisableGposeUiHide = false;
        _pluginInterface.UiBuilder.Draw -= OnDrawUi;
        _pluginInterface.UiBuilder.OpenMainUi -= OnOpenUi;
        _pluginInterface.UiBuilder.OpenConfigUi -= OnOpenUi;
        _framework.Update -= OnFrameworkUpdate;

        _commandManager.RemoveHandler(CommandMain);
        _commandManager.RemoveHandler(CommandAlt);

        _ipc.Dispose();
    }

    private void OnCommand(string command, string args)
    {
        if (!_clientState.IsGPosing)
        {
            _windowOpen = false;
            _chatGui.Print("[Helesthetic Studio] Studio lighting can only be accessed while in GPose (/gpose).");
            return;
        }
        _windowOpen = !_windowOpen;
    }

    private void OnOpenUi()
    {
        if (!_clientState.IsGPosing)
        {
            _windowOpen = false;
            _chatGui.Print("[Helesthetic Studio] Studio lighting can only be accessed while in GPose (/gpose).");
            return;
        }
        _windowOpen = true;
    }

    private void RefreshPresetList()
    {
        try
        {
            if (Directory.Exists(_presetDir))
            {
                _presetFiles = Directory.GetFiles(_presetDir, "*.json")
                    .OrderBy(Path.GetFileName)
                    .ToArray();
            }
            else
            {
                _presetFiles = [];
            }
        }
        catch
        {
            _presetFiles = [];
        }
    }

    private bool TryGetCameraFocusTransform(out Vector3 chestPos, out Vector3 forward)
    {
        if (_hasCamera)
        {
            float lookDist = Vector3.Distance(_camPos, _camLookAt);
            chestPos = (lookDist >= 0.2f && lookDist <= 15.0f)
                ? _camLookAt
                : (_camPos + _camForward * 2.5f);
            forward = -_camForward;
            return true;
        }

        chestPos = Vector3.Zero;
        forward = Vector3.UnitZ;
        return false;
    }

    private bool TryGetTargetTransform(out Vector3 chestPos, out Vector3 forward)
    {
        var target = _targetManager.GPoseTarget ?? _targetManager.Target;
        if (target != null)
        {
            var p = target.Position;
            chestPos = new Vector3(p.X, p.Y + 1.25f, p.Z);
            var rot = target.Rotation;
            forward = new Vector3(MathF.Sin(rot), 0f, MathF.Cos(rot));
            return true;
        }

        chestPos = Vector3.Zero;
        forward = Vector3.UnitZ;
        return false;
    }

    private bool TryGetLocalPlayerTransform(out Vector3 chestPos, out Vector3 forward)
    {
        var player = _objectTable.LocalPlayer;
        if (player != null)
        {
            var p = player.Position;
            chestPos = new Vector3(p.X, p.Y + 1.25f, p.Z);
            var rot = player.Rotation;
            forward = new Vector3(MathF.Sin(rot), 0f, MathF.Cos(rot));
            return true;
        }

        chestPos = Vector3.Zero;
        forward = Vector3.UnitZ;
        return false;
    }

    private bool TryGetSubjectTransform(out Vector3 chestPos, out Vector3 forward)
    {
        switch (_state.SpawnAnchorMode)
        {
            case 1: // Selected Target -> Camera Focus -> Local Player
                if (TryGetTargetTransform(out chestPos, out forward)) return true;
                if (TryGetCameraFocusTransform(out chestPos, out forward)) return true;
                return TryGetLocalPlayerTransform(out chestPos, out forward);

            case 2: // Local Player -> Camera Focus
                if (TryGetLocalPlayerTransform(out chestPos, out forward)) return true;
                return TryGetCameraFocusTransform(out chestPos, out forward);

            default: // 0 = Camera Focus (Brio/Ktisis) -> Local Player
                if (TryGetCameraFocusTransform(out chestPos, out forward)) return true;
                return TryGetLocalPlayerTransform(out chestPos, out forward);
        }
    }

    private void SnapBuiltInPreset(int presetIndex)
    {
        if (TryGetSubjectTransform(out var chestPos, out var forward))
            _state.ApplyBuiltInPreset(chestPos, forward, presetIndex);
    }

    private void SpawnNewLight(int lightType)
    {
        if (TryGetSubjectTransform(out var chestPos, out var forward))
            _state.SpawnLight(lightType, chestPos, forward);
    }

    private static bool TryExtractFromViewProj(
        Matrix4x4 vp,
        out Vector3 camPos,
        out Vector3 right,
        out Vector3 up,
        out Vector3 fwd,
        out float fovRad,
        out float aspect)
    {
        camPos = right = up = fwd = Vector3.Zero;
        fovRad = 0.785398f;
        aspect = 16f / 9f;

        var col0 = new Vector3(vp.M11, vp.M21, vp.M31);
        var col1 = new Vector3(vp.M12, vp.M22, vp.M32);
        var col3 = new Vector3(vp.M14, vp.M24, vp.M34);

        float wScaleSq = col3.LengthSquared();
        if (wScaleSq < 1e-6f || !float.IsFinite(wScaleSq))
            return false;

        float wScale = MathF.Sqrt(wScaleSq);
        fwd = col3 / wScale;

        // Orthogonalize screen-right and screen-up against forward (handles roll + lens shift cleanly)
        var rProj = (col0 - fwd * Vector3.Dot(col0, fwd)) / wScale;
        var uProj = (col1 - fwd * Vector3.Dot(col1, fwd)) / wScale;

        float rLen = rProj.Length();
        float uLen = uProj.Length();
        if (rLen < 1e-4f || uLen < 1e-4f || !float.IsFinite(rLen) || !float.IsFinite(uLen))
            return false;

        right = rProj / rLen;
        var uOrtho = uProj - right * Vector3.Dot(uProj, right);
        float uOrthoLen = uOrtho.Length();
        if (uOrthoLen < 1e-4f || !float.IsFinite(uOrthoLen))
            return false;
        up = uOrtho / uOrthoLen;

        fovRad = Math.Clamp(2f * MathF.Atan(1f / uLen), 0.10f, 2.50f);
        aspect = Math.Clamp(uLen / rLen, 0.25f, 8.0f);

        // Solve exact camera eye position C in double precision:
        //   dot(col0, C) = -vp.M41, dot(col1, C) = -vp.M42, dot(col3, C) = -vp.M44
        double ax = col0.X, ay = col0.Y, az = col0.Z;
        double bx = col1.X, by = col1.Y, bz = col1.Z;
        double cx = col3.X, cy = col3.Y, cz = col3.Z;

        double bcX = by * cz - bz * cy;
        double bcY = bz * cx - bx * cz;
        double bcZ = bx * cy - by * cx;
        double det = ax * bcX + ay * bcY + az * bcZ;
        if (Math.Abs(det) < 1e-9 || !double.IsFinite(det))
            return false;

        double caX = cy * az - cz * ay;
        double caY = cz * ax - cx * az;
        double caZ = cx * ay - cy * ax;

        double abX = ay * bz - az * by;
        double abY = az * bx - ax * bz;
        double abZ = ax * by - ay * bx;

        double dx = -vp.M41;
        double dy = -vp.M42;
        double dz = -vp.M44;

        double invDet = 1.0 / det;
        camPos = new Vector3(
            (float)((bcX * dx + caX * dy + abX * dz) * invDet),
            (float)((bcY * dx + caY * dy + abY * dz) * invDet),
            (float)((bcZ * dx + caZ * dy + abZ * dz) * invDet));

        return float.IsFinite(camPos.X) && float.IsFinite(camPos.Y) && float.IsFinite(camPos.Z);
    }

    private static bool TryExtractFromViewMatrix(
        Matrix4x4 v,
        out Vector3 camPos,
        out Vector3 right,
        out Vector3 up,
        out Vector3 fwd)
    {
        camPos = right = up = fwd = Vector3.Zero;

        var col0 = new Vector3(v.M11, v.M21, v.M31);
        var col1 = new Vector3(v.M12, v.M22, v.M32);
        var col2 = new Vector3(v.M13, v.M23, v.M33);

        float l0 = col0.Length();
        float l1 = col1.Length();
        float l2 = col2.Length();
        if (l0 < 0.5f || l1 < 0.5f || l2 < 0.5f || !float.IsFinite(l0 + l1 + l2))
            return false;

        right = col0 / l0;
        up = col1 / l1;
        fwd = -(col2 / l2); // FFXIV / System.Numerics RH ViewMatrix has -Z forward
        camPos = -(right * v.M41 + up * v.M42 - fwd * v.M43);
        return float.IsFinite(camPos.X) && float.IsFinite(camPos.Y) && float.IsFinite(camPos.Z);
    }

    private bool ReadLiveCamera()
    {
        var mgr = SceneCameraManager.Instance();
        if (mgr == null)
            return false;

        var sceneCam = mgr->CurrentCamera;
        if (sceneCam == null || sceneCam->RenderCamera == null)
            return false;

        var renderCam = sceneCam->RenderCamera;
        Vector3 scenePos = sceneCam->Position;
        Vector3 sceneLook = sceneCam->LookAtVector;

        _camNear = renderCam->NearPlane > 0.001f ? renderCam->NearPlane : 0.1f;

        bool extracted = false;

        // Priority 1: Control.ViewProjectionMatrix (exact matrix used by Dalamud WorldToScreen; includes GPose/Brio/Ktisis 90° camera roll!)
        var control = GameControl.Instance();
        if (control != null)
        {
            Matrix4x4 controlVp = control->ViewProjectionMatrix;
            if (TryExtractFromViewProj(controlVp, out var vpPos, out var vpRight, out var vpUp, out var vpFwd, out var vpFov, out var vpAspect))
            {
                _camPos = vpPos;
                _camRight = vpRight;
                _camUp = vpUp;
                _camForward = vpFwd;
                _camFovRad = vpFov;
                _camAspect = vpAspect;
                _camBasisSource = "ControlVP";
                extracted = true;
            }
        }

        // Priority 2: Scene.Camera.ViewMatrix * Render.Camera.ProjectionMatrix (exact matrix used by Scene.Camera.WorldToScreen)
        if (!extracted)
        {
            Matrix4x4 sceneView = sceneCam->ViewMatrix;
            Matrix4x4 renderProj = renderCam->ProjectionMatrix;
            Matrix4x4 sceneVp = sceneView * renderProj;
            if (TryExtractFromViewProj(sceneVp, out var vpPos, out var vpRight, out var vpUp, out var vpFwd, out var vpFov, out var vpAspect))
            {
                _camPos = vpPos;
                _camRight = vpRight;
                _camUp = vpUp;
                _camForward = vpFwd;
                _camFovRad = vpFov;
                _camAspect = vpAspect;
                _camBasisSource = "SceneVP";
                extracted = true;
            }
            else if (TryExtractFromViewMatrix(sceneView, out var vPos, out var vRight, out var vUp, out var vFwd))
            {
                _camPos = vPos;
                _camRight = vRight;
                _camUp = vUp;
                _camForward = vFwd;
                _camFovRad = Math.Clamp(renderCam->FoV, 0.15f, 2.4f);
                _camAspect = renderCam->AspectRatio > 0.1f ? renderCam->AspectRatio : (16f / 9f);
                _camBasisSource = "SceneV";
                extracted = true;
            }
        }

        // Priority 3: Legacy LookAt fallback (if matrices are temporarily zeroed during transitions)
        if (!extracted)
        {
            var diff = sceneLook - scenePos;
            if (diff.LengthSquared() < 1e-6f)
                return false;

            var fwd = Vector3.Normalize(diff);
            Vector3 rawUp = sceneCam->Vector_1;
            if (rawUp.LengthSquared() < 1e-4f)
                rawUp = Vector3.UnitY;
            rawUp = Vector3.Normalize(rawUp);

            var right = Vector3.Cross(fwd, rawUp);
            if (right.LengthSquared() < 1e-5f)
                right = Vector3.Cross(fwd, Vector3.UnitX);
            right = Vector3.Normalize(right);

            var up = Vector3.Normalize(Vector3.Cross(right, fwd));

            _camPos = scenePos;
            _camForward = fwd;
            _camRight = right;
            _camUp = up;
            _camFovRad = Math.Clamp(renderCam->FoV, 0.15f, 2.4f);
            _camAspect = renderCam->AspectRatio > 0.1f ? renderCam->AspectRatio : (16f / 9f);
            _camBasisSource = "LookAt";
        }

        _camLookAt = (sceneLook - _camPos).LengthSquared() > 1e-4f
            ? sceneLook
            : (_camPos + _camForward * 3.0f);

        // Compute live camera roll angle relative to World Up (+Y) for HUD diagnostics
        float upProj = Vector3.Dot(Vector3.UnitY, _camUp);
        float rightProj = Vector3.Dot(Vector3.UnitY, _camRight);
        _camRollDeg = MathF.Atan2(rightProj, upProj) * (180f / MathF.PI);

        return true;
    }

    private Vector3 WorldToShaderView(Vector3 worldPos)
    {
        var d = worldPos - _camPos;
        return new Vector3(
            Vector3.Dot(d, _camRight),
            Vector3.Dot(d, _camUp),
            Vector3.Dot(d, _camForward));
    }

    private HSBridgeLightV4 PackLight(StudioLight l)
    {
        var vp = WorldToShaderView(l.WorldPos);
        var vt = WorldToShaderView(l.WorldTarget);

        if (l.Type == 3) // Directional: toward-light vector in View-Space
        {
            var dirWorld = l.WorldPos - l.WorldTarget;
            if (dirWorld.LengthSquared() < 1e-5f)
                dirWorld = Vector3.UnitY;
            vt = new Vector3(
                Vector3.Dot(dirWorld, _camRight),
                Vector3.Dot(dirWorld, _camUp),
                Vector3.Dot(dirWorld, _camForward));
        }

        return new HSBridgeLightV4
        {
            Enabled = _state.IsLightEffectivelyEnabled(l) ? 1 : 0,
            Type = l.Type,
            Gobo = l.Gobo,
            CastShadow = l.CastShadow ? 1 : 0,
            ViewPosX = vp.X,
            ViewPosY = vp.Y,
            ViewPosZ = vp.Z,
            Intensity = l.Intensity,
            ViewTargetX = vt.X,
            ViewTargetY = vt.Y,
            ViewTargetZ = vt.Z,
            Size = l.Size,
            ColorR = l.Tint.X,
            ColorG = l.Tint.Y,
            ColorB = l.Tint.Z,
            Kelvin = l.Kelvin,
            Range = l.Range,
            SpotAngle = l.SpotAngle,
            SpotSoftness = l.SpotSoftness,
            ShadowStrength = l.ShadowStrength,
            ShadowSoftness = l.ShadowSoftness,
            WrapSoftness = l.WrapSoftness,
        };
    }

    private float ComputeStateHash()
    {
        float h = 0f;
        h += _camPos.X * 1.13f + _camPos.Y * 2.17f + _camPos.Z * 3.31f;
        h += _camForward.X * 4.19f + _camForward.Y * 5.23f + _camForward.Z * 6.41f;
        h += _camRight.X * 7.57f + _camRight.Y * 8.63f + _camRight.Z * 9.71f;
        h += _camUp.X * 10.87f + _camUp.Y * 11.93f + _camUp.Z * 13.07f;
        h += _camFovRad * 17.3f + _state.DepthScaleMultiplier * 19.1f + _state.Lights.Count * 23.7f;
        h += _state.ShadowMaxDistance * 8.3f + _state.ShadowThickness * 23.1f + _state.ShadowBias * 41.7f
           + _state.PenumbraScale * 29.3f + _state.ShadowStrength * 31.1f + _state.ShadowSteps * 0.43f;

        for (int i = 0; i < _state.Lights.Count; i++)
        {
            var l = _state.Lights[i];
            float k = (i + 1) * 7.1f;
            float en = _state.IsLightEffectivelyEnabled(l) && l.CastShadow ? 1f : 0f;
            h += (l.WorldPos.X * 1.3f + l.WorldPos.Y * 2.7f + l.WorldPos.Z * 3.9f
                + l.Size * 5.1f + l.Type * 11f
                + l.ShadowStrength * 13.3f + l.ShadowSoftness * 17.7f) * k * en;
        }

        return h;
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        bool inGpose = _clientState.IsGPosing;

        if (!inGpose)
        {
            if (_wasInGpose)
                _windowOpen = false;
            _wasInGpose = false;
            _hasCamera = false;
            _ipc.PublishStandby();
            return;
        }

        _shaderStatus = _ipc.PollStatus();
        _hasCamera = ReadLiveCamera();

        if (!_wasInGpose)
        {
            if (_autoOpenInGpose)
                _windowOpen = true;
            if (!_state.HasInitializedRig && _hasCamera)
                SnapBuiltInPreset(0);
        }
        _wasInGpose = true;

        if (!_hasCamera || !_state.BridgeActive)
        {
            _ipc.PublishStandby(_requestEnableSeq);
            return;
        }

        if (!_state.HasInitializedRig)
        {
            SnapBuiltInPreset(0);
        }

        _state.ClampSelection();
        var anchorView = WorldToShaderView(_state.SubjectAnchorWorld);
        float anchorZ = anchorView.Z > 0.1f ? anchorView.Z : Vector3.Distance(_camPos, _camLookAt);

        bool showShaderGizmos = !_state.PhotoModeHideGizmos && _state.ShowShaderWireframe;

        var data = new HSBridgeDataV4
        {
            Active = 1,
            FovDegrees = _camFovRad * (180f / MathF.PI),
            DepthScale = _camNear * _state.DepthScaleMultiplier,
            SceneDimming = _state.SceneDimming,
            BackdropDimming = _state.BackdropDimming,
            BackdropStart = _state.BackdropStart,
            BackdropRange = _state.BackdropRange,
            AnchorDepth = anchorZ,
            StateHash = ComputeStateHash(),
            ShowShaderGizmos = showShaderGizmos ? 1f : 0f,
            MasterExposureEV = _state.MasterExposureEV,
            SelectedLightIdx = _state.SelectedLightIndex,
            LightCount = Math.Min(_state.Lights.Count, StudioState.MaxLights),

            SpecularStrength = _state.SpecularStrength,
            SurfaceRoughness = _state.SurfaceRoughness,
            WrapDiffuse = _state.WrapDiffuse,
            BacklightOcclusion = _state.BacklightOcclusion,
            SkinSSSStrength = _state.SkinSSSStrength,
            SkinSSSColorR = _state.SkinSSSColor.X,
            SkinSSSColorG = _state.SkinSSSColor.Y,
            SkinSSSColorB = _state.SkinSSSColor.Z,
            HighlightRolloff = _state.HighlightRolloff,
            NormalSmoothRadius = _state.NormalSmoothRadius,
            NormalEdgePreserve = _state.NormalEdgePreserve,
            RequestEnableSeq = _requestEnableSeq,

            EnableProgressiveShadows = _state.EnableProgressiveShadows ? 1 : 0,
            MaxAccumFrames = _state.MaxAccumFrames,
            ShadowSteps = _state.ShadowSteps,
            DebugView = _state.DebugView,
            PenumbraScale = _state.PenumbraScale,
            ShadowMaxDistance = _state.ShadowMaxDistance,
            ShadowThickness = _state.ShadowThickness,
            ShadowBias = _state.ShadowBias,
            ShadowStrength = _state.ShadowStrength,
            ShadowBlurRadius = _state.ShadowBlurRadius,
            SkyCutoff = _state.SkyCutoff,
            SplitPosition = _state.SplitPosition,
        };

        for (int i = 0; i < data.LightCount; i++)
        {
            data.SetLight(i, PackLight(_state.Lights[i]));
        }

        _ipc.Publish(ref data);
    }

    private void OnDrawUi()
    {
        if (!_clientState.IsGPosing)
            return;

        bool allowBridge = _state.BridgeActive;

        if (_hasCamera && allowBridge && !_state.PhotoModeHideGizmos && _state.ShowViewportGizmo && _state.SelectedLightIndex >= 0)
        {
            DrawViewportImGuizmo();
        }

        if (!_windowOpen)
            return;

        ImGui.SetNextWindowSize(new Vector2(455, 760), ImGuiCond.FirstUseEver);
        if (!ImGui.Begin("Helesthetic Studio Light v1.2.3 (GPose Studio Suite)", ref _windowOpen))
        {
            ImGui.End();
            return;
        }

        // Persistent Top Header Bar
        bool bridgeOn = _state.BridgeActive;
        if (ImGui.Checkbox("Studio Lighting", ref bridgeOn))
            _state.BridgeActive = bridgeOn;

        ImGui.SameLine();
        if (_hasCamera && allowBridge)
            ImGui.TextColored(new Vector4(0.25f, 0.95f, 0.55f, 1f), "LIVE (GPOSE)");
        else
            ImGui.TextColored(new Vector4(0.95f, 0.65f, 0.25f, 1f), "PAUSED");

        ImGui.SameLine();
        bool wasPhotoMode = _state.PhotoModeHideGizmos;
        if (wasPhotoMode)
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.20f, 0.65f, 0.35f, 1f));
        if (ImGui.Button(wasPhotoMode ? "Photo Mode: ON (Gizmos Hidden)" : "Photo Mode (Hide Gizmos)"))
            _state.PhotoModeHideGizmos = !wasPhotoMode;
        if (wasPhotoMode)
            ImGui.PopStyleColor();

        DrawShaderStatusIndicator();

        ImGui.Checkbox("Auto-Open in GPose", ref _autoOpenInGpose);
        if (!_state.PhotoModeHideGizmos)
        {
            ImGui.SameLine();
            bool showGizmo = _state.ShowViewportGizmo;
            if (ImGui.Checkbox("3D Gizmo", ref showGizmo)) _state.ShowViewportGizmo = showGizmo;
            ImGui.SameLine();
            bool showWire = _state.ShowShaderWireframe;
            if (ImGui.Checkbox("Wireframes", ref showWire)) _state.ShowShaderWireframe = showWire;
        }

        if (_hasCamera)
        {
            float fovDeg = _camFovRad * (180f / MathF.PI);
            ImGui.TextDisabled($"FOV: {fovDeg:F1} deg | Roll: {_camRollDeg:F0} deg ({_camBasisSource}) | Near: {_camNear:F2}m | Lights: {_state.Lights.Count}/{StudioState.MaxLights}");
        }

        float expEV = _state.MasterExposureEV;
        if (ImGui.SliderFloat("Master Exposure (EV)", ref expEV, -3.0f, 3.0f, "%+.2f EV"))
            _state.MasterExposureEV = expEV;

        ImGui.Separator();

        if (ImGui.BeginTabBar("StudioTabs"))
        {
            if (ImGui.BeginTabItem("Lights"))
            {
                DrawLightsTab();
                ImGui.EndTabItem();
            }

            if (ImGui.BeginTabItem("Material & Skin"))
            {
                DrawMaterialTab();
                ImGui.EndTabItem();
            }

            if (ImGui.BeginTabItem("Shadows"))
            {
                DrawShadowsTab();
                ImGui.EndTabItem();
            }

            if (ImGui.BeginTabItem("Studio & Debug"))
            {
                DrawStudioDebugTab();
                ImGui.EndTabItem();
            }

            if (ImGui.BeginTabItem("Presets"))
            {
                DrawPresetsTab();
                ImGui.EndTabItem();
            }

            ImGui.EndTabBar();
        }

        ImGui.End();
    }

    private void DrawShaderStatusIndicator()
    {
        switch (_shaderStatus)
        {
            case ShaderConnectionStatus.ShaderEnabled:
                ImGui.TextColored(new Vector4(0.25f, 0.95f, 0.55f, 1f), "● Shader: ENABLED");
                break;

            case ShaderConnectionStatus.ShaderDisabled:
                ImGui.TextColored(new Vector4(1.00f, 0.78f, 0.22f, 1f), "● Shader: DISABLED (Installed)");
                ImGui.SameLine();
                if (ImGui.SmallButton("Enable"))
                    _requestEnableSeq++;
                break;

            case ShaderConnectionStatus.ReshadeEffectsOff:
                ImGui.TextColored(new Vector4(1.00f, 0.55f, 0.20f, 1f), "● ReShade: EFFECTS OFF");
                ImGui.SameLine();
                if (ImGui.SmallButton("Enable"))
                    _requestEnableSeq++;
                break;

            case ShaderConnectionStatus.ShaderNotInstalled:
                ImGui.TextColored(new Vector4(1.00f, 0.30f, 0.30f, 1f), "● Shader: NOT INSTALLED");
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Copy Helesthetic_StudioLight.fx into your ReShade/GShade Shaders folder and reload.");
                break;

            default:
                ImGui.TextColored(new Vector4(1.00f, 0.30f, 0.30f, 1f), "● Bridge: NOT INSTALLED");
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("ReShade/GShade or HelestheticStudioBridge.addon64 is not loaded.");
                break;
        }
    }

    private void DrawLightsTab()
    {
        int anchorMode = _state.SpawnAnchorMode;
        if (ImGui.Combo("Spawn Anchor", ref anchorMode, SpawnAnchorModes, SpawnAnchorModes.Length))
            _state.SpawnAnchorMode = anchorMode;

        ImGui.TextDisabled("Quick Rigs (World-Space around Spawn Anchor):");
        if (ImGui.Button("Classic 3-Pt")) SnapBuiltInPreset(0);
        ImGui.SameLine();
        if (ImGui.Button("Rembrandt")) SnapBuiltInPreset(1);
        ImGui.SameLine();
        if (ImGui.Button("Beauty 4-Pt")) SnapBuiltInPreset(2);
        ImGui.SameLine();
        if (ImGui.Button("Gobo Spot")) SnapBuiltInPreset(3);

        ImGui.Separator();

        // Dynamic Light Spawner Bar
        bool canSpawn = _state.Lights.Count < StudioState.MaxLights;
        ImGui.Text($"Spawn Light ({_state.Lights.Count}/{StudioState.MaxLights}):");
        if (!canSpawn) ImGui.BeginDisabled();
        if (ImGui.Button("+ Softbox")) SpawnNewLight(0);
        ImGui.SameLine();
        if (ImGui.Button("+ Spotlight")) SpawnNewLight(1);
        ImGui.SameLine();
        if (ImGui.Button("+ Point")) SpawnNewLight(2);
        ImGui.SameLine();
        if (ImGui.Button("+ Sun/Dir")) SpawnNewLight(3);
        if (!canSpawn) ImGui.EndDisabled();

        ImGui.SameLine();
        if (_state.Lights.Count > 0 && ImGui.Button("Clear All"))
            _state.ClearAllLights();

        // Corona LightMix-Style Light Lister
        ImGui.Spacing();
        if (_state.Lights.Count == 0)
        {
            ImGui.TextDisabled("No lights spawned. Click '+ Softbox' or a Quick Rig above.");
        }
        else
        {
            if (ImGui.BeginChild("LightLister", new Vector2(0, Math.Min(185, _state.Lights.Count * 28 + 14)), true))
            {
                int deleteIdx = -1;
                int dupIdx = -1;

                for (int i = 0; i < _state.Lights.Count; i++)
                {
                    var l = _state.Lights[i];
                    var col = GizmoPalette[i % GizmoPalette.Length];
                    bool isSel = _state.SelectedLightIndex == i;
                    bool effOn = _state.IsLightEffectivelyEnabled(l);

                    ImGui.PushID(i);

                    ImGui.ColorButton("##col", col, ImGuiColorEditFlags.NoTooltip | ImGuiColorEditFlags.NoPicker, new Vector2(12, 20));
                    ImGui.SameLine();

                    if (!effOn) ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.35f, 0.16f, 0.16f, 1f));
                    else        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.18f, 0.45f, 0.28f, 1f));
                    if (ImGui.Button(l.Enabled ? "ON" : "OFF", new Vector2(34, 20)))
                        l.Enabled = !l.Enabled;
                    ImGui.PopStyleColor();
                    ImGui.SameLine();

                    bool wasSolo = l.Solo;
                    if (wasSolo) ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.85f, 0.62f, 0.10f, 1f));
                    if (ImGui.Button("S", new Vector2(22, 20)))
                        l.Solo = !wasSolo;
                    if (wasSolo) ImGui.PopStyleColor();
                    ImGui.SameLine();

                    string badge = l.Type >= 0 && l.Type < LightTypeBadges.Length ? LightTypeBadges[l.Type] : "LGT";
                    string shadTag = l.CastShadow ? " [Sh]" : "";
                    if (ImGui.Selectable($"[{badge}] {l.Name}{shadTag}##sel", isSel, ImGuiSelectableFlags.None, new Vector2(225, 20)))
                        _state.SelectedLightIndex = i;

                    ImGui.SameLine();
                    if (!canSpawn) ImGui.BeginDisabled();
                    if (ImGui.Button("Dup", new Vector2(34, 20)))
                        dupIdx = i;
                    if (!canSpawn) ImGui.EndDisabled();

                    ImGui.SameLine();
                    ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.55f, 0.18f, 0.18f, 1f));
                    if (ImGui.Button("X", new Vector2(22, 20)))
                        deleteIdx = i;
                    ImGui.PopStyleColor();

                    ImGui.PopID();
                }

                if (dupIdx >= 0) _state.DuplicateLight(dupIdx);
                if (deleteIdx >= 0) _state.DeleteLight(deleteIdx);
            }
            ImGui.EndChild();
        }

        // Selected Light Inspector
        if (_state.SelectedLightIndex >= 0 && _state.SelectedLightIndex < _state.Lights.Count)
        {
            var light = _state.Lights[_state.SelectedLightIndex];
            ImGui.Separator();

            string nameBuf = light.Name;
            if (ImGui.InputText("Light Name", ref nameBuf, 48))
                light.Name = nameBuf;

            if (light.Type == 1 || light.Type == 3)
            {
                int dragMode = _state.EditTargetMode ? 1 : 0;
                if (ImGui.RadioButton("Drag Light Origin", ref dragMode, 0)) _state.EditTargetMode = false;
                ImGui.SameLine();
                if (ImGui.RadioButton("Drag Aim Target (+)", ref dragMode, 1)) _state.EditTargetMode = true;
            }
            else
            {
                _state.EditTargetMode = false;
            }

            int type = light.Type;
            if (ImGui.Combo("Light Type", ref type, LightTypes, LightTypes.Length)) light.Type = type;

            float kelvin = light.Kelvin;
            if (ImGui.SliderFloat("Color Temp (Kelvin)", ref kelvin, 1800f, 10000f, "%.0f K")) light.Kelvin = kelvin;

            var tint = light.Tint;
            if (ImGui.ColorEdit3("Creative Gel Tint", ref tint)) light.Tint = tint;

            float intensity = light.Intensity;
            if (ImGui.SliderFloat("Intensity", ref intensity, 0f, 10f, "%.2f")) light.Intensity = intensity;

            float size = light.Size;
            if (ImGui.SliderFloat("Softbox / Emitter Size (m)", ref size, 0.05f, 4f, "%.2f m")) light.Size = size;

            float range = light.Range;
            if (ImGui.SliderFloat("Falloff Range (m)", ref range, 1f, 30f, "%.1f m")) light.Range = range;

            if (light.Type == 1)
            {
                float angle = light.SpotAngle;
                if (ImGui.SliderFloat("Cone Angle (Deg)", ref angle, 5f, 85f, "%.1f deg")) light.SpotAngle = angle;

                float soft = light.SpotSoftness;
                if (ImGui.SliderFloat("Cone Edge Softness", ref soft, 0.05f, 1f, "%.2f")) light.SpotSoftness = soft;

                int gobo = light.Gobo;
                if (ImGui.Combo("Gobo Pattern", ref gobo, GoboTypes, GoboTypes.Length)) light.Gobo = gobo;
            }

            bool castShadow = light.CastShadow;
            if (ImGui.Checkbox("Cast Contact-Hardening Shadows", ref castShadow)) light.CastShadow = castShadow;

            ImGui.TextDisabled("Shadow Character:");
            ImGui.SameLine();
            if (ImGui.SmallButton("Hard / Crisp"))
            {
                light.CastShadow = true;
                light.ShadowStrength = 1.00f;
                light.ShadowSoftness = 0.12f;
                light.WrapSoftness = 0.12f;
            }
            ImGui.SameLine();
            if (ImGui.SmallButton("Balanced"))
            {
                light.CastShadow = true;
                light.ShadowStrength = 0.90f;
                light.ShadowSoftness = 0.75f;
                light.WrapSoftness = 0.48f;
            }
            ImGui.SameLine();
            if (ImGui.SmallButton("Soft / Silky"))
            {
                light.CastShadow = true;
                light.ShadowStrength = 0.70f;
                light.ShadowSoftness = 1.50f;
                light.WrapSoftness = 0.85f;
            }

            if (light.CastShadow)
            {
                float shadStr = light.ShadowStrength;
                if (ImGui.SliderFloat("Shadow Strength", ref shadStr, 0f, 1f, "%.2f")) light.ShadowStrength = shadStr;

                float shadSoft = light.ShadowSoftness;
                if (ImGui.SliderFloat("Shadow Softness", ref shadSoft, 0f, 2f, shadSoft < 0.2f ? "%.2f (Hard)" : (shadSoft > 1.2f ? "%.2f (Silky)" : "%.2f")))
                    light.ShadowSoftness = shadSoft;
            }

            float wrapSoft = light.WrapSoftness;
            if (ImGui.SliderFloat("Terminator Softness", ref wrapSoft, 0f, 1f, wrapSoft < 0.25f ? "%.2f (Crisp)" : (wrapSoft > 0.7f ? "%.2f (Soft)" : "%.2f")))
                light.WrapSoftness = wrapSoft;

            var wp = light.WorldPos;
            if (ImGui.DragFloat3("World Pos (X, Y, Z)", ref wp, 0.02f)) light.WorldPos = wp;

            if (light.Type == 1 || light.Type == 3)
            {
                var wt = light.WorldTarget;
                if (ImGui.DragFloat3("World Target (X, Y, Z)", ref wt, 0.02f)) light.WorldTarget = wt;
            }
        }
    }

    private void DrawMaterialTab()
    {
        ImGui.TextDisabled("Surface Response & Specular:");
        float spec = _state.SpecularStrength;
        if (ImGui.SliderFloat("Specular Sheen Intensity", ref spec, 0f, 2f, "%.2f")) _state.SpecularStrength = spec;

        float rough = _state.SurfaceRoughness;
        if (ImGui.SliderFloat("Global Surface Roughness", ref rough, 0.10f, 0.95f, "%.2f")) _state.SurfaceRoughness = rough;

        float wrap = _state.WrapDiffuse;
        if (ImGui.SliderFloat("Global Wrap Diffuse", ref wrap, 0f, 0.65f, "%.2f")) _state.WrapDiffuse = wrap;

        float backOcc = _state.BacklightOcclusion;
        if (ImGui.SliderFloat("Backlight Self-Occlusion (Rim)", ref backOcc, 0f, 1f, "%.2f")) _state.BacklightOcclusion = backOcc;

        ImGui.Separator();
        ImGui.TextDisabled("Skin Subsurface Scattering & Highlight Roll-Off:");

        float sssStr = _state.SkinSSSStrength;
        if (ImGui.SliderFloat("Skin SSS Terminator Warmth", ref sssStr, 0f, 1f, "%.2f")) _state.SkinSSSStrength = sssStr;

        var sssCol = _state.SkinSSSColor;
        if (ImGui.ColorEdit3("Skin SSS Scatter Color", ref sssCol)) _state.SkinSSSColor = sssCol;

        float rolloff = _state.HighlightRolloff;
        if (ImGui.SliderFloat("Filmic Highlight Roll-Off", ref rolloff, 0f, 1f, "%.2f")) _state.HighlightRolloff = rolloff;

        ImGui.Separator();
        ImGui.TextDisabled("Depth-Normal Smoothing (A-Trous Filter):");

        float nRadius = _state.NormalSmoothRadius;
        if (ImGui.SliderFloat("Normal Smoothing Scale", ref nRadius, 0f, 3f, "%.2f")) _state.NormalSmoothRadius = nRadius;

        float nEdge = _state.NormalEdgePreserve;
        if (ImGui.SliderFloat("Normal Edge Preservation", ref nEdge, 0.5f, 8f, "%.2f")) _state.NormalEdgePreserve = nEdge;

        ImGui.Spacing();
        if (ImGui.Button("Reset Material Defaults"))
            _state.ResetMaterialDefaults();
    }

    private void DrawShadowsTab()
    {
        bool prog = _state.EnableProgressiveShadows;
        if (ImGui.Checkbox("Enable Progressive Area Shadows", ref prog)) _state.EnableProgressiveShadows = prog;

        ImGui.TextDisabled("Quality Presets:");
        ImGui.SameLine();
        if (ImGui.SmallButton("Fast Setup"))
        {
            _state.EnableProgressiveShadows = true;
            _state.MaxAccumFrames = 16;
            _state.ShadowSteps = 12;
            _state.ShadowBlurRadius = 1.8f;
        }
        ImGui.SameLine();
        if (ImGui.SmallButton("Balanced"))
        {
            _state.EnableProgressiveShadows = true;
            _state.MaxAccumFrames = 32;
            _state.ShadowSteps = 18;
            _state.ShadowBlurRadius = 1.5f;
        }
        ImGui.SameLine();
        if (ImGui.SmallButton("Ultra Portrait"))
        {
            _state.EnableProgressiveShadows = true;
            _state.MaxAccumFrames = 48;
            _state.ShadowSteps = 32;
            _state.ShadowBlurRadius = 1.1f;
        }

        ImGui.Separator();

        int maxAcc = _state.MaxAccumFrames;
        if (ImGui.SliderInt("Progressive Convergence Samples", ref maxAcc, 4, 64)) _state.MaxAccumFrames = maxAcc;

        float pen = _state.PenumbraScale;
        if (ImGui.SliderFloat("Global Penumbra Spread", ref pen, 0f, 2f, "%.2fx")) _state.PenumbraScale = pen;

        int steps = _state.ShadowSteps;
        if (ImGui.SliderInt("Shadow Raymarch Steps", ref steps, 8, 48)) _state.ShadowSteps = steps;

        float maxDist = _state.ShadowMaxDistance;
        if (ImGui.SliderFloat("Shadow Ray Length (m)", ref maxDist, 0.2f, 6f, "%.2f m")) _state.ShadowMaxDistance = maxDist;

        float thick = _state.ShadowThickness;
        if (ImGui.SliderFloat("Surface Thickness (m)", ref thick, 0.02f, 0.8f, "%.2f m")) _state.ShadowThickness = thick;

        float bias = _state.ShadowBias;
        if (ImGui.SliderFloat("Shadow Normal Bias", ref bias, 0.002f, 0.15f, "%.3f")) _state.ShadowBias = bias;

        float str = _state.ShadowStrength;
        if (ImGui.SliderFloat("Global Shadow Opacity", ref str, 0f, 1f, "%.2f")) _state.ShadowStrength = str;

        float blur = _state.ShadowBlurRadius;
        if (ImGui.SliderFloat("Spatial Denoise Blur Radius", ref blur, 0f, 4f, "%.2f")) _state.ShadowBlurRadius = blur;

        float sky = _state.SkyCutoff;
        if (ImGui.SliderFloat("Sky Depth Cutoff", ref sky, 0.5f, 1f, "%.3f")) _state.SkyCutoff = sky;

        ImGui.Spacing();
        if (ImGui.Button("Reset Shadow Defaults"))
            _state.ResetShadowDefaults();
    }

    private void DrawStudioDebugTab()
    {
        ImGui.TextDisabled("Studio Darkroom & Backdrop Falloff:");

        float dim = _state.SceneDimming;
        if (ImGui.SliderFloat("Studio Darkroom (Dim Scene)", ref dim, 0f, 0.95f, "%.2f")) _state.SceneDimming = dim;

        float bgDim = _state.BackdropDimming;
        if (ImGui.SliderFloat("Backdrop Falloff (Darken BG)", ref bgDim, 0f, 1f, "%.2f")) _state.BackdropDimming = bgDim;

        float bgStart = _state.BackdropStart;
        if (ImGui.SliderFloat("Backdrop Start (m)", ref bgStart, 0.2f, 15f, "%.2f m")) _state.BackdropStart = bgStart;

        float bgRange = _state.BackdropRange;
        if (ImGui.SliderFloat("Backdrop Fade Range (m)", ref bgRange, 0.5f, 30f, "%.2f m")) _state.BackdropRange = bgRange;

        float dScale = _state.DepthScaleMultiplier;
        if (ImGui.SliderFloat("Depth Scale Calibration", ref dScale, 0.1f, 5f, "%.2fx")) _state.DepthScaleMultiplier = dScale;

        ImGui.Separator();
        ImGui.TextDisabled("Viewport Diagnostic & Split Comparison:");

        int dbg = _state.DebugView;
        if (ImGui.Combo("Debug View Mode", ref dbg, DebugViews, DebugViews.Length)) _state.DebugView = dbg;

        if (_state.DebugView == 4)
        {
            float split = _state.SplitPosition;
            if (ImGui.SliderFloat("Split Line Position", ref split, 0f, 1f, "%.2f")) _state.SplitPosition = split;
        }
    }

    private void DrawPresetsTab()
    {
        ImGui.TextDisabled("Character-Relative Studio Presets (Lights + Material + Shadows):");
        ImGui.InputText("Preset Name", ref _newPresetName, 64);
        ImGui.SameLine();
        if (ImGui.Button("Save"))
        {
            var safe = string.Concat(_newPresetName.Trim().Split(Path.GetInvalidFileNameChars()));
            if (!string.IsNullOrWhiteSpace(safe) && TryGetSubjectTransform(out var cPos, out var cFwd))
            {
                var path = Path.Combine(_presetDir, safe + ".json");
                _state.SavePresetToFile(path, cPos, cFwd);
                RefreshPresetList();
                _presetStatus = $"Saved: {safe}.json";
            }
        }

        if (!string.IsNullOrEmpty(_presetStatus))
            ImGui.TextColored(new Vector4(0.4f, 0.9f, 0.6f, 1f), _presetStatus);

        ImGui.Separator();

        if (_presetFiles.Length == 0)
        {
            ImGui.TextDisabled("No saved presets yet.");
        }
        else
        {
            for (int i = 0; i < _presetFiles.Length; i++)
            {
                var f = _presetFiles[i];
                var shortName = Path.GetFileNameWithoutExtension(f);
                ImGui.PushID($"p_{i}");
                if (ImGui.Button("Load", new Vector2(46, 20)))
                {
                    if (TryGetSubjectTransform(out var cPos, out var cFwd) && _state.LoadPresetFromFile(f, cPos, cFwd))
                        _presetStatus = $"Loaded: {shortName}";
                }
                ImGui.SameLine();
                ImGui.TextUnformatted(shortName);
                ImGui.SameLine();
                if (ImGui.SmallButton("Del"))
                {
                    try { File.Delete(f); RefreshPresetList(); _presetStatus = $"Deleted: {shortName}"; } catch { }
                    ImGui.PopID();
                    break;
                }
                ImGui.PopID();
            }
        }
    }

    private void DrawViewportImGuizmo()
    {
        if (_state.SelectedLightIndex < 0 || _state.SelectedLightIndex >= _state.Lights.Count)
            return;

        var vp = ImGui.GetMainViewport();
        if (vp.Size.X < 10f || vp.Size.Y < 10f)
            return;

        ImGuizmo.BeginFrame();
        ImGuizmo.SetOrthographic(false);
        ImGuizmo.AllowAxisFlip(false);
        ImGuizmo.SetDrawlist(ImGui.GetBackgroundDrawList());
        ImGuizmo.SetRect(vp.Pos.X, vp.Pos.Y, vp.Size.X, vp.Size.Y);

        var view = new Matrix4x4(
            _camRight.X, _camUp.X, -_camForward.X, 0f,
            _camRight.Y, _camUp.Y, -_camForward.Y, 0f,
            _camRight.Z, _camUp.Z, -_camForward.Z, 0f,
            -Vector3.Dot(_camPos, _camRight),
            -Vector3.Dot(_camPos, _camUp),
            Vector3.Dot(_camPos, _camForward),
            1f);
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(_camFovRad, _camAspect, MathF.Max(_camNear, 0.05f), 1000f);

        var light = _state.Lights[_state.SelectedLightIndex];
        var editPos = _state.EditTargetMode ? light.WorldTarget : light.WorldPos;
        var model = Matrix4x4.CreateTranslation(editPos);

        ImGuizmo.SetID(4200 + _state.SelectedLightIndex * 2 + (_state.EditTargetMode ? 1 : 0));
        if (ImGuizmo.Manipulate(ref view, ref proj, ImGuizmoOperation.Translate, ImGuizmoMode.World, ref model))
        {
            var newPos = model.Translation;
            if (_state.EditTargetMode)
                light.WorldTarget = newPos;
            else
                light.WorldPos = newPos;
        }
    }
}
