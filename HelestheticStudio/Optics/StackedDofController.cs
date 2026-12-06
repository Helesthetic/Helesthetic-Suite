using System.Numerics;
using Dalamud.Game;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.System.Framework;
using RenderCamera = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Camera;
using SceneCamera = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Camera;
using SceneCameraManager = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CameraManager;

namespace HelestheticStudio.Optics;

public enum OpticalStackPhase
{
    Idle = 0,
    Waiting = 1,
    WarmUp = 2,
    Run = 3,
    Tail = 4,
    Hold = 5,
}

/// <summary>
/// GPose Multi-Frame Stacked Optical Depth of Field controller (Phase 1 — Engine v2.0).
/// Hooks FFXIV's Render.Camera.SetMatrices safely (lazy-installed on first GPose capture)
/// to step the camera across the physical lens aperture while shearing ProjectionMatrix so the
/// focal plane stays locked on screen. Handles FFXIV's double SetMatrices call per frame,
/// enforces a 3-frame stale watchdog, and restores ViewMatrix cleanly on stop/dispose.
/// </summary>
public sealed unsafe class StackedDofController : IDisposable
{
    // Call site to Render.Camera.SetMatrices (relative E8 call in FFXIV 7.x; resolved to target function)
    private const string SetMatricesCallSig = "E8 ?? ?? ?? ?? 0F 10 43 ?? C6 83";

    public static readonly int[] FrameCountPresets = [32, 64, 128, 256];
    private const int StillFramesRequired = 6;
    private const int WarmUpFrames = 4;
    private const int TailFrames = 6;
    private const uint PlanStaleFrames = 3;

    private delegate void SetMatricesDelegate(nint renderCamera, nint view);

    private readonly ISigScanner _sigScanner;
    private readonly IGameInteropProvider _interop;
    private readonly IPluginLog _log;

    private Hook<SetMatricesDelegate>? _hook;
    private bool _hookTried;
    private volatile bool _disposed;
    private volatile string _hookError = string.Empty;

    private sealed class StackPlan
    {
        public required ApertureSampler Aperture;
        public double RadiusMeters;
        public float FocusMeters;
        public int TargetFrames;
        public volatile uint RenewedFrame;
    }

    private volatile StackPlan? _activePlan;

    // Hook-side state (render/camera update thread)
    private StackPlan? _lastPlan;
    private long _appliedFrames;
    private uint _lastFrameCounter;
    private bool _haveFrame;
    private long _sampleIndex;

    // Double-call guard: tracks our exact shifted view so the 2nd SetMatrices call in the same frame
    // only receives the matching projection shear and never double-shifts the camera position.
    private bool _shiftHeld;
    private float _shiftedV41, _shiftedV42, _shiftedV43;
    private float _baseV41, _baseV42;
    private readonly float[] _shiftedRot = new float[9];
    private SceneCamera* _shiftedSc;
    private nint _shiftedRc;
    private bool _havePoint;
    private float _pointAx, _pointAy;
    private nint _pointCam;
    private long _notPerspectiveCount;

    // Main-thread state machine
    public OpticalStackPhase Phase { get; private set; } = OpticalStackPhase.Idle;
    public int SelectedFramesIndex { get; set; } = 1; // Default: 64 frames (~2 sec at 30fps)
    public int TargetFrames { get; private set; } = 64;
    public bool AutoRestackOnUpscale { get; set; } = false; // Auto-triggers Optical Stack on 4K/8K XIVWindowResizer upscale
    public uint Epoch { get; private set; } = (uint)(Environment.TickCount64 & 0xFFFF) + 1u;
    public float LockedFocusMeters { get; private set; } = 2.5f;
    public double ApertureDiameterMm { get; private set; }
    public string StatusMessage { get; private set; } = string.Empty;
    public string HookStatus { get; private set; } = "Standby (installs automatically on first GPose capture)";
    public bool HookReady => _hook != null && _hookError.Length == 0 && !_disposed;

    public long CapturedFrames => Phase is OpticalStackPhase.Run or OpticalStackPhase.Tail or OpticalStackPhase.Hold
        ? Math.Clamp(Interlocked.Read(ref _appliedFrames) - _runStartApplied, 0, TargetFrames)
        : 0;

    public float Progress01 => TargetFrames > 0 ? Math.Clamp((float)CapturedFrames / TargetFrames, 0f, 1f) : 0f;

    private bool _takeRequested;
    private long _beginApplied, _runStartApplied, _tailStartApplied, _lastSeenApplied, _notPerspAtBegin;
    private int _stillTicks, _waitTicks, _ticksWithoutApply;
    private bool _havePrevPose;
    private Vector3 _prevPos, _prevLook;
    private float _prevFov;
    private uint _lastSwpW, _lastSwpH;
    private int _resizeRestackCountdown;

    public StackedDofController(ISigScanner sigScanner, IGameInteropProvider interop, IPluginLog log)
    {
        _sigScanner = sigScanner;
        _interop = interop;
        _log = log;
    }

    public void RequestCapture()
    {
        _takeRequested = true;
    }

    public void StopAndClear(string reason = "")
    {
        _takeRequested = false;
        _resizeRestackCountdown = 0;
        _activePlan = null;
        Phase = OpticalStackPhase.Idle;
        StatusMessage = reason;
    }

    private void EnsureHookInstalled()
    {
        if (_hookTried || _disposed) return;
        _hookTried = true;

        try
        {
            if (!_sigScanner.TryScanText(SetMatricesCallSig, out nint scanned) || scanned == 0)
            {
                HookStatus = "Signature not found (FFXIV update may require new SetMatrices pattern)";
                return;
            }

            // Dalamud ISigScanner.TryScanText("E8 ...") automatically resolves E8 relative calls to the target function;
            // still handle raw 0xE8 call-sites defensively just in case.
            byte op = *(byte*)scanned;
            nint targetFn = (op == 0xE8) ? (scanned + 5 + *(int*)(scanned + 1)) : scanned;
            if (targetFn <= 0x10000 || *(byte*)targetFn == 0x00 || *(byte*)targetFn == 0xCC)
            {
                HookStatus = $"Invalid resolved SetMatrices target address (0x{targetFn:X})";
                return;
            }

            _hook = _interop.HookFromAddress<SetMatricesDelegate>(targetFn, Detour);
            _hook.Enable();
            HookStatus = $"Ready (Render.Camera.SetMatrices @ 0x{targetFn:X})";
            _log.Info($"Helesthetic StackedDoF: hooked Render.Camera.SetMatrices at 0x{targetFn:X}");
        }
        catch (Exception ex)
        {
            try { _hook?.Dispose(); } catch { }
            _hook = null;
            HookStatus = $"Hook init failed: {ex.Message}";
            _log.Warning(ex, "Helesthetic StackedDoF: failed to install SetMatrices hook.");
        }
    }

    /// <summary>
    /// Updates the GPose optical stack state machine once per Framework tick.
    /// Returns stackMode for Helesthetic_OpticsDOF.fx: 0 = Off/Normal, 1 = Accumulate, 2 = Hold.
    /// </summary>
    public uint Update(
        bool inGpose,
        bool dofEnabled,
        OpticsDofSettings opt,
        float effectiveFocalMm,
        SharedCameraTracker cam,
        uint swpWidth = 0u,
        uint swpHeight = 0u)
    {
        if (_disposed)
            return 0u;

        // Track live swapchain dimensions (XIVWindowResizer 1080p <-> 4K/8K hotsampling)
        bool resizedThisTick = false;
        bool upscaledThisTick = false;
        if (swpWidth > 0u && swpHeight > 0u)
        {
            if (_lastSwpW > 0u && _lastSwpH > 0u && (swpWidth != _lastSwpW || swpHeight != _lastSwpH))
            {
                resizedThisTick = true;
                upscaledThisTick = ((ulong)swpWidth * swpHeight) > ((ulong)_lastSwpW * _lastSwpH);
            }
            _lastSwpW = swpWidth;
            _lastSwpH = swpHeight;
        }

        if (!inGpose || !dofEnabled)
        {
            if (Phase != OpticalStackPhase.Idle)
                StopAndClear(inGpose ? "Cleared (Lens DoF turned off)." : "Cleared (exited GPose).");
            _takeRequested = false;
            _resizeRestackCountdown = 0;
            _havePrevPose = false;
            return 0u;
        }

        // Read live camera movement directly from SceneCamera Position/LookAt/FoV (never modified by our hook!)
        bool havePose = TryReadSceneCameraPose(out Vector3 pos, out Vector3 look, out float fov);
        bool cameraMoved = false;
        if (havePose)
        {
            if (_havePrevPose)
            {
                float dPos = Vector3.Distance(pos, _prevPos);
                float dLook = Vector3.Distance(look, _prevLook);
                float dFov = MathF.Abs(fov - _prevFov);
                cameraMoved = dPos > 1e-4f || dLook > 1e-4f || dFov > 1e-4f;
            }
            _prevPos = pos;
            _prevLook = look;
            _prevFov = fov;
            _havePrevPose = true;
        }
        else
        {
            _havePrevPose = false;
        }

        if (resizedThisTick)
        {
            bool wasActiveOrHeld = Phase != OpticalStackPhase.Idle;
            if (upscaledThisTick && (AutoRestackOnUpscale || wasActiveOrHeld))
            {
                StopAndClear($"Upscale detected ({swpWidth}x{swpHeight}) — waiting for ReShade resize, then auto-stacking...");
                _resizeRestackCountdown = 15;
            }
            else if (wasActiveOrHeld)
            {
                StopAndClear($"Resized to {swpWidth}x{swpHeight} — cleared stack & resumed live preview.");
            }
            else
            {
                _resizeRestackCountdown = 0;
            }
        }
        else if (_resizeRestackCountdown > 0)
        {
            if (cameraMoved)
            {
                _resizeRestackCountdown = 0;
                StatusMessage = "Auto-stack cancelled (camera moved during resize settle).";
            }
            else if (--_resizeRestackCountdown == 0)
            {
                _takeRequested = true;
            }
        }

        var fw = Framework.Instance();
        uint frameCounter = fw != null ? fw->FrameCounter : 0u;

        // Renew watchdog on any active plan so the hook knows main thread is healthy
        var curPlan = _activePlan;
        if (curPlan != null)
            curPlan.RenewedFrame = frameCounter;

        // Handle new capture trigger
        if (_takeRequested)
        {
            _takeRequested = false;
            EnsureHookInstalled();

            if (!HookReady)
            {
                StatusMessage = $"Cannot capture: {(_hookError.Length > 0 ? _hookError : HookStatus)}";
                return 0u;
            }
            if (!havePose)
            {
                StatusMessage = "Cannot capture: active FFXIV scene camera not readable.";
                return 0u;
            }

            _activePlan = null;
            TargetFrames = FrameCountPresets[Math.Clamp(SelectedFramesIndex, 0, FrameCountPresets.Length - 1)];
            Phase = OpticalStackPhase.Waiting;
            _stillTicks = 0;
            _waitTicks = 0;
            StatusMessage = "Waiting for camera to settle...";
        }

        switch (Phase)
        {
            case OpticalStackPhase.Waiting:
            {
                _stillTicks = cameraMoved ? 0 : _stillTicks + 1;
                if (_stillTicks >= StillFramesRequired)
                {
                    float focusM = ResolveFocusDistanceMeters(opt, cam);
                    double radiusM = ApertureSampler.ComputeApertureRadiusMeters(effectiveFocalMm, opt.FNumber, opt.BlurScale);

                    // Portrait Auto-Blur mode: compute physical aperture radius directly from MaxBlur
                    // so wide-angle / stopped-down settings (e.g. 25mm f/6.9) still produce full creamy
                    // background bokeh in Optical Stack while Keep-Subject-Sharp protects the character!
                    bool portraitBoost = opt.PortraitAutoBlur;
                    if (portraitBoost)
                    {
                        double fovYRad = cam.HasCamera
                            ? Math.Clamp((double)cam.FovDeg, 5.0, 120.0) * (Math.PI / 180.0)
                            : Math.Clamp((double)fov, 0.08, 2.2);
                        double portraitRadiusM = focusM * (Math.Clamp((double)opt.MaxBlur, 4.0, 80.0) / 540.0) * Math.Tan(fovYRad * 0.5) * 1.15;
                        radiusM = Math.Clamp(Math.Max(radiusM, portraitRadiusM), 0.005, 0.25);
                    }

                    LockedFocusMeters = focusM;
                    ApertureDiameterMm = radiusM * 2000.0;
                    unchecked { Epoch = (Epoch + 1u) & 0xFFFFFFu; }
                    if (Epoch == 0u) Epoch = 1u;

                    _beginApplied = Interlocked.Read(ref _appliedFrames);
                    _lastSeenApplied = _beginApplied;
                    _notPerspAtBegin = Interlocked.Read(ref _notPerspectiveCount);
                    _ticksWithoutApply = 0;

                    _activePlan = new StackPlan
                    {
                        Aperture = new ApertureSampler(opt.Blades, opt.BladeRotation, opt.BladeCurvature, opt.EdgeBright, opt.AnamorphicRatio),
                        RadiusMeters = radiusM,
                        FocusMeters = focusM,
                        TargetFrames = TargetFrames,
                        RenewedFrame = frameCounter,
                    };
                    Phase = OpticalStackPhase.WarmUp;
                    string modeNote = portraitBoost ? "Portrait Auto-Blur, " : string.Empty;
                    StatusMessage = $"Warming up optical stack ({modeNote}Focus {focusM:F2}m, Ø{ApertureDiameterMm:F1}mm)...";
                }
                else if (++_waitTicks > 300)
                {
                    StopAndClear("Stopped: camera did not stop moving.");
                }
                break;
            }

            case OpticalStackPhase.WarmUp:
            case OpticalStackPhase.Run:
            case OpticalStackPhase.Tail:
            {
                if (cameraMoved)
                {
                    StopAndClear("Stopped: camera moved during capture.");
                    break;
                }
                if (Interlocked.Read(ref _notPerspectiveCount) != _notPerspAtBegin)
                {
                    StopAndClear("Stopped: unsupported camera projection.");
                    break;
                }

                long applied = Interlocked.Read(ref _appliedFrames);
                if (applied == _lastSeenApplied)
                {
                    if (++_ticksWithoutApply > 25)
                    {
                        StopAndClear("Stopped: camera matrices did not update for 25 ticks.");
                        break;
                    }
                }
                else
                {
                    _ticksWithoutApply = 0;
                }
                _lastSeenApplied = applied;

                if (Phase == OpticalStackPhase.WarmUp && applied - _beginApplied >= WarmUpFrames)
                {
                    Phase = OpticalStackPhase.Run;
                    _runStartApplied = applied;
                    StatusMessage = $"Capturing optical bokeh (0 / {TargetFrames})...";
                }
                else if (Phase == OpticalStackPhase.Run)
                {
                    long done = applied - _runStartApplied;
                    if (done >= TargetFrames)
                    {
                        Phase = OpticalStackPhase.Tail;
                        _tailStartApplied = applied;
                        StatusMessage = "Finalizing stack...";
                    }
                    else
                    {
                        StatusMessage = $"Capturing optical bokeh ({done} / {TargetFrames})...";
                    }
                }
                else if (Phase == OpticalStackPhase.Tail && applied - _tailStartApplied >= TailFrames)
                {
                    _activePlan = null; // Return camera to lens center immediately!
                    Phase = OpticalStackPhase.Hold;
                    StatusMessage = $"Ready ({TargetFrames} frames stacked @ {LockedFocusMeters:F2}m) — take screenshot! Move camera to clear.";
                }
                break;
            }

            case OpticalStackPhase.Hold:
                if (cameraMoved)
                    StopAndClear(string.Empty);
                break;
        }

        return Phase switch
        {
            OpticalStackPhase.Run => 1u,
            OpticalStackPhase.Tail or OpticalStackPhase.Hold => 2u,
            _ => 0u,
        };
    }

    private static float ResolveFocusDistanceMeters(OpticsDofSettings opt, SharedCameraTracker cam)
    {
        if (opt.FocusMode == 2)
            return Math.Clamp(opt.ManualFocusMeters, 0.25f, 150f);

        if (cam.HasTargetTrack && cam.TrackedDistanceMeters > 0.15f && float.IsFinite(cam.TrackedDistanceMeters))
            return Math.Clamp(cam.TrackedDistanceMeters, 0.25f, 150f);

        if (cam.HasCamera)
        {
            float lookDist = Vector3.Distance(cam.CamPos, cam.CamLookAt);
            if (lookDist > 0.25f && lookDist < 150f && float.IsFinite(lookDist))
                return lookDist;
        }

        return Math.Clamp(opt.ManualFocusMeters, 0.25f, 150f);
    }

    private static SceneCamera* GetCurrentSceneCamera()
    {
        var mgr = SceneCameraManager.Instance();
        if (mgr == null || mgr->CameraIndex < 0 || mgr->CameraIndex >= 14) return null;
        return mgr->CurrentCamera;
    }

    private static bool TryReadSceneCameraPose(out Vector3 pos, out Vector3 look, out float fov)
    {
        pos = default;
        look = default;
        fov = 0f;
        try
        {
            var sc = GetCurrentSceneCamera();
            if (sc == null || sc->RenderCamera == null) return false;
            pos = sc->Object.Position;
            look = sc->LookAtVector;
            fov = sc->RenderCamera->FoV;
            return float.IsFinite(pos.X) && float.IsFinite(look.X) && float.IsFinite(fov);
        }
        catch
        {
            return false;
        }
    }

    private void Detour(nint renderCamera, nint view)
    {
        var h = _hook;
        if (h == null) return;

        h.OriginalDisposeSafe(renderCamera, view);
        if (_disposed) return;

        var p = _hookError.Length == 0 ? _activePlan : null;
        try
        {
            if (p != null)
                ApplyShift(renderCamera, view, p);
            else
                Unshift(renderCamera);
        }
        catch (Exception ex)
        {
            _hookError = ex.Message.Length > 0 ? ex.Message : ex.GetType().Name;
            _activePlan = null;
            try { Unshift(renderCamera); } catch { }
            try { _log.Error(ex, "Helesthetic StackedDoF: SetMatrices hook failed; disabled for this session."); } catch { }
        }
    }

    private bool IsOurShiftedView(float* v)
    {
        if (!_shiftHeld || v[12] != _shiftedV41 || v[13] != _shiftedV42 || v[14] != _shiftedV43)
            return false;
        for (int k = 0; k < 3; k++)
        {
            if (v[k] != _shiftedRot[k] || v[4 + k] != _shiftedRot[3 + k] || v[8 + k] != _shiftedRot[6 + k])
                return false;
        }
        return true;
    }

    private static Vector3 ComputeEyeFromView(float* v) => new(
        -(v[12] * v[0] + v[13] * v[1] + v[14] * v[2]),
        -(v[12] * v[4] + v[13] * v[5] + v[14] * v[6]),
        -(v[12] * v[8] + v[13] * v[9] + v[14] * v[10]));

    private static bool IsCameraStillListed(SceneCamera* sc)
    {
        if (sc == null) return false;
        var mgr = SceneCameraManager.Instance();
        if (mgr == null) return false;
        foreach (var c in mgr->Cameras)
        {
            if (c.Value == sc) return true;
        }
        return false;
    }

    private void PutBackSceneView()
    {
        var sc = _shiftedSc;
        if (sc == null) return;
        if (!IsCameraStillListed(sc)) { _shiftedSc = null; return; }
        var sv = (float*)&sc->ViewMatrix;
        if (IsOurShiftedView(sv))
        {
            sv[12] = _baseV41;
            sv[13] = _baseV42;
        }
    }

    private void Unshift(nint cam)
    {
        _havePoint = false;
        if (!_shiftHeld) return;
        if (cam == _shiftedRc)
        {
            var rc = (RenderCamera*)cam;
            var v = (float*)&rc->ViewMatrix;
            if (IsOurShiftedView(v))
            {
                v[12] = _baseV41;
                v[13] = _baseV42;
                rc->Origin = ComputeEyeFromView(v);
            }
        }
        PutBackSceneView();
        _shiftHeld = false;
    }

    private void ApplyShift(nint cam, nint view, StackPlan p)
    {
        var sc = GetCurrentSceneCamera();
        if (sc == null || (nint)sc->RenderCamera != cam) return;

        var fw = Framework.Instance();
        uint frame = fw != null ? fw->FrameCounter : 0u;
        if (frame - p.RenewedFrame > PlanStaleFrames)
        {
            Unshift(cam);
            return;
        }

        var rc = (RenderCamera*)cam;
        var proj = (float*)&rc->ProjectionMatrix;
        var proj2 = (float*)&rc->ProjectionMatrix2;
        if (!ApertureSampler.IsShiftablePerspective(proj))
        {
            Interlocked.Increment(ref _notPerspectiveCount);
            Unshift(cam);
            return;
        }

        if (!ReferenceEquals(p, _lastPlan))
        {
            _lastPlan = p;
            _haveFrame = false;
            _havePoint = false;
        }

        var v = (float*)&rc->ViewMatrix;
        float* sv = (view == (nint)(&sc->ViewMatrix)) ? (float*)view : null;
        float ax, ay;

        if (sv != null)
        {
            // Call 1 (Scene.Camera.Update): step to next aperture point once per frame and shift view + origin
            if (!_haveFrame || frame != _lastFrameCounter)
            {
                _haveFrame = true;
                _lastFrameCounter = frame;
                _sampleIndex++;
                Interlocked.Increment(ref _appliedFrames);
            }

            p.Aperture.SamplePoint(_sampleIndex, p.TargetFrames, out double bx, out double by);
            p.Aperture.ComputeCameraOffset(bx, by, p.RadiusMeters, out ax, out ay);

            float b41 = v[12], b42 = v[13];
            if (IsOurShiftedView(v)) { b41 = _baseV41; b42 = _baseV42; }
            if (_shiftHeld && _shiftedSc != sc) PutBackSceneView();

            float n41 = b41 - ax;
            float n42 = b42 - ay;
            ax = b41 - n41;
            ay = b42 - n42;

            v[12] = n41; v[13] = n42;
            sv[12] = n41; sv[13] = n42;
            rc->Origin = ComputeEyeFromView(v);

            _shiftHeld = true;
            _shiftedSc = sc;
            _shiftedRc = cam;
            _baseV41 = b41; _baseV42 = b42;
            _shiftedV41 = n41; _shiftedV42 = n42; _shiftedV43 = v[14];
            for (int k = 0; k < 3; k++)
            {
                _shiftedRot[k]     = v[k];
                _shiftedRot[3 + k] = v[4 + k];
                _shiftedRot[6 + k] = v[8 + k];
            }

            _havePoint = true;
            _pointAx = ax;
            _pointAy = ay;
            _pointCam = cam;
        }
        else
        {
            // Call 2 (Scene.CameraManager.Update): view already carries our shift — apply matching projection shear only!
            if (!_havePoint || _pointCam != cam)
                return;
            ax = _pointAx;
            ay = _pointAy;
        }

        ApertureSampler.ShiftProjection(proj, ax, ay, p.FocusMeters);
        if (ApertureSampler.IsShiftablePerspective(proj2))
            ApertureSampler.ShiftProjection(proj2, ax, ay, p.FocusMeters);
    }

    public void Dispose()
    {
        _disposed = true;
        _activePlan = null;
        try { _hook?.Disable(); } catch { }
        try { _hook?.Dispose(); } catch { }
        try
        {
            if (_shiftHeld)
            {
                PutBackSceneView();
                _shiftHeld = false;
            }
        }
        catch { }
    }
}
