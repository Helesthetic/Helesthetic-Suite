// ============================================================================
//  Soft_Glow.fx — Upgraded Cinematic Soft Glow (Dual Kawase Pyramid Edition)
//  Improvements:
//    - 4-Level Dual Kawase Pyramid Blur (1/2 -> 1/16 -> 1/2), ghosting-free
//    - Resolution-Independent Blur Spread (consistent across 1080p / 1440p / 4K)
//    - Accurate piecewise sRGB <-> Linear (converted before averaging)
//    - Optional Highlight Threshold & Soft Knee (Orton <-> Selective Bloom)
//    - Luma-Preserving Shadow Protection (computed after Brightness & Tint)
//    - Depth-Aware Premultiplied Blur (anti Depth Bleeding / edge haloing)
//    - Additional Blend Modes: Screen & Soft Add alongside Soft Light
//    - Interleaved Gradient Noise (IGN) Dithering (anti 8-bit color banding)
//    - Isolated inside namespace SoftGlowPro (prevents shader name collisions)
// ============================================================================
#include "ReShade.fxh"

#define SG_MIP0_W (BUFFER_WIDTH  / 2)
#define SG_MIP0_H (BUFFER_HEIGHT / 2)
#define SG_MIP1_W (BUFFER_WIDTH  / 4)
#define SG_MIP1_H (BUFFER_HEIGHT / 4)
#define SG_MIP2_W (BUFFER_WIDTH  / 8)
#define SG_MIP2_H (BUFFER_HEIGHT / 8)
#define SG_MIP3_W (BUFFER_WIDTH  / 16)
#define SG_MIP3_H (BUFFER_HEIGHT / 16)

namespace SoftGlowPro
{
    // ========================================================================
    // 1. UI SETTINGS (GROUPED BY CATEGORY)
    // ========================================================================

    // --- CATEGORY 1: MAIN SETTINGS & BLUR ---
    uniform float Opacity <
        ui_category = "1. Main Settings";
        ui_type = "slider";
        ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Effect Strength (Opacity)";
        ui_tooltip = "Controls how strongly the Soft Glow effect is blended over the original image.";
    > = 0.65;

    uniform float BlurSpread <
        ui_category = "1. Main Settings";
        ui_type = "slider";
        ui_min = 0.5; ui_max = 15.0; ui_step = 0.05;
        ui_label = "Glow Radius (Blur Spread)";
        ui_tooltip = "Controls glow spread radius using a Dual Kawase Pyramid. Consistent across all resolutions (1080p-4K) without ghosting.";
    > = 3.5;

    uniform int FormulaType <
        ui_category = "1. Main Settings";
        ui_type = "combo";
        ui_items = "Soft Light: Pegtop (Smooth & Cinematic)\0Soft Light: Photoshop (Stronger Contrast)\0Screen (Dreamy & Airy, No Shadow Darkening)\0Soft Add (Selective Highlight Glow)\0";
        ui_label = "Blend Mode";
        ui_tooltip = "Soft Light produces a cinematic Orton effect. Screen/Soft Add creates a gentle glow without darkening shadows.";
    > = 0;

    uniform bool UseGammaCorrectBlur <
        ui_category = "1. Main Settings";
        ui_label = "Use Linear Gamma Blur";
        ui_tooltip = "Computes blur in accurate Linear color space (sRGB <-> Linear) so highlights remain vibrant and natural.";
    > = true;

    uniform bool EnableDithering <
        ui_category = "1. Main Settings";
        ui_label = "Anti-Banding Dithering";
        ui_tooltip = "Applies subtle dithering to the final output to eliminate color banding on 8-bit displays.";
    > = true;

    // --- CATEGORY 2: HIGHLIGHT THRESHOLD (OPTIONAL) ---
    uniform float GlowThreshold <
        ui_category = "2. Highlight Threshold (Optional)";
        ui_type = "slider";
        ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Brightness Threshold";
        ui_tooltip = "0.0 = Entire image glows (classic Orton style). Values > 0.0 restrict glow to bright areas (pairs well with Screen/Soft Add).";
    > = 0.0;

    uniform float ThresholdKnee <
        ui_category = "2. Highlight Threshold (Optional)";
        ui_type = "slider";
        ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Threshold Smoothness (Soft Knee)";
        ui_tooltip = "Controls the smooth transition around the Threshold value to prevent harsh glow cutoffs.";
    > = 0.5;

    // --- CATEGORY 3: COLOR, SATURATION & SHADOW PROTECTION ---
    uniform float ShadowProtection <
        ui_category = "3. Color & Shadow Protection (Anti-Crushed Blacks)";
        ui_type = "slider";
        ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Shadow Protection";
        ui_tooltip = "Lifts dark areas of the glow layer toward neutral gray (0.5) without shifting hue, preventing original shadows from crushing (active in Soft Light modes).";
    > = 0.5;

    uniform float GlowBrightness <
        ui_category = "3. Color & Shadow Protection (Anti-Crushed Blacks)";
        ui_type = "slider";
        ui_min = 0.5; ui_max = 2.0; ui_step = 0.01;
        ui_label = "Glow Brightness";
    > = 1.15;

    uniform float GlowSaturation <
        ui_category = "3. Color & Shadow Protection (Anti-Crushed Blacks)";
        ui_type = "slider";
        ui_min = 0.0; ui_max = 2.0; ui_step = 0.01;
        ui_label = "Glow Layer Saturation";
        ui_tooltip = "Lower (< 1.0) to prevent skin tones from looking overly orange or oversaturated under Soft Light.";
    > = 0.80;

    uniform float3 GlowTint <
        ui_category = "3. Color & Shadow Protection (Anti-Crushed Blacks)";
        ui_type = "color";
        ui_label = "Glow Tint Color";
    > = float3(1.0, 1.0, 1.0);

    // --- CATEGORY 4: DEPTH MASKING (3D DEPTH) ---
    uniform bool EnableDepthMask <
        ui_category = "4. Depth Masking (Character & Background Separation)";
        ui_label = "Enable Depth Masking";
        ui_tooltip = "Restricts the glow effect based on 3D object distance.";
    > = false;

    uniform bool InvertDepthMask <
        ui_category = "4. Depth Masking (Character & Background Separation)";
        ui_label = "Invert Depth (Focus on Character/Foreground)";
        ui_tooltip = "Default: Glow applies to the Background only. When checked: Glow applies to the Character/Foreground only.";
    > = false;

    uniform bool PreventDepthBleed <
        ui_category = "4. Depth Masking (Character & Background Separation)";
        ui_label = "Prevent Depth Bleeding (Anti-Edge Halo)";
        ui_tooltip = "Applies the depth mask before blurring with normalized weights to prevent background or character colors from bleeding across object edges.";
    > = true;

    uniform float DepthStart <
        ui_category = "4. Depth Masking (Character & Background Separation)";
        ui_type = "slider";
        ui_min = 0.0; ui_max = 1.0; ui_step = 0.005;
        ui_label = "Depth Start Point";
    > = 0.05;

    uniform float DepthFade <
        ui_category = "4. Depth Masking (Character & Background Separation)";
        ui_type = "slider";
        ui_min = 0.001; ui_max = 1.0; ui_step = 0.005;
        ui_label = "Depth Transition Smoothness";
    > = 0.15;

    // --- CATEGORY 5: DEBUG ---
    uniform int DebugMode <
        ui_category = "5. Debug View";
        ui_type = "combo";
        ui_items = "Normal (Final Output)\0Show Glow Layer Only\0Show Depth Mask (White = Affected)\0";
        ui_label = "Debug Display Mode";
    > = 0;

    // ========================================================================
    // 2. TEXTURES & SAMPLERS (4-LEVEL DUAL KAWASE PYRAMID, RGBA16F)
    // ========================================================================

    texture TexDown0 { Width = SG_MIP0_W; Height = SG_MIP0_H; Format = RGBA16F; };
    texture TexDown1 { Width = SG_MIP1_W; Height = SG_MIP1_H; Format = RGBA16F; };
    texture TexDown2 { Width = SG_MIP2_W; Height = SG_MIP2_H; Format = RGBA16F; };
    texture TexDown3 { Width = SG_MIP3_W; Height = SG_MIP3_H; Format = RGBA16F; };

    texture TexUp2   { Width = SG_MIP2_W; Height = SG_MIP2_H; Format = RGBA16F; };
    texture TexUp1   { Width = SG_MIP1_W; Height = SG_MIP1_H; Format = RGBA16F; };
    texture TexUp0   { Width = SG_MIP0_W; Height = SG_MIP0_H; Format = RGBA16F; };

    sampler SamplerDown0 { Texture = TexDown0; MinFilter = LINEAR; MagFilter = LINEAR; AddressU = CLAMP; AddressV = CLAMP; };
    sampler SamplerDown1 { Texture = TexDown1; MinFilter = LINEAR; MagFilter = LINEAR; AddressU = CLAMP; AddressV = CLAMP; };
    sampler SamplerDown2 { Texture = TexDown2; MinFilter = LINEAR; MagFilter = LINEAR; AddressU = CLAMP; AddressV = CLAMP; };
    sampler SamplerDown3 { Texture = TexDown3; MinFilter = LINEAR; MagFilter = LINEAR; AddressU = CLAMP; AddressV = CLAMP; };

    sampler SamplerUp2   { Texture = TexUp2;   MinFilter = LINEAR; MagFilter = LINEAR; AddressU = CLAMP; AddressV = CLAMP; };
    sampler SamplerUp1   { Texture = TexUp1;   MinFilter = LINEAR; MagFilter = LINEAR; AddressU = CLAMP; AddressV = CLAMP; };
    sampler SamplerUp0   { Texture = TexUp0;   MinFilter = LINEAR; MagFilter = LINEAR; AddressU = CLAMP; AddressV = CLAMP; };

    // ========================================================================
    // 3. MATH, COLOR & BLENDING FUNCTIONS
    // ========================================================================

    // Luma Conversion (Rec.709 Standard)
    float GetLuma(float3 color)
    {
        return dot(color, float3(0.2126, 0.7152, 0.0722));
    }

    // Accurate sRGB <-> Linear Conversion (Piecewise IEC 61966-2-1)
    float3 sRGBToLinear(float3 c)
    {
        c = max(c, 0.0);
        return (c <= 0.04045) ? (c / 12.92) : pow((c + 0.055) / 1.055, 2.4);
    }

    float3 LinearTosRGB(float3 c)
    {
        c = max(c, 0.0);
        return (c <= 0.0031308) ? (c * 12.92) : (1.055 * pow(max(c, 1e-6), 1.0 / 2.4) - 0.055);
    }

    // Highlight Threshold + Soft Knee
    float3 ApplyThreshold(float3 color)
    {
        if (GlowThreshold <= 0.0001) return color;

        float thresh = UseGammaCorrectBlur ? sRGBToLinear(GlowThreshold.xxx).x : GlowThreshold;
        float br = max(color.r, max(color.g, color.b));
        float knee = thresh * ThresholdKnee + 1e-5;
        float soft = clamp(br - thresh + knee, 0.0, 2.0 * knee);
        soft = (soft * soft) / (4.0 * knee);
        float contribution = max(soft, br - thresh) / max(br, 1e-5);

        return color * saturate(contribution);
    }

    // Blend Formulas
    float3 SoftLightPegtop(float3 base, float3 blend)
    {
        return (1.0 - 2.0 * blend) * (base * base) + (2.0 * blend * base);
    }

    float3 SoftLightPhotoshop(float3 base, float3 blend)
    {
        return (blend < 0.5)
            ? (2.0 * base * blend + base * base * (1.0 - 2.0 * blend))
            : (sqrt(max(base, 0.0001)) * (2.0 * blend - 1.0) + 2.0 * base * (1.0 - blend));
    }

    float3 BlendScreen(float3 base, float3 blend)
    {
        return 1.0 - (1.0 - base) * (1.0 - blend);
    }

    float3 BlendSoftAdd(float3 base, float3 blend)
    {
        return saturate(base + blend * (1.0 - base * 0.5));
    }

    // Depth Masking
    float CalculateDepthWeight(float2 texcoord)
    {
        if (!EnableDepthMask) return 1.0;

        float depth = ReShade::GetLinearizedDepth(texcoord);
        float mask = smoothstep(DepthStart, DepthStart + DepthFade, depth);

        return InvertDepthMask ? (1.0 - mask) : mask;
    }

    // Resolution-Independent Dual Kawase Offset Scale (1080p Reference)
    float GetKawaseOffset()
    {
        float resScale = BUFFER_HEIGHT / 1080.0;
        float normalizedSpread = saturate((BlurSpread - 0.5) / 14.5);
        return (0.45 + normalizedSpread * 1.45) * resScale;
    }

    // Dual Kawase Downsample (5-tap, operates on RGBA for premultiplied depth weights)
    float4 DualKawaseDown(sampler src, float2 uv, float2 halfPixel)
    {
        float4 sum = tex2D(src, uv) * 4.0;
        sum += tex2D(src, uv - halfPixel.xy);
        sum += tex2D(src, uv + halfPixel.xy);
        sum += tex2D(src, uv + float2(halfPixel.x, -halfPixel.y));
        sum += tex2D(src, uv - float2(halfPixel.x, -halfPixel.y));
        return sum * 0.125;
    }

    // Dual Kawase Upsample (8-tap, smooth and free of blocky artifacts)
    float4 DualKawaseUp(sampler src, float2 uv, float2 halfPixel)
    {
        float4 sum = 0.0;
        sum += tex2D(src, uv + float2(-halfPixel.x * 2.0, 0.0));
        sum += tex2D(src, uv + float2(-halfPixel.x,  halfPixel.y)) * 2.0;
        sum += tex2D(src, uv + float2(0.0,           halfPixel.y * 2.0));
        sum += tex2D(src, uv + float2( halfPixel.x,  halfPixel.y)) * 2.0;
        sum += tex2D(src, uv + float2( halfPixel.x * 2.0, 0.0));
        sum += tex2D(src, uv + float2( halfPixel.x, -halfPixel.y)) * 2.0;
        sum += tex2D(src, uv + float2(0.0,          -halfPixel.y * 2.0));
        sum += tex2D(src, uv + float2(-halfPixel.x, -halfPixel.y)) * 2.0;
        return sum / 12.0;
    }

    // Triangular Interleaved Gradient Noise (IGN) Dithering
    float InterleavedGradientNoise(float2 pos)
    {
        return frac(52.9829189 * frac(dot(pos, float2(0.06711056, 0.00583715))));
    }

    float3 ApplyDither(float3 color, float2 vpos)
    {
        float n1 = InterleavedGradientNoise(vpos);
        float n2 = InterleavedGradientNoise(vpos + float2(17.0, 31.0));
        return saturate(color + (n1 - n2) * (0.5 / 255.0));
    }

    // ========================================================================
    // 4. PIXEL SHADERS
    // ========================================================================

    // Helper: Fetch 1 BackBuffer sample with Linear Conversion, Threshold & Depth Weight
    float4 FetchPrefilterSample(float2 uv)
    {
        float3 col = tex2D(ReShade::BackBuffer, uv).rgb;
        if (UseGammaCorrectBlur) col = sRGBToLinear(col);
        col = ApplyThreshold(col);

        float w = (EnableDepthMask && PreventDepthBleed) ? CalculateDepthWeight(uv) : 1.0;
        return float4(col * w, w);
    }

    // PASS 0: Prefilter + Downsample to 1/2 Resolution (Linear-Correct before averaging)
    float4 PS_PrefilterDown0(float4 vpos : SV_Position, float2 texcoord : TEXCOORD) : SV_Target
    {
        float2 offset = ReShade::PixelSize * 0.5;

        float4 s0 = FetchPrefilterSample(texcoord + float2(-offset.x, -offset.y));
        float4 s1 = FetchPrefilterSample(texcoord + float2( offset.x, -offset.y));
        float4 s2 = FetchPrefilterSample(texcoord + float2(-offset.x,  offset.y));
        float4 s3 = FetchPrefilterSample(texcoord + float2( offset.x,  offset.y));

        return (s0 + s1 + s2 + s3) * 0.25;
    }

    // PASS 1-3: Dual Kawase Downsample Pyramid (1/4 -> 1/8 -> 1/16)
    float4 PS_Down1(float4 vpos : SV_Position, float2 texcoord : TEXCOORD) : SV_Target
    {
        float2 halfPixel = (0.5 / float2(SG_MIP0_W, SG_MIP0_H)) * GetKawaseOffset();
        return DualKawaseDown(SamplerDown0, texcoord, halfPixel);
    }

    float4 PS_Down2(float4 vpos : SV_Position, float2 texcoord : TEXCOORD) : SV_Target
    {
        float2 halfPixel = (0.5 / float2(SG_MIP1_W, SG_MIP1_H)) * GetKawaseOffset();
        return DualKawaseDown(SamplerDown1, texcoord, halfPixel);
    }

    float4 PS_Down3(float4 vpos : SV_Position, float2 texcoord : TEXCOORD) : SV_Target
    {
        float2 halfPixel = (0.5 / float2(SG_MIP2_W, SG_MIP2_H)) * GetKawaseOffset();
        return DualKawaseDown(SamplerDown2, texcoord, halfPixel);
    }

    // PASS 4-6: Dual Kawase Upsample Pyramid (1/8 -> 1/4 -> 1/2)
    float4 PS_Up2(float4 vpos : SV_Position, float2 texcoord : TEXCOORD) : SV_Target
    {
        float2 halfPixel = (0.5 / float2(SG_MIP3_W, SG_MIP3_H)) * GetKawaseOffset();
        return DualKawaseUp(SamplerDown3, texcoord, halfPixel);
    }

    float4 PS_Up1(float4 vpos : SV_Position, float2 texcoord : TEXCOORD) : SV_Target
    {
        float2 halfPixel = (0.5 / float2(SG_MIP2_W, SG_MIP2_H)) * GetKawaseOffset();
        return DualKawaseUp(SamplerUp2, texcoord, halfPixel);
    }

    float4 PS_Up0(float4 vpos : SV_Position, float2 texcoord : TEXCOORD) : SV_Target
    {
        float2 halfPixel = (0.5 / float2(SG_MIP1_W, SG_MIP1_H)) * GetKawaseOffset();
        return DualKawaseUp(SamplerUp1, texcoord, halfPixel);
    }

    // PASS 7: Composite, Glow Color Grading, Shadow Protection, Depth Mask & Dithering
    float3 PS_Composite(float4 vpos : SV_Position, float2 texcoord : TEXCOORD) : SV_Target
    {
        // 1. Sample blurred glow (smooth transition between tight glow & full pyramid at low BlurSpread)
        float4 wideGlow  = tex2D(SamplerUp0, texcoord);
        float4 tightGlow = tex2D(SamplerDown0, texcoord);
        float  wideMix   = smoothstep(0.5, 2.5, BlurSpread);
        float4 glowSample = lerp(tightGlow, wideGlow, wideMix);

        // Normalize premultiplied alpha for Depth Bleeding prevention
        float3 glowLayer = (EnableDepthMask && PreventDepthBleed)
            ? (glowSample.rgb / max(glowSample.a, 1e-4))
            : glowSample.rgb;

        // 2. Convert back from Linear to sRGB before color grading & blending
        if (UseGammaCorrectBlur)
        {
            glowLayer = LinearTosRGB(glowLayer);
        }

        // 3. Glow Layer Saturation Control
        float lumaPre = GetLuma(glowLayer);
        glowLayer = lerp(lumaPre.xxx, glowLayer, GlowSaturation);

        // 4. Apply Brightness and Tint Color
        glowLayer = glowLayer * GlowBrightness * GlowTint;

        // 5. Shadow Protection (computed AFTER Brightness & Tint, luma-preserving)
        // Only needed in Soft Light modes (0 & 1) since Screen/Add never darken shadows.
        if (FormulaType == 0 || FormulaType == 1)
        {
            float lumaPost = GetLuma(glowLayer);
            float shadowMask = saturate(1.0 - (lumaPost * 2.0));
            float3 lifted = glowLayer + max(0.0, 0.5 - lumaPost);
            glowLayer = lerp(glowLayer, lifted, shadowMask * ShadowProtection);
        }

        // Clamp final glow layer safely to 0.0 - 1.0
        glowLayer = saturate(glowLayer);

        // 6. Compute Depth Mask for Final Blending
        float depthWeight = CalculateDepthWeight(texcoord);

        // --- DEBUG MODES ---
        if (DebugMode == 1) return glowLayer;
        if (DebugMode == 2) return depthWeight.xxx;

        // 7. Sample Original Game Image & Apply Blend Mode
        float3 baseColor = tex2D(ReShade::BackBuffer, texcoord).rgb;
        float3 blendedColor;

        if (FormulaType == 0)
            blendedColor = SoftLightPegtop(baseColor, glowLayer);
        else if (FormulaType == 1)
            blendedColor = SoftLightPhotoshop(baseColor, glowLayer);
        else if (FormulaType == 2)
            blendedColor = BlendScreen(baseColor, glowLayer);
        else
            blendedColor = BlendSoftAdd(baseColor, glowLayer);

        // 8. Blend Final Output Using Opacity & Depth Mask
        float3 finalColor = lerp(baseColor, blendedColor, Opacity * depthWeight);

        // 9. Apply Anti-Banding Dithering
        if (EnableDithering)
        {
            finalColor = ApplyDither(finalColor, vpos.xy);
        }

        return finalColor;
    }
}

// ============================================================================
// 5. TECHNIQUE & EXECUTION PASSES
// ============================================================================

technique CustomSoftGlowPro
{
    pass PrefilterDown0
    {
        VertexShader = PostProcessVS;
        PixelShader  = SoftGlowPro::PS_PrefilterDown0;
        RenderTarget = SoftGlowPro::TexDown0;
    }

    pass Downsample1
    {
        VertexShader = PostProcessVS;
        PixelShader  = SoftGlowPro::PS_Down1;
        RenderTarget = SoftGlowPro::TexDown1;
    }

    pass Downsample2
    {
        VertexShader = PostProcessVS;
        PixelShader  = SoftGlowPro::PS_Down2;
        RenderTarget = SoftGlowPro::TexDown2;
    }

    pass Downsample3
    {
        VertexShader = PostProcessVS;
        PixelShader  = SoftGlowPro::PS_Down3;
        RenderTarget = SoftGlowPro::TexDown3;
    }

    pass Upsample2
    {
        VertexShader = PostProcessVS;
        PixelShader  = SoftGlowPro::PS_Up2;
        RenderTarget = SoftGlowPro::TexUp2;
    }

    pass Upsample1
    {
        VertexShader = PostProcessVS;
        PixelShader  = SoftGlowPro::PS_Up1;
        RenderTarget = SoftGlowPro::TexUp1;
    }

    pass Upsample0
    {
        VertexShader = PostProcessVS;
        PixelShader  = SoftGlowPro::PS_Up0;
        RenderTarget = SoftGlowPro::TexUp0;
    }

    pass FinalSoftGlowComposite
    {
        VertexShader = PostProcessVS;
        PixelShader  = SoftGlowPro::PS_Composite;
    }
}
