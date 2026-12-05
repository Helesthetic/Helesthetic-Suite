using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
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
    public string BundledVersion { get; init; } = string.Empty;
    public string InstalledVersion { get; set; } = string.Empty;
    public ShaderInstallState State { get; set; } = ShaderInstallState.Missing;
}

/// <summary>
/// 100% Opt-In Shader Installer for the 5 core bridge shaders bundled in plugin\BundledShaders\.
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
        "Helesthetic_GodRays.fx",
        "Helesthetic_VerticalPreview.fx",
        "Helesthetic_Stage3D.fx",
    ];

    public static readonly string[] CorePresetFiles =
    [
        "Helesthetic_Studio_Master_GPose.ini",
        "Helesthetic_Studio_Master_Gameplay.ini",
    ];

    private static readonly Dictionary<string, string[]> KnownOfficialBaselineHashes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Helesthetic_StudioLight.fx"] =
        [
            "71E9290A86F5424D857BBB246002D671EC15FDD2B88F35DC6D8393147FF877FC", // Pre-@version official v1.5.0
        ],
        ["Helesthetic_ColorStudio.fx"] =
        [
            "F3129417687D21C0E9A0FE9666FA113F23BAADCB789222BF0D1B6B764B0CA46B", // Pre-@version official v1.0.0
        ],
        ["Helesthetic_OpticsDOF.fx"] =
        [
            "1B503FA5FEA97E24FB6494030D477513954D4B1191F843AB65B1EF78A30148EE", // Pre-@version official v1.0.0
        ],
        ["Helesthetic_SSGI_Studio.fx"] =
        [
            "FF52252F783CB686FA2C3630E9CBE2FC5C8D17CE3A2E4EB580EC4A0144458D52", // Pre-@version official v1.0.0
        ],
        ["Helesthetic_GodRays.fx"] =
        [
            "0354C27D96B4B7455166EB80CA8D33C0B5CCDC1A9B37F4EE4EFB481C7CD9AA9C", // Official standalone Helesthetic_GodRays.fx
            "01D8442736DECE7B28D25975B82F93A85FF5B2698F291720832D057D4F5A1140", // Pre-@version official v1.2.0 (Directional)
        ],
        ["Helesthetic_Studio_Master_GPose.ini"] =
        [
            "E535CC36AD2ED73253CFF58030B32EBB9E82A425909128B82F865BFF423B8D9E", // Official v1.0 base preset
        ],
        ["Helesthetic_Studio_Master_Gameplay.ini"] =
        [
            "ACA2964379627BCC968F680C4E7484C59B72236B6A91FE49681ECF75757E828C", // Official v1.0 base preset
        ],
    };

    private static readonly Regex RxAtVersion = new(@"@version\s+v?(\d+\.\d+(?:\.\d+)?)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex RxHeaderVer = new(@"\(v(\d+\.\d+(?:\.\d+)?)\)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex RxUiLabelVer = new(@"ui_label\s*=\s*""[^""]*?\bv(\d+\.\d+(?:\.\d+)?)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly string _bundledDir;
    private readonly string _bundledPresetDir;
    private readonly string _hashRecordPath;
    private readonly List<string> _allSearchDirs = [];
    private Dictionary<string, string> _installedHashes = new(StringComparer.OrdinalIgnoreCase);

    public string DetectedTargetDir { get; private set; } = string.Empty;
    public string DetectionSource { get; private set; } = string.Empty;
    public List<string> CandidateDirs { get; } = [];
    public List<ShaderFileStatus> Statuses { get; } = [];
    public List<string> MisplacedGShadeDirs { get; } = [];
    public List<string> DuplicateShaderWarnings { get; } = [];
    public List<string> DuplicateExtraDirs { get; } = [];
    public string BundledDir => _bundledDir;
    public bool HasBundledShaders => Directory.Exists(_bundledDir) && CoreShaderFiles.Any(f => File.Exists(Path.Combine(_bundledDir, f)));
    public bool AnyMissingOrOutdated => Statuses.Any(s => s.State is ShaderInstallState.Missing or ShaderInstallState.UpdateAvailable);
    public bool HasDuplicateOrMisplaced => MisplacedGShadeDirs.Count > 0 || DuplicateShaderWarnings.Count > 0;
    public uint LastModifiedCoreMask { get; private set; }

    public string BundledPresetDir => _bundledPresetDir;
    public string DetectedPresetDir { get; private set; } = string.Empty;
    public string PresetDetectionSource { get; private set; } = string.Empty;
    public List<string> CandidatePresetDirs { get; } = [];
    public List<ShaderFileStatus> PresetStatuses { get; } = [];
    public bool HasBundledPresets => Directory.Exists(_bundledPresetDir) && CorePresetFiles.Any(f => File.Exists(Path.Combine(_bundledPresetDir, f)));
    public bool AnyPresetMissingOrOutdated => PresetStatuses.Any(s => s.State is ShaderInstallState.Missing or ShaderInstallState.UpdateAvailable);

    public void ClearLastModifiedCoreMask() => LastModifiedCoreMask = 0u;

    public static uint GetCoreShaderBit(string fileName)
    {
        for (int i = 0; i < CoreShaderFiles.Length; i++)
        {
            if (CoreShaderFiles[i].Equals(fileName, StringComparison.OrdinalIgnoreCase))
                return 1u << i;
        }
        return 0u;
    }

    public static bool IsManagedGShadePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string norm = path.Replace('/', '\\').TrimEnd('\\');
        return norm.Contains(@"\gshade-shaders\", StringComparison.OrdinalIgnoreCase)
            || norm.EndsWith(@"\gshade-shaders", StringComparison.OrdinalIgnoreCase)
            || norm.Contains(@"\gshade-shaders", StringComparison.OrdinalIgnoreCase);
    }

    public ShaderInstaller(string pluginDir, string configRoot, string reshadeBasePath)
    {
        _bundledDir = Path.Combine(pluginDir, "BundledShaders");
        _bundledPresetDir = Path.Combine(pluginDir, "BundledPresets");
        _hashRecordPath = Path.Combine(configRoot, "installed_shader_hashes.json");
        LoadHashRecord();
        DetectSearchPaths(reshadeBasePath);
        RefreshStatuses(DetectedTargetDir);
        DetectPresetDirs(reshadeBasePath);
        RefreshPresetStatuses(DetectedPresetDir);
    }

    public void DetectPresetDirs(string reshadeBasePath)
    {
        CandidatePresetDirs.Clear();
        DetectedPresetDir = string.Empty;
        PresetDetectionSource = "Manual folder selection";

        void AddCandidate(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir) || IsManagedGShadePath(dir)) return;
            if (!CandidatePresetDirs.Any(d => d.Equals(dir, StringComparison.OrdinalIgnoreCase)))
                CandidatePresetDirs.Add(dir);
        }

        if (!string.IsNullOrWhiteSpace(reshadeBasePath) && Directory.Exists(reshadeBasePath))
        {
            // 1. Inspect PresetPath / CurrentPresetPath in ReShade.ini / GShade.ini
            string[] iniNames = ["GShade.ini", "ReShade.ini"];
            foreach (string iniName in iniNames)
            {
                string iniPath = Path.Combine(reshadeBasePath, iniName);
                if (!File.Exists(iniPath)) continue;

                string? presetDirFromIni = ParsePresetDirFromIni(iniPath, reshadeBasePath);
                if (!string.IsNullOrWhiteSpace(presetDirFromIni))
                {
                    AddCandidate(presetDirFromIni);
                    if (PresetDetectionSource == "Manual folder selection")
                        PresetDetectionSource = $"Detected from {iniName} (Active Preset Folder)";
                }
            }

            // 2. Common FFXIV ReShade / GShade preset locations
            string[] standardDirs =
            [
                Path.Combine(reshadeBasePath, "gshade-presets", "Custom"),
                Path.Combine(reshadeBasePath, "gshade-presets"),
                Path.Combine(reshadeBasePath, "reshade-presets", "Helesthetic"),
                Path.Combine(reshadeBasePath, "reshade-presets"),
                reshadeBasePath,
            ];
            foreach (string d in standardDirs)
            {
                if (Directory.Exists(d))
                {
                    AddCandidate(d);
                    if (PresetDetectionSource == "Manual folder selection")
                        PresetDetectionSource = d.Contains("gshade-presets", StringComparison.OrdinalIgnoreCase)
                            ? "Detected GShade Custom Presets folder"
                            : "Detected ReShade game/preset folder";
                }
            }
        }

        // Priority: folder that already contains Helesthetic master presets -> Custom presets -> reshade-presets -> base path
        string? existingDir = CandidatePresetDirs.FirstOrDefault(d =>
            Directory.Exists(d) && CorePresetFiles.Any(f => File.Exists(Path.Combine(d, f))));

        DetectedPresetDir = existingDir
                         ?? CandidatePresetDirs.FirstOrDefault(d => Directory.Exists(d) && d.Contains("gshade-presets", StringComparison.OrdinalIgnoreCase))
                         ?? CandidatePresetDirs.FirstOrDefault(d => Directory.Exists(d) && d.Contains("reshade-presets", StringComparison.OrdinalIgnoreCase))
                         ?? CandidatePresetDirs.FirstOrDefault(Directory.Exists)
                         ?? CandidatePresetDirs.FirstOrDefault()
                         ?? reshadeBasePath;

        if (!string.IsNullOrEmpty(existingDir))
            PresetDetectionSource = "Detected existing Helesthetic Master Preset folder";
    }

    public void RefreshPresetStatuses(string targetDir)
    {
        PresetStatuses.Clear();
        foreach (string fileName in CorePresetFiles)
        {
            string src = Path.Combine(_bundledPresetDir, fileName);
            if (!File.Exists(src)) continue;

            string dst = string.IsNullOrWhiteSpace(targetDir) ? string.Empty : Path.Combine(targetDir, fileName);
            PresetStatuses.Add(new ShaderFileStatus
            {
                FileName = fileName,
                SourcePath = src,
                TargetPath = dst,
                State = ComputeFileState(fileName, src, dst),
            });
        }
    }

    public void DetectSearchPaths(string reshadeBasePath)
    {
        _allSearchDirs.Clear();
        CandidateDirs.Clear();
        DetectedTargetDir = string.Empty;
        DetectionSource = "Manual folder selection";

        void AddSearchDir(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return;
            if (!_allSearchDirs.Any(d => d.Equals(dir, StringComparison.OrdinalIgnoreCase)))
                _allSearchDirs.Add(dir);
            if (!IsManagedGShadePath(dir) && !CandidateDirs.Any(d => d.Equals(dir, StringComparison.OrdinalIgnoreCase)))
                CandidateDirs.Add(dir);
        }

        if (!string.IsNullOrWhiteSpace(reshadeBasePath) && Directory.Exists(reshadeBasePath))
        {
            // 1. Parse EffectSearchPaths from ReShade.ini (or GShade.ini fallback)
            string[] iniNames = ["ReShade.ini", "GShade.ini"];
            foreach (string iniName in iniNames)
            {
                string iniPath = Path.Combine(reshadeBasePath, iniName);
                if (!File.Exists(iniPath)) continue;

                var parsed = ParseEffectSearchPaths(iniPath, reshadeBasePath);
                foreach (string dir in parsed)
                    AddSearchDir(dir);

                if (_allSearchDirs.Count > 0)
                {
                    DetectionSource = $"Detected from {iniName} (EffectSearchPaths)";
                    break;
                }
            }

            // 2. Safe fallback defaults (NEVER include managed gshade-shaders!)
            string[] safeDefaults =
            [
                @"C:\Users\Public\GShade Custom Shaders\Shaders",
                Path.Combine(reshadeBasePath, "reshade-shaders", "Shaders"),
            ];
            foreach (string defDir in safeDefaults)
            {
                if (Directory.Exists(defDir))
                {
                    AddSearchDir(defDir);
                    if (DetectionSource == "Manual folder selection")
                        DetectionSource = defDir.Contains("Custom Shaders", StringComparison.OrdinalIgnoreCase)
                            ? "Detected GShade Custom Shaders folder"
                            : "Detected default ReShade shader folder";
                }
            }
        }
        else if (Directory.Exists(@"C:\Users\Public\GShade Custom Shaders\Shaders"))
        {
            AddSearchDir(@"C:\Users\Public\GShade Custom Shaders\Shaders");
            DetectionSource = "Detected GShade Custom Shaders folder";
        }

        // 3. Priority 1: Safe folder (or subfolder up to depth 3) that ALREADY contains Helesthetic core shaders
        string? existingInstallDir = FindExistingHelestheticDir();
        if (!string.IsNullOrEmpty(existingInstallDir))
        {
            if (!CandidateDirs.Any(d => d.Equals(existingInstallDir, StringComparison.OrdinalIgnoreCase)))
                CandidateDirs.Insert(0, existingInstallDir);
            DetectedTargetDir = existingInstallDir;
            DetectionSource = "Detected existing Helesthetic shader location";
            return;
        }

        // 4. Priority 2..5: Dedicated Custom Shaders -> Standard reshade-shaders -> any safe Shaders dir
        DetectedTargetDir = CandidateDirs.FirstOrDefault(d => Directory.Exists(d) && d.Contains("Custom Shaders", StringComparison.OrdinalIgnoreCase))
                         ?? CandidateDirs.FirstOrDefault(d => Directory.Exists(d) && d.Contains("reshade-shaders", StringComparison.OrdinalIgnoreCase) && d.Contains("Shaders", StringComparison.OrdinalIgnoreCase))
                         ?? CandidateDirs.FirstOrDefault(d => Directory.Exists(d) && d.Contains("Shaders", StringComparison.OrdinalIgnoreCase))
                         ?? CandidateDirs.FirstOrDefault(Directory.Exists)
                         ?? CandidateDirs.FirstOrDefault()
                         ?? (string.IsNullOrWhiteSpace(reshadeBasePath)
                                ? @"C:\Users\Public\GShade Custom Shaders\Shaders"
                                : Path.Combine(reshadeBasePath, "reshade-shaders", "Shaders"));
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
                BundledVersion = TryReadShaderVersion(src),
                InstalledVersion = (!string.IsNullOrWhiteSpace(dst) && File.Exists(dst)) ? TryReadShaderVersion(dst) : string.Empty,
                State = ComputeFileState(fileName, src, dst),
            };
            Statuses.Add(st);
        }

        ScanForDuplicatesAndMisplaced(targetDir);
    }

    public (int Installed, int Updated, int SkippedModified, int UpToDate, string Message) InstallOrUpdate(
        string targetDir, bool forceOverwriteModified)
    {
        if (string.IsNullOrWhiteSpace(targetDir))
            return (0, 0, 0, 0, "Please enter a valid ReShade Shaders destination folder first.");

        if (IsManagedGShadePath(targetDir))
            return (0, 0, 0, 0, "Blocked: Do not install custom shaders into gshade-shaders. Select 'GShade Custom Shaders\\Shaders' or 'reshade-shaders\\Shaders' instead.");

        RefreshStatuses(targetDir);
        InstallFilesInternal(
            targetDir,
            Statuses,
            forceOverwriteModified,
            trackShaderBits: true,
            () => RefreshStatuses(targetDir),
            "Shaders",
            "Click Reload ReShade to apply.",
            out int installed,
            out int updated,
            out int skippedMod,
            out int upToDate,
            out string msg);

        return (installed, updated, skippedMod, upToDate, msg);
    }

    public (int Installed, int Updated, int SkippedModified, int UpToDate, string Message) InstallOrUpdatePresets(
        string presetDir, bool forceOverwriteModified)
    {
        if (string.IsNullOrWhiteSpace(presetDir))
            return (0, 0, 0, 0, "Please enter a valid ReShade / GShade Preset destination folder first.");

        if (IsManagedGShadePath(presetDir))
            return (0, 0, 0, 0, "Blocked: Do not place presets inside gshade-shaders.");

        RefreshPresetStatuses(presetDir);
        InstallFilesInternal(
            presetDir,
            PresetStatuses,
            forceOverwriteModified,
            trackShaderBits: false,
            () => RefreshPresetStatuses(presetDir),
            "Base Presets",
            "Select Helesthetic_Studio_Master_GPose.ini in ReShade/GShade — all 6 core shaders are pre-sorted!",
            out int installed,
            out int updated,
            out int skippedMod,
            out int upToDate,
            out string msg);

        return (installed, updated, skippedMod, upToDate, msg);
    }

    private void InstallFilesInternal(
        string targetDir,
        List<ShaderFileStatus> statuses,
        bool forceOverwriteModified,
        bool trackShaderBits,
        Action refreshAction,
        string itemLabel,
        string nextHint,
        out int installed,
        out int updated,
        out int skippedMod,
        out int upToDate,
        out string message)
    {
        installed = 0; updated = 0; skippedMod = 0; upToDate = 0;

        bool needElevation = false;
        try
        {
            Directory.CreateDirectory(targetDir);
        }
        catch (UnauthorizedAccessException)
        {
            needElevation = true;
        }
        catch (Exception ex)
        {
            message = $"Cannot access destination folder: {ex.Message}";
            return;
        }

        uint modifiedMask = 0u;
        var pendingItems = new List<ShaderFileStatus>();

        foreach (var item in statuses)
        {
            if (item.State == ShaderInstallState.UpToDate)
                upToDate++;
            else if (item.State == ShaderInstallState.UserModified && !forceOverwriteModified)
                skippedMod++;
            else
                pendingItems.Add(item);
        }

        try
        {
            if (pendingItems.Count > 0 && !needElevation)
            {
                for (int i = 0; i < pendingItems.Count; i++)
                {
                    var item = pendingItems[i];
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
                        if (trackShaderBits) modifiedMask |= GetCoreShaderBit(item.FileName);
                    }
                    catch (UnauthorizedAccessException)
                    {
                        try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                        needElevation = true;
                        pendingItems = pendingItems.GetRange(i, pendingItems.Count - i);
                        break;
                    }
                    catch (Exception ex)
                    {
                        try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                        message = $"Failed copying {item.FileName}: {ex.Message}";
                        return;
                    }
                }
            }

            if (needElevation && pendingItems.Count > 0)
            {
                if (!TryInstallElevated(targetDir, pendingItems, out string elevErr))
                {
                    message = elevErr;
                    return;
                }

                foreach (var item in pendingItems)
                {
                    string srcHash = ComputeSha256(item.SourcePath);
                    string dstHash = File.Exists(item.TargetPath) ? ComputeSha256(item.TargetPath) : string.Empty;
                    if (!string.IsNullOrEmpty(srcHash) && string.Equals(srcHash, dstHash, StringComparison.OrdinalIgnoreCase))
                    {
                        _installedHashes[item.FileName] = dstHash;
                        if (item.State == ShaderInstallState.Missing) installed++;
                        else updated++;
                        if (trackShaderBits) modifiedMask |= GetCoreShaderBit(item.FileName);
                    }
                    else
                    {
                        message = $"Elevated copy could not verify {item.FileName} in '{targetDir}'. Click 'Open Bundled' and 'Open Target' to copy manually.";
                        return;
                    }
                }
            }
        }
        finally
        {
            if (trackShaderBits && modifiedMask != 0u)
                LastModifiedCoreMask |= modifiedMask;
            if (installed > 0 || updated > 0)
                SaveHashRecord();
            refreshAction();
        }

        var parts = new List<string>();
        if (installed > 0) parts.Add($"{installed} installed");
        if (updated > 0) parts.Add($"{updated} updated");
        if (upToDate > 0) parts.Add($"{upToDate} already current");
        if (skippedMod > 0) parts.Add($"{skippedMod} user-modified skipped");

        message = parts.Count > 0
            ? $"{itemLabel}: {string.Join(", ", parts)}. {nextHint}"
            : $"No bundled {itemLabel.ToLowerInvariant()} found to install.";
    }

    private sealed class ElevatedCopyManifest
    {
        public string TargetDir { get; set; } = string.Empty;
        public List<ElevatedCopyEntry> Files { get; set; } = [];
    }

    private sealed class ElevatedCopyEntry
    {
        public string Source { get; set; } = string.Empty;
        public string Destination { get; set; } = string.Empty;
    }

    private static bool TryInstallElevated(string targetDir, List<ShaderFileStatus> items, out string errorMessage)
    {
        errorMessage = string.Empty;
        string workDir = Path.Combine(Path.GetTempPath(), $"hs_uac_{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(workDir);
            string manifestPath = Path.Combine(workDir, "manifest.json");
            string scriptPath   = Path.Combine(workDir, "copy_shaders.ps1");

            var manifest = new ElevatedCopyManifest { TargetDir = targetDir };
            foreach (var item in items)
            {
                if (!File.Exists(item.SourcePath) || string.IsNullOrWhiteSpace(item.TargetPath))
                    continue;
                manifest.Files.Add(new ElevatedCopyEntry
                {
                    Source = item.SourcePath,
                    Destination = item.TargetPath,
                });
            }

            File.WriteAllText(manifestPath, JsonConvert.SerializeObject(manifest), new UTF8Encoding(false));

            string script = """
                param([Parameter(Mandatory=$true)][string]$ManifestPath)
                $ErrorActionPreference = 'Stop'
                $m = [System.IO.File]::ReadAllText($ManifestPath, [System.Text.Encoding]::UTF8) | ConvertFrom-Json
                if (-not [string]::IsNullOrWhiteSpace($m.TargetDir)) {
                    [System.IO.Directory]::CreateDirectory($m.TargetDir) | Out-Null
                }
                foreach ($f in $m.Files) {
                    $tmp = "$($f.Destination).hstmp.$([System.Guid]::NewGuid().ToString('N'))"
                    [System.IO.File]::Copy($f.Source, $tmp, $true)
                    [System.IO.File]::Move($tmp, $f.Destination, $true)
                }
                """;
            File.WriteAllText(scriptPath, script, new UTF8Encoding(false));

            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            psi.ArgumentList.Add("-NoProfile");
            psi.ArgumentList.Add("-NonInteractive");
            psi.ArgumentList.Add("-ExecutionPolicy");
            psi.ArgumentList.Add("Bypass");
            psi.ArgumentList.Add("-File");
            psi.ArgumentList.Add(scriptPath);
            psi.ArgumentList.Add("-ManifestPath");
            psi.ArgumentList.Add(manifestPath);

            using var proc = Process.Start(psi);
            if (proc == null)
            {
                errorMessage = "Could not start elevated helper to write into protected folder.";
                return false;
            }

            if (!proc.WaitForExit(30000))
            {
                try { proc.Kill(); } catch { }
                errorMessage = "Administrator copy timed out. Use 'Open Bundled' and 'Open Target' to copy manually.";
                return false;
            }

            if (proc.ExitCode != 0)
            {
                errorMessage = $"Administrator copy failed (exit {proc.ExitCode}). Use 'Open Bundled' and 'Open Target' to copy manually.";
                return false;
            }

            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) // ERROR_CANCELLED (User clicked No on UAC)
        {
            errorMessage = "Administrator permission was cancelled. This folder is protected by Windows — click 'Open Bundled' & 'Open Target' to copy the .fx files manually.";
            return false;
        }
        catch (Exception ex)
        {
            errorMessage = $"Failed elevated copy into protected folder: {ex.Message}";
            return false;
        }
        finally
        {
            try { if (Directory.Exists(workDir)) Directory.Delete(workDir, recursive: true); } catch { }
        }
    }

    public static string TryReadShaderVersion(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return string.Empty;

        try
        {
            using var reader = new StreamReader(filePath);
            string? fallbackHeader = null;
            int lineNum = 0;
            while (reader.ReadLine() is string line)
            {
                lineNum++;
                if (lineNum <= 25)
                {
                    var mAt = RxAtVersion.Match(line);
                    if (mAt.Success)
                        return $"v{mAt.Groups[1].Value}";

                    if (fallbackHeader == null)
                    {
                        var mHdr = RxHeaderVer.Match(line);
                        if (mHdr.Success)
                            fallbackHeader = $"v{mHdr.Groups[1].Value}";
                    }
                }
                else
                {
                    if (fallbackHeader != null)
                        return fallbackHeader;

                    if (line.Contains("ui_label", StringComparison.OrdinalIgnoreCase))
                    {
                        var mLbl = RxUiLabelVer.Match(line);
                        if (mLbl.Success)
                            return $"v{mLbl.Groups[1].Value}";
                    }
                }
            }
            return fallbackHeader ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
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

        // If the destination file matches a known official standalone release hash, treat it as safe to upgrade
        if (KnownOfficialBaselineHashes.TryGetValue(fileName, out string[]? officialHashes) &&
            officialHashes.Any(h => string.Equals(h, dstHash, StringComparison.OrdinalIgnoreCase)))
            return ShaderInstallState.UpdateAvailable;

        // Otherwise the file was installed manually or edited by the user -> never overwrite silently!
        return ShaderInstallState.UserModified;
    }

    private string? FindExistingHelestheticDir()
    {
        var bestCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (string root in CandidateDirs)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root) || IsManagedGShadePath(root))
                continue;
            CollectHelestheticDirs(root, 0, 3, bestCounts);
        }

        if (bestCounts.Count == 0)
            return null;

        return bestCounts
            .OrderByDescending(kv => kv.Key.Contains("Custom Shaders", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .ThenByDescending(kv => kv.Value)
            .First().Key;
    }

    private static void CollectHelestheticDirs(string dir, int depth, int maxDepth, Dictionary<string, int> counts)
    {
        try
        {
            int hits = 0;
            foreach (string file in CoreShaderFiles)
            {
                if (File.Exists(Path.Combine(dir, file)))
                    hits++;
            }
            if (hits > 0)
                counts[dir] = Math.Max(counts.GetValueOrDefault(dir), hits);

            if (depth >= maxDepth) return;
            foreach (string sub in Directory.EnumerateDirectories(dir))
            {
                if (!IsManagedGShadePath(sub))
                    CollectHelestheticDirs(sub, depth + 1, maxDepth, counts);
            }
        }
        catch { }
    }

    private void ScanForDuplicatesAndMisplaced(string targetDir)
    {
        MisplacedGShadeDirs.Clear();
        DuplicateShaderWarnings.Clear();
        DuplicateExtraDirs.Clear();

        var roots = new List<string>();
        foreach (string d in _allSearchDirs)
        {
            if (Directory.Exists(d) && !roots.Any(r => r.Equals(d, StringComparison.OrdinalIgnoreCase)))
                roots.Add(d);
        }
        if (!string.IsNullOrWhiteSpace(targetDir) && Directory.Exists(targetDir) &&
            !roots.Any(r => r.Equals(targetDir, StringComparison.OrdinalIgnoreCase)))
        {
            roots.Add(targetDir);
        }

        var fileLocations = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var visitedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Walk(string dir, int depth)
        {
            string norm;
            try { norm = Path.GetFullPath(dir).TrimEnd('\\', '/'); }
            catch { return; }
            if (!visitedDirs.Add(norm)) return;

            try
            {
                bool hasAnyCore = false;
                foreach (string file in CoreShaderFiles)
                {
                    if (File.Exists(Path.Combine(norm, file)))
                    {
                        hasAnyCore = true;
                        if (!fileLocations.TryGetValue(file, out var list))
                        {
                            list = [];
                            fileLocations[file] = list;
                        }
                        list.Add(norm);
                    }
                }

                if (hasAnyCore && IsManagedGShadePath(norm) &&
                    !MisplacedGShadeDirs.Any(d => d.Equals(norm, StringComparison.OrdinalIgnoreCase)))
                {
                    MisplacedGShadeDirs.Add(norm);
                }

                if (depth >= 3) return;
                foreach (string sub in Directory.EnumerateDirectories(norm))
                    Walk(sub, depth + 1);
            }
            catch { }
        }

        foreach (string root in roots)
            Walk(root, 0);

        string normTarget = string.Empty;
        try { if (!string.IsNullOrWhiteSpace(targetDir)) normTarget = Path.GetFullPath(targetDir).TrimEnd('\\', '/'); } catch { }

        foreach (var kv in fileLocations)
        {
            if (kv.Value.Count > 1)
            {
                DuplicateShaderWarnings.Add($"{kv.Key} ({kv.Value.Count} copies)");
                foreach (string dir in kv.Value)
                {
                    if (!dir.Equals(normTarget, StringComparison.OrdinalIgnoreCase) &&
                        !DuplicateExtraDirs.Any(d => d.Equals(dir, StringComparison.OrdinalIgnoreCase)))
                    {
                        DuplicateExtraDirs.Add(dir);
                    }
                }
            }
        }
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

    private static string? ParsePresetDirFromIni(string iniPath, string baseDir)
    {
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
                if (!key.Equals("PresetPath", StringComparison.OrdinalIgnoreCase) &&
                    !key.Equals("CurrentPresetPath", StringComparison.OrdinalIgnoreCase))
                    continue;

                string rawVal = Environment.ExpandEnvironmentVariables(line[(eq + 1)..].Trim().Trim('"')).Trim();
                if (string.IsNullOrWhiteSpace(rawVal))
                    continue;

                string full = Path.IsPathRooted(rawVal)
                    ? Path.GetFullPath(rawVal)
                    : Path.GetFullPath(Path.Combine(baseDir, rawVal));

                if (File.Exists(full) || full.EndsWith(".ini", StringComparison.OrdinalIgnoreCase))
                    return Path.GetDirectoryName(full);
                return full;
            }
        }
        catch { }
        return null;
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
