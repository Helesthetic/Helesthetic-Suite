// ============================================================================
//  HelestheticStudioBridge.cpp  (v1.6.0 — Unified 5-Channel Bridge)
//  ReShade 6.0+ (API v10+) Add-on Bridge for:
//    - Channel 1: HelestheticStudio  (GPose 20-Light Studio Lighting IPC v6)
//    - Channel 2: HelestheticColor   (Camera ISP & Color Grading Studio IPC v2)
//    - Channel 3: HelestheticOptics  (Camera Optics & 3D Target-AF DoF IPC v2)
//    - Channel 4: HelestheticSSGI    (Live-FOV & Motion-Aware SSGI/AO IPC v2)
//    - Channel 5: HelestheticGodRays (3D-Tracked Screen-Space GodRays IPC v1)
//
//  Changelog:
//    - v1.6.0: Added independent Channel 5 (Local\HelestheticGodRaysIPC_v1 +
//              Local\HelestheticGodRaysStatus_v1 -> Helesthetic_GodRays.fx)
//              with 3D light/anchor screen tracking, seqlock & GPU clamping.
//    - v1.5.0: Added independent Channel 4 (Local\HelestheticSsgiIPC_v1 +
//              Local\HelestheticSsgiStatus_v1 -> Helesthetic_SSGI_Studio.fx)
//              with Live Camera FOV, 3D Camera-Motion Anti-Ghosting, status
//              detection & 1-click Enable. 100% backward compatible with v1.x.
//    - v1.4.0: Added independent Channel 3 (Helesthetic_OpticsDOF.fx).
//    - v1.3.0: Unified Dual-Channel Bridge (StudioLight + ColorStudio).
//    - v1.2.3: Real-time Shader & ReShade status reporting + 1-click Enable.
// ============================================================================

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

extern "C" __declspec(dllexport) const char *NAME = "Helesthetic Unified Bridge v1.5.3";
extern "C" __declspec(dllexport) const char *DESCRIPTION =
    "v1.5.3 - Unified 7-Channel ReShade Bridge for Helesthetic Studio (20 Studio Lights + World-Locked 3D Spiral Neon, Stage & 3D Prop/SDF Engine v2 with 16 Props, Dual-Zone 16-bit RGBA8 Smooth 3D Typography + Analytical Normals + Cast Shadows, ColorStudio, OpticsDOF, Live-FOV SSGI, 3D GodRays, Vertical Previewer, Smart Fast Reload).";

static constexpr uint32_t HS_BRIDGE_VERSION = 10503u; // v1.5.3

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

// ============================================================================
//  CHANNEL 1 — HELESTHETIC STUDIO LIGHT (IPC v6 PID-SCOPED + STATUS v2)
// ============================================================================
static constexpr uint32_t HS_IPC_MAGIC      = 0x48534C36u; // 'HSL6'
static constexpr uint32_t HS_IPC_VERSION    = 6u;
static constexpr int      HS_MAX_LIGHTS     = 20;
static constexpr const wchar_t *HS_IPC_PREFIX = L"Local\\HelestheticStudioIPC_v6";

static constexpr uint32_t HS_STATUS_MAGIC   = 0x48535332u; // 'HSS2'
static constexpr uint32_t HS_STATUS_VERSION = 2u;
static constexpr const wchar_t *HS_STATUS_PREFIX = L"Local\\HelestheticStudioStatus_v2";

// Companion IES Photometric LUT Channel (4 simultaneous 32-sample polar curves = 32 float4)
static constexpr uint32_t HI_IPC_MAGIC      = 0x48494532u; // 'HIE2'
static constexpr uint32_t HI_IPC_VERSION    = 2u;
static constexpr int      HI_MAX_SLOTS      = 4;
static constexpr int      HI_SAMPLES        = 32;
static constexpr const wchar_t *HI_IPC_PREFIX = L"Local\\HelestheticIesIPC_v2";

// ============================================================================
//  CHANNEL 2 — HELESTHETIC COLOR STUDIO (IPC v2 PID-SCOPED + STATUS v2)
// ============================================================================
static constexpr uint32_t HC_IPC_MAGIC       = 0x48434C32u; // 'HCL2'
static constexpr uint32_t HC_IPC_VERSION     = 2u;
static constexpr int      HC_CALIB_BANDS     = 6;
static constexpr int      HC_CURVE_SAMPLES   = 65;
static constexpr const wchar_t *HC_IPC_PREFIX  = L"Local\\HelestheticColorIPC_v2";

static constexpr uint32_t HC_STATUS_MAGIC    = 0x48435332u; // 'HCS2'
static constexpr uint32_t HC_STATUS_VERSION  = 2u;
static constexpr const wchar_t *HC_STATUS_PREFIX = L"Local\\HelestheticColorStatus_v2";

// ============================================================================
//  CHANNEL 3 — HELESTHETIC OPTICS DOF (IPC v2 PID-SCOPED + STATUS v2)
// ============================================================================
static constexpr uint32_t HO_IPC_MAGIC       = 0x484F4432u; // 'HOD2'
static constexpr uint32_t HO_IPC_VERSION     = 2u;
static constexpr const wchar_t *HO_IPC_PREFIX  = L"Local\\HelestheticOpticsIPC_v2";

static constexpr uint32_t HO_STATUS_MAGIC    = 0x484F5332u; // 'HOS2'
static constexpr uint32_t HO_STATUS_VERSION  = 2u;
static constexpr const wchar_t *HO_STATUS_PREFIX = L"Local\\HelestheticOpticsStatus_v2";

// ============================================================================
//  CHANNEL 4 — HELESTHETIC SSGI STUDIO (IPC v2 PID-SCOPED + STATUS v2)
// ============================================================================
static constexpr uint32_t HG_IPC_MAGIC       = 0x48534732u; // 'HSG2'
static constexpr uint32_t HG_IPC_VERSION     = 2u;
static constexpr const wchar_t *HG_IPC_PREFIX  = L"Local\\HelestheticSsgiIPC_v2";

static constexpr uint32_t HG_STATUS_MAGIC    = 0x48475332u; // 'HGS2'
static constexpr uint32_t HG_STATUS_VERSION  = 2u;
static constexpr const wchar_t *HG_STATUS_PREFIX = L"Local\\HelestheticSsgiStatus_v2";

// ============================================================================
//  CHANNEL 5 — HELESTHETIC GODRAYS (IPC v1 PID-SCOPED + STATUS v1)
// ============================================================================
static constexpr uint32_t HGR_IPC_MAGIC       = 0x48475231u; // 'HGR1'
static constexpr uint32_t HGR_IPC_VERSION     = 1u;
static constexpr const wchar_t *HGR_IPC_PREFIX    = L"Local\\HelestheticGodRaysIPC_v1";

static constexpr uint32_t HGR_STATUS_MAGIC    = 0x48525331u; // 'HRS1'
static constexpr uint32_t HGR_STATUS_VERSION  = 1u;
static constexpr const wchar_t *HGR_STATUS_PREFIX = L"Local\\HelestheticGodRaysStatus_v1";

// ============================================================================
//  CHANNEL 6 — HELESTHETIC VERTICAL PREVIEWER (IPC v1 PID-SCOPED + STATUS v1)
// ============================================================================
static constexpr uint32_t HVP_IPC_MAGIC       = 0x48565031u; // 'HVP1'
static constexpr uint32_t HVP_IPC_VERSION     = 1u;
static constexpr const wchar_t *HVP_IPC_PREFIX    = L"Local\\HelestheticVertPrevIPC_v1";

static constexpr uint32_t HVP_STATUS_MAGIC    = 0x48565331u; // 'HVS1'
static constexpr uint32_t HVP_STATUS_VERSION  = 1u;
static constexpr const wchar_t *HVP_STATUS_PREFIX = L"Local\\HelestheticVertPrevStatus_v1";

// ============================================================================
//  CHANNEL 7 — HELESTHETIC STAGE & 3D PROP/SDF ENGINE (IPC v2 PID-SCOPED, 16 PROPS)
// ============================================================================
static constexpr uint32_t HST_IPC_MAGIC       = 0x48535432u; // 'HST2'
static constexpr uint32_t HST_IPC_VERSION     = 2u;
static constexpr int      HST_MAX_PROPS       = 16;
static constexpr const wchar_t *HST_IPC_PREFIX    = L"Local\\HelestheticStageIPC_v2";

static constexpr uint32_t HST_STATUS_MAGIC    = 0x48545331u; // 'HTS1'
static constexpr uint32_t HST_STATUS_VERSION  = 1u;
static constexpr const wchar_t *HST_STATUS_PREFIX = L"Local\\HelestheticStageStatus_v1";

// Dynamic Dual-Zone HD 3D Text SDF Atlas (2048x2048 RGBA8: 16-bit RG SDF + BA smooth float32 normals!)
static constexpr uint32_t HSTX_IPC_MAGIC      = 0x48535458u; // 'HSTX'
static constexpr uint32_t HSTX_IPC_VERSION    = 4u;          // v4: 2048x2048 RGBA8 Dual-Zone 16-bit RG + BA normal
static constexpr uint32_t HSTX_ATLAS_W        = 2048u;
static constexpr uint32_t HSTX_ATLAS_H        = 2048u;
static constexpr uint32_t HSTX_BPP            = 4u;          // 4 bytes/pixel (RGBA8 - primary native ReShade 6 pass-through)
static constexpr uint32_t HSTX_ATLAS_BYTES    = HSTX_ATLAS_W * HSTX_ATLAS_H * HSTX_BPP;
static constexpr const wchar_t *HSTX_IPC_PREFIX   = L"Local\\HelestheticStageText_v4";

#pragma pack(push, 4)

// --- Channel 1 Structs (100% Unchanged for Backward Compatibility) ---
struct HSBridgeLightV4
{
    int32_t enabled;
    int32_t type;          // 0=Softbox, 1=Spotlight, 2=Point, 3=Directional
    int32_t gobo;          // 0=None, 1=Blinds, 2=Slats, 3=Ring
    int32_t castShadow;

    float viewPos[3];
    float intensity;

    float viewTarget[3];
    float size;

    float color[3];
    float kelvin;

    float range;
    float spotAngle;
    float spotSoftness;
    float visibleGlow;     // Visible 3D neon emission intensity (0 = invisible studio light)

    float shadowStrength;
    float shadowSoftness;
    float wrapSoftness;
    float extraParam;      // Ring tube thickness OR Spline cylindrical bend roll angle (radians)
};

struct HSBridgeDataV4
{
    uint32_t magic;
    uint32_t version;
    uint32_t sequence;
    uint32_t active;           // 0 = Inactive/Passthrough, 1 = Active (GPose), 2 = Standby Passthrough

    float fovDegrees;
    float depthScale;
    float sceneDimming;
    float backdropDimming;

    float backdropStart;
    float backdropRange;
    float anchorDepth;
    float stateHash;

    float showShaderGizmos;
    float masterExposureEV;
    int32_t selectedLightIdx;
    int32_t lightCount;

    float specularStrength;
    float surfaceRoughness;
    float wrapDiffuse;
    float backlightOcclusion;

    float skinSSSStrength;
    float skinSSSColor[3];

    float highlightRolloff;
    float normalSmoothRadius;
    float normalEdgePreserve;
    uint32_t requestEnableSeq;

    int32_t enableProgressiveShadows;
    int32_t maxAccumFrames;
    int32_t shadowSteps;
    int32_t debugView;

    float penumbraScale;
    float shadowMaxDistance;
    float shadowThickness;
    float shadowBias;

    float shadowStrength;
    float shadowBlurRadius;
    float skyCutoff;
    float splitPosition;

    HSBridgeLightV4 lights[HS_MAX_LIGHTS];
};

static_assert(sizeof(HSBridgeLightV4) == 96, "HSBridgeLightV4 size mismatch");
static_assert(sizeof(HSBridgeDataV4) == 160 + HS_MAX_LIGHTS * 96, "HSBridgeDataV4 size mismatch");

struct HSBridgeStatusV1
{
    uint32_t magic;
    uint32_t version;
    uint32_t bridgeHeartbeat;
    uint32_t shaderState;
    uint32_t effectsEnabled;
    uint32_t bridgeVersion;
    uint32_t hasUniforms;
    uint32_t pad;
};

struct HSIesDataV1
{
    uint32_t magic;
    uint32_t version;
    uint32_t sequence;
    uint32_t activeMask;
    float    lut[HI_MAX_SLOTS][HI_SAMPLES]; // 4 slots x 32 polar samples (0..180 deg)
};

static_assert(sizeof(HSIesDataV1) == 16 + 4 * 32 * 4, "HSIesDataV1 size mismatch");

// --- Channel 2 Structs (HelestheticColor IPC v1) ---
struct HCBridgeDataV1
{
    // Header & Control (32 bytes)
    uint32_t magic;             // 'HCL1'
    uint32_t version;           // 1
    uint32_t sequence;          // Heartbeat incremented each frame
    uint32_t active;            // 0 = Disabled/Passthrough, 1 = Active Grading

    uint32_t curveSequence;     // Increments only when CurveLUT changes
    uint32_t requestEnableSeq;  // 1-click Enable ReShade + Helesthetic_ColorStudio
    float    masterStrength;    // 0..1
    float    _pad0;

    // Diagnostics & Mode Flags (32 bytes)
    int32_t  splitMode;         // 0=Off, 1=Vertical, 2=Horizontal, 3=Diagonal
    int32_t  showClipping;      // 0/1
    int32_t  curveMode;         // 0=Master Only, 1=RGB Only, 2=Master+RGB
    int32_t  masterBlendMode;   // 0=Normal RGB, 1=sRGB Luma, 2=Oklab Perceptual L

    float    splitPos;          // 0..1
    float    clipShadow;        // e.g. 0.005
    float    clipHighlight;     // e.g. 0.005
    int32_t  enableDither;      // 0/1

    // Stage 1 — Data-Driven Universal Camera ISP Engine (240 bytes)
    float    camMat0[4];        // r0, r1, r2, profileStrength
    float    camMat1[4];        // g0, g1, g2, skinProtect
    float    camMat2[4];        // b0, b1, b2, colorDensity (Helmholtz-Kohlrausch)
    float    camTone[4];        // kneeStart, rollOffStrength, highlightDesat, shadowToe
    float    camBW[4];          // bwStrength, bwMixR, bwMixG, bwMixB
    float    camOptics[4];      // microContrast, vignetteStrength, vignetteRadius, halationStrength
    float    camHal0[4];        // halationThreshold, halationRadius, halationTintR, halationTintG
    float    camHal1[4];        // shadowTintR, shadowTintG, shadowTintB, halationTintB
    float    camTint[4];        // highlightTintR, highlightTintG, highlightTintB, camSatScale
    float    camCalib[HC_CALIB_BANDS][4]; // 6 bands: (hueShift, satScale, density/luma, 0)

    // Stage 2 — Primary Grading & Clarity (48 bytes)
    float    prim0[4];          // temp, tint, exposure, contrast
    float    prim1[4];          // contrastPivot, highlights, shadows, whites
    float    prim2[4];          // blacks, clarity, clarityRadius, clarityEdgeProtect

    // Stage 3 & 4 — 3-Way Wheels, Vibrance/Sat, User HSL, Filmic & Soft Light (176 bytes)
    float    wheelLift[4];      // r, g, b, wheelsStrength
    float    wheelGamma[4];     // r, g, b, vibrance
    float    wheelGain[4];      // r, g, b, saturation

    int32_t  enableUserHSL;     // 0/1
    int32_t  tonemapMode;       // 0=None, 1=AgX, 2=ACES, 3=Neutral, 4=SoftPrint
    float    tonemapBlend;      // 0..1
    float    softLightOpacity;  // 0..1

    float    softLightCfg[4];   // shadowProtect, highlightProtect, chromaControl, 0
    float    userHSL[HC_CALIB_BANDS][4]; // 6 bands: (hue, sat, lum, 0)

    // Stage 5 — Baked Freehand Spline Curve LUT (1,040 bytes)
    float    curveLUT[HC_CURVE_SAMPLES][4]; // (R, G, B, Master)
};

struct HCBridgeStatusV1
{
    uint32_t magic;
    uint32_t version;
    uint32_t bridgeHeartbeat;
    uint32_t shaderState;       // 0 = Not Loaded, 1 = Loaded Disabled, 2 = Loaded & Enabled
    uint32_t effectsEnabled;    // 0 = Global Off, 1 = On
    uint32_t bridgeVersion;     // 10400 (v1.4.0)
    uint32_t hasUniforms;       // 0 = HCB_Active not found, 1 = found
    uint32_t pad;
};

// --- Channel 3 Structs (HelestheticOptics DoF IPC v1) ---
struct HOBridgeDataV1
{
    uint32_t magic;             // 'HOD1'
    uint32_t version;           // 1
    uint32_t sequence;
    uint32_t active;            // 0 = Passthrough, 1 = Active DoF
    uint32_t requestEnableSeq;  // 1-Click Enable Helesthetic_OpticsDOF
    uint32_t _pad0;

    float    lens0[4];          // focalLength, fNumber, sensorWidth, farMeters
    float    lens1[4];          // blurScale, maxBlur, focusDistance, focusSpeed
    float    focus0[4];         // focusPointX, focusPointY, autoFocusRadius, 0
    int32_t  focusInt[4];       // autoFocus, autoFocusMode, debugMode, samples
    float    bokeh0[4];         // bladeRotDeg, bladeCurvature, anamorphicRatio, highlightBoost
    float    bokeh1[4];         // highlightThreshold, edgeBright, catEye, chromAb
    int32_t  bokehInt[4];       // blades, useJitter, enablePostFilter, 0
};

struct HOBridgeStatusV1
{
    uint32_t magic;             // 'HOS1'
    uint32_t version;           // 1
    uint32_t bridgeHeartbeat;
    uint32_t shaderState;       // 0 = Not Loaded, 1 = Loaded Disabled, 2 = Loaded & Enabled
    uint32_t effectsEnabled;
    uint32_t bridgeVersion;
    uint32_t hasUniforms;
    uint32_t pad;
};

// --- Channel 4 Structs (Live-FOV & Motion-Aware SSGI Studio) ---
struct HGBridgeDataV1
{
    uint32_t magic;             // 'HSG1'
    uint32_t version;           // 1
    uint32_t sequence;
    uint32_t active;            // 0 = Passthrough, 1 = Active
    uint32_t requestEnableSeq;
    uint32_t pad0;

    float    gi0[4];            // giIntensity, giSaturation, skyBounceIntensity, emissiveBoost
    float    gi1[4];            // highlightClamp, aoIntensity, aoPower, multiBounceAOStrength
    float    ray0[4];           // rayRadius, aoRadius, maxScreenRadius, thickness
    float    ray1[4];           // normalBias, liveFovDeg, cameraMotionDelta, splitPosition
    float    denoise0[4];       // temporalStrength, antiGhosting, denoiseRadius, edgeSharpness
    float    fade0[4];          // highlightProtection, fadeOutStart, fadeOutEnd, 0
    int32_t  modesInt[4];       // sliceCount, stepsPerDirection, enableTemporal, debugView
};

struct HGBridgeStatusV1
{
    uint32_t magic;             // 'HGS1'
    uint32_t version;           // 1
    uint32_t bridgeHeartbeat;
    uint32_t shaderState;       // 0 = Not Loaded, 1 = Loaded Disabled, 2 = Loaded & Enabled
    uint32_t effectsEnabled;
    uint32_t bridgeVersion;
    uint32_t hasUniforms;
    uint32_t pad;
};

// --- Channel 5 Structs (Helesthetic GodRays IPC v1) ---
struct HGRBridgeDataV1
{
    uint32_t magic;             // 'HGR1'
    uint32_t version;           // 1
    uint32_t sequence;
    uint32_t active;            // 0 = Standalone, 1 = Bridge Active, 2 = Bridge Standby/OFF
    uint32_t requestEnableSeq;  // 1-Click Enable Helesthetic_GodRays
    uint32_t requestReloadSeq;  // 1-Click Reload ReShade/GShade Effects (v1.3.1+)

    float    source0[4];        // lightPosX, lightPosY, sourceRadius, falloff
    float    ray0[4];           // density, decay, weight, intensity
    float    color0[4];         // rayTintR, rayTintG, rayTintB, coreGradient
    float    thresh0[4];        // threshold, softness, skyDepth, depthSoftness
    float    depth0[4];         // fgOcclusion, occlusionRange, bilateralSharpness, reserved
    int32_t  flagsInt[4];       // samples, debugView, flagsBitmask, reserved
};

struct HGRBridgeStatusV1
{
    uint32_t magic;             // 'HRS1'
    uint32_t version;           // 1
    uint32_t bridgeHeartbeat;
    uint32_t shaderState;       // 0 = Not Loaded, 1 = Loaded Disabled, 2 = Loaded & Enabled
    uint32_t effectsEnabled;
    uint32_t bridgeVersion;
    uint32_t hasUniforms;
    uint32_t reloadCompletedCount; // Increments inside OnReloadedEffects (v1.3.1+)
};

// --- Channel 6 Structs (Helesthetic Vertical Previewer IPC v1) ---
struct HVPBridgeDataV1
{
    uint32_t magic;             // 'HVP1'
    uint32_t version;           // 1
    uint32_t sequence;
    uint32_t active;            // 0 = Off/Passthrough, 1 = Active
    uint32_t requestEnableSeq;  // 1-Click Auto-Enable Helesthetic_VerticalPreview
    uint32_t pad0;

    float    params0[4];        // targetAspect, offsetX, sideDimOpacity, borderOpacity
    float    params1[4];        // guideOpacity, previewScale, 0, 0
    int32_t  modesInt[4];       // rotMode (0=Crop,1=+90CW,2=-90CCW), guideMode, guideScope, 0
};

struct HVPBridgeStatusV1
{
    uint32_t magic;             // 'HVS1'
    uint32_t version;           // 1
    uint32_t bridgeHeartbeat;
    uint32_t shaderState;       // 0 = Not Loaded, 1 = Loaded Disabled, 2 = Loaded & Enabled
    uint32_t effectsEnabled;
    uint32_t bridgeVersion;
    uint32_t hasUniforms;
    uint32_t pad;
};

// --- Channel 7 Structs (Helesthetic Stage & 3D Prop/SDF Engine IPC v1) ---
struct HSStagePropV1
{
    int32_t enabled;       // 0/1
    int32_t shapeType;     // 0=Cyclorama Cove, 1=Flat Backdrop, 2..6=Reserved SDF Primitives/Text
    int32_t styleMode;     // Cyclorama: 0=Seamless Cove, 1=2-Tone Gradient, 2=Infinite Solid, 3=Chroma Key
    int32_t flags;         // bit0=Wireframe, bit1=ReceiveLighting, bit2=CastGroundShadow

    float viewPos[4];      // xyz = View-Space anchor (floor center), w = width / radius
    float viewRight[4];    // xyz = View-Space local +X, w = height / coveRadius
    float viewUp[4];       // xyz = View-Space local +Y, w = depth / wallDist
    float viewFwd[4];      // xyz = View-Space local +Z (wall back dir), w = subjectCutoffDist

    float baseColor[4];    // rgb = Primary sRGB, a = roughness (0.1..1.0)
    float accentColor[4];  // rgb = Secondary/Gradient sRGB, a = metallic/emissive
    float params0[4];      // x = lightResponse (0..1.5), y = groundShadow (0..1), z = edgeFeather, w = groundShadowRadius
};

struct HSStageDataV1
{
    uint32_t magic;             // 'HST1'
    uint32_t version;           // 1
    uint32_t sequence;
    uint32_t active;            // 0 = Off/Passthrough, 1 = Active, 2 = Standby

    uint32_t requestEnableSeq;  // 1-Click Auto-Enable Helesthetic_Stage3D
    int32_t  propCount;         // 0..8
    int32_t  selectedPropIdx;   // -1..7
    int32_t  debugView;         // 0=Final, 1=Cutout Mask, 2=Stage Normals, 3=Stage Depth

    float    fovDegrees;
    float    depthScale;
    float    skyCutoff;
    float    showWireframes;    // 0/1

    float    subjectViewPos[4]; // xyz = Character feet/root in View-Space, w = subjectViewDepth

    // Reserved for Fase 2 (3D Floor Mist / Atmosphere)
    float    mistParams0[4];    // x=enabled, y=density, z=height, w=startDist
    float    mistParams1[4];    // rgb=mistColor, a=lightReact
    float    mistParams2[4];    // x=noiseStrength, y=noiseScale, z=seed, w=floorOffsetY

    HSStagePropV1 props[HST_MAX_PROPS];
};

struct HSStageStatusV1
{
    uint32_t magic;             // 'HTS1'
    uint32_t version;           // 1
    uint32_t bridgeHeartbeat;
    uint32_t shaderState;       // 0 = Not Loaded, 1 = Loaded Disabled, 2 = Loaded & Enabled
    uint32_t effectsEnabled;
    uint32_t bridgeVersion;
    uint32_t hasUniforms;
    uint32_t pad;
};

struct HSStageTextHeaderV1
{
    uint32_t magic;             // 'HSTX'
    uint32_t version;           // 2
    uint32_t sequence;          // seqlock (odd = writing, even = stable)
    uint32_t width;             // 1024
    uint32_t height;            // 1024
    uint32_t slotCount;         // 4
    uint32_t spreadPx;          // 12
    uint32_t bytesPerPixel;     // 2 (R16_UNORM)
};

struct HSStageTextShmV1
{
    HSStageTextHeaderV1 hdr;
    uint8_t pixels[HSTX_ATLAS_BYTES];
};

#pragma pack(pop)

static_assert(sizeof(HOBridgeDataV1) == 136, "HOBridgeDataV1 size mismatch");
static_assert(sizeof(HOBridgeStatusV1) == 32, "HOBridgeStatusV1 size mismatch");
static_assert(sizeof(HGBridgeDataV1) == 136, "HGBridgeDataV1 size mismatch");
static_assert(sizeof(HGBridgeStatusV1) == 32, "HGBridgeStatusV1 size mismatch");
static_assert(sizeof(HGRBridgeDataV1) == 120, "HGRBridgeDataV1 size mismatch");
static_assert(sizeof(HGRBridgeStatusV1) == 32, "HGRBridgeStatusV1 size mismatch");
static_assert(sizeof(HSStagePropV1) == 128, "HSStagePropV1 size mismatch");
static_assert(sizeof(HSStageDataV1) == 112 + HST_MAX_PROPS * 128, "HSStageDataV1 size mismatch");
static_assert(sizeof(HSStageStatusV1) == 32, "HSStageStatusV1 size mismatch");
static_assert(sizeof(HSStageTextHeaderV1) == 32, "HSStageTextHeaderV1 size mismatch");
static_assert(sizeof(HSStageTextShmV1) == 32 + HSTX_ATLAS_BYTES, "HSStageTextShmV1 size mismatch");

// ============================================================================
//  GLOBAL STATE — CHANNEL 1 (STUDIO LIGHT)
// ============================================================================
static HANDLE g_shmHandle = nullptr;
static const HSBridgeDataV4 *g_shmView = nullptr;
static uint32_t g_lastSeq = 0;
static uint32_t g_staleFrames = 999;

static HANDLE g_statusHandle = nullptr;
static HSBridgeStatusV1 *g_statusView = nullptr;
static uint32_t g_statusHeartbeat = 0;
static uint32_t g_lastEnableReqSeq = 0;
static bool     g_hasInitEnableReq = false;

struct StudioUniforms
{
    effect_technique technique = { 0 };
    effect_uniform_variable active = { 0 };
    effect_uniform_variable fov = { 0 };
    effect_uniform_variable depthScale = { 0 };
    effect_uniform_variable sceneDimming = { 0 };
    effect_uniform_variable backdropDimming = { 0 };
    effect_uniform_variable backdropStart = { 0 };
    effect_uniform_variable backdropRange = { 0 };
    effect_uniform_variable anchorDepth = { 0 };
    effect_uniform_variable stateHash = { 0 };
    effect_uniform_variable showGizmos = { 0 };
    effect_uniform_variable masterExposureEV = { 0 };
    effect_uniform_variable selectedLightIdx = { 0 };
    effect_uniform_variable lightCount = { 0 };

    effect_uniform_variable mat0 = { 0 };
    effect_uniform_variable mat1 = { 0 };
    effect_uniform_variable mat2 = { 0 };
    effect_uniform_variable shadInt = { 0 };
    effect_uniform_variable shad0 = { 0 };
    effect_uniform_variable shad1 = { 0 };

    effect_uniform_variable arrPosInt = { 0 };
    effect_uniform_variable arrTgtSize = { 0 };
    effect_uniform_variable arrColKelv = { 0 };
    effect_uniform_variable arrParams = { 0 };
    effect_uniform_variable arrShadCfg = { 0 };
    effect_uniform_variable arrFlags = { 0 };
    effect_uniform_variable arrIesLut = { 0 };
    effect_uniform_variable stageMask0 = { 0 };    // active, cutoffZ, feather, replaceFloor
    effect_uniform_variable stageFloorPos = { 0 }; // propPos.xyz, 0
    effect_uniform_variable stageFloorUp = { 0 };  // propUp.xyz, 0

    bool resolved = false;
};

static StudioUniforms g_u;
static HANDLE g_iesShmHandle = nullptr;
static const HSIesDataV1 *g_iesShmView = nullptr;
static uint32_t g_iesLastSeq = 0;

// ============================================================================
//  GLOBAL STATE — CHANNEL 2 (COLOR STUDIO)
// ============================================================================
static HANDLE g_cShmHandle = nullptr;
static const HCBridgeDataV1 *g_cShmView = nullptr;
static uint32_t g_cLastSeq = 0;
static uint32_t g_cStaleFrames = 999;
static uint32_t g_cLastCurveSeq = 0xFFFFFFFFu;
static bool     g_cCurveDirty = true;

static HANDLE g_cStatusHandle = nullptr;
static HCBridgeStatusV1 *g_cStatusView = nullptr;
static uint32_t g_cStatusHeartbeat = 0;
static uint32_t g_cLastEnableReqSeq = 0;
static bool     g_cHasInitEnableReq = false;

struct ColorUniforms
{
    effect_technique technique = { 0 };
    effect_uniform_variable active = { 0 };
    effect_uniform_variable masterStrength = { 0 };
    effect_uniform_variable modesInt = { 0 };     // (splitMode, showClipping, curveMode, masterBlendMode)
    effect_uniform_variable diagFloat = { 0 };    // (splitPos, clipShadow, clipHighlight, enableDither)

    effect_uniform_variable camMat0 = { 0 };
    effect_uniform_variable camMat1 = { 0 };
    effect_uniform_variable camMat2 = { 0 };
    effect_uniform_variable camTone = { 0 };
    effect_uniform_variable camBW = { 0 };
    effect_uniform_variable camOptics = { 0 };
    effect_uniform_variable camHal0 = { 0 };
    effect_uniform_variable camHal1 = { 0 };
    effect_uniform_variable camTint = { 0 };
    effect_uniform_variable camCalib = { 0 };

    effect_uniform_variable prim0 = { 0 };
    effect_uniform_variable prim1 = { 0 };
    effect_uniform_variable prim2 = { 0 };

    effect_uniform_variable wheelLift = { 0 };
    effect_uniform_variable wheelGamma = { 0 };
    effect_uniform_variable wheelGain = { 0 };

    effect_uniform_variable finishInt = { 0 };    // (enableUserHSL, tonemapMode, 0, 0)
    effect_uniform_variable finish0 = { 0 };      // (tonemapBlend, softLightOpacity, 0, 0)
    effect_uniform_variable finish1 = { 0 };      // (shadowProtect, highlightProtect, chromaControl, 0)
    effect_uniform_variable userHSL = { 0 };
    effect_uniform_variable curveLUT = { 0 };

    bool resolved = false;
};

static ColorUniforms g_cu;

// ============================================================================
//  GLOBAL STATE — CHANNEL 3 (OPTICS DOF)
// ============================================================================
static HANDLE g_oShmHandle = nullptr;
static const HOBridgeDataV1 *g_oShmView = nullptr;
static uint32_t g_oLastSeq = 0;
static uint32_t g_oStaleFrames = 999;

static HANDLE g_oStatusHandle = nullptr;
static HOBridgeStatusV1 *g_oStatusView = nullptr;
static uint32_t g_oStatusHeartbeat = 0;
static uint32_t g_oLastEnableReqSeq = 0;
static bool     g_oHasInitEnableReq = false;

struct OpticsUniforms
{
    effect_technique technique = { 0 };
    effect_uniform_variable active   = { 0 };
    effect_uniform_variable lens0    = { 0 };
    effect_uniform_variable lens1    = { 0 };
    effect_uniform_variable focus0   = { 0 };
    effect_uniform_variable focusInt = { 0 };
    effect_uniform_variable bokeh0   = { 0 };
    effect_uniform_variable bokeh1   = { 0 };
    effect_uniform_variable bokehInt = { 0 };
    bool resolved = false;
};

static OpticsUniforms g_ou;

// ============================================================================
//  GLOBAL STATE — CHANNEL 4 (SSGI STUDIO)
// ============================================================================
static HANDLE g_gShmHandle = nullptr;
static const HGBridgeDataV1 *g_gShmView = nullptr;
static uint32_t g_gLastSeq = 0;
static uint32_t g_gStaleFrames = 999;

static HANDLE g_gStatusHandle = nullptr;
static HGBridgeStatusV1 *g_gStatusView = nullptr;
static uint32_t g_gStatusHeartbeat = 0;
static uint32_t g_gLastEnableReqSeq = 0;
static bool     g_gHasInitEnableReq = false;

struct SsgiUniforms
{
    effect_technique technique = { 0 };
    effect_uniform_variable active   = { 0 };
    effect_uniform_variable gi0      = { 0 };
    effect_uniform_variable gi1      = { 0 };
    effect_uniform_variable ray0     = { 0 };
    effect_uniform_variable ray1     = { 0 };
    effect_uniform_variable denoise0 = { 0 };
    effect_uniform_variable fade0    = { 0 };
    effect_uniform_variable modesInt = { 0 };
    bool resolved = false;
};

static SsgiUniforms g_gu;

// ============================================================================
//  GLOBAL STATE — CHANNEL 5 (GODRAYS)
// ============================================================================
static HANDLE g_rShmHandle = nullptr;
static const HGRBridgeDataV1 *g_rShmView = nullptr;
static uint32_t g_rLastSeq = 0;
static uint32_t g_rStaleFrames = 999;

static HANDLE g_rStatusHandle = nullptr;
static HGRBridgeStatusV1 *g_rStatusView = nullptr;
static uint32_t g_rStatusHeartbeat = 0;
static uint32_t g_rLastEnableReqSeq = 0;
static bool     g_rHasInitEnableReq = false;
static uint32_t g_lastReloadReqSeq  = 0;
static bool     g_hasInitReloadReq  = false;
static std::atomic<uint32_t> g_reloadCompletedCount{ 0 };

struct GodRaysUniforms
{
    effect_technique technique = { 0 };
    effect_uniform_variable active   = { 0 };
    effect_uniform_variable source0  = { 0 };
    effect_uniform_variable ray0     = { 0 };
    effect_uniform_variable color0   = { 0 };
    effect_uniform_variable thresh0  = { 0 };
    effect_uniform_variable depth0   = { 0 };
    effect_uniform_variable flagsInt = { 0 };
    bool resolved = false;
};

static GodRaysUniforms g_ru;

// ============================================================================
//  GLOBAL STATE — CHANNEL 6 (VERTICAL PREVIEWER)
// ============================================================================
static HANDLE g_vShmHandle = nullptr;
static const HVPBridgeDataV1 *g_vShmView = nullptr;
static uint32_t g_vLastSeq = 0;
static uint32_t g_vStaleFrames = 999;

static HANDLE g_vStatusHandle = nullptr;
static HVPBridgeStatusV1 *g_vStatusView = nullptr;
static uint32_t g_vStatusHeartbeat = 0;
static uint32_t g_vLastEnableReqSeq = 0;
static bool     g_vHasInitEnableReq = false;

struct VerticalPreviewUniforms
{
    effect_technique technique = { 0 };
    effect_uniform_variable active   = { 0 };
    effect_uniform_variable params0  = { 0 };
    effect_uniform_variable params1  = { 0 };
    effect_uniform_variable modesInt = { 0 };
    bool resolved = false;
};

static VerticalPreviewUniforms g_vu;
static HVPBridgeDataV1 g_lastVertPrevSnap = {};
static bool            g_hasLastVertPrevSnap = false;

// ============================================================================
//  GLOBAL STATE — CHANNEL 7 (STAGE & 3D PROP/SDF ENGINE)
// ============================================================================
static HANDLE g_sShmHandle = nullptr;
static const HSStageDataV1 *g_sShmView = nullptr;
static uint32_t g_sLastSeq = 0;
static uint32_t g_sStaleFrames = 999;

static HANDLE g_sStatusHandle = nullptr;
static HSStageStatusV1 *g_sStatusView = nullptr;
static uint32_t g_sStatusHeartbeat = 0;
static uint32_t g_sLastEnableReqSeq = 0;
static bool     g_sHasInitEnableReq = false;

static HANDLE g_sTextShmHandle = nullptr;
static const HSStageTextShmV1 *g_sTextShmView = nullptr;
static uint32_t g_sTextLastSeq = 0;
static std::vector<uint8_t> g_sTextCopyBuf;

struct StageUniforms
{
    effect_technique technique = { 0 };
    effect_technique techniqueProps = { 0 }; // Helesthetic_Stage3D_Props (runs AFTER StudioLight for 100% solid 3D Text/Props!)
    effect_texture_variable textSdfTex     = { 0 }; // 1024x1024 R16 HD 3D Text SDF Atlas
    effect_uniform_variable active         = { 0 };
    effect_uniform_variable metaInt        = { 0 }; // propCount, selectedPropIdx, debugView, lightCount
    effect_uniform_variable camParams      = { 0 }; // fov, depthScale, skyCutoff, showWireframes
    effect_uniform_variable subjectPos     = { 0 }; // xyz=subjectViewPos, w=subjectDepth
    effect_uniform_variable lightGlobals   = { 0 }; // masterExpEV, lightActive, 0, 0
    effect_uniform_variable mistParams0    = { 0 };
    effect_uniform_variable mistParams1    = { 0 };
    effect_uniform_variable mistParams2    = { 0 };

    effect_uniform_variable propMeta       = { 0 }; // int4[8]: enabled, shapeType, styleMode, flags
    effect_uniform_variable propPos        = { 0 }; // float4[8]
    effect_uniform_variable propRight      = { 0 }; // float4[8]
    effect_uniform_variable propUp         = { 0 }; // float4[8]
    effect_uniform_variable propFwd        = { 0 }; // float4[8]
    effect_uniform_variable propColA       = { 0 }; // float4[8]
    effect_uniform_variable propColB       = { 0 }; // float4[8]
    effect_uniform_variable propParams0    = { 0 }; // float4[8]

    // Shared 20 Studio Lights (pushed from g_lastStudioSnap so 3D props react to live studio lights!)
    effect_uniform_variable lightMeta      = { 0 }; // int4[20]: enabled, type, gobo, castShadow
    effect_uniform_variable lightPosInt    = { 0 }; // float4[20]: viewPos.xyz, intensity
    effect_uniform_variable lightTgtSize   = { 0 }; // float4[20]: viewTarget.xyz, size
    effect_uniform_variable lightColKel    = { 0 }; // float4[20]: color.rgb, kelvin
    effect_uniform_variable lightCone      = { 0 }; // float4[20]: range, spotAngle, spotSoftness, extraParam
    bool resolved = false;
};

static StageUniforms g_su;
static HSStageDataV1 g_lastStageSnap = {};
static bool          g_hasLastStageSnap = false;

// ============================================================================
//  SHARED MEMORY HELPERS — CHANNEL 1 (STUDIO LIGHT)
// ============================================================================
static bool TryOpenSharedMemory()
{
    if (g_shmView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HS_IPC_PREFIX);
    g_shmHandle = OpenFileMappingW(FILE_MAP_READ, FALSE, mapName);
    if (g_shmHandle == nullptr)
        return false;

    g_shmView = static_cast<const HSBridgeDataV4 *>(
        MapViewOfFile(g_shmHandle, FILE_MAP_READ, 0, 0, sizeof(HSBridgeDataV4)));

    if (g_shmView == nullptr)
    {
        CloseHandle(g_shmHandle);
        g_shmHandle = nullptr;
        return false;
    }

    reshade::log_message(reshade::log_level::info,
        "HelestheticUnifiedBridge v1.2.0: Connected to Channel 1 (HelestheticStudio IPC v6).");
    return true;
}

static void CloseSharedMemory()
{
    if (g_shmView != nullptr) { UnmapViewOfFile(g_shmView); g_shmView = nullptr; }
    if (g_shmHandle != nullptr) { CloseHandle(g_shmHandle); g_shmHandle = nullptr; }
}

static bool TryOpenStatusMemory()
{
    if (g_statusView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HS_STATUS_PREFIX);
    g_statusHandle = CreateFileMappingW(
        INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0, sizeof(HSBridgeStatusV1), mapName);
    if (g_statusHandle == nullptr)
        return false;

    g_statusView = static_cast<HSBridgeStatusV1 *>(
        MapViewOfFile(g_statusHandle, FILE_MAP_WRITE, 0, 0, sizeof(HSBridgeStatusV1)));

    if (g_statusView == nullptr)
    {
        CloseHandle(g_statusHandle);
        g_statusHandle = nullptr;
        return false;
    }

    std::memset(g_statusView, 0, sizeof(HSBridgeStatusV1));
    return true;
}

static void CloseStatusMemory()
{
    if (g_statusView != nullptr)
    {
        std::memset(g_statusView, 0, sizeof(HSBridgeStatusV1));
        UnmapViewOfFile(g_statusView);
        g_statusView = nullptr;
    }
    if (g_statusHandle != nullptr) { CloseHandle(g_statusHandle); g_statusHandle = nullptr; }
}

static bool TryOpenIesSharedMemory()
{
    if (g_iesShmView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HI_IPC_PREFIX);
    g_iesShmHandle = OpenFileMappingW(FILE_MAP_READ, FALSE, mapName);
    if (g_iesShmHandle == nullptr)
        return false;

    g_iesShmView = reinterpret_cast<const HSIesDataV1 *>(
        MapViewOfFile(g_iesShmHandle, FILE_MAP_READ, 0, 0, sizeof(HSIesDataV1)));

    if (g_iesShmView == nullptr)
    {
        CloseHandle(g_iesShmHandle);
        g_iesShmHandle = nullptr;
        return false;
    }
    return true;
}

static void CloseIesSharedMemory()
{
    if (g_iesShmView != nullptr) { UnmapViewOfFile(g_iesShmView); g_iesShmView = nullptr; }
    if (g_iesShmHandle != nullptr) { CloseHandle(g_iesShmHandle); g_iesShmHandle = nullptr; }
}

// ============================================================================
//  SHARED MEMORY HELPERS — CHANNEL 2 (COLOR STUDIO)
// ============================================================================
static bool TryOpenColorSharedMemory()
{
    if (g_cShmView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HC_IPC_PREFIX);
    g_cShmHandle = OpenFileMappingW(FILE_MAP_READ, FALSE, mapName);
    if (g_cShmHandle == nullptr)
        return false;

    g_cShmView = static_cast<const HCBridgeDataV1 *>(
        MapViewOfFile(g_cShmHandle, FILE_MAP_READ, 0, 0, sizeof(HCBridgeDataV1)));

    if (g_cShmView == nullptr)
    {
        CloseHandle(g_cShmHandle);
        g_cShmHandle = nullptr;
        return false;
    }

    g_cCurveDirty = true;
    reshade::log_message(reshade::log_level::info,
        "HelestheticUnifiedBridge v1.2.0: Connected to Channel 2 (HelestheticColor IPC v2).");
    return true;
}

static void CloseColorSharedMemory()
{
    if (g_cShmView != nullptr) { UnmapViewOfFile(g_cShmView); g_cShmView = nullptr; }
    if (g_cShmHandle != nullptr) { CloseHandle(g_cShmHandle); g_cShmHandle = nullptr; }
}

static bool TryOpenColorStatusMemory()
{
    if (g_cStatusView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HC_STATUS_PREFIX);
    g_cStatusHandle = CreateFileMappingW(
        INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0, sizeof(HCBridgeStatusV1), mapName);
    if (g_cStatusHandle == nullptr)
        return false;

    g_cStatusView = static_cast<HCBridgeStatusV1 *>(
        MapViewOfFile(g_cStatusHandle, FILE_MAP_WRITE, 0, 0, sizeof(HCBridgeStatusV1)));

    if (g_cStatusView == nullptr)
    {
        CloseHandle(g_cStatusHandle);
        g_cStatusHandle = nullptr;
        return false;
    }

    std::memset(g_cStatusView, 0, sizeof(HCBridgeStatusV1));
    return true;
}

static void CloseColorStatusMemory()
{
    if (g_cStatusView != nullptr)
    {
        std::memset(g_cStatusView, 0, sizeof(HCBridgeStatusV1));
        UnmapViewOfFile(g_cStatusView);
        g_cStatusView = nullptr;
    }
    if (g_cStatusHandle != nullptr) { CloseHandle(g_cStatusHandle); g_cStatusHandle = nullptr; }
}

// ============================================================================
//  SHARED MEMORY HELPERS — CHANNEL 3 (OPTICS DOF)
// ============================================================================
static bool TryOpenOpticsSharedMemory()
{
    if (g_oShmView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HO_IPC_PREFIX);
    g_oShmHandle = OpenFileMappingW(FILE_MAP_READ, FALSE, mapName);
    if (g_oShmHandle == nullptr)
        return false;

    g_oShmView = static_cast<const HOBridgeDataV1 *>(
        MapViewOfFile(g_oShmHandle, FILE_MAP_READ, 0, 0, sizeof(HOBridgeDataV1)));

    if (g_oShmView == nullptr)
    {
        CloseHandle(g_oShmHandle);
        g_oShmHandle = nullptr;
        return false;
    }

    reshade::log_message(reshade::log_level::info,
        "HelestheticUnifiedBridge v1.2.0: Connected to Channel 3 (HelestheticOptics DoF IPC v2).");
    return true;
}

static void CloseOpticsSharedMemory()
{
    if (g_oShmView != nullptr) { UnmapViewOfFile(g_oShmView); g_oShmView = nullptr; }
    if (g_oShmHandle != nullptr) { CloseHandle(g_oShmHandle); g_oShmHandle = nullptr; }
}

static bool TryOpenOpticsStatusMemory()
{
    if (g_oStatusView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HO_STATUS_PREFIX);
    g_oStatusHandle = CreateFileMappingW(
        INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0, sizeof(HOBridgeStatusV1), mapName);
    if (g_oStatusHandle == nullptr)
        return false;

    g_oStatusView = static_cast<HOBridgeStatusV1 *>(
        MapViewOfFile(g_oStatusHandle, FILE_MAP_WRITE, 0, 0, sizeof(HOBridgeStatusV1)));

    if (g_oStatusView == nullptr)
    {
        CloseHandle(g_oStatusHandle);
        g_oStatusHandle = nullptr;
        return false;
    }

    std::memset(g_oStatusView, 0, sizeof(HOBridgeStatusV1));
    return true;
}

static void CloseOpticsStatusMemory()
{
    if (g_oStatusView != nullptr)
    {
        std::memset(g_oStatusView, 0, sizeof(HOBridgeStatusV1));
        UnmapViewOfFile(g_oStatusView);
        g_oStatusView = nullptr;
    }
    if (g_oStatusHandle != nullptr) { CloseHandle(g_oStatusHandle); g_oStatusHandle = nullptr; }
}

// ============================================================================
//  SHARED MEMORY HELPERS — CHANNEL 4 (SSGI STUDIO)
// ============================================================================
static bool TryOpenSsgiSharedMemory()
{
    if (g_gShmView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HG_IPC_PREFIX);
    g_gShmHandle = OpenFileMappingW(FILE_MAP_READ, FALSE, mapName);
    if (g_gShmHandle == nullptr)
        return false;

    g_gShmView = static_cast<const HGBridgeDataV1 *>(
        MapViewOfFile(g_gShmHandle, FILE_MAP_READ, 0, 0, sizeof(HGBridgeDataV1)));

    if (g_gShmView == nullptr)
    {
        CloseHandle(g_gShmHandle);
        g_gShmHandle = nullptr;
        return false;
    }

    reshade::log_message(reshade::log_level::info,
        "HelestheticUnifiedBridge v1.2.0: Connected to Channel 4 (HelestheticSSGI IPC v2).");
    return true;
}

static void CloseSsgiSharedMemory()
{
    if (g_gShmView != nullptr) { UnmapViewOfFile(g_gShmView); g_gShmView = nullptr; }
    if (g_gShmHandle != nullptr) { CloseHandle(g_gShmHandle); g_gShmHandle = nullptr; }
}

static bool TryOpenSsgiStatusMemory()
{
    if (g_gStatusView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HG_STATUS_PREFIX);
    g_gStatusHandle = CreateFileMappingW(
        INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0, sizeof(HGBridgeStatusV1), mapName);
    if (g_gStatusHandle == nullptr)
        return false;

    g_gStatusView = static_cast<HGBridgeStatusV1 *>(
        MapViewOfFile(g_gStatusHandle, FILE_MAP_WRITE, 0, 0, sizeof(HGBridgeStatusV1)));

    if (g_gStatusView == nullptr)
    {
        CloseHandle(g_gStatusHandle);
        g_gStatusHandle = nullptr;
        return false;
    }

    std::memset(g_gStatusView, 0, sizeof(HGBridgeStatusV1));
    return true;
}

static void CloseSsgiStatusMemory()
{
    if (g_gStatusView != nullptr)
    {
        std::memset(g_gStatusView, 0, sizeof(HGBridgeStatusV1));
        UnmapViewOfFile(g_gStatusView);
        g_gStatusView = nullptr;
    }
    if (g_gStatusHandle != nullptr) { CloseHandle(g_gStatusHandle); g_gStatusHandle = nullptr; }
}

// ============================================================================
//  SHARED MEMORY HELPERS — CHANNEL 5 (GODRAYS)
// ============================================================================
static bool TryOpenGodRaysSharedMemory()
{
    if (g_rShmView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HGR_IPC_PREFIX);
    g_rShmHandle = OpenFileMappingW(FILE_MAP_READ, FALSE, mapName);
    if (g_rShmHandle == nullptr)
        return false;

    g_rShmView = static_cast<const HGRBridgeDataV1 *>(
        MapViewOfFile(g_rShmHandle, FILE_MAP_READ, 0, 0, sizeof(HGRBridgeDataV1)));

    if (g_rShmView == nullptr)
    {
        CloseHandle(g_rShmHandle);
        g_rShmHandle = nullptr;
        return false;
    }

    reshade::log_message(reshade::log_level::info,
        "HelestheticUnifiedBridge v1.3.0: Connected to Channel 5 (HelestheticGodRays IPC v1).");
    return true;
}

static void CloseGodRaysSharedMemory()
{
    if (g_rShmView != nullptr) { UnmapViewOfFile(g_rShmView); g_rShmView = nullptr; }
    if (g_rShmHandle != nullptr) { CloseHandle(g_rShmHandle); g_rShmHandle = nullptr; }
}

static bool TryOpenGodRaysStatusMemory()
{
    if (g_rStatusView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HGR_STATUS_PREFIX);
    g_rStatusHandle = CreateFileMappingW(
        INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0, sizeof(HGRBridgeStatusV1), mapName);
    if (g_rStatusHandle == nullptr)
        return false;

    g_rStatusView = static_cast<HGRBridgeStatusV1 *>(
        MapViewOfFile(g_rStatusHandle, FILE_MAP_WRITE, 0, 0, sizeof(HGRBridgeStatusV1)));

    if (g_rStatusView == nullptr)
    {
        CloseHandle(g_rStatusHandle);
        g_rStatusHandle = nullptr;
        return false;
    }

    std::memset(g_rStatusView, 0, sizeof(HGRBridgeStatusV1));
    return true;
}

static void CloseGodRaysStatusMemory()
{
    if (g_rStatusView != nullptr)
    {
        std::memset(g_rStatusView, 0, sizeof(HGRBridgeStatusV1));
        UnmapViewOfFile(g_rStatusView);
        g_rStatusView = nullptr;
    }
    if (g_rStatusHandle != nullptr) { CloseHandle(g_rStatusHandle); g_rStatusHandle = nullptr; }
}

// ============================================================================
//  SHARED MEMORY HELPERS — CHANNEL 6 (VERTICAL PREVIEWER)
// ============================================================================
static bool TryOpenVertPrevSharedMemory()
{
    if (g_vShmView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HVP_IPC_PREFIX);
    g_vShmHandle = OpenFileMappingW(FILE_MAP_READ, FALSE, mapName);
    if (g_vShmHandle == nullptr)
        return false;

    g_vShmView = static_cast<const HVPBridgeDataV1 *>(
        MapViewOfFile(g_vShmHandle, FILE_MAP_READ, 0, 0, sizeof(HVPBridgeDataV1)));

    if (g_vShmView == nullptr)
    {
        CloseHandle(g_vShmHandle);
        g_vShmHandle = nullptr;
        return false;
    }

    reshade::log_message(reshade::log_level::info,
        "HelestheticUnifiedBridge v1.3.3: Connected to Channel 6 (HelestheticVertPrev IPC v1).");
    return true;
}

static void CloseVertPrevSharedMemory()
{
    if (g_vShmView != nullptr) { UnmapViewOfFile(g_vShmView); g_vShmView = nullptr; }
    if (g_vShmHandle != nullptr) { CloseHandle(g_vShmHandle); g_vShmHandle = nullptr; }
}

static bool TryOpenVertPrevStatusMemory()
{
    if (g_vStatusView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HVP_STATUS_PREFIX);
    g_vStatusHandle = CreateFileMappingW(
        INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0, sizeof(HVPBridgeStatusV1), mapName);
    if (g_vStatusHandle == nullptr)
        return false;

    g_vStatusView = static_cast<HVPBridgeStatusV1 *>(
        MapViewOfFile(g_vStatusHandle, FILE_MAP_WRITE, 0, 0, sizeof(HVPBridgeStatusV1)));

    if (g_vStatusView == nullptr)
    {
        CloseHandle(g_vStatusHandle);
        g_vStatusHandle = nullptr;
        return false;
    }

    std::memset(g_vStatusView, 0, sizeof(HVPBridgeStatusV1));
    return true;
}

static void CloseVertPrevStatusMemory()
{
    if (g_vStatusView != nullptr)
    {
        std::memset(g_vStatusView, 0, sizeof(HVPBridgeStatusV1));
        UnmapViewOfFile(g_vStatusView);
        g_vStatusView = nullptr;
    }
    if (g_vStatusHandle != nullptr) { CloseHandle(g_vStatusHandle); g_vStatusHandle = nullptr; }
}

// ============================================================================
//  SHARED MEMORY HELPERS — CHANNEL 7 (STAGE & 3D PROP/SDF ENGINE)
// ============================================================================
static bool TryOpenStageSharedMemory()
{
    if (g_sShmView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HST_IPC_PREFIX);
    g_sShmHandle = OpenFileMappingW(FILE_MAP_READ, FALSE, mapName);
    if (g_sShmHandle == nullptr)
        return false;

    g_sShmView = static_cast<const HSStageDataV1 *>(
        MapViewOfFile(g_sShmHandle, FILE_MAP_READ, 0, 0, sizeof(HSStageDataV1)));

    if (g_sShmView == nullptr)
    {
        CloseHandle(g_sShmHandle);
        g_sShmHandle = nullptr;
        return false;
    }

    reshade::log_message(reshade::log_level::info,
        "HelestheticUnifiedBridge v1.4.0: Connected to Channel 7 (HelestheticStage IPC v1).");
    return true;
}

static void CloseStageSharedMemory()
{
    if (g_sShmView != nullptr) { UnmapViewOfFile(g_sShmView); g_sShmView = nullptr; }
    if (g_sShmHandle != nullptr) { CloseHandle(g_sShmHandle); g_sShmHandle = nullptr; }
}

static bool TryOpenStageTextSharedMemory()
{
    if (g_sTextShmView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HSTX_IPC_PREFIX);
    g_sTextShmHandle = OpenFileMappingW(FILE_MAP_READ, FALSE, mapName);
    if (g_sTextShmHandle == nullptr)
        return false;

    g_sTextShmView = static_cast<const HSStageTextShmV1 *>(
        MapViewOfFile(g_sTextShmHandle, FILE_MAP_READ, 0, 0, sizeof(HSStageTextShmV1)));

    if (g_sTextShmView == nullptr)
    {
        CloseHandle(g_sTextShmHandle);
        g_sTextShmHandle = nullptr;
        return false;
    }

    g_sTextLastSeq = 0;
    reshade::log_message(reshade::log_level::info,
        "HelestheticUnifiedBridge v1.5.0: Connected to Stage 3D Text SDF Atlas IPC.");
    return true;
}

static void CloseStageTextSharedMemory()
{
    if (g_sTextShmView != nullptr) { UnmapViewOfFile(g_sTextShmView); g_sTextShmView = nullptr; }
    if (g_sTextShmHandle != nullptr) { CloseHandle(g_sTextShmHandle); g_sTextShmHandle = nullptr; }
    g_sTextLastSeq = 0;
    g_sTextCopyBuf.clear();
    g_sTextCopyBuf.shrink_to_fit();
}

static bool TryOpenStageStatusMemory()
{
    if (g_sStatusView != nullptr)
        return true;

    wchar_t mapName[96];
    MakePidMapName(mapName, HST_STATUS_PREFIX);
    g_sStatusHandle = CreateFileMappingW(
        INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0, sizeof(HSStageStatusV1), mapName);
    if (g_sStatusHandle == nullptr)
        return false;

    g_sStatusView = static_cast<HSStageStatusV1 *>(
        MapViewOfFile(g_sStatusHandle, FILE_MAP_WRITE, 0, 0, sizeof(HSStageStatusV1)));

    if (g_sStatusView == nullptr)
    {
        CloseHandle(g_sStatusHandle);
        g_sStatusHandle = nullptr;
        return false;
    }

    std::memset(g_sStatusView, 0, sizeof(HSStageStatusV1));
    return true;
}

static void CloseStageStatusMemory()
{
    if (g_sStatusView != nullptr)
    {
        std::memset(g_sStatusView, 0, sizeof(HSStageStatusV1));
        UnmapViewOfFile(g_sStatusView);
        g_sStatusView = nullptr;
    }
    if (g_sStatusHandle != nullptr) { CloseHandle(g_sStatusHandle); g_sStatusHandle = nullptr; }
}

// ============================================================================
//  UNIFORM RESOLUTION
// ============================================================================
static void ResolveStudioUniforms(effect_runtime *runtime)
{
    constexpr const char *FX = nullptr;

    g_u.technique = runtime->find_technique(FX, "Helesthetic_StudioLight");
    if (g_u.technique.handle == 0)
    {
        runtime->enumerate_techniques(FX, [](effect_runtime *rt, effect_technique tech) {
            if (g_u.technique.handle != 0)
                return;
            char name[256] = {};
            rt->get_technique_name(tech, name);
            if (std::strstr(name, "Helesthetic_StudioLight") != nullptr)
                g_u.technique = tech;
        });
    }

    g_u.active           = runtime->find_uniform_variable(FX, "HSB_Active");
    g_u.fov              = runtime->find_uniform_variable(FX, "HSB_FOV");
    g_u.depthScale       = runtime->find_uniform_variable(FX, "HSB_DepthScale");
    g_u.sceneDimming     = runtime->find_uniform_variable(FX, "HSB_SceneDimming");
    g_u.backdropDimming  = runtime->find_uniform_variable(FX, "HSB_BackdropDimming");
    g_u.backdropStart    = runtime->find_uniform_variable(FX, "HSB_BackdropStart");
    g_u.backdropRange    = runtime->find_uniform_variable(FX, "HSB_BackdropRange");
    g_u.anchorDepth      = runtime->find_uniform_variable(FX, "HSB_AnchorDepth");
    g_u.stateHash        = runtime->find_uniform_variable(FX, "HSB_StateHash");
    g_u.showGizmos       = runtime->find_uniform_variable(FX, "HSB_ShowGizmos");
    g_u.masterExposureEV = runtime->find_uniform_variable(FX, "HSB_MasterExposureEV");
    g_u.selectedLightIdx = runtime->find_uniform_variable(FX, "HSB_SelectedLight");
    g_u.lightCount       = runtime->find_uniform_variable(FX, "HSB_LightCount");

    g_u.mat0             = runtime->find_uniform_variable(FX, "HSB_Mat0");
    g_u.mat1             = runtime->find_uniform_variable(FX, "HSB_Mat1");
    g_u.mat2             = runtime->find_uniform_variable(FX, "HSB_Mat2");
    g_u.shadInt          = runtime->find_uniform_variable(FX, "HSB_ShadInt");
    g_u.shad0            = runtime->find_uniform_variable(FX, "HSB_Shad0");
    g_u.shad1            = runtime->find_uniform_variable(FX, "HSB_Shad1");

    g_u.arrPosInt        = runtime->find_uniform_variable(FX, "HSB_PosInt");
    g_u.arrTgtSize       = runtime->find_uniform_variable(FX, "HSB_TgtSize");
    g_u.arrColKelv       = runtime->find_uniform_variable(FX, "HSB_ColKelv");
    g_u.arrParams        = runtime->find_uniform_variable(FX, "HSB_Params");
    g_u.arrShadCfg       = runtime->find_uniform_variable(FX, "HSB_ShadCfg");
    g_u.arrFlags         = runtime->find_uniform_variable(FX, "HSB_Flags");
    const uint64_t prevIesHandle = g_u.arrIesLut.handle;
    g_u.arrIesLut        = runtime->find_uniform_variable(FX, "HSB_IesLUT");
    g_u.stageMask0       = runtime->find_uniform_variable(FX, "HSB_StageMask0");
    g_u.stageFloorPos    = runtime->find_uniform_variable(FX, "HSB_StageFloorPos");
    g_u.stageFloorUp     = runtime->find_uniform_variable(FX, "HSB_StageFloorUp");

    if (!g_u.resolved || g_u.arrIesLut.handle != prevIesHandle)
        g_iesLastSeq = 0; // Force fresh IES LUT upload only after reload / handle change
    g_u.resolved = true;
}

static void ResolveColorUniforms(effect_runtime *runtime)
{
    constexpr const char *FX = nullptr;

    g_cu.technique = runtime->find_technique(FX, "Helesthetic_ColorStudio");
    if (g_cu.technique.handle == 0)
    {
        runtime->enumerate_techniques(FX, [](effect_runtime *rt, effect_technique tech) {
            if (g_cu.technique.handle != 0)
                return;
            char name[256] = {};
            rt->get_technique_name(tech, name);
            if (std::strstr(name, "Helesthetic_ColorStudio") != nullptr)
                g_cu.technique = tech;
        });
    }

    g_cu.active         = runtime->find_uniform_variable(FX, "HCB_Active");
    g_cu.masterStrength = runtime->find_uniform_variable(FX, "HCB_MasterStrength");
    g_cu.modesInt       = runtime->find_uniform_variable(FX, "HCB_ModesInt");
    g_cu.diagFloat      = runtime->find_uniform_variable(FX, "HCB_DiagFloat");

    g_cu.camMat0        = runtime->find_uniform_variable(FX, "HCB_CamMat0");
    g_cu.camMat1        = runtime->find_uniform_variable(FX, "HCB_CamMat1");
    g_cu.camMat2        = runtime->find_uniform_variable(FX, "HCB_CamMat2");
    g_cu.camTone        = runtime->find_uniform_variable(FX, "HCB_CamTone");
    g_cu.camBW          = runtime->find_uniform_variable(FX, "HCB_CamBW");
    g_cu.camOptics      = runtime->find_uniform_variable(FX, "HCB_CamOptics");
    g_cu.camHal0        = runtime->find_uniform_variable(FX, "HCB_CamHal0");
    g_cu.camHal1        = runtime->find_uniform_variable(FX, "HCB_CamHal1");
    g_cu.camTint        = runtime->find_uniform_variable(FX, "HCB_CamTint");
    g_cu.camCalib       = runtime->find_uniform_variable(FX, "HCB_CamCalib");

    g_cu.prim0          = runtime->find_uniform_variable(FX, "HCB_Prim0");
    g_cu.prim1          = runtime->find_uniform_variable(FX, "HCB_Prim1");
    g_cu.prim2          = runtime->find_uniform_variable(FX, "HCB_Prim2");

    g_cu.wheelLift      = runtime->find_uniform_variable(FX, "HCB_WheelLift");
    g_cu.wheelGamma     = runtime->find_uniform_variable(FX, "HCB_WheelGamma");
    g_cu.wheelGain      = runtime->find_uniform_variable(FX, "HCB_WheelGain");

    g_cu.finishInt      = runtime->find_uniform_variable(FX, "HCB_FinishInt");
    g_cu.finish0        = runtime->find_uniform_variable(FX, "HCB_Finish0");
    g_cu.finish1        = runtime->find_uniform_variable(FX, "HCB_Finish1");
    g_cu.userHSL        = runtime->find_uniform_variable(FX, "HCB_UserHSL");
    const uint64_t prevCurveHandle = g_cu.curveLUT.handle;
    g_cu.curveLUT       = runtime->find_uniform_variable(FX, "HCB_CurveLUT");

    if (!g_cu.resolved || g_cu.curveLUT.handle != prevCurveHandle)
        g_cCurveDirty = true;
    g_cu.resolved = true;
}

static void ResolveOpticsUniforms(effect_runtime *runtime)
{
    constexpr const char *FX = nullptr;

    g_ou.technique = runtime->find_technique(FX, "Helesthetic_OpticsDOF");
    if (g_ou.technique.handle == 0)
    {
        runtime->enumerate_techniques(FX, [](effect_runtime *rt, effect_technique tech) {
            if (g_ou.technique.handle != 0)
                return;
            char name[256] = {};
            rt->get_technique_name(tech, name);
            if (std::strstr(name, "Helesthetic_OpticsDOF") != nullptr)
                g_ou.technique = tech;
        });
    }

    g_ou.active   = runtime->find_uniform_variable(FX, "HDB_Active");
    g_ou.lens0    = runtime->find_uniform_variable(FX, "HDB_Lens0");
    g_ou.lens1    = runtime->find_uniform_variable(FX, "HDB_Lens1");
    g_ou.focus0   = runtime->find_uniform_variable(FX, "HDB_Focus0");
    g_ou.focusInt = runtime->find_uniform_variable(FX, "HDB_FocusInt");
    g_ou.bokeh0   = runtime->find_uniform_variable(FX, "HDB_Bokeh0");
    g_ou.bokeh1   = runtime->find_uniform_variable(FX, "HDB_Bokeh1");
    g_ou.bokehInt = runtime->find_uniform_variable(FX, "HDB_BokehInt");

    g_ou.resolved = true;
}

static void ResolveSsgiUniforms(effect_runtime *runtime)
{
    constexpr const char *FX = nullptr;

    g_gu.technique = runtime->find_technique(FX, "Helesthetic_SSGI_Studio");
    if (g_gu.technique.handle == 0)
    {
        runtime->enumerate_techniques(FX, [](effect_runtime *rt, effect_technique tech) {
            if (g_gu.technique.handle != 0)
                return;
            char name[256] = {};
            rt->get_technique_name(tech, name);
            if (std::strstr(name, "Helesthetic_SSGI_Studio") != nullptr)
                g_gu.technique = tech;
        });
    }

    g_gu.active   = runtime->find_uniform_variable(FX, "HSG_Active");
    g_gu.gi0      = runtime->find_uniform_variable(FX, "HSG_GI0");
    g_gu.gi1      = runtime->find_uniform_variable(FX, "HSG_GI1");
    g_gu.ray0     = runtime->find_uniform_variable(FX, "HSG_Ray0");
    g_gu.ray1     = runtime->find_uniform_variable(FX, "HSG_Ray1");
    g_gu.denoise0 = runtime->find_uniform_variable(FX, "HSG_Denoise0");
    g_gu.fade0    = runtime->find_uniform_variable(FX, "HSG_Fade0");
    g_gu.modesInt = runtime->find_uniform_variable(FX, "HSG_ModesInt");

    g_gu.resolved = true;
}

static void ResolveGodRaysUniforms(effect_runtime *runtime)
{
    constexpr const char *FX_NAME = "Helesthetic_GodRays.fx";
    constexpr const char *FX      = nullptr;

    g_ru.technique = runtime->find_technique(FX_NAME, "GodRays");
    if (g_ru.technique.handle == 0)
        g_ru.technique = runtime->find_technique(FX, "GodRays");

    if (g_ru.technique.handle == 0)
    {
        runtime->enumerate_techniques(FX, [](effect_runtime *rt, effect_technique tech) {
            if (g_ru.technique.handle != 0)
                return;
            char name[256] = {};
            rt->get_technique_name(tech, name);
            if (std::strcmp(name, "GodRays") == 0 || std::strstr(name, "GodRays") != nullptr)
                g_ru.technique = tech;
        });
    }

    g_ru.active   = runtime->find_uniform_variable(FX, "HGR_Active");
    g_ru.source0  = runtime->find_uniform_variable(FX, "HGR_Source0");
    g_ru.ray0     = runtime->find_uniform_variable(FX, "HGR_Ray0");
    g_ru.color0   = runtime->find_uniform_variable(FX, "HGR_Color0");
    g_ru.thresh0  = runtime->find_uniform_variable(FX, "HGR_Thresh0");
    g_ru.depth0   = runtime->find_uniform_variable(FX, "HGR_Depth0");
    g_ru.flagsInt = runtime->find_uniform_variable(FX, "HGR_FlagsInt");

    g_ru.resolved = true;
}

static void ResolveVertPrevUniforms(effect_runtime *runtime)
{
    constexpr const char *FX_NAME = "Helesthetic_VerticalPreview.fx";
    constexpr const char *FX      = nullptr;

    g_vu.technique = runtime->find_technique(FX_NAME, "Helesthetic_VerticalPreview");
    if (g_vu.technique.handle == 0)
        g_vu.technique = runtime->find_technique(FX, "Helesthetic_VerticalPreview");

    g_vu.active   = runtime->find_uniform_variable(FX, "HVP_Active");
    g_vu.params0  = runtime->find_uniform_variable(FX, "HVP_Params0");
    g_vu.params1  = runtime->find_uniform_variable(FX, "HVP_Params1");
    g_vu.modesInt = runtime->find_uniform_variable(FX, "HVP_ModesInt");

    g_vu.resolved = true;
}

static effect_runtime *g_lastRuntime = nullptr;

static void ResolveStageUniforms(effect_runtime *runtime)
{
    constexpr const char *FX = nullptr;
    g_su.technique = runtime->find_technique(FX, "Helesthetic_Stage3D");
    g_su.techniqueProps = runtime->find_technique(FX, "Helesthetic_Stage3D_Props");
    if (g_su.technique.handle == 0 || g_su.techniqueProps.handle == 0)
    {
        runtime->enumerate_techniques(FX, [](effect_runtime *rt, effect_technique tech) {
            char nameBuf[128] = {};
            size_t len = sizeof(nameBuf);
            rt->get_technique_name(tech, nameBuf, &len);
            if (g_su.techniqueProps.handle == 0 && std::strcmp(nameBuf, "Helesthetic_Stage3D_Props") == 0)
                g_su.techniqueProps = tech;
            else if (g_su.technique.handle == 0 && std::strcmp(nameBuf, "Helesthetic_Stage3D") == 0)
                g_su.technique = tech;
        });
    }

    g_su.active       = runtime->find_uniform_variable(FX, "HST_Active");
    g_su.metaInt      = runtime->find_uniform_variable(FX, "HST_MetaInt");
    g_su.camParams    = runtime->find_uniform_variable(FX, "HST_CamParams");
    g_su.subjectPos   = runtime->find_uniform_variable(FX, "HST_SubjectPos");
    g_su.lightGlobals = runtime->find_uniform_variable(FX, "HST_LightGlobals");
    g_su.mistParams0  = runtime->find_uniform_variable(FX, "HST_MistParams0");
    g_su.mistParams1  = runtime->find_uniform_variable(FX, "HST_MistParams1");
    g_su.mistParams2  = runtime->find_uniform_variable(FX, "HST_MistParams2");

    g_su.propMeta     = runtime->find_uniform_variable(FX, "HST_PropMeta");
    g_su.propPos      = runtime->find_uniform_variable(FX, "HST_PropPos");
    g_su.propRight    = runtime->find_uniform_variable(FX, "HST_PropRight");
    g_su.propUp       = runtime->find_uniform_variable(FX, "HST_PropUp");
    g_su.propFwd      = runtime->find_uniform_variable(FX, "HST_PropFwd");
    g_su.propColA     = runtime->find_uniform_variable(FX, "HST_PropColA");
    g_su.propColB     = runtime->find_uniform_variable(FX, "HST_PropColB");
    g_su.propParams0  = runtime->find_uniform_variable(FX, "HST_PropParams0");

    g_su.lightMeta    = runtime->find_uniform_variable(FX, "HST_LightMeta");
    g_su.lightPosInt  = runtime->find_uniform_variable(FX, "HST_LightPosInt");
    g_su.lightTgtSize = runtime->find_uniform_variable(FX, "HST_LightTgtSize");
    g_su.lightColKel  = runtime->find_uniform_variable(FX, "HST_LightColKel");
    g_su.lightCone    = runtime->find_uniform_variable(FX, "HST_LightCone");
    g_su.textSdfTex   = runtime->find_texture_variable(FX, "HST_TextSdfTex");
    g_su.resolved = true;
}

static void ResetUniformCachesForRuntime(effect_runtime *runtime)
{
    g_u = {};
    g_cu = {};
    g_ou = {};
    g_gu = {};
    g_ru = {};
    g_vu = {};
    g_su = {};
    g_cCurveDirty = true;
    g_iesLastSeq = 0;
    g_sTextLastSeq = 0;
    g_lastRuntime = runtime;
}

static void OnReloadedEffects(effect_runtime *runtime)
{
    CallbackGuard guard;
    if (!guard.entered || runtime == nullptr) return;

    ResetUniformCachesForRuntime(runtime);
    ResolveStudioUniforms(runtime);
    ResolveColorUniforms(runtime);
    ResolveOpticsUniforms(runtime);
    ResolveSsgiUniforms(runtime);
    ResolveGodRaysUniforms(runtime);
    ResolveVertPrevUniforms(runtime);
    ResolveStageUniforms(runtime);
    g_reloadCompletedCount.fetch_add(1u, std::memory_order_acq_rel);
}

// ============================================================================
//  UNIFORM SETTERS
// ============================================================================
static void SetFloat1(effect_runtime *rt, effect_uniform_variable v, float x)
{
    if (v.handle != 0) rt->set_uniform_value_float(v, &x, 1);
}

static void SetFloat4(effect_runtime *rt, effect_uniform_variable v, float x, float y, float z, float w)
{
    if (v.handle != 0)
    {
        const float vals[4] = { x, y, z, w };
        rt->set_uniform_value_float(v, vals, 4);
    }
}

static void SetInt1(effect_runtime *rt, effect_uniform_variable v, int32_t x)
{
    if (v.handle != 0) rt->set_uniform_value_int(v, &x, 1);
}

static void SetInt4(effect_runtime *rt, effect_uniform_variable v, int32_t x, int32_t y, int32_t z, int32_t w)
{
    if (v.handle != 0)
    {
        const int32_t vals[4] = { x, y, z, w };
        rt->set_uniform_value_int(v, vals, 4);
    }
}

static HSBridgeDataV4 g_lastStudioSnap = {};
static bool           g_hasLastStudioSnap = false;
static HCBridgeDataV1 g_lastColorSnap = {};
static bool           g_hasLastColorSnap = false;
static HOBridgeDataV1 g_lastOpticsSnap = {};
static bool           g_hasLastOpticsSnap = false;
static HGBridgeDataV1 g_lastSsgiSnap = {};
static bool           g_hasLastSsgiSnap = false;
static HGRBridgeDataV1 g_lastGodRaysSnap = {};
static bool            g_hasLastGodRaysSnap = false;

static void SetFloat4Sanitized(effect_runtime *rt, effect_uniform_variable v, const float vals[4], float lo, float hi, float fb = 0.0f)
{
    if (v.handle != 0)
    {
        const float clean[4] = {
            SafeFloat(vals[0], lo, hi, fb),
            SafeFloat(vals[1], lo, hi, fb),
            SafeFloat(vals[2], lo, hi, fb),
            SafeFloat(vals[3], lo, hi, fb),
        };
        rt->set_uniform_value_float(v, clean, 4);
    }
}

// ============================================================================
//  PER-FRAME UPDATE: CHANNEL 1 (STUDIO LIGHT)
// ============================================================================
static void UpdateStudioChannel(effect_runtime *runtime, uint32_t frameTick)
{
    if (!g_u.resolved || (g_u.active.handle == 0 && (frameTick % 60u) == 0u))
        ResolveStudioUniforms(runtime);

    if (g_u.active.handle == 0)
        return;

    if (g_shmView == nullptr)
    {
        if ((frameTick % 30u) == 1u)
            TryOpenSharedMemory();

        if (g_shmView == nullptr)
        {
            SetInt1(runtime, g_u.active, 0);
            return;
        }
    }

    HSBridgeDataV4 snap;
    if (TryReadSeqlock(g_shmView, snap))
    {
        g_lastStudioSnap = snap;
        g_hasLastStudioSnap = true;
    }
    else if (g_hasLastStudioSnap)
    {
        snap = g_lastStudioSnap;
    }
    else
    {
        SetInt1(runtime, g_u.active, 0);
        return;
    }

    if (snap.magic != HS_IPC_MAGIC || snap.version != HS_IPC_VERSION)
    {
        SetInt1(runtime, g_u.active, 0);
        return;
    }

    if (snap.sequence != g_lastSeq)
    {
        g_lastSeq = snap.sequence;
        g_staleFrames = 0;
    }
    else if (g_staleFrames < 1000)
    {
        ++g_staleFrames;
    }

    const int32_t bridgeState = (g_staleFrames < 90) ? SafeInt(static_cast<int32_t>(snap.active), 0, 2) : 0;
    SetInt1(runtime, g_u.active, bridgeState);

    if (bridgeState != 1)
        return;

    SetFloat1(runtime, g_u.fov,              SafeFloat(snap.fovDegrees, 10.0f, 150.0f, 45.0f));
    SetFloat1(runtime, g_u.depthScale,       SafeFloat(snap.depthScale, 0.001f, 50.0f, 0.1f));
    SetFloat1(runtime, g_u.sceneDimming,     SafeFloat(snap.sceneDimming, 0.0f, 1.0f, 0.0f));
    SetFloat1(runtime, g_u.backdropDimming,  SafeFloat(snap.backdropDimming, 0.0f, 1.0f, 0.0f));
    SetFloat1(runtime, g_u.backdropStart,    SafeFloat(snap.backdropStart, 0.0f, 50.0f, 1.5f));
    SetFloat1(runtime, g_u.backdropRange,    SafeFloat(snap.backdropRange, 0.05f, 50.0f, 4.0f));
    SetFloat1(runtime, g_u.anchorDepth,      SafeFloat(snap.anchorDepth, 0.05f, 500.0f, 3.0f));
    SetFloat1(runtime, g_u.stateHash,        SafeFloatFinite(snap.stateHash, 0.0f));
    SetFloat1(runtime, g_u.showGizmos,       SafeFloat(snap.showShaderGizmos, 0.0f, 1.0f, 0.0f));
    SetFloat1(runtime, g_u.masterExposureEV, SafeFloat(snap.masterExposureEV, -5.0f, 5.0f, 0.0f));
    SetInt1  (runtime, g_u.selectedLightIdx, SafeInt(snap.selectedLightIdx, -1, HS_MAX_LIGHTS - 1));
    const int32_t clampedCount = SafeInt(snap.lightCount, 0, HS_MAX_LIGHTS);
    SetInt1  (runtime, g_u.lightCount,       clampedCount);

    SetFloat4(runtime, g_u.mat0,
        SafeFloat(snap.specularStrength, 0.0f, 4.0f, 0.45f),
        SafeFloat(snap.surfaceRoughness, 0.05f, 1.0f, 0.48f),
        SafeFloat(snap.wrapDiffuse, 0.0f, 1.0f, 0.22f),
        SafeFloat(snap.backlightOcclusion, 0.0f, 1.0f, 0.80f));
    SetFloat4(runtime, g_u.mat1,
        SafeFloat(snap.skinSSSStrength, 0.0f, 2.0f, 0.28f),
        SafeFloat(snap.skinSSSColor[0], 0.0f, 1.0f, 0.95f),
        SafeFloat(snap.skinSSSColor[1], 0.0f, 1.0f, 0.32f),
        SafeFloat(snap.skinSSSColor[2], 0.0f, 1.0f, 0.16f));
    SetFloat4(runtime, g_u.mat2,
        SafeFloat(snap.highlightRolloff, 0.0f, 2.0f, 0.65f),
        SafeFloat(snap.normalSmoothRadius, 0.0f, 5.0f, 1.40f),
        SafeFloat(snap.normalEdgePreserve, 0.1f, 16.0f, 2.00f),
        0.0f);
    SetInt4  (runtime, g_u.shadInt,
        SafeInt(snap.enableProgressiveShadows, 0, 1),
        SafeInt(snap.maxAccumFrames, 1, 64),
        SafeInt(snap.shadowSteps, 4, 48),
        SafeInt(snap.debugView, 0, 16));
    SetFloat4(runtime, g_u.shad0,
        SafeFloat(snap.penumbraScale, 0.0f, 4.0f, 1.0f),
        SafeFloat(snap.shadowMaxDistance, 0.05f, 20.0f, 1.6f),
        SafeFloat(snap.shadowThickness, 0.005f, 2.0f, 0.16f),
        SafeFloat(snap.shadowBias, 0.0f, 0.5f, 0.022f));
    SetFloat4(runtime, g_u.shad1,
        SafeFloat(snap.shadowStrength, 0.0f, 1.0f, 0.92f),
        SafeFloat(snap.shadowBlurRadius, 0.0f, 6.0f, 1.5f),
        SafeFloat(snap.skyCutoff, 0.5f, 1.0f, 0.985f),
        SafeFloat(snap.splitPosition, 0.0f, 1.0f, 0.5f));

    for (int i = 0; i < clampedCount; ++i)
    {
        const HSBridgeLightV4 &L = snap.lights[i];

        const float   posInt[4]  = {
            SafeFloatFinite(L.viewPos[0]), SafeFloatFinite(L.viewPos[1]), SafeFloatFinite(L.viewPos[2]),
            SafeFloat(L.intensity, 0.0f, 25.0f, 0.0f)
        };
        const float   tgtSize[4] = {
            SafeFloatFinite(L.viewTarget[0]), SafeFloatFinite(L.viewTarget[1]), SafeFloatFinite(L.viewTarget[2]),
            SafeFloat(L.size, 0.005f, 20.0f, 1.0f)
        };
        const float   colKelv[4] = {
            SafeFloat(L.color[0], 0.0f, 4.0f, 1.0f), SafeFloat(L.color[1], 0.0f, 4.0f, 1.0f), SafeFloat(L.color[2], 0.0f, 4.0f, 1.0f),
            SafeFloat(L.kelvin, 1000.0f, 20000.0f, 5200.0f)
        };
        const float   params[4]  = {
            SafeFloat(L.range, 0.1f, 100.0f, 12.0f),
            SafeFloat(L.spotAngle, -180.0f, 180.0f, 35.0f),
            SafeFloat(L.spotSoftness, 0.0f, 10.0f, 0.45f),
            SafeFloat(L.visibleGlow, 0.0f, 10.0f, 0.0f)
        };
        const float   shadCfg[4] = {
            SafeFloat(L.shadowStrength, 0.0f, 1.0f, 0.95f),
            SafeFloat(L.shadowSoftness, 0.0f, 4.0f, 1.0f),
            SafeFloat(L.wrapSoftness, 0.0f, 1.0f, 0.5f),
            SafeFloatFinite(L.extraParam, 0.0f)
        };
        const int32_t flags[4]   = {
            SafeInt(L.enabled, 0, 1),
            SafeInt(L.type, 0, 9),
            SafeInt(L.gobo, 0, 8),
            SafeInt(L.castShadow, -1, 7)
        };

        if (g_u.arrPosInt.handle  != 0) runtime->set_uniform_value_float(g_u.arrPosInt,  posInt,  4, static_cast<size_t>(i));
        if (g_u.arrTgtSize.handle != 0) runtime->set_uniform_value_float(g_u.arrTgtSize, tgtSize, 4, static_cast<size_t>(i));
        if (g_u.arrColKelv.handle != 0) runtime->set_uniform_value_float(g_u.arrColKelv, colKelv, 4, static_cast<size_t>(i));
        if (g_u.arrParams.handle  != 0) runtime->set_uniform_value_float(g_u.arrParams,  params,  4, static_cast<size_t>(i));
        if (g_u.arrShadCfg.handle != 0) runtime->set_uniform_value_float(g_u.arrShadCfg, shadCfg, 4, static_cast<size_t>(i));
        if (g_u.arrFlags.handle   != 0) runtime->set_uniform_value_int  (g_u.arrFlags,   flags,   4, static_cast<size_t>(i));
    }

    // Companion IES Photometric LUT upload (only uploads when sequence changes!)
    if (g_u.arrIesLut.handle != 0)
    {
        if (g_iesShmView == nullptr && (frameTick % 30u) == 5u)
            TryOpenIesSharedMemory();

        if (g_iesShmView != nullptr)
        {
            HSIesDataV1 iesSnap;
            if (TryReadSeqlock(g_iesShmView, iesSnap) &&
                iesSnap.magic == HI_IPC_MAGIC && iesSnap.version == HI_IPC_VERSION && iesSnap.sequence != g_iesLastSeq)
            {
                g_iesLastSeq = iesSnap.sequence;
                // Upload 4 slots x 8 float4 = 32 float4 vectors (clamped finite [0..1])
                for (int s = 0; s < HI_MAX_SLOTS; ++s)
                {
                    for (int q = 0; q < 8; ++q)
                    {
                        const float quad[4] = {
                            SafeFloat(iesSnap.lut[s][q * 4 + 0], 0.0f, 1.0f, 0.0f),
                            SafeFloat(iesSnap.lut[s][q * 4 + 1], 0.0f, 1.0f, 0.0f),
                            SafeFloat(iesSnap.lut[s][q * 4 + 2], 0.0f, 1.0f, 0.0f),
                            SafeFloat(iesSnap.lut[s][q * 4 + 3], 0.0f, 1.0f, 0.0f),
                        };
                        const size_t idx = static_cast<size_t>(s * 8 + q);
                        runtime->set_uniform_value_float(g_u.arrIesLut, quad, 4, idx);
                    }
                }
            }
        }
    }
}

// ============================================================================
//  PER-FRAME UPDATE: CHANNEL 2 (COLOR STUDIO)
// ============================================================================
static void UpdateColorChannel(effect_runtime *runtime, uint32_t frameTick)
{
    if (!g_cu.resolved || (g_cu.active.handle == 0 && (frameTick % 60u) == 15u))
        ResolveColorUniforms(runtime);

    if (g_cu.active.handle == 0)
        return;

    if (g_cShmView == nullptr)
    {
        if ((frameTick % 30u) == 15u)
            TryOpenColorSharedMemory();

        if (g_cShmView == nullptr)
        {
            SetInt1(runtime, g_cu.active, 0);
            return;
        }
    }

    HCBridgeDataV1 snap;
    if (TryReadSeqlock(g_cShmView, snap))
    {
        g_lastColorSnap = snap;
        g_hasLastColorSnap = true;
    }
    else if (g_hasLastColorSnap)
    {
        snap = g_lastColorSnap;
    }
    else
    {
        SetInt1(runtime, g_cu.active, 0);
        return;
    }

    if (snap.magic != HC_IPC_MAGIC || snap.version != HC_IPC_VERSION)
    {
        SetInt1(runtime, g_cu.active, 0);
        return;
    }

    if (snap.sequence != g_cLastSeq)
    {
        g_cLastSeq = snap.sequence;
        g_cStaleFrames = 0;
    }
    else if (g_cStaleFrames < 1000)
    {
        ++g_cStaleFrames;
    }

    // 0 = Offline or Disabled (zero-cost passthrough), 1 = Active Grading
    const int32_t colorState = (g_cStaleFrames < 90) ? SafeInt(static_cast<int32_t>(snap.active), 0, 1) : 0;
    SetInt1(runtime, g_cu.active, colorState);

    if (colorState != 1)
        return;

    SetFloat1(runtime, g_cu.masterStrength, SafeFloat(snap.masterStrength, 0.0f, 1.0f, 1.0f));
    SetInt4  (runtime, g_cu.modesInt,
        SafeInt(snap.splitMode, 0, 3),
        SafeInt(snap.showClipping, 0, 1),
        SafeInt(snap.curveMode, 0, 2),
        SafeInt(snap.masterBlendMode, 0, 2));
    SetFloat4(runtime, g_cu.diagFloat,
        SafeFloat(snap.splitPos, 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.clipShadow, 0.0f, 0.5f, 0.005f),
        SafeFloat(snap.clipHighlight, 0.0f, 0.5f, 0.005f),
        snap.enableDither ? 1.0f : 0.0f);

    // Stage 1: Universal Camera ISP
    SetFloat4Sanitized(runtime, g_cu.camMat0,   snap.camMat0,   -10.0f, 10.0f, 0.0f);
    SetFloat4Sanitized(runtime, g_cu.camMat1,   snap.camMat1,   -10.0f, 10.0f, 0.0f);
    SetFloat4Sanitized(runtime, g_cu.camMat2,   snap.camMat2,   -10.0f, 10.0f, 0.0f);
    SetFloat4Sanitized(runtime, g_cu.camTone,   snap.camTone,    -4.0f,  4.0f, 0.0f);
    SetFloat4Sanitized(runtime, g_cu.camBW,     snap.camBW,      -4.0f,  4.0f, 0.0f);
    SetFloat4Sanitized(runtime, g_cu.camOptics, snap.camOptics,  -4.0f,  4.0f, 0.0f);
    SetFloat4Sanitized(runtime, g_cu.camHal0,   snap.camHal0,     0.0f, 10.0f, 0.0f);
    SetFloat4Sanitized(runtime, g_cu.camHal1,   snap.camHal1,    -2.0f,  2.0f, 0.0f);
    SetFloat4Sanitized(runtime, g_cu.camTint,   snap.camTint,    -2.0f,  4.0f, 0.0f);

    if (g_cu.camCalib.handle != 0)
    {
        for (int i = 0; i < HC_CALIB_BANDS; ++i)
        {
            const float band[4] = {
                SafeFloat(snap.camCalib[i][0], -2.0f, 2.0f, 0.0f),
                SafeFloat(snap.camCalib[i][1], -2.0f, 2.0f, 0.0f),
                SafeFloat(snap.camCalib[i][2], -2.0f, 2.0f, 0.0f),
                0.0f,
            };
            runtime->set_uniform_value_float(g_cu.camCalib, band, 4, static_cast<size_t>(i));
        }
    }

    // Stage 2: Primary Grading & Clarity
    SetFloat4Sanitized(runtime, g_cu.prim0, snap.prim0, -6.0f, 6.0f, 0.0f);
    SetFloat4Sanitized(runtime, g_cu.prim1, snap.prim1, -4.0f, 4.0f, 0.0f);
    SetFloat4(runtime, g_cu.prim2,
        SafeFloat(snap.prim2[0], -2.0f, 2.0f, 0.0f),
        SafeFloat(snap.prim2[1], -2.0f, 2.0f, 0.0f),
        SafeFloat(snap.prim2[2],  0.2f, 6.0f, 1.75f),
        SafeFloat(snap.prim2[3],  0.0f, 1.0f, 0.65f));

    // Stage 3 & 4: Wheels, Vibrance/Sat, User HSL, Filmic & Soft Light
    SetFloat4(runtime, g_cu.wheelLift,
        SafeFloat(snap.wheelLift[0], 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.wheelLift[1], 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.wheelLift[2], 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.wheelLift[3], 0.0f, 2.0f, 0.35f));
    SetFloat4(runtime, g_cu.wheelGamma,
        SafeFloat(snap.wheelGamma[0], 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.wheelGamma[1], 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.wheelGamma[2], 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.wheelGamma[3], -2.0f, 2.0f, 0.0f));
    SetFloat4(runtime, g_cu.wheelGain,
        SafeFloat(snap.wheelGain[0], 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.wheelGain[1], 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.wheelGain[2], 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.wheelGain[3], -2.0f, 2.0f, 0.0f));

    SetInt4  (runtime, g_cu.finishInt, SafeInt(snap.enableUserHSL, 0, 1), SafeInt(snap.tonemapMode, 0, 4), 0, 0);
    SetFloat4(runtime, g_cu.finish0,   SafeFloat(snap.tonemapBlend, 0.0f, 1.0f, 1.0f), SafeFloat(snap.softLightOpacity, 0.0f, 1.0f, 0.0f), 0.0f, 0.0f);
    SetFloat4Sanitized(runtime, g_cu.finish1, snap.softLightCfg, 0.0f, 2.0f, 0.0f);

    if (g_cu.userHSL.handle != 0)
    {
        for (int i = 0; i < HC_CALIB_BANDS; ++i)
        {
            const float band[4] = {
                SafeFloat(snap.userHSL[i][0], -1.0f, 1.0f, 0.0f),
                SafeFloat(snap.userHSL[i][1], -1.0f, 1.0f, 0.0f),
                SafeFloat(snap.userHSL[i][2], -1.0f, 1.0f, 0.0f),
                0.0f,
            };
            runtime->set_uniform_value_float(g_cu.userHSL, band, 4, static_cast<size_t>(i));
        }
    }

    // Stage 5: 65-Step Spline Curve LUT (uploaded lazily only when curveSequence changes or after reload)
    if (g_cu.curveLUT.handle != 0 && (g_cCurveDirty || snap.curveSequence != g_cLastCurveSeq))
    {
        for (int i = 0; i < HC_CURVE_SAMPLES; ++i)
        {
            const float fallback = static_cast<float>(i) / 64.0f;
            const float lutEntry[4] = {
                SafeFloat(snap.curveLUT[i][0], 0.0f, 1.0f, fallback),
                SafeFloat(snap.curveLUT[i][1], 0.0f, 1.0f, fallback),
                SafeFloat(snap.curveLUT[i][2], 0.0f, 1.0f, fallback),
                SafeFloat(snap.curveLUT[i][3], 0.0f, 1.0f, fallback),
            };
            runtime->set_uniform_value_float(g_cu.curveLUT, lutEntry, 4, static_cast<size_t>(i));
        }
        g_cLastCurveSeq = snap.curveSequence;
        g_cCurveDirty = false;
    }
}

// ============================================================================
//  PER-FRAME UPDATE: CHANNEL 3 (OPTICS DOF)
// ============================================================================
static void UpdateOpticsChannel(effect_runtime *runtime, uint32_t frameTick)
{
    if (!g_ou.resolved || (g_ou.active.handle == 0 && (frameTick % 60u) == 30u))
        ResolveOpticsUniforms(runtime);

    if (g_ou.active.handle == 0)
        return;

    if (g_oShmView == nullptr)
    {
        if ((frameTick % 30u) == 21u)
            TryOpenOpticsSharedMemory();

        if (g_oShmView == nullptr)
        {
            SetInt1(runtime, g_ou.active, 0);
            return;
        }
    }

    HOBridgeDataV1 snap;
    if (TryReadSeqlock(g_oShmView, snap))
    {
        g_lastOpticsSnap = snap;
        g_hasLastOpticsSnap = true;
    }
    else if (g_hasLastOpticsSnap)
    {
        snap = g_lastOpticsSnap;
    }
    else
    {
        SetInt1(runtime, g_ou.active, 0);
        return;
    }

    if (snap.magic != HO_IPC_MAGIC || snap.version != HO_IPC_VERSION)
    {
        SetInt1(runtime, g_ou.active, 0);
        return;
    }

    if (snap.sequence != g_oLastSeq)
    {
        g_oLastSeq = snap.sequence;
        g_oStaleFrames = 0;
    }
    else if (g_oStaleFrames < 1000)
    {
        ++g_oStaleFrames;
    }

    const int32_t dofState = (g_oStaleFrames < 90) ? SafeInt(static_cast<int32_t>(snap.active), 0, 1) : 0;
    SetInt1(runtime, g_ou.active, dofState);

    if (dofState != 1)
        return;

    SetFloat4(runtime, g_ou.lens0,
        SafeFloat(snap.lens0[0], 8.0f, 300.0f, 50.0f),
        SafeFloat(snap.lens0[1], 0.5f, 32.0f, 2.0f),
        SafeFloat(snap.lens0[2], 8.0f, 80.0f, 36.0f),
        SafeFloat(snap.lens0[3], 1.0f, 1000.0f, 120.0f));
    SetFloat4(runtime, g_ou.lens1,
        SafeFloat(snap.lens1[0], 0.0f, 4.0f, 0.48f),
        SafeFloat(snap.lens1[1], 0.0f, 96.0f, 36.0f),
        SafeFloat(snap.lens1[2], 0.05f, 500.0f, 3.0f),
        SafeFloat(snap.lens1[3], 0.1f, 60.0f, 7.0f));
    SetFloat4(runtime, g_ou.focus0,
        SafeFloat(snap.focus0[0], 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.focus0[1], 0.0f, 1.0f, 0.45f),
        SafeFloat(snap.focus0[2], 0.001f, 0.25f, 0.01f),
        0.0f);
    SetInt4  (runtime, g_ou.focusInt,
        SafeInt(snap.focusInt[0], 0, 1),
        SafeInt(snap.focusInt[1], 0, 2),
        SafeInt(snap.focusInt[2], 0, 4),
        SafeInt(snap.focusInt[3], 16, 192));
    SetFloat4(runtime, g_ou.bokeh0,
        SafeFloat(snap.bokeh0[0], -360.0f, 360.0f, 0.0f),
        SafeFloat(snap.bokeh0[1], 0.0f, 1.0f, 0.35f),
        SafeFloat(snap.bokeh0[2], 0.4f, 3.0f, 1.0f),
        SafeFloat(snap.bokeh0[3], 0.0f, 30.0f, 7.5f));
    SetFloat4(runtime, g_ou.bokeh1,
        SafeFloat(snap.bokeh1[0], 0.01f, 1.0f, 0.55f),
        SafeFloat(snap.bokeh1[1], 0.0f, 1.0f, 0.14f),
        SafeFloat(snap.bokeh1[2], 0.0f, 1.0f, 0.22f),
        SafeFloat(snap.bokeh1[3], 0.0f, 1.0f, 0.08f));
    SetInt4  (runtime, g_ou.bokehInt,
        SafeInt(snap.bokehInt[0], 0, 12),
        SafeInt(snap.bokehInt[1], 0, 1),
        SafeInt(snap.bokehInt[2], 0, 1),
        0);
}

// ============================================================================
//  PER-FRAME UPDATE: CHANNEL 4 (SSGI STUDIO)
// ============================================================================
static void UpdateSsgiChannel(effect_runtime *runtime, uint32_t frameTick)
{
    if (!g_gu.resolved || (g_gu.active.handle == 0 && (frameTick % 60u) == 45u))
        ResolveSsgiUniforms(runtime);

    if (g_gu.active.handle == 0)
        return;

    if (g_gShmView == nullptr)
    {
        if ((frameTick % 30u) == 26u)
            TryOpenSsgiSharedMemory();

        if (g_gShmView == nullptr)
        {
            SetInt1(runtime, g_gu.active, 0);
            return;
        }
    }

    HGBridgeDataV1 snap;
    if (TryReadSeqlock(g_gShmView, snap))
    {
        g_lastSsgiSnap = snap;
        g_hasLastSsgiSnap = true;
    }
    else if (g_hasLastSsgiSnap)
    {
        snap = g_lastSsgiSnap;
    }
    else
    {
        SetInt1(runtime, g_gu.active, 0);
        return;
    }

    if (snap.magic != HG_IPC_MAGIC || snap.version != HG_IPC_VERSION)
    {
        SetInt1(runtime, g_gu.active, 0);
        return;
    }

    if (snap.sequence != g_gLastSeq)
    {
        g_gLastSeq = snap.sequence;
        g_gStaleFrames = 0;
    }
    else if (g_gStaleFrames < 1000)
    {
        ++g_gStaleFrames;
    }

    const int32_t ssgiState = (g_gStaleFrames < 90) ? SafeInt(static_cast<int32_t>(snap.active), 0, 1) : 0;
    SetInt1(runtime, g_gu.active, ssgiState);

    if (ssgiState != 1)
        return;

    SetFloat4(runtime, g_gu.gi0,
        SafeFloat(snap.gi0[0], 0.0f, 6.0f, 1.35f),
        SafeFloat(snap.gi0[1], 0.0f, 3.0f, 1.15f),
        SafeFloat(snap.gi0[2], 0.0f, 3.0f, 0.30f),
        SafeFloat(snap.gi0[3], 0.0f, 5.0f, 0.85f));
    SetFloat4(runtime, g_gu.gi1,
        SafeFloat(snap.gi1[0], 0.25f, 16.0f, 3.0f),
        SafeFloat(snap.gi1[1], 0.0f, 4.0f, 0.85f),
        SafeFloat(snap.gi1[2], 0.25f, 4.0f, 1.2f),
        SafeFloat(snap.gi1[3], 0.0f, 1.0f, 0.75f));
    SetFloat4(runtime, g_gu.ray0,
        SafeFloat(snap.ray0[0], 0.1f, 25.0f, 4.5f),
        SafeFloat(snap.ray0[1], 0.05f, 10.0f, 0.75f),
        SafeFloat(snap.ray0[2], 0.02f, 0.60f, 0.24f),
        SafeFloat(snap.ray0[3], 0.01f, 2.0f, 0.45f));
    SetFloat4(runtime, g_gu.ray1,
        SafeFloat(snap.ray1[0], 0.0f, 0.5f, 0.035f),
        SafeFloat(snap.ray1[1], 10.0f, 140.0f, 60.0f),
        SafeFloat(snap.ray1[2], 0.0f, 1.0f, 0.0f),
        SafeFloat(snap.ray1[3], 0.0f, 1.0f, 0.5f));
    SetFloat4(runtime, g_gu.denoise0,
        SafeFloat(snap.denoise0[0], 0.0f, 0.98f, 0.90f),
        SafeFloat(snap.denoise0[1], 0.0f, 1.0f, 0.55f),
        SafeFloat(snap.denoise0[2], 0.0f, 5.0f, 1.75f),
        SafeFloat(snap.denoise0[3], 0.5f, 120.0f, 35.0f));
    SetFloat4(runtime, g_gu.fade0,
        SafeFloat(snap.fade0[0], 0.0f, 1.0f, 0.55f),
        SafeFloat(snap.fade0[1], 0.0f, 1.0f, 0.45f),
        SafeFloat(snap.fade0[2], 0.02f, 1.0f, 0.96f),
        SafeFloat(snap.fade0[3], 0.001f, 50.0f, 0.1f));
    SetInt4  (runtime, g_gu.modesInt,
        SafeInt(snap.modesInt[0], 1, 8),
        SafeInt(snap.modesInt[1], 2, 16),
        SafeInt(snap.modesInt[2], 0, 1),
        SafeInt(snap.modesInt[3], 0, 8));
}

// ============================================================================
//  PER-FRAME UPDATE: CHANNEL 5 (GODRAYS)
// ============================================================================
static void UpdateGodRaysChannel(effect_runtime *runtime, uint32_t frameTick)
{
    if (!g_ru.resolved || (g_ru.active.handle == 0 && (frameTick % 60u) == 52u))
        ResolveGodRaysUniforms(runtime);

    if (g_ru.active.handle == 0)
        return;

    if (g_rShmView == nullptr)
    {
        if ((frameTick % 30u) == 28u)
            TryOpenGodRaysSharedMemory();

        if (g_rShmView == nullptr)
        {
            SetInt1(runtime, g_ru.active, 0);
            return;
        }
    }

    HGRBridgeDataV1 snap;
    if (TryReadSeqlock(g_rShmView, snap))
    {
        g_lastGodRaysSnap = snap;
        g_hasLastGodRaysSnap = true;
    }
    else if (g_hasLastGodRaysSnap)
    {
        snap = g_lastGodRaysSnap;
    }
    else
    {
        SetInt1(runtime, g_ru.active, 0);
        return;
    }

    if (snap.magic != HGR_IPC_MAGIC || snap.version != HGR_IPC_VERSION)
    {
        SetInt1(runtime, g_ru.active, 0);
        return;
    }

    if (snap.sequence != g_rLastSeq)
    {
        g_rLastSeq = snap.sequence;
        g_rStaleFrames = 0;
    }
    else if (g_rStaleFrames < 1000)
    {
        ++g_rStaleFrames;
    }

    // When stale, drop back to 0 (Standalone UI mode); when live, respect 0/1/2 (0=Standalone, 1=Active, 2=Standby/OFF)
    const int32_t godRaysState = (g_rStaleFrames < 90) ? SafeInt(static_cast<int32_t>(snap.active), 0, 2) : 0;
    SetInt1(runtime, g_ru.active, godRaysState);

    if (godRaysState != 1)
        return;

    SetFloat4(runtime, g_ru.source0,
        SafeFloat(snap.source0[0], -1.5f, 1.5f, 0.5f),
        SafeFloat(snap.source0[1], -1.5f, 1.5f, 0.15f),
        SafeFloat(snap.source0[2], 0.05f, 2.0f, 0.85f),
        SafeFloat(snap.source0[3], 0.0f, 3.0f, 0.6f));
    SetFloat4(runtime, g_ru.ray0,
        SafeFloat(snap.ray0[0], 0.1f, 1.5f, 0.9f),
        SafeFloat(snap.ray0[1], 0.85f, 1.0f, 0.965f),
        SafeFloat(snap.ray0[2], 0.0f, 1.0f, 0.25f),
        SafeFloat(snap.ray0[3], 0.0f, 5.0f, 1.2f));
    SetFloat4(runtime, g_ru.color0,
        SafeFloat(snap.color0[0], 0.0f, 1.0f, 1.0f),
        SafeFloat(snap.color0[1], 0.0f, 1.0f, 0.92f),
        SafeFloat(snap.color0[2], 0.0f, 1.0f, 0.75f),
        SafeFloat(snap.color0[3], 0.0f, 1.0f, 0.25f));
    SetFloat4(runtime, g_ru.thresh0,
        SafeFloat(snap.thresh0[0], 0.0f, 1.0f, 0.7f),
        SafeFloat(snap.thresh0[1], 0.01f, 0.5f, 0.2f),
        SafeFloat(snap.thresh0[2], 0.5f, 1.0f, 0.98f),
        SafeFloat(snap.thresh0[3], 0.001f, 0.1f, 0.015f));
    SetFloat4(runtime, g_ru.depth0,
        SafeFloat(snap.depth0[0], 0.0f, 1.0f, 0.35f),
        SafeFloat(snap.depth0[1], 0.01f, 1.0f, 0.25f),
        SafeFloat(snap.depth0[2], 0.0f, 100.0f, 40.0f),
        SafeFloat(snap.depth0[3], 0.0f, 1.0f, 0.0f));
    SetInt4(runtime, g_ru.flagsInt,
        SafeInt(snap.flagsInt[0], 16, 128),
        SafeInt(snap.flagsInt[1], 0, 2),
        SafeInt(snap.flagsInt[2], 0, 63),
        0);
}

static void UpdateVertPrevChannel(effect_runtime *runtime, uint32_t frameTick)
{
    if (!g_vu.resolved || (g_vu.active.handle == 0 && (frameTick % 60u) == 56u))
        ResolveVertPrevUniforms(runtime);

    if (g_vu.active.handle == 0)
        return;

    if (g_vShmView == nullptr)
    {
        if ((frameTick % 60u) != 29u || !TryOpenVertPrevSharedMemory())
        {
            SetInt1(runtime, g_vu.active, 0);
            return;
        }
    }

    HVPBridgeDataV1 snap;
    if (TryReadSeqlock(g_vShmView, snap))
    {
        g_lastVertPrevSnap = snap;
        g_hasLastVertPrevSnap = true;
    }
    else if (g_hasLastVertPrevSnap)
    {
        snap = g_lastVertPrevSnap;
    }
    else
    {
        SetInt1(runtime, g_vu.active, 0);
        return;
    }

    if (snap.magic != HVP_IPC_MAGIC || snap.version != HVP_IPC_VERSION)
    {
        SetInt1(runtime, g_vu.active, 0);
        return;
    }

    if (snap.sequence != g_vLastSeq)
    {
        g_vLastSeq = snap.sequence;
        g_vStaleFrames = 0;
    }
    else if (g_vStaleFrames < 1000)
    {
        ++g_vStaleFrames;
    }

    const int32_t vpActive = (g_vStaleFrames < 90 && snap.active == 1u) ? 1 : 0;
    SetInt1(runtime, g_vu.active, vpActive);

    if (vpActive != 1)
        return;

    SetFloat4(runtime, g_vu.params0,
        SafeFloat(snap.params0[0], 0.0f, 3.0f, 0.0f),
        SafeFloat(snap.params0[1], -1.0f, 1.0f, 0.0f),
        SafeFloat(snap.params0[2], 0.0f, 1.0f, 0.35f),
        SafeFloat(snap.params0[3], 0.0f, 1.0f, 0.65f));
    SetFloat4(runtime, g_vu.params1,
        SafeFloat(snap.params1[0], 0.0f, 1.0f, 0.45f),
        SafeFloat(snap.params1[1], 0.45f, 1.0f, 1.0f),
        0.0f, 0.0f);
    SetInt4(runtime, g_vu.modesInt,
        SafeInt(snap.modesInt[0], 0, 2),
        SafeInt(snap.modesInt[1], 0, 6),
        SafeInt(snap.modesInt[2], 0, 1),
        0);
}

// ============================================================================
//  PER-FRAME UPDATE: CHANNEL 7 (STAGE & 3D PROP/SDF ENGINE)
// ============================================================================
static void UpdateStageTextAtlas(effect_runtime *runtime, uint32_t frameTick)
{
    if (g_su.textSdfTex.handle == 0)
        return;

    if (g_sTextShmView == nullptr)
    {
        if ((frameTick % 30u) == 13u)
            TryOpenStageTextSharedMemory();
        if (g_sTextShmView == nullptr)
            return;
    }

    const volatile uint32_t *seqPtr = reinterpret_cast<const volatile uint32_t *>(&g_sTextShmView->hdr.sequence);
    const uint32_t seq1 = *seqPtr;
    if ((seq1 & 1u) != 0u || seq1 == 0u || seq1 == g_sTextLastSeq)
        return;

    std::atomic_thread_fence(std::memory_order_acquire);
    HSStageTextHeaderV1 hdr = g_sTextShmView->hdr;
    if (hdr.magic != HSTX_IPC_MAGIC || hdr.version != HSTX_IPC_VERSION ||
        hdr.width != HSTX_ATLAS_W || hdr.height != HSTX_ATLAS_H ||
        hdr.bytesPerPixel != HSTX_BPP)
        return;

    if (g_sTextCopyBuf.size() != HSTX_ATLAS_BYTES)
        g_sTextCopyBuf.resize(HSTX_ATLAS_BYTES);

    std::memcpy(g_sTextCopyBuf.data(), g_sTextShmView->pixels, HSTX_ATLAS_BYTES);
    std::atomic_thread_fence(std::memory_order_acquire);
    const uint32_t seq2 = *seqPtr;
    if (seq1 != seq2)
        return;

    runtime->update_texture(g_su.textSdfTex, HSTX_ATLAS_W, HSTX_ATLAS_H, g_sTextCopyBuf.data());
    g_sTextLastSeq = seq1;
}

static void UpdateStageChannel(effect_runtime *runtime, uint32_t frameTick)
{
    if (!g_su.resolved || (g_su.active.handle == 0 && (frameTick % 60u) == 58u))
        ResolveStageUniforms(runtime);

    if (g_su.active.handle == 0)
        return;

    if (g_sShmView == nullptr)
    {
        if ((frameTick % 30u) == 27u)
            TryOpenStageSharedMemory();

        if (g_sShmView == nullptr)
        {
            SetInt1(runtime, g_su.active, 0);
            return;
        }
    }

    HSStageDataV1 snap;
    if (TryReadSeqlock(g_sShmView, snap))
    {
        g_lastStageSnap = snap;
        g_hasLastStageSnap = true;
    }
    else if (g_hasLastStageSnap)
    {
        snap = g_lastStageSnap;
    }
    else
    {
        SetInt1(runtime, g_su.active, 0);
        return;
    }

    if (snap.magic != HST_IPC_MAGIC || snap.version != HST_IPC_VERSION)
    {
        SetInt1(runtime, g_su.active, 0);
        return;
    }

    if (snap.sequence != g_sLastSeq)
    {
        g_sLastSeq = snap.sequence;
        g_sStaleFrames = 0;
    }
    else if (g_sStaleFrames < 1000)
    {
        ++g_sStaleFrames;
    }

    const int32_t stageState = (g_sStaleFrames < 90) ? SafeInt(static_cast<int32_t>(snap.active), 0, 2) : 0;
    SetInt1(runtime, g_su.active, stageState);

    // Sync Stage3D Cyclorama mask into StudioLight so Stage3D -> StudioLight keeps 3D Neon & Light Wireframes 100% visible!
    bool pushStageMask = false;
    if (stageState == 1 && g_su.technique.handle != 0 && runtime->get_technique_state(g_su.technique))
    {
        const int32_t pc = SafeInt(snap.propCount, 0, HST_MAX_PROPS);
        for (int i = 0; i < pc; ++i)
        {
            const HSStagePropV1 &P = snap.props[i];
            if (P.enabled != 0 && P.shapeType <= 1)
            {
                SetFloat4(runtime, g_u.stageMask0,
                    1.0f,
                    SafeFloat(P.viewFwd[3], 0.05f, 100.0f, 4.5f),
                    SafeFloat(P.params0[2], 0.005f, 2.0f, 0.06f),
                    ((P.flags & 8) != 0) ? 1.0f : 0.0f);
                SetFloat4(runtime, g_u.stageFloorPos,
                    SafeFloat(P.viewPos[0], -500.0f, 500.0f, 0.0f),
                    SafeFloat(P.viewPos[1], -500.0f, 500.0f, 0.0f),
                    SafeFloat(P.viewPos[2], -500.0f, 500.0f, 3.0f),
                    0.0f);
                SetFloat4(runtime, g_u.stageFloorUp,
                    SafeFloat(P.viewUp[0], -1.0f, 1.0f, 0.0f),
                    SafeFloat(P.viewUp[1], -1.0f, 1.0f, 1.0f),
                    SafeFloat(P.viewUp[2], -1.0f, 1.0f, 0.0f),
                    0.0f);
                pushStageMask = true;
                break;
            }
        }
    }
    if (!pushStageMask)
        SetFloat4(runtime, g_u.stageMask0, 0.0f, 100.0f, 0.05f, 0.0f);

    if (stageState != 1)
        return;

    // Lazily upload HD 3D Text SDF atlas (0.00 ms unless text/font changed or shaders reloaded!)
    UpdateStageTextAtlas(runtime, frameTick);

    const int32_t propCount = SafeInt(snap.propCount, 0, HST_MAX_PROPS);
    const int32_t selProp   = SafeInt(snap.selectedPropIdx, -1, HST_MAX_PROPS - 1);
    const int32_t dbgView   = SafeInt(snap.debugView, 0, 3);

    const bool lightsValid = g_hasLastStudioSnap && g_staleFrames < 90 && g_lastStudioSnap.active == 1u;
    const int32_t lightCount = lightsValid ? SafeInt(g_lastStudioSnap.lightCount, 0, HS_MAX_LIGHTS) : 0;
    const float masterExpEV  = lightsValid ? SafeFloat(g_lastStudioSnap.masterExposureEV, -6.0f, 6.0f, 0.0f) : 0.0f;

    SetInt4(runtime, g_su.metaInt, propCount, selProp, dbgView, lightCount);
    SetFloat4(runtime, g_su.camParams,
        SafeFloat(snap.fovDegrees, 10.0f, 120.0f, 45.0f),
        SafeFloat(snap.depthScale, 0.01f, 5.0f, 0.1f),
        SafeFloat(snap.skyCutoff, 0.50f, 0.9999f, 0.985f),
        SafeFloat(snap.showWireframes, 0.0f, 1.0f, 0.0f));
    SetFloat4(runtime, g_su.subjectPos,
        SafeFloat(snap.subjectViewPos[0], -500.0f, 500.0f, 0.0f),
        SafeFloat(snap.subjectViewPos[1], -500.0f, 500.0f, -0.5f),
        SafeFloat(snap.subjectViewPos[2], 0.05f, 500.0f, 3.0f),
        SafeFloat(snap.subjectViewPos[3], 0.05f, 500.0f, 3.0f));
    const bool propsPassActive = (g_su.techniqueProps.handle != 0 && runtime->get_technique_state(g_su.techniqueProps));
    SetFloat4(runtime, g_su.lightGlobals, masterExpEV, lightsValid ? 1.0f : 0.0f, propsPassActive ? 1.0f : 0.0f, 0.0f);

    SetFloat4Sanitized(runtime, g_su.mistParams0, snap.mistParams0, 0.0f, 100.0f, 0.0f);
    SetFloat4Sanitized(runtime, g_su.mistParams1, snap.mistParams1, 0.0f, 4.0f, 0.0f);
    SetFloat4Sanitized(runtime, g_su.mistParams2, snap.mistParams2, -100.0f, 1000.0f, 0.0f);

    int32_t propMetaBuf[HST_MAX_PROPS * 4] = {};
    float   propPosBuf[HST_MAX_PROPS * 4]  = {};
    float   propRgtBuf[HST_MAX_PROPS * 4]  = {};
    float   propUpBuf[HST_MAX_PROPS * 4]   = {};
    float   propFwdBuf[HST_MAX_PROPS * 4]  = {};
    float   propColABuf[HST_MAX_PROPS * 4] = {};
    float   propColBBuf[HST_MAX_PROPS * 4] = {};
    float   propPrmBuf[HST_MAX_PROPS * 4]  = {};

    for (int i = 0; i < HST_MAX_PROPS; ++i)
    {
        const HSStagePropV1 &P = snap.props[i];
        const int o = i * 4;
        const int32_t en = (i < propCount && P.enabled != 0) ? 1 : 0;
        propMetaBuf[o + 0] = en;
        propMetaBuf[o + 1] = SafeInt(P.shapeType, 0, 8);
        propMetaBuf[o + 2] = SafeInt(P.styleMode, 0, 8);
        propMetaBuf[o + 3] = P.flags;

        const bool isText = (propMetaBuf[o + 1] == 2);

        propPosBuf[o + 0]  = SafeFloat(P.viewPos[0], -500.0f, 500.0f, 0.0f);
        propPosBuf[o + 1]  = SafeFloat(P.viewPos[1], -500.0f, 500.0f, 0.0f);
        propPosBuf[o + 2]  = SafeFloat(P.viewPos[2], -500.0f, 500.0f, 3.0f);
        propPosBuf[o + 3]  = SafeFloat(P.viewPos[3], 0.1f, 50.0f, isText ? 0.75f : 6.0f);

        propRgtBuf[o + 0]  = SafeFloat(P.viewRight[0], -1.0f, 1.0f, 1.0f);
        propRgtBuf[o + 1]  = SafeFloat(P.viewRight[1], -1.0f, 1.0f, 0.0f);
        propRgtBuf[o + 2]  = SafeFloat(P.viewRight[2], -1.0f, 1.0f, 0.0f);
        propRgtBuf[o + 3]  = SafeFloat(P.viewRight[3], isText ? 0.002f : 0.05f, 25.0f, isText ? 0.08f : 2.0f);

        propUpBuf[o + 0]   = SafeFloat(P.viewUp[0], -1.0f, 1.0f, 0.0f);
        propUpBuf[o + 1]   = SafeFloat(P.viewUp[1], -1.0f, 1.0f, 1.0f);
        propUpBuf[o + 2]   = SafeFloat(P.viewUp[2], -1.0f, 1.0f, 0.0f);
        propUpBuf[o + 3]   = SafeFloat(P.viewUp[3], 0.1f, 30.0f, isText ? 1.5f : 2.5f);

        propFwdBuf[o + 0]  = SafeFloat(P.viewFwd[0], -1.0f, 1.0f, 0.0f);
        propFwdBuf[o + 1]  = SafeFloat(P.viewFwd[1], -1.0f, 1.0f, 0.0f);
        propFwdBuf[o + 2]  = SafeFloat(P.viewFwd[2], -1.0f, 1.0f, 1.0f);
        propFwdBuf[o + 3]  = SafeFloat(P.viewFwd[3], isText ? 0.0f : 0.05f, 100.0f, isText ? 0.015f : 4.5f);

        propColABuf[o + 0] = SafeFloat(P.baseColor[0], 0.0f, 1.0f, 0.90f);
        propColABuf[o + 1] = SafeFloat(P.baseColor[1], 0.0f, 1.0f, 0.90f);
        propColABuf[o + 2] = SafeFloat(P.baseColor[2], 0.0f, 1.0f, 0.92f);
        propColABuf[o + 3] = SafeFloat(P.baseColor[3], 0.05f, 1.0f, 0.85f);

        propColBBuf[o + 0] = SafeFloat(P.accentColor[0], 0.0f, 1.0f, 0.72f);
        propColBBuf[o + 1] = SafeFloat(P.accentColor[1], 0.0f, 1.0f, 0.75f);
        propColBBuf[o + 2] = SafeFloat(P.accentColor[2], 0.0f, 1.0f, 0.80f);
        propColBBuf[o + 3] = SafeFloat(P.accentColor[3], 0.0f, 4.0f, 0.0f);

        propPrmBuf[o + 0]  = SafeFloat(P.params0[0], 0.0f, 2.0f, 0.85f);
        propPrmBuf[o + 1]  = SafeFloat(P.params0[1], 0.0f, isText ? 4.0f : 1.0f, isText ? 0.0f : 0.55f);
        propPrmBuf[o + 2]  = SafeFloat(P.params0[2], 0.002f, 2.0f, 0.06f);
        propPrmBuf[o + 3]  = SafeFloat(P.params0[3], isText ? -3.2f : 0.15f, isText ? 3.2f : 6.0f, isText ? 0.0f : 0.95f);
    }

    if (g_su.propMeta.handle != 0)    runtime->set_uniform_value_int  (g_su.propMeta,    propMetaBuf, HST_MAX_PROPS * 4);
    if (g_su.propPos.handle != 0)     runtime->set_uniform_value_float(g_su.propPos,     propPosBuf,  HST_MAX_PROPS * 4);
    if (g_su.propRight.handle != 0)   runtime->set_uniform_value_float(g_su.propRight,   propRgtBuf,  HST_MAX_PROPS * 4);
    if (g_su.propUp.handle != 0)      runtime->set_uniform_value_float(g_su.propUp,      propUpBuf,   HST_MAX_PROPS * 4);
    if (g_su.propFwd.handle != 0)     runtime->set_uniform_value_float(g_su.propFwd,     propFwdBuf,  HST_MAX_PROPS * 4);
    if (g_su.propColA.handle != 0)    runtime->set_uniform_value_float(g_su.propColA,    propColABuf, HST_MAX_PROPS * 4);
    if (g_su.propColB.handle != 0)    runtime->set_uniform_value_float(g_su.propColB,    propColBBuf, HST_MAX_PROPS * 4);
    if (g_su.propParams0.handle != 0) runtime->set_uniform_value_float(g_su.propParams0, propPrmBuf,  HST_MAX_PROPS * 4);

    if (lightsValid && lightCount > 0)
    {
        int32_t lMeta[HS_MAX_LIGHTS * 4] = {};
        float   lPosI[HS_MAX_LIGHTS * 4] = {};
        float   lTgtS[HS_MAX_LIGHTS * 4] = {};
        float   lColK[HS_MAX_LIGHTS * 4] = {};
        float   lCone[HS_MAX_LIGHTS * 4] = {};

        for (int i = 0; i < lightCount; ++i)
        {
            const HSBridgeLightV4 &L = g_lastStudioSnap.lights[i];
            const int o = i * 4;
            lMeta[o + 0] = (L.enabled != 0) ? 1 : 0;
            lMeta[o + 1] = SafeInt(L.type, 0, 9);
            lMeta[o + 2] = SafeInt(L.gobo, 0, 6);
            lMeta[o + 3] = (L.castShadow >= 0) ? 1 : 0;

            lPosI[o + 0] = SafeFloat(L.viewPos[0], -500.0f, 500.0f, 0.0f);
            lPosI[o + 1] = SafeFloat(L.viewPos[1], -500.0f, 500.0f, 0.0f);
            lPosI[o + 2] = SafeFloat(L.viewPos[2], -500.0f, 500.0f, 2.0f);
            lPosI[o + 3] = SafeFloat(L.intensity, 0.0f, 50.0f, 0.0f);

            lTgtS[o + 0] = SafeFloat(L.viewTarget[0], -500.0f, 500.0f, 0.0f);
            lTgtS[o + 1] = SafeFloat(L.viewTarget[1], -500.0f, 500.0f, 0.0f);
            lTgtS[o + 2] = SafeFloat(L.viewTarget[2], -500.0f, 500.0f, 2.0f);
            lTgtS[o + 3] = SafeFloat(L.size, 0.01f, 10.0f, 1.0f);

            lColK[o + 0] = SafeFloat(L.color[0], 0.0f, 1.0f, 1.0f);
            lColK[o + 1] = SafeFloat(L.color[1], 0.0f, 1.0f, 1.0f);
            lColK[o + 2] = SafeFloat(L.color[2], 0.0f, 1.0f, 1.0f);
            lColK[o + 3] = SafeFloat(L.kelvin, 1500.0f, 15000.0f, 5000.0f);

            lCone[o + 0] = SafeFloat(L.range, 0.2f, 200.0f, 12.0f);
            lCone[o + 1] = SafeFloat(L.spotAngle, -360.0f, 360.0f, 35.0f);
            lCone[o + 2] = SafeFloat(L.spotSoftness, 0.0f, 4.0f, 0.45f);
            lCone[o + 3] = SafeFloat(L.shadowStrength, 0.0f, 1.0f, 0.90f);
        }

        if (g_su.lightMeta.handle != 0)    runtime->set_uniform_value_int  (g_su.lightMeta,    lMeta, HS_MAX_LIGHTS * 4);
        if (g_su.lightPosInt.handle != 0)  runtime->set_uniform_value_float(g_su.lightPosInt,  lPosI, HS_MAX_LIGHTS * 4);
        if (g_su.lightTgtSize.handle != 0) runtime->set_uniform_value_float(g_su.lightTgtSize, lTgtS, HS_MAX_LIGHTS * 4);
        if (g_su.lightColKel.handle != 0)  runtime->set_uniform_value_float(g_su.lightColKel,  lColK, HS_MAX_LIGHTS * 4);
        if (g_su.lightCone.handle != 0)    runtime->set_uniform_value_float(g_su.lightCone,    lCone, HS_MAX_LIGHTS * 4);
    }
}

static void OnBeginEffects(effect_runtime *runtime, command_list *, resource_view, resource_view)
{
    CallbackGuard guard;
    if (!guard.entered || runtime == nullptr) return;

    if (runtime != g_lastRuntime)
        ResetUniformCachesForRuntime(runtime);

    static uint32_t frameTick = 0;
    ++frameTick;

    UpdateStudioChannel(runtime, frameTick);
    UpdateColorChannel(runtime, frameTick);
    UpdateOpticsChannel(runtime, frameTick);
    UpdateSsgiChannel(runtime, frameTick);
    UpdateGodRaysChannel(runtime, frameTick);
    UpdateVertPrevChannel(runtime, frameTick);
    UpdateStageChannel(runtime, frameTick);
}

// ============================================================================
//  PRESENT CALLBACK — STATUS REPORTING & 1-CLICK ENABLE FOR ALL 5 CHANNELS
// ============================================================================
static void OnPresent(effect_runtime *runtime)
{
    CallbackGuard guard;
    if (!guard.entered || runtime == nullptr) return;

    if (runtime != g_lastRuntime)
        ResetUniformCachesForRuntime(runtime);

    static uint32_t presentTick = 0;
    ++presentTick;

    if (!g_u.resolved || (g_u.technique.handle == 0 && (presentTick % 60u) == 0u))
        ResolveStudioUniforms(runtime);
    if (!g_cu.resolved || (g_cu.technique.handle == 0 && (presentTick % 60u) == 15u))
        ResolveColorUniforms(runtime);
    if (!g_ou.resolved || (g_ou.technique.handle == 0 && (presentTick % 60u) == 30u))
        ResolveOpticsUniforms(runtime);
    if (!g_gu.resolved || (g_gu.technique.handle == 0 && (presentTick % 60u) == 45u))
        ResolveSsgiUniforms(runtime);
    if (!g_ru.resolved || (g_ru.technique.handle == 0 && (presentTick % 60u) == 52u))
        ResolveGodRaysUniforms(runtime);
    if (!g_vu.resolved || (g_vu.technique.handle == 0 && (presentTick % 60u) == 56u))
        ResolveVertPrevUniforms(runtime);
    if (!g_su.resolved || (g_su.technique.handle == 0 && (presentTick % 60u) == 58u))
        ResolveStageUniforms(runtime);

    if (g_shmView == nullptr && (presentTick % 30u) == 1u)
        TryOpenSharedMemory();
    if (g_cShmView == nullptr && (presentTick % 30u) == 16u)
        TryOpenColorSharedMemory();
    if (g_oShmView == nullptr && (presentTick % 30u) == 21u)
        TryOpenOpticsSharedMemory();
    if (g_gShmView == nullptr && (presentTick % 30u) == 26u)
        TryOpenSsgiSharedMemory();
    if (g_rShmView == nullptr && (presentTick % 30u) == 28u)
        TryOpenGodRaysSharedMemory();
    if (g_vShmView == nullptr && (presentTick % 30u) == 29u)
        TryOpenVertPrevSharedMemory();
    if (g_sShmView == nullptr && (presentTick % 30u) == 27u)
        TryOpenStageSharedMemory();

    bool effectsOn = runtime->get_effects_state();

    // --- Channel 1 (StudioLight) Status & 1-Click Enable ---
    uint32_t studioShaderState = 0;
    if (g_u.technique.handle != 0)
        studioShaderState = runtime->get_technique_state(g_u.technique) ? 2u : 1u;

    if (g_shmView != nullptr)
    {
        HSBridgeDataV4 snap;
        if (TryReadSeqlock(g_shmView, snap) && snap.magic == HS_IPC_MAGIC && snap.version == HS_IPC_VERSION)
        {
            if (!g_hasInitEnableReq)
            {
                g_hasInitEnableReq = true;
                g_lastEnableReqSeq = snap.requestEnableSeq;
            }
            else if (snap.requestEnableSeq != g_lastEnableReqSeq)
            {
                g_lastEnableReqSeq = snap.requestEnableSeq;
                if (snap.requestEnableSeq != 0)
                {
                    if (!effectsOn) { runtime->set_effects_state(true); effectsOn = true; }
                    if (g_u.technique.handle != 0 && studioShaderState == 1u)
                    {
                        runtime->set_technique_state(g_u.technique, true);
                        studioShaderState = 2u;
                    }
                }
            }
        }
    }

    if (g_statusView == nullptr && (presentTick % 30u) == 1u)
        TryOpenStatusMemory();

    if (g_statusView != nullptr)
    {
        HSBridgeStatusV1 st;
        st.magic           = HS_STATUS_MAGIC;
        st.version         = HS_STATUS_VERSION;
        st.bridgeHeartbeat = ++g_statusHeartbeat;
        st.shaderState     = studioShaderState;
        st.effectsEnabled  = effectsOn ? 1u : 0u;
        st.bridgeVersion   = HS_BRIDGE_VERSION;
        st.hasUniforms     = (g_u.active.handle != 0) ? 1u : 0u;
        st.pad             = 0u;
        std::memcpy(g_statusView, &st, sizeof(HSBridgeStatusV1));
    }

    // --- Channel 2 (ColorStudio) Status & 1-Click Enable ---
    uint32_t colorShaderState = 0;
    if (g_cu.technique.handle != 0)
        colorShaderState = runtime->get_technique_state(g_cu.technique) ? 2u : 1u;

    if (g_cShmView != nullptr)
    {
        HCBridgeDataV1 csnap;
        if (TryReadSeqlock(g_cShmView, csnap) && csnap.magic == HC_IPC_MAGIC && csnap.version == HC_IPC_VERSION)
        {
            if (!g_cHasInitEnableReq)
            {
                g_cHasInitEnableReq = true;
                g_cLastEnableReqSeq = csnap.requestEnableSeq;
            }
            else if (csnap.requestEnableSeq != g_cLastEnableReqSeq)
            {
                g_cLastEnableReqSeq = csnap.requestEnableSeq;
                if (csnap.requestEnableSeq != 0)
                {
                    if (!effectsOn) { runtime->set_effects_state(true); effectsOn = true; }
                    if (g_cu.technique.handle != 0 && colorShaderState == 1u)
                    {
                        runtime->set_technique_state(g_cu.technique, true);
                        colorShaderState = 2u;
                    }
                }
            }
        }
    }

    if (g_cStatusView == nullptr && (presentTick % 30u) == 16u)
        TryOpenColorStatusMemory();

    if (g_cStatusView != nullptr)
    {
        HCBridgeStatusV1 cst;
        cst.magic           = HC_STATUS_MAGIC;
        cst.version         = HC_STATUS_VERSION;
        cst.bridgeHeartbeat = ++g_cStatusHeartbeat;
        cst.shaderState     = colorShaderState;
        cst.effectsEnabled  = effectsOn ? 1u : 0u;
        cst.bridgeVersion   = HS_BRIDGE_VERSION;
        cst.hasUniforms     = (g_cu.active.handle != 0) ? 1u : 0u;
        cst.pad             = 0u;
        std::memcpy(g_cStatusView, &cst, sizeof(HCBridgeStatusV1));
    }

    // --- Channel 3 (OpticsDOF) Status & 1-Click Enable ---
    uint32_t opticsShaderState = 0;
    if (g_ou.technique.handle != 0)
        opticsShaderState = runtime->get_technique_state(g_ou.technique) ? 2u : 1u;

    if (g_oShmView != nullptr)
    {
        HOBridgeDataV1 osnap;
        if (TryReadSeqlock(g_oShmView, osnap) && osnap.magic == HO_IPC_MAGIC && osnap.version == HO_IPC_VERSION)
        {
            if (!g_oHasInitEnableReq)
            {
                g_oHasInitEnableReq = true;
                g_oLastEnableReqSeq = osnap.requestEnableSeq;
            }
            else if (osnap.requestEnableSeq != g_oLastEnableReqSeq)
            {
                g_oLastEnableReqSeq = osnap.requestEnableSeq;
                if (osnap.requestEnableSeq != 0)
                {
                    if (!effectsOn) { runtime->set_effects_state(true); effectsOn = true; }
                    if (g_ou.technique.handle != 0 && opticsShaderState == 1u)
                    {
                        runtime->set_technique_state(g_ou.technique, true);
                        opticsShaderState = 2u;
                    }
                }
            }
        }
    }

    if (g_oStatusView == nullptr && (presentTick % 30u) == 21u)
        TryOpenOpticsStatusMemory();

    if (g_oStatusView != nullptr)
    {
        HOBridgeStatusV1 ost;
        ost.magic           = HO_STATUS_MAGIC;
        ost.version         = HO_STATUS_VERSION;
        ost.bridgeHeartbeat = ++g_oStatusHeartbeat;
        ost.shaderState     = opticsShaderState;
        ost.effectsEnabled  = effectsOn ? 1u : 0u;
        ost.bridgeVersion   = HS_BRIDGE_VERSION;
        ost.hasUniforms     = (g_ou.active.handle != 0) ? 1u : 0u;
        ost.pad             = 0u;
        std::memcpy(g_oStatusView, &ost, sizeof(HOBridgeStatusV1));
    }

    // --- Channel 4 (SSGI Studio) Status & 1-Click Enable ---
    uint32_t ssgiShaderState = 0;
    if (g_gu.technique.handle != 0)
        ssgiShaderState = runtime->get_technique_state(g_gu.technique) ? 2u : 1u;

    if (g_gShmView != nullptr)
    {
        HGBridgeDataV1 gsnap;
        if (TryReadSeqlock(g_gShmView, gsnap) && gsnap.magic == HG_IPC_MAGIC && gsnap.version == HG_IPC_VERSION)
        {
            if (!g_gHasInitEnableReq)
            {
                g_gHasInitEnableReq = true;
                g_gLastEnableReqSeq = gsnap.requestEnableSeq;
            }
            else if (gsnap.requestEnableSeq != g_gLastEnableReqSeq)
            {
                g_gLastEnableReqSeq = gsnap.requestEnableSeq;
                if (gsnap.requestEnableSeq != 0)
                {
                    if (!effectsOn) { runtime->set_effects_state(true); effectsOn = true; }
                    if (g_gu.technique.handle != 0 && ssgiShaderState == 1u)
                    {
                        runtime->set_technique_state(g_gu.technique, true);
                        ssgiShaderState = 2u;
                    }
                }
            }
        }
    }

    if (g_gStatusView == nullptr && (presentTick % 30u) == 26u)
        TryOpenSsgiStatusMemory();

    if (g_gStatusView != nullptr)
    {
        HGBridgeStatusV1 gst;
        gst.magic           = HG_STATUS_MAGIC;
        gst.version         = HG_STATUS_VERSION;
        gst.bridgeHeartbeat = ++g_gStatusHeartbeat;
        gst.shaderState     = ssgiShaderState;
        gst.effectsEnabled  = effectsOn ? 1u : 0u;
        gst.bridgeVersion   = HS_BRIDGE_VERSION;
        gst.hasUniforms     = (g_gu.active.handle != 0) ? 1u : 0u;
        gst.pad             = 0u;
        std::memcpy(g_gStatusView, &gst, sizeof(HGBridgeStatusV1));
    }

    // --- Channel 5 (GodRays) Status & 1-Click Enable ---
    uint32_t godRaysShaderState = 0;
    if (g_ru.technique.handle != 0)
        godRaysShaderState = runtime->get_technique_state(g_ru.technique) ? 2u : 1u;

    if (g_rShmView != nullptr)
    {
        HGRBridgeDataV1 rsnap;
        if (TryReadSeqlock(g_rShmView, rsnap) && rsnap.magic == HGR_IPC_MAGIC && rsnap.version == HGR_IPC_VERSION)
        {
            if (!g_rHasInitEnableReq)
            {
                g_rHasInitEnableReq = true;
                g_rLastEnableReqSeq = rsnap.requestEnableSeq;
            }
            else if (rsnap.requestEnableSeq != g_rLastEnableReqSeq)
            {
                g_rLastEnableReqSeq = rsnap.requestEnableSeq;
                if (rsnap.requestEnableSeq != 0)
                {
                    if (!effectsOn) { runtime->set_effects_state(true); effectsOn = true; }
                    if (g_ru.technique.handle != 0 && godRaysShaderState == 1u)
                    {
                        runtime->set_technique_state(g_ru.technique, true);
                        godRaysShaderState = 2u;
                    }
                }
            }

            if (!g_hasInitReloadReq)
            {
                g_hasInitReloadReq = true;
                g_lastReloadReqSeq = rsnap.requestReloadSeq;
            }
            else if (rsnap.requestReloadSeq != g_lastReloadReqSeq)
            {
                g_lastReloadReqSeq = rsnap.requestReloadSeq;
                const uint32_t seqLow = rsnap.requestReloadSeq & 0xFFFFu;
                if (seqLow != 0u)
                {
                    const bool forceFull = (rsnap.requestReloadSeq & 0x01000000u) != 0u;
                    uint32_t targetMask = (rsnap.requestReloadSeq >> 16) & 0x7Fu;
                    if (targetMask == 0u)
                        targetMask = 0x7Fu; // Default: all 7 Helesthetic core shaders

                    static constexpr const char *kCoreEffectNames[7] = {
                        "Helesthetic_StudioLight.fx",
                        "Helesthetic_ColorStudio.fx",
                        "Helesthetic_OpticsDOF.fx",
                        "Helesthetic_SSGI_Studio.fx",
                        "Helesthetic_GodRays.fx",
                        "Helesthetic_VerticalPreview.fx",
                        "Helesthetic_Stage3D.fx",
                    };
                    const bool coreLoaded[7] = {
                        g_u.technique.handle  != 0,
                        g_cu.technique.handle != 0,
                        g_ou.technique.handle != 0,
                        g_gu.technique.handle != 0,
                        g_ru.technique.handle != 0,
                        g_vu.technique.handle != 0,
                        g_su.technique.handle != 0,
                    };

                    bool needFullReload = forceFull;
                    if (!needFullReload)
                    {
                        for (int i = 0; i < 7; ++i)
                        {
                            if ((targetMask & (1u << i)) != 0u && !coreLoaded[i])
                            {
                                needFullReload = true; // New/unloaded .fx requires full search-path scan
                                break;
                            }
                        }
                    }

                    if (needFullReload)
                    {
                        char curVal[16] = {};
                        size_t curSize = sizeof(curVal);
                        const bool hasVal = runtime->get_preprocessor_definition("HELESTHETIC_RELOAD", curVal, &curSize);
                        const char *nextVal = (hasVal && curVal[0] == '1') ? "2" : "1";
                        runtime->set_preprocessor_definition("HELESTHETIC_RELOAD", nextVal);
                    }
                    else
                    {
                        // Smart Fast Reload: scoped per-effect preprocessor toggle preserves shader cache for all 100+ other shaders
                        for (int i = 0; i < 7; ++i)
                        {
                            if ((targetMask & (1u << i)) == 0u || !coreLoaded[i])
                                continue;
                            char curVal[16] = {};
                            size_t curSize = sizeof(curVal);
                            const bool hasVal = runtime->get_preprocessor_definition_for_effect(
                                kCoreEffectNames[i], "HELESTHETIC_RELOAD", curVal, &curSize);
                            const char *nextVal = (hasVal && curVal[0] == '1') ? "2" : "1";
                            runtime->set_preprocessor_definition_for_effect(
                                kCoreEffectNames[i], "HELESTHETIC_RELOAD", nextVal);
                        }
                    }
                }
            }
        }
    }

    if (g_rStatusView == nullptr && (presentTick % 30u) == 28u)
        TryOpenGodRaysStatusMemory();

    if (g_rStatusView != nullptr)
    {
        HGRBridgeStatusV1 rst;
        rst.magic                = HGR_STATUS_MAGIC;
        rst.version              = HGR_STATUS_VERSION;
        rst.bridgeHeartbeat      = ++g_rStatusHeartbeat;
        rst.shaderState          = godRaysShaderState;
        rst.effectsEnabled       = effectsOn ? 1u : 0u;
        rst.bridgeVersion        = HS_BRIDGE_VERSION;
        rst.hasUniforms          = (g_ru.active.handle != 0) ? 1u : 0u;
        rst.reloadCompletedCount = g_reloadCompletedCount.load(std::memory_order_acquire);
        std::memcpy(g_rStatusView, &rst, sizeof(HGRBridgeStatusV1));
    }

    // --- Channel 6 (Vertical Previewer) Status & 1-Click Auto-Enable ---
    uint32_t vpShaderState = 0;
    if (g_vu.technique.handle != 0)
        vpShaderState = runtime->get_technique_state(g_vu.technique) ? 2u : 1u;

    if (g_vShmView != nullptr)
    {
        HVPBridgeDataV1 vsnap;
        if (TryReadSeqlock(g_vShmView, vsnap) && vsnap.magic == HVP_IPC_MAGIC && vsnap.version == HVP_IPC_VERSION)
        {
            if (!g_vHasInitEnableReq)
            {
                g_vHasInitEnableReq = true;
                g_vLastEnableReqSeq = vsnap.requestEnableSeq;
            }
            else if (vsnap.requestEnableSeq != g_vLastEnableReqSeq)
            {
                g_vLastEnableReqSeq = vsnap.requestEnableSeq;
                if (vsnap.requestEnableSeq != 0)
                {
                    if (!effectsOn) { runtime->set_effects_state(true); effectsOn = true; }
                    if (g_vu.technique.handle != 0 && vpShaderState == 1u)
                    {
                        runtime->set_technique_state(g_vu.technique, true);
                        vpShaderState = 2u;
                    }
                }
            }
        }
    }

    if (g_vStatusView == nullptr && (presentTick % 30u) == 29u)
        TryOpenVertPrevStatusMemory();

    if (g_vStatusView != nullptr)
    {
        HVPBridgeStatusV1 vst;
        vst.magic           = HVP_STATUS_MAGIC;
        vst.version         = HVP_STATUS_VERSION;
        vst.bridgeHeartbeat = ++g_vStatusHeartbeat;
        vst.shaderState     = vpShaderState;
        vst.effectsEnabled  = effectsOn ? 1u : 0u;
        vst.bridgeVersion   = HS_BRIDGE_VERSION;
        vst.hasUniforms     = (g_vu.active.handle != 0) ? 1u : 0u;
        vst.pad             = 0u;
        std::memcpy(g_vStatusView, &vst, sizeof(HVPBridgeStatusV1));
    }

    // --- Channel 7 (Stage & 3D Prop/SDF Engine) Status & 1-Click Auto-Enable ---
    uint32_t stageShaderState = 0;
    if (g_su.technique.handle != 0)
        stageShaderState = runtime->get_technique_state(g_su.technique) ? 2u : 1u;

    if (g_sShmView != nullptr)
    {
        HSStageDataV1 ssnap;
        if (TryReadSeqlock(g_sShmView, ssnap) && ssnap.magic == HST_IPC_MAGIC && ssnap.version == HST_IPC_VERSION)
        {
            if (!g_sHasInitEnableReq)
            {
                g_sHasInitEnableReq = true;
                g_sLastEnableReqSeq = ssnap.requestEnableSeq;
            }
            else if (ssnap.requestEnableSeq != g_sLastEnableReqSeq)
            {
                g_sLastEnableReqSeq = ssnap.requestEnableSeq;
                if (ssnap.requestEnableSeq != 0)
                {
                    if (!effectsOn) { runtime->set_effects_state(true); effectsOn = true; }
                    if (g_su.technique.handle != 0 && stageShaderState == 1u)
                    {
                        runtime->set_technique_state(g_su.technique, true);
                        stageShaderState = 2u;
                    }
                    if (g_su.techniqueProps.handle != 0 && !runtime->get_technique_state(g_su.techniqueProps))
                    {
                        runtime->set_technique_state(g_su.techniqueProps, true);
                    }
                }
            }
        }
    }

    if (g_sStatusView == nullptr && (presentTick % 30u) == 27u)
        TryOpenStageStatusMemory();

    if (g_sStatusView != nullptr)
    {
        HSStageStatusV1 sst;
        sst.magic           = HST_STATUS_MAGIC;
        sst.version         = HST_STATUS_VERSION;
        sst.bridgeHeartbeat = ++g_sStatusHeartbeat;
        sst.shaderState     = stageShaderState;
        sst.effectsEnabled  = effectsOn ? 1u : 0u;
        sst.bridgeVersion   = HS_BRIDGE_VERSION;
        sst.hasUniforms     = (g_su.active.handle != 0) ? 1u : 0u;
        sst.pad             = 0u;
        std::memcpy(g_sStatusView, &sst, sizeof(HSStageStatusV1));
    }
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

    g_active.store(true, std::memory_order_release);
    reshade::register_event<reshade::addon_event::reshade_reloaded_effects>(OnReloadedEffects);
    reshade::register_event<reshade::addon_event::reshade_begin_effects>(OnBeginEffects);
    reshade::register_event<reshade::addon_event::reshade_present>(OnPresent);
    return 0; // OK
}

static void ShutdownBridgeInternal()
{
    if (!g_initialized.exchange(false, std::memory_order_acq_rel))
        return;

    // 1. Block new callback entries and detach ReShade events first
    g_active.store(false, std::memory_order_release);
    reshade::unregister_event<reshade::addon_event::reshade_present>(OnPresent);
    reshade::unregister_event<reshade::addon_event::reshade_begin_effects>(OnBeginEffects);
    reshade::unregister_event<reshade::addon_event::reshade_reloaded_effects>(OnReloadedEffects);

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

    reshade::unregister_addon(g_hModule);
    ResetUniformCachesForRuntime(nullptr);
    g_hasLastStudioSnap = false;
    g_hasLastColorSnap = false;
    g_hasLastOpticsSnap = false;
    g_hasLastSsgiSnap = false;
    g_hasLastGodRaysSnap = false;
    g_hasLastVertPrevSnap = false;
    g_hasLastStageSnap = false;
    g_hasInitEnableReq = false;
    g_cHasInitEnableReq = false;
    g_oHasInitEnableReq = false;
    g_gHasInitEnableReq = false;
    g_rHasInitEnableReq = false;
    g_vHasInitEnableReq = false;
    g_sHasInitEnableReq = false;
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
    CloseStageSharedMemory();
    CloseStageTextSharedMemory();
    CloseStageStatusMemory();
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
        g_active.store(false, std::memory_order_release);
        break;
    }
    return TRUE;
}
