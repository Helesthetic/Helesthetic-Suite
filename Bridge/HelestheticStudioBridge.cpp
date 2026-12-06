// ============================================================================
//  HelestheticStudioBridge.cpp  (v1.6.5 — Modular 7-Channel Bridge + Engine v2.0)
//  ReShade 6.0+ (API v10+) Add-on Bridge for Helesthetic Studio:
//    - Channel 1: HelestheticStudio  (GPose 20-Light Studio Lighting IPC v6)
//    - Channel 2: HelestheticColor   (Camera ISP & Color Grading Studio IPC v2)
//    - Channel 3: HelestheticOptics  (Camera Optics & 3D Target-AF DoF IPC v2)
//    - Channel 4: HelestheticSSGI    (Live-FOV & Motion-Aware SSGI/AO IPC v2)
//    - Channel 5: HelestheticGodRays (3D-Tracked Screen-Space GodRays IPC v1)
//    - Channel 6: HelestheticVertPrev(Live 90 deg Upright Vertical Previewer IPC v1)
//    - Channel 8: HelestheticEngineV2(Phase 0 Telemetry & 1-Frame Render Pass Logger)
//
//  Modular Layout (Single-TU Unity Build via build_bridge.bat):
//    - Core/BridgeCommon.hpp       : Lifecycle guards, PID MMF naming, Seqlock, clamping
//    - Channels/IpcStructs.hpp     : Channel 1-6 packed ABI structs + static_asserts
//    - Channels/ShmChannels.hpp    : Channel 1-6 shared memory state & Open/Close helpers
//    - Channels/UniformUpdates.hpp : Uniform resolution, setters & per-frame updates
//    - Channels/PresentStatus.hpp  : OnPresent status reporting & 1-click auto-enable
//    - Engine/EngineV2Types.hpp    : Channel 8 Engine v2.0 ABI structs + static_asserts
//    - Engine/FramePassLogger.hpp  : Zero-overhead 1-frame FFXIV render pass logger
// ============================================================================

#include "Core/BridgeCommon.hpp"
#include "Channels/IpcStructs.hpp"
#include "Channels/ShmChannels.hpp"
#include "Channels/UniformUpdates.hpp"
#include "Channels/PresentStatus.hpp"
#include "Engine/EngineV2Types.hpp"
#include "Engine/PreUiInjector.hpp"
#include "Engine/GBufferCapture.hpp"
#include "Engine/HdrCapture.hpp"
#include "Engine/FramePassLogger.hpp"

// ============================================================================
//  RESHADE RUNTIME CALLBACKS
// ============================================================================
static void OnBridgeReloadedEffects(effect_runtime *runtime)
{
    OnReloadedEffects(runtime);
    MarkGBufferBindingsDirtyForReload();
    MarkHdrBindingsDirtyForReload();
}

static void OnBridgeDestroyEffectRuntime(effect_runtime *runtime)
{
    OnGBufferDestroyRuntimeOrSwapchain(runtime, runtime != nullptr ? runtime->get_device() : nullptr);
    OnHdrDestroyRuntimeOrSwapchain(runtime, runtime != nullptr ? runtime->get_device() : nullptr);
    OnPreUiDestroyEffectRuntime(runtime);
}

static void OnBridgeDestroySwapchain(swapchain *swp)
{
    OnGBufferDestroyRuntimeOrSwapchain(nullptr, swp != nullptr ? swp->get_device() : nullptr);
    OnHdrDestroyRuntimeOrSwapchain(nullptr, swp != nullptr ? swp->get_device() : nullptr);
    OnPreUiDestroySwapchain(swp);
}

static void OnBeginEffects(effect_runtime *runtime, command_list *, resource_view, resource_view)
{
    CallbackGuard guard;
    if (!guard.entered || runtime == nullptr) return;

    if (runtime != g_lastRuntime)
    {
        ResetUniformCachesForRuntime(runtime);
        MarkGBufferBindingsDirtyForReload();
        MarkHdrBindingsDirtyForReload();
    }

    static uint32_t frameTick = 0;
    ++frameTick;

    SyncGBufferBindingsOnBeginEffects(runtime);
    SyncHdrBindingsOnBeginEffects(runtime);

    // Read latest live World->View Camera Basis from Channel 8 with zero frame lag
    float camR[4] = { 1.0f, 0.0f, 0.0f, 0.0f };
    float camU[4] = { 0.0f, 1.0f, 0.0f, 0.0f };
    float camF[4] = { 0.0f, 0.0f, 1.0f, 0.0f };
    bool  hasCamBasis = false;
    if (g_e2CfgView != nullptr)
    {
        HSEngineV2ConfigV1 e2cfg = {};
        if (TryReadSeqlock(g_e2CfgView, e2cfg) &&
            e2cfg.magic == HSE2_CFG_MAGIC && e2cfg.version == HSE2_CFG_VERSION &&
            e2cfg.camRight[3] > 0.5f)
        {
            for (int i = 0; i < 3; ++i)
            {
                camR[i] = SafeFloat(e2cfg.camRight[i], -1.0f, 1.0f, (i == 0) ? 1.0f : 0.0f);
                camU[i] = SafeFloat(e2cfg.camUp[i],    -1.0f, 1.0f, (i == 1) ? 1.0f : 0.0f);
                camF[i] = SafeFloat(e2cfg.camFwd[i],   -1.0f, 1.0f, (i == 2) ? 1.0f : 0.0f);
            }
            camR[3] = 1.0f;
            hasCamBasis = true;
        }
    }

    const int32_t hasGb   = (IsGBufferAvailableForShaders() && hasCamBasis) ? 1 : 0;
    const int32_t hasHdr  = IsHdrSceneAvailableForShaders() ? 1 : 0;
    const int32_t hdrInsp = GetHdrInspectorModeForShaders();

    UpdateStudioChannel(runtime, frameTick);
    if (g_u.hasGBuffer.handle != 0) runtime->set_uniform_value_int(g_u.hasGBuffer, &hasGb, 1);
    if (g_u.camRight.handle   != 0) runtime->set_uniform_value_float(g_u.camRight, camR, 4);
    if (g_u.camUp.handle      != 0) runtime->set_uniform_value_float(g_u.camUp,    camU, 4);
    if (g_u.camFwd.handle     != 0) runtime->set_uniform_value_float(g_u.camFwd,   camF, 4);

    UpdateColorChannel(runtime, frameTick);
    if (g_cu.hasHdrScene.handle  != 0) runtime->set_uniform_value_int(g_cu.hasHdrScene,  &hasHdr,  1);
    if (g_cu.hdrInspector.handle != 0) runtime->set_uniform_value_int(g_cu.hdrInspector, &hdrInsp, 1);

    UpdateOpticsChannel(runtime, frameTick);
    if (g_ou.hasHdrScene.handle  != 0) runtime->set_uniform_value_int(g_ou.hasHdrScene,  &hasHdr,  1);
    UpdateSsgiChannel(runtime, frameTick);
    if (g_gu.hasGBuffer.handle != 0) runtime->set_uniform_value_int(g_gu.hasGBuffer, &hasGb, 1);
    if (g_gu.camRight.handle   != 0) runtime->set_uniform_value_float(g_gu.camRight, camR, 4);
    if (g_gu.camUp.handle      != 0) runtime->set_uniform_value_float(g_gu.camUp,    camU, 4);
    if (g_gu.camFwd.handle     != 0) runtime->set_uniform_value_float(g_gu.camFwd,   camF, 4);

    UpdateGodRaysChannel(runtime, frameTick);
    UpdateVertPrevChannel(runtime, frameTick);
}

static void OnPresent(effect_runtime *runtime)
{
    CallbackGuard guard;
    if (!guard.entered || runtime == nullptr) return;

    if (runtime != g_lastRuntime)
        ResetUniformCachesForRuntime(runtime);

    static uint32_t presentTick = 0;
    ++presentTick;

    UpdateChannelsPresentStatus(runtime, presentTick);
    UpdateEngineV2OnPresent(runtime, presentTick);
}

// ============================================================================
//  SAFE EXTERNAL & RESHADE-NATIVE LIFECYCLE (OUTSIDE WINDOWS LOADER LOCK)
// ============================================================================
static int32_t InitBridgeInternal(HMODULE addonMod, HMODULE reshadeMod)
{
    if (addonMod == nullptr)
        addonMod = g_hModule;
    if (g_initialized.exchange(true, std::memory_order_acq_rel))
        return 3; // Already initialized

    if (reshadeMod == nullptr)
    {
        bool foundAnyReshade = false;
        HMODULE modules[1024];
        DWORD num = 0;
        if (K32EnumProcessModules(GetCurrentProcess(), modules, sizeof(modules), &num))
        {
            if (num > sizeof(modules))
                num = sizeof(modules);
            const DWORD count = num / sizeof(HMODULE);
            for (DWORD i = 0; i < count; ++i)
            {
                if (GetProcAddress(modules[i], "ReShadeRegisterAddon") != nullptr &&
                    GetProcAddress(modules[i], "ReShadeUnregisterAddon") != nullptr)
                {
                    reshadeMod = modules[i];
                    foundAnyReshade = true;
                    break;
                }
                if (GetProcAddress(modules[i], "ReShadeGetBasePath") != nullptr ||
                    GetProcAddress(modules[i], "ReShadeLogMessage") != nullptr)
                {
                    foundAnyReshade = true;
                }
            }
        }
        if (reshadeMod == nullptr)
        {
            g_initialized.store(false, std::memory_order_release);
            return foundAnyReshade ? 2 : 1; // 2 = ReShade without add-on support, 1 = No ReShade
        }
    }

    if (!reshade::register_addon(addonMod, reshadeMod))
    {
        g_initialized.store(false, std::memory_order_release);
        return 2; // Add-on support disabled or ReShade API version older than required
    }

    TryOpenStatusMemory();
    TryOpenSharedMemory();
    TryOpenIesSharedMemory();
    TryOpenColorStatusMemory();
    TryOpenColorSharedMemory();
    TryOpenOpticsStatusMemory();
    TryOpenOpticsSharedMemory();
    TryOpenSsgiStatusMemory();
    TryOpenSsgiSharedMemory();
    TryOpenGodRaysStatusMemory();
    TryOpenGodRaysSharedMemory();
    TryOpenVertPrevStatusMemory();
    TryOpenVertPrevSharedMemory();
    TryOpenEngineV2StatusMemory();
    TryOpenEngineV2ConfigMemory();

    g_active.store(true, std::memory_order_release);
    reshade::register_event<reshade::addon_event::reshade_reloaded_effects>(OnBridgeReloadedEffects);
    reshade::register_event<reshade::addon_event::reshade_begin_effects>(OnBeginEffects);
    reshade::register_event<reshade::addon_event::reshade_present>(OnPresent);

    // Engine v2.0 lifecycle + Native Pre-UI, G-Buffer Capture & Pass Logger hooks (~0 ns when idle)
    reshade::register_event<reshade::addon_event::init_effect_runtime>(OnPreUiInitEffectRuntime);
    reshade::register_event<reshade::addon_event::destroy_effect_runtime>(OnBridgeDestroyEffectRuntime);
    reshade::register_event<reshade::addon_event::destroy_swapchain>(OnBridgeDestroySwapchain);
    reshade::register_event<reshade::addon_event::bind_render_targets_and_depth_stencil>(OnEngineV2BindRenderTargets);
    reshade::register_event<reshade::addon_event::bind_pipeline>(OnEngineV2BindPipeline);
    reshade::register_event<reshade::addon_event::draw>(OnEngineV2Draw);
    reshade::register_event<reshade::addon_event::draw_indexed>(OnEngineV2DrawIndexed);
    return 0; // OK
}

static void ShutdownBridgeInternal()
{
    if (!g_initialized.exchange(false, std::memory_order_acq_rel))
        return;

    // 1. Block new callback entries and detach all ReShade events first
    g_hdrEnabled.store(false, std::memory_order_release);
    g_gbEnabled.store(false, std::memory_order_release);
    g_puiEnabled.store(false, std::memory_order_release);
    g_e2CaptureState.store(0, std::memory_order_release);
    g_active.store(false, std::memory_order_release);

    reshade::unregister_event<reshade::addon_event::draw_indexed>(OnEngineV2DrawIndexed);
    reshade::unregister_event<reshade::addon_event::draw>(OnEngineV2Draw);
    reshade::unregister_event<reshade::addon_event::bind_pipeline>(OnEngineV2BindPipeline);
    reshade::unregister_event<reshade::addon_event::bind_render_targets_and_depth_stencil>(OnEngineV2BindRenderTargets);
    reshade::unregister_event<reshade::addon_event::destroy_swapchain>(OnBridgeDestroySwapchain);
    reshade::unregister_event<reshade::addon_event::destroy_effect_runtime>(OnBridgeDestroyEffectRuntime);
    reshade::unregister_event<reshade::addon_event::init_effect_runtime>(OnPreUiInitEffectRuntime);
    reshade::unregister_event<reshade::addon_event::reshade_present>(OnPresent);
    reshade::unregister_event<reshade::addon_event::reshade_begin_effects>(OnBeginEffects);
    reshade::unregister_event<reshade::addon_event::reshade_reloaded_effects>(OnBridgeReloadedEffects);

    // 2. Drain any in-flight render-thread callbacks BEFORE unregistering addon or unmapping shared memory
    for (int i = 0; i < 1000 && g_inCallback.load(std::memory_order_acquire) > 0; ++i)
        Sleep(1);

    const bool drained = (g_inCallback.load(std::memory_order_acquire) == 0);
    if (!drained)
    {
        // A render-thread callback is still stalled (e.g. heavy shader compile / GPU hang).
        // Skip unmapping shared memory and unregister_addon to avoid a Use-After-Unmap crash.
        return;
    }

    // 3. Reset G-Buffer & HDR uniforms & unbind SRVs from ReShade BEFORE destroying D3D11 views or unregistering addon!
    effect_runtime *resetRt = (g_gbRuntime != nullptr) ? g_gbRuntime : g_hdrRuntime;
    if (resetRt != nullptr)
    {
        const int32_t zero = 0;
        if (g_u.hasGBuffer.handle    != 0) resetRt->set_uniform_value_int(g_u.hasGBuffer,    &zero, 1);
        if (g_gu.hasGBuffer.handle   != 0) resetRt->set_uniform_value_int(g_gu.hasGBuffer,   &zero, 1);
        if (g_cu.hasHdrScene.handle  != 0) resetRt->set_uniform_value_int(g_cu.hasHdrScene,  &zero, 1);
        if (g_cu.hdrInspector.handle != 0) resetRt->set_uniform_value_int(g_cu.hdrInspector, &zero, 1);
        if (g_ou.hasHdrScene.handle  != 0) resetRt->set_uniform_value_int(g_ou.hasHdrScene,  &zero, 1);
    }
    ShutdownHdrCapture();
    ShutdownGBufferCapture();
    ShutdownPreUiInjector();
    ResetEngineV2State();
    ResetUniformCachesForRuntime(nullptr);

    reshade::unregister_addon(g_hModule);

    g_hasLastStudioSnap = false;
    g_hasLastColorSnap = false;
    g_hasLastOpticsSnap = false;
    g_hasLastSsgiSnap = false;
    g_hasLastGodRaysSnap = false;
    g_hasLastVertPrevSnap = false;
    g_hasInitEnableReq = false;
    g_cHasInitEnableReq = false;
    g_oHasInitEnableReq = false;
    g_gHasInitEnableReq = false;
    g_rHasInitEnableReq = false;
    g_vHasInitEnableReq = false;
    g_hasInitReloadReq = false;

    CloseSharedMemory();
    CloseIesSharedMemory();
    CloseStatusMemory();
    CloseColorSharedMemory();
    CloseColorStatusMemory();
    CloseOpticsSharedMemory();
    CloseOpticsStatusMemory();
    CloseSsgiSharedMemory();
    CloseSsgiStatusMemory();
    CloseGodRaysSharedMemory();
    CloseGodRaysStatusMemory();
    CloseVertPrevSharedMemory();
    CloseVertPrevStatusMemory();
    CloseEngineV2ConfigMemory();
    CloseEngineV2StatusMemory();
}

// Explicit exports used by Helesthetic Studio Dalamud plugin (safe outside Loader Lock)
extern "C" __declspec(dllexport) int32_t HSBridge_Init()
{
    return InitBridgeInternal(g_hModule, nullptr);
}

extern "C" __declspec(dllexport) void HSBridge_Shutdown()
{
    ShutdownBridgeInternal();
}

extern "C" __declspec(dllexport) uint32_t HSBridge_GetVersion()
{
    return HS_BRIDGE_VERSION;
}

extern "C" __declspec(dllexport) uint32_t HSBridge_GetReShadeBasePath(char *outBuf, uint32_t bufSize)
{
    if (outBuf == nullptr || bufSize == 0)
        return 0;
    outBuf[0] = '\0';
    if (reshade::internal::get_reshade_module_handle() == nullptr)
        return 0;
    size_t len = static_cast<size_t>(bufSize);
    reshade::get_reshade_base_path(outBuf, &len);
    outBuf[bufSize - 1] = '\0';
    return static_cast<uint32_t>(std::strlen(outBuf));
}

// ReShade 6 native non-DllMain entrypoints (for backward-compatible manual game\ installs)
extern "C" __declspec(dllexport) BOOL AddonInit(HMODULE addon_module, HMODULE reshade_module)
{
    g_hModule = addon_module;
    return InitBridgeInternal(addon_module, reshade_module) == 0 ? TRUE : FALSE;
}

extern "C" __declspec(dllexport) void AddonUninit(HMODULE, HMODULE)
{
    ShutdownBridgeInternal();
}

BOOL APIENTRY DllMain(HMODULE hModule, DWORD fdwReason, LPVOID)
{
    switch (fdwReason)
    {
    case DLL_PROCESS_ATTACH:
        g_hModule = hModule;
        DisableThreadLibraryCalls(hModule);
        break;

    case DLL_PROCESS_DETACH:
        // Never call Sleep() or ReShade APIs inside DllMain (Windows Loader Lock deadlock hazard).
        // Full teardown runs outside Loader Lock via HSBridge_Shutdown() or AddonUninit().
        g_gbEnabled.store(false, std::memory_order_release);
        g_puiEnabled.store(false, std::memory_order_release);
        g_e2CaptureState.store(0, std::memory_order_release);
        g_active.store(false, std::memory_order_release);
        break;
    }
    return TRUE;
}
