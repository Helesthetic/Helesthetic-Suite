using System.IO.MemoryMappedFiles;
using System.Numerics;
using System.Runtime.InteropServices;

namespace HelestheticStudio;

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct HSStagePropV1
{
    public int Enabled;
    public int ShapeType;
    public int StyleMode;
    public int Flags;

    public fixed float ViewPos[4];
    public fixed float ViewRight[4];
    public fixed float ViewUp[4];
    public fixed float ViewFwd[4];

    public fixed float BaseColor[4];
    public fixed float AccentColor[4];
    public fixed float Params0[4];
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct HSStageDataV1
{
    public uint Magic;
    public uint Version;
    public uint Sequence;
    public uint Active;

    public uint RequestEnableSeq;
    public int PropCount;
    public int SelectedPropIdx;
    public int DebugView;

    public float FovDegrees;
    public float DepthScale;
    public float SkyCutoff;
    public float ShowWireframes;

    public fixed float SubjectViewPos[4];
    public fixed float MistParams0[4];
    public fixed float MistParams1[4];
    public fixed float MistParams2[4];

    public fixed byte PropsRaw[StageState.MaxProps * 128];
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct HSStageStatusV1
{
    public uint Magic;
    public uint Version;
    public uint BridgeHeartbeat;
    public uint ShaderState;
    public uint EffectsEnabled;
    public uint BridgeVersion;
    public uint HasUniforms;
    public uint Pad;
}

public sealed unsafe class StageBridgeIpc : IDisposable
{
    public const uint IpcMagic = 0x48535432u;     // 'HST2' (v2: 16 props)
    public const uint IpcVersion = 2u;
    public static string IpcName { get; } = $@"Local\HelestheticStageIPC_v2_{Environment.ProcessId}";

    public const uint StatusMagic = 0x48545331u;  // 'HTS1'
    public const uint StatusVersion = 1u;
    public static string StatusName { get; } = $@"Local\HelestheticStageStatus_v1_{Environment.ProcessId}";

    private MemoryMappedFile? _mmf;
    private MemoryMappedViewAccessor? _accessor;
    private uint _sequence;
    private uint _enableReqSeq;

    private MemoryMappedFile? _statusMmf;
    private MemoryMappedViewAccessor? _statusAccessor;
    private uint _lastHeartbeat;
    private int _stalePolls = 999;
    private int _statusRetryCooldown;

    public uint BridgeVersion { get; private set; }
    public bool HasUniforms { get; private set; }
    public bool IsReady => _accessor != null;
    public StageTextBaker TextBaker { get; } = new();

    public StageBridgeIpc()
    {
        try
        {
            int size = Marshal.SizeOf<HSStageDataV1>();
            _mmf = MemoryMappedFile.CreateOrOpen(IpcName, size, MemoryMappedFileAccess.ReadWrite);
            _accessor = _mmf.CreateViewAccessor(0, size, MemoryMappedFileAccess.Write);
        }
        catch
        {
            Dispose();
        }
    }

    public void RequestEnable() => _enableReqSeq++;

    public ShaderConnectionStatus PollStatus()
    {
        if (_statusAccessor == null)
        {
            if (_statusRetryCooldown > 0)
            {
                _statusRetryCooldown--;
                return ShaderConnectionStatus.BridgeNotInstalled;
            }
            _statusRetryCooldown = 60;

            try
            {
                _statusMmf = MemoryMappedFile.OpenExisting(StatusName, MemoryMappedFileRights.Read);
                _statusAccessor = _statusMmf.CreateViewAccessor(0, Marshal.SizeOf<HSStageStatusV1>(), MemoryMappedFileAccess.Read);
            }
            catch
            {
                CloseStatus();
                BridgeVersion = 0;
                HasUniforms = false;
                return ShaderConnectionStatus.BridgeNotInstalled;
            }
        }

        try
        {
            _statusAccessor.Read(0, out HSStageStatusV1 st);
            if (st.Magic != StatusMagic || st.Version != StatusVersion)
            {
                HasUniforms = false;
                return ShaderConnectionStatus.BridgeNotInstalled;
            }

            if (st.BridgeHeartbeat != _lastHeartbeat)
            {
                _lastHeartbeat = st.BridgeHeartbeat;
                _stalePolls = 0;
            }
            else if (_stalePolls < 1000)
            {
                _stalePolls++;
            }

            if (_stalePolls > 90)
            {
                HasUniforms = false;
                return ShaderConnectionStatus.BridgeNotInstalled;
            }

            BridgeVersion = st.BridgeVersion;
            HasUniforms = st.HasUniforms != 0;

            if (st.ShaderState == 0) return ShaderConnectionStatus.ShaderNotInstalled;
            if (st.EffectsEnabled == 0) return ShaderConnectionStatus.ReshadeEffectsOff;
            if (st.ShaderState == 1) return ShaderConnectionStatus.ShaderDisabled;
            return ShaderConnectionStatus.ShaderEnabled;
        }
        catch
        {
            CloseStatus();
            HasUniforms = false;
            return ShaderConnectionStatus.BridgeNotInstalled;
        }
    }

    public void WriteFrame(
        StageState stage,
        StudioState studio,
        SharedCameraTracker cam,
        Vector3 subjectFeetWorld,
        bool isGpose,
        bool hideGizmosForPhoto,
        float multiActorMaxViewDepth = 0f)
    {
        if (_accessor == null) return;

        bool activeNow = stage.Enabled && (!stage.GposeOnly || isGpose) && stage.HasActiveProps() && cam.HasCamera;
        uint activeCode = activeNow ? 1u : (stage.Enabled && stage.GposeOnly && !isGpose ? 2u : 0u);

        HSStageDataV1 data = default;
        data.Magic = IpcMagic;
        data.Version = IpcVersion;
        data.Active = activeCode;
        data.RequestEnableSeq = _enableReqSeq;

        int propCount = Math.Min(stage.Props.Count, StageState.MaxProps);
        data.PropCount = propCount;
        data.SelectedPropIdx = stage.SelectedPropIndex;
        data.DebugView = stage.DebugView;

        data.FovDegrees = cam.HasCamera ? Math.Clamp(cam.FovDeg, 10f, 120f) : 45f;
        data.DepthScale = Math.Clamp(cam.NearPlane * studio.DepthScaleMultiplier, 0.01f, 5.0f);
        data.SkyCutoff = Math.Clamp(studio.SkyCutoff, 0.50f, 0.9999f);
        data.ShowWireframes = (stage.ShowWireframes && !hideGizmosForPhoto && isGpose) ? 1.0f : 0.0f;

        Vector3 subjView = cam.HasCamera ? cam.WorldToShaderView(subjectFeetWorld) : new Vector3(0f, -0.5f, 3.0f);
        float subjDepth = MathF.Max(subjView.Z, 0.25f);
        if (cam.HasCamera)
        {
            // Protect the full character silhouette from any vertical camera angle (low-angle / worm's-eye & top-down!)
            Vector3 headStandView = cam.WorldToShaderView(subjectFeetWorld + new Vector3(0f, 1.85f, 0f));
            subjDepth = MathF.Max(subjDepth, headStandView.Z);
            if (cam.HasTargetTrack && float.IsFinite(cam.TrackedDistanceMeters))
                subjDepth = MathF.Max(subjDepth, cam.TrackedDistanceMeters);
        }
        data.SubjectViewPos[0] = subjView.X;
        data.SubjectViewPos[1] = subjView.Y;
        data.SubjectViewPos[2] = subjView.Z;
        data.SubjectViewPos[3] = subjDepth;

        // Reserved Fase 2 Mist parameters
        data.MistParams0[0] = stage.MistEnabled ? 1f : 0f;
        data.MistParams0[1] = stage.MistDensity;
        data.MistParams0[2] = stage.MistHeight;
        data.MistParams0[3] = stage.MistStartDist;
        data.MistParams1[0] = stage.MistColor.X;
        data.MistParams1[1] = stage.MistColor.Y;
        data.MistParams1[2] = stage.MistColor.Z;
        data.MistParams1[3] = stage.MistLightReact;
        data.MistParams2[0] = stage.MistNoiseStrength;
        data.MistParams2[1] = stage.MistNoiseScale;
        data.MistParams2[2] = stage.MistSeed;
        data.MistParams2[3] = stage.MistFloorOffsetY;

        if (activeNow)
        {
            // Keep HD 3D Text SDF atlas synced (0.00 ms unless text/font actually changed)
            TextBaker.SyncProps(stage);

            HSStagePropV1* propPtr = (HSStagePropV1*)data.PropsRaw;
            for (int i = 0; i < propCount; i++)
            {
                var p = stage.Props[i];
                HSStagePropV1 gp = default;
                gp.Enabled = p.Enabled ? 1 : 0;
                gp.ShapeType = p.ShapeType;
                gp.StyleMode = p.StyleMode;

                p.GetWorldBasis(out var wR, out var wU, out var wF);
                Vector3 vR = ToViewDir(cam, wR);
                Vector3 vU = ToViewDir(cam, wU);
                Vector3 vF = ToViewDir(cam, wF);

                if (p.ShapeType == 2)
                {
                    // True 3D Extruded Typography (Shape 2, Dual-Zone slots 0..15)
                    if (p.AssignedTextSlot < 0 || p.AssignedTextSlot >= StageTextBaker.TotalSlots)
                        gp.Enabled = 0;

                    int slot = Math.Clamp(p.AssignedTextSlot, 0, StageTextBaker.TotalSlots - 1);
                    int flags = (slot & 0xF) << 8;
                    if (p.ShowWireframe && stage.IsPropSelected(i)) flags |= 1;
                    if (p.ReceiveLighting) flags |= 2;
                    if (p.DepthOcclude) flags |= 4;
                    gp.Flags = flags;

                    Vector3 vp = cam.WorldToShaderView(p.WorldPos);
                    gp.ViewPos[0] = vp.X; gp.ViewPos[1] = vp.Y; gp.ViewPos[2] = vp.Z; gp.ViewPos[3] = Math.Clamp(p.TextHeight, 0.12f, 8.0f);
                    gp.ViewRight[0] = vR.X; gp.ViewRight[1] = vR.Y; gp.ViewRight[2] = vR.Z; gp.ViewRight[3] = Math.Clamp(p.ExtrudeDepth, 0.003f, 1.5f);
                    gp.ViewUp[0] = vU.X; gp.ViewUp[1] = vU.Y; gp.ViewUp[2] = vU.Z; gp.ViewUp[3] = Math.Clamp(p.BakedHalfWidthRatio, 0.15f, 2.05f);
                    gp.ViewFwd[0] = vF.X; gp.ViewFwd[1] = vF.Y; gp.ViewFwd[2] = vF.Z; gp.ViewFwd[3] = Math.Clamp(p.BevelRadius, 0.0f, 0.12f);

                    gp.BaseColor[0] = p.BaseColor.X; gp.BaseColor[1] = p.BaseColor.Y; gp.BaseColor[2] = p.BaseColor.Z; gp.BaseColor[3] = p.Roughness;
                    gp.AccentColor[0] = p.AccentColor.X; gp.AccentColor[1] = p.AccentColor.Y; gp.AccentColor[2] = p.AccentColor.Z; gp.AccentColor[3] = p.AmbientLift;

                    gp.Params0[0] = p.LightResponse;
                    gp.Params0[1] = Math.Clamp(p.EmissiveGlow, 0.0f, 4.0f);
                    gp.Params0[2] = Math.Clamp(p.EdgeFeather, 0.002f, 0.50f);
                    gp.Params0[3] = Math.Clamp(p.CurveAngleDeg, -180f, 180f) * (MathF.PI / 180f);
                }
                else
                {
                    // Cyclorama Cove (0) / Flat Backdrop (1)
                    int flags = 0;
                    if (p.ShowWireframe && stage.IsPropSelected(i)) flags |= 1;
                    if (p.ReceiveLighting) flags |= 2;
                    if (p.CastGroundShadow) flags |= 4;
                    if (p.ReplaceFloor) flags |= 8;
                    gp.Flags = flags;

                    Vector3 worldAnchor = p.WorldPos + new Vector3(0f, p.FloorOffsetY, 0f);
                    Vector3 vp = cam.WorldToShaderView(worldAnchor);

                    float effSubjDepth = p.IncludeAllGposeActors
                        ? MathF.Max(subjDepth, multiActorMaxViewDepth)
                        : subjDepth;
                    float cutoffDist = p.UseAutoCutoff
                        ? Math.Clamp(effSubjDepth + p.AutoCutoffOffset, 0.25f, 80f)
                        : Math.Clamp(p.ManualCutoffDist, 0.25f, 80f);

                    gp.ViewPos[0] = vp.X; gp.ViewPos[1] = vp.Y; gp.ViewPos[2] = vp.Z; gp.ViewPos[3] = p.Width;
                    gp.ViewRight[0] = vR.X; gp.ViewRight[1] = vR.Y; gp.ViewRight[2] = vR.Z; gp.ViewRight[3] = p.CoveRadius;
                    gp.ViewUp[0] = vU.X; gp.ViewUp[1] = vU.Y; gp.ViewUp[2] = vU.Z; gp.ViewUp[3] = p.WallDist;
                    gp.ViewFwd[0] = vF.X; gp.ViewFwd[1] = vF.Y; gp.ViewFwd[2] = vF.Z; gp.ViewFwd[3] = cutoffDist;

                    gp.BaseColor[0] = p.BaseColor.X; gp.BaseColor[1] = p.BaseColor.Y; gp.BaseColor[2] = p.BaseColor.Z; gp.BaseColor[3] = p.Roughness;
                    gp.AccentColor[0] = p.AccentColor.X; gp.AccentColor[1] = p.AccentColor.Y; gp.AccentColor[2] = p.AccentColor.Z; gp.AccentColor[3] = p.AmbientLift;

                    gp.Params0[0] = p.LightResponse;
                    gp.Params0[1] = p.GroundShadow;
                    gp.Params0[2] = p.EdgeFeather;
                    gp.Params0[3] = p.GroundShadowRadius;
                }

                propPtr[i] = gp;
            }
        }

        // Lock-free seqlock write
        try
        {
            uint oddSeq = (_sequence + 1u) | 1u;
            uint evenSeq = oddSeq + 1u;
            _sequence = evenSeq;

            data.Sequence = oddSeq;
            _accessor.Write(8, oddSeq);
            Thread.MemoryBarrier();
            _accessor.Write(0, ref data);
            Thread.MemoryBarrier();
            _accessor.Write(8, evenSeq);
        }
        catch
        {
            // Ignore transient IPC failures
        }
    }

    private static Vector3 ToViewDir(SharedCameraTracker cam, Vector3 worldDir)
    {
        var v = new Vector3(
            Vector3.Dot(worldDir, cam.CamRight),
            Vector3.Dot(worldDir, cam.CamUp),
            Vector3.Dot(worldDir, cam.CamForward));
        float len = v.Length();
        return len > 1e-5f ? v / len : Vector3.UnitZ;
    }

    private void CloseStatus()
    {
        _statusAccessor?.Dispose(); _statusAccessor = null;
        _statusMmf?.Dispose(); _statusMmf = null;
    }

    public void Dispose()
    {
        if (_accessor != null)
        {
            try
            {
                _accessor.Write(12, 0u); // Active = 0 passthrough on unload
            }
            catch { }
        }
        TextBaker.Dispose();
        CloseStatus();
        _accessor?.Dispose(); _accessor = null;
        _mmf?.Dispose(); _mmf = null;
    }
}
