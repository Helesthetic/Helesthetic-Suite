// ============================================================================
//  Helesthetic_FinishingSuite.fx
//  All-in-One Finishing Pass: Contrast-Adaptive Sharpen + Spectral CA + Film Grain
//
//  100% Original Open Graphics Pipeline:
//    - Contrast-Adaptive Sharpening (CAS-inspired, ringing/halo-free)
//    - 7-Tap Multi-Spectral Radial Chromatic Aberration (smooth lens dispersion)
//    - Adobe Photoshop-Exact Soft Light Self-Blend (instant contrast & color pop)
//    - Photographic Silver-Halide Film Grain (Gaussian distribution + luma curve)
//    - Single-Pass & Zero External Textures (lightweight & 100% shareable)
// ============================================================================

#include "ReShade.fxh"

uniform int framecount < source = "framecount"; >;

namespace HelestheticFinishing
{
    // ========================================================================
    //  UI — 1. Contrast-Adaptive Sharpening (CAS)
    // ========================================================================
    uniform float SharpenStrength <
        ui_category = "1. Contrast-Adaptive Sharpen";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.5; ui_step = 0.01;
        ui_label = "Sharpen Strength";
        ui_tooltip = "Contrast-adaptive sharpening (AMD CAS style): enhances soft detail without ringing or halos on sharp edges. 0 = off.";
    > = 0.45;

    uniform float SharpenClamp <
        ui_category = "1. Contrast-Adaptive Sharpen";
        ui_type = "slider"; ui_min = 0.01; ui_max = 0.25; ui_step = 0.005;
        ui_label = "Anti-Halo Clamp";
        ui_tooltip = "Clamps maximum per-pixel luminance shift to prevent bright/dark edge outlines.";
    > = 0.065;

    uniform bool SharpenProtectBlur <
        ui_category = "1. Contrast-Adaptive Sharpen";
        ui_label = "Protect Background / Depth Edges";
        ui_tooltip = "Attenuates sharpening along sharp depth silhouettes to prevent edge aliasing.";
    > = false;

    // ========================================================================
    //  UI — 2. Spectral Radial Chromatic Aberration
    // ========================================================================
    uniform float CAStrength <
        ui_category = "2. Spectral Chromatic Aberration";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "CA Strength";
        ui_tooltip = "Strength of optical color dispersion toward screen edges (smooth 7-tap spectral dispersion, no harsh RGB ghosting). 0 = off.";
    > = 0.0;

    uniform float CARadialPower <
        ui_category = "2. Spectral Chromatic Aberration";
        ui_type = "slider"; ui_min = 1.0; ui_max = 4.0; ui_step = 0.1;
        ui_label = "Edge Falloff Curve";
        ui_tooltip = "Higher values confine chromatic aberration to the frame corners while keeping the center 100% sharp.";
    > = 2.2;

    uniform int CASpectrumMode <
        ui_category = "2. Spectral Chromatic Aberration";
        ui_type = "combo";
        ui_items = "Red / Cyan (Standard Lens)\0Purple / Green (Vintage Apochromatic)\0Blue / Yellow (Cool Optical)\0";
        ui_label = "Lens Dispersion Profile";
    > = 0;

    // ========================================================================
    //  UI — 3. Photographic Film Grain
    // ========================================================================
    uniform float GrainStrength <
        ui_category = "3. Photographic Film Grain";
        ui_type = "slider"; ui_min = 0.0; ui_max = 0.5; ui_step = 0.002;
        ui_label = "Grain Intensity";
        ui_tooltip = "Intensity of silver-halide photographic film grain. 0 = off.";
    > = 0.0;

    uniform float GrainSize <
        ui_category = "3. Photographic Film Grain";
        ui_type = "slider"; ui_min = 1.0; ui_max = 3.0; ui_step = 0.1;
        ui_label = "Grain Size (Pixels)";
        ui_tooltip = "Grain particle size (1.0 = fine 35mm ISO 100, 2.0-3.0 = coarse ISO 800-3200).";
    > = 1.2;

    uniform float GrainChroma <
        ui_category = "3. Photographic Film Grain";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Color Dye Grain (Mono <-> Color)";
        ui_tooltip = "0.0 = pure monochrome grain (cleanest), > 0.0 = adds subtle analog color dye variation.";
    > = 0.25;

    uniform float GrainHighlightFade <
        ui_category = "3. Photographic Film Grain";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Highlight Grain Protection";
        ui_tooltip = "Fades grain out smoothly in bright highlights just like real analog film.";
    > = 0.75;

    uniform bool GrainAnimate <
        ui_category = "3. Photographic Film Grain";
        ui_label = "Animate Grain (Temporal)";
        ui_tooltip = "Enable for gameplay/video; disable for a static grain pattern in GPose screenshots.";
    > = true;

    // ========================================================================
    //  UI — 4. Photoshop Soft Light Pop (Self-Blend)
    // ========================================================================
    uniform float SoftLightOpacity <
        ui_category = "4. Photoshop Soft Light Pop";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Soft Light Opacity";
        ui_tooltip = "Exact Adobe Photoshop duplicate-layer Soft Light blend for instant contrast & color pop (1.0 = 100% Photoshop Opacity, 0.0 = off).";
    > = 0.0;

    uniform float SoftLightShadowProtect <
        ui_category = "4. Photoshop Soft Light Pop";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Shadow Protection";
        ui_tooltip = "0.0 = exact Photoshop result. Raise to prevent deep shadows from crushing in dark scenes.";
    > = 0.0;

    uniform float SoftLightHighlightProtect <
        ui_category = "4. Photoshop Soft Light Pop";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Highlight Protection";
        ui_tooltip = "0.0 = exact Photoshop result. Raise to preserve bright highlight detail on sunlit skin or white clothing.";
    > = 0.0;

    uniform float SoftLightChromaControl <
        ui_category = "4. Photoshop Soft Light Pop";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Color Pop Amount";
        ui_tooltip = "1.0 = exact Photoshop RGB Soft Light (full color pop). Lower values keep contrast while reducing extra saturation.";
    > = 1.0;

    // ========================================================================
    //  UI — 5. Preview
    // ========================================================================
    uniform bool EnableSplitScreen <
        ui_category = "5. Preview";
        ui_label = "Before / After Split Screen";
    > = false;

    uniform float SplitPosition <
        ui_category = "5. Preview";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.005;
        ui_label = "Split Position";
    > = 0.5;

    // ========================================================================
    //  HELPERS
    // ========================================================================
    float Luma(float3 c)
    {
        return dot(c, float3(0.2126, 0.7152, 0.0722));
    }

    // Fast high-quality hash (Dave Hoskins)
    float Hash12(float2 p)
    {
        float3 p3 = frac(float3(p.xyx) * 0.1031);
        p3 += dot(p3, p3.yzx + 33.33);
        return frac((p3.x + p3.y) * p3.z);
    }

    // Approximate Gaussian noise in [-1, 1] by summing 3 uniform hashes (Central Limit Theorem)
    float GaussianNoise(float2 p, float seed)
    {
        float n1 = Hash12(p + float2(seed * 17.13, seed * 31.71));
        float n2 = Hash12(p + float2(seed * 47.29 + 11.3, seed * 19.83 + 5.7));
        float n3 = Hash12(p + float2(seed * 73.91 + 23.1, seed * 59.17 + 13.9));
        return ((n1 + n2 + n3) / 3.0) * 2.0 - 1.0;
    }

    // 7-Tap Spectral Radial Chromatic Aberration
    float3 ApplySpectralCA(float2 uv)
    {
        float2 fromCenter = uv - 0.5;
        float dist = length(fromCenter * float2(BUFFER_ASPECT_RATIO, 1.0));
        float falloff = pow(saturate(dist * 1.15), CARadialPower);
        float2 maxShift = fromCenter * (CAStrength * 0.018 * falloff);

        // Skip extra taps in the sharp center of the screen
        if (dot(maxShift, maxShift) < 1e-10)
            return tex2D(ReShade::BackBuffer, uv).rgb;

        // 7-tap normalized spectral weights across dispersion axis [-1 .. +1]
        static const float offsets[7] = { -1.0, -0.6667, -0.3333, 0.0, 0.3333, 0.6667, 1.0 };

        float3 acc = 0.0;
        float3 wSum = 0.0;

        [unroll]
        for (int i = 0; i < 7; i++)
        {
            float t = offsets[i]; // -1..+1
            float u = t * 0.5 + 0.5; // 0..1

            float3 sw;
            if (CASpectrumMode == 0) // Red / Cyan
            {
                sw.r = saturate(1.5 - abs(u - 0.15) * 3.0);
                sw.g = saturate(1.5 - abs(u - 0.50) * 3.0);
                sw.b = saturate(1.5 - abs(u - 0.85) * 3.0);
            }
            else if (CASpectrumMode == 1) // Purple / Green (Vintage)
            {
                sw.r = saturate(1.5 - abs(u - 0.20) * 3.0);
                sw.g = saturate(1.5 - abs(u - 0.80) * 3.0);
                sw.b = saturate(1.5 - abs(u - 0.20) * 3.0);
            }
            else // Blue / Yellow
            {
                sw.r = saturate(1.5 - abs(u - 0.80) * 3.0);
                sw.g = saturate(1.5 - abs(u - 0.65) * 3.0);
                sw.b = saturate(1.5 - abs(u - 0.15) * 3.0);
            }

            float3 sampleCol = tex2Dlod(ReShade::BackBuffer, float4(uv + maxShift * t, 0.0, 0.0)).rgb;
            acc  += sampleCol * sw;
            wSum += sw;
        }

        return acc / max(wSum, 1e-5);
    }

    // Contrast-Adaptive Sharpening (CAS-inspired luma sharpening)
    float3 ApplyCAS(float2 uv, float3 origCenter, float3 currentCol)
    {
        float2 px = ReShade::PixelSize;

        float3 n = tex2Dlod(ReShade::BackBuffer, float4(uv + float2( 0.0, -px.y), 0.0, 0.0)).rgb;
        float3 s = tex2Dlod(ReShade::BackBuffer, float4(uv + float2( 0.0,  px.y), 0.0, 0.0)).rgb;
        float3 w = tex2Dlod(ReShade::BackBuffer, float4(uv + float2(-px.x,  0.0), 0.0, 0.0)).rgb;
        float3 e = tex2Dlod(ReShade::BackBuffer, float4(uv + float2( px.x,  0.0), 0.0, 0.0)).rgb;

        float lC = Luma(origCenter);
        float lN = Luma(n);
        float lS = Luma(s);
        float lW = Luma(w);
        float lE = Luma(e);

        float minL = min(lC, min(min(lN, lS), min(lW, lE)));
        float maxL = max(lC, max(max(lN, lS), max(lW, lE)));

        // Contrast-adaptive weight: stronger in soft low-contrast areas, softer on high-contrast edges
        float distToBounds = min(minL, 1.0 - maxL);
        float amp = sqrt(saturate(distToBounds / max(maxL, 1e-4)));
        float peak = lerp(-0.125, -0.20, saturate(SharpenStrength * 0.65));
        float weight = amp * peak * min(SharpenStrength, 1.5);

        float sharpL = (lC + (lN + lS + lW + lE) * weight) / max(1.0 + 4.0 * weight, 1e-4);
        float deltaL = clamp(sharpL - lC, -SharpenClamp, SharpenClamp);

        // Optional depth-edge protection to avoid over-sharpening aliased silhouettes
        if (SharpenProtectBlur)
        {
            float dC = ReShade::GetLinearizedDepth(uv);
            float dN = ReShade::GetLinearizedDepth(uv + float2(0.0, -px.y));
            float dS = ReShade::GetLinearizedDepth(uv + float2(0.0,  px.y));
            float dW = ReShade::GetLinearizedDepth(uv + float2(-px.x, 0.0));
            float dE = ReShade::GetLinearizedDepth(uv + float2( px.x, 0.0));
            float dEdge = max(max(abs(dN - dC), abs(dS - dC)), max(abs(dW - dC), abs(dE - dC)));
            float edgeAtten = exp(-dEdge * 120.0);
            deltaL *= edgeAtten;
        }

        return saturate(currentCol + deltaL);
    }

    // Exact Adobe Photoshop Soft Light Self-Blend (B = S in sRGB space)
    float3 ApplyPhotoshopSoftLight(float3 col)
    {
        float3 b = saturate(col);
        float3 dark  = 2.0 * b * b + b * b * (1.0 - 2.0 * b);
        float3 light = 2.0 * b * (1.0 - b) + sqrt(max(b, 0.0)) * (2.0 * b - 1.0);
        float3 softRGB = lerp(dark, light, step(0.5, b));

        // Optional chroma control (1.0 = exact Photoshop RGB pop, 0.0 = luma-only contrast)
        float3 blended = softRGB;
        if (SoftLightChromaControl < 0.999)
        {
            float lOrig = max(Luma(b), 1e-4);
            float lSoft = Luma(softRGB);
            float3 lumaOnly = saturate(b * (lSoft / lOrig));
            blended = lerp(lumaOnly, softRGB, SoftLightChromaControl);
        }

        // Optional shadow & highlight protection (both 0.0 = 100% exact Photoshop)
        float luma = Luma(b);
        float shMask = lerp(1.0, smoothstep(0.02, 0.30, luma), SoftLightShadowProtect);
        float hiMask = lerp(1.0, 1.0 - smoothstep(0.65, 0.98, luma), SoftLightHighlightProtect);
        float effOpacity = SoftLightOpacity * shMask * hiMask;

        return saturate(lerp(b, blended, effOpacity));
    }

    // Photographic Silver-Halide Film Grain
    float3 ApplyFilmGrain(float2 pixelPos, float3 col)
    {
        float2 grainCoord = floor(pixelPos / max(GrainSize, 1.0));
        float seed = GrainAnimate ? frac(float(framecount % 256) * 0.61803399) * 100.0 : 1.0;

        float mono = GaussianNoise(grainCoord, seed);
        float3 grain = mono.xxx;

        if (GrainChroma > 0.001)
        {
            float3 colorNoise = float3(
                GaussianNoise(grainCoord + float2(13.7, 29.1), seed + 3.1),
                GaussianNoise(grainCoord + float2(41.3, 17.9), seed + 7.3),
                GaussianNoise(grainCoord + float2(67.1, 53.3), seed + 11.7)
            );
            grain = lerp(grain, colorNoise, GrainChroma);
        }

        // Silver-halide luminance response: strongest in midtones/shadows, fades in bright highlights & pure black
        float luma = Luma(col);
        float shadowTaper    = smoothstep(0.0, 0.08, luma);
        float highlightTaper = lerp(1.0, pow(1.0 - saturate(luma), 1.6), GrainHighlightFade);
        float response       = shadowTaper * highlightTaper;

        return saturate(col + grain * (GrainStrength * 0.35 * response));
    }

    // ========================================================================
    //  MAIN SINGLE-PASS FINISHING SHADER
    // ========================================================================
    float4 PS_Finishing(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float3 orig = tex2D(ReShade::BackBuffer, uv).rgb;

        if (EnableSplitScreen)
        {
            if (abs(uv.x - SplitPosition) < ReShade::PixelSize.x * 1.5)
                return float4(1.0, 1.0, 1.0, 1.0);
            if (uv.x < SplitPosition)
                return float4(orig, 1.0);
        }

        // 1. Spectral Chromatic Aberration (if enabled)
        float3 col = (CAStrength > 0.001) ? ApplySpectralCA(uv) : orig;

        // 2. Contrast-Adaptive Sharpening (if enabled)
        if (SharpenStrength > 0.001)
            col = ApplyCAS(uv, orig, col);

        // 3. Photoshop Soft Light Self-Blend (if enabled)
        if (SoftLightOpacity > 0.001)
            col = ApplyPhotoshopSoftLight(col);

        // 4. Photographic Film Grain (if enabled)
        if (GrainStrength > 0.001)
            col = ApplyFilmGrain(pos.xy, col);

        return float4(col, 1.0);
    }
}

// ============================================================================
//  TECHNIQUE
// ============================================================================
technique Helesthetic_FinishingSuite <
    ui_label = "Helesthetic Finishing Suite (CAS + CA + Soft Light + Grain)";
    ui_tooltip = "Single-pass finishing: Contrast-Adaptive Sharpening, 7-tap Spectral CA, Photoshop-exact Soft Light Pop, and Silver-Halide Film Grain.";
>
{
    pass Finishing
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticFinishing::PS_Finishing;
    }
}
