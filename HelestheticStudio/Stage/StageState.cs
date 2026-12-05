using System.Numerics;

namespace HelestheticStudio;

public sealed class StageProp
{
    public string Name { get; set; } = "Studio Cyclorama";
    public bool Enabled { get; set; } = true;
    public int ShapeType { get; set; } = 0; // 0=Cyclorama Cove, 1=Flat Backdrop, 2=3D Extruded Text
    public int StyleMode { get; set; } = 0; // Cyclorama: 0..3 | 3D Text: 0=Editorial Matte, 1=Brushed Metallic, 2=Glowing 3D Neon, 3=Two-Tone Bevel

    public Vector3 WorldPos { get; set; } = Vector3.Zero;
    public Vector3 EulerDeg { get; set; } = Vector3.Zero; // Pitch (X), Yaw (Y), Roll (Z)

    public float Width { get; set; } = 8.0f;
    public float CoveRadius { get; set; } = 1.65f;
    public float WallDist { get; set; } = 2.65f;
    public float FloorOffsetY { get; set; } = 0.02f;

    public bool UseAutoCutoff { get; set; } = true;
    public bool IncludeAllGposeActors { get; set; } = true; // Auto-protects Ktisis/Brio multi-actors (#201..#244)
    public float AutoCutoffOffset { get; set; } = 0.65f; // Meters behind character root/feet
    public float ManualCutoffDist { get; set; } = 4.2f;
    public float EdgeFeather { get; set; } = 0.06f;

    public Vector3 BaseColor { get; set; } = new(0.92f, 0.92f, 0.93f);
    public Vector3 AccentColor { get; set; } = new(0.76f, 0.78f, 0.82f);
    public float Roughness { get; set; } = 0.86f;
    public float AmbientLift { get; set; } = 0.35f;

    public bool ReceiveLighting { get; set; } = true;
    public float LightResponse { get; set; } = 0.85f;

    public bool CastGroundShadow { get; set; } = true;
    public float GroundShadow { get; set; } = 0.55f;
    public float GroundShadowRadius { get; set; } = 0.95f;

    public bool ReplaceFloor { get; set; } = true;
    public bool ShowWireframe { get; set; } = true;

    // ShapeType == 2: True 3D Extruded Typography (max 32 chars, up to 4 independent HD SDF slots)
    public string TextContent { get; set; } = "STUDIO";
    public string FontFamily { get; set; } = "Georgia";
    public bool FontBold { get; set; } = true;
    public bool FontItalic { get; set; } = false;
    public float LetterSpacing { get; set; } = 4f;
    public float TextHeight { get; set; } = 0.68f;
    public float ExtrudeDepth { get; set; } = 0.08f;
    public float BevelRadius { get; set; } = 0.015f;
    public float CurveAngleDeg { get; set; } = 0f;
    public float EmissiveGlow { get; set; } = 0.0f;
    public bool DepthOcclude { get; set; } = true;

    // Runtime-assigned by StageTextBaker (not user-edited)
    public int AssignedTextSlot { get; set; } = -1;
    public float BakedHalfWidthRatio { get; set; } = 1.2f;

    public void GetWorldBasis(out Vector3 right, out Vector3 up, out Vector3 fwd)
    {
        const float d2r = MathF.PI / 180f;
        var q = Quaternion.CreateFromYawPitchRoll(EulerDeg.Y * d2r, EulerDeg.X * d2r, EulerDeg.Z * d2r);
        right = Vector3.Normalize(Vector3.Transform(Vector3.UnitX, q));
        up = Vector3.Normalize(Vector3.Transform(Vector3.UnitY, q));
        fwd = Vector3.Normalize(Vector3.Transform(Vector3.UnitZ, q));
    }

    public StageProp Clone(string? overrideName = null) => new()
    {
        Name = overrideName ?? Name,
        Enabled = Enabled,
        ShapeType = ShapeType,
        StyleMode = StyleMode,
        WorldPos = WorldPos,
        EulerDeg = EulerDeg,
        Width = Width,
        CoveRadius = CoveRadius,
        WallDist = WallDist,
        FloorOffsetY = FloorOffsetY,
        UseAutoCutoff = UseAutoCutoff,
        IncludeAllGposeActors = IncludeAllGposeActors,
        AutoCutoffOffset = AutoCutoffOffset,
        ManualCutoffDist = ManualCutoffDist,
        EdgeFeather = EdgeFeather,
        BaseColor = BaseColor,
        AccentColor = AccentColor,
        Roughness = Roughness,
        AmbientLift = AmbientLift,
        ReceiveLighting = ReceiveLighting,
        LightResponse = LightResponse,
        CastGroundShadow = CastGroundShadow,
        GroundShadow = GroundShadow,
        GroundShadowRadius = GroundShadowRadius,
        ReplaceFloor = ReplaceFloor,
        ShowWireframe = ShowWireframe,
        TextContent = TextContent,
        FontFamily = FontFamily,
        FontBold = FontBold,
        FontItalic = FontItalic,
        LetterSpacing = LetterSpacing,
        TextHeight = TextHeight,
        ExtrudeDepth = ExtrudeDepth,
        BevelRadius = BevelRadius,
        CurveAngleDeg = CurveAngleDeg,
        EmissiveGlow = EmissiveGlow,
        DepthOcclude = DepthOcclude,
        AssignedTextSlot = -1,
        BakedHalfWidthRatio = BakedHalfWidthRatio,
    };
}

public sealed class StageState
{
    public const int MaxProps = 16;

    public bool Enabled { get; set; } = true;
    public bool GposeOnly { get; set; } = true;
    public bool ShowViewportGizmo { get; set; } = true;
    public bool ShowWireframes { get; set; } = true;
    public int DebugView { get; set; } = 0; // 0=Final, 1=Cutout Mask, 2=Stage Normals, 3=Stage Depth
    public int SelectedPropIndex { get; set; } = -1;
    public HashSet<int> SelectedPropIndices { get; } = [];

    public List<StageProp> Props { get; } = [];

    // Reserved for Fase 2 (3D Floor Mist / Atmosphere)
    public bool MistEnabled { get; set; } = false;
    public float MistDensity { get; set; } = 0.45f;
    public float MistHeight { get; set; } = 1.2f;
    public float MistStartDist { get; set; } = 0.8f;
    public Vector3 MistColor { get; set; } = new(0.85f, 0.90f, 1.0f);
    public float MistLightReact { get; set; } = 0.85f;
    public float MistNoiseStrength { get; set; } = 0.45f;
    public float MistNoiseScale { get; set; } = 1.0f;
    public float MistSeed { get; set; } = 0.0f;
    public float MistFloorOffsetY { get; set; } = 0.0f;

    public StageProp? SelectedProp =>
        SelectedPropIndex >= 0 && SelectedPropIndex < Props.Count ? Props[SelectedPropIndex] : null;

    public bool IsPropSelected(int idx)
    {
        if (idx < 0 || idx >= Props.Count) return false;
        if (SelectedPropIndices.Count > 0) return SelectedPropIndices.Contains(idx);
        return idx == SelectedPropIndex;
    }

    public void SelectSingleProp(int idx)
    {
        SelectedPropIndices.Clear();
        if (idx >= 0 && idx < Props.Count)
        {
            SelectedPropIndex = idx;
            SelectedPropIndices.Add(idx);
        }
        else
        {
            SelectedPropIndex = -1;
        }
    }

    public void ToggleMultiSelectProp(int idx)
    {
        if (idx < 0 || idx >= Props.Count) return;
        if (SelectedPropIndices.Count == 0 && SelectedPropIndex >= 0 && SelectedPropIndex < Props.Count)
            SelectedPropIndices.Add(SelectedPropIndex);

        if (!SelectedPropIndices.Add(idx))
        {
            if (SelectedPropIndices.Count > 1)
                SelectedPropIndices.Remove(idx);
        }
        SelectedPropIndex = SelectedPropIndices.Contains(idx) ? idx : SelectedPropIndices.First();
    }

    public void SelectPropGroup(IEnumerable<int> indices)
    {
        SelectedPropIndices.Clear();
        foreach (int idx in indices)
        {
            if (idx >= 0 && idx < Props.Count)
                SelectedPropIndices.Add(idx);
        }
        SelectedPropIndex = SelectedPropIndices.Count > 0 ? SelectedPropIndices.First() : -1;
    }

    public void SelectAllTextProps()
    {
        var textIds = new List<int>();
        for (int i = 0; i < Props.Count; i++)
            if (Props[i].ShapeType == 2) textIds.Add(i);
        if (textIds.Count > 0)
            SelectPropGroup(textIds);
    }

    public List<int> GetEffectiveSelectedIndices()
    {
        var list = new List<int>();
        if (SelectedPropIndices.Count > 0)
        {
            foreach (int i in SelectedPropIndices)
                if (i >= 0 && i < Props.Count) list.Add(i);
        }
        if (list.Count == 0 && SelectedPropIndex >= 0 && SelectedPropIndex < Props.Count)
            list.Add(SelectedPropIndex);
        list.Sort();
        return list;
    }

    public bool HasActiveProps()
    {
        if (!Enabled) return false;
        for (int i = 0; i < Props.Count; i++)
            if (Props[i].Enabled) return true;
        return MistEnabled;
    }

    public static void ApplyCycloramaPreset(StageProp prop, int presetId)
    {
        switch (presetId)
        {
            case 0: // High-Key Pure White
                prop.StyleMode = 0;
                prop.BaseColor = new Vector3(0.95f, 0.95f, 0.96f);
                prop.AccentColor = new Vector3(0.84f, 0.85f, 0.88f);
                prop.Roughness = 0.88f;
                prop.AmbientLift = 0.65f;
                prop.LightResponse = 0.65f;
                prop.ReceiveLighting = true;
                prop.CastGroundShadow = true;
                prop.GroundShadow = 0.45f;
                break;

            case 1: // Editorial Cool Grey
                prop.StyleMode = 0;
                prop.BaseColor = new Vector3(0.46f, 0.48f, 0.52f);
                prop.AccentColor = new Vector3(0.32f, 0.34f, 0.38f);
                prop.Roughness = 0.84f;
                prop.AmbientLift = 0.35f;
                prop.LightResponse = 0.95f;
                prop.ReceiveLighting = true;
                prop.CastGroundShadow = true;
                prop.GroundShadow = 0.60f;
                break;

            case 2: // Darkroom Matte Charcoal
                prop.StyleMode = 0;
                prop.BaseColor = new Vector3(0.11f, 0.115f, 0.125f);
                prop.AccentColor = new Vector3(0.06f, 0.065f, 0.075f);
                prop.Roughness = 0.78f;
                prop.AmbientLift = 0.18f;
                prop.LightResponse = 1.15f;
                prop.ReceiveLighting = true;
                prop.CastGroundShadow = true;
                prop.GroundShadow = 0.65f;
                break;

            case 3: // Warm Editorial Paper
                prop.StyleMode = 1;
                prop.BaseColor = new Vector3(0.90f, 0.84f, 0.75f);
                prop.AccentColor = new Vector3(0.76f, 0.67f, 0.56f);
                prop.Roughness = 0.92f;
                prop.AmbientLift = 0.45f;
                prop.LightResponse = 0.85f;
                prop.ReceiveLighting = true;
                prop.CastGroundShadow = true;
                prop.GroundShadow = 0.52f;
                break;

            case 4: // Pastel Rose-Sky Gradient
                prop.StyleMode = 1;
                prop.BaseColor = new Vector3(0.78f, 0.84f, 0.96f);
                prop.AccentColor = new Vector3(0.95f, 0.78f, 0.84f);
                prop.Roughness = 0.85f;
                prop.AmbientLift = 0.55f;
                prop.LightResponse = 0.75f;
                prop.ReceiveLighting = true;
                prop.CastGroundShadow = true;
                prop.GroundShadow = 0.45f;
                break;

            case 5: // Chroma Key Green
                prop.StyleMode = 3;
                prop.BaseColor = new Vector3(0.0f, 0.82f, 0.18f);
                prop.AccentColor = prop.BaseColor;
                prop.ReceiveLighting = false;
                prop.CastGroundShadow = false;
                prop.GroundShadow = 0.0f;
                break;

            case 6: // Chroma Key Blue
                prop.StyleMode = 3;
                prop.BaseColor = new Vector3(0.04f, 0.24f, 0.92f);
                prop.AccentColor = prop.BaseColor;
                prop.ReceiveLighting = false;
                prop.CastGroundShadow = false;
                prop.GroundShadow = 0.0f;
                break;
        }
    }

    public static void ApplyTextPreset(StageProp prop, int presetId)
    {
        prop.EdgeFeather = 0.010f; // Crisp solid depth intersection (prevents soft ghosting over character!)
        switch (presetId)
        {
            case 0: // Magazine Editorial White
                prop.StyleMode = 0;
                prop.BaseColor = new Vector3(0.96f, 0.96f, 0.97f);
                prop.AccentColor = new Vector3(0.75f, 0.76f, 0.80f);
                prop.Roughness = 0.72f;
                prop.AmbientLift = 0.55f;
                prop.LightResponse = 0.85f;
                prop.EmissiveGlow = 0.0f;
                prop.ExtrudeDepth = 0.05f;
                prop.BevelRadius = 0.010f;
                prop.ReceiveLighting = true;
                break;

            case 1: // Brushed Champagne Gold (Metallic)
                prop.StyleMode = 1;
                prop.BaseColor = new Vector3(0.95f, 0.78f, 0.42f);
                prop.AccentColor = new Vector3(0.72f, 0.52f, 0.22f);
                prop.Roughness = 0.22f;
                prop.AmbientLift = 0.15f;
                prop.LightResponse = 1.10f;
                prop.EmissiveGlow = 0.0f;
                prop.ExtrudeDepth = 0.10f;
                prop.BevelRadius = 0.018f;
                prop.ReceiveLighting = true;
                break;

            case 2: // Cyber Neon Sign (Vibrant Pink/Magenta)
                prop.StyleMode = 2;
                prop.BaseColor = new Vector3(1.00f, 0.24f, 0.68f);
                prop.AccentColor = new Vector3(0.14f, 0.15f, 0.20f);
                prop.Roughness = 0.30f;
                prop.AmbientLift = 0.10f;
                prop.LightResponse = 0.80f;
                prop.EmissiveGlow = 1.35f;
                prop.ExtrudeDepth = 0.09f;
                prop.BevelRadius = 0.016f;
                prop.ReceiveLighting = true;
                break;

            case 3: // Liquid Chrome Silver (Metallic)
                prop.StyleMode = 1;
                prop.BaseColor = new Vector3(0.90f, 0.93f, 0.98f);
                prop.AccentColor = new Vector3(0.58f, 0.64f, 0.74f);
                prop.Roughness = 0.12f;
                prop.AmbientLift = 0.10f;
                prop.LightResponse = 1.15f;
                prop.EmissiveGlow = 0.0f;
                prop.ExtrudeDepth = 0.11f;
                prop.BevelRadius = 0.020f;
                prop.ReceiveLighting = true;
                break;

            case 4: // Two-Tone Editorial (Ivory Front + Crimson 3D Extrusion)
                prop.StyleMode = 3;
                prop.BaseColor = new Vector3(0.97f, 0.94f, 0.88f);
                prop.AccentColor = new Vector3(0.78f, 0.16f, 0.24f);
                prop.Roughness = 0.45f;
                prop.AmbientLift = 0.35f;
                prop.LightResponse = 0.95f;
                prop.EmissiveGlow = 0.0f;
                prop.ExtrudeDepth = 0.12f;
                prop.BevelRadius = 0.016f;
                prop.ReceiveLighting = true;
                break;
        }
    }

    public void ResetDefaults()
    {
        Props.Clear();
        SelectedPropIndex = -1;
        SelectedPropIndices.Clear();
        DebugView = 0;
        MistEnabled = false;
    }
}
