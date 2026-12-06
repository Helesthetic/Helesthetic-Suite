// ============================================================================
//  Helesthetic_VerticalPreview.fx  (v1.0.2)
//  @version 1.0.2
//  Live 90-Degree Rotated Vertical Previewer & Composition Guide for FFXIV GPose
//  100% Controlled by Helesthetic Studio Dalamud Plugin (/hstudio)
//  via HelestheticStudioBridge.addon64 v1.3.3+ (Channel 6: HVP_*)
//
//  Features:
//    - Rotates a 90-degree rolled GPose camera back upright in real time inside
//      a centered portrait strip (just like GShade VerticalPreviewer.fx)
//    - Supports +90 CW, -90 CCW, or 0-degree Crop Only + Auto Camera Roll sync
//    - Native `enabled_in_screenshot = false` guarantees 100% clean screenshots
//    - Zero-cost immediate passthrough when OFF (HVP_Active != 1)
//
//  Recommended ReShade Pipeline Placement:
//    Place right ABOVE RestoreUI / FFRestoreUI (after ColorStudio, AA & Finishing).
// ============================================================================

#include "ReShade.fxh"

// ============================================================================
//  HIDDEN BRIDGE UNIFORMS (Channel 6 — HelestheticStudioBridge v1.3.3+)
// ============================================================================
uniform int    HVP_Active   < hidden = true; > = 0;                               // 0 = Off/Passthrough, 1 = Active
uniform float4 HVP_Params0  < hidden = true; > = float4(0.0, 0.0, 0.35, 0.65);    // (targetAspect [0=native rotated], offsetX, sideDimOpacity, borderOpacity)
uniform float4 HVP_Params1  < hidden = true; > = float4(0.45, 1.0, 0.0, 0.0);     // (guideOpacity, previewScale, 0, 0)
uniform int4   HVP_ModesInt < hidden = true; > = int4(1, 1, 1, 0);                // (rotMode [0=Crop, 1=+90CW, 2=-90CCW], guideMode, guideScope [0=Frame, 1=FullWidth], 0)

namespace HelestheticVerticalPreview
{
    float LineMask(float distPx, float halfWidthPx)
    {
        return 1.0 - smoothstep(max(0.0, halfWidthPx - 0.5), halfWidthPx + 0.5, distPx);
    }

    float SegmentMask(float2 p, float2 a, float2 b, float halfWidthPx)
    {
        float2 pa = p - a;
        float2 ba = b - a;
        float h = saturate(dot(pa, ba) / max(dot(ba, ba), 1e-5));
        return LineMask(length(pa - ba * h), halfWidthPx);
    }

    float4 PS_VerticalPreview(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float4 orig = tex2Dlod(ReShade::BackBuffer, float4(uv, 0.0, 0.0));
        if (HVP_Active != 1)
            return float4(orig.rgb, 1.0);

        const float screenW = float(BUFFER_WIDTH);
        const float screenH = float(BUFFER_HEIGHT);
        const float screenAspect = screenW / max(screenH, 1.0);
        const float rotNativeAspect = screenH / max(screenW, 1.0);

        const int   rotMode      = clamp(HVP_ModesInt.x, 0, 2);
        const int   guideMode    = clamp(HVP_ModesInt.y, 0, 6);
        const int   guideScope   = clamp(HVP_ModesInt.z, 0, 1);
        const float reqAspect    = HVP_Params0.x;
        const float offsetX      = clamp(HVP_Params0.y, -1.0, 1.0);
        const float sideDim      = saturate(HVP_Params0.z);
        const float borderAlpha  = saturate(HVP_Params0.w);
        const float guideAlpha   = saturate(HVP_Params1.x);
        const float previewScale = clamp(HVP_Params1.y, 0.45, 1.0);

        float frameAspect = (reqAspect > 0.05) ? clamp(reqAspect, 0.25, 3.0) : rotNativeAspect;
        // In 0-deg Crop Only mode the image is unscaled 1:1, so lock guide frame to full screen height/width
        float effScale = (rotMode == 0) ? 1.0 : previewScale;

        float frameW_uv, frameH_uv;
        if (frameAspect < screenAspect)
        {
            frameH_uv = effScale;
            frameW_uv = min(effScale, (frameH_uv * frameAspect) / max(screenAspect, 1e-4));
        }
        else
        {
            frameW_uv = effScale;
            frameH_uv = min(effScale, (frameW_uv * screenAspect) / max(frameAspect, 1e-4));
        }

        float freeX = max(0.0, 1.0 - frameW_uv);
        float freeY = max(0.0, 1.0 - frameH_uv);
        float fx0 = freeX * (0.5 + 0.5 * offsetX);
        float fy0 = freeY * 0.5;
        float fx1 = fx0 + frameW_uv;
        float fy1 = fy0 + frameH_uv;

        bool inside = (uv.x >= fx0 && uv.x <= fx1 && uv.y >= fy0 && uv.y <= fy1);

        float3 color;
        if (inside)
        {
            if (rotMode == 0)
            {
                color = orig.rgb;
            }
            else
            {
                float lu = (uv.x - fx0) / max(frameW_uv, 1e-5);
                float lv = (uv.y - fy0) / max(frameH_uv, 1e-5);

                // Preserve true 1:1 square pixels when cropping a rotated portrait (e.g. 4:5 or 2:3 from 9:16)
                float uSpan = 1.0;
                float vSpan = 1.0;
                float ru = lu;
                float rv = lv;
                if (frameAspect > rotNativeAspect + 1e-4)
                {
                    vSpan = rotNativeAspect / frameAspect;
                    rv = 0.5 + (lv - 0.5) * vSpan;
                }
                else if (frameAspect < rotNativeAspect - 1e-4)
                {
                    uSpan = frameAspect / rotNativeAspect;
                    ru = 0.5 + (lu - 0.5) * uSpan;
                }

                // rotMode 1 = +90 CW (camera rolled +90 deg, head on left -> upright)
                // rotMode 2 = -90 CCW (camera rolled -90 deg, head on right -> upright)
                float2 srcUV = (rotMode == 1)
                    ? float2(rv, 1.0 - ru)
                    : float2(1.0 - rv, ru);

                // 4-tap 2x2 Rotated Grid Supersampling (RGSS) scaled to exact downscale pixel footprint
                // eliminates hair/detail aliasing & shimmering in rotated vertical preview!
                float2 footUV = float2(
                    vSpan / max(frameH_uv * screenH, 1.0),
                    uSpan / max(frameW_uv * screenW, 1.0)
                );
                float3 s0 = tex2Dlod(ReShade::BackBuffer, float4(saturate(srcUV + float2( 0.125, -0.375) * footUV), 0.0, 0.0)).rgb;
                float3 s1 = tex2Dlod(ReShade::BackBuffer, float4(saturate(srcUV + float2(-0.125,  0.375) * footUV), 0.0, 0.0)).rgb;
                float3 s2 = tex2Dlod(ReShade::BackBuffer, float4(saturate(srcUV + float2( 0.375,  0.125) * footUV), 0.0, 0.0)).rgb;
                float3 s3 = tex2Dlod(ReShade::BackBuffer, float4(saturate(srcUV + float2(-0.375, -0.125) * footUV), 0.0, 0.0)).rgb;
                color = (s0 + s1 + s2 + s3) * 0.25;
            }
        }
        else
        {
            color = orig.rgb * (1.0 - sideDim);
        }

        // Pixel-space coordinates with 4K/8K line-width scaling so guides stay crisp when hotsampling
        float lineScale = clamp(screenH / 1080.0, 1.0, 4.0);
        float gw = 0.65 * lineScale;
        float bw = 0.75 * lineScale;
        float2 px = pos.xy;
        float x0 = fx0 * screenW;
        float y0 = fy0 * screenH;
        float x1 = fx1 * screenW;
        float y1 = fy1 * screenH;
        float fw = x1 - x0;
        float fh = y1 - y0;
        float cx = 0.5 * (x0 + x1);
        float cy = 0.5 * (y0 + y1);

        // Composition Guides
        if (guideMode > 0 && guideAlpha > 0.005)
        {
            float gm = 0.0;
            bool inGuideRect = (guideScope == 1)
                ? true
                : (px.x >= x0 - lineScale && px.x <= x1 + lineScale && px.y >= y0 - lineScale && px.y <= y1 + lineScale);
            bool inVertSpan = (px.y >= y0 - lineScale && px.y <= y1 + lineScale);
            bool inHorizSpan = (guideScope == 1) ? true : (px.x >= x0 - lineScale && px.x <= x1 + lineScale);

            if (guideMode == 1 || guideMode == 5) // Rule of Thirds (3x3)
            {
                if (inVertSpan)
                {
                    gm = max(gm, LineMask(abs(px.x - (x0 + fw * (1.0 / 3.0))), gw));
                    gm = max(gm, LineMask(abs(px.x - (x0 + fw * (2.0 / 3.0))), gw));
                }
                if (inHorizSpan)
                {
                    gm = max(gm, LineMask(abs(px.y - (y0 + fh * (1.0 / 3.0))), gw));
                    gm = max(gm, LineMask(abs(px.y - (y0 + fh * (2.0 / 3.0))), gw));
                }
                if (guideMode == 5 && inGuideRect)
                {
                    float chLen = 12.0 * lineScale;
                    float ch = max(SegmentMask(px, float2(cx - chLen, cy), float2(cx + chLen, cy), bw),
                                   SegmentMask(px, float2(cx, cy - chLen), float2(cx, cy + chLen), bw));
                    gm = max(gm, ch);
                }
            }
            else if (guideMode == 2) // Golden Ratio (Phi)
            {
                if (inVertSpan)
                {
                    gm = max(gm, LineMask(abs(px.x - (x0 + fw * 0.381966)), gw));
                    gm = max(gm, LineMask(abs(px.x - (x0 + fw * 0.618034)), gw));
                }
                if (inHorizSpan)
                {
                    gm = max(gm, LineMask(abs(px.y - (y0 + fh * 0.381966)), gw));
                    gm = max(gm, LineMask(abs(px.y - (y0 + fh * 0.618034)), gw));
                }
            }
            else if (guideMode == 3) // Center Crosshair
            {
                if (inVertSpan)  gm = max(gm, LineMask(abs(px.x - cx), gw));
                if (inHorizSpan) gm = max(gm, LineMask(abs(px.y - cy), gw));
                gm = max(gm, LineMask(abs(length(px - float2(cx, cy)) - 10.0 * lineScale), bw));
            }
            else if (guideMode == 4 && inGuideRect) // Diagonals
            {
                gm = max(gm, SegmentMask(px, float2(x0, y0), float2(x1, y1), gw));
                gm = max(gm, SegmentMask(px, float2(x1, y0), float2(x0, y1), gw));
            }
            else if (guideMode == 6) // Safe Zone (90%)
            {
                float sx0 = x0 + fw * 0.05;
                float sy0 = y0 + fh * 0.05;
                float sx1 = x1 - fw * 0.05;
                float sy1 = y1 - fh * 0.05;
                if (px.y >= sy0 && px.y <= sy1)
                    gm = max(gm, max(LineMask(abs(px.x - sx0), gw), LineMask(abs(px.x - sx1), gw)));
                if (px.x >= sx0 && px.x <= sx1)
                    gm = max(gm, max(LineMask(abs(px.y - sy0), gw), LineMask(abs(px.y - sy1), gw)));
            }

            if (gm > 0.001)
                color = lerp(color, float3(1.0, 1.0, 1.0), gm * guideAlpha);
        }

        // Frame Border
        if (borderAlpha > 0.005)
        {
            float bm = 0.0;
            if (px.y >= y0 - lineScale && px.y <= y1 + lineScale)
                bm = max(bm, max(LineMask(abs(px.x - x0), bw), LineMask(abs(px.x - x1), bw)));
            if (px.x >= x0 - lineScale && px.x <= x1 + lineScale)
                bm = max(bm, max(LineMask(abs(px.y - y0), bw), LineMask(abs(px.y - y1), bw)));

            if (bm > 0.001)
                color = lerp(color, float3(0.88, 0.94, 1.0), bm * borderAlpha * 0.85);
        }

        return float4(saturate(color), 1.0);
    }
}

technique Helesthetic_VerticalPreview <
    ui_label = "Helesthetic Vertical Previewer (Hidden In Screenshots)";
    ui_tooltip = "Live 90-degree rotated Vertical Previewer & Composition Guide driven by Helesthetic Studio (/hstudio). Automatically hidden in all ReShade/GShade screenshots.";
    enabled_in_screenshot = false;
>
{
    pass VerticalPreview
    {
        VertexShader = PostProcessVS;
        PixelShader  = HelestheticVerticalPreview::PS_VerticalPreview;
    }
}
