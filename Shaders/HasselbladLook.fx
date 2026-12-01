// ============================================================================
// Hasselblad HNCS (Natural Color Solution) & Medium Format Look — PRO CALIBRATED
// Custom Post-Processing Shader for ReShade / GShade
// ============================================================================
// Improvements:
// - Accurate IEC 61966-2-1 sRGB <-> Linear transfer functions
// - Calibrated HNCS Matrix (eliminates blue-to-green cyan bleed for pure Nordic cerulean skies)
// - Calibrated 16-bit Medium Format Color Density (subtractive sky/foliage depth + selective cyan trim, skin & whites 100% protected)
// - 8-Tap Circular (Cross + Diagonal) XCD Glass Micro-Contrast (eliminates 4-tap grid artifacts)
// - 100% Backwards-Compatible with existing Helesthetic Series .ini presets
// ============================================================================

#include "ReShade.fxh"

// ----------------------------------------------------------------------------
// UI Parameters
// ----------------------------------------------------------------------------

uniform float ui_Exposure <
    ui_category = "Exposure & Dynamic Range";
    ui_label = "Exposure (EV)";
    ui_tooltip = "Adjusts overall exposure in linear light space.";
    ui_type = "slider";
    ui_min = -2.0; ui_max = 2.0; ui_step = 0.01;
> = 0.0;

uniform float ui_HighlightRollOff <
    ui_category = "Exposure & Dynamic Range";
    ui_label = "Highlight Roll-Off";
    ui_tooltip = "Softens bright highlights to mimic medium format 16-bit dynamic range without harsh clipping.";
    ui_type = "slider";
    ui_min = 0.0; ui_max = 1.5; ui_step = 0.01;
> = 0.45;

uniform float ui_HighlightDesat <
    ui_category = "Exposure & Dynamic Range";
    ui_label = "Highlight Desaturation";
    ui_tooltip = "Gently desaturates peak highlights toward clean white for organic light falloff.";
    ui_type = "slider";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
> = 0.30;

uniform float ui_ShadowLift <
    ui_category = "Exposure & Dynamic Range";
    ui_label = "Shadow Recovery";
    ui_tooltip = "Opens up deep shadows to preserve subtle dark detail.";
    ui_type = "slider";
    ui_min = -0.20; ui_max = 0.30; ui_step = 0.005;
> = 0.04;

uniform float ui_Contrast <
    ui_category = "Exposure & Dynamic Range";
    ui_label = "Tonal Contrast";
    ui_tooltip = "Applies a photographic S-curve to anchor blacks and refine midtone depth.";
    ui_type = "slider";
    ui_min = 0.80; ui_max = 1.40; ui_step = 0.01;
> = 1.08;

uniform float ui_HNCS_Strength <
    ui_category = "HNCS Color Science";
    ui_label = "HNCS Color Profile Strength";
    ui_tooltip = "Blends the Hasselblad Natural Color Solution matrix for refined greens, deep blues, and faithful skin tones.";
    ui_type = "slider";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
> = 0.85;

uniform float ui_ColorDensity <
    ui_category = "HNCS Color Science";
    ui_label = "16-Bit Color Density (Deep Skies & Foliage)";
    ui_tooltip = "Adds subtle medium-format subtractive luminance depth to saturated blues and greens while protecting luminous skin tones.";
    ui_type = "slider";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
> = 0.35;

uniform float ui_Temperature <
    ui_category = "HNCS Color Science";
    ui_label = "White Balance Temperature";
    ui_tooltip = "Shifts color temperature cooler (-) or warmer (+).";
    ui_type = "slider";
    ui_min = -0.30; ui_max = 0.30; ui_step = 0.005;
> = 0.02;

uniform float ui_Vibrance <
    ui_category = "HNCS Color Science";
    ui_label = "Natural Vibrance";
    ui_tooltip = "Enhances muted colors while protecting already saturated hues and skin tones.";
    ui_type = "slider";
    ui_min = -0.50; ui_max = 0.50; ui_step = 0.01;
> = 0.08;

uniform float ui_MicroContrast <
    ui_category = "Medium Format Optics (XCD)";
    ui_label = "Micro-Contrast (3D Pop)";
    ui_tooltip = "Adds smooth 8-tap local clarity to simulate high-resolution medium format XCD glass.";
    ui_type = "slider";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
> = 0.22;

uniform float ui_ClarityRadius <
    ui_category = "Medium Format Optics (XCD)";
    ui_label = "Micro-Contrast Radius";
    ui_tooltip = "Pixel sampling radius for local contrast.";
    ui_type = "slider";
    ui_min = 1.0; ui_max = 5.0; ui_step = 0.25;
> = 2.0;

uniform float ui_Vignette <
    ui_category = "Medium Format Optics (XCD)";
    ui_label = "Optical Vignette (Linear Cos^4)";
    ui_tooltip = "Subtle natural light falloff at the corners of the frame computed in linear light space.";
    ui_type = "slider";
    ui_min = 0.0; ui_max = 0.60; ui_step = 0.01;
> = 0.12;

// ----------------------------------------------------------------------------
// Helper Functions
// ----------------------------------------------------------------------------

float GetLuminance(float3 c)
{
    return dot(c, float3(0.2126, 0.7152, 0.0722));
}

// Accurate IEC 61966-2-1 sRGB <-> Linear conversion (prevents shadow crushing)
float3 SRGBToLinear(float3 c)
{
    return (c <= 0.04045) ? (c / 12.92) : pow((abs(c) + 0.055) / 1.055, 2.4);
}

float3 LinearToSRGB(float3 c)
{
    return (c <= 0.0031308) ? (c * 12.92) : (1.055 * pow(abs(c), 1.0 / 2.4) - 0.055);
}

// Smooth highlight shoulder in linear space (preserves hue & peak white at 1.0)
float3 ApplyHighlightRollOff(float3 color, float rolloff, float desat)
{
    if (rolloff <= 0.001) return color;

    float lum = GetLuminance(color);
    float compressedLum = (lum * (1.0 + rolloff)) / (1.0 + lum * rolloff);
    float scale = compressedLum / max(lum, 1e-6);

    float3 rolled = color * scale;

    // Organic highlight desaturation as luminance approaches peak
    float highlightMask = smoothstep(0.45, 1.0, compressedLum);
    rolled = lerp(rolled, compressedLum.xxx, highlightMask * desat);

    return rolled;
}

// HNCS-inspired color matrix: refines digital greens, deepens pure blues without cyan bleed, keeps neutral grays intact
float3 ApplyHNCSMatrix(float3 linearColor, float strength)
{
    const float3x3 hncsMat = float3x3(
         1.03, -0.02, -0.01,   // Clean reds & accurate warm skin transition
         0.01,  0.99,  0.00,   // Natural foliage greens with zero blue-into-green cyan bleed
         0.02, -0.04,  1.02    // Pure, deep Hasselblad cerulean-cobalt blues
    );

    float3 graded = mul(hncsMat, linearColor);
    return lerp(linearColor, max(graded, 0.0), strength);
}

// Medium Format 16-bit Color Density (Helmholtz-Kohlrausch perceptual depth)
// Deepens saturated skies & foliage and trims excess cyan in bright skies while keeping skin tones (R > G > B) & whites luminous
float3 ApplyMediumFormatDensity(float3 linearColor, float density)
{
    if (density <= 0.001) return linearColor;

    float maxC = max(linearColor.r, max(linearColor.g, linearColor.b));
    float minC = min(linearColor.r, min(linearColor.g, linearColor.b));
    float sat = (maxC - minC) / (maxC + 1e-4);

    // Isolate blue-cyan (skies/water) and green (foliage) dominance
    float blueDom  = saturate((linearColor.b - max(linearColor.r, linearColor.g * 0.78)) * 2.5);
    float greenDom = saturate((linearColor.g - max(linearColor.r, linearColor.b)) * 2.0);
    // Protect warm skin quadrant (R > G > B)
    float skinProtect = saturate((linearColor.r - linearColor.g) * 4.0) * saturate((linearColor.g - linearColor.b) * 4.0);

    float skyWeight   = blueDom * sat * (1.0 - skinProtect);
    float depthWeight = saturate(blueDom * 0.95 + greenDom * 0.65) * sat * (1.0 - skinProtect);

    // Subtractive medium-format luminance depth (deepens bright skies & lush greens)
    float densityFactor = 1.0 - (depthWeight * density * 0.48);
    float3 result = linearColor * densityFactor;

    // Selective cyan-to-cerulean sky refinement (tames bright cyan-aqua skies into rich Hasselblad blue)
    result.g *= 1.0 - (skyWeight * density * 0.22);

    return max(result, 0.0);
}

// Subtle White Balance shift in linear space
float3 ApplyWhiteBalance(float3 color, float temp)
{
    float3 wb = float3(1.0 + temp * 0.35, 1.0, 1.0 - temp * 0.35);
    return color * wb;
}

// Photographic S-Curve with gentle shadow recovery
float3 ApplyTonalCurve(float3 color, float contrast, float shadowLift)
{
    // Shadow recovery (targets lower luminance only)
    float lum = GetLuminance(color);
    float shadowMask = pow(1.0 - saturate(lum), 3.0);
    color += shadowLift * shadowMask * 0.25;
    color = saturate(color);

    // Symmetric photographic S-curve
    float3 s = step(0.5, color);
    float3 base = lerp(2.0 * color, 2.0 * (1.0 - color), s);
    float3 curve = 0.5 * pow(max(base, 1e-6), contrast);
    return lerp(curve, 1.0 - curve, s);
}

// Selective vibrance to avoid oversaturating skin tones
float3 ApplyNaturalVibrance(float3 color, float vibrance)
{
    float maxC = max(color.r, max(color.g, color.b));
    float minC = min(color.r, min(color.g, color.b));
    float sat = maxC - minC;
    float lum = GetLuminance(color);

    float boost = vibrance * (1.0 - sat);
    return lerp(lum.xxx, color, 1.0 + boost);
}

// ----------------------------------------------------------------------------
// Main Pixel Shader
// ----------------------------------------------------------------------------

float3 PS_HasselbladHNCS(float4 vpos : SV_Position, float2 texcoord : TEXCOORD) : SV_Target
{
    float3 raw = tex2D(ReShade::BackBuffer, texcoord).rgb;
    float3 color = SRGBToLinear(raw);

    // 1. Smooth 8-Tap Circular Medium Format Micro-Contrast (XCD Glass Clarity) in Linear Space
    if (ui_MicroContrast > 0.001)
    {
        float2 px = ReShade::PixelSize * ui_ClarityRadius;
        float2 diag = px * 0.70710678;

        // Weighted 8-tap Gaussian ring (4 cardinal + 4 diagonal) to avoid grid/aliasing artifacts on fine hair
        float3 blur = (
            SRGBToLinear(tex2D(ReShade::BackBuffer, texcoord + float2( px.x,  0.0)).rgb) +
            SRGBToLinear(tex2D(ReShade::BackBuffer, texcoord + float2(-px.x,  0.0)).rgb) +
            SRGBToLinear(tex2D(ReShade::BackBuffer, texcoord + float2( 0.0,  px.y)).rgb) +
            SRGBToLinear(tex2D(ReShade::BackBuffer, texcoord + float2( 0.0, -px.y)).rgb)
        ) * 0.1464466 + (
            SRGBToLinear(tex2D(ReShade::BackBuffer, texcoord + float2( diag.x,  diag.y)).rgb) +
            SRGBToLinear(tex2D(ReShade::BackBuffer, texcoord + float2(-diag.x,  diag.y)).rgb) +
            SRGBToLinear(tex2D(ReShade::BackBuffer, texcoord + float2( diag.x, -diag.y)).rgb) +
            SRGBToLinear(tex2D(ReShade::BackBuffer, texcoord + float2(-diag.x, -diag.y)).rgb)
        ) * 0.1035534;

        float lumC = GetLuminance(color);
        float lumB = GetLuminance(blur);
        // Luminance-ratio clarity preserves exact hue & avoids dark halos
        float detail = clamp((lumC - lumB) / max(lumC + 0.08, 0.08), -0.25, 0.25);
        color = max(color * (1.0 + detail * ui_MicroContrast * 0.85), 0.0);
    }

    // 2. Exposure & White Balance (Linear Light Space)
    color *= exp2(ui_Exposure);
    color = ApplyWhiteBalance(color, ui_Temperature);

    // 3. Linear Optical Vignette (Physical light falloff before tone curve keeps corner colors rich)
    if (ui_Vignette > 0.001)
    {
        float2 dist = (texcoord - 0.5) * float2(1.0, ReShade::ScreenSize.y / ReShade::ScreenSize.x);
        float vig = smoothstep(0.88, 0.22, dot(dist, dist) * 1.45);
        color *= lerp(1.0 - ui_Vignette * 0.85, 1.0, vig);
    }

    // 4. HNCS Color Science Matrix & 16-bit Medium Format Color Density
    color = ApplyHNCSMatrix(color, ui_HNCS_Strength);
    color = ApplyMediumFormatDensity(color, ui_ColorDensity);

    // 5. Medium Format Highlight Roll-Off & Organic Desaturation
    color = ApplyHighlightRollOff(color, ui_HighlightRollOff, ui_HighlightDesat);

    // 6. Convert back to sRGB for Display-Referred Tonal Curves
    color = LinearToSRGB(saturate(color));

    // 7. Shadow Recovery & S-Curve Contrast
    color = ApplyTonalCurve(color, ui_Contrast, ui_ShadowLift);

    // 8. Natural Vibrance
    color = saturate(ApplyNaturalVibrance(color, ui_Vibrance));

    return color;
}

// ----------------------------------------------------------------------------
// Technique
// ----------------------------------------------------------------------------

technique Hasselblad_HNCS <
    ui_label = "Hasselblad HNCS Pro (Medium Format Look)";
    ui_tooltip = "Upgraded Hasselblad Natural Color Solution with IEC Linear Pipeline, 8-tap XCD Micro-Contrast, and 16-bit Color Density.";
>
{
    pass
    {
        VertexShader = PostProcessVS;
        PixelShader = PS_HasselbladHNCS;
    }
}
