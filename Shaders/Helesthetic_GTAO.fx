// ============================================================================
//  Helesthetic_GTAO.fx
//  Ground-Truth Ambient Occlusion (GTAO) + Bilateral Denoise for GShade / ReShade
//
//  100% Original Open Graphics Implementation:
//    - Ground-Truth Ambient Occlusion (Jimenez et al., SIGGRAPH 2016)
//    - Edge-Preserving 4-Tap Depth-to-Normal Reconstruction (anti-halo silhouettes)
//    - Thin-Occluder Falloff (prevents dark halos behind hair, foliage, and fences)
//    - Interleaved Gradient Noise (IGN) Slice Rotation & Step Jitter
//    - 2-Pass Separable Depth-Aware Bilateral Denoise (smooth without edge blur)
//    - Multi-Bounce Colored AO (Jimenez 2016) + Highlight/Emissive Protection
//    - Preprocessor Resolution Scale (Full / Half / Quarter) for GPose & Gameplay
// ============================================================================

#include "ReShade.fxh"

#ifndef HELESTHETIC_GTAO_RES_SCALE
    // 0 = Full Res (GPose / Ultra), 1 = Half Res (Balanced / Gameplay), 2 = Quarter Res (Fast)
    #define HELESTHETIC_GTAO_RES_SCALE 1
#endif

#if HELESTHETIC_GTAO_RES_SCALE == 0
    #define HGTAO_W BUFFER_WIDTH
    #define HGTAO_H BUFFER_HEIGHT
#elif HELESTHETIC_GTAO_RES_SCALE == 2
    #define HGTAO_W (BUFFER_WIDTH  / 4)
    #define HGTAO_H (BUFFER_HEIGHT / 4)
#else
    #define HGTAO_W (BUFFER_WIDTH  / 2)
    #define HGTAO_H (BUFFER_HEIGHT / 2)
#endif

#define HGTAO_PI      3.14159265359
#define HGTAO_HALF_PI 1.57079632679

#ifndef RESHADE_DEPTH_LINEARIZATION_FAR_PLANE
    #define RESHADE_DEPTH_LINEARIZATION_FAR_PLANE 1000.0
#endif

namespace HelestheticGTAO
{
    // ========================================================================
    //  UI — 1. AO Strength & Look
    // ========================================================================
    uniform float AOIntensity <
        ui_category = "1. AO Strength & Look";
        ui_type = "slider"; ui_min = 0.0; ui_max = 3.0; ui_step = 0.01;
        ui_label = "AO Intensity";
        ui_tooltip = "Overall strength of Ambient Occlusion shadows.";
    > = 1.0;

    uniform float AOPower <
        ui_category = "1. AO Strength & Look";
        ui_type = "slider"; ui_min = 0.5; ui_max = 3.0; ui_step = 0.01;
        ui_label = "AO Contrast (Power)";
        ui_tooltip = "AO shadow contrast curve. Higher values deepen contact crevices while keeping flat surfaces clean.";
    > = 1.25;

    uniform float MultiBounce <
        ui_category = "1. AO Strength & Look";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Multi-Bounce Color (Jimenez)";
        ui_tooltip = "Simulates colored light bounces in crevices to prevent skin and surfaces from turning muddy gray.";
    > = 0.75;

    uniform float HighlightProtection <
        ui_category = "1. AO Strength & Look";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Highlight / Emissive Protection";
        ui_tooltip = "Attenuates AO on bright emissives and sunlit highlights so glowing lights stay clean.";
    > = 0.45;

    uniform float3 AOTint <
        ui_category = "1. AO Strength & Look";
        ui_type = "color";
        ui_label = "Shadow Tint";
        ui_tooltip = "Optional shadow tint color (Black = neutral, dark blue = cool shadows).";
    > = float3(0.0, 0.0, 0.0);

    // ========================================================================
    //  UI — 2. Geometry & Sampling Quality
    // ========================================================================
    uniform float SampleRadius <
        ui_category = "2. Geometry & Quality";
        ui_type = "slider"; ui_min = 0.1; ui_max = 6.0; ui_step = 0.05;
        ui_label = "Sample Radius (Meters)";
        ui_tooltip = "3D world-space occlusion search radius in meters.";
    > = 0.85;

    uniform float MaxScreenRadius <
        ui_category = "2. Geometry & Quality";
        ui_type = "slider"; ui_min = 0.02; ui_max = 0.35; ui_step = 0.005;
        ui_label = "Max Screen Radius";
        ui_tooltip = "Maximum screen-space sampling radius (prevents FPS drops when the camera is very close to objects).";
    > = 0.14;

    uniform int SliceCount <
        ui_category = "2. Geometry & Quality";
        ui_type = "slider"; ui_min = 2; ui_max = 6;
        ui_label = "Slice Directions";
        ui_tooltip = "Number of horizon slice directions per pixel. 2-3 for gameplay, 4-6 for GPose.";
    > = 3;

    uniform int StepsPerDirection <
        ui_category = "2. Geometry & Quality";
        ui_type = "slider"; ui_min = 3; ui_max = 12;
        ui_label = "Steps Per Direction";
        ui_tooltip = "Number of raymarch steps per direction. 5-6 for gameplay, 8-12 for GPose.";
    > = 6;

    uniform float ThinOccluderBias <
        ui_category = "2. Geometry & Quality";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Thin Occluder Falloff (Anti-Halo)";
        ui_tooltip = "Prevents dark halos around thin foreground geometry such as hair, grass, or fences.";
    > = 0.5;

    uniform float NormalBias <
        ui_category = "2. Geometry & Quality";
        ui_type = "slider"; ui_min = 0.0; ui_max = 0.25; ui_step = 0.002;
        ui_label = "Normal Offset Bias";
        ui_tooltip = "Prevents self-occlusion artifacts on flat or sloped surfaces.";
    > = 0.03;

    uniform float FOV <
        ui_category = "2. Geometry & Quality";
        ui_type = "slider"; ui_min = 30.0; ui_max = 110.0; ui_step = 1.0;
        ui_label = "Vertical FOV (Degrees)";
        ui_tooltip = "Approximate vertical FOV of your game (50-65 is typical for RPGs/MMOs).";
    > = 60.0;

    // ========================================================================
    //  UI — 3. Denoise & Distance Fade
    // ========================================================================
    uniform float DenoiseRadius <
        ui_category = "3. Denoise & Distance Fade";
        ui_type = "slider"; ui_min = 0.0; ui_max = 3.0; ui_step = 0.05;
        ui_label = "Bilateral Denoise Radius";
        ui_tooltip = "Smooths sampling noise without blurring object edges (0 = off).";
    > = 1.25;

    uniform float DenoiseEdgeSharpness <
        ui_category = "3. Denoise & Distance Fade";
        ui_type = "slider"; ui_min = 1.0; ui_max = 100.0; ui_step = 1.0;
        ui_label = "Edge Sharpness";
        ui_tooltip = "Depth-edge preservation tightness during bilateral denoising.";
    > = 35.0;

    uniform float FadeOutStart <
        ui_category = "3. Denoise & Distance Fade";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Distance Fade Start";
        ui_tooltip = "Linear depth where AO begins fading out.";
    > = 0.35;

    uniform float FadeOutEnd <
        ui_category = "3. Denoise & Distance Fade";
        ui_type = "slider"; ui_min = 0.05; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Distance Fade End (Sky Cutoff)";
        ui_tooltip = "Linear depth where AO reaches zero so distant fog and sky remain clean.";
    > = 0.92;

    // ========================================================================
    //  UI — 4. Debug
    // ========================================================================
    uniform int DebugView <
        ui_category = "4. Debug";
        ui_type = "combo";
        ui_items = "Normal Output\0AO Only (Grayscale)\0Reconstructed Normals\0Linear Depth\0";
        ui_label = "Debug View";
        ui_tooltip = "Use AO Only or Linear Depth to verify that your game's depth buffer is configured correctly.";
    > = 0;

    // ========================================================================
    //  TEXTURES & SAMPLERS (RG16F: R = AO Visibility, G = Linear Depth)
    // ========================================================================
    texture TexGTAO    { Width = HGTAO_W; Height = HGTAO_H; Format = RG16F; };
    texture TexDenoiseH { Width = HGTAO_W; Height = HGTAO_H; Format = RG16F; };
    texture TexDenoiseV { Width = HGTAO_W; Height = HGTAO_H; Format = RG16F; };

    sampler sGTAO     { Texture = TexGTAO;     AddressU = CLAMP; AddressV = CLAMP; };
    sampler sDenoiseH { Texture = TexDenoiseH; AddressU = CLAMP; AddressV = CLAMP; };
    sampler sDenoiseV { Texture = TexDenoiseV; AddressU = CLAMP; AddressV = CLAMP; };

    // ========================================================================
    //  HELPERS — Space Reconstruction, Noise, Multi-Bounce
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

    // Interleaved Gradient Noise (Jorge Jimenez)
    float IGN(float2 p)
    {
        float3 m = float3(0.06711056, 0.00583715, 52.9829189);
        return frac(m.z * frac(dot(p, m.xy)));
    }

    // Reconstruct 3D view-space position (+X right, +Y up, +Z forward into screen)
    float3 GetViewPos(float2 uv, float linearDepth)
    {
        float z = max(linearDepth * RESHADE_DEPTH_LINEARIZATION_FAR_PLANE, 0.01);
        float tanHalfFov = tan(radians(FOV) * 0.5);
        float2 ndc = uv * 2.0 - 1.0;
        float2 xy = float2(ndc.x * BUFFER_ASPECT_RATIO, -ndc.y) * tanHalfFov * z;
        return float3(xy, z);
    }

    // Edge-preserving 4-tap view-space normal reconstruction (avoids depth-edge halos)
    float3 ReconstructNormal(float2 uv, float centerDepth, float3 centerPos)
    {
        float2 px = ReShade::PixelSize;

        float dL = ReShade::GetLinearizedDepth(uv + float2(-px.x, 0.0));
        float dR = ReShade::GetLinearizedDepth(uv + float2( px.x, 0.0));
        float dU = ReShade::GetLinearizedDepth(uv + float2( 0.0, -px.y)); // screen -Y is up (+Y view)
        float dD = ReShade::GetLinearizedDepth(uv + float2( 0.0,  px.y)); // screen +Y is down (-Y view)

        float3 dPdx = (abs(dL - centerDepth) < abs(dR - centerDepth))
            ? (centerPos - GetViewPos(uv + float2(-px.x, 0.0), dL))
            : (GetViewPos(uv + float2(px.x, 0.0), dR) - centerPos);

        float3 dPdy = (abs(dU - centerDepth) < abs(dD - centerDepth))
            ? (GetViewPos(uv + float2(0.0, -px.y), dU) - centerPos)
            : (centerPos - GetViewPos(uv + float2(0.0, px.y), dD));

        float3 n = normalize(cross(dPdy, dPdx) + 1e-6);

        // Ensure normal always faces the camera
        float3 viewDir = normalize(-centerPos);
        if (dot(n, viewDir) < 0.0)
            n = -n;

        return n;
    }

    // GTAO analytical arc integration (Jimenez et al., SIGGRAPH 2016)
    float IntegrateArc(float h1, float h2, float n)
    {
        float cosN = cos(n);
        float sinN = sin(n);
        float a1 = -cos(2.0 * h1 - n) + cosN + 2.0 * h1 * sinN;
        float a2 = -cos(2.0 * h2 - n) + cosN + 2.0 * h2 * sinN;
        return 0.25 * (a1 + a2);
    }

    // Multi-Bounce Colored AO cubic fit (Jimenez et al., SIGGRAPH 2016)
    float3 MultiBounceAO(float ao, float3 albedo)
    {
        float3 a =  2.0404 * albedo - 0.3324;
        float3 b = -4.7951 * albedo + 0.6417;
        float3 c =  2.7552 * albedo + 0.6903;
        return max(ao.xxx, ((ao * a + b) * ao + c) * ao);
    }

    // ========================================================================
    //  PASS 1 — GROUND-TRUTH AMBIENT OCCLUSION (GTAO)
    // ========================================================================
    float4 PS_GTAO(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float centerDepth = ReShade::GetLinearizedDepth(uv);

        // Early out on sky / beyond fade-out range
        if (centerDepth >= FadeOutEnd || centerDepth >= 0.999)
            return float4(1.0, centerDepth, 0.0, 1.0);

        float3 viewPos = GetViewPos(uv, centerDepth);
        float3 viewDir = normalize(-viewPos);
        float3 normal  = ReconstructNormal(uv, centerDepth, viewPos);

        // Offset slightly along normal to eliminate flat-surface self-occlusion
        float3 originPos = viewPos + normal * (NormalBias * viewPos.z * 0.05);

        // Project world-space SampleRadius into screen-space UV radius
        float tanHalfFov = tan(radians(FOV) * 0.5);
        float screenRadiusY = (SampleRadius / max(viewPos.z * tanHalfFov * 2.0, 0.01));
        screenRadiusY = clamp(screenRadiusY, ReShade::PixelSize.y * 2.0, MaxScreenRadius);
        float2 screenRadius = float2(screenRadiusY / BUFFER_ASPECT_RATIO, screenRadiusY);

        float falloffStart = SampleRadius * 0.55;
        float falloffRange = max(SampleRadius - falloffStart, 0.001);
        float invFalloffRange = rcp(falloffRange);

        // Spatial rotation & step jitter via IGN
        float noiseRot  = IGN(pos.xy);
        float noiseStep = IGN(pos.xy + float2(17.13, 31.71));

        float visibilitySum = 0.0;
        int slices = clamp(SliceCount, 1, 8);
        int steps  = clamp(StepsPerDirection, 1, 16);

        [loop]
        for (int s = 0; s < slices; s++)
        {
            float angle = (float(s) + noiseRot) * (HGTAO_PI / float(slices));
            float2 sliceDirScreen = float2(cos(angle), sin(angle));
            // View-space slice direction (+Y is screen -Y)
            float3 sliceDirView = float3(sliceDirScreen.x, -sliceDirScreen.y, 0.0);

            // Project surface normal onto slice plane defined by (sliceDirView, viewDir)
            float3 orthoDir   = sliceDirView - dot(sliceDirView, viewDir) * viewDir;
            float3 axis       = normalize(cross(orthoDir, viewDir) + 1e-6);
            float3 projNormal = normal - dot(normal, axis) * axis;
            float projLen     = length(projNormal);

            float cosN = clamp(dot(projNormal, viewDir) / max(projLen, 1e-5), -1.0, 1.0);
            float signN = sign(dot(orthoDir, projNormal));
            float nAngle = -signN * acos(cosN);

            // Initialize horizon cosines to the tangent plane of the surface
            float lowHorizonCos1 = cos(nAngle - HGTAO_HALF_PI);
            float lowHorizonCos2 = cos(nAngle + HGTAO_HALF_PI);
            float maxCos1 = lowHorizonCos1;
            float maxCos2 = lowHorizonCos2;

            [loop]
            for (int stepIdx = 0; stepIdx < steps; stepIdx++)
            {
                // Quadratic step distribution: denser near center for sharp contact shadows
                float t = (float(stepIdx) + noiseStep) / float(steps);
                float sampleDist = t * t;
                float2 uvOffset = sliceDirScreen * screenRadius * sampleDist;

                // Positive direction (+dir)
                float2 uv1 = uv + uvOffset;
                if (all(uv1 >= 0.0) && all(uv1 <= 1.0))
                {
                    float d1 = ReShade::GetLinearizedDepth(uv1);
                    float3 p1 = GetViewPos(uv1, d1) - originPos;
                    float len1 = length(p1);
                    float horizonCos1 = dot(p1, viewDir) / max(len1, 1e-5);

                    float falloff1 = saturate((SampleRadius - len1) * invFalloffRange);
                    // Thin-occluder compensation reduces dark halos behind distant geometry
                    float thinAtten1 = lerp(1.0, falloff1, ThinOccluderBias);
                    horizonCos1 = lerp(lowHorizonCos1, horizonCos1, falloff1 * thinAtten1);
                    maxCos1 = max(maxCos1, horizonCos1);
                }

                // Negative direction (-dir)
                float2 uv2 = uv - uvOffset;
                if (all(uv2 >= 0.0) && all(uv2 <= 1.0))
                {
                    float d2 = ReShade::GetLinearizedDepth(uv2);
                    float3 p2 = GetViewPos(uv2, d2) - originPos;
                    float len2 = length(p2);
                    float horizonCos2 = dot(p2, viewDir) / max(len2, 1e-5);

                    float falloff2 = saturate((SampleRadius - len2) * invFalloffRange);
                    float thinAtten2 = lerp(1.0, falloff2, ThinOccluderBias);
                    horizonCos2 = lerp(lowHorizonCos2, horizonCos2, falloff2 * thinAtten2);
                    maxCos2 = max(maxCos2, horizonCos2);
                }
            }

            float h1 = -acos(clamp(maxCos1, -1.0, 1.0));
            float h2 =  acos(clamp(maxCos2, -1.0, 1.0));

            // Clamp horizon angles to surface hemisphere
            h1 = nAngle + max(h1 - nAngle, -HGTAO_HALF_PI);
            h2 = nAngle + min(h2 - nAngle,  HGTAO_HALF_PI);

            visibilitySum += projLen * IntegrateArc(h1, h2, nAngle);
        }

        float ao = saturate(visibilitySum / float(slices));

        // Smooth distance fade-out
        float fade = 1.0 - smoothstep(FadeOutStart, max(FadeOutEnd, FadeOutStart + 0.001), centerDepth);
        ao = lerp(1.0, ao, fade);

        return float4(ao, centerDepth, 0.0, 1.0);
    }

    // ========================================================================
    //  PASS 2 & 3 — SEPARABLE DEPTH-AWARE BILATERAL DENOISE
    // ========================================================================
    float4 BilateralDenoise(sampler s, float2 uv, float2 stepDir)
    {
        float2 center = tex2Dlod(s, float4(uv, 0.0, 0.0)).rg;
        if (DenoiseRadius <= 0.01)
            return float4(center.r, center.g, 0.0, 1.0);

        float centerAO = center.r;
        float centerD  = center.g;

        static const float weights[4] = { 0.30, 0.23, 0.14, 0.06 };
        float sum = centerAO * weights[0];
        float wSum = weights[0];
        float invDepth = rcp(max(centerD, 1e-4));

        [unroll]
        for (int i = 1; i < 4; i++)
        {
            float2 off = stepDir * (float(i) * DenoiseRadius);

            float2 sPos = tex2Dlod(s, float4(uv + off, 0.0, 0.0)).rg;
            float2 sNeg = tex2Dlod(s, float4(uv - off, 0.0, 0.0)).rg;

            float dDiffPos = abs(sPos.g - centerD) * invDepth;
            float dDiffNeg = abs(sNeg.g - centerD) * invDepth;

            float wPos = weights[i] * exp(-dDiffPos * DenoiseEdgeSharpness);
            float wNeg = weights[i] * exp(-dDiffNeg * DenoiseEdgeSharpness);

            sum  += sPos.r * wPos + sNeg.r * wNeg;
            wSum += wPos + wNeg;
        }

        return float4(sum / max(wSum, 1e-5), centerD, 0.0, 1.0);
    }

    float4 PS_DenoiseH(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        return BilateralDenoise(sGTAO, uv, float2(1.0 / HGTAO_W, 0.0));
    }

    float4 PS_DenoiseV(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        return BilateralDenoise(sDenoiseH, uv, float2(0.0, 1.0 / HGTAO_H));
    }

    // ========================================================================
    //  PASS 4 — BILATERAL UPSAMPLE & COMPOSITE
    // ========================================================================
    float SampleUpsampledAO(float2 uv, float fullDepth)
    {
#if HELESTHETIC_GTAO_RES_SCALE == 0
        return tex2D(sDenoiseV, uv).r;
#else
        // 5-tap depth-aware bilateral upsample to eliminate half/quarter-res silhouette halos
        float2 px = float2(1.0 / HGTAO_W, 1.0 / HGTAO_H);
        float2 c0 = tex2Dlod(sDenoiseV, float4(uv, 0.0, 0.0)).rg;
        float2 c1 = tex2Dlod(sDenoiseV, float4(uv + float2( px.x,  0.0), 0.0, 0.0)).rg;
        float2 c2 = tex2Dlod(sDenoiseV, float4(uv + float2(-px.x,  0.0), 0.0, 0.0)).rg;
        float2 c3 = tex2Dlod(sDenoiseV, float4(uv + float2( 0.0,  px.y), 0.0, 0.0)).rg;
        float2 c4 = tex2Dlod(sDenoiseV, float4(uv + float2( 0.0, -px.y), 0.0, 0.0)).rg;

        float invD = rcp(max(fullDepth, 1e-4));
        float w0 = 0.40 * exp(-abs(c0.g - fullDepth) * invD * DenoiseEdgeSharpness);
        float w1 = 0.15 * exp(-abs(c1.g - fullDepth) * invD * DenoiseEdgeSharpness);
        float w2 = 0.15 * exp(-abs(c2.g - fullDepth) * invD * DenoiseEdgeSharpness);
        float w3 = 0.15 * exp(-abs(c3.g - fullDepth) * invD * DenoiseEdgeSharpness);
        float w4 = 0.15 * exp(-abs(c4.g - fullDepth) * invD * DenoiseEdgeSharpness);

        float wSum = w0 + w1 + w2 + w3 + w4;
        if (wSum < 1e-4)
            return c0.r;

        return (c0.r * w0 + c1.r * w1 + c2.r * w2 + c3.r * w3 + c4.r * w4) / wSum;
#endif
    }

    float4 PS_Composite(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float fullDepth = ReShade::GetLinearizedDepth(uv);

        if (DebugView == 3) // Linear Depth
            return float4(fullDepth.xxx, 1.0);

        if (DebugView == 2) // Reconstructed Normals
        {
            float3 vp = GetViewPos(uv, fullDepth);
            float3 n  = ReconstructNormal(uv, fullDepth, vp);
            return float4(n * 0.5 + 0.5, 1.0);
        }

        float ao = SampleUpsampledAO(uv, fullDepth);
        ao = saturate(pow(max(ao, 0.0), AOPower));
        ao = saturate(1.0 - (1.0 - ao) * AOIntensity);

        if (DebugView == 1) // AO Only
            return float4(ao.xxx, 1.0);

        float3 origSRGB = tex2D(ReShade::BackBuffer, uv).rgb;
        float3 lin = SRGBToLinear(origSRGB);

        // Protect bright emissives / sunlit highlights from getting muddy
        float luma = Luma(lin);
        float hiMask = smoothstep(0.35, 1.15, luma);
        float effAO = lerp(ao, 1.0, hiMask * HighlightProtection);

        // Multi-bounce colored AO approximation
        float3 aoColor = lerp(effAO.xxx, MultiBounceAO(effAO, saturate(lin)), MultiBounce);

        // Optional subtle shadow tint (black = pure neutral AO)
        float3 tintLin = SRGBToLinear(AOTint);
        float3 shaded = lin * aoColor + tintLin * (1.0 - aoColor) * 0.08 * (1.0 - hiMask);

        return float4(saturate(LinearToSRGB(shaded)), 1.0);
    }
}

// ============================================================================
//  TECHNIQUE
// ============================================================================
technique Helesthetic_GTAO <
    ui_label = "Helesthetic GTAO (Ambient Occlusion)";
    ui_tooltip = "Ground-Truth Ambient Occlusion (SIGGRAPH 2016) with Multi-Bounce Color, Edge-Preserving Normals, and Bilateral Denoise.";
>
{
    pass GTAO
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticGTAO::PS_GTAO;
        RenderTarget = HelestheticGTAO::TexGTAO;
    }
    pass DenoiseH
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticGTAO::PS_DenoiseH;
        RenderTarget = HelestheticGTAO::TexDenoiseH;
    }
    pass DenoiseV
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticGTAO::PS_DenoiseV;
        RenderTarget = HelestheticGTAO::TexDenoiseV;
    }
    pass Composite
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticGTAO::PS_Composite;
    }
}
