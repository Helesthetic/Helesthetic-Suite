using System.Numerics;
using Newtonsoft.Json;

namespace HelestheticStudio;

public sealed class ColorGradingSnapshot
{
    public string ActiveStarterLook { get; set; } = "None";
    public float MasterStrength { get; set; } = 1.0f;

    // Stage 1: Camera ISP & Matched Lens Optics (DoF)
    public string CameraProfileId { get; set; } = "neutral_bypass";
    public CameraProfile Camera { get; set; } = new();
    public float ProfileStrength { get; set; } = 0.0f;
    public OpticsDofSettings Optics { get; set; } = new();

    // Stage 2: Primary & Clarity
    public float Temperature { get; set; } = 0.0f;
    public float Tint { get; set; } = 0.0f;
    public float Exposure { get; set; } = 0.0f;
    public float Contrast { get; set; } = 0.0f;
    public float ContrastPivot { get; set; } = 0.435f;
    public float Highlights { get; set; } = 0.0f;
    public float Shadows { get; set; } = 0.0f;
    public float Whites { get; set; } = 0.0f;
    public float Blacks { get; set; } = 0.0f;

    public float Clarity { get; set; } = 0.0f;
    public float ClarityRadius { get; set; } = 1.75f;
    public float ClarityEdgeProtect { get; set; } = 0.65f;

    // Stage 3: 3-Way Color Wheels (0.5, 0.5, 0.5 = Neutral)
    public float WheelsStrength { get; set; } = 0.35f;
    public Vector3 LiftColor { get; set; } = new(0.5f, 0.5f, 0.5f);
    public Vector3 GammaColor { get; set; } = new(0.5f, 0.5f, 0.5f);
    public Vector3 GainColor { get; set; } = new(0.5f, 0.5f, 0.5f);

    // Stage 4: Secondary Color & 6-Band User HSL
    public float Vibrance { get; set; } = 0.0f;
    public float Saturation { get; set; } = 0.0f;
    public bool EnableUserHSL { get; set; } = false;
    public Vector3[] UserHSL { get; set; } = new Vector3[6];

    // Stage 5: Interactive Spline Curves
    public int CurveMode { get; set; } = 2;       // 0=Master, 1=RGB, 2=Master+RGB
    public int MasterBlendMode { get; set; } = 2; // 0=Normal RGB, 1=sRGB Luma, 2=Oklab Perceptual L
    public List<Vector2> MasterCurve { get; set; } = SplineMath.CreateIdentityPoints();
    public List<Vector2> RedCurve { get; set; } = SplineMath.CreateIdentityPoints();
    public List<Vector2> GreenCurve { get; set; } = SplineMath.CreateIdentityPoints();
    public List<Vector2> BlueCurve { get; set; } = SplineMath.CreateIdentityPoints();

    // Stage 6: Filmic Tonemap, Soft Light Pop & Dithering
    public int TonemapMode { get; set; } = 0;     // 0=None, 1=AgX, 2=ACES, 3=Neutral, 4=SoftPrint
    public float TonemapBlend { get; set; } = 1.0f;
    public float SoftLightOpacity { get; set; } = 0.0f;
    public float SoftLightShadowProtect { get; set; } = 0.0f;
    public float SoftLightHighlightProtect { get; set; } = 0.0f;
    public float SoftLightChromaControl { get; set; } = 1.0f;
    public bool EnableDithering { get; set; } = true;

    public static readonly JsonSerializerSettings JsonSettings = new()
    {
        ObjectCreationHandling = ObjectCreationHandling.Replace,
        Formatting = Formatting.Indented,
        MaxDepth = 32,
    };

    public ColorGradingSnapshot DeepClone()
    {
        string json = JsonConvert.SerializeObject(this, JsonSettings);
        return JsonConvert.DeserializeObject<ColorGradingSnapshot>(json, JsonSettings) ?? new ColorGradingSnapshot();
    }
}

public sealed class ColorState
{
    private const int MaxUndoHistory = 40;

    // Default OFF on startup as requested: accessible outside GPose, user explicitly toggles Enable/Disable
    public bool GradingEnabled { get; set; } = false;
    public bool RestrictToGposeOnly { get; set; } = false;

    // Independent Lens & DoF controls (default OFF & GPose-Only for 0% FPS hit in Gameplay!)
    public bool DoFEnabled { get; set; } = false;
    public bool DoFGposeOnly { get; set; } = true;
    public bool AutoSyncLensWithCamera { get; set; } = false;
    public int DoFDebugMode { get; set; } = 0; // 0=Off, 1=CoC Map, 2=AF Reticle, 3=Focus Peaking

    // Live diagnostics (not part of preset look)
    public int SplitMode { get; set; } = 0;      // 0=Off, 1=Vertical, 2=Horizontal, 3=Diagonal
    public float SplitPos { get; set; } = 0.50f;
    public bool ShowClipping { get; set; } = false;
    public float ClipShadow { get; set; } = 0.005f;
    public float ClipHighlight { get; set; } = 0.005f;

    public ColorGradingSnapshot Current { get; private set; } = new();
    public ColorGradingSnapshot? SnapshotB { get; private set; }
    public bool ViewingSnapshotB { get; set; } = false;

    // Baked 65-step Curve LUT (R, G, B, Master)
    public readonly Vector4[] BakedCurveLut = new Vector4[SplineMath.CurveLutSamples];
    public uint CurveSequence { get; private set; } = 1;

    private readonly List<ColorGradingSnapshot> _undoStack = [];
    private readonly List<ColorGradingSnapshot> _redoStack = [];

    public bool CanUndo => _undoStack.Count > 0;
    public bool CanRedo => _redoStack.Count > 0;

    public ColorState()
    {
        RebakeCurves();
    }

    public ColorGradingSnapshot ActiveLook =>
        (ViewingSnapshotB && SnapshotB != null) ? SnapshotB : Current;

    public void PushUndo()
    {
        _undoStack.Add(Current.DeepClone());
        if (_undoStack.Count > MaxUndoHistory)
            _undoStack.RemoveAt(0);
        _redoStack.Clear();
    }

    public void Undo()
    {
        if (_undoStack.Count == 0) return;
        _redoStack.Add(Current.DeepClone());
        Current = _undoStack[^1];
        _undoStack.RemoveAt(_undoStack.Count - 1);
        ViewingSnapshotB = false;
        RebakeCurves();
    }

    public void Redo()
    {
        if (_redoStack.Count == 0) return;
        _undoStack.Add(Current.DeepClone());
        Current = _redoStack[^1];
        _redoStack.RemoveAt(_redoStack.Count - 1);
        ViewingSnapshotB = false;
        RebakeCurves();
    }

    public void CaptureSnapshotB()
    {
        SnapshotB = Current.DeepClone();
        ViewingSnapshotB = false;
    }

    public void SwapWithSnapshotB()
    {
        if (SnapshotB == null)
        {
            CaptureSnapshotB();
            return;
        }
        ViewingSnapshotB = !ViewingSnapshotB;
        RebakeCurves();
    }

    public void ApplyCameraProfile(CameraProfile profile, bool pushUndo = true)
    {
        if (pushUndo) PushUndo();
        Current.ActiveStarterLook = "None";
        Current.CameraProfileId = profile.Id;
        Current.Camera = profile.Clone();
        Current.ProfileStrength = profile.DefaultStrength;
        if (AutoSyncLensWithCamera)
            OpticsPresetCatalog.ApplyLensToExisting(Current.Optics, profile.Id);
        ViewingSnapshotB = false;
    }

    public void ResetOpticsToCurrentCamera()
    {
        PushUndo();
        OpticsPresetCatalog.ApplyLensToExisting(Current.Optics, Current.CameraProfileId);
        ViewingSnapshotB = false;
    }

    public void LoadSnapshot(ColorGradingSnapshot snap, bool pushUndo = true)
    {
        if (pushUndo) PushUndo();
        Current = snap.DeepClone();
        EnsureValidArrays(Current);
        ViewingSnapshotB = false;
        RebakeCurves();
    }

    public void ResetAll()
    {
        PushUndo();
        Current = new ColorGradingSnapshot();
        ViewingSnapshotB = false;
        RebakeCurves();
    }

    public void RebakeCurves()
    {
        var look = ActiveLook;
        Span<float> r = stackalloc float[SplineMath.CurveLutSamples];
        Span<float> g = stackalloc float[SplineMath.CurveLutSamples];
        Span<float> b = stackalloc float[SplineMath.CurveLutSamples];
        Span<float> m = stackalloc float[SplineMath.CurveLutSamples];

        SplineMath.BakeChannel(look.RedCurve, r);
        SplineMath.BakeChannel(look.GreenCurve, g);
        SplineMath.BakeChannel(look.BlueCurve, b);
        SplineMath.BakeChannel(look.MasterCurve, m);

        for (int i = 0; i < SplineMath.CurveLutSamples; i++)
            BakedCurveLut[i] = new Vector4(r[i], g[i], b[i], m[i]);

        CurveSequence++;
    }

    private static void EnsureValidArrays(ColorGradingSnapshot s)
    {
        static float ClampF(float v, float min, float max, float fb) => float.IsFinite(v) ? Math.Clamp(v, min, max) : fb;
        static Vector3 ClampV3(Vector3 v, float min, float max, Vector3 fb) => new(
            ClampF(v.X, min, max, fb.X), ClampF(v.Y, min, max, fb.Y), ClampF(v.Z, min, max, fb.Z));
        static List<Vector2> SanitizeCurve(List<Vector2>? pts)
        {
            if (pts == null || pts.Count < 2) return SplineMath.CreateIdentityPoints();
            const int MaxCurvePoints = 64;
            int count = Math.Min(pts.Count, MaxCurvePoints);
            var res = new List<Vector2>(count);
            for (int i = 0; i < count; i++)
            {
                var p = pts[i];
                res.Add(new Vector2(ClampF(p.X, 0f, 1f, 0.5f), ClampF(p.Y, 0f, 1f, 0.5f)));
            }
            return res;
        }

        if (s.Camera == null) s.Camera = new CameraProfile();
        var cam = s.Camera;
        cam.MatrixRow0        = ClampV3(cam.MatrixRow0, -4f, 4f, Vector3.UnitX);
        cam.MatrixRow1        = ClampV3(cam.MatrixRow1, -4f, 4f, Vector3.UnitY);
        cam.MatrixRow2        = ClampV3(cam.MatrixRow2, -4f, 4f, Vector3.UnitZ);
        cam.DefaultStrength   = ClampF(cam.DefaultStrength, 0f, 1.5f, 0.90f);
        cam.SkinProtect       = ClampF(cam.SkinProtect, 0f, 1.5f, 0.50f);
        cam.ColorDensity      = ClampF(cam.ColorDensity, -1f, 2f, 0f);
        cam.CamSatScale       = ClampF(cam.CamSatScale, 0f, 3f, 1f);
        cam.KneeStart         = ClampF(cam.KneeStart, 0.05f, 1f, 0.65f);
        cam.RollOffStrength   = ClampF(cam.RollOffStrength, 0f, 2f, 0f);
        cam.HighlightDesat    = ClampF(cam.HighlightDesat, 0f, 1f, 0f);
        cam.ShadowToe         = ClampF(cam.ShadowToe, -1f, 1f, 0f);
        cam.ShadowTint        = ClampV3(cam.ShadowTint, -1f, 1f, Vector3.Zero);
        cam.HighlightTint     = ClampV3(cam.HighlightTint, -1f, 1f, Vector3.Zero);
        cam.BWStrength        = ClampF(cam.BWStrength, 0f, 1f, 0f);
        cam.BWMix             = ClampV3(cam.BWMix, -1f, 2f, new Vector3(0.25f, 0.62f, 0.13f));
        cam.MicroContrast     = ClampF(cam.MicroContrast, -1f, 1f, 0f);
        cam.VignetteStrength  = ClampF(cam.VignetteStrength, 0f, 1.5f, 0f);
        cam.VignetteRadius    = ClampF(cam.VignetteRadius, 0.1f, 2f, 0.85f);
        cam.HalationStrength  = ClampF(cam.HalationStrength, 0f, 2f, 0f);
        cam.HalationThreshold = ClampF(cam.HalationThreshold, 0.05f, 2f, 0.75f);
        cam.HalationRadius    = ClampF(cam.HalationRadius, 0f, 6f, 1f);
        cam.HalationTint      = ClampV3(cam.HalationTint, 0f, 2f, new Vector3(1f, 0.36f, 0.11f));
        if (cam.CalibBands == null || cam.CalibBands.Length != 6)
            cam.CalibBands = new Vector3[6];
        for (int i = 0; i < 6; i++)
            cam.CalibBands[i] = ClampV3(cam.CalibBands[i], -1f, 1f, Vector3.Zero);

        if (s.Optics == null)
            s.Optics = OpticsPresetCatalog.GetDefaultForCamera(s.CameraProfileId ?? "neutral_bypass");
        s.Optics.Sanitize();

        if (s.UserHSL == null || s.UserHSL.Length != 6)
            s.UserHSL = new Vector3[6];
        for (int i = 0; i < 6; i++)
            s.UserHSL[i] = ClampV3(s.UserHSL[i], -1f, 1f, Vector3.Zero);

        s.MasterStrength = ClampF(s.MasterStrength, 0f, 1f, 1f);
        s.ProfileStrength = ClampF(s.ProfileStrength, 0f, 1.5f, 0f);
        s.Temperature = ClampF(s.Temperature, -1f, 1f, 0f);
        s.Tint = ClampF(s.Tint, -1f, 1f, 0f);
        s.Exposure = ClampF(s.Exposure, -4f, 4f, 0f);
        s.Contrast = ClampF(s.Contrast, -1f, 1f, 0f);
        s.ContrastPivot = ClampF(s.ContrastPivot, 0.05f, 0.95f, 0.435f);
        s.Highlights = ClampF(s.Highlights, -1f, 1f, 0f);
        s.Shadows = ClampF(s.Shadows, -1f, 1f, 0f);
        s.Whites = ClampF(s.Whites, -1f, 1f, 0f);
        s.Blacks = ClampF(s.Blacks, -1f, 1f, 0f);
        s.Clarity = ClampF(s.Clarity, -1f, 1f, 0f);
        s.ClarityRadius = ClampF(s.ClarityRadius, 0.5f, 5f, 1.75f);
        s.ClarityEdgeProtect = ClampF(s.ClarityEdgeProtect, 0f, 1f, 0.65f);
        s.WheelsStrength = ClampF(s.WheelsStrength, 0f, 1.5f, 0.35f);
        var neutral = new Vector3(0.5f, 0.5f, 0.5f);
        s.LiftColor = ClampV3(s.LiftColor, 0f, 1f, neutral);
        s.GammaColor = ClampV3(s.GammaColor, 0f, 1f, neutral);
        s.GainColor = ClampV3(s.GainColor, 0f, 1f, neutral);
        s.Vibrance = ClampF(s.Vibrance, -1f, 1f, 0f);
        s.Saturation = ClampF(s.Saturation, -1f, 1f, 0f);
        s.CurveMode = Math.Clamp(s.CurveMode, 0, 2);
        s.MasterBlendMode = Math.Clamp(s.MasterBlendMode, 0, 2);
        s.MasterCurve = SanitizeCurve(s.MasterCurve);
        s.RedCurve = SanitizeCurve(s.RedCurve);
        s.GreenCurve = SanitizeCurve(s.GreenCurve);
        s.BlueCurve = SanitizeCurve(s.BlueCurve);
        s.TonemapMode = Math.Clamp(s.TonemapMode, 0, 4);
        s.TonemapBlend = ClampF(s.TonemapBlend, 0f, 1f, 1f);
        s.SoftLightOpacity = ClampF(s.SoftLightOpacity, 0f, 1f, 0f);
        s.SoftLightShadowProtect = ClampF(s.SoftLightShadowProtect, 0f, 1f, 0f);
        s.SoftLightHighlightProtect = ClampF(s.SoftLightHighlightProtect, 0f, 1f, 0f);
        s.SoftLightChromaControl = ClampF(s.SoftLightChromaControl, 0f, 1f, 1f);
    }
}
