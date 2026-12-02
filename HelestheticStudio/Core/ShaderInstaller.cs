using System.Security.Cryptography;
using Newtonsoft.Json;

namespace HelestheticStudio;

public enum ShaderInstallState
{
    Missing = 0,
    UpToDate,
    UpdateAvailable,
    UserModified,
}

public sealed class ShaderFileStatus
{
    public string FileName { get; init; } = string.Empty;
    public string SourcePath { get; init; } = string.Empty;
    public string TargetPath { get; set; } = string.Empty;
    public ShaderInstallState State { get; set; } = ShaderInstallState.Missing;
}

/// <summary>
/// 100% Opt-In Shader Installer for the 4 core bridge shaders bundled in plugin\BundledShaders\.
/// Reads EffectSearchPaths from ReShade.ini / GShade.ini, lets the user review/edit the exact destination
/// folder, tracks SHA-256 hashes of installed files, and NEVER overwrites user-modified shaders unless forced.
/// </summary>
public sealed class ShaderInstaller
{
    public static readonly string[] CoreShaderFiles =
    [
        "Helesthetic_StudioLight.fx",
        "Helesthetic_ColorStudio.fx",
        "Helesthetic_OpticsDOF.fx",
        "Helesthetic_SSGI_Studio.fx",
    ];

    private readonly string _bundledDir;
    private readonly string _hashRecordPath;
    private Dictionary<string, string> _installedHashes = new(StringComparer.OrdinalIgnoreCase);

    public string DetectedTargetDir { get; private set; } = string.Empty;
    public string DetectionSource { get; private set; } = string.Empty;
    public List<string> CandidateDirs { get; } = [];
    public List<ShaderFileStatus> Statuses { get; } = [];
    public bool HasBundledShaders => Directory.Exists(_bundledDir) && CoreShaderFiles.Any(f => File.Exists(Path.Combine(_bundledDir, f)));
    public bool AnyMissingOrOutdated => Statuses.Any(s => s.State is ShaderInstallState.Missing or ShaderInstallState.UpdateAvailable);

    public ShaderInstaller(string pluginDir, string configRoot, string reshadeBasePath)
    {
        _bundledDir = Path.Combine(pluginDir, "BundledShaders");
        _hashRecordPath = Path.Combine(configRoot, "installed_shader_hashes.json");
        LoadHashRecord();
        DetectSearchPaths(reshadeBasePath);
        RefreshStatuses(DetectedTargetDir);
    }

    public void DetectSearchPaths(string reshadeBasePath)
    {
        CandidateDirs.Clear();
        DetectedTargetDir = string.Empty;
        DetectionSource = "Manual folder selection";

        if (string.IsNullOrWhiteSpace(reshadeBasePath) || !Directory.Exists(reshadeBasePath))
            return;

        // 1. Parse EffectSearchPaths from ReShade.ini (or GShade.ini fallback)
        string[] iniNames = ["ReShade.ini", "GShade.ini"];
        foreach (string iniName in iniNames)
        {
            string iniPath = Path.Combine(reshadeBasePath, iniName);
            if (!File.Exists(iniPath)) continue;

            var parsed = ParseEffectSearchPaths(iniPath, reshadeBasePath);
            foreach (string dir in parsed)
            {
                if (!CandidateDirs.Any(d => d.Equals(dir, StringComparison.OrdinalIgnoreCase)))
                    CandidateDirs.Add(dir);
            }
            if (CandidateDirs.Count > 0)
            {
                DetectionSource = $"Detected from {iniName} (EffectSearchPaths)";
                break;
            }
        }

        // 2. Fallback common defaults if ini had no existing search path
        string[] defaults =
        [
            Path.Combine(reshadeBasePath, "reshade-shaders", "Shaders"),
            Path.Combine(reshadeBasePath, "gshade-shaders", "Shaders"),
        ];
        foreach (string defDir in defaults)
        {
            if (Directory.Exists(defDir) && !CandidateDirs.Any(d => d.Equals(defDir, StringComparison.OrdinalIgnoreCase)))
            {
                CandidateDirs.Add(defDir);
                if (string.IsNullOrEmpty(DetectedTargetDir))
                    DetectionSource = "Detected default ReShade shader folder";
            }
        }

        // Prefer a candidate folder whose name contains "Shaders" and already exists
        DetectedTargetDir = CandidateDirs.FirstOrDefault(d => Directory.Exists(d) && d.Contains("Shaders", StringComparison.OrdinalIgnoreCase))
                         ?? CandidateDirs.FirstOrDefault(Directory.Exists)
                         ?? CandidateDirs.FirstOrDefault()
                         ?? Path.Combine(reshadeBasePath, "reshade-shaders", "Shaders");
    }

    public void RefreshStatuses(string targetDir)
    {
        Statuses.Clear();
        foreach (string fileName in CoreShaderFiles)
        {
            string src = Path.Combine(_bundledDir, fileName);
            if (!File.Exists(src)) continue;

            string dst = string.IsNullOrWhiteSpace(targetDir) ? string.Empty : Path.Combine(targetDir, fileName);
            var st = new ShaderFileStatus
            {
                FileName = fileName,
                SourcePath = src,
                TargetPath = dst,
                State = ComputeFileState(fileName, src, dst),
            };
            Statuses.Add(st);
        }
    }

    public (int Installed, int Updated, int SkippedModified, int UpToDate, string Message) InstallOrUpdate(
        string targetDir, bool forceOverwriteModified)
    {
        if (string.IsNullOrWhiteSpace(targetDir))
            return (0, 0, 0, 0, "Please enter a valid ReShade Shaders destination folder first.");

        try
        {
            Directory.CreateDirectory(targetDir);
        }
        catch (Exception ex)
        {
            return (0, 0, 0, 0, $"Cannot access destination folder: {ex.Message}");
        }

        RefreshStatuses(targetDir);
        int installed = 0, updated = 0, skippedMod = 0, upToDate = 0;

        try
        {
            foreach (var item in Statuses)
            {
                if (item.State == ShaderInstallState.UpToDate)
                {
                    upToDate++;
                    continue;
                }
                if (item.State == ShaderInstallState.UserModified && !forceOverwriteModified)
                {
                    skippedMod++;
                    continue;
                }

                string tmpPath = $"{item.TargetPath}.hstmp.{Guid.NewGuid():N}";
                try
                {
                    File.Copy(item.SourcePath, tmpPath, overwrite: true);
                    string newHash = ComputeSha256(tmpPath);
                    File.Move(tmpPath, item.TargetPath, overwrite: true);

                    if (!string.IsNullOrEmpty(newHash))
                        _installedHashes[item.FileName] = newHash;

                    if (item.State == ShaderInstallState.Missing) installed++;
                    else updated++;
                }
                catch (Exception ex)
                {
                    try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                    return (installed, updated, skippedMod, upToDate, $"Failed copying {item.FileName}: {ex.Message}");
                }
            }
        }
        finally
        {
            if (installed > 0 || updated > 0)
                SaveHashRecord();
            RefreshStatuses(targetDir);
        }

        var parts = new List<string>();
        if (installed > 0) parts.Add($"{installed} installed");
        if (updated > 0) parts.Add($"{updated} updated");
        if (upToDate > 0) parts.Add($"{upToDate} already current");
        if (skippedMod > 0) parts.Add($"{skippedMod} user-modified skipped");

        string summary = parts.Count > 0
            ? $"Shaders: {string.Join(", ", parts)}. Click Reload in ReShade to apply."
            : "No bundled shaders found to install.";
        return (installed, updated, skippedMod, upToDate, summary);
    }

    private ShaderInstallState ComputeFileState(string fileName, string srcPath, string dstPath)
    {
        if (string.IsNullOrWhiteSpace(dstPath) || !File.Exists(dstPath))
            return ShaderInstallState.Missing;

        string srcHash = ComputeSha256(srcPath);
        string dstHash = ComputeSha256(dstPath);
        if (string.IsNullOrEmpty(srcHash) || string.IsNullOrEmpty(dstHash))
            return ShaderInstallState.UserModified; // Never falsely treat unreadable/locked files as UpToDate or safe to overwrite

        if (string.Equals(srcHash, dstHash, StringComparison.OrdinalIgnoreCase))
            return ShaderInstallState.UpToDate;

        // If the destination file matches the exact SHA-256 we previously installed, it's unmodified -> safe update
        if (_installedHashes.TryGetValue(fileName, out string? prevHash) &&
            !string.IsNullOrEmpty(prevHash) &&
            string.Equals(prevHash, dstHash, StringComparison.OrdinalIgnoreCase))
            return ShaderInstallState.UpdateAvailable;

        // Otherwise the file was installed manually or edited by the user -> never overwrite silently!
        return ShaderInstallState.UserModified;
    }

    private static List<string> ParseEffectSearchPaths(string iniPath, string baseDir)
    {
        var results = new List<string>();
        try
        {
            bool inGeneral = false;
            foreach (string rawLine in File.ReadLines(iniPath))
            {
                string line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith(';') || line.StartsWith('#'))
                    continue;
                if (line.StartsWith('[') && line.EndsWith(']'))
                {
                    inGeneral = line.Equals("[GENERAL]", StringComparison.OrdinalIgnoreCase);
                    continue;
                }
                if (!inGeneral) continue;

                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line[..eq].Trim();
                if (!key.Equals("EffectSearchPaths", StringComparison.OrdinalIgnoreCase))
                    continue;

                string val = line[(eq + 1)..];
                foreach (string rawEntry in val.Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    string entry = Environment.ExpandEnvironmentVariables(rawEntry.Trim().Trim('"')).Trim();
                    // Strip ReShade recursive globs like \** or /** or \*
                    while (entry.EndsWith('*') || entry.EndsWith('\\') || entry.EndsWith('/'))
                        entry = entry[..^1];
                    if (string.IsNullOrWhiteSpace(entry)) continue;

                    string full = Path.IsPathRooted(entry)
                        ? Path.GetFullPath(entry)
                        : Path.GetFullPath(Path.Combine(baseDir, entry));
                    if (!results.Any(r => r.Equals(full, StringComparison.OrdinalIgnoreCase)))
                        results.Add(full);
                }
                break;
            }
        }
        catch { }
        return results;
    }

    private static string ComputeSha256(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            byte[] hash = SHA256.HashData(fs);
            return Convert.ToHexString(hash);
        }
        catch
        {
            return string.Empty;
        }
    }

    private static readonly JsonSerializerSettings HashJsonSettings = new()
    {
        MaxDepth = 8,
    };

    private void LoadHashRecord()
    {
        try
        {
            if (SafeShellHelper.TryReadBoundedText(_hashRecordPath, SafeShellHelper.MaxPresetJsonBytes, out string json))
            {
                var loaded = JsonConvert.DeserializeObject<Dictionary<string, string>>(json, HashJsonSettings);
                if (loaded != null)
                    _installedHashes = new Dictionary<string, string>(loaded, StringComparer.OrdinalIgnoreCase);
            }
        }
        catch
        {
            _installedHashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private void SaveHashRecord()
    {
        try
        {
            string? dir = Path.GetDirectoryName(_hashRecordPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(_hashRecordPath, JsonConvert.SerializeObject(_installedHashes, Formatting.Indented));
        }
        catch { }
    }
}
