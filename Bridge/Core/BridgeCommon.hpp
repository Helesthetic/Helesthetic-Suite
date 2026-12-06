#pragma once

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <atomic>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <vector>

#include <reshade.hpp>

using namespace reshade::api;

extern "C" __declspec(dllexport) const char *NAME = "Helesthetic Unified Bridge v1.6.9";
extern "C" __declspec(dllexport) const char *DESCRIPTION =
    "v1.6.9 - Unified 7-Channel ReShade Bridge for Helesthetic Studio (20 Studio Lights + ColorStudio + OpticsDOF Optical Stack & Portrait Auto-Blur + Live-FOV SSGI + 3D GodRays + Vertical Previewer + Engine v2.0 Native Pre-UI, PBR G-Buffer & Deferred Pre-Tonemap HDR).";

static constexpr uint32_t HS_BRIDGE_VERSION = 10609u; // v1.6.9 (Deferred HDR single-copy, zero format churn, Pre-UI ResizeBuffers hardening)

// Safe lifecycle state (outside Windows Loader Lock + atomic render-thread callback drain)
static HMODULE           g_hModule = nullptr;
static std::atomic<bool> g_active{ false };
static std::atomic<int>  g_inCallback{ 0 };
static std::atomic<bool> g_initialized{ false };

struct CallbackGuard
{
    bool entered;
    CallbackGuard()
    {
        g_inCallback.fetch_add(1, std::memory_order_acq_rel);
        entered = g_active.load(std::memory_order_acquire);
        if (!entered)
            g_inCallback.fetch_sub(1, std::memory_order_acq_rel);
    }
    ~CallbackGuard()
    {
        if (entered)
            g_inCallback.fetch_sub(1, std::memory_order_acq_rel);
    }
};

// ============================================================================
//  IPC v1.2.0 HELPERS: PID-SCOPED NAMES, LOCK-FREE SEQLOCK & GPU CLAMPING
// ============================================================================
static void MakePidMapName(wchar_t (&out)[96], const wchar_t *prefix)
{
    std::swprintf(out, 96, L"%ls_%lu", prefix, static_cast<unsigned long>(GetCurrentProcessId()));
}

template <typename T>
static bool TryReadSeqlock(const T *src, T &out)
{
    if (src == nullptr)
        return false;

    const volatile uint32_t *seqPtr = reinterpret_cast<const volatile uint32_t *>(&src->sequence);
    for (int attempt = 0; attempt < 4; ++attempt)
    {
        const uint32_t seq1 = *seqPtr;
        std::atomic_thread_fence(std::memory_order_acquire);
        if ((seq1 & 1u) != 0u)
        {
            YieldProcessor();
            continue;
        }
        std::memcpy(&out, src, sizeof(T));
        std::atomic_thread_fence(std::memory_order_acquire);
        const uint32_t seq2 = *seqPtr;
        if (seq1 == seq2 && (seq2 & 1u) == 0u)
            return true;
        YieldProcessor();
    }
    return false;
}

static inline float SafeFloat(float v, float lo, float hi, float fallback)
{
    if (!std::isfinite(v))
        return fallback;
    return (v < lo) ? lo : ((v > hi) ? hi : v);
}

static inline float SafeFloatFinite(float v, float fallback = 0.0f)
{
    return std::isfinite(v) ? v : fallback;
}

static inline int32_t SafeInt(int32_t v, int32_t lo, int32_t hi)
{
    return (v < lo) ? lo : ((v > hi) ? hi : v);
}

