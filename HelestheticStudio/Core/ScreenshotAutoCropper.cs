using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace HelestheticStudio;

/// <summary>
/// Zero-dependency, lossless Windows GDI+ Auto-Rotate & Auto-Crop processor for Vertical Previewer screenshots.
/// Watches the ReShade / GShade screenshot folder only while Vertical Previewer + Auto-Crop is active,
/// waits cleanly until 4K/8K PNG writes finish, rotates (+90 CW / -90 CCW) and crops pixel-exact to the
/// active Vertical Previewer aspect ratio & offset on a background thread (0% game FPS hit).
/// </summary>
public sealed class ScreenshotAutoCropper : IDisposable
{
    private const int Rotate90FlipNone  = 1; // +90 deg CW
    private const int Rotate270FlipNone = 3; // -90 deg CCW
    private const int PixelFormat24bppRgb  = 0x21808;
    private const int PixelFormat32bppArgb = 0x26200A;

    // Built-in Windows GDI+ lossless PNG encoder CLSID
    private static readonly Guid PngEncoderClsid = new("557CF406-1A04-11D3-9A73-0000F81EF32E");

    [StructLayout(LayoutKind.Sequential)]
    private struct GdiplusStartupInput
    {
        public uint GdiplusVersion;
        public nint DebugEventCallback;
        [MarshalAs(UnmanagedType.Bool)]
        public bool SuppressBackgroundThread;
        [MarshalAs(UnmanagedType.Bool)]
        public bool SuppressExternalCodecs;
    }

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdiplusStartup(out nint token, ref GdiplusStartupInput input, nint output);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern void GdiplusShutdown(nint token);

    [DllImport("gdiplus.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int GdipCreateBitmapFromFile(string filename, out nint bitmap);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipImageRotateFlip(nint image, int rotateFlipType);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipGetImageWidth(nint image, out uint width);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipGetImageHeight(nint image, out uint height);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipGetImagePixelFormat(nint image, out int format);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipCloneBitmapAreaI(int x, int y, int width, int height, int format, nint srcBitmap, out nint dstBitmap);

    [DllImport("gdiplus.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int GdipSaveImageToFile(nint image, string filename, ref Guid clsidEncoder, nint encoderParams);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipDisposeImage(nint image);

    private readonly object _watcherLock = new();
    private readonly ConcurrentDictionary<string, long> _recentFiles = new(StringComparer.OrdinalIgnoreCase);

    private FileSystemWatcher? _watcher;
    private string _activeWatchDir = string.Empty;
    private nint _gdipToken;
    private bool _gdipReady;
    private bool _disposed;

    // Live capture snapshot updated cheaply on main thread
    private volatile bool _armed;
    private volatile bool _overwriteOriginal;
    private volatile int _rotMode;        // 0 = Crop Only, 1 = +90 CW, 2 = -90 CCW
    private volatile float _targetAspect; // 0 = Native rotated 9:16 (no crop), >0 = exact W/H
    private volatile float _offsetX;      // [-1..1], applied in 0-deg Crop Only mode

    public string DetectedScreenshotDir { get; private set; } = string.Empty;
    public string DetectedSource { get; private set; } = "Not detected";
    public string ActiveWatchDir => _activeWatchDir;
    public bool IsWatching => _watcher != null && _armed;
    public string LastStatus { get; private set; } = string.Empty;
    public bool LastStatusIsError { get; private set; }
    public string LastOutputDir { get; private set; } = string.Empty;
    public int ProcessedCount { get; private set; }

    public ScreenshotAutoCropper(string reshadeBasePath)
    {
        try
        {
            var input = new GdiplusStartupInput { GdiplusVersion = 1 };
            if (GdiplusStartup(out _gdipToken, ref input, 0) == 0 && _gdipToken != 0)
                _gdipReady = true;
        }
        catch
        {
            _gdipReady = false;
        }

        DetectScreenshotDir(reshadeBasePath);
    }

    public void DetectScreenshotDir(string reshadeBasePath)
    {
        DetectedScreenshotDir = string.Empty;
        DetectedSource = "Not detected — enter folder manually";

        if (!string.IsNullOrWhiteSpace(reshadeBasePath) && Directory.Exists(reshadeBasePath))
        {
            string[] iniNames = ["GShade.ini", "ReShade.ini"];
            foreach (string iniName in iniNames)
            {
                string iniPath = Path.Combine(reshadeBasePath, iniName);
                if (!File.Exists(iniPath))
                    continue;

                try
                {
                    bool inScreenshot = false;
                    foreach (string rawLine in File.ReadLines(iniPath))
                    {
                        string line = rawLine.Trim();
                        if (line.Length == 0 || line[0] == ';' || line[0] == '#')
                            continue;

                        if (line[0] == '[' && line[^1] == ']')
                        {
                            inScreenshot = line.Equals("[SCREENSHOT]", StringComparison.OrdinalIgnoreCase);
                            continue;
                        }

                        if (!inScreenshot || !line.StartsWith("SavePath=", StringComparison.OrdinalIgnoreCase))
                            continue;

                        string raw = line["SavePath=".Length..].Trim().Trim('"');
                        string resolved = ResolveSavePath(raw, reshadeBasePath);
                        if (!string.IsNullOrWhiteSpace(resolved) && Directory.Exists(resolved))
                        {
                            DetectedScreenshotDir = resolved;
                            DetectedSource = $"Auto-detected from {iniName} ([SCREENSHOT])";
                            return;
                        }
                    }
                }
                catch { }
            }

            // ReShade defaults to its base directory if SavePath is omitted
            DetectedScreenshotDir = reshadeBasePath;
            DetectedSource = "ReShade base folder (default SavePath)";
            return;
        }

        // Fallback: FFXIV Documents screenshots folder
        try
        {
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string ffxivShots = Path.Combine(docs, "My Games", "FINAL FANTASY XIV - A Realm Reborn", "screenshots");
            if (Directory.Exists(ffxivShots))
            {
                DetectedScreenshotDir = ffxivShots;
                DetectedSource = "FFXIV default screenshots folder";
            }
        }
        catch { }
    }

    public string ResolveEffectiveWatchDir(StudioConfig cfg)
    {
        if (!string.IsNullOrWhiteSpace(cfg.VerticalPreviewScreenshotDir))
            return cfg.VerticalPreviewScreenshotDir.Trim();
        return DetectedScreenshotDir;
    }

    public void SyncState(
        bool shouldWatch,
        string watchDir,
        bool overwriteOriginal,
        int rotMode,
        float targetAspect,
        float offsetX)
    {
        if (_disposed)
            return;

        _armed             = shouldWatch && _gdipReady;
        _overwriteOriginal = overwriteOriginal;
        _rotMode           = Math.Clamp(rotMode, 0, 2);
        _targetAspect      = targetAspect;
        _offsetX           = Math.Clamp(offsetX, -1f, 1f);

        string normalized = shouldWatch && !string.IsNullOrWhiteSpace(watchDir) ? watchDir.Trim() : string.Empty;
        if (!string.Equals(normalized, _activeWatchDir, StringComparison.OrdinalIgnoreCase))
            ReconfigureWatcher(normalized);
    }

    private void ReconfigureWatcher(string targetDir)
    {
        lock (_watcherLock)
        {
            if (_watcher != null)
            {
                try
                {
                    _watcher.EnableRaisingEvents = false;
                    _watcher.Created -= OnScreenshotFileEvent;
                    _watcher.Renamed -= OnScreenshotRenamedEvent;
                    _watcher.Dispose();
                }
                catch { }
                _watcher = null;
            }

            _activeWatchDir = string.Empty;

            if (_disposed || !_gdipReady || string.IsNullOrWhiteSpace(targetDir) || !Directory.Exists(targetDir))
                return;

            try
            {
                var w = new FileSystemWatcher(targetDir)
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.CreationTime | NotifyFilters.Size,
                    InternalBufferSize = 32768,
                };
                w.Created += OnScreenshotFileEvent;
                w.Renamed += OnScreenshotRenamedEvent;
                w.EnableRaisingEvents = true;

                _watcher = w;
                _activeWatchDir = targetDir;
            }
            catch (Exception ex)
            {
                LastStatus = $"Watcher error: {ex.Message}";
                LastStatusIsError = true;
            }
        }
    }

    private void OnScreenshotFileEvent(object sender, FileSystemEventArgs e)
    {
        TryQueueFile(e.FullPath);
    }

    private void OnScreenshotRenamedEvent(object sender, RenamedEventArgs e)
    {
        TryQueueFile(e.FullPath);
    }

    private void TryQueueFile(string fullPath)
    {
        if (_disposed || !_armed || string.IsNullOrWhiteSpace(fullPath))
            return;

        string ext = Path.GetExtension(fullPath);
        if (!ext.Equals(".png", StringComparison.OrdinalIgnoreCase) &&
            !ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase) &&
            !ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) &&
            !ext.Equals(".bmp", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        string fileName = Path.GetFileName(fullPath);
        if (fileName.StartsWith(".hs_tmp_", StringComparison.OrdinalIgnoreCase))
            return;

        long nowMs = Environment.TickCount64;
        if (_recentFiles.TryGetValue(fullPath, out long lastMs) && nowMs - lastMs < 5000)
            return;

        // Prune old entries occasionally
        if (_recentFiles.Count > 64)
        {
            foreach (var kv in _recentFiles)
            {
                if (nowMs - kv.Value > 10000)
                    _recentFiles.TryRemove(kv.Key, out _);
            }
        }

        _recentFiles[fullPath] = nowMs;

        // Snapshot current Vertical Previewer parameters at exact screenshot moment
        int rotMode       = _rotMode;
        float aspect      = _targetAspect;
        float offsetX     = _offsetX;
        bool overwrite    = _overwriteOriginal;

        _ = Task.Run(() => ProcessScreenshotWorker(fullPath, rotMode, aspect, offsetX, overwrite));
    }

    private void ProcessScreenshotWorker(string srcPath, int rotMode, float targetAspect, float offsetX, bool overwrite)
    {
        if (_disposed || !_gdipReady)
            return;

        // Wait until ReShade / FFXIV finishes flushing the 4K/8K screenshot file
        if (!WaitForFileReady(srcPath, maxWaitMs: 5000))
        {
            LastStatus = $"Skipped {Path.GetFileName(srcPath)} (file busy/locked).";
            LastStatusIsError = true;
            return;
        }

        if (_disposed)
            return;

        nint srcBmp = 0;
        nint cropBmp = 0;
        string tempOut = string.Empty;

        try
        {
            int st = GdipCreateBitmapFromFile(srcPath, out srcBmp);
            if (st != 0 || srcBmp == 0)
            {
                LastStatus = $"Failed to open {Path.GetFileName(srcPath)} (GDI+ {st}).";
                LastStatusIsError = true;
                return;
            }

            // 1. Exact lossless 90-degree rotation matching Helesthetic_VerticalPreview.fx
            if (rotMode == 1)
                GdipImageRotateFlip(srcBmp, Rotate90FlipNone);
            else if (rotMode == 2)
                GdipImageRotateFlip(srcBmp, Rotate270FlipNone);

            if (GdipGetImageWidth(srcBmp, out uint wU) != 0 || GdipGetImageHeight(srcBmp, out uint hU) != 0 || wU < 16 || hU < 16)
            {
                LastStatus = $"Invalid dimensions on {Path.GetFileName(srcPath)}.";
                LastStatusIsError = true;
                return;
            }

            int curW = (int)wU;
            int curH = (int)hU;
            float curAspect = (float)curW / curH;

            // 2. Pixel-exact crop matching Helesthetic_VerticalPreview.fx (center crop when rotated, offsetX when 0-deg)
            int cropX = 0, cropY = 0, cropW = curW, cropH = curH;
            if (targetAspect > 0.05f && MathF.Abs(targetAspect - curAspect) > 0.002f)
            {
                if (targetAspect > curAspect)
                {
                    // Wider than current (e.g. 4:5 or 1:1 from rotated 9:16) -> crop height symmetrically
                    cropW = curW;
                    cropH = Math.Clamp((int)MathF.Round(curW / targetAspect), 16, curH);
                    cropX = 0;
                    cropY = (curH - cropH) / 2;
                }
                else
                {
                    // Narrower than current (e.g. 9:16 or 4:5 from 0-deg 16:9) -> crop width
                    cropH = curH;
                    cropW = Math.Clamp((int)MathF.Round(curH * targetAspect), 16, curW);
                    float normPos = (rotMode == 0) ? (0.5f + 0.5f * offsetX) : 0.5f;
                    cropX = Math.Clamp((int)MathF.Round((curW - cropW) * normPos), 0, curW - cropW);
                    cropY = 0;
                }
            }

            // Skip work if neither rotation nor crop was needed
            bool needsCrop = (cropX != 0 || cropY != 0 || cropW != curW || cropH != curH);
            if (rotMode == 0 && !needsCrop)
                return;

            nint bmpToSave = srcBmp;
            if (needsCrop)
            {
                if (GdipGetImagePixelFormat(srcBmp, out int pxFmt) != 0 || pxFmt == 0)
                    pxFmt = PixelFormat24bppRgb;
                if (pxFmt != PixelFormat24bppRgb && pxFmt != PixelFormat32bppArgb)
                    pxFmt = PixelFormat32bppArgb;

                st = GdipCloneBitmapAreaI(cropX, cropY, cropW, cropH, pxFmt, srcBmp, out cropBmp);
                if (st != 0 || cropBmp == 0)
                {
                    LastStatus = $"Crop failed on {Path.GetFileName(srcPath)} (GDI+ {st}).";
                    LastStatusIsError = true;
                    return;
                }
                bmpToSave = cropBmp;
            }

            string dir = Path.GetDirectoryName(srcPath) ?? _activeWatchDir;
            string stem = Path.GetFileNameWithoutExtension(srcPath);
            string outDir = overwrite ? dir : Path.Combine(dir, "Cropped");
            Directory.CreateDirectory(outDir);

            string finalPath = overwrite
                ? Path.ChangeExtension(srcPath, ".png")
                : Path.Combine(outDir, $"{stem}.png");
            tempOut = Path.Combine(outDir, $".hs_tmp_{Guid.NewGuid():N}.png");

            Guid pngClsid = PngEncoderClsid;
            st = GdipSaveImageToFile(bmpToSave, tempOut, ref pngClsid, 0);

            // Release GDI+ bitmaps BEFORE moving/overwriting the source file so file locks are freed!
            if (cropBmp != 0) { GdipDisposeImage(cropBmp); cropBmp = 0; }
            if (srcBmp != 0)  { GdipDisposeImage(srcBmp);  srcBmp  = 0; }

            if (st != 0 || !File.Exists(tempOut))
            {
                TryDeleteFile(tempOut);
                LastStatus = $"Save failed on {Path.GetFileName(srcPath)} (GDI+ {st}).";
                LastStatusIsError = true;
                return;
            }

            _recentFiles[finalPath] = Environment.TickCount64;
            File.Move(tempOut, finalPath, overwrite: true);
            tempOut = string.Empty;

            // If overwriting a non-PNG (e.g. .jpg/.bmp) with lossless .png, remove old non-PNG safely
            if (overwrite && !string.Equals(srcPath, finalPath, StringComparison.OrdinalIgnoreCase))
                TryDeleteFile(srcPath);

            ProcessedCount++;
            LastOutputDir = outDir;
            LastStatusIsError = false;
            string rotTag = rotMode == 1 ? "+90°" : (rotMode == 2 ? "-90°" : "Crop");
            LastStatus = $"Saved {rotTag} {cropW}x{cropH} -> {(overwrite ? Path.GetFileName(finalPath) : $"Cropped\\{Path.GetFileName(finalPath)}")}";
        }
        catch (Exception ex)
        {
            LastStatus = $"Auto-crop error: {ex.Message}";
            LastStatusIsError = true;
        }
        finally
        {
            if (cropBmp != 0) { try { GdipDisposeImage(cropBmp); } catch { } }
            if (srcBmp != 0)  { try { GdipDisposeImage(srcBmp); }  catch { } }
            if (!string.IsNullOrEmpty(tempOut))
                TryDeleteFile(tempOut);
        }
    }

    private bool WaitForFileReady(string path, int maxWaitMs)
    {
        long deadline = Environment.TickCount64 + maxWaitMs;
        long prevLen = -1;
        int stableCount = 0;

        while (!_disposed && Environment.TickCount64 < deadline)
        {
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists)
                    return false;

                long len = fi.Length;
                if (len > 0)
                {
                    using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
                    if (len == prevLen)
                    {
                        if (++stableCount >= 2)
                            return true;
                    }
                    else
                    {
                        prevLen = len;
                        stableCount = 1;
                    }
                }
            }
            catch
            {
                stableCount = 0;
            }

            Thread.Sleep(120);
        }

        return false;
    }

    private static string ResolveSavePath(string raw, string basePath)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw == "." || raw == @".\")
            return basePath;

        string expanded = Environment.ExpandEnvironmentVariables(raw);
        if (Path.IsPathRooted(expanded))
            return Path.GetFullPath(expanded);

        return Path.GetFullPath(Path.Combine(basePath, expanded));
    }

    private static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _armed = false;
        ReconfigureWatcher(string.Empty);

        if (_gdipReady && _gdipToken != 0)
        {
            try { GdiplusShutdown(_gdipToken); } catch { }
            _gdipToken = 0;
            _gdipReady = false;
        }
    }
}
