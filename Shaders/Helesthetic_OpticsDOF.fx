// ============================================================================
//  Helesthetic_OpticsDOF.fx  (v1.2.4)
//  @version 1.2.4
//  Pure Plugin-Driven Physically-Based Camera Optics & Depth of Field Renderer
//  for FFXIV — 100% Controlled by HelestheticColor Dalamud Plugin (/hcolor)
//  via HelestheticStudioBridge.addon64 v1.4.0+ (Channel 3: HelestheticOpticsIPC_v1)
//
//  Features (Zero UI Sliders, Zero External Textures):
//    - Half-Resolution 2-Layer Near/Far Bokeh Gather + Full-Res Sharp Composite
//    - 2-Pass Separable Foreground-Only CoC Dilation (bleed-free foreground blur)
//    - Karis-Weighted Linear Prefilter + 4-Tap Bilinear Tent Post-Filter
//    - Real Camera Sensor Width (53.7mm Medium Format / 36mm FF / 23.5mm APS-C)
//      + Live GPose FOV-to-FocalLength Sync + 3D Target Face/Eye-AF Tracking
//    - Aperture Blades & Curvature, Anamorphic Oval Bokeh, Cat-Eye Vignetting,
//      Spherical Aberration Edge Ring, Energy-Preserving LoCA, Focus Peaking
//    - Zero-cost passthrough outside GPose or when disabled in /hcolor!
//
//  Recommended ReShade Pipeline Placement:
//    FFKeepUI -> SSGI/GTAO -> StudioLight -> Fog/GodRays -> [Helesthetic_OpticsDOF]
//    -> Soft_Glow -> Helesthetic_HDRBloom -> [Helesthetic_ColorStudio]
//    -> Helesthetic_AA -> Helesthetic_FinishingSuite -> FFRestoreUI
// ============================================================================

#include "ReShade.fxh"

uniform float frametime < source = "frametime"; >;

// ============================================================================
//  HIDDEN BRIDGE UNIFORMS (100% Driven by HelestheticStudioBridge v1.4.0+)
// ============================================================================
uniform int    HDB_Active   < hidden = true; > = 0;                                // 0 = Passthrough, 1 = Active DoF
uniform float4 HDB_Lens0    < hidden = true; > = float4(85.0, 2.0, 36.0, 120.0);   // focalLength, fNumber, sensorWidth, farMeters
uniform float4 HDB_Lens1    < hidden = true; > = float4(0.50, 36.0, 3.0, 6.0);     // blurScale, maxBlur, focusDistance, focusSpeed
uniform float4 HDB_Focus0   < hidden = true; > = float4(0.50, 0.45, 0.008, 0.0);   // focusPointX, focusPointY, autoFocusRadius, 0
uniform int4   HDB_FocusInt < hidden = true; > = int4(1, 0, 0, 56);                // autoFocus, autoFocusMode, debugMode, samples
uniform float4 HDB_Bokeh0   < hidden = true; > = float4(0.0, 0.35, 1.0, 8.0);      // bladeRotDeg, bladeCurve, anamorphicRatio, highlightBoost
uniform float4 HDB_Bokeh1   < hidden = true; > = float4(0.55, 0.15, 0.25, 0.08);   // highlightThresh, edgeBright, catEye, chromAb
uniform int4   HDB_BokehInt < hidden = true; > = int4(9, 1, 1, 0);                 // blades, useJitter, enablePostFilter, stackMeta
uniform float4 HDB_Portrait0 < hidden = true; > = float4(0.0, 0.65, 0.0, 1.0);     // subjectZoneM (0=Off), bgFalloffM, blurForeground, applyToStack
uniform int    HDB_HasHdrScene < hidden = true; > = 0;                             // Engine v2.0 Phase 4: 1 when HS_HDR_SCENE is bound

namespace HelestheticOpticsDOF
{
    texture FocusTex { Width = 1; Height = 1; Format = R16F; };
    sampler sFocus
    {
        Texture = FocusTex;
        MagFilter = POINT; MinFilter = POINT; MipFilter = POINT;
    };

    texture FocusPrevTex { Width = 1; Height = 1; Format = R16F; };
    sampler sFocusPrev
    {
        Texture = FocusPrevTex;
        MagFilter = POINT; MinFilter = POINT; MipFilter = POINT;
    };

    texture FullCoCTex { Width = BUFFER_WIDTH; Height = BUFFER_HEIGHT; Format = R16F; };
    sampler sFullCoC
    {
        Texture = FullCoCTex;
        AddressU = CLAMP; AddressV = CLAMP;
        MagFilter = POINT; MinFilter = POINT; MipFilter = POINT;
    };

    texture HalfColorTex
    {
        Width  = BUFFER_WIDTH / 2;
        Height = BUFFER_HEIGHT / 2;
        Format = RGBA16F;
    };
    sampler sHalfColor
    {
        Texture = HalfColorTex;
        AddressU = CLAMP; AddressV = CLAMP;
        MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT;
    };
    sampler sHalfColorPt
    {
        Texture = HalfColorTex;
        AddressU = CLAMP; AddressV = CLAMP;
        MagFilter = POINT; MinFilter = POINT; MipFilter = POINT;
    };

    texture FgDilateTempTex
    {
        Width  = BUFFER_WIDTH / 4;
        Height = BUFFER_HEIGHT / 4;
        Format = R16F;
    };
    sampler sFgDilateTemp
    {
        Texture = FgDilateTempTex;
        AddressU = CLAMP; AddressV = CLAMP;
        MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT;
    };

    texture FgDilateTex
    {
        Width  = BUFFER_WIDTH / 4;
        Height = BUFFER_HEIGHT / 4;
        Format = R16F;
    };
    sampler sFgDilate
    {
        Texture = FgDilateTex;
        AddressU = CLAMP; AddressV = CLAMP;
        MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT;
    };

    texture HalfBokehTex
    {
        Width  = BUFFER_WIDTH / 2;
        Height = BUFFER_HEIGHT / 2;
        Format = RGBA16F;
    };
    sampler sHalfBokeh
    {
        Texture = HalfBokehTex;
        AddressU = CLAMP; AddressV = CLAMP;
        MagFilter = POINT; MinFilter = POINT; MipFilter = POINT;
    };

    texture HalfSmoothTex
    {
        Width  = BUFFER_WIDTH / 2;
        Height = BUFFER_HEIGHT / 2;
        Format = RGBA16F;
    };
    sampler sHalfSmooth
    {
        Texture = HalfSmoothTex;
        AddressU = CLAMP; AddressV = CLAMP;
        MagFilter = POINT; MinFilter = POINT; MipFilter = POINT;
    };

    // Engine v2.0 Phase 1 + 4K/8K Optimization: Linear RGBA16F Running-Mean Optical Stack
    // Cuts 4K/8K VRAM in half (132 MB @ 4K vs 265 MB RGBA32F) with exact FP16 frame counts up to 2048!
    texture StackAccumTex { Width = BUFFER_WIDTH; Height = BUFFER_HEIGHT; Format = RGBA16F; };
    sampler sStackAccum   { Texture = StackAccumTex; AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };

    texture StackPrevTex  { Width = BUFFER_WIDTH; Height = BUFFER_HEIGHT; Format = RGBA16F; };
    sampler sStackPrev    { Texture = StackPrevTex; AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };

    texture StackEpochPrevTex { Width = 1; Height = 1; Format = R32F; };
    sampler sStackEpochPrev   { Texture = StackEpochPrevTex; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };

    // Engine v2.0 Phase 4: Optional Pre-Tonemap Linear HDR Scene texture (bound by Bridge v1.6.6+)
    texture TexHSHdrScene : HS_HDR_SCENE;
    sampler sHSHdrScene
    {
        Texture = TexHSHdrScene;
        AddressU = CLAMP; AddressV = CLAMP;
        MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT;
    };

    uint GetStackMode()  { return uint(HDB_BokehInt.w) & 3u; }
    uint GetStackEpoch() { return (uint(HDB_BokehInt.w) >> 4u) & 16777215u; }

    // 4K/8K Hotsampling Resolution Scale (1.0 at 1080p, 2.0 at 4K, 4.0 at 8K)
    float GetResScale()      { return clamp(float(BUFFER_HEIGHT) / 1080.0, 0.5, 4.0); }
    float GetScaledMaxBlur() { return clamp(HDB_Lens1.y, 4.0, 80.0) * GetResScale(); }

    static const float3 LUMA_W      = float3(0.2126, 0.7152, 0.0722);
    static const float  TWO_PI      = 6.28318531;
    static const float  GOLDEN_ANG  = 2.39996323;

    float3 SRGBToLinear(float3 c)
    {
        return pow(max(c, 0.0), 2.2);
    }

    float3 LinearToSRGB(float3 c)
    {
        return pow(max(c, 0.0), 1.0 / 2.2);
    }

    // Engine v2.0 Phase 4: Inject true Pre-Tonemap HDR headroom (>1.0) into linear BackBuffer
    // while keeping StudioLight, SSGI, Darkroom dimming & 3D Neon 100% preserved!
    float3 SampleHdrEnhancedLinear(float2 uv)
    {
        float3 sdrLin = SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv, 0, 0)).rgb);
        if (HDB_HasHdrScene == 0)
            return sdrLin;

        float3 hdrRaw = tex2Dlod(sHSHdrScene, float4(uv, 0, 0)).rgb;
        hdrRaw = (any(isnan(hdrRaw)) || any(isinf(hdrRaw))) ? float3(0.0, 0.0, 0.0) : clamp(hdrRaw, 0.0, 24.0);

        float3 hdrExcess = min(max(hdrRaw - 1.0, 0.0), 14.0);
        float  sdrPeak   = max(sdrLin.r, max(sdrLin.g, sdrLin.b));
        float  gate      = smoothstep(0.32, 0.78, sdrPeak);
        return sdrLin + hdrExcess * gate;
    }

    // Smooth highlight knee returning >1.0 HDR bokeh orbs gently into SDR without altering [0..0.92]
    float3 CompressHdrToSdrLinear(float3 lin)
    {
        if (HDB_HasHdrScene == 0)
            return lin;
        float peak = max(lin.r, max(lin.g, lin.b));
        if (peak <= 0.92)
            return lin;
        float excess  = peak - 0.92;
        float newPeak = 0.92 + 0.08 * (excess / (excess + 0.35));
        return lin * (newPeak / max(peak, 1e-5));
    }

    float GetFocusMeters()
    {
        return tex2Dlod(sFocus, float4(0.5, 0.5, 0.0, 0.0)).x;
    }

    float IGN(float2 pixelPos)
    {
        return frac(52.9829189 * frac(dot(pixelPos, float2(0.06711056, 0.00583715))));
    }

    // ========================================================================
    //  PASS 1 — AUTOFOCUS (Supports 3D Target-Tracked Screen Point & Manual)
    // ========================================================================
    float4 PS_Focus(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if (HDB_Active != 1)
            return float4(max(HDB_Lens1.z, 0.3), 0.0, 0.0, 1.0);

        float farMeters     = max(HDB_Lens0.w, 5.0);
        float focusDistance = max(HDB_Lens1.z, 0.3);
        float focusSpeed    = max(HDB_Lens1.w, 0.5);
        float2 focusPt      = saturate(HDB_Focus0.xy);
        float afRadius      = clamp(HDB_Focus0.z, 0.001, 0.12);
        bool  autoFocus     = (HDB_FocusInt.x != 0);
        int   afMode        = HDB_FocusInt.y;

        float target = focusDistance;

        if (autoFocus)
        {
            float2 aspectR = float2(afRadius, afRadius * BUFFER_ASPECT_RATIO);

            float s[9];
            s[0] = ReShade::GetLinearizedDepth(focusPt);
            s[1] = ReShade::GetLinearizedDepth(saturate(focusPt + float2( aspectR.x, 0.0)));
            s[2] = ReShade::GetLinearizedDepth(saturate(focusPt + float2(-aspectR.x, 0.0)));
            s[3] = ReShade::GetLinearizedDepth(saturate(focusPt + float2(0.0,  aspectR.y)));
            s[4] = ReShade::GetLinearizedDepth(saturate(focusPt + float2(0.0, -aspectR.y)));
            s[5] = ReShade::GetLinearizedDepth(saturate(focusPt + aspectR * 0.7071));
            s[6] = ReShade::GetLinearizedDepth(saturate(focusPt - aspectR * 0.7071));
            s[7] = ReShade::GetLinearizedDepth(saturate(focusPt + float2( aspectR.x, -aspectR.y) * 0.7071));
            s[8] = ReShade::GetLinearizedDepth(saturate(focusPt + float2(-aspectR.x,  aspectR.y) * 0.7071));

            float chosenDepth = s[0];

            if (afMode == 0)
            {
                // Nearest Subject (locks onto character face/body without slipping to sky)
                float minD = s[0];
                [unroll]
                for (int i = 1; i < 9; i++)
                {
                    if (s[i] > 0.0001)
                        minD = min(minD, s[i]);
                }
                chosenDepth = minD;
            }
            else if (afMode == 1)
            {
                // Center-Weighted Sky-Safe
                float centerD = s[0];
                float sumD = centerD * 4.0;
                float sumW = 4.0;
                [unroll]
                for (int i = 1; i < 9; i++)
                {
                    float w = exp(-abs(s[i] - centerD) * 25.0);
                    sumD += s[i] * w;
                    sumW += w;
                }
                chosenDepth = sumD / sumW;
            }
            else
            {
                // 9-Point Average
                float sumD = 0.0;
                [unroll]
                for (int i = 0; i < 9; i++)
                    sumD += s[i];
                chosenDepth = sumD / 9.0;
            }

            target = max(chosenDepth * farMeters, 0.3);
        }

        float prev = tex2Dlod(sFocusPrev, float4(0.5, 0.5, 0.0, 0.0)).x;
        if (prev < 0.05) prev = target;

        float t = autoFocus ? (1.0 - exp(-frametime * 0.001 * focusSpeed)) : 1.0;
        return float4(lerp(prev, target, t), 0.0, 0.0, 1.0);
    }

    // ========================================================================
    //  PASS 2 — FOCUS HISTORY COPY
    // ========================================================================
    float4 PS_FocusCopy(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if (HDB_Active != 1)
            discard;
        return float4(GetFocusMeters(), 0.0, 0.0, 1.0);
    }

    // ========================================================================
    //  PASS 3 — FULL-RES SIGNED CIRCLE OF CONFUSION (Thin-Lens Optics)
    // ========================================================================
    float4 PS_CoC(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if (HDB_Active != 1 || GetStackMode() != 0u)
            discard;

        float focalLength = clamp(HDB_Lens0.x, 12.0, 300.0);
        float fNumber     = clamp(HDB_Lens0.y, 0.7, 22.0);
        float sensorWidth = clamp(HDB_Lens0.z, 8.0, 70.0);
        float farMeters   = max(HDB_Lens0.w, 5.0);
        float blurScale   = clamp(HDB_Lens1.x, 0.05, 2.0);
        float maxBlur     = GetScaledMaxBlur();

        float depth = ReShade::GetLinearizedDepth(uv);

        // Portrait Auto-Blur Mode (Smartphone-style Subject Safe Zone + Max Background Blur)
        float subjectZoneM = HDB_Portrait0.x;
        if (subjectZoneM > 0.01)
        {
            float focusM   = max(GetFocusMeters(), 0.15);
            float depthM   = max(depth * farMeters, 0.05);
            float falloff  = max(HDB_Portrait0.y, 0.08);
            bool  blurFg   = (HDB_Portrait0.z > 0.5);

            float nearEdge = max(focusM - subjectZoneM * 0.75, 0.05);
            float farEdge  = focusM + subjectZoneM;

            if (depthM >= nearEdge && depthM <= farEdge)
                return float4(0.0, 0.0, 0.0, 1.0);

            if (depthM > farEdge)
            {
                float t    = saturate((depthM - farEdge) / falloff);
                float ramp = t * t * (3.0 - 2.0 * t);
                return float4(ramp * maxBlur, 0.0, 0.0, 1.0);
            }

            if (!blurFg)
                return float4(0.0, 0.0, 0.0, 1.0);

            float tFg    = saturate((nearEdge - depthM) / max(falloff * 0.75, 0.08));
            float rampFg = tFg * tFg * (3.0 - 2.0 * tFg);
            return float4(-rampFg * maxBlur, 0.0, 0.0, 1.0);
        }

        float f  = focalLength;
        float S1 = max(GetFocusMeters() * 1000.0, f + 1.0);
        float S2 = max(depth * farMeters * 1000.0, 50.0);

        float cMM = (f * f) / (fNumber * (S1 - f)) * abs(S2 - S1) / S2;
        float cPx = min((cMM / sensorWidth) * BUFFER_WIDTH * blurScale, maxBlur);
        float sgn = (S2 < S1) ? -1.0 : 1.0;

        return float4(cPx * sgn, 0.0, 0.0, 1.0);
    }

    // ========================================================================
    //  PASS 4 — HALF-RES KARIS-WEIGHTED LINEAR PREFILTER
    // ========================================================================
    float4 PS_Prefilter(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if (HDB_Active != 1 || GetStackMode() != 0u)
            discard;

        float2 ht = ReShade::PixelSize * 0.5;
        float2 uv0 = uv + float2(-ht.x, -ht.y);
        float2 uv1 = uv + float2( ht.x, -ht.y);
        float2 uv2 = uv + float2(-ht.x,  ht.y);
        float2 uv3 = uv + float2( ht.x,  ht.y);

        float3 c0 = SampleHdrEnhancedLinear(uv0);
        float3 c1 = SampleHdrEnhancedLinear(uv1);
        float3 c2 = SampleHdrEnhancedLinear(uv2);
        float3 c3 = SampleHdrEnhancedLinear(uv3);

        float coc0 = tex2Dlod(sFullCoC, float4(uv0, 0, 0)).x;
        float coc1 = tex2Dlod(sFullCoC, float4(uv1, 0, 0)).x;
        float coc2 = tex2Dlod(sFullCoC, float4(uv2, 0, 0)).x;
        float coc3 = tex2Dlod(sFullCoC, float4(uv3, 0, 0)).x;

        float minCoC = min(min(coc0, coc1), min(coc2, coc3));
        float maxCoC = max(max(coc0, coc1), max(coc2, coc3));
        float repCoC = (abs(minCoC) > abs(maxCoC)) ? minCoC : maxCoC;

        // Karis luma + CoC-similarity weighting prevents HDR neon background from bleeding into in-focus texels
        float w0 = exp(-abs(coc0 - repCoC) * 0.75) / (1.0 + max(c0.r, max(c0.g, c0.b)));
        float w1 = exp(-abs(coc1 - repCoC) * 0.75) / (1.0 + max(c1.r, max(c1.g, c1.b)));
        float w2 = exp(-abs(coc2 - repCoC) * 0.75) / (1.0 + max(c2.r, max(c2.g, c2.b)));
        float w3 = exp(-abs(coc3 - repCoC) * 0.75) / (1.0 + max(c3.r, max(c3.g, c3.b)));

        float3 avgColor = (c0 * w0 + c1 * w1 + c2 * w2 + c3 * w3) / max(w0 + w1 + w2 + w3, 1e-5);

        return float4(avgColor, repCoC);
    }

    // ========================================================================
    //  PASS 5a & 5b — SEPARABLE FOREGROUND-ONLY COC DILATION
    // ========================================================================
    float4 PS_DilateFgH(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if (HDB_Active != 1 || GetStackMode() != 0u)
            discard;

        float rs      = GetResScale();
        float maxBlur = GetScaledMaxBlur();
        float stepU   = ReShade::PixelSize.x * max(4.0 * rs, maxBlur / 10.0);

        float maxFg = 0.0;
        [unroll]
        for (int i = -10; i <= 10; i++)
        {
            float sCoC = tex2Dlod(sHalfColor, float4(uv.x + (float)i * stepU, uv.y, 0, 0)).a;
            maxFg = max(maxFg, max(-sCoC, 0.0));
        }

        return float4(maxFg, 0.0, 0.0, 1.0);
    }

    float4 PS_DilateFgV(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if (HDB_Active != 1 || GetStackMode() != 0u)
            discard;

        float rs      = GetResScale();
        float maxBlur = GetScaledMaxBlur();
        float stepV   = ReShade::PixelSize.y * max(4.0 * rs, maxBlur / 10.0);

        float maxFg = 0.0;
        [unroll]
        for (int i = -10; i <= 10; i++)
        {
            float sFg = tex2Dlod(sFgDilateTemp, float4(uv.x, uv.y + (float)i * stepV, 0, 0)).x;
            maxFg = max(maxFg, sFg);
        }

        return float4(maxFg, 0.0, 0.0, 1.0);
    }

    // ========================================================================
    //  PASS 6 — HALF-RES 2-LAYER NEAR/FAR BOKEH GATHER
    // ========================================================================
    float4 PS_BokehGather(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if (HDB_Active != 1 || GetStackMode() != 0u)
            discard;

        float4 center    = tex2Dlod(sHalfColor, float4(uv, 0, 0));
        float  centerCoC = center.a;
        float  cR        = abs(centerCoC);
        float  fgDilated = tex2Dlod(sFgDilate, float4(uv, 0, 0)).x;

        float searchRadius = max(cR, fgDilated);
        if (searchRadius < 0.5)
            return float4(center.rgb, 0.0);

        float maxBlur        = GetScaledMaxBlur();
        int   samples        = clamp(HDB_FocusInt.w, 16, 192);
        float bladeRotRad    = HDB_Bokeh0.x * 0.0174532925;
        float bladeCurvature = saturate(HDB_Bokeh0.y);
        float anamorphic     = clamp(HDB_Bokeh0.z, 1.0, 2.5);
        float hlBoost        = max(HDB_Bokeh0.w, 0.0);
        float hlThresh       = saturate(HDB_Bokeh1.x);
        float edgeBright     = saturate(HDB_Bokeh1.y);
        float catEye         = saturate(HDB_Bokeh1.z);
        float chromAb        = saturate(HDB_Bokeh1.w);
        int   blades         = clamp(HDB_BokehInt.x, 0, 12);
        bool  useJitter      = (HDB_BokehInt.y != 0);

        float centerLuma = dot(center.rgb, LUMA_W);
        float wc = 1.0 + (hlBoost * smoothstep(hlThresh, 1.0, centerLuma)) / (1.0 + centerLuma * 0.25);

        float3 farAcc  = (centerCoC >= 0.0) ? (center.rgb * wc) : float3(0.0, 0.0, 0.0);
        float  farW    = (centerCoC >= 0.0) ? wc : 0.0;
        float3 nearAcc = (centerCoC <  0.0) ? (center.rgb * wc) : float3(0.0, 0.0, 0.0);
        float  nearW   = (centerCoC <  0.0) ? wc : 0.0;
        float  nearCov = (centerCoC <  0.0) ? 1.0 : 0.0;

        float2 fromCenterPx = (uv - 0.5) * float2(BUFFER_WIDTH, BUFFER_HEIGHT);
        float2 dirR = fromCenterPx / max(length(fromCenterPx), 1e-4);
        float  cat  = saturate(length((uv - 0.5) * 2.0) * 0.7071);

        float noise      = useJitter ? (IGN(pos.xy) * TWO_PI) : 0.0;
        float seg        = (blades >= 3) ? (TWO_PI / (float)blades) : 0.0;
        float cosHalfSeg = (blades >= 3) ? cos(seg * 0.5) : 1.0;

        float centerBgCoC = max(centerCoC, 0.0);

        [loop]
        for (int i = 0; i < samples; i++)
        {
            float r = sqrt((i + 0.5) / (float)samples);
            float theta = (float)i * GOLDEN_ANG + noise;

            float shape = 1.0;
            if (blades >= 3)
            {
                float polyAngle = theta - bladeRotRad;
                float a = polyAngle - seg * floor(polyAngle / seg) - seg * 0.5;
                float polyR = cosHalfSeg / max(cos(a), 0.1);
                shape = lerp(polyR, 1.0, bladeCurvature);
            }

            float2 o = float2(cos(theta), sin(theta)) * r * shape;
            o.x /= anamorphic;

            float radComp = dot(o, dirR);
            o = (o - dirR * radComp) + dirR * radComp * (1.0 - catEye * cat);

            float2 suv = uv + (o * searchRadius) * ReShade::PixelSize;

            float4 s    = tex2Dlod(sHalfColor, float4(suv, 0, 0));
            float3 sl   = s.rgb;
            float  sCoC = s.a;
            float  sAbs = abs(sCoC);

            float distShape  = r * searchRadius;
            float edge       = lerp(1.0, 0.25 + smoothstep(0.35, 1.0, r) * 1.75, edgeBright);
            float sampleLuma = dot(sl, LUMA_W);
            float hl         = 1.0 + (hlBoost * smoothstep(hlThresh, 1.0, sampleLuma)) / (1.0 + sampleLuma * 0.25);

            if (chromAb > 0.001)
            {
                float caStrength = chromAb * smoothstep(0.4, 1.0, r) * saturate(sAbs / maxBlur);
                float3 caTint = (sCoC < 0.0)
                    ? float3(1.0 + caStrength, 1.0 - caStrength * 0.5, 1.0 + caStrength)
                    : float3(1.0 - caStrength * 0.5, 1.0 + caStrength, 1.0 - caStrength * 0.25);
                caTint /= max(dot(caTint, LUMA_W), 1e-4);
                sl *= caTint;
            }

            float optWeight = edge * hl;

            if (sCoC >= 0.0)
            {
                // Strict background-to-foreground depth rejection prevents bright blurred neon from bleeding onto sharp edges
                bool  isFarBleed      = (sCoC > centerBgCoC + 1.0);
                float depthBleedGuard = isFarBleed ? smoothstep(0.5, 2.0, centerBgCoC) : 1.0;
                float hlBg            = (centerBgCoC < 1.5 && isFarBleed) ? 1.0 : hl;
                float wBg             = saturate(min(centerBgCoC, sCoC) - distShape + 0.35) * depthBleedGuard;
                float w               = wBg * edge * hlBg;
                farAcc += sl * w;
                farW += w;
            }
            else
            {
                float wFg = saturate(sAbs - distShape + 1.0);
                float w = wFg * optWeight;
                nearAcc += sl * w;
                nearW += w;
                nearCov += wFg;
            }
        }

        float3 farColor  = (farW > 1e-5)  ? (farAcc / farW)   : center.rgb;
        float3 nearColor = (nearW > 1e-5) ? (nearAcc / nearW) : farColor;

        float nearAlpha = saturate((nearCov / (float)(samples + 1)) * 2.0) * saturate(fgDilated / 1.5);
        float bgFactor  = smoothstep(0.5, 2.0, centerCoC);
        float3 outColor = (nearW > 1e-5)
            ? lerp(nearColor, lerp(farColor, nearColor, nearAlpha), bgFactor)
            : farColor;

        return float4(outColor, nearAlpha);
    }

    // ========================================================================
    //  PASS 7 — HALF-RES COC-AWARE BILATERAL TENT POST-FILTER
    // ========================================================================
    float4 PS_PostFilter(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if (HDB_Active != 1 || GetStackMode() != 0u)
            discard;

        float4 center = tex2Dlod(sHalfBokeh, float4(uv, 0, 0));
        if (HDB_BokehInt.z == 0)
            return center;

        float rs        = GetResScale();
        float cCoC      = tex2Dlod(sHalfColorPt, float4(uv, 0, 0)).a;
        float cR        = abs(cCoC);
        float fgDilated = tex2Dlod(sFgDilate, float4(uv, 0, 0)).x;
        float smoothAmt = smoothstep(0.75 * rs, 2.5 * rs, max(cR, fgDilated));
        if (smoothAmt <= 0.001)
            return center;

        // 5-tap CoC-aware bilateral filter on integer half-res texels (POINT sampled)
        float2 d  = ReShade::PixelSize * 2.0;
        float2 u0 = uv + float2(-d.x,  0.0);
        float2 u1 = uv + float2( d.x,  0.0);
        float2 u2 = uv + float2( 0.0, -d.y);
        float2 u3 = uv + float2( 0.0,  d.y);

        float4 s0 = tex2Dlod(sHalfBokeh, float4(u0, 0, 0));
        float4 s1 = tex2Dlod(sHalfBokeh, float4(u1, 0, 0));
        float4 s2 = tex2Dlod(sHalfBokeh, float4(u2, 0, 0));
        float4 s3 = tex2Dlod(sHalfBokeh, float4(u3, 0, 0));

        float w0 = exp(-abs(tex2Dlod(sHalfColorPt, float4(u0, 0, 0)).a - cCoC) * 0.65);
        float w1 = exp(-abs(tex2Dlod(sHalfColorPt, float4(u1, 0, 0)).a - cCoC) * 0.65);
        float w2 = exp(-abs(tex2Dlod(sHalfColorPt, float4(u2, 0, 0)).a - cCoC) * 0.65);
        float w3 = exp(-abs(tex2Dlod(sHalfColorPt, float4(u3, 0, 0)).a - cCoC) * 0.65);

        float4 filtered = (center + s0 * w0 + s1 * w1 + s2 * w2 + s3 * w3) / max(1.0 + w0 + w1 + w2 + w3, 1e-5);
        return lerp(center, filtered, smoothAmt);
    }

    // ========================================================================
    //  PASS 8 — FULL-RES JOINT-BILATERAL COMPOSITE & DIAGNOSTIC OVERLAYS
    // ========================================================================
    float4 SampleUpsampledBokeh(float2 uv, float fullCoC)
    {
        float2 halfRes = float2(BUFFER_WIDTH / 2, BUFFER_HEIGHT / 2);
        float2 invHalf = rcp(halfRes);
        float2 fCoord  = uv * halfRes - 0.5;
        float2 baseIdx = floor(fCoord);
        float2 fracUV  = saturate(fCoord - baseIdx);

        float2 uv00 = (baseIdx + float2(0.5, 0.5)) * invHalf;
        float2 uv10 = (baseIdx + float2(1.5, 0.5)) * invHalf;
        float2 uv01 = (baseIdx + float2(0.5, 1.5)) * invHalf;
        float2 uv11 = (baseIdx + float2(1.5, 1.5)) * invHalf;

        float4 b00 = tex2Dlod(sHalfSmooth, float4(uv00, 0, 0));
        float4 b10 = tex2Dlod(sHalfSmooth, float4(uv10, 0, 0));
        float4 b01 = tex2Dlod(sHalfSmooth, float4(uv01, 0, 0));
        float4 b11 = tex2Dlod(sHalfSmooth, float4(uv11, 0, 0));

        float d00 = abs(tex2Dlod(sHalfColorPt, float4(uv00, 0, 0)).a - fullCoC);
        float d10 = abs(tex2Dlod(sHalfColorPt, float4(uv10, 0, 0)).a - fullCoC);
        float d01 = abs(tex2Dlod(sHalfColorPt, float4(uv01, 0, 0)).a - fullCoC);
        float d11 = abs(tex2Dlod(sHalfColorPt, float4(uv11, 0, 0)).a - fullCoC);

        float f00 = (1.0 - fracUV.x) * (1.0 - fracUV.y);
        float f10 = fracUV.x         * (1.0 - fracUV.y);
        float f01 = (1.0 - fracUV.x) * fracUV.y;
        float f11 = fracUV.x         * fracUV.y;

        float w00 = f00 * exp(-d00 * 0.85);
        float w10 = f10 * exp(-d10 * 0.85);
        float w01 = f01 * exp(-d01 * 0.85);
        float w11 = f11 * exp(-d11 * 0.85);

        float wSum = w00 + w10 + w01 + w11;
        if (wSum < 1e-4)
        {
            float4 bestB = b00;
            float  bestD = d00;
            if (d10 < bestD) { bestD = d10; bestB = b10; }
            if (d01 < bestD) { bestD = d01; bestB = b01; }
            if (d11 < bestD) { bestB = b11; }
            return bestB;
        }
        return (b00 * w00 + b10 * w10 + b01 * w01 + b11 * w11) / wSum;
    }

    // Engine v2.0 Phase 1: Linear RGBA16F Multi-Frame Optical Stack Passes (Highlight-Boost Weighted, 0-copy Hold)
    float4 PS_StackAccum(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        uint sm = GetStackMode();
        // During Hold (sm == 2u), StackAccumTex already holds the finalized stack -> discard for 0 MB/frame bandwidth!
        if (HDB_Active != 1 || sm != 1u)
            discard;

        float3 frameLin  = SampleHdrEnhancedLinear(uv);
        float  hlBoost   = max(HDB_Bokeh0.w, 0.0);
        float  hlThresh  = saturate(HDB_Bokeh1.x);
        float  frameLuma = dot(frameLin, LUMA_W);
        float  w         = clamp(1.0 + (hlBoost * smoothstep(hlThresh, 1.0, frameLuma)) / (1.0 + frameLuma * 0.25), 1.0, 16.0);

        float  prevEpoch = tex2Dlod(sStackEpochPrev, float4(0.5, 0.5, 0, 0)).x;
        float  curEpoch  = float(GetStackEpoch());
        if (abs(prevEpoch - curEpoch) > 0.5)
            return float4(frameLin, w);

        float4 prev    = tex2Dlod(sStackPrev, float4(uv, 0, 0));
        float  wSumNew = prev.a + w;
        float3 newMean = lerp(prev.rgb, frameLin, w / max(wSumNew, 1e-4));
        return float4(newMean, wSumNew);
    }

    float4 PS_StackCopy(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        // Only mirror StackAccumTex -> StackPrevTex while actively accumulating (sm == 1u); 0 MB/frame during Hold!
        if (HDB_Active != 1 || GetStackMode() != 1u)
            discard;
        return tex2Dlod(sStackAccum, float4(uv, 0, 0));
    }

    float4 PS_StackEpochCopy(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        uint sm = GetStackMode();
        if (HDB_Active != 1 || sm == 0u)
            return float4(0.0, 0.0, 0.0, 1.0);
        return float4(float(GetStackEpoch()), 0.0, 0.0, 1.0);
    }

    float4 PS_Composite(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float3 sharpSRGB = tex2Dlod(ReShade::BackBuffer, float4(uv, 0, 0)).rgb;

        // Zero-cost passthrough outside GPose or when DoF is disabled in /hcolor
        if (HDB_Active != 1)
            return float4(sharpSRGB, 1.0);

        // Engine v2.0 Phase 1: True physical optical bokeh output during Accumulate / Hold
        uint sm = GetStackMode();
        if (sm == 1u || sm == 2u)
        {
            float4 acc = tex2Dlod(sStackAccum, float4(uv, 0, 0));
            if (acc.a >= 0.5)
            {
                float3 stackLin = CompressHdrToSdrLinear(acc.rgb);

                // Portrait Auto-Blur Subject Keep-Sharp during Hold (sm == 2u):
                // Keeps interior body/face/hands/outfit 100% pin-sharp from the center frame while
                // preserving 0%-halo physical HDR optical bokeh on outer 1-2px hair tips & background!
                if (sm == 2u && HDB_Portrait0.x > 0.01 && HDB_Portrait0.w > 0.5)
                {
                    float farMeters    = max(HDB_Lens0.w, 5.0);
                    float focusM       = max(GetFocusMeters(), 0.15);
                    float subjectZoneM = HDB_Portrait0.x;
                    float falloff      = max(HDB_Portrait0.y, 0.08);
                    float nearEdge     = max(focusM - subjectZoneM * 0.75, 0.05);
                    float farEdge      = focusM + subjectZoneM;

                    float dC = ReShade::GetLinearizedDepth(uv) * farMeters;
                    float2 px = ReShade::PixelSize * 1.5 * GetResScale();
                    float dMax = max(dC, max(
                        max(ReShade::GetLinearizedDepth(uv + float2( px.x,  0.0)) * farMeters,
                            ReShade::GetLinearizedDepth(uv + float2(-px.x,  0.0)) * farMeters),
                        max(ReShade::GetLinearizedDepth(uv + float2( 0.0,  px.y)) * farMeters,
                            ReShade::GetLinearizedDepth(uv + float2( 0.0, -px.y)) * farMeters)));

                    float inNear = (HDB_Portrait0.z > 0.5)
                        ? smoothstep(nearEdge - falloff * 0.35, nearEdge + 0.05, dC)
                        : 1.0;
                    float inFar  = 1.0 - smoothstep(farEdge - 0.08, farEdge + falloff * 0.40, dMax);
                    float keepSharp = saturate(inNear * inFar);

                    float3 sharpLin = SRGBToLinear(sharpSRGB);
                    stackLin = lerp(stackLin, sharpLin, keepSharp);
                }

                return float4(LinearToSRGB(stackLin), 1.0);
            }
            return float4(sharpSRGB, 1.0);
        }

        float rs      = GetResScale();
        float fullCoC = tex2Dlod(sFullCoC, float4(uv, 0, 0)).x;
        float cR      = abs(fullCoC);
        float maxBlur = GetScaledMaxBlur();
        int   dbgMode = HDB_FocusInt.z;

        // Debug 1: CoC Depth Map (Red = Near, Green = Sharp Focus Plane, Blue = Far)
        if (dbgMode == 1)
        {
            float k = saturate(cR / maxBlur);
            float3 dbg = (cR < 0.5 * rs) ? float3(0.1, 0.85, 0.25)
                       : (fullCoC < 0.0 ? float3(1.0, 0.2, 0.2) * (0.3 + k) : float3(0.2, 0.45, 1.0) * (0.3 + k));
            return float4(dbg, 1.0);
        }

        float4 bokeh    = SampleUpsampledBokeh(uv, fullCoC);
        float3 sharpLin = SRGBToLinear(sharpSRGB);

        float bgBlend = smoothstep(0.75 * rs, 2.25 * rs, fullCoC);
        float fgBlend = max(bokeh.a, smoothstep(0.5 * rs, 2.0 * rs, -fullCoC));
        float blend   = lerp(fgBlend, 1.0, bgBlend);

        float3 finalColor = LinearToSRGB(CompressHdrToSdrLinear(lerp(sharpLin, bokeh.rgb, blend)));

        // Debug 2: AF Point & Target-Lock Reticle Overlay
        if (dbgMode == 2)
        {
            float2 focusPt   = saturate(HDB_Focus0.xy);
            float  afRadius  = clamp(HDB_Focus0.z, 0.001, 0.12);
            bool   autoFocus = (HDB_FocusInt.x != 0);

            float2 dPx = abs(uv - focusPt) * float2(BUFFER_WIDTH, BUFFER_HEIGHT);
            bool crosshair = (dPx.x < 1.5 && dPx.y < 14.0) || (dPx.y < 1.5 && dPx.x < 14.0);

            float2 normDiff = (uv - focusPt) / float2(1.0, BUFFER_ASPECT_RATIO);
            bool ring = autoFocus && (abs(length(normDiff) - afRadius) < ReShade::PixelSize.x * 1.5);

            if (crosshair || ring)
                return float4(0.15, 1.0, 0.45, 1.0);
        }

        // Debug 3: Focus Peaking (highlights sharp in-focus edges in green)
        if (dbgMode == 3)
        {
            float inFocusMask = 1.0 - smoothstep(0.25, 1.25, cR);
            if (inFocusMask > 0.01)
            {
                float2 px = ReShade::PixelSize;
                float lL = dot(tex2Dlod(ReShade::BackBuffer, float4(uv - float2(px.x, 0.0), 0, 0)).rgb, LUMA_W);
                float lR = dot(tex2Dlod(ReShade::BackBuffer, float4(uv + float2(px.x, 0.0), 0, 0)).rgb, LUMA_W);
                float lU = dot(tex2Dlod(ReShade::BackBuffer, float4(uv - float2(0.0, px.y), 0, 0)).rgb, LUMA_W);
                float lD = dot(tex2Dlod(ReShade::BackBuffer, float4(uv + float2(0.0, px.y), 0, 0)).rgb, LUMA_W);
                float edge = length(float2(lR - lL, lD - lU));
                float peak = smoothstep(0.06, 0.18, edge) * inFocusMask;
                finalColor = lerp(finalColor, float3(0.1, 1.0, 0.35), peak * 0.85);
            }
        }

        return float4(finalColor, 1.0);
    }
}

// ============================================================================
//  TECHNIQUE
// ============================================================================
technique Helesthetic_OpticsDOF <
    ui_label = "Helesthetic Optics DOF v1.2.4 (Plugin-Driven + Portrait Auto-Blur + HDR Stack)";
    ui_tooltip = "100% Plugin-Driven Camera Optics Depth of Field, Portrait Auto-Blur (Subject Keep-Sharp) & GPose Stacked Optical Bokeh controlled via /hcolor (HelestheticStudioBridge v1.6.8+). Features 4K/8K scaling, RGBA16F optical stack, Native Pre-Tonemap HDR Bokeh (HS_HDR_SCENE), and zero-cost passthrough outside GPose.";
>
{
    pass Focus
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticOpticsDOF::PS_Focus;
        RenderTarget = HelestheticOpticsDOF::FocusTex;
    }
    pass FocusCopy
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticOpticsDOF::PS_FocusCopy;
        RenderTarget = HelestheticOpticsDOF::FocusPrevTex;
    }
    pass CoC
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticOpticsDOF::PS_CoC;
        RenderTarget = HelestheticOpticsDOF::FullCoCTex;
    }
    pass Prefilter
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticOpticsDOF::PS_Prefilter;
        RenderTarget = HelestheticOpticsDOF::HalfColorTex;
    }
    pass DilateFgH
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticOpticsDOF::PS_DilateFgH;
        RenderTarget = HelestheticOpticsDOF::FgDilateTempTex;
    }
    pass DilateFgV
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticOpticsDOF::PS_DilateFgV;
        RenderTarget = HelestheticOpticsDOF::FgDilateTex;
    }
    pass BokehGather
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticOpticsDOF::PS_BokehGather;
        RenderTarget = HelestheticOpticsDOF::HalfBokehTex;
    }
    pass PostFilter
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticOpticsDOF::PS_PostFilter;
        RenderTarget = HelestheticOpticsDOF::HalfSmoothTex;
    }
    pass StackAccum
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticOpticsDOF::PS_StackAccum;
        RenderTarget = HelestheticOpticsDOF::StackAccumTex;
    }
    pass StackCopy
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticOpticsDOF::PS_StackCopy;
        RenderTarget = HelestheticOpticsDOF::StackPrevTex;
    }
    pass StackEpochCopy
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticOpticsDOF::PS_StackEpochCopy;
        RenderTarget = HelestheticOpticsDOF::StackEpochPrevTex;
    }
    pass Composite
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticOpticsDOF::PS_Composite;
    }
}
