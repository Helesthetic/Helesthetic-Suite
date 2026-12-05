using System.IO.MemoryMappedFiles;
using System.Numerics;
using System.Runtime.InteropServices;

namespace HelestheticStudio;

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct HGRBridgeDataV1
{
    public uint Magic;
    public uint Version;
    public uint Sequence;
    public uint Active;           // 0 = Standalone, 1 = Bridge Active, 2 = Bridge Standby/OFF
    public uint RequestEnableSeq; // 1-Click Enable Helesthetic_GodRays
    public uint RequestReloadSeq; // 1-Click Reload ReShade/GShade Effects (v1.3.1+)

    public fixed float Source0[4];  // lightPosX, lightPosY, sourceRadius, falloff
    public fixed float Ray0[4];     // density, decay, weight, intensity
    public fixed float Color0[4];   // rayTintR, rayTintG, rayTintB, coreGradient
    public fixed float Thresh0[4];  // threshold, softness, skyDepth, depthSoftness
    public fixed float Depth0[4];   // fgOcclusion, occlusionRange, bilateralSharpness, reserved
    public fixed int FlagsInt[4];   // samples, debugView, flagsBitmask, reserved
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct HGRBridgeStatusV1
{
    public uint Magic;
    public uint Version;
    public uint BridgeHeartbeat;
    public uint ShaderState;
    public uint EffectsEnabled;
    public uint BridgeVersion;
    public uint HasUniforms;
    public uint ReloadCompletedCount;
}

public sealed unsafe class GodRaysBridgeIpc : IDisposable
{
    public const uint IpcMagic = 0x48475231u;     // 'HGR1'
    public const uint IpcVersion = 1u;
    public static string IpcName { get; } = $@"Local\HelestheticGodRaysIPC_v1_{Environment.ProcessId}";

    public const uint StatusMagic = 0x48525331u;  // 'HRS1'
    public const uint StatusVersion = 1u;
    public static string StatusName { get; } = $@"Local\HelestheticGodRaysStatus_v1_{Environment.ProcessId}";

    private MemoryMappedFile? _mmf;
    private MemoryMappedViewAccessor? _accessor;
    private uint _sequence;

    private MemoryMappedFile? _statusMmf;
    private MemoryMappedViewAccessor? _statusAccessor;
    private uint _lastHeartbeat;
    private int _stalePolls = 999;
    private int _statusRetryCooldown;

    public uint BridgeVersion { get; private set; }
    public bool HasUniforms { get; private set; }
    public uint ReloadCompletedCount { get; private set; }
    public bool IsReady => _accessor != null;

    public GodRaysBridgeIpc()
    {
        try
        {
            int size = Marshal.SizeOf<HGRBridgeDataV1>();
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
                _statusAccessor = _statusMmf.CreateViewAccessor(0, Marshal.SizeOf<HGRBridgeStatusV1>(), MemoryMappedFileAccess.Read);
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
            _statusAccessor.Read(0, out HGRBridgeStatusV1 st);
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
            ReloadCompletedCount = st.ReloadCompletedCount;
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
            HasUniforms = false;
            return ShaderConnectionStatus.BridgeNotInstalled;
        }
    }

    public void Publish(
        GodRaysState state,
        bool active,
        bool directionalMode,
        Vector2 effectiveUVOrDir,
        float effectiveIntensity,
        uint enableReqSeq,
        uint reloadReqSeq = 0,
        float lightDepth = 0f)
    {
        if (_accessor == null) return;

        var s = state.Settings;
        int flagsBitmask =
            (s.ShowLightPos    ? 1  : 0) |
            (s.UseJitter       ? 2  : 0) |
            (s.ScreenBlend     ? 4  : 0) |
            (s.LinearWorkflow  ? 8  : 0) |
            (s.UseDepth        ? 16 : 0) |
            (directionalMode   ? 32 : 0);

        uint oddSeq = _sequence + 1u;
        uint evenSeq = _sequence + 2u;
        _sequence = evenSeq;

        HGRBridgeDataV1 data = default;
        data.Magic = IpcMagic;
        data.Version = IpcVersion;
        data.Sequence = oddSeq;
        data.Active = active ? 1u : 2u; // 1 = Active, 2 = Standby/OFF passthrough
        data.RequestEnableSeq = enableReqSeq;
        data.RequestReloadSeq = reloadReqSeq;

        data.Source0[0] = effectiveUVOrDir.X;
        data.Source0[1] = effectiveUVOrDir.Y;
        data.Source0[2] = s.SourceRadius;
        data.Source0[3] = s.Falloff;

        data.Ray0[0] = s.Density;
        data.Ray0[1] = s.Decay;
        data.Ray0[2] = s.Weight;
        data.Ray0[3] = effectiveIntensity;

        data.Color0[0] = s.RayTint.X;
        data.Color0[1] = s.RayTint.Y;
        data.Color0[2] = s.RayTint.Z;
        data.Color0[3] = s.CoreGradient;

        data.Thresh0[0] = s.Threshold;
        data.Thresh0[1] = s.Softness;
        data.Thresh0[2] = s.SkyDepth;
        data.Thresh0[3] = s.DepthSoftness;

        data.Depth0[0] = s.ForegroundOcclusion;
        data.Depth0[1] = s.OcclusionRange;
        data.Depth0[2] = s.BilateralSharpness;
        data.Depth0[3] = float.IsFinite(lightDepth) ? Math.Clamp(lightDepth, 0f, 1f) : 0f;

        data.FlagsInt[0] = Math.Clamp(s.Samples, 16, 128);
        data.FlagsInt[1] = Math.Clamp(state.DebugView, 0, 2);
        data.FlagsInt[2] = flagsBitmask;
        data.FlagsInt[3] = 0;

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

                // Write Active = 0 so shader seamlessly reverts to Standalone UI mode on unload
                HGRBridgeDataV1 off = default;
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
