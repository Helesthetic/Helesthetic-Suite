#pragma once

#include <atomic>
#include <cstdint>
#include <cstring>
#include <mutex>

#include "../Core/BridgeCommon.hpp"
#include "EngineV2Types.hpp"

// ============================================================================
//  ENGINE v2.0 — PHASE 2: NATIVE PRE-UI RENDERING INJECTOR
//  Detects FFXIV's exact 3D-world-complete -> SwapChain blit (#159) -> UI (#160)
//  boundary and executes ReShade effects BEFORE nameplates & 2D HUD draw,
//  eliminating the need for FFKeepUI / FFRestoreUI / REST.
//
//  Safety Guarantees:
//    - 1 relaxed atomic check (~0 ns) when disabled (Standby v1.x Mode).
//    - Re-entrancy guard prevents ReShade's own internal passes from re-triggering.
//    - Unbinds DSV before render_effects (prevents D3D11 Depth SRV/DSV hazard)
//      and restores FFXIV's exact RTVs + DSV immediately afterwards.
//    - Automatic fallback to standard ReShade Present on title/loading screens
//      or if a future FFXIV patch alters the pass sequence.
// ============================================================================

// Shared re-entrancy guard (also checked by FramePassLogger so ReShade's own passes aren't logged)
static thread_local bool g_e2InReShadeRender = false;

struct ScopedReShadeRenderGuard
{
    bool prev;
    ScopedReShadeRenderGuard() : prev(g_e2InReShadeRender) { g_e2InReShadeRender = true; }
    ~ScopedReShadeRenderGuard() { g_e2InReShadeRender = prev; }
};

struct PreUiBackbufferViewCache
{
    uint64_t      resourceHandle = 0;
    resource_view rtvNonSrgb     = { 0 };
    resource_view rtvSrgb        = { 0 };
    bool          ownsSrgb       = false;
};

static constexpr uint32_t       HSE2_PUI_MAX_CACHED_VIEWS = 8u;
static std::atomic<bool>        g_puiEnabled{ false };
static std::mutex               g_puiRuntimeMutex;
static effect_runtime          *g_puiRuntime              = nullptr;
static device                  *g_puiDevice               = nullptr;
static PreUiBackbufferViewCache g_puiViews[HSE2_PUI_MAX_CACHED_VIEWS] = {};
static uint32_t                 g_puiViewCount            = 0;

// Backbuffer handles tracked for Pre-UI (kept updated every Present while Pre-UI is enabled)
static uint64_t                 g_puiBackbuffers[HSE2_PUI_MAX_CACHED_VIEWS] = {};
static uint32_t                 g_puiBackbufferCount      = 0;

// Per-frame state machine (render-thread owned, reset at end of each OnPresent)
static bool                     g_puiSeen3dScene          = false;
static bool                     g_puiCurrentPassIs3dScene = false;
static bool                     g_puiInSwapchainBlit      = false;
static bool                     g_puiBlitDrawn            = false;
static bool                     g_puiInjectedThisFrame    = false;
static uint64_t                 g_puiBlitBackbufferHandle = 0;

// Telemetry / PatchWatch state
static uint32_t                 g_puiConsecutiveMisses    = 0;
static uint32_t                 g_puiReportedState        = HSE2_STATE_STANDBY_V1;
static bool                     g_puiKeepUiConflict       = false;

static bool IsPreUiKnownBackbuffer(uint64_t resHandle)
{
    if (resHandle == 0) return false;
    for (uint32_t i = 0; i < g_puiBackbufferCount; ++i)
    {
        if (g_puiBackbuffers[i] == resHandle)
            return true;
    }
    return false;
}

static void DestroyPreUiCachedViewsLocked()
{
    if (g_puiDevice != nullptr)
    {
        for (uint32_t i = 0; i < g_puiViewCount; ++i)
        {
            if (g_puiViews[i].ownsSrgb && g_puiViews[i].rtvSrgb.handle != 0)
                g_puiDevice->destroy_resource_view(g_puiViews[i].rtvSrgb);
            if (g_puiViews[i].rtvNonSrgb.handle != 0)
                g_puiDevice->destroy_resource_view(g_puiViews[i].rtvNonSrgb);
        }
    }
    std::memset(g_puiViews, 0, sizeof(g_puiViews));
    g_puiViewCount = 0;
}

static void ResetPreUiPerFrameState()
{
    g_puiSeen3dScene          = false;
    g_puiCurrentPassIs3dScene = false;
    g_puiInSwapchainBlit      = false;
    g_puiBlitDrawn            = false;
    g_puiInjectedThisFrame    = false;
    g_puiBlitBackbufferHandle = 0;
}

static void ShutdownPreUiInjector()
{
    g_puiEnabled.store(false, std::memory_order_release);
    std::lock_guard<std::mutex> lock(g_puiRuntimeMutex);
    DestroyPreUiCachedViewsLocked();
    g_puiRuntime         = nullptr;
    g_puiDevice          = nullptr;
    g_puiBackbufferCount = 0;
    std::memset(g_puiBackbuffers, 0, sizeof(g_puiBackbuffers));
    ResetPreUiPerFrameState();
    g_puiConsecutiveMisses = 0;
    g_puiReportedState     = HSE2_STATE_STANDBY_V1;
    g_puiKeepUiConflict    = false;
}

static void OnPreUiInitEffectRuntime(effect_runtime *runtime)
{
    CallbackGuard guard;
    if (!guard.entered || runtime == nullptr) return;

    std::lock_guard<std::mutex> lock(g_puiRuntimeMutex);
    if (g_puiRuntime != runtime)
    {
        DestroyPreUiCachedViewsLocked();
        g_puiRuntime = runtime;
        g_puiDevice  = runtime->get_device();
    }
}

static void OnPreUiDestroyEffectRuntime(effect_runtime *runtime)
{
    CallbackGuard guard;
    if (!guard.entered) return;

    std::lock_guard<std::mutex> lock(g_puiRuntimeMutex);
    if (runtime == nullptr || runtime == g_puiRuntime)
    {
        DestroyPreUiCachedViewsLocked();
        g_puiRuntime         = nullptr;
        g_puiDevice          = nullptr;
        g_puiBackbufferCount = 0;
    }
}

static void OnPreUiDestroySwapchain(swapchain *swp)
{
    CallbackGuard guard;
    if (!guard.entered) return;

    std::lock_guard<std::mutex> lock(g_puiRuntimeMutex);
    if (swp == nullptr || g_puiDevice == nullptr || swp->get_device() == g_puiDevice)
    {
        DestroyPreUiCachedViewsLocked();
        g_puiBackbufferCount = 0;
    }
}

static bool GetOrCreatePreUiBackbufferViews(
    device *dev, resource backbuffer, resource_view &outNonSrgb, resource_view &outSrgb)
{
    outNonSrgb = { 0 };
    outSrgb    = { 0 };
    if (dev == nullptr || backbuffer.handle == 0)
        return false;

    std::lock_guard<std::mutex> lock(g_puiRuntimeMutex);
    if (g_puiDevice != dev)
    {
        DestroyPreUiCachedViewsLocked();
        g_puiDevice = dev;
    }

    for (uint32_t i = 0; i < g_puiViewCount; ++i)
    {
        if (g_puiViews[i].resourceHandle == backbuffer.handle)
        {
            outNonSrgb = g_puiViews[i].rtvNonSrgb;
            outSrgb    = g_puiViews[i].rtvSrgb;
            return outNonSrgb.handle != 0;
        }
    }

    if (g_puiViewCount >= HSE2_PUI_MAX_CACHED_VIEWS)
        DestroyPreUiCachedViewsLocked();

    const resource_desc desc = dev->get_resource_desc(backbuffer);
    if (desc.type != resource_type::texture_2d && desc.type != resource_type::surface)
        return false;

    const format nonSrgbFmt = format_to_default_typed(desc.texture.format, 0);
    const format srgbFmt    = format_to_default_typed(desc.texture.format, 1);

    resource_view nonSrgbView = { 0 };
    if (!dev->create_resource_view(
            backbuffer, resource_usage::render_target, resource_view_desc(nonSrgbFmt), &nonSrgbView))
    {
        return false;
    }

    resource_view srgbView = nonSrgbView;
    bool ownsSrgb = false;
    if (srgbFmt != nonSrgbFmt)
    {
        resource_view createdSrgb = { 0 };
        if (dev->create_resource_view(
                backbuffer, resource_usage::render_target, resource_view_desc(srgbFmt), &createdSrgb))
        {
            srgbView = createdSrgb;
            ownsSrgb = true;
        }
    }

    PreUiBackbufferViewCache &slot = g_puiViews[g_puiViewCount++];
    slot.resourceHandle = backbuffer.handle;
    slot.rtvNonSrgb     = nonSrgbView;
    slot.rtvSrgb        = srgbView;
    slot.ownsSrgb       = ownsSrgb;

    outNonSrgb = nonSrgbView;
    outSrgb    = srgbView;
    return true;
}

static bool IsPreUiFloatFormat(format fmt)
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

static void NotifyPreUiDraw()
{
    if (!g_puiEnabled.load(std::memory_order_relaxed) || g_e2InReShadeRender)
        return;

    if (g_puiCurrentPassIs3dScene)
        g_puiSeen3dScene = true;

    if (g_puiInSwapchainBlit)
        g_puiBlitDrawn = true;
}

static void ProcessPreUiBindRenderTargets(
    command_list *cmd_list, uint32_t count, const resource_view *rtvs, resource_view dsv)
{
    if (!g_puiEnabled.load(std::memory_order_relaxed) || g_e2InReShadeRender || g_puiInjectedThisFrame)
        return;
    if (cmd_list == nullptr)
        return;

    device *dev = cmd_list->get_device();
    if (dev == nullptr)
        return;

    // 1. Trigger moment: FFXIV just finished drawing pass #159 (3D world blit onto SwapChain)
    //    and is now switching render targets to pass #160 (Nameplates) or #166 (2D HUD).
    if (g_puiBlitDrawn && g_puiBlitBackbufferHandle != 0)
    {
        g_puiInjectedThisFrame = true;
        g_puiInSwapchainBlit   = false;
        g_puiBlitDrawn         = false;

        effect_runtime *rt = nullptr;
        {
            std::lock_guard<std::mutex> lock(g_puiRuntimeMutex);
            rt = g_puiRuntime;
        }

        if (rt != nullptr && rt->get_effects_state())
        {
            resource_view rtvNonSrgb = { 0 };
            resource_view rtvSrgb    = { 0 };
            const resource bbRes     = { g_puiBlitBackbufferHandle };

            if (GetOrCreatePreUiBackbufferViews(dev, bbRes, rtvNonSrgb, rtvSrgb))
            {
                ScopedReShadeRenderGuard reentrancyGuard;

                // CRITICAL D3D11 SAFETY: Unbind active RTV/DSV first so ReShade's Generic Depth
                // can bind the 3D scene DSV as an SRV without a D3D11 OM/SRV resource hazard!
                cmd_list->bind_render_targets_and_depth_stencil(0, nullptr, { 0 });

                // Execute all ReShade effects cleanly BEFORE UI/Nameplates!
                // ReShade automatically skips its usual Present-time effect pass for this frame.
                rt->render_effects(cmd_list, rtvNonSrgb, rtvSrgb);

                // Restore the exact RTVs + DSV FFXIV just bound for pass #160 / #166
                cmd_list->bind_render_targets_and_depth_stencil(count, rtvs, dsv);
            }
        }
        return;
    }

    // 2. Track whether the newly bound pass is part of FFXIV's 3D world rendering
    g_puiCurrentPassIs3dScene = false;
    g_puiInSwapchainBlit      = false;

    if (count == 0 || rtvs == nullptr)
        return;

    if (dsv.handle != 0)
    {
        // Either G-Buffer MRT>=3 + DSV (#29, #68) OR Linear HDR Float RT + DSV (#81, #90, #119..#131)
        if (count >= 3u)
        {
            g_puiCurrentPassIs3dScene = true;
            return;
        }
        if (rtvs[0].handle != 0)
        {
            const resource r0 = dev->get_resource_from_view(rtvs[0]);
            if (r0.handle != 0)
            {
                const resource_desc rdesc = dev->get_resource_desc(r0);
                const resource_view_desc vdesc = dev->get_resource_view_desc(rtvs[0]);
                const format effFmt = (vdesc.format != format::unknown) ? vdesc.format : rdesc.texture.format;
                if (IsPreUiFloatFormat(effFmt))
                    g_puiCurrentPassIs3dScene = true;
            }
        }
        return;
    }

    // 3. Detect pass #159: single SwapChain backbuffer RT, NO DSV, AFTER 3D scene was rendered
    if (g_puiSeen3dScene && count == 1u && dsv.handle == 0 && rtvs[0].handle != 0)
    {
        const resource r0 = dev->get_resource_from_view(rtvs[0]);
        if (IsPreUiKnownBackbuffer(r0.handle))
        {
            g_puiInSwapchainBlit      = true;
            g_puiBlitBackbufferHandle = r0.handle;
        }
    }
}

static bool DetectKeepUiTechniqueEnabled(effect_runtime *runtime)
{
    if (runtime == nullptr) return false;

    const effect_technique keepUi = runtime->find_technique(nullptr, "FFKeepUI");
    if (keepUi.handle != 0 && runtime->get_technique_state(keepUi))
        return true;

    const effect_technique restoreUi = runtime->find_technique(nullptr, "FFRestoreUI");
    if (restoreUi.handle != 0 && runtime->get_technique_state(restoreUi))
        return true;

    return false;
}

static uint32_t FinalizePreUiOnPresent(effect_runtime *runtime, bool wantPreUi, uint32_t presentTick)
{
    if (runtime != nullptr)
    {
        std::lock_guard<std::mutex> lock(g_puiRuntimeMutex);
        if (g_puiRuntime != runtime)
        {
            DestroyPreUiCachedViewsLocked();
            g_puiRuntime = runtime;
            g_puiDevice  = runtime->get_device();
        }
    }

    if (!wantPreUi)
    {
        g_puiEnabled.store(false, std::memory_order_release);
        ResetPreUiPerFrameState();
        g_puiConsecutiveMisses = 0;
        g_puiReportedState     = HSE2_STATE_STANDBY_V1;
        g_puiKeepUiConflict    = false;
        return g_puiReportedState;
    }

    // Refresh swapchain backbuffer handle table for the next frame; invalidate cached RTVs immediately
    // if DXGI ResizeBuffers (e.g. XIVWindowResizer 1080p <-> 4K/8K) replaced any backbuffer handle!
    if (runtime != nullptr)
    {
        const uint32_t bbCount = runtime->get_back_buffer_count();
        const uint32_t newCount = (bbCount < HSE2_PUI_MAX_CACHED_VIEWS) ? bbCount : HSE2_PUI_MAX_CACHED_VIEWS;
        bool handlesChanged = (newCount != g_puiBackbufferCount);
        for (uint32_t i = 0; i < newCount; ++i)
        {
            const uint64_t h = runtime->get_back_buffer(i).handle;
            if (g_puiBackbuffers[i] != h)
                handlesChanged = true;
            g_puiBackbuffers[i] = h;
        }
        g_puiBackbufferCount = newCount;

        if (handlesChanged)
        {
            std::lock_guard<std::mutex> lock(g_puiRuntimeMutex);
            DestroyPreUiCachedViewsLocked();
        }

        if ((presentTick % 30u) == 0u)
            g_puiKeepUiConflict = DetectKeepUiTechniqueEnabled(runtime);
    }

    // Evaluate status of the frame that just finished
    if (g_puiInjectedThisFrame)
    {
        g_puiConsecutiveMisses = 0;
        g_puiReportedState = g_puiKeepUiConflict ? HSE2_STATE_ACTIVE_KEEPUI_CONFLICT : HSE2_STATE_ACTIVE;
    }
    else if (g_puiSeen3dScene)
    {
        // Saw a 3D scene but never caught the #159 -> #160 transition (e.g. UI completely hidden with
        // Scroll Lock or unusual cutscene -> ReShade automatically rendered at Present as fallback)
        if (g_puiConsecutiveMisses < 120u)
            ++g_puiConsecutiveMisses;
        g_puiReportedState = (g_puiConsecutiveMisses >= 45u) ? HSE2_STATE_FALLBACK_V1 : HSE2_STATE_WAITING;
    }
    else
    {
        // Title screen / loading screen (no 3D scene yet)
        g_puiConsecutiveMisses = 0;
        g_puiReportedState     = HSE2_STATE_WAITING;
    }

    ResetPreUiPerFrameState();
    g_puiEnabled.store(true, std::memory_order_release);
    return g_puiReportedState;
}
