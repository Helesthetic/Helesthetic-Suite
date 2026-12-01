/*
    Helesthetic_GodRays.fx - Screen-space God Ray / Light Shaft shader for GShade / ReShade
    Upgraded Pipeline:
      1. Half-res Bright-pass (4-tap box downsample + per-tap synchronized depth mask + linear energy)
      2. 2-Pass Geometric Radial Blur (ping-pong multiplicative stepping -> N1*N2 effective samples,
         sample-independent decay, IGN jitter, OOB masking, smooth exponential falloff)
      3. Combine (depth-aware bilateral upsample / denoise, configurable foreground occlusion,
         color gradient, soft highlight roll-off, linear/sRGB blending, and debug views)
*/

#include "ReShade.fxh"

// ---------------------------------------------------------------- UI: Light Source
uniform float2 LightPos <
    ui_category = "Light Source";
    ui_type = "drag";
    ui_min = -0.5; ui_max = 1.5; ui_step = 0.001;
    ui_label = "Light Position (X, Y)";
    ui_tooltip = "Screen-space position of the light source. (0.5, 0.5) = center, (0.5, 0.0) = top-center.";
> = float2(0.5, 0.15);

uniform bool ShowLightPos <
    ui_category = "Light Source";
    ui_label = "Show Light Position Crosshair";
    ui_tooltip = "Displays a target reticle at Light Position even in Normal Output mode to help align the source.";
> = false;

uniform float SourceRadius <
    ui_category = "Light Source";
    ui_type = "slider";
    ui_min = 0.05; ui_max = 2.0; ui_step = 0.01;
    ui_label = "Source Radius";
    ui_tooltip = "Limits how far from the Light Position pixels are allowed to emit rays.";
> = 0.85;

uniform float Falloff <
    ui_category = "Light Source";
    ui_type = "slider";
    ui_min = 0.0; ui_max = 3.0; ui_step = 0.01;
    ui_label = "Distance Falloff";
    ui_tooltip = "Smooth exponential fade-out as rays travel away from the light source.";
> = 0.6;

// ---------------------------------------------------------------- UI: Ray Properties
uniform int Samples <
    ui_category = "Ray Properties";
    ui_type = "slider";
    ui_min = 16; ui_max = 128;
    ui_label = "Sample Count (Quality)";
    ui_tooltip = "Split across 2 geometric radial passes for (Samples/2)^2 effective samples. Normalized so brightness stays consistent.";
> = 48;

uniform bool UseJitter <
    ui_category = "Ray Properties";
    ui_label = "Enable Ray Jitter (Dithering)";
    ui_tooltip = "Uses Interleaved Gradient Noise to eliminate banding artifacts at lower sample counts.";
> = true;

uniform float Density <
    ui_category = "Ray Properties";
    ui_type = "slider";
    ui_min = 0.1; ui_max = 1.5; ui_step = 0.01;
    ui_label = "Ray Length (Density)";
    ui_tooltip = "Controls the maximum reach of the light shafts toward the light source.";
> = 0.9;

uniform float Decay <
    ui_category = "Ray Properties";
    ui_type = "slider";
    ui_min = 0.85; ui_max = 1.0; ui_step = 0.001;
    ui_label = "Ray Decay";
    ui_tooltip = "Closer to 1.0 allows rays to travel further before fading out.";
> = 0.965;

uniform float Weight <
    ui_category = "Ray Properties";
    ui_type = "slider";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.005;
    ui_label = "Sample Weight";
    ui_tooltip = "Base intensity weight per sample.";
> = 0.25;

// ---------------------------------------------------------------- UI: Brightness & Color
uniform float Intensity <
    ui_category = "Brightness & Color";
    ui_type = "slider";
    ui_min = 0.0; ui_max = 5.0; ui_step = 0.01;
    ui_label = "Intensity";
    ui_tooltip = "Overall brightness multiplier for the final rays.";
> = 1.2;

uniform float3 RayTint <
    ui_category = "Brightness & Color";
    ui_type = "color";
    ui_label = "Ray Color Tint";
> = float3(1.0, 0.92, 0.75);

uniform float CoreGradient <
    ui_category = "Brightness & Color";
    ui_type = "slider";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
    ui_label = "Core Color Gradient";
    ui_tooltip = "Keeps light near the source closer to neutral white while outer shafts take on more Ray Color Tint.";
> = 0.25;

uniform float Threshold <
    ui_category = "Brightness & Color";
    ui_type = "slider";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.005;
    ui_label = "Brightness Threshold";
    ui_tooltip = "Only areas brighter than this luminance value will emit rays.";
> = 0.7;

uniform float Softness <
    ui_category = "Brightness & Color";
    ui_type = "slider";
    ui_min = 0.01; ui_max = 0.5; ui_step = 0.005;
    ui_label = "Threshold Softness";
    ui_tooltip = "Smooths the transition around the Brightness Threshold.";
> = 0.2;

uniform bool ScreenBlend <
    ui_category = "Brightness & Color";
    ui_label = "Screen Blend (Soft Roll-off)";
    ui_tooltip = "Softer highlight-preserving blend mode with exponential roll-off to prevent harsh clipping.";
> = true;

uniform bool LinearWorkflow <
    ui_category = "Brightness & Color";
    ui_label = "Linear Color Space";
    ui_tooltip = "Performs light accumulation and blending in linear space for more physically natural gradients.";
> = true;

// ---------------------------------------------------------------- UI: Depth Settings
uniform bool UseDepth <
    ui_category = "Depth Settings";
    ui_label = "Use Depth Mask (Sky Only)";
    ui_tooltip = "Requires an active depth buffer. Prevents bright foreground objects from emitting rays and enables bilateral edge-aware upsampling.";
> = false;

uniform float SkyDepth <
    ui_category = "Depth Settings";
    ui_type = "slider";
    ui_min = 0.5; ui_max = 1.0; ui_step = 0.001;
    ui_label = "Sky Depth Threshold";
    ui_tooltip = "Minimum depth value considered as sky/background.";
> = 0.98;

uniform float DepthSoftness <
    ui_category = "Depth Settings";
    ui_type = "slider";
    ui_min = 0.001; ui_max = 0.1; ui_step = 0.001;
    ui_label = "Depth Mask Softness";
    ui_tooltip = "Smooths the depth cutoff edge to reduce jagged transitions on distant geometry.";
> = 0.015;

uniform float ForegroundOcclusion <
    ui_category = "Depth Settings";
    ui_type = "slider";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
    ui_label = "Foreground Occlusion Strength";
    ui_tooltip = "Dims rays passing over close foreground objects when Use Depth Mask is enabled.";
> = 0.35;

uniform float OcclusionRange <
    ui_category = "Depth Settings";
    ui_type = "slider";
    ui_min = 0.01; ui_max = 1.0; ui_step = 0.005;
    ui_label = "Foreground Occlusion Range";
    ui_tooltip = "Depth distance over which foreground objects occlude rays. Lower values restrict occlusion to close characters/objects.";
> = 0.25;

uniform float BilateralSharpness <
    ui_category = "Depth Settings";
    ui_type = "slider";
    ui_min = 0.0; ui_max = 100.0; ui_step = 1.0;
    ui_label = "Edge Preservation (Bilateral)";
    ui_tooltip = "Controls how strictly half-res rays respect depth edges during upsampling to prevent haloing around foreground silhouettes.";
> = 40.0;

// ---------------------------------------------------------------- UI: Debug
uniform int DebugView <
    ui_category = "Debug";
    ui_type = "combo";
    ui_items = "Normal Output\0Bright Pass Mask\0Rays Only\0";
    ui_label = "View Mode";
    ui_tooltip = "Visualizes intermediate passes and the light source crosshair to help tune settings.";
> = 0;

// ---------------------------------------------------------------- Textures & Samplers
// Using R11G11B10F (32-bit HDR) instead of RGBA16F (64-bit) to cut VRAM and bandwidth usage by 50%
texture GR_BrightTex { Width = BUFFER_WIDTH / 2; Height = BUFFER_HEIGHT / 2; Format = R11G11B10F; };
sampler GR_Bright
{
    Texture = GR_BrightTex;
    AddressU = CLAMP; AddressV = CLAMP;
    MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = LINEAR;
};

texture GR_RaysTempTex { Width = BUFFER_WIDTH / 2; Height = BUFFER_HEIGHT / 2; Format = R11G11B10F; };
sampler GR_RaysTemp
{
    Texture = GR_RaysTempTex;
    AddressU = CLAMP; AddressV = CLAMP;
    MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = LINEAR;
};

texture GR_RaysTex { Width = BUFFER_WIDTH / 2; Height = BUFFER_HEIGHT / 2; Format = R11G11B10F; };
sampler GR_Rays
{
    Texture = GR_RaysTex;
    AddressU = CLAMP; AddressV = CLAMP;
    MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = LINEAR;
};

// ---------------------------------------------------------------- Helper Functions
float3 ToLinear(float3 c)
{
    return pow(max(c, 0.0), 2.2);
}

float3 ToSRGB(float3 c)
{
    return pow(max(c, 0.0), 1.0 / 2.2);
}

// Corrects UV delta for screen aspect ratio so radial calculations remain perfectly circular
float2 GetAspectCorrectedDelta(float2 uvA, float2 uvB)
{
    float2 diff = uvA - uvB;
    diff.x *= BUFFER_ASPECT_RATIO;
    return diff;
}

// Interleaved Gradient Noise (Jorge Jimenez) for high-frequency spatial dithering
float GetInterleavedGradientNoise(float2 screenPos)
{
    float3 magic = float3(0.06711056, 0.00583715, 52.9829189);
    return frac(magic.z * frac(dot(screenPos, magic.xy)));
}

// Draws a subtle high-contrast reticle at LightPos
float3 DrawCrosshair(float3 baseColor, float2 uv)
{
    float dist = length(GetAspectCorrectedDelta(uv, LightPos));
    float innerDot = 1.0 - smoothstep(0.004, 0.006, dist);
    float outerRing = smoothstep(0.009, 0.0105, dist) * (1.0 - smoothstep(0.0125, 0.014, dist));
    float3 result = lerp(baseColor, float3(1.0, 1.0, 1.0), outerRing * 0.9);
    result = lerp(result, float3(1.0, 0.15, 0.15), innerDot);
    return result;
}

// Evaluates a single sub-pixel tap for BrightPass with synchronized color + depth masking
float3 SampleBrightTap(float2 tapUV)
{
    float3 srgb = tex2D(ReShade::BackBuffer, tapUV).rgb;
    float luma = dot(srgb, float3(0.2126, 0.7152, 0.0722));
    float mask = smoothstep(Threshold, Threshold + Softness, luma);

    if (UseDepth)
    {
        float depth = ReShade::GetLinearizedDepth(tapUV);
        mask *= smoothstep(SkyDepth - DepthSoftness, SkyDepth, depth);
    }

    float3 emit = LinearWorkflow ? ToLinear(srgb) : srgb;
    return emit * mask;
}

// ---------------------------------------------------------------- Passes
float4 PS_BrightPass(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
{
    // 4-tap box filter with per-tap depth masking to prevent foreground light bleeding & shimmering
    float2 texel = ReShade::PixelSize * 0.5;
    float3 color = (
        SampleBrightTap(uv + float2(-texel.x, -texel.y)) +
        SampleBrightTap(uv + float2( texel.x, -texel.y)) +
        SampleBrightTap(uv + float2(-texel.x,  texel.y)) +
        SampleBrightTap(uv + float2( texel.x,  texel.y))
    ) * 0.25;

    // Aspect-corrected radial mask around the light source position
    float distToLight = length(GetAspectCorrectedDelta(uv, LightPos));
    float radialMask = smoothstep(SourceRadius, SourceRadius * 0.5, distToLight);

    return float4(color * radialMask, 1.0);
}

// Pass 1 of 2-Pass Geometric Radial Blur (fine micro-steps)
float4 PS_RadialBlur1(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
{
    int N1 = max(8, Samples / 2);
    int N2 = max(8, Samples - N1);
    float totalEff = (float)(N1 * N2);

    float totalScale = exp(-Density * 2.5);
    float stepScale1 = pow(totalScale, 1.0 / totalEff);
    float stepDecay1 = pow(max(0.0001, Decay), 64.0 / totalEff);

    float2 vec = uv - LightPos;
    float curScale = 1.0;
    if (UseJitter)
    {
        float jitter = GetInterleavedGradientNoise(pos.xy);
        curScale = pow(stepScale1, jitter);
    }

    float illum = 1.0;
    float3 sum = 0.0;

    [loop]
    for (int i = 0; i < N1; i++)
    {
        float2 coord = LightPos + vec * curScale;

        // Prevent edge-clamping streaks when LightPos is placed outside [0.0, 1.0] screen bounds
        bool inBounds = all(coord >= 0.0) && all(coord <= 1.0);
        if (inBounds)
        {
            sum += tex2Dlod(GR_Bright, float4(coord, 0.0, 0.0)).rgb * illum;
        }

        curScale *= stepScale1;
        illum *= stepDecay1;
    }

    return float4(sum / (float)N1, 1.0);
}

// Pass 2 of 2-Pass Geometric Radial Blur (coarse macro-steps, exact self-similar factorization)
float4 PS_RadialBlur2(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
{
    int N1 = max(8, Samples / 2);
    int N2 = max(8, Samples - N1);
    float totalEff = (float)(N1 * N2);

    float totalScale = exp(-Density * 2.5);
    float stepScale2 = pow(totalScale, (float)N1 / totalEff);
    float stepDecay1 = pow(max(0.0001, Decay), 64.0 / totalEff);
    float stepDecay2 = pow(stepDecay1, (float)N1);

    float2 vec = uv - LightPos;
    float curScale = 1.0;
    float illum = 1.0;
    float3 sum = 0.0;

    [loop]
    for (int i = 0; i < N2; i++)
    {
        float2 coord = LightPos + vec * curScale;

        bool inBounds = all(coord >= 0.0) && all(coord <= 1.0);
        if (inBounds)
        {
            sum += tex2Dlod(GR_RaysTemp, float4(coord, 0.0, 0.0)).rgb * illum;
        }

        curScale *= stepScale2;
        illum *= stepDecay2;
    }

    // Apply weight and normalized sample scaling
    sum *= Weight * (10.0 / (float)N2);

    // Smooth exponential aspect-corrected distance falloff (no hard circular cutoff)
    float dist = length(GetAspectCorrectedDelta(uv, LightPos));
    float atten = exp(-dist * Falloff * 1.5);

    return float4(sum * atten, 1.0);
}

// Depth-aware bilateral upsample (when UseDepth is active) or gentle 5-tap denoise filter
float3 SampleRaysUpsampled(float2 uv, float centerDepth)
{
    float2 offset = ReShade::PixelSize * 1.5;
    float3 c0 = tex2D(GR_Rays, uv).rgb;
    float3 c1 = tex2D(GR_Rays, uv + float2( offset.x,  0.0)).rgb;
    float3 c2 = tex2D(GR_Rays, uv + float2(-offset.x,  0.0)).rgb;
    float3 c3 = tex2D(GR_Rays, uv + float2( 0.0,  offset.y)).rgb;
    float3 c4 = tex2D(GR_Rays, uv + float2( 0.0, -offset.y)).rgb;

    if (UseDepth && BilateralSharpness > 0.0)
    {
        float d1 = ReShade::GetLinearizedDepth(uv + float2( offset.x,  0.0));
        float d2 = ReShade::GetLinearizedDepth(uv + float2(-offset.x,  0.0));
        float d3 = ReShade::GetLinearizedDepth(uv + float2( 0.0,  offset.y));
        float d4 = ReShade::GetLinearizedDepth(uv + float2( 0.0, -offset.y));

        float w0 = 0.4;
        float w1 = 0.15 * exp(-abs(centerDepth - d1) * BilateralSharpness);
        float w2 = 0.15 * exp(-abs(centerDepth - d2) * BilateralSharpness);
        float w3 = 0.15 * exp(-abs(centerDepth - d3) * BilateralSharpness);
        float w4 = 0.15 * exp(-abs(centerDepth - d4) * BilateralSharpness);

        float wSum = max(0.0001, w0 + w1 + w2 + w3 + w4);
        return (c0 * w0 + c1 * w1 + c2 * w2 + c3 * w3 + c4 * w4) / wSum;
    }

    return c0 * 0.4 + (c1 + c2 + c3 + c4) * 0.15;
}

float4 PS_Combine(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
{
    // Debug View 1: Bright Pass Mask + Light Position Crosshair
    if (DebugView == 1)
    {
        float3 brightMask = tex2D(GR_Bright, uv).rgb;
        if (LinearWorkflow)
            brightMask = ToSRGB(brightMask);
        return float4(DrawCrosshair(brightMask, uv), 1.0);
    }

    float centerDepth = UseDepth ? ReShade::GetLinearizedDepth(uv) : 1.0;

    // Color gradient: neutral near light core, RayTint further along shafts
    float dist = length(GetAspectCorrectedDelta(uv, LightPos));
    float3 tint = LinearWorkflow ? ToLinear(RayTint) : RayTint;
    float3 gradTint = lerp(float3(1.0, 1.0, 1.0), tint, lerp(1.0, saturate(dist * 1.5), CoreGradient));

    float3 rays = SampleRaysUpsampled(uv, centerDepth) * gradTint * Intensity;

    // Configurable foreground depth occlusion
    if (UseDepth && ForegroundOcclusion > 0.0)
    {
        float fgMask = smoothstep(0.0, max(0.001, OcclusionRange), centerDepth);
        rays *= lerp(1.0, fgMask, ForegroundOcclusion);
    }

    // Debug View 2: Rays Only
    if (DebugView == 2)
    {
        float3 dbgRays = LinearWorkflow ? ToSRGB(rays) : rays;
        if (ShowLightPos)
            dbgRays = DrawCrosshair(dbgRays, uv);
        return float4(dbgRays, 1.0);
    }

    float3 baseColor = tex2D(ReShade::BackBuffer, uv).rgb;
    float3 workColor = LinearWorkflow ? ToLinear(baseColor) : baseColor;

    float3 result;
    if (ScreenBlend)
    {
        // Exponential highlight roll-off preserves RayTint saturation instead of hard-clipping at 1.0
        float3 softRays = 1.0 - exp(-max(rays, 0.0));
        result = 1.0 - (1.0 - saturate(workColor)) * (1.0 - softRays);
    }
    else
    {
        result = workColor + rays;
    }

    if (LinearWorkflow)
        result = ToSRGB(result);

    if (ShowLightPos)
        result = DrawCrosshair(result, uv);

    return float4(result, 1.0);
}

// ---------------------------------------------------------------- Technique
technique GodRays
<
    ui_label = "Helesthetic God Rays";
    ui_tooltip = "Upgraded 2-pass geometric screen-space God Ray / Light Shaft effect.";
>
{
    pass BrightPass
    {
        VertexShader = PostProcessVS;
        PixelShader = PS_BrightPass;
        RenderTarget = GR_BrightTex;
    }
    pass RadialBlur1
    {
        VertexShader = PostProcessVS;
        PixelShader = PS_RadialBlur1;
        RenderTarget = GR_RaysTempTex;
    }
    pass RadialBlur2
    {
        VertexShader = PostProcessVS;
        PixelShader = PS_RadialBlur2;
        RenderTarget = GR_RaysTex;
    }
    pass Combine
    {
        VertexShader = PostProcessVS;
        PixelShader = PS_Combine;
    }
}
