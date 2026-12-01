#include "ReShade.fxh"

// ============================================================================
// HELESTHETIC CURVE ULTIMATE v2.0 (PRO COLOR-SCIENCE UPGRADE)
// - Monotone Cubic Hermite Spline (Fritsch-Carlson / PCHIP) - Zero Overshoot
// - 512-Step 1D RGBA16F LUT with Exact Half-Texel Alignment
// - Oklab Perceptual Luminosity Mode + Classic sRGB Luminosity + Normal RGB
// - Per-Channel RGB Black/White Tint (Split-Tone Extremes)
// - Triangular IGN Output Dithering (Zero 8-Bit Banding)
// - Optimized Pass 3 (Zero Wasted HUD ALU When Overlay Is Closed)
// - 100% Backward Compatible with All Existing Presets (PhotoshopCurves)
// ============================================================================

// ============================================================================
// INTERNAL STATE: AUTO-DETECT GSHADE/RESHADE MENU
// ============================================================================

uniform bool IsOverlayOpen < source = "overlay_open"; >;

// ============================================================================
// 0. PRESET & BLENDING MODE
// ============================================================================

uniform int PresetSelector <
    ui_type = "combo";
    ui_label = "Curve Preset";
    ui_items = "Custom Only (Sliders Below)\0"
               "1. Punchy S-Curve (Crisp Contrast)\0"
               "2. Matte Film Fade (Lifted Blacks)\0"
               "3. Teal & Orange (Hollywood Split-Tone)\0"
               "4. Crisp Commercial (Bright & Clean)\0";
    ui_tooltip = "Select a professional curve preset. Exact parameter values are displayed live on the telemetry panel below the graph.";
    ui_text = "PRESET PARAMETER RECIPES (1:1 with Sliders):\n"
              "1. Punchy S-Curve : CON +0.45 | GAM  0.00 | BLK  0.00 | WHT  0.00\n"
              "2. Matte Film Fade: CON +0.25 | GAM +0.05 | BLK +0.18 | WHT -0.15 | R(-0.04,+0.04,+0.05) G(-0.04,0,0) B(+0.05,-0.04,-0.10)\n"
              "3. Teal & Orange  : CON +0.25 | R(-0.20,+0.10,+0.25) | G(+0.05,0,-0.08) | B(+0.30,-0.10,-0.35)\n"
              "4. Crisp Commercial: CON +0.20 | GAM +0.18 | R(-0.04,+0.04,+0.10) | G(0,0,+0.05) | B(+0.10,-0.04,-0.05)";
    ui_category = "0. Preset & Blending Mode";
> = 0;

uniform float PresetStrength <
    ui_type = "slider";
    ui_min = 0.0; ui_max = 1.0;
    ui_label = "Overall Grading Strength";
    ui_tooltip = "Controls overall strength of the curve effect (0.0 = Off, 1.0 = Full).";
    ui_category = "0. Preset & Blending Mode";
> = 1.0;

uniform bool AllowCustomOnPreset <
    ui_label = "Allow Slider Tweaks on Presets";
    ui_tooltip = "When enabled, sliders below act as fine-tuning offsets on top of the selected preset.";
    ui_category = "0. Preset & Blending Mode";
> = true;

uniform int CurveMode <
    ui_type = "combo";
    ui_label = "Active Channels";
    ui_items = "Master Only\0RGB Channels Only\0Master + RGB Channels\0";
    ui_category = "0. Preset & Blending Mode";
> = 2;

uniform int MasterBlendMode <
    ui_type = "combo";
    ui_label = "Master Curve Blend Mode";
    ui_items = "Normal (RGB Linked - Boosts Saturation)\0"
               "Luminosity Classic (sRGB - Preserves Color)\0"
               "Perceptual Luminosity (Oklab L - Best Color Accuracy)\0";
    ui_tooltip = "Normal: contrast also increases color saturation.\n"
                 "Luminosity Classic: preserves color in sRGB space (backward compatible with legacy presets).\n"
                 "Perceptual Luminosity (Oklab L): preserves skin and sky hue & saturation most accurately.";
    ui_category = "0. Preset & Blending Mode";
> = 2;

uniform bool EnableDithering <
    ui_label = "Enable Output Dithering (Anti-Banding)";
    ui_tooltip = "Applies ultra-fine triangular dithering to prevent 8-bit color banding on smooth gradients.";
    ui_category = "0. Preset & Blending Mode";
> = true;

// ============================================================================
// 1. MASTER CURVE (PARAMETRIC SLIDERS - 0.0 IS NEUTRAL)
// ============================================================================

uniform float MasterContrast <
    ui_type = "slider";
    ui_min = -1.0; ui_max = 1.0;
    ui_label = "S-Curve Contrast";
    ui_category = "1. Master Curve (Parametric Luminance)";
> = 0.0;

uniform float MasterGamma <
    ui_type = "slider";
    ui_min = -1.0; ui_max = 1.0;
    ui_label = "Midtone Brightness (Gamma)";
    ui_category = "1. Master Curve (Parametric Luminance)";
> = 0.0;

uniform float MasterBlackFade <
    ui_type = "slider";
    ui_min = -0.5; ui_max = 0.5;
    ui_label = "Black Point (Crush / Matte Fade)";
    ui_category = "1. Master Curve (Parametric Luminance)";
> = 0.0;

uniform float MasterWhiteRoll <
    ui_type = "slider";
    ui_min = -0.5; ui_max = 0.5;
    ui_label = "White Point (Roll-Off / Boost)";
    ui_category = "1. Master Curve (Parametric Luminance)";
> = 0.0;

// ============================================================================
// 2. RED CHANNEL (3-WAY OFFSET + BLACK/WHITE TINT - 0.0 IS NEUTRAL)
// ============================================================================

uniform float RedShadows <
    ui_type = "slider";
    ui_min = -1.0; ui_max = 1.0;
    ui_label = "Red Shadows (Cyan <-> Red)";
    ui_category = "2. Red Channel Curve (Cyan <-> Red)";
> = 0.0;

uniform float RedMidtones <
    ui_type = "slider";
    ui_min = -1.0; ui_max = 1.0;
    ui_label = "Red Midtones (Cyan <-> Red)";
    ui_category = "2. Red Channel Curve (Cyan <-> Red)";
> = 0.0;

uniform float RedHighlights <
    ui_type = "slider";
    ui_min = -1.0; ui_max = 1.0;
    ui_label = "Red Highlights (Cyan <-> Red)";
    ui_category = "2. Red Channel Curve (Cyan <-> Red)";
> = 0.0;

uniform float RedBlackTint <
    ui_type = "slider";
    ui_min = -0.25; ui_max = 0.25;
    ui_label = "Red Black Point Tint (Matte Shadow)";
    ui_category = "2. Red Channel Curve (Cyan <-> Red)";
> = 0.0;

uniform float RedWhiteTint <
    ui_type = "slider";
    ui_min = -0.25; ui_max = 0.25;
    ui_label = "Red White Point Tint (Highlight Roll)";
    ui_category = "2. Red Channel Curve (Cyan <-> Red)";
> = 0.0;

// ============================================================================
// 3. GREEN CHANNEL (3-WAY OFFSET + BLACK/WHITE TINT - 0.0 IS NEUTRAL)
// ============================================================================

uniform float GreenShadows <
    ui_type = "slider";
    ui_min = -1.0; ui_max = 1.0;
    ui_label = "Green Shadows (Magenta <-> Green)";
    ui_category = "3. Green Channel Curve (Magenta <-> Green)";
> = 0.0;

uniform float GreenMidtones <
    ui_type = "slider";
    ui_min = -1.0; ui_max = 1.0;
    ui_label = "Green Midtones (Magenta <-> Green)";
    ui_category = "3. Green Channel Curve (Magenta <-> Green)";
> = 0.0;

uniform float GreenHighlights <
    ui_type = "slider";
    ui_min = -1.0; ui_max = 1.0;
    ui_label = "Green Highlights (Magenta <-> Green)";
    ui_category = "3. Green Channel Curve (Magenta <-> Green)";
> = 0.0;

uniform float GreenBlackTint <
    ui_type = "slider";
    ui_min = -0.25; ui_max = 0.25;
    ui_label = "Green Black Point Tint (Matte Shadow)";
    ui_category = "3. Green Channel Curve (Magenta <-> Green)";
> = 0.0;

uniform float GreenWhiteTint <
    ui_type = "slider";
    ui_min = -0.25; ui_max = 0.25;
    ui_label = "Green White Point Tint (Highlight Roll)";
    ui_category = "3. Green Channel Curve (Magenta <-> Green)";
> = 0.0;

// ============================================================================
// 4. BLUE CHANNEL (3-WAY OFFSET + BLACK/WHITE TINT - 0.0 IS NEUTRAL)
// ============================================================================

uniform float BlueShadows <
    ui_type = "slider";
    ui_min = -1.0; ui_max = 1.0;
    ui_label = "Blue Shadows (Yellow <-> Blue)";
    ui_category = "4. Blue Channel Curve (Yellow <-> Blue)";
> = 0.0;

uniform float BlueMidtones <
    ui_type = "slider";
    ui_min = -1.0; ui_max = 1.0;
    ui_label = "Blue Midtones (Yellow <-> Blue)";
    ui_category = "4. Blue Channel Curve (Yellow <-> Blue)";
> = 0.0;

uniform float BlueHighlights <
    ui_type = "slider";
    ui_min = -1.0; ui_max = 1.0;
    ui_label = "Blue Highlights (Yellow <-> Blue)";
    ui_category = "4. Blue Channel Curve (Yellow <-> Blue)";
> = 0.0;

uniform float BlueBlackTint <
    ui_type = "slider";
    ui_min = -0.25; ui_max = 0.25;
    ui_label = "Blue Black Point Tint (Matte Shadow)";
    ui_category = "4. Blue Channel Curve (Yellow <-> Blue)";
> = 0.0;

uniform float BlueWhiteTint <
    ui_type = "slider";
    ui_min = -0.25; ui_max = 0.25;
    ui_label = "Blue White Point Tint (Highlight Roll)";
    ui_category = "4. Blue Channel Curve (Yellow <-> Blue)";
> = 0.0;

// ============================================================================
// 5. GRAPH HUD, READOUT PANEL & HISTOGRAM SETTINGS
// ============================================================================

uniform int OverlayVisibilityMode <
    ui_type = "combo";
    ui_label = "HUD Visibility Mode";
    ui_items = "Auto-Hide (Show Only When GShade Menu is Open)\0"
               "Always Visible (Show Even When Menu is Closed)\0"
               "Hidden (Off)\0";
    ui_category = "5. Graph & Histogram HUD";
> = 0;

uniform bool ShowReadoutPanel <
    ui_label = "Show Telemetry Panel (Mini-Bars + Numbers)";
    ui_tooltip = "Displays visual mini-bars and exact numeric readouts beneath the curve graph.";
    ui_category = "5. Graph & Histogram HUD";
> = true;

uniform int HistogramMode <
    ui_type = "combo";
    ui_label = "Histogram Display Mode";
    ui_items = "Off\0Luminance (Grey)\0RGB Parade (Color Overlap)\0Luminance + RGB\0";
    ui_category = "5. Graph & Histogram HUD";
> = 3;

uniform bool HistogramPostGrade <
    ui_label = "Show Post-Grading Histogram";
    ui_category = "5. Graph & Histogram HUD";
> = true;

uniform float HistogramScale <
    ui_type = "slider";
    ui_min = 0.5; ui_max = 5.0;
    ui_label = "Histogram Height Scale";
    ui_category = "5. Graph & Histogram HUD";
> = 1.8;

uniform float OverlaySize <
    ui_type = "slider";
    ui_min = 180.0; ui_max = 600.0;
    ui_label = "Graph Size (Pixels)";
    ui_category = "5. Graph & Histogram HUD";
> = 260.0;

uniform float2 OverlayPos <
    ui_type = "slider";
    ui_min = 0.0; ui_max = 1.0;
    ui_label = "Graph Screen Position (X, Y)";
    ui_category = "5. Graph & Histogram HUD";
> = float2(0.03, 0.05);

uniform float OverlayOpacity <
    ui_type = "slider";
    ui_min = 0.2; ui_max = 1.0;
    ui_label = "Graph Opacity";
    ui_category = "5. Graph & Histogram HUD";
> = 0.92;

// ============================================================================
// 6. PRO DIAGNOSTICS (EYEDROPPER, CLIPPING, SPLIT SCREEN)
// ============================================================================

uniform bool EnableEyedropper <
    ui_label = "Enable Color Picker / Eyedropper";
    ui_category = "6. Pro Tools (Picker, Clipping, Split)";
> = false;

uniform float2 EyedropperPos <
    ui_type = "slider";
    ui_min = 0.0; ui_max = 1.0;
    ui_label = "Eyedropper Screen Position (X, Y)";
    ui_category = "6. Pro Tools (Picker, Clipping, Split)";
> = float2(0.5, 0.5);

uniform bool ShowClippingWarning <
    ui_label = "Show Shadow/Highlight Clipping Warning";
    ui_category = "6. Pro Tools (Picker, Clipping, Split)";
> = false;

uniform float2 ClippingThresholds <
    ui_type = "slider";
    ui_min = 0.001; ui_max = 0.05;
    ui_label = "Clipping Threshold (Shadow, Highlight)";
    ui_category = "6. Pro Tools (Picker, Clipping, Split)";
> = float2(0.005, 0.005);

uniform int SplitScreenMode <
    ui_type = "combo";
    ui_label = "Before / After Split Screen";
    ui_items = "Off\0Vertical Split (Left = Before)\0Horizontal Split (Top = Before)\0Diagonal Split\0";
    ui_category = "6. Pro Tools (Picker, Clipping, Split)";
> = 0;

uniform float SplitPosition <
    ui_type = "slider";
    ui_min = 0.0; ui_max = 1.0;
    ui_label = "Split Screen Position";
    ui_category = "6. Pro Tools (Picker, Clipping, Split)";
> = 0.5;

uniform bool KeepSplitScreenOnHide <
    ui_label = "Keep Split Screen Visible When Menu Closes";
    ui_tooltip = "Allows clean Before/After screenshots when the GShade menu is closed without showing the graph HUD.";
    ui_category = "6. Pro Tools (Picker, Clipping, Split)";
> = true;

// ============================================================================
// TEXTURES & SAMPLERS (512-STEP 1D LUT & 64-BIN HISTOGRAM)
// ============================================================================

#define LUT_SIZE 512
#define HIST_BINS 64

texture TexCurveLUT { Width = LUT_SIZE; Height = 1; Format = RGBA16F; };
sampler SamplerCurveLUT { Texture = TexCurveLUT; MinFilter = LINEAR; MagFilter = LINEAR; AddressU = CLAMP; AddressV = CLAMP; };

texture TexHistogram { Width = HIST_BINS; Height = 1; Format = RGBA16F; };
sampler SamplerHistogram { Texture = TexHistogram; MinFilter = LINEAR; MagFilter = LINEAR; AddressU = CLAMP; AddressV = CLAMP; };

bool IsHudVisible()
{
    if (OverlayVisibilityMode == 0)
        return IsOverlayOpen;
    else if (OverlayVisibilityMode == 1)
        return true;
    return false;
}

// Exact half-texel coordinate mapping so 0.0 hits texel 0 center and 1.0 hits texel (LUT_SIZE-1) center
float LUTCoord(float x)
{
    return (saturate(x) * float(LUT_SIZE - 1) + 0.5) / float(LUT_SIZE);
}

// ============================================================================
// COLOR SPACE HELPERS (EXACT sRGB <-> LINEAR & OKLAB PERCEPTUAL LUMINOSITY)
// ============================================================================

float3 SRGBToLinear(float3 c)
{
    c = saturate(c);
    float3 lo = c / 12.92;
    float3 hi = pow((c + 0.055) / 1.055, 2.4);
    return lerp(lo, hi, step(0.04045, c));
}

float3 LinearToSRGB(float3 c)
{
    c = max(c, 0.0);
    float3 lo = c * 12.92;
    float3 hi = 1.055 * pow(c, 1.0 / 2.4) - 0.055;
    return saturate(lerp(lo, hi, step(0.0031308, c)));
}

float3 LinearRGBToOklab(float3 c)
{
    float l = 0.4122214708 * c.r + 0.5363325363 * c.g + 0.0514459929 * c.b;
    float m = 0.2119034982 * c.r + 0.6806995451 * c.g + 0.1073969566 * c.b;
    float s = 0.0883024619 * c.r + 0.2817188376 * c.g + 0.6299787005 * c.b;

    float l_ = pow(max(l, 0.0), 1.0 / 3.0);
    float m_ = pow(max(m, 0.0), 1.0 / 3.0);
    float s_ = pow(max(s, 0.0), 1.0 / 3.0);

    return float3(
        0.2104542553 * l_ + 0.7936177850 * m_ - 0.0040720468 * s_,
        1.9779984951 * l_ - 2.4285922050 * m_ + 0.4505937099 * s_,
        0.0259040371 * l_ + 0.7827717662 * m_ - 0.8086757660 * s_
    );
}

float3 OklabToLinearRGB(float3 lab)
{
    float l_ = lab.x + 0.3963377774 * lab.y + 0.2158037573 * lab.z;
    float m_ = lab.x - 0.1055613458 * lab.y - 0.0638541728 * lab.z;
    float s_ = lab.x - 0.0894841775 * lab.y - 1.2914855480 * lab.z;

    float l = l_ * l_ * l_;
    float m = m_ * m_ * m_;
    float s = s_ * s_ * s_;

    return float3(
        +4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s,
        -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s,
        -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s
    );
}

// Soft gamut compression in Linear RGB to keep hue intact when Oklab L shifts
float3 SoftClampLinearGamut(float3 linCol)
{
    float y = saturate(dot(linCol, float3(0.2126, 0.7152, 0.0722)));
    float minC = min(min(linCol.r, linCol.g), linCol.b);
    float maxC = max(max(linCol.r, linCol.g), linCol.b);

    if (minC < 0.0)
        linCol = y + ((linCol - y) * y) / max(y - minC, 1e-5);
    if (maxC > 1.0)
        linCol = y + ((linCol - y) * (1.0 - y)) / max(maxC - y, 1e-5);

    return saturate(linCol);
}

// Triangular Interleaved Gradient Noise (IGN) for 8-bit anti-banding
float3 ApplyTriangularDither(float3 color, float2 vposXY)
{
    float n1 = frac(52.9829189 * frac(dot(vposXY, float2(0.06711056, 0.00583715))));
    float n2 = frac(52.9829189 * frac(dot(vposXY + float2(17.0, 59.0), float2(0.06711056, 0.00583715))));
    float tri = (n1 + n2 - 1.0) / 255.0; // Triangular PDF in [-1/255, +1/255]
    return saturate(color + tri);
}

// ============================================================================
// UNIFIED PARAMETER & MONOTONE PCHIP SPLINE MATH (ZERO OVERSHOOT)
// ============================================================================

float HarmonicTangent(float d0, float d1)
{
    if (d0 * d1 <= 0.0)
        return 0.0;
    return (2.0 * d0 * d1) / (d0 + d1);
}

// Fritsch-Carlson Monotone Cubic Hermite Interpolation (PCHIP) on 5 uniform knots
float EvaluateCurveMath(float x, float4 pts, float whitePt)
{
    x = saturate(x);
    float p[5] = { pts.x, pts.y, pts.z, pts.w, whitePt };

    // Secant slopes across the 4 uniform intervals (unit-spaced in segment space)
    float d0 = p[1] - p[0];
    float d1 = p[2] - p[1];
    float d2 = p[3] - p[2];
    float d3 = p[4] - p[3];

    // Monotone tangents (guaranteed alpha, beta < 2.0 -> zero overshoot or inversion)
    float m[5];
    m[1] = HarmonicTangent(d0, d1);
    m[2] = HarmonicTangent(d1, d2);
    m[3] = HarmonicTangent(d2, d3);
    m[0] = d0;
    m[4] = d3;

    float scaledX = x * 4.0;
    int seg = clamp(int(floor(scaledX)), 0, 3);
    float t = scaledX - float(seg);

    float t2 = t * t;
    float t3 = t2 * t;

    float h00 =  2.0 * t3 - 3.0 * t2 + 1.0;
    float h10 =        t3 - 2.0 * t2 + t;
    float h01 = -2.0 * t3 + 3.0 * t2;
    float h11 =        t3 -       t2;

    return saturate(h00 * p[seg] + h10 * m[seg] + h01 * p[seg + 1] + h11 * m[seg + 1]);
}

// Lightweight activeMode resolver for Pass 3 when HUD is hidden
int GetActiveModeFast()
{
    if (PresetSelector == 1)
        return AllowCustomOnPreset ? CurveMode : 0;
    if (PresetSelector >= 2 && PresetSelector <= 4)
        return 2;
    return CurveMode;
}

// Resolves final Parametric & 3-Way RGB values (used by both Curve Math and HUD Readout!)
void GetEffectiveSliderValues(
    out float4 mParam, // x: Contrast, y: Gamma, z: BlackFade, w: WhiteRoll
    out float3 rParam, // x: Shadows,  y: Midtones, z: Highlights
    out float3 gParam,
    out float3 bParam,
    out int activeMode)
{
    mParam = float4(0.0, 0.0, 0.0, 0.0);
    rParam = float3(0.0, 0.0, 0.0);
    gParam = float3(0.0, 0.0, 0.0);
    bParam = float3(0.0, 0.0, 0.0);
    activeMode = CurveMode;

    if (PresetSelector == 1) // 1. Punchy S-Curve
    {
        mParam = float4(0.45, 0.00, 0.00, 0.00);
        activeMode = AllowCustomOnPreset ? CurveMode : 0;
    }
    else if (PresetSelector == 2) // 2. Matte Film Fade
    {
        mParam = float4(0.25, 0.05, 0.18, -0.15);
        rParam = float3(-0.04, 0.04, 0.05);
        gParam = float3(-0.04, 0.00, 0.00);
        bParam = float3( 0.05, -0.04, -0.10);
        activeMode = 2;
    }
    else if (PresetSelector == 3) // 3. Teal & Orange
    {
        mParam = float4(0.25, 0.00, 0.00, 0.00);
        rParam = float3(-0.20, 0.10, 0.25);
        gParam = float3( 0.05, 0.00, -0.08);
        bParam = float3( 0.30, -0.10, -0.35);
        activeMode = 2;
    }
    else if (PresetSelector == 4) // 4. Crisp Commercial
    {
        mParam = float4(0.20, 0.18, 0.00, 0.00);
        rParam = float3(-0.04, 0.04, 0.10);
        gParam = float3( 0.00, 0.00, 0.05);
        bParam = float3( 0.10, -0.04, -0.05);
        activeMode = 2;
    }

    // Add Custom Sliders as Offset (or primary values when PresetSelector == 0)
    if (PresetSelector == 0 || AllowCustomOnPreset)
    {
        mParam += float4(MasterContrast, MasterGamma, MasterBlackFade, MasterWhiteRoll);
        rParam += float3(RedShadows, RedMidtones, RedHighlights);
        gParam += float3(GreenShadows, GreenMidtones, GreenHighlights);
        bParam += float3(BlueShadows, BlueMidtones, BlueHighlights);
    }

    // Clamp to slider limits & apply Overall Grading Strength
    mParam.xy = clamp(mParam.xy, -1.0, 1.0) * PresetStrength;
    mParam.zw = clamp(mParam.zw, -0.5, 0.5) * PresetStrength;
    rParam = clamp(rParam, -1.0, 1.0) * PresetStrength;
    gParam = clamp(gParam, -1.0, 1.0) * PresetStrength;
    bParam = clamp(bParam, -1.0, 1.0) * PresetStrength;
}

// Converts effective slider values into 5-point spline anchors
void GetActiveCurveParams(
    out float4 mPts, out float mW,
    out float4 rPts, out float rW,
    out float4 gPts, out float gW,
    out float4 bPts, out float bW,
    out int activeMode)
{
    float4 mParam;
    float3 rParam, gParam, bParam;
    GetEffectiveSliderValues(mParam, rParam, gParam, bParam, activeMode);

    float4 defPts = float4(0.0, 0.25, 0.5, 0.75);
    float  defW   = 1.0;

    float cOffset = mParam.x * 0.16;
    float gOffset = mParam.y * 0.22;

    float4 masterDelta = float4(
        mParam.z * 0.40,
        -cOffset + (gOffset * 0.55) + (mParam.z * 0.12),
        gOffset,
        cOffset + (gOffset * 0.55) + (mParam.w * 0.12)
    );
    float masterWhiteDelta = mParam.w * 0.40;

    mPts = clamp(defPts + masterDelta, -0.25, 1.25);
    mW   = clamp(defW + masterWhiteDelta, 0.0, 1.25);

    // Optional per-channel Black/White tinting (active when Custom or AllowCustomOnPreset)
    float tintScale = (PresetSelector == 0 || AllowCustomOnPreset) ? (0.40 * PresetStrength) : 0.0;
    float rBlk = clamp(RedBlackTint,   -0.25, 0.25) * tintScale;
    float gBlk = clamp(GreenBlackTint, -0.25, 0.25) * tintScale;
    float bBlk = clamp(BlueBlackTint,  -0.25, 0.25) * tintScale;
    float rWht = clamp(RedWhiteTint,   -0.25, 0.25) * tintScale;
    float gWht = clamp(GreenWhiteTint, -0.25, 0.25) * tintScale;
    float bWht = clamp(BlueWhiteTint,  -0.25, 0.25) * tintScale;

    float rgbScale = 0.20;
    float4 rDelta = float4(rBlk, rParam.x * rgbScale + rParam.y * 0.05 + rBlk * 0.25, rParam.y * rgbScale, rParam.z * rgbScale + rParam.y * 0.05 + rWht * 0.25);
    float4 gDelta = float4(gBlk, gParam.x * rgbScale + gParam.y * 0.05 + gBlk * 0.25, gParam.y * rgbScale, gParam.z * rgbScale + gParam.y * 0.05 + gWht * 0.25);
    float4 bDelta = float4(bBlk, bParam.x * rgbScale + bParam.y * 0.05 + bBlk * 0.25, bParam.y * rgbScale, bParam.z * rgbScale + bParam.y * 0.05 + bWht * 0.25);

    rPts = clamp(defPts + rDelta, 0.0, 1.0); rW = clamp(defW + rWht, 0.0, 1.0);
    gPts = clamp(defPts + gDelta, 0.0, 1.0); gW = clamp(defW + gWht, 0.0, 1.0);
    bPts = clamp(defPts + bDelta, 0.0, 1.0); bW = clamp(defW + bWht, 0.0, 1.0);
}

float3 ApplyGradeFromLUT(float3 color, int activeMode)
{
    color = saturate(color);

    if (activeMode == 1 || activeMode == 2)
    {
        color.r = tex2Dlod(SamplerCurveLUT, float4(LUTCoord(color.r), 0.5, 0.0, 0.0)).r;
        color.g = tex2Dlod(SamplerCurveLUT, float4(LUTCoord(color.g), 0.5, 0.0, 0.0)).g;
        color.b = tex2Dlod(SamplerCurveLUT, float4(LUTCoord(color.b), 0.5, 0.0, 0.0)).b;
    }

    if (activeMode == 0 || activeMode == 2)
    {
        if (MasterBlendMode == 0)
        {
            color.r = tex2Dlod(SamplerCurveLUT, float4(LUTCoord(color.r), 0.5, 0.0, 0.0)).a;
            color.g = tex2Dlod(SamplerCurveLUT, float4(LUTCoord(color.g), 0.5, 0.0, 0.0)).a;
            color.b = tex2Dlod(SamplerCurveLUT, float4(LUTCoord(color.b), 0.5, 0.0, 0.0)).a;
        }
        else if (MasterBlendMode == 1)
        {
            // Classic sRGB Luminosity (preserves backward compatibility with existing presets)
            float lumaIn = dot(color, float3(0.2126, 0.7152, 0.0722));
            float lumaOut = tex2Dlod(SamplerCurveLUT, float4(LUTCoord(lumaIn), 0.5, 0.0, 0.0)).a;
            float lumaDiff = lumaOut - lumaIn;
            color = color + lumaDiff;

            float newLuma = dot(color, float3(0.2126, 0.7152, 0.0722));
            float minComp = min(min(color.r, color.g), color.b);
            float maxComp = max(max(color.r, color.g), color.b);
            if (minComp < 0.0)
                color = newLuma + ((color - newLuma) * newLuma) / max(newLuma - minComp, 1e-5);
            if (maxComp > 1.0)
                color = newLuma + ((color - newLuma) * (1.0 - newLuma)) / max(maxComp - newLuma, 1e-5);

            color = saturate(color);
        }
        else
        {
            // Perceptual Luminosity (Oklab L): hue-invariant & natural saturation under contrast
            float3 linCol = SRGBToLinear(color);
            float3 lab = LinearRGBToOklab(linCol);
            lab.x = tex2Dlod(SamplerCurveLUT, float4(LUTCoord(lab.x), 0.5, 0.0, 0.0)).a;
            float3 gradedLin = SoftClampLinearGamut(OklabToLinearRGB(lab));
            color = LinearToSRGB(gradedLin);
        }
    }

    return color;
}

// ============================================================================
// BITMAP PIXEL FONT & MINI-BAR TELEMETRY HELPERS (3x5 BITMASK)
// ============================================================================

// Glyph IDs:
// 0-9: Digits, 10:'+', 11:'-', 12:'.', 13:'C', 14:'O', 15:'N', 16:'G', 17:'A',
// 18:'M', 19:'B', 20:'L', 21:'K', 22:'W', 23:'H', 24:'T', 25:'R', 26:'S'
int GetGlyphMask(int id)
{
    if (id == 0)  return 31599; // 0
    if (id == 1)  return 9362;  // 1
    if (id == 2)  return 29671; // 2
    if (id == 3)  return 29391; // 3
    if (id == 4)  return 23497; // 4
    if (id == 5)  return 31183; // 5
    if (id == 6)  return 31215; // 6
    if (id == 7)  return 29257; // 7
    if (id == 8)  return 31727; // 8
    if (id == 9)  return 31695; // 9
    if (id == 10) return 1488;  // +
    if (id == 11) return 448;   // -
    if (id == 12) return 2;     // .
    if (id == 13) return 31015; // C
    if (id == 14) return 31599; // O
    if (id == 15) return 31597; // N (Fixed: distinct from R)
    if (id == 16) return 31039; // G
    if (id == 17) return 11245; // A
    if (id == 18) return 24429; // M
    if (id == 19) return 31663; // B
    if (id == 20) return 18727; // L
    if (id == 21) return 23469; // K
    if (id == 22) return 23549; // W
    if (id == 23) return 23533; // H
    if (id == 24) return 29842; // T
    if (id == 25) return 27565; // R
    if (id == 26) return 31183; // S
    return 0;
}

float SampleGlyph(int id, float2 relUV)
{
    if (relUV.x < 0.0 || relUV.x >= 1.0 || relUV.y < 0.0 || relUV.y >= 1.0)
        return 0.0;

    int gx = clamp(int(floor(relUV.x * 3.0)), 0, 2);
    int gy = clamp(int(floor(relUV.y * 5.0)), 0, 4);
    int bitIndex = (4 - gy) * 3 + (2 - gx);
    int mask = GetGlyphMask(id);
    return float((mask >> bitIndex) & 1);
}

// Draws "+0.45" or "-0.10" (5 characters: Sign, Ones, Dot, Tenths, Hundredths)
float DrawSignedValue(float2 p, float2 pos, float2 charSize, float spacing, float val)
{
    float2 local = p - pos;
    if (local.y < 0.0 || local.y >= charSize.y || local.x < 0.0)
        return 0.0;

    float stepX = charSize.x + spacing;
    int slot = int(floor(local.x / stepX));
    if (slot < 0 || slot > 4)
        return 0.0;

    float2 inChar = float2((local.x - float(slot) * stepX) / charSize.x, local.y / charSize.y);

    int absInt = int(round(abs(val) * 100.0));
    int d1 = clamp(absInt / 100, 0, 9);
    int d2 = clamp((absInt / 10) % 10, 0, 9);
    int d3 = clamp(absInt % 10, 0, 9);

    int glyph = 0;
    if (slot == 0)      glyph = (val < -0.004) ? 11 : 10; // '-' or '+'
    else if (slot == 1) glyph = d1;
    else if (slot == 2) glyph = 12; // '.'
    else if (slot == 3) glyph = d2;
    else                glyph = d3;

    return SampleGlyph(glyph, inChar);
}

// Draws a 3-letter label (e.g. CON, GAM, BLK, WHT)
float DrawLabel3(float2 p, float2 pos, float2 charSize, float spacing, int c0, int c1, int c2)
{
    float2 local = p - pos;
    if (local.y < 0.0 || local.y >= charSize.y || local.x < 0.0)
        return 0.0;

    float stepX = charSize.x + spacing;
    int slot = int(floor(local.x / stepX));
    if (slot < 0 || slot > 2)
        return 0.0;

    float2 inChar = float2((local.x - float(slot) * stepX) / charSize.x, local.y / charSize.y);
    int glyph = (slot == 0) ? c0 : ((slot == 1) ? c1 : c2);
    return SampleGlyph(glyph, inChar);
}

// Draws a centered bidirectional mini-slider bar [-maxRange .. +maxRange]
float3 DrawMiniBar(float3 bg, float2 p, float2 barMin, float2 barMax, float val, float maxRange, float3 fillColor)
{
    if (p.x < barMin.x || p.x > barMax.x || p.y < barMin.y || p.y > barMax.y)
        return bg;

    float normX = (p.x - barMin.x) / max(barMax.x - barMin.x, 1e-4); // 0..1 (0.5 is center)
    float3 col = float3(0.14, 0.14, 0.17); // Track background

    float normVal = clamp(val / maxRange, -1.0, 1.0) * 0.5; // -0.5 .. +0.5
    float fillStart = min(0.5, 0.5 + normVal);
    float fillEnd   = max(0.5, 0.5 + normVal);

    if (normX >= fillStart && normX <= fillEnd && abs(val) > 0.004)
    {
        col = fillColor;
    }

    // Center zero tick line
    float pxW = 1.0 / max(barMax.x - barMin.x, 1.0);
    if (abs(normX - 0.5) < pxW * 1.2)
    {
        col = float3(0.65, 0.65, 0.70);
    }

    return col;
}

float3 DrawCurveLineFromLUT(float3 bg, float2 uv, int channelIdx, float4 pts, float whitePt, float3 lineColor, float pxSize, bool showEyedropper, float sampleVal)
{
    float4 lutSample = tex2Dlod(SamplerCurveLUT, float4(LUTCoord(uv.x), 0.5, 0.0, 0.0));
    float yCurve = (channelIdx == 0) ? lutSample.r :
                   (channelIdx == 1) ? lutSample.g :
                   (channelIdx == 2) ? lutSample.b : lutSample.a;

    float dist = abs(uv.y - yCurve);
    float lineAlpha = smoothstep(pxSize * 2.2, pxSize * 0.6, dist);
    float3 result = lerp(bg, lineColor, lineAlpha);

    float p[5] = { saturate(pts.x), saturate(pts.y), saturate(pts.z), saturate(pts.w), saturate(whitePt) };
    [unroll]
    for (int i = 0; i < 5; i++)
    {
        float2 ptPos = float2(float(i) * 0.25, p[i]);
        float ptDist = length(uv - ptPos);
        float nodeOuter = smoothstep(pxSize * 5.0, pxSize * 3.5, ptDist);
        float nodeInner = smoothstep(pxSize * 3.0, pxSize * 1.5, ptDist);
        result = lerp(result, float3(0.0, 0.0, 0.0), nodeOuter);
        result = lerp(result, lineColor, nodeInner);
    }

    if (showEyedropper)
    {
        float4 sampleLut = tex2Dlod(SamplerCurveLUT, float4(LUTCoord(sampleVal), 0.5, 0.0, 0.0));
        float sampleY = (channelIdx == 0) ? sampleLut.r :
                        (channelIdx == 1) ? sampleLut.g :
                        (channelIdx == 2) ? sampleLut.b : sampleLut.a;

        float2 pickerPt = float2(sampleVal, sampleY);
        float pickerDist = length(uv - pickerPt);
        float ring = smoothstep(pxSize * 7.5, pxSize * 5.5, pickerDist) - smoothstep(pxSize * 4.5, pxSize * 2.5, pickerDist);
        result = lerp(result, float3(1.0, 0.95, 0.2), saturate(ring));
    }

    return result;
}

// ============================================================================
// PASS 1: BAKE 1D CURVE LUT (512x1, EXACT HALF-TEXEL ALIGNED)
// ============================================================================

float4 PS_BakeCurveLUT(float4 vpos : SV_Position, float2 texcoord : TEXCOORD) : SV_Target
{
    float4 mPts, rPts, gPts, bPts;
    float mW, rW, gW, bW;
    int activeMode;
    GetActiveCurveParams(mPts, mW, rPts, rW, gPts, gW, bPts, bW, activeMode);

    float x = saturate((texcoord.x * float(LUT_SIZE) - 0.5) / float(LUT_SIZE - 1));
    float r = EvaluateCurveMath(x, rPts, rW);
    float g = EvaluateCurveMath(x, gPts, gW);
    float b = EvaluateCurveMath(x, bPts, bW);
    float m = EvaluateCurveMath(x, mPts, mW);

    return float4(r, g, b, m);
}

// ============================================================================
// PASS 2: BUILD HISTOGRAM DATA (64x1, QUASI-RANDOM 24x24 ANTI-ALIASING GRID)
// ============================================================================

float4 PS_BuildHistogram(float4 vpos : SV_Position, float2 texcoord : TEXCOORD) : SV_Target
{
    if (!IsHudVisible() || HistogramMode == 0)
        return float4(0.0, 0.0, 0.0, 0.0);

    int activeMode = GetActiveModeFast();

    float binCenter = saturate((texcoord.x * float(HIST_BINS) - 0.5) / float(HIST_BINS - 1));
    float binRadius = 1.25 / float(HIST_BINS);
    float4 accum = float4(0.0, 0.0, 0.0, 0.0);

    [loop]
    for (int y = 0; y < 24; y++)
    {
        // Golden-ratio horizontal row stagger reduces grid-aliasing & camera-pan flicker
        float rowJitter = frac(float(y) * 0.61803399);
        [loop]
        for (int x = 0; x < 24; x++)
        {
            float2 sampleUV = float2((float(x) + rowJitter) / 24.0, (float(y) + 0.5) / 24.0);
            float3 col = tex2Dlod(ReShade::BackBuffer, float4(sampleUV, 0.0, 0.0)).rgb;

            if (HistogramPostGrade)
            {
                col = ApplyGradeFromLUT(col, activeMode);
            }

            float luma = dot(col, float3(0.2126, 0.7152, 0.0722));
            float4 vals = float4(col, luma);

            float4 weight = saturate(1.0 - abs(vals - binCenter) / binRadius);
            accum += weight;
        }
    }

    return (accum / 576.0) * 6.0;
}

// ============================================================================
// PASS 3: APPLY GRADING, PRO TOOLS, CURVE HUD & TELEMETRY PANEL
// ============================================================================

float4 PS_PhotoshopCurves(float4 vpos : SV_Position, float2 texcoord : TEXCOORD) : SV_Target
{
    float3 origColor = tex2D(ReShade::BackBuffer, texcoord).rgb;
    int activeMode = GetActiveModeFast();

    float3 gradedColor = ApplyGradeFromLUT(origColor, activeMode);

    if (EnableDithering)
    {
        gradedColor = ApplyTriangularDither(gradedColor, vpos.xy);
    }

    float3 finalColor = gradedColor;
    bool hudVisible = IsHudVisible();

    // Clipping Warning (when HUD is visible)
    if (hudVisible && ShowClippingWarning)
    {
        float luma = dot(gradedColor, float3(0.2126, 0.7152, 0.0722));
        float maxC = max(max(gradedColor.r, gradedColor.g), gradedColor.b);
        float minC = min(min(gradedColor.r, gradedColor.g), gradedColor.b);

        if (maxC >= (1.0 - ClippingThresholds.y) || luma >= (1.0 - ClippingThresholds.y))
            finalColor = float3(1.0, 0.1, 0.1);
        else if (minC <= ClippingThresholds.x && luma <= ClippingThresholds.x * 2.0)
            finalColor = float3(0.05, 0.45, 1.0);
    }

    // Split Screen (optionally remains visible when menu closes for clean Before/After captures)
    if (SplitScreenMode > 0 && (hudVisible || KeepSplitScreenOnHide))
    {
        float splitCoord = (SplitScreenMode == 1) ? texcoord.x :
                           (SplitScreenMode == 2) ? texcoord.y :
                           (texcoord.x + texcoord.y) * 0.5;

        if (splitCoord < SplitPosition)
            finalColor = origColor;

        float lineThickness = (SplitScreenMode == 2) ? (1.5 / BUFFER_HEIGHT) : (1.5 / BUFFER_WIDTH);
        if (abs(splitCoord - SplitPosition) < lineThickness)
            finalColor = float3(0.95, 0.95, 0.95);
    }

    if (hudVisible)
    {
        float3 pickedColor = float3(0.0, 0.0, 0.0);
        float pickedLuma = 0.0;

        if (EnableEyedropper)
        {
            pickedColor = tex2Dlod(ReShade::BackBuffer, float4(EyedropperPos, 0.0, 0.0)).rgb;
            pickedLuma = dot(pickedColor, float3(0.2126, 0.7152, 0.0722));

            float2 screenResE = float2(BUFFER_WIDTH, BUFFER_HEIGHT);
            float2 diffPx = abs((texcoord - EyedropperPos) * screenResE);
            float distPx = length(diffPx);

            bool isRing = (distPx >= 7.0 && distPx <= 9.0);
            bool isCross = ((diffPx.x <= 1.0 && diffPx.y >= 4.0 && diffPx.y <= 14.0) ||
                            (diffPx.y <= 1.0 && diffPx.x >= 4.0 && diffPx.x <= 14.0));

            if (isRing || isCross)
                finalColor = float3(1.0, 0.95, 0.2);
        }

        // --- HUD BOX + TELEMETRY PANEL DIMENSIONS ---
        float2 screenRes = float2(BUFFER_WIDTH, BUFFER_HEIGHT);
        float2 pixelPos = texcoord * screenRes;

        float panelHeight = ShowReadoutPanel ? (OverlaySize * 0.62) : 0.0;
        float2 totalSize = float2(OverlaySize, OverlaySize + panelHeight);
        float2 boxOrigin = OverlayPos * max(screenRes - totalSize, float2(1.0, 1.0));
        float2 localPos = pixelPos - boxOrigin;

        // 1. TOP SQUARE: CURVE GRAPH & HISTOGRAM
        if (localPos.x >= 0.0 && localPos.x <= OverlaySize &&
            localPos.y >= 0.0 && localPos.y <= OverlaySize)
        {
            // Compute control points ONLY inside the HUD box (saves ALU on rest of screen!)
            float4 mPts, rPts, gPts, bPts;
            float mW, rW, gW, bW;
            int hudActiveMode;
            GetActiveCurveParams(mPts, mW, rPts, rW, gPts, gW, bPts, bW, hudActiveMode);

            float2 uv = float2(localPos.x / OverlaySize, 1.0 - (localPos.y / OverlaySize));
            float px = 1.0 / OverlaySize;

            float3 hud = float3(0.07, 0.07, 0.08);

            if (HistogramMode > 0)
            {
                float histU = (uv.x * float(HIST_BINS - 1) + 0.5) / float(HIST_BINS);
                float4 histData = tex2Dlod(SamplerHistogram, float4(histU, 0.5, 0.0, 0.0)) * HistogramScale;

                if (HistogramMode == 2 || HistogramMode == 3)
                {
                    float3 rgbFill = smoothstep(uv.y, uv.y - px * 2.0, histData.rgb);
                    float3 rgbEdge = smoothstep(px * 2.5, 0.0, abs(uv.y - histData.rgb));
                    hud += rgbFill * float3(0.32, 0.30, 0.35);
                    hud += rgbEdge * float3(0.75, 0.75, 0.75) * 0.45;
                }

                if (HistogramMode == 1 || HistogramMode == 3)
                {
                    float lumaFill = smoothstep(uv.y, uv.y - px * 2.0, histData.a);
                    float lumaEdge = smoothstep(px * 2.0, 0.0, abs(uv.y - histData.a));
                    float fillStrength = (HistogramMode == 3) ? 0.22 : 0.38;
                    hud = lerp(hud, float3(0.65, 0.65, 0.68), lumaFill * fillStrength);
                    hud = lerp(hud, float3(0.85, 0.85, 0.88), lumaEdge * 0.5);
                }
            }

            float2 gridDist = abs(frac(uv * 4.0 + 0.5) - 0.5) / 4.0;
            float gridMask = smoothstep(px * 1.2, 0.0, min(gridDist.x, gridDist.y));
            hud = lerp(hud, float3(0.25, 0.25, 0.28), gridMask * 0.8);

            if (EnableEyedropper)
            {
                float vLine = smoothstep(px * 1.5, 0.0, abs(uv.x - pickedLuma));
                hud = lerp(hud, float3(1.0, 0.9, 0.2), vLine * 0.45);
            }

            float diagMask = smoothstep(px * 1.5, 0.0, abs(uv.y - uv.x));
            hud = lerp(hud, float3(0.38, 0.38, 0.42), diagMask * 0.7);

            if (hudActiveMode == 1 || hudActiveMode == 2)
            {
                hud = DrawCurveLineFromLUT(hud, uv, 2, bPts, bW, float3(0.25, 0.55, 1.0), px, EnableEyedropper, pickedColor.b);
                hud = DrawCurveLineFromLUT(hud, uv, 1, gPts, gW, float3(0.25, 0.95, 0.35), px, EnableEyedropper, pickedColor.g);
                hud = DrawCurveLineFromLUT(hud, uv, 0, rPts, rW, float3(1.0, 0.3, 0.3),   px, EnableEyedropper, pickedColor.r);
            }
            if (hudActiveMode == 0 || hudActiveMode == 2)
            {
                hud = DrawCurveLineFromLUT(hud, uv, 3, mPts, mW, float3(0.95, 0.95, 0.95), px, EnableEyedropper, pickedLuma);
            }

            if (EnableEyedropper && uv.x >= 0.04 && uv.x <= 0.16 && uv.y >= 0.84 && uv.y <= 0.96)
            {
                hud = pickedColor;
                float swatchBorder = min(min(uv.x - 0.04, 0.16 - uv.x), min(uv.y - 0.84, 0.96 - uv.y));
                if (swatchBorder < px * 1.2)
                    hud = float3(1.0, 1.0, 1.0);
            }

            float border = min(min(uv.x, 1.0 - uv.x), min(uv.y, 1.0 - uv.y));
            if (border < px * 1.5)
            {
                hud = float3(0.55, 0.55, 0.60);
            }

            finalColor = lerp(finalColor, hud, OverlayOpacity);
        }
        // 2. BOTTOM TELEMETRY PANEL: MINI-SLIDER BARS + NUMERIC VALUES + S/M/H HEADER
        else if (ShowReadoutPanel &&
                 localPos.x >= 0.0 && localPos.x <= OverlaySize &&
                 localPos.y > OverlaySize && localPos.y <= totalSize.y)
        {
            // Normalized panel coordinates: p.x in [0..1], p.y in [0..1] from top of panel to bottom
            float2 p = float2(localPos.x / OverlaySize, (localPos.y - OverlaySize) / panelHeight);
            float2 pxP = float2(1.0 / OverlaySize, 1.0 / panelHeight);

            float3 panel = float3(0.055, 0.055, 0.065);

            float4 mParam;
            float3 rParam, gParam, bParam;
            int dummyMode;
            GetEffectiveSliderValues(mParam, rParam, gParam, bParam, dummyMode);

            // 8 Rows total:
            // Rows 0..3: Master CON, GAM, BLK, WHT (Full-width mini bar + digital value)
            // Row 4:     S / M / H Column Header Divider
            // Rows 5..7: R, G, B 3-Column Matrix (Mini bar + digital value for Shadows, Midtones, Highlights)
            float rowH = 1.0 / 8.0;
            int rowIdx = int(floor(p.y / rowH));
            float rowY = frac(p.y / rowH); // 0..1 inside current row

            // Font sizing in normalized panel space
            float2 cSize = float2(0.024, rowH * 0.58);
            float  cSpace = 0.007;

            if (rowIdx >= 0 && rowIdx <= 3)
            {
                float val = (rowIdx == 0) ? mParam.x :
                            (rowIdx == 1) ? mParam.y :
                            (rowIdx == 2) ? mParam.z : mParam.w;
                float maxR = (rowIdx <= 1) ? 1.0 : 0.5;

                int L0 = (rowIdx == 0) ? 13 : ((rowIdx == 1) ? 16 : ((rowIdx == 2) ? 19 : 22));
                int L1 = (rowIdx == 0) ? 14 : ((rowIdx == 1) ? 17 : ((rowIdx == 2) ? 20 : 23));
                int L2 = (rowIdx == 0) ? 15 : ((rowIdx == 1) ? 18 : ((rowIdx == 2) ? 21 : 24));

                float rowTop = float(rowIdx) * rowH;

                // Label on left (CON, GAM, BLK, WHT)
                float lblTxt = DrawLabel3(p, float2(0.04, rowTop + rowH * 0.22), cSize, cSpace, L0, L1, L2);
                panel = lerp(panel, float3(0.82, 0.82, 0.86), lblTxt);

                // Visual Mini-Bar in middle
                float3 barCol = (val >= 0.0) ? float3(0.90, 0.90, 0.95) : float3(0.45, 0.70, 0.95);
                panel = DrawMiniBar(panel, p, float2(0.18, rowTop + rowH * 0.24), float2(0.74, rowTop + rowH * 0.76), val, maxR, barCol);

                // Digital Value on right (+0.45)
                float numTxt = DrawSignedValue(p, float2(0.78, rowTop + rowH * 0.22), cSize, cSpace, val);
                panel = lerp(panel, float3(0.95, 0.95, 0.95), numTxt);
            }
            else if (rowIdx == 4)
            {
                // Separator line + S / M / H Column Header
                if (rowY < 0.14)
                {
                    panel = float3(0.28, 0.28, 0.32);
                }

                float rowTop = 4.0 * rowH;
                float2 hdrSize = float2(0.020, rowH * 0.50);
                float sHdr = SampleGlyph(26, (p - float2(0.21,  rowTop + rowH * 0.30)) / hdrSize); // S
                float mHdr = SampleGlyph(18, (p - float2(0.505, rowTop + rowH * 0.30)) / hdrSize); // M
                float hHdr = SampleGlyph(23, (p - float2(0.80,  rowTop + rowH * 0.30)) / hdrSize); // H
                panel = lerp(panel, float3(0.62, 0.62, 0.68), saturate(sHdr + mHdr + hHdr));
            }
            else if (rowIdx >= 5 && rowIdx <= 7)
            {
                int ch = rowIdx - 5; // 0: Red, 1: Green, 2: Blue
                float3 chVals = (ch == 0) ? rParam : ((ch == 1) ? gParam : bParam);
                float3 chColor = (ch == 0) ? float3(1.0, 0.35, 0.35) :
                                 (ch == 1) ? float3(0.30, 0.95, 0.40) :
                                             float3(0.35, 0.65, 1.0);
                int chGlyph = (ch == 0) ? 25 : ((ch == 1) ? 16 : 19); // R, G, B

                float rowTop = float(rowIdx) * rowH;

                // Channel Letter (R, G, B)
                float chTxt = SampleGlyph(chGlyph, (p - float2(0.04, rowTop + rowH * 0.20)) / cSize);
                panel = lerp(panel, chColor, chTxt);

                // 3 Columns: Shadows, Midtones, Highlights (Each has Mini-Bar + Number)
                [unroll]
                for (int colIdx = 0; colIdx < 3; colIdx++)
                {
                    float cVal = (colIdx == 0) ? chVals.x : ((colIdx == 1) ? chVals.y : chVals.z);
                    float colStart = 0.11 + float(colIdx) * 0.295;

                    // Mini-bar on left half of column
                    panel = DrawMiniBar(panel, p,
                        float2(colStart, rowTop + rowH * 0.25),
                        float2(colStart + 0.12, rowTop + rowH * 0.75),
                        cVal, 1.0, chColor);

                    // Compact number on right half of column
                    float2 smSize = float2(0.019, rowH * 0.52);
                    float numTxt = DrawSignedValue(p, float2(colStart + 0.135, rowTop + rowH * 0.24), smSize, 0.005, cVal);
                    panel = lerp(panel, lerp(float3(0.85, 0.85, 0.88), chColor, 0.35), numTxt);
                }
            }

            // Outer Frame Border for Telemetry Panel
            float borderX = min(p.x, 1.0 - p.x);
            if (borderX < pxP.x * 1.5 || (1.0 - p.y) < pxP.y * 1.5)
            {
                panel = float3(0.55, 0.55, 0.60);
            }

            finalColor = lerp(finalColor, panel, OverlayOpacity);
        }
    }

    return float4(finalColor, 1.0);
}

// ============================================================================
// TECHNIQUE
// ============================================================================

technique PhotoshopCurves <
    ui_label = "Photoshop Spline Curves Pro (HUD + Telemetry Bar)";
    ui_tooltip = "Master Parametric Curve + 3-Way RGB Color Balance (Monotone PCHIP, Oklab L, 512 LUT, Dither, Live Histogram & Telemetry HUD).";
>
{
    pass BakeCurveLUT
    {
        VertexShader = PostProcessVS;
        PixelShader = PS_BakeCurveLUT;
        RenderTarget = TexCurveLUT;
    }
    pass BuildHistogram
    {
        VertexShader = PostProcessVS;
        PixelShader = PS_BuildHistogram;
        RenderTarget = TexHistogram;
    }
    pass ApplyGradingAndHUD
    {
        VertexShader = PostProcessVS;
        PixelShader = PS_PhotoshopCurves;
    }
}
