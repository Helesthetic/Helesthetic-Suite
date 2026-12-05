using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;

namespace HelestheticStudio;

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct HGBridgeDataV1
{
    public uint Magic;
    public uint Version;
    public uint Sequence;
    public uint Active;
    public uint RequestEnableSeq;
    public uint Pad0;

    public fixed float GI0[4];      // giIntensity, giSaturation, skyBounceIntensity, emissiveBoost
    public fixed float GI1[4];      // highlightClamp, aoIntensity, aoPower, multiBounceAOStrength
    public fixed float Ray0[4];     // rayRadius, aoRadius, maxScreenRadius, thickness
    public fixed float Ray1[4];     // normalBias, liveFovDeg, cameraMotionDelta, splitPosition
    public fixed float Denoise0[4]; // temporalStrength, antiGhosting, denoiseRadius, edgeSharpness
    public fixed float Fade0[4];    // highlightProtection, fadeOutStart, fadeOutEnd, 0
    public fixed int ModesInt[4];   // sliceCount, stepsPerDirection, enableTemporal, debugView
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct HGBridgeStatusV1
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

public sealed unsafe class SsgiBridgeIpc : IDisposable
{
    public const uint IpcMagic = 0x48534732u;    // 'HSG2'
    public const uint IpcVersion = 2u;
    public static string IpcName { get; } = $@"Local\HelestheticSsgiIPC_v2_{Environment.ProcessId}";

    public const uint StatusMagic = 0x48475332u; // 'HGS2'
    public const uint StatusVersion = 2u;
    public static string StatusName { get; } = $@"Local\HelestheticSsgiStatus_v2_{Environment.ProcessId}";

    private MemoryMappedFile? _mmf;
    private MemoryMappedViewAccessor? _accessor;
    private uint _sequence; // Always even when idle; odd during seqlock write

    private MemoryMappedFile? _statusMmf;
    private MemoryMappedViewAccessor? _statusAccessor;
    private uint _lastHeartbeat;
    private int _stalePolls = 999;
    private int _statusRetryCooldown;

    public uint BridgeVersion { get; private set; }
    public bool IsReady => _accessor != null;

    public SsgiBridgeIpc()
    {
        try
        {
            int size = Marshal.SizeOf<HGBridgeDataV1>();
            _mmf = MemoryMappedFile.CreateOrOpen(IpcName, size, MemoryMappedFileAccess.ReadWrite);
            _accessor = _mmf.CreateViewAccessor(0, size, MemoryMappedFileAccess.Write);
        }
        catch
        {
            Dispose();
        }
    }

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
                _statusAccessor = _statusMmf.CreateViewAccessor(0, Marshal.SizeOf<HGBridgeStatusV1>(), MemoryMappedFileAccess.Read);
            }
            catch
            {
                CloseStatus();
                BridgeVersion = 0;
                return ShaderConnectionStatus.BridgeNotInstalled;
            }
        }

        try
        {
            _statusAccessor.Read(0, out HGBridgeStatusV1 st);
            if (st.Magic != StatusMagic || st.Version != StatusVersion)
                return ShaderConnectionStatus.BridgeNotInstalled;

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
                return ShaderConnectionStatus.BridgeNotInstalled;

            BridgeVersion = st.BridgeVersion;
            if (st.EffectsEnabled == 0)
                return ShaderConnectionStatus.ReshadeEffectsOff;

            return st.ShaderState switch
            {
                2 => ShaderConnectionStatus.ShaderEnabled,
                1 => ShaderConnectionStatus.ShaderDisabled,
                _ => ShaderConnectionStatus.ShaderNotInstalled,
            };
        }
        catch
        {
            CloseStatus();
            return ShaderConnectionStatus.BridgeNotInstalled;
        }
    }

    public void Publish(
        SsgiState state,
        bool active,
        bool inGpose,
        float liveFovDeg,
        float camMotionDelta,
        float darkroomSceneDimming,
        bool darkroomActive,
        uint enableReqSeq,
        float depthScale = 0.1f)
    {
        if (_accessor == null) return;

        var s = state.Settings;
        int slices = s.SliceCount;
        int steps = s.StepsPerDirection;
        float maxScreenRad = s.MaxScreenRadius;
        float tempStr = s.TemporalStrength;
        float antiGhost = s.AntiGhosting;

        if (s.QualityMode == 0) // Auto GPose Ultra / Gameplay Fast
        {
            if (inGpose)
            {
                slices = 6;
                steps = 12;
                maxScreenRad = MathF.Max(s.MaxScreenRadius, 0.28f);
                tempStr = MathF.Max(s.TemporalStrength, 0.93f);
                antiGhost = MathF.Min(s.AntiGhosting, 0.40f);
            }
            else
            {
                slices = 3;
                steps = 6;
                maxScreenRad = MathF.Min(s.MaxScreenRadius, 0.18f);
                tempStr = MathF.Min(s.TemporalStrength, 0.85f);
                antiGhost = MathF.Max(s.AntiGhosting, 0.75f);
            }
        }

        float effSkyBounce = s.SkyBounceIntensity;
        if (s.AutoDimSkyInDarkroom && darkroomActive && darkroomSceneDimming > 0.01f)
            effSkyBounce *= Math.Clamp(1f - darkroomSceneDimming * 0.85f, 0.05f, 1f);

        float effFov = s.SyncLiveCameraFov ? Math.Clamp(liveFovDeg, 12f, 120f) : Math.Clamp(s.ManualFovDeg, 20f, 120f);
        float effMotion = s.UseCameraMotionRejection ? Math.Clamp(camMotionDelta, 0f, 1f) : 0f;

        uint oddSeq = _sequence + 1u;
        uint evenSeq = _sequence + 2u;
        _sequence = evenSeq;

        HGBridgeDataV1 data = default;
        data.Magic = IpcMagic;
        data.Version = IpcVersion;
        data.Sequence = oddSeq;
        data.Active = active ? 1u : 0u;
        data.RequestEnableSeq = enableReqSeq;

        data.GI0[0] = s.GIIntensity;
        data.GI0[1] = s.GISaturation;
        data.GI0[2] = effSkyBounce;
        data.GI0[3] = s.EmissiveBoost;

        data.GI1[0] = s.HighlightClamp;
        data.GI1[1] = s.AOIntensity;
        data.GI1[2] = s.AOPower;
        data.GI1[3] = s.MultiBounceAOStrength;

        data.Ray0[0] = s.RayRadius;
        data.Ray0[1] = s.AORadius;
        data.Ray0[2] = maxScreenRad;
        data.Ray0[3] = s.Thickness;

        data.Ray1[0] = s.NormalBias;
        data.Ray1[1] = effFov;
        data.Ray1[2] = effMotion;
        data.Ray1[3] = state.SplitPos;

        data.Denoise0[0] = tempStr;
        data.Denoise0[1] = antiGhost;
        data.Denoise0[2] = s.DenoiseRadius;
        data.Denoise0[3] = s.EdgeSharpness;

        data.Fade0[0] = s.HighlightProtection;
        data.Fade0[1] = s.FadeOutStart;
        data.Fade0[2] = s.FadeOutEnd;
        data.Fade0[3] = float.IsFinite(depthScale) ? Math.Clamp(depthScale, 0.001f, 50f) : 0.1f;

        data.ModesInt[0] = slices;
        data.ModesInt[1] = steps;
        data.ModesInt[2] = s.EnableTemporal ? 1 : 0;
        data.ModesInt[3] = state.DebugView;

        try
        {
            _accessor.Write(8, oddSeq);
            Thread.MemoryBarrier();
            _accessor.Write(0, ref data);
            Thread.MemoryBarrier();
            _accessor.Write(8, evenSeq);
        }
        catch { }
    }

    private void CloseStatus()
    {
        try { _statusAccessor?.Dispose(); } catch { }
        try { _statusMmf?.Dispose(); } catch { }
        _statusAccessor = null;
        _statusMmf = null;
    }

    public void Dispose()
    {
        if (_accessor != null)
        {
            try
            {
                uint oddSeq = _sequence + 1u;
                uint evenSeq = _sequence + 2u;
                _sequence = evenSeq;

                HGBridgeDataV1 off = default;
                off.Magic = IpcMagic;
                off.Version = IpcVersion;
                off.Sequence = oddSeq;
                off.Active = 0;
                _accessor.Write(8, oddSeq);
                Thread.MemoryBarrier();
                _accessor.Write(0, ref off);
                Thread.MemoryBarrier();
                _accessor.Write(8, evenSeq);
            }
            catch { }
        }

        CloseStatus();
        try { _accessor?.Dispose(); } catch { }
        try { _mmf?.Dispose(); } catch { }
        _accessor = null;
        _mmf = null;
    }
}
