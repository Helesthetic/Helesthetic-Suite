// ============================================================================
//  Helesthetic_Stage3D.fx  (v1.2.1)
//  @version 1.2.1
//  Pure Plugin-Driven 3D Virtual Stage, Cyclorama & Extruded 3D Text Engine
//  for FFXIV GPose — 100% Controlled by HelestheticStudio Dalamud Plugin
//
//  Notes:
//    - Zero ReShade UI sliders! Controlled in-game via /hstudio -> Stage & 3D.
//    - 2-Technique Clean Pipeline (both inside this single .fx file!):
//        1. Helesthetic_Stage3D       -> BEFORE Helesthetic_StudioLight.fx (Virtual Cyclorama / Backdrop)
//        2. Helesthetic_Stage3D_Props -> AFTER  Helesthetic_StudioLight.fx (100% Solid 3D Extruded Text & Props,
//                                        immune to Darkroom dimming & character re-lighting, still receives DoF & Color!)
//    - v1.2.0: 16-Prop Engine + Dual-Zone 2048x2048 RGBA8 Atlas (4 Wide Banners + 12 Ultra-HD Single Letters) +
//              True 16-bit (R,G) SDF + Analytical Float32 Smooth Normals (B,A) + Secant Hit Refinement +
//              Real-Time Soft Penumbra Cast Shadows from 3D Text onto Cyclorama Floor/Wall & Self-Shadows!
// ============================================================================

#include "ReShade.fxh"

#define HST_MAX_PROPS   16
#define HST_MAX_LIGHTS  20
#define HST_PI          3.14159265359

// ============================================================================
//  HIDDEN BRIDGE UNIFORMS (Channel 7 — HelestheticStage IPC v1)
// ============================================================================
uniform int    HST_Active       < hidden = true; > = 0;
uniform int4   HST_MetaInt      < hidden = true; > = int4(0, -1, 0, 0);          // propCount, selPropIdx, debugView, lightCount
uniform float4 HST_CamParams    < hidden = true; > = float4(45.0, 0.1, 0.985, 0.0); // fov, depthScale, skyCutoff, showWireframes
uniform float4 HST_SubjectPos   < hidden = true; > = float4(0.0, -0.5, 3.0, 3.0);   // xyz=subjectViewPos, w=subjectDepth
uniform float4 HST_LightGlobals < hidden = true; > = float4(0.0, 0.0, 0.0, 0.0);    // masterExpEV, lightsValid, 0, 0

// Reserved for Fase 2 (3D Floor Mist / Atmosphere)
uniform float4 HST_MistParams0  < hidden = true; > = float4(0.0, 0.0, 0.0, 0.0);
uniform float4 HST_MistParams1  < hidden = true; > = float4(0.85, 0.90, 1.0, 0.5);
uniform float4 HST_MistParams2  < hidden = true; > = float4(0.0, 1.0, 0.0, 0.0);

uniform int4   HST_PropMeta[HST_MAX_PROPS]    < hidden = true; >; // enabled, shapeType, styleMode, flags
uniform float4 HST_PropPos[HST_MAX_PROPS]     < hidden = true; >; // xyz=viewPos, w=width
uniform float4 HST_PropRight[HST_MAX_PROPS]   < hidden = true; >; // xyz=viewRight, w=coveRadius
uniform float4 HST_PropUp[HST_MAX_PROPS]      < hidden = true; >; // xyz=viewUp, w=wallDist
uniform float4 HST_PropFwd[HST_MAX_PROPS]     < hidden = true; >; // xyz=viewFwd (toward wall), w=subjectCutoff
uniform float4 HST_PropColA[HST_MAX_PROPS]    < hidden = true; >; // rgb=baseColor(sRGB), a=roughness
uniform float4 HST_PropColB[HST_MAX_PROPS]    < hidden = true; >; // rgb=accentColor(sRGB), a=ambientLift
uniform float4 HST_PropParams0[HST_MAX_PROPS] < hidden = true; >; // x=lightResp, y=groundShadow, z=edgeFeather, w=groundShadowRad

// Shared 20 Studio Lights pushed by Unified Bridge
uniform int4   HST_LightMeta[HST_MAX_LIGHTS]    < hidden = true; >; // enabled, type, gobo, castShadow
uniform float4 HST_LightPosInt[HST_MAX_LIGHTS]  < hidden = true; >; // viewPos.xyz, intensity
uniform float4 HST_LightTgtSize[HST_MAX_LIGHTS] < hidden = true; >; // viewTarget.xyz, size
uniform float4 HST_LightColKel[HST_MAX_LIGHTS]  < hidden = true; >; // color.rgb, kelvin
uniform float4 HST_LightCone[HST_MAX_LIGHTS]    < hidden = true; >; // range, spotAngle, spotSoftness, extraParam

// Dual-Zone HD 3D Text SDF Atlas (2048x2048 RGBA8: RG=16-bit SDF, BA=smooth float32 2D normal, Bridge v1.5.3+)
//   Slots 0..3  (Top 2048x512):    4 Wide Banners (1024x256, aspect 4:1)
//   Slots 4..15 (Bottom 2048x1536): 12 Ultra-HD Single Letters (512x512, aspect 1:1)
texture HST_TextSdfTex { Width = 2048; Height = 2048; Format = RGBA8; };
sampler sTextSdfPoint  { Texture = HST_TextSdfTex; AddressU = CLAMP; AddressV = CLAMP; MinFilter = POINT; MagFilter = POINT; MipFilter = POINT; };
sampler sTextSdfLinear { Texture = HST_TextSdfTex; AddressU = CLAMP; AddressV = CLAMP; Filter = LINEAR; };

namespace HelestheticStage3D
{
    // ========================================================================
    //  COLOR & CAMERA MATH
    // ========================================================================
    float3 SRGBToLinear(float3 c)
    {
        return pow(max(c, 0.0), 2.2);
    }

    float3 LinearToSRGB(float3 c)
    {
        return pow(max(c, 0.0), 1.0 / 2.2);
    }

    float3 KelvinToRGB(float k)
    {
        float t = clamp(k, 1500.0, 15000.0) / 100.0;
        float r, g, b;
        if (t <= 66.0)
        {
            r = 255.0;
            g = 99.4708025861 * log(max(t, 1.0)) - 161.1195681661;
            b = (t <= 19.0) ? 0.0 : (138.5177312231 * log(max(t - 10.0, 1.0)) - 305.0447927307);
        }
        else
        {
            r = 329.698727446 * pow(max(t - 60.0, 0.1), -0.1332047592);
            g = 288.1221695283 * pow(max(t - 60.0, 0.1), -0.0755148492);
            b = 255.0;
        }
        return saturate(float3(r, g, b) / 255.0);
    }

    float3 GetCameraRayDir(float2 uv)
    {
        float tanHalf = tan(radians(clamp(HST_CamParams.x, 10.0, 120.0)) * 0.5);
        float2 ndc = float2(uv.x * 2.0 - 1.0, (1.0 - uv.y) * 2.0 - 1.0);
        return normalize(float3(ndc.x * tanHalf * BUFFER_ASPECT_RATIO, ndc.y * tanHalf, 1.0));
    }

    float2 ViewPosToUV(float3 vp)
    {
        float tanHalf = tan(radians(clamp(HST_CamParams.x, 10.0, 120.0)) * 0.5);
        float invZ = rcp(max(vp.z, 1e-4));
        float2 ndc = float2(vp.x * invZ / (tanHalf * BUFFER_ASPECT_RATIO), vp.y * invZ / tanHalf);
        return float2(ndc.x * 0.5 + 0.5, 0.5 - ndc.y * 0.5);
    }

    float3 ReconstructViewPos(float2 uv, float linearDepth)
    {
        float tanHalf = tan(radians(clamp(HST_CamParams.x, 10.0, 120.0)) * 0.5);
        float2 ndc = float2(uv.x * 2.0 - 1.0, (1.0 - uv.y) * 2.0 - 1.0);
        float viewZ = linearDepth * RESHADE_DEPTH_LINEARIZATION_FAR_PLANE * max(HST_CamParams.y, 0.01);
        return float3(ndc.x * tanHalf * BUFFER_ASPECT_RATIO * viewZ, ndc.y * tanHalf * viewZ, viewZ);
    }

    // 5-tap exact median filter: seals FFXIV alpha-dither depth holes without blurring hair silhouettes
    float Median5(float a, float b, float c, float d, float e)
    {
        float t;
        t = min(a, b); b = max(a, b); a = t;
        t = min(c, d); d = max(c, d); c = t;
        if (a > c) { t = a; a = c; c = t; t = b; b = d; d = t; }
        a = e;
        t = min(a, b); b = max(a, b); a = t;
        if (a < c) { t = b; b = c; c = t; }
        return min(b, d);
    }

    float GetCleanDepth(float2 uv)
    {
        float2 px = ReShade::PixelSize;
        float d0 = ReShade::GetLinearizedDepth(uv);
        float d1 = ReShade::GetLinearizedDepth(uv + float2( px.x,  0.0));
        float d2 = ReShade::GetLinearizedDepth(uv + float2(-px.x,  0.0));
        float d3 = ReShade::GetLinearizedDepth(uv + float2( 0.0,  px.y));
        float d4 = ReShade::GetLinearizedDepth(uv + float2( 0.0, -px.y));
        return Median5(d0, d1, d2, d3, d4);
    }

    // ========================================================================
    //  ANALYTICAL 3D SEAMLESS CYCLORAMA COVE INTERSECTION
    //  Local space: X = Right, Y = Up (floor at Y=0), Z = Fwd (back wall at Z=wallDist)
    // ========================================================================
    bool IntersectCyclorama(
        float3 rayDir,
        float3 propPos, float3 R, float3 U, float3 F,
        float coveRad, float wallDist, int shapeType,
        out float3 hitViewPos, out float3 hitViewNormal, out float3 hitLocalPos, out float hitDist)
    {
        float3 o = -propPos;
        float3 oL = float3(dot(o, R), dot(o, U), dot(o, F));
        float3 dL = float3(dot(rayDir, R), dot(rayDir, U), dot(rayDir, F));

        float Rc     = (shapeType == 1) ? 0.02 : clamp(coveRad, 0.05, max(wallDist * 0.92, 0.15));
        float zStart = max(wallDist - Rc, 0.02);

        float  bestT = 1e9;
        float3 bestP = float3(0.0, 0.0, wallDist);
        float3 bestN = float3(0.0, 0.0, -1.0);

        // 1. Flat Studio Floor: Y = 0, Z <= zStart
        if (dL.y < -1e-5)
        {
            float tFloor = -oL.y / dL.y;
            if (tFloor > 0.02)
            {
                float3 p = oL + dL * tFloor;
                if (p.z <= zStart + 0.01 && tFloor < bestT)
                {
                    bestT = tFloor;
                    bestP = p;
                    bestN = float3(0.0, 1.0, 0.0);
                }
            }
        }

        // 2. Curved Quarter-Cylinder Cove Sweep: (Y - Rc)^2 + (Z - zStart)^2 = Rc^2
        //    Valid in quadrant Y <= Rc and Z >= zStart
        if (shapeType == 0 && Rc > 0.04)
        {
            float cy = oL.y - Rc;
            float cz = oL.z - zStart;
            float qa = dL.y * dL.y + dL.z * dL.z;
            float qb = cy * dL.y + cz * dL.z;
            float qc = cy * cy + cz * cz - Rc * Rc;
            float disc = qb * qb - qa * qc;
            if (disc >= 0.0 && qa > 1e-6)
            {
                float sd = sqrt(disc);
                // Far root hits the concave inside of the cyclorama cove
                float tCove = (-qb + sd) / qa;
                if (tCove > 0.02 && tCove < bestT)
                {
                    float3 p = oL + dL * tCove;
                    if (p.y <= Rc + 0.02 && p.z >= zStart - 0.02)
                    {
                        bestT = tCove;
                        bestP = p;
                        bestN = normalize(float3(0.0, Rc - p.y, zStart - p.z) + 1e-5);
                    }
                }
            }
        }

        // 3. Flat Studio Back Wall: Z = wallDist, Y >= Rc (or fallback if looking upward)
        if (dL.z > 1e-5)
        {
            float tWall = (wallDist - oL.z) / dL.z;
            if (tWall > 0.02 && tWall < bestT)
            {
                float3 p = oL + dL * tWall;
                if (p.y >= Rc - 0.02 || bestT > 1e8)
                {
                    bestT = tWall;
                    bestP = p;
                    bestN = float3(0.0, 0.0, -1.0);
                }
            }
        }

        // Seamless infinite sky-wrap fallback (e.g. camera looking straight up/away from wall)
        if (bestT > 1e8)
        {
            bestT = max(wallDist * 2.5, 8.0);
            bestP = oL + dL * bestT;
            bestN = normalize(-dL + float3(0.0, 0.35, 0.0));
        }

        hitDist       = bestT;
        hitLocalPos   = bestP;
        hitViewPos    = rayDir * bestT;
        hitViewNormal = normalize(R * bestN.x + U * bestN.y + F * bestN.z + 1e-5);
        return true;
    }

    // ========================================================================
    //  CONTACT-HARDENING CHARACTER SILHOUETTE CAST SHADOW ON 3D STAGE PROPS
    //  Traces screen-space depth ONLY against real subject pixels (< cutoffZ)
    //  so replaced room walls never cast phantom shadows!
    // ========================================================================
    float SampleSubjectOccluder(
        float2 sUV, float rayZ, float cutoffZ, float skyCutoff, float depthScale,
        float3 propPos, float3 propU, bool repFloor)
    {
        if (any(sUV < 0.002) || any(sUV > 0.998))
            return 0.0;
        float sD = ReShade::GetLinearizedDepth(sUV);
        if (sD >= skyCutoff)
            return 0.0;
        float sZ = sD * RESHADE_DEPTH_LINEARIZATION_FAR_PLANE * depthScale;
        if (sZ >= cutoffZ)
            return 0.0;
        if (repFloor)
        {
            float sLocY = dot(ReconstructViewPos(sUV, sD) - propPos, propU);
            if (sLocY < 0.030)
                return 0.0;
        }
        float deltaZ   = rayZ - sZ;
        float hitFront = smoothstep(0.012, 0.055, deltaZ);
        float hitBack  = 1.0 - smoothstep(0.42, 0.78, deltaZ);
        float edgeFade = smoothstep(0.0, 0.035, min(min(sUV.x, 1.0 - sUV.x), min(sUV.y, 1.0 - sUV.y)));
        return hitFront * hitBack * edgeFade;
    }

    float TraceStageSubjectShadow(
        float2 screenPos, float3 surfPos, float3 L, float lightDist,
        float cutoffZ, float skyCutoff, float depthScale,
        float3 propPos, float3 propU, bool repFloor)
    {
        float traceDist = min(lightDist, 7.5);
        if (traceDist < 0.08)
            return 1.0;

        // Interleaved Gradient Noise jitter eliminates banding cleanly
        float jitter = frac(52.9829189 * frac(dot(screenPos, float2(0.06711056, 0.00583715))));

        float  maxOcc = 0.0;
        float2 bestUV = float2(-1.0, -1.0);
        float  bestZ  = 0.0;
        float  bestT  = 0.0;

        [loop]
        for (int s = 0; s < 24; ++s)
        {
            float u = (float(s) + jitter) / 24.0;
            float t = traceDist * lerp(u, u * u, 0.28);
            float3 p = surfPos + L * t;
            if (p.z <= 0.12)
                break;

            float2 sUV = ViewPosToUV(p);
            if (any(sUV < 0.002) || any(sUV > 0.998))
                break;

            float occ = SampleSubjectOccluder(sUV, p.z, cutoffZ, skyCutoff, depthScale, propPos, propU, repFloor);
            if (occ > maxOcc)
            {
                maxOcc = occ;
                bestUV = sUV;
                bestZ  = p.z;
                bestT  = t;
                if (maxOcc > 0.95)
                    break;
            }
        }

        if (maxOcc <= 0.01)
            return 1.0;

        // Contact-hardening soft 5-tap penumbra filter around the blocking silhouette
        // (crisp right behind character feet/heels, softly feathered farther back on studio wall!)
        float penPx = clamp(1.2 + bestT * 2.2, 1.2, 7.5);
        float2 off  = ReShade::PixelSize * penPx;
        float occSum = maxOcc * 0.36;
        occSum += SampleSubjectOccluder(bestUV + float2( off.x,  off.y), bestZ, cutoffZ, skyCutoff, depthScale, propPos, propU, repFloor) * 0.16;
        occSum += SampleSubjectOccluder(bestUV + float2(-off.x,  off.y), bestZ, cutoffZ, skyCutoff, depthScale, propPos, propU, repFloor) * 0.16;
        occSum += SampleSubjectOccluder(bestUV + float2( off.x, -off.y), bestZ, cutoffZ, skyCutoff, depthScale, propPos, propU, repFloor) * 0.16;
        occSum += SampleSubjectOccluder(bestUV + float2(-off.x, -off.y), bestZ, cutoffZ, skyCutoff, depthScale, propPos, propU, repFloor) * 0.16;
        return 1.0 - saturate(occSum);
    }

    // ========================================================================
    //  SHAPE 2 — TRUE 16-BIT (R,G) SDF + ANALYTICAL SMOOTH NORMAL (B,A) ENGINE
    // ========================================================================
    bool IntersectAABB(float3 ro, float3 rd, float3 bMin, float3 bMax, out float tEnter, out float tExit)
    {
        float3 safeRd = float3(
            abs(rd.x) > 1e-6 ? rd.x : (rd.x >= 0.0 ? 1e-6 : -1e-6),
            abs(rd.y) > 1e-6 ? rd.y : (rd.y >= 0.0 ? 1e-6 : -1e-6),
            abs(rd.z) > 1e-6 ? rd.z : (rd.z >= 0.0 ? 1e-6 : -1e-6));
        float3 invD = rcp(safeRd);
        float3 t0 = (bMin - ro) * invD;
        float3 t1 = (bMax - ro) * invD;
        float3 tSmall = min(t0, t1);
        float3 tBig   = max(t0, t1);
        tEnter = max(max(tSmall.x, tSmall.y), tSmall.z);
        tExit  = min(min(tBig.x, tBig.y), tBig.z);
        return (tExit >= max(tEnter, 0.0));
    }

    // Reconstructs exact 16-bit SDF (65,536 levels, zero carry-bit glitches!) from RGBA8 (R, G)
    // using 4 POINT fetches + full float32 interpolation across both Wide (0..3) and Single-Letter (4..15) zones.
    float SampleTextSDF16(float u, float vSlot, int slot)
    {
        float2 slotSize = (slot < 4) ? float2(1024.0, 256.0) : float2(512.0, 512.0);
        float2 pxOrigin = (slot < 4)
            ? float2(float(slot & 1) * 1024.0, float(slot >> 1) * 256.0)
            : float2(float((slot - 4) & 3) * 512.0, 512.0 + float((slot - 4) >> 2) * 512.0);

        float2 p  = float2(clamp(u, 0.002, 0.998), clamp(vSlot, 0.004, 0.996)) * slotSize - 0.5;
        float2 p0 = floor(p);
        float2 f  = p - p0;
        float2 p1 = min(p0 + 1.0, slotSize - 1.0);
        p0 = max(p0, 0.0);

        float  invA = 1.0 / 2048.0;
        float2 uv00 = (pxOrigin + p0 + 0.5) * invA;
        float2 uv10 = (pxOrigin + float2(p1.x, p0.y) + 0.5) * invA;
        float2 uv01 = (pxOrigin + float2(p0.x, p1.y) + 0.5) * invA;
        float2 uv11 = (pxOrigin + p1 + 0.5) * invA;

        float2 rg00 = tex2Dlod(sTextSdfPoint, float4(uv00, 0.0, 0.0)).rg;
        float2 rg10 = tex2Dlod(sTextSdfPoint, float4(uv10, 0.0, 0.0)).rg;
        float2 rg01 = tex2Dlod(sTextSdfPoint, float4(uv01, 0.0, 0.0)).rg;
        float2 rg11 = tex2Dlod(sTextSdfPoint, float4(uv11, 0.0, 0.0)).rg;

        float s00 = (rg00.x * 65280.0 + rg00.y * 255.0) * (1.0 / 65535.0);
        float s10 = (rg10.x * 65280.0 + rg10.y * 255.0) * (1.0 / 65535.0);
        float s01 = (rg01.x * 65280.0 + rg01.y * 255.0) * (1.0 / 65535.0);
        float s11 = (rg11.x * 65280.0 + rg11.y * 255.0) * (1.0 / 65535.0);

        return lerp(lerp(s00, s10, f.x), lerp(s01, s11, f.x), f.y);
    }

    float EvaluateTextSDF(
        float3 q,
        int    slot,
        float  textH,
        float  halfW,
        float  halfDepth,
        float  bevel,
        float  curveRad)
    {
        float lx = q.x;
        float ly = q.y;
        float lz = q.z;

        if (abs(curveRad) > 0.01)
        {
            float s = (curveRad >= 0.0) ? 1.0 : -1.0;
            float R = max((2.0 * halfW) / abs(curveRad), 0.35);
            float dx = q.x;
            float dz = q.z - s * R;
            float ang = atan2(dx, -s * dz);
            lx = ang * R;
            lz = s * (R - length(float2(dx, dz)));
        }

        float slotAspect = (slot < 4) ? 4.0 : 1.0;
        float halfH = textH * 0.49;
        float2 oobVec = max(float2(abs(lx) - halfW, abs(ly) - halfH), 0.0);
        float  oob = length(oobVec);

        float u     = saturate(0.5 + lx / max(slotAspect * textH, 0.1));
        float vSlot = saturate(0.5 - ly / max(textH, 0.05));

        float sdfVal = SampleTextSDF16(u, vSlot, slot);
        // Both Wide (16/256) and Single-Letter (32/512) have exact 2*Spread/SlotH = 0.125 * textH!
        float sd2d = (0.5 - sdfVal) * (0.125 * textH) + oob;

        float effBevel = min(bevel, min(halfDepth * 0.85, textH * 0.055));
        float2 w = float2(sd2d + effBevel, abs(lz) - max(halfDepth - effBevel, 0.0005));
        return min(max(w.x, w.y), 0.0) + length(max(w, 0.0)) - effBevel;
    }

    // 1-Tap Analytical Smooth 3D Normal (reads precomputed float32 2D gradient from BA -> zero fluted ridges!)
    float3 EvaluateTextNormalAnalytical(
        float3 q,
        int    slot,
        float  textH,
        float  halfW,
        float  halfDepth,
        float  bevel,
        float  curveRad)
    {
        float lx = q.x;
        float ly = q.y;
        float lz = q.z;
        float ang = 0.0;
        float sCurve = 1.0;

        if (abs(curveRad) > 0.01)
        {
            sCurve = (curveRad >= 0.0) ? 1.0 : -1.0;
            float R = max((2.0 * halfW) / abs(curveRad), 0.35);
            float dx = q.x;
            float dz = q.z - sCurve * R;
            ang = atan2(dx, -sCurve * dz);
            lx = ang * R;
            lz = sCurve * (R - length(float2(dx, dz)));
        }

        float  slotAspect = (slot < 4) ? 4.0 : 1.0;
        float2 slotSize   = (slot < 4) ? float2(1024.0, 256.0) : float2(512.0, 512.0);
        float2 pxOrigin   = (slot < 4)
            ? float2(float(slot & 1) * 1024.0, float(slot >> 1) * 256.0)
            : float2(float((slot - 4) & 3) * 512.0, 512.0 + float((slot - 4) >> 2) * 512.0);

        float u     = saturate(0.5 + lx / max(slotAspect * textH, 0.1));
        float vSlot = saturate(0.5 - ly / max(textH, 0.05));

        // 1-tap hardware bilinear read of precomputed smooth float32 2D normal (B, A)
        float2 linUV = (pxOrigin + clamp(float2(u, vSlot) * slotSize, float2(0.5, 0.5), slotSize - 0.5)) * (1.0 / 2048.0);
        float2 ba    = tex2Dlod(sTextSdfLinear, float4(linUV, 0.0, 0.0)).ba;
        float2 n2d   = ba * 2.0 - 1.0;
        float  n2Len = length(n2d);
        n2d = (n2Len > 1e-4) ? (n2d / n2Len) : float2(0.0, 1.0);

        float sdfVal   = SampleTextSDF16(u, vSlot, slot);
        float sd2d     = (0.5 - sdfVal) * (0.125 * textH);
        float effBevel = min(bevel, min(halfDepth * 0.85, textH * 0.055));
        float coreZ    = max(halfDepth - effBevel, 0.0005);
        float2 w       = float2(sd2d + effBevel, abs(lz) - coreZ);
        float  signZ   = (lz >= 0.0) ? 1.0 : -1.0;

        float3 nUnwrap;
        if (w.x > 0.0 && w.y > 0.0)
        {
            // Smooth rounded 3D bevel corner: exact analytical blend between 2D wall normal & front/back Z face!
            float2 bn = normalize(w + 1e-6);
            nUnwrap = normalize(float3(n2d * bn.x, signZ * bn.y));
        }
        else if (w.y >= w.x)
        {
            // Flat front or back face
            nUnwrap = float3(0.0, 0.0, signZ);
        }
        else
        {
            // Smooth extruded 3D side wall
            nUnwrap = float3(n2d.x, n2d.y, 0.0);
        }

        // Rotate normal back into curved local space if Cylindrical Arc Wrap is active
        if (abs(curveRad) > 0.01)
        {
            float ca = cos(ang);
            float sa = sin(ang);
            // Tangent direction along +lx is (ca, 0, sCurve*sa); radial +lz is (-sCurve*sa, 0, ca)
            float nx = nUnwrap.x * ca - sCurve * nUnwrap.z * sa;
            float nz = sCurve * nUnwrap.x * sa + nUnwrap.z * ca;
            return normalize(float3(nx, nUnwrap.y, nz));
        }
        return nUnwrap;
    }

    // Real-Time Soft Penumbra Cast Shadow from ALL active 3D Text Props onto Cyclorama Floor/Wall & Other Letters!
    float TraceTextCastShadows(float3 surfPos, float3 lightDir, float maxDist, int propCount)
    {
        float shadow = 1.0;
        float3 roW = surfPos + lightDir * 0.018;

        [loop]
        for (int i = 0; i < propCount; ++i)
        {
            int4 meta = HST_PropMeta[i];
            if (meta.x == 0 || meta.y != 2)
                continue;

            int    flags     = meta.w;
            int    slot      = (flags >> 8) & 15;
            float4 posW      = HST_PropPos[i];
            float4 rgtW      = HST_PropRight[i];
            float4 upW       = HST_PropUp[i];
            float4 fwdW      = HST_PropFwd[i];
            float4 prm0      = HST_PropParams0[i];

            float3 propPos   = posW.xyz;
            float  textH     = max(posW.w, 0.10);
            float3 propR     = normalize(rgtW.xyz + 1e-5);
            float  halfDepth = max(rgtW.w * 0.5, 0.001);
            float3 propU     = normalize(upW.xyz + 1e-5);
            float  halfW     = clamp(upW.w, 0.15, 2.05) * textH;
            float3 propF     = normalize(fwdW.xyz + 1e-5);
            float  bevel     = clamp(fwdW.w, 0.0, 0.15) * textH;
            float  curveRad  = clamp(prm0.w, -3.14, 3.14);

            float3 roL = float3(dot(roW - propPos, propR), dot(roW - propPos, propU), dot(roW - propPos, propF));
            float3 rdL = float3(dot(lightDir, propR), dot(lightDir, propU), dot(lightDir, propF));

            float boxHalfX = halfW + 0.05;
            float zMin = -halfDepth - 0.05;
            float zMax =  halfDepth + 0.05;
            if (abs(curveRad) > 0.01)
            {
                float R = max((2.0 * halfW) / abs(curveRad), 0.35);
                float sag = R * (1.0 - cos(min(abs(curveRad) * 0.5, 3.14159)));
                boxHalfX = min(halfW, R) + halfDepth + 0.06;
                if (curveRad > 0.0) zMax += sag;
                else                zMin -= sag;
            }
            float3 bMin = float3(-boxHalfX, -textH * 0.54 - 0.04, zMin);
            float3 bMax = float3( boxHalfX,  textH * 0.54 + 0.04, zMax);

            float tEnter, tExit;
            if (!IntersectAABB(roL, rdL, bMin, bMax, tEnter, tExit))
                continue;

            float tStart = max(tEnter, 0.005);
            float tEnd   = min(tExit, maxDist - 0.03);
            if (tStart >= tEnd)
                continue;

            float t = tStart;
            float propShad = 1.0;
            [loop]
            for (int step = 0; step < 18; ++step)
            {
                float d = EvaluateTextSDF(roL + rdL * t, slot, textH, halfW, halfDepth, bevel, curveRad);
                if (d < 0.001)
                {
                    propShad = 0.0;
                    break;
                }
                // Soft contact-hardening penumbra: crisp near letter base, soft farther on studio floor/wall
                propShad = min(propShad, saturate(12.0 * d / max(t, 0.04)));
                t += max(d * 0.90, 0.006);
                if (t > tEnd)
                    break;
            }

            shadow = min(shadow, propShad);
            if (shadow <= 0.01)
                break;
        }

        return shadow;
    }

    // ========================================================================
    //  SHARED 20 STUDIO LIGHTS PBR EVALUATION ON 3D STAGE PROPS
    // ========================================================================
    float3 EvaluateStageLighting(
        float2 screenPos, float3 surfPos, float3 surfN, float3 viewDir,
        float3 albedoLin, float roughness, float lightResp,
        float cutoffZ, float skyCutoff, float depthScale,
        float3 propPos, float3 propU, bool repFloor, int propCount)
    {
        if (lightResp <= 0.005 || HST_LightGlobals.y < 0.5)
            return float3(0.0, 0.0, 0.0);

        int count = clamp(HST_MetaInt.w, 0, HST_MAX_LIGHTS);
        if (count <= 0)
            return float3(0.0, 0.0, 0.0);

        float expMult = exp2(clamp(HST_LightGlobals.x, -4.0, 4.0));
        float rough   = clamp(roughness, 0.10, 1.0);
        float a2      = rough * rough * rough * rough;
        float NdotV   = max(dot(surfN, viewDir), 0.001);

        float3 totalLight = float3(0.0, 0.0, 0.0);

        [loop]
        for (int i = 0; i < count; ++i)
        {
            int4 meta = HST_LightMeta[i];
            if (meta.x == 0)
                continue;

            float4 posInt  = HST_LightPosInt[i];
            float  intens  = posInt.w;
            if (intens <= 0.001)
                continue;

            int    lType   = meta.y;
            float4 tgtSize = HST_LightTgtSize[i];
            float4 colKel  = HST_LightColKel[i];
            float4 coneP   = HST_LightCone[i];

            float3 lightCol = SRGBToLinear(saturate(KelvinToRGB(colKel.w) * colKel.rgb)) * intens * expMult;
            float3 L;
            float  dist;
            float  att = 1.0;

            if (lType == 3)
            {
                // Directional / Sun
                L = normalize(tgtSize.xyz + 1e-5);
                dist = 10.0;
                att = 0.85;
            }
            else
            {
                float3 emitter = posInt.xyz;
                if (lType == 4 || lType == 6 || lType == 9)
                {
                    // Tube / Spline / Spiral: closest point along axis segment
                    float3 ab = tgtSize.xyz - posInt.xyz;
                    float  h  = saturate(dot(surfPos - posInt.xyz, ab) / max(dot(ab, ab), 1e-5));
                    emitter = lerp(posInt.xyz, tgtSize.xyz, h);
                }

                float3 diff = emitter - surfPos;
                dist = length(diff);
                L = diff / max(dist, 1e-4);

                float effR = max(tgtSize.w * 0.65, 0.25);
                float invSq = 1.0 / (1.0 + (dist * dist) / (effR * effR + 1.65));
                float rFade = saturate(1.0 - pow(dist / max(coneP.x, 0.2), 4.0));
                att = invSq * rFade * rFade;

                if (lType == 1)
                {
                    // Spotlight cone
                    float3 spotDir = normalize(tgtSize.xyz - posInt.xyz + 1e-5);
                    float  cosTh   = dot(-L, spotDir);
                    float  outerC  = cos(radians(clamp(coneP.y, 4.0, 82.0)));
                    float  innerC  = cos(radians(clamp(coneP.y * (1.0 - coneP.z * 0.85), 2.0, 80.0)));
                    att *= smoothstep(outerC, max(innerC, outerC + 1e-4), cosTh);
                }
                else if (lType == 7 && meta.z == 0)
                {
                    // One-sided Plane Light gating
                    float3 pN = normalize(tgtSize.xyz - posInt.xyz + 1e-5);
                    att *= smoothstep(-0.08, 0.18, dot(-L, pN));
                }
            }

            if (att <= 1e-4)
                continue;

            // Real-time Contact-Hardening Character Silhouette + 3D Text Cast Shadows on Virtual Cyclorama!
            float shadowVis = 1.0;
            if (meta.w != 0 && att > 0.008)
            {
                float rawShad = TraceStageSubjectShadow(screenPos, surfPos, L, dist, cutoffZ, skyCutoff, depthScale, propPos, propU, repFloor);
                rawShad *= TraceTextCastShadows(surfPos, L, dist, propCount);
                float shadStr = saturate(coneP.w);
                shadowVis = lerp(1.0, rawShad, shadStr);
            }

            // Soft matte studio wrap diffuse + gentle satin specular sheen
            float NdotL = saturate((dot(surfN, L) + 0.18) / 1.18);
            float3 H    = normalize(L + viewDir + 1e-5);
            float NdotH = max(dot(surfN, H), 0.0);
            float dTerm = a2 / max(HST_PI * pow(NdotH * NdotH * (a2 - 1.0) + 1.0, 2.0), 1e-4);
            float spec  = min(dTerm * 0.045 * (1.0 - rough * 0.72), 1.5) * NdotL;

            totalLight += lightCol * att * shadowVis * (albedoLin * NdotL * 0.65 + spec);
        }

        return totalLight * lightResp;
    }

    // ========================================================================
    //  DEPTH-OCCLUDED 3D STAGE WIREFRAME GUIDE
    // ========================================================================
    float Segment3DMask(float2 uv, float3 posA, float3 posB, float thickness, float sceneZ)
    {
        float zNear = 0.12;
        if (posA.z <= zNear && posB.z <= zNear)
            return 0.0;
        if (posA.z < zNear)
            posA = lerp(posA, posB, (zNear - posA.z) / max(posB.z - posA.z, 1e-4));
        else if (posB.z < zNear)
            posB = lerp(posB, posA, (zNear - posB.z) / max(posA.z - posB.z, 1e-4));

        float2 uvA = ViewPosToUV(posA);
        float2 uvB = ViewPosToUV(posB);
        float2 asp = float2(BUFFER_ASPECT_RATIO, 1.0);
        float2 pa  = (uv  - uvA) * asp;
        float2 ba  = (uvB - uvA) * asp;
        float  h   = saturate(dot(pa, ba) / max(dot(ba, ba), 1e-6));
        float  d   = length(pa - ba * h);
        float  msk = 1.0 - smoothstep(thickness * 0.5, thickness * 1.4, d);
        if (msk <= 0.001)
            return 0.0;

        float segZ = rcp(max(lerp(rcp(posA.z), rcp(posB.z), h), 1e-5));
        return msk * smoothstep(0.0, 0.015, (sceneZ - segZ) + 0.015);
    }

    // ========================================================================
    //  SHAPE 2 — 3D EXTRUDED TYPOGRAPHY PBR LIGHTING & SELF-SHADOWING
    // ========================================================================
    float3 EvaluateTextPBR(
        float3 hitVP,
        float3 hitVN,
        float3 viewDir,
        float3 albedoLin,
        float  roughness,
        float  metallic,
        float  lightResp,
        int    propCount)
    {
        float3 F0 = lerp(float3(0.04, 0.04, 0.04), albedoLin, metallic);
        float  NdotV = saturate(dot(hitVN, viewDir));
        float3 F_env = F0 + (max(1.0 - roughness, F0) - F0) * pow(1.0 - NdotV, 5.0);

        // Clean studio environment reflection dome (gives Metallic Gold & Chrome instant luxury sheen!)
        float3 R = reflect(-viewDir, hitVN);
        float  skyT = saturate(R.y * 0.5 + 0.5);
        float3 envTop = float3(1.05, 1.02, 0.98);
        float3 envMid = float3(0.26, 0.28, 0.34);
        float3 envBot = float3(0.10, 0.11, 0.14);
        float3 envCol = (skyT > 0.5)
            ? lerp(envMid, envTop, smoothstep(0.5, 0.95, skyT))
            : lerp(envBot, envMid, smoothstep(0.0, 0.5, skyT));
        float strip = pow(saturate(dot(R, normalize(float3(0.35, 0.72, -0.58)))), lerp(64.0, 6.0, roughness));
        envCol += float3(1.15, 1.10, 1.02) * strip * (1.0 - roughness * 0.65);

        float3 outCol = albedoLin * (1.0 - metallic) * lerp(0.52, 0.96, saturate(hitVN.y * 0.5 + 0.5))
                      + envCol * F_env * lerp(0.35, 1.35, metallic);

        if (HST_LightGlobals.y < 0.5 || lightResp <= 0.001)
            return outCol;

        int lightCount = clamp(HST_MetaInt.w, 0, HST_MAX_LIGHTS);
        float masterExp = exp2(clamp(HST_LightGlobals.x, -6.0, 6.0));
        float rough2 = max(roughness * roughness, 0.02);
        float specPow = clamp(2.0 / (rough2 * rough2) - 2.0, 6.0, 220.0);

        [loop]
        for (int i = 0; i < lightCount; ++i)
        {
            int4 lm = HST_LightMeta[i];
            if (lm.x == 0) continue;

            int    lType = lm.y;
            float4 lPosI = HST_LightPosInt[i];
            float4 lTgtS = HST_LightTgtSize[i];
            float4 lColK = HST_LightColKel[i];
            float4 lCone = HST_LightCone[i];

            float intensity = max(lPosI.w, 0.0) * masterExp * lightResp;
            if (intensity <= 1e-4) continue;

            float3 lightCol = SRGBToLinear(lColK.rgb) * KelvinToRGB(lColK.w);
            float3 L;
            float  dist = 10.0;
            float  atten = 1.0;

            if (lType == 3)
            {
                float3 dir = lTgtS.xyz - lPosI.xyz;
                float  dl  = length(dir);
                L = (dl > 1e-4) ? (-dir / dl) : float3(0.0, 0.7, -0.7);
            }
            else
            {
                float3 lP = (lType == 4 || lType == 6) ? (0.5 * (lPosI.xyz + lTgtS.xyz)) : lPosI.xyz;
                float3 toL = lP - hitVP;
                dist = max(length(toL), 0.05);
                L = toL / dist;

                float range = max(lCone.x, 0.5);
                float win = saturate(1.0 - pow(dist / range, 4.0));
                atten = (win * win) / (dist * dist + 0.35);

                if (lType == 1 || lType == 8)
                {
                    float3 spotDir = normalize(lTgtS.xyz - lPosI.xyz + 1e-5);
                    float  cosAng  = dot(-L, spotDir);
                    float  outerC  = cos(radians(clamp(lCone.y, 4.0, 88.0)));
                    float  innerC  = cos(radians(clamp(lCone.y * (1.0 - saturate(lCone.z) * 0.75), 1.0, 87.0)));
                    atten *= smoothstep(outerC, max(innerC, outerC + 0.01), cosAng);
                }
            }

            float NdotL = saturate(dot(hitVN, L));
            if (NdotL <= 1e-4) continue;

            // Real-time self-shadowing & inter-letter cast shadows when light has Cast Shadow ON!
            float shadVis = 1.0;
            if (lm.w != 0 && atten > 0.008)
            {
                float rawSh = TraceTextCastShadows(hitVP + hitVN * 0.012, L, dist, propCount);
                shadVis = lerp(1.0, rawSh, saturate(lCone.w));
            }

            float3 H = normalize(L + viewDir);
            float  NdotH = saturate(dot(hitVN, H));
            float  VdotH = saturate(dot(viewDir, H));
            float3 F = F0 + (1.0 - F0) * pow(1.0 - VdotH, 5.0);
            float  spec = pow(NdotH, specPow) * ((specPow + 2.0) / (8.0 * HST_PI));

            float3 diff = albedoLin * (1.0 - metallic) * (1.0 / HST_PI);
            outCol += (diff + F * spec * 1.4) * lightCol * (intensity * atten * NdotL * shadVis * 2.2);
        }

        return outCol;
    }

    // ========================================================================
    //  SHARED 3D EXTRUDED PROPS / TYPOGRAPHY COMPOSITE HELPER
    // ========================================================================
    float3 Composite3DTextProps(
        float2 uv,
        float3 rayDir,
        float  sceneZ,
        int    propCount,
        int    dbg,
        float3 baseLin,
        out bool dbgOverride,
        out float3 dbgColor)
    {
        dbgOverride = false;
        dbgColor    = float3(0.0, 0.0, 0.0);

        float3 finalLin       = baseLin;
        float  bestTextT      = 1e6;
        float3 bestTextLin    = finalLin;
        float  bestTextAlpha  = 0.0;
        float3 bestTextNormal = float3(0.0, 0.0, -1.0);
        float3 neonHaloAccum  = float3(0.0, 0.0, 0.0);

        float tanHalfFov = tan(radians(clamp(HST_CamParams.x, 10.0, 120.0)) * 0.5);
        float coneK      = tanHalfFov * 2.0 * ReShade::PixelSize.y;

        [loop]
        for (int i = 0; i < propCount; ++i)
        {
            int4 meta = HST_PropMeta[i];
            if (meta.x == 0 || meta.y != 2)
                continue;

            int    styleMode = meta.z; // 0=Editorial Matte, 1=Brushed Metallic, 2=Glowing 3D Neon, 3=Two-Tone Bevel
            int    flags     = meta.w; // bit0=Wireframe, bit1=ReceiveLighting, bit2=DepthOcclude, bits8..11=Slot (0..15)
            int    slot      = (flags >> 8) & 15;
            bool   occDepth  = ((flags & 4) != 0);

            float4 posW  = HST_PropPos[i];
            float4 rgtW  = HST_PropRight[i];
            float4 upW   = HST_PropUp[i];
            float4 fwdW  = HST_PropFwd[i];
            float4 colA  = HST_PropColA[i];
            float4 colB  = HST_PropColB[i];
            float4 prm0  = HST_PropParams0[i];

            float3 propPos   = posW.xyz;
            float  textH     = max(posW.w, 0.10);
            float3 propR     = normalize(rgtW.xyz + 1e-5);
            float  halfDepth = max(rgtW.w * 0.5, 0.001);
            float3 propU     = normalize(upW.xyz + 1e-5);
            float  halfW     = clamp(upW.w, 0.15, 2.05) * textH;
            float3 propF     = normalize(fwdW.xyz + 1e-5);
            float  bevel     = clamp(fwdW.w, 0.0, 0.15) * textH;

            float  roughness = colA.w;
            float  ambLift   = colB.w;
            float  lightResp = ((flags & 2) != 0) ? prm0.x : 0.0;
            float  emissive  = prm0.y;
            float  feather   = max(prm0.z, 0.002);
            float  curveRad  = clamp(prm0.w, -3.14, 3.14);

            // Transform camera ray into 3D Text local space
            float3 roL = float3(
                dot(-propPos, propR),
                dot(-propPos, propU),
                dot(-propPos, propF));
            float3 rdL = float3(
                dot(rayDir, propR),
                dot(rayDir, propU),
                dot(rayDir, propF));

            // Generous halo margin when Neon Glow is active so glow never clips at AABB edges
            float haloPad  = (styleMode == 2 || emissive > 0.05) ? (textH * 0.18) : 0.05;
            float boxHalfX = halfW + haloPad;
            float zMin = -halfDepth - 0.05;
            float zMax =  halfDepth + 0.05;
            if (abs(curveRad) > 0.01)
            {
                float R = max((2.0 * halfW) / abs(curveRad), 0.35);
                float sag = R * (1.0 - cos(min(abs(curveRad) * 0.5, 3.14159)));
                boxHalfX = min(halfW, R) + halfDepth + haloPad;
                if (curveRad > 0.0) zMax += sag;
                else                zMin -= sag;
            }
            float3 bMin = float3(-boxHalfX, -textH * 0.54 - haloPad, zMin);
            float3 bMax = float3( boxHalfX,  textH * 0.54 + haloPad, zMax);

            float tEnter, tExit;
            if (IntersectAABB(roL, rdL, bMin, bMax, tEnter, tExit))
            {
                float tStart = max(tEnter, 0.03);
                float tEnd   = min(tExit, bestTextT);
                if (tStart < tEnd)
                {
                    float t = tStart;
                    float tPrev = tStart;
                    float dPrev = 1.0;
                    float minD = 1e4;
                    float minDT = tStart;
                    float edgeMinRatio = 1e4;
                    float edgeBestT = tStart;
                    bool  hit = false;

                    [loop]
                    for (int step = 0; step < 56; ++step)
                    {
                        float3 q = roL + rdL * t;
                        float  d = EvaluateTextSDF(q, slot, textH, halfW, halfDepth, bevel, curveRad);
                        if (d < minD)
                        {
                            minD = d;
                            minDT = t;
                        }

                        // Sub-pixel silhouette AA tracking (cone-trace grazing misses within 1.15 screen px)
                        float pxRad = max(t * coneK * 1.15, 0.00035);
                        float ratio = d / pxRad;
                        if (ratio < edgeMinRatio)
                        {
                            edgeMinRatio = ratio;
                            edgeBestT = t;
                        }

                        float hitEps = max(0.00022, t * coneK * 0.16);
                        if (d < hitEps)
                        {
                            // 1-step exact Secant ray-surface refinement (eliminates grazing stepping bands!)
                            if (step > 0 && dPrev > d && d < 0.0)
                                t = lerp(tPrev, t, saturate(dPrev / max(dPrev - d, 1e-6)));
                            hit = true;
                            break;
                        }

                        tPrev = t;
                        dPrev = d;
                        t += max(d * 0.82, 0.0012);
                        if (t > tEnd)
                            break;
                    }

                    float3 colBaseLin   = SRGBToLinear(colA.rgb);
                    float3 colAccentLin = SRGBToLinear(colB.rgb);

                    // Soft volumetric Neon outer halo around letters (smooth zero-fade before 0.0625*textH SDF clamp!)
                    if ((styleMode == 2 || emissive > 0.05) && !hit && minD > 0.0 && minD < textH * 0.058)
                    {
                        float haloZ = (rayDir * minDT).z;
                        float haloVis = occDepth ? smoothstep(haloZ - feather, haloZ + feather, sceneZ) : 1.0;
                        float haloWindow = smoothstep(textH * 0.058, textH * 0.002, minD);
                        float haloAmt = exp(-minD / max(textH * 0.020, 0.004)) * haloWindow
                                      * saturate(emissive * 0.55 + (styleMode == 2 ? 0.35 : 0.0));
                        neonHaloAccum += colBaseLin * (haloAmt * 0.65 * haloVis);
                    }

                    // Determine solid hit OR analytical sub-pixel silhouette anti-aliased edge coverage
                    float aaCov = hit ? 1.0 : saturate(1.0 - edgeMinRatio);
                    float evalT = hit ? t : edgeBestT;

                    if (aaCov > 0.01 && evalT < bestTextT)
                    {
                        float3 hitVP = rayDir * evalT;
                        float  occMask = occDepth ? smoothstep(hitVP.z - feather, hitVP.z + feather, sceneZ) : 1.0;
                        float  finalCov = occMask * aaCov;

                        if (finalCov > 0.004)
                        {
                            float3 qHit = roL + rdL * evalT;
                            float3 nL = EvaluateTextNormalAnalytical(qHit, slot, textH, halfW, halfDepth, bevel, curveRad);
                            float3 nV = normalize(propR * nL.x + propU * nL.y + propF * nL.z);
                            if (dot(nV, -rayDir) < 0.0) nV = -nV;

                            float faceMask;
                            if (abs(curveRad) > 0.01)
                            {
                                float s = (curveRad >= 0.0) ? 1.0 : -1.0;
                                float R = max((2.0 * halfW) / abs(curveRad), 0.35);
                                float2 radDir = normalize(float2(qHit.x, qHit.z - s * R) + 1e-5);
                                float radialDot = abs(dot(float2(nL.x, nL.z), radDir));
                                faceMask = smoothstep(0.45, 0.85, radialDot);
                            }
                            else
                            {
                                faceMask = smoothstep(0.45, 0.85, abs(nL.z));
                            }

                            float3 surfAlbedo = colBaseLin;
                            float  metallic   = 0.0;
                            float  effRough   = roughness;
                            float3 emissTerm  = float3(0.0, 0.0, 0.0);

                            if (styleMode == 1) // Brushed Metallic (Gold / Chrome)
                            {
                                metallic = 0.92;
                                effRough = clamp(roughness, 0.06, 0.55);
                                surfAlbedo = lerp(colAccentLin, colBaseLin, lerp(0.55, 1.0, faceMask));
                            }
                            else if (styleMode == 2) // Glowing 3D Neon Sign
                            {
                                surfAlbedo = lerp(colAccentLin, colBaseLin, faceMask);
                                metallic   = lerp(0.55, 0.05, faceMask);
                                effRough   = lerp(0.28, 0.35, faceMask);
                                float glowPow = max(emissive, 0.65);
                                emissTerm  = colBaseLin * (faceMask * glowPow * 1.45 + (1.0 - faceMask) * glowPow * 0.12);
                            }
                            else if (styleMode == 3) // Two-Tone Bevel
                            {
                                surfAlbedo = lerp(colAccentLin, colBaseLin, faceMask);
                                metallic   = lerp(0.28, 0.04, faceMask);
                            }
                            else // 0: Editorial Matte
                            {
                                surfAlbedo = lerp(colBaseLin * 0.82, colBaseLin, faceMask);
                                metallic   = 0.02;
                            }

                            if (styleMode != 2 && emissive > 0.01)
                                emissTerm += colBaseLin * (emissive * 0.85);

                            float3 litText = EvaluateTextPBR(hitVP, nV, -rayDir, surfAlbedo, effRough, metallic, lightResp, propCount)
                                           + surfAlbedo * (ambLift * 0.25)
                                           + emissTerm;

                            // Soft highlight rolloff for bright emissive / studio-lit white text
                            float lum = dot(litText, float3(0.2126, 0.7152, 0.0722));
                            if (lum > 1.0)
                                litText *= (1.0 + (lum - 1.0) / (1.0 + (lum - 1.0) * 1.25)) / max(lum, 1e-5);

                            bestTextT = evalT;
                            bestTextLin = litText;
                            bestTextAlpha = finalCov;
                            bestTextNormal = nV;
                        }
                    }
                }
            }

            // Optional 3D Depth-Occluded Text Guide Wireframe Box
            if (HST_CamParams.w > 0.5 && (flags & 1) != 0)
            {
                float  lt = max(ReShade::PixelSize.y * 1.4, 0.0011);
                float  wMask = 0.0;
                float  hh = textH * 0.5;
                float3 pTL = propPos - propR * halfW + propU * hh + propF * halfDepth;
                float3 pTR = propPos + propR * halfW + propU * hh + propF * halfDepth;
                float3 pBL = propPos - propR * halfW - propU * hh + propF * halfDepth;
                float3 pBR = propPos + propR * halfW - propU * hh + propF * halfDepth;

                wMask = max(wMask, Segment3DMask(uv, pTL, pTR, lt, sceneZ));
                wMask = max(wMask, Segment3DMask(uv, pBL, pBR, lt, sceneZ));
                wMask = max(wMask, Segment3DMask(uv, pTL, pBL, lt, sceneZ));
                wMask = max(wMask, Segment3DMask(uv, pTR, pBR, lt, sceneZ));

                float3 guideCol = SRGBToLinear(float3(0.32, 0.90, 1.00));
                finalLin = lerp(finalLin, guideCol, wMask * 0.78);
            }
        }

        if (bestTextAlpha > 0.001)
        {
            if (dbg == 2)
            {
                dbgOverride = true;
                dbgColor = bestTextNormal * 0.5 + 0.5;
                return finalLin;
            }
            if (dbg == 3)
            {
                dbgOverride = true;
                float dz = saturate(bestTextT / 10.0);
                dbgColor = float3(dz, dz, dz);
                return finalLin;
            }
            finalLin = lerp(finalLin, bestTextLin, bestTextAlpha);
        }

        finalLin += neonHaloAccum;
        return finalLin;
    }

    // ========================================================================
    //  PASS 1: CYCLORAMA / BACKDROP (Runs BEFORE Helesthetic_StudioLight.fx)
    // ========================================================================
    float4 PS_StageComposite(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float3 origSRGB = tex2D(ReShade::BackBuffer, uv).rgb;
        if (HST_Active != 1)
            return float4(origSRGB, 1.0);

        int propCount = clamp(HST_MetaInt.x, 0, HST_MAX_PROPS);
        if (propCount <= 0)
            return float4(origSRGB, 1.0);

        float  rawDepth    = ReShade::GetLinearizedDepth(uv);
        float  cleanDepth  = GetCleanDepth(uv);
        float  hairDepth   = min(rawDepth, cleanDepth);
        float  skyCutoff   = clamp(HST_CamParams.z, 0.50, 0.9999);
        float  depthScale  = max(HST_CamParams.y, 0.01);
        float  sceneZ      = (hairDepth >= skyCutoff) ? 1e5 : max(hairDepth * RESHADE_DEPTH_LINEARIZATION_FAR_PLANE * depthScale, 0.01);

        float3 rayDir      = GetCameraRayDir(uv);
        float3 sceneViewP  = (sceneZ < 1e4) ? ReconstructViewPos(uv, hairDepth) : (rayDir * 100.0);

        float3 origLin     = SRGBToLinear(origSRGB);
        float3 finalLin    = origLin;
        int    dbg         = HST_MetaInt.z;

        int cycIdx = -1;
        [loop]
        for (int i = 0; i < propCount; ++i)
        {
            if (HST_PropMeta[i].x != 0 && HST_PropMeta[i].y <= 1)
            {
                cycIdx = i;
                break;
            }
        }

        float textSceneZ = sceneZ;
        if (cycIdx >= 0)
        {
            int4   meta   = HST_PropMeta[cycIdx];
            float4 posW   = HST_PropPos[cycIdx];
            float4 rgtW   = HST_PropRight[cycIdx];
            float4 upW    = HST_PropUp[cycIdx];
            float4 fwdW   = HST_PropFwd[cycIdx];
            float4 colA   = HST_PropColA[cycIdx];
            float4 colB   = HST_PropColB[cycIdx];
            float4 prm0   = HST_PropParams0[cycIdx];

            int    shapeType = meta.y;
            int    styleMode = meta.z;
            int    flags     = meta.w;

            float3 propPos   = posW.xyz;
            float  stageW    = max(posW.w, 1.0);
            float3 propR     = normalize(rgtW.xyz + 1e-5);
            float  coveRad   = rgtW.w;
            float3 propU     = normalize(upW.xyz + 1e-5);
            float  wallDist  = upW.w;
            float3 propF     = normalize(fwdW.xyz + 1e-5);
            float  cutoffZ   = fwdW.w;

            float  roughness = colA.w;
            float  ambLift   = colB.w;
            float  lightResp = ((flags & 2) != 0) ? prm0.x : 0.0;
            float  gndShad   = ((flags & 4) != 0) ? prm0.y : 0.0;
            float  feather   = max(prm0.z, 0.005);
            float  gndShadR  = max(prm0.w, 0.15);
            bool   repFloor  = ((flags & 8) != 0);

            float depthMask = smoothstep(cutoffZ - feather, cutoffZ + feather, sceneZ);

            float floorMask = 0.0;
            if (repFloor && sceneZ < 1e4)
            {
                float sceneLocalY = dot(sceneViewP - propPos, propU);
                floorMask = 1.0 - smoothstep(-0.015, 0.035 + feather * 0.18, sceneLocalY);
                floorMask *= smoothstep(0.25, 0.55, sceneZ);
            }

            float bgMask = max(depthMask, floorMask);
            if (bgMask > 0.5)
                textSceneZ = 1e5; // Erased room walls/furniture/cutout actors must never punch ghost holes through 3D Text!

            if (dbg == 1)
                return float4(bgMask, bgMask * 0.85, 1.0 - bgMask * 0.7, 1.0);

            if (bgMask > 0.001)
            {
                float3 hitVP, hitVN, hitLP;
                float  hitT;
                IntersectCyclorama(rayDir, propPos, propR, propU, propF, coveRad, wallDist, shapeType, hitVP, hitVN, hitLP, hitT);

                if (dbg == 2)
                    return float4(hitVN * 0.5 + 0.5, 1.0);
                if (dbg == 3)
                {
                    float dz = saturate(hitT / max(wallDist * 3.0, 8.0));
                    return float4(dz, dz, dz, 1.0);
                }

                float3 colBaseLin   = SRGBToLinear(colA.rgb);
                float3 colAccentLin = SRGBToLinear(colB.rgb);

                float3 stageLin;
                if (styleMode == 3)
                {
                    stageLin = colBaseLin;
                }
                else
                {
                    float3 albedo = colBaseLin;
                    if (styleMode == 1)
                    {
                        float gradT = saturate(hitLP.y / max(coveRad * 1.35 + 1.2, 0.5));
                        albedo = lerp(colAccentLin, colBaseLin, smoothstep(0.0, 1.0, gradT));
                    }
                    else if (styleMode == 0)
                    {
                        float coveT = saturate(hitLP.y / max(coveRad * 1.15 + 0.8, 0.4));
                        albedo = lerp(colAccentLin, colBaseLin, lerp(0.55, 1.0, coveT));
                        float radVign = saturate(1.0 - dot(hitLP.xz / max(stageW, 2.0), hitLP.xz / max(stageW, 2.0)) * 0.14);
                        albedo *= lerp(0.86, 1.0, radVign);
                    }

                    float studioBaseShade = (styleMode == 2)
                        ? 1.0
                        : lerp(0.84, 1.04, saturate(hitVN.y * 0.5 + 0.5));

                    float ambientFactor = (lightResp > 0.01 && HST_LightGlobals.y > 0.5 && HST_MetaInt.w > 0)
                        ? clamp(0.72 + ambLift * 0.35, 0.15, 1.35)
                        : 1.0;

                    float3 directLight = EvaluateStageLighting(
                        pos.xy, hitVP, hitVN, -rayDir, albedo, roughness, lightResp,
                        cutoffZ, skyCutoff, depthScale, propPos, propU, repFloor, propCount);
                    stageLin = albedo * studioBaseShade * ambientFactor + directLight;

                    if (gndShad > 0.005)
                    {
                        float3 subjLocal = float3(
                            dot(HST_SubjectPos.xyz - propPos, propR),
                            dot(HST_SubjectPos.xyz - propPos, propU),
                            dot(HST_SubjectPos.xyz - propPos, propF));

                        float2 footDelta = hitLP.xz - subjLocal.xz;
                        float  footDist  = length(footDelta);
                        float  onFloor   = smoothstep(0.45, 0.0, max(hitLP.y, 0.0));
                        float  coreAO    = exp(-(footDist * footDist) / max(gndShadR * gndShadR * 0.14, 0.02));
                        float  softAO    = exp(-(footDist * footDist) / max(gndShadR * gndShadR * 0.85, 0.08));
                        float  shadowAmt = saturate((coreAO * 0.62 + softAO * 0.38) * onFloor * gndShad);
                        stageLin *= (1.0 - shadowAmt * 0.78);
                    }
                }

                finalLin = lerp(origLin, stageLin, bgMask);
            }

            if (HST_CamParams.w > 0.5 && (flags & 1) != 0)
            {
                float  lt = max(ReShade::PixelSize.y * 1.5, 0.0012);
                float  hw = min(stageW * 0.5, 4.5);
                float  zC = max(wallDist - coveRad, 0.05);
                float  wMask = 0.0;

                float3 fL = propPos - propR * hw - propF * 1.5;
                float3 fR = propPos + propR * hw - propF * 1.5;
                float3 cL = propPos - propR * hw + propF * zC;
                float3 cR = propPos + propR * hw + propF * zC;
                float3 wL = propPos - propR * hw + propF * wallDist + propU * max(coveRad, 1.5);
                float3 wR = propPos + propR * hw + propF * wallDist + propU * max(coveRad, 1.5);

                wMask = max(wMask, Segment3DMask(uv, fL, fR, lt, sceneZ));
                wMask = max(wMask, Segment3DMask(uv, cL, cR, lt * 1.25, sceneZ));
                wMask = max(wMask, Segment3DMask(uv, fL, cL, lt, sceneZ));
                wMask = max(wMask, Segment3DMask(uv, fR, cR, lt, sceneZ));
                wMask = max(wMask, Segment3DMask(uv, cL, wL, lt, sceneZ));
                wMask = max(wMask, Segment3DMask(uv, cR, wR, lt, sceneZ));
                wMask = max(wMask, Segment3DMask(uv, wL, wR, lt * 1.15, sceneZ));

                float3 guideCol = SRGBToLinear(float3(0.22, 0.85, 1.00));
                finalLin = lerp(finalLin, guideCol, wMask * 0.72);
            }
        }

        // Safe fallback: if user's custom preset hasn't enabled Helesthetic_Stage3D_Props yet, render 3D Text here
        if (HST_LightGlobals.z < 0.5)
        {
            bool dbgOv; float3 dbgCol;
            finalLin = Composite3DTextProps(uv, rayDir, textSceneZ, propCount, dbg, finalLin, dbgOv, dbgCol);
            if (dbgOv)
                return float4(dbgCol, 1.0);
        }

        return float4(LinearToSRGB(saturate(finalLin)), 1.0);
    }

    // ========================================================================
    //  PASS 2: SOLID 3D EXTRUDED TEXT & PROPS (Runs AFTER Helesthetic_StudioLight.fx!)
    //  100% Solid Opaque, Immune to Darkroom Dimming & Character Re-Lighting!
    // ========================================================================
    float4 PS_StageProps(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float3 origSRGB = tex2D(ReShade::BackBuffer, uv).rgb;
        if (HST_Active != 1)
            return float4(origSRGB, 1.0);

        int propCount = clamp(HST_MetaInt.x, 0, HST_MAX_PROPS);
        if (propCount <= 0)
            return float4(origSRGB, 1.0);

        // Quick check: skip depth/ray work if no active Shape 2 props exist; also locate active Cyclorama
        bool hasProps = false;
        int  cycIdx   = -1;
        [loop]
        for (int i = 0; i < propCount; ++i)
        {
            int4 m = HST_PropMeta[i];
            if (m.x == 0) continue;
            if (m.y == 2) hasProps = true;
            else if (m.y <= 1 && cycIdx < 0) cycIdx = i;
        }
        if (!hasProps)
            return float4(origSRGB, 1.0);

        float  rawDepth   = ReShade::GetLinearizedDepth(uv);
        float  cleanDepth = GetCleanDepth(uv);
        float  hairDepth  = min(rawDepth, cleanDepth);
        float  skyCutoff  = clamp(HST_CamParams.z, 0.50, 0.9999);
        float  depthScale = max(HST_CamParams.y, 0.01);
        float  sceneZ     = (hairDepth >= skyCutoff) ? 1e5 : max(hairDepth * RESHADE_DEPTH_LINEARIZATION_FAR_PLANE * depthScale, 0.01);
        float3 rayDir     = GetCameraRayDir(uv);

        // Synchronize with Cyclorama virtual space: anything already erased by the Cyclorama (walls, furniture,
        // or actors beyond cutoffZ) is now empty virtual studio space and must NOT punch a pink silhouette hole in 3D Text!
        if (cycIdx >= 0 && sceneZ < 1e4)
        {
            float3 cycPos  = HST_PropPos[cycIdx].xyz;
            float3 cycUp   = normalize(HST_PropUp[cycIdx].xyz + 1e-5);
            float  cycCut  = HST_PropFwd[cycIdx].w;
            float  cycFth  = max(HST_PropParams0[cycIdx].z, 0.005);
            bool   cycRepF = ((HST_PropMeta[cycIdx].w & 8) != 0);

            float dMask = smoothstep(cycCut - cycFth, cycCut + cycFth, sceneZ);
            float fMask = 0.0;
            if (cycRepF)
            {
                float3 vpScene = ReconstructViewPos(uv, hairDepth);
                float  locY    = dot(vpScene - cycPos, cycUp);
                fMask = (1.0 - smoothstep(-0.015, 0.035 + cycFth * 0.18, locY)) * smoothstep(0.25, 0.55, sceneZ);
            }
            if (max(dMask, fMask) > 0.5)
                sceneZ = 1e5;
        }

        bool dbgOv; float3 dbgCol;
        float3 finalLin = Composite3DTextProps(uv, rayDir, sceneZ, propCount, HST_MetaInt.z, SRGBToLinear(origSRGB), dbgOv, dbgCol);
        if (dbgOv)
            return float4(dbgCol, 1.0);

        return float4(LinearToSRGB(saturate(finalLin)), 1.0);
    }

    // ========================================================================
    //  TECHNIQUES (2-Pass Clean Studio Pipeline)
    // ========================================================================
    technique Helesthetic_Stage3D <
        ui_label = "Helesthetic Stage 3D — Backdrop v1.2.1 (Before StudioLight)";
        ui_tooltip = "v1.2.1 - Virtual Cyclorama & Studio Backdrop Pass with Real-Time Character + 3D Text Soft Cast Shadows. Place right BEFORE Helesthetic_StudioLight.fx.";
    >
    {
        pass StageComposite
        {
            VertexShader = PostProcessVS;
            PixelShader  = PS_StageComposite;
        }
    }

    technique Helesthetic_Stage3D_Props <
        ui_label = "Helesthetic Stage 3D — Solid 3D Text & Props v1.2.1 (After StudioLight)";
        ui_tooltip = "v1.2.1 - 100% Solid 16-bit Smooth 3D Extruded Typography & Per-Letter 3D Props Pass (Synced to Cyclorama Virtual Space, Analytical Normals & Self-Shadows). Place right AFTER Helesthetic_StudioLight.fx!";
    >
    {
        pass StageProps
        {
            VertexShader = PostProcessVS;
            PixelShader  = PS_StageProps;
        }
    }
}
