using System.IO.MemoryMappedFiles;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace HelestheticStudio;

public enum EngineV2FeatureState : uint
{
    StandbyV1            = 0u,
    Waiting              = 1u,
    Active               = 2u,
    FallbackV1           = 3u,
    ActiveKeepUiConflict = 4u,
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct HSEngineV2ConfigV1
{
    public uint Magic;
    public uint Version;
    public uint Sequence;
    public uint FeatureFlags;
    public uint ActiveModulesMask;
    public uint CapturePassSeq;
    public fixed float CamRight[4];
    public fixed float CamUp[4];
    public fixed float CamFwd[4];
    public fixed uint Reserved[6];
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct HSRenderPassRecordV1
{
    public uint EventIndex;
    public uint RtvCount;
    public uint Flags;
    public uint DrawCount;
    public uint DsvFormat;
    public uint DsvDims;
    public ulong PsPipelineHash;
    public fixed uint RtvFormats[4];
    public fixed uint RtvDims[4];
    public fixed uint RtResourceId[4];
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct HSEngineV2StatusHeaderV1
{
    public uint Magic;
    public uint Version;
    public uint Sequence;
    public uint BridgeHeartbeat;
    public uint BridgeVersion;
    public uint PreUiState;
    public uint GBufferState;
    public uint PreTonemapState;
    public uint MotionVecState;
    public uint SwapchainWidth;
    public uint SwapchainHeight;
    public uint SwapchainFormat;
    public uint CompletedCaptureSeq;
    public uint CapturedRecordCount;
    public uint TotalBindCallsInFrame;
    public uint TotalDrawCallsInFrame;
}

/// <summary>
/// Channel 8 — Engine v2.0 Phase 0 Telemetry & 1-Frame FFXIV Render Pass Logger IPC.
/// 100% PID-scoped MMF + Lock-Free Seqlock. Zero file I/O on render thread: Bridge captures
/// 1 frame into shared memory and C# writes a human-readable diagnostic map to ConfigRoot\Diagnostics.
/// </summary>
public sealed unsafe class EngineV2BridgeIpc : IDisposable
{
    public const uint CfgMagic       = 0x48453243u; // 'HE2C'
    public const uint CfgVersion     = 2u;
    public const uint StatusMagic    = 0x48453253u; // 'HE2S'
    public const uint StatusVersion  = 1u;
    public const int  MaxPassRecords = 256;

    public const uint FeatureFlagPreUi            = 1u << 0;
    public const uint FeatureFlagGBuffer          = 1u << 1;
    public const uint FeatureFlagPreTonemap       = 1u << 2;
    public const uint FeatureFlagMotionVectors    = 1u << 3;
    public const uint FeatureFlagGBufferSecondary = 1u << 4;
    public const uint FeatureFlagHdrPostVfx       = 1u << 5;
    public const uint FeatureFlagHdrInspectHeat   = 1u << 6;
    public const uint FeatureFlagHdrInspectRaw    = 1u << 7;

    private const uint PassFlagHasDsv        = 1u << 0;
    private const uint PassFlagIsSwapchainRt = 1u << 1;
    private const uint PassFlagHasMrt3Plus   = 1u << 2;
    private const uint PassFlagHasFloatRt    = 1u << 3;
    private const uint PassFlagResMatchesSwp = 1u << 4;

    public static string ConfigIpcName { get; } = $@"Local\HelestheticEngineV2IPC_v2_{Environment.ProcessId}";
    public static string StatusIpcName { get; } = $@"Local\HelestheticEngineV2Status_v1_{Environment.ProcessId}";

    private readonly string _diagnosticsDir;
    private MemoryMappedFile? _cfgMmf;
    private MemoryMappedViewAccessor? _cfgAccessor;
    private uint _cfgSequence;
    private uint _captureReqSeq;

    private MemoryMappedFile? _statusMmf;
    private MemoryMappedViewAccessor? _statusAccessor;
    private uint _lastHeartbeat;
    private int _stalePolls = 999;
    private int _statusRetryCooldown;
    private uint _lastSavedCaptureSeq;
    private bool _capturePending;
    private long _captureDeadlineMs;

    public bool IsBridgeAlive { get; private set; }
    public uint BridgeVersion { get; private set; }
    public EngineV2FeatureState PreUiState { get; private set; }
    public EngineV2FeatureState GBufferState { get; private set; }
    public EngineV2FeatureState PreTonemapState { get; private set; }
    public EngineV2FeatureState MotionVecState { get; private set; }
    public uint SwapchainWidth { get; private set; }
    public uint SwapchainHeight { get; private set; }
    public uint SwapchainFormat { get; private set; }
    public int HdrInspectorMode { get; set; } = 0; // Runtime-only (0=Off, 1=HDR Heatmap, 2=Raw Linear HDR)

    public bool IsCapturePending => _capturePending;
    public string DiagnosticsDir => _diagnosticsDir;
    public string LastCaptureSummary { get; private set; } = string.Empty;
    public string LastCaptureFilePath { get; private set; } = string.Empty;

    public EngineV2BridgeIpc(string configRoot)
    {
        _diagnosticsDir = Path.Combine(configRoot, "Diagnostics");
        try
        {
            int cfgSize = Marshal.SizeOf<HSEngineV2ConfigV1>();
            _cfgMmf = MemoryMappedFile.CreateOrOpen(ConfigIpcName, cfgSize, MemoryMappedFileAccess.ReadWrite);
            _cfgAccessor = _cfgMmf.CreateViewAccessor(0, cfgSize, MemoryMappedFileAccess.Write);
        }
        catch
        {
            CloseConfig();
        }
    }

    public string RequestFramePassCapture()
    {
        if (!IsBridgeAlive)
            return "Bridge v1.6.0+ not detected yet — restart FFXIV once so the updated embedded bridge loads.";
        if (_capturePending)
            return "A 1-frame capture is already in progress...";

        _captureReqSeq++;
        if (_captureReqSeq == 0) _captureReqSeq = 1;
        _capturePending = true;
        _captureDeadlineMs = Environment.TickCount64 + 4000;
        LastCaptureSummary = "Waiting for next rendered FFXIV frame...";
        return LastCaptureSummary;
    }

    public void PublishConfig(uint featureFlags, uint activeModulesMask, SharedCameraTracker? cam = null)
    {
        if (_cfgAccessor == null) return;

        try
        {
            byte* ptr = null;
            _cfgAccessor.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);
            try
            {
                var dst = (HSEngineV2ConfigV1*)ptr;
                _cfgSequence++;
                if ((_cfgSequence & 1u) == 0u) _cfgSequence++;
                Volatile.Write(ref dst->Sequence, _cfgSequence);

                dst->Magic = CfgMagic;
                dst->Version = CfgVersion;
                dst->FeatureFlags = featureFlags;
                dst->ActiveModulesMask = activeModulesMask;
                dst->CapturePassSeq = _captureReqSeq;

                if (cam != null && cam.HasCamera)
                {
                    Vector3 r = cam.CamRight;
                    Vector3 u = cam.CamUp;
                    Vector3 f = cam.CamForward;
                    dst->CamRight[0] = float.IsFinite(r.X) ? r.X : 1f;
                    dst->CamRight[1] = float.IsFinite(r.Y) ? r.Y : 0f;
                    dst->CamRight[2] = float.IsFinite(r.Z) ? r.Z : 0f;
                    dst->CamRight[3] = 1f;

                    dst->CamUp[0]    = float.IsFinite(u.X) ? u.X : 0f;
                    dst->CamUp[1]    = float.IsFinite(u.Y) ? u.Y : 1f;
                    dst->CamUp[2]    = float.IsFinite(u.Z) ? u.Z : 0f;
                    dst->CamUp[3]    = 0f;

                    dst->CamFwd[0]   = float.IsFinite(f.X) ? f.X : 0f;
                    dst->CamFwd[1]   = float.IsFinite(f.Y) ? f.Y : 0f;
                    dst->CamFwd[2]   = float.IsFinite(f.Z) ? f.Z : 1f;
                    dst->CamFwd[3]   = 0f;
                }
                else
                {
                    dst->CamRight[3] = 0f;
                }

                Thread.MemoryBarrier();
                _cfgSequence++; // even
                Volatile.Write(ref dst->Sequence, _cfgSequence);
            }
            finally
            {
                _cfgAccessor.SafeMemoryMappedViewHandle.ReleasePointer();
            }
        }
        catch
        {
            // Keep plugin resilient if MMF handle is invalidated
        }
    }

    public void PollStatus()
    {
        if (_capturePending && Environment.TickCount64 > _captureDeadlineMs)
        {
            _capturePending = false;
            LastCaptureSummary = "Capture timed out (ensure FFXIV is rendering active frames and ReShade is attached).";
        }

        if (_statusAccessor == null)
        {
            IsBridgeAlive = false;
            if (_statusRetryCooldown > 0)
            {
                _statusRetryCooldown--;
                return;
            }
            _statusRetryCooldown = 60;

            try
            {
                int totalSize = Marshal.SizeOf<HSEngineV2StatusHeaderV1>() + Marshal.SizeOf<HSRenderPassRecordV1>() * MaxPassRecords;
                _statusMmf = MemoryMappedFile.OpenExisting(StatusIpcName, MemoryMappedFileRights.Read);
                _statusAccessor = _statusMmf.CreateViewAccessor(0, totalSize, MemoryMappedFileAccess.Read);
            }
            catch
            {
                CloseStatus();
                return;
            }
        }

        try
        {
            _statusAccessor.Read(0, out HSEngineV2StatusHeaderV1 hdr);
            if (hdr.Magic != StatusMagic || hdr.Version != StatusVersion)
            {
                IsBridgeAlive = false;
                return;
            }

            if (hdr.BridgeHeartbeat != _lastHeartbeat)
            {
                _lastHeartbeat = hdr.BridgeHeartbeat;
                _stalePolls = 0;
            }
            else
            {
                _stalePolls++;
            }

            IsBridgeAlive = _stalePolls < 120;
            if (!IsBridgeAlive) return;

            BridgeVersion   = hdr.BridgeVersion;
            PreUiState      = (EngineV2FeatureState)hdr.PreUiState;
            GBufferState    = (EngineV2FeatureState)hdr.GBufferState;
            PreTonemapState = (EngineV2FeatureState)hdr.PreTonemapState;
            MotionVecState  = (EngineV2FeatureState)hdr.MotionVecState;
            SwapchainWidth  = hdr.SwapchainWidth;
            SwapchainHeight = hdr.SwapchainHeight;
            SwapchainFormat = hdr.SwapchainFormat;

            // Check if a newly requested 1-frame capture has finished
            if (hdr.CompletedCaptureSeq != 0u && hdr.CompletedCaptureSeq != _lastSavedCaptureSeq)
            {
                if (TryReadAndSaveCapture(hdr.CompletedCaptureSeq))
                {
                    _lastSavedCaptureSeq = hdr.CompletedCaptureSeq;
                    _capturePending = false;
                }
            }
        }
        catch
        {
            CloseStatus();
            IsBridgeAlive = false;
        }
    }

    private bool TryReadAndSaveCapture(uint expectedSeq)
    {
        if (_statusAccessor == null) return false;

        HSEngineV2StatusHeaderV1 hdr = default;
        var records = new HSRenderPassRecordV1[MaxPassRecords];
        int count = 0;
        bool stable = false;

        byte* basePtr = null;
        _statusAccessor.SafeMemoryMappedViewHandle.AcquirePointer(ref basePtr);
        try
        {
            var hdrPtr = (HSEngineV2StatusHeaderV1*)basePtr;
            var recPtr = (HSRenderPassRecordV1*)(basePtr + Marshal.SizeOf<HSEngineV2StatusHeaderV1>());

            for (int attempt = 0; attempt < 4; attempt++)
            {
                uint seq1 = Volatile.Read(ref hdrPtr->Sequence);
                Thread.MemoryBarrier();
                if ((seq1 & 1u) != 0u)
                {
                    Thread.Yield();
                    continue;
                }

                hdr = *hdrPtr;
                if (hdr.Magic != StatusMagic || hdr.Version != StatusVersion || hdr.CompletedCaptureSeq != expectedSeq)
                    return false;

                count = (int)Math.Min(hdr.CapturedRecordCount, (uint)MaxPassRecords);
                for (int i = 0; i < count; i++)
                    records[i] = recPtr[i];

                Thread.MemoryBarrier();
                uint seq2 = Volatile.Read(ref hdrPtr->Sequence);
                if (seq1 == seq2 && (seq2 & 1u) == 0u)
                {
                    stable = true;
                    break;
                }
                Thread.Yield();
            }
        }
        finally
        {
            _statusAccessor.SafeMemoryMappedViewHandle.ReleasePointer();
        }

        if (!stable)
            return false;

        try
        {
            Directory.CreateDirectory(_diagnosticsDir);
            string fileName = $"frame_passes_{DateTime.Now:yyyyMMdd_HHmmss}.txt";
            string fullPath = Path.Combine(_diagnosticsDir, fileName);

            var sb = new StringBuilder(16384);
            sb.AppendLine("================================================================================");
            sb.AppendLine(" Helesthetic Studio v2.0 (Phase 0) — 1-Frame FFXIV Render Pass Diagnostic Map");
            sb.AppendLine("================================================================================");
            sb.AppendLine($"Captured At      : {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"Bridge Version   : {EmbeddedBridgeLoader.FormatVersion(hdr.BridgeVersion)}");
            sb.AppendLine($"SwapChain Target : {hdr.SwapchainWidth}x{hdr.SwapchainHeight} ({FormatDxgiName(hdr.SwapchainFormat)})");
            sb.AppendLine($"Captured Passes  : {count} (deduplicated) | Raw RTV Binds: {hdr.TotalBindCallsInFrame} | Draw Calls: {hdr.TotalDrawCallsInFrame}");
            sb.AppendLine();

            // Quick auto-summary of Phase 2 / Phase 3 / Phase 4 candidates
            int firstSwapchainIdx = -1;
            int mrtCount = 0;
            int hdrFloatFullResCount = 0;
            for (int i = 0; i < count; i++)
            {
                uint f = records[i].Flags;
                if (firstSwapchainIdx < 0 && (f & PassFlagIsSwapchainRt) != 0)
                    firstSwapchainIdx = i;
                if ((f & PassFlagHasMrt3Plus) != 0 && (f & PassFlagHasDsv) != 0)
                    mrtCount++;
                if ((f & PassFlagHasFloatRt) != 0 && (f & PassFlagResMatchesSwp) != 0)
                    hdrFloatFullResCount++;
            }

            sb.AppendLine("--- Engine v2.0 Candidate Summary ---");
            sb.AppendLine($"  * Phase 2 (Pre-UI) First SwapChain RT Pass Index : {(firstSwapchainIdx >= 0 ? $"#{firstSwapchainIdx}" : "Not seen (check swapchain binding)")}");
            sb.AppendLine($"  * Phase 3 (G-Buffer) MRT>=3 + DSV Passes Found   : {mrtCount}");
            sb.AppendLine($"  * Phase 4 (HDR) Full-Res Float RT Passes Found   : {hdrFloatFullResCount}");
            sb.AppendLine();
            sb.AppendLine("--- Chronological Render Passes ---");

            for (int i = 0; i < count; i++)
            {
                HSRenderPassRecordV1 r = records[i];
                var tags = new List<string>(5);
                if ((r.Flags & PassFlagIsSwapchainRt) != 0) tags.Add("SWAPCHAIN");
                if ((r.Flags & PassFlagHasMrt3Plus) != 0)   tags.Add("MRT>=3");
                if ((r.Flags & PassFlagHasFloatRt) != 0)    tags.Add("FLOAT");
                if ((r.Flags & PassFlagHasDsv) != 0)        tags.Add("DSV");
                if ((r.Flags & PassFlagResMatchesSwp) != 0) tags.Add("FULLRES");
                string tagStr = tags.Count > 0 ? $"[{string.Join(",", tags)}]" : "[-]";

                sb.Append($"#{r.EventIndex,3} | RTVs={r.RtvCount} | Draws={r.DrawCount,4} | {tagStr,-32} | PS=0x{r.PsPipelineHash:X12}");
                if ((r.Flags & PassFlagHasDsv) != 0)
                {
                    uint dw = r.DsvDims & 0xFFFFu;
                    uint dh = (r.DsvDims >> 16) & 0xFFFFu;
                    sb.Append($" | DSV={dw}x{dh} {FormatDxgiName(r.DsvFormat)}");
                }
                sb.AppendLine();

                int showRts = (int)Math.Min(r.RtvCount, 4u);
                for (int k = 0; k < showRts; k++)
                {
                    uint rw = r.RtvDims[k] & 0xFFFFu;
                    uint rh = (r.RtvDims[k] >> 16) & 0xFFFFu;
                    sb.AppendLine($"       RT{k}: {rw}x{rh} {FormatDxgiName(r.RtvFormats[k])} (ResID=0x{r.RtResourceId[k]:X8})");
                }
            }

            File.WriteAllText(fullPath, sb.ToString(), Encoding.UTF8);
            LastCaptureFilePath = fullPath;
            LastCaptureSummary = $"Saved {count} passes ({hdr.TotalDrawCallsInFrame} draws, MRT={mrtCount}, FirstUI={(firstSwapchainIdx >= 0 ? $"#{firstSwapchainIdx}" : "N/A")}) -> {fileName}";
            return true;
        }
        catch (Exception ex)
        {
            LastCaptureSummary = $"Capture read succeeded but failed to write report: {ex.Message}";
            return true;
        }
    }

    public static string FormatFeatureState(EngineV2FeatureState state) => state switch
    {
        EngineV2FeatureState.StandbyV1            => "Standby (v1.x Mode)",
        EngineV2FeatureState.Waiting              => "Waiting for 3D Scene",
        EngineV2FeatureState.Active               => "ACTIVE (Engine v2.0)",
        EngineV2FeatureState.FallbackV1           => "Fallback (v1.x Safe Mode)",
        EngineV2FeatureState.ActiveKeepUiConflict => "ACTIVE (Disable FFKeepUI/FFRestoreUI!)",
        _                                         => "Unknown",
    };

    public static string FormatDxgiName(uint fmt) => fmt switch
    {
        0  => "UNKNOWN",
        1  => "R32G32B32A32_TYPELESS",
        2  => "R32G32B32A32_FLOAT",
        9  => "R16G16B16A16_TYPELESS",
        10 => "R16G16B16A16_FLOAT",
        11 => "R16G16B16A16_UNORM",
        13 => "R16G16B16A16_SNORM",
        16 => "R32G32_FLOAT",
        23 => "R10G10B10A2_TYPELESS",
        24 => "R10G10B10A2_UNORM",
        26 => "R11G11B10_FLOAT",
        27 => "R8G8B8A8_TYPELESS",
        28 => "R8G8B8A8_UNORM",
        29 => "R8G8B8A8_UNORM_SRGB",
        31 => "R8G8B8A8_SNORM",
        33 => "R16G16_TYPELESS",
        34 => "R16G16_FLOAT",
        35 => "R16G16_UNORM",
        37 => "R16G16_SNORM",
        39 => "R32_TYPELESS",
        40 => "D32_FLOAT",
        41 => "R32_FLOAT",
        44 => "R24G8_TYPELESS",
        45 => "D24_UNORM_S8_UINT",
        48 => "R8G8_TYPELESS",
        49 => "R8G8_UNORM",
        51 => "R8G8_SNORM",
        53 => "R16_TYPELESS",
        54 => "R16_FLOAT",
        55 => "D16_UNORM",
        56 => "R16_UNORM",
        60 => "R8_TYPELESS",
        61 => "R8_UNORM",
        87 => "B8G8R8A8_UNORM",
        88 => "B8G8R8X8_UNORM",
        90 => "B8G8R8A8_TYPELESS",
        91 => "B8G8R8A8_UNORM_SRGB",
        _  => $"FMT_{fmt}",
    };

    private void CloseConfig()
    {
        try { _cfgAccessor?.Dispose(); } catch { }
        try { _cfgMmf?.Dispose(); } catch { }
        _cfgAccessor = null;
        _cfgMmf = null;
    }

    private void CloseStatus()
    {
        try { _statusAccessor?.Dispose(); } catch { }
        try { _statusMmf?.Dispose(); } catch { }
        _statusAccessor = null;
        _statusMmf = null;
    }

    public void Dispose()
    {
        PublishConfig(0u, 0u);
        CloseConfig();
        CloseStatus();
    }
}
