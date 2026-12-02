using System.Numerics;
using Newtonsoft.Json;

namespace HelestheticStudio;

public sealed class StudioLight
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "Studio Light";
    public bool Enabled { get; set; } = true;
    public bool Solo { get; set; } = false;
    public int Type { get; set; } = 0; // 0..8 = ReShade Studio Lights, 9..12 = Native FFXIV Game Lights (Point/Spot/Flat/Sun)
    public bool IsGameLight => Type >= 9 && Type <= 12;
    public bool GameSpecular { get; set; } = true; // Native FFXIV LightFlags.SpecularHighlights
    public float Kelvin { get; set; } = 5000f;
    public Vector3 Tint { get; set; } = Vector3.One;
    public float Intensity { get; set; } = 2.0f;
    public Vector3 WorldPos { get; set; } = Vector3.Zero;
    public Vector3 WorldTarget { get; set; } = Vector3.Zero;
    public Vector3 WorldMid { get; set; } = Vector3.Zero; // Mid control point (P1) for Type 6 Spline Light
    public float Size { get; set; } = 1.0f;
    public float Range { get; set; } = 12.0f;
    public float SpotAngle { get; set; } = 35.0f;
    public float SpotSoftness { get; set; } = 0.45f;
    public int Gobo { get; set; } = 0; // Spot Gobo OR Spline Shape (0=Arch, 1=S-Curve, 2=Halo Loop)
    public bool CastShadow { get; set; } = true;
    public float ShadowStrength { get; set; } = 0.95f;  // 0.0..1.0 per-light shadow opacity
    public float ShadowSoftness { get; set; } = 1.00f;  // 0.0 (hard/crisp)..2.0 (silky soft penumbra)
    public float WrapSoftness { get; set; } = 0.50f;    // 0.0 (hard terminator)..1.0 (soft skin wrap)
    public float VisibleGlow { get; set; } = 0.0f;      // 0=Invisible, >0 = Visible 3D Depth-Occluded Neon (Tube/Ring/Spline/Plane)
    public float TubeThickness { get; set; } = 0.045f;  // Ring Light neon tube thickness (m)
    public float PlaneHeight { get; set; } = 0.85f;     // Plane Light (Type 7) height in meters (Size = Width)
    public string IesProfileId { get; set; } = "builtin:scallop"; // IES Light (Type 8) profile ID
    public Vector3 GizmoEulerDeg { get; set; } = Vector3.Zero; // Trackball / Inspector Euler display (deg)
    public Vector3 GizmoScale3 { get; set; } = Vector3.One;    // Inspector Scale display (X/Y/Z)

    public StudioLight Clone(string newName, Vector3 offset) => new()
    {
        Name = newName,
        Enabled = Enabled,
        Solo = false,
        Type = Type,
        Kelvin = Kelvin,
        Tint = Tint,
        Intensity = Intensity,
        WorldPos = WorldPos + offset,
        WorldTarget = WorldTarget + offset,
        WorldMid = WorldMid + offset,
        Size = Size,
        Range = Range,
        SpotAngle = SpotAngle,
        SpotSoftness = SpotSoftness,
        Gobo = Gobo,
        CastShadow = CastShadow,
        ShadowStrength = ShadowStrength,
        ShadowSoftness = ShadowSoftness,
        WrapSoftness = WrapSoftness,
        VisibleGlow = VisibleGlow,
        TubeThickness = TubeThickness,
        PlaneHeight = PlaneHeight,
        IesProfileId = IesProfileId,
        GameSpecular = GameSpecular,
        GizmoEulerDeg = GizmoEulerDeg,
        GizmoScale3 = GizmoScale3,
    };
}

public sealed class PresetLightDto
{
    public string Name { get; set; } = "Light";
    public bool Enabled { get; set; } = true;
    public int Type { get; set; }
    public float Kelvin { get; set; } = 5000f;
    public float[] Tint { get; set; } = [1f, 1f, 1f];
    public float Intensity { get; set; } = 2.0f;
    // Saved in Character-Relative Basis: [Right, Up, Forward] in meters!
    public float[] LocalPos { get; set; } = [0f, 1f, 1.5f];
    public float[] LocalTarget { get; set; } = [0f, 0f, 0f];
    public float[]? LocalMid { get; set; }
    public float Size { get; set; } = 1.0f;
    public float Range { get; set; } = 12.0f;
    public float SpotAngle { get; set; } = 35.0f;
    public float SpotSoftness { get; set; } = 0.45f;
    public int Gobo { get; set; }
    public bool CastShadow { get; set; } = true;
    public float ShadowStrength { get; set; } = 0.95f;
    public float ShadowSoftness { get; set; } = 1.00f;
    public float WrapSoftness { get; set; } = 0.50f;
    public float? VisibleGlow { get; set; }
    public float? TubeThickness { get; set; }
    public float? PlaneHeight { get; set; }
    public string? IesProfileId { get; set; }
    public bool? GameSpecular { get; set; }
}

public sealed class StudioPresetDto
{
    public int FormatVersion { get; set; } = 2;
    public float MasterExposureEV { get; set; } = 0f;
    public float SceneDimming { get; set; } = 0.45f;
    public float BackdropDimming { get; set; } = 0.25f;
    public float BackdropStart { get; set; } = 1.5f;
    public float BackdropRange { get; set; } = 4.0f;

    // Material & Skin Shading (optional in v1 presets)
    public float? SpecularStrength { get; set; }
    public float? SurfaceRoughness { get; set; }
    public float? WrapDiffuse { get; set; }
    public float? BacklightOcclusion { get; set; }
    public float? SkinSSSStrength { get; set; }
    public float[]? SkinSSSColor { get; set; }
    public float? HighlightRolloff { get; set; }
    public float? NormalSmoothRadius { get; set; }
    public float? NormalEdgePreserve { get; set; }

    // Shadow Engine (optional in v1 presets)
    public bool? EnableProgressiveShadows { get; set; }
    public int? MaxAccumFrames { get; set; }
    public float? PenumbraScale { get; set; }
    public int? ShadowSteps { get; set; }
    public float? ShadowMaxDistance { get; set; }
    public float? ShadowThickness { get; set; }
    public float? ShadowBias { get; set; }
    public float? ShadowStrength { get; set; }
    public float? ShadowBlurRadius { get; set; }
    public float? SkyCutoff { get; set; }

    public SsgiSettings? Ssgi { get; set; }
    public List<PresetLightDto> Lights { get; set; } = [];
}

public sealed class StudioState
{
    public const int MaxStudioLights = BridgeIpc.MaxLights;
    public const int MaxGameLights   = NativeGameLightManager.MaxGameLights;
    public const int MaxLights       = MaxStudioLights + MaxGameLights;

    public int StudioLightCount => Lights.Count(l => !l.IsGameLight);
    public int GameLightCount   => Lights.Count(l => l.IsGameLight);
    public bool CanSpawnStudioLight => StudioLightCount < MaxStudioLights;
    public bool CanSpawnGameLight   => GameLightCount   < MaxGameLights;

    public bool BridgeActive { get; set; } = false;
    public bool PhotoModeHideGizmos { get; set; } = false;
    public bool ShowViewportGizmo { get; set; } = true;
    public bool ShowShaderWireframe { get; set; } = true;

    public int SelectedLightIndex { get; set; } = 0;
    public HashSet<int> SelectedLightIndices { get; } = [];
    public int GizmoOperationMode { get; set; } = 0; // 0=Move (Translate), 1=Rotate, 2=Scale
    public bool GizmoWholeObject { get; set; } = true; // true = Uniform Whole Light (Blender Object Mode), false = Individual Point/Handle
    public int GizmoHandleMode { get; set; } = 0; // 0=Pos/Start, 1=Target/End, 2=Mid Bend (Spline)
    public bool EditTargetMode
    {
        get => !GizmoWholeObject && GizmoHandleMode == 1;
        set
        {
            GizmoWholeObject = false;
            GizmoHandleMode = value ? 1 : 0;
        }
    }

    public bool IsLightSelected(int idx) =>
        idx == SelectedLightIndex || SelectedLightIndices.Contains(idx);

    public void SelectSingleLight(int idx)
    {
        SelectedLightIndices.Clear();
        SelectedLightIndex = idx;
        if (idx >= 0 && idx < Lights.Count)
            SelectedLightIndices.Add(idx);
    }

    public void ToggleMultiSelectLight(int idx)
    {
        if (idx < 0 || idx >= Lights.Count) return;
        if (SelectedLightIndices.Count == 0 && SelectedLightIndex >= 0 && SelectedLightIndex < Lights.Count)
            SelectedLightIndices.Add(SelectedLightIndex);

        if (SelectedLightIndices.Contains(idx))
        {
            if (SelectedLightIndices.Count > 1)
            {
                SelectedLightIndices.Remove(idx);
                if (SelectedLightIndex == idx)
                    SelectedLightIndex = SelectedLightIndices.First();
            }
        }
        else
        {
            SelectedLightIndices.Add(idx);
            SelectedLightIndex = idx;
            GizmoWholeObject = true;
        }
    }

    public void SelectAllLights()
    {
        SelectedLightIndices.Clear();
        for (int i = 0; i < Lights.Count; i++)
            SelectedLightIndices.Add(i);
        if (Lights.Count > 0 && (SelectedLightIndex < 0 || SelectedLightIndex >= Lights.Count))
            SelectedLightIndex = 0;
        GizmoWholeObject = true;
    }

    public List<int> GetEffectiveSelectedIndices()
    {
        var list = new List<int>();
        for (int i = 0; i < Lights.Count; i++)
        {
            if (IsLightSelected(i))
                list.Add(i);
        }
        return list;
    }

    public static Vector3 GetLightPivot(StudioLight l) => l.Type switch
    {
        4 => 0.5f * (l.WorldPos + l.WorldTarget),
        6 => l.Gobo == 2 ? 0.5f * (l.WorldPos + l.WorldTarget) : (l.WorldPos + l.WorldMid + l.WorldTarget) / 3f,
        _ => l.WorldPos,
    };

    public static void GetPlaneWorldBasis(Vector3 pos, Vector3 target, float rollDeg, out Vector3 uWorld, out Vector3 vWorld)
    {
        var n = target - pos;
        n = n.LengthSquared() > 1e-6f ? Vector3.Normalize(n) : Vector3.UnitZ;
        var refUp = MathF.Abs(n.Y) < 0.95f ? Vector3.UnitY : Vector3.UnitX;
        var u0 = Vector3.Normalize(Vector3.Cross(refUp, n));
        var v0 = Vector3.Cross(n, u0);
        float rad = rollDeg * (MathF.PI / 180f);
        float c = MathF.Cos(rad);
        float s = MathF.Sin(rad);
        uWorld = u0 * c + v0 * s;
        vWorld = -u0 * s + v0 * c;
    }

    public static float ComputePlaneRollDeg(Vector3 pos, Vector3 target, Vector3 desiredUWorld)
    {
        var n = target - pos;
        n = n.LengthSquared() > 1e-6f ? Vector3.Normalize(n) : Vector3.UnitZ;
        var refUp = MathF.Abs(n.Y) < 0.95f ? Vector3.UnitY : Vector3.UnitX;
        var u0 = Vector3.Normalize(Vector3.Cross(refUp, n));
        var v0 = Vector3.Cross(n, u0);
        float ux = Vector3.Dot(desiredUWorld, u0);
        float uy = Vector3.Dot(desiredUWorld, v0);
        return MathF.Atan2(uy, ux) * (180f / MathF.PI);
    }
    public int SpawnAnchorMode { get; set; } = 0; // 0=Camera Focus, 1=Selected Target, 2=Local Player

    // Studio Environment & Darkroom
    public float MasterExposureEV { get; set; } = 0.0f;
    public float SceneDimming { get; set; } = 0.45f;
    public float BackdropDimming { get; set; } = 0.25f;
    public float BackdropStart { get; set; } = 1.5f;
    public float BackdropRange { get; set; } = 4.0f;
    public float DepthScaleMultiplier { get; set; } = 1.0f;

    // Material & Skin Shading (formerly in ReShade UI)
    public float SpecularStrength { get; set; } = 0.45f;
    public float SurfaceRoughness { get; set; } = 0.48f;
    public float WrapDiffuse { get; set; } = 0.22f;
    public float BacklightOcclusion { get; set; } = 0.80f;
    public float SkinSSSStrength { get; set; } = 0.28f;
    public Vector3 SkinSSSColor { get; set; } = new(0.95f, 0.32f, 0.16f);
    public float HighlightRolloff { get; set; } = 0.65f;
    public float NormalSmoothRadius { get; set; } = 1.40f;
    public float NormalEdgePreserve { get; set; } = 2.00f;

    // Shadow Engine & Quality (formerly in ReShade UI)
    public bool EnableProgressiveShadows { get; set; } = true;
    public int MaxAccumFrames { get; set; } = 32;
    public float PenumbraScale { get; set; } = 1.00f;
    public int ShadowSteps { get; set; } = 18;
    public float ShadowMaxDistance { get; set; } = 1.60f;
    public float ShadowThickness { get; set; } = 0.16f;
    public float ShadowBias { get; set; } = 0.022f;
    public float ShadowStrength { get; set; } = 0.92f;
    public float ShadowBlurRadius { get; set; } = 1.50f;
    public float SkyCutoff { get; set; } = 0.985f;

    // Debug View (formerly in ReShade UI)
    public int DebugView { get; set; } = 0;
    public float SplitPosition { get; set; } = 0.50f;

    public Vector3 SubjectAnchorWorld { get; set; } = Vector3.Zero;
    public bool HasInitializedRig { get; set; } = false;

    public List<StudioLight> Lights { get; } = [];

    public void ResetMaterialDefaults()
    {
        SpecularStrength = 0.45f;
        SurfaceRoughness = 0.48f;
        WrapDiffuse = 0.22f;
        BacklightOcclusion = 0.80f;
        SkinSSSStrength = 0.28f;
        SkinSSSColor = new(0.95f, 0.32f, 0.16f);
        HighlightRolloff = 0.65f;
        NormalSmoothRadius = 1.40f;
        NormalEdgePreserve = 2.00f;
    }

    public void ResetShadowDefaults()
    {
        EnableProgressiveShadows = true;
        MaxAccumFrames = 32;
        PenumbraScale = 1.00f;
        ShadowSteps = 18;
        ShadowMaxDistance = 1.60f;
        ShadowThickness = 0.16f;
        ShadowBias = 0.022f;
        ShadowStrength = 0.92f;
        ShadowBlurRadius = 1.50f;
        SkyCutoff = 0.985f;
    }

    public bool AnySoloActive => Lights.Any(l => l.Solo);

    public bool IsLightEffectivelyEnabled(StudioLight light)
    {
        if (AnySoloActive)
            return light.Solo;
        return light.Enabled;
    }

    public void ClampSelection()
    {
        SelectedLightIndices.RemoveWhere(i => i < 0 || i >= Lights.Count);
        if (Lights.Count == 0)
        {
            SelectedLightIndex = -1;
            SelectedLightIndices.Clear();
        }
        else
        {
            SelectedLightIndex = Math.Clamp(SelectedLightIndex, 0, Lights.Count - 1);
            if (SelectedLightIndices.Count == 0)
                SelectedLightIndices.Add(SelectedLightIndex);
        }
    }

    private static (Vector3 right, Vector3 up, Vector3 fwd) BuildCharacterBasis(Vector3 subjectForward)
    {
        var fwd = subjectForward;
        fwd.Y = 0f;
        if (fwd.LengthSquared() < 1e-4f)
            fwd = Vector3.UnitZ;
        fwd = Vector3.Normalize(fwd);
        var up = Vector3.UnitY;
        var right = Vector3.Normalize(Vector3.Cross(up, fwd));
        return (right, up, fwd);
    }

    public bool SpawnLight(int lightType, Vector3 subjectChestWorld, Vector3 subjectForward)
    {
        bool isGame = lightType >= 9 && lightType <= 12;
        if (isGame ? !CanSpawnGameLight : !CanSpawnStudioLight)
            return false;

        var (right, up, fwd) = BuildCharacterBasis(subjectForward);
        int idx = Lights.Count;
        int engineIdx = isGame ? GameLightCount : StudioLightCount;

        // Always spawn on the active Camera PoV front hemisphere aiming straight at the subject
        // (Light 1 straight from camera PoV slightly elevated; subsequent lights fan left/right in front)
        float[] povAnglesDeg = [0f, -32f, 32f, -54f, 54f, -18f, 18f, 0f];
        float[] povHeights   = [0.60f, 0.75f, 0.45f, 0.85f, 0.55f, 1.05f, 1.05f, -0.35f];
        float angle = povAnglesDeg[idx % povAnglesDeg.Length] * (MathF.PI / 180f);
        float heightOff = povHeights[idx % povHeights.Length];
        float dist = 1.85f;
        var pos = subjectChestWorld
            + right * (MathF.Sin(angle) * dist)
            + fwd * (MathF.Cos(angle) * dist)
            + up * heightOff;

        string baseName = lightType switch
        {
            0  => $"Softbox {engineIdx + 1}",
            1  => $"Spotlight {engineIdx + 1}",
            2  => $"Point Light {engineIdx + 1}",
            3  => $"Sun / Window {engineIdx + 1}",
            4  => $"Tube Light {engineIdx + 1}",
            5  => $"Ring Light {engineIdx + 1}",
            6  => $"Spline Light {engineIdx + 1}",
            7  => $"Plane Light {engineIdx + 1}",
            8  => $"IES Light {engineIdx + 1}",
            9  => $"Game Point {engineIdx + 1}",
            10 => $"Game Spot {engineIdx + 1}",
            11 => $"Game Flat {engineIdx + 1}",
            12 => $"Game Sun {engineIdx + 1}",
            _  => $"Studio Light {engineIdx + 1}",
        };

        var targetPos = subjectChestWorld;
        var midPos = subjectChestWorld + up * 0.85f;
        float defaultSize = lightType switch
        {
            0  => 1.1f,
            4  => 0.055f, // Tube radius
            5  => 0.65f,  // Ring radius
            6  => 0.050f, // Spline tube radius
            7  => 1.25f,  // Plane width
            8  => 0.25f,  // IES emitter size
            11 => 1.20f,  // Game Flat width
            _  => 0.45f,
        };
        float defaultGlow = (lightType == 4 || lightType == 6) ? 0.85f : 0.0f;

        if (lightType == 4)
        {
            // Spawn a sleek vertical LED tube standing beside the subject (Camera PoV front-side)
            float sideSign = (idx % 2 == 0) ? -1f : 1f;
            var baseCtr = subjectChestWorld + right * (sideSign * 1.15f) + fwd * 0.75f;
            pos       = baseCtr - up * 0.65f;
            targetPos = baseCtr + up * 0.85f;
            midPos    = baseCtr;
        }
        else if (lightType == 5)
        {
            // Spawn a beauty Ring Light directly in front of the subject facing their face
            pos       = subjectChestWorld + fwd * 1.45f + up * 0.25f;
            targetPos = subjectChestWorld + up * 0.20f;
            midPos    = pos;
        }
        else if (lightType == 6)
        {
            // Spawn a dramatic 3D Curved Arch Spline behind/around the subject's head & shoulders
            var arcCtr = subjectChestWorld - fwd * 0.45f + up * 0.25f;
            pos       = arcCtr - right * 1.05f - up * 0.35f;
            targetPos = arcCtr + right * 1.05f - up * 0.35f;
            midPos    = arcCtr + up * 1.15f;
        }

        var newLight = new StudioLight
        {
            Name = baseName,
            Enabled = true,
            Type = lightType,
            Kelvin = (lightType == 1 || lightType == 10) ? 4800f : 5400f,
            Tint = lightType == 4
                ? ((idx % 2 == 0) ? new Vector3(1.00f, 0.74f, 0.34f) : new Vector3(0.32f, 0.92f, 0.96f))
                : (lightType == 6 ? new Vector3(0.95f, 0.55f, 1.00f) : Vector3.One),
            Intensity = isGame
                ? (lightType == 10 ? 3.2f : (lightType == 12 ? 1.6f : 2.2f))
                : (lightType == 1 ? 2.4f : (lightType >= 4 ? 2.0f : 1.8f)),
            WorldPos = pos,
            WorldTarget = targetPos,
            WorldMid = midPos,
            Size = defaultSize,
            Range = lightType == 12 ? 30f : 12f,
            SpotAngle = (lightType == 7 || lightType == 11) ? 0f : (lightType == 10 ? 45f : 35f),
            SpotSoftness = 0.45f,
            Gobo = isGame ? (lightType == 12 ? 0 : 1) : 0, // Game Lights: 0=Linear, 1=Quadratic, 2=Cubic falloff
            CastShadow = isGame ? true : (Lights.Count(l => !l.IsGameLight && l.CastShadow) < 3),
            ShadowStrength = 0.95f,
            ShadowSoftness = isGame ? 1.00f : ((lightType == 0 || (lightType >= 4 && lightType <= 7)) ? 1.20f : (lightType == 1 || lightType == 8 ? 0.35f : 0.25f)),
            WrapSoftness = (lightType == 0 || (lightType >= 4 && lightType <= 7)) ? 0.70f : 0.25f,
            VisibleGlow = defaultGlow,
            TubeThickness = 0.045f,
            PlaneHeight = lightType == 11 ? 0.90f : 0.85f,
            IesProfileId = "builtin:scallop",
            GameSpecular = true,
        };

        Lights.Add(newLight);
        SelectSingleLight(Lights.Count - 1);
        GizmoWholeObject = true;
        GizmoHandleMode = (lightType == 6) ? 2 : 0;
        SubjectAnchorWorld = subjectChestWorld;
        HasInitializedRig = true;
        return true;
    }

    public bool DuplicateLight(int idx)
    {
        if (idx < 0 || idx >= Lights.Count)
            return false;

        var src = Lights[idx];
        if (src.IsGameLight ? !CanSpawnGameLight : !CanSpawnStudioLight)
            return false;

        var copy = src.Clone($"{src.Name} Copy", new Vector3(0.45f, 0.25f, 0.0f));
        Lights.Add(copy);
        SelectSingleLight(Lights.Count - 1);
        return true;
    }

    public bool DuplicateInPlaceForDrag(IReadOnlyList<int> indices)
    {
        if (indices.Count == 0)
            return false;

        int addStudio = 0, addGame = 0;
        foreach (int idx in indices)
        {
            if (idx < 0 || idx >= Lights.Count) continue;
            if (Lights[idx].IsGameLight) addGame++; else addStudio++;
        }
        if (StudioLightCount + addStudio > MaxStudioLights || GameLightCount + addGame > MaxGameLights)
            return false;

        foreach (int idx in indices)
        {
            if (idx < 0 || idx >= Lights.Count) continue;
            var src = Lights[idx];
            // Leave an exact stationary clone at the starting transform while the selected light(s)
            // keep their original indices & ImGuizmo ID so Alt+Drag never drops the drag!
            string origName = src.Name;
            var stationaryCopy = src.Clone(origName, Vector3.Zero);
            stationaryCopy.Solo = src.Solo;
            Lights.Add(stationaryCopy);

            if (!src.Name.EndsWith(" Copy", StringComparison.Ordinal))
                src.Name = $"{origName} Copy";
        }
        return true;
    }

    public void DeleteLight(int idx)
    {
        if (idx < 0 || idx >= Lights.Count)
            return;

        Lights.RemoveAt(idx);
        SelectedLightIndices.Clear();
        ClampSelection();
    }

    public bool DeleteSelectedLights()
    {
        var sel = GetEffectiveSelectedIndices();
        if (sel.Count == 0)
            return false;

        sel.Sort();
        for (int k = sel.Count - 1; k >= 0; k--)
        {
            int idx = sel[k];
            if (idx >= 0 && idx < Lights.Count)
                Lights.RemoveAt(idx);
        }
        SelectedLightIndices.Clear();
        ClampSelection();
        return true;
    }

    public void ClearAllLights()
    {
        Lights.Clear();
        SelectedLightIndex = -1;
        SelectedLightIndices.Clear();
    }

    public void ApplyBuiltInPreset(Vector3 subjectChestWorld, Vector3 subjectForward, int presetIndex)
    {
        var (right, up, fwd) = BuildCharacterBasis(subjectForward);
        SubjectAnchorWorld = subjectChestWorld;
        HasInitializedRig = true;
        MasterExposureEV = 0.0f;
        Lights.Clear();

        switch (presetIndex)
        {
            case 1: // Dramatic Rembrandt (Firm sculptural shadows!)
                SceneDimming = 0.65f;
                BackdropDimming = 0.45f;
                Lights.Add(new StudioLight
                {
                    Name = "Key Softbox", Type = 0, Kelvin = 4600f, Intensity = 2.8f, Size = 0.75f, CastShadow = true,
                    ShadowStrength = 1.00f, ShadowSoftness = 0.50f, WrapSoftness = 0.30f,
                    WorldPos = subjectChestWorld + fwd * 1.4f - right * 1.6f + up * 1.15f, WorldTarget = subjectChestWorld,
                });
                Lights.Add(new StudioLight
                {
                    Name = "Cool Fill", Type = 0, Kelvin = 7800f, Intensity = 0.45f, Size = 2.2f, CastShadow = false,
                    ShadowStrength = 0.35f, ShadowSoftness = 1.60f, WrapSoftness = 0.85f,
                    WorldPos = subjectChestWorld + fwd * 1.8f + right * 2.0f + up * 0.25f, WorldTarget = subjectChestWorld,
                });
                Lights.Add(new StudioLight
                {
                    Name = "Warm Rim Spot", Type = 1, Kelvin = 4200f, Intensity = 3.0f, Size = 0.35f, SpotAngle = 36f, CastShadow = true,
                    ShadowStrength = 0.95f, ShadowSoftness = 0.20f, WrapSoftness = 0.15f,
                    WorldPos = subjectChestWorld - fwd * 1.2f + right * 1.3f + up * 1.1f, WorldTarget = subjectChestWorld + up * 0.15f,
                });
                break;

            case 2: // Beauty Butterfly + Dual Rim (Silky soft key + crisp rims!)
                SceneDimming = 0.35f;
                BackdropDimming = 0.20f;
                Lights.Add(new StudioLight
                {
                    Name = "Beauty Key", Type = 0, Kelvin = 5400f, Intensity = 2.1f, Size = 1.6f, CastShadow = true,
                    ShadowStrength = 0.78f, ShadowSoftness = 1.40f, WrapSoftness = 0.80f,
                    WorldPos = subjectChestWorld + fwd * 1.9f + up * 1.1f, WorldTarget = subjectChestWorld,
                });
                Lights.Add(new StudioLight
                {
                    Name = "Clamshell Fill", Type = 0, Kelvin = 5800f, Intensity = 0.90f, Size = 1.8f, CastShadow = false,
                    ShadowStrength = 0.30f, ShadowSoftness = 1.65f, WrapSoftness = 0.90f,
                    WorldPos = subjectChestWorld + fwd * 1.6f - up * 0.65f, WorldTarget = subjectChestWorld,
                });
                Lights.Add(new StudioLight
                {
                    Name = "Rim Left", Type = 1, Kelvin = 6200f, Intensity = 1.8f, Size = 0.5f, SpotAngle = 40f, CastShadow = false,
                    ShadowStrength = 0.85f, ShadowSoftness = 0.30f, WrapSoftness = 0.20f,
                    WorldPos = subjectChestWorld - fwd * 1.1f - right * 1.2f + up * 0.9f, WorldTarget = subjectChestWorld + up * 0.1f,
                });
                Lights.Add(new StudioLight
                {
                    Name = "Rim Right", Type = 1, Kelvin = 4800f, Intensity = 1.8f, Size = 0.5f, SpotAngle = 40f, CastShadow = false,
                    ShadowStrength = 0.85f, ShadowSoftness = 0.30f, WrapSoftness = 0.20f,
                    WorldPos = subjectChestWorld - fwd * 1.1f + right * 1.2f + up * 0.9f, WorldTarget = subjectChestWorld + up * 0.1f,
                });
                break;

            case 3: // Gobo Editorial (Razor-crisp hard spot shadows!)
                SceneDimming = 0.72f;
                BackdropDimming = 0.35f;
                Lights.Add(new StudioLight
                {
                    Name = "Window Gobo Spot", Type = 1, Kelvin = 4300f, Intensity = 3.2f, Size = 0.25f, SpotAngle = 28f, SpotSoftness = 0.35f, Gobo = 1, CastShadow = true,
                    ShadowStrength = 1.00f, ShadowSoftness = 0.15f, WrapSoftness = 0.12f,
                    WorldPos = subjectChestWorld + fwd * 1.8f - right * 1.4f + up * 1.0f, WorldTarget = subjectChestWorld,
                });
                Lights.Add(new StudioLight
                {
                    Name = "Ambient Fill", Type = 0, Kelvin = 8200f, Intensity = 0.45f, Size = 2.0f, CastShadow = false,
                    ShadowStrength = 0.30f, ShadowSoftness = 1.60f, WrapSoftness = 0.85f,
                    WorldPos = subjectChestWorld + fwd * 1.9f + right * 2.1f + up * 0.3f, WorldTarget = subjectChestWorld,
                });
                Lights.Add(new StudioLight
                {
                    Name = "Hair Rim Spot", Type = 1, Kelvin = 3600f, Intensity = 2.8f, Size = 0.30f, SpotAngle = 38f, CastShadow = true,
                    ShadowStrength = 0.95f, ShadowSoftness = 0.18f, WrapSoftness = 0.15f,
                    WorldPos = subjectChestWorld - fwd * 1.1f + right * 1.1f + up * 1.2f, WorldTarget = subjectChestWorld + up * 0.15f,
                });
                break;

            case 4: // Dual Neon Tubes (Helesthetic Signature Amber + Cyan LED Bars!)
                SceneDimming = 0.68f;
                BackdropDimming = 0.55f;
                Lights.Add(new StudioLight
                {
                    Name = "Amber Tube Left", Type = 4, Kelvin = 3400f, Tint = new Vector3(1.00f, 0.72f, 0.30f),
                    Intensity = 2.3f, Size = 0.055f, VisibleGlow = 1.20f, CastShadow = true,
                    ShadowStrength = 0.85f, ShadowSoftness = 1.30f, WrapSoftness = 0.72f,
                    WorldPos    = subjectChestWorld - right * 1.15f + fwd * 0.45f - up * 0.70f,
                    WorldTarget = subjectChestWorld - right * 1.15f + fwd * 0.45f + up * 0.95f,
                });
                Lights.Add(new StudioLight
                {
                    Name = "Cyan Tube Right", Type = 4, Kelvin = 8600f, Tint = new Vector3(0.28f, 0.95f, 0.92f),
                    Intensity = 2.3f, Size = 0.055f, VisibleGlow = 1.20f, CastShadow = true,
                    ShadowStrength = 0.85f, ShadowSoftness = 1.30f, WrapSoftness = 0.72f,
                    WorldPos    = subjectChestWorld + right * 1.15f + fwd * 0.45f - up * 0.70f,
                    WorldTarget = subjectChestWorld + right * 1.15f + fwd * 0.45f + up * 0.95f,
                });
                Lights.Add(new StudioLight
                {
                    Name = "Soft Face Fill", Type = 0, Kelvin = 5400f, Intensity = 0.95f, Size = 1.6f, CastShadow = false,
                    ShadowStrength = 0.40f, ShadowSoftness = 1.45f, WrapSoftness = 0.80f,
                    WorldPos = subjectChestWorld + fwd * 1.95f + up * 0.70f, WorldTarget = subjectChestWorld,
                });
                break;

            case 5: // Beauty Ring + 3D Spline Arch Halo
                SceneDimming = 0.58f;
                BackdropDimming = 0.45f;
                Lights.Add(new StudioLight
                {
                    Name = "Beauty Ring Light", Type = 5, Kelvin = 5500f, Intensity = 2.1f, Size = 0.68f,
                    TubeThickness = 0.045f, VisibleGlow = 0.0f, CastShadow = true,
                    ShadowStrength = 0.70f, ShadowSoftness = 1.45f, WrapSoftness = 0.85f,
                    WorldPos    = subjectChestWorld + fwd * 1.45f + up * 0.25f,
                    WorldTarget = subjectChestWorld + up * 0.20f,
                });
                Lights.Add(new StudioLight
                {
                    Name = "Spline Halo Arch", Type = 6, Gobo = 0, Kelvin = 4600f, Tint = new Vector3(1.00f, 0.68f, 0.95f),
                    Intensity = 2.4f, Size = 0.045f, VisibleGlow = 1.35f, CastShadow = false,
                    ShadowStrength = 0.75f, ShadowSoftness = 1.35f, WrapSoftness = 0.70f,
                    WorldPos    = subjectChestWorld - fwd * 0.55f - right * 1.10f - up * 0.25f,
                    WorldTarget = subjectChestWorld - fwd * 0.55f + right * 1.10f - up * 0.25f,
                    WorldMid    = subjectChestWorld - fwd * 0.55f + up * 1.35f,
                });
                break;

            default: // 0 = Classic 3-Point Studio (Balanced softbox key + crisp rim)
                SceneDimming = 0.45f;
                BackdropDimming = 0.25f;
                Lights.Add(new StudioLight
                {
                    Name = "Key Softbox", Type = 0, Kelvin = 5000f, Intensity = 2.2f, Size = 1.1f, CastShadow = true,
                    ShadowStrength = 0.92f, ShadowSoftness = 0.95f, WrapSoftness = 0.60f,
                    WorldPos = subjectChestWorld + fwd * 1.7f - right * 1.5f + up * 1.05f, WorldTarget = subjectChestWorld,
                });
                Lights.Add(new StudioLight
                {
                    Name = "Fill Softbox", Type = 0, Kelvin = 7200f, Intensity = 0.85f, Size = 1.8f, CastShadow = false,
                    ShadowStrength = 0.35f, ShadowSoftness = 1.50f, WrapSoftness = 0.80f,
                    WorldPos = subjectChestWorld + fwd * 1.8f + right * 1.9f + up * 0.35f, WorldTarget = subjectChestWorld,
                });
                Lights.Add(new StudioLight
                {
                    Name = "Rim / Hair Spot", Type = 1, Kelvin = 4400f, Intensity = 2.6f, Size = 0.40f, SpotAngle = 42f, SpotSoftness = 0.50f, CastShadow = true,
                    ShadowStrength = 0.95f, ShadowSoftness = 0.25f, WrapSoftness = 0.20f,
                    WorldPos = subjectChestWorld - fwd * 1.1f + right * 1.25f + up * 1.15f, WorldTarget = subjectChestWorld + up * 0.15f,
                });
                break;
        }

        SelectSingleLight(0);
        GizmoWholeObject = true;
        GizmoHandleMode = 0;
    }

    public StudioPresetDto ExportPresetDto(Vector3 subjectChestWorld, Vector3 subjectForward, SsgiSettings? ssgi = null)
    {
        var (right, up, fwd) = BuildCharacterBasis(subjectForward);

        static float[] ToLocal(Vector3 w, Vector3 origin, Vector3 r, Vector3 u, Vector3 f)
        {
            var d = w - origin;
            return [Vector3.Dot(d, r), Vector3.Dot(d, u), Vector3.Dot(d, f)];
        }

        return new StudioPresetDto
        {
            FormatVersion = 2,
            MasterExposureEV = MasterExposureEV,
            SceneDimming = SceneDimming,
            BackdropDimming = BackdropDimming,
            BackdropStart = BackdropStart,
            BackdropRange = BackdropRange,
            SpecularStrength = SpecularStrength,
            SurfaceRoughness = SurfaceRoughness,
            WrapDiffuse = WrapDiffuse,
            BacklightOcclusion = BacklightOcclusion,
            SkinSSSStrength = SkinSSSStrength,
            SkinSSSColor = [SkinSSSColor.X, SkinSSSColor.Y, SkinSSSColor.Z],
            HighlightRolloff = HighlightRolloff,
            NormalSmoothRadius = NormalSmoothRadius,
            NormalEdgePreserve = NormalEdgePreserve,
            EnableProgressiveShadows = EnableProgressiveShadows,
            MaxAccumFrames = MaxAccumFrames,
            PenumbraScale = PenumbraScale,
            ShadowSteps = ShadowSteps,
            ShadowMaxDistance = ShadowMaxDistance,
            ShadowThickness = ShadowThickness,
            ShadowBias = ShadowBias,
            ShadowStrength = ShadowStrength,
            ShadowBlurRadius = ShadowBlurRadius,
            SkyCutoff = SkyCutoff,
            Ssgi = ssgi?.Clone(),
            Lights = Lights.Select(l => new PresetLightDto
            {
                Name = l.Name,
                Enabled = l.Enabled,
                Type = l.Type,
                Kelvin = l.Kelvin,
                Tint = [l.Tint.X, l.Tint.Y, l.Tint.Z],
                Intensity = l.Intensity,
                LocalPos = ToLocal(l.WorldPos, subjectChestWorld, right, up, fwd),
                LocalTarget = ToLocal(l.WorldTarget, subjectChestWorld, right, up, fwd),
                LocalMid = l.Type == 6 ? ToLocal(l.WorldMid, subjectChestWorld, right, up, fwd) : null,
                Size = l.Size,
                Range = l.Range,
                SpotAngle = l.SpotAngle,
                SpotSoftness = l.SpotSoftness,
                Gobo = l.Gobo,
                CastShadow = l.CastShadow,
                ShadowStrength = l.ShadowStrength,
                ShadowSoftness = l.ShadowSoftness,
                WrapSoftness = l.WrapSoftness,
                VisibleGlow = l.VisibleGlow,
                TubeThickness = l.TubeThickness,
                PlaneHeight = l.PlaneHeight,
                IesProfileId = l.Type == 8 ? l.IesProfileId : null,
                GameSpecular = l.IsGameLight ? l.GameSpecular : null,
            }).ToList(),
        };
    }

    public bool SavePresetToFile(string filePath, Vector3 subjectChestWorld, Vector3 subjectForward, SsgiSettings? ssgi = null)
    {
        try
        {
            var dto = ExportPresetDto(subjectChestWorld, subjectForward, ssgi);
            string? dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(filePath, JsonConvert.SerializeObject(dto, Formatting.Indented));
            return true;
        }
        catch
        {
            return false;
        }
    }

    public bool LoadPresetFromFile(string filePath, Vector3 subjectChestWorld, Vector3 subjectForward, SsgiState? ssgiTarget = null)
    {
        try
        {
            if (!File.Exists(filePath))
                return false;

            var dto = JsonConvert.DeserializeObject<StudioPresetDto>(File.ReadAllText(filePath));
            if (dto == null)
                return false;

            return ImportPresetDto(dto, subjectChestWorld, subjectForward, ssgiTarget);
        }
        catch
        {
            return false;
        }
    }

    public bool ImportPresetDto(StudioPresetDto dto, Vector3 subjectChestWorld, Vector3 subjectForward, SsgiState? ssgiTarget = null)
    {
        if (dto == null || dto.Lights == null)
            return false;

        static float ClampF(float v, float min, float max, float fb) =>
            float.IsFinite(v) ? Math.Clamp(v, min, max) : fb;

        var (right, up, fwd) = BuildCharacterBasis(subjectForward);

        static Vector3 FromLocal(float[]? v, Vector3 origin, Vector3 r, Vector3 u, Vector3 f)
        {
            if (v == null || v.Length < 3) return origin;
            float x = ClampF(v[0], -100f, 100f, 0f);
            float y = ClampF(v[1], -100f, 100f, 0f);
            float z = ClampF(v[2], -100f, 100f, 0f);
            return origin + r * x + u * y + f * z;
        }

        // Build and validate the entire light list BEFORE mutating current state so malformed data never wipes the user's rig
        var parsedLights = new List<StudioLight>(Math.Min(dto.Lights.Count, MaxLights));
        int parsedStudio = 0;
        int parsedGame = 0;
        foreach (var item in dto.Lights)
        {
            if (item == null) continue;
            int type = Math.Clamp(item.Type, 0, 12);
            bool isGame = type >= 9 && type <= 12;
            if (isGame)
            {
                if (parsedGame >= MaxGameLights) continue;
                parsedGame++;
            }
            else
            {
                if (parsedStudio >= MaxStudioLights) continue;
                parsedStudio++;
            }

            var t = item.Tint is { Length: >= 3 }
                ? new Vector3(
                    ClampF(item.Tint[0], 0f, 1f, 1f),
                    ClampF(item.Tint[1], 0f, 1f, 1f),
                    ClampF(item.Tint[2], 0f, 1f, 1f))
                : Vector3.One;
            var wPos = FromLocal(item.LocalPos, subjectChestWorld, right, up, fwd);
            var wTgt = FromLocal(item.LocalTarget, subjectChestWorld, right, up, fwd);
            var wMid = item.LocalMid is { Length: >= 3 }
                ? FromLocal(item.LocalMid, subjectChestWorld, right, up, fwd)
                : 0.5f * (wPos + wTgt) + up * 0.65f;

            parsedLights.Add(new StudioLight
            {
                Name = string.IsNullOrWhiteSpace(item.Name) ? "Studio Light" : item.Name,
                Enabled = item.Enabled,
                Type = type,
                Kelvin = ClampF(item.Kelvin, 1800f, 10000f, 5200f),
                Tint = t,
                Intensity = ClampF(item.Intensity, 0f, isGame ? 20f : 10f, 2.0f),
                WorldPos = wPos,
                WorldTarget = wTgt,
                WorldMid = wMid,
                Size = ClampF(item.Size, 0.015f, isGame ? 12.0f : 6.0f, 1.0f),
                Range = ClampF(item.Range, 0.25f, isGame ? 100.0f : 30.0f, 12.0f),
                SpotAngle = (type == 7 || type == 11)
                    ? ClampF(item.SpotAngle, -180f, 180f, 0f)
                    : ClampF(item.SpotAngle, 5f, isGame ? 175f : 85f, 35f),
                SpotSoftness = ClampF(item.SpotSoftness, 0.0f, 1.0f, 0.45f),
                Gobo = Math.Clamp(item.Gobo, 0, 3),
                CastShadow = item.CastShadow,
                ShadowStrength = ClampF(item.ShadowStrength, 0f, 1f, 0.95f),
                ShadowSoftness = ClampF(item.ShadowSoftness, 0f, isGame ? 4.0f : 2.0f, 1.0f),
                WrapSoftness = ClampF(item.WrapSoftness, 0f, 1f, 0.5f),
                VisibleGlow = ClampF(item.VisibleGlow ?? 0f, 0f, 5f, 0f),
                TubeThickness = ClampF(item.TubeThickness ?? 0.045f, 0.015f, 0.35f, 0.045f),
                PlaneHeight = ClampF(item.PlaneHeight ?? 0.85f, 0.12f, isGame ? 12.0f : 6.0f, 0.85f),
                IesProfileId = string.IsNullOrWhiteSpace(item.IesProfileId) ? "builtin:scallop" : item.IesProfileId,
                GameSpecular = item.GameSpecular ?? true,
            });
        }

        // All inputs validated cleanly — now commit atomically
        MasterExposureEV = ClampF(dto.MasterExposureEV, -3.0f, 3.0f, 0.0f);
        SceneDimming     = ClampF(dto.SceneDimming, 0.0f, 1.0f, 0.45f);
        BackdropDimming  = ClampF(dto.BackdropDimming, 0.0f, 1.0f, 0.25f);
        BackdropStart    = ClampF(dto.BackdropStart, 0.0f, 20.0f, 1.5f);
        BackdropRange    = ClampF(dto.BackdropRange, 0.1f, 30.0f, 4.0f);

        if (dto.SpecularStrength.HasValue) SpecularStrength = ClampF(dto.SpecularStrength.Value, 0f, 2f, 0.45f);
        if (dto.SurfaceRoughness.HasValue) SurfaceRoughness = ClampF(dto.SurfaceRoughness.Value, 0.1f, 0.95f, 0.48f);
        if (dto.WrapDiffuse.HasValue) WrapDiffuse = ClampF(dto.WrapDiffuse.Value, 0f, 0.65f, 0.22f);
        if (dto.BacklightOcclusion.HasValue) BacklightOcclusion = ClampF(dto.BacklightOcclusion.Value, 0f, 1f, 0.80f);
        if (dto.SkinSSSStrength.HasValue) SkinSSSStrength = ClampF(dto.SkinSSSStrength.Value, 0f, 1f, 0.28f);
        if (dto.SkinSSSColor is { Length: >= 3 })
        {
            SkinSSSColor = new Vector3(
                ClampF(dto.SkinSSSColor[0], 0f, 1f, 0.95f),
                ClampF(dto.SkinSSSColor[1], 0f, 1f, 0.32f),
                ClampF(dto.SkinSSSColor[2], 0f, 1f, 0.16f));
        }
        if (dto.HighlightRolloff.HasValue) HighlightRolloff = ClampF(dto.HighlightRolloff.Value, 0f, 1f, 0.65f);
        if (dto.NormalSmoothRadius.HasValue) NormalSmoothRadius = ClampF(dto.NormalSmoothRadius.Value, 0f, 3f, 1.40f);
        if (dto.NormalEdgePreserve.HasValue) NormalEdgePreserve = ClampF(dto.NormalEdgePreserve.Value, 0.5f, 8f, 2.00f);

        if (dto.EnableProgressiveShadows.HasValue) EnableProgressiveShadows = dto.EnableProgressiveShadows.Value;
        if (dto.MaxAccumFrames.HasValue) MaxAccumFrames = Math.Clamp(dto.MaxAccumFrames.Value, 4, 64);
        if (dto.PenumbraScale.HasValue) PenumbraScale = ClampF(dto.PenumbraScale.Value, 0f, 2f, 1.00f);
        if (dto.ShadowSteps.HasValue) ShadowSteps = Math.Clamp(dto.ShadowSteps.Value, 8, 48);
        if (dto.ShadowMaxDistance.HasValue) ShadowMaxDistance = ClampF(dto.ShadowMaxDistance.Value, 0.2f, 6f, 1.60f);
        if (dto.ShadowThickness.HasValue) ShadowThickness = ClampF(dto.ShadowThickness.Value, 0.02f, 0.8f, 0.16f);
        if (dto.ShadowBias.HasValue) ShadowBias = ClampF(dto.ShadowBias.Value, 0.002f, 0.15f, 0.022f);
        if (dto.ShadowStrength.HasValue) ShadowStrength = ClampF(dto.ShadowStrength.Value, 0f, 1f, 0.92f);
        if (dto.ShadowBlurRadius.HasValue) ShadowBlurRadius = ClampF(dto.ShadowBlurRadius.Value, 0f, 4f, 1.50f);
        if (dto.SkyCutoff.HasValue) SkyCutoff = ClampF(dto.SkyCutoff.Value, 0.5f, 1f, 0.985f);

        if (ssgiTarget != null && dto.Ssgi != null)
        {
            var clonedSsgi = dto.Ssgi.Clone();
            clonedSsgi.Sanitize();
            ssgiTarget.Settings = clonedSsgi;
        }

        SubjectAnchorWorld = subjectChestWorld;
        HasInitializedRig = true;

        Lights.Clear();
        Lights.AddRange(parsedLights);

        SelectedLightIndices.Clear();
        ClampSelection();
        GizmoWholeObject = true;
        GizmoHandleMode = 0;
        return true;
    }
}
