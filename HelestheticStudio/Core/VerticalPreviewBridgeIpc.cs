using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;

namespace HelestheticStudio;

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct HVPBridgeDataV1
{
    public uint Magic;
    public uint Version;
    public uint Sequence;
    public uint Active;           // 0 = Off/Passthrough, 1 = Active
    public uint RequestEnableSeq; // 1-Click Auto-Enable Helesthetic_VerticalPreview
    public uint Pad0;

    public fixed float Params0[4];  // targetAspect, offsetX, sideDimOpacity, borderOpacity
    public fixed float Params1[4];  // guideOpacity, previewScale, 0, 0
    public fixed int ModesInt[4];   // rotMode (0=Crop,1=+90CW,2=-90CCW), guideMode, guideScope, 0
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct HVPBridgeStatusV1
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

public sealed unsafe class VerticalPreviewBridgeIpc : IDisposable
{
    public const uint IpcMagic = 0x48565031u;     // 'HVP1'
    public const uint IpcVersion = 1u;
    public static string IpcName { get; } = $@"Local\HelestheticVertPrevIPC_v1_{Environment.ProcessId}";

    public const uint StatusMagic = 0x48565331u;  // 'HVS1'
    public const uint StatusVersion = 1u;
    public static string StatusName { get; } = $@"Local\HelestheticVertPrevStatus_v1_{Environment.ProcessId}";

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
    public bool IsReady => _accessor != null;

    public VerticalPreviewBridgeIpc()
    {
        try
        {
            int size = Marshal.SizeOf<HVPBridgeDataV1>();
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
                _statusAccessor = _statusMmf.CreateViewAccessor(0, Marshal.SizeOf<HVPBridgeStatusV1>(), MemoryMappedFileAccess.Read);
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
            _statusAccessor.Read(0, out HVPBridgeStatusV1 st);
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
        bool active,
        float targetAspect,
        float offsetX,
        float sideDimOpacity,
        float borderOpacity,
        float guideOpacity,
        float previewScale,
        int rotMode,
        int guideMode,
        int guideScope,
        uint enableReqSeq)
    {
        if (_accessor == null) return;

        uint oddSeq = _sequence + 1u;
        uint evenSeq = _sequence + 2u;
        _sequence = evenSeq;

        HVPBridgeDataV1 data = default;
        data.Magic = IpcMagic;
        data.Version = IpcVersion;
        data.Sequence = oddSeq;
        data.Active = active ? 1u : 0u;
        data.RequestEnableSeq = enableReqSeq;

        data.Params0[0] = targetAspect;
        data.Params0[1] = Math.Clamp(offsetX, -1f, 1f);
        data.Params0[2] = Math.Clamp(sideDimOpacity, 0f, 1f);
        data.Params0[3] = Math.Clamp(borderOpacity, 0f, 1f);

        data.Params1[0] = Math.Clamp(guideOpacity, 0f, 1f);
        data.Params1[1] = Math.Clamp(previewScale, 0.45f, 1f);
        data.Params1[2] = 0f;
        data.Params1[3] = 0f;

        data.ModesInt[0] = Math.Clamp(rotMode, 0, 2);
        data.ModesInt[1] = Math.Clamp(guideMode, 0, 6);
        data.ModesInt[2] = Math.Clamp(guideScope, 0, 1);
        data.ModesInt[3] = 0;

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

                HVPBridgeDataV1 off = default;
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
