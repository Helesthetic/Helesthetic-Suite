using System.Numerics;
using Newtonsoft.Json;

namespace HelestheticStudio;

public sealed class LightingUndoSnapshot
{
    public int SelectedLightIndex { get; set; }
    public Vector3 SubjectAnchorWorld { get; set; }
    public bool HasInitializedRig { get; set; }

    public float MasterExposureEV { get; set; }
    public float SceneDimming { get; set; }
    public float BackdropDimming { get; set; }
    public float BackdropStart { get; set; }
    public float BackdropRange { get; set; }
    public float DepthScaleMultiplier { get; set; }

    public float SpecularStrength { get; set; }
    public float SurfaceRoughness { get; set; }
    public float WrapDiffuse { get; set; }
    public float BacklightOcclusion { get; set; }
    public float SkinSSSStrength { get; set; }
    public Vector3 SkinSSSColor { get; set; }
    public float HighlightRolloff { get; set; }
    public float NormalSmoothRadius { get; set; }
    public float NormalEdgePreserve { get; set; }

    public bool EnableProgressiveShadows { get; set; }
    public int MaxAccumFrames { get; set; }
    public float PenumbraScale { get; set; }
    public int ShadowSteps { get; set; }
    public float ShadowMaxDistance { get; set; }
    public float ShadowThickness { get; set; }
    public float ShadowBias { get; set; }
    public float ShadowStrength { get; set; }
    public float ShadowBlurRadius { get; set; }
    public float SkyCutoff { get; set; }

    public List<StudioLight> Lights { get; set; } = [];
    public SsgiSettings Ssgi { get; set; } = new();
    public GodRaysSettings? GodRays { get; set; }
}

/// <summary>
/// Full Undo / Redo stack for the Lighting & GI workspace (8 Lights, ImGuizmo transforms,
/// Darkroom, Material/SSS, Contact Shadows, SSGI/AO, and GodRays parameters).
/// </summary>
public sealed class LightingHistory
{
    private const int MaxHistory = 40;
    private static readonly JsonSerializerSettings JsonOpts = new()
    {
        ObjectCreationHandling = ObjectCreationHandling.Replace,
    };

    private readonly List<string> _undoStack = [];
    private readonly List<string> _redoStack = [];

    public bool CanUndo => _undoStack.Count > 0;
    public bool CanRedo => _redoStack.Count > 0;

    public void PushUndo(StudioState studio, SsgiState ssgi, GodRaysState godRays)
    {
        _undoStack.Add(Serialize(studio, ssgi, godRays));
        if (_undoStack.Count > MaxHistory)
            _undoStack.RemoveAt(0);
        _redoStack.Clear();
    }

    public void Undo(StudioState studio, SsgiState ssgi, GodRaysState godRays)
    {
        if (_undoStack.Count == 0) return;
        _redoStack.Add(Serialize(studio, ssgi, godRays));
        string json = _undoStack[^1];
        _undoStack.RemoveAt(_undoStack.Count - 1);
        Apply(json, studio, ssgi, godRays);
    }

    public void Redo(StudioState studio, SsgiState ssgi, GodRaysState godRays)
    {
        if (_redoStack.Count == 0) return;
        _undoStack.Add(Serialize(studio, ssgi, godRays));
        string json = _redoStack[^1];
        _redoStack.RemoveAt(_redoStack.Count - 1);
        Apply(json, studio, ssgi, godRays);
    }

    private static string Serialize(StudioState s, SsgiState g, GodRaysState gr)
    {
        var snap = new LightingUndoSnapshot
        {
            SelectedLightIndex = s.SelectedLightIndex,
            SubjectAnchorWorld = s.SubjectAnchorWorld,
            HasInitializedRig = s.HasInitializedRig,
            MasterExposureEV = s.MasterExposureEV,
            SceneDimming = s.SceneDimming,
            BackdropDimming = s.BackdropDimming,
            BackdropStart = s.BackdropStart,
            BackdropRange = s.BackdropRange,
            DepthScaleMultiplier = s.DepthScaleMultiplier,
            SpecularStrength = s.SpecularStrength,
            SurfaceRoughness = s.SurfaceRoughness,
            WrapDiffuse = s.WrapDiffuse,
            BacklightOcclusion = s.BacklightOcclusion,
            SkinSSSStrength = s.SkinSSSStrength,
            SkinSSSColor = s.SkinSSSColor,
            HighlightRolloff = s.HighlightRolloff,
            NormalSmoothRadius = s.NormalSmoothRadius,
            NormalEdgePreserve = s.NormalEdgePreserve,
            EnableProgressiveShadows = s.EnableProgressiveShadows,
            MaxAccumFrames = s.MaxAccumFrames,
            PenumbraScale = s.PenumbraScale,
            ShadowSteps = s.ShadowSteps,
            ShadowMaxDistance = s.ShadowMaxDistance,
            ShadowThickness = s.ShadowThickness,
            ShadowBias = s.ShadowBias,
            ShadowStrength = s.ShadowStrength,
            ShadowBlurRadius = s.ShadowBlurRadius,
            SkyCutoff = s.SkyCutoff,
            Lights = s.Lights.Select(l => l.Clone(l.Name, Vector3.Zero)).ToList(),
            Ssgi = g.Settings.Clone(),
            GodRays = gr.Settings.Clone(),
        };
        // Preserve exact Solo flags (Clone clears Solo)
        for (int i = 0; i < snap.Lights.Count && i < s.Lights.Count; i++)
            snap.Lights[i].Solo = s.Lights[i].Solo;

        return JsonConvert.SerializeObject(snap, JsonOpts);
    }

    private static void Apply(string json, StudioState s, SsgiState g, GodRaysState gr)
    {
        var snap = JsonConvert.DeserializeObject<LightingUndoSnapshot>(json, JsonOpts);
        if (snap == null) return;

        s.SelectedLightIndex = snap.SelectedLightIndex;
        s.SubjectAnchorWorld = snap.SubjectAnchorWorld;
        s.HasInitializedRig = snap.HasInitializedRig;
        s.MasterExposureEV = snap.MasterExposureEV;
        s.SceneDimming = snap.SceneDimming;
        s.BackdropDimming = snap.BackdropDimming;
        s.BackdropStart = snap.BackdropStart;
        s.BackdropRange = snap.BackdropRange;
        s.DepthScaleMultiplier = snap.DepthScaleMultiplier;
        s.SpecularStrength = snap.SpecularStrength;
        s.SurfaceRoughness = snap.SurfaceRoughness;
        s.WrapDiffuse = snap.WrapDiffuse;
        s.BacklightOcclusion = snap.BacklightOcclusion;
        s.SkinSSSStrength = snap.SkinSSSStrength;
        s.SkinSSSColor = snap.SkinSSSColor;
        s.HighlightRolloff = snap.HighlightRolloff;
        s.NormalSmoothRadius = snap.NormalSmoothRadius;
        s.NormalEdgePreserve = snap.NormalEdgePreserve;
        s.EnableProgressiveShadows = snap.EnableProgressiveShadows;
        s.MaxAccumFrames = snap.MaxAccumFrames;
        s.PenumbraScale = snap.PenumbraScale;
        s.ShadowSteps = snap.ShadowSteps;
        s.ShadowMaxDistance = snap.ShadowMaxDistance;
        s.ShadowThickness = snap.ShadowThickness;
        s.ShadowBias = snap.ShadowBias;
        s.ShadowStrength = snap.ShadowStrength;
        s.ShadowBlurRadius = snap.ShadowBlurRadius;
        s.SkyCutoff = snap.SkyCutoff;

        s.Lights.Clear();
        if (snap.Lights != null)
            s.Lights.AddRange(snap.Lights);
        s.ClampSelection();

        if (snap.Ssgi != null)
            g.Settings = snap.Ssgi.Clone();

        if (snap.GodRays != null)
            gr.Settings = snap.GodRays.Clone();
    }
}
