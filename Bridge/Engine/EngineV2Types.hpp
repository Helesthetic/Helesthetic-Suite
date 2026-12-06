#pragma once

#include <cstdint>

// ============================================================================
//  CHANNEL 8 — HELESTHETIC ENGINE v2.0 TELEMETRY & FRAME PASS LOGGER
//  PID-scoped MMF + Lock-Free Seqlock (100% backward compatible with v1.x)
// ============================================================================
static constexpr uint32_t HSE2_CFG_MAGIC        = 0x48453243u; // 'HE2C'
static constexpr uint32_t HSE2_CFG_VERSION      = 2u;
static constexpr const wchar_t *HSE2_CFG_PREFIX = L"Local\\HelestheticEngineV2IPC_v2";

static constexpr uint32_t HSE2_ST_MAGIC         = 0x48453253u; // 'HE2S'
static constexpr uint32_t HSE2_ST_VERSION       = 1u;
static constexpr const wchar_t *HSE2_ST_PREFIX  = L"Local\\HelestheticEngineV2Status_v1";

static constexpr uint32_t HSE2_MAX_PASS_RECORDS = 256u;

// Feature flags on HSEngineV2ConfigV1::featureFlags
static constexpr uint32_t HSE2_FEAT_PRE_UI            = (1u << 0);
static constexpr uint32_t HSE2_FEAT_GBUFFER           = (1u << 1);
static constexpr uint32_t HSE2_FEAT_PRE_TONEMAP       = (1u << 2);
static constexpr uint32_t HSE2_FEAT_MOTION_VECTORS    = (1u << 3);
static constexpr uint32_t HSE2_FEAT_GBUFFER_SECONDARY = (1u << 4); // 0 = Primary MRT (#29), 1 = Secondary MRT (#68)
static constexpr uint32_t HSE2_FEAT_HDR_POST_VFX      = (1u << 5); // 0 = Scene HDR w/ Depth, 1 = Last Scene-Res Float RT
static constexpr uint32_t HSE2_FEAT_HDR_INSPECT_HEAT  = (1u << 6); // Live HDR >1.0 Heatmap Inspector in ColorStudio
static constexpr uint32_t HSE2_FEAT_HDR_INSPECT_RAW   = (1u << 7); // Live Raw Linear HDR Preview in ColorStudio

// Feature availability states reported per v2.0 subsystem (PatchWatch contract)
enum HSE2FeatureState : uint32_t
{
    HSE2_STATE_STANDBY_V1             = 0u, // Disabled / running standard v1.x path
    HSE2_STATE_WAITING                = 1u, // Waiting for active 3D scene / title screen
    HSE2_STATE_ACTIVE                 = 2u, // Engine v2.0 hook verified and active
    HSE2_STATE_FALLBACK_V1            = 3u, // Pass signature mismatch -> auto-fallback to v1.x
    HSE2_STATE_ACTIVE_KEEPUI_CONFLICT = 4u  // Active, but FFKeepUI/FFRestoreUI is also enabled
};

// Bit flags on HSRenderPassRecordV1::flags
static constexpr uint32_t HSE2_PASS_FLAG_HAS_DSV          = (1u << 0);
static constexpr uint32_t HSE2_PASS_FLAG_IS_SWAPCHAIN_RT  = (1u << 1);
static constexpr uint32_t HSE2_PASS_FLAG_HAS_MRT3_PLUS    = (1u << 2);
static constexpr uint32_t HSE2_PASS_FLAG_HAS_FLOAT_RT     = (1u << 3);
static constexpr uint32_t HSE2_PASS_FLAG_RES_MATCHES_SWP  = (1u << 4);

#pragma pack(push, 4)

struct HSEngineV2ConfigV1
{
    uint32_t magic;              // HSE2_CFG_MAGIC ('HE2C')
    uint32_t version;            // HSE2_CFG_VERSION (2)
    uint32_t sequence;           // Seqlock counter (odd = writing, even = stable)
    uint32_t featureFlags;       // HSE2_FEAT_*
    uint32_t activeModulesMask;  // Bitmask of active channels (0 = all idle -> 0% overhead)
    uint32_t capturePassSeq;     // Increment to request a 1-frame FFXIV render pass capture
    float    camRight[4];        // xyz = World Camera Right,   w = hasValidCamera (1.0 or 0.0)
    float    camUp[4];           // xyz = World Camera Up,      w = 0.0
    float    camFwd[4];          // xyz = World Camera Forward, w = 0.0
    uint32_t reserved[6];
};

struct HSRenderPassRecordV1
{
    uint32_t eventIndex;         // Chronological pass index inside captured frame
    uint32_t rtvCount;           // Number of bound RTVs (0..8)
    uint32_t flags;              // HSE2_PASS_FLAG_*
    uint32_t drawCount;          // Number of draw/draw_indexed calls in this pass
    uint32_t dsvFormat;          // reshade::api::format (mirrors DXGI_FORMAT)
    uint32_t dsvDims;            // Packed: lo16 = width, hi16 = height
    uint64_t psPipelineHash;     // Last bound pixel shader pipeline handle/hash
    uint32_t rtvFormats[4];      // Format of RT0..RT3
    uint32_t rtvDims[4];         // Packed dims (lo16 = w, hi16 = h) of RT0..RT3
    uint32_t rtResourceId[4];    // Folded 32-bit ID of underlying resource handle for RT0..RT3
};

struct HSEngineV2StatusV1
{
    // Header (64 bytes)
    uint32_t magic;                  // HSE2_ST_MAGIC ('HE2S')
    uint32_t version;                // HSE2_ST_VERSION (1)
    uint32_t sequence;               // Seqlock counter written by Bridge
    uint32_t bridgeHeartbeat;        // Incremented every Present
    uint32_t bridgeVersion;          // HS_BRIDGE_VERSION
    uint32_t preUiState;             // HSE2FeatureState
    uint32_t gBufferState;           // HSE2FeatureState
    uint32_t preTonemapState;        // HSE2FeatureState
    uint32_t motionVecState;         // HSE2FeatureState
    uint32_t swapchainWidth;         // Active backbuffer width
    uint32_t swapchainHeight;        // Active backbuffer height
    uint32_t swapchainFormat;        // Active backbuffer format
    uint32_t completedCaptureSeq;    // Matches HSEngineV2ConfigV1::capturePassSeq when ready
    uint32_t capturedRecordCount;    // Valid entries in records[] (0..256)
    uint32_t totalBindCallsInFrame;  // Raw bind_render_targets_and_depth_stencil count
    uint32_t totalDrawCallsInFrame;  // Raw draw + draw_indexed count

    // Payload (256 * 80 = 20,480 bytes)
    HSRenderPassRecordV1 records[HSE2_MAX_PASS_RECORDS];
};

#pragma pack(pop)

static_assert(sizeof(HSEngineV2ConfigV1)   == 96,    "HSEngineV2ConfigV1 size mismatch");
static_assert(sizeof(HSRenderPassRecordV1) == 80,    "HSRenderPassRecordV1 size mismatch");
static_assert(sizeof(HSEngineV2StatusV1)   == 20544, "HSEngineV2StatusV1 size mismatch");
