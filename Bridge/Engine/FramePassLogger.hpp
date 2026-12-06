#pragma once

#include <atomic>
#include <cstdint>
#include <cstring>
#include <mutex>

#include "../Core/BridgeCommon.hpp"
#include "EngineV2Types.hpp"

// ============================================================================
//  ENGINE v2.0 — CHANNEL 8 SHM & ZERO-OVERHEAD 1-FRAME RENDER PASS LOGGER
// ============================================================================
static HANDLE                    g_e2CfgHandle   = nullptr;
static const HSEngineV2ConfigV1 *g_e2CfgView     = nullptr;
static HANDLE                    g_e2StHandle    = nullptr;
static HSEngineV2StatusV1       *g_e2StView      = nullptr;
static uint32_t                  g_e2Heartbeat   = 0;
static uint32_t                  g_e2StatusSeq   = 0;

static bool                      g_e2HasInitReq  = false;
static uint32_t                  g_e2LastCapReq  = 0;
static uint32_t                  g_e2PendingSeq  = 0;

// 0 = Idle (zero overhead), 1 = Recording current frame
static std::atomic<int>          g_e2CaptureState{ 0 };
static std::mutex                g_e2CaptureMutex;

// Backbuffer handles & swapchain metadata captured at start of recording frame
static constexpr uint32_t        HSE2_MAX_BACKBUFFERS = 8u;
static uint64_t                  g_e2Backbuffers[HSE2_MAX_BACKBUFFERS] = {};
static uint32_t                  g_e2BackbufferCount = 0;
static uint32_t                  g_e2SwpWidth        = 0;
static uint32_t                  g_e2SwpHeight       = 0;
static uint32_t                  g_e2SwpFormat       = 0;

// In-flight single-frame capture buffer (only touched while g_e2CaptureState == 1)
static HSRenderPassRecordV1      g_e2CapRecords[HSE2_MAX_PASS_RECORDS] = {};
static uint32_t                  g_e2CapCount        = 0;
static uint32_t                  g_e2CapTotalBinds   = 0;
static uint32_t                  g_e2CapTotalDraws   = 0;
static uint64_t                  g_e2LastPsHandle    = 0;
static uint64_t                  g_e2LastDsvRes      = 0;
static uint64_t                  g_e2LastRtvRes[4]   = {};
static uint32_t                  g_e2LastRtvCount    = 0xFFFFFFFFu;

static inline uint32_t PackDims16(uint32_t w, uint32_t h)
{
    const uint32_t cw = (w > 0xFFFFu) ? 0xFFFFu : w;
    const uint32_t ch = (h > 0xFFFFu) ? 0xFFFFu : h;
    return cw | (ch << 16);
}

static inline uint32_t FoldHandle32(uint64_t h)
{
    if (h == 0) return 0u;
    // SplitMix64-style fold for deterministic short resource IDs within one frame
    uint64_t x = h ^ (h >> 30);
    x *= 0xbf58476d1ce4e5b9ULL;
    x ^= (x >> 27);
    x *= 0x94d049bb133111ebULL;
    x ^= (x >> 31);
    return static_cast<uint32_t>(x & 0xFFFFFFFFu);
}

static inline bool IsFloatFormat(format fmt)
{
    switch (fmt)
    {
    case format::r16_float:
    case format::r16g16_float:
    case format::r16g16b16a16_float:
    case format::r32_float:
    case format::r32g32_float:
    case format::r32g32b32_float:
    case format::r32g32b32a32_float:
    case format::r11g11b10_float:
        return true;
    default:
        return false;
    }
}

static bool IsKnownSwapchainBackbuffer(uint64_t resHandle)
{
    if (resHandle == 0) return false;
    for (uint32_t i = 0; i < g_e2BackbufferCount; ++i)
    {
        if (g_e2Backbuffers[i] == resHandle)
            return true;
    }
    return false;
}

static bool TryOpenEngineV2ConfigMemory()
{
    if (g_e2CfgView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HSE2_CFG_PREFIX);
    g_e2CfgHandle = OpenFileMappingW(FILE_MAP_READ, FALSE, mapName);
    if (g_e2CfgHandle == nullptr)
        return false;

    void *ptr = MapViewOfFile(g_e2CfgHandle, FILE_MAP_READ, 0, 0, sizeof(HSEngineV2ConfigV1));
    if (ptr == nullptr)
    {
        CloseHandle(g_e2CfgHandle);
        g_e2CfgHandle = nullptr;
        return false;
    }

    g_e2CfgView = static_cast<const HSEngineV2ConfigV1 *>(ptr);
    return true;
}

static void CloseEngineV2ConfigMemory()
{
    if (g_e2CfgView != nullptr) { UnmapViewOfFile(g_e2CfgView); g_e2CfgView = nullptr; }
    if (g_e2CfgHandle != nullptr) { CloseHandle(g_e2CfgHandle); g_e2CfgHandle = nullptr; }
}

static bool TryOpenEngineV2StatusMemory()
{
    if (g_e2StView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HSE2_ST_PREFIX);
    g_e2StHandle = CreateFileMappingW(
        INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE,
        0, static_cast<DWORD>(sizeof(HSEngineV2StatusV1)), mapName);
    if (g_e2StHandle == nullptr)
        return false;

    void *ptr = MapViewOfFile(g_e2StHandle, FILE_MAP_WRITE, 0, 0, sizeof(HSEngineV2StatusV1));
    if (ptr == nullptr)
    {
        CloseHandle(g_e2StHandle);
        g_e2StHandle = nullptr;
        return false;
    }

    g_e2StView = static_cast<HSEngineV2StatusV1 *>(ptr);
    std::memset(g_e2StView, 0, sizeof(HSEngineV2StatusV1));
    return true;
}

static void CloseEngineV2StatusMemory()
{
    if (g_e2StView != nullptr)
    {
        std::memset(g_e2StView, 0, sizeof(HSEngineV2StatusV1));
        UnmapViewOfFile(g_e2StView);
        g_e2StView = nullptr;
    }
    if (g_e2StHandle != nullptr) { CloseHandle(g_e2StHandle); g_e2StHandle = nullptr; }
}

static void ResetEngineV2State()
{
    g_e2CaptureState.store(0, std::memory_order_release);
    std::lock_guard<std::mutex> lock(g_e2CaptureMutex);
    g_e2HasInitReq = false;
    g_e2LastCapReq = 0;
    g_e2PendingSeq = 0;
    g_e2CapCount = 0;
    g_e2CapTotalBinds = 0;
    g_e2CapTotalDraws = 0;
    g_e2BackbufferCount = 0;
    g_e2LastPsHandle = 0;
    g_e2LastDsvRes = 0;
    g_e2LastRtvCount = 0xFFFFFFFFu;
    std::memset(g_e2LastRtvRes, 0, sizeof(g_e2LastRtvRes));
}

// ============================================================================
//  D3D11 / RESHADE EVENT CALLBACKS (ZERO-OVERHEAD WHEN IDLE)
// ============================================================================
static void OnEngineV2BindPipeline(command_list *, pipeline_stage stages, pipeline pipe)
{
    if (g_e2InReShadeRender || g_e2CaptureState.load(std::memory_order_relaxed) != 1)
        return;

    CallbackGuard guard;
    if (!guard.entered) return;

    const uint32_t stageBits = static_cast<uint32_t>(stages);
    const uint32_t psBit     = static_cast<uint32_t>(pipeline_stage::pixel_shader);
    if ((stageBits & psBit) != 0u)
    {
        std::lock_guard<std::mutex> lock(g_e2CaptureMutex);
        g_e2LastPsHandle = pipe.handle;
        if (g_e2CapCount > 0 && g_e2CapRecords[g_e2CapCount - 1u].psPipelineHash == 0)
            g_e2CapRecords[g_e2CapCount - 1u].psPipelineHash = pipe.handle;
    }
}

static bool OnEngineV2Draw(command_list *, uint32_t, uint32_t, uint32_t, uint32_t)
{
    if (g_e2InReShadeRender)
        return false;

    const bool puiOn = g_puiEnabled.load(std::memory_order_relaxed);
    const bool gbOn  = g_gbEnabled.load(std::memory_order_relaxed);
    const bool hdrOn = g_hdrEnabled.load(std::memory_order_relaxed);
    const bool capOn = (g_e2CaptureState.load(std::memory_order_relaxed) == 1);
    if (!puiOn && !gbOn && !hdrOn && !capOn)
        return false;

    CallbackGuard guard;
    if (!guard.entered) return false;

    if (gbOn)
        NotifyGBufferDraw();
    if (hdrOn)
        NotifyHdrDraw();
    if (puiOn)
        NotifyPreUiDraw();

    if (capOn)
    {
        std::lock_guard<std::mutex> lock(g_e2CaptureMutex);
        ++g_e2CapTotalDraws;
        if (g_e2CapCount > 0)
        {
            auto &rec = g_e2CapRecords[g_e2CapCount - 1u];
            ++rec.drawCount;
            if (rec.psPipelineHash == 0 && g_e2LastPsHandle != 0)
                rec.psPipelineHash = g_e2LastPsHandle;
        }
    }
    return false;
}

static bool OnEngineV2DrawIndexed(command_list *, uint32_t, uint32_t, uint32_t, int32_t, uint32_t)
{
    if (g_e2InReShadeRender)
        return false;

    const bool puiOn = g_puiEnabled.load(std::memory_order_relaxed);
    const bool gbOn  = g_gbEnabled.load(std::memory_order_relaxed);
    const bool hdrOn = g_hdrEnabled.load(std::memory_order_relaxed);
    const bool capOn = (g_e2CaptureState.load(std::memory_order_relaxed) == 1);
    if (!puiOn && !gbOn && !hdrOn && !capOn)
        return false;

    CallbackGuard guard;
    if (!guard.entered) return false;

    if (gbOn)
        NotifyGBufferDraw();
    if (hdrOn)
        NotifyHdrDraw();
    if (puiOn)
        NotifyPreUiDraw();

    if (capOn)
    {
        std::lock_guard<std::mutex> lock(g_e2CaptureMutex);
        ++g_e2CapTotalDraws;
        if (g_e2CapCount > 0)
        {
            auto &rec = g_e2CapRecords[g_e2CapCount - 1u];
            ++rec.drawCount;
            if (rec.psPipelineHash == 0 && g_e2LastPsHandle != 0)
                rec.psPipelineHash = g_e2LastPsHandle;
        }
    }
    return false;
}

static void OnEngineV2BindRenderTargets(
    command_list *cmd_list, uint32_t count, const resource_view *rtvs, resource_view dsv)
{
    if (g_e2InReShadeRender)
        return;

    const bool puiOn = g_puiEnabled.load(std::memory_order_relaxed);
    const bool gbOn  = g_gbEnabled.load(std::memory_order_relaxed);
    const bool hdrOn = g_hdrEnabled.load(std::memory_order_relaxed);
    const bool capOn = (g_e2CaptureState.load(std::memory_order_relaxed) == 1);
    if (!puiOn && !gbOn && !hdrOn && !capOn)
        return;

    CallbackGuard guard;
    if (!guard.entered || cmd_list == nullptr) return;

    if (gbOn)
        ProcessGBufferBindRenderTargets(cmd_list, count, rtvs, dsv);
    if (hdrOn)
        ProcessHdrBindRenderTargets(cmd_list, count, rtvs, dsv);
    if (puiOn)
        ProcessPreUiBindRenderTargets(cmd_list, count, rtvs, dsv);

    if (!capOn)
        return;

    device *dev = cmd_list->get_device();
    if (dev == nullptr) return;

    // Resolve underlying resources & descriptors outside/inside lock
    uint64_t rtvRes[4] = {};
    uint32_t rtvFmt[4] = {};
    uint32_t rtvDim[4] = {};
    uint32_t flags     = 0;

    const uint32_t inspectCount = (count < 4u) ? count : 4u;
    if (count >= 3u)
        flags |= HSE2_PASS_FLAG_HAS_MRT3_PLUS;

    for (uint32_t i = 0; i < inspectCount; ++i)
    {
        if (rtvs == nullptr || rtvs[i].handle == 0)
            continue;

        const resource res = dev->get_resource_from_view(rtvs[i]);
        rtvRes[i] = res.handle;

        if (res.handle != 0)
        {
            const resource_desc rdesc = dev->get_resource_desc(res);
            const resource_view_desc vdesc = dev->get_resource_view_desc(rtvs[i]);
            const format effFmt = (vdesc.format != format::unknown) ? vdesc.format : rdesc.texture.format;
            rtvFmt[i] = static_cast<uint32_t>(effFmt);
            if (rdesc.type == resource_type::texture_2d || rdesc.type == resource_type::surface)
            {
                rtvDim[i] = PackDims16(rdesc.texture.width, rdesc.texture.height);
                if (g_e2SwpWidth > 0 && rdesc.texture.width == g_e2SwpWidth && rdesc.texture.height == g_e2SwpHeight)
                    flags |= HSE2_PASS_FLAG_RES_MATCHES_SWP;
            }
            if (IsFloatFormat(effFmt))
                flags |= HSE2_PASS_FLAG_HAS_FLOAT_RT;
            if (IsKnownSwapchainBackbuffer(res.handle))
                flags |= HSE2_PASS_FLAG_IS_SWAPCHAIN_RT;
        }
    }

    uint64_t dsvRes = 0;
    uint32_t dsvFmt = 0;
    uint32_t dsvDim = 0;
    if (dsv.handle != 0)
    {
        flags |= HSE2_PASS_FLAG_HAS_DSV;
        const resource res = dev->get_resource_from_view(dsv);
        dsvRes = res.handle;
        if (res.handle != 0)
        {
            const resource_desc rdesc = dev->get_resource_desc(res);
            const resource_view_desc vdesc = dev->get_resource_view_desc(dsv);
            const format effFmt = (vdesc.format != format::unknown) ? vdesc.format : rdesc.texture.format;
            dsvFmt = static_cast<uint32_t>(effFmt);
            if (rdesc.type == resource_type::texture_2d || rdesc.type == resource_type::surface)
                dsvDim = PackDims16(rdesc.texture.width, rdesc.texture.height);
        }
    }

    std::lock_guard<std::mutex> lock(g_e2CaptureMutex);
    if (g_e2CaptureState.load(std::memory_order_relaxed) != 1)
        return;

    ++g_e2CapTotalBinds;

    // Deduplicate consecutive identical RTV/DSV bindings so 2,000 draws collapse into clean passes
    const bool sameAsPrev =
        (g_e2CapCount > 0) &&
        (count == g_e2LastRtvCount) &&
        (dsvRes == g_e2LastDsvRes) &&
        (rtvRes[0] == g_e2LastRtvRes[0]) &&
        (rtvRes[1] == g_e2LastRtvRes[1]) &&
        (rtvRes[2] == g_e2LastRtvRes[2]) &&
        (rtvRes[3] == g_e2LastRtvRes[3]);

    if (sameAsPrev)
        return;

    g_e2LastRtvCount = count;
    g_e2LastDsvRes   = dsvRes;
    for (uint32_t i = 0; i < 4u; ++i)
        g_e2LastRtvRes[i] = rtvRes[i];

    if (g_e2CapCount >= HSE2_MAX_PASS_RECORDS)
        return;

    HSRenderPassRecordV1 &rec = g_e2CapRecords[g_e2CapCount];
    std::memset(&rec, 0, sizeof(rec));
    rec.eventIndex     = g_e2CapCount;
    rec.rtvCount       = count;
    rec.flags          = flags;
    rec.drawCount      = 0;
    rec.dsvFormat      = dsvFmt;
    rec.dsvDims        = dsvDim;
    rec.psPipelineHash = g_e2LastPsHandle;
    for (uint32_t i = 0; i < 4u; ++i)
    {
        rec.rtvFormats[i]   = rtvFmt[i];
        rec.rtvDims[i]      = rtvDim[i];
        rec.rtResourceId[i] = FoldHandle32(rtvRes[i]);
    }
    ++g_e2CapCount;
}

// ============================================================================
//  PRESENT-TIME ORCHESTRATION FOR CHANNEL 8 (CAPTURE FINISH + HEARTBEAT)
// ============================================================================
static void UpdateEngineV2OnPresent(effect_runtime *runtime, uint32_t presentTick)
{
    if (runtime == nullptr) return;

    if (g_e2CfgView == nullptr && (presentTick % 30u) == 5u)
        TryOpenEngineV2ConfigMemory();
    if (g_e2StView == nullptr && (presentTick % 30u) == 6u)
        TryOpenEngineV2StatusMemory();

    // Refresh current swapchain dimensions/format cheaply
    device *dev = runtime->get_device();
    if (dev != nullptr)
    {
        const resource bb = runtime->get_current_back_buffer();
        if (bb.handle != 0)
        {
            const resource_desc bd = dev->get_resource_desc(bb);
            if (bd.type == resource_type::texture_2d || bd.type == resource_type::surface)
            {
                g_e2SwpWidth  = bd.texture.width;
                g_e2SwpHeight = bd.texture.height;
                g_e2SwpFormat = static_cast<uint32_t>(bd.texture.format);
            }
        }
    }

    // 1. Read Channel 8 config once per Present (Pre-UI feature toggle + Pass Capture requests)
    bool hasValidCfg = false;
    HSEngineV2ConfigV1 cfg = {};
    if (g_e2CfgView != nullptr)
    {
        if (TryReadSeqlock(g_e2CfgView, cfg) &&
            cfg.magic == HSE2_CFG_MAGIC && cfg.version == HSE2_CFG_VERSION)
        {
            hasValidCfg = true;
        }
    }

    const bool wantPreUi     = hasValidCfg && ((cfg.featureFlags & HSE2_FEAT_PRE_UI) != 0u);
    const bool wantGBuffer   = hasValidCfg && ((cfg.featureFlags & HSE2_FEAT_GBUFFER) != 0u);
    const bool useSecMrt     = hasValidCfg && ((cfg.featureFlags & HSE2_FEAT_GBUFFER_SECONDARY) != 0u);
    const bool wantHdr       = hasValidCfg && ((cfg.featureFlags & HSE2_FEAT_PRE_TONEMAP) != 0u);
    const bool hdrPostVfx    = hasValidCfg && ((cfg.featureFlags & HSE2_FEAT_HDR_POST_VFX) != 0u);
    int32_t    hdrInspector  = 0;
    if (hasValidCfg)
    {
        if ((cfg.featureFlags & HSE2_FEAT_HDR_INSPECT_RAW) != 0u)
            hdrInspector = 2;
        else if ((cfg.featureFlags & HSE2_FEAT_HDR_INSPECT_HEAT) != 0u)
            hdrInspector = 1;
    }
    const uint32_t preUiState      = FinalizePreUiOnPresent(runtime, wantPreUi, presentTick);
    const uint32_t gBufferState    = FinalizeGBufferOnPresent(runtime, wantGBuffer, useSecMrt);
    const uint32_t preTonemapState = FinalizeHdrOnPresent(runtime, wantHdr, hdrPostVfx, hdrInspector, g_e2SwpWidth, g_e2SwpHeight);

    // 2. If a 1-frame capture was recording during this frame, finalize and publish it now!
    bool justFinishedCapture = false;
    if (g_e2CaptureState.load(std::memory_order_acquire) == 1)
    {
        g_e2CaptureState.store(0, std::memory_order_release);
        justFinishedCapture = true;
    }

    if (justFinishedCapture && g_e2StView != nullptr)
    {
        std::lock_guard<std::mutex> lock(g_e2CaptureMutex);
        // Seqlock write: odd -> payload -> even
        ++g_e2StatusSeq;
        if ((g_e2StatusSeq & 1u) == 0u) ++g_e2StatusSeq;
        g_e2StView->sequence = g_e2StatusSeq;
        std::atomic_thread_fence(std::memory_order_release);

        g_e2StView->magic                 = HSE2_ST_MAGIC;
        g_e2StView->version               = HSE2_ST_VERSION;
        g_e2StView->bridgeHeartbeat       = ++g_e2Heartbeat;
        g_e2StView->bridgeVersion         = HS_BRIDGE_VERSION;
        g_e2StView->preUiState            = preUiState;
        g_e2StView->gBufferState          = gBufferState;
        g_e2StView->preTonemapState       = preTonemapState;
        g_e2StView->motionVecState        = HSE2_STATE_STANDBY_V1;
        g_e2StView->swapchainWidth        = g_e2SwpWidth;
        g_e2StView->swapchainHeight       = g_e2SwpHeight;
        g_e2StView->swapchainFormat       = g_e2SwpFormat;
        g_e2StView->completedCaptureSeq   = g_e2PendingSeq;
        g_e2StView->capturedRecordCount   = g_e2CapCount;
        g_e2StView->totalBindCallsInFrame = g_e2CapTotalBinds;
        g_e2StView->totalDrawCallsInFrame = g_e2CapTotalDraws;

        if (g_e2CapCount > 0)
            std::memcpy(g_e2StView->records, g_e2CapRecords, sizeof(HSRenderPassRecordV1) * g_e2CapCount);

        std::atomic_thread_fence(std::memory_order_release);
        ++g_e2StatusSeq; // even
        g_e2StView->sequence = g_e2StatusSeq;
    }
    else if (g_e2StView != nullptr)
    {
        // Lightweight header-only heartbeat update (does not touch 20 KB record payload)
        g_e2StView->magic           = HSE2_ST_MAGIC;
        g_e2StView->version         = HSE2_ST_VERSION;
        g_e2StView->bridgeHeartbeat = ++g_e2Heartbeat;
        g_e2StView->bridgeVersion   = HS_BRIDGE_VERSION;
        g_e2StView->preUiState      = preUiState;
        g_e2StView->gBufferState    = gBufferState;
        g_e2StView->preTonemapState = preTonemapState;
        g_e2StView->motionVecState  = HSE2_STATE_STANDBY_V1;
        g_e2StView->swapchainWidth  = g_e2SwpWidth;
        g_e2StView->swapchainHeight = g_e2SwpHeight;
        g_e2StView->swapchainFormat = g_e2SwpFormat;
    }

    // 3. Check if C# plugin requested a new 1-frame capture (starts at beginning of NEXT frame)
    if (hasValidCfg && g_e2CaptureState.load(std::memory_order_relaxed) == 0)
    {
        if (!g_e2HasInitReq)
        {
            g_e2HasInitReq = true;
            g_e2LastCapReq = cfg.capturePassSeq;
        }
        else if (cfg.capturePassSeq != g_e2LastCapReq)
        {
            g_e2LastCapReq = cfg.capturePassSeq;
            if (cfg.capturePassSeq != 0u)
            {
                std::lock_guard<std::mutex> lock(g_e2CaptureMutex);
                g_e2PendingSeq    = cfg.capturePassSeq;
                g_e2CapCount      = 0;
                g_e2CapTotalBinds = 0;
                g_e2CapTotalDraws = 0;
                g_e2LastPsHandle  = 0;
                g_e2LastDsvRes    = 0;
                g_e2LastRtvCount  = 0xFFFFFFFFu;
                std::memset(g_e2LastRtvRes, 0, sizeof(g_e2LastRtvRes));

                // Snapshot all swapchain backbuffer resource handles so we can tag UI passes accurately
                const uint32_t bbCount = runtime->get_back_buffer_count();
                g_e2BackbufferCount = (bbCount < HSE2_MAX_BACKBUFFERS) ? bbCount : HSE2_MAX_BACKBUFFERS;
                for (uint32_t i = 0; i < g_e2BackbufferCount; ++i)
                    g_e2Backbuffers[i] = runtime->get_back_buffer(i).handle;

                g_e2CaptureState.store(1, std::memory_order_release);
            }
        }
    }
}
