/**
 * Sony Alpha Color Science v2.6 (PRO ISP Emulation — Calibrated) for ReShade / GShade
 * Upgrades:
 * - C1-Smooth Normalized Sony Knee Roll-Off (keeps whites & midtones luminous ~245-252/255 without clipping)
 * - Calibrated PP11 S-Cinetone Matrix (natural Sony Azure sky blue without excessive cyan-aqua shift)
 * - 12-Tap Dual-Ring Golden Angle Optical Halation (free of 4-tap cross artifacts on small speculars)
 * - G-Master Mid-Frequency Micro-Clarity (subtle micro-sharpness in linear space)
 * - Additional Profiles: CineAlta VENICE 2 (Cinema Flagship) & Neutral Commercial Sony
 * - 100% Compatible with all existing Helesthetic Series (.ini) presets
 */

#include "ReShade.fxh"

// ============================================================================
// UI PARAMETERS
// ============================================================================

uniform int Profile_Type <
    ui_category = "1. Camera Profile & Sensor";
    ui_type = "combo";
    ui_label = "Picture Profile (PP)";
    ui_items = "PP11: S-Cinetone (BIONZ XR - A7IV / FX3)\0"
               "PP4: Classic Alpha (BIONZ X - A7III)\0"
               "PP8: S-Log3 to Rec.709 (Cinema Grade)\0"
               "Creative Look: FL (Film-like / Moody)\0"
               "CineAlta: VENICE 2 (8K Cinema Flagship)\0"
               "Neutral Studio: FX6 Commercial Clean\0";
    ui_tooltip = "Select the Sony Alpha / CineAlta sensor generation and color profile emulation.";
> = 0;

uniform float Exposure <
    ui_category = "1. Camera Profile & Sensor";
    ui_type = "slider";
    ui_min = -2.0; ui_max = 2.0;
    ui_label = "Exposure Compensation (EV)";
> = 0.0;

uniform float WB_Temperature <
    ui_category = "1. Camera Profile & Sensor";
    ui_type = "slider";
    ui_min = -1.0; ui_max = 1.0;
    ui_label = "White Balance: Temp (Cool <-> Warm)";
    ui_tooltip = "Adjusts color temperature (Kelvin) in linear light space.";
> = 0.0;

uniform float WB_Tint <
    ui_category = "1. Camera Profile & Sensor";
    ui_type = "slider";
    ui_min = -1.0; ui_max = 1.0;
    ui_label = "White Balance: Tint (Green <-> Magenta)";
> = 0.0;

uniform float Knee_RollOff <
    ui_category = "2. Dynamic Range & Tone Curve";
    ui_type = "slider";
    ui_min = 0.0; ui_max = 1.0;
    ui_label = "Knee (Highlight Roll-off)";
    ui_tooltip = "Gently compresses bright highlights for a smooth roll-off without harsh clipping.";
> = 0.70;

uniform float Black_Gamma <
    ui_category = "2. Dynamic Range & Tone Curve";
    ui_type = "slider";
    ui_min = -0.5; ui_max = 0.5;
    ui_label = "Black Gamma (Shadow Depth)";
    ui_tooltip = "Adjusts mid-to-low shadow density without crushing deep black detail.";
> = 0.15;

uniform float Black_Pedestal <
    ui_category = "2. Dynamic Range & Tone Curve";
    ui_type = "slider";
    ui_min = 0.0; ui_max = 0.15;
    ui_label = "Master Black (Cinematic Fade)";
    ui_tooltip = "Lifts the lowest black point for a subtle matte film fade.";
> = 0.01;

uniform float Matrix_Strength <
    ui_category = "3. Color Science (Phase & Depth)";
    ui_type = "slider";
    ui_min = 0.0; ui_max = 1.5;
    ui_label = "Color Matrix Strength";
    ui_tooltip = "Strength of the Sony sensor color matrix emulation.";
> = 1.0;

uniform float Skin_Tone_Protect <
    ui_category = "3. Color Science (Phase & Depth)";
    ui_type = "slider";
    ui_min = 0.0; ui_max = 1.0;
    ui_label = "Skin Tone Phase & Warmth";
    ui_tooltip = "Isolates skin tones to keep them warm and natural without affecting red lights or fire.";
> = 0.75;

uniform float Highlight_Desat <
    ui_category = "3. Color Science (Phase & Depth)";
    ui_type = "slider";
    ui_min = 0.0; ui_max = 1.0;
    ui_label = "Highlight Roll-off Desaturation";
    ui_tooltip = "Desaturates very bright highlights for a creamy, non-neon highlight transition.";
> = 0.80;

uniform float Global_Saturation <
    ui_category = "3. Color Science (Phase & Depth)";
    ui_type = "slider";
    ui_min = 0.0; ui_max = 2.0;
    ui_label = "Global Saturation";
> = 1.05;

uniform float Halation_Strength <
    ui_category = "4. G-Master Optical Characteristics";
    ui_type = "slider";
    ui_min = 0.0; ui_max = 1.0;
    ui_label = "Sensor Halation (12-Tap Warm Glow)";
    ui_tooltip = "Subtle warm optical halation (12-tap Golden Angle) around high-contrast highlights without cross artifacts.";
> = 0.25;

uniform float Halation_Radius <
    ui_category = "4. G-Master Optical Characteristics";
    ui_type = "slider";
    ui_min = 0.5; ui_max = 3.0; ui_step = 0.05;
    ui_label = "Halation Spread Radius";
    ui_tooltip = "Optical spread radius of the sensor halation glow.";
> = 1.25;

uniform float GM_MicroClarity <
    ui_category = "4. G-Master Optical Characteristics";
    ui_type = "slider";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
    ui_label = "G-Master Micro-Clarity";
    ui_tooltip = "Adds subtle micro-contrast resolution inspired by Sony G-Master XA lens elements.";
> = 0.14;

// ============================================================================
// HELPER FUNCTIONS
// ============================================================================

// Accurate sRGB conversion (IEC 61966-2-1 standard)
float3 sRGBToLinear(float3 c) {
    return (c <= 0.04045) ? (c / 12.92) : pow((abs(c) + 0.055) / 1.055, 2.4);
}

float3 LinearTosRGB(float3 c) {
    return (c <= 0.0031308) ? (c * 12.92) : (1.055 * pow(abs(c), 1.0 / 2.4) - 0.055);
}

float GetLuma(float3 c) {
    return dot(c, float3(0.2126, 0.7152, 0.0722));
}

// 12-Tap Dual-Ring Golden Angle Halation Sampler (free of 4-tap cross artifacts)
float3 SampleSensorHalation(float2 uv, float radiusScale)
{
    float2 px = ReShade::PixelSize;
    static const float2 dirs[12] = {
        float2( 1.0000,  0.0000), float2(-0.7374,  0.6755),
        float2( 0.0875, -0.9962), float2( 0.6088,  0.7934),
        float2(-0.9848, -0.1736), float2( 0.8387, -0.5446),
        float2(-0.2588,  0.9659), float2(-0.4540, -0.8910),
        float2( 0.9336,  0.3584), float2(-0.9135,  0.4067),
        float2( 0.4226, -0.9063), float2( 0.2756,  0.9613)
    };

    float3 accum = float3(0.0, 0.0, 0.0);
    float wSum = 0.0;

    [unroll]
    for (int i = 0; i < 12; i++)
    {
        float dist = (i < 6) ? (3.2 * radiusScale) : (7.8 * radiusScale);
        float w    = (i < 6) ? 1.40 : 0.60;

        float2 sampleUV = saturate(uv + dirs[i] * px * dist);
        float3 s = sRGBToLinear(tex2D(ReShade::BackBuffer, sampleUV).rgb);
        float3 brightPass = max(s - 0.62, 0.0);

        accum += brightPass * w;
        wSum  += w;
    }

    return (accum / wSum) * float3(1.0, 0.36, 0.11);
}

// ============================================================================
// MAIN PIXEL SHADER
// ============================================================================

float3 PS_SonyAlphaV2(float4 vpos : SV_Position, float2 texcoord : TexCoord) : SV_Target {
    float3 raw = tex2D(ReShade::BackBuffer, texcoord).rgb;
    float3 color = sRGBToLinear(raw);

    // ------------------------------------------------------------------------
    // 0. G-MASTER MICRO-CLARITY (In Linear Space before Halation)
    // ------------------------------------------------------------------------
    if (GM_MicroClarity > 0.001) {
        float2 px = ReShade::PixelSize * 1.75;
        float3 blur = (
            sRGBToLinear(tex2D(ReShade::BackBuffer, texcoord + float2( px.x,  0.0)).rgb) +
            sRGBToLinear(tex2D(ReShade::BackBuffer, texcoord + float2(-px.x,  0.0)).rgb) +
            sRGBToLinear(tex2D(ReShade::BackBuffer, texcoord + float2( 0.0,  px.y)).rgb) +
            sRGBToLinear(tex2D(ReShade::BackBuffer, texcoord + float2( 0.0, -px.y)).rgb)
        ) * 0.25;

        float lumC = GetLuma(color);
        float lumB = GetLuma(blur);
        float detail = clamp((lumC - lumB) / max(lumC + 0.10, 0.10), -0.20, 0.20);
        color = max(color * (1.0 + detail * GM_MicroClarity * 0.75), 0.0);
    }

    // ------------------------------------------------------------------------
    // 1. 12-TAP OPTICAL HALATION (Subtle warm red-orange glow on bright edges)
    // ------------------------------------------------------------------------
    if (Halation_Strength > 0.001) {
        float3 halationColor = SampleSensorHalation(texcoord, Halation_Radius);
        color += halationColor * Halation_Strength * 0.68;
    }

    // ------------------------------------------------------------------------
    // 2. EXPOSURE & WHITE BALANCE (In Linear Space)
    // ------------------------------------------------------------------------
    color *= exp2(Exposure);

    float3 wbGain = float3(
        1.0 + WB_Temperature * 0.25 + WB_Tint * 0.12,
        1.0 - WB_Tint * 0.20,
        1.0 - WB_Temperature * 0.25 + WB_Tint * 0.12
    );
    color *= max(wbGain, 0.1);

    // ------------------------------------------------------------------------
    // 3. 3x3 SONY SENSOR COLOR MATRIX (Channel Cross-Talk)
    // ------------------------------------------------------------------------
    float3x3 matSony;

    if (Profile_Type == 0) {
        // PP11: S-Cinetone (BIONZ XR — Calibrated Azure Sky & Peach Skin)
        matSony = float3x3(
            0.96,  0.05, -0.01,
            0.01,  0.98,  0.01,
           -0.01,  0.03,  0.98
        );
    } else if (Profile_Type == 1) {
        // PP4: Classic Alpha (A7III / BIONZ X)
        matSony = float3x3(
            0.93,  0.09, -0.02,
            0.05,  0.95,  0.00,
           -0.03,  0.06,  0.97
        );
    } else if (Profile_Type == 2) {
        // PP8: S-Log3 to Rec.709 (Clean Cinema)
        matSony = float3x3(
            0.97,  0.04, -0.01,
            0.01,  0.96,  0.03,
           -0.01,  0.05,  0.96
        );
    } else if (Profile_Type == 3) {
        // Creative Look: FL (Film-like)
        matSony = float3x3(
            0.96,  0.08, -0.04,
            0.01,  0.89,  0.10,
           -0.03,  0.12,  0.91
        );
    } else if (Profile_Type == 4) {
        // CineAlta: VENICE 2 (Filmic rich reds, subtle emerald-teal shadows, creamy highlight separation)
        matSony = float3x3(
            0.98,  0.05, -0.03,
            0.01,  0.93,  0.06,
           -0.02,  0.08,  0.94
        );
    } else {
        // Neutral Studio: FX6 Commercial Clean
        matSony = float3x3(
            0.99,  0.02, -0.01,
            0.00,  0.98,  0.02,
           -0.01,  0.02,  0.99
        );
    }

    float3 matrixApplied = mul(matSony, color);
    color = max(lerp(color, matrixApplied, Matrix_Strength), 0.0);

    // ------------------------------------------------------------------------
    // 4. LUMA-WEIGHTED SKIN TONE ISOLATION (Protects fire & red light sources)
    // ------------------------------------------------------------------------
    float lumaLin = GetLuma(color);
    float maxC = max(color.r, max(color.g, color.b));
    float minC = min(color.r, min(color.g, color.b));
    float satLin = (maxC - minC) / (maxC + 0.0001);

    float rgDiff = saturate((color.r - color.g) * 4.0);
    float gbDiff = saturate((color.g - color.b) * 4.0);
    
    float lumaMask = smoothstep(0.02, 0.15, lumaLin) * (1.0 - smoothstep(0.45, 0.85, lumaLin));
    float satMask  = smoothstep(0.10, 0.25, satLin)  * (1.0 - smoothstep(0.65, 0.90, satLin));
    float skinMask = rgDiff * gbDiff * lumaMask * satMask * Skin_Tone_Protect;

    float3 skinTarget = float3(
        color.r * 1.03,
        lerp(color.g, color.r * 0.72, 0.18),
        color.b * 0.92
    );
    color = lerp(color, skinTarget, skinMask);

    // ------------------------------------------------------------------------
    // 5. SONY TONE CURVE (Normalized C1 Knee Roll-off, Black Gamma & Pedestal)
    // ------------------------------------------------------------------------
    float knee = Knee_RollOff;
    if (Profile_Type == 2 || Profile_Type == 4) knee = saturate(knee + 0.18); // S-Log3 & VENICE stronger highlight protection

    if (knee > 0.001) {
        // True Sony Knee Point in Linear Space:
        // Midtones & skin below kneeStart stay luminous; highlights above roll off C1-smoothly
        // via tanh() so bright whites still reach ~245/255 without clipping or dimming.
        float kneeStart = lerp(0.85, 0.58, knee);
        float headRoom  = max(1.0 - kneeStart, 1e-4);
        float lum       = GetLuma(color);

        if (lum > kneeStart) {
            float excess     = lum - kneeStart;
            float compressed = kneeStart + headRoom * tanh(min(excess / headRoom, 10.0));
            color *= compressed / max(lum, 1e-6);
        }
    }

    color = saturate(LinearTosRGB(color));

    float bgPower = 1.0 + (Black_Gamma * 0.8);
    if (Profile_Type == 3) bgPower += 0.15;
    if (Profile_Type == 4) bgPower += 0.08;
    
    float shadowZone = 1.0 - smoothstep(0.0, 0.65, GetLuma(color));
    color = lerp(color, pow(abs(color), bgPower), shadowZone);

    float pedestal = (Profile_Type == 2) ? (Black_Pedestal + 0.025) :
                     (Profile_Type == 4) ? (Black_Pedestal + 0.018) : Black_Pedestal;
    color = color * (1.0 - pedestal) + pedestal;

    // ------------------------------------------------------------------------
    // 6. HIGHLIGHT & SHADOW DESATURATION + SPLIT TONING
    // ------------------------------------------------------------------------
    float lumaGamma = GetLuma(color);

    float3 shadowTint = float3(1.0, 1.0, 1.0);
    float3 highTint   = float3(1.0, 1.0, 1.0);

    if (Profile_Type == 0) { // S-Cinetone
        shadowTint = float3(0.96, 0.99, 1.04);
        highTint   = float3(1.03, 1.01, 0.96);
    } else if (Profile_Type == 1) { // Classic Alpha
        shadowTint = float3(0.98, 1.02, 0.96);
        highTint   = float3(1.02, 1.02, 0.95);
    } else if (Profile_Type == 3) { // Creative Look FL
        shadowTint = float3(0.93, 0.98, 1.06);
        highTint   = float3(1.04, 1.00, 0.94);
    } else if (Profile_Type == 4) { // CineAlta VENICE 2
        shadowTint = float3(0.94, 1.00, 1.05);
        highTint   = float3(1.04, 1.01, 0.94);
    }

    float shadowWeight = pow(1.0 - lumaGamma, 2.0) * 0.45 * Matrix_Strength;
    float highWeight   = pow(lumaGamma, 2.0) * 0.35 * Matrix_Strength;

    color = lerp(color, color * shadowTint, shadowWeight);
    color = lerp(color, color * highTint, highWeight);

    float hiRollOffDesat = 1.0 - (smoothstep(0.65, 1.0, lumaGamma) * Highlight_Desat * 0.75);
    float loRollOffDesat = 1.0 - (smoothstep(0.18, 0.0, lumaGamma) * 0.35);
    
    float finalSat = Global_Saturation * hiRollOffDesat * loRollOffDesat;
    if (Profile_Type == 2) finalSat *= 0.90;
    if (Profile_Type == 4) finalSat *= 0.94;

    color = lerp(lumaGamma.xxx, color, finalSat);

    return saturate(color);
}

// ============================================================================
// TECHNIQUE
// ============================================================================

technique SonyAlphaColor_V2 <
    ui_label = "Sony Alpha Color Science v2.6 (PRO)";
    ui_tooltip = "Calibrated BIONZ XR / VENICE 2 ISP emulation with Normalized C1 Knee Roll-Off, Azure-Calibrated PP11, 12-Tap Halation, G-Master Micro-Clarity, and Luma-Weighted Skin Protection.";
> {
    pass {
        VertexShader = PostProcessVS;
        PixelShader  = PS_SonyAlphaV2;
    }
}
