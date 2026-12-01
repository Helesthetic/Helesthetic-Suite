// ============================================================================
// Leica Color Profile — PRO UPGRADE (Maestro III/IV Linear Pipeline)
// ============================================================================
// Upgrades:
// - Standard IEC 61966-2-1 sRGB <-> Linear conversion (anti black-crush)
// - 3x3 Sensor Color Matrix & Summilux Optical Vignette in Linear space
// - Added "Leica Red Signature" & "Foliage Green Restraint"
// - 8-Tap Circular Micro-Contrast (Leica 3D Pop) free of grid artifacts
// - 100% Compatible with all existing Helesthetic Series (.ini) presets
// ============================================================================

#include "ReShade.fxh"

// ============================================================================
// UI CONTROLS, PRESET DROPDOWN & REFERENCE TABLE
// ============================================================================

uniform int LeicaPreset <
    ui_type = "combo";
    ui_label = "Leica Color Profile";
    ui_items = "Leica Standard (M-Color Natural)\0"
               "Leica Classic (Analog Film)\0"
               "Leica Contemporary (Modern Editorial)\0"
               "Leica Vivid (Rich & Punchy)\0"
               "Leica Eternal (Soft Cinematic)\0"
               "Leica Brass (Warm Vintage)\0"
               "Leica Monochrom (High-Contrast B&W)\0"
               "Leica Custom (Manual Sliders)\0";
    ui_text = "=== PRESET PARAMETER VALUES ===\n"
              "Standard     : Cont 1.06 | Micro 0.22 | Roll 0.35 | Warm  0.00 | Tint  0.00 | Sat 1.03 | Glow 0.12 | Vig 0.20 | Grain 0.010\n"
              "Classic      : Cont 1.14 | Micro 0.32 | Roll 0.45 | Warm +0.06 | Tint  0.00 | Sat 0.96 | Glow 0.28 | Vig 0.30 | Grain 0.020\n"
              "Contemporary : Cont 1.10 | Micro 0.28 | Roll 0.40 | Warm  0.00 | Tint  0.00 | Sat 0.92 | Glow 0.10 | Vig 0.18 | Grain 0.008\n"
              "Vivid        : Cont 1.12 | Micro 0.30 | Roll 0.35 | Warm +0.02 | Tint  0.00 | Sat 1.18 | Glow 0.15 | Vig 0.25 | Grain 0.010\n"
              "Eternal      : Cont 0.94 | Micro 0.15 | Roll 0.55 | Warm +0.04 | Tint +0.01 | Sat 0.86 | Glow 0.36 | Vig 0.22 | Grain 0.018\n"
              "Brass        : Cont 1.15 | Micro 0.35 | Roll 0.45 | Warm +0.14 | Tint +0.02 | Sat 0.72 | Glow 0.26 | Vig 0.38 | Grain 0.025\n"
              "Monochrom    : Cont 1.24 | Micro 0.40 | Roll 0.40 | Warm  0.00 | Tint  0.00 | Sat 0.00 | Glow 0.22 | Vig 0.32 | Grain 0.028\n"
              "Custom       : Uses 100% of the manual slider values below.";
    ui_tooltip = "Select a Leica color profile or choose Leica Custom for full manual slider control.";
> = 1;

uniform int CustomColorBase <
    ui_type = "combo";
    ui_label = "Custom Base Science (Custom Mode)";
    ui_items = "Neutral M-Color Base\0"
               "Classic Analog Base\0"
               "Contemporary Editorial Base\0"
               "Monochrom B&W Base\0";
    ui_tooltip = "Base color matrix character used when Leica Preset is set to Leica Custom.";
> = 0;

uniform float ProfileIntensity <
    ui_type = "slider";
    ui_label = "Profile Intensity";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
    ui_tooltip = "Overall blend strength of the shader against the original image.";
> = 1.0;

// --- Tone & Exposure ---
uniform float Exposure <
    ui_type = "slider";
    ui_category = "Tone & Exposure";
    ui_label = "Exposure (EV)";
    ui_min = -2.0; ui_max = 2.0; ui_step = 0.01;
> = 0.0;

uniform float Contrast <
    ui_type = "slider";
    ui_category = "Tone & Exposure";
    ui_label = "Contrast";
    ui_min = 0.50; ui_max = 1.50; ui_step = 0.01;
> = 1.00;

uniform float MicroContrast <
    ui_type = "slider";
    ui_category = "Tone & Exposure";
    ui_label = "Micro-Contrast (Leica 3D Pop)";
    ui_min = 0.00; ui_max = 1.00; ui_step = 0.01;
    ui_tooltip = "Enhances fine texture and dimensional subject separation characteristic of Leica lenses.";
> = 0.25;

uniform float HighlightRolloff <
    ui_type = "slider";
    ui_category = "Tone & Exposure";
    ui_label = "Highlight Roll-off";
    ui_min = 0.00; ui_max = 1.00; ui_step = 0.01;
    ui_tooltip = "Gently compresses bright highlights to prevent harsh clipping.";
> = 0.35;

// --- Color Grading ---
uniform float Warmth <
    ui_type = "slider";
    ui_category = "Color Grading";
    ui_label = "Color Temp (Warmth)";
    ui_min = -0.50; ui_max = 0.50; ui_step = 0.01;
> = 0.00;

uniform float Tint <
    ui_type = "slider";
    ui_category = "Color Grading";
    ui_label = "Tint (Green / Magenta)";
    ui_min = -0.50; ui_max = 0.50; ui_step = 0.01;
> = 0.00;

uniform float Saturation <
    ui_type = "slider";
    ui_category = "Color Grading";
    ui_label = "Saturation";
    ui_min = 0.00; ui_max = 2.00; ui_step = 0.01;
> = 1.00;

uniform float RedSignature <
    ui_type = "slider";
    ui_category = "Color Grading";
    ui_label = "Leica Red Signature (Selective)";
    ui_min = 0.00; ui_max = 0.25; ui_step = 0.01;
    ui_tooltip = "Selectively enriches dominant reds characteristic of Leica sensors without shifting neutral grays.";
> = 0.06;

uniform float FoliageRestraint <
    ui_type = "slider";
    ui_category = "Color Grading";
    ui_label = "Foliage Green Restraint";
    ui_min = 0.00; ui_max = 0.25; ui_step = 0.01;
    ui_tooltip = "Tames neon foliage greens for a more organic look without shifting global white balance.";
> = 0.05;

// --- Noctilux Optics ---
uniform float NoctiluxGlow <
    ui_type = "slider";
    ui_category = "Noctilux f/0.95 Optics";
    ui_label = "Noctilux Lens Glow";
    ui_min = 0.00; ui_max = 1.00; ui_step = 0.01;
    ui_tooltip = "Soft spherical-aberration highlight glow inspired by wide-open Noctilux f/0.95 optics.";
> = 0.20;

uniform float NoctiluxThreshold <
    ui_type = "slider";
    ui_category = "Noctilux f/0.95 Optics";
    ui_label = "Glow Highlight Threshold";
    ui_min = 0.45; ui_max = 0.95; ui_step = 0.01;
    ui_tooltip = "Minimum brightness threshold before highlights begin to glow.";
> = 0.72;

uniform float NoctiluxRadius <
    ui_type = "slider";
    ui_category = "Noctilux f/0.95 Optics";
    ui_label = "Glow Spread Radius";
    ui_min = 0.50; ui_max = 3.00; ui_step = 0.05;
    ui_tooltip = "Optical glow spread radius around bright light sources.";
> = 1.40;

// --- Lens Vignette & Sensor ---
uniform float VignetteStrength <
    ui_type = "slider";
    ui_category = "Lens Vignette & Sensor";
    ui_label = "Summilux Optical Vignette (Linear)";
    ui_min = 0.00; ui_max = 1.00; ui_step = 0.01;
    ui_tooltip = "Natural optical vignette inspired by fast rangefinder lenses, applied in linear light space.";
> = 0.25;

uniform float GrainStrength <
    ui_type = "slider";
    ui_category = "Lens Vignette & Sensor";
    ui_label = "Sensor / Film Grain";
    ui_min = 0.000; ui_max = 0.200; ui_step = 0.005;
> = 0.015;

// ============================================================================
// HELPER FUNCTIONS
// ============================================================================

float GetLuma(float3 c)
{
    return dot(c, float3(0.2126, 0.7152, 0.0722));
}

// Accurate IEC 61966-2-1 sRGB <-> Linear
float3 sRGBToLinear(float3 c)
{
    return (c <= 0.04045) ? (c / 12.92) : pow((abs(c) + 0.055) / 1.055, 2.4);
}

float3 LinearTosRGB(float3 c)
{
    return (c <= 0.0031308) ? (c * 12.92) : (1.055 * pow(abs(c), 1.0 / 2.4) - 0.055);
}

float3 SampleNoctiluxGlow(float2 uv, float radiusScale, float threshold)
{
    float2 aspect = float2(BUFFER_RCP_WIDTH, BUFFER_RCP_HEIGHT);

    // 16-tap dual-ring golden angle distribution for smooth optical bokeh halo
    static const float2 dirs[16] = {
        float2( 1.0000,  0.0000), float2(-0.7374,  0.6755),
        float2( 0.0875, -0.9962), float2( 0.6088,  0.7934),
        float2(-0.9848, -0.1736), float2( 0.8387, -0.5446),
        float2(-0.2588,  0.9659), float2(-0.4540, -0.8910),
        float2( 0.9336,  0.3584), float2(-0.9135,  0.4067),
        float2( 0.4226, -0.9063), float2( 0.2756,  0.9613),
        float2(-0.8290, -0.5592), float2( 0.9613, -0.2756),
        float2(-0.5878,  0.8090), float2(-0.0872, -0.9962)
    };

    float3 glowAccum = float3(0.0, 0.0, 0.0);
    float totalWeight = 0.0;

    [unroll]
    for (int i = 0; i < 16; i++)
    {
        float ringDist = (i < 8) ? (5.5 * radiusScale) : (14.5 * radiusScale);
        float weight = (i < 8) ? 1.35 : 0.65;

        float2 sampleUV = saturate(uv + dirs[i] * aspect * ringDist);
        float3 s = tex2D(ReShade::BackBuffer, sampleUV).rgb;
        float luma = GetLuma(s);

        float mask = smoothstep(threshold, min(threshold + 0.22, 1.0), luma);
        float3 linearSample = sRGBToLinear(max(s, 0.0)) * mask;

        glowAccum += linearSample * weight;
        totalWeight += weight;
    }

    return glowAccum / totalWeight;
}

float3 SoftHighlightRolloff(float3 col, float amount)
{
    float shoulder = lerp(1.0, 0.72, saturate(amount));
    float3 compressed = col / (1.0 + max(col - shoulder, 0.0) * (1.8 * amount));
    return lerp(col, compressed, saturate(amount));
}

float3 ApplySCurve(float3 col, float contrastVal, float blackLift)
{
    float3 x = saturate(col);
    float3 s = x * x * (3.0 - 2.0 * x);
    float3 contrasted = lerp(x, s, (contrastVal - 1.0) * 1.4);
    contrasted = (contrasted - 0.5) * contrastVal + 0.5;
    return saturate(contrasted + blackLift * (1.0 - contrasted));
}

float3 ApplyWhiteBalance(float3 col, float temp, float tintVal)
{
    float3 balance = float3(
        1.0 + temp * 0.28 + tintVal * 0.12,
        1.0 - tintVal * 0.16,
        1.0 - temp * 0.28 + tintVal * 0.12
    );
    return col * balance;
}

float HashGrain(float2 uv)
{
    float3 p3 = frac(float3(uv.xyx) * 0.1031);
    p3 += dot(p3, p3.yzx + 33.33);
    return frac((p3.x + p3.y) * p3.z) - 0.5;
}

// ============================================================================
// MAIN PIXEL SHADER
// ============================================================================

float3 LeicaColorPS(float4 vpos : SV_Position, float2 texcoord : TexCoord) : SV_Target
{
    float3 orig = tex2D(ReShade::BackBuffer, texcoord).rgb;
    float2 px = float2(BUFFER_RCP_WIDTH, BUFFER_RCP_HEIGHT);

    // 1. Preset vs Custom Parameter Configuration
    float3 shadowTint = float3(0.0, 0.0, 0.0);
    float3 highlightTint = float3(0.0, 0.0, 0.0);
    float3 rMatrix = float3(1.0, 0.0, 0.0);
    float3 gMatrix = float3(0.0, 1.0, 0.0);
    float3 bMatrix = float3(0.0, 0.0, 1.0);

    float pContrast = 1.00;
    float pMicro = 0.25;
    float pRolloff = 0.35;
    float pWarmth = 0.00;
    float pTint = 0.00;
    float pSat = 1.00;
    float pGlow = 0.20;
    float pVignette = 0.25;
    float pGrain = 0.015;
    float pBlackLift = 0.0;
    bool isMono = false;

    if (LeicaPreset == 0)
    {
        // Leica Standard (M-Color Natural)
        rMatrix = float3(1.04, -0.02, -0.02);
        gMatrix = float3(-0.01, 1.02, -0.01);
        bMatrix = float3(-0.02, 0.01, 1.01);
        shadowTint = float3(-0.005, 0.0, 0.008);
        highlightTint = float3(0.01, 0.005, -0.005);
        pContrast = 1.06; pMicro = 0.22; pRolloff = 0.35;
        pWarmth = 0.00; pTint = 0.00; pSat = 1.03;
        pGlow = 0.12; pVignette = 0.20; pGrain = 0.010;
    }
    else if (LeicaPreset == 1)
    {
        // Leica Classic (Analog Film)
        rMatrix = float3(1.08, -0.04, -0.04);
        gMatrix = float3(0.01, 0.99, 0.00);
        bMatrix = float3(-0.04, 0.03, 1.01);
        shadowTint = float3(-0.015, 0.008, 0.022);
        highlightTint = float3(0.035, 0.018, -0.020);
        pContrast = 1.14; pMicro = 0.32; pRolloff = 0.45;
        pWarmth = 0.06; pTint = 0.00; pSat = 0.96;
        pGlow = 0.28; pVignette = 0.30; pGrain = 0.020;
    }
    else if (LeicaPreset == 2)
    {
        // Leica Contemporary (Modern Editorial)
        rMatrix = float3(1.03, -0.01, -0.02);
        gMatrix = float3(-0.02, 0.98, 0.04);
        bMatrix = float3(-0.01, 0.02, 0.99);
        shadowTint = float3(-0.010, 0.004, 0.015);
        highlightTint = float3(0.012, 0.010, 0.005);
        pContrast = 1.10; pMicro = 0.28; pRolloff = 0.40;
        pWarmth = 0.00; pTint = 0.00; pSat = 0.92;
        pGlow = 0.10; pVignette = 0.18; pGrain = 0.008;
        pBlackLift = 0.015;
    }
    else if (LeicaPreset == 3)
    {
        // Leica Vivid (Rich & Punchy)
        rMatrix = float3(1.10, -0.05, -0.05);
        gMatrix = float3(-0.03, 1.06, -0.03);
        bMatrix = float3(-0.04, -0.02, 1.06);
        shadowTint = float3(0.0, 0.0, 0.010);
        highlightTint = float3(0.015, 0.008, -0.008);
        pContrast = 1.12; pMicro = 0.30; pRolloff = 0.35;
        pWarmth = 0.02; pTint = 0.00; pSat = 1.18;
        pGlow = 0.15; pVignette = 0.25; pGrain = 0.010;
    }
    else if (LeicaPreset == 4)
    {
        // Leica Eternal (Soft Cinematic)
        rMatrix = float3(1.02, 0.01, -0.03);
        gMatrix = float3(0.01, 0.98, 0.01);
        bMatrix = float3(-0.02, 0.03, 0.99);
        shadowTint = float3(0.010, 0.012, 0.018);
        highlightTint = float3(0.025, 0.015, -0.010);
        pContrast = 0.94; pMicro = 0.15; pRolloff = 0.55;
        pWarmth = 0.04; pTint = 0.01; pSat = 0.86;
        pGlow = 0.36; pVignette = 0.22; pGrain = 0.018;
        pBlackLift = 0.035;
    }
    else if (LeicaPreset == 5)
    {
        // Leica Brass (Warm Vintage)
        rMatrix = float3(1.12, -0.04, -0.08);
        gMatrix = float3(0.04, 0.96, 0.00);
        bMatrix = float3(-0.06, 0.02, 1.04);
        shadowTint = float3(0.012, 0.004, -0.010);
        highlightTint = float3(0.050, 0.030, -0.035);
        pContrast = 1.15; pMicro = 0.35; pRolloff = 0.45;
        pWarmth = 0.14; pTint = 0.02; pSat = 0.72;
        pGlow = 0.26; pVignette = 0.38; pGrain = 0.025;
        pBlackLift = 0.01;
    }
    else if (LeicaPreset == 6)
    {
        // Leica Monochrom (High-Contrast B&W)
        isMono = true;
        pContrast = 1.24; pMicro = 0.40; pRolloff = 0.40;
        pWarmth = 0.00; pTint = 0.00; pSat = 0.00;
        pGlow = 0.22; pVignette = 0.32; pGrain = 0.028;
    }
    else
    {
        // Leica Custom
        if (CustomColorBase == 0)
        {
            rMatrix = float3(1.04, -0.02, -0.02);
            gMatrix = float3(-0.01, 1.02, -0.01);
            bMatrix = float3(-0.02, 0.01, 1.01);
        }
        else if (CustomColorBase == 1)
        {
            rMatrix = float3(1.08, -0.04, -0.04);
            gMatrix = float3(0.01, 0.99, 0.00);
            bMatrix = float3(-0.04, 0.03, 1.01);
            shadowTint = float3(-0.015, 0.008, 0.022);
            highlightTint = float3(0.035, 0.018, -0.020);
        }
        else if (CustomColorBase == 2)
        {
            rMatrix = float3(1.03, -0.01, -0.02);
            gMatrix = float3(-0.02, 0.98, 0.04);
            bMatrix = float3(-0.01, 0.02, 0.99);
            shadowTint = float3(-0.010, 0.004, 0.015);
            highlightTint = float3(0.012, 0.010, 0.005);
        }
        else
        {
            isMono = true;
        }
    }

    bool isCustom = (LeicaPreset == 7);
    float finalContrast = isCustom ? Contrast : (pContrast * Contrast);
    float finalMicro    = isCustom ? MicroContrast : saturate(pMicro + (MicroContrast - 0.25));
    float finalRolloff  = isCustom ? HighlightRolloff : saturate(pRolloff + (HighlightRolloff - 0.35));
    float finalWarmth   = isCustom ? Warmth : (pWarmth + Warmth);
    float finalTint     = isCustom ? Tint : (pTint + Tint);
    float finalSat      = isCustom ? Saturation : (pSat * Saturation);
    float finalGlow     = isCustom ? NoctiluxGlow : saturate(pGlow + (NoctiluxGlow - 0.20));
    float finalVignette = isCustom ? VignetteStrength : saturate(pVignette + (VignetteStrength - 0.25));
    float finalGrain    = isCustom ? GrainStrength : max(0.0, pGrain + (GrainStrength - 0.015));

    // 2. Smooth 8-Tap Circular Micro-Contrast (Leica 3D Pop)
    float2 oCard = px * 2.0;
    float2 oDiag = oCard * 0.70710678;
    float3 blur = (
        tex2D(ReShade::BackBuffer, texcoord + float2( oCard.x,  0.0)).rgb +
        tex2D(ReShade::BackBuffer, texcoord + float2(-oCard.x,  0.0)).rgb +
        tex2D(ReShade::BackBuffer, texcoord + float2( 0.0,  oCard.y)).rgb +
        tex2D(ReShade::BackBuffer, texcoord + float2( 0.0, -oCard.y)).rgb
    ) * 0.1464466 + (
        tex2D(ReShade::BackBuffer, texcoord + float2( oDiag.x,  oDiag.y)).rgb +
        tex2D(ReShade::BackBuffer, texcoord + float2(-oDiag.x,  oDiag.y)).rgb +
        tex2D(ReShade::BackBuffer, texcoord + float2( oDiag.x, -oDiag.y)).rgb +
        tex2D(ReShade::BackBuffer, texcoord + float2(-oDiag.x, -oDiag.y)).rgb
    ) * 0.1035534;

    float lumaOrig = GetLuma(orig);
    float lumaBlur = GetLuma(blur);
    float detail = clamp((lumaOrig - lumaBlur) * (finalMicro * 1.35), -0.10, 0.10);
    float3 col = saturate(orig + detail);

    // 3. Convert to Linear Space (IEC 61966-2-1)
    col = sRGBToLinear(col);
    col *= exp2(Exposure);

    // 4. Noctilux f/0.95 Optical Lens Glow (in Linear Space)
    if (finalGlow > 0.001)
    {
        float3 glowSample = SampleNoctiluxGlow(texcoord, NoctiluxRadius, NoctiluxThreshold);
        float3 opticalTint = float3(1.04, 1.00, 0.94);
        col += glowSample * opticalTint * (finalGlow * 0.85);
    }

    // 5. Summilux Optical Vignette in Linear Space (preserves color richness at frame corners)
    if (finalVignette > 0.001)
    {
        float2 centeredUV = texcoord - 0.5;
        centeredUV.x *= (float(BUFFER_WIDTH) / float(BUFFER_HEIGHT));
        float dist = length(centeredUV);
        float vignette = smoothstep(0.35, 1.15, dist);
        col *= 1.0 - (vignette * finalVignette * 0.58);
    }

    // 6. White Balance & 3x3 Sensor Color Matrix (in Linear Space)
    col = ApplyWhiteBalance(col, finalWarmth, finalTint);

    if (!isMono)
    {
        float3 graded;
        graded.r = dot(col, rMatrix);
        graded.g = dot(col, gMatrix);
        graded.b = dot(col, bMatrix);
        col = max(graded, 0.0);
    }

    // 7. Soft Highlight Roll-off & Convert Back to Gamma Space
    col = SoftHighlightRolloff(col, finalRolloff);
    col = saturate(LinearTosRGB(max(col, 0.0)));

    // 8. Selective Leica Red Signature, Foliage Restraint & Split-Toning (or Monochrom)
    if (isMono)
    {
        float monoLuma = dot(col, float3(0.44, 0.44, 0.12));
        col = float3(monoLuma, monoLuma, monoLuma);
        col *= float3(0.99, 1.00, 1.015);
    }
    else
    {
        // Selective Red Character & Green Foliage Restraint (protects neutral grays)
        float redMask = saturate((col.r - max(col.g, col.b)) * 2.2);
        col.r += RedSignature * redMask;
        col.g -= RedSignature * redMask * 0.10;

        float greenMask = saturate((col.g - max(col.r, col.b)) * 1.8);
        col.g -= FoliageRestraint * greenMask;
        col = saturate(col);

        float luma = GetLuma(col);
        float shadowMask = pow(1.0 - saturate(luma), 2.0);
        float highlightMask = pow(saturate(luma), 2.0);
        col += shadowTint * shadowMask + highlightTint * highlightMask;
    }

    // 9. Contrast Curve & Saturation
    col = ApplySCurve(col, finalContrast, pBlackLift);

    if (!isMono)
    {
        float finalLuma = GetLuma(col);
        col = lerp(float3(finalLuma, finalLuma, finalLuma), col, finalSat);
    }

    // 10. Sensor / Film Grain
    float grain = HashGrain(vpos.xy) * finalGrain;
    float grainMask = 1.0 - pow(saturate(GetLuma(col)), 3.0);
    col = saturate(col + grain * grainMask);

    // 11. Final Blend by Profile Intensity
    return lerp(orig, saturate(col), ProfileIntensity);
}

technique LeicaColorProfile <
    ui_tooltip = "Upgraded Leica Color Profile (Linear Sensor Matrix, Linear Summilux Vignette, Selective Red/Foliage Science & Noctilux f/0.95 Glow).";
>
{
    pass
    {
        VertexShader = PostProcessVS;
        PixelShader = LeicaColorPS;
    }
}
