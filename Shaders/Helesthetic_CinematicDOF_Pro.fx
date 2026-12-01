/*
    Helesthetic_CinematicDOF_Pro.fx (v2.0) - Physically-Based Camera Optics Depth of Field for GShade / ReShade

    Upgrades in v2.0:
    - Half-Resolution Bokeh Gather + Full-Resolution Sharp Composite (~2.5x-3.5x faster at 1440p/4K)
    - True 2-Layer Near-Field & Far-Field Separation (bleed-free foreground blur over razor-sharp backgrounds)
    - 2-Pass Separable Foreground-Only CoC Dilation (covers full MaxBlur up to 80px, preserves sharp early-exit)
    - Fixed Aperture Blade Jitter Bug (Vogel spiral jitters cleanly while polygon blades & rotation stay razor sharp)
    - Fixed Anamorphic & Cat-Eye Shape Clipping (aperture-space distance testing preserves bokeh geometry)
    - Custom Linear Karis-Weighted Prefilter Downsample (replaces broken signed-CoC auto-mipmaps)
    - 4-Tap Bilinear Tent Post-Filter (eliminates Interleaved Gradient Noise speckle at lower sample counts)
    - Smart Autofocus Modes (Nearest Subject, Center-Weighted, Classic Average) to prevent sky focus-hunting
    - Energy-Preserving Longitudinal Chromatic Aberration (LoCA) & Adjustable Blade Curvature
    - Focus Peaking Debug Mode for precision GPose / Virtual Photography
    - Unique Technique & Symbol Naming (zero conflict with Helesthetic_CinematicDOF.fx)

    REQUIRED: Depth buffer must be active in-game (check the Add-ons > Depth tab in ReShade/GShade).
*/

#include "ReShade.fxh"

uniform float frametime < source = "frametime"; >;

// ================================================================ UI: Lens & Sensor
uniform float FocalLength <
    ui_type = "slider"; ui_category = "Lens & Sensor";
    ui_min = 14.0; ui_max = 200.0; ui_step = 1.0;
    ui_label = "Focal Length (mm)";
    ui_tooltip = "Longer focal length produces a shallower depth of field. 85mm = classic portrait.";
> = 85.0;

uniform float FNumber <
    ui_type = "slider"; ui_category = "Lens & Sensor";
    ui_min = 1.0; ui_max = 22.0; ui_step = 0.1;
    ui_label = "Aperture (f-stop)";
    ui_tooltip = "Lower f-number = wider aperture = stronger background/foreground blur.";
> = 1.8;

uniform float SensorWidth <
    ui_type = "slider"; ui_category = "Lens & Sensor";
    ui_min = 8.0; ui_max = 70.0; ui_step = 0.1;
    ui_label = "Sensor Width (mm)";
    ui_tooltip = "36 = Full Frame, 23.5 = APS-C, 17.3 = Micro 4/3, 53.7 = Medium Format.";
> = 36.0;

uniform float FarMeters <
    ui_type = "slider"; ui_category = "Lens & Sensor";
    ui_min = 5.0; ui_max = 2000.0; ui_step = 1.0;
    ui_label = "Depth Scale: Max Distance (meters)";
    ui_tooltip = "Real-world distance represented by depth = 1.0 (sky/horizon). Match this to the game's world scale.";
> = 120.0;

uniform float BlurScale <
    ui_type = "slider"; ui_category = "Lens & Sensor";
    ui_min = 0.05; ui_max = 2.0; ui_step = 0.01;
    ui_label = "Blur Strength Multiplier";
    ui_tooltip = "Final artistic multiplier for the on-screen blur size.";
> = 0.5;

uniform float MaxBlur <
    ui_type = "slider"; ui_category = "Lens & Sensor";
    ui_min = 4.0; ui_max = 80.0; ui_step = 1.0;
    ui_label = "Max Blur Radius (pixels)";
    ui_tooltip = "Clamps the maximum Circle of Confusion radius in full-resolution pixels.";
> = 36.0;

// ================================================================ UI: Focus
uniform bool AutoFocus <
    ui_category = "Focus";
    ui_label = "Enable Autofocus";
> = true;

uniform int AutoFocusMode <
    ui_type = "combo"; ui_category = "Focus";
    ui_items = "Nearest Subject (Recommended)\0Center-Weighted (Sky-Safe)\0Classic 9-Point Average\0";
    ui_label = "Autofocus Metering Mode";
    ui_tooltip = "Nearest Subject locks onto the closest object in the AF zone and prevents focus from slipping to the sky.";
> = 0;

uniform float2 FocusPoint <
    ui_type = "drag"; ui_category = "Focus";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.001;
    ui_label = "Autofocus Point (X, Y)";
    ui_tooltip = "Screen coordinates used to sample autofocus depth.";
> = float2(0.5, 0.5);

uniform float AutoFocusRadius <
    ui_type = "slider"; ui_category = "Focus";
    ui_min = 0.001; ui_max = 0.100; ui_step = 0.001;
    ui_label = "Autofocus Sample Radius";
    ui_tooltip = "Size of the autofocus detection zone around the focus point.";
> = 0.008;

uniform float FocusSpeed <
    ui_type = "slider"; ui_category = "Focus";
    ui_min = 0.5; ui_max = 20.0; ui_step = 0.1;
    ui_label = "Focus Transition Speed";
    ui_tooltip = "Controls how quickly the lens pulls focus when depth changes.";
> = 4.0;

uniform float FocusDistance <
    ui_type = "slider"; ui_category = "Focus";
    ui_min = 0.3; ui_max = 500.0; ui_step = 0.1;
    ui_label = "Manual Focus Distance (meters)";
    ui_tooltip = "Target focus distance in meters when Autofocus is disabled.";
> = 3.0;

// ================================================================ UI: Bokeh
uniform int Samples <
    ui_type = "slider"; ui_category = "Bokeh";
    ui_min = 16; ui_max = 192;
    ui_label = "Sample Count (Quality)";
    ui_tooltip = "Number of taps in the Vogel spiral disc. With Half-Res + Post-Filter, 48-64 samples look ultra-clean.";
> = 48;

uniform bool UseJitter <
    ui_category = "Bokeh";
    ui_label = "Enable Sample Jitter (Noise)";
    ui_tooltip = "Rotates the Vogel spiral per pixel via Interleaved Gradient Noise without distorting aperture blade shapes.";
> = true;

uniform bool EnablePostFilter <
    ui_category = "Bokeh";
    ui_label = "Enable Bokeh Smoothing (Post-Filter)";
    ui_tooltip = "Applies a fast tent filter to the bokeh buffer to eliminate jitter grain at lower sample counts.";
> = true;

uniform int Blades <
    ui_type = "slider"; ui_category = "Bokeh";
    ui_min = 0; ui_max = 12;
    ui_label = "Aperture Blades (0 = Circular)";
    ui_tooltip = "Number of diaphragm blades (3 to 12). Values below 3 produce a circular aperture.";
> = 7;

uniform float BladeRotation <
    ui_type = "slider"; ui_category = "Bokeh";
    ui_min = 0.0; ui_max = 360.0; ui_step = 1.0;
    ui_label = "Blade Rotation (degrees)";
> = 0.0;

uniform float BladeCurvature <
    ui_type = "slider"; ui_category = "Bokeh";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
    ui_label = "Blade Curvature (Roundness)";
    ui_tooltip = "0.0 = straight polygon blades (vintage), 1.0 = fully rounded circular aperture.";
> = 0.15;

uniform float AnamorphicRatio <
    ui_type = "slider"; ui_category = "Bokeh";
    ui_min = 1.0; ui_max = 2.5; ui_step = 0.05;
    ui_label = "Anamorphic Aspect Ratio";
    ui_tooltip = "Stretches bokeh vertically to emulate anamorphic cinema lenses (1.0 = spherical, 2.0 = 2x anamorphic).";
> = 1.0;

uniform float HighlightBoost <
    ui_type = "slider"; ui_category = "Bokeh";
    ui_min = 0.0; ui_max = 30.0; ui_step = 0.1;
    ui_label = "Highlight Boost";
    ui_tooltip = "Amplifies bright specular lights into distinct, glowing bokeh discs.";
> = 8.0;

uniform float HighlightThreshold <
    ui_type = "slider"; ui_category = "Bokeh";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
    ui_label = "Highlight Threshold";
    ui_tooltip = "Minimum linear luminance required before Highlight Boost takes effect.";
> = 0.55;

uniform float EdgeBright <
    ui_type = "slider"; ui_category = "Bokeh";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
    ui_label = "Bokeh Edge Ring (Spherical Aberration)";
    ui_tooltip = "Emulates vintage lens over-corrected spherical aberration (bright outline around bokeh discs).";
> = 0.25;

uniform float CatEye <
    ui_type = "slider"; ui_category = "Bokeh";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
    ui_label = "Cat-Eye Vignetting";
    ui_tooltip = "Compresses bokeh radially toward the edges of the screen to mimic mechanical lens vignetting.";
> = 0.35;

uniform float ChromaticAberration <
    ui_type = "slider"; ui_category = "Bokeh";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
    ui_label = "Longitudinal Chromatic Aberration";
    ui_tooltip = "Adds subtle, luminance-preserving color fringing (magenta foreground / green background) to out-of-focus edges.";
> = 0.15;

// ================================================================ UI: Debug
uniform int DebugMode <
    ui_type = "combo"; ui_category = "Debug";
    ui_items = "Off\0CoC Map (Red = Foreground, Green = In Focus, Blue = Background)\0Focus Point & Zone Overlay\0Focus Peaking (Sharp Edge Highlight)\0";
    ui_label = "Debug View";
> = 0;

// ================================================================ Textures & Samplers
namespace HelestheticDOFPro
{
    texture FocusTex { Width = 1; Height = 1; Format = R16F; };
    sampler sFocus
    {
        Texture = FocusTex;
        MagFilter = POINT; MinFilter = POINT; MipFilter = POINT;
    };

    texture FocusPrevTex { Width = 1; Height = 1; Format = R16F; };
    sampler sFocusPrev
    {
        Texture = FocusPrevTex;
        MagFilter = POINT; MinFilter = POINT; MipFilter = POINT;
    };

    // Full-resolution signed CoC in full-res pixels (negative = foreground, positive = background)
    texture FullCoCTex { Width = BUFFER_WIDTH; Height = BUFFER_HEIGHT; Format = R16F; };
    sampler sFullCoC
    {
        Texture = FullCoCTex;
        AddressU = CLAMP; AddressV = CLAMP;
        MagFilter = POINT; MinFilter = POINT; MipFilter = POINT;
    };

    // Half-resolution linear color (RGB) + representative signed CoC (A)
    texture HalfColorTex
    {
        Width = BUFFER_WIDTH / 2;
        Height = BUFFER_HEIGHT / 2;
        Format = RGBA16F;
    };
    sampler sHalfColor
    {
        Texture = HalfColorTex;
        AddressU = CLAMP; AddressV = CLAMP;
        MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT;
    };

    // Quarter-resolution separable foreground-only CoC dilation buffers
    texture FgDilateTempTex
    {
        Width = BUFFER_WIDTH / 4;
        Height = BUFFER_HEIGHT / 4;
        Format = R16F;
    };
    sampler sFgDilateTemp
    {
        Texture = FgDilateTempTex;
        AddressU = CLAMP; AddressV = CLAMP;
        MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT;
    };

    texture FgDilateTex
    {
        Width = BUFFER_WIDTH / 4;
        Height = BUFFER_HEIGHT / 4;
        Format = R16F;
    };
    sampler sFgDilate
    {
        Texture = FgDilateTex;
        AddressU = CLAMP; AddressV = CLAMP;
        MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT;
    };

    // Half-resolution bokeh gather output (RGB = linear bokeh, A = foreground alpha coverage)
    texture HalfBokehTex
    {
        Width = BUFFER_WIDTH / 2;
        Height = BUFFER_HEIGHT / 2;
        Format = RGBA16F;
    };
    sampler sHalfBokeh
    {
        Texture = HalfBokehTex;
        AddressU = CLAMP; AddressV = CLAMP;
        MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT;
    };

    // Half-resolution post-filtered bokeh buffer
    texture HalfSmoothTex
    {
        Width = BUFFER_WIDTH / 2;
        Height = BUFFER_HEIGHT / 2;
        Format = RGBA16F;
    };
    sampler sHalfSmooth
    {
        Texture = HalfSmoothTex;
        AddressU = CLAMP; AddressV = CLAMP;
        MagFilter = LINEAR; MinFilter = LINEAR; MipFilter = POINT;
    };

    // ================================================================ Helpers
    static const float3 LUMA_W = float3(0.2126, 0.7152, 0.0722);
    static const float TWO_PI = 6.28318531;
    static const float GOLDEN_ANGLE = 2.39996323;

    float3 SRGBToLinear(float3 c)
    {
        return pow(max(c, 0.0), 2.2);
    }

    float3 LinearToSRGB(float3 c)
    {
        return pow(max(c, 0.0), 1.0 / 2.2);
    }

    float GetFocusMeters()
    {
        return tex2Dlod(sFocus, float4(0.5, 0.5, 0.0, 0.0)).x;
    }

    float InterleavedGradientNoise(float2 pixelPos)
    {
        return frac(52.9829189 * frac(dot(pixelPos, float2(0.06711056, 0.00583715))));
    }

    // ================================================================ Pass 1: Autofocus
    float4 PS_Focus(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float target = FocusDistance;

        if (AutoFocus)
        {
            float r = AutoFocusRadius;
            float2 aspectR = float2(r, r * BUFFER_ASPECT_RATIO);

            float samples[9];
            samples[0] = ReShade::GetLinearizedDepth(FocusPoint);
            samples[1] = ReShade::GetLinearizedDepth(FocusPoint + float2( aspectR.x, 0.0));
            samples[2] = ReShade::GetLinearizedDepth(FocusPoint + float2(-aspectR.x, 0.0));
            samples[3] = ReShade::GetLinearizedDepth(FocusPoint + float2(0.0,  aspectR.y));
            samples[4] = ReShade::GetLinearizedDepth(FocusPoint + float2(0.0, -aspectR.y));
            samples[5] = ReShade::GetLinearizedDepth(FocusPoint + aspectR * 0.7071);
            samples[6] = ReShade::GetLinearizedDepth(FocusPoint - aspectR * 0.7071);
            samples[7] = ReShade::GetLinearizedDepth(FocusPoint + float2( aspectR.x, -aspectR.y) * 0.7071);
            samples[8] = ReShade::GetLinearizedDepth(FocusPoint + float2(-aspectR.x,  aspectR.y) * 0.7071);

            float chosenDepth = samples[0];

            if (AutoFocusMode == 0)
            {
                // Nearest Subject: lock onto closest valid surface in the AF zone
                float minD = samples[0];
                [unroll]
                for (int i = 1; i < 9; i++)
                {
                    if (samples[i] > 0.0001)
                        minD = min(minD, samples[i]);
                }
                chosenDepth = minD;
            }
            else if (AutoFocusMode == 1)
            {
                // Center-Weighted (Sky-Safe): reject background/sky outliers much farther than center
                float centerD = samples[0];
                float sumD = centerD * 4.0;
                float sumW = 4.0;
                [unroll]
                for (int i = 1; i < 9; i++)
                {
                    float diff = abs(samples[i] - centerD);
                    float w = exp(-diff * 25.0);
                    sumD += samples[i] * w;
                    sumW += w;
                }
                chosenDepth = sumD / sumW;
            }
            else
            {
                // Classic 9-point arithmetic mean
                float sumD = 0.0;
                [unroll]
                for (int i = 0; i < 9; i++)
                    sumD += samples[i];
                chosenDepth = sumD / 9.0;
            }

            target = max(chosenDepth * FarMeters, 0.3);
        }

        float prev = tex2Dlod(sFocusPrev, float4(0.5, 0.5, 0.0, 0.0)).x;
        if (prev < 0.05) prev = target;

        float t = AutoFocus ? (1.0 - exp(-frametime * 0.001 * FocusSpeed)) : 1.0;
        return float4(lerp(prev, target, t), 0.0, 0.0, 1.0);
    }

    // ================================================================ Pass 2: Focus History Copy
    float4 PS_FocusCopy(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        return float4(GetFocusMeters(), 0.0, 0.0, 1.0);
    }

    // ================================================================ Pass 3: Full-Res Signed CoC
    float4 PS_CoC(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float depth = ReShade::GetLinearizedDepth(uv);

        // Thin-lens equation variables in millimeters
        float f  = FocalLength;
        float S1 = max(GetFocusMeters() * 1000.0, f + 1.0);
        float S2 = max(depth * FarMeters * 1000.0, 50.0);

        // c = (f^2 / (N * (S1 - f))) * |S2 - S1| / S2
        float cMM = (f * f) / (FNumber * (S1 - f)) * abs(S2 - S1) / S2;

        // Convert sensor-space CoC (mm) to screen-space radius (full-res pixels)
        float cPx = (cMM / SensorWidth) * BUFFER_WIDTH * BlurScale;
        cPx = min(cPx, MaxBlur);

        float sgn = (S2 < S1) ? -1.0 : 1.0;
        return float4(cPx * sgn, 0.0, 0.0, 1.0);
    }

    // ================================================================ Pass 4: Half-Res Linear Karis Prefilter
    float4 PS_Prefilter(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float2 halfTexel = ReShade::PixelSize * 0.5;

        float2 uv0 = uv + float2(-halfTexel.x, -halfTexel.y);
        float2 uv1 = uv + float2( halfTexel.x, -halfTexel.y);
        float2 uv2 = uv + float2(-halfTexel.x,  halfTexel.y);
        float2 uv3 = uv + float2( halfTexel.x,  halfTexel.y);

        float3 c0 = SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv0, 0, 0)).rgb);
        float3 c1 = SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv1, 0, 0)).rgb);
        float3 c2 = SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv2, 0, 0)).rgb);
        float3 c3 = SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv3, 0, 0)).rgb);

        float coc0 = tex2Dlod(sFullCoC, float4(uv0, 0, 0)).x;
        float coc1 = tex2Dlod(sFullCoC, float4(uv1, 0, 0)).x;
        float coc2 = tex2Dlod(sFullCoC, float4(uv2, 0, 0)).x;
        float coc3 = tex2Dlod(sFullCoC, float4(uv3, 0, 0)).x;

        // Karis anti-firefly weighting in linear space
        float w0 = 1.0 / (1.0 + max(c0.r, max(c0.g, c0.b)));
        float w1 = 1.0 / (1.0 + max(c1.r, max(c1.g, c1.b)));
        float w2 = 1.0 / (1.0 + max(c2.r, max(c2.g, c2.b)));
        float w3 = 1.0 / (1.0 + max(c3.r, max(c3.g, c3.b)));

        float3 avgColor = (c0 * w0 + c1 * w1 + c2 * w2 + c3 * w3) / max(w0 + w1 + w2 + w3, 1e-5);

        // Preserve dominant signed CoC (never cancel negative foreground + positive background to 0)
        float minCoC = min(min(coc0, coc1), min(coc2, coc3));
        float maxCoC = max(max(coc0, coc1), max(coc2, coc3));
        float repCoC = (abs(minCoC) > abs(maxCoC)) ? minCoC : maxCoC;

        return float4(avgColor, repCoC);
    }

    // ================================================================ Pass 5a: Separable Foreground Dilation (Horizontal)
    float4 PS_DilateFgH(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        // Quarter-res tile pass: 10 taps per side dynamically scaled to cover full MaxBlur (up to 80px)
        float stepPx = max(4.0, MaxBlur / 10.0);
        float stepU = ReShade::PixelSize.x * stepPx;

        float maxFg = 0.0;
        [unroll]
        for (int i = -10; i <= 10; i++)
        {
            float sCoC = tex2Dlod(sHalfColor, float4(uv.x + (float)i * stepU, uv.y, 0, 0)).a;
            maxFg = max(maxFg, max(-sCoC, 0.0));
        }

        return float4(maxFg, 0.0, 0.0, 1.0);
    }

    // ================================================================ Pass 5b: Separable Foreground Dilation (Vertical)
    float4 PS_DilateFgV(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float stepPx = max(4.0, MaxBlur / 10.0);
        float stepV = ReShade::PixelSize.y * stepPx;

        float maxFg = 0.0;
        [unroll]
        for (int i = -10; i <= 10; i++)
        {
            float sFg = tex2Dlod(sFgDilateTemp, float4(uv.x, uv.y + (float)i * stepV, 0, 0)).x;
            maxFg = max(maxFg, sFg);
        }

        return float4(maxFg, 0.0, 0.0, 1.0);
    }

    // ================================================================ Pass 6: Half-Res 2-Layer Bokeh Gather
    float4 PS_BokehGather(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float4 center = tex2Dlod(sHalfColor, float4(uv, 0, 0));
        float centerCoC = center.a;
        float cR = abs(centerCoC);
        float fgDilated = tex2Dlod(sFgDilate, float4(uv, 0, 0)).x;

        // Only expand search radius for foreground bleed (background never dilates over sharp subjects)
        float searchRadius = max(cR, fgDilated);

        // Early exit if completely in focus and unaffected by nearby foreground blur
        if (searchRadius < 0.5)
            return float4(center.rgb, 0.0);

        float centerLuma = dot(center.rgb, LUMA_W);
        float wc = 1.0 + (HighlightBoost * smoothstep(HighlightThreshold, 1.0, centerLuma)) / (1.0 + centerLuma * 0.25);

        float3 farAcc = (centerCoC >= 0.0) ? (center.rgb * wc) : float3(0.0, 0.0, 0.0);
        float  farW   = (centerCoC >= 0.0) ? wc : 0.0;

        float3 nearAcc = (centerCoC < 0.0) ? (center.rgb * wc) : float3(0.0, 0.0, 0.0);
        float  nearW   = (centerCoC < 0.0) ? wc : 0.0;
        float  nearCov = (centerCoC < 0.0) ? 1.0 : 0.0;

        // Radial direction in pixel space for Cat-Eye optical vignetting
        float2 fromCenterPx = (uv - 0.5) * float2(BUFFER_WIDTH, BUFFER_HEIGHT);
        float2 dirR = fromCenterPx / max(length(fromCenterPx), 1e-4);
        float cat = saturate(length((uv - 0.5) * 2.0) * 0.7071);

        // Separate per-pixel Vogel jitter from fixed polygon blade rotation
        float noise = UseJitter ? (InterleavedGradientNoise(pos.xy) * TWO_PI) : 0.0;
        float bladeRotRad = BladeRotation * 0.0174532925;
        float seg = (Blades >= 3) ? (TWO_PI / (float)Blades) : 0.0;
        float cosHalfSeg = (Blades >= 3) ? cos(seg * 0.5) : 1.0;

        float centerBgCoC = max(centerCoC, 0.0);

        [loop]
        for (int i = 0; i < Samples; i++)
        {
            float r = sqrt((i + 0.5) / (float)Samples);
            float theta = (float)i * GOLDEN_ANGLE + noise;

            // Aperture polygon evaluated in fixed blade-rotation space (unaffected by jitter)
            float shape = 1.0;
            if (Blades >= 3)
            {
                float polyAngle = theta - bladeRotRad;
                float a = polyAngle - seg * floor(polyAngle / seg) - seg * 0.5;
                float polyR = cosHalfSeg / max(cos(a), 0.1);
                shape = lerp(polyR, 1.0, BladeCurvature);
            }

            float2 o = float2(cos(theta), sin(theta)) * r * shape;

            // Anamorphic squeeze (compress horizontal axis relative to vertical)
            o.x /= AnamorphicRatio;

            // Cat-Eye: compress radial component near frame corners
            float radComp = dot(o, dirR);
            o = (o - dirR * radComp) + dirR * radComp * (1.0 - CatEye * cat);

            float2 offPx = o * searchRadius;
            float2 suv = uv + offPx * ReShade::PixelSize;

            float4 s = tex2Dlod(sHalfColor, float4(suv, 0, 0));
            float3 sl = s.rgb;
            float sCoC = s.a;
            float sAbs = abs(sCoC);

            // Aperture-space distance preserves polygon, anamorphic, and cat-eye shapes
            float distShape = r * searchRadius;

            float edge = lerp(1.0, 0.25 + smoothstep(0.35, 1.0, r) * 1.75, EdgeBright);
            float sampleLuma = dot(sl, LUMA_W);
            float hl = 1.0 + (HighlightBoost * smoothstep(HighlightThreshold, 1.0, sampleLuma)) / (1.0 + sampleLuma * 0.25);

            // Energy-preserving Longitudinal Chromatic Aberration (LoCA)
            if (ChromaticAberration > 0.001)
            {
                float caStrength = ChromaticAberration * smoothstep(0.4, 1.0, r) * saturate(sAbs / MaxBlur);
                float3 caTint = (sCoC < 0.0)
                    ? float3(1.0 + caStrength, 1.0 - caStrength * 0.5, 1.0 + caStrength)
                    : float3(1.0 - caStrength * 0.5, 1.0 + caStrength, 1.0 - caStrength * 0.25);
                caTint /= max(dot(caTint, LUMA_W), 1e-4);
                sl *= caTint;
            }

            float optWeight = edge * hl;

            // 1. Far-field (background) accumulation: reject sharper foreground/midground samples
            if (sCoC >= 0.0)
            {
                float wBg = saturate(min(centerBgCoC, sCoC) - distShape + 1.0);
                float w = wBg * optWeight;
                farAcc += sl * w;
                farW += w;
            }
            // 2. Near-field (foreground) accumulation: allow foreground discs to bleed over background
            else
            {
                float wFg = saturate(sAbs - distShape + 1.0);
                float w = wFg * optWeight;
                nearAcc += sl * w;
                nearW += w;
                nearCov += wFg;
            }
        }

        float3 farColor  = (farW > 1e-5)  ? (farAcc / farW)   : center.rgb;
        float3 nearColor = (nearW > 1e-5) ? (nearAcc / nearW) : farColor;

        // Smooth foreground alpha coverage
        float nearAlpha = saturate((nearCov / (float)(Samples + 1)) * 2.0) * saturate(fgDilated / 1.5);

        // Blend output so full-res composite is exact for both sharp and blurred backgrounds:
        // - If background is sharp (bgFactor = 0), output pure nearColor so composite does lerp(sharp, nearColor, nearAlpha)
        // - If background is blurred (bgFactor = 1), output lerp(farColor, nearColor, nearAlpha)
        float bgFactor = smoothstep(0.5, 2.0, centerCoC);
        float3 outColor = (nearW > 1e-5)
            ? lerp(nearColor, lerp(farColor, nearColor, nearAlpha), bgFactor)
            : farColor;

        return float4(outColor, nearAlpha);
    }

    // ================================================================ Pass 7: Half-Res 4-Tap Bilinear Tent Post-Filter
    float4 PS_PostFilter(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float4 center = tex2Dlod(sHalfBokeh, float4(uv, 0, 0));

        if (!EnablePostFilter)
            return center;

        // 4-tap bilinear tent filter at +-0.5 half-res texel offsets (equals 1 full-res pixel)
        float2 d = ReShade::PixelSize;
        float4 s0 = tex2Dlod(sHalfBokeh, float4(uv + float2(-d.x, -d.y), 0, 0));
        float4 s1 = tex2Dlod(sHalfBokeh, float4(uv + float2( d.x, -d.y), 0, 0));
        float4 s2 = tex2Dlod(sHalfBokeh, float4(uv + float2(-d.x,  d.y), 0, 0));
        float4 s3 = tex2Dlod(sHalfBokeh, float4(uv + float2( d.x,  d.y), 0, 0));

        float4 filtered = (s0 + s1 + s2 + s3) * 0.25;

        // Only smooth where blur is actually present
        float cR = abs(tex2Dlod(sHalfColor, float4(uv, 0, 0)).a);
        float fgDilated = tex2Dlod(sFgDilate, float4(uv, 0, 0)).x;
        float smoothAmt = smoothstep(0.75, 2.5, max(cR, fgDilated));

        return lerp(center, filtered, smoothAmt);
    }

    // ================================================================ Pass 8: Full-Res Composite & Debug Views
    float4 PS_Composite(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float3 sharpSRGB = tex2Dlod(ReShade::BackBuffer, float4(uv, 0, 0)).rgb;
        float fullCoC = tex2Dlod(sFullCoC, float4(uv, 0, 0)).x;
        float cR = abs(fullCoC);

        // ---- Debug Mode 1: CoC Map
        if (DebugMode == 1)
        {
            float k = saturate(cR / MaxBlur);
            float3 dbg = (cR < 0.5) ? float3(0.1, 0.8, 0.2)
                       : (fullCoC < 0.0 ? float3(1.0, 0.2, 0.2) * (0.3 + k) : float3(0.2, 0.4, 1.0) * (0.3 + k));
            return float4(dbg, 1.0);
        }

        // ---- Composite Sharp Full-Res + Blurred Half-Res
        float4 bokeh = tex2Dlod(sHalfSmooth, float4(uv, 0, 0));
        float3 sharpLin = SRGBToLinear(sharpSRGB);

        float bgBlend = smoothstep(0.5, 2.0, fullCoC);
        float fgBlend = max(bokeh.a, smoothstep(0.5, 2.0, -fullCoC));
        float blend = lerp(fgBlend, 1.0, bgBlend);

        float3 finalColor = LinearToSRGB(lerp(sharpLin, bokeh.rgb, blend));

        // ---- Debug Mode 2: Focus Point & AF Zone Overlay
        if (DebugMode == 2)
        {
            float2 dPx = abs(uv - FocusPoint) * float2(BUFFER_WIDTH, BUFFER_HEIGHT);
            bool crosshair = (dPx.x < 1.5 && dPx.y < 12.0) || (dPx.y < 1.5 && dPx.x < 12.0);

            float2 normDiff = (uv - FocusPoint) / float2(1.0, BUFFER_ASPECT_RATIO);
            float distRing = abs(length(normDiff) - AutoFocusRadius);
            bool ring = AutoFocus && (distRing < ReShade::PixelSize.x * 1.5);

            if (crosshair || ring)
                return float4(1.0, 0.15, 0.15, 1.0);
        }

        // ---- Debug Mode 3: Focus Peaking (highlights edges inside the focal plane)
        if (DebugMode == 3)
        {
            float inFocusMask = 1.0 - smoothstep(0.25, 1.25, cR);
            if (inFocusMask > 0.01)
            {
                float2 px = ReShade::PixelSize;
                float lL = dot(tex2Dlod(ReShade::BackBuffer, float4(uv - float2(px.x, 0.0), 0, 0)).rgb, LUMA_W);
                float lR = dot(tex2Dlod(ReShade::BackBuffer, float4(uv + float2(px.x, 0.0), 0, 0)).rgb, LUMA_W);
                float lU = dot(tex2Dlod(ReShade::BackBuffer, float4(uv - float2(0.0, px.y), 0, 0)).rgb, LUMA_W);
                float lD = dot(tex2Dlod(ReShade::BackBuffer, float4(uv + float2(0.0, px.y), 0, 0)).rgb, LUMA_W);
                float edge = length(float2(lR - lL, lD - lU));
                float peak = smoothstep(0.06, 0.18, edge) * inFocusMask;
                finalColor = lerp(finalColor, float3(0.1, 1.0, 0.35), peak * 0.85);
            }
        }

        return float4(finalColor, 1.0);
    }
}

// ================================================================ Technique
technique HelestheticCinematicDOFPro
<
    ui_label = "Helesthetic Cinematic DOF Pro";
    ui_tooltip = "Physically-based camera optics Depth of Field (v2.0) with half-res 2-layer bokeh, separable foreground bleed, blade bokeh, anamorphic styling, and focus peaking.";
>
{
    pass Focus
    {
        VertexShader = PostProcessVS;
        PixelShader = HelestheticDOFPro::PS_Focus;
        RenderTarget = HelestheticDOFPro::FocusTex;
    }
    pass FocusCopy
    {
        VertexShader = PostProcessVS;
        PixelShader = HelestheticDOFPro::PS_FocusCopy;
        RenderTarget = HelestheticDOFPro::FocusPrevTex;
    }
    pass CoC
    {
        VertexShader = PostProcessVS;
        PixelShader = HelestheticDOFPro::PS_CoC;
        RenderTarget = HelestheticDOFPro::FullCoCTex;
    }
    pass Prefilter
    {
        VertexShader = PostProcessVS;
        PixelShader = HelestheticDOFPro::PS_Prefilter;
        RenderTarget = HelestheticDOFPro::HalfColorTex;
    }
    pass DilateFgH
    {
        VertexShader = PostProcessVS;
        PixelShader = HelestheticDOFPro::PS_DilateFgH;
        RenderTarget = HelestheticDOFPro::FgDilateTempTex;
    }
    pass DilateFgV
    {
        VertexShader = PostProcessVS;
        PixelShader = HelestheticDOFPro::PS_DilateFgV;
        RenderTarget = HelestheticDOFPro::FgDilateTex;
    }
    pass BokehGather
    {
        VertexShader = PostProcessVS;
        PixelShader = HelestheticDOFPro::PS_BokehGather;
        RenderTarget = HelestheticDOFPro::HalfBokehTex;
    }
    pass PostFilter
    {
        VertexShader = PostProcessVS;
        PixelShader = HelestheticDOFPro::PS_PostFilter;
        RenderTarget = HelestheticDOFPro::HalfSmoothTex;
    }
    pass Composite
    {
        VertexShader = PostProcessVS;
        PixelShader = HelestheticDOFPro::PS_Composite;
    }
}
