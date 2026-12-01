// ============================================================================
//  Helesthetic_AA.fx
//  All-in-One Native Anti-Aliasing Suite for GShade / ReShade (FFXIV Optimized)
//
//  100% Original Open Graphics Pipeline (Zero External Textures):
//    - Mode 0: Hybrid Morphological + Selective Subpixel AA (All-Rounder FFXIV)
//              Combines procedural SMAA-class edge reconstruction with
//              texture-protected directional subpixel filtering for hair & foliage.
//    - Mode 1: Precision Procedural Morphological AA (Max Sharpness / GPose)
//              Zero subpixel softening — preserves 100% of skin, eye, and cloth
//              micro-detail while smoothing long diagonals & depth silhouettes.
//    - Mode 2: Ultra-Fast Depth-Aware FXAA 3.11+ (Gameplay / Max FPS)
//              Single-pass adaptive edge solver with micro-texture protection
//              (early-outs morphological passes for minimal GPU cost).
//    - Depth + Color + Luma Edge Detection with SMAA Local Contrast Adaptation
//      and True 90-Degree Corner Preservation (no AreaTex/SearchTex needed)
//    - Optional Depth-Guided Temporal Anti-Shimmer (YCoCg Variance Clipping +
//      Depth & Luma Motion Rejection) for rock-solid GPose & slow pans
//
//  Recommended Pipeline Placement (Helesthetic Native Edition):
//    FFKeepUI -> SSGI/GTAO -> StudioLight -> Fog/GodRays -> CinematicDOF_Pro
//    -> HDRBloom -> Camera Profile -> ColorGrade -> Curves -> [Helesthetic_AA]
//    -> Helesthetic_FinishingSuite (CAS Sharpen / CA / Grain) -> FFRestoreUI
// ============================================================================

#include "ReShade.fxh"

namespace HelestheticAA
{
    // ========================================================================
    //  UI — 1. Anti-Aliasing Mode & Presets
    // ========================================================================
    uniform int AAMode <
        ui_category = "1. Mode & Strength";
        ui_type = "combo";
        ui_items = "Hybrid Morphological + Subpixel (Recommended)\0Precision Morphological (Max Sharpness / GPose)\0Ultra-Fast Depth-Aware FXAA (Gameplay / Max FPS)\0";
        ui_label = "AA Method";
        ui_tooltip = "Hybrid: Best balance for FFXIV (crisp silhouettes + smooth hair/foliage).\nPrecision Morphological: Zero subpixel blur, maximum skin/eye detail for GPose.\nUltra-Fast FXAA: Single-pass high-FPS mode for heavy gameplay.";
    > = 0;

    uniform float AAStrength <
        ui_category = "1. Mode & Strength";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Overall AA Strength";
        ui_tooltip = "Master blend strength of the anti-aliasing pass (1.0 = full AA, 0.0 = bypass).";
    > = 1.0;

    uniform float TextureProtection <
        ui_category = "1. Mode & Strength";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Micro-Texture & Skin Protection";
        ui_tooltip = "Protects fine skin pores, eye catchlights, makeup, and fabric weave from subpixel softening (ideal before FinishingSuite CAS).";
    > = 0.55;

    // ========================================================================
    //  UI — 2. Edge & Depth Detection (Morphological / Hybrid)
    // ========================================================================
    uniform float EdgeThreshold <
        ui_category = "2. Edge & Depth Detection";
        ui_type = "slider"; ui_min = 0.02; ui_max = 0.25; ui_step = 0.005;
        ui_label = "Color / Luma Edge Threshold";
        ui_tooltip = "Sensitivity for detecting jagged edges. Lower = catches fainter edges; higher = stricter, sharper textures (0.06 - 0.10 recommended).";
    > = 0.075;

    uniform float LocalContrastAdapt <
        ui_category = "2. Edge & Depth Detection";
        ui_type = "slider"; ui_min = 1.0; ui_max = 4.0; ui_step = 0.05;
        ui_label = "Local Contrast Adaptation";
        ui_tooltip = "Suppresses weak false edges near strong high-contrast silhouettes (SMAA technique). Higher = preserves more fine texture.";
    > = 2.0;

    uniform bool UseDepthEdges <
        ui_category = "2. Edge & Depth Detection";
        ui_label = "Depth-Guided Silhouette Detection";
        ui_tooltip = "Uses the linearized Depth Buffer to catch clean character, hair, and geometry silhouettes even when foreground and background colors are similar.";
    > = true;

    uniform float DepthThreshold <
        ui_category = "2. Edge & Depth Detection";
        ui_type = "slider"; ui_min = 0.005; ui_max = 0.15; ui_step = 0.002;
        ui_label = "Depth Jump Threshold";
        ui_tooltip = "Relative depth discontinuity required to flag a geometric silhouette edge (scale-invariant from close-up GPose to distant landscapes).";
    > = 0.025;

    // ========================================================================
    //  UI — 3. Morphological Precision & Subpixel Tuning
    // ========================================================================
    uniform int MaxSearchSteps <
        ui_category = "3. Morphological & Subpixel Tuning";
        ui_type = "slider"; ui_min = 4; ui_max = 24; ui_step = 1;
        ui_label = "Max Edge Search Length (px)";
        ui_tooltip = "Maximum length of shallow diagonal staircases to reconstruct. 12-16 is ideal; higher values smooth very shallow architectural lines.";
    > = 14;

    uniform float CornerRounding <
        ui_category = "3. Morphological & Subpixel Tuning";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.05;
        ui_label = "Corner Preservation <-> Rounding";
        ui_tooltip = "Controls smoothing on sharp 90-degree corners and 1px tips. Lower (0.15-0.30) keeps armor corners and architecture crisp.";
    > = 0.25;

    uniform float SubpixelStrength <
        ui_category = "3. Morphological & Subpixel Tuning";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
        ui_label = "Subpixel Hair & Foliage Smoothing";
        ui_tooltip = "Active in Hybrid and FXAA modes. Smooths 1-pixel alpha-cutout aliasing on hair strands, eyelashes, and foliage without affecting long morphological edges.";
    > = 0.60;

    // ========================================================================
    //  UI — 4. Temporal Anti-Shimmer (Optional — Best for GPose / Slow Pan)
    // ========================================================================
    uniform float TemporalStrength <
        ui_category = "4. Temporal Anti-Shimmer (Optional)";
        ui_type = "slider"; ui_min = 0.0; ui_max = 0.85; ui_step = 0.01;
        ui_label = "Temporal Stability";
        ui_tooltip = "0.0 = Off (100% ghost-free spatial AA). Raise (0.35-0.65) to eliminate hair/foliage shimmering and smooth residual SSGI/GTAO noise in GPose or slow camera pans.";
    > = 0.0;

    uniform float TemporalClamp <
        ui_category = "4. Temporal Anti-Shimmer (Optional)";
        ui_type = "slider"; ui_min = 0.5; ui_max = 2.0; ui_step = 0.05;
        ui_label = "Anti-Ghosting Clamp (YCoCg)";
        ui_tooltip = "Tightness of neighborhood variance clipping. Lower = stricter anti-ghosting during movement; higher = smoother static frames.";
    > = 1.05;

    uniform float TemporalDepthReject <
        ui_category = "4. Temporal Anti-Shimmer (Optional)";
        ui_type = "slider"; ui_min = 0.002; ui_max = 0.05; ui_step = 0.002;
        ui_label = "Depth Motion Rejection";
        ui_tooltip = "Relative depth change between frames that immediately rejects stale history to prevent silhouette ghosting.";
    > = 0.012;

    // ========================================================================
    //  UI — 5. Diagnostics & Split-Screen
    // ========================================================================
    uniform int DebugView <
        ui_category = "5. Diagnostics & Split-Screen";
        ui_type = "combo";
        ui_items = "Final AA Output\0Detected Edges (R=Horiz, G=Vert, B=Depth)\0Morphological Blend Weights\0Subpixel & Motion Mask\0Original Unprocessed Input\0";
        ui_label = "Debug View";
    > = 0;

    uniform bool EnableSplitScreen <
        ui_category = "5. Diagnostics & Split-Screen";
        ui_label = "Split-Screen Before / After";
        ui_tooltip = "Left side = Original (No AA), Right side = Helesthetic AA.";
    > = false;

    uniform float SplitPosition <
        ui_category = "5. Diagnostics & Split-Screen";
        ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_step = 0.005;
        ui_label = "Split Divider Position";
    > = 0.5;

    // ========================================================================
    //  TEXTURES & SAMPLERS (100% Procedural — Zero External Files)
    // ========================================================================
    texture TexEdges
    {
        Width  = BUFFER_WIDTH;
        Height = BUFFER_HEIGHT;
        Format = RG8;
    };
    sampler sEdges
    {
        Texture   = TexEdges;
        MagFilter = POINT;
        MinFilter = POINT;
        MipFilter = POINT;
        AddressU  = CLAMP;
        AddressV  = CLAMP;
    };

    texture TexWeights
    {
        Width  = BUFFER_WIDTH;
        Height = BUFFER_HEIGHT;
        Format = RGBA8;
    };
    sampler sWeights
    {
        Texture   = TexWeights;
        MagFilter = POINT;
        MinFilter = POINT;
        MipFilter = POINT;
        AddressU  = CLAMP;
        AddressV  = CLAMP;
    };

    // Stores previous frame final RGB (.rgb) + linearized depth (.a)
    texture TexHistory
    {
        Width  = BUFFER_WIDTH;
        Height = BUFFER_HEIGHT;
        Format = RGBA16F;
    };
    sampler sHistory
    {
        Texture   = TexHistory;
        MagFilter = LINEAR;
        MinFilter = LINEAR;
        AddressU  = CLAMP;
        AddressV  = CLAMP;
    };

    // ========================================================================
    //  HELPER FUNCTIONS
    // ========================================================================
    float Luma(float3 c)
    {
        return dot(c, float3(0.2126, 0.7152, 0.0722));
    }

    // Perceptual FXAA luma (emphasizes green channel where human eyes detect aliasing most)
    float FxaaLuma(float3 c)
    {
        return dot(c, float3(0.299, 0.587, 0.114));
    }

    // Combined perceptual luma + max-channel chromatic delta (catches isoluminant color edges)
    float EdgeDelta(float3 a, float3 b)
    {
        float3 d = abs(a - b);
        float maxCh = max(d.r, max(d.g, d.b));
        float lumD  = abs(Luma(a) - Luma(b));
        return max(lumD, maxCh * 0.85);
    }

    // Relative depth discontinuity (scale-invariant across near GPose & far landscapes)
    float DepthJump(float zA, float zB)
    {
        // Ignore pure skybox pairs
        if (zA >= 0.998 && zB >= 0.998)
            return 0.0;
        return abs(zA - zB) / max(min(zA, zB), 1e-4);
    }

    // RGB <-> YCoCg for tight variance clipping in optional Temporal Anti-Shimmer
    float3 RGBToYCoCg(float3 rgb)
    {
        float y  =  0.25 * rgb.r + 0.50 * rgb.g + 0.25 * rgb.b;
        float co =  0.50 * rgb.r                - 0.50 * rgb.b;
        float cg = -0.25 * rgb.r + 0.50 * rgb.g - 0.25 * rgb.b;
        return float3(y, co, cg);
    }

    float3 YCoCgToRGB(float3 ycocg)
    {
        float tmp = ycocg.x - ycocg.z;
        float r = tmp + ycocg.y;
        float g = ycocg.x + ycocg.z;
        float b = tmp - ycocg.y;
        return saturate(float3(r, g, b));
    }

    // Exact analytical trapezoid area integration of linear edge y(u) from ya to yb on [0, 1]
    // Returns float2(areaPositive, areaNegative)
    float2 IntegrateSegmentArea(float ya, float yb)
    {
        if (ya >= 0.0 && yb >= 0.0)
            return float2(0.5 * (ya + yb), 0.0);

        if (ya <= 0.0 && yb <= 0.0)
            return float2(0.0, 0.5 * (-ya - yb));

        // Crossing zero inside this pixel: exact positive & negative triangle areas
        float posH = max(ya, yb);
        float negH = max(-ya, -yb);
        float invSpan = rcp(posH + negH + 1e-6);
        return float2(0.5 * posH * posH * invSpan, 0.5 * negH * negH * invSpan);
    }

    // Analytical MLAA/SMAA Area Evaluator (Replaces AreaTex.png with exact math)
    // p  : index of current pixel along edge segment [0 .. L-1]
    // L  : total segment length (dStart + dEnd + 1)
    // sA : crossing sign at start endpoint (-1, 0, +1), optionally attenuated for 90-deg corners
    // sB : crossing sign at end   endpoint (-1, 0, +1), optionally attenuated for 90-deg corners
    // Returns float2(areaPosSide, areaNegSide) in [0, 0.5]
    float2 ComputeMorphArea(float p, float L, float sA, float sB)
    {
        if (abs(sA) < 1e-3 && abs(sB) < 1e-3)
            return float2(0.0, 0.0);

        float invL = rcp(max(L, 1.0));
        float t0 = p * invL;
        float t1 = (p + 1.0) * invL;

        // Case 1: U-Shape (both ends turn the same direction — bump / curved tip)
        if (sA * sB > 0.0)
        {
            // V-shaped curve dipping to 0 at segment midpoint prevents blurring flat rectangular bars
            float signU = (sA > 0.0) ? 1.0 : -1.0;
            float mag   = 0.5 * max(abs(sA), abs(sB));
            // Taper long U-bars so straight architectural beams stay razor-sharp
            float barGuard = saturate(3.5 * invL);
            float uScale = mag * lerp(0.25, 1.0, CornerRounding) * lerp(barGuard, 1.0, CornerRounding * 0.5);

            // Evaluate V-curve |2t - 1| over [t0, t1]
            float ya, yb;
            if (t1 <= 0.5)
            {
                ya = signU * uScale * (1.0 - 2.0 * t0);
                yb = signU * uScale * (1.0 - 2.0 * t1);
                return IntegrateSegmentArea(ya, yb);
            }
            else if (t0 >= 0.5)
            {
                ya = signU * uScale * (2.0 * t0 - 1.0);
                yb = signU * uScale * (2.0 * t1 - 1.0);
                return IntegrateSegmentArea(ya, yb);
            }
            else
            {
                // Midpoint 0.5 falls inside this pixel (e.g., odd-length 1px/3px tip)
                float leftFrac  = (0.5 - t0) * L;
                float rightFrac = (t1 - 0.5) * L;
                float avgLeft   = 0.5 * uScale * (1.0 - 2.0 * t0);
                float avgRight  = 0.5 * uScale * (2.0 * t1 - 1.0);
                float totalArea = avgLeft * leftFrac + avgRight * rightFrac;
                return (signU > 0.0) ? float2(totalArea, 0.0) : float2(0.0, totalArea);
            }
        }

        // Case 2: Z-Shape (true diagonal staircase) or L-Shape (single corner / shallow slope)
        float y0 = 0.5 * sA;
        float y1 = 0.5 * sB;

        // For pure L-shapes (one endpoint is flat 0), confine ramp closer to the turning end
        // so long straight edges ending at a corner don't soften unnecessarily far from the corner
        if (abs(sA) < 1e-3 && L > 2.0)
        {
            float ya = y1 * saturate((t0 - 0.25) / 0.75);
            float yb = y1 * saturate((t1 - 0.25) / 0.75);
            return IntegrateSegmentArea(ya, yb);
        }
        if (abs(sB) < 1e-3 && L > 2.0)
        {
            float ya = y0 * saturate((0.75 - t0) / 0.75);
            float yb = y0 * saturate((0.75 - t1) / 0.75);
            return IntegrateSegmentArea(ya, yb);
        }

        // Full Z-shape or short L-shape linear ramp
        float ya = lerp(y0, y1, t0);
        float yb = lerp(y0, y1, t1);
        return IntegrateSegmentArea(ya, yb);
    }

    // ========================================================================
    //  PASS 1 — DEPTH + COLOR + LUMA EDGE DETECTION (With Local Contrast Adapt)
    //  TexEdges.r = Horizontal Edge (between C and Top neighbor)
    //  TexEdges.g = Vertical   Edge (between C and Left neighbor)
    // ========================================================================
    float4 PS_EdgeDetect(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        // Early-out when using single-pass Ultra-Fast FXAA mode (unless inspecting edges)
        if (AAMode == 2 && DebugView != 1)
            return float4(0.0, 0.0, 0.0, 0.0);

        float2 px = ReShade::PixelSize;

        float3 cC  = tex2Dlod(ReShade::BackBuffer, float4(uv, 0.0, 0.0)).rgb;
        float3 cT  = tex2Dlod(ReShade::BackBuffer, float4(uv + float2( 0.0, -px.y), 0.0, 0.0)).rgb;
        float3 cL  = tex2Dlod(ReShade::BackBuffer, float4(uv + float2(-px.x,  0.0), 0.0, 0.0)).rgb;

        float dT = EdgeDelta(cC, cT);
        float dL = EdgeDelta(cC, cL);

        // Quick depth silhouette test
        bool depthEdgeT = false;
        bool depthEdgeL = false;

        if (UseDepthEdges)
        {
            float zC = ReShade::GetLinearizedDepth(uv);
            float zT = ReShade::GetLinearizedDepth(uv + float2( 0.0, -px.y));
            float zL = ReShade::GetLinearizedDepth(uv + float2(-px.x,  0.0));

            // Require a tiny visible color difference so flat-colored sky/fog depth seams stay clean
            depthEdgeT = (DepthJump(zC, zT) >= DepthThreshold) && (dT > 0.008);
            depthEdgeL = (DepthJump(zC, zL) >= DepthThreshold) && (dL > 0.008);
        }

        float thresh = EdgeThreshold;
        bool hasT = (dT >= thresh) || depthEdgeT;
        bool hasL = (dL >= thresh) || depthEdgeL;

        if (!hasT && !hasL)
            return float4(0.0, 0.0, 0.0, 0.0);

        // SMAA Local Contrast Adaptation: suppress faint texture edges adjacent to much stronger edges
        float3 cR  = tex2Dlod(ReShade::BackBuffer, float4(uv + float2( px.x,  0.0), 0.0, 0.0)).rgb;
        float3 cB  = tex2Dlod(ReShade::BackBuffer, float4(uv + float2( 0.0,  px.y), 0.0, 0.0)).rgb;
        float3 cTT = tex2Dlod(ReShade::BackBuffer, float4(uv + float2( 0.0, -2.0 * px.y), 0.0, 0.0)).rgb;
        float3 cLL = tex2Dlod(ReShade::BackBuffer, float4(uv + float2(-2.0 * px.x,  0.0), 0.0, 0.0)).rgb;

        float dR  = EdgeDelta(cC, cR);
        float dB  = EdgeDelta(cC, cB);
        float dTT = EdgeDelta(cT, cTT);
        float dLL = EdgeDelta(cL, cLL);

        float maxDelta = max(max(dT, dL), max(dR, dB));
        float maxLocal = max(maxDelta, max(dTT, dLL));
        float adaptThresh = max(thresh, maxLocal / max(LocalContrastAdapt, 1.0));

        // Depth silhouettes always pass adaptation so character/hair outlines stay unbroken
        float edgeH = ((dT >= adaptThresh) || depthEdgeT) ? 1.0 : 0.0;
        float edgeV = ((dL >= adaptThresh) || depthEdgeL) ? 1.0 : 0.0;

        return float4(edgeH, edgeV, 0.0, 0.0);
    }

    // ========================================================================
    //  PASS 2 — PROCEDURAL MORPHOLOGICAL BLEND WEIGHTS (Zero Lookup Textures)
    //  TexWeights.r = areaDown  (pixel C blends UP    toward C - y)
    //  TexWeights.g = areaUp    (pixel T blends DOWN  toward C)
    //  TexWeights.b = areaRight (pixel C blends LEFT  toward C - x)
    //  TexWeights.a = areaLeft  (pixel L blends RIGHT toward C)
    // ========================================================================
    float4 PS_BlendWeight(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if (AAMode == 2)
            return float4(0.0, 0.0, 0.0, 0.0);

        float2 e = tex2Dlod(sEdges, float4(uv, 0.0, 0.0)).rg;

        // 85-95% of pixels have no edge -> instant early-out
        if (e.r < 0.5 && e.g < 0.5)
            return float4(0.0, 0.0, 0.0, 0.0);

        float2 px = ReShade::PixelSize;
        int maxSteps = clamp(MaxSearchSteps, 4, 24);
        float cornerAtten = lerp(0.15, 1.0, CornerRounding);

        float4 weights = float4(0.0, 0.0, 0.0, 0.0);

        // --------------------------------------------------------------------
        //  A. Horizontal Edge (edges.r) -> Search Left (-x) and Right (+x)
        // --------------------------------------------------------------------
        if (e.r >= 0.5)
        {
            int dLeft  = 0;
            int dRight = 0;

            [loop]
            for (int i = 1; i <= maxSteps; i++)
            {
                float eStep = tex2Dlod(sEdges, float4(uv + float2(-float(i) * px.x, 0.0), 0.0, 0.0)).r;
                if (eStep < 0.5) break;
                dLeft = i;
            }

            [loop]
            for (int j = 1; j <= maxSteps; j++)
            {
                float eStep = tex2Dlod(sEdges, float4(uv + float2(float(j) * px.x, 0.0), 0.0, 0.0)).r;
                if (eStep < 0.5) break;
                dRight = j;
            }

            // Crossing vertical edges (edges.g) at left and right endpoints
            float2 uvLeft  = uv + float2(-float(dLeft) * px.x, 0.0);
            float2 uvRight = uv + float2( float(dRight + 1) * px.x, 0.0);

            float leftUp    = tex2Dlod(sEdges, float4(uvLeft  + float2(0.0, -px.y), 0.0, 0.0)).g;
            float leftDown  = tex2Dlod(sEdges, float4(uvLeft,                       0.0, 0.0)).g;
            float rightUp   = tex2Dlod(sEdges, float4(uvRight + float2(0.0, -px.y), 0.0, 0.0)).g;
            float rightDown = tex2Dlod(sEdges, float4(uvRight,                      0.0, 0.0)).g;

            float sL = step(0.5, leftDown)  - step(0.5, leftUp);
            float sR = step(0.5, rightDown) - step(0.5, rightUp);

            // True 90-degree corner preservation (SMAA corner check):
            // If crossing vertical edge continues >1px straight, attenuate corner rounding
            if (sL > 0.5)
            {
                float cont = tex2Dlod(sEdges, float4(uvLeft + float2(0.0, px.y), 0.0, 0.0)).g;
                if (cont >= 0.5) sL *= cornerAtten;
            }
            else if (sL < -0.5)
            {
                float cont = tex2Dlod(sEdges, float4(uvLeft + float2(0.0, -2.0 * px.y), 0.0, 0.0)).g;
                if (cont >= 0.5) sL *= cornerAtten;
            }

            if (sR > 0.5)
            {
                float cont = tex2Dlod(sEdges, float4(uvRight + float2(0.0, px.y), 0.0, 0.0)).g;
                if (cont >= 0.5) sR *= cornerAtten;
            }
            else if (sR < -0.5)
            {
                float cont = tex2Dlod(sEdges, float4(uvRight + float2(0.0, -2.0 * px.y), 0.0, 0.0)).g;
                if (cont >= 0.5) sR *= cornerAtten;
            }

            float segLen = float(dLeft + dRight + 1);
            weights.rg = ComputeMorphArea(float(dLeft), segLen, sL, sR);
        }

        // --------------------------------------------------------------------
        //  B. Vertical Edge (edges.g) -> Search Up (-y) and Down (+y)
        // --------------------------------------------------------------------
        if (e.g >= 0.5)
        {
            int dUp   = 0;
            int dDown = 0;

            [loop]
            for (int i = 1; i <= maxSteps; i++)
            {
                float eStep = tex2Dlod(sEdges, float4(uv + float2(0.0, -float(i) * px.y), 0.0, 0.0)).g;
                if (eStep < 0.5) break;
                dUp = i;
            }

            [loop]
            for (int j = 1; j <= maxSteps; j++)
            {
                float eStep = tex2Dlod(sEdges, float4(uv + float2(0.0, float(j) * px.y), 0.0, 0.0)).g;
                if (eStep < 0.5) break;
                dDown = j;
            }

            // Crossing horizontal edges (edges.r) at top and bottom endpoints
            float2 uvTop = uv + float2(0.0, -float(dUp) * px.y);
            float2 uvBot = uv + float2(0.0,  float(dDown + 1) * px.y);

            float topLeft  = tex2Dlod(sEdges, float4(uvTop + float2(-px.x, 0.0), 0.0, 0.0)).r;
            float topRight = tex2Dlod(sEdges, float4(uvTop,                      0.0, 0.0)).r;
            float botLeft  = tex2Dlod(sEdges, float4(uvBot + float2(-px.x, 0.0), 0.0, 0.0)).r;
            float botRight = tex2Dlod(sEdges, float4(uvBot,                      0.0, 0.0)).r;

            float sT = step(0.5, topRight) - step(0.5, topLeft);
            float sB = step(0.5, botRight) - step(0.5, botLeft);

            // True 90-degree corner preservation
            if (sT > 0.5)
            {
                float cont = tex2Dlod(sEdges, float4(uvTop + float2(px.x, 0.0), 0.0, 0.0)).r;
                if (cont >= 0.5) sT *= cornerAtten;
            }
            else if (sT < -0.5)
            {
                float cont = tex2Dlod(sEdges, float4(uvTop + float2(-2.0 * px.x, 0.0), 0.0, 0.0)).r;
                if (cont >= 0.5) sT *= cornerAtten;
            }

            if (sB > 0.5)
            {
                float cont = tex2Dlod(sEdges, float4(uvBot + float2(px.x, 0.0), 0.0, 0.0)).r;
                if (cont >= 0.5) sB *= cornerAtten;
            }
            else if (sB < -0.5)
            {
                float cont = tex2Dlod(sEdges, float4(uvBot + float2(-2.0 * px.x, 0.0), 0.0, 0.0)).r;
                if (cont >= 0.5) sB *= cornerAtten;
            }

            float segLen = float(dUp + dDown + 1);
            weights.ba = ComputeMorphArea(float(dUp), segLen, sT, sB);
        }

        return saturate(weights);
    }

    // ========================================================================
    //  SOLVER A — MORPHOLOGICAL NEIGHBORHOOD BLENDING (Mode 0 & Mode 1)
    // ========================================================================
    float3 ApplyMorphologicalBlend(float2 uv, float3 centerCol, out float totalWeight)
    {
        float2 px = ReShade::PixelSize;

        float4 wSelf  = tex2Dlod(sWeights, float4(uv, 0.0, 0.0));
        float  wDown  = tex2Dlod(sWeights, float4(uv + float2(0.0,  px.y), 0.0, 0.0)).g;
        float  wRight = tex2Dlod(sWeights, float4(uv + float2(px.x,  0.0), 0.0, 0.0)).a;

        float wUp   = wSelf.r;
        float wLeft = wSelf.b;

        float horizSum = wLeft + wRight;
        float vertSum  = wUp + wDown;
        totalWeight    = max(horizSum, vertSum);

        if (horizSum + vertSum < 1e-4)
            return centerCol;

        bool hasH = (horizSum > 1e-4);
        bool hasV = (vertSum  > 1e-4);
        bool singleH = (wLeft > 1e-4) != (wRight > 1e-4);
        bool singleV = (wUp   > 1e-4) != (wDown  > 1e-4);

        // Single-sided 2D bilinear fetch naturally boosts 45-degree diagonals cleanly in 1 tap
        if (hasH && hasV && singleH && singleV)
        {
            float2 off = float2((wRight - wLeft) * px.x, (wDown - wUp) * px.y);
            return tex2Dlod(ReShade::BackBuffer, float4(uv + off, 0.0, 0.0)).rgb;
        }

        float3 colH = centerCol;
        if (hasH)
        {
            if (singleH)
            {
                colH = tex2Dlod(ReShade::BackBuffer, float4(uv + float2((wRight - wLeft) * px.x, 0.0), 0.0, 0.0)).rgb;
            }
            else
            {
                float3 cL = tex2Dlod(ReShade::BackBuffer, float4(uv + float2(-wLeft  * px.x, 0.0), 0.0, 0.0)).rgb;
                float3 cR = tex2Dlod(ReShade::BackBuffer, float4(uv + float2( wRight * px.x, 0.0), 0.0, 0.0)).rgb;
                colH = (cL * wLeft + cR * wRight) / horizSum;
            }
        }

        float3 colV = centerCol;
        if (hasV)
        {
            if (singleV)
            {
                colV = tex2Dlod(ReShade::BackBuffer, float4(uv + float2(0.0, (wDown - wUp) * px.y), 0.0, 0.0)).rgb;
            }
            else
            {
                float3 cU = tex2Dlod(ReShade::BackBuffer, float4(uv + float2(0.0, -wUp   * px.y), 0.0, 0.0)).rgb;
                float3 cD = tex2Dlod(ReShade::BackBuffer, float4(uv + float2(0.0,  wDown * px.y), 0.0, 0.0)).rgb;
                colV = (cU * wUp + cD * wDown) / vertSum;
            }
        }

        if (hasH && !hasV) return colH;
        if (hasV && !hasH) return colV;

        return (colH * horizSum + colV * vertSum) / (horizSum + vertSum);
    }

    // ========================================================================
    //  SOLVER B — SELECTIVE DIRECTIONAL SUBPIXEL AA (Mode 0 Hybrid: Hair & Foliage)
    // ========================================================================
    float3 ApplySelectiveSubpixel(float2 uv, float3 morphCol, float morphWeight, out float subpixMask)
    {
        subpixMask = 0.0;

        if (SubpixelStrength <= 0.001)
            return morphCol;

        // Do not double-blur pixels already reconstructed by Morphological AA
        float morphBypass = 1.0 - saturate(morphWeight * 2.5);
        if (morphBypass <= 0.01)
            return morphCol;

        float2 px = ReShade::PixelSize;

        float3 cN  = tex2Dlod(ReShade::BackBuffer, float4(uv + float2( 0.0, -px.y), 0.0, 0.0)).rgb;
        float3 cS  = tex2Dlod(ReShade::BackBuffer, float4(uv + float2( 0.0,  px.y), 0.0, 0.0)).rgb;
        float3 cW  = tex2Dlod(ReShade::BackBuffer, float4(uv + float2(-px.x,  0.0), 0.0, 0.0)).rgb;
        float3 cE  = tex2Dlod(ReShade::BackBuffer, float4(uv + float2( px.x,  0.0), 0.0, 0.0)).rgb;

        float lC = FxaaLuma(morphCol);
        float lN = FxaaLuma(cN);
        float lS = FxaaLuma(cS);
        float lW = FxaaLuma(cW);
        float lE = FxaaLuma(cE);

        float lMin = min(lC, min(min(lN, lS), min(lW, lE)));
        float lMax = max(lC, max(max(lN, lS), max(lW, lE)));
        float lRange = lMax - lMin;

        // Protect smooth skin tones and subtle micro-textures via contrast gate
        float gateLow  = lerp(EdgeThreshold * 0.75, EdgeThreshold * 1.85, TextureProtection);
        float gateHigh = gateLow * 2.4 + 0.02;
        float contrastGate = smoothstep(gateLow, gateHigh, lRange);

        if (contrastGate <= 0.001)
            return morphCol;

        float3 cNW = tex2Dlod(ReShade::BackBuffer, float4(uv + float2(-px.x, -px.y), 0.0, 0.0)).rgb;
        float3 cNE = tex2Dlod(ReShade::BackBuffer, float4(uv + float2( px.x, -px.y), 0.0, 0.0)).rgb;
        float3 cSW = tex2Dlod(ReShade::BackBuffer, float4(uv + float2(-px.x,  px.y), 0.0, 0.0)).rgb;
        float3 cSE = tex2Dlod(ReShade::BackBuffer, float4(uv + float2( px.x,  px.y), 0.0, 0.0)).rgb;

        float lNW = FxaaLuma(cNW);
        float lNE = FxaaLuma(cNE);
        float lSW = FxaaLuma(cSW);
        float lSE = FxaaLuma(cSE);

        // High-frequency impulse metric (detects 1px isolated strands / stipple / shimmering hair)
        float lAvg = (2.0 * (lN + lS + lW + lE) + (lNW + lNE + lSW + lSE)) * (1.0 / 12.0);
        float impulse = saturate(abs(lAvg - lC) / max(lRange, 1e-4));

        // Smooth cubic response (ignores smooth gradients, focuses strictly on 1px aliasing)
        float subpix = (-2.0 * impulse + 3.0) * impulse * impulse;
        subpix = subpix * subpix;

        // Boost responsiveness slightly on thin depth silhouettes (hair tips / leaves against bg)
        if (UseDepthEdges)
        {
            float zC = ReShade::GetLinearizedDepth(uv);
            float zN = ReShade::GetLinearizedDepth(uv + float2( 0.0, -px.y));
            float zS = ReShade::GetLinearizedDepth(uv + float2( 0.0,  px.y));
            float zW = ReShade::GetLinearizedDepth(uv + float2(-px.x,  0.0));
            float zE = ReShade::GetLinearizedDepth(uv + float2( px.x,  0.0));
            float maxDJ = max(max(DepthJump(zC, zN), DepthJump(zC, zS)),
                              max(DepthJump(zC, zW), DepthJump(zC, zE)));
            float depthBoost = smoothstep(DepthThreshold * 0.6, DepthThreshold * 2.0, maxDJ);
            subpix = saturate(subpix * (1.0 + 0.35 * depthBoost));
        }

        // Compute local edge tangent (blend ALONG the hair/foliage strand rather than across it)
        float edgeVert  = abs((0.25 * lNW) + (-0.5 * lN) + (0.25 * lNE)) +
                          abs((0.50 * lW ) + (-1.0 * lC) + (0.50 * lE )) +
                          abs((0.25 * lSW) + (-0.5 * lS) + (0.25 * lSE));
        float edgeHoriz = abs((0.25 * lNW) + (-0.5 * lW) + (0.25 * lSW)) +
                          abs((0.50 * lN ) + (-1.0 * lC) + (0.50 * lS )) +
                          abs((0.25 * lNE) + (-0.5 * lE) + (0.25 * lSE));

        bool isHoriz = (edgeHoriz >= edgeVert);

        float lPos = isHoriz ? lS : lE;
        float lNeg = isHoriz ? lN : lW;
        float gradPos = abs(lPos - lC);
        float gradNeg = abs(lNeg - lC);
        float stepSign = (gradPos >= gradNeg) ? 1.0 : -1.0;

        float blendAmt = subpix * SubpixelStrength * contrastGate * morphBypass;
        // Texture protection caps maximum subpixel shift so eye catchlights & pores remain crisp
        blendAmt = min(blendAmt, lerp(0.75, 0.42, TextureProtection));
        subpixMask = blendAmt;

        if (blendAmt <= 0.002)
            return morphCol;

        // Directional blend preserving partial morphological reconstruction (saves a texture fetch)
        float3 neighborCol = isHoriz
            ? ((stepSign > 0.0) ? cS : cN)
            : ((stepSign > 0.0) ? cE : cW);
        float3 dirSample = lerp(morphCol, neighborCol, blendAmt);

        // Also damp isolated 1-pixel bright/dark fireflies softly toward cross average
        float3 crossAvg = 0.25 * (cN + cS + cW + cE);
        float firefly = saturate((impulse - 0.65) * 3.0) * blendAmt * 0.45;
        return lerp(dirSample, crossAvg, firefly);
    }

    // ========================================================================
    //  SOLVER C — ULTRA-FAST DEPTH-AWARE FXAA 3.11+ (Mode 2: Gameplay / Max FPS)
    // ========================================================================
    float3 ApplyFastDepthFXAA(float2 uv, float3 centerCol, out float subpixMask)
    {
        subpixMask = 0.0;
        float2 px = ReShade::PixelSize;

        float3 cN = tex2Dlod(ReShade::BackBuffer, float4(uv + float2( 0.0, -px.y), 0.0, 0.0)).rgb;
        float3 cS = tex2Dlod(ReShade::BackBuffer, float4(uv + float2( 0.0,  px.y), 0.0, 0.0)).rgb;
        float3 cW = tex2Dlod(ReShade::BackBuffer, float4(uv + float2(-px.x,  0.0), 0.0, 0.0)).rgb;
        float3 cE = tex2Dlod(ReShade::BackBuffer, float4(uv + float2( px.x,  0.0), 0.0, 0.0)).rgb;

        float lM = FxaaLuma(centerCol);
        float lN = FxaaLuma(cN);
        float lS = FxaaLuma(cS);
        float lW = FxaaLuma(cW);
        float lE = FxaaLuma(cE);

        float lMin = min(lM, min(min(lN, lS), min(lW, lE)));
        float lMax = max(lM, max(max(lN, lS), max(lW, lE)));
        float lRange = lMax - lMin;

        // Adaptive threshold with optional depth silhouette override
        float relThresh = max(EdgeThreshold * 0.65, lMax * (EdgeThreshold * 1.85));
        bool depthHit = false;
        if (UseDepthEdges)
        {
            float zC = ReShade::GetLinearizedDepth(uv);
            float zN = ReShade::GetLinearizedDepth(uv + float2( 0.0, -px.y));
            float zS = ReShade::GetLinearizedDepth(uv + float2( 0.0,  px.y));
            float zW = ReShade::GetLinearizedDepth(uv + float2(-px.x,  0.0));
            float zE = ReShade::GetLinearizedDepth(uv + float2( px.x,  0.0));
            float maxDJ = max(max(DepthJump(zC, zN), DepthJump(zC, zS)),
                              max(DepthJump(zC, zW), DepthJump(zC, zE)));
            depthHit = (maxDJ >= DepthThreshold) && (lRange > 0.01);
        }

        if (lRange < relThresh && !depthHit)
            return centerCol;

        float lNW = FxaaLuma(tex2Dlod(ReShade::BackBuffer, float4(uv + float2(-px.x, -px.y), 0.0, 0.0)).rgb);
        float lNE = FxaaLuma(tex2Dlod(ReShade::BackBuffer, float4(uv + float2( px.x, -px.y), 0.0, 0.0)).rgb);
        float lSW = FxaaLuma(tex2Dlod(ReShade::BackBuffer, float4(uv + float2(-px.x,  px.y), 0.0, 0.0)).rgb);
        float lSE = FxaaLuma(tex2Dlod(ReShade::BackBuffer, float4(uv + float2( px.x,  px.y), 0.0, 0.0)).rgb);

        float lNS = lN + lS;
        float lWE = lW + lE;

        // Subpixel aliasing factor (modulated by TextureProtection so skin stays sharp)
        float lAvg   = (2.0 * (lNS + lWE) + (lNW + lNE + lSW + lSE)) * (1.0 / 12.0);
        float subpix = saturate(abs(lAvg - lM) / max(lRange, 1e-4));
        subpix = (-2.0 * subpix + 3.0) * subpix * subpix;
        subpix = subpix * subpix * SubpixelStrength * lerp(1.0, 0.55, TextureProtection);

        // Edge orientation
        float edgeHoriz = abs(-2.0 * lW + lNW + lSW) + 2.0 * abs(-2.0 * lM + lN + lS) + abs(-2.0 * lE + lNE + lSE);
        float edgeVert  = abs(-2.0 * lN + lNW + lNE) + 2.0 * abs(-2.0 * lM + lW + lE) + abs(-2.0 * lS + lSW + lSE);
        bool isHoriz = (edgeHoriz >= edgeVert);

        float l1 = isHoriz ? lN : lW;
        float l2 = isHoriz ? lS : lE;
        float g1 = abs(l1 - lM);
        float g2 = abs(l2 - lM);
        bool is1Steepest = (g1 >= g2);
        float gradScaled = 0.25 * max(g1, g2);

        float stepLen = isHoriz ? px.y : px.x;
        float lLocalAvg = 0.5 * (lM + (is1Steepest ? l1 : l2));
        if (is1Steepest)
            stepLen = -stepLen;

        float2 curUV = uv;
        if (isHoriz) curUV.y += stepLen * 0.5;
        else         curUV.x += stepLen * 0.5;

        float2 offset = isHoriz ? float2(px.x, 0.0) : float2(0.0, px.y);

        // 10-step adaptive edge traversal (FXAA 3.11 Quality steps)
        static const float STEP_SIZES[10] = { 1.0, 1.0, 1.0, 1.0, 1.5, 2.0, 2.0, 2.0, 4.0, 8.0 };

        float2 uv1 = curUV - offset;
        float2 uv2 = curUV + offset;

        float lEnd1 = FxaaLuma(tex2Dlod(ReShade::BackBuffer, float4(uv1, 0.0, 0.0)).rgb) - lLocalAvg;
        float lEnd2 = FxaaLuma(tex2Dlod(ReShade::BackBuffer, float4(uv2, 0.0, 0.0)).rgb) - lLocalAvg;

        bool reached1 = abs(lEnd1) >= gradScaled;
        bool reached2 = abs(lEnd2) >= gradScaled;

        [unroll]
        for (int s = 1; s < 10; s++)
        {
            if (!reached1)
            {
                uv1 -= offset * STEP_SIZES[s];
                lEnd1 = FxaaLuma(tex2Dlod(ReShade::BackBuffer, float4(uv1, 0.0, 0.0)).rgb) - lLocalAvg;
                reached1 = abs(lEnd1) >= gradScaled;
            }
            if (!reached2)
            {
                uv2 += offset * STEP_SIZES[s];
                lEnd2 = FxaaLuma(tex2Dlod(ReShade::BackBuffer, float4(uv2, 0.0, 0.0)).rgb) - lLocalAvg;
                reached2 = abs(lEnd2) >= gradScaled;
            }
        }

        float dist1 = isHoriz ? (uv.x - uv1.x) : (uv.y - uv1.y);
        float dist2 = isHoriz ? (uv2.x - uv.x) : (uv2.y - uv.y);

        bool dir1Closer = (dist1 < dist2);
        float distFinal = min(dist1, dist2);
        float edgeSpan  = max(dist1 + dist2, 1e-5);
        float pixelOff  = -distFinal / edgeSpan + 0.5;

        bool lCenterSmaller = (lM < lLocalAvg);
        bool goodSpan = ((dir1Closer ? lEnd1 : lEnd2) < 0.0) != lCenterSmaller;

        float edgeBlend  = goodSpan ? pixelOff : 0.0;
        float finalOff   = max(edgeBlend, subpix);
        subpixMask       = finalOff;

        float2 finalUV = uv;
        if (isHoriz) finalUV.y += finalOff * stepLen;
        else         finalUV.x += finalOff * stepLen;

        return tex2Dlod(ReShade::BackBuffer, float4(finalUV, 0.0, 0.0)).rgb;
    }

    // ========================================================================
    //  OPTIONAL TEMPORAL ANTI-SHIMMER (YCoCg Variance Clip + Depth Rejection)
    // ========================================================================
    float3 ApplyTemporalAntiShimmer(float2 uv, float3 curCol, float curDepth, out float motionReject)
    {
        motionReject = 0.0;

        if (TemporalStrength <= 0.001)
            return curCol;

        float4 hist = tex2Dlod(sHistory, float4(uv, 0.0, 0.0));
        float3 histCol = hist.rgb;

        // First-frame guard (HistoryCopy stores linearDepth + 1.0 so uninitialized 0.0 is cleanly detected
        // even in games where depth buffer is unavailable)
        if (hist.a < 0.5)
            return curCol;

        float histDepth = hist.a - 1.0;

        // 1. Depth discontinuity rejection (instantly kills silhouette ghosting on camera/character motion)
        float dJump = DepthJump(curDepth, histDepth);
        float depthWeight = 1.0 - smoothstep(TemporalDepthReject * 0.4, TemporalDepthReject * 1.5, dJump);

        if (depthWeight <= 0.001)
        {
            motionReject = 1.0;
            return curCol;
        }

        // 2. 3x3 YCoCg Variance Clipping (Salvi 2016)
        float2 px = ReShade::PixelSize;
        float3 m1 = float3(0.0, 0.0, 0.0);
        float3 m2 = float3(0.0, 0.0, 0.0);

        [unroll]
        for (int y = -1; y <= 1; y++)
        {
            [unroll]
            for (int x = -1; x <= 1; x++)
            {
                float3 s = (x == 0 && y == 0)
                    ? curCol
                    : tex2Dlod(ReShade::BackBuffer, float4(uv + float2(x, y) * px, 0.0, 0.0)).rgb;
                float3 ycc = RGBToYCoCg(s);
                m1 += ycc;
                m2 += ycc * ycc;
            }
        }

        float3 mean   = m1 * (1.0 / 9.0);
        float3 sigma  = sqrt(max(m2 * (1.0 / 9.0) - mean * mean, 0.0));
        float3 boxMin = mean - sigma * TemporalClamp;
        float3 boxMax = mean + sigma * TemporalClamp;

        float3 histYCC = RGBToYCoCg(histCol);
        float3 clampedHist = YCoCgToRGB(clamp(histYCC, boxMin, boxMax));

        // 3. Luma motion rejection (protects against ghosting on texture/animation movement at flat depth)
        float lumDiff   = abs(Luma(curCol) - Luma(histCol));
        float lumReject = 1.0 - smoothstep(0.03, 0.14, lumDiff);

        float effWeight = TemporalStrength * depthWeight * lumReject;
        motionReject = 1.0 - saturate(depthWeight * lumReject);

        return lerp(curCol, clampedHist, effWeight);
    }

    // ========================================================================
    //  PASS 3 — COMPOSITE & OUTPUT
    // ========================================================================
    float4 PS_Composite(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float3 orig = tex2Dlod(ReShade::BackBuffer, float4(uv, 0.0, 0.0)).rgb;

        if (DebugView == 4)
            return float4(orig, 1.0);

        if (EnableSplitScreen)
        {
            if (abs(uv.x - SplitPosition) < ReShade::PixelSize.x * 1.5)
                return float4(1.0, 1.0, 1.0, 1.0);
            if (uv.x < SplitPosition)
                return float4(orig, 1.0);
        }

        // Diagnostic View 1: Detected Edges (R = Horizontal, G = Vertical, B = Depth Silhouette)
        if (DebugView == 1)
        {
            float2 e = tex2Dlod(sEdges, float4(uv, 0.0, 0.0)).rg;
            float depthVis = 0.0;
            if (UseDepthEdges)
            {
                float2 px = ReShade::PixelSize;
                float zC = ReShade::GetLinearizedDepth(uv);
                float zT = ReShade::GetLinearizedDepth(uv + float2( 0.0, -px.y));
                float zL = ReShade::GetLinearizedDepth(uv + float2(-px.x,  0.0));
                depthVis = (max(DepthJump(zC, zT), DepthJump(zC, zL)) >= DepthThreshold) ? 1.0 : 0.0;
            }
            return float4(e.r, e.g, depthVis, 1.0);
        }

        // Diagnostic View 2: Morphological Blend Weights
        if (DebugView == 2)
        {
            float2 px = ReShade::PixelSize;
            float4 wSelf  = tex2Dlod(sWeights, float4(uv, 0.0, 0.0));
            float  wDown  = tex2Dlod(sWeights, float4(uv + float2(0.0,  px.y), 0.0, 0.0)).g;
            float  wRight = tex2Dlod(sWeights, float4(uv + float2(px.x,  0.0), 0.0, 0.0)).a;
            return float4(saturate((wSelf.r + wDown) * 2.0), saturate((wSelf.b + wRight) * 2.0), 0.0, 1.0);
        }

        float3 aaCol      = orig;
        float  morphW     = 0.0;
        float  subpixMask = 0.0;
        float  motionRej  = 0.0;

        if (AAMode == 0)
        {
            // Mode 0: Hybrid Morphological + Selective Subpixel (All-Rounder FFXIV)
            aaCol = ApplyMorphologicalBlend(uv, orig, morphW);
            aaCol = ApplySelectiveSubpixel(uv, aaCol, morphW, subpixMask);
        }
        else if (AAMode == 1)
        {
            // Mode 1: Precision Procedural Morphological (Max Sharpness / GPose)
            aaCol = ApplyMorphologicalBlend(uv, orig, morphW);
        }
        else
        {
            // Mode 2: Ultra-Fast Depth-Aware FXAA (Gameplay / Max FPS)
            aaCol = ApplyFastDepthFXAA(uv, orig, subpixMask);
        }

        // Master spatial strength blend
        aaCol = lerp(orig, aaCol, AAStrength);

        // Optional Temporal Anti-Shimmer (zero cost when TemporalStrength == 0)
        if (TemporalStrength > 0.001)
        {
            float curDepth = ReShade::GetLinearizedDepth(uv);
            aaCol = ApplyTemporalAntiShimmer(uv, aaCol, curDepth, motionRej);
        }

        // Diagnostic View 3: Subpixel Filter (Green) + Temporal Motion Rejection (Red)
        if (DebugView == 3)
            return float4(motionRej, saturate(subpixMask * 2.0), saturate(morphW * 2.0), 1.0);

        return float4(saturate(aaCol), 1.0);
    }

    // ========================================================================
    //  PASS 4 — HISTORY BUFFER UPDATE (Skipped via discard when Temporal is Off)
    // ========================================================================
    float4 PS_HistoryCopy(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if (TemporalStrength <= 0.001 || DebugView != 0 || EnableSplitScreen)
            discard;

        float3 col = tex2Dlod(ReShade::BackBuffer, float4(uv, 0.0, 0.0)).rgb;
        float  z   = ReShade::GetLinearizedDepth(uv);
        return float4(col, z + 1.0);
    }
}

// ============================================================================
//  TECHNIQUE
// ============================================================================
technique Helesthetic_AA <
    ui_label = "Helesthetic AA (All-in-One Native Anti-Aliasing)";
    ui_tooltip = "Zero-texture multi-mode Anti-Aliasing optimized for Helesthetic & FFXIV: Hybrid Morphological+Subpixel, Precision GPose Morphological, Ultra-Fast Depth-Aware FXAA, plus optional Depth-Guided Temporal Anti-Shimmer.";
>
{
    pass EdgeDetect
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticAA::PS_EdgeDetect;
        RenderTarget = HelestheticAA::TexEdges;
    }
    pass BlendWeight
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticAA::PS_BlendWeight;
        RenderTarget = HelestheticAA::TexWeights;
    }
    pass Composite
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticAA::PS_Composite;
    }
    pass HistoryCopy
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticAA::PS_HistoryCopy;
        RenderTarget = HelestheticAA::TexHistory;
    }
}
