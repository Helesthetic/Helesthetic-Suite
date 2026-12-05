#pragma once

// ============================================================================
//  CHANNEL 1 â€” HELESTHETIC STUDIO LIGHT (IPC v6 PID-SCOPED + STATUS v2)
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
//  CHANNEL 2 â€” HELESTHETIC COLOR STUDIO (IPC v2 PID-SCOPED + STATUS v2)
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
//  CHANNEL 3 â€” HELESTHETIC OPTICS DOF (IPC v2 PID-SCOPED + STATUS v2)
// ============================================================================
static constexpr uint32_t HO_IPC_MAGIC       = 0x484F4432u; // 'HOD2'
static constexpr uint32_t HO_IPC_VERSION     = 2u;
static constexpr const wchar_t *HO_IPC_PREFIX  = L"Local\\HelestheticOpticsIPC_v2";

static constexpr uint32_t HO_STATUS_MAGIC    = 0x484F5332u; // 'HOS2'
static constexpr uint32_t HO_STATUS_VERSION  = 2u;
static constexpr const wchar_t *HO_STATUS_PREFIX = L"Local\\HelestheticOpticsStatus_v2";

// ============================================================================
//  CHANNEL 4 â€” HELESTHETIC SSGI STUDIO (IPC v2 PID-SCOPED + STATUS v2)
// ============================================================================
static constexpr uint32_t HG_IPC_MAGIC       = 0x48534732u; // 'HSG2'
static constexpr uint32_t HG_IPC_VERSION     = 2u;
static constexpr const wchar_t *HG_IPC_PREFIX  = L"Local\\HelestheticSsgiIPC_v2";

static constexpr uint32_t HG_STATUS_MAGIC    = 0x48475332u; // 'HGS2'
static constexpr uint32_t HG_STATUS_VERSION  = 2u;
static constexpr const wchar_t *HG_STATUS_PREFIX = L"Local\\HelestheticSsgiStatus_v2";

// ============================================================================
//  CHANNEL 5 â€” HELESTHETIC GODRAYS (IPC v1 PID-SCOPED + STATUS v1)
// ============================================================================
static constexpr uint32_t HGR_IPC_MAGIC       = 0x48475231u; // 'HGR1'
static constexpr uint32_t HGR_IPC_VERSION     = 1u;
static constexpr const wchar_t *HGR_IPC_PREFIX    = L"Local\\HelestheticGodRaysIPC_v1";

static constexpr uint32_t HGR_STATUS_MAGIC    = 0x48525331u; // 'HRS1'
static constexpr uint32_t HGR_STATUS_VERSION  = 1u;
static constexpr const wchar_t *HGR_STATUS_PREFIX = L"Local\\HelestheticGodRaysStatus_v1";

// ============================================================================
//  CHANNEL 6 â€” HELESTHETIC VERTICAL PREVIEWER (IPC v1 PID-SCOPED + STATUS v1)
// ============================================================================
static constexpr uint32_t HVP_IPC_MAGIC       = 0x48565031u; // 'HVP1'
static constexpr uint32_t HVP_IPC_VERSION     = 1u;
static constexpr const wchar_t *HVP_IPC_PREFIX    = L"Local\\HelestheticVertPrevIPC_v1";

static constexpr uint32_t HVP_STATUS_MAGIC    = 0x48565331u; // 'HVS1'
static constexpr uint32_t HVP_STATUS_VERSION  = 1u;
static constexpr const wchar_t *HVP_STATUS_PREFIX = L"Local\\HelestheticVertPrevStatus_v1";

// ============================================================================
//  CHANNEL 7 â€” HELESTHETIC STAGE & 3D PROP/SDF ENGINE (IPC v2 PID-SCOPED, 16 PROPS)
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

    // Stage 1 â€” Data-Driven Universal Camera ISP Engine (240 bytes)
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

    // Stage 2 â€” Primary Grading & Clarity (48 bytes)
    float    prim0[4];          // temp, tint, exposure, contrast
    float    prim1[4];          // contrastPivot, highlights, shadows, whites
    float    prim2[4];          // blacks, clarity, clarityRadius, clarityEdgeProtect

    // Stage 3 & 4 â€” 3-Way Wheels, Vibrance/Sat, User HSL, Filmic & Soft Light (176 bytes)
    float    wheelLift[4];      // r, g, b, wheelsStrength
    float    wheelGamma[4];     // r, g, b, vibrance
    float    wheelGain[4];      // r, g, b, saturation

    int32_t  enableUserHSL;     // 0/1
    int32_t  tonemapMode;       // 0=None, 1=AgX, 2=ACES, 3=Neutral, 4=SoftPrint
    float    tonemapBlend;      // 0..1
    float    softLightOpacity;  // 0..1

    float    softLightCfg[4];   // shadowProtect, highlightProtect, chromaControl, 0
    float    userHSL[HC_CALIB_BANDS][4]; // 6 bands: (hue, sat, lum, 0)

    // Stage 5 â€” Baked Freehand Spline Curve LUT (1,040 bytes)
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

