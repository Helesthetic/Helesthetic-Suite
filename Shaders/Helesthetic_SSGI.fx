// ============================================================================
//  Helesthetic_SSGI.fx
//  Horizon-Based Screen-Space Global Illumination & AO for GShade / ReShade
//
//  100% Original Open Graphics Pipeline:
//    - Horizon-Based SSGI + GTAO Unified Pass (Jimenez 2016 + Horizon Radiance)
//    - True Occlusion-Aware Diffuse Bounce (light cannot leak through walls)
//    - Karis-Filtered Half-Res Linear Radiance Buffer (anti-firefly & stable)
//    - Sky Ambient Bounce Control (natural sky fill light in outdoor shadows)
//    - SVGF-Lite Temporal Accumulation (Golden-Ratio Jitter + Depth/Luma
//      Disocclusion Rejection + Depth-Weighted 3x3 Variance Clamping)
//    - Adaptive 2-Pass Separable Depth-Aware Bilateral Denoise + Upsample
//    - Multi-Bounce AO + Albedo-Aware Linear Composite + Soft Highlight Roll-Off
//    - Zero External Textures & Preprocessor Res Scale (Full / Half / Quarter)
// ============================================================================

#include "ReShade.fxh"

#ifndef HELESTHETIC_SSGI_RES_SCALE
    // 0 = Full Res (GPose / High-End), 1 = Half Res (Balanced - Default), 2 = Quarter Res (Fast Gameplay)
    #define HELESTHETIC_SSGI_RES_SCALE 1
#endif

#if HELESTHETIC_SSGI_RES_SCALE == 0
    #define HSSGI_W BUFFER_WIDTH
    #define HSSGI_H BUFFER_HEIGHT
#elif HELESTHETIC_SSGI_RES_SCALE == 2
    #define HSSGI_W (BUFFER_WIDTH  / 4)
    #define HSSGI_H (BUFFER_HEIGHT / 4)
#else
    #define HSSGI_W (BUFFER_WIDTH  / 2)
    #define HSSGI_H (BUFFER_HEIGHT / 2)
#endif

#define HSSGI_RAD_W   (BUFFER_WIDTH  / 2)
#define HSSGI_RAD_H   (BUFFER_HEIGHT / 2)
#define HSSGI_PI      3.14159265359
#define HSSGI_HALF_PI 1.57079632679

#ifndef RESHADE_DEPTH_LINEARIZATION_FAR_PLANE
    #define RESHADE_DEPTH_LINEARIZATION_FAR_PLANE 1000.0
#endif

namespace HelestheticSSGI
{
    // ========================================================================
    //  UI — 1. Global Illumination (Bounce Light)
    // ========================================================================
    uniform float GIIntensity <
        ui_category = "1. Global Illumination (Bounce)";
        ui_type = "slider"; ui_min = 0.0; ui_max = 4.0; ui_step = 0.02;
        ui_label = "GI Bounce Intensity";
        ui_tooltip = "Strength of indirect diffuse bounce lighting between surfaces.";
    > = 1.35;

    uniform float GISaturation <
        ui_category = "1. Global Illumination (Bounce)";
        ui_type = "slider"; ui_min = 0.0; ui_max = 2.0; ui_step = 0.01;
        ui_label = "GI Bounce Saturation";
        ui_tooltip = "Color saturation of indirect bounce light (color bleeding).";
    > = 1.15;

    uniform float SkyBounceIntensity <
        ui_category = "1. Global Illumination (Bounce)";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.5; ui_step = 0.01;
        ui_label = "Sky Ambient Bounce";
        ui_tooltip = "Controls how strongly sky colors fill outdoor shadows (0 = local geometry bounce only).";
    > = 0.30;

    uniform float EmissiveBoost <
        ui_category = "1. Global Illumination (Bounce)";
        ui_type = "slider"; ui_min = 0.0; ui_max = 3.0; ui_step = 0.05;
        ui_label = "Bright Light / Emissive Boost";
        ui_tooltip = "Enhances indirect bounce from bright light sources (lamps, fire, neon, magic).";
    > = 0.85;

    uniform float HighlightClamp <
        ui_category = "1. Global Illumination (Bounce)";
        ui_type = "slider"; ui_min = 0.5; ui_max = 8.0; ui_step = 0.1;
        ui_label = "Anti-Firefly Radiance Clamp";
        ui_tooltip = "Clamps peak radiance energy to prevent bright speckle artifacts (fireflies).";
    > = 3.0;

    // ========================================================================
    //  UI — 2. Ambient Occlusion (Contact Shadows)
    // ========================================================================
    uniform float AOIntensity <
        ui_category = "2. Ambient Occlusion";
        ui_type = "slider"; ui_min = 0.0; ui_max = 2.5; ui_step = 0.01;
        ui_label = "AO Intensity";
        ui_tooltip = "Strength of contact occlusion shadows (set to 0 if using Helesthetic_GTAO separately).";
    > = 0.85;

    uniform float AOPower <
        ui_category = "2. Ambient Occlusion";
        ui_type = "slider"; ui_min = 0.5; ui_max = 3.0; ui_step = 0.01;
        ui_label = "AO Contrast (Power)";
    > = 1.2;

    uniform float MultiBounceAOStrength <
        ui_category = "2. Ambient Occlusion";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Multi-Bounce AO Color";
        ui_tooltip = "Keeps AO crevices naturally colored instead of muddy gray.";
    > = 0.75;

    // ========================================================================
    //  UI — 3. Ray & Geometry Quality
    // ========================================================================
    uniform float RayRadius <
        ui_category = "3. Ray & Geometry";
        ui_type = "slider"; ui_min = 0.5; ui_max = 15.0; ui_step = 0.1;
        ui_label = "GI Ray Radius (Meters)";
        ui_tooltip = "3D world-space search radius for indirect light bounces.";
    > = 4.5;

    uniform float AORadius <
        ui_category = "3. Ray & Geometry";
        ui_type = "slider"; ui_min = 0.1; ui_max = 5.0; ui_step = 0.05;
        ui_label = "AO Contact Radius (Meters)";
        ui_tooltip = "Separate tight world-space radius for Ambient Occlusion so close-up zooms never cast oversized dark shadows on characters.";
    > = 0.75;

    uniform float MaxScreenRadius <
        ui_category = "3. Ray & Geometry";
        ui_type = "slider"; ui_min = 0.05; ui_max = 0.50; ui_step = 0.005;
        ui_label = "Max Screen Radius";
        ui_tooltip = "Maximum screen-space ray reach (larger = wider bounce reach, slightly higher GPU cost).";
    > = 0.24;

    uniform int SliceCount <
        ui_category = "3. Ray & Geometry";
        ui_type = "slider"; ui_min = 2; ui_max = 8;
        ui_label = "Slice Directions";
        ui_tooltip = "Number of horizon slice directions. 3-4 for gameplay, 5-8 for ultra-smooth GPose.";
    > = 4;

    uniform int StepsPerDirection <
        ui_category = "3. Ray & Geometry";
        ui_type = "slider"; ui_min = 4; ui_max = 16;
        ui_label = "Steps Per Direction";
        ui_tooltip = "Number of raymarch steps per direction. 6-8 for gameplay, 10-16 for GPose.";
    > = 8;

    uniform float Thickness <
        ui_category = "3. Ray & Geometry";
        ui_type = "slider"; ui_min = 0.05; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Surface Thickness (Anti-Halo)";
        ui_tooltip = "Controls thickness tolerance for thin geometry (hair/fences) to prevent dark halos or light leaks.";
    > = 0.45;

    uniform float NormalBias <
        ui_category = "3. Ray & Geometry";
        ui_type = "slider"; ui_min = 0.0; ui_max = 0.25; ui_step = 0.002;
        ui_label = "Normal Offset Bias";
    > = 0.035;

    uniform float FOV <
        ui_category = "3. Ray & Geometry";
        ui_type = "slider"; ui_min = 30.0; ui_max = 110.0; ui_step = 1.0;
        ui_label = "Vertical FOV (Degrees)";
    > = 60.0;

    // ========================================================================
    //  UI — 4. Temporal Denoise (SVGF-Lite)
    // ========================================================================
    uniform uint FrameCount < source = "framecount"; >;

    uniform bool EnableTemporal <
        ui_category = "4. Temporal Denoise (SVGF-Lite)";
        ui_label = "Enable Temporal Accumulation";
        ui_tooltip = "Accumulates jittered GI/AO across frames with depth/luma rejection and variance clamping for ultra-clean GPose & smooth gameplay.";
    > = true;

    uniform float TemporalStrength <
        ui_category = "4. Temporal Denoise (SVGF-Lite)";
        ui_type = "slider"; ui_min = 0.0; ui_max = 0.97; ui_step = 0.01;
        ui_label = "Temporal Accumulation Strength";
        ui_tooltip = "Maximum history blend weight when camera is steady (0.85-0.95 recommended for clean multi-frame convergence).";
    > = 0.90;

    uniform float AntiGhosting <
        ui_category = "4. Temporal Denoise (SVGF-Lite)";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Anti-Ghosting Strictness";
        ui_tooltip = "0.0 = Maximum smoothness (ideal for static GPose), 1.0 = Strictest ghosting rejection (ideal for fast gameplay).";
    > = 0.55;

    // ========================================================================
    //  UI — 5. Spatial Denoise, Fade & Blend
    // ========================================================================
    uniform float DenoiseRadius <
        ui_category = "5. Spatial Denoise & Fade";
        ui_type = "slider"; ui_min = 0.0; ui_max = 4.0; ui_step = 0.05;
        ui_label = "Bilateral Denoise Radius";
        ui_tooltip = "Smooths GI & AO noise without blurring object edges. Automatically tightens when temporal history converges.";
    > = 1.75;

    uniform float EdgeSharpness <
        ui_category = "5. Spatial Denoise & Fade";
        ui_type = "slider"; ui_min = 1.0; ui_max = 100.0; ui_step = 1.0;
        ui_label = "Depth Edge Sharpness";
    > = 35.0;

    uniform float HighlightProtection <
        ui_category = "5. Spatial Denoise & Fade";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Highlight Protection";
        ui_tooltip = "Prevents bright sunlit or emissive areas from overexposing when receiving GI/AO.";
    > = 0.55;

    uniform float FadeOutStart <
        ui_category = "5. Spatial Denoise & Fade";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Distance Fade Start";
    > = 0.45;

    uniform float FadeOutEnd <
        ui_category = "5. Spatial Denoise & Fade";
        ui_type = "slider"; ui_min = 0.05; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Distance Fade End (Sky Cutoff)";
    > = 0.96;

    // ========================================================================
    //  UI — 6. Debug & Preview
    // ========================================================================
    uniform int DebugView <
        ui_category = "6. Debug & Preview";
        ui_type = "combo";
        ui_items = "Normal Output\0Indirect GI Bounce Only\0AO Visibility Only\0Combined Lighting (GI + AO)\0Reconstructed Normals\0Before / After Split Screen\0Temporal History Confidence\0";
        ui_label = "View Mode";
    > = 0;

    uniform float SplitPosition <
        ui_category = "6. Debug & Preview";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.005;
        ui_label = "Split Line Position";
    > = 0.5;

    // ========================================================================
    //  TEXTURES & SAMPLERS
    // ========================================================================
    // Half-res prefiltered linear scene radiance (RGB) + linear depth (A)
    texture TexRadiance { Width = HSSGI_RAD_W; Height = HSSGI_RAD_H; Format = RGBA16F; };
    sampler sRadiance   { Texture = TexRadiance; AddressU = CLAMP; AddressV = CLAMP; };

    // GI (RGB) + AO Visibility (A)
    texture TexGI          { Width = HSSGI_W; Height = HSSGI_H; Format = RGBA16F; };
    texture TexTemporal    { Width = HSSGI_W; Height = HSSGI_H; Format = RGBA16F; };
    texture TexMetaTemp    { Width = HSSGI_W; Height = HSSGI_H; Format = RGBA16F; };
    texture TexHistoryGI   { Width = HSSGI_W; Height = HSSGI_H; Format = RGBA16F; };
    texture TexHistoryMeta { Width = HSSGI_W; Height = HSSGI_H; Format = RGBA16F; };
    texture TexDenoiseH    { Width = HSSGI_W; Height = HSSGI_H; Format = RGBA16F; };
    texture TexDenoiseV    { Width = HSSGI_W; Height = HSSGI_H; Format = RGBA16F; };

    sampler sGI          { Texture = TexGI;          AddressU = CLAMP; AddressV = CLAMP; };
    sampler sTemporal    { Texture = TexTemporal;    AddressU = CLAMP; AddressV = CLAMP; };
    sampler sMetaTemp    { Texture = TexMetaTemp;    AddressU = CLAMP; AddressV = CLAMP; };
    sampler sHistoryGI   { Texture = TexHistoryGI;   AddressU = CLAMP; AddressV = CLAMP; };
    sampler sHistoryMeta { Texture = TexHistoryMeta; AddressU = CLAMP; AddressV = CLAMP; };
    sampler sDenoiseH    { Texture = TexDenoiseH;    AddressU = CLAMP; AddressV = CLAMP; };
    sampler sDenoiseV    { Texture = TexDenoiseV;    AddressU = CLAMP; AddressV = CLAMP; };

    // ========================================================================
    //  HELPERS
    // ========================================================================
    float Luma(float3 c)
    {
        return dot(c, float3(0.2126, 0.7152, 0.0722));
    }

    float3 SRGBToLinear(float3 c)
    {
        c = max(c, 0.0);
        return lerp(c / 12.92, pow((c + 0.055) / 1.055, 2.4), step(0.04045, c));
    }

    float3 LinearToSRGB(float3 c)
    {
        c = max(c, 0.0);
        return lerp(c * 12.92, 1.055 * pow(c, 1.0 / 2.4) - 0.055, step(0.0031308, c));
    }

    float IGN(float2 p)
    {
        float3 m = float3(0.06711056, 0.00583715, 52.9829189);
        return frac(m.z * frac(dot(p, m.xy)));
    }

    float3 GetViewPos(float2 uv, float linearDepth)
    {
        float z = max(linearDepth * RESHADE_DEPTH_LINEARIZATION_FAR_PLANE, 0.01);
        float tanHalfFov = tan(radians(FOV) * 0.5);
        float2 ndc = uv * 2.0 - 1.0;
        float2 xy = float2(ndc.x * BUFFER_ASPECT_RATIO, -ndc.y) * tanHalfFov * z;
        return float3(xy, z);
    }

    float3 ReconstructNormal(float2 uv, float centerDepth, float3 centerPos)
    {
        float2 px = ReShade::PixelSize;
        float dL = ReShade::GetLinearizedDepth(uv + float2(-px.x, 0.0));
        float dR = ReShade::GetLinearizedDepth(uv + float2( px.x, 0.0));
        float dU = ReShade::GetLinearizedDepth(uv + float2( 0.0, -px.y));
        float dD = ReShade::GetLinearizedDepth(uv + float2( 0.0,  px.y));

        float diffL = abs(dL - centerDepth);
        float diffR = abs(dR - centerDepth);
        float diffU = abs(dU - centerDepth);
        float diffD = abs(dD - centerDepth);

        float3 dPdx = (diffL < diffR)
            ? (centerPos - GetViewPos(uv + float2(-px.x, 0.0), dL))
            : (GetViewPos(uv + float2(px.x, 0.0), dR) - centerPos);

        float3 dPdy = (diffU < diffD)
            ? (GetViewPos(uv + float2(0.0, -px.y), dU) - centerPos)
            : (centerPos - GetViewPos(uv + float2(0.0, px.y), dD));

        float3 n = normalize(cross(dPdy, dPdx) + 1e-6);
        float3 viewDir = normalize(-centerPos);
        if (dot(n, viewDir) < 0.0)
            n = -n;

        // Stabilize normals on 1-2px thin geometry (glasses rims, wires, zipper teeth)
        // where both opposite neighbors jump away in depth
        float thinX = min(diffL, diffR) / max(centerDepth, 1e-4);
        float thinY = min(diffU, diffD) / max(centerDepth, 1e-4);
        float thinFactor = smoothstep(0.008, 0.035, max(thinX, thinY));
        n = normalize(lerp(n, viewDir, thinFactor * 0.85));

        return n;
    }

    float IntegrateArc(float h1, float h2, float n)
    {
        float cosN = cos(n);
        float sinN = sin(n);
        float a1 = -cos(2.0 * h1 - n) + cosN + 2.0 * h1 * sinN;
        float a2 = -cos(2.0 * h2 - n) + cosN + 2.0 * h2 * sinN;
        return 0.25 * (a1 + a2);
    }

    float3 MultiBounceAO(float ao, float3 albedo)
    {
        float3 a =  2.0404 * albedo - 0.3324;
        float3 b = -4.7951 * albedo + 0.6417;
        float3 c =  2.7552 * albedo + 0.6903;
        return max(ao.xxx, ((ao * a + b) * ao + c) * ao);
    }

    // ========================================================================
    //  PASS 1 — HALF-RES KARIS-FILTERED LINEAR RADIANCE BUFFER
    // ========================================================================
    float4 PS_Prefilter(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        // 5-tap Karis-weighted prefilter to suppress sub-pixel specular aliasing
        // (e.g. metallic zipper teeth / jewelry) before raymarching
        float2 px = ReShade::PixelSize;
        float3 cC = SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv, 0, 0)).rgb);
        float3 c0 = SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv + float2(-px.x, -px.y), 0, 0)).rgb);
        float3 c1 = SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv + float2( px.x, -px.y), 0, 0)).rgb);
        float3 c2 = SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv + float2(-px.x,  px.y), 0, 0)).rgb);
        float3 c3 = SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv + float2( px.x,  px.y), 0, 0)).rgb);

        float wC = 2.0 / (1.0 + Luma(cC) * 1.5);
        float w0 = 1.0 / (1.0 + Luma(c0) * 1.5);
        float w1 = 1.0 / (1.0 + Luma(c1) * 1.5);
        float w2 = 1.0 / (1.0 + Luma(c2) * 1.5);
        float w3 = 1.0 / (1.0 + Luma(c3) * 1.5);
        float3 rad = (cC * wC + c0 * w0 + c1 * w1 + c2 * w2 + c3 * w3) / max(wC + w0 + w1 + w2 + w3, 1e-5);

        // Boost bright emissive/lit sources gently without exaggerating small specular glints
        float lum = Luma(rad);
        float emissive = smoothstep(0.55, 1.15, lum);
        rad *= (1.0 + emissive * EmissiveBoost * 1.8);

        // Clamp peak radiance to prevent fireflies
        float newLum = Luma(rad);
        if (newLum > HighlightClamp)
            rad *= HighlightClamp / max(newLum, 1e-5);

        float depth = ReShade::GetLinearizedDepth(uv);
        return float4(rad, depth);
    }

    // ========================================================================
    //  PASS 2 — HORIZON-BASED SSGI + GTAO UNIFIED INTEGRATOR
    // ========================================================================
    float4 PS_SSGI(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float centerDepth = ReShade::GetLinearizedDepth(uv);
        if (centerDepth >= FadeOutEnd || centerDepth >= 0.999)
            return float4(0.0, 0.0, 0.0, 1.0);

        float3 viewPos   = GetViewPos(uv, centerDepth);
        float3 viewDir   = normalize(-viewPos);
        float3 normal    = ReconstructNormal(uv, centerDepth, viewPos);
        float3 originPos = viewPos + normal * (NormalBias * viewPos.z * 0.05);

        float tanHalfFov = tan(radians(FOV) * 0.5);
        float screenRadiusY = RayRadius / max(viewPos.z * tanHalfFov * 2.0, 0.01);
        screenRadiusY = clamp(screenRadiusY, ReShade::PixelSize.y * 4.0, MaxScreenRadius);
        float2 screenRadius = float2(screenRadiusY / BUFFER_ASPECT_RATIO, screenRadiusY);

        float aoRad          = min(AORadius, RayRadius);
        float aoFalloffStart = aoRad * 0.45;
        float invAOFalloff   = rcp(max(aoRad - aoFalloffStart, 0.001));
        float giFalloffStart = RayRadius * 0.50;
        float invGIFalloff   = rcp(max(RayRadius - giFalloffStart, 0.001));
        float invGIRadius    = rcp(max(RayRadius, 0.01));

        float frameIdx  = (EnableTemporal && TemporalStrength > 0.001) ? float(FrameCount % 64) : 0.0;
        float noiseRot  = frac(IGN(pos.xy) + frameIdx * 0.61803398875);
        float noiseStep = frac(IGN(pos.xy + float2(19.37, 43.11)) + frameIdx * 0.7548776662);

        int slices = clamp(SliceCount, 1, 8);
        int steps  = clamp(StepsPerDirection, 2, 16);

        float3 giSum = 0.0;
        float  aoSum = 0.0;

        [loop]
        for (int s = 0; s < slices; s++)
        {
            float angle = (float(s) + noiseRot) * (HSSGI_PI / float(slices));
            float2 sliceDirScreen = float2(cos(angle), sin(angle));
            float3 sliceDirView   = float3(sliceDirScreen.x, -sliceDirScreen.y, 0.0);

            // Project surface normal onto slice plane
            float3 orthoDir   = sliceDirView - dot(sliceDirView, viewDir) * viewDir;
            float3 axis       = normalize(cross(orthoDir, viewDir) + 1e-6);
            float3 projNormal = normal - dot(normal, axis) * axis;
            float projLen     = length(projNormal);

            float cosN   = clamp(dot(projNormal, viewDir) / max(projLen, 1e-5), -1.0, 1.0);
            float signN  = sign(dot(orthoDir, projNormal));
            float nAngle = -signN * acos(cosN);

            float lowCos1 = cos(nAngle - HSSGI_HALF_PI);
            float lowCos2 = cos(nAngle + HSSGI_HALF_PI);
            float maxCos1 = lowCos1;
            float maxCos2 = lowCos2;
            float maxGICos1 = lowCos1;
            float maxGICos2 = lowCos2;

            float maxAng1 = acos(clamp(lowCos1, -1.0, 1.0));
            float maxAng2 = acos(clamp(lowCos2, -1.0, 1.0));

            [loop]
            for (int stepIdx = 0; stepIdx < steps; stepIdx++)
            {
                float t = (float(stepIdx) + noiseStep) / float(steps);
                float sampleDist = t * t; // dense near receiver, wide far out
                float2 uvOffset = sliceDirScreen * screenRadius * sampleDist;

                // ---- Positive direction (+dir)
                float2 uv1 = uv + uvOffset;
                if (all(uv1 >= 0.0) && all(uv1 <= 1.0))
                {
                    float d1 = ReShade::GetLinearizedDepth(uv1);
                    float3 rad1 = tex2Dlod(sRadiance, float4(uv1, 0, 0)).rgb;
                    bool isSky1 = (d1 >= FadeOutEnd || d1 >= 0.998);

                    if (isSky1)
                    {
                        if (SkyBounceIntensity > 0.001)
                        {
                            // Unoccluded sky contribution along remaining horizon aperture
                            float3 skyDir = normalize(GetViewPos(uv1, 0.99) - originPos);
                            float ndlSky  = saturate(dot(normal, skyDir));
                            giSum += rad1 * (ndlSky * SkyBounceIntensity * 0.25 / float(steps));
                        }
                    }
                    else
                    {
                        float3 p1 = GetViewPos(uv1, d1) - originPos;
                        float len1 = length(p1);
                        float3 dir1 = p1 / max(len1, 1e-5);
                        float hCos1 = dot(dir1, viewDir);

                        float aoFall1 = saturate((aoRad - len1) * invAOFalloff);
                        float giFall1 = saturate((RayRadius - len1) * invGIFalloff);
                        float thin1   = lerp(1.0, aoFall1, Thickness);
                        float effCos1 = lerp(lowCos1, hCos1, aoFall1 * thin1);

                        // GI bounce uses full RayRadius while AO uses tight AORadius
                        float effGICos1 = lerp(lowCos1, hCos1, giFall1);
                        if (effGICos1 > maxGICos1)
                        {
                            float newAng1 = acos(clamp(effGICos1, -1.0, 1.0));
                            float dAng1   = max(0.0, maxAng1 - newAng1);

                            float ndl1 = saturate(dot(normal, dir1));
                            float distAtten1 = rcp(1.0 + (len1 * invGIRadius) * (len1 * invGIRadius) * 2.5);
                            giSum += rad1 * (ndl1 * dAng1 * distAtten1 * giFall1);
                            maxGICos1 = effGICos1;
                            maxAng1 = newAng1;
                        }
                        if (effCos1 > maxCos1)
                            maxCos1 = effCos1;
                    }
                }

                // ---- Negative direction (-dir)
                float2 uv2 = uv - uvOffset;
                if (all(uv2 >= 0.0) && all(uv2 <= 1.0))
                {
                    float d2 = ReShade::GetLinearizedDepth(uv2);
                    float3 rad2 = tex2Dlod(sRadiance, float4(uv2, 0, 0)).rgb;
                    bool isSky2 = (d2 >= FadeOutEnd || d2 >= 0.998);

                    if (isSky2)
                    {
                        if (SkyBounceIntensity > 0.001)
                        {
                            float3 skyDir = normalize(GetViewPos(uv2, 0.99) - originPos);
                            float ndlSky  = saturate(dot(normal, skyDir));
                            giSum += rad2 * (ndlSky * SkyBounceIntensity * 0.25 / float(steps));
                        }
                    }
                    else
                    {
                        float3 p2 = GetViewPos(uv2, d2) - originPos;
                        float len2 = length(p2);
                        float3 dir2 = p2 / max(len2, 1e-5);
                        float hCos2 = dot(dir2, viewDir);

                        float aoFall2 = saturate((aoRad - len2) * invAOFalloff);
                        float giFall2 = saturate((RayRadius - len2) * invGIFalloff);
                        float thin2   = lerp(1.0, aoFall2, Thickness);
                        float effCos2 = lerp(lowCos2, hCos2, aoFall2 * thin2);

                        float effGICos2 = lerp(lowCos2, hCos2, giFall2);
                        if (effGICos2 > maxGICos2)
                        {
                            float newAng2 = acos(clamp(effGICos2, -1.0, 1.0));
                            float dAng2   = max(0.0, maxAng2 - newAng2);

                            float ndl2 = saturate(dot(normal, dir2));
                            float distAtten2 = rcp(1.0 + (len2 * invGIRadius) * (len2 * invGIRadius) * 2.5);
                            giSum += rad2 * (ndl2 * dAng2 * distAtten2 * giFall2);
                            maxGICos2 = effGICos2;
                            maxAng2 = newAng2;
                        }
                        if (effCos2 > maxCos2)
                            maxCos2 = effCos2;
                    }
                }
            }

            float h1 = -acos(clamp(maxCos1, -1.0, 1.0));
            float h2 =  acos(clamp(maxCos2, -1.0, 1.0));
            h1 = nAngle + max(h1 - nAngle, -HSSGI_HALF_PI);
            h2 = nAngle + min(h2 - nAngle,  HSSGI_HALF_PI);

            aoSum += projLen * IntegrateArc(h1, h2, nAngle);
        }

        float invSlices = rcp(float(slices));
        float3 gi = giSum * invSlices;
        float  ao = saturate(aoSum * invSlices);

        float fade = 1.0 - smoothstep(FadeOutStart, max(FadeOutEnd, FadeOutStart + 0.001), centerDepth);
        gi *= fade;
        ao = lerp(1.0, ao, fade);

        return float4(max(gi, 0.0), ao);
    }

    // ========================================================================
    //  PASS 3 — SVGF-LITE TEMPORAL ACCUMULATION (DEPTH/LUMA + VARIANCE CLAMP)
    // ========================================================================
    void PS_TemporalAccum(
        float4 pos : SV_Position,
        float2 uv  : TEXCOORD,
        out float4 oGI   : SV_Target0,
        out float4 oMeta : SV_Target1)
    {
        float4 currGI    = tex2Dlod(sGI, float4(uv, 0, 0));
        float  currDepth = ReShade::GetLinearizedDepth(uv);
        float  currLuma  = Luma(tex2Dlod(sRadiance, float4(uv, 0, 0)).rgb);

        if (!EnableTemporal || TemporalStrength <= 0.001 || currDepth >= FadeOutEnd || currDepth >= 0.999)
        {
            oGI   = currGI;
            oMeta = float4(currDepth, currLuma, 0.0, 1.0);
            return;
        }

        float4 prevGI   = tex2Dlod(sHistoryGI,   float4(uv, 0, 0));
        float4 prevMeta = tex2Dlod(sHistoryMeta, float4(uv, 0, 0));

        float prevDepth      = prevMeta.r;
        float prevLuma       = prevMeta.g;
        float prevConfidence = prevMeta.b;

        float invD = rcp(currDepth + 0.0015);

        // 1. Depth & Luma Disocclusion Rejection (catches camera motion, character motion, and lighting changes)
        float depthRelDiff = abs(currDepth - prevDepth) * invD;
        float depthThresh  = lerp(0.030, 0.006, AntiGhosting);
        float depthValid   = 1.0 - smoothstep(depthThresh * 0.25, depthThresh, depthRelDiff);

        float lumaRelDiff  = abs(currLuma - prevLuma) / (max(currLuma, prevLuma) + 0.12);
        float lumaThresh   = lerp(0.35, 0.08, AntiGhosting);
        float lumaValid    = 1.0 - smoothstep(lumaThresh * 0.25, lumaThresh, lumaRelDiff);

        float historyValid = depthValid * lumaValid * step(0.0001, prevDepth);

        // 2. Depth-Weighted 3x3 Neighborhood Moments for Variance Clamping
        float2 texel = float2(1.0 / float(HSSGI_W), 1.0 / float(HSSGI_H));
        float4 m1   = 0.0;
        float4 m2   = 0.0;
        float  wSum = 0.0;

        [unroll]
        for (int y = -1; y <= 1; y++)
        {
            [unroll]
            for (int x = -1; x <= 1; x++)
            {
                float2 sUV  = uv + float2(x, y) * texel;
                float4 sVal = tex2Dlod(sGI, float4(sUV, 0, 0));
                float  sD   = ReShade::GetLinearizedDepth(sUV);
                float  w    = exp(-abs(sD - currDepth) * invD * 25.0);
                m1   += sVal * w;
                m2   += (sVal * sVal) * w;
                wSum += w;
            }
        }

        float  invW     = rcp(max(wSum, 1e-5));
        float4 mean     = m1 * invW;
        float4 variance = max(m2 * invW - mean * mean, 0.0);
        float4 stdDev   = sqrt(variance);

        // Tighten clamp box when AntiGhosting is high or history confidence drops
        float  gamma       = lerp(2.75, 0.90, AntiGhosting) * lerp(0.55, 1.0, historyValid);
        float4 clampExtent = stdDev * gamma + 0.002;
        float4 clampedPrev = clamp(prevGI, max(mean - clampExtent, 0.0), mean + clampExtent);

        // 3. Progressive Sample-Count Ramp (exact 1/N average on startup, capped at TemporalStrength)
        float prevFrames    = prevConfidence * 32.0 * historyValid;
        float rampAlpha     = prevFrames / (prevFrames + 1.0);
        float alpha         = min(rampAlpha, TemporalStrength) * historyValid;
        float newConfidence = min(prevFrames + 1.0, 32.0) / 32.0;

        oGI   = lerp(currGI, clampedPrev, alpha);
        oMeta = float4(currDepth, currLuma, newConfidence, 1.0);
    }

    // ========================================================================
    //  PASS 4 — SAVE TEMPORAL HISTORY FOR NEXT FRAME
    // ========================================================================
    void PS_SaveHistory(
        float4 pos : SV_Position,
        float2 uv  : TEXCOORD,
        out float4 oGI   : SV_Target0,
        out float4 oMeta : SV_Target1)
    {
        oGI   = tex2Dlod(sTemporal, float4(uv, 0, 0));
        oMeta = tex2Dlod(sMetaTemp, float4(uv, 0, 0));
    }

    // ========================================================================
    //  PASS 5 & 6 — ADAPTIVE SEPARABLE DEPTH-AWARE BILATERAL DENOISE
    // ========================================================================
    float4 BilateralDenoise(sampler s, float2 uv, float2 stepDir)
    {
        float4 center = tex2Dlod(s, float4(uv, 0, 0));
        if (DenoiseRadius <= 0.01)
            return center;

        // SVGF-Lite adaptive radius: slightly stronger spatial smoothing on newly
        // disoccluded moving pixels, tighter/crisper when temporal history converges
        float effRadius = DenoiseRadius;
        if (EnableTemporal && TemporalStrength > 0.001)
        {
            float confidence = tex2Dlod(sMetaTemp, float4(uv, 0, 0)).b;
            effRadius *= lerp(1.15, 0.72, saturate(confidence * 2.0));
        }

        float centerD = ReShade::GetLinearizedDepth(uv);
        // Adding a small depth floor (0.0015) prevents micro-depth bumps on close-up
        // clothing folds / zipper teeth from blocking the bilateral filter
        float invD    = rcp(centerD + 0.0015);
        float sharpGI = EdgeSharpness * 0.65;
        float sharpAO = EdgeSharpness;

        static const float weights[6] = { 0.21, 0.18, 0.135, 0.085, 0.045, 0.02 };
        float3 giSum  = center.rgb * weights[0];
        float  aoSum  = center.a   * weights[0];
        float  wGISum = weights[0];
        float  wAOSum = weights[0];

        [unroll]
        for (int i = 1; i < 6; i++)
        {
            float2 off = stepDir * (float(i) * effRadius);

            float2 uvP = uv + off;
            float2 uvN = uv - off;

            float dP = ReShade::GetLinearizedDepth(uvP);
            float dN = ReShade::GetLinearizedDepth(uvN);

            float relP = abs(dP - centerD) * invD;
            float relN = abs(dN - centerD) * invD;

            float4 sP = tex2Dlod(s, float4(uvP, 0, 0));
            float4 sN = tex2Dlod(s, float4(uvN, 0, 0));

            // GI uses a slightly softer edge falloff for silky-smooth light gradients,
            // while AO keeps tighter contact-shadow edges
            float wGIP = weights[i] * exp(-relP * sharpGI);
            float wGIN = weights[i] * exp(-relN * sharpGI);
            giSum  += sP.rgb * wGIP + sN.rgb * wGIN;
            wGISum += wGIP + wGIN;

            float wAOP = weights[i] * exp(-relP * sharpAO);
            float wAON = weights[i] * exp(-relN * sharpAO);
            aoSum  += sP.a * wAOP + sN.a * wAON;
            wAOSum += wAOP + wAON;
        }

        return float4(giSum / max(wGISum, 1e-5), aoSum / max(wAOSum, 1e-5));
    }

    float4 PS_DenoiseH(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
#if HELESTHETIC_SSGI_RES_SCALE == 0
        // Keep consistent screen-space denoise reach at Full Res so hair-card
        // micro-crevices behind transparent lenses & IGN ray noise smooth cleanly
        return BilateralDenoise(sTemporal, uv, float2(1.75 / HSSGI_W, 0.0));
#else
        return BilateralDenoise(sTemporal, uv, float2(1.0 / HSSGI_W, 0.0));
#endif
    }

    float4 PS_DenoiseV(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
#if HELESTHETIC_SSGI_RES_SCALE == 0
        return BilateralDenoise(sDenoiseH, uv, float2(0.0, 1.75 / HSSGI_H));
#else
        return BilateralDenoise(sDenoiseH, uv, float2(0.0, 1.0 / HSSGI_H));
#endif
    }

    // ========================================================================
    //  PASS 5 — BILATERAL UPSAMPLE & COMPOSITE
    // ========================================================================
    float4 SampleUpsampledGI(float2 uv, float fullDepth)
    {
#if HELESTHETIC_SSGI_RES_SCALE == 0
        return tex2Dlod(sDenoiseV, float4(uv, 0, 0));
#else
        // Proper 2x2 texel-center joint-bilateral upsample:
        // Avoids hardware bilinear bleeding across thin depth silhouettes (e.g. glasses rims)
        float2 lowRes  = float2(HSSGI_W, HSSGI_H);
        float2 invLow  = rcp(lowRes);
        float2 fCoord  = uv * lowRes - 0.5;
        float2 baseIdx = floor(fCoord);
        float2 fracUV  = saturate(fCoord - baseIdx);

        float2 uv00 = (baseIdx + float2(0.5, 0.5)) * invLow;
        float2 uv10 = (baseIdx + float2(1.5, 0.5)) * invLow;
        float2 uv01 = (baseIdx + float2(0.5, 1.5)) * invLow;
        float2 uv11 = (baseIdx + float2(1.5, 1.5)) * invLow;

        float4 c00 = tex2Dlod(sDenoiseV, float4(uv00, 0, 0));
        float4 c10 = tex2Dlod(sDenoiseV, float4(uv10, 0, 0));
        float4 c01 = tex2Dlod(sDenoiseV, float4(uv01, 0, 0));
        float4 c11 = tex2Dlod(sDenoiseV, float4(uv11, 0, 0));

        float d00 = abs(ReShade::GetLinearizedDepth(uv00) - fullDepth);
        float d10 = abs(ReShade::GetLinearizedDepth(uv10) - fullDepth);
        float d01 = abs(ReShade::GetLinearizedDepth(uv01) - fullDepth);
        float d11 = abs(ReShade::GetLinearizedDepth(uv11) - fullDepth);

        float invD = rcp(fullDepth + 0.0015);
        float b00 = (1.0 - fracUV.x) * (1.0 - fracUV.y);
        float b10 = fracUV.x         * (1.0 - fracUV.y);
        float b01 = (1.0 - fracUV.x) * fracUV.y;
        float b11 = fracUV.x         * fracUV.y;

        float w00 = b00 * exp(-d00 * invD * EdgeSharpness);
        float w10 = b10 * exp(-d10 * invD * EdgeSharpness);
        float w01 = b01 * exp(-d01 * invD * EdgeSharpness);
        float w11 = b11 * exp(-d11 * invD * EdgeSharpness);

        float wSum = w00 + w10 + w01 + w11;

        // Fallback to closest-depth texel if all 4 neighbors straddle a sharp silhouette
        if (wSum < 1e-4)
        {
            float4 bestC = c00;
            float  bestD = d00;
            if (d10 < bestD) { bestD = d10; bestC = c10; }
            if (d01 < bestD) { bestD = d01; bestC = c01; }
            if (d11 < bestD) { bestC = c11; }
            return bestC;
        }

        return (c00 * w00 + c10 * w10 + c01 * w01 + c11 * w11) / wSum;
#endif
    }

    float4 PS_Composite(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float3 origSRGB = tex2D(ReShade::BackBuffer, uv).rgb;
        float fullDepth = ReShade::GetLinearizedDepth(uv);

        if (DebugView == 5) // Before / After Split Screen
        {
            if (abs(uv.x - SplitPosition) < ReShade::PixelSize.x * 1.5)
                return float4(1.0, 1.0, 1.0, 1.0);
            if (uv.x < SplitPosition)
                return float4(origSRGB, 1.0);
        }

        if (DebugView == 4) // Reconstructed Normals
        {
            float3 vp = GetViewPos(uv, fullDepth);
            float3 n  = ReconstructNormal(uv, fullDepth, vp);
            return float4(n * 0.5 + 0.5, 1.0);
        }

        if (DebugView == 6) // Temporal History Confidence
        {
            float conf = tex2Dlod(sMetaTemp, float4(uv, 0, 0)).b;
            return float4(lerp(float3(0.05, 0.10, 0.25), float3(0.20, 1.0, 0.55), conf), 1.0);
        }

        float4 giSample = SampleUpsampledGI(uv, fullDepth);
        float3 gi = giSample.rgb;
        float  ao = saturate(pow(max(giSample.a, 0.0), AOPower));
        ao = saturate(1.0 - (1.0 - ao) * AOIntensity);

        // Protect 1-2px isolated thin geometry (glasses rims, wires, lashes) from
        // jagged un-antialiased depth-buffer AO stair-stepping
        {
            float2 px = ReShade::PixelSize;
            float dL = abs(ReShade::GetLinearizedDepth(uv + float2(-px.x, 0.0)) - fullDepth);
            float dR = abs(ReShade::GetLinearizedDepth(uv + float2( px.x, 0.0)) - fullDepth);
            float dU = abs(ReShade::GetLinearizedDepth(uv + float2( 0.0, -px.y)) - fullDepth);
            float dD = abs(ReShade::GetLinearizedDepth(uv + float2( 0.0,  px.y)) - fullDepth);
            float thinIsolate = max(min(dL, dR), min(dU, dD)) / (fullDepth + 0.0015);
            float thinMask = smoothstep(0.006, 0.025, thinIsolate);
            ao = lerp(ao, 1.0, thinMask * 0.85);
            gi *= (1.0 - thinMask * 0.5);
        }

        // Adjust GI saturation
        float giLum = Luma(gi);
        gi = max(lerp(giLum.xxx, gi, GISaturation), 0.0) * GIIntensity;

        if (DebugView == 1) // Indirect GI Only
            return float4(saturate(LinearToSRGB(gi)), 1.0);

        if (DebugView == 2) // AO Only
            return float4(ao.xxx, 1.0);

        if (DebugView == 3) // Combined Lighting (GI + AO on neutral gray)
            return float4(saturate(LinearToSRGB(0.5 * ao + gi)), 1.0);

        float3 lin = SRGBToLinear(origSRGB);
        float sceneLum = Luma(lin);

        // Protect bright emissive/sunlit pixels from darkening or overexposure
        float hiMask = smoothstep(0.35, 1.15, sceneLum);
        float effAO  = lerp(ao, 1.0, hiMask * HighlightProtection);

        // Multi-bounce colored AO
        float3 aoColor = lerp(effAO.xxx, MultiBounceAO(effAO, saturate(lin)), MultiBounceAOStrength);

        // Physically plausible diffuse albedo estimation:
        // Keeps black/dark fabrics naturally dark instead of lifting them to milky gray
        float3 chromaTint = lerp(float3(1.0, 1.0, 1.0), saturate(lin / max(sceneLum, 0.015)), smoothstep(0.002, 0.04, sceneLum));
        float  albedoMag  = lerp(0.05, 0.65, smoothstep(0.0, 0.28, sqrt(sceneLum)));
        float3 estAlbedo  = chromaTint * albedoMag;

        // Combine direct scene * AO + diffuse indirect bounce with soft highlight roll-off
        float3 shaded = lin * aoColor;
        float3 bounceAdd = gi * estAlbedo * (1.0 - hiMask * HighlightProtection * 0.75);

        // Soft energy compression to avoid harsh highlight clipping on SDR games
        float3 resultLin = shaded + bounceAdd / (1.0 + shaded * 0.65);

        return float4(saturate(LinearToSRGB(resultLin)), 1.0);
    }
}

// ============================================================================
//  TECHNIQUE
// ============================================================================
technique Helesthetic_SSGI <
    ui_label = "Helesthetic SSGI (Global Illumination)";
    ui_tooltip = "Horizon-Based Screen-Space Global Illumination & AO with Karis Anti-Firefly, Sky Bounce, SVGF-Lite Temporal Denoising, and Adaptive Bilateral Filter.";
>
{
    pass Prefilter
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticSSGI::PS_Prefilter;
        RenderTarget = HelestheticSSGI::TexRadiance;
    }
    pass SSGI
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticSSGI::PS_SSGI;
        RenderTarget = HelestheticSSGI::TexGI;
    }
    pass TemporalAccum
    {
        VertexShader  = PostProcessVS;
        PixelShader   = HelestheticSSGI::PS_TemporalAccum;
        RenderTarget0 = HelestheticSSGI::TexTemporal;
        RenderTarget1 = HelestheticSSGI::TexMetaTemp;
    }
    pass SaveHistory
    {
        VertexShader  = PostProcessVS;
        PixelShader   = HelestheticSSGI::PS_SaveHistory;
        RenderTarget0 = HelestheticSSGI::TexHistoryGI;
        RenderTarget1 = HelestheticSSGI::TexHistoryMeta;
    }
    pass DenoiseH
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticSSGI::PS_DenoiseH;
        RenderTarget = HelestheticSSGI::TexDenoiseH;
    }
    pass DenoiseV
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticSSGI::PS_DenoiseV;
        RenderTarget = HelestheticSSGI::TexDenoiseV;
    }
    pass Composite
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticSSGI::PS_Composite;
    }
}
