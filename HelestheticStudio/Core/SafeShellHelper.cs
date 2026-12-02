using System.Diagnostics;

namespace HelestheticStudio;

/// <summary>
/// Safe directory launcher and filesystem helpers:
/// - ProcessStartInfo.ArgumentList (prevents explorer.exe argument injection & handles spaces)
/// - Preset filename sanitization (blocks Windows reserved device names & traversal)
/// - Directory containment checks & bounded file reads (prevents UI freezes / OOM)
/// </summary>
public static class SafeShellHelper
{
    public const long MaxPresetJsonBytes = 2L * 1024L * 1024L; // 2 MB
    public const long MaxIesFileBytes    = 4L * 1024L * 1024L; // 4 MB
    public const int  MaxIesFileLines    = 50_000;

    private static readonly HashSet<string> WindowsReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public static string SanitizePresetName(string? rawName, string fallback)
    {
        if (string.IsNullOrWhiteSpace(rawName))
            return fallback;

        var invalid = Path.GetInvalidFileNameChars();
        var chars = rawName.Trim()
            .Select(c => (invalid.Contains(c) || char.IsControl(c)) ? '_' : c)
            .ToArray();
        string safe = new string(chars).Trim().TrimEnd('.');

        if (string.IsNullOrWhiteSpace(safe) || safe == "." || safe == "..")
            return fallback;

        if (WindowsReservedNames.Contains(safe))
            safe = "_" + safe;

        if (safe.Length > 100)
            safe = safe[..100].TrimEnd('.', ' ');

        return string.IsNullOrWhiteSpace(safe) ? fallback : safe;
    }

    public static bool TryResolveContainedPath(string baseDir, string fileName, out string fullPath)
    {
        fullPath = string.Empty;
        if (string.IsNullOrWhiteSpace(baseDir) || string.IsNullOrWhiteSpace(fileName))
            return false;

        try
        {
            string baseFull = Path.GetFullPath(baseDir)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            string candidate = Path.GetFullPath(Path.Combine(baseFull, fileName));
            if (!candidate.StartsWith(baseFull, StringComparison.OrdinalIgnoreCase))
                return false;

            fullPath = candidate;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryReadBoundedText(string path, long maxBytes, out string content)
    {
        content = string.Empty;
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return false;
            var info = new FileInfo(path);
            if (info.Length > maxBytes)
                return false;
            content = File.ReadAllText(path);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryReadBoundedLines(string path, long maxBytes, int maxLines, out List<string> lines)
    {
        lines = [];
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return false;
            var info = new FileInfo(path);
            if (info.Length > maxBytes)
                return false;

            using var reader = new StreamReader(path);
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (lines.Count >= maxLines)
                    return false;
                lines.Add(line);
            }
            return true;
        }
        catch
        {
            lines.Clear();
            return false;
        }
    }

    public static bool TryOpenDirectory(string? rawPath, bool createIfMissing, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            error = "Directory path is empty.";
            return false;
        }

        string trimmed = rawPath.Trim().Trim('"');
        if (trimmed.Length == 0 || trimmed.StartsWith('/') || trimmed.StartsWith('-'))
        {
            error = "Invalid directory path.";
            return false;
        }

        // Reject control chars or URI-like schemes (e.g., shell:, http:, ms-settings:)
        foreach (char c in trimmed)
        {
            if (char.IsControl(c))
            {
                error = "Directory path contains invalid control characters.";
                return false;
            }
        }

        int colonIdx = trimmed.IndexOf(':');
        if (colonIdx >= 0 && !(colonIdx == 1 && char.IsLetter(trimmed[0])))
        {
            error = "Only local filesystem directory paths are allowed.";
            return false;
        }

        try
        {
            string fullPath = Path.GetFullPath(trimmed);
            if (!Path.IsPathRooted(fullPath))
            {
                error = "Directory path must be rooted.";
                return false;
            }

            if (createIfMissing)
            {
                Directory.CreateDirectory(fullPath);
            }
            else if (!Directory.Exists(fullPath))
            {
                error = $"Directory does not exist: {fullPath}";
                return false;
            }

            var psi = new ProcessStartInfo
            {
                FileName = "explorer.exe",
                UseShellExecute = false,
            };
            psi.ArgumentList.Add(fullPath);
            Process.Start(psi);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}
