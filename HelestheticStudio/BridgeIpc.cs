using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;

namespace HelestheticStudio;

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct HSBridgeLightV4
{
    public int Enabled;
    public int Type;        // 0=Softbox, 1=Spotlight, 2=Point, 3=Directional, 4=Tube, 5=Ring, 6=Spline
    public int Gobo;        // Spot Gobo OR Spline Shape (0=Arch, 1=S-Curve, 2=Halo Loop)
    public int CastShadow;

    public float ViewPosX;
    public float ViewPosY;
    public float ViewPosZ;
    public float Intensity;

    public float ViewTargetX;
    public float ViewTargetY;
    public float ViewTargetZ;
    public float Size;

    public float ColorR;
    public float ColorG;
    public float ColorB;
    public float Kelvin;

    public float Range;
    public float SpotAngle;      // Spot angle OR Spline mid-point along-chord offset
    public float SpotSoftness;   // Spot softness OR Spline mid-point bend radius
    public float VisibleGlow;    // Visible 3D neon glow intensity (0 = invisible)

    public float ShadowStrength; // 0.0..1.0 per-light shadow opacity multiplier
    public float ShadowSoftness; // 0.0 (hard/crisp)..2.0 (silky soft penumbra)
    public float WrapSoftness;   // 0.0 (crisp terminator)..1.0 (soft skin wrap)
    public float ExtraParam;     // Ring tube thickness OR Spline mid-point cylindrical roll angle (rad)
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct HSBridgeDataV4
{
    // Header (16 bytes)
    public uint Magic;
    public uint Version;
    public uint Sequence;
    public uint Active;           // 0=Inactive/Passthrough, 1=Active (GPose), 2=Standby Passthrough

    // Camera, Darkroom & Master (48 bytes)
    public float FovDegrees;
    public float DepthScale;
    public float SceneDimming;
    public float BackdropDimming;

    public float BackdropStart;
    public float BackdropRange;
    public float AnchorDepth;
    public float StateHash;

    public float ShowShaderGizmos;
    public float MasterExposureEV;
    public int SelectedLightIdx;
    public int LightCount;

    // Material & Skin Shading (48 bytes)
    public float SpecularStrength;
    public float SurfaceRoughness;
    public float WrapDiffuse;
    public float BacklightOcclusion;

    public float SkinSSSStrength;
    public float SkinSSSColorR;
    public float SkinSSSColorG;
    public float SkinSSSColorB;

    public float HighlightRolloff;
    public float NormalSmoothRadius;
    public float NormalEdgePreserve;
    public uint RequestEnableSeq;

    // Shadow Engine & Debug (48 bytes)
    public int EnableProgressiveShadows;
    public int MaxAccumFrames;
    public int ShadowSteps;
    public int DebugView;

    public float PenumbraScale;
    public float ShadowMaxDistance;
    public float ShadowThickness;
    public float ShadowBias;

    public float ShadowStrength;
    public float ShadowBlurRadius;
    public float SkyCutoff;
    public float SplitPosition;

    // 20 Studio Lights (20 * 96 = 1920 bytes)
    public HSBridgeLightV4 Light0;
    public HSBridgeLightV4 Light1;
    public HSBridgeLightV4 Light2;
    public HSBridgeLightV4 Light3;
    public HSBridgeLightV4 Light4;
    public HSBridgeLightV4 Light5;
    public HSBridgeLightV4 Light6;
    public HSBridgeLightV4 Light7;
    public HSBridgeLightV4 Light8;
    public HSBridgeLightV4 Light9;
    public HSBridgeLightV4 Light10;
    public HSBridgeLightV4 Light11;
    public HSBridgeLightV4 Light12;
    public HSBridgeLightV4 Light13;
    public HSBridgeLightV4 Light14;
    public HSBridgeLightV4 Light15;
    public HSBridgeLightV4 Light16;
    public HSBridgeLightV4 Light17;
    public HSBridgeLightV4 Light18;
    public HSBridgeLightV4 Light19;

    public void SetLight(int idx, HSBridgeLightV4 l)
    {
        switch (idx)
        {
            case 0:  Light0  = l; break;
            case 1:  Light1  = l; break;
            case 2:  Light2  = l; break;
            case 3:  Light3  = l; break;
            case 4:  Light4  = l; break;
            case 5:  Light5  = l; break;
            case 6:  Light6  = l; break;
            case 7:  Light7  = l; break;
            case 8:  Light8  = l; break;
            case 9:  Light9  = l; break;
            case 10: Light10 = l; break;
            case 11: Light11 = l; break;
            case 12: Light12 = l; break;
            case 13: Light13 = l; break;
            case 14: Light14 = l; break;
            case 15: Light15 = l; break;
            case 16: Light16 = l; break;
            case 17: Light17 = l; break;
            case 18: Light18 = l; break;
            case 19: Light19 = l; break;
        }
    }
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct HSBridgeStatusV1
{
    public uint Magic;
    public uint Version;
    public uint BridgeHeartbeat;
    public uint ShaderState;     // 0 = Not Installed, 1 = Installed & Disabled, 2 = Installed & Enabled
    public uint EffectsEnabled;  // 1 = ReShade global effects ON, 0 = OFF
    public uint BridgeVersion;   // 10203 for v1.2.3
    public uint HasUniforms;     // 1 if HSB_Active resolved, 0 otherwise
    public uint Pad;
}

public enum ShaderConnectionStatus
{
    BridgeNotInstalled = 0,
    ShaderNotInstalled = 1,
    ReshadeEffectsOff = 2,
    ShaderDisabled = 3,
    ShaderEnabled = 4,
}

public sealed class BridgeIpc : IDisposable
{
    public const uint MagicValue = 0x48534C36u; // 'HSL6'
    public const uint VersionValue = 6u;
    public const int MaxLights = 20;
    public const int MaxShadowSlots = 8;
    public static string MapName { get; } = $@"Local\HelestheticStudioIPC_v6_{Environment.ProcessId}";

    public const uint StatusMagicValue = 0x48535332u; // 'HSS2'
    public const uint StatusVersionValue = 2u;
    public static string StatusMapName { get; } = $@"Local\HelestheticStudioStatus_v2_{Environment.ProcessId}";

    private readonly MemoryMappedFile? _mmf;
    private readonly MemoryMappedViewAccessor? _view;
    private readonly MemoryMappedFile? _statusMmf;
    private readonly MemoryMappedViewAccessor? _statusView;
    private uint _sequence; // Always even when idle; odd during seqlock write
    private uint _lastBridgeHeartbeat;
    private int _bridgeStaleTicks = 999;
    public uint BridgeVersion { get; private set; }
    public bool IsReady => _view != null;

    public BridgeIpc()
    {
        var size = Marshal.SizeOf<HSBridgeDataV4>();
        const int expectedSize = 160 + MaxLights * 96; // 2080 bytes
        if (size != expectedSize)
            throw new InvalidOperationException($"HSBridgeDataV4 size mismatch: expected {expectedSize}, got {size}");

        var statusSize = Marshal.SizeOf<HSBridgeStatusV1>();
        if (statusSize != 32)
            throw new InvalidOperationException($"HSBridgeStatusV1 size mismatch: expected 32, got {statusSize}");

        try
        {
            _mmf = MemoryMappedFile.CreateOrOpen(MapName, size, MemoryMappedFileAccess.ReadWrite);
            _view = _mmf.CreateViewAccessor(0, size, MemoryMappedFileAccess.Write);
        }
        catch
        {
            try { _view?.Dispose(); } catch { }
            try { _mmf?.Dispose(); } catch { }
            _view = null;
            _mmf = null;
        }

        try
        {
            _statusMmf = MemoryMappedFile.CreateOrOpen(StatusMapName, statusSize, MemoryMappedFileAccess.ReadWrite);
            _statusView = _statusMmf.CreateViewAccessor(0, statusSize, MemoryMappedFileAccess.Read);
        }
        catch
        {
            try { _statusView?.Dispose(); } catch { }
            try { _statusMmf?.Dispose(); } catch { }
            _statusView = null;
            _statusMmf = null;
        }
    }

    public ShaderConnectionStatus PollStatus()
    {
        if (_statusView == null)
            return ShaderConnectionStatus.BridgeNotInstalled;

        HSBridgeStatusV1 st;
        try
        {
            _statusView.Read(0, out st);
        }
        catch
        {
            BridgeVersion = 0;
            return ShaderConnectionStatus.BridgeNotInstalled;
        }

        if (st.Magic != StatusMagicValue || st.Version != StatusVersionValue)
            return ShaderConnectionStatus.BridgeNotInstalled;

        if (st.BridgeHeartbeat != _lastBridgeHeartbeat)
        {
            _lastBridgeHeartbeat = st.BridgeHeartbeat;
            _bridgeStaleTicks = 0;
        }
        else if (_bridgeStaleTicks < 1000)
        {
            _bridgeStaleTicks++;
        }

        if (_lastBridgeHeartbeat == 0 || _bridgeStaleTicks >= 90)
        {
            BridgeVersion = 0;
            return ShaderConnectionStatus.BridgeNotInstalled;
        }

        BridgeVersion = st.BridgeVersion;

        if (st.ShaderState == 0)
            return ShaderConnectionStatus.ShaderNotInstalled;

        if (st.EffectsEnabled == 0)
            return ShaderConnectionStatus.ReshadeEffectsOff;

        if (st.ShaderState == 1)
            return ShaderConnectionStatus.ShaderDisabled;

        return ShaderConnectionStatus.ShaderEnabled;
    }

    private void WriteSeqlock(ref HSBridgeDataV4 data)
    {
        if (_view == null) return;
        uint oddSeq = _sequence + 1u;
        uint evenSeq = _sequence + 2u;
        _sequence = evenSeq;

        data.Magic = MagicValue;
        data.Version = VersionValue;
        data.Sequence = oddSeq;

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

    public void Publish(ref HSBridgeDataV4 data)
    {
        WriteSeqlock(ref data);
    }

    public void PublishStandby(uint requestEnableSeq = 0)
    {
        if (_view == null) return;
        var standby = new HSBridgeDataV4
        {
            Active = 2,
            SelectedLightIdx = -1,
            LightCount = 0,
            RequestEnableSeq = requestEnableSeq,
        };
        WriteSeqlock(ref standby);
    }

    public void PublishInactive()
    {
        if (_view == null) return;
        var empty = new HSBridgeDataV4
        {
            Active = 0,
            SelectedLightIdx = -1,
            LightCount = 0,
        };
        WriteSeqlock(ref empty);
    }

    public void Dispose()
    {
        try { PublishInactive(); } catch { /* ignore on shutdown */ }
        try { _statusView?.Dispose(); } catch { }
        try { _statusMmf?.Dispose(); } catch { }
        try { _view?.Dispose(); } catch { }
        try { _mmf?.Dispose(); } catch { }
    }
}
