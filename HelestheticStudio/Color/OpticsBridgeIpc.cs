using System.IO.MemoryMappedFiles;
using System.Numerics;
using System.Runtime.InteropServices;

namespace HelestheticStudio;

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct HOBridgeDataV1
{
    public uint Magic;            // 'HOD1'
    public uint Version;          // 1
    public uint Sequence;
    public uint Active;           // 0 = Passthrough, 1 = Active DoF
    public uint RequestEnableSeq;
    public uint Pad0;

    public fixed float Lens0[4];    // focalLength, fNumber, sensorWidth, farMeters
    public fixed float Lens1[4];    // blurScale, maxBlur, focusDistance, focusSpeed
    public fixed float Focus0[4];   // focusPointX, focusPointY, autoFocusRadius, 0
    public fixed int   FocusInt[4]; // autoFocus, autoFocusMode, debugMode, samples
    public fixed float Bokeh0[4];   // bladeRotDeg, bladeCurvature, anamorphicRatio, highlightBoost
    public fixed float Bokeh1[4];   // highlightThreshold, edgeBright, catEye, chromAb
    public fixed int   BokehInt[4]; // blades, useJitter, enablePostFilter, 0
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct HOBridgeStatusV1
{
    public uint Magic;            // 'HOS1'
    public uint Version;          // 1
    public uint BridgeHeartbeat;
    public uint ShaderState;      // 0 = Not Found, 1 = Loaded Disabled, 2 = Loaded & Enabled
    public uint EffectsEnabled;
    public uint BridgeVersion;
    public uint HasUniforms;
    public uint Pad;
}

public sealed unsafe class OpticsBridgeIpc : IDisposable
{
    private const uint IpcMagic = 0x484F4432u;     // 'HOD2'
    private const uint IpcVersion = 2u;
    private static readonly string IpcMapName = $@"Local\HelestheticOpticsIPC_v2_{Environment.ProcessId}";

    private const uint StatusMagic = 0x484F5332u;  // 'HOS2'
    private const uint StatusVersion = 2u;
    private static readonly string StatusMapName = $@"Local\HelestheticOpticsStatus_v2_{Environment.ProcessId}";

    private readonly MemoryMappedFile? _mmf;
    private readonly MemoryMappedViewAccessor? _view;
    private uint _sequence; // Always even when idle; odd during seqlock write

    private MemoryMappedFile? _statusMmf;
    private MemoryMappedViewAccessor? _statusView;
    private uint _lastHeartbeat;
    private int _staleStatusFrames = 999;
    private int _statusRetryCooldown;

    public uint BridgeVersion { get; private set; }
    public bool IsReady => _view != null;

    public OpticsBridgeIpc()
    {
        try
        {
            int size = sizeof(HOBridgeDataV1);
            _mmf = MemoryMappedFile.CreateOrOpen(IpcMapName, size, MemoryMappedFileAccess.ReadWrite);
            _view = _mmf.CreateViewAccessor(0, size, MemoryMappedFileAccess.ReadWrite);
        }
        catch
        {
            try { _view?.Dispose(); } catch { }
            try { _mmf?.Dispose(); } catch { }
            _view = null;
            _mmf = null;
        }
    }

    public void Publish(
        OpticsDofSettings opt,
        bool active,
        float effectiveFocalMm,
        Vector2 effectiveFocusUV,
        int debugMode,
        uint requestEnableSeq,
        uint stackMode = 0u,
        uint stackEpoch = 0u)
    {
        if (_view == null) return;
        uint oddSeq = _sequence + 1u;
        uint evenSeq = _sequence + 2u;
        _sequence = evenSeq;

        HOBridgeDataV1 data = default;
        data.Magic            = IpcMagic;
        data.Version          = IpcVersion;
        data.Sequence         = oddSeq;
        data.Active           = active ? 1u : 0u;
        data.RequestEnableSeq = requestEnableSeq;

        bool useAutoFocus = opt.FocusMode != 2;
        int packedStack = unchecked((int)((stackMode & 3u) | ((stackEpoch & 0xFFFFFFu) << 4)));

        // Portrait Auto-Blur zero-ABI-break packing (Focus0[3] + Pad0)
        float portraitZoneM = opt.PortraitAutoBlur ? Math.Clamp(opt.PortraitSubjectZone, 0.15f, 5.0f) : 0f;
        uint falloffMm = (uint)Math.Clamp((int)MathF.Round(opt.PortraitBgFalloff * 1000f), 100, 4000);
        uint portraitFlags = falloffMm
                           | (opt.PortraitBlurForeground ? (1u << 16) : 0u)
                           | (opt.PortraitApplyToStack   ? (1u << 17) : 0u);
        data.Pad0 = portraitFlags;

        Set4F(data.Lens0, effectiveFocalMm, opt.FNumber, opt.SensorWidth, opt.FarMeters);
        Set4F(data.Lens1, opt.BlurScale, opt.MaxBlur, opt.ManualFocusMeters, opt.FocusSpeed);
        Set4F(data.Focus0, effectiveFocusUV.X, effectiveFocusUV.Y, opt.AutoFocusRadius, portraitZoneM);
        Set4I(data.FocusInt, useAutoFocus ? 1 : 0, opt.AutoFocusMetering, debugMode, opt.Samples);
        Set4F(data.Bokeh0, opt.BladeRotation, opt.BladeCurvature, opt.AnamorphicRatio, opt.HighlightBoost);
        Set4F(data.Bokeh1, opt.HighlightThreshold, opt.EdgeBright, opt.CatEye, opt.ChromaticAberration);
        Set4I(data.BokehInt, opt.Blades, opt.UseJitter ? 1 : 0, opt.EnablePostFilter ? 1 : 0, packedStack);

        try
        {
            _view.Write(8, oddSeq);
            Thread.MemoryBarrier();
            _view.Write(0, ref data);
            Thread.MemoryBarrier();
            _view.Write(8, evenSeq);
        }
        catch { }
    }

    public ColorConnectionStatus PollStatus()
    {
        if (_statusView == null)
        {
            if (_statusRetryCooldown > 0)
            {
                _statusRetryCooldown--;
                return ColorConnectionStatus.BridgeNotInstalled;
            }
            _statusRetryCooldown = 60;

            try
            {
                _statusMmf = MemoryMappedFile.OpenExisting(StatusMapName, MemoryMappedFileRights.Read);
                _statusView = _statusMmf.CreateViewAccessor(0, sizeof(HOBridgeStatusV1), MemoryMappedFileAccess.Read);
            }
            catch
            {
                CloseStatus();
                return ColorConnectionStatus.BridgeNotInstalled;
            }
        }

        HOBridgeStatusV1 st;
        try
        {
            _statusView.Read(0, out st);
        }
        catch
        {
            CloseStatus();
            return ColorConnectionStatus.BridgeNotInstalled;
        }

        if (st.Magic != StatusMagic || st.Version != StatusVersion)
            return ColorConnectionStatus.BridgeNotInstalled;

        if (st.BridgeHeartbeat != _lastHeartbeat)
        {
            _lastHeartbeat = st.BridgeHeartbeat;
            _staleStatusFrames = 0;
        }
        else if (_staleStatusFrames < 1000)
        {
            _staleStatusFrames++;
        }

        if (_staleStatusFrames > 90)
            return ColorConnectionStatus.BridgeNotInstalled;

        BridgeVersion = st.BridgeVersion;

        if (st.EffectsEnabled == 0)
            return ColorConnectionStatus.ReShadeEffectsOff;
        if (st.ShaderState == 0 || st.HasUniforms == 0)
            return ColorConnectionStatus.ShaderNotFound;
        if (st.ShaderState == 1)
            return ColorConnectionStatus.ShaderDisabled;

        return ColorConnectionStatus.ConnectedAndEnabled;
    }

    private void CloseStatus()
    {
        try { _statusView?.Dispose(); } catch { }
        try { _statusMmf?.Dispose(); } catch { }
        _statusView = null;
        _statusMmf = null;
    }

    private static void Set4F(float* dst, float x, float y, float z, float w)
    {
        dst[0] = x; dst[1] = y; dst[2] = z; dst[3] = w;
    }

    private static void Set4I(int* dst, int x, int y, int z, int w)
    {
        dst[0] = x; dst[1] = y; dst[2] = z; dst[3] = w;
    }

    public void Dispose()
    {
        if (_view != null)
        {
            try
            {
                uint oddSeq = _sequence + 1u;
                uint evenSeq = _sequence + 2u;
                _sequence = evenSeq;

                HOBridgeDataV1 off = default;
                off.Magic = IpcMagic;
                off.Version = IpcVersion;
                off.Sequence = oddSeq;
                off.Active = 0;
                _view.Write(8, oddSeq);
                Thread.MemoryBarrier();
                _view.Write(0, ref off);
                Thread.MemoryBarrier();
                _view.Write(8, evenSeq);
            }
            catch { }
        }

        CloseStatus();
        try { _view?.Dispose(); } catch { }
        try { _mmf?.Dispose(); } catch { }
    }
}
