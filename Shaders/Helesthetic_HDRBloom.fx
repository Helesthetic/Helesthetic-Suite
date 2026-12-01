// ============================================================================
//  Helesthetic_HDRBloom.fx
//  Original HDR Exposure & Depth-Aware Multi-Level Bloom for GShade / ReShade
//
//  Techniques (100% Open Graphics Techniques, Zero External Textures):
//    - True Linear Color Space (IEC 61966-2-1 sRGB <-> Linear)
//    - Analytic Inverse/Forward Reinhard Pseudo-HDR (exact round-trip identity)
//    - Hybrid Mode: Threshold-less HDR Bloom (Threshold = 0) or Selective Bloom
//    - 13-Tap Jimenez Downsample + Partial Karis Average (Anti-Flicker)
//    - 6-Level Pyramid (/2 to /64) + 9-Tap Tent Progressive Upsample
//    - One-Sided Depth-Aware Masking (protects foreground from background bleed)
//    - Interleaved Gradient Noise (IGN) 8-Bit Dithering (anti color-banding)
// ============================================================================

#include "ReShade.fxh"

#ifndef HELESTHETIC_BLOOM_PERF_MODE
    // 0 = High Quality (6 levels: /2 .. /64), 1 = Performance (5 levels: /2 .. /32)
    #define HELESTHETIC_BLOOM_PERF_MODE 0
#endif

#define HHB_W0 (BUFFER_WIDTH  / 2)
#define HHB_H0 (BUFFER_HEIGHT / 2)
#define HHB_W1 (BUFFER_WIDTH  / 4)
#define HHB_H1 (BUFFER_HEIGHT / 4)
#define HHB_W2 (BUFFER_WIDTH  / 8)
#define HHB_H2 (BUFFER_HEIGHT / 8)
#define HHB_W3 (BUFFER_WIDTH  / 16)
#define HHB_H3 (BUFFER_HEIGHT / 16)
#define HHB_W4 (BUFFER_WIDTH  / 32)
#define HHB_H4 (BUFFER_HEIGHT / 32)
#if HELESTHETIC_BLOOM_PERF_MODE == 0
    #define HHB_W5 (BUFFER_WIDTH  / 64)
    #define HHB_H5 (BUFFER_HEIGHT / 64)
#endif

namespace HelestheticHDRBloom
{
    // ========================================================================
    //  UI — HDR Exposure & Dynamic Range
    // ========================================================================
    uniform float Exposure <
        ui_category = "HDR Exposure";
        ui_type = "slider"; ui_min = -3.0; ui_max = 3.0; ui_step = 0.01;
        ui_label = "Exposure Bias (EV)";
        ui_tooltip = "Adjusts overall scene brightness non-destructively in HDR space (in EV stops).";
    > = 0.0;

    uniform float HDRWhitepoint <
        ui_category = "HDR Exposure";
        ui_type = "slider"; ui_min = 0.0; ui_max = 8.0; ui_step = 0.05;
        ui_label = "HDR Whitepoint (Dynamic Range)";
        ui_tooltip = "Controls how strongly highlights expand into pseudo-HDR space (2^N). Values 4.0-6.5 are ideal for organic threshold-less bloom.";
    > = 5.5;

    // ========================================================================
    //  UI — Bloom Core
    // ========================================================================
    uniform float BloomIntensity <
        ui_category = "Bloom Core";
        ui_type = "slider"; ui_min = 0.0; ui_max = 2.0; ui_step = 0.005;
        ui_label = "Bloom Intensity";
        ui_tooltip = "Overall strength of the bloom glow.";
    > = 0.35;

    uniform float BloomRadius <
        ui_category = "Bloom Core";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Bloom Radius (Spread)";
        ui_tooltip = "Controls bloom spread from tight glow (0.0) to wide atmospheric glow (1.0).";
    > = 0.75;

    uniform float FilterScale <
        ui_category = "Bloom Core";
        ui_type = "slider"; ui_min = 0.5; ui_max = 2.0; ui_step = 0.05;
        ui_label = "Softness (Tent Filter Scale)";
        ui_tooltip = "Controls Tent Filter softness during progressive upsampling. Higher values produce a smoother glow.";
    > = 1.0;

    uniform float Threshold <
        ui_category = "Bloom Core";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Threshold (0 = Threshold-less HDR)";
        ui_tooltip = "0.0 = Organic threshold-less HDR bloom. Raise to 0.65-0.85 for selective bloom on bright highlights only.";
    > = 0.0;

    uniform float SoftKnee <
        ui_category = "Bloom Core";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Threshold Soft Knee";
        ui_tooltip = "Smooth transition around the Threshold (only active when Threshold > 0).";
    > = 0.5;

    uniform bool AntiFlicker <
        ui_category = "Bloom Core";
        ui_label = "Anti-Flicker (Karis Average)";
        ui_tooltip = "Eliminates shimmering and flickering on small specular highlights during camera movement.";
    > = true;

    // ========================================================================
    //  UI — Depth Masking (Foreground Protection)
    // ========================================================================
    uniform bool UseDepthMask <
        ui_category = "Depth Masking";
        ui_label = "Enable Depth Masking";
        ui_tooltip = "Prevents bright background light (sky/backlight) from bleeding over foreground subjects. Requires an active depth buffer.";
    > = true;

    uniform float DepthMaskStrength <
        ui_category = "Depth Masking";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Depth Mask Strength";
        ui_tooltip = "Strength of foreground protection against background light bleed.";
    > = 0.55;

    uniform float EdgeLightWrap <
        ui_category = "Depth Masking";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Foreground Light Wrap";
        ui_tooltip = "Allows subtle light wrap around foreground silhouettes for a natural, non-cutout look.";
    > = 0.25;

    // ========================================================================
    //  UI — Color, Blend & Output
    // ========================================================================
    uniform int BlendMode <
        ui_category = "Color & Blend";
        ui_type = "combo";
        ui_items = "HDR Physical (Natural)\0Cinematic Haze (Veiling Glare)\0Soft Screen (Anti-Clipping)\0Orton / Dreamy\0";
        ui_label = "Blend Mode";
        ui_tooltip = "HDR Physical: most natural. Cinematic Haze: soft atmospheric glare. Soft Screen: preserves original contrast. Orton: dreamy photographic glow.";
    > = 0;

    uniform float HazeAmount <
        ui_category = "Color & Blend";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Haze / Glare Lift";
        ui_tooltip = "Controls atmospheric veiling glare character in Cinematic Haze mode.";
    > = 0.5;

    uniform float BloomSaturation <
        ui_category = "Color & Blend";
        ui_type = "slider"; ui_min = 0.0; ui_max = 2.0; ui_step = 0.01;
        ui_label = "Bloom Saturation";
        ui_tooltip = "Adjusts color saturation of the bloom glow.";
    > = 1.0;

    uniform float3 BloomTint <
        ui_category = "Color & Blend";
        ui_type = "color";
        ui_label = "Bloom Tint";
        ui_tooltip = "Color tint applied to the bloom glow (White = neutral).";
    > = float3(1.0, 1.0, 1.0);

    uniform bool EnableDithering <
        ui_category = "Color & Blend";
        ui_label = "8-Bit Dithering (Anti-Banding)";
        ui_tooltip = "Adds subtle Interleaved Gradient Noise to eliminate color banding in dark bloom gradients.";
    > = true;

    uniform int DebugView <
        ui_category = "Debug";
        ui_type = "combo";
        ui_items = "Normal Output\0Bloom Only\0Depth Protection Mask\0";
        ui_label = "Debug View";
    > = 0;

    // ========================================================================
    //  TEXTURES & SAMPLERS (RGBA16F: RGB = HDR Linear Bloom, A = Linear Depth)
    // ========================================================================
    texture TexDown0 { Width = HHB_W0; Height = HHB_H0; Format = RGBA16F; };
    texture TexDown1 { Width = HHB_W1; Height = HHB_H1; Format = RGBA16F; };
    texture TexDown2 { Width = HHB_W2; Height = HHB_H2; Format = RGBA16F; };
    texture TexDown3 { Width = HHB_W3; Height = HHB_H3; Format = RGBA16F; };
    texture TexDown4 { Width = HHB_W4; Height = HHB_H4; Format = RGBA16F; };
#if HELESTHETIC_BLOOM_PERF_MODE == 0
    texture TexDown5 { Width = HHB_W5; Height = HHB_H5; Format = RGBA16F; };
#endif

    sampler sDown0 { Texture = TexDown0; AddressU = CLAMP; AddressV = CLAMP; };
    sampler sDown1 { Texture = TexDown1; AddressU = CLAMP; AddressV = CLAMP; };
    sampler sDown2 { Texture = TexDown2; AddressU = CLAMP; AddressV = CLAMP; };
    sampler sDown3 { Texture = TexDown3; AddressU = CLAMP; AddressV = CLAMP; };
    sampler sDown4 { Texture = TexDown4; AddressU = CLAMP; AddressV = CLAMP; };
#if HELESTHETIC_BLOOM_PERF_MODE == 0
    sampler sDown5 { Texture = TexDown5; AddressU = CLAMP; AddressV = CLAMP; };
    texture TexUp4 { Width = HHB_W4; Height = HHB_H4; Format = RGBA16F; };
    sampler sUp4   { Texture = TexUp4; AddressU = CLAMP; AddressV = CLAMP; };
#endif

    texture TexUp3 { Width = HHB_W3; Height = HHB_H3; Format = RGBA16F; };
    texture TexUp2 { Width = HHB_W2; Height = HHB_H2; Format = RGBA16F; };
    texture TexUp1 { Width = HHB_W1; Height = HHB_H1; Format = RGBA16F; };
    texture TexUp0 { Width = HHB_W0; Height = HHB_H0; Format = RGBA16F; };

    sampler sUp3   { Texture = TexUp3; AddressU = CLAMP; AddressV = CLAMP; };
    sampler sUp2   { Texture = TexUp2; AddressU = CLAMP; AddressV = CLAMP; };
    sampler sUp1   { Texture = TexUp1; AddressU = CLAMP; AddressV = CLAMP; };
    sampler sUp0   { Texture = TexUp0; AddressU = CLAMP; AddressV = CLAMP; };

    // ========================================================================
    //  MATH & COLOR SPACE HELPERS
    // ========================================================================
    float Luma(float3 c)
    {
        return dot(c, float3(0.2126, 0.7152, 0.0722));
    }

    // Exact IEC 61966-2-1 sRGB <-> Linear
    float3 SRGBToLinear(float3 c)
    {
        c = max(c, 0.0);
        return lerp(c / 12.92, pow((c + 0.055) / 1.055, 2.4), step(0.04045, c));
    }

    float SRGBToLinearScalar(float x)
    {
        x = max(x, 0.0);
        return (x <= 0.04045) ? (x / 12.92) : pow((x + 0.055) / 1.055, 2.4);
    }

    float3 LinearToSRGB(float3 c)
    {
        c = max(c, 0.0);
        return lerp(c * 12.92, 1.055 * pow(c, 1.0 / 2.4) - 0.055, step(0.0031308, c));
    }

    // Exact invertible Modified Reinhard SDR <-> Pseudo-HDR
    // At c = 0 -> 0, at c = 1 -> W = exp2(HDRWhitepoint), exact identity when HDRWhitepoint = 0
    float3 LinearSDRToHDR(float3 c, float whitepoint)
    {
        float invW = exp2(-whitepoint);
        float k = 1.0 - invW;
        c = saturate(c);
        return c / max(1.0 - c * k, 1e-4);
    }

    float3 HDRToLinearSDR(float3 c, float whitepoint)
    {
        float invW = exp2(-whitepoint);
        float k = 1.0 - invW;
        c = max(c, 0.0);
        return c / (1.0 + c * k);
    }

    // One-sided depth weight: suppresses light from FARTHER taps bleeding onto CLOSER foreground
    float ComputeDepthWeight(float centerDepth, float tapDepth)
    {
        if (!UseDepthMask || DepthMaskStrength <= 0.0)
            return 1.0;

        float relDiff = max(0.0, (tapDepth - centerDepth) / max(centerDepth, 0.001));
        return exp(-relDiff * DepthMaskStrength * 2.5);
    }

    // Exponential mip weight controlled by BloomRadius
    float GetMipWeight(int level)
    {
        float falloff = lerp(1.35, 0.0, sqrt(saturate(BloomRadius)));
        return exp2(-float(level) * falloff);
    }

    // Interleaved Gradient Noise (Jorge Jimenez) for banding-free 8-bit output
    float IGN(float2 screenPos)
    {
        float3 magic = float3(0.06711056, 0.00583715, 52.9829189);
        return frac(magic.z * frac(dot(screenPos, magic.xy)));
    }

    float KarisWeight(float3 c)
    {
        return 1.0 / (1.0 + Luma(c));
    }

    // ========================================================================
    //  PREFILTER HELPER
    // ========================================================================
    float4 SamplePrefilterTap(float2 uv, float threshLin, float kneeLin, float expMult)
    {
        float3 srgb = tex2Dlod(ReShade::BackBuffer, float4(uv, 0.0, 0.0)).rgb;
        float3 lin  = SRGBToLinear(srgb);

        // Optional soft-knee threshold (inactive when Threshold == 0 -> pure Solaris-style)
        if (Threshold > 0.0)
        {
            float brightness = max(lin.r, max(lin.g, lin.b));
            float soft = clamp(brightness - threshLin + kneeLin, 0.0, 2.0 * kneeLin);
            soft = (soft * soft) / (4.0 * kneeLin + 1e-5);
            float contrib = max(soft, brightness - threshLin) / max(brightness, 1e-5);
            lin *= max(contrib, 0.0);
        }

        float3 hdr = LinearSDRToHDR(lin, HDRWhitepoint) * expMult;
        float depth = UseDepthMask ? ReShade::GetLinearizedDepth(uv) : 1.0;
        return float4(hdr, depth);
    }

    // ========================================================================
    //  13-TAP JIMENEZ DOWNSAMPLE (WITH DEPTH-AWARE WEIGHTING)
    // ========================================================================
    float4 Downsample13(sampler s, float2 uv, float2 ts)
    {
        float4 E = tex2Dlod(s, float4(uv, 0.0, 0.0));
        float centerD = E.w;

        float4 A = tex2Dlod(s, float4(uv + ts * float2(-2.0,  2.0), 0.0, 0.0));
        float4 B = tex2Dlod(s, float4(uv + ts * float2( 0.0,  2.0), 0.0, 0.0));
        float4 C = tex2Dlod(s, float4(uv + ts * float2( 2.0,  2.0), 0.0, 0.0));
        float4 D = tex2Dlod(s, float4(uv + ts * float2(-2.0,  0.0), 0.0, 0.0));
        float4 F = tex2Dlod(s, float4(uv + ts * float2( 2.0,  0.0), 0.0, 0.0));
        float4 G = tex2Dlod(s, float4(uv + ts * float2(-2.0, -2.0), 0.0, 0.0));
        float4 H = tex2Dlod(s, float4(uv + ts * float2( 0.0, -2.0), 0.0, 0.0));
        float4 I = tex2Dlod(s, float4(uv + ts * float2( 2.0, -2.0), 0.0, 0.0));
        float4 J = tex2Dlod(s, float4(uv + ts * float2(-1.0,  1.0), 0.0, 0.0));
        float4 K = tex2Dlod(s, float4(uv + ts * float2( 1.0,  1.0), 0.0, 0.0));
        float4 L = tex2Dlod(s, float4(uv + ts * float2(-1.0, -1.0), 0.0, 0.0));
        float4 M = tex2Dlod(s, float4(uv + ts * float2( 1.0, -1.0), 0.0, 0.0));

        float wE = 0.125;
        float wA = 0.03125 * ComputeDepthWeight(centerD, A.w);
        float wC = 0.03125 * ComputeDepthWeight(centerD, C.w);
        float wG = 0.03125 * ComputeDepthWeight(centerD, G.w);
        float wI = 0.03125 * ComputeDepthWeight(centerD, I.w);

        float wB = 0.0625  * ComputeDepthWeight(centerD, B.w);
        float wD = 0.0625  * ComputeDepthWeight(centerD, D.w);
        float wF = 0.0625  * ComputeDepthWeight(centerD, F.w);
        float wH = 0.0625  * ComputeDepthWeight(centerD, H.w);

        float wJ = 0.125   * ComputeDepthWeight(centerD, J.w);
        float wK = 0.125   * ComputeDepthWeight(centerD, K.w);
        float wL = 0.125   * ComputeDepthWeight(centerD, L.w);
        float wM = 0.125   * ComputeDepthWeight(centerD, M.w);

        float wSum = wE + wA + wC + wG + wI + wB + wD + wF + wH + wJ + wK + wL + wM;
        float4 acc = E * wE
                   + A * wA + C * wC + G * wG + I * wI
                   + B * wB + D * wD + F * wF + H * wH
                   + J * wJ + K * wK + L * wL + M * wM;

        return acc / max(wSum, 1e-5);
    }

    // ========================================================================
    //  9-TAP TENT FILTER UPSAMPLE (WITH DEPTH-AWARE WEIGHTING)
    // ========================================================================
    float4 UpsampleTent9(sampler s, float2 uv, float2 ts, float radius)
    {
        float2 d = ts * radius;

        float4 c4 = tex2Dlod(s, float4(uv, 0.0, 0.0));
        float centerD = c4.w;

        float4 c0 = tex2Dlod(s, float4(uv + float2(-d.x,  d.y), 0.0, 0.0));
        float4 c1 = tex2Dlod(s, float4(uv + float2( 0.0,  d.y), 0.0, 0.0));
        float4 c2 = tex2Dlod(s, float4(uv + float2( d.x,  d.y), 0.0, 0.0));
        float4 c3 = tex2Dlod(s, float4(uv + float2(-d.x,  0.0), 0.0, 0.0));
        float4 c5 = tex2Dlod(s, float4(uv + float2( d.x,  0.0), 0.0, 0.0));
        float4 c6 = tex2Dlod(s, float4(uv + float2(-d.x, -d.y), 0.0, 0.0));
        float4 c7 = tex2Dlod(s, float4(uv + float2( 0.0, -d.y), 0.0, 0.0));
        float4 c8 = tex2Dlod(s, float4(uv + float2( d.x, -d.y), 0.0, 0.0));

        float w4 = 4.0;
        float w0 = 1.0 * ComputeDepthWeight(centerD, c0.w);
        float w1 = 2.0 * ComputeDepthWeight(centerD, c1.w);
        float w2 = 1.0 * ComputeDepthWeight(centerD, c2.w);
        float w3 = 2.0 * ComputeDepthWeight(centerD, c3.w);
        float w5 = 2.0 * ComputeDepthWeight(centerD, c5.w);
        float w6 = 1.0 * ComputeDepthWeight(centerD, c6.w);
        float w7 = 2.0 * ComputeDepthWeight(centerD, c7.w);
        float w8 = 1.0 * ComputeDepthWeight(centerD, c8.w);

        float wSum = w0 + w1 + w2 + w3 + w4 + w5 + w6 + w7 + w8;
        float4 acc = c0 * w0 + c1 * w1 + c2 * w2
                   + c3 * w3 + c4 * w4 + c5 * w5
                   + c6 * w6 + c7 * w7 + c8 * w8;

        return acc / max(wSum, 1e-5);
    }

    // ========================================================================
    //  PASS 1 — PREFILTER (13-Tap + Partial Karis Average + Depth)
    // ========================================================================
    float4 PS_Prefilter(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float2 ts = ReShade::PixelSize;
        float threshLin = SRGBToLinearScalar(Threshold);
        float kneeLin   = threshLin * SoftKnee;
        float expMult   = exp2(Exposure);

        float4 A = SamplePrefilterTap(uv + ts * float2(-2.0,  2.0), threshLin, kneeLin, expMult);
        float4 B = SamplePrefilterTap(uv + ts * float2( 0.0,  2.0), threshLin, kneeLin, expMult);
        float4 C = SamplePrefilterTap(uv + ts * float2( 2.0,  2.0), threshLin, kneeLin, expMult);
        float4 D = SamplePrefilterTap(uv + ts * float2(-2.0,  0.0), threshLin, kneeLin, expMult);
        float4 E = SamplePrefilterTap(uv,                           threshLin, kneeLin, expMult);
        float4 F = SamplePrefilterTap(uv + ts * float2( 2.0,  0.0), threshLin, kneeLin, expMult);
        float4 G = SamplePrefilterTap(uv + ts * float2(-2.0, -2.0), threshLin, kneeLin, expMult);
        float4 H = SamplePrefilterTap(uv + ts * float2( 0.0, -2.0), threshLin, kneeLin, expMult);
        float4 I = SamplePrefilterTap(uv + ts * float2( 2.0, -2.0), threshLin, kneeLin, expMult);
        float4 J = SamplePrefilterTap(uv + ts * float2(-1.0,  1.0), threshLin, kneeLin, expMult);
        float4 K = SamplePrefilterTap(uv + ts * float2( 1.0,  1.0), threshLin, kneeLin, expMult);
        float4 L = SamplePrefilterTap(uv + ts * float2(-1.0, -1.0), threshLin, kneeLin, expMult);
        float4 M = SamplePrefilterTap(uv + ts * float2( 1.0, -1.0), threshLin, kneeLin, expMult);

        float3 color;
        if (AntiFlicker)
        {
            float3 g0 = (J.rgb + K.rgb + L.rgb + M.rgb) * 0.25;
            float3 g1 = (A.rgb + B.rgb + D.rgb + E.rgb) * 0.25;
            float3 g2 = (B.rgb + C.rgb + E.rgb + F.rgb) * 0.25;
            float3 g3 = (D.rgb + E.rgb + G.rgb + H.rgb) * 0.25;
            float3 g4 = (E.rgb + F.rgb + H.rgb + I.rgb) * 0.25;

            float kw0 = KarisWeight(g0) * 0.5;
            float kw1 = KarisWeight(g1) * 0.125;
            float kw2 = KarisWeight(g2) * 0.125;
            float kw3 = KarisWeight(g3) * 0.125;
            float kw4 = KarisWeight(g4) * 0.125;

            float kwSum = kw0 + kw1 + kw2 + kw3 + kw4;
            color = (g0 * kw0 + g1 * kw1 + g2 * kw2 + g3 * kw3 + g4 * kw4) / max(kwSum, 1e-5);
        }
        else
        {
            color  = E.rgb * 0.125;
            color += (A.rgb + C.rgb + G.rgb + I.rgb) * 0.03125;
            color += (B.rgb + D.rgb + F.rgb + H.rgb) * 0.0625;
            color += (J.rgb + K.rgb + L.rgb + M.rgb) * 0.125;
        }

        // Conservative foreground-biased depth average for mip 0
        float depth = min(E.w, (J.w + K.w + L.w + M.w) * 0.25);
        return float4(max(color, 0.0), depth);
    }

    // ========================================================================
    //  DOWNSAMPLE PASSES
    // ========================================================================
    float4 PS_Down1(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target { return Downsample13(sDown0, uv, float2(1.0 / HHB_W0, 1.0 / HHB_H0)); }
    float4 PS_Down2(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target { return Downsample13(sDown1, uv, float2(1.0 / HHB_W1, 1.0 / HHB_H1)); }
    float4 PS_Down3(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target { return Downsample13(sDown2, uv, float2(1.0 / HHB_W2, 1.0 / HHB_H2)); }
    float4 PS_Down4(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target { return Downsample13(sDown3, uv, float2(1.0 / HHB_W3, 1.0 / HHB_H3)); }
#if HELESTHETIC_BLOOM_PERF_MODE == 0
    float4 PS_Down5(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target { return Downsample13(sDown4, uv, float2(1.0 / HHB_W4, 1.0 / HHB_H4)); }
#endif

    // ========================================================================
    //  PROGRESSIVE UPSAMPLE PASSES
    // ========================================================================
#if HELESTHETIC_BLOOM_PERF_MODE == 0
    float4 PS_Up4(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float4 up   = UpsampleTent9(sDown5, uv, float2(1.0 / HHB_W5, 1.0 / HHB_H5), FilterScale);
        float4 curr = tex2Dlod(sDown4, float4(uv, 0.0, 0.0));
        float wUp   = GetMipWeight(5);
        float wCurr = GetMipWeight(4);
        return float4(up.rgb * wUp + curr.rgb * wCurr, lerp(curr.w, up.w, 0.5));
    }

    float4 PS_Up3(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float4 up   = UpsampleTent9(sUp4, uv, float2(1.0 / HHB_W4, 1.0 / HHB_H4), FilterScale);
        float4 curr = tex2Dlod(sDown3, float4(uv, 0.0, 0.0));
        return float4(up.rgb + curr.rgb * GetMipWeight(3), lerp(curr.w, up.w, 0.5));
    }
#else
    float4 PS_Up3(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float4 up   = UpsampleTent9(sDown4, uv, float2(1.0 / HHB_W4, 1.0 / HHB_H4), FilterScale);
        float4 curr = tex2Dlod(sDown3, float4(uv, 0.0, 0.0));
        return float4(up.rgb * GetMipWeight(4) + curr.rgb * GetMipWeight(3), lerp(curr.w, up.w, 0.5));
    }
#endif

    float4 PS_Up2(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float4 up   = UpsampleTent9(sUp3, uv, float2(1.0 / HHB_W3, 1.0 / HHB_H3), FilterScale);
        float4 curr = tex2Dlod(sDown2, float4(uv, 0.0, 0.0));
        return float4(up.rgb + curr.rgb * GetMipWeight(2), lerp(curr.w, up.w, 0.5));
    }

    float4 PS_Up1(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float4 up   = UpsampleTent9(sUp2, uv, float2(1.0 / HHB_W2, 1.0 / HHB_H2), FilterScale);
        float4 curr = tex2Dlod(sDown1, float4(uv, 0.0, 0.0));
        return float4(up.rgb + curr.rgb * GetMipWeight(1), lerp(curr.w, up.w, 0.5));
    }

    float4 PS_Up0(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float4 up   = UpsampleTent9(sUp1, uv, float2(1.0 / HHB_W1, 1.0 / HHB_H1), FilterScale);
        float4 curr = tex2Dlod(sDown0, float4(uv, 0.0, 0.0));
        return float4(up.rgb + curr.rgb * GetMipWeight(0), lerp(curr.w, up.w, 0.5));
    }

    // ========================================================================
    //  FINAL COMPOSITE
    // ========================================================================
    float4 PS_Composite(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float4 bloomSample = UpsampleTent9(sUp0, uv, float2(1.0 / HHB_W0, 1.0 / HHB_H0), FilterScale * 0.5);

        // Normalize total mip weight so BloomRadius doesn't shift overall brightness
        float weightSum = GetMipWeight(0) + GetMipWeight(1) + GetMipWeight(2) + GetMipWeight(3) + GetMipWeight(4);
#if HELESTHETIC_BLOOM_PERF_MODE == 0
        weightSum += GetMipWeight(5);
#endif
        float3 bloomHDR = bloomSample.rgb / max(weightSum, 1e-5);

        // Final full-res depth protection mask
        float depthMask = 1.0;
        if (UseDepthMask && DepthMaskStrength > 0.0)
        {
            float sceneDepth = ReShade::GetLinearizedDepth(uv);
            float rawMask = ComputeDepthWeight(sceneDepth, bloomSample.w);
            depthMask = lerp(rawMask, 1.0, EdgeLightWrap);
            bloomHDR *= depthMask;
        }

        if (DebugView == 2)
        {
            return float4(depthMask.xxx, 1.0);
        }

        // Visual normalization across HDRWhitepoint so BloomIntensity stays predictable
        bloomHDR *= exp2(-HDRWhitepoint * 0.25);

        // Saturation & Tint in linear space
        float bLuma = Luma(bloomHDR);
        bloomHDR = max(lerp(bLuma.xxx, bloomHDR, BloomSaturation), 0.0);
        bloomHDR *= SRGBToLinear(BloomTint);

        if (DebugView == 1)
        {
            float3 dbg = LinearToSRGB(HDRToLinearSDR(bloomHDR * BloomIntensity, HDRWhitepoint));
            return float4(saturate(dbg), 1.0);
        }

        // Convert base scene to HDR Linear and apply Exposure
        float3 sceneSRGB = tex2D(ReShade::BackBuffer, uv).rgb;
        float3 sceneLin  = SRGBToLinear(sceneSRGB);
        float3 sceneHDR  = LinearSDRToHDR(sceneLin, HDRWhitepoint) * exp2(Exposure);

        float3 finalLin;
        float effInt = BloomIntensity * BloomIntensity;

        if (BlendMode == 0) // HDR Physical (Natural)
        {
            float3 combinedHDR = lerp(sceneHDR, bloomHDR, saturate(effInt * 0.35)) + bloomHDR * effInt * 0.65;
            finalLin = HDRToLinearSDR(combinedHDR, HDRWhitepoint);
        }
        else if (BlendMode == 1) // Cinematic Haze (Veiling Glare)
        {
            float3 glareWeight = lerp(sceneHDR, 0.15, HazeAmount * 0.65 + 0.35);
            float3 combinedHDR = sceneHDR + glareWeight * bloomHDR * effInt * 2.2;
            finalLin = HDRToLinearSDR(combinedHDR, HDRWhitepoint);
        }
        else if (BlendMode == 2) // Soft Screen (Anti-Clipping)
        {
            float3 baseSDR  = HDRToLinearSDR(sceneHDR, HDRWhitepoint);
            float3 bloomSDR = HDRToLinearSDR(bloomHDR * BloomIntensity, HDRWhitepoint);
            finalLin = 1.0 - (1.0 - saturate(baseSDR)) * exp(-bloomSDR * 1.5);
        }
        else // Orton / Dreamy (Photographic Soft-Light)
        {
            float3 baseSDR  = HDRToLinearSDR(sceneHDR, HDRWhitepoint);
            float3 bloomSDR = HDRToLinearSDR(bloomHDR, HDRWhitepoint);
            float3 orton = (1.0 - 2.0 * baseSDR) * bloomSDR * bloomSDR + 2.0 * baseSDR * bloomSDR;
            finalLin = lerp(baseSDR, orton, saturate(effInt));
        }

        float3 outSRGB = LinearToSRGB(finalLin);

        // 8-bit Interleaved Gradient Noise dithering to eliminate banding
        if (EnableDithering)
        {
            float dither = (IGN(pos.xy) - 0.5) * (1.0 / 255.0);
            outSRGB += dither;
        }

        return float4(saturate(outSRGB), 1.0);
    }
}

// ============================================================================
//  TECHNIQUE
// ============================================================================
technique Helesthetic_HDRBloom <
    ui_label = "Helesthetic HDR Bloom";
    ui_tooltip = "Original HDR Exposure & Threshold-less/Hybrid Multi-Level Bloom with Depth Masking, Karis Anti-Flicker, and IGN Dithering.";
>
{
    pass Prefilter
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticHDRBloom::PS_Prefilter;
        RenderTarget = HelestheticHDRBloom::TexDown0;
    }
    pass Down1
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticHDRBloom::PS_Down1;
        RenderTarget = HelestheticHDRBloom::TexDown1;
    }
    pass Down2
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticHDRBloom::PS_Down2;
        RenderTarget = HelestheticHDRBloom::TexDown2;
    }
    pass Down3
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticHDRBloom::PS_Down3;
        RenderTarget = HelestheticHDRBloom::TexDown3;
    }
    pass Down4
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticHDRBloom::PS_Down4;
        RenderTarget = HelestheticHDRBloom::TexDown4;
    }
#if HELESTHETIC_BLOOM_PERF_MODE == 0
    pass Down5
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticHDRBloom::PS_Down5;
        RenderTarget = HelestheticHDRBloom::TexDown5;
    }
    pass Up4
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticHDRBloom::PS_Up4;
        RenderTarget = HelestheticHDRBloom::TexUp4;
    }
#endif
    pass Up3
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticHDRBloom::PS_Up3;
        RenderTarget = HelestheticHDRBloom::TexUp3;
    }
    pass Up2
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticHDRBloom::PS_Up2;
        RenderTarget = HelestheticHDRBloom::TexUp2;
    }
    pass Up1
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticHDRBloom::PS_Up1;
        RenderTarget = HelestheticHDRBloom::TexUp1;
    }
    pass Up0
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticHDRBloom::PS_Up0;
        RenderTarget = HelestheticHDRBloom::TexUp0;
    }
    pass Composite
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticHDRBloom::PS_Composite;
    }
}
