using System.Numerics;
using Newtonsoft.Json;

namespace HelestheticStudio;

public sealed class StudioLight
{
    public string Name { get; set; } = "Studio Light";
    public bool Enabled { get; set; } = true;
    public bool Solo { get; set; } = false;
    public int Type { get; set; } = 0; // 0=Softbox, 1=Spotlight, 2=Point, 3=Directional
    public float Kelvin { get; set; } = 5000f;
    public Vector3 Tint { get; set; } = Vector3.One;
    public float Intensity { get; set; } = 2.0f;
    public Vector3 WorldPos { get; set; } = Vector3.Zero;
    public Vector3 WorldTarget { get; set; } = Vector3.Zero;
    public float Size { get; set; } = 1.0f;
    public float Range { get; set; } = 12.0f;
    public float SpotAngle { get; set; } = 35.0f;
    public float SpotSoftness { get; set; } = 0.45f;
    public int Gobo { get; set; } = 0;
    public bool CastShadow { get; set; } = true;
    public float ShadowStrength { get; set; } = 0.95f;  // 0.0..1.0 per-light shadow opacity
    public float ShadowSoftness { get; set; } = 1.00f;  // 0.0 (hard/crisp)..2.0 (silky soft penumbra)
    public float WrapSoftness { get; set; } = 0.50f;    // 0.0 (hard terminator)..1.0 (soft skin wrap)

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
        WorldTarget = WorldTarget,
        Size = Size,
        Range = Range,
        SpotAngle = SpotAngle,
        SpotSoftness = SpotSoftness,
        Gobo = Gobo,
        CastShadow = CastShadow,
        ShadowStrength = ShadowStrength,
        ShadowSoftness = ShadowSoftness,
        WrapSoftness = WrapSoftness,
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
    public float Size { get; set; } = 1.0f;
    public float Range { get; set; } = 12.0f;
    public float SpotAngle { get; set; } = 35.0f;
    public float SpotSoftness { get; set; } = 0.45f;
    public int Gobo { get; set; }
    public bool CastShadow { get; set; } = true;
    public float ShadowStrength { get; set; } = 0.95f;
    public float ShadowSoftness { get; set; } = 1.00f;
    public float WrapSoftness { get; set; } = 0.50f;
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
    public const int MaxLights = BridgeIpc.MaxLights;

    public bool BridgeActive { get; set; } = false;
    public bool PhotoModeHideGizmos { get; set; } = false;
    public bool ShowViewportGizmo { get; set; } = true;
    public bool ShowShaderWireframe { get; set; } = true;

    public int SelectedLightIndex { get; set; } = 0;
    public bool EditTargetMode { get; set; } = false;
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
        if (Lights.Count == 0)
            SelectedLightIndex = -1;
        else
            SelectedLightIndex = Math.Clamp(SelectedLightIndex, 0, Lights.Count - 1);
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
        if (Lights.Count >= MaxLights)
            return false;

        var (right, up, fwd) = BuildCharacterBasis(subjectForward);
        int idx = Lights.Count;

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
            0 => $"Softbox {idx + 1}",
            1 => $"Spotlight {idx + 1}",
            2 => $"Point Light {idx + 1}",
            _ => $"Sun / Window {idx + 1}",
        };

        var newLight = new StudioLight
        {
            Name = baseName,
            Enabled = true,
            Type = lightType,
            Kelvin = lightType == 1 ? 4500f : 5200f,
            Tint = Vector3.One,
            Intensity = lightType == 1 ? 2.4f : 1.8f,
            WorldPos = pos,
            WorldTarget = subjectChestWorld,
            Size = lightType == 0 ? 1.1f : 0.45f,
            Range = 12f,
            SpotAngle = 35f,
            SpotSoftness = 0.45f,
            Gobo = 0,
            CastShadow = Lights.Count(l => l.CastShadow) < 3, // Smart default: keep FPS silky when spawning many accent lights
            ShadowStrength = 0.95f,
            ShadowSoftness = lightType == 0 ? 1.15f : (lightType == 1 ? 0.35f : 0.25f),
            WrapSoftness = lightType == 0 ? 0.65f : 0.25f,
        };

        Lights.Add(newLight);
        SelectedLightIndex = Lights.Count - 1;
        EditTargetMode = false;
        SubjectAnchorWorld = subjectChestWorld;
        HasInitializedRig = true;
        return true;
    }

    public bool DuplicateLight(int idx)
    {
        if (idx < 0 || idx >= Lights.Count || Lights.Count >= MaxLights)
            return false;

        var src = Lights[idx];
        var copy = src.Clone($"{src.Name} Copy", new Vector3(0.45f, 0.25f, 0.0f));
        Lights.Add(copy);
        SelectedLightIndex = Lights.Count - 1;
        return true;
    }

    public void DeleteLight(int idx)
    {
        if (idx < 0 || idx >= Lights.Count)
            return;

        Lights.RemoveAt(idx);
        ClampSelection();
    }

    public void ClearAllLights()
    {
        Lights.Clear();
        SelectedLightIndex = -1;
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

        SelectedLightIndex = 0;
        EditTargetMode = false;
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
                Size = l.Size,
                Range = l.Range,
                SpotAngle = l.SpotAngle,
                SpotSoftness = l.SpotSoftness,
                Gobo = l.Gobo,
                CastShadow = l.CastShadow,
                ShadowStrength = l.ShadowStrength,
                ShadowSoftness = l.ShadowSoftness,
                WrapSoftness = l.WrapSoftness,
            }).ToList(),
        };
    }

    public void SavePresetToFile(string filePath, Vector3 subjectChestWorld, Vector3 subjectForward, SsgiSettings? ssgi = null)
    {
        var dto = ExportPresetDto(subjectChestWorld, subjectForward, ssgi);
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        File.WriteAllText(filePath, JsonConvert.SerializeObject(dto, Formatting.Indented));
    }

    public bool LoadPresetFromFile(string filePath, Vector3 subjectChestWorld, Vector3 subjectForward, SsgiState? ssgiTarget = null)
    {
        if (!File.Exists(filePath))
            return false;

        var dto = JsonConvert.DeserializeObject<StudioPresetDto>(File.ReadAllText(filePath));
        if (dto == null)
            return false;

        ImportPresetDto(dto, subjectChestWorld, subjectForward, ssgiTarget);
        return true;
    }

    public void ImportPresetDto(StudioPresetDto dto, Vector3 subjectChestWorld, Vector3 subjectForward, SsgiState? ssgiTarget = null)
    {
        var (right, up, fwd) = BuildCharacterBasis(subjectForward);

        static Vector3 FromLocal(float[]? v, Vector3 origin, Vector3 r, Vector3 u, Vector3 f)
        {
            if (v == null || v.Length < 3) return origin;
            return origin + r * v[0] + u * v[1] + f * v[2];
        }

        MasterExposureEV = dto.MasterExposureEV;
        SceneDimming = dto.SceneDimming;
        BackdropDimming = dto.BackdropDimming;
        BackdropStart = dto.BackdropStart;
        BackdropRange = dto.BackdropRange;

        if (dto.SpecularStrength.HasValue) SpecularStrength = Math.Clamp(dto.SpecularStrength.Value, 0f, 2f);
        if (dto.SurfaceRoughness.HasValue) SurfaceRoughness = Math.Clamp(dto.SurfaceRoughness.Value, 0.1f, 0.95f);
        if (dto.WrapDiffuse.HasValue) WrapDiffuse = Math.Clamp(dto.WrapDiffuse.Value, 0f, 0.65f);
        if (dto.BacklightOcclusion.HasValue) BacklightOcclusion = Math.Clamp(dto.BacklightOcclusion.Value, 0f, 1f);
        if (dto.SkinSSSStrength.HasValue) SkinSSSStrength = Math.Clamp(dto.SkinSSSStrength.Value, 0f, 1f);
        if (dto.SkinSSSColor is { Length: >= 3 }) SkinSSSColor = new Vector3(dto.SkinSSSColor[0], dto.SkinSSSColor[1], dto.SkinSSSColor[2]);
        if (dto.HighlightRolloff.HasValue) HighlightRolloff = Math.Clamp(dto.HighlightRolloff.Value, 0f, 1f);
        if (dto.NormalSmoothRadius.HasValue) NormalSmoothRadius = Math.Clamp(dto.NormalSmoothRadius.Value, 0f, 3f);
        if (dto.NormalEdgePreserve.HasValue) NormalEdgePreserve = Math.Clamp(dto.NormalEdgePreserve.Value, 0.5f, 8f);

        if (dto.EnableProgressiveShadows.HasValue) EnableProgressiveShadows = dto.EnableProgressiveShadows.Value;
        if (dto.MaxAccumFrames.HasValue) MaxAccumFrames = Math.Clamp(dto.MaxAccumFrames.Value, 4, 64);
        if (dto.PenumbraScale.HasValue) PenumbraScale = Math.Clamp(dto.PenumbraScale.Value, 0f, 2f);
        if (dto.ShadowSteps.HasValue) ShadowSteps = Math.Clamp(dto.ShadowSteps.Value, 8, 48);
        if (dto.ShadowMaxDistance.HasValue) ShadowMaxDistance = Math.Clamp(dto.ShadowMaxDistance.Value, 0.2f, 6f);
        if (dto.ShadowThickness.HasValue) ShadowThickness = Math.Clamp(dto.ShadowThickness.Value, 0.02f, 0.8f);
        if (dto.ShadowBias.HasValue) ShadowBias = Math.Clamp(dto.ShadowBias.Value, 0.002f, 0.15f);
        if (dto.ShadowStrength.HasValue) ShadowStrength = Math.Clamp(dto.ShadowStrength.Value, 0f, 1f);
        if (dto.ShadowBlurRadius.HasValue) ShadowBlurRadius = Math.Clamp(dto.ShadowBlurRadius.Value, 0f, 4f);
        if (dto.SkyCutoff.HasValue) SkyCutoff = Math.Clamp(dto.SkyCutoff.Value, 0.5f, 1f);

        if (ssgiTarget != null && dto.Ssgi != null)
            ssgiTarget.Settings = dto.Ssgi.Clone();

        SubjectAnchorWorld = subjectChestWorld;
        HasInitializedRig = true;

        Lights.Clear();
        foreach (var item in dto.Lights.Take(MaxLights))
        {
            var t = item.Tint is { Length: >= 3 } ? new Vector3(item.Tint[0], item.Tint[1], item.Tint[2]) : Vector3.One;
            Lights.Add(new StudioLight
            {
                Name = item.Name,
                Enabled = item.Enabled,
                Type = item.Type,
                Kelvin = item.Kelvin,
                Tint = t,
                Intensity = item.Intensity,
                WorldPos = FromLocal(item.LocalPos, subjectChestWorld, right, up, fwd),
                WorldTarget = FromLocal(item.LocalTarget, subjectChestWorld, right, up, fwd),
                Size = item.Size,
                Range = item.Range,
                SpotAngle = item.SpotAngle,
                SpotSoftness = item.SpotSoftness,
                Gobo = item.Gobo,
                CastShadow = item.CastShadow,
                ShadowStrength = Math.Clamp(item.ShadowStrength, 0f, 1f),
                ShadowSoftness = Math.Clamp(item.ShadowSoftness, 0f, 2f),
                WrapSoftness = Math.Clamp(item.WrapSoftness, 0f, 1f),
            });
        }

        ClampSelection();
        EditTargetMode = false;
    }
}
