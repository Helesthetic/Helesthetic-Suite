/*
    Helesthetic_GodRays.fx (v1.2.1) - Screen-space God Ray / Light Shaft shader for ReShade / Helesthetic Studio
    @version 1.2.1
    Dual-Mode Architecture:
      - HGR_Active == 0: 100% Standalone ReShade UI mode (all ReShade sliders work independently)
      - HGR_Active == 1: Driven live by Helesthetic Studio Plugin via Bridge Channel 5 (3D Light / World tracking)
      - HGR_Active == 2: Bridge Standby / OFF (~0% GPU immediate passthrough)

    Pipeline:
      1. Half-res Bright-pass (4-tap box downsample + per-tap synchronized depth mask + linear energy)
      2. 2-Pass Geometric Radial Blur (ping-pong multiplicative stepping -> N1*N2 effective samples,
         sample-independent decay, IGN jitter, OOB masking, smooth exponential falloff)
      3. Combine (depth-aware bilateral upsample / denoise, configurable foreground occlusion,
         color gradient, soft highlight roll-off, linear/sRGB blending, and debug views)
*/

#include "ReShade.fxh"

// ---------------------------------------------------------------- Bridge Channel 5 Uniforms (Hidden)
uniform int    HGR_Active   < hidden = true; > = 0; // 0 = Standalone ReShade UI, 1 = Bridge Active, 2 = Bridge Standby/OFF
uniform float4 HGR_Source0  < hidden = true; > = float4(0.5, 0.15, 0.85, 0.6);    // (lightPosX, lightPosY, sourceRadius, falloff)
uniform float4 HGR_Ray0     < hidden = true; > = float4(0.9, 0.965, 0.25, 1.2);   // (density, decay, weight, intensity)
uniform float4 HGR_Color0   < hidden = true; > = float4(1.0, 0.92, 0.75, 0.25);   // (rayTintR, rayTintG, rayTintB, coreGradient)
uniform float4 HGR_Thresh0  < hidden = true; > = float4(0.7, 0.2, 0.98, 0.015);   // (threshold, softness, skyDepth, depthSoftness)
uniform float4 HGR_Depth0   < hidden = true; > = float4(0.35, 0.25, 40.0, 0.0);   // (fgOcclusion, occlusionRange, bilateralSharpness, reserved)
uniform int4   HGR_FlagsInt < hidden = true; > = int4(48, 0, 14, 0);              // (samples, debugView, flagsBitmask [1=ShowLightPos, 2=UseJitter, 4=ScreenBlend, 8=LinearWorkflow, 16=UseDepth], 0)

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

// ---------------------------------------------------------------- Dual-Mode Uniform Getters
float2 EffLightPos()            { return (HGR_Active == 1) ? HGR_Source0.xy : LightPos; }
float  EffSourceRadius()        { return (HGR_Active == 1) ? HGR_Source0.z  : SourceRadius; }
float  EffFalloff()             { return (HGR_Active == 1) ? HGR_Source0.w  : Falloff; }
int    EffSamples()             { return clamp((HGR_Active == 1) ? HGR_FlagsInt.x : Samples, 16, 128); }
float  EffDensity()             { return (HGR_Active == 1) ? HGR_Ray0.x     : Density; }
float  EffDecay()               { return (HGR_Active == 1) ? HGR_Ray0.y     : Decay; }
float  EffWeight()              { return (HGR_Active == 1) ? HGR_Ray0.z     : Weight; }
float  EffIntensity()           { return (HGR_Active == 1) ? HGR_Ray0.w     : Intensity; }
float3 EffRayTint()             { return (HGR_Active == 1) ? HGR_Color0.xyz : RayTint; }
float  EffCoreGradient()        { return (HGR_Active == 1) ? HGR_Color0.w   : CoreGradient; }
float  EffThreshold()           { return (HGR_Active == 1) ? HGR_Thresh0.x  : Threshold; }
float  EffSoftness()            { return (HGR_Active == 1) ? HGR_Thresh0.y  : Softness; }
float  EffSkyDepth()            { return (HGR_Active == 1) ? HGR_Thresh0.z  : SkyDepth; }
float  EffDepthSoftness()       { return (HGR_Active == 1) ? HGR_Thresh0.w  : DepthSoftness; }
float  EffForegroundOcclusion() { return (HGR_Active == 1) ? HGR_Depth0.x   : ForegroundOcclusion; }
float  EffOcclusionRange()      { return (HGR_Active == 1) ? HGR_Depth0.y   : OcclusionRange; }
float  EffBilateralSharpness()  { return (HGR_Active == 1) ? HGR_Depth0.z   : BilateralSharpness; }
float  EffLightDepth()          { return (HGR_Active == 1) ? HGR_Depth0.w   : 0.0; }
int    EffDebugView()           { return (HGR_Active == 1) ? HGR_FlagsInt.y : DebugView; }
bool   EffShowLightPos()        { return (HGR_Active == 1) ? (((uint)max(HGR_FlagsInt.z, 0) & 1u)  != 0u) : ShowLightPos; }
bool   EffUseJitter()           { return (HGR_Active == 1) ? (((uint)max(HGR_FlagsInt.z, 0) & 2u)  != 0u) : UseJitter; }
bool   EffScreenBlend()         { return (HGR_Active == 1) ? (((uint)max(HGR_FlagsInt.z, 0) & 4u)  != 0u) : ScreenBlend; }
bool   EffLinearWorkflow()      { return (HGR_Active == 1) ? (((uint)max(HGR_FlagsInt.z, 0) & 8u)  != 0u) : LinearWorkflow; }
bool   EffUseDepth()            { return (HGR_Active == 1) ? (((uint)max(HGR_FlagsInt.z, 0) & 16u) != 0u) : UseDepth; }
bool   EffDirectionalMode()     { return (HGR_Active == 1) ? (((uint)max(HGR_FlagsInt.z, 0) & 32u) != 0u) : false; }

float2 EffRayDirScreen()
{
    float2 d = HGR_Source0.xy;
    float len = length(d);
    return (len > 1e-4) ? (d / len) : float2(0.0, -1.0);
}

float2 EffRayDirUV()
{
    float2 d = EffRayDirScreen();
    return float2(d.x / BUFFER_ASPECT_RATIO, d.y);
}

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
    MagFilter = POINT; MinFilter = POINT; MipFilter = POINT;
};

// ---------------------------------------------------------------- Helper Functions
float3 ToLinear(float3 c)
{
    c = max(c, 0.0);
    return lerp(c / 12.92, pow((c + 0.055) / 1.055, 2.4), step(0.04045, c));
}

float3 ToSRGB(float3 c)
{
    c = max(c, 0.0);
    return lerp(c * 12.92, 1.055 * pow(max(c, 1e-6), 1.0 / 2.4) - 0.055, step(0.0031308, c));
}

float3 SanitizeColor(float3 c)
{
    return float3(
        (c.r > 0.0 && c.r < 64.0) ? c.r : 0.0,
        (c.g > 0.0 && c.g < 64.0) ? c.g : 0.0,
        (c.b > 0.0 && c.b < 64.0) ? c.b : 0.0
    );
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

// Draws a subtle high-contrast reticle + SourceRadius ring (Radial) or incoming shaft arrow (Directional)
float3 DrawCrosshair(float3 baseColor, float2 uv)
{
    if (EffDirectionalMode())
    {
        float2 p = GetAspectCorrectedDelta(uv, float2(0.5, 0.5));
        float2 dir = EffRayDirScreen(); // points toward incoming light source
        float2 shaftDir = -dir;         // points along falling light shaft
        float along = dot(p, shaftDir);
        float perp = abs(dot(p, float2(-shaftDir.y, shaftDir.x)));
        float stem = (along > -0.055 && along < 0.055) ? (1.0 - smoothstep(0.002, 0.004, perp)) : 0.0;
        float sunDist = length(p - dir * 0.065);
        float sunDot = 1.0 - smoothstep(0.007, 0.010, sunDist);
        float3 res = lerp(baseColor, float3(1.0, 0.90, 0.45), stem * 0.85);
        res = lerp(res, float3(1.0, 0.95, 0.65), sunDot);
        return res;
    }

    float dist = length(GetAspectCorrectedDelta(uv, EffLightPos()));
    float innerDot = 1.0 - smoothstep(0.004, 0.006, dist);
    float outerRing = smoothstep(0.009, 0.0105, dist) * (1.0 - smoothstep(0.0125, 0.014, dist));
    float radiusRing = 1.0 - smoothstep(0.002, 0.0045, abs(dist - EffSourceRadius()));
    float3 result = lerp(baseColor, float3(1.0, 0.84, 0.42), radiusRing * 0.35);
    result = lerp(result, float3(1.0, 1.0, 1.0), outerRing * 0.9);
    result = lerp(result, float3(1.0, 0.15, 0.15), innerDot);
    return result;
}

// Evaluates a single sub-pixel tap for BrightPass with synchronized color + depth masking
float3 SampleBrightTap(float2 tapUV, float threshold, float softness, bool useDepth, float skyDepth, float depthSoftness, bool linearWorkflow)
{
    float3 srgb = tex2Dlod(ReShade::BackBuffer, float4(tapUV, 0.0, 0.0)).rgb;
    float luma = dot(srgb, float3(0.2126, 0.7152, 0.0722));
    float mask = smoothstep(threshold, threshold + softness, luma);

    if (useDepth)
    {
        float depth = ReShade::GetLinearizedDepth(tapUV);
        mask *= smoothstep(skyDepth - depthSoftness, skyDepth, depth);
    }

    float3 emit = linearWorkflow ? ToLinear(srgb) : srgb;
    return emit * mask;
}

// ---------------------------------------------------------------- Passes
float4 PS_BrightPass(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
{
    if (HGR_Active == 2)
        return float4(0.0, 0.0, 0.0, 1.0);

    float threshold = EffThreshold();
    float softness = EffSoftness();
    bool useDepth = EffUseDepth();
    float skyDepth = EffSkyDepth();
    float depthSoftness = EffDepthSoftness();
    bool linearWorkflow = EffLinearWorkflow();
    float2 lightPos = EffLightPos();
    float sourceRadius = EffSourceRadius();

    // 4-tap box filter with per-tap depth masking to prevent foreground light bleeding & shimmering
    float2 texel = ReShade::PixelSize * 0.5;
    float3 color = (
        SampleBrightTap(uv + float2(-texel.x, -texel.y), threshold, softness, useDepth, skyDepth, depthSoftness, linearWorkflow) +
        SampleBrightTap(uv + float2( texel.x, -texel.y), threshold, softness, useDepth, skyDepth, depthSoftness, linearWorkflow) +
        SampleBrightTap(uv + float2(-texel.x,  texel.y), threshold, softness, useDepth, skyDepth, depthSoftness, linearWorkflow) +
        SampleBrightTap(uv + float2( texel.x,  texel.y), threshold, softness, useDepth, skyDepth, depthSoftness, linearWorkflow)
    ) * 0.25;

    float radialMask = 1.0;
    if (EffDirectionalMode())
    {
        if (sourceRadius < 1.85)
        {
            float2 dir = EffRayDirScreen();
            float edgeProj = dot(uv - 0.5, dir) + 0.5; // 1.0 at incoming edge, 0.0 at opposite edge
            float cutoff = 1.0 - saturate(sourceRadius * 0.55);
            radialMask = smoothstep(cutoff - 0.15, cutoff + 0.25, edgeProj);
        }
    }
    else
    {
        // Aspect-corrected radial mask around the light source position
        float distToLight = length(GetAspectCorrectedDelta(uv, lightPos));
        radialMask = smoothstep(sourceRadius, sourceRadius * 0.5, distToLight);
    }

    return float4(SanitizeColor(color * radialMask), 1.0);
}

// Pass 1 of 2-Pass Geometric Radial / Hierarchical Directional Blur (fine micro-steps)
float4 PS_RadialBlur1(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
{
    if (HGR_Active == 2)
        return float4(0.0, 0.0, 0.0, 1.0);

    int samples = EffSamples();
    int N1 = max(8, samples / 2);
    int N2 = max(8, samples - N1);
    float totalEff = (float)(N1 * N2);
    float stepDecay1 = pow(max(0.0001, EffDecay()), 64.0 / totalEff);
    float illum = 1.0;
    float3 sum = 0.0;

    if (EffDirectionalMode())
    {
        float totalReach = EffDensity() * 0.55;
        float stepLen1 = totalReach / totalEff;
        float2 dirUV = EffRayDirUV();
        float curDist = EffUseJitter() ? (GetInterleavedGradientNoise(pos.xy) * stepLen1) : 0.0;

        [loop]
        for (int i = 0; i < N1; i++)
        {
            float2 coord = uv + dirUV * curDist;
            if (all(coord >= 0.0) && all(coord <= 1.0))
                sum += tex2Dlod(GR_Bright, float4(coord, 0.0, 0.0)).rgb * illum;

            curDist += stepLen1;
            illum *= stepDecay1;
        }
        return float4(SanitizeColor(sum / (float)N1), 1.0);
    }

    float totalScale = exp(-EffDensity() * 2.5);
    float stepScale1 = pow(totalScale, 1.0 / totalEff);

    float2 lightPos = EffLightPos();
    float2 vec = uv - lightPos;
    float curScale = 1.0;
    if (EffUseJitter())
    {
        float jitter = GetInterleavedGradientNoise(pos.xy);
        curScale = pow(stepScale1, jitter);
    }

    [loop]
    for (int i = 0; i < N1; i++)
    {
        float2 coord = lightPos + vec * curScale;

        // Prevent edge-clamping streaks when LightPos is placed outside [0.0, 1.0] screen bounds
        bool inBounds = all(coord >= 0.0) && all(coord <= 1.0);
        if (inBounds)
        {
            sum += tex2Dlod(GR_Bright, float4(coord, 0.0, 0.0)).rgb * illum;
        }

        curScale *= stepScale1;
        illum *= stepDecay1;
    }

    return float4(SanitizeColor(sum / (float)N1), 1.0);
}

// Pass 2 of 2-Pass Geometric Radial / Hierarchical Directional Blur (coarse macro-steps)
float4 PS_RadialBlur2(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
{
    if (HGR_Active == 2)
        return float4(0.0, 0.0, 0.0, 1.0);

    int samples = EffSamples();
    int N1 = max(8, samples / 2);
    int N2 = max(8, samples - N1);
    float totalEff = (float)(N1 * N2);
    float stepDecay1 = pow(max(0.0001, EffDecay()), 64.0 / totalEff);
    float stepDecay2 = pow(stepDecay1, (float)N1);
    float illum = 1.0;
    float3 sum = 0.0;

    if (EffDirectionalMode())
    {
        float totalReach = EffDensity() * 0.55;
        float stepLen2 = (totalReach / totalEff) * (float)N1;
        float2 dirUV = EffRayDirUV();
        float curDist = 0.0;

        [loop]
        for (int i = 0; i < N2; i++)
        {
            float2 coord = uv + dirUV * curDist;
            if (all(coord >= 0.0) && all(coord <= 1.0))
                sum += tex2Dlod(GR_RaysTemp, float4(coord, 0.0, 0.0)).rgb * illum;

            curDist += stepLen2;
            illum *= stepDecay2;
        }

        sum *= EffWeight() * (10.0 / (float)N2);
        float atten = exp(-EffFalloff() * 0.35);
        return float4(SanitizeColor(sum * atten), 1.0);
    }

    float totalScale = exp(-EffDensity() * 2.5);
    float stepScale2 = pow(totalScale, (float)N1 / totalEff);

    float2 lightPos = EffLightPos();
    float2 vec = uv - lightPos;
    float curScale = 1.0;

    [loop]
    for (int i = 0; i < N2; i++)
    {
        float2 coord = lightPos + vec * curScale;

        bool inBounds = all(coord >= 0.0) && all(coord <= 1.0);
        if (inBounds)
        {
            sum += tex2Dlod(GR_RaysTemp, float4(coord, 0.0, 0.0)).rgb * illum;
        }

        curScale *= stepScale2;
        illum *= stepDecay2;
    }

    // Apply weight and normalized sample scaling
    sum *= EffWeight() * (10.0 / (float)N2);

    // Smooth exponential aspect-corrected distance falloff (no hard circular cutoff)
    float dist = length(GetAspectCorrectedDelta(uv, lightPos));
    float atten = exp(-dist * EffFalloff() * 1.5);

    return float4(SanitizeColor(sum * atten), 1.0);
}

// 4-tap Joint-Bilateral Upsample using relative depth difference (falls back to clean bilinear when depth off)
float3 SampleRaysUpsampled(float2 uv, float centerDepth, bool useDepthEdge, float bilateralSharpness)
{
    float2 halfRes = float2(BUFFER_WIDTH / 2, BUFFER_HEIGHT / 2);
    float2 invHalf = rcp(halfRes);
    float2 fCoord  = uv * halfRes - 0.5;
    float2 baseIdx = floor(fCoord);
    float2 fracUV  = saturate(fCoord - baseIdx);

    float2 uv00 = (baseIdx + float2(0.5, 0.5)) * invHalf;
    float2 uv10 = (baseIdx + float2(1.5, 0.5)) * invHalf;
    float2 uv01 = (baseIdx + float2(0.5, 1.5)) * invHalf;
    float2 uv11 = (baseIdx + float2(1.5, 1.5)) * invHalf;

    float3 c00 = tex2Dlod(GR_Rays, float4(uv00, 0.0, 0.0)).rgb;
    float3 c10 = tex2Dlod(GR_Rays, float4(uv10, 0.0, 0.0)).rgb;
    float3 c01 = tex2Dlod(GR_Rays, float4(uv01, 0.0, 0.0)).rgb;
    float3 c11 = tex2Dlod(GR_Rays, float4(uv11, 0.0, 0.0)).rgb;

    float f00 = (1.0 - fracUV.x) * (1.0 - fracUV.y);
    float f10 = fracUV.x         * (1.0 - fracUV.y);
    float f01 = (1.0 - fracUV.x) * fracUV.y;
    float f11 = fracUV.x         * fracUV.y;

    if (useDepthEdge && bilateralSharpness > 0.0)
    {
        float invD = rcp(centerDepth + 0.001);
        float d00 = abs(centerDepth - ReShade::GetLinearizedDepth(uv00)) * invD;
        float d10 = abs(centerDepth - ReShade::GetLinearizedDepth(uv10)) * invD;
        float d01 = abs(centerDepth - ReShade::GetLinearizedDepth(uv01)) * invD;
        float d11 = abs(centerDepth - ReShade::GetLinearizedDepth(uv11)) * invD;

        float w00 = f00 * exp(-d00 * bilateralSharpness);
        float w10 = f10 * exp(-d10 * bilateralSharpness);
        float w01 = f01 * exp(-d01 * bilateralSharpness);
        float w11 = f11 * exp(-d11 * bilateralSharpness);

        float wSum = w00 + w10 + w01 + w11;
        if (wSum < 1e-4)
        {
            float3 bestC = c00;
            float  bestD = d00;
            if (d10 < bestD) { bestD = d10; bestC = c10; }
            if (d01 < bestD) { bestD = d01; bestC = c01; }
            if (d11 < bestD) { bestC = c11; }
            return bestC;
        }
        return (c00 * w00 + c10 * w10 + c01 * w01 + c11 * w11) / wSum;
    }

    return c00 * f00 + c10 * f10 + c01 * f01 + c11 * f11;
}

float4 PS_Combine(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
{
    float3 baseColor = tex2Dlod(ReShade::BackBuffer, float4(uv, 0.0, 0.0)).rgb;

    if (HGR_Active == 2)
        return float4(baseColor, 1.0);

    int debugView = EffDebugView();
    bool linearWorkflow = EffLinearWorkflow();
    bool showLightPos = EffShowLightPos();
    float effIntensity = EffIntensity();

    if (debugView == 0 && !showLightPos && effIntensity <= 1e-4)
        return float4(baseColor, 1.0);

    // Debug View 1: Bright Pass Mask + Light Position Crosshair
    if (debugView == 1)
    {
        float3 brightMask = SanitizeColor(tex2Dlod(GR_Bright, float4(uv, 0.0, 0.0)).rgb);
        if (linearWorkflow)
            brightMask = ToSRGB(brightMask);
        return float4(DrawCrosshair(saturate(brightMask), uv), 1.0);
    }

    bool  useDepth    = EffUseDepth();
    float lightDepth  = EffLightDepth();
    bool  has3DDepth  = (lightDepth > 0.0001 && lightDepth < 0.999);
    bool  useDepthUp  = useDepth || has3DDepth;
    float centerDepth = useDepthUp ? ReShade::GetLinearizedDepth(uv) : 1.0;

    // Color gradient: neutral near light core/incoming edge, RayTint further along shafts
    float dist = EffDirectionalMode()
        ? saturate(1.0 - (dot(uv - 0.5, EffRayDirScreen()) + 0.5))
        : length(GetAspectCorrectedDelta(uv, EffLightPos()));
    float3 rawTint = EffRayTint();
    float3 tint = linearWorkflow ? ToLinear(rawTint) : rawTint;
    float3 gradTint = lerp(float3(1.0, 1.0, 1.0), tint, lerp(1.0, saturate(dist * 1.5), EffCoreGradient()));

    float3 rays = SanitizeColor(SampleRaysUpsampled(uv, centerDepth, useDepthUp, EffBilateralSharpness()) * gradTint * effIntensity);

    // Foreground depth occlusion:
    // - When a 3D light/gizmo depth is provided, occlude surfaces strictly in front of the 3D source (even indoors!)
    // - Otherwise, fall back to Sky-mode OcclusionRange when UseDepth is enabled.
    float fgOcclusion = EffForegroundOcclusion();
    if (fgOcclusion > 0.0)
    {
        if (has3DDepth)
        {
            float margin = max(lightDepth * 0.12, 0.002);
            float fgMask = smoothstep(lightDepth - margin, lightDepth + margin * 0.25, centerDepth);
            rays *= lerp(1.0, fgMask, fgOcclusion);
        }
        else if (useDepth)
        {
            float fgMask = smoothstep(0.0, max(0.001, EffOcclusionRange()), centerDepth);
            rays *= lerp(1.0, fgMask, fgOcclusion);
        }
    }

    // Debug View 2: Rays Only
    if (debugView == 2)
    {
        float3 dbgRays = linearWorkflow ? ToSRGB(rays) : rays;
        if (showLightPos)
            dbgRays = DrawCrosshair(dbgRays, uv);
        return float4(saturate(dbgRays), 1.0);
    }

    float3 workColor = linearWorkflow ? ToLinear(baseColor) : baseColor;

    float3 result;
    if (EffScreenBlend())
    {
        // Exponential highlight roll-off preserves RayTint saturation instead of hard-clipping at 1.0
        float3 softRays = 1.0 - exp(-max(rays, 0.0));
        result = 1.0 - (1.0 - saturate(workColor)) * (1.0 - softRays);
    }
    else
    {
        result = workColor + rays;
    }

    if (linearWorkflow)
        result = ToSRGB(result);

    if (showLightPos)
        result = DrawCrosshair(result, uv);

    return float4(saturate(result), 1.0);
}

// ---------------------------------------------------------------- Technique
technique GodRays
<
    ui_label = "Helesthetic God Rays";
    ui_tooltip = "Upgraded 2-pass geometric screen-space God Ray / Light Shaft effect (Standalone + Helesthetic Studio Bridge).";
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
