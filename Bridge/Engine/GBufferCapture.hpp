#pragma once

#include <atomic>
#include <cstdint>
#include <cstring>
#include <mutex>

#include "../Core/BridgeCommon.hpp"
#include "EngineV2Types.hpp"
#include "PreUiInjector.hpp"

// ============================================================================
//  ENGINE v2.0 — PHASE 3A: G-BUFFER MRT CAPTURE (RT0, RT1, RT2)
//  Detects FFXIV's opaque G-Buffer MRT passes (Primary #29 / Secondary #68),
//  performs GPU-side CopyResource into lazy-allocated SRV textures, and binds
//  them to ReShade semantics HS_GBUF_RT0 / HS_GBUF_RT1 / HS_GBUF_RT2.
//
//  Safety Guarantees:
//    - 1 relaxed atomic load (~0 ns) & 0 bytes VRAM when disabled.
//    - Lazy texture allocation + automatic recreation on resize / DLSS scale change.
//    - Full resource cleanup on destroy_swapchain, destroy_effect_runtime & Shutdown.
//    - Graceful auto-fallback (HSB_HasGBuffer = 0) if MRT pass isn't present.
// ============================================================================

static constexpr uint32_t HSE2_GBUF_SLOTS = 3u; // RT0, RT1, RT2

struct GBufferCopySlot
{
    resource      tex    = { 0 };
    resource_view srv    = { 0 };
    uint32_t      width  = 0;
    uint32_t      height = 0;
    uint16_t      levels = 0;
    format        fmt    = format::unknown;
};

static std::atomic<bool> g_gbEnabled{ false };
static std::atomic<bool> g_gbUseSecondaryMrt{ false };
static std::mutex        g_gbResMutex;
static effect_runtime   *g_gbRuntime = nullptr;
static device           *g_gbDevice  = nullptr;
static GBufferCopySlot   g_gbSlots[HSE2_GBUF_SLOTS] = {};
static bool              g_gbBindingsDirty  = false;
static bool              g_gbBindingsLive   = false;
static bool              g_gbStartupCleared = false;

// Per-frame render-thread state (reset at end of OnPresent)
static bool              g_gbInMrtPass           = false;
static uint32_t          g_gbCurrentMrtDraws     = 0;
static resource          g_gbCurrentMrtRes[HSE2_GBUF_SLOTS] = {};
static uint32_t          g_gbCompletedMrtCount   = 0;
static bool              g_gbCapturedThisFrame   = false;
static bool              g_gbCapturedLastFrame   = false;
static uint32_t          g_gbConsecutiveMisses   = 0;
static uint32_t          g_gbReportedState       = HSE2_STATE_STANDBY_V1;

static void UnbindGBufferFromRuntimeLocked(effect_runtime *rt)
{
    if (rt != nullptr)
    {
        rt->update_texture_bindings("HS_GBUF_RT0", { 0 }, { 0 });
        rt->update_texture_bindings("HS_GBUF_RT1", { 0 }, { 0 });
        rt->update_texture_bindings("HS_GBUF_RT2", { 0 }, { 0 });
    }
    g_gbBindingsLive = false;
}

static void DestroyGBufferResourcesLocked()
{
    if (g_gbDevice != nullptr)
    {
        for (uint32_t i = 0; i < HSE2_GBUF_SLOTS; ++i)
        {
            if (g_gbSlots[i].srv.handle != 0)
                g_gbDevice->destroy_resource_view(g_gbSlots[i].srv);
            if (g_gbSlots[i].tex.handle != 0)
                g_gbDevice->destroy_resource(g_gbSlots[i].tex);
        }
    }
    std::memset(g_gbSlots, 0, sizeof(g_gbSlots));
    g_gbBindingsLive = false;
}

static void ResetGBufferPerFrameState()
{
    g_gbInMrtPass         = false;
    g_gbCurrentMrtDraws   = 0;
    g_gbCompletedMrtCount = 0;
    g_gbCapturedThisFrame = false;
    for (uint32_t i = 0; i < HSE2_GBUF_SLOTS; ++i)
        g_gbCurrentMrtRes[i] = { 0 };
}

static void ShutdownGBufferCapture()
{
    g_gbEnabled.store(false, std::memory_order_release);
    std::lock_guard<std::mutex> lock(g_gbResMutex);
    // CRITICAL: Always detach SRV bindings from ReShade BEFORE destroying the D3D11 views/textures!
    if (g_gbRuntime != nullptr)
        UnbindGBufferFromRuntimeLocked(g_gbRuntime);
    DestroyGBufferResourcesLocked();
    g_gbRuntime           = nullptr;
    g_gbDevice            = nullptr;
    g_gbBindingsDirty     = false;
    g_gbStartupCleared    = false;
    g_gbCapturedLastFrame = false;
    g_gbConsecutiveMisses = 0;
    g_gbReportedState     = HSE2_STATE_STANDBY_V1;
    ResetGBufferPerFrameState();
}

static void OnGBufferDestroyRuntimeOrSwapchain(effect_runtime *rt, device *dev)
{
    std::lock_guard<std::mutex> lock(g_gbResMutex);
    const bool matchRt  = (rt != nullptr && rt == g_gbRuntime);
    const bool matchDev = (dev == nullptr || g_gbDevice == nullptr || dev == g_gbDevice);
    if (matchRt || matchDev)
    {
        if (g_gbRuntime != nullptr && !matchRt)
            UnbindGBufferFromRuntimeLocked(g_gbRuntime);
        DestroyGBufferResourcesLocked();
        if (matchRt || rt == nullptr)
            g_gbRuntime = nullptr;
        if (dev == nullptr || dev == g_gbDevice)
            g_gbDevice = nullptr;
        g_gbBindingsDirty = true;
    }
}

static bool EnsureGBufferCopySlotLocked(device *dev, uint32_t idx, resource srcRes)
{
    if (dev == nullptr || srcRes.handle == 0 || idx >= HSE2_GBUF_SLOTS)
        return false;

    if (g_gbDevice != dev)
    {
        DestroyGBufferResourcesLocked();
        g_gbDevice = dev;
    }

    const resource_desc srcDesc = dev->get_resource_desc(srcRes);
    if ((srcDesc.type != resource_type::texture_2d && srcDesc.type != resource_type::surface) ||
        srcDesc.texture.width < 16u || srcDesc.texture.height < 16u || srcDesc.texture.samples > 1u)
    {
        return false;
    }

    GBufferCopySlot &slot = g_gbSlots[idx];
    const bool matches =
        (slot.tex.handle != 0) &&
        (slot.srv.handle != 0) &&
        (slot.width  == srcDesc.texture.width) &&
        (slot.height == srcDesc.texture.height) &&
        (slot.levels == srcDesc.texture.levels) &&
        (slot.fmt    == srcDesc.texture.format);

    if (matches)
        return true;

    // Recreate copy destination matching exact source dimensions/format/mips for valid D3D11 CopyResource.
    // CRITICAL 4K/8K Hotsampling Safety: Always unbind old SRVs from ReShade BEFORE destroying them
    // so an OOM failure at 8K can never leave ReShade holding a dangling SRV handle!
    if (g_gbBindingsLive && g_gbRuntime != nullptr)
        UnbindGBufferFromRuntimeLocked(g_gbRuntime);
    if (slot.srv.handle != 0) { dev->destroy_resource_view(slot.srv); slot.srv = { 0 }; }
    if (slot.tex.handle != 0) { dev->destroy_resource(slot.tex);      slot.tex = { 0 }; }
    slot.width = 0; slot.height = 0; slot.levels = 0; slot.fmt = format::unknown;
    g_gbBindingsDirty = true;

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

    slot.tex    = newTex;
    slot.srv    = newSrv;
    slot.width  = srcDesc.texture.width;
    slot.height = srcDesc.texture.height;
    slot.levels = dstDesc.texture.levels;
    slot.fmt    = srcDesc.texture.format;
    g_gbBindingsDirty = true;
    return true;
}

static void NotifyGBufferDraw()
{
    if (!g_gbEnabled.load(std::memory_order_relaxed) || g_e2InReShadeRender)
        return;

    if (g_gbInMrtPass)
        ++g_gbCurrentMrtDraws;
}

static void ProcessGBufferBindRenderTargets(
    command_list *cmd_list, uint32_t count, const resource_view *rtvs, resource_view dsv)
{
    if (!g_gbEnabled.load(std::memory_order_relaxed) || g_e2InReShadeRender || g_gbCapturedThisFrame)
        return;
    if (cmd_list == nullptr)
        return;

    device *dev = cmd_list->get_device();
    if (dev == nullptr)
        return;

    // 1. If we were inside a qualifying G-Buffer MRT pass and FFXIV is now switching away,
    //    check whether it had enough real geometry draws (>= 5) to copy RT0..RT2!
    if (g_gbInMrtPass)
    {
        // Check if this bind is still the exact same MRT RT0 (redundant re-bind inside same pass)
        resource newR0 = { 0 };
        if (count >= 3u && rtvs != nullptr && rtvs[0].handle != 0 && dsv.handle != 0)
            newR0 = dev->get_resource_from_view(rtvs[0]);

        if (newR0.handle != 0 && newR0.handle == g_gbCurrentMrtRes[0].handle)
            return; // Still inside the same G-Buffer pass

        // Leaving the MRT pass
        g_gbInMrtPass = false;

        if (g_gbCurrentMrtDraws >= 5u)
        {
            ++g_gbCompletedMrtCount;
            const uint32_t targetMrtIdx = g_gbUseSecondaryMrt.load(std::memory_order_relaxed) ? 2u : 1u;
            if (g_gbCompletedMrtCount == targetMrtIdx)
            {
                std::lock_guard<std::mutex> lock(g_gbResMutex);
                bool allCopied = true;
                for (uint32_t i = 0; i < HSE2_GBUF_SLOTS; ++i)
                {
                    if (g_gbCurrentMrtRes[i].handle != 0 &&
                        EnsureGBufferCopySlotLocked(dev, i, g_gbCurrentMrtRes[i]))
                    {
                        cmd_list->copy_resource(g_gbCurrentMrtRes[i], g_gbSlots[i].tex);
                    }
                    else
                    {
                        allCopied = false;
                    }
                }
                if (allCopied)
                    g_gbCapturedThisFrame = true;
            }
        }

        g_gbCurrentMrtDraws = 0;
        for (uint32_t i = 0; i < HSE2_GBUF_SLOTS; ++i)
            g_gbCurrentMrtRes[i] = { 0 };

        if (g_gbCapturedThisFrame)
            return;
    }

    // 2. Check if the newly bound pass is a candidate FFXIV G-Buffer MRT pass:
    //    rtvCount >= 3 + active 2D DSV + valid RT0..RT2 (width >= 320, height >= 180)
    if (count >= 3u && rtvs != nullptr && dsv.handle != 0)
    {
        const resource dsvRes = dev->get_resource_from_view(dsv);
        if (dsvRes.handle == 0)
            return;

        const resource_desc dsvDesc = dev->get_resource_desc(dsvRes);
        if ((dsvDesc.type != resource_type::texture_2d && dsvDesc.type != resource_type::surface) ||
            dsvDesc.texture.width < 320u || dsvDesc.texture.height < 180u)
        {
            return;
        }

        resource cand[HSE2_GBUF_SLOTS] = {};
        for (uint32_t i = 0; i < HSE2_GBUF_SLOTS; ++i)
        {
            if (rtvs[i].handle == 0) return;
            cand[i] = dev->get_resource_from_view(rtvs[i]);
            if (cand[i].handle == 0) return;
        }

        g_gbInMrtPass       = true;
        g_gbCurrentMrtDraws = 0;
        for (uint32_t i = 0; i < HSE2_GBUF_SLOTS; ++i)
            g_gbCurrentMrtRes[i] = cand[i];
    }
}

static bool IsGBufferAvailableForShaders()
{
    return g_gbEnabled.load(std::memory_order_relaxed) &&
           (g_gbCapturedThisFrame || g_gbCapturedLastFrame) &&
           g_gbBindingsLive;
}

static void SyncGBufferBindingsOnBeginEffects(effect_runtime *runtime)
{
    if (runtime == nullptr)
        return;

    const bool enabled = g_gbEnabled.load(std::memory_order_relaxed);
    std::lock_guard<std::mutex> lock(g_gbResMutex);
    g_gbRuntime = runtime;

    if (!enabled)
    {
        if (g_gbBindingsLive || !g_gbStartupCleared)
        {
            UnbindGBufferFromRuntimeLocked(runtime);
            g_gbStartupCleared = true;
        }
        if (g_gbSlots[0].tex.handle != 0)
            DestroyGBufferResourcesLocked();
        g_gbBindingsDirty = false;
        return;
    }

    const bool ready = (g_gbSlots[0].srv.handle != 0 &&
                        g_gbSlots[1].srv.handle != 0 &&
                        g_gbSlots[2].srv.handle != 0);

    if (!ready)
    {
        // Proactively clear any stale SRV left over from a previous bridge instance during hot-reload
        if (g_gbBindingsLive || !g_gbStartupCleared)
        {
            UnbindGBufferFromRuntimeLocked(runtime);
            g_gbStartupCleared = true;
        }
        return;
    }

    if (g_gbBindingsDirty || !g_gbBindingsLive)
    {
        runtime->update_texture_bindings("HS_GBUF_RT0", g_gbSlots[0].srv, g_gbSlots[0].srv);
        runtime->update_texture_bindings("HS_GBUF_RT1", g_gbSlots[1].srv, g_gbSlots[1].srv);
        runtime->update_texture_bindings("HS_GBUF_RT2", g_gbSlots[2].srv, g_gbSlots[2].srv);
        g_gbBindingsLive   = true;
        g_gbBindingsDirty  = false;
        g_gbStartupCleared = true;
    }
}

static void MarkGBufferBindingsDirtyForReload()
{
    std::lock_guard<std::mutex> lock(g_gbResMutex);
    g_gbBindingsDirty = true;
}

static uint32_t FinalizeGBufferOnPresent(effect_runtime *runtime, bool wantGBuffer, bool useSecondaryMrt)
{
    g_gbUseSecondaryMrt.store(useSecondaryMrt, std::memory_order_relaxed);

    if (runtime != nullptr)
    {
        std::lock_guard<std::mutex> lock(g_gbResMutex);
        g_gbRuntime = runtime;
    }

    if (!wantGBuffer)
    {
        g_gbEnabled.store(false, std::memory_order_release);
        g_gbCapturedLastFrame = false;
        g_gbConsecutiveMisses = 0;
        g_gbReportedState     = HSE2_STATE_STANDBY_V1;
        ResetGBufferPerFrameState();

        std::lock_guard<std::mutex> lock(g_gbResMutex);
        if (g_gbBindingsLive && runtime != nullptr)
            UnbindGBufferFromRuntimeLocked(runtime);
        if (g_gbSlots[0].tex.handle != 0)
            DestroyGBufferResourcesLocked();

        return g_gbReportedState;
    }

    if (g_gbCapturedThisFrame)
    {
        g_gbCapturedLastFrame = true;
        g_gbConsecutiveMisses = 0;
        g_gbReportedState     = HSE2_STATE_ACTIVE;
    }
    else
    {
        g_gbCapturedLastFrame = false;
        if (g_gbConsecutiveMisses < 120u)
            ++g_gbConsecutiveMisses;
        g_gbReportedState = (g_gbConsecutiveMisses >= 60u) ? HSE2_STATE_FALLBACK_V1 : HSE2_STATE_WAITING;
    }

    ResetGBufferPerFrameState();
    g_gbEnabled.store(true, std::memory_order_release);
    return g_gbReportedState;
}
