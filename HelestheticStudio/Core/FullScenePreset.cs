using System.Numerics;
using Newtonsoft.Json;

namespace HelestheticStudio;

/// <summary>
/// Unified Full-Scene Preset DTO saving Lighting (8 character-relative lights, Darkroom, Material, Shadows),
/// SSGI & AO settings, and Camera ISP / Lens Optics DoF / Color Grading / Curves in a single JSON file.
/// </summary>
public sealed class FullScenePresetDto
{
    public int FormatVersion { get; set; } = 3;
    public bool LightingEnabled { get; set; } = true;
    public bool SsgiEnabled { get; set; } = false;
    public bool GodRaysEnabled { get; set; } = false;
    public bool ColorEnabled { get; set; } = true;
    public bool DoFEnabled { get; set; } = false;

    public StudioPresetDto? Lighting { get; set; }
    public SsgiSettings? Ssgi { get; set; }
    public GodRaysSettings? GodRays { get; set; }
    public ColorGradingSnapshot? Color { get; set; }

    public static readonly JsonSerializerSettings JsonSettings = new()
    {
        ObjectCreationHandling = ObjectCreationHandling.Replace,
        Formatting = Formatting.Indented,
        MaxDepth = 32,
    };

    public static void SaveToFile(
        string path,
        StudioState studio,
        SsgiState ssgi,
        GodRaysState godRays,
        ColorState color,
        Vector3 anchorPos,
        Vector3 anchorFwd)
    {
        var dto = new FullScenePresetDto
        {
            LightingEnabled = studio.BridgeActive,
            SsgiEnabled     = ssgi.Enabled,
            GodRaysEnabled  = godRays.Enabled,
            ColorEnabled    = color.GradingEnabled,
            DoFEnabled      = color.DoFEnabled,
            Lighting        = studio.ExportPresetDto(anchorPos, anchorFwd),
            Ssgi            = ssgi.Settings.Clone(),
            GodRays         = godRays.Settings.Clone(),
            Color           = color.Current.DeepClone(),
        };

        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        File.WriteAllText(path, JsonConvert.SerializeObject(dto, JsonSettings));
    }

    public static bool LoadFromFile(
        string path,
        StudioState studio,
        SsgiState ssgi,
        GodRaysState godRays,
        ColorState color,
        Vector3 anchorPos,
        Vector3 anchorFwd)
    {
        try
        {
            if (!SafeShellHelper.TryReadBoundedText(path, SafeShellHelper.MaxPresetJsonBytes, out string json))
                return false;

            var dto = JsonConvert.DeserializeObject<FullScenePresetDto>(json, JsonSettings);
            if (dto == null) return false;

            if (dto.Lighting != null)
                studio.ImportPresetDto(dto.Lighting, anchorPos, anchorFwd);

            if (dto.Ssgi != null)
            {
                var s = dto.Ssgi.Clone();
                s.Sanitize();
                ssgi.Settings = s;
            }

            if (dto.GodRays != null)
            {
                var g = dto.GodRays.Clone();
                g.Sanitize();
                godRays.Settings = g;
            }

            if (dto.Color != null)
                color.LoadSnapshot(dto.Color);

            studio.BridgeActive  = dto.LightingEnabled;
            ssgi.Enabled         = dto.SsgiEnabled;
            godRays.Enabled      = dto.GodRaysEnabled;
            color.GradingEnabled = dto.ColorEnabled;
            color.DoFEnabled     = dto.DoFEnabled;
            return true;
        }
        catch
        {
            return false;
        }
    }
}
