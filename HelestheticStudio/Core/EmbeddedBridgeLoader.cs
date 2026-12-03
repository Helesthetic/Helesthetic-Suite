using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace HelestheticStudio;

public enum BridgeHostState
{
    NotInitialized = 0,
    Ready,
    UsingLegacyManualBridge,
    NoReShade,
    NoAddonSupport,
    GShadeIncompatible,
    BundledBinaryMissing,
    LoadFailed,
}

/// <summary>
/// Loads the bundled HelestheticStudioBridge.addon64 directly from the plugin's own install directory
/// via a shadow copy in pluginConfigs\HelestheticStudio\bridge_cache\ — zero runtime downloads,
/// zero writes to FFXIV's game\ folder, and zero file locks during Dalamud reloads/updates.
/// </summary>
public sealed class EmbeddedBridgeLoader : IDisposable
{
    public const string BridgeFileName = "HelestheticStudioBridge.addon64";

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int InitBridgeDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ShutdownBridgeDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate uint GetVersionDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate uint GetBasePathDelegate(byte[] outBuf, uint bufSize);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint GetModuleHandleW(string lpModuleName);

    private readonly string _pluginDir;
    private readonly string _cacheDir;
    private nint _loadedHandle;
    private ShutdownBridgeDelegate? _shutdownFn;
    private bool _disposed;

    public BridgeHostState State { get; private set; } = BridgeHostState.NotInitialized;
    public uint EmbeddedBridgeVersion { get; private set; }
    public bool IsGShadeDetected { get; private set; }
    public bool HasLegacyManualBridge { get; private set; }
    public string LegacyManualBridgePath { get; private set; } = string.Empty;
    public string ReShadeBasePath { get; private set; } = string.Empty;
    public string DetailMessage { get; private set; } = string.Empty;

    public EmbeddedBridgeLoader(string pluginDir, string configRoot)
    {
        _pluginDir = pluginDir;
        _cacheDir  = Path.Combine(configRoot, "bridge_cache");
    }

    public void Initialize()
    {
        if (State != BridgeHostState.NotInitialized || _disposed)
            return;

        ReShadeBasePath = DetectGameDir();
        IsGShadeDetected = DetectGShade(ReShadeBasePath);
        CleanupStaleCacheFiles();

        // 1. Check if a legacy manual HelestheticStudioBridge.addon64 is already loaded (e.g. from game\)
        nint existingMod = GetModuleHandleW(BridgeFileName);
        if (existingMod != 0)
        {
            HasLegacyManualBridge = true;
            LegacyManualBridgePath = TryGetModulePath(BridgeFileName);
            uint legacyVer = 0;
            try
            {
                if (NativeLibrary.TryGetExport(existingMod, "HSBridge_GetVersion", out nint legacyVerPtr))
                {
                    var verFn = Marshal.GetDelegateForFunctionPointer<GetVersionDelegate>(legacyVerPtr);
                    legacyVer = verFn();
                }
            }
            catch { }

            State = BridgeHostState.UsingLegacyManualBridge;
            if (legacyVer < 10300u)
            {
                DetailMessage = string.IsNullOrEmpty(LegacyManualBridgePath)
                    ? "Incompatible legacy manual HelestheticStudioBridge.addon64 (< v1.3.0, lacks Channel 5 GodRays). Close FFXIV and delete it from game\\ so the embedded v1.3.0 bridge can auto-load."
                    : $"Incompatible legacy manual bridge (< v1.3.0, lacks Channel 5 GodRays) at {LegacyManualBridgePath}. Close FFXIV and delete it to switch to the auto-updating embedded v1.3.0 bridge.";
            }
            else
            {
                DetailMessage = string.IsNullOrEmpty(LegacyManualBridgePath)
                    ? $"Using manual HelestheticStudioBridge.addon64 ({FormatVersion(legacyVer)}) already loaded in FFXIV."
                    : $"Using manual bridge ({FormatVersion(legacyVer)}) at {LegacyManualBridgePath}. Delete it after closing FFXIV to switch to auto-updating embedded bridge.";
            }
            return;
        }

        // 2. Locate bundled bridge binary inside plugin install folder
        string bundledPath = Path.Combine(_pluginDir, BridgeFileName);
        if (!File.Exists(bundledPath))
        {
            State = BridgeHostState.BundledBinaryMissing;
            DetailMessage = $"Bundled {BridgeFileName} not found next to HelestheticStudio.dll.";
            return;
        }

        // 3. Copy to a unique shadow path inside pluginConfigs\HelestheticStudio\bridge_cache\
        //    (avoids locking plugin folder on reload/update and avoids %TEMP% AV heuristics)
        string shadowPath;
        try
        {
            Directory.CreateDirectory(_cacheDir);
            string ver = typeof(EmbeddedBridgeLoader).Assembly.GetName().Version?.ToString(3) ?? "1.2.0";
            string tag = Guid.NewGuid().ToString("N")[..8];
            shadowPath = Path.Combine(_cacheDir, $"hsbridge_{ver}_{tag}.addon64");
            File.Copy(bundledPath, shadowPath, overwrite: true);
        }
        catch (Exception ex)
        {
            State = BridgeHostState.LoadFailed;
            DetailMessage = $"Failed to prepare bridge cache copy: {ex.Message}";
            return;
        }

        // 4. Load native bridge DLL and invoke explicit HSBridge_Init() outside Windows Loader Lock
        try
        {
            if (!NativeLibrary.TryLoad(shadowPath, out _loadedHandle) || _loadedHandle == 0)
            {
                State = BridgeHostState.LoadFailed;
                DetailMessage = "NativeLibrary.TryLoad failed for embedded bridge.";
                return;
            }

            if (!NativeLibrary.TryGetExport(_loadedHandle, "HSBridge_Init", out nint initPtr) ||
                !NativeLibrary.TryGetExport(_loadedHandle, "HSBridge_Shutdown", out nint shutdownPtr))
            {
                State = BridgeHostState.LoadFailed;
                DetailMessage = "Embedded bridge binary is missing HSBridge_Init/Shutdown exports.";
                SafeFreeUnattachedHandle();
                return;
            }

            var initFn = Marshal.GetDelegateForFunctionPointer<InitBridgeDelegate>(initPtr);
            _shutdownFn = Marshal.GetDelegateForFunctionPointer<ShutdownBridgeDelegate>(shutdownPtr);

            if (NativeLibrary.TryGetExport(_loadedHandle, "HSBridge_GetVersion", out nint verPtr))
            {
                var verFn = Marshal.GetDelegateForFunctionPointer<GetVersionDelegate>(verPtr);
                EmbeddedBridgeVersion = verFn();
            }

            int rc = initFn();
            if (rc == 0 || rc == 3)
            {
                State = BridgeHostState.Ready;
                TryQueryReShadeBasePath();
                DetailMessage = $"Embedded Bridge {FormatVersion(EmbeddedBridgeVersion)} attached to ReShade automatically.";
            }
            else if (rc == 1)
            {
                State = IsGShadeDetected ? BridgeHostState.GShadeIncompatible : BridgeHostState.NoReShade;
                DetailMessage = IsGShadeDetected
                    ? "GShade detected without compatible ReShade 6 Add-on API. Install ReShade 6.0+ (with full add-on support)."
                    : "ReShade is not loaded in FFXIV. Install ReShade 6.0+ (with full add-on support).";
                _shutdownFn = null;
                SafeFreeUnattachedHandle();
            }
            else
            {
                State = IsGShadeDetected ? BridgeHostState.GShadeIncompatible : BridgeHostState.NoAddonSupport;
                DetailMessage = IsGShadeDetected
                    ? "GShade detected, but ReShadeRegisterAddon was rejected (add-on support disabled or API version too old)."
                    : "ReShade detected without Add-on Support (or older than ReShade 6.0 / API v10). Install ReShade 6.0+ with full add-on support.";
                _shutdownFn = null;
                SafeFreeUnattachedHandle();
            }
        }
        catch (Exception ex)
        {
            State = BridgeHostState.LoadFailed;
            DetailMessage = $"Embedded bridge initialization error: {ex.Message}";
            _shutdownFn = null;
        }
    }

    private void SafeFreeUnattachedHandle()
    {
        if (_loadedHandle == 0) return;
        try { NativeLibrary.Free(_loadedHandle); } catch { }
        _loadedHandle = 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        // Call HSBridge_Shutdown() to unregister ReShade events, drain in-flight render callbacks,
        // and unmap shared memory. Intentionally DO NOT call NativeLibrary.Free(_loadedHandle)
        // to eliminate any render-thread race while the ~30 KB inactive DLL stays safely mapped.
        try
        {
            _shutdownFn?.Invoke();
        }
        catch
        {
            // Never throw during plugin unload
        }
        _shutdownFn = null;
    }

    private void TryQueryReShadeBasePath()
    {
        if (_loadedHandle == 0) return;
        try
        {
            if (NativeLibrary.TryGetExport(_loadedHandle, "HSBridge_GetReShadeBasePath", out nint bpPtr))
            {
                var bpFn = Marshal.GetDelegateForFunctionPointer<GetBasePathDelegate>(bpPtr);
                var buf = new byte[1024];
                uint len = bpFn(buf, (uint)buf.Length);
                if (len > 0 && len < buf.Length)
                {
                    string p = Encoding.UTF8.GetString(buf, 0, (int)len).TrimEnd('\0', '\\', '/');
                    if (Directory.Exists(p))
                        ReShadeBasePath = p;
                }
            }
        }
        catch { }
    }

    private void CleanupStaleCacheFiles()
    {
        try
        {
            if (!Directory.Exists(_cacheDir)) return;
            foreach (string file in Directory.GetFiles(_cacheDir, "hsbridge_*.addon64"))
            {
                try { File.Delete(file); }
                catch { /* Still mapped from an earlier reload in this game session — cleaned on next launch */ }
            }
        }
        catch { }
    }

    private static string DetectGameDir()
    {
        try
        {
            string? procPath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(procPath))
            {
                string? dir = Path.GetDirectoryName(procPath);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    return dir;
            }
        }
        catch { }
        return AppContext.BaseDirectory;
    }

    private static bool DetectGShade(string gameDir)
    {
        try
        {
            if (!string.IsNullOrEmpty(gameDir))
            {
                if (File.Exists(Path.Combine(gameDir, "GShade.ini")) ||
                    Directory.Exists(Path.Combine(gameDir, "gshade-shaders")))
                    return true;
            }

            using var proc = Process.GetCurrentProcess();
            foreach (ProcessModule mod in proc.Modules)
            {
                if (mod.ModuleName != null && mod.ModuleName.Contains("gshade", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch { }
        return false;
    }

    private static string TryGetModulePath(string moduleName)
    {
        try
        {
            using var proc = Process.GetCurrentProcess();
            foreach (ProcessModule mod in proc.Modules)
            {
                if (string.Equals(mod.ModuleName, moduleName, StringComparison.OrdinalIgnoreCase))
                    return mod.FileName ?? string.Empty;
            }
        }
        catch { }
        return string.Empty;
    }

    public static string FormatVersion(uint ver)
    {
        if (ver == 0) return "unknown";
        uint major = ver / 10000u;
        uint minor = (ver / 100u) % 100u;
        uint patch = ver % 100u;
        return $"v{major}.{minor}.{patch}";
    }
}
