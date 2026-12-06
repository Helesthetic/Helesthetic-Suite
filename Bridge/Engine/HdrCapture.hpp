#pragma once

#include <atomic>
#include <cstdint>
#include <cstring>
#include <mutex>

#include "../Core/BridgeCommon.hpp"
#include "EngineV2Types.hpp"
#include "PreUiInjector.hpp"

// ============================================================================
//  ENGINE v2.0 - PHASE 4: NATIVE PRE-TONEMAP LINEAR HDR CAPTURE (HS_HDR_SCENE)
//  Captures FFXIV's full/scene-resolution linear floating-point HDR render
//  target (R16G16B16A16_FLOAT / R11G11B10_FLOAT) BEFORE FFXIV's SDR tonemapper
//  clips highlights > 1.0, and binds it to ReShade semantic HS_HDR_SCENE.
//
//  Capture Modes (featureFlags bit 5 = HSE2_FEAT_HDR_POST_VFX):
//    - Mode 0 (Default): Last Scene HDR Color RT with DSV bound (after opaque
//      lighting, sky, transparents & VFX; cleanly excludes 1/2-res bloom mips).
//    - Mode 1 (Post-VFX): Last scene-resolution HDR Color RT (with or without
//      DSV) before SwapChain SDR blit.
//
//  Safety Guarantees:
//    - 1 relaxed atomic load (~0 ns) & 0 bytes VRAM when disabled.
//    - Lazy texture allocation + automatic recreation on resize / DLSS change.
//    - Full SRV unbind before destroy on swapchain/runtime destroy & Shutdown.
//    - Graceful auto-fallback (HDB_HasHdrScene / HCB_HasHdrScene = 0) if not found.
// ============================================================================

struct HdrCopySlot
{
    resource      tex    = { 0 };
    resource_view srv    = { 0 };
    uint32_t      width  = 0;
    uint32_t      height = 0;
    uint16_t      levels = 0;
    format        fmt    = format::unknown;
};

static std::atomic<bool> g_hdrEnabled{ false };
static std::atomic<bool> g_hdrIncludeNoDsv{ false };
static std::atomic<int32_t> g_hdrInspectorMode{ 0 }; // 0=Off, 1=HDR Heatmap, 2=Raw HDR Preview
static std::mutex        g_hdrResMutex;
static effect_runtime   *g_hdrRuntime = nullptr;
static device           *g_hdrDevice  = nullptr;
static HdrCopySlot       g_hdrSlot    = {};
static bool              g_hdrBindingsDirty  = false;
static bool              g_hdrBindingsLive   = false;
static bool              g_hdrStartupCleared = false;

// Per-frame render-thread state (reset at end of OnPresent)
static bool              g_hdrSeen3dScene      = false;
static bool              g_hdrSeenRgba16f      = false;
static bool              g_hdrInSwapchainPass  = false;
static bool              g_hdrReachedSwapchain = false;
static bool              g_hdrInCandidatePass  = false;
static uint32_t          g_hdrCurrentDraws     = 0;
static resource          g_hdrCurrentRes       = { 0 };
static resource          g_hdrPendingRes       = { 0 };
static bool              g_hdrPendingDirty     = false;
static uint32_t          g_hdrSceneWidth       = 0;
static uint32_t          g_hdrSceneHeight      = 0;
static bool              g_hdrCapturedThisFrame = false;
static bool              g_hdrCapturedLastFrame = false;
static uint32_t          g_hdrConsecutiveMisses = 0;
static uint32_t          g_hdrReportedState     = HSE2_STATE_STANDBY_V1;
static uint32_t          g_hdrSwpWidth          = 0;
static uint32_t          g_hdrSwpHeight         = 0;

static inline bool IsHdrColorFloatFormat(format fmt)
{
    switch (fmt)
    {
    case format::r16g16b16a16_float:
    case format::r11g11b10_float:
    case format::r32g32b32_float:
    case format::r32g32b32a32_float:
        return true;
    default:
        return false;
    }
}

static void UnbindHdrFromRuntimeLocked(effect_runtime *rt)
{
    if (rt != nullptr)
        rt->update_texture_bindings("HS_HDR_SCENE", { 0 }, { 0 });
    g_hdrBindingsLive = false;
}

static void DestroyHdrResourcesLocked()
{
    if (g_hdrDevice != nullptr)
    {
        if (g_hdrSlot.srv.handle != 0)
            g_hdrDevice->destroy_resource_view(g_hdrSlot.srv);
        if (g_hdrSlot.tex.handle != 0)
            g_hdrDevice->destroy_resource(g_hdrSlot.tex);
    }
    std::memset(&g_hdrSlot, 0, sizeof(g_hdrSlot));
    g_hdrBindingsLive = false;
}

static void ResetHdrPerFrameState()
{
    g_hdrSeen3dScene       = false;
    g_hdrSeenRgba16f       = false;
    g_hdrInSwapchainPass   = false;
    g_hdrReachedSwapchain  = false;
    g_hdrInCandidatePass   = false;
    g_hdrCurrentDraws      = 0;
    g_hdrCurrentRes        = { 0 };
    g_hdrPendingRes        = { 0 };
    g_hdrPendingDirty      = false;
    g_hdrSceneWidth        = 0;
    g_hdrSceneHeight       = 0;
    g_hdrCapturedThisFrame = false;
}

static void ShutdownHdrCapture()
{
    g_hdrEnabled.store(false, std::memory_order_release);
    g_hdrInspectorMode.store(0, std::memory_order_release);
    std::lock_guard<std::mutex> lock(g_hdrResMutex);
    if (g_hdrRuntime != nullptr)
        UnbindHdrFromRuntimeLocked(g_hdrRuntime);
    DestroyHdrResourcesLocked();
    g_hdrRuntime           = nullptr;
    g_hdrDevice            = nullptr;
    g_hdrBindingsDirty     = false;
    g_hdrStartupCleared    = false;
    g_hdrCapturedLastFrame = false;
    g_hdrConsecutiveMisses = 0;
    g_hdrReportedState     = HSE2_STATE_STANDBY_V1;
    ResetHdrPerFrameState();
}

static void OnHdrDestroyRuntimeOrSwapchain(effect_runtime *rt, device *dev)
{
    std::lock_guard<std::mutex> lock(g_hdrResMutex);
    const bool matchRt  = (rt != nullptr && rt == g_hdrRuntime);
    const bool matchDev = (dev == nullptr || g_hdrDevice == nullptr || dev == g_hdrDevice);
    if (matchRt || matchDev)
    {
        if (g_hdrRuntime != nullptr && !matchRt)
            UnbindHdrFromRuntimeLocked(g_hdrRuntime);
        DestroyHdrResourcesLocked();
        if (matchRt || rt == nullptr)
            g_hdrRuntime = nullptr;
        if (dev == nullptr || dev == g_hdrDevice)
            g_hdrDevice = nullptr;
        g_hdrBindingsDirty = true;
    }
}

static bool EnsureHdrCopySlotLocked(device *dev, resource srcRes)
{
    if (dev == nullptr || srcRes.handle == 0)
        return false;

    if (g_hdrDevice != dev)
    {
        DestroyHdrResourcesLocked();
        g_hdrDevice = dev;
    }

    const resource_desc srcDesc = dev->get_resource_desc(srcRes);
    if ((srcDesc.type != resource_type::texture_2d && srcDesc.type != resource_type::surface) ||
        srcDesc.texture.width < 16u || srcDesc.texture.height < 16u || srcDesc.texture.samples > 1u)
    {
        return false;
    }

    const bool matches =
        (g_hdrSlot.tex.handle != 0) &&
        (g_hdrSlot.srv.handle != 0) &&
        (g_hdrSlot.width  == srcDesc.texture.width) &&
        (g_hdrSlot.height == srcDesc.texture.height) &&
        (g_hdrSlot.levels == srcDesc.texture.levels) &&
        (g_hdrSlot.fmt    == srcDesc.texture.format);

    if (matches)
        return true;

    // CRITICAL 4K/8K Hotsampling Safety: Unbind old SRV from ReShade BEFORE destroying it
    // so an OOM failure at 8K can never leave ReShade holding a dangling SRV handle!
    if (g_hdrBindingsLive && g_hdrRuntime != nullptr)
        UnbindHdrFromRuntimeLocked(g_hdrRuntime);
    if (g_hdrSlot.srv.handle != 0) { dev->destroy_resource_view(g_hdrSlot.srv); g_hdrSlot.srv = { 0 }; }
    if (g_hdrSlot.tex.handle != 0) { dev->destroy_resource(g_hdrSlot.tex);      g_hdrSlot.tex = { 0 }; }
    g_hdrSlot.width = 0; g_hdrSlot.height = 0; g_hdrSlot.levels = 0; g_hdrSlot.fmt = format::unknown;
    g_hdrBindingsDirty = true;

    resource_desc dstDesc = {};
    dstDesc.type                    = resource_type::texture_2d;
    dstDesc.texture.width           = srcDesc.texture.width;
    dstDesc.texture.height          = srcDesc.texture.height;
    dstDesc.texture.depth_or_layers = 1;
    dstDesc.texture.levels          = srcDesc.texture.levels > 0 ? srcDesc.texture.levels : 1;
    dstDesc.texture.format          = srcDesc.texture.format;
    dstDesc.texture.samples         = 1;
    dstDesc.heap                    = memory_heap::gpu_only;
    dstDesc.usage                   = resource_usage::copy_dest | resource_usage::shader_resource;
    dstDesc.flags                   = resource_flags::none;

    resource newTex = { 0 };
    if (!dev->create_resource(dstDesc, nullptr, resource_usage::shader_resource, &newTex))
        return false;

    const format srvFmt = format_to_default_typed(srcDesc.texture.format, 0);
    resource_view newSrv = { 0 };
    if (!dev->create_resource_view(
            newTex, resource_usage::shader_resource, resource_view_desc(srvFmt), &newSrv))
    {
        dev->destroy_resource(newTex);
        return false;
    }

    g_hdrSlot.tex    = newTex;
    g_hdrSlot.srv    = newSrv;
    g_hdrSlot.width  = srcDesc.texture.width;
    g_hdrSlot.height = srcDesc.texture.height;
    g_hdrSlot.levels = dstDesc.texture.levels;
    g_hdrSlot.fmt    = srcDesc.texture.format;
    g_hdrBindingsDirty = true;
    return true;
}

static void NotifyHdrDraw()
{
    if (!g_hdrEnabled.load(std::memory_order_relaxed) || g_e2InReShadeRender || g_hdrReachedSwapchain)
        return;

    if (g_hdrInSwapchainPass)
    {
        g_hdrReachedSwapchain = true;
        return;
    }

    if (g_hdrInCandidatePass)
        ++g_hdrCurrentDraws;
}

static void FlushPendingHdrCopy(command_list *cmd_list, device *dev)
{
    if (!g_hdrPendingDirty || g_hdrPendingRes.handle == 0 || cmd_list == nullptr || dev == nullptr)
        return;

    std::lock_guard<std::mutex> lock(g_hdrResMutex);
    if (EnsureHdrCopySlotLocked(dev, g_hdrPendingRes))
    {
        cmd_list->copy_resource(g_hdrPendingRes, g_hdrSlot.tex);
        g_hdrCapturedThisFrame = true;
    }
    g_hdrPendingDirty = false;
}

static void ProcessHdrBindRenderTargets(
    command_list *cmd_list, uint32_t count, const resource_view *rtvs, resource_view dsv)
{
    if (!g_hdrEnabled.load(std::memory_order_relaxed) || g_e2InReShadeRender || g_hdrReachedSwapchain)
        return;
    if (cmd_list == nullptr)
        return;

    device *dev = cmd_list->get_device();
    if (dev == nullptr)
        return;

    const bool includeNoDsv = g_hdrIncludeNoDsv.load(std::memory_order_relaxed);

    // Resolve newly bound RT0 (if any) once
    resource newR0 = { 0 };
    if (count >= 1u && rtvs != nullptr && rtvs[0].handle != 0)
        newR0 = dev->get_resource_from_view(rtvs[0]);

    // 1. If we were inside a qualifying HDR color RT pass, check if FFXIV is switching away
    if (g_hdrInCandidatePass)
    {
        const bool samePass = (count == 1u && newR0.handle != 0 && newR0.handle == g_hdrCurrentRes.handle &&
                               (includeNoDsv || dsv.handle != 0));
        if (samePass)
            return; // Still inside the same HDR RT pass

        // Defer GPU copy instead of copying 10+ times per frame!
        if (g_hdrCurrentDraws >= 1u && g_hdrCurrentRes.handle != 0)
        {
            g_hdrPendingRes   = g_hdrCurrentRes;
            g_hdrPendingDirty = true;
        }

        g_hdrInCandidatePass = false;
        g_hdrCurrentDraws    = 0;
        g_hdrCurrentRes      = { 0 };
    }

    g_hdrInSwapchainPass = false;

    // 2. Deferred Flush Trigger A (Mode 0 Pre-Bloom):
    //    If FFXIV is about to bind our pending Scene HDR RT WITHOUT a DSV (e.g. #137 Bloom Combine),
    //    snapshot it RIGHT NOW before post-processing overwrites it! (1-2 copies/frame instead of 12+)
    if (!includeNoDsv && g_hdrPendingDirty && dsv.handle == 0 && newR0.handle != 0 && newR0.handle == g_hdrPendingRes.handle)
    {
        FlushPendingHdrCopy(cmd_list, dev);
    }

    if (count == 0u || rtvs == nullptr)
        return;

    // 3. Track G-Buffer / 3D scene start & detect real SwapChain blit stop boundary
    //    (Note: FFXIV clears SwapChain early at ~#40 with 0 draws; only stop once a SwapChain pass draws!)
    if (count >= 3u && dsv.handle != 0)
    {
        g_hdrSeen3dScene = true;
        return;
    }

    if (newR0.handle == 0)
        return;

    if (g_hdrSeen3dScene && count == 1u && dsv.handle == 0 && IsPreUiKnownBackbuffer(newR0.handle))
    {
        // Deferred Flush Trigger B (Fallback / Mode 1 Post-VFX):
        // Guarantees the latest HDR RT is always copied before SwapChain Blit (#145)!
        if (g_hdrPendingDirty)
            FlushPendingHdrCopy(cmd_list, dev);
        g_hdrInSwapchainPass = true;
        return;
    }

    // 4. Check if newly bound single-RT pass is a qualifying linear HDR scene color buffer
    if (count != 1u)
        return;

    const resource_desc rdesc = dev->get_resource_desc(newR0);
    if ((rdesc.type != resource_type::texture_2d && rdesc.type != resource_type::surface) ||
        rdesc.texture.samples > 1u)
    {
        return;
    }

    const resource_view_desc vdesc = dev->get_resource_view_desc(rtvs[0]);
    const format effFmt = (vdesc.format != format::unknown) ? vdesc.format : rdesc.texture.format;
    if (!IsHdrColorFloatFormat(effFmt))
        return;

    // Eliminate per-frame R11G11B10_FLOAT <-> R16G16B16A16_FLOAT texture reallocation churn:
    // FFXIV uses R11G11B10F for lighting scratch (#48/#53) and RGBA16F for the real HDR scene (#67..#110).
    const bool isRgba16f = (effFmt == format::r16g16b16a16_float || effFmt == format::r32g32b32a32_float);
    if (isRgba16f)
        g_hdrSeenRgba16f = true;
    else if (g_hdrSeenRgba16f)
        return;

    const uint32_t w = rdesc.texture.width;
    const uint32_t h = rdesc.texture.height;
    const uint32_t minSceneW = (g_hdrSwpWidth  > 640u) ? (g_hdrSwpWidth  / 2u) : 320u;
    const uint32_t minSceneH = (g_hdrSwpHeight > 360u) ? (g_hdrSwpHeight / 2u) : 180u;

    if (w < minSceneW || h < minSceneH)
        return;

    if (dsv.handle != 0)
    {
        // Primary 3D scene HDR color RT (with depth buffer bound: deferred lighting, sky, water, transparents, VFX).
        // Ignore half-res DSV-bound volumetric/DOF passes (e.g. 960x540) once full/scene-res (e.g. 1920x1080) is seen!
        if (w < g_hdrSceneWidth || h < g_hdrSceneHeight)
            return;

        g_hdrSeen3dScene     = true;
        g_hdrSceneWidth      = w;
        g_hdrSceneHeight     = h;
        g_hdrInCandidatePass = true;
        g_hdrCurrentDraws    = 0;
        g_hdrCurrentRes      = newR0;
        return;
    }

    // Optional Mode 1: Post-VFX full/scene-res float RT without DSV (must match scene dims, rejecting 1/2-res bloom)
    if (includeNoDsv && g_hdrSeen3dScene)
    {
        const bool matchesScene =
            (g_hdrSceneWidth > 0u && w == g_hdrSceneWidth && h == g_hdrSceneHeight) ||
            (g_hdrSceneWidth == 0u && g_hdrSwpWidth > 0u && w >= (g_hdrSwpWidth * 3u) / 4u && h >= (g_hdrSwpHeight * 3u) / 4u);

        if (matchesScene)
        {
            g_hdrInCandidatePass = true;
            g_hdrCurrentDraws    = 0;
            g_hdrCurrentRes      = newR0;
        }
    }
}

static bool IsHdrSceneAvailableForShaders()
{
    return g_hdrEnabled.load(std::memory_order_relaxed) &&
           (g_hdrCapturedThisFrame || g_hdrCapturedLastFrame) &&
           g_hdrBindingsLive;
}

static int32_t GetHdrInspectorModeForShaders()
{
    return IsHdrSceneAvailableForShaders() ? g_hdrInspectorMode.load(std::memory_order_relaxed) : 0;
}

static void SyncHdrBindingsOnBeginEffects(effect_runtime *runtime)
{
    if (runtime == nullptr)
        return;

    const bool enabled = g_hdrEnabled.load(std::memory_order_relaxed);
    std::lock_guard<std::mutex> lock(g_hdrResMutex);
    g_hdrRuntime = runtime;

    if (!enabled)
    {
        if (g_hdrBindingsLive || !g_hdrStartupCleared)
        {
            UnbindHdrFromRuntimeLocked(runtime);
            g_hdrStartupCleared = true;
        }
        if (g_hdrSlot.tex.handle != 0)
            DestroyHdrResourcesLocked();
        g_hdrBindingsDirty = false;
        return;
    }

    const bool ready = (g_hdrSlot.srv.handle != 0);
    if (!ready)
    {
        if (g_hdrBindingsLive || !g_hdrStartupCleared)
        {
            UnbindHdrFromRuntimeLocked(runtime);
            g_hdrStartupCleared = true;
        }
        return;
    }

    if (g_hdrBindingsDirty || !g_hdrBindingsLive)
    {
        runtime->update_texture_bindings("HS_HDR_SCENE", g_hdrSlot.srv, g_hdrSlot.srv);
        g_hdrBindingsLive   = true;
        g_hdrBindingsDirty  = false;
        g_hdrStartupCleared = true;
    }
}

static void MarkHdrBindingsDirtyForReload()
{
    std::lock_guard<std::mutex> lock(g_hdrResMutex);
    g_hdrBindingsDirty = true;
}

static uint32_t FinalizeHdrOnPresent(
    effect_runtime *runtime,
    bool wantHdr,
    bool includeNoDsv,
    int32_t inspectorMode,
    uint32_t swpWidth,
    uint32_t swpHeight)
{
    g_hdrIncludeNoDsv.store(includeNoDsv, std::memory_order_relaxed);
    g_hdrInspectorMode.store(wantHdr ? inspectorMode : 0, std::memory_order_relaxed);
    g_hdrSwpWidth  = swpWidth;
    g_hdrSwpHeight = swpHeight;

    if (runtime != nullptr)
    {
        std::lock_guard<std::mutex> lock(g_hdrResMutex);
        g_hdrRuntime = runtime;
    }

    if (!wantHdr)
    {
        g_hdrEnabled.store(false, std::memory_order_release);
        g_hdrCapturedLastFrame = false;
        g_hdrConsecutiveMisses = 0;
        g_hdrReportedState     = HSE2_STATE_STANDBY_V1;
        ResetHdrPerFrameState();

        std::lock_guard<std::mutex> lock(g_hdrResMutex);
        if (g_hdrBindingsLive && runtime != nullptr)
            UnbindHdrFromRuntimeLocked(runtime);
        if (g_hdrSlot.tex.handle != 0)
            DestroyHdrResourcesLocked();

        return g_hdrReportedState;
    }

    // Always refresh swapchain backbuffer handle table (handles XIVWindowResizer ResizeBuffers even when Pre-UI is OFF)
    if (runtime != nullptr)
    {
        const uint32_t bbCount = runtime->get_back_buffer_count();
        g_puiBackbufferCount = (bbCount < HSE2_PUI_MAX_CACHED_VIEWS) ? bbCount : HSE2_PUI_MAX_CACHED_VIEWS;
        for (uint32_t i = 0; i < g_puiBackbufferCount; ++i)
            g_puiBackbuffers[i] = runtime->get_back_buffer(i).handle;
    }

    if (g_hdrCapturedThisFrame)
    {
        g_hdrCapturedLastFrame = true;
        g_hdrConsecutiveMisses = 0;
        g_hdrReportedState     = HSE2_STATE_ACTIVE;
    }
    else
    {
        g_hdrCapturedLastFrame = false;
        if (g_hdrConsecutiveMisses < 120u)
            ++g_hdrConsecutiveMisses;
        g_hdrReportedState = (g_hdrConsecutiveMisses >= 60u) ? HSE2_STATE_FALLBACK_V1 : HSE2_STATE_WAITING;
    }

    ResetHdrPerFrameState();
    g_hdrEnabled.store(true, std::memory_order_release);
    return g_hdrReportedState;
}
