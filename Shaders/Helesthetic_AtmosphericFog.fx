/*
    Helesthetic_AtmosphericFog.fx
    Upgraded Atmospheric Fog Shader for GShade / ReShade
    (Upgraded from SonyAtmosphericFog_Advanced.fx)

    Key Upgrades:
      - Physical Beer-Lambert exponential / exp2 distance curves (intuitive FogDensity)
      - Depth-aware Height Fog (prevents foreground / character / UI hazing)
      - Skybox masking (SkyCutoff + SkySoftness + SkyFogStrength)
      - Multi-tap cached Sky Color & Brightness Influence (zero vertical banding)
      - Luma-preserving color temperature shift
      - Linear color space blending + Aerial Perspective desaturation
      - Highlight / emissive preservation + IGN dithering (anti-banding)
      - Built-in Debug Views (Fog Mask, Linear Depth, Sky & Height Mask)
*/

#include "ReShade.fxh"

/*=============================================================================
    UI Controls
=============================================================================*/

// ------------------------------------------------ Distance & Density
uniform float FogStart <
    ui_category = "Distance & Density";
    ui_type = "slider";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.001;
    ui_label = "Fog Start";
    ui_tooltip = "Starting distance where fog begins to appear (linear depth).";
> = 0.14;

uniform float FogEnd <
    ui_category = "Distance & Density";
    ui_type = "slider";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.001;
    ui_label = "Fog End";
    ui_tooltip = "Distance where fog reaches full density.";
> = 0.78;

uniform int FogCurveMode <
    ui_category = "Distance & Density";
    ui_type = "combo";
    ui_items = "Exponential Squared (Realistic)\0Exponential (Soft)\0Smooth Linear (Artistic)\0";
    ui_label = "Fog Falloff Curve";
    ui_tooltip = "Fog density falloff model over distance.";
> = 0;

uniform float FogDensity <
    ui_category = "Distance & Density";
    ui_type = "slider";
    ui_min = 0.1; ui_max = 5.0; ui_step = 0.01;
    ui_label = "Fog Density";
    ui_tooltip = "Higher values produce thicker fog that builds up faster with distance.";
> = 1.35;

uniform float Intensity <
    ui_category = "Distance & Density";
    ui_type = "slider";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
    ui_label = "Overall Intensity";
    ui_tooltip = "Master opacity multiplier for the final fog effect.";
> = 0.85;

// ------------------------------------------------ Sky Protection
uniform float SkyCutoff <
    ui_category = "Sky Protection";
    ui_type = "slider";
    ui_min = 0.85; ui_max = 1.0; ui_step = 0.001;
    ui_label = "Sky Depth Threshold";
    ui_tooltip = "Depth threshold where the skybox begins.";
> = 0.992;

uniform float SkySoftness <
    ui_category = "Sky Protection";
    ui_type = "slider";
    ui_min = 0.001; ui_max = 0.15; ui_step = 0.001;
    ui_label = "Sky Edge Softness";
    ui_tooltip = "Transition feathering between distant geometry and the skybox.";
> = 0.020;

uniform float SkyFogStrength <
    ui_category = "Sky Protection";
    ui_type = "slider";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
    ui_label = "Sky Fog Amount";
    ui_tooltip = "0.0 = completely clear sky, 1.0 = full fog applied over the skybox.";
> = 0.25;

// ------------------------------------------------ Height Fog
uniform float HeightFog <
    ui_category = "Height Fog";
    ui_type = "slider";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
    ui_label = "Height Fog Strength";
    ui_tooltip = "Strength of low-lying ground/valley mist (depth-aware).";
> = 0.22;

uniform float HeightFalloff <
    ui_category = "Height Fog";
    ui_type = "slider";
    ui_min = 0.5; ui_max = 6.0; ui_step = 0.05;
    ui_label = "Height Falloff";
    ui_tooltip = "Controls how quickly low-lying fog fades out toward the top of the screen.";
> = 2.20;

uniform float HeightFogStart <
    ui_category = "Height Fog";
    ui_type = "slider";
    ui_min = 0.0; ui_max = 0.5; ui_step = 0.005;
    ui_label = "Height Fog Near Cutoff";
    ui_tooltip = "Prevents height fog from hazing the foreground character, ground, or UI.";
> = 0.08;

// ------------------------------------------------ Color & Atmosphere
uniform float3 FogColor <
    ui_category = "Color & Atmosphere";
    ui_type = "color";
    ui_label = "Base Fog Color";
> = float3(0.70, 0.77, 0.86);

uniform float FogTemperature <
    ui_category = "Color & Atmosphere";
    ui_type = "slider";
    ui_min = -0.5; ui_max = 0.5; ui_step = 0.005;
    ui_label = "Fog Temperature";
    ui_tooltip = "Negative = cooler (blue), Positive = warmer (golden/amber). Preserves luminance.";
> = -0.03;

uniform float SkyInfluence <
    ui_category = "Color & Atmosphere";
    ui_type = "slider";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
    ui_label = "Sky Color Adaptation";
    ui_tooltip = "Blends the fog color toward the averaged upper-screen sky color without vertical banding.";
> = 0.40;

uniform float SkyBrightReduction <
    ui_category = "Color & Atmosphere";
    ui_type = "slider";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
    ui_label = "Sky Brightness Reduction";
    ui_tooltip = "Subtly reduces fog opacity under bright skies.";
> = 0.25;

uniform float FogSaturation <
    ui_category = "Color & Atmosphere";
    ui_type = "slider";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
    ui_label = "Distant Saturation";
    ui_tooltip = "Controls how much color saturation is retained on distant objects (aerial perspective).";
> = 0.48;

// ------------------------------------------------ Cinematic Realism
uniform float HighlightPreserve <
    ui_category = "Cinematic Realism";
    ui_type = "slider";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
    ui_label = "Highlight Preservation";
    ui_tooltip = "Allows bright light sources (lamps, fire, sun) to shine through the fog.";
> = 0.35;

uniform bool UseLinearSpace <
    ui_category = "Cinematic Realism";
    ui_label = "Linear Color Space Blending";
    ui_tooltip = "Performs atmospheric blending in linear light space for cleaner shadows and realistic scattering.";
> = true;

uniform bool EnableDithering <
    ui_category = "Cinematic Realism";
    ui_label = "Enable Anti-Banding Dithering";
    ui_tooltip = "Applies subtle Interleaved Gradient Noise (IGN) dithering to prevent 8-bit color banding.";
> = true;

// ------------------------------------------------ Debug
uniform int DebugView <
    ui_category = "Debug";
    ui_type = "combo";
    ui_items = "Normal Output\0Fog Mask (White = Max Fog)\0Linear Depth\0Sky (Red) & Height (Green) Mask\0";
    ui_label = "Debug View";
    ui_tooltip = "Helper visualizations for tuning FogStart, FogEnd, and SkyCutoff per game.";
> = 0;

/*=============================================================================
    Helper Functions
=============================================================================*/

namespace Helesthetic_AtmosphericFog_Helpers
{
    float Luma(float3 c)
    {
        return dot(c, float3(0.2126, 0.7152, 0.0722));
    }

    float3 ToLinear(float3 c)
    {
        return pow(max(c, 0.0), 2.2);
    }

    float3 ToSRGB(float3 c)
    {
        return pow(max(c, 0.0), 1.0 / 2.2);
    }

    // Luma-preserving temperature adjustment
    float3 ApplyTemperature(float3 color, float temp)
    {
        float origLuma = Luma(color);
        float3 shifted = color * float3(1.0 + temp * 0.55, 1.0 + temp * 0.08, 1.0 - temp * 0.55);
        shifted = max(shifted, 0.0);
        float newLuma = max(Luma(shifted), 0.0001);
        return saturate(shifted * (origLuma / newLuma));
    }

    // Multi-tap static upper-screen average to eliminate vertical streaking
    float3 SampleAverageSky()
    {
        float3 s0 = tex2D(ReShade::BackBuffer, float2(0.10, 0.07)).rgb;
        float3 s1 = tex2D(ReShade::BackBuffer, float2(0.30, 0.11)).rgb;
        float3 s2 = tex2D(ReShade::BackBuffer, float2(0.50, 0.06)).rgb;
        float3 s3 = tex2D(ReShade::BackBuffer, float2(0.70, 0.11)).rgb;
        float3 s4 = tex2D(ReShade::BackBuffer, float2(0.90, 0.07)).rgb;
        return (s0 + s1 + s2 + s3 + s4) * 0.2;
    }

    // Interleaved Gradient Noise for anti-banding dithering
    float IGN(float2 pixelPos)
    {
        float3 magic = float3(0.06711056, 0.00583715, 52.9829189);
        return frac(magic.z * frac(dot(pixelPos, magic.xy)));
    }
}

/*=============================================================================
    Main Pass
=============================================================================*/

float3 PS_HelestheticAtmosphericFog(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
{
    float3 original = tex2D(ReShade::BackBuffer, uv).rgb;
    float depth = ReShade::GetLinearizedDepth(uv);

    // 1. Distance-based Fog Factor
    float normDist = saturate((depth - FogStart) / max(FogEnd - FogStart, 0.0001));
    float distFog = 0.0;

    if (FogCurveMode == 0)
    {
        // Exponential Squared (Beer-Lambert realistic haze)
        float d = normDist * FogDensity * 1.6;
        distFog = 1.0 - exp(-(d * d));
    }
    else if (FogCurveMode == 1)
    {
        // Exponential (softer near-to-mid buildup)
        float d = normDist * FogDensity * 2.2;
        distFog = 1.0 - exp(-d);
    }
    else
    {
        // Smooth Linear / Artistic ramp
        float s = smoothstep(0.0, 1.0, normDist);
        distFog = 1.0 - pow(1.0 - s, max(FogDensity, 0.01));
    }

    // 2. Skybox Masking
    float skyMask = smoothstep(SkyCutoff - SkySoftness, SkyCutoff, depth);
    float skyAtten = lerp(1.0, SkyFogStrength, skyMask);

    // 3. Depth-Aware Height Fog (protected from foreground & skybox)
    float height = 1.0 - uv.y;
    float heightDepthMask = smoothstep(HeightFogStart, max(FogEnd, HeightFogStart + 0.001), depth);
    float heightFactor = exp(-height * HeightFalloff) * HeightFog * heightDepthMask * (1.0 - skyMask);

    // 4. Multi-tap Sky Adaptation (smooth, zero vertical banding)
    float3 avgSky = Helesthetic_AtmosphericFog_Helpers::SampleAverageSky();
    float skyLuma = Helesthetic_AtmosphericFog_Helpers::Luma(avgSky);
    float skyBrightFactor = smoothstep(0.35, 0.80, skyLuma) * SkyBrightReduction;

    // 5. Combine Fog Opacity (strictly clamped to [0, 1])
    float fogFactor = saturate(distFog + heightFactor * (1.0 - distFog));
    fogFactor *= skyAtten;
    fogFactor *= (1.0 - skyBrightFactor * 0.45);
    fogFactor = saturate(fogFactor * Intensity);

    // Debug Views
    if (DebugView == 1)
        return fogFactor.xxx;
    if (DebugView == 2)
        return depth.xxx;
    if (DebugView == 3)
        return float3(skyMask, heightFactor, distFog);

    // 6. Fog Color + Luma-Preserving Temperature + Sky Scattering
    float3 baseFog = Helesthetic_AtmosphericFog_Helpers::ApplyTemperature(FogColor, FogTemperature);
    float3 finalFogColor = lerp(baseFog, avgSky, SkyInfluence);

    // 7. Linear Space Aerial Perspective & Blending
    float3 srcColor = UseLinearSpace ? Helesthetic_AtmosphericFog_Helpers::ToLinear(original) : original;
    float3 fogColor = UseLinearSpace ? Helesthetic_AtmosphericFog_Helpers::ToLinear(finalFogColor) : finalFogColor;

    // Preserve bright emissive highlights (lamps, fire, sun) through haze
    float srcLuma = Helesthetic_AtmosphericFog_Helpers::Luma(srcColor);
    float highlightMask = smoothstep(0.50, 1.0, srcLuma) * HighlightPreserve;
    float effectiveFog = saturate(fogFactor * (1.0 - highlightMask * 0.65));

    // Gradual desaturation of distant objects before blending with fog
    float desatWeight = effectiveFog * (1.0 - FogSaturation);
    float3 aerialSrc = lerp(srcColor, srcLuma.xxx, desatWeight);

    // Single physically consistent blend
    float3 blended = lerp(aerialSrc, fogColor, effectiveFog);

    float3 result = UseLinearSpace ? Helesthetic_AtmosphericFog_Helpers::ToSRGB(blended) : blended;

    // 8. Subtle IGN Dithering to prevent 8-bit banding
    if (EnableDithering)
    {
        float dither = (Helesthetic_AtmosphericFog_Helpers::IGN(pos.xy) - 0.5) / 255.0;
        result += dither;
    }

    return saturate(result);
}

/*=============================================================================
    Technique
=============================================================================*/

technique Helesthetic_AtmosphericFog <
    ui_label = "Helesthetic Atmospheric Fog";
    ui_tooltip = "Upgraded cinematic atmospheric fog with Beer-Lambert falloff, depth-aware height fog, skybox protection, and linear-space blending.";
>
{
    pass
    {
        VertexShader = PostProcessVS;
        PixelShader = PS_HelestheticAtmosphericFog;
    }
}
