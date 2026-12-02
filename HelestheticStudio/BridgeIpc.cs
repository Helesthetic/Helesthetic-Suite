using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;

namespace HelestheticStudio;

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct HSBridgeLightV4
{
    public int Enabled;
    public int Type;        // 0=Softbox, 1=Spotlight, 2=Point, 3=Directional
    public int Gobo;        // 0=None, 1=Blinds, 2=Slats, 3=Ring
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
    public float SpotAngle;
    public float SpotSoftness;
    public float Pad0;

    public float ShadowStrength;  // 0.0..1.0 per-light shadow opacity multiplier
    public float ShadowSoftness;  // 0.0 (hard/crisp)..2.0 (silky soft penumbra)
    public float WrapSoftness;    // 0.0 (crisp terminator)..1.0 (soft skin wrap)
    public float Pad1;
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

    // 8 Studio Lights (8 * 96 = 768 bytes)
    public HSBridgeLightV4 Light0;
    public HSBridgeLightV4 Light1;
    public HSBridgeLightV4 Light2;
    public HSBridgeLightV4 Light3;
    public HSBridgeLightV4 Light4;
    public HSBridgeLightV4 Light5;
    public HSBridgeLightV4 Light6;
    public HSBridgeLightV4 Light7;

    public void SetLight(int idx, HSBridgeLightV4 l)
    {
        switch (idx)
        {
            case 0: Light0 = l; break;
            case 1: Light1 = l; break;
            case 2: Light2 = l; break;
            case 3: Light3 = l; break;
            case 4: Light4 = l; break;
            case 5: Light5 = l; break;
            case 6: Light6 = l; break;
            case 7: Light7 = l; break;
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
    public const uint MagicValue = 0x48534C34u; // 'HSL4'
    public const uint VersionValue = 4u;
    public const int MaxLights = 8;
    public const string MapName = @"Local\HelestheticStudioIPC_v4";

    public const uint StatusMagicValue = 0x48535331u; // 'HSS1'
    public const uint StatusVersionValue = 1u;
    public const string StatusMapName = @"Local\HelestheticStudioStatus_v1";

    private readonly MemoryMappedFile _mmf;
    private readonly MemoryMappedViewAccessor _view;
    private readonly MemoryMappedFile _statusMmf;
    private readonly MemoryMappedViewAccessor _statusView;
    private uint _sequence;
    private uint _lastBridgeHeartbeat;
    private int _bridgeStaleTicks = 999;
    public uint BridgeVersion { get; private set; }

    public BridgeIpc()
    {
        var size = Marshal.SizeOf<HSBridgeDataV4>();
        if (size != 928)
            throw new InvalidOperationException($"HSBridgeDataV4 size mismatch: expected 928, got {size}");

        var statusSize = Marshal.SizeOf<HSBridgeStatusV1>();
        if (statusSize != 32)
            throw new InvalidOperationException($"HSBridgeStatusV1 size mismatch: expected 32, got {statusSize}");

        _mmf = MemoryMappedFile.CreateOrOpen(MapName, size, MemoryMappedFileAccess.ReadWrite);
        _view = _mmf.CreateViewAccessor(0, size, MemoryMappedFileAccess.Write);

        _statusMmf = MemoryMappedFile.CreateOrOpen(StatusMapName, statusSize, MemoryMappedFileAccess.ReadWrite);
        _statusView = _statusMmf.CreateViewAccessor(0, statusSize, MemoryMappedFileAccess.Read);
    }

    public ShaderConnectionStatus PollStatus()
    {
        _statusView.Read(0, out HSBridgeStatusV1 st);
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

    public void Publish(ref HSBridgeDataV4 data)
    {
        data.Magic = MagicValue;
        data.Version = VersionValue;
        data.Sequence = ++_sequence;
        _view.Write(0, ref data);
    }

    public void PublishStandby(uint requestEnableSeq = 0)
    {
        var standby = new HSBridgeDataV4
        {
            Magic = MagicValue,
            Version = VersionValue,
            Sequence = ++_sequence,
            Active = 2,
            SelectedLightIdx = -1,
            LightCount = 0,
            RequestEnableSeq = requestEnableSeq,
        };
        _view.Write(0, ref standby);
    }

    public void PublishInactive()
    {
        var empty = new HSBridgeDataV4
        {
            Magic = MagicValue,
            Version = VersionValue,
            Sequence = ++_sequence,
            Active = 0,
            SelectedLightIdx = -1,
            LightCount = 0,
        };
        _view.Write(0, ref empty);
    }

    public void Dispose()
    {
        try { PublishInactive(); } catch { /* ignore on shutdown */ }
        _statusView.Dispose();
        _statusMmf.Dispose();
        _view.Dispose();
        _mmf.Dispose();
    }
}
