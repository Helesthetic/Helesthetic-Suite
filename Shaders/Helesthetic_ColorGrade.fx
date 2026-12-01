// ============================================================================
//  Helesthetic_ColorGrade.fx
//  All-in-One Pro Color Grading & Edge-Aware Clarity for GShade / ReShade
//
//  100% Original Open Color Science Pipeline:
//    - True Linear sRGB (IEC 61966-2-1) & Oklab Perceptual Space (Ottosson)
//    - Bradford-style LMS White Balance (Temperature & Tint)
//    - Lightroom-style Exposure, Pivot Contrast, Highlights/Shadows/Whites/Blacks
//    - DaVinci-style 3-Way Color Wheels (Lift / Gamma / Gain)
//    - Half-Res Bilateral Edge-Aware Clarity (anti-halo local contrast)
//    - Oklab Vibrance (skin-tone safe) + Saturation + 6-Band Selective HSL
//    - Filmic Tonemappers: AgX, ACES, Neutral Roll-Off, Soft Film Print
//    - Optical Vignette, Triangular IGN 8-Bit Dithering, & Before/After Split
// ============================================================================

#include "ReShade.fxh"

#define HCG_HALF_W (BUFFER_WIDTH  / 2)
#define HCG_HALF_H (BUFFER_HEIGHT / 2)

namespace HelestheticColorGrade
{
    // ========================================================================
    //  UI — 0. Master & Preview
    // ========================================================================
    uniform float MasterStrength <
        ui_category = "0. Master & Preview";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Overall Grading Strength";
        ui_tooltip = "Controls overall strength of the entire color grade (0.0 = Original, 1.0 = Full).";
    > = 1.0;

    uniform bool EnableSplitScreen <
        ui_category = "0. Master & Preview";
        ui_label = "Before / After Split Screen";
        ui_tooltip = "Left = Original, Right = Graded Output.";
    > = false;

    uniform float SplitPosition <
        ui_category = "0. Master & Preview";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.005;
        ui_label = "Split Line Position";
    > = 0.5;

    // ========================================================================
    //  UI — 1. White Balance & Exposure
    // ========================================================================
    uniform float Temperature <
        ui_category = "1. White Balance & Tone";
        ui_type = "slider"; ui_min = -1.0; ui_max = 1.0; ui_step = 0.005;
        ui_label = "Temperature (Cool <-> Warm)";
        ui_tooltip = "Shifts blue-yellow color balance accurately in LMS cone space.";
    > = 0.0;

    uniform float Tint <
        ui_category = "1. White Balance & Tone";
        ui_type = "slider"; ui_min = -1.0; ui_max = 1.0; ui_step = 0.005;
        ui_label = "Tint (Green <-> Magenta)";
        ui_tooltip = "Shifts green-magenta balance in LMS cone space.";
    > = 0.0;

    uniform float Exposure <
        ui_category = "1. White Balance & Tone";
        ui_type = "slider"; ui_min = -3.0; ui_max = 3.0; ui_step = 0.01;
        ui_label = "Exposure (EV)";
        ui_tooltip = "Linear exposure adjustment in photographic stops (EV).";
    > = 0.0;

    uniform float Contrast <
        ui_category = "1. White Balance & Tone";
        ui_type = "slider"; ui_min = -1.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Contrast (Mid-Gray Pivot)";
        ui_tooltip = "Logarithmic contrast pivoted around 18% middle gray (DaVinci Resolve style).";
    > = 0.0;

    uniform float ContrastPivot <
        ui_category = "1. White Balance & Tone";
        ui_type = "slider"; ui_min = 0.05; ui_max = 0.85; ui_step = 0.01;
        ui_label = "Contrast Pivot";
        ui_tooltip = "Brightness pivot point for Contrast (default 0.435 = ~18% linear gray).";
    > = 0.435;

    uniform float Highlights <
        ui_category = "1. White Balance & Tone";
        ui_type = "slider"; ui_min = -1.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Highlights";
        ui_tooltip = "Recovers or boosts bright areas without disturbing midtones.";
    > = 0.0;

    uniform float Shadows <
        ui_category = "1. White Balance & Tone";
        ui_type = "slider"; ui_min = -1.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Shadows";
        ui_tooltip = "Smoothly lifts or deepens shadow regions.";
    > = 0.0;

    uniform float Whites <
        ui_category = "1. White Balance & Tone";
        ui_type = "slider"; ui_min = -1.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Whites (White Point)";
    > = 0.0;

    uniform float Blacks <
        ui_category = "1. White Balance & Tone";
        ui_type = "slider"; ui_min = -1.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Blacks (Black Point / Matte)";
    > = 0.0;

    // ========================================================================
    //  UI — 2. Local Contrast (Edge-Aware Clarity)
    // ========================================================================
    uniform float Clarity <
        ui_category = "2. Local Contrast (Clarity)";
        ui_type = "slider"; ui_min = -1.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Clarity Strength";
        ui_tooltip = "Enhances edge-aware midtone local contrast (positive = crisp/punchy, negative = dreamy/soft).";
    > = 0.0;

    uniform float ClarityRadius <
        ui_category = "2. Local Contrast (Clarity)";
        ui_type = "slider"; ui_min = 0.5; ui_max = 4.0; ui_step = 0.05;
        ui_label = "Clarity Radius";
        ui_tooltip = "Spatial width of the local contrast filter.";
    > = 1.75;

    uniform float ClarityEdgeProtect <
        ui_category = "2. Local Contrast (Clarity)";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Anti-Halo Edge Protection";
        ui_tooltip = "Higher values more strongly prevent bright/dark halos along high-contrast edges.";
    > = 0.65;

    // ========================================================================
    //  UI — 3. 3-Way Color Wheels (Lift / Gamma / Gain)
    // ========================================================================
    uniform float WheelsStrength <
        ui_category = "3. 3-Way Color Wheels";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Color Wheels Strength";
        ui_tooltip = "Sensitivity multiplier for Lift, Gamma, and Gain.";
    > = 0.35;

    uniform float3 LiftColor <
        ui_category = "3. 3-Way Color Wheels";
        ui_type = "color";
        ui_label = "Lift (Shadows Tint)";
        ui_tooltip = "Mid-gray (0.5, 0.5, 0.5) = Neutral. Shift color to tint shadows.";
    > = float3(0.5, 0.5, 0.5);

    uniform float3 GammaColor <
        ui_category = "3. 3-Way Color Wheels";
        ui_type = "color";
        ui_label = "Gamma (Midtones Tint)";
        ui_tooltip = "Mid-gray (0.5, 0.5, 0.5) = Neutral. Shift color to tint midtones.";
    > = float3(0.5, 0.5, 0.5);

    uniform float3 GainColor <
        ui_category = "3. 3-Way Color Wheels";
        ui_type = "color";
        ui_label = "Gain (Highlights Tint)";
        ui_tooltip = "Mid-gray (0.5, 0.5, 0.5) = Neutral. Shift color to tint highlights.";
    > = float3(0.5, 0.5, 0.5);

    // ========================================================================
    //  UI — 4. Color, Vibrance & Selective HSL
    // ========================================================================
    uniform float Vibrance <
        ui_category = "4. Color & Selective HSL";
        ui_type = "slider"; ui_min = -1.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Vibrance (Skin-Tone Safe)";
        ui_tooltip = "Boosts muted colors while protecting skin tones and already-saturated hues.";
    > = 0.0;

    uniform float Saturation <
        ui_category = "4. Color & Selective HSL";
        ui_type = "slider"; ui_min = -1.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Saturation (Oklab)";
        ui_tooltip = "Perceptually uniform saturation in Oklab space without hue shifting.";
    > = 0.0;

    uniform bool EnableSelectiveHSL <
        ui_category = "4. Color & Selective HSL";
        ui_label = "Enable 6-Band Selective HSL";
        ui_tooltip = "Enables per-color Hue/Saturation/Luminance adjustments (Red, Yellow, Green, Cyan, Blue, Magenta).";
    > = false;

    // Each float3 = (Hue Shift [-1..1], Saturation [-1..1], Luminance [-1..1])
    uniform float3 HSL_Red <
        ui_category = "4. Color & Selective HSL";
        ui_type = "drag"; ui_min = -1.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Red / Skin (Hue, Sat, Lum)";
    > = float3(0.0, 0.0, 0.0);

    uniform float3 HSL_Yellow <
        ui_category = "4. Color & Selective HSL";
        ui_type = "drag"; ui_min = -1.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Yellow / Gold (Hue, Sat, Lum)";
    > = float3(0.0, 0.0, 0.0);

    uniform float3 HSL_Green <
        ui_category = "4. Color & Selective HSL";
        ui_type = "drag"; ui_min = -1.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Green / Foliage (Hue, Sat, Lum)";
    > = float3(0.0, 0.0, 0.0);

    uniform float3 HSL_Cyan <
        ui_category = "4. Color & Selective HSL";
        ui_type = "drag"; ui_min = -1.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Cyan / Water (Hue, Sat, Lum)";
    > = float3(0.0, 0.0, 0.0);

    uniform float3 HSL_Blue <
        ui_category = "4. Color & Selective HSL";
        ui_type = "drag"; ui_min = -1.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Blue / Sky (Hue, Sat, Lum)";
    > = float3(0.0, 0.0, 0.0);

    uniform float3 HSL_Magenta <
        ui_category = "4. Color & Selective HSL";
        ui_type = "drag"; ui_min = -1.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Magenta / Purple (Hue, Sat, Lum)";
    > = float3(0.0, 0.0, 0.0);

    // ========================================================================
    //  UI — 5. Filmic Tonemap, Vignette & Output
    // ========================================================================
    uniform int TonemapMode <
        ui_category = "5. Filmic Tonemap & Finish";
        ui_type = "combo";
        ui_items = "None (Passthrough)\0AgX Filmic (Natural Skin & Highlights)\0ACES Filmic (Punchy Cinema)\0Neutral Highlight Roll-Off\0Soft Film Print (Matte & Smooth)\0";
        ui_label = "Tonemapper";
        ui_tooltip = "Optional cinematic highlight compression curve applied at the end of grading.";
    > = 0;

    uniform float TonemapBlend <
        ui_category = "5. Filmic Tonemap & Finish";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Tonemap Blend";
    > = 1.0;

    uniform float VignetteStrength <
        ui_category = "5. Filmic Tonemap & Finish";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Optical Vignette";
    > = 0.0;

    uniform float VignetteRadius <
        ui_category = "5. Filmic Tonemap & Finish";
        ui_type = "slider"; ui_min = 0.2; ui_max = 1.5; ui_step = 0.01;
        ui_label = "Vignette Radius";
    > = 0.85;

    uniform bool EnableDithering <
        ui_category = "5. Filmic Tonemap & Finish";
        ui_label = "8-Bit Dithering (Anti-Banding)";
    > = true;

    // ========================================================================
    //  TEXTURES & SAMPLERS (Half-Res Bilateral Clarity Buffer)
    // ========================================================================
    // R = blurred perceptual lightness, G = original half-res lightness
    texture TexClarityH { Width = HCG_HALF_W; Height = HCG_HALF_H; Format = RG16F; };
    texture TexClarityV { Width = HCG_HALF_W; Height = HCG_HALF_H; Format = R16F;  };

    sampler sClarityH { Texture = TexClarityH; AddressU = CLAMP; AddressV = CLAMP; };
    sampler sClarityV { Texture = TexClarityV; AddressU = CLAMP; AddressV = CLAMP; };

    // ========================================================================
    //  COLOR SPACE HELPERS (Linear sRGB, Oklab, HSV)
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

    float SafeCbrt(float x)
    {
        return sign(x) * pow(abs(x), 1.0 / 3.0);
    }

    // Björn Ottosson's Oklab (Linear sRGB <-> Oklab)
    float3 LinearSRGBToOklab(float3 c)
    {
        c = max(c, 0.0);
        float l = 0.4122214708 * c.r + 0.5363325363 * c.g + 0.0514459929 * c.b;
        float m = 0.2119034982 * c.r + 0.6806995451 * c.g + 0.1073969566 * c.b;
        float s = 0.0883024619 * c.r + 0.2817188376 * c.g + 0.6299787005 * c.b;

        float l_ = SafeCbrt(l);
        float m_ = SafeCbrt(m);
        float s_ = SafeCbrt(s);

        return float3(
            0.2104542553 * l_ + 0.7936177850 * m_ - 0.0040720468 * s_,
            1.9779984951 * l_ - 2.4285922050 * m_ + 0.4505937099 * s_,
            0.0259040371 * l_ + 0.7827717662 * m_ - 0.8086757660 * s_
        );
    }

    float3 OklabToLinearSRGB(float3 lab)
    {
        float l_ = lab.x + 0.3963377774 * lab.y + 0.2158037573 * lab.z;
        float m_ = lab.x - 0.1055613458 * lab.y - 0.0638541728 * lab.z;
        float s_ = lab.x - 0.0894841775 * lab.y - 1.2914855480 * lab.z;

        float l = l_ * l_ * l_;
        float m = m_ * m_ * m_;
        float s = s_ * s_ * s_;

        return max(float3(
             4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s,
            -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s,
            -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s
        ), 0.0);
    }

    // Fast perceptual lightness proxy for Clarity pass
    float GetPerceptualL(float3 srgb)
    {
        float linY = Luma(SRGBToLinear(srgb));
        return pow(max(linY, 0.0), 1.0 / 3.0);
    }

    // RGB <-> HSV (for smooth 6-band Selective HSL)
    float3 RGBToHSV(float3 c)
    {
        float4 K = float4(0.0, -1.0 / 3.0, 2.0 / 3.0, -1.0);
        float4 p = lerp(float4(c.bg, K.wz), float4(c.gb, K.xy), step(c.b, c.g));
        float4 q = lerp(float4(p.xyw, c.r), float4(c.r, p.yzx), step(p.x, c.r));
        float d = q.x - min(q.w, q.y);
        float e = 1.0e-5;
        return float3(abs(q.z + (q.w - q.y) / (6.0 * d + e)), d / (q.x + e), q.x);
    }

    float3 HSVToRGB(float3 c)
    {
        float4 K = float4(1.0, 2.0 / 3.0, 1.0 / 3.0, 3.0);
        float3 p = abs(frac(c.xxx + K.xyz) * 6.0 - K.www);
        return c.z * lerp(K.xxx, saturate(p - K.xxx), c.y);
    }

    // Smooth circular hue weight centered at targetHue (in [0, 1]), width = 1/6
    float HueBandWeight(float h, float center)
    {
        float d = abs(h - center);
        d = min(d, 1.0 - d);
        return smoothstep(1.0 / 6.0, 0.0, d);
    }

    // ========================================================================
    //  WHITE BALANCE (LMS CHROMATIC ADAPTATION)
    // ========================================================================
    float3 ApplyWhiteBalance(float3 lin, float temp, float tint)
    {
        if (abs(temp) < 1e-4 && abs(tint) < 1e-4)
            return lin;

        // Linear sRGB -> LMS (CAT02 / Bradford-like)
        float3x3 RGB2LMS = float3x3(
            0.3904725, 0.54990437, 0.00890159,
            0.07092586, 0.96310739, 0.00135809,
            0.02314268, 0.12801221, 0.93605194
        );
        float3x3 LMS2RGB = float3x3(
             2.85831110, -1.62870796, -0.02481869,
            -0.21043477,  1.15841493,  0.00032046,
            -0.04188950, -0.11815433,  1.06888657
        );

        float3 lms = mul(RGB2LMS, lin);
        float t = temp * 0.28;
        float g = tint * 0.25;

        // Preserve overall luminance while shifting opponent axes
        float3 scale = float3(
            exp2( t + g * 0.5),
            exp2(-g),
            exp2(-t + g * 0.5)
        );
        lms *= scale;
        return max(mul(LMS2RGB, lms), 0.0);
    }

    // ========================================================================
    //  FILMIC TONEMAPPERS (Public Open Algorithms)
    // ========================================================================
    // AgX analytical approximation (Troy Sobotka / Benjamin Wrensch)
    float3 TonemapAgX(float3 val)
    {
        const float3x3 agx_mat = float3x3(
            0.842479062253094, 0.0423282422610123, 0.0423756549057051,
            0.0784335999999992, 0.878468636469772, 0.0784336,
            0.0792237451477643, 0.0791661274605434, 0.879142973793104
        );
        const float3x3 agx_mat_inv = float3x3(
             1.19687900512017,  -0.0528968517574562, -0.0529716355144438,
            -0.0980208811401368, 1.15190312990417,   -0.0980434501171241,
            -0.0990297440797205,-0.0989611768448433,  1.15107367264116
        );

        val = max(val, 1e-6);
        val = mul(val, agx_mat);

        // Log2 encoding [-12.47393 .. 4.026069]
        const float minEv = -12.47393;
        const float maxEv =   4.026069;
        val = clamp(log2(max(val, 1e-6)), minEv, maxEv);
        val = (val - minEv) / (maxEv - minEv);

        // 6th-order sigmoid polynomial
        float3 x2 = val * val;
        float3 x4 = x2 * x2;
        val = + 15.5     * x4 * x2
              - 40.14    * x4 * val
              + 31.96    * x4
              - 6.868    * x2 * val
              + 0.4298   * x2
              + 0.1191   * val
              - 0.00232;

        val = mul(val, agx_mat_inv);
        return pow(saturate(val), 2.2); // back to linear sRGB
    }

    // ACES Filmic (Krzysztof Narkowicz)
    float3 TonemapACES(float3 x)
    {
        x *= 0.6; // exposure normalization for SDR input
        float a = 2.51;
        float b = 0.03;
        float c = 2.43;
        float d = 0.59;
        float e = 0.14;
        return saturate((x * (a * x + b)) / (x * (c * x + d) + e));
    }

    // Neutral Highlight Roll-Off (Khronos PBR Neutral-inspired)
    float3 TonemapNeutral(float3 color)
    {
        float startCompression = 0.8 - 0.04;
        float desaturation = 0.15;

        float x = min(color.r, min(color.g, color.b));
        float offset = x < 0.08 ? x - 6.25 * x * x : 0.04;
        color -= offset;

        float peak = max(color.r, max(color.g, color.b));
        if (peak < startCompression)
            return max(color, 0.0);

        float d = 1.0 - startCompression;
        float newPeak = 1.0 - d * d / (peak + d - startCompression);
        color *= newPeak / peak;

        float g = 1.0 - 1.0 / (desaturation * (peak - newPeak) + 1.0);
        return lerp(color, newPeak.xxx, g);
    }

    // Soft Film Print (Gentle S-curve + subtle matte toe)
    float3 TonemapSoftPrint(float3 x)
    {
        x = max(x, 0.0);
        float3 toe = x + 0.012 * exp(-x * 8.0);
        return toe / (toe + 0.65) * 1.62;
    }

    // Triangular Interleaved Gradient Noise for 8-bit anti-banding
    float IGN(float2 p)
    {
        float3 m = float3(0.06711056, 0.00583715, 52.9829189);
        return frac(m.z * frac(dot(p, m.xy)));
    }

    // ========================================================================
    //  PASS 1 & 2 — HALF-RES BILATERAL EDGE-AWARE CLARITY
    // ========================================================================
    float4 PS_ClarityH(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if (abs(Clarity) < 1e-4)
            return float4(0.0, 0.0, 0.0, 1.0);

        float centerL = GetPerceptualL(tex2Dlod(ReShade::BackBuffer, float4(uv, 0.0, 0.0)).rgb);
        float2 stepUV = float2(ReShade::PixelSize.x * 2.0 * ClarityRadius, 0.0);

        static const float gauss[5] = { 0.227027, 0.194595, 0.121622, 0.054054, 0.016216 };
        float edgeSigma = lerp(0.5, 18.0, ClarityEdgeProtect * ClarityEdgeProtect);

        float sum = centerL * gauss[0];
        float wSum = gauss[0];

        [unroll]
        for (int i = 1; i < 5; i++)
        {
            float lPos = GetPerceptualL(tex2Dlod(ReShade::BackBuffer, float4(uv + stepUV * i, 0.0, 0.0)).rgb);
            float lNeg = GetPerceptualL(tex2Dlod(ReShade::BackBuffer, float4(uv - stepUV * i, 0.0, 0.0)).rgb);

            float wPos = gauss[i] * exp(-abs(lPos - centerL) * edgeSigma);
            float wNeg = gauss[i] * exp(-abs(lNeg - centerL) * edgeSigma);

            sum  += lPos * wPos + lNeg * wNeg;
            wSum += wPos + wNeg;
        }

        return float4(sum / max(wSum, 1e-5), centerL, 0.0, 1.0);
    }

    float4 PS_ClarityV(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if (abs(Clarity) < 1e-4)
            return float4(0.0, 0.0, 0.0, 1.0);

        float2 centerSample = tex2Dlod(sClarityH, float4(uv, 0.0, 0.0)).rg;
        float centerBlur = centerSample.r;
        float centerL    = centerSample.g;

        float2 stepUV = float2(0.0, ReShade::PixelSize.y * 2.0 * ClarityRadius);
        static const float gauss[5] = { 0.227027, 0.194595, 0.121622, 0.054054, 0.016216 };
        float edgeSigma = lerp(0.5, 18.0, ClarityEdgeProtect * ClarityEdgeProtect);

        float sum = centerBlur * gauss[0];
        float wSum = gauss[0];

        [unroll]
        for (int i = 1; i < 5; i++)
        {
            float2 sPos = tex2Dlod(sClarityH, float4(uv + stepUV * i, 0.0, 0.0)).rg;
            float2 sNeg = tex2Dlod(sClarityH, float4(uv - stepUV * i, 0.0, 0.0)).rg;

            float wPos = gauss[i] * exp(-abs(sPos.g - centerL) * edgeSigma);
            float wNeg = gauss[i] * exp(-abs(sNeg.g - centerL) * edgeSigma);

            sum  += sPos.r * wPos + sNeg.r * wNeg;
            wSum += wPos + wNeg;
        }

        return float4(sum / max(wSum, 1e-5), 0.0, 0.0, 1.0);
    }

    // ========================================================================
    //  PASS 3 — MAIN COLOR GRADING PIPELINE
    // ========================================================================
    float4 PS_ColorGrade(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float3 origSRGB = tex2D(ReShade::BackBuffer, uv).rgb;

        if (EnableSplitScreen)
        {
            if (abs(uv.x - SplitPosition) < ReShade::PixelSize.x * 1.5)
                return float4(1.0, 1.0, 1.0, 1.0);
            if (uv.x < SplitPosition)
                return float4(origSRGB, 1.0);
        }

        if (MasterStrength <= 0.0)
            return float4(origSRGB, 1.0);

        float3 c = SRGBToLinear(origSRGB);

        // 1. White Balance (LMS)
        c = ApplyWhiteBalance(c, Temperature, Tint);

        // 2. Exposure (Linear EV)
        if (abs(Exposure) > 1e-4)
            c *= exp2(Exposure);

        // 3. Pivot Contrast (Log-like power curve around middle gray)
        if (abs(Contrast) > 1e-4)
        {
            float pivotLin = pow(ContrastPivot, 2.2);
            float slope = exp2(Contrast * 1.15);
            c = pivotLin * pow(max(c / max(pivotLin, 1e-4), 1e-6), slope);
        }

        // 4. Highlights / Shadows / Whites / Blacks (smooth luminance-based)
        if (abs(Highlights) > 1e-4 || abs(Shadows) > 1e-4 || abs(Whites) > 1e-4 || abs(Blacks) > 1e-4)
        {
            float y = Luma(c);
            float p = pow(saturate(y), 1.0 / 2.2); // perceptual tone position [0..1]

            float shadowMask    = (1.0 - smoothstep(0.0, 0.65, p)) * smoothstep(0.0, 0.08, p);
            float highlightMask = smoothstep(0.35, 1.0, p);
            float blackMask     = 1.0 - smoothstep(0.0, 0.28, p);
            float whiteMask     = smoothstep(0.65, 1.0, p);

            float gainEV = Shadows * 0.85 * shadowMask
                         + Highlights * 0.85 * highlightMask
                         + Whites * 0.55 * whiteMask;

            c *= exp2(gainEV);

            // Black point lift (matte) or crush
            c = max(c + (Blacks * 0.045) * blackMask, 0.0);
        }

        // 5. 3-Way Color Wheels (Lift / Gamma / Gain)
        if (WheelsStrength > 1e-4)
        {
            float3 lift  = (LiftColor  - 0.5) * (0.25 * WheelsStrength);
            float3 gamma = (GammaColor - 0.5) * (0.85 * WheelsStrength);
            float3 gain  = (GainColor  - 0.5) * (0.85 * WheelsStrength);

            // Apply Gain (highlights), Lift (shadows), and Gamma (midtones)
            c = max(c * (1.0 + gain) + lift * (1.0 - saturate(c)), 0.0);
            c = pow(max(c, 1e-6), 1.0 / max(1.0 + gamma, 0.25));
        }

        // 6. Edge-Aware Clarity + Oklab Vibrance & Saturation
        if (abs(Clarity) > 1e-4 || abs(Vibrance) > 1e-4 || abs(Saturation) > 1e-4)
        {
            float3 lab = LinearSRGBToOklab(c);

            // Edge-aware local contrast on Oklab Lightness (zero-mean detail from original L, preserves hue & saturation)
            if (abs(Clarity) > 1e-4)
            {
                float origL = GetPerceptualL(origSRGB);
                float blurredL = tex2D(sClarityV, uv).r;
                float detail = origL - blurredL;

                // Protect deep shadows and extreme highlights from clipping
                float midWeight = smoothstep(0.02, 0.22, lab.x) * (1.0 - smoothstep(0.78, 0.98, lab.x));
                lab.x = saturate(lab.x + detail * Clarity * 1.15 * midWeight);
            }

            // Oklab Chroma (Vibrance & Saturation)
            float chroma = length(lab.yz);
            float satMult = 1.0 + Saturation;

            if (abs(Vibrance) > 1e-4)
            {
                // Reduce vibrance boost on already-saturated colors and warm skin-tone hue sector
                float satHeadroom = 1.0 - saturate(chroma * 4.5);
                float hueAngle = atan2(lab.z, lab.y); // radians; skin tones sit around +0.5 .. +1.2 rad
                float skinMask = exp(-pow((hueAngle - 0.82) / 0.45, 2.0));
                float vibWeight = satHeadroom * (1.0 - skinMask * 0.55);
                satMult *= (1.0 + Vibrance * 0.85 * vibWeight);
            }

            lab.yz *= max(satMult, 0.0);
            c = OklabToLinearSRGB(lab);
        }

        // 7. 6-Band Selective HSL (Lightroom-style)
        if (EnableSelectiveHSL)
        {
            float3 srgbTemp = LinearToSRGB(saturate(c));
            float3 hsv = RGBToHSV(srgbTemp);

            float wR = HueBandWeight(hsv.x, 0.0 / 6.0);
            float wY = HueBandWeight(hsv.x, 1.0 / 6.0);
            float wG = HueBandWeight(hsv.x, 2.0 / 6.0);
            float wC = HueBandWeight(hsv.x, 3.0 / 6.0);
            float wB = HueBandWeight(hsv.x, 4.0 / 6.0);
            float wM = HueBandWeight(hsv.x, 5.0 / 6.0);

            float3 delta = wR * HSL_Red
                         + wY * HSL_Yellow
                         + wG * HSL_Green
                         + wC * HSL_Cyan
                         + wB * HSL_Blue
                         + wM * HSL_Magenta;

            // Only affect colored pixels (avoid shifting neutral grays)
            float chromaMask = smoothstep(0.03, 0.18, hsv.y);
            hsv.x = frac(hsv.x + delta.x * (1.0 / 12.0) * chromaMask);
            hsv.y = saturate(hsv.y * (1.0 + delta.y * chromaMask));
            hsv.z = saturate(hsv.z * exp2(delta.z * 0.5 * chromaMask));

            c = SRGBToLinear(HSVToRGB(hsv));
        }

        // 8. Filmic Tonemapper
        if (TonemapMode > 0 && TonemapBlend > 1e-4)
        {
            float3 tm = c;
            if (TonemapMode == 1)      tm = TonemapAgX(c);
            else if (TonemapMode == 2) tm = TonemapACES(c);
            else if (TonemapMode == 3) tm = TonemapNeutral(c);
            else                       tm = TonemapSoftPrint(c);

            c = lerp(c, tm, TonemapBlend);
        }

        // 9. Optical Cosine-4th Vignette (in linear space)
        if (VignetteStrength > 1e-4)
        {
            float2 d = (uv - 0.5) * float2(BUFFER_ASPECT_RATIO, 1.0);
            float r = length(d) / max(VignetteRadius, 0.01);
            float cos4 = pow(rcp(1.0 + r * r * 0.45), 2.0);
            c *= lerp(1.0, cos4, VignetteStrength);
        }

        float3 outSRGB = LinearToSRGB(saturate(c));
        outSRGB = lerp(origSRGB, outSRGB, MasterStrength);

        // 10. Triangular IGN 8-bit Dithering
        if (EnableDithering)
        {
            float n1 = IGN(pos.xy);
            float n2 = IGN(pos.xy + float2(5.588238, 13.71923));
            float triNoise = (n1 + n2 - 1.0) * (1.0 / 255.0);
            outSRGB += triNoise;
        }

        return float4(saturate(outSRGB), 1.0);
    }
}

// ============================================================================
//  TECHNIQUE
// ============================================================================
technique Helesthetic_ColorGrade <
    ui_label = "Helesthetic Color Grade & Clarity";
    ui_tooltip = "All-in-One Color Grading (LMS WB, Pivot Contrast, 3-Way Wheels, Oklab Vibrance, 6-Band HSL, AgX/ACES Tonemap) + Edge-Aware Clarity.";
>
{
    pass ClarityH
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticColorGrade::PS_ClarityH;
        RenderTarget = HelestheticColorGrade::TexClarityH;
    }
    pass ClarityV
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticColorGrade::PS_ClarityV;
        RenderTarget = HelestheticColorGrade::TexClarityV;
    }
    pass ColorGrade
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticColorGrade::PS_ColorGrade;
    }
}
