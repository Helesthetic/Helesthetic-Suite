using System.Globalization;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;

namespace HelestheticStudio;

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct HSIesDataV1
{
    public uint Magic;      // 'HIES' = 0x48494553
    public uint Version;    // 1
    public uint Sequence;
    public uint ActiveMask;
    public fixed float Lut[4 * 32]; // 4 simultaneous IES slots x 32 polar samples (0..180 deg)
}

public sealed class IesProfileEntry
{
    public string Id { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public bool IsCustomFile { get; init; }
    public string FilePath { get; init; } = string.Empty;
    public float[] PolarLut32 { get; init; } = new float[32];
}

/// <summary>
/// Parses real IESNA LM-63 (.ies) photometric files, provides 6 built-in studio IES profiles,
/// dynamically allocates up to 4 simultaneous live IES slots for active lights, and publishes
/// them via Local\HelestheticIesIPC_v1 to HelestheticStudioBridge v1.1.0.
/// </summary>
public sealed class IesProfileManager : IDisposable
{
    public const int MaxSlots = 4;
    public const int SampleCount = 32;
    private const uint IpcMagic = 0x48494532u; // 'HIE2'
    private const uint IpcVersion = 2u;
    private static readonly string IpcName = $@"Local\HelestheticIesIPC_v2_{Environment.ProcessId}";

    public string IesDirectory { get; }
    public List<IesProfileEntry> Profiles { get; } = [];

    private readonly MemoryMappedFile? _mmf;
    private readonly MemoryMappedViewAccessor? _accessor;
    private readonly string[] _slotProfileIds = new string[MaxSlots];
    private uint _sequence; // Always even when idle; odd during seqlock write
    private bool _dirty = true;
    private bool _disposed;

    public IesProfileManager(string iesDirectory)
    {
        IesDirectory = iesDirectory;
        Directory.CreateDirectory(IesDirectory);

        try
        {
            int size = Marshal.SizeOf<HSIesDataV1>();
            _mmf = MemoryMappedFile.CreateOrOpen(IpcName, size, MemoryMappedFileAccess.ReadWrite);
            _accessor = _mmf.CreateViewAccessor(0, size, MemoryMappedFileAccess.Write);
        }
        catch
        {
            try { _accessor?.Dispose(); } catch { }
            try { _mmf?.Dispose(); } catch { }
            _accessor = null;
            _mmf = null;
        }

        RefreshProfiles();
    }

    public void RefreshProfiles()
    {
        Profiles.Clear();
        AddBuiltInProfiles();

        try
        {
            if (Directory.Exists(IesDirectory))
            {
                var files = Directory.GetFiles(IesDirectory, "*.ies", SearchOption.TopDirectoryOnly)
                    .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase);

                foreach (string path in files)
                {
                    if (TryParseIesFile(path, out float[] lut))
                    {
                        string name = Path.GetFileNameWithoutExtension(path);
                        Profiles.Add(new IesProfileEntry
                        {
                            Id = $"file:{name}",
                            DisplayName = $"[IES] {name}",
                            IsCustomFile = true,
                            FilePath = path,
                            PolarLut32 = lut,
                        });
                    }
                }
            }
        }
        catch { }

        _dirty = true;
    }

    public IesProfileEntry GetProfileOrDefault(string? profileId)
    {
        if (!string.IsNullOrWhiteSpace(profileId))
        {
            var found = Profiles.FirstOrDefault(p => string.Equals(p.Id, profileId, StringComparison.OrdinalIgnoreCase));
            if (found != null) return found;
        }
        return Profiles[0];
    }

    /// <summary>
    /// Dynamically maps all active Type 8 (IES) lights to the 4 live shader slots (0..3)
    /// and uploads the 32-sample polar curves whenever a slot changes.
    /// </summary>
    public void SyncAndPublish(List<StudioLight> lights)
    {
        if (_disposed || _accessor == null) return;

        var usedIds = new List<string>(MaxSlots);
        foreach (var l in lights)
        {
            if (l.Type != 8) continue;
            var prof = GetProfileOrDefault(l.IesProfileId);
            l.IesProfileId = prof.Id;

            int slot = usedIds.FindIndex(id => string.Equals(id, prof.Id, StringComparison.OrdinalIgnoreCase));
            if (slot < 0)
            {
                if (usedIds.Count < MaxSlots)
                {
                    slot = usedIds.Count;
                    usedIds.Add(prof.Id);
                }
                else
                {
                    slot = MaxSlots - 1; // Fallback to slot 3 if >4 unique IES profiles active simultaneously
                }
            }
            l.Gobo = slot;
        }

        // Ensure slot 0 always has a valid profile ready
        if (usedIds.Count == 0 && Profiles.Count > 0)
            usedIds.Add(Profiles[0].Id);

        for (int s = 0; s < MaxSlots; s++)
        {
            string targetId = s < usedIds.Count ? usedIds[s] : Profiles[0].Id;
            if (!string.Equals(_slotProfileIds[s], targetId, StringComparison.OrdinalIgnoreCase))
            {
                _slotProfileIds[s] = targetId;
                _dirty = true;
            }
        }

        if (!_dirty) return;
        _dirty = false;

        unsafe
        {
            uint oddSeq = _sequence + 1u;
            uint evenSeq = _sequence + 2u;
            _sequence = evenSeq;

            var data = new HSIesDataV1
            {
                Magic = IpcMagic,
                Version = IpcVersion,
                Sequence = oddSeq,
                ActiveMask = (uint)((1 << Math.Min(usedIds.Count, MaxSlots)) - 1),
            };

            for (int s = 0; s < MaxSlots; s++)
            {
                var prof = GetProfileOrDefault(_slotProfileIds[s]);
                for (int k = 0; k < SampleCount; k++)
                {
                    float v = prof.PolarLut32[k];
                    data.Lut[s * SampleCount + k] = float.IsFinite(v) ? Math.Clamp(v, 0f, 1f) : 0f;
                }
            }

            try
            {
                _accessor.Write(8, oddSeq);
                Thread.MemoryBarrier();
                _accessor.Write(0, ref data);
                Thread.MemoryBarrier();
                _accessor.Write(8, evenSeq);
            }
            catch { }
        }
    }

    // ========================================================================
    //  6 BUILT-IN PHOTOMETRIC STUDIO IES PROFILES
    // ========================================================================
    private void AddBuiltInProfiles()
    {
        // 1. Architectural Wall Scallop (classic V-Ray double-lobe gallery scallop!)
        Profiles.Add(BuildAnalytic("builtin:scallop", "Built-in: Architectural Scallop", deg =>
        {
            float core = MathF.Exp(-MathF.Pow(deg / 22f, 2.2f)) * 0.85f;
            float ring = MathF.Exp(-MathF.Pow((deg - 34f) / 9.5f, 2f)) * 0.92f;
            float tail = MathF.Exp(-MathF.Pow(deg / 62f, 3.0f)) * 0.25f;
            return MathF.Max(0f, core + ring + tail);
        }));

        // 2. Museum Gallery Downlight (crisp focused pool + subtle outer soft halo)
        Profiles.Add(BuildAnalytic("builtin:museum", "Built-in: Museum Downlight", deg =>
        {
            float center = MathF.Exp(-MathF.Pow(deg / 18f, 3.2f)) * 1.00f;
            float halo   = MathF.Exp(-MathF.Pow((deg - 32f) / 14f, 2f)) * 0.22f;
            return center + halo;
        }));

        // 3. Double-Ring Fresnel (dramatic concentric rings)
        Profiles.Add(BuildAnalytic("builtin:fresnel", "Built-in: Double-Ring Fresnel", deg =>
        {
            float c0 = MathF.Exp(-MathF.Pow(deg / 12f, 2.4f)) * 1.00f;
            float r1 = MathF.Exp(-MathF.Pow((deg - 28f) / 6.5f, 2f)) * 0.72f;
            float r2 = MathF.Exp(-MathF.Pow((deg - 48f) / 7.5f, 2f)) * 0.48f;
            return c0 + r1 + r2;
        }));

        // 4. Soft Architectural Wall Wash (wide smooth falloff)
        Profiles.Add(BuildAnalytic("builtin:wallwash", "Built-in: Soft Wall Wash", deg =>
        {
            return MathF.Exp(-MathF.Pow(deg / 54f, 2.4f));
        }));

        // 5. Pin-Spot Drama (tight razor beam + crisp falloff)
        Profiles.Add(BuildAnalytic("builtin:pinspot", "Built-in: Pin-Spot Drama", deg =>
        {
            float pin = MathF.Exp(-MathF.Pow(deg / 11f, 3.6f));
            float flare = MathF.Exp(-MathF.Pow((deg - 21f) / 5.5f, 2f)) * 0.30f;
            return pin + flare;
        }));

        // 6. Butterfly Star Beam (hollow center + dramatic scalloped crown!)
        Profiles.Add(BuildAnalytic("builtin:butterfly", "Built-in: Butterfly Crown Beam", deg =>
        {
            float dip  = MathF.Exp(-MathF.Pow(deg / 14f, 2f)) * 0.35f;
            float peak = MathF.Exp(-MathF.Pow((deg - 26f) / 10f, 2f)) * 1.00f;
            float rim  = MathF.Exp(-MathF.Pow((deg - 52f) / 8f, 2f)) * 0.55f;
            return dip + peak + rim;
        }));
    }

    private static IesProfileEntry BuildAnalytic(string id, string name, Func<float, float> evalDeg)
    {
        var lut = new float[SampleCount];
        float maxV = 1e-5f;
        for (int i = 0; i < SampleCount; i++)
        {
            float deg = (i / (float)(SampleCount - 1)) * 180f;
            float v = MathF.Max(0f, evalDeg(deg));
            lut[i] = v;
            if (v > maxV) maxV = v;
        }
        for (int i = 0; i < SampleCount; i++)
            lut[i] /= maxV;

        return new IesProfileEntry { Id = id, DisplayName = name, IsCustomFile = false, PolarLut32 = lut };
    }

    // ========================================================================
    //  IESNA LM-63 (.ies) PHOTOMETRIC FILE PARSER (1986 / 1991 / 1995 / 2002+)
    // ========================================================================
    public static bool TryParseIesFile(string filePath, out float[] polarLut32)
    {
        polarLut32 = new float[SampleCount];
        try
        {
            if (!SafeShellHelper.TryReadBoundedLines(filePath, SafeShellHelper.MaxIesFileBytes, SafeShellHelper.MaxIesFileLines, out var lines))
                return false;

            int tiltLine = -1;
            string tiltValue = string.Empty;
            for (int i = 0; i < lines.Count; i++)
            {
                string trimmed = lines[i].Trim();
                if (trimmed.StartsWith("TILT=", StringComparison.OrdinalIgnoreCase))
                {
                    tiltLine = i;
                    tiltValue = trimmed.Substring(5).Trim();
                    break;
                }
            }
            if (tiltLine < 0) return false;

            // Collect all finite numeric tokens after TILT= line
            var tokens = new List<float>(512);
            char[] seps = [' ', '\t', ',', ';'];
            const int MaxTokens = 1_200_000;
            for (int i = tiltLine + 1; i < lines.Count; i++)
            {
                var parts = lines[i].Split(seps, StringSplitOptions.RemoveEmptyEntries);
                foreach (var part in parts)
                {
                    if (float.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out float val))
                    {
                        if (!float.IsFinite(val)) return false;
                        if (tokens.Count >= MaxTokens) return false;
                        tokens.Add(val);
                    }
                }
            }

            int cursor = 0;
            // If TILT=INCLUDE, skip: lampToLuminaireGeom, numPairs, angles[numPairs], mults[numPairs]
            if (tiltValue.Equals("INCLUDE", StringComparison.OrdinalIgnoreCase))
            {
                if (tokens.Count < 4) return false;
                cursor += 1; // geom
                int numTiltPairs = Math.Clamp((int)MathF.Round(tokens[cursor++]), 0, 256);
                cursor += numTiltPairs * 2;
            }

            // Standard LM-63 photometric header = 13 numbers:
            // [0]numLamps [1]lumens [2]candelaMult [3]numV [4]numH [5]photoType [6]units [7]W [8]L [9]H [10]ballast [11]future [12]watts
            if (cursor + 13 > tokens.Count) return false;
            int numV = (int)MathF.Round(tokens[cursor + 3]);
            int numH = (int)MathF.Round(tokens[cursor + 4]);
            cursor += 13;

            if (numV < 2 || numV > 1024 || numH < 1 || numH > 1024) return false;
            if (cursor + numV + numH + numV * numH > tokens.Count) return false;

            var vAngles = new float[numV];
            for (int v = 0; v < numV; v++)
            {
                float ang = tokens[cursor++];
                if (!float.IsFinite(ang)) return false;
                vAngles[v] = ang;
            }
            cursor += numH; // Skip hAngles (we average azimuthally for smooth radial photometric profile)

            var avgCandela = new float[numV];
            for (int h = 0; h < numH; h++)
            {
                for (int v = 0; v < numV; v++)
                {
                    float c = tokens[cursor++];
                    if (float.IsFinite(c) && c > 0f)
                        avgCandela[v] += c;
                }
            }
            for (int v = 0; v < numV; v++)
                avgCandela[v] /= numH;

            // Resample into 32 uniform polar buckets over [0..180] degrees
            float maxC = 1e-5f;
            float minAng = vAngles[0];
            float maxAng = vAngles[numV - 1];
            for (int i = 0; i < SampleCount; i++)
            {
                float deg = (i / (float)(SampleCount - 1)) * 180f;
                float val;
                if (deg < minAng) val = avgCandela[0];
                else if (deg > maxAng) val = 0f; // Outside measured hemisphere (e.g. >90° for downlights)
                else
                {
                    int idx = 0;
                    while (idx < numV - 2 && vAngles[idx + 1] < deg) idx++;
                    float a0 = vAngles[idx];
                    float a1 = vAngles[idx + 1];
                    float t = (a1 - a0) > 1e-4f ? Math.Clamp((deg - a0) / (a1 - a0), 0f, 1f) : 0f;
                    val = avgCandela[idx] * (1f - t) + avgCandela[idx + 1] * t;
                }
                if (!float.IsFinite(val) || val < 0f) val = 0f;
                polarLut32[i] = val;
                if (val > maxC) maxC = val;
            }

            if (!float.IsFinite(maxC) || maxC <= 1e-5f) return false;
            for (int i = 0; i < SampleCount; i++)
                polarLut32[i] = Math.Clamp(polarLut32[i] / maxC, 0f, 1f);

            return true;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _accessor?.Dispose();
        _mmf?.Dispose();
    }
}
