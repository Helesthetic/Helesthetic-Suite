using System.IO.MemoryMappedFiles;
using System.Numerics;
using System.Runtime.InteropServices;

namespace HelestheticStudio;

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct HCBridgeDataV1
{
    // Header & Control (32 bytes)
    public uint Magic;             // 'HCL1'
    public uint Version;           // 1
    public uint Sequence;          // Heartbeat
    public uint Active;            // 0 = Off/Passthrough, 1 = Active

    public uint CurveSequence;     // Increments only when CurveLUT changes
    public uint RequestEnableSeq;  // 1-Click Enable ReShade + Helesthetic_ColorStudio
    public float MasterStrength;
    public float Pad0;

    // Diagnostics & Mode Flags (32 bytes)
    public int SplitMode;
    public int ShowClipping;
    public int CurveMode;
    public int MasterBlendMode;

    public float SplitPos;
    public float ClipShadow;
    public float ClipHighlight;
    public int EnableDither;

    // Stage 1 — Data-Driven Universal Camera ISP (240 bytes)
    public fixed float CamMat0[4];
    public fixed float CamMat1[4];
    public fixed float CamMat2[4];
    public fixed float CamTone[4];
    public fixed float CamBW[4];
    public fixed float CamOptics[4];
    public fixed float CamHal0[4];
    public fixed float CamHal1[4];
    public fixed float CamTint[4];
    public fixed float CamCalib[24]; // 6 * 4

    // Stage 2 — Primary Grading & Clarity (48 bytes)
    public fixed float Prim0[4];
    public fixed float Prim1[4];
    public fixed float Prim2[4];

    // Stage 3 & 4 — 3-Way Wheels, Vibrance/Sat, User HSL, Filmic & Soft Light (176 bytes)
    public fixed float WheelLift[4];
    public fixed float WheelGamma[4];
    public fixed float WheelGain[4];

    public int EnableUserHSL;
    public int TonemapMode;
    public float TonemapBlend;
    public float SoftLightOpacity;

    public fixed float SoftLightCfg[4];
    public fixed float UserHSL[24]; // 6 * 4

    // Stage 5 — Baked Freehand Spline Curve LUT (1,040 bytes)
    public fixed float CurveLUT[260]; // 65 * 4
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct HCBridgeStatusV1
{
    public uint Magic;            // 'HCS1'
    public uint Version;          // 1
    public uint BridgeHeartbeat;
    public uint ShaderState;      // 0 = Not Found, 1 = Loaded Disabled, 2 = Loaded & Enabled
    public uint EffectsEnabled;   // 0 = Global Off, 1 = On
    public uint BridgeVersion;    // 10300 = v1.3.0
    public uint HasUniforms;      // 0/1
    public uint Pad;
}

public enum ColorConnectionStatus
{
    BridgeNotInstalled,
    ReShadeEffectsOff,
    ShaderNotFound,
    ShaderDisabled,
    ConnectedAndEnabled,
}

public sealed unsafe class ColorBridgeIpc : IDisposable
{
    private const uint IpcMagic = 0x48434C31u;     // 'HCL1'
    private const uint IpcVersion = 1u;
    private const string IpcMapName = @"Local\HelestheticColorIPC_v1";

    private const uint StatusMagic = 0x48435331u;  // 'HCS1'
    private const uint StatusVersion = 1u;
    private const string StatusMapName = @"Local\HelestheticColorStatus_v1";

    private readonly MemoryMappedFile? _mmf;
    private readonly MemoryMappedViewAccessor? _view;
    private uint _sequence;
    private uint _lastPublishedCurveSeq;

    private MemoryMappedFile? _statusMmf;
    private MemoryMappedViewAccessor? _statusView;
    private uint _lastHeartbeat;
    private int _staleStatusFrames = 999;

    public uint BridgeVersion { get; private set; }
    public bool IsReady => _view != null;

    public ColorBridgeIpc()
    {
        try
        {
            int size = sizeof(HCBridgeDataV1);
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

    public void Publish(ColorState state, bool active, uint requestEnableSeq)
    {
        if (_view == null) return;
        var look = state.ActiveLook;
        var cam = look.Camera;

        bool curveChanged = state.CurveSequence != _lastPublishedCurveSeq;
        HCBridgeDataV1 data = default;
        data.Magic            = IpcMagic;
        data.Version          = IpcVersion;
        data.Sequence         = ++_sequence;
        data.Active           = active ? 1u : 0u;
        // Write previous CurveSequence first so render thread never sees new seq with partial CurveLUT!
        data.CurveSequence    = curveChanged ? _lastPublishedCurveSeq : state.CurveSequence;
        data.RequestEnableSeq = requestEnableSeq;
        data.MasterStrength   = Math.Clamp(look.MasterStrength, 0f, 1f);

        data.SplitMode        = state.SplitMode;
        data.ShowClipping     = state.ShowClipping ? 1 : 0;
        data.CurveMode        = look.CurveMode;
        data.MasterBlendMode  = look.MasterBlendMode;
        data.SplitPos         = Math.Clamp(state.SplitPos, 0f, 1f);
        data.ClipShadow       = state.ClipShadow;
        data.ClipHighlight    = state.ClipHighlight;
        data.EnableDither     = look.EnableDithering ? 1 : 0;

        // Stage 1: Camera ISP
        Set4(data.CamMat0, cam.MatrixRow0.X, cam.MatrixRow0.Y, cam.MatrixRow0.Z, look.ProfileStrength);
        Set4(data.CamMat1, cam.MatrixRow1.X, cam.MatrixRow1.Y, cam.MatrixRow1.Z, cam.SkinProtect);
        Set4(data.CamMat2, cam.MatrixRow2.X, cam.MatrixRow2.Y, cam.MatrixRow2.Z, cam.ColorDensity);
        Set4(data.CamTone, cam.KneeStart, cam.RollOffStrength, cam.HighlightDesat, cam.ShadowToe);
        Set4(data.CamBW,   cam.BWStrength, cam.BWMix.X, cam.BWMix.Y, cam.BWMix.Z);
        Set4(data.CamOptics, cam.MicroContrast, cam.VignetteStrength, cam.VignetteRadius, cam.HalationStrength);
        Set4(data.CamHal0, cam.HalationThreshold, cam.HalationRadius, cam.HalationTint.X, cam.HalationTint.Y);
        Set4(data.CamHal1, cam.ShadowTint.X, cam.ShadowTint.Y, cam.ShadowTint.Z, cam.HalationTint.Z);
        Set4(data.CamTint, cam.HighlightTint.X, cam.HighlightTint.Y, cam.HighlightTint.Z, cam.CamSatScale);

        for (int i = 0; i < 6; i++)
        {
            Vector3 cb = (cam.CalibBands != null && i < cam.CalibBands.Length) ? cam.CalibBands[i] : Vector3.Zero;
            data.CamCalib[i * 4 + 0] = cb.X;
            data.CamCalib[i * 4 + 1] = cb.Y;
            data.CamCalib[i * 4 + 2] = cb.Z;
            data.CamCalib[i * 4 + 3] = 0f;
        }

        // Stage 2: Primary & Clarity
        Set4(data.Prim0, look.Temperature, look.Tint, look.Exposure, look.Contrast);
        Set4(data.Prim1, look.ContrastPivot, look.Highlights, look.Shadows, look.Whites);
        Set4(data.Prim2, look.Blacks, look.Clarity, look.ClarityRadius, look.ClarityEdgeProtect);

        // Stage 3 & 4: Wheels, Vibrance/Sat, User HSL, Filmic & Soft Light
        Set4(data.WheelLift,  look.LiftColor.X,  look.LiftColor.Y,  look.LiftColor.Z,  look.WheelsStrength);
        Set4(data.WheelGamma, look.GammaColor.X, look.GammaColor.Y, look.GammaColor.Z, look.Vibrance);
        Set4(data.WheelGain,  look.GainColor.X,  look.GainColor.Y,  look.GainColor.Z,  look.Saturation);

        data.EnableUserHSL    = look.EnableUserHSL ? 1 : 0;
        data.TonemapMode      = look.TonemapMode;
        data.TonemapBlend     = look.TonemapBlend;
        data.SoftLightOpacity = look.SoftLightOpacity;
        Set4(data.SoftLightCfg, look.SoftLightShadowProtect, look.SoftLightHighlightProtect, look.SoftLightChromaControl, 0f);

        for (int i = 0; i < 6; i++)
        {
            Vector3 hsl = (look.UserHSL != null && i < look.UserHSL.Length) ? look.UserHSL[i] : Vector3.Zero;
            data.UserHSL[i * 4 + 0] = hsl.X;
            data.UserHSL[i * 4 + 1] = hsl.Y;
            data.UserHSL[i * 4 + 2] = hsl.Z;
            data.UserHSL[i * 4 + 3] = 0f;
        }

        // Stage 5: 65-Step Spline Curve LUT
        for (int i = 0; i < SplineMath.CurveLutSamples; i++)
        {
            Vector4 c = state.BakedCurveLut[i];
            data.CurveLUT[i * 4 + 0] = c.X;
            data.CurveLUT[i * 4 + 1] = c.Y;
            data.CurveLUT[i * 4 + 2] = c.Z;
            data.CurveLUT[i * 4 + 3] = c.W;
        }

        _view.Write(0, ref data);
        if (curveChanged)
        {
            Thread.MemoryBarrier();
            uint newSeq = state.CurveSequence;
            _view.Write(16, newSeq); // Commit CurveSequence AFTER full 65-entry CurveLUT is visible
            _lastPublishedCurveSeq = newSeq;
        }
    }

    public ColorConnectionStatus PollStatus()
    {
        if (_statusView == null)
        {
            try
            {
                _statusMmf = MemoryMappedFile.OpenExisting(StatusMapName, MemoryMappedFileRights.Read);
                _statusView = _statusMmf.CreateViewAccessor(0, sizeof(HCBridgeStatusV1), MemoryMappedFileAccess.Read);
            }
            catch
            {
                return ColorConnectionStatus.BridgeNotInstalled;
            }
        }

        _statusView.Read(0, out HCBridgeStatusV1 st);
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

    private static void Set4(float* dst, float x, float y, float z, float w)
    {
        dst[0] = x; dst[1] = y; dst[2] = z; dst[3] = w;
    }

    public void Dispose()
    {
        if (_view != null)
        {
            try
            {
                HCBridgeDataV1 off = default;
                off.Magic = IpcMagic;
                off.Version = IpcVersion;
                off.Sequence = ++_sequence;
                off.Active = 0;
                _view.Write(0, ref off);
            }
            catch { }
        }

        try { _statusView?.Dispose(); } catch { }
        try { _statusMmf?.Dispose(); } catch { }
        try { _view?.Dispose(); } catch { }
        try { _mmf?.Dispose(); } catch { }
    }
}
