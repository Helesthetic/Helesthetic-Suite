// ============================================================================
//  Helesthetic_StudioLight.fx  (v1.8.3)
//  @version 1.8.3
//  Pure Plugin-Driven 8-Light Studio Lighting, Contact-Hardening Shadows,
//  and V-Ray Style Tube / Ring / 3D Curved Spline Lights + Visible 3D Neon
//  for FFXIV GPose — 100% Controlled by HelestheticStudio Dalamud Plugin
//
//  Notes:
//    - Zero ReShade UI sliders! All Lights, Material/Skin SSS, Shadows,
//      Darkroom, Debug Views, and Presets are configured in-game via /hstudio.
//    - v1.3.0: Added Type 4 (Tube LED Bar), Type 5 (Ring Light), Type 6
//      (3D Curved Spline Light: Arch / S-Curve / Halo Loop), PBR linear/curved
//      specular reflections, curve-sampled progressive shadows, and Visible
//      Depth-Occluded 3D Neon Emission.
//    - Outside GPose (or when plugin is paused/offline), all passes immediately
//      passthrough the original game frame with zero visual/FPS impact.
//    - Optional compile-time preprocessor for shadow buffer resolution:
//      HELESTHETIC_STUDIO_SHADOW_SCALE: 0 = Full Res, 1 = Half Res (Default), 2 = Quarter Res
// ============================================================================

#include "ReShade.fxh"

#ifndef HELESTHETIC_STUDIO_SHADOW_SCALE
    // 0 = Full Res (Ultra GPose Screenshot), 1 = Half Res (Balanced - Default), 2 = Quarter Res (Fast Setup)
    #define HELESTHETIC_STUDIO_SHADOW_SCALE 1
#endif

#if HELESTHETIC_STUDIO_SHADOW_SCALE == 0
    #define HSL_SHAD_W BUFFER_WIDTH
    #define HSL_SHAD_H BUFFER_HEIGHT
#elif HELESTHETIC_STUDIO_SHADOW_SCALE == 2
    #define HSL_SHAD_W (BUFFER_WIDTH  / 4)
    #define HSL_SHAD_H (BUFFER_HEIGHT / 4)
#else
    #define HSL_SHAD_W (BUFFER_WIDTH  / 2)
    #define HSL_SHAD_H (BUFFER_HEIGHT / 2)
#endif

#ifndef RESHADE_DEPTH_LINEARIZATION_FAR_PLANE
    #define RESHADE_DEPTH_LINEARIZATION_FAR_PLANE 1000.0
#endif

#define HSL_PI         3.14159265359
#define HSL_MAX_STEPS  48
#define HSL_MAX_LIGHTS 20

// ============================================================================
//  HIDDEN BRIDGE UNIFORMS (100% Driven by HelestheticStudioBridge v1.2.0)
// ============================================================================
uniform int    HSB_Active           < hidden = true; > = 0; // 1 = Active GPose, 0/2 = Passthrough
uniform float  HSB_FOV              < hidden = true; > = 55.0;
uniform float  HSB_DepthScale       < hidden = true; > = 0.1;
uniform float  HSB_SceneDimming     < hidden = true; > = 0.45;
uniform float  HSB_BackdropDimming  < hidden = true; > = 0.25;
uniform float  HSB_BackdropStart    < hidden = true; > = 1.5;
uniform float  HSB_BackdropRange    < hidden = true; > = 4.0;
uniform float  HSB_AnchorDepth      < hidden = true; > = 3.5;
uniform float  HSB_StateHash        < hidden = true; > = 0.0;
uniform float  HSB_ShowGizmos       < hidden = true; > = 0.0;
uniform float  HSB_MasterExposureEV < hidden = true; > = 0.0;
uniform int    HSB_SelectedLight    < hidden = true; > = 0;
uniform int    HSB_LightCount       < hidden = true; > = 0;

// Packed Material, Shadow Engine & Debug uniforms
uniform float4 HSB_Mat0    < hidden = true; > = float4(0.45, 0.48, 0.22, 0.80);  // Specular, Roughness, WrapDiffuse, BacklightOcc
uniform float4 HSB_Mat1    < hidden = true; > = float4(0.28, 0.95, 0.32, 0.16);  // SkinSSSStrength, SkinSSSColor.rgb
uniform float4 HSB_Mat2    < hidden = true; > = float4(0.65, 1.40, 2.00, 0.00);  // HighlightRolloff, NormalSmoothRadius, NormalEdgePreserve, 0
uniform int4   HSB_ShadInt < hidden = true; > = int4(1, 32, 18, 0);              // EnableProg, MaxAccumFrames, ShadowSteps, DebugView
uniform float4 HSB_Shad0   < hidden = true; > = float4(1.00, 1.60, 0.16, 0.022); // PenumbraScale, MaxDist, Thickness, Bias
uniform float4 HSB_Shad1   < hidden = true; > = float4(0.92, 1.50, 0.985, 0.50); // ShadowStrength, BlurRadius, SkyCutoff, SplitPos

// Packed 8-Light Uniform Arrays (uploaded via set_uniform_value_* with array_index 0..7)
uniform float4 HSB_PosInt[HSL_MAX_LIGHTS]  < hidden = true; >; // xyz = viewPos, w = intensity
uniform float4 HSB_TgtSize[HSL_MAX_LIGHTS] < hidden = true; >; // xyz = viewTarget, w = emitterSize
uniform float4 HSB_ColKelv[HSL_MAX_LIGHTS] < hidden = true; >; // rgb = gelTint, w = kelvin
uniform float4 HSB_Params[HSL_MAX_LIGHTS]  < hidden = true; >; // x = range, y = spotAngle, z = spotSoftness
uniform float4 HSB_ShadCfg[HSL_MAX_LIGHTS] < hidden = true; >; // x = shadowStrength, y = shadowSoftness, z = wrapSoftness
uniform int4   HSB_Flags[HSL_MAX_LIGHTS]   < hidden = true; >; // x = enabled, y = type, z = gobo/slot, w = castShadow
uniform float4 HSB_IesLUT[32]              < hidden = true; >; // 4 IES slots x 8 float4 (32 polar samples each, 0..180 deg)
uniform float4 HSB_StageMask0              < hidden = true; > = float4(0.0, 100.0, 0.05, 0.0); // active, cutoffZ, feather, replaceFloor
uniform float4 HSB_StageFloorPos           < hidden = true; > = float4(0.0, 0.0, 3.0, 0.0);    // viewPos.xyz, 0
uniform float4 HSB_StageFloorUp            < hidden = true; > = float4(0.0, 1.0, 0.0, 0.0);    // viewUp.xyz, 0
uniform int    HSB_HasGBuffer              < hidden = true; > = 0;                             // Engine v2.0 Phase 3: 1 = HS_GBUF_RT0..2 bound
uniform float4 HSB_CamRight                < hidden = true; > = float4(1.0, 0.0, 0.0, 0.0);    // World->View Camera Right.xyz, w = valid
uniform float4 HSB_CamUp                   < hidden = true; > = float4(0.0, 1.0, 0.0, 0.0);    // World->View Camera Up.xyz
uniform float4 HSB_CamFwd                  < hidden = true; > = float4(0.0, 0.0, 1.0, 0.0);    // World->View Camera Forward.xyz

namespace HelestheticStudioLight
{
    uniform uint FrameCount < source = "framecount"; >;

    // Engine v2.0 Phase 3A: Optional FFXIV G-Buffer semantic textures (bound by HelestheticStudioBridge v1.6.2+)
    texture TexHSGBuf0 : HS_GBUF_RT0;
    texture TexHSGBuf1 : HS_GBUF_RT1;
    texture TexHSGBuf2 : HS_GBUF_RT2;

    sampler sHSGBuf0 { Texture = TexHSGBuf0; AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sHSGBuf1 { Texture = TexHSGBuf1; AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sHSGBuf2 { Texture = TexHSGBuf2; AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };

    // ========================================================================
    //  TEXTURES & SAMPLERS (Dual RGBA16F for 8 Independent Progressive Shadows)
    // ========================================================================
    texture TexNormalRaw { Width = BUFFER_WIDTH; Height = BUFFER_HEIGHT; Format = RGBA16F; };
    texture TexNormalH   { Width = BUFFER_WIDTH; Height = BUFFER_HEIGHT; Format = RGBA16F; };
    texture TexNormalV   { Width = BUFFER_WIDTH; Height = BUFFER_HEIGHT; Format = RGBA16F; };

    sampler sNormalRaw { Texture = TexNormalRaw; AddressU = CLAMP; AddressV = CLAMP; };
    sampler sNormalH   { Texture = TexNormalH;   AddressU = CLAMP; AddressV = CLAMP; };
    sampler sNormalV   { Texture = TexNormalV;   AddressU = CLAMP; AddressV = CLAMP; };

    // A = Lights 0..3 (RGBA), B = Lights 4..7 (RGBA)
    texture TexShadowRawA     { Width = HSL_SHAD_W; Height = HSL_SHAD_H; Format = RGBA16F; };
    texture TexShadowRawB     { Width = HSL_SHAD_W; Height = HSL_SHAD_H; Format = RGBA16F; };
    texture TexShadowAccumA   { Width = HSL_SHAD_W; Height = HSL_SHAD_H; Format = RGBA16F; };
    texture TexShadowAccumB   { Width = HSL_SHAD_W; Height = HSL_SHAD_H; Format = RGBA16F; };
    texture TexShadowHistA    { Width = HSL_SHAD_W; Height = HSL_SHAD_H; Format = RGBA16F; };
    texture TexShadowHistB    { Width = HSL_SHAD_W; Height = HSL_SHAD_H; Format = RGBA16F; };
    texture TexShadowMetaCur  { Width = HSL_SHAD_W; Height = HSL_SHAD_H; Format = RGBA32F; };
    texture TexShadowMetaHist { Width = HSL_SHAD_W; Height = HSL_SHAD_H; Format = RGBA32F; };
    texture TexShadowHA       { Width = HSL_SHAD_W; Height = HSL_SHAD_H; Format = RGBA16F; };
    texture TexShadowHB       { Width = HSL_SHAD_W; Height = HSL_SHAD_H; Format = RGBA16F; };
    texture TexShadowVA       { Width = HSL_SHAD_W; Height = HSL_SHAD_H; Format = RGBA16F; };
    texture TexShadowVB       { Width = HSL_SHAD_W; Height = HSL_SHAD_H; Format = RGBA16F; };

    sampler sShadowRawA     { Texture = TexShadowRawA;     AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sShadowRawB     { Texture = TexShadowRawB;     AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sShadowAccumA   { Texture = TexShadowAccumA;   AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sShadowAccumB   { Texture = TexShadowAccumB;   AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sShadowHistA    { Texture = TexShadowHistA;    AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sShadowHistB    { Texture = TexShadowHistB;    AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sShadowMetaCur  { Texture = TexShadowMetaCur;  AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sShadowMetaHist { Texture = TexShadowMetaHist; AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sShadowHA       { Texture = TexShadowHA;       AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sShadowHB       { Texture = TexShadowHB;       AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sShadowVA       { Texture = TexShadowVA;       AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };
    sampler sShadowVB       { Texture = TexShadowVB;       AddressU = CLAMP; AddressV = CLAMP; MagFilter = POINT; MinFilter = POINT; MipFilter = POINT; };

    // ========================================================================
    //  UNPACKED BRIDGE PARAMETER ACCESSORS
    // ========================================================================
    float  GetFOV()              { return clamp(HSB_FOV, 10.0, 140.0); }
    float  GetDepthScale()       { return max(HSB_DepthScale, 0.005); }

    float  GetSpecularStrength()   { return HSB_Mat0.x; }
    float  GetSurfaceRoughness()   { return HSB_Mat0.y; }
    float  GetWrapDiffuse()        { return HSB_Mat0.z; }
    float  GetBacklightOcclusion() { return HSB_Mat0.w; }
    float  GetSkinSSSStrength()    { return HSB_Mat1.x; }
    float3 GetSkinSSSColor()       { return HSB_Mat1.yzw; }
    float  GetHighlightRolloff()   { return HSB_Mat2.x; }
    float  GetNormalSmoothRadius() { return HSB_Mat2.y; }
    float  GetNormalEdgePreserve() { return HSB_Mat2.z; }

    bool   GetEnableProgShadows()  { return (HSB_ShadInt.x != 0); }
    int    GetMaxAccumFrames()     { return clamp(HSB_ShadInt.y, 1, 64); }
    int    GetShadowSteps()        { return clamp(HSB_ShadInt.z, 4, HSL_MAX_STEPS); }
    int    GetDebugView()          { return HSB_ShadInt.w; }
    float  GetPenumbraScale()      { return HSB_Shad0.x; }
    float  GetShadowMaxDistance()  { return HSB_Shad0.y; }
    float  GetShadowThickness()    { return HSB_Shad0.z; }
    float  GetShadowBias()         { return HSB_Shad0.w; }
    float  GetShadowStrength()     { return HSB_Shad1.x; }
    float  GetShadowBlurRadius()   { return HSB_Shad1.y; }
    float  GetSkyCutoff()          { return HSB_Shad1.z; }
    float  GetSplitPosition()      { return HSB_Shad1.w; }

    struct ResolvedLight
    {
        bool   enabled;
        int    type;           // 0=Softbox, 1=Spot, 2=Point, 3=Sun, 4=Tube, 5=Ring, 6=Spline, 7=Plane, 8=IES
        int    gobo;           // Spot Gobo / Spline Shape / Plane Two-Sided / IES Slot (0..3)
        int    shadowSlot;     // -1 = No Shadow, 0..7 = Dynamic Shadow Channel
        float3 viewPos;
        float3 viewTarget;
        float3 colorTint;
        float  kelvin;
        float  intensity;
        float  size;
        float  range;
        float  spotAngle;      // Spot cone angle / Spline along-chord / Plane roll
        float  spotSoftness;   // Spot cone softness / Spline bend radius
        float  visibleGlow;    // Visible 3D neon emission intensity (0 = invisible studio light)
        float  shadowStrength;
        float  shadowSoftness;
        float  wrapSoftness;
        float  extraParam;     // Ring tube thickness / Spline bend roll angle / Plane height
    };

    ResolvedLight ResolveLight(int idx)
    {
        ResolvedLight r;
        int4   fl = HSB_Flags[idx];
        float4 pi = HSB_PosInt[idx];
        float4 ts = HSB_TgtSize[idx];
        float4 ck = HSB_ColKelv[idx];
        float4 pr = HSB_Params[idx];
        float4 sc = HSB_ShadCfg[idx];

        r.enabled        = (fl.x != 0);
        r.type           = fl.y;
        r.gobo           = fl.z;
        r.shadowSlot     = fl.w;
        r.viewPos        = pi.xyz;
        r.intensity      = pi.w;
        r.viewTarget     = ts.xyz;
        r.size           = ts.w;
        r.colorTint      = ck.rgb;
        r.kelvin         = ck.w;
        r.range          = pr.x;
        r.spotAngle      = pr.y;
        r.spotSoftness   = pr.z;
        r.visibleGlow    = max(pr.w, 0.0);
        r.shadowStrength = saturate(sc.x);
        r.shadowSoftness = clamp(sc.y, 0.0, 2.0);
        r.wrapSoftness   = saturate(sc.z);
        r.extraParam     = sc.w;
        return r;
    }

    // ========================================================================
    //  COLOR, KELVIN & MATH HELPERS
    // ========================================================================
    float Luma(float3 c)
    {
        return dot(c, float3(0.2126, 0.7152, 0.0722));
    }

    float3 SRGBToLinear(float3 c)
    {
        c = max(c, 0.0);
        return lerp(c / 12.92, pow((c + 0.055) / 1.055, 2.4), step(0.04045, c));
    }

    float3 LinearToSRGB(float3 c)
    {
        c = max(c, 0.0);
        return lerp(c * 12.92, 1.055 * pow(c, 1.0 / 2.4) - 0.055, step(0.0031308, c));
    }

    float3 KelvinToRGB(float kelvin)
    {
        float temp = clamp(kelvin, 1500.0, 12000.0) * 0.01;
        float r, g, b;

        if (temp <= 66.0)
        {
            r = 1.0;
            g = saturate(0.390081578769 * log(max(temp, 1.0)) - 0.631841443788);
        }
        else
        {
            r = saturate(1.29293618606 * pow(max(temp - 60.0, 0.01), -0.1332047592));
            g = saturate(1.12989086089 * pow(max(temp - 60.0, 0.01), -0.0755148492));
        }

        if (temp >= 66.0)
            b = 1.0;
        else if (temp <= 19.0)
            b = 0.0;
        else
            b = saturate(0.54320678911 * log(max(temp - 10.0, 1.0)) - 1.19625408914);

        float3 col = float3(r, g, b);
        return col / max(Luma(col), 0.35);
    }

    float IGN(float2 p)
    {
        float3 m = float3(0.06711056, 0.00583715, 52.9829189);
        return frac(m.z * frac(dot(p, m.xy)));
    }

    float3 GetViewPos(float2 uv, float linearDepth)
    {
        float z = max(linearDepth * RESHADE_DEPTH_LINEARIZATION_FAR_PLANE * GetDepthScale(), 0.01);
        float tanHalfFov = tan(radians(GetFOV()) * 0.5);
        float2 ndc = uv * 2.0 - 1.0;
        float2 xy = float2(ndc.x * BUFFER_ASPECT_RATIO, -ndc.y) * tanHalfFov * z;
        return float3(xy, z);
    }

    float2 ViewPosToUV(float3 viewPos)
    {
        float tanHalfFov = tan(radians(GetFOV()) * 0.5);
        float z = max(viewPos.z, 0.001);
        float2 ndc;
        ndc.x =  viewPos.x / (BUFFER_ASPECT_RATIO * tanHalfFov * z);
        ndc.y = -viewPos.y / (tanHalfFov * z);
        return ndc * 0.5 + 0.5;
    }

    float3 GetCameraRayDir(float2 uv)
    {
        float tanHalfFov = tan(radians(GetFOV()) * 0.5);
        float2 ndc = uv * 2.0 - 1.0;
        return normalize(float3(ndc.x * BUFFER_ASPECT_RATIO * tanHalfFov, -ndc.y * tanHalfFov, 1.0));
    }

    // ========================================================================
    //  TUBE / RING / 3D CURVED SPLINE GEOMETRY HELPERS (V-RAY STYLE)
    // ========================================================================
    void BuildChordBasis(float3 dir, out float3 u, out float3 v)
    {
        float3 refUp = (abs(dir.y) < 0.95) ? float3(0.0, 1.0, 0.0) : float3(1.0, 0.0, 0.0);
        u = normalize(cross(refUp, dir));
        v = cross(dir, u);
    }

    float3 ReconstructSplineMid(ResolvedLight Lgt)
    {
        float3 p0 = Lgt.viewPos;
        float3 p2 = Lgt.viewTarget;
        float3 chord = p2 - p0;
        float cLen = length(chord);
        float3 dir = (cLen > 1e-4) ? (chord / cLen) : float3(1.0, 0.0, 0.0);
        float3 u, v;
        BuildChordBasis(dir, u, v);
        float along = Lgt.spotAngle;
        float bendR = Lgt.spotSoftness;
        float bendA = Lgt.extraParam;
        return 0.5 * (p0 + p2) + dir * along + (u * cos(bendA) + v * sin(bendA)) * bendR;
    }

    float3 EvalSplinePoint(float3 p0, float3 p1, float3 p2, int shapeMode, float t)
    {
        if (shapeMode == 1)
        {
            // S-Curve Wave (symmetric inflected cubic Bezier)
            float3 mid = 0.5 * (p0 + p2);
            float3 bendVec = p1 - mid;
            float3 c1 = lerp(p0, p2, 0.25) + bendVec * 1.15;
            float3 c2 = lerp(p0, p2, 0.75) - bendVec * 1.15;
            float omt = 1.0 - t;
            float omt2 = omt * omt;
            float t2 = t * t;
            return (omt2 * omt) * p0 + (3.0 * omt2 * t) * c1 + (3.0 * omt * t2) * c2 + (t2 * t) * p2;
        }
        if (shapeMode == 2)
        {
            // Closed 3D Halo Loop / Oval
            float3 ctr = 0.5 * (p0 + p2);
            float3 majorAx = 0.5 * (p2 - p0);
            float3 minorAx = p1 - ctr;
            float ang = t * (2.0 * HSL_PI);
            return ctr + majorAx * cos(ang) + minorAx * sin(ang);
        }
        // Default 0: Smooth Arch (Quadratic Bezier P0 -> P1 -> P2)
        float omt = 1.0 - t;
        return (omt * omt) * p0 + (2.0 * omt * t) * p1 + (t * t) * p2;
    }

    float3 ClosestPointOnSeg(float3 p, float3 segA, float3 segB)
    {
        float3 ab = segB - segA;
        float denom = dot(ab, ab);
        float t = (denom > 1e-6) ? saturate(dot(p - segA, ab) / denom) : 0.0;
        return segA + ab * t;
    }

    float3 ClosestPointOnSegToRay(
        float3 rayOrig, float3 rayDir, float3 segA, float3 segB, out float tRay, out float distSq)
    {
        float3 v  = segB - segA;
        float3 w0 = rayOrig - segA;
        float  b  = dot(rayDir, v);
        float  c  = dot(v, v);
        float  d  = dot(rayDir, w0);
        float  e  = dot(v, w0);
        float  denom = c - b * b;

        float s = (denom > 1e-6) ? saturate((e - b * d) / denom) : saturate(e / max(c, 1e-6));
        tRay = max(b * s - d, 0.0);
        s = saturate((b * tRay + e) / max(c, 1e-6));
        tRay = max(b * s - d, 0.0);

        float3 segPt = segA + v * s;
        float3 rayPt = rayOrig + rayDir * tRay;
        float3 delta = rayPt - segPt;
        distSq = dot(delta, delta);
        return segPt;
    }

    float3 ClosestPointOnRing(float3 p, float3 center, float3 ringN, float radius)
    {
        float3 rel = p - center;
        float3 inPlane = rel - ringN * dot(rel, ringN);
        float len = length(inPlane);
        if (len < 1e-4)
        {
            float3 u, v;
            BuildChordBasis(ringN, u, v);
            return center + u * radius;
        }
        return center + (inPlane / len) * radius;
    }

    // Exact 2D closest point on normalized first-quadrant ellipse (k*cos(t), sin(t)), 0 <= k <= 1
    // Solves monotone f(t) = (1-k^2)*sin(t)*cos(t) + k*u0*sin(t) - v0*cos(t) = 0 with safeguarded Newton.
    void SolveUnitEllipse2D(float k, float u0, float v0, out float outCos, out float outSin)
    {
        float k2 = k * k;
        float ku = k * u0;
        if (ku <= 1e-6)
        {
            float denom = max(1.0 - k2, 1e-6);
            if (v0 < denom)
            {
                outSin = v0 / denom;
                outCos = sqrt(max(1.0 - outSin * outSin, 0.0));
                return;
            }
            outCos = 0.0;
            outSin = 1.0;
            return;
        }
        if (v0 <= 1e-6)
        {
            outCos = 1.0;
            outSin = 0.0;
            return;
        }

        float lo = 0.0;
        float hi = 1.57079633;
        float t  = atan2(v0, max(ku, 1e-6));
        float ecc = 1.0 - k2;

        [loop]
        for (int iter = 0; iter < 9; ++iter)
        {
            float st = sin(t);
            float ct = cos(t);
            float f  = ecc * st * ct + ku * st - v0 * ct;
            if (abs(f) >= 1e-6)
            {
                if (f < 0.0) lo = t;
                else         hi = t;
                float fp = ecc * (ct * ct - st * st) + ku * ct + v0 * st;
                float tn = (fp > 1e-6) ? (t - f / fp) : (0.5 * (lo + hi));
                t = (tn > lo && tn < hi) ? tn : (0.5 * (lo + hi));
            }
        }
        outCos = cos(t);
        outSin = sin(t);
    }

    // Exact 3D ray-to-ellipse closest point via orthogonal projection onto the plane perpendicular to rayDir.
    // Handles Ring Light (3D circle) and Closed Halo Loop (3D ellipse) identically from 0 deg head-on to 90 deg edge-on
    // with ZERO hourglass pinch, ZERO horizontal bulging, and ZERO edge-on discontinuity.
    void ClosestPointOnEllipse3DToRay(
        float3 rayDir,
        float3 ctr,
        float3 axA,
        float3 axB,
        out float outDist2,
        out float outHitZ)
    {
        outDist2 = 1e12;
        outHitZ  = 1e6;

        float3 e1, e2;
        BuildChordBasis(rayDir, e1, e2);

        float2 c2 = float2(dot(ctr, e1), dot(ctr, e2));
        float2 a2 = float2(dot(axA, e1), dot(axA, e2));
        float2 b2 = float2(dot(axB, e1), dot(axB, e2));

        // Diagonalize projected 2D ellipse into orthogonal principal axes u2, v2
        float ab   = dot(a2, b2);
        float aabb = dot(a2, a2) - dot(b2, b2);
        float alpha = (abs(ab) + abs(aabb) > 1e-9) ? (0.5 * atan2(2.0 * ab, aabb)) : 0.0;
        float ca = cos(alpha);
        float sa = sin(alpha);

        float2 u2 = a2 * ca + b2 * sa;
        float2 v2 = -a2 * sa + b2 * ca;
        float3 U3 = axA * ca + axB * sa;
        float3 V3 = -axA * sa + axB * ca;

        float ru = length(u2);
        float rv = length(v2);
        if (ru > rv)
        {
            float2 tmp2 = u2; u2 = v2; v2 = tmp2;
            float3 tmp3 = U3; U3 = V3; V3 = tmp3;
            float  tmpr = ru; ru = rv; rv = tmpr;
        }

        if (rv < 1e-5)
        {
            float tRay = max(dot(ctr, rayDir), 0.0);
            float hz   = rayDir.z * tRay;
            if (hz > 0.08)
            {
                float3 d = rayDir * tRay - ctr;
                outDist2 = dot(d, d);
                outHitZ  = hz;
            }
            return;
        }

        float2 v2Hat = v2 / rv;
        float2 u2Hat = float2(-v2Hat.y, v2Hat.x);
        if (dot(u2, u2Hat) < 0.0)
            u2Hat = -u2Hat;

        float px = -dot(c2, u2Hat);
        float py = -dot(c2, v2Hat);
        float k  = saturate(ru / rv);

        float ct, st;
        SolveUnitEllipse2D(k, abs(px) / rv, abs(py) / rv, ct, st);

        float sinT = (py < 0.0) ? -st : st;
        float cosT;
        if (k < 1e-4 || abs(px) < 1e-5)
            cosT = (dot(U3, rayDir) >= 0.0) ? -ct : ct; // Edge-on / centered: pick frontmost side of ring
        else
            cosT = (px < 0.0) ? -ct : ct;

        float3 ellPt = ctr + U3 * cosT + V3 * sinT;
        float  tRay  = max(dot(ellPt, rayDir), 0.0);
        float  hz    = rayDir.z * tRay;
        if (hz > 0.08)
        {
            float3 delta = rayDir * tRay - ellPt;
            outDist2 = dot(delta, delta);
            outHitZ  = hz;
        }
    }

    float ComputeNeonHaloReach(float tubeR, bool isPlane)
    {
        float bodyR     = isPlane ? 0.0 : tubeR;
        float haloScale = min(tubeR, 0.14) + max(tubeR - 0.14, 0.0) * 0.25;
        float haloEnd   = max(haloScale * 9.0, 0.55);
        return bodyR + haloEnd;
    }

    // ========================================================================
    //  TYPE 9: O(1) ANALYTICAL 3D SPIRAL / HELIX / DOUBLE HELIX / VORTEX
    // ========================================================================
    void UnpackSpiralExtra(float extraParam, out float outTubeR, out float outWorldPhase)
    {
        float raw = max(extraParam, 0.0);
        float bin = floor(raw);
        float f   = raw - bin;
        outTubeR      = clamp((f > 0.005) ? f : 0.04, 0.012, 0.30);
        outWorldPhase = bin * (2.0 * HSL_PI / 4096.0);
    }

    float3 EvalHelixPoint(
        float3 p0, float3 axis, float H, float3 u, float3 v,
        float R0, float taper, float omega, float phase, float s)
    {
        float r = R0 * lerp(1.0, taper, s);
        float a = omega * s + phase;
        return p0 + axis * (s * H) + (u * cos(a) + v * sin(a)) * r;
    }

    float3 EvalHelixTangent(
        float3 axis, float H, float3 u, float3 v,
        float R0, float taper, float omega, float phase, float s)
    {
        float r  = R0 * lerp(1.0, taper, s);
        float dr = R0 * (taper - 1.0);
        float a  = omega * s + phase;
        float ca = cos(a);
        float sa = sin(a);
        return axis * H + u * (dr * ca - r * omega * sa) + v * (dr * sa + r * omega * ca);
    }

    float3 EvalHelixAccel(
        float3 u, float3 v,
        float R0, float taper, float omega, float phase, float s)
    {
        float r  = R0 * lerp(1.0, taper, s);
        float dr = R0 * (taper - 1.0);
        float a  = omega * s + phase;
        float ca = cos(a);
        float sa = sin(a);
        float w2 = omega * omega;
        return u * (-2.0 * dr * omega * sa - r * w2 * ca) + v * (2.0 * dr * omega * ca - r * w2 * sa);
    }

    // O(1) C1-continuous normal-guided smooth emitter lookup on 3D helix
    // Uses zero-boundary windowed inverse-distance blending across adjacent turns so there is
    // ZERO Voronoi diagonal seam or hard switch across skin/arms/chest at any zoom/FOV!
    float3 ClosestPointOnHelixToPoint(
        float3 p, float3 surfN, float3 p0, float3 p1, float R0, float taper, float turns, int styleMode, float worldPhase)
    {
        float3 av = p1 - p0;
        float  H  = max(length(av), 0.10);
        float3 axis = av / H;
        float3 u, v;
        BuildChordBasis(axis, u, v);

        float3 rel     = p - p0;
        float  sHit    = saturate(dot(rel, axis) / H);
        float  rLocal  = max(R0 * lerp(1.0, taper, sHit), 0.08);
        float3 relRad  = rel - axis * dot(rel, axis);
        float  radDist = length(relRad);

        // Smoothly bias azimuth toward surface normal when inside the spiral cylinder
        float3 nRad    = surfN - axis * dot(surfN, axis);
        float  nLen    = length(nRad);
        float3 nDir    = (nLen > 1e-4) ? (nRad / nLen) : u;
        float  insideW = smoothstep(rLocal * 1.15, rLocal * 0.15, radDist);
        float3 guideR  = relRad + nDir * (insideW * rLocal * 0.95);
        float  theta   = atan2(dot(guideR, v), dot(guideR, u));
        float  omega   = 2.0 * HSL_PI * turns;

        float turnPitch = H / max(turns, 0.5);
        float softR2    = max(turnPitch * 0.48, 0.22);
        softR2 *= softR2;

        float3 sumPt = float3(0.0, 0.0, 0.0);
        float  sumW  = 0.0;
        int strands  = (styleMode == 1) ? 2 : 1;

        [loop]
        for (int st = 0; st < strands; ++st)
        {
            float phase  = worldPhase + ((st == 1) ? HSL_PI : 0.0);
            float kFloat = (omega * sHit + phase - theta) / (2.0 * HSL_PI);
            float kCtr   = floor(kFloat + 0.5);

            [loop]
            for (int dk = -1; dk <= 1; ++dk)
            {
                float kCand = kCtr + float(dk);
                // Smooth window hits exactly 0.0 at |kCand - kFloat| = 1.5 -> ZERO floor() boundary pop!
                float winW  = smoothstep(1.50, 0.35, abs(kCand - kFloat));
                float s     = saturate((theta - phase + 2.0 * HSL_PI * kCand) / max(omega, 1e-4));
                float3 hp   = EvalHelixPoint(p0, axis, H, u, v, R0, taper, omega, phase, s);
                float3 d    = hp - p;
                float  d2   = dot(d, d);
                float  face = lerp(1.0, 0.30 + 0.70 * saturate(dot(normalize(d + 1e-5), surfN)), insideW);
                float  invD = rcp(d2 + softR2);
                float  w    = winW * invD * invD * face;

                sumPt += hp * w;
                sumW  += w;
            }
        }

        if (sumW > 1e-6)
            return sumPt / sumW;
        return EvalHelixPoint(p0, axis, H, u, v, R0, taper, omega, worldPhase, sHit);
    }

    // O(1) depth-aware closest point on 3D helix to camera ray using Damped Full-Newton (with 2nd-order curvature P''(s)!)
    // Eliminates elbow starburst/caustic streaks completely (error ~1e-5 right across tangent silhouettes!).
    void ClosestPointOnHelixToRay(
        float3 rayDir, float sceneZ, float occMargin,
        float3 p0, float3 p1, float R0, float taper, float turns, int styleMode, float worldPhase,
        out float outDist2, out float outHitZ)
    {
        outDist2 = 1e12;
        outHitZ  = 1e6;

        float3 av = p1 - p0;
        float  H  = max(length(av), 0.10);
        float3 axis = av / H;
        float3 u, v;
        BuildChordBasis(axis, u, v);
        float omega = 2.0 * HSL_PI * turns;

        float3 o = -p0;
        float oX = dot(o, u);
        float oY = dot(o, v);
        float oZ = dot(o, axis);
        float dX = dot(rayDir, u);
        float dY = dot(rayDir, v);
        float dZ = dot(rayDir, axis);

        // Exact cone/cylinder surface intersection: (oX+t*dX)^2 + (oY+t*dY)^2 = (R0 + dr*(oZ+t*dZ))^2
        float dr = R0 * (taper - 1.0) / H;
        float rO = R0 + dr * oZ;
        float rD = dr * dZ;
        float qa = dX * dX + dY * dY - rD * rD;
        float qb = oX * dX + oY * dY - rO * rD;
        float qc = oX * oX + oY * oY - rO * rO;

        float tMid = -(oX * dX + oY * dY) / max(dX * dX + dY * dY, 1e-6);
        float disc = qb * qb - qa * qc;

        float tCand[3] = { -1.0, -1.0, tMid };
        if (disc > 0.0 && abs(qa) > 1e-5)
        {
            float sd = sqrt(disc);
            float t1 = (-qb - sd) / qa;
            float t2 = (-qb + sd) / qa;
            tCand[0] = min(t1, t2);
            tCand[1] = max(t1, t2);
        }

        float visDist2 = 1e12;
        float visHitZ  = 1e6;
        float anyDist2 = 1e12;
        float anyHitZ  = 1e6;

        int strands = (styleMode == 1) ? 2 : 1;
        float maxStep = 0.25 / max(turns, 0.5);

        [loop]
        for (int st = 0; st < strands; ++st)
        {
            float phase = worldPhase + ((st == 1) ? HSL_PI : 0.0);
            [loop]
            for (int ci = 0; ci < 3; ++ci)
            {
                float tH = tCand[ci];
                if (tH <= 0.02)
                    continue;
                float sHit  = saturate((oZ + tH * dZ) / H);
                float theta = atan2(oY + tH * dY, oX + tH * dX);
                float kCtr  = floor((omega * sHit + phase - theta) / (2.0 * HSL_PI) + 0.5);

                [loop]
                for (int dk = -1; dk <= 1; ++dk)
                {
                    float s = saturate((theta - phase + 2.0 * HSL_PI * (kCtr + float(dk))) / max(omega, 1e-4));
                    float3 hp = EvalHelixPoint(p0, axis, H, u, v, R0, taper, omega, phase, s);
                    float  tR = max(dot(hp, rayDir), 0.0);
                    float3 q  = hp - rayDir * tR;
                    float  curD2 = dot(q, q);

                    [loop]
                    for (int it = 0; it < 5; ++it)
                    {
                        float3 tg   = EvalHelixTangent(axis, H, u, v, R0, taper, omega, phase, s);
                        float3 acc  = EvalHelixAccel(u, v, R0, taper, omega, phase, s);
                        float3 tgp  = tg  - rayDir * dot(tg,  rayDir);
                        float3 accp = acc - rayDir * dot(acc, rayDir);

                        float g1   = dot(q, tgp);
                        float t2n  = dot(tgp, tgp);
                        float qa2  = dot(q, accp);
                        float g2   = t2n + qa2;
                        float hess = (g2 > 1e-4) ? g2 : (t2n + abs(qa2) + 1e-4);
                        float ds   = clamp(-g1 / hess, -maxStep, maxStep);

                        float  sTry  = saturate(s + ds);
                        float3 hp2   = EvalHelixPoint(p0, axis, H, u, v, R0, taper, omega, phase, sTry);
                        float  tR2   = max(dot(hp2, rayDir), 0.0);
                        float3 q2    = hp2 - rayDir * tR2;
                        float  d2Try = dot(q2, q2);

                        if (d2Try < curD2)
                        {
                            s = sTry; hp = hp2; tR = tR2; q = q2; curD2 = d2Try;
                        }
                        else
                        {
                            // Damped fallback prevents any overshoot/oscillation at tangent elbows
                            sTry  = saturate(s + ds * 0.35);
                            hp2   = EvalHelixPoint(p0, axis, H, u, v, R0, taper, omega, phase, sTry);
                            tR2   = max(dot(hp2, rayDir), 0.0);
                            q2    = hp2 - rayDir * tR2;
                            d2Try = dot(q2, q2);
                            if (d2Try < curD2)
                            {
                                s = sTry; hp = hp2; tR = tR2; q = q2; curD2 = d2Try;
                            }
                        }
                    }

                    float hz = rayDir.z * tR;
                    if (hz > 0.08)
                    {
                        if (curD2 < anyDist2)
                        {
                            anyDist2 = curD2;
                            anyHitZ  = hz;
                        }
                        if (hz <= sceneZ + occMargin && curD2 < visDist2)
                        {
                            visDist2 = curD2;
                            visHitZ  = hz;
                        }
                    }
                }
            }
        }

        if (visDist2 < 1e11)
        {
            outDist2 = visDist2;
            outHitZ  = visHitZ;
        }
        else
        {
            outDist2 = anyDist2;
            outHitZ  = anyHitZ;
        }
    }

    // Plane Light (Type 7) oriented rectangle helpers
    void BuildPlaneBasis(float3 planeN, float rollDeg, out float3 u, out float3 v)
    {
        float3 u0, v0;
        BuildChordBasis(planeN, u0, v0);
        float r = radians(rollDeg);
        float cr = cos(r);
        float sr = sin(r);
        u = u0 * cr + v0 * sr;
        v = -u0 * sr + v0 * cr;
    }

    float3 ClosestPointOnRect(float3 p, float3 planeC, float3 u, float3 v, float halfW, float halfH)
    {
        float3 rel = p - planeC;
        float lx = clamp(dot(rel, u), -halfW, halfW);
        float ly = clamp(dot(rel, v), -halfH, halfH);
        return planeC + u * lx + v * ly;
    }

    // IES Photometric Light (Type 8) polar LUT lookup (4 slots x 32 samples over 0..180 deg)
    float GetIesSample(int slot, int k)
    {
        int s = clamp(slot, 0, 3);
        int idx = clamp(k, 0, 31);
        float4 v = HSB_IesLUT[s * 8 + (idx / 4)];
        int sub = idx - (idx / 4) * 4;
        if (sub == 0) return v.x;
        if (sub == 1) return v.y;
        if (sub == 2) return v.z;
        return v.w;
    }

    float SampleIesProfile(int slot, float cosTheta)
    {
        float theta = acos(clamp(cosTheta, -1.0, 1.0)); // 0 (aim axis) .. PI (back)
        float fIdx  = saturate(theta / HSL_PI) * 31.0;
        int   i0    = int(floor(fIdx));
        int   i1    = min(i0 + 1, 31);
        float fracI = fIdx - float(i0);
        float v0    = GetIesSample(slot, i0);
        float v1    = GetIesSample(slot, i1);
        return saturate(lerp(v0, v1, fracI));
    }

    float GetResolutionScale()
    {
        return clamp(float(BUFFER_HEIGHT) / 1080.0, 1.0, 4.0);
    }

    float GetFovScale()
    {
        return tan(radians(GetFOV()) * 0.5) / 0.26794919; // normalized to 30 deg ref FOV
    }

    float GetEffectiveProjDist(float viewZ)
    {
        return max(viewZ * GetFovScale(), 0.15);
    }

    float GetPixelWorldSize(float viewZ)
    {
        return max(viewZ * tan(radians(GetFOV()) * 0.5) * 2.0 * ReShade::PixelSize.y, 1e-5);
    }

    // 5-tap exact median filter: seals 1-pixel FFXIV alpha-dithered hair depth holes with ZERO blur on solid surfaces
    float Median5(float a, float b, float c, float d, float e)
    {
        float t;
        t = min(a, b); b = max(a, b); a = t;
        t = min(c, d); d = max(c, d); c = t;
        a = max(a, c);
        b = min(b, d);
        t = min(a, b); b = max(a, b); a = t;
        return clamp(e, a, b);
    }

    float GetCleanDepth(float2 uv)
    {
        float2 px = ReShade::PixelSize;
        float dC = ReShade::GetLinearizedDepth(uv);
        float dL = ReShade::GetLinearizedDepth(uv + float2(-px.x, 0.0));
        float dR = ReShade::GetLinearizedDepth(uv + float2( px.x, 0.0));
        float dU = ReShade::GetLinearizedDepth(uv + float2( 0.0, -px.y));
        float dD = ReShade::GetLinearizedDepth(uv + float2( 0.0,  px.y));
        return Median5(dL, dR, dU, dD, dC);
    }

    // Engine v2.0 Phase 3B: Decode FFXIV World-Space G-Buffer Normal (RT0) -> Shader View Space
    bool TrySampleGBufferViewNormal(float2 uv, out float3 outViewN)
    {
        outViewN = float3(0.0, 0.0, -1.0);
        if (HSB_HasGBuffer == 0 || HSB_CamRight.w < 0.5)
            return false;

        float3 raw = tex2Dlod(sHSGBuf0, float4(uv, 0, 0)).rgb;
        if (dot(raw, raw) < 1e-4)
            return false;

        float3 wN = raw * 2.0 - 1.0;
        float len2 = dot(wN, wN);
        if (len2 < 1e-4)
            return false;

        wN *= rsqrt(len2);
        outViewN = normalize(float3(
            dot(wN, HSB_CamRight.xyz),
            dot(wN, HSB_CamUp.xyz),
            dot(wN, HSB_CamFwd.xyz)) + 1e-6);
        return true;
    }

    float3 ReconstructNormal(float2 uv, float centerDepth, float3 centerPos)
    {
        // Use Median5-sealed depth so FFXIV dithered hair cards don't produce checkerboard cliff normals!
        float2 px = ReShade::PixelSize;
        float dL = GetCleanDepth(uv + float2(-px.x, 0.0));
        float dR = GetCleanDepth(uv + float2( px.x, 0.0));
        float dU = GetCleanDepth(uv + float2( 0.0, -px.y));
        float dD = GetCleanDepth(uv + float2( 0.0,  px.y));

        float diffL = abs(dL - centerDepth);
        float diffR = abs(dR - centerDepth);
        float diffU = abs(dU - centerDepth);
        float diffD = abs(dD - centerDepth);

        float3 dPdx = (diffL < diffR)
            ? (centerPos - GetViewPos(uv + float2(-px.x, 0.0), dL))
            : (GetViewPos(uv + float2(px.x, 0.0), dR) - centerPos);

        float3 dPdy = (diffU < diffD)
            ? (GetViewPos(uv + float2(0.0, -px.y), dU) - centerPos)
            : (centerPos - GetViewPos(uv + float2(0.0, px.y), dD));

        float3 c = cross(dPdy * 1000.0, dPdx * 1000.0);
        float  cLen2 = dot(c, c);
        float3 viewDir = normalize(-centerPos);
        float3 n = (cLen2 > 1e-12) ? (c * rsqrt(cLen2)) : viewDir;
        if (dot(n, viewDir) < 0.0)
            n = -n;

        // Only soften true isolated 1-pixel strands where BOTH sides jump (never one-sided edges, avoiding outlines!)
        float pixelDepthUnit = max(centerDepth * tan(radians(GetFOV()) * 0.5) * 2.0 * ReShade::PixelSize.y, 1e-7);
        float thinSlope  = max(min(diffL, diffR), min(diffU, diffD)) / pixelDepthUnit;
        float thinFactor = smoothstep(3.5, 12.0, thinSlope);

        n = normalize(lerp(n, viewDir, thinFactor * 0.65));
        return n;
    }

    // ========================================================================
    //  PROGRESSIVE CONTACT-HARDENING AREA-LIGHT SHADOW TRACE (v2.0)
    //  - 4-Step Micro-Contact Detail Pass (0.5cm..9.5cm, zero peter-panning)
    //  - Main Quadratic Raymarch + 3-Step Binary Search Hit Refinement
    //  - Smooth Screen-Edge Fade & Adaptive Grazing Slope Bias
    // ========================================================================
    float ComputeScreenEdgeFade(float2 uv)
    {
        float2 edgeDist = min(uv, 1.0 - uv);
        return smoothstep(0.0, 0.035, min(edgeDist.x, edgeDist.y));
    }

    float TraceScreenSpaceShadow(
        float3 viewPos,
        float3 normal,
        ResolvedLight Lgt,
        float rayJitter,
        float2 diskSample)
    {
        float effStrength = saturate(GetShadowStrength() * Lgt.shadowStrength);
        if (effStrength <= 0.001)
            return 1.0;

        float3 toLight;
        float maxDist = GetShadowMaxDistance();
        float depthScale = GetDepthScale();
        bool  enableProg = GetEnableProgShadows();
        float perLightPenumbra = Lgt.shadowSoftness * GetPenumbraScale();

        if (Lgt.type == 3)
        {
            float3 baseDir = normalize(Lgt.viewTarget + 1e-5);
            if (enableProg && perLightPenumbra > 0.002)
            {
                float3 upRef     = (abs(baseDir.y) > 0.95) ? float3(1.0, 0.0, 0.0) : float3(0.0, 1.0, 0.0);
                float3 tangent   = normalize(cross(upRef, baseDir));
                float3 bitangent = cross(baseDir, tangent);
                float angSpread  = clamp(Lgt.size * 0.085 * perLightPenumbra, 0.0, 0.38);
                baseDir = normalize(baseDir + (tangent * diskSample.x + bitangent * diskSample.y) * angSpread);
            }
            toLight = baseDir;
        }
        else
        {
            float3 emitterPos = Lgt.viewPos;

            if (Lgt.type == 4)
            {
                // Tube Light: closest point + stochastic sampling along the full LED bar
                float3 closePt = ClosestPointOnSeg(viewPos, Lgt.viewPos, Lgt.viewTarget);
                if (enableProg && perLightPenumbra > 0.002)
                {
                    float uSeg = saturate(diskSample.x * 0.5 + 0.5);
                    float3 segRand = lerp(Lgt.viewPos, Lgt.viewTarget, uSeg);
                    emitterPos = lerp(closePt, segRand, saturate(0.45 + 0.50 * perLightPenumbra));
                    float3 toC = normalize(emitterPos - viewPos + 1e-5);
                    float3 uT, vT;
                    BuildChordBasis(toC, uT, vT);
                    emitterPos += (uT * diskSample.y) * (max(Lgt.size, 0.03) * 0.85 * perLightPenumbra);
                }
                else
                {
                    emitterPos = closePt;
                }
            }
            else if (Lgt.type == 5)
            {
                // Ring Light: stochastic points around the 360° ring circumference
                float3 ringN = normalize(Lgt.viewTarget - Lgt.viewPos + 1e-5);
                float ringR  = max(Lgt.size, 0.12);
                if (enableProg && perLightPenumbra > 0.002)
                {
                    float3 uR, vR;
                    BuildChordBasis(ringN, uR, vR);
                    float ang = atan2(diskSample.y, diskSample.x);
                    float3 ringRand = Lgt.viewPos + (uR * cos(ang) + vR * sin(ang)) * ringR;
                    float3 closePt  = ClosestPointOnRing(viewPos, Lgt.viewPos, ringN, ringR);
                    emitterPos = lerp(closePt, ringRand, saturate(0.55 + 0.45 * perLightPenumbra));
                }
                else
                {
                    emitterPos = ClosestPointOnRing(viewPos, Lgt.viewPos, ringN, ringR);
                }
            }
            else if (Lgt.type == 6)
            {
                // 3D Curved Spline Light: sample along the Bezier / S-Curve / Halo Loop
                float3 p0 = Lgt.viewPos;
                float3 p2 = Lgt.viewTarget;
                float3 p1 = ReconstructSplineMid(Lgt);
                float uCurve = saturate(diskSample.x * 0.5 + 0.5);
                if (enableProg && perLightPenumbra > 0.002)
                {
                    emitterPos = EvalSplinePoint(p0, p1, p2, Lgt.gobo, uCurve);
                }
                else
                {
                    emitterPos = EvalSplinePoint(p0, p1, p2, Lgt.gobo, 0.5);
                }
            }
            else if (Lgt.type == 7)
            {
                // V-Ray Plane Light: stochastic uniform area sampling across the 3D rectangle!
                float3 planeN = normalize(Lgt.viewTarget - Lgt.viewPos + 1e-5);
                float  halfW  = max(Lgt.size * 0.5, 0.06);
                float  halfH  = max((Lgt.extraParam > 0.02 ? Lgt.extraParam : Lgt.size) * 0.5, 0.06);
                float3 uP, vP;
                BuildPlaneBasis(planeN, Lgt.spotAngle, uP, vP);
                float3 closePt = ClosestPointOnRect(viewPos, Lgt.viewPos, uP, vP, halfW, halfH);
                if (enableProg && perLightPenumbra > 0.002)
                {
                    float3 rectRand = Lgt.viewPos + uP * (diskSample.x * halfW) + vP * (diskSample.y * halfH);
                    emitterPos = lerp(closePt, rectRand, saturate(0.50 + 0.45 * perLightPenumbra));
                }
                else
                {
                    emitterPos = closePt;
                }
            }
            else if (Lgt.type == 9)
            {
                // Type 9: 3D Spiral / Helix Neon Light — C1-continuous blended emitter + local penumbra disk
                // (zero Voronoi diagonal shadow seam at any zoom/FOV!)
                float R0    = clamp(Lgt.size, 0.08, 3.5);
                float turns = clamp(Lgt.spotAngle, 0.5, 8.0);
                float taper = clamp(Lgt.spotSoftness, 0.05, 2.5);
                float tubeR, worldPhase;
                UnpackSpiralExtra(Lgt.extraParam, tubeR, worldPhase);
                float3 smoothPt = ClosestPointOnHelixToPoint(viewPos, normal, Lgt.viewPos, Lgt.viewTarget, R0, taper, turns, Lgt.gobo, worldPhase);
                if (enableProg && perLightPenumbra > 0.002)
                {
                    float3 toC = normalize(smoothPt - viewPos + 1e-5);
                    float3 uT, vT;
                    BuildChordBasis(toC, uT, vT);
                    float jitR = clamp(max(tubeR * 2.2, 0.08), 0.06, 0.35) * perLightPenumbra;
                    emitterPos = smoothPt + (uT * diskSample.x + vT * diskSample.y) * jitR;
                }
                else
                {
                    emitterPos = smoothPt;
                }
            }
            else if (enableProg && perLightPenumbra > 0.002)
            {
                float3 toCenter  = normalize(Lgt.viewPos - viewPos + 1e-5);
                float3 upRef     = (abs(toCenter.y) > 0.95) ? float3(1.0, 0.0, 0.0) : float3(0.0, 1.0, 0.0);
                float3 tangent   = normalize(cross(upRef, toCenter));
                float3 bitangent = cross(toCenter, tangent);

                float typeMult = (Lgt.type == 0) ? 0.55 : ((Lgt.type == 1) ? 0.28 : 0.22);
                float emitterR = Lgt.size * typeMult * perLightPenumbra;
                emitterPos += (tangent * diskSample.x + bitangent * diskSample.y) * emitterR;
            }

            float3 diff = emitterPos - viewPos;
            float dist  = length(diff);
            toLight = diff / max(dist, 1e-4);
            maxDist = min(maxDist, dist);
        }

        if (dot(normal, toLight) < -0.82)
            return 1.0;

        float NdotL_ray    = saturate(dot(normal, toLight));
        float grazingScale = lerp(2.6, 1.0, smoothstep(0.0, 0.42, NdotL_ray));
        float baseBias     = GetShadowBias();
        float baseThick    = GetShadowThickness();
        float pxWorld      = GetPixelWorldSize(viewPos.z);
        float occlusion    = 0.0;

        // --------------------------------------------------------------------
        //  STAGE A: 4-Step Ultra-Tight Micro-Contact Pass (0.5cm .. 9.5cm)
        //  Pins fine shadows directly to nose, eyes, hair bangs, collars & fingers
        // --------------------------------------------------------------------
        float microMaxDist = min(maxDist, 0.095);
        if (microMaxDist > 0.012 && NdotL_ray > 0.04)
        {
            float  microThick  = clamp(baseThick * 0.34, 0.014, 0.075);
            float  microPxOff  = min(pxWorld * 0.65 * grazingScale, 0.010);
            float  microPxBias = min(pxWorld * 0.85 * grazingScale, microThick * 0.30);
            float3 microOrigin = viewPos + normal * (baseBias * 0.28 * max(viewPos.z * 0.07, 0.08) * grazingScale + microPxOff);
            float  microBias   = max((0.0018 + baseBias * 0.08) * lerp(1.8, 1.0, smoothstep(0.0, 0.40, NdotL_ray)), microPxBias);

            [unroll]
            for (int m = 0; m < 4; ++m)
            {
                float mu = (float(m) + rayJitter) * 0.25;
                float mt = microMaxDist * lerp(mu, mu * mu, 0.55);
                float3 mPos = microOrigin + toLight * mt;
                float2 mUV  = ViewPosToUV(mPos);

                if (mPos.z > 0.05 && all(mUV >= 0.0) && all(mUV <= 1.0))
                {
                    float mSceneZ = ReShade::GetLinearizedDepth(mUV) * RESHADE_DEPTH_LINEARIZATION_FAR_PLANE * depthScale;
                    float mDeltaZ = mPos.z - mSceneZ;
                    float mLocalB = microBias + mt * 0.018;

                    if (mDeltaZ > mLocalB && mDeltaZ < microThick)
                    {
                        float eIn  = smoothstep(mLocalB, mLocalB * 2.2 + 0.0025, mDeltaZ);
                        float eOut = 1.0 - smoothstep(microThick * 0.55, microThick, mDeltaZ);
                        float eFad = ComputeScreenEdgeFade(mUV);
                        occlusion  = max(occlusion, eIn * eOut * eFad);
                    }
                }
            }
        }

        // --------------------------------------------------------------------
        //  STAGE B: Main Quadratic Raymarch + 3-Step Binary Search Refinement
        // --------------------------------------------------------------------
        if (occlusion < 0.99)
        {
            float  mainPxOff   = min(pxWorld * 1.10 * grazingScale, 0.024);
            float  mainPxBias  = min(pxWorld * 1.25 * grazingScale, baseThick * 0.32);
            float3 rayOrigin   = viewPos + normal * (baseBias * max(viewPos.z * 0.10, 0.16) * grazingScale + mainPxOff);
            int    steps       = GetShadowSteps();
            float  invSteps    = rcp(float(max(steps, 1)));
            float  softFactor  = clamp(Lgt.size * 0.20 * max(Lgt.shadowSoftness, 0.15), 0.03, 0.55);
            float  prevT       = 0.0;

            [loop]
            for (int i = 0; i < HSL_MAX_STEPS; ++i)
            {
                if (i >= steps)
                    break;

                float u = (float(i) + rayJitter) * invSteps;
                float t = maxDist * lerp(u, u * u, 0.72);
                float3 samplePos = rayOrigin + toLight * t;

                if (samplePos.z <= 0.05)
                    break;

                float2 sampleUV = ViewPosToUV(samplePos);
                if (any(sampleUV < 0.0) || any(sampleUV > 1.0))
                    break;

                float sceneDepthLinear = ReShade::GetLinearizedDepth(sampleUV);
                float sceneZ = sceneDepthLinear * RESHADE_DEPTH_LINEARIZATION_FAR_PLANE * depthScale;
                float deltaZ = samplePos.z - sceneZ;

                float nearMask   = smoothstep(0.0, 0.22, t);
                float localBias  = max((lerp(0.0042, 0.0078, nearMask) + t * 0.012) * lerp(1.75, 1.0, smoothstep(0.0, 0.38, NdotL_ray)), mainPxBias);
                float localThick = lerp(baseThick * 0.42, baseThick * (1.0 + t * softFactor), nearMask);

                if (deltaZ > localBias && deltaZ < localThick)
                {
                    // 3-Step Binary Search Refinement between [prevT .. t] for razor-clean thin-object contacts
                    float tLo = prevT;
                    float tHi = t;
                    float bestDeltaZ = deltaZ;
                    float bestT      = t;
                    float2 bestUV    = sampleUV;

                    [unroll]
                    for (int b = 0; b < 3; ++b)
                    {
                        float tMid = 0.5 * (tLo + tHi);
                        float3 midPos = rayOrigin + toLight * tMid;
                        float2 midUV  = ViewPosToUV(midPos);
                        bool inBounds = (midPos.z > 0.05) && all(midUV >= 0.0) && all(midUV <= 1.0);
                        float midZ    = inBounds ? (ReShade::GetLinearizedDepth(midUV) * RESHADE_DEPTH_LINEARIZATION_FAR_PLANE * depthScale) : (midPos.z + 10.0);
                        float midDZ   = midPos.z - midZ;
                        float midNear = smoothstep(0.0, 0.22, tMid);
                        float midBias = max((lerp(0.0042, 0.0078, midNear) + tMid * 0.012) * lerp(1.75, 1.0, smoothstep(0.0, 0.38, NdotL_ray)), mainPxBias);
                        float midThk  = lerp(baseThick * 0.42, baseThick * (1.0 + tMid * softFactor), midNear);

                        if (midDZ > midBias && midDZ < midThk)
                        {
                            tHi = tMid;
                            bestDeltaZ = midDZ;
                            bestT      = tMid;
                            bestUV     = midUV;
                        }
                        else
                        {
                            tLo = tMid;
                        }
                    }

                    float bNear  = smoothstep(0.0, 0.22, bestT);
                    float bBias  = max((lerp(0.0042, 0.0078, bNear) + bestT * 0.012) * lerp(1.75, 1.0, smoothstep(0.0, 0.38, NdotL_ray)), mainPxBias);
                    float bThick = lerp(baseThick * 0.42, baseThick * (1.0 + bestT * softFactor), bNear);

                    float enterSpan = lerp(0.0035, 0.009, bNear);
                    float enterFade = smoothstep(bBias, bBias * 2.0 + enterSpan, bestDeltaZ);
                    float exitFade  = 1.0 - smoothstep(bThick * 0.54, bThick, bestDeltaZ);
                    float distFade  = 1.0 - smoothstep(maxDist * 0.65, maxDist, bestT);
                    float edgeFade  = ComputeScreenEdgeFade(bestUV);
                    occlusion = max(occlusion, enterFade * exitFade * distFade * edgeFade);
                    if (occlusion >= 0.99)
                        break;
                }

                prevT = t;
            }
        }

        return saturate(1.0 - occlusion * effStrength);
    }

    // ========================================================================
    //  STUDIO LIGHT EVALUATION (Softbox / Spotlight / Point / Directional + SSS)
    // ========================================================================
    float EvaluateGobo(float3 lightToPixel, float3 spotDir, int goboType, float coneCos)
    {
        if (goboType == 0)
            return 1.0;

        float3 upRef = (abs(spotDir.y) > 0.95) ? float3(1.0, 0.0, 0.0) : float3(0.0, 1.0, 0.0);
        float3 right = normalize(cross(upRef, spotDir));
        float3 up    = cross(spotDir, right);

        float projZ = max(dot(lightToPixel, spotDir), 1e-4);
        float2 p = float2(dot(lightToPixel, right), dot(lightToPixel, up)) / projZ;

        if (goboType == 1)
            return smoothstep(-0.2, 0.25, sin(p.y * 28.0));
        if (goboType == 2)
            return smoothstep(-0.2, 0.25, sin(p.x * 28.0));
        if (goboType == 3)
        {
            float r = length(p);
            float maxR = sqrt(max(1.0 - coneCos * coneCos, 1e-4)) / max(coneCos, 1e-4);
            float rn = r / max(maxR, 1e-4);
            return smoothstep(0.25, 0.45, rn) * (1.0 - smoothstep(0.75, 0.98, rn));
        }
        return 1.0;
    }

    float3 EvaluateStudioLight(
        float3 viewPos,
        float3 normal,
        float3 viewDir,
        float3 pseudoAlbedo,
        float  skinAffinity,
        float  pixelRoughness,
        float  pixelSpecMult,
        float  normalVar,
        float  hairEdgeFactor,
        ResolvedLight Lgt,
        float  shadowVis)
    {
        if (!Lgt.enabled || Lgt.intensity <= 0.001)
            return float3(0.0, 0.0, 0.0);

        float3 lightColor = SRGBToLinear(KelvinToRGB(Lgt.kelvin) * Lgt.colorTint);

        float3 L;
        float attenuation = 1.0;
        float dist = 1.0;
        float3 R = reflect(-viewDir, normal);
        float3 specL = float3(0.0, 0.0, -1.0);
        bool   customSpec = false;
        float  customRadius = 0.08;
        float  areaWrapBoost = 0.0;

        if (Lgt.type == 3)
        {
            L = normalize(Lgt.viewTarget + 1e-5);
        }
        else if (Lgt.type == 4)
        {
            // Type 4: 3D Tube / LED Bar Light (Segment A -> B)
            float3 segA = Lgt.viewPos;
            float3 segB = Lgt.viewTarget;
            float  segLen = length(segB - segA);
            float  tubeR  = clamp(Lgt.size, 0.02, 0.60);

            // Closest point on LED bar for smooth wrap diffuse
            float3 closePt = ClosestPointOnSeg(viewPos, segA, segB);
            float3 diff = closePt - viewPos;
            dist = length(diff);
            L = diff / max(dist, 1e-4);

            // Subtle energy boost for longer bars so intensity feels natural like V-Ray
            float lenFactor = 1.0 + clamp(segLen * 0.22, 0.0, 0.75);
            float effR = max(tubeR, 0.15);
            float invSq = lenFactor / (1.0 + (dist * dist) / (effR * effR + 1.35));
            float rangeFade = saturate(1.0 - pow(dist / max(Lgt.range, 0.1), 4.0));
            attenuation = invSq * rangeFade * rangeFade;
            areaWrapBoost = saturate((tubeR + segLen * 0.22) / max(dist + 0.5, 0.5) * 0.38);

            // Karis PBR Tube Specular Representative Point
            float tRay, dSq;
            float3 rayPt = ClosestPointOnSegToRay(viewPos, R, segA, segB, tRay, dSq);
            float3 toRayPt = rayPt - viewPos;
            float  projR = max(dot(toRayPt, R), 0.0);
            float3 centerToRay = projR * R - toRayPt;
            float  distToRay = length(centerToRay);
            float  tSoft = tubeR / sqrt(distToRay * distToRay + tubeR * tubeR + 1e-4);
            specL = normalize(toRayPt + centerToRay * tSoft + 1e-5);
            customSpec = true;
            customRadius = tubeR;
        }
        else if (Lgt.type == 5)
        {
            // Type 5: 3D Ring Light (Halo + Circular Eye Catchlight)
            float3 ringC = Lgt.viewPos;
            float3 ringN = normalize(Lgt.viewTarget - ringC + 1e-5);
            float  ringR = clamp(Lgt.size, 0.12, 3.00);
            float  tubeR = clamp(Lgt.extraParam > 0.005 ? Lgt.extraParam : 0.05, 0.015, 0.35);

            // Diffuse: blend closest ring point with center direction for ultra-even beauty illumination
            float3 closePt = ClosestPointOnRing(viewPos, ringC, ringN, ringR);
            float3 toClose = closePt - viewPos;
            float  dClose  = length(toClose);
            float3 toCtr   = ringC - viewPos;
            float  dCtr    = length(toCtr);
            dist = lerp(dClose, dCtr, 0.28);
            L = normalize(lerp(toClose / max(dClose, 1e-4), toCtr / max(dCtr, 1e-4), 0.25) + 1e-5);

            float effR = max(ringR * 0.65, 0.22);
            float invSq = 1.15 / (1.0 + (dist * dist) / (effR * effR + 1.55));
            float rangeFade = saturate(1.0 - pow(dist / max(Lgt.range, 0.1), 4.0));
            attenuation = invSq * rangeFade * rangeFade;
            areaWrapBoost = saturate(ringR / max(dist + 0.45, 0.45) * 0.45);

            // Specular: intersect reflection ray R with ring plane -> project to ring circle for true donut catchlight!
            float denom = dot(R, ringN);
            float3 specPt = closePt;
            if (abs(denom) > 1e-4)
            {
                float tPlane = dot(ringC - viewPos, ringN) / denom;
                if (tPlane > 0.0)
                {
                    float3 hitPlane = viewPos + R * tPlane;
                    specPt = ClosestPointOnRing(hitPlane, ringC, ringN, ringR);
                }
            }
            float3 toSpec = specPt - viewPos;
            float  projR = max(dot(toSpec, R), 0.0);
            float3 centerToRay = projR * R - toSpec;
            float  distToRay = length(centerToRay);
            float  tSoft = tubeR / sqrt(distToRay * distToRay + tubeR * tubeR + 1e-4);
            specL = normalize(toSpec + centerToRay * tSoft + 1e-5);
            customSpec = true;
            customRadius = tubeR;
        }
        else if (Lgt.type == 6)
        {
            // Type 6: 3D Curved Spline Light (Arch / S-Curve / Halo Loop)
            float3 p0 = Lgt.viewPos;
            float3 p2 = Lgt.viewTarget;
            float3 p1 = ReconstructSplineMid(Lgt);
            float  tubeR = clamp(Lgt.size, 0.02, 0.60);

            float3 prevPt = EvalSplinePoint(p0, p1, p2, Lgt.gobo, 0.0);
            float3 bestDiffPt = prevPt;
            float  bestDiffD2 = 1e12;
            float3 bestSpecPt = prevPt;
            float  bestSpecD2 = 1e12;
            float  curveLen   = 0.0;

            [unroll]
            for (int s = 1; s <= 6; ++s)
            {
                float tCurve = float(s) / 6.0;
                float3 curPt = EvalSplinePoint(p0, p1, p2, Lgt.gobo, tCurve);
                curveLen += length(curPt - prevPt);

                float3 cDiff = ClosestPointOnSeg(viewPos, prevPt, curPt);
                float3 dVec  = cDiff - viewPos;
                float  d2    = dot(dVec, dVec);
                if (d2 < bestDiffD2)
                {
                    bestDiffD2 = d2;
                    bestDiffPt = cDiff;
                }

                float tRay, rD2;
                float3 cSpec = ClosestPointOnSegToRay(viewPos, R, prevPt, curPt, tRay, rD2);
                if (rD2 < bestSpecD2)
                {
                    bestSpecD2 = rD2;
                    bestSpecPt = cSpec;
                }

                prevPt = curPt;
            }

            float3 diff = bestDiffPt - viewPos;
            dist = sqrt(max(bestDiffD2, 1e-8));
            L = diff / max(dist, 1e-4);

            float lenFactor = 1.0 + clamp(curveLen * 0.18, 0.0, 0.85);
            float effR = max(tubeR, 0.16);
            float invSq = lenFactor / (1.0 + (dist * dist) / (effR * effR + 1.45));
            float rangeFade = saturate(1.0 - pow(dist / max(Lgt.range, 0.1), 4.0));
            attenuation = invSq * rangeFade * rangeFade;
            areaWrapBoost = saturate((tubeR + curveLen * 0.18) / max(dist + 0.5, 0.5) * 0.42);

            float3 toSpec = bestSpecPt - viewPos;
            float  projR = max(dot(toSpec, R), 0.0);
            float3 centerToRay = projR * R - toSpec;
            float  distToRay = length(centerToRay);
            float  tSoft = tubeR / sqrt(distToRay * distToRay + tubeR * tubeR + 1e-4);
            specL = normalize(toSpec + centerToRay * tSoft + 1e-5);
            customSpec = true;
            customRadius = tubeR;
        }
        else if (Lgt.type == 7)
        {
            // Type 7: V-Ray Plane Light (Oriented 3D Rectangular Softbox + Rectangular Catchlight!)
            float3 planeC = Lgt.viewPos;
            float3 planeN = normalize(Lgt.viewTarget - planeC + 1e-5);
            float  halfW  = clamp(Lgt.size * 0.5, 0.06, 4.00);
            float  halfH  = clamp((Lgt.extraParam > 0.02 ? Lgt.extraParam : Lgt.size) * 0.5, 0.06, 4.00);
            float3 uP, vP;
            BuildPlaneBasis(planeN, Lgt.spotAngle, uP, vP);

            // One-Sided V-Ray flagging (gobo == 0) vs Double-Sided (gobo == 1)
            float3 planeToPx = viewPos - planeC;
            float  frontSign = dot(planeToPx, planeN);
            float  sideGate  = (Lgt.gobo == 1) ? 1.0 : smoothstep(-0.08, 0.16, frontSign / max(length(planeToPx), 0.1));

            float3 closePt = ClosestPointOnRect(viewPos, planeC, uP, vP, halfW, halfH);
            float3 diff    = closePt - viewPos;
            dist = length(diff);
            L = diff / max(dist, 1e-4);

            // Cosine directional emission from rectangle face (broad 160° softbox throw)
            float emitCos = (Lgt.gobo == 1) ? abs(dot(-L, planeN)) : saturate(dot(-L, planeN));
            float emitFalloff = lerp(0.35, 1.0, pow(saturate(emitCos), 0.65));

            float eqRad = sqrt(halfW * halfH);
            float areaGain = 1.0 + clamp(eqRad * 0.30, 0.0, 0.75);
            float invSq = areaGain / (1.0 + (dist * dist) / (eqRad * eqRad + 1.40));
            float rangeFade = saturate(1.0 - pow(dist / max(Lgt.range, 0.1), 4.0));
            attenuation = invSq * rangeFade * rangeFade * sideGate * emitFalloff;
            areaWrapBoost = saturate(eqRad / max(dist + 0.45, 0.45) * 0.52);

            // Specular Representative Point: intersect R with plane -> clamp inside W x H rectangle!
            float denom = dot(R, planeN);
            float3 specPt = closePt;
            if (abs(denom) > 1e-4)
            {
                float tPlane = dot(planeC - viewPos, planeN) / denom;
                if (tPlane > 0.0)
                    specPt = ClosestPointOnRect(viewPos + R * tPlane, planeC, uP, vP, halfW, halfH);
            }
            specL = normalize(specPt - viewPos + 1e-5);
            customSpec = true;
            customRadius = clamp(min(halfW, halfH) * 0.45, 0.04, 0.45);
        }
        else if (Lgt.type == 8)
        {
            // Type 8: IES Photometric Light (Real IESNA LM-63 Polar Profile!)
            float3 diff = Lgt.viewPos - viewPos;
            dist = length(diff);
            L = diff / max(dist, 1e-4);

            float3 aimDir = normalize(Lgt.viewTarget - Lgt.viewPos + 1e-5);
            float  cosTheta = dot(-L, aimDir);
            float  iesProfile = SampleIesProfile(Lgt.gobo, cosTheta);

            float effR = max(Lgt.size, 0.15);
            float invSq = 1.15 / (1.0 + (dist * dist) / (effR * effR + 1.15));
            float rangeFade = saturate(1.0 - pow(dist / max(Lgt.range, 0.1), 4.0));
            attenuation = invSq * rangeFade * rangeFade * iesProfile;
        }
        else if (Lgt.type == 9)
        {
            // Type 9: 3D Spiral / Helix Neon Light (Single / Double DNA / Tapered Vortex)
            float R0    = clamp(Lgt.size, 0.08, 3.5);
            float turns = clamp(Lgt.spotAngle, 0.5, 8.0);
            float taper = clamp(Lgt.spotSoftness, 0.05, 2.5);
            float tubeR, worldPhase;
            UnpackSpiralExtra(Lgt.extraParam, tubeR, worldPhase);

            float3 closePt = ClosestPointOnHelixToPoint(viewPos, normal, Lgt.viewPos, Lgt.viewTarget, R0, taper, turns, Lgt.gobo, worldPhase);
            float3 diff = closePt - viewPos;
            dist = length(diff);
            L = diff / max(dist, 1e-4);

            // Smooth wrap around the 360-deg spiral cage when subject sits inside the helix
            float effR = max(R0 * 0.55, 0.22);
            float strandBoost = (Lgt.gobo == 1) ? 1.32 : 1.12;
            float invSq = strandBoost / (1.0 + (dist * dist) / (effR * effR + 1.45));
            float rangeFade = saturate(1.0 - pow(dist / max(Lgt.range, 0.1), 4.0));
            attenuation = invSq * rangeFade * rangeFade;
            areaWrapBoost = saturate((R0 * 0.80 + tubeR) / max(dist + 0.35, 0.35) * 0.55);

            // Representative specular direction along closest helix strand
            float3 toSpec = closePt - viewPos;
            float  projR  = max(dot(toSpec, R), 0.0);
            float3 centerToRay = projR * R - toSpec;
            float  distToRay   = length(centerToRay);
            float  tSoft = (tubeR * 1.6) / sqrt(distToRay * distToRay + tubeR * tubeR * 2.56 + 1e-4);
            specL = normalize(toSpec + centerToRay * tSoft + 1e-5);
            customSpec = true;
            customRadius = tubeR;
        }
        else
        {
            float3 diff = Lgt.viewPos - viewPos;
            dist = length(diff);
            L = diff / max(dist, 1e-4);

            float effectiveSize = (Lgt.type == 0) ? max(Lgt.size, 0.2) : 0.25;
            float invSq = 1.0 / (1.0 + (dist * dist) / (effectiveSize * effectiveSize + 1.5));
            float rangeFade = saturate(1.0 - pow(dist / max(Lgt.range, 0.1), 4.0));
            attenuation = invSq * rangeFade * rangeFade;
        }

        if (Lgt.type == 1)
        {
            float3 spotDir = normalize(Lgt.viewTarget - Lgt.viewPos + 1e-5);
            float3 lightToPixel = -L;
            float cosTheta = dot(lightToPixel, spotDir);
            float outerCos = cos(radians(Lgt.spotAngle));
            float innerCos = cos(radians(Lgt.spotAngle * (1.0 - Lgt.spotSoftness * 0.85)));
            float cone = smoothstep(outerCos, max(innerCos, outerCos + 1e-4), cosTheta);
            float gobo = EvaluateGobo(lightToPixel, spotDir, Lgt.gobo, outerCos);
            attenuation *= cone * gobo;
        }

        if (attenuation <= 1e-4)
            return float3(0.0, 0.0, 0.0);

        float NdotL = dot(normal, L);
        float NdotV = saturate(dot(normal, viewDir));
        float backOcc = GetBacklightOcclusion();

        float backness = smoothstep(0.05, 0.55, -dot(L, viewDir));
        float silhouetteAllow = pow(saturate(1.0 - NdotV * 1.15), 1.35);
        float backGate = lerp(1.0, silhouetteAllow, backness * backOcc);

        float baseWrap  = GetWrapDiffuse() * (0.18 + 1.55 * Lgt.wrapSoftness);
        float areaWrap  = (Lgt.type == 0)
            ? saturate(Lgt.size / max(dist + 0.5, 0.5) * 0.35 * (0.35 + 0.85 * Lgt.wrapSoftness))
            : (areaWrapBoost * (0.40 + 0.85 * Lgt.wrapSoftness));
        float totalWrap = saturate(baseWrap + areaWrap) * (1.0 - backness * 0.90 * backOcc);

        float diffuseFactor = saturate((NdotL + totalWrap) / (1.0 + totalWrap));
        diffuseFactor = pow(diffuseFactor, lerp(1.30, 1.02, Lgt.wrapSoftness));

        float3 sssTerm = float3(0.0, 0.0, 0.0);
        float sssStr = GetSkinSSSStrength();
        if (sssStr > 0.001)
        {
            float sssDist = (NdotL - 0.08) / 0.32;
            float sssBand = exp(-(sssDist * sssDist)) * smoothstep(-0.22, 0.15, NdotL);
            float penumbraWarmth = 4.0 * shadowVis * (1.0 - shadowVis);
            float sssWeight = (sssBand * shadowVis + penumbraWarmth * saturate(NdotL + 0.20) * 0.45);
            float3 sssTint = SRGBToLinear(GetSkinSSSColor());
            sssTerm = pseudoAlbedo * sssTint * sssWeight * sssStr * skinAffinity * 0.50;
        }

        if (!customSpec)
            specL = L;
        float rough = clamp(pixelRoughness, 0.06, 0.98);
        float alpha = saturate(max(rough * rough, 0.025) + normalVar * 0.72 + hairEdgeFactor * 0.45);
        float alphaPrime = alpha;
        float areaNorm = 1.0;

        if (customSpec)
        {
            alphaPrime = saturate(alpha + max(customRadius, 0.04) / max(2.0 * dist, 0.40));
            areaNorm = (alpha * alpha) / max(alphaPrime * alphaPrime, 1e-4);
        }
        else if (Lgt.type == 0)
        {
            float3 diff = Lgt.viewPos - viewPos;
            float projR = max(dot(diff, R), 0.0);
            float3 centerToRay = projR * R - diff;
            float distToRay = length(centerToRay);

            float tSoft = Lgt.size / sqrt(distToRay * distToRay + Lgt.size * Lgt.size + 1e-4);
            float3 closestPoint = diff + centerToRay * tSoft;
            specL = normalize(closestPoint + 1e-5);

            alphaPrime = saturate(alpha + Lgt.size / max(2.0 * dist, 0.5));
            areaNorm = (alpha * alpha) / max(alphaPrime * alphaPrime, 1e-4);
        }

        float3 H = normalize(specL + viewDir + 1e-5);
        float NdotH = saturate(dot(normal, H));

        float a2 = alphaPrime * alphaPrime;
        float denom = (NdotH * NdotH * (a2 - 1.0) + 1.0);
        float D = (a2 * areaNorm) / (HSL_PI * denom * denom + 1e-5);

        float F = 0.04 + 0.96 * pow(1.0 - saturate(dot(H, viewDir)), 5.0) * (1.0 - hairEdgeFactor * 0.90);
        float specMask = smoothstep(-0.15, 0.35, NdotL) * (1.0 - hairEdgeFactor * 0.96);
        float spec = D * F * (0.25 / max(NdotV + 0.25, 0.25)) * GetSpecularStrength() * pixelSpecMult * specMask;
        spec = min(spec, 1.85);

        float3 diffuseTerm  = pseudoAlbedo * diffuseFactor;
        float3 specTint     = lerp(float3(1.0, 1.0, 1.0), saturate(pseudoAlbedo * 1.15), 0.35);
        float3 specularTerm = specTint * spec;

        return lightColor * Lgt.intensity * attenuation * backGate * (shadowVis * (diffuseTerm + specularTerm) + sssTerm);
    }

    // ========================================================================
    //  PASS 0A..0E — FULL-RES NORMAL RECONSTRUCTION + 4-PASS A-TROUS SMOOTHING
    // ========================================================================
    float4 PS_Normals(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        if (HSB_Active != 1)
            return float4(0.0, 0.0, -1.0, 1.0);

        float centerDepth = GetCleanDepth(uv);
        if (centerDepth >= GetSkyCutoff())
            return float4(0.0, 0.0, -1.0, centerDepth);

        float3 viewPos = GetViewPos(uv, centerDepth);
        float3 gbNormal;
        if (TrySampleGBufferViewNormal(uv, gbNormal))
            return float4(gbNormal, centerDepth);

        float3 normal  = ReconstructNormal(uv, centerDepth, viewPos);
        return float4(normal, centerDepth);
    }

    float4 AtrousNormalPass(sampler texSamp, float2 uv, float stridePx, float planeTightness)
    {
        if (HSB_Active != 1)
            return float4(0.0, 0.0, -1.0, 1.0);

        float4 center = tex2Dlod(texSamp, float4(uv, 0, 0));
        // Engine v2.0 Phase 3B: Native G-Buffer normals are already per-pixel smooth & exact — skip expensive A-trous blur!
        if (HSB_HasGBuffer != 0 && HSB_CamRight.w > 0.5)
            return center;

        float smoothRad = GetNormalSmoothRadius();
        float skyCut = GetSkyCutoff();
        if (smoothRad <= 0.01 || center.a >= skyCut)
            return center;

        float3 centerN   = normalize(center.xyz + 1e-6);
        float  centerD   = center.a;
        float3 centerPos = GetViewPos(uv, centerD);

        // FOV-aware projection auto-scale: bridges wide low-poly neck/cheek/arm facets
        // at close-up while shrinking stride cleanly at zoom-out so samples stay ON curved limbs!
        float effDist      = GetEffectiveProjDist(centerPos.z);
        float closeUpScale = clamp(2.20 / max(effDist, 0.65), 0.45, 2.25);
        float2 stepUV      = ReShade::PixelSize * stridePx * closeUpScale * GetResolutionScale();

        // Relaxed plane weight (capped vs centerPos.z to prevent cross-limb bleeding at wide FOV)
        float tolDist    = clamp(effDist, 0.45, max(centerPos.z * 1.45, 1.80));
        float planeScale = planeTightness / max(tolDist * 0.45, 0.45);
        float zSigmaInv  = 1.0 / max(tolDist * 0.028, 0.032);
        float normPower  = clamp(GetNormalEdgePreserve() * 0.65, 0.25, 4.5);

        float3 nSum = centerN * 0.20;
        float  wSum = 0.20;

        static const float2 offsets[8] = {
            float2(-1.0,  0.0), float2( 1.0,  0.0), float2( 0.0, -1.0), float2( 0.0,  1.0),
            float2(-1.0, -1.0), float2( 1.0, -1.0), float2(-1.0,  1.0), float2( 1.0,  1.0)
        };
        static const float kWeights[8] = {
            0.125, 0.125, 0.125, 0.125,
            0.0625, 0.0625, 0.0625, 0.0625
        };

        [unroll]
        for (int i = 0; i < 8; ++i)
        {
            float2 sampleUV = uv + offsets[i] * stepUV;
            float4 s = tex2Dlod(texSamp, float4(sampleUV, 0, 0));

            float skyMask = step(s.a, skyCut);

            float3 sN   = normalize(s.xyz + 1e-6);
            float3 sPos = GetViewPos(sampleUV, s.a);

            float planeDist = abs(dot(sPos - centerPos, centerN));
            float zDiffNorm = (sPos.z - centerPos.z) * zSigmaInv;
            float ndot      = dot(centerN, sN);

            float wPlane = exp(-planeDist * planeScale);
            float wDepth = exp(-zDiffNorm * zDiffNorm);
            // Smooth across 0..45° curved skin polygon seams, while blocking sharp ~90° hard corners
            float wCrease = smoothstep(0.25, 0.72, ndot);
            float wNorm   = pow(saturate(ndot * 0.5 + 0.5), normPower) * wCrease;

            float w = kWeights[i] * skyMask * wPlane * wDepth * wNorm;
            nSum += sN * w;
            wSum += w;
        }

        return float4(normalize(nSum / max(wSum, 1e-5)), centerD);
    }

    float4 PS_NormalAtrous1(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target { return AtrousNormalPass(sNormalRaw, uv, 1.4 * GetNormalSmoothRadius(), 14.0); }
    float4 PS_NormalAtrous2(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target { return AtrousNormalPass(sNormalH,   uv, 3.0 * GetNormalSmoothRadius(), 10.0); }
    float4 PS_NormalAtrous3(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target { return AtrousNormalPass(sNormalV,   uv, 6.0 * GetNormalSmoothRadius(),  7.0); }
    float4 PS_NormalAtrous4(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target { return AtrousNormalPass(sNormalH,   uv, 11.0 * GetNormalSmoothRadius(), 4.5); }

    // ========================================================================
    //  PASS 1 — 8-LIGHT STOCHASTIC CONTACT-HARDENING SHADOWS (MRT)
    // ========================================================================
    float2 SampleUnitDisk(float2 u)
    {
        float r = sqrt(saturate(u.x));
        float theta = u.y * (2.0 * HSL_PI);
        return float2(cos(theta), sin(theta)) * r;
    }

    void PS_Shadows(
        float4 pos : SV_Position,
        float2 uv  : TEXCOORD,
        out float4 oShadA : SV_Target0,
        out float4 oShadB : SV_Target1)
    {
        if (HSB_Active != 1)
        {
            oShadA = float4(1.0, 1.0, 1.0, 1.0);
            oShadB = float4(1.0, 1.0, 1.0, 1.0);
            return;
        }

        float centerDepth = GetCleanDepth(uv);
        if (centerDepth >= GetSkyCutoff())
        {
            oShadA = float4(1.0, 1.0, 1.0, 1.0);
            oShadB = float4(1.0, 1.0, 1.0, 1.0);
            return;
        }

        float3 viewPos = GetViewPos(uv, centerDepth);
        float3 normal  = normalize(tex2Dlod(sNormalV, float4(uv, 0, 0)).xyz + 1e-6);

        float  tIdx  = GetEnableProgShadows() ? float(FrameCount % 256u) : 0.0;
        float  baseJ = IGN(pos.xy);
        float2 baseU = float2(IGN(pos.xy + float2(5.1, 13.7)), IGN(pos.xy + float2(29.3, 7.9)));
        float2 r2Off = tIdx * float2(0.7548776662, 0.5698402909);

        float s[8] = { 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0 };
        int lightCount = clamp(HSB_LightCount, 0, HSL_MAX_LIGHTS);

        [loop]
        for (int i = 0; i < lightCount; ++i)
        {
            ResolvedLight RL = ResolveLight(i);
            if (!RL.enabled || RL.shadowSlot < 0 || RL.shadowSlot >= 8 || RL.intensity <= 0.001)
                continue;

            int slot = RL.shadowSlot;
            float  rayJ = frac(baseJ + tIdx * 0.6180339887 + float(slot) * 0.125);
            float2 disk = SampleUnitDisk(frac(baseU + r2Off + float2(float(slot) * 0.193, float(slot) * 0.371)));
            s[slot] = TraceScreenSpaceShadow(viewPos, normal, RL, rayJ, disk);
        }

        oShadA = float4(s[0], s[1], s[2], s[3]);
        oShadB = float4(s[4], s[5], s[6], s[7]);
    }

    // ========================================================================
    //  PASS 2A & 2B — 8-CHANNEL PROGRESSIVE TEMPORAL ACCUMULATION (MRT)
    // ========================================================================
    void PS_ShadowTemporal(
        float4 pos : SV_Position,
        float2 uv  : TEXCOORD,
        out float4 oShadA : SV_Target0,
        out float4 oShadB : SV_Target1,
        out float4 oMeta  : SV_Target2)
    {
        if (HSB_Active != 1)
        {
            oShadA = float4(1.0, 1.0, 1.0, 1.0);
            oShadB = float4(1.0, 1.0, 1.0, 1.0);
            oMeta  = float4(0.0, 0.0, 0.0, 0.0);
            return;
        }

        float4 currA    = tex2Dlod(sShadowRawA, float4(uv, 0, 0));
        float4 currB    = tex2Dlod(sShadowRawB, float4(uv, 0, 0));
        float  currD    = GetCleanDepth(uv);
        float  currLuma = Luma(SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv, 0, 0)).rgb));
        float  curHash  = HSB_StateHash;

        if (!GetEnableProgShadows() || currD >= GetSkyCutoff())
        {
            oShadA = currA;
            oShadB = currB;
            oMeta  = float4(currD, currLuma, 0.0, curHash);
            return;
        }

        float4 prevA    = tex2Dlod(sShadowHistA,    float4(uv, 0, 0));
        float4 prevB    = tex2Dlod(sShadowHistB,    float4(uv, 0, 0));
        float4 prevMeta = tex2Dlod(sShadowMetaHist, float4(uv, 0, 0));

        float prevD    = prevMeta.r;
        float prevLuma = prevMeta.g;
        float prevConf = prevMeta.b;
        float prevHash = prevMeta.a;

        float invD       = rcp(currD + 0.0015);
        float depthValid = 1.0 - smoothstep(0.002, 0.010, abs(currD - prevD) * invD);
        float lumaValid  = 1.0 - smoothstep(0.025, 0.120, abs(currLuma - prevLuma) / (max(currLuma, prevLuma) + 0.10));
        float hashValid  = step(abs(curHash - prevHash), 0.0005);

        float valid = depthValid * lumaValid * hashValid * step(0.0001, prevD);

        float maxF       = float(GetMaxAccumFrames());
        float prevFrames = prevConf * maxF * valid;
        float blend      = (prevFrames / (prevFrames + 1.0)) * valid;
        float newConf    = min(prevFrames + 1.0, maxF) / maxF;

        oShadA = lerp(currA, prevA, blend);
        oShadB = lerp(currB, prevB, blend);
        oMeta  = float4(currD, currLuma, newConf, curHash);
    }

    void PS_ShadowSaveHistory(
        float4 pos : SV_Position,
        float2 uv  : TEXCOORD,
        out float4 oHistA : SV_Target0,
        out float4 oHistB : SV_Target1,
        out float4 oMeta  : SV_Target2)
    {
        if (HSB_Active != 1)
        {
            oHistA = float4(1.0, 1.0, 1.0, 1.0);
            oHistB = float4(1.0, 1.0, 1.0, 1.0);
            oMeta  = float4(0.0, 0.0, 0.0, 0.0);
            return;
        }

        oHistA = tex2Dlod(sShadowAccumA,  float4(uv, 0, 0));
        oHistB = tex2Dlod(sShadowAccumB,  float4(uv, 0, 0));
        oMeta  = tex2Dlod(sShadowMetaCur, float4(uv, 0, 0));
    }

    // ========================================================================
    //  PASS 3A & 3B — ADAPTIVE PER-LIGHT DEPTH-AWARE BILATERAL BLUR (MRT)
    // ========================================================================
    float ComputeLightBlurWeight(int slot)
    {
        int lightCount = clamp(HSB_LightCount, 0, HSL_MAX_LIGHTS);
        [loop]
        for (int i = 0; i < lightCount; ++i)
        {
            int4 fl = HSB_Flags[i];
            if (fl.x != 0 && fl.w == slot)
            {
                float sz   = max(HSB_TgtSize[i].w, 0.05);
                float soft = clamp(HSB_ShadCfg[i].y, 0.0, 2.0);
                float typeMult = (fl.y == 0 || (fl.y >= 4 && fl.y <= 7)) ? 1.0 : ((fl.y == 1 || fl.y == 8) ? 0.65 : 0.55);
                float effPenumbra = max(sz, (fl.y >= 4 && fl.y <= 7) ? 0.45 : sz) * soft * typeMult * GetPenumbraScale();
                return smoothstep(0.06, 0.55, effPenumbra);
            }
        }
        return 0.0;
    }

    void BilateralShadowBlurDual(
        sampler sampA,
        sampler sampB,
        float2 uv,
        float2 dir,
        out float4 outA,
        out float4 outB)
    {
        if (HSB_Active != 1)
        {
            outA = float4(1.0, 1.0, 1.0, 1.0);
            outB = float4(1.0, 1.0, 1.0, 1.0);
            return;
        }

        float4 cA   = tex2Dlod(sampA, float4(uv, 0, 0));
        float4 cB   = tex2Dlod(sampB, float4(uv, 0, 0));
        float4 meta = tex2Dlod(sShadowMetaCur, float4(uv, 0, 0));
        float  cD   = meta.r;
        float  blurRad = GetShadowBlurRadius();

        if (blurRad <= 0.01 || cD >= GetSkyCutoff())
        {
            outA = cA;
            outB = cB;
            return;
        }

        float4 blurMaskA = float4(
            ComputeLightBlurWeight(0),
            ComputeLightBlurWeight(1),
            ComputeLightBlurWeight(2),
            ComputeLightBlurWeight(3));
        float4 blurMaskB = float4(
            ComputeLightBlurWeight(4),
            ComputeLightBlurWeight(5),
            ComputeLightBlurWeight(6),
            ComputeLightBlurWeight(7));

        if (all(blurMaskA < 0.01) && all(blurMaskB < 0.01))
        {
            outA = cA;
            outB = cB;
            return;
        }

        float conf = GetEnableProgShadows() ? meta.b : 0.0;
        float effRadius = blurRad * lerp(1.0, 0.48, conf);

        float3 cN = normalize(tex2Dlod(sNormalV, float4(uv, 0, 0)).xyz + 1e-6);

#if HELESTHETIC_STUDIO_SHADOW_SCALE == 0
        // Match Half-Res physical penumbra blur reach when running in Full-Res shadow mode
        float2 texel = float2(2.0 / HSL_SHAD_W, 2.0 / HSL_SHAD_H) * effRadius * GetResolutionScale();
#else
        float2 texel = float2(1.0 / HSL_SHAD_W, 1.0 / HSL_SHAD_H) * effRadius * GetResolutionScale();
#endif
        float depthSharp = 55.0 / clamp(GetFovScale(), 0.65, 1.80);
        float4 sumA = cA;
        float4 sumB = cB;
        float  wSum = 1.0;

        static const float weights[4] = { 0.85, 0.60, 0.35, 0.15 };

        [unroll]
        for (int i = 1; i <= 4; ++i)
        {
            float2 off = dir * texel * float(i);
            float2 uvP = uv + off;
            float2 uvN = uv - off;

            float dP = tex2Dlod(sShadowMetaCur, float4(uvP, 0, 0)).r;
            float dN = tex2Dlod(sShadowMetaCur, float4(uvN, 0, 0)).r;

            // Normal-aware + Depth-aware bilateral weights (keeps 90° creases sharp while keeping curved skin smooth!)
            float3 nP = normalize(tex2Dlod(sNormalV, float4(uvP, 0, 0)).xyz + 1e-6);
            float3 nN = normalize(tex2Dlod(sNormalV, float4(uvN, 0, 0)).xyz + 1e-6);
            float wnP = smoothstep(0.24, 0.82, dot(cN, nP));
            float wnN = smoothstep(0.24, 0.82, dot(cN, nN));

            float wdP = exp(-abs(dP - cD) / max(cD, 1e-4) * depthSharp);
            float wdN = exp(-abs(dN - cD) / max(cD, 1e-4) * depthSharp);

            float wP = weights[i - 1] * wdP * wnP;
            float wN = weights[i - 1] * wdN * wnN;

            sumA += tex2Dlod(sampA, float4(uvP, 0, 0)) * wP + tex2Dlod(sampA, float4(uvN, 0, 0)) * wN;
            sumB += tex2Dlod(sampB, float4(uvP, 0, 0)) * wP + tex2Dlod(sampB, float4(uvN, 0, 0)) * wN;
            wSum += wP + wN;
        }

        float invW = rcp(max(wSum, 1e-5));
        outA = lerp(cA, sumA * invW, blurMaskA);
        outB = lerp(cB, sumB * invW, blurMaskB);
    }

    void PS_ShadowBlurH(float4 pos : SV_Position, float2 uv : TEXCOORD, out float4 oA : SV_Target0, out float4 oB : SV_Target1)
    {
        BilateralShadowBlurDual(sShadowAccumA, sShadowAccumB, uv, float2(1.0, 0.0), oA, oB);
    }

    void PS_ShadowBlurV(float4 pos : SV_Position, float2 uv : TEXCOORD, out float4 oA : SV_Target0, out float4 oB : SV_Target1)
    {
        BilateralShadowBlurDual(sShadowHA, sShadowHB, uv, float2(0.0, 1.0), oA, oB);
    }

    // ========================================================================
    //  3D VIEWPORT LIGHT WIREFRAME GIZMO OVERLAY
    // ========================================================================
    float3 GetGizmoPaletteColor(int idx)
    {
        int k = idx - (idx / 12) * 12;
        if (k == 0)  return float3(1.00, 0.78, 0.15); // Gold
        if (k == 1)  return float3(0.15, 0.85, 1.00); // Cyan
        if (k == 2)  return float3(1.00, 0.25, 0.85); // Magenta
        if (k == 3)  return float3(0.35, 1.00, 0.40); // Lime
        if (k == 4)  return float3(1.00, 0.48, 0.15); // Orange
        if (k == 5)  return float3(0.62, 0.40, 1.00); // Violet
        if (k == 6)  return float3(0.20, 1.00, 0.80); // Mint
        if (k == 7)  return float3(1.00, 0.35, 0.45); // Coral
        if (k == 8)  return float3(0.95, 0.92, 0.35); // Lemon
        if (k == 9)  return float3(0.45, 0.72, 1.00); // Sky
        if (k == 10) return float3(1.00, 0.60, 0.80); // Rose
        return float3(0.65, 1.00, 0.55);              // Pistachio
    }

    float DistToSegmentAspect(float2 uv, float2 uvA, float2 uvB, out float h)
    {
        float2 aspect = float2(BUFFER_ASPECT_RATIO, 1.0);
        float2 p  = uv  * aspect;
        float2 a  = uvA * aspect;
        float2 b  = uvB * aspect;
        float2 pa = p - a;
        float2 ba = b - a;
        h = saturate(dot(pa, ba) / max(dot(ba, ba), 1e-6));
        return length(pa - ba * h);
    }

    float Segment3DMask(float2 uv, float3 posA, float3 posB, float thickness, float sceneZ)
    {
        float zNear = 0.12;
        if (posA.z <= zNear && posB.z <= zNear)
            return 0.0;

        if (posA.z < zNear)
        {
            float t = (zNear - posA.z) / max(posB.z - posA.z, 1e-4);
            posA = lerp(posA, posB, t);
        }
        else if (posB.z < zNear)
        {
            float t = (zNear - posB.z) / max(posA.z - posB.z, 1e-4);
            posB = lerp(posB, posA, t);
        }

        float2 uvA = ViewPosToUV(posA);
        float2 uvB = ViewPosToUV(posB);
        float h;
        float d = DistToSegmentAspect(uv, uvA, uvB, h);
        float lineMask = 1.0 - smoothstep(thickness * 0.5, thickness * 1.4, d);
        if (lineMask <= 0.001)
            return 0.0;

        // Perspective-correct 3D depth occlusion (100% occluded behind characters/walls)
        float segZ = rcp(max(lerp(rcp(posA.z), rcp(posB.z), h), 1e-5));
        float vis  = smoothstep(0.0, 0.015, (sceneZ - segZ) + 0.012);
        return lineMask * vis;
    }

    float3 DrawLightGizmo(float3 color, float2 uv, float sceneZ, ResolvedLight Lgt, float3 ringIDColor, bool isSelected)
    {
        if (!Lgt.enabled)
            return color;

        float3 lightPos  = Lgt.viewPos;
        float3 markerCol = SRGBToLinear(saturate(KelvinToRGB(Lgt.kelvin) * Lgt.colorTint));
        float3 ringCol   = SRGBToLinear(ringIDColor);
        float  alphaMult = isSelected ? 1.0 : 0.42;
        float  lineThick = max(ReShade::PixelSize.y * (isSelected ? 1.9 : 1.4), 0.0012);

        float wireMask = 0.0;
        float axisMask = 0.0;

        if (Lgt.type == 1)
        {
            float3 targetPos = Lgt.viewTarget;
            float3 diff      = targetPos - lightPos;
            float  distT     = length(diff);
            float3 spotDir   = diff / max(distT, 1e-4);

            float3 upRef = (abs(spotDir.y) > 0.95) ? float3(1.0, 0.0, 0.0) : float3(0.0, 1.0, 0.0);
            float3 right = normalize(cross(upRef, spotDir));
            float3 up    = cross(spotDir, right);

            axisMask = max(axisMask, Segment3DMask(uv, lightPos, targetPos, lineThick * 1.05, sceneZ));

            float coneLen  = clamp(distT * 0.55, 0.25, 2.2);
            float coneRad  = coneLen * tan(radians(clamp(Lgt.spotAngle, 5.0, 78.0)));
            float3 coneCtr = lightPos + spotDir * coneLen;

            float3 rim[8];
            static const float c45 = 0.70710678;
            rim[0] = coneCtr + right * coneRad;
            rim[1] = coneCtr + ( right * c45 + up * c45) * coneRad;
            rim[2] = coneCtr + up * coneRad;
            rim[3] = coneCtr + (-right * c45 + up * c45) * coneRad;
            rim[4] = coneCtr - right * coneRad;
            rim[5] = coneCtr + (-right * c45 - up * c45) * coneRad;
            rim[6] = coneCtr - up * coneRad;
            rim[7] = coneCtr + ( right * c45 - up * c45) * coneRad;

            wireMask = max(wireMask, Segment3DMask(uv, lightPos, rim[0], lineThick, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, lightPos, rim[2], lineThick, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, lightPos, rim[4], lineThick, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, lightPos, rim[6], lineThick, sceneZ));

            [unroll]
            for (int i = 0; i < 8; ++i)
            {
                int j = (i + 1) % 8;
                wireMask = max(wireMask, Segment3DMask(uv, rim[i], rim[j], lineThick, sceneZ));
            }

            if (targetPos.z > 0.12 && targetPos.z <= sceneZ + 0.015)
            {
                float2 tUV = ViewPosToUV(targetPos);
                if (all(tUV > -0.05) && all(tUV < 1.05))
                {
                    float2 tDiff = (uv - tUV) * float2(BUFFER_ASPECT_RATIO, 1.0);
                    float crossH = (1.0 - smoothstep(lineThick * 0.5, lineThick * 1.4, abs(tDiff.y))) * step(abs(tDiff.x), 0.014);
                    float crossV = (1.0 - smoothstep(lineThick * 0.5, lineThick * 1.4, abs(tDiff.x))) * step(abs(tDiff.y), 0.014);
                    axisMask = max(axisMask, max(crossH, crossV));
                }
            }
        }
        else if (Lgt.type == 3)
        {
            float3 travelDir = normalize(-Lgt.viewTarget + 1e-5);
            float  arrowLen  = 0.85;
            float3 tipPos    = lightPos + travelDir * arrowLen;

            float3 upRef = (abs(travelDir.y) > 0.95) ? float3(1.0, 0.0, 0.0) : float3(0.0, 1.0, 0.0);
            float3 right = normalize(cross(upRef, travelDir));
            float3 up    = cross(travelDir, right);

            float  headLen  = arrowLen * 0.25;
            float3 headBase = tipPos - travelDir * headLen;

            axisMask = max(axisMask, Segment3DMask(uv, lightPos, tipPos, lineThick * 1.15, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, tipPos, headBase + right * (headLen * 0.55), lineThick, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, tipPos, headBase - right * (headLen * 0.55), lineThick, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, tipPos, headBase + up    * (headLen * 0.55), lineThick, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, tipPos, headBase - up    * (headLen * 0.55), lineThick, sceneZ));
        }
        else if (Lgt.type == 4)
        {
            // Tube Light wireframe: bright segment A -> B + endpoint B marker
            axisMask = max(axisMask, Segment3DMask(uv, Lgt.viewPos, Lgt.viewTarget, lineThick * 1.45, sceneZ));
            if (Lgt.viewTarget.z > 0.10 && Lgt.viewTarget.z <= sceneZ + 0.015)
            {
                float2 bUV = ViewPosToUV(Lgt.viewTarget);
                if (all(bUV > -0.05) && all(bUV < 1.05))
                {
                    float dB = length((uv - bUV) * float2(BUFFER_ASPECT_RATIO, 1.0));
                    axisMask = max(axisMask, 1.0 - smoothstep(0.005, 0.0085, dB));
                }
            }
        }
        else if (Lgt.type == 5)
        {
            // Ring Light wireframe: 12-segment 3D circle + short aim vector
            float3 ringN = normalize(Lgt.viewTarget - Lgt.viewPos + 1e-5);
            float  ringR = clamp(Lgt.size, 0.12, 3.00);
            float3 uR, vR;
            BuildChordBasis(ringN, uR, vR);

            float3 prevP = Lgt.viewPos + uR * ringR;
            [loop]
            for (int ri = 1; ri <= 12; ++ri)
            {
                float ang = (float(ri) / 12.0) * (2.0 * HSL_PI);
                float3 curP = Lgt.viewPos + (uR * cos(ang) + vR * sin(ang)) * ringR;
                axisMask = max(axisMask, Segment3DMask(uv, prevP, curP, lineThick * 1.25, sceneZ));
                prevP = curP;
            }
            wireMask = max(wireMask, Segment3DMask(uv, Lgt.viewPos, Lgt.viewPos + ringN * min(ringR * 0.75, 0.65), lineThick, sceneZ));
        }
        else if (Lgt.type == 6)
        {
            // 3D Curved Spline wireframe: 8-segment curve + P0-P1-P2 control cage + P1/P2 markers
            float3 p0 = Lgt.viewPos;
            float3 p2 = Lgt.viewTarget;
            float3 p1 = ReconstructSplineMid(Lgt);

            float3 prevP = EvalSplinePoint(p0, p1, p2, Lgt.gobo, 0.0);
            [loop]
            for (int si = 1; si <= 8; ++si)
            {
                float3 curP = EvalSplinePoint(p0, p1, p2, Lgt.gobo, float(si) / 8.0);
                axisMask = max(axisMask, Segment3DMask(uv, prevP, curP, lineThick * 1.45, sceneZ));
                prevP = curP;
            }
            // Control hull guide lines (subtle)
            wireMask = max(wireMask, Segment3DMask(uv, p0, p1, lineThick * 0.85, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, p1, p2, lineThick * 0.85, sceneZ));

            // Diamond marker at P1 (Mid Bend control)
            if (p1.z > 0.10 && p1.z <= sceneZ + 0.015)
            {
                float2 mUV = ViewPosToUV(p1);
                if (all(mUV > -0.05) && all(mUV < 1.05))
                {
                    float2 md = abs((uv - mUV) * float2(BUFFER_ASPECT_RATIO, 1.0));
                    float diamond = md.x + md.y;
                    axisMask = max(axisMask, 1.0 - smoothstep(0.007, 0.011, diamond));
                }
            }
            // Dot marker at P2 (End)
            if (p2.z > 0.10 && p2.z <= sceneZ + 0.015)
            {
                float2 eUV = ViewPosToUV(p2);
                if (all(eUV > -0.05) && all(eUV < 1.05))
                {
                    float dE = length((uv - eUV) * float2(BUFFER_ASPECT_RATIO, 1.0));
                    axisMask = max(axisMask, 1.0 - smoothstep(0.005, 0.0085, dE));
                }
            }
        }
        else if (Lgt.type == 7)
        {
            // Plane Light wireframe: 3D oriented rectangle + diagonal cross + front aim arrow
            float3 planeN = normalize(Lgt.viewTarget - Lgt.viewPos + 1e-5);
            float  halfW  = clamp(Lgt.size * 0.5, 0.06, 4.00);
            float  halfH  = clamp((Lgt.extraParam > 0.02 ? Lgt.extraParam : Lgt.size) * 0.5, 0.06, 4.00);
            float3 uP, vP;
            BuildPlaneBasis(planeN, Lgt.spotAngle, uP, vP);

            float3 c0 = Lgt.viewPos - uP * halfW - vP * halfH;
            float3 c1 = Lgt.viewPos + uP * halfW - vP * halfH;
            float3 c2 = Lgt.viewPos + uP * halfW + vP * halfH;
            float3 c3 = Lgt.viewPos - uP * halfW + vP * halfH;

            axisMask = max(axisMask, Segment3DMask(uv, c0, c1, lineThick * 1.35, sceneZ));
            axisMask = max(axisMask, Segment3DMask(uv, c1, c2, lineThick * 1.35, sceneZ));
            axisMask = max(axisMask, Segment3DMask(uv, c2, c3, lineThick * 1.35, sceneZ));
            axisMask = max(axisMask, Segment3DMask(uv, c3, c0, lineThick * 1.35, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, c0, c2, lineThick * 0.75, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, c1, c3, lineThick * 0.75, sceneZ));
            axisMask = max(axisMask, Segment3DMask(uv, Lgt.viewPos, Lgt.viewPos + planeN * min(max(halfW, halfH) * 0.75, 0.85), lineThick * 1.15, sceneZ));
        }
        else if (Lgt.type == 8)
        {
            // IES Photometric Light wireframe: aim axis + photometric emitter diamond & target crosshair
            float3 targetPos = Lgt.viewTarget;
            float3 diff = targetPos - Lgt.viewPos;
            float  distT = length(diff);
            float3 aimDir = diff / max(distT, 1e-4);
            float3 uI, vI;
            BuildChordBasis(aimDir, uI, vI);

            axisMask = max(axisMask, Segment3DMask(uv, Lgt.viewPos, targetPos, lineThick * 1.05, sceneZ));
            float coneLen = clamp(distT * 0.45, 0.25, 1.4);
            float coneRad = coneLen * 0.48;
            float3 cCtr = Lgt.viewPos + aimDir * coneLen;
            float3 r0 = cCtr + uI * coneRad;
            float3 r1 = cCtr + vI * coneRad;
            float3 r2 = cCtr - uI * coneRad;
            float3 r3 = cCtr - vI * coneRad;
            wireMask = max(wireMask, Segment3DMask(uv, Lgt.viewPos, r0, lineThick, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, Lgt.viewPos, r1, lineThick, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, Lgt.viewPos, r2, lineThick, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, Lgt.viewPos, r3, lineThick, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, r0, r1, lineThick, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, r1, r2, lineThick, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, r2, r3, lineThick, sceneZ));
            wireMask = max(wireMask, Segment3DMask(uv, r3, r0, lineThick, sceneZ));
        }
        else if (Lgt.type == 9)
        {
            // Type 9: 3D Spiral / Helix wireframe (center axis + smooth 28-segment spiral guide)
            float3 p0 = Lgt.viewPos;
            float3 p1 = Lgt.viewTarget;
            float3 av = p1 - p0;
            float  H  = max(length(av), 0.10);
            float3 ax = av / H;
            float3 uH, vH;
            BuildChordBasis(ax, uH, vH);

            float R0    = clamp(Lgt.size, 0.08, 3.5);
            float turns = clamp(Lgt.spotAngle, 0.5, 8.0);
            float taper = clamp(Lgt.spotSoftness, 0.05, 2.5);
            float omega = 2.0 * HSL_PI * turns;
            float unusedTubeR, worldPhase;
            UnpackSpiralExtra(Lgt.extraParam, unusedTubeR, worldPhase);

            wireMask = max(wireMask, Segment3DMask(uv, p0, p1, lineThick * 0.85, sceneZ));
            int strands = (Lgt.gobo == 1) ? 2 : 1;
            [loop]
            for (int st = 0; st < strands; ++st)
            {
                float ph = worldPhase + ((st == 1) ? HSL_PI : 0.0);
                float3 prevP = EvalHelixPoint(p0, ax, H, uH, vH, R0, taper, omega, ph, 0.0);
                [loop]
                for (int hi = 1; hi <= 48; ++hi)
                {
                    float3 curP = EvalHelixPoint(p0, ax, H, uH, vH, R0, taper, omega, ph, float(hi) / 48.0);
                    axisMask = max(axisMask, Segment3DMask(uv, prevP, curP, lineThick * 1.25, sceneZ));
                    prevP = curP;
                }
            }
            if (p1.z > 0.10 && p1.z <= sceneZ + 0.015)
            {
                float2 eUV = ViewPosToUV(p1);
                if (all(eUV > -0.05) && all(eUV < 1.05))
                {
                    float dE = length((uv - eUV) * float2(BUFFER_ASPECT_RATIO, 1.0));
                    axisMask = max(axisMask, 1.0 - smoothstep(0.005, 0.0085, dE));
                }
            }
        }
        else if (Lgt.type == 0)
        {
            float3 aimPt   = Lgt.viewTarget;
            float3 toSubj  = normalize(aimPt - lightPos + 1e-5);
            float3 tickEnd = lightPos + toSubj * min(length(aimPt - lightPos) * 0.35, 0.9);
            wireMask = max(wireMask, Segment3DMask(uv, lightPos, tickEnd, lineThick, sceneZ));
        }

        color = lerp(color, ringCol, wireMask * 0.65 * alphaMult);
        color = lerp(color, lerp(ringCol, float3(1.0, 1.0, 1.0), 0.35), axisMask * 0.85 * alphaMult);

        if (lightPos.z > 0.05 && lightPos.z <= sceneZ + 0.015)
        {
            float2 lUV = ViewPosToUV(lightPos);
            if (all(lUV > -0.05) && all(lUV < 1.05))
            {
                float2 aspectDiff = (uv - lUV) * float2(BUFFER_ASPECT_RATIO, 1.0);
                float d = length(aspectDiff);

                float dotMask  = 1.0 - smoothstep(0.006, 0.009, d);
                float ringMask = smoothstep(0.012, 0.014, d) * (1.0 - smoothstep(0.017, 0.020, d));

                color = lerp(color, markerCol * 0.95 + 0.05, dotMask * 0.92 * alphaMult);
                color = lerp(color, ringCol, ringMask * 0.95 * alphaMult);
            }
        }

        return color;
    }

    // ========================================================================
    //  VISIBLE 3D DEPTH-OCCLUDED NEON EMITTER (TUBE / RING / SPLINE)
    //  Uses 5-tap depth-filtered occlusion so alpha-hair strands stay 100% clean
    // ========================================================================
    float3 EvaluateVisibleNeon(float2 uv, float sceneZ)
    {
        float3 rayDir = GetCameraRayDir(uv);
        float3 totalGlow = float3(0.0, 0.0, 0.0);

        // Integer 1px neighborhood depth taps for crisp edge feathering without inward silhouette bleed
        float depthMult = RESHADE_DEPTH_LINEARIZATION_FAR_PLANE * GetDepthScale();
        float skyCut = GetSkyCutoff();
        float2 pxOff = ReShade::PixelSize;
        float d0 = ReShade::GetLinearizedDepth(uv + float2(-pxOff.x, -pxOff.y));
        float d1 = ReShade::GetLinearizedDepth(uv + float2( pxOff.x, -pxOff.y));
        float d2 = ReShade::GetLinearizedDepth(uv + float2(-pxOff.x,  pxOff.y));
        float d3 = ReShade::GetLinearizedDepth(uv + float2( pxOff.x,  pxOff.y));
        float z0 = (d0 >= skyCut) ? 1e5 : (d0 * depthMult);
        float z1 = (d1 >= skyCut) ? 1e5 : (d1 * depthMult);
        float z2 = (d2 >= skyCut) ? 1e5 : (d2 * depthMult);
        float z3 = (d3 >= skyCut) ? 1e5 : (d3 * depthMult);

        int lightCount = clamp(HSB_LightCount, 0, HSL_MAX_LIGHTS);
        [loop]
        for (int i = 0; i < lightCount; ++i)
        {
            ResolvedLight Lgt = ResolveLight(i);
            if (!Lgt.enabled || Lgt.type < 4 || Lgt.type == 8 || Lgt.visibleGlow <= 0.005)
                continue;

            float bestDist2 = 1e12;
            float bestHitZ  = 1e6;
            float tubeR     = 0.05;

            if (Lgt.type == 4)
            {
                tubeR = clamp(Lgt.size, 0.015, 0.45);
                // Fast bounding-sphere early-out synchronized with full halo reach (zero outer halo clipping)
                float3 bCtr = 0.5 * (Lgt.viewPos + Lgt.viewTarget);
                float  bRad = 0.5 * length(Lgt.viewTarget - Lgt.viewPos) + ComputeNeonHaloReach(tubeR, false) + 0.06;
                float  tB   = max(dot(bCtr, rayDir), 0.0);
                float3 dB   = rayDir * tB - bCtr;
                if (dot(dB, dB) > bRad * bRad)
                    continue;

                float tRay, d2;
                ClosestPointOnSegToRay(float3(0.0, 0.0, 0.0), rayDir, Lgt.viewPos, Lgt.viewTarget, tRay, d2);
                float hz = rayDir.z * tRay;
                if (hz > 0.08)
                {
                    bestDist2 = d2;
                    bestHitZ  = hz;
                }
            }
            else if (Lgt.type == 5)
            {
                // Exact Analytical 3D Ray-to-Circle Projection (ZERO hourglass pinch at oblique angles, seamless to 90 deg!)
                float3 ringC = Lgt.viewPos;
                float3 ringN = normalize(Lgt.viewTarget - ringC + 1e-5);
                float  ringR = clamp(Lgt.size, 0.12, 3.00);
                tubeR = clamp(Lgt.extraParam > 0.005 ? Lgt.extraParam : 0.045, 0.012, 0.30);

                // Bounding-sphere early-out synchronized with full halo reach
                float  bRad = ringR + ComputeNeonHaloReach(tubeR, false) + 0.06;
                float  tB   = max(dot(ringC, rayDir), 0.0);
                float3 dB   = rayDir * tB - ringC;
                if (dot(dB, dB) > bRad * bRad)
                    continue;

                float3 uR, vR;
                BuildChordBasis(ringN, uR, vR);
                ClosestPointOnEllipse3DToRay(rayDir, ringC, uR * ringR, vR * ringR, bestDist2, bestHitZ);
            }
            else if (Lgt.type == 6)
            {
                float3 p0 = Lgt.viewPos;
                float3 p2 = Lgt.viewTarget;
                float3 p1 = ReconstructSplineMid(Lgt);
                tubeR = clamp(Lgt.size, 0.015, 0.45);

                if (Lgt.gobo == 2)
                {
                    // Closed Halo Loop: Exact 3D Ray-to-Ellipse Projection (ZERO pinch/bulge at any angle or zoom!)
                    float3 ctr     = 0.5 * (p0 + p2);
                    float3 majorAx = 0.5 * (p2 - p0);
                    float3 minorAx = p1 - ctr;

                    float  bRad = max(length(majorAx), length(minorAx)) + ComputeNeonHaloReach(tubeR, false) + 0.06;
                    float  tB   = max(dot(ctr, rayDir), 0.0);
                    float3 dB   = rayDir * tB - ctr;
                    if (dot(dB, dB) > bRad * bRad)
                        continue;

                    ClosestPointOnEllipse3DToRay(rayDir, ctr, majorAx, minorAx, bestDist2, bestHitZ);
                }
                else
                {
                    // Arch (0) & S-Curve (1): 16 smooth curve segments behind a fast bounding-sphere guard
                    float3 bCtr = (p0 + p1 + p2) * 0.3333333;
                    float  bRad = max(length(p0 - bCtr), max(length(p1 - bCtr), length(p2 - bCtr))) * 1.45 + ComputeNeonHaloReach(tubeR, false) + 0.06;
                    float  tB   = max(dot(bCtr, rayDir), 0.0);
                    float3 dB   = rayDir * tB - bCtr;
                    if (dot(dB, dB) > bRad * bRad)
                        continue;

                    float3 prevP = EvalSplinePoint(p0, p1, p2, Lgt.gobo, 0.0);
                    [loop]
                    for (int si = 1; si <= 16; ++si)
                    {
                        float3 curP = EvalSplinePoint(p0, p1, p2, Lgt.gobo, float(si) / 16.0);
                        float tRay, d2;
                        ClosestPointOnSegToRay(float3(0.0, 0.0, 0.0), rayDir, prevP, curP, tRay, d2);
                        float hz = rayDir.z * tRay;
                        if (hz > 0.08 && d2 < bestDist2)
                        {
                            bestDist2 = d2;
                            bestHitZ  = hz;
                        }
                        prevP = curP;
                    }
                }
            }
            else if (Lgt.type == 7)
            {
                // Analytical Visible 3D Plane Light Softbox Panel (ZERO loops, razor-sharp rectangle + bloom!)
                float3 planeC = Lgt.viewPos;
                float3 planeN = normalize(Lgt.viewTarget - planeC + 1e-5);
                float  halfW  = clamp(Lgt.size * 0.5, 0.06, 4.00);
                float  halfH  = clamp((Lgt.extraParam > 0.02 ? Lgt.extraParam : Lgt.size) * 0.5, 0.06, 4.00);
                tubeR = clamp(min(halfW, halfH) * 0.12, 0.020, 0.085);

                float  bRad = sqrt(halfW * halfW + halfH * halfH) + ComputeNeonHaloReach(tubeR, true) + 0.06;
                float  tB   = max(dot(planeC, rayDir), 0.0);
                float3 dB   = rayDir * tB - planeC;
                if (dot(dB, dB) > bRad * bRad)
                    continue;

                float denom = dot(rayDir, planeN);
                // If One-Sided (gobo == 0), only show luminous face when camera sees front side (denom < 0)
                if (abs(denom) > 0.025 && (Lgt.gobo == 1 || denom < 0.0))
                {
                    float tPlane = dot(planeC, planeN) / denom;
                    float hz     = rayDir.z * tPlane;
                    if (tPlane > 0.08 && hz > 0.08)
                    {
                        float3 hitPlane = rayDir * tPlane;
                        float3 uP, vP;
                        BuildPlaneBasis(planeN, Lgt.spotAngle, uP, vP);
                        float3 rel = hitPlane - planeC;
                        float2 localXY = float2(dot(rel, uP), dot(rel, vP));
                        float2 outside = max(abs(localXY) - float2(halfW, halfH), 0.0);
                        bestDist2 = dot(outside, outside);
                        bestHitZ  = hz;
                    }
                }
            }
            else if (Lgt.type == 9)
            {
                // Type 9: O(1) Analytical Visible 3D Spiral / Double Helix / Tapered Vortex Neon!
                float3 p0    = Lgt.viewPos;
                float3 p1    = Lgt.viewTarget;
                float  R0    = clamp(Lgt.size, 0.08, 3.5);
                float  turns = clamp(Lgt.spotAngle, 0.5, 8.0);
                float  taper = clamp(Lgt.spotSoftness, 0.05, 2.5);
                float  worldPhase;
                UnpackSpiralExtra(Lgt.extraParam, tubeR, worldPhase);

                float3 bCtr = 0.5 * (p0 + p1);
                float  halfH = 0.5 * length(p1 - p0);
                float  Rmax  = max(R0, R0 * taper);
                float  bRad  = sqrt(halfH * halfH + Rmax * Rmax) + ComputeNeonHaloReach(tubeR, false) + 0.08;
                float  tB    = max(dot(bCtr, rayDir), 0.0);
                float3 dB    = rayDir * tB - bCtr;
                if (dot(dB, dB) > bRad * bRad)
                    continue;

                float occMargin = tubeR * 0.35 + max(tubeR * 0.70, 0.020);
                ClosestPointOnHelixToRay(rayDir, sceneZ, occMargin, p0, p1, R0, taper, turns, Lgt.gobo, worldPhase, bestDist2, bestHitZ);
            }

            bool  isPlane     = (Lgt.type == 7);
            float bodyR       = isPlane ? 0.0 : tubeR;
            float haloScale   = min(tubeR, 0.14) + max(tubeR - 0.14, 0.0) * 0.25;
            float haloEnd     = max(haloScale * 9.0, 0.55);
            float maxHaloDist = bodyR + haloEnd;

            if (bestDist2 < maxHaloDist * maxHaloDist && bestHitZ < 1e5)
            {
                float dist     = sqrt(bestDist2);
                float surfDist = max(dist - bodyR, 0.0);
                float occSpan  = isPlane ? 0.018 : max(tubeR * 0.70, 0.020);
                float occBias  = isPlane ? 0.008 : (tubeR * 0.35);

                // Center pixel uses min(rawDepth, Median5) so 1px hair strands block neon cleanly
                // AND checkerboard dither holes remain sealed without 1px dark outline dilation.
                float occCenter = smoothstep(0.0, occSpan, (sceneZ - bestHitZ) + occBias);
                float occCore   = occCenter;
                float occHalo   = (
                    occCenter * 0.40 +
                    smoothstep(0.0, occSpan, (z0 - bestHitZ) + occBias) * 0.15 +
                    smoothstep(0.0, occSpan, (z1 - bestHitZ) + occBias) * 0.15 +
                    smoothstep(0.0, occSpan, (z2 - bestHitZ) + occBias) * 0.15 +
                    smoothstep(0.0, occSpan, (z3 - bestHitZ) + occBias) * 0.15
                );
                // Lock halo <= center occlusion so backlight never bleeds inward onto character silhouettes!
                occHalo = min(occHalo, occCenter);
                if (isPlane)
                    occHalo = lerp(occCore, occHalo, smoothstep(0.0, max(tubeR * 0.50, 0.012), dist));

                if (occCore > 0.001 || occHalo > 0.001)
                {
                    float3 neonCol  = SRGBToLinear(saturate(KelvinToRGB(Lgt.kelvin) * Lgt.colorTint));
                    float3 coreCol  = lerp(neonCol, float3(1.0, 1.0, 1.0), 0.58);
                    float  coreMask = isPlane
                        ? (1.0 - smoothstep(0.0, max(tubeR * 0.65, 0.015), dist))
                        : (1.0 - smoothstep(tubeR * 0.55, tubeR * 1.08, dist));
                    // Smooth zero-boundary envelope guarantees ZERO hard halo cutoff even at max Tube Radius!
                    float  haloEnv  = 1.0 - smoothstep(haloEnd * 0.35, haloEnd, surfDist);
                    float  haloNear = exp(-surfDist / max(haloScale * 1.35, 0.020)) * 0.36 * haloEnv;
                    float  haloFar  = exp(-surfDist / max(haloScale * 3.10, 0.045)) * 0.09 * haloEnv;

                    float3 coreOut = coreCol * (coreMask * 1.65 * occCore);
                    float3 haloOut = neonCol * ((haloNear + haloFar) * occHalo);
                    totalGlow += (coreOut + haloOut) * Lgt.visibleGlow;
                }
            }
        }

        return totalGlow;
    }

    // ========================================================================
    //  JOINT-BILATERAL UPSAMPLE FOR DUAL 8-LIGHT SHADOW BUFFERS
    // ========================================================================
    void SampleUpsampledShadowsDual(float2 uv, float fullDepth, out float4 outA, out float4 outB)
    {
#if HELESTHETIC_STUDIO_SHADOW_SCALE == 0
        outA = tex2Dlod(sShadowVA, float4(uv, 0, 0));
        outB = tex2Dlod(sShadowVB, float4(uv, 0, 0));
#else
        float2 lowRes  = float2(HSL_SHAD_W, HSL_SHAD_H);
        float2 invLow  = rcp(lowRes);
        float2 fCoord  = uv * lowRes - 0.5;
        float2 baseIdx = floor(fCoord);
        float2 fracUV  = saturate(fCoord - baseIdx);

        float2 uv00 = (baseIdx + float2(0.5, 0.5)) * invLow;
        float2 uv10 = (baseIdx + float2(1.5, 0.5)) * invLow;
        float2 uv01 = (baseIdx + float2(0.5, 1.5)) * invLow;
        float2 uv11 = (baseIdx + float2(1.5, 1.5)) * invLow;

        float4 a00 = tex2Dlod(sShadowVA, float4(uv00, 0, 0));
        float4 a10 = tex2Dlod(sShadowVA, float4(uv10, 0, 0));
        float4 a01 = tex2Dlod(sShadowVA, float4(uv01, 0, 0));
        float4 a11 = tex2Dlod(sShadowVA, float4(uv11, 0, 0));

        float4 b00v = tex2Dlod(sShadowVB, float4(uv00, 0, 0));
        float4 b10v = tex2Dlod(sShadowVB, float4(uv10, 0, 0));
        float4 b01v = tex2Dlod(sShadowVB, float4(uv01, 0, 0));
        float4 b11v = tex2Dlod(sShadowVB, float4(uv11, 0, 0));

        float invD = rcp(fullDepth + 0.0015);
        float d00 = abs(tex2Dlod(sShadowMetaCur, float4(uv00, 0, 0)).r - fullDepth) * invD;
        float d10 = abs(tex2Dlod(sShadowMetaCur, float4(uv10, 0, 0)).r - fullDepth) * invD;
        float d01 = abs(tex2Dlod(sShadowMetaCur, float4(uv01, 0, 0)).r - fullDepth) * invD;
        float d11 = abs(tex2Dlod(sShadowMetaCur, float4(uv11, 0, 0)).r - fullDepth) * invD;

        float f00 = (1.0 - fracUV.x) * (1.0 - fracUV.y);
        float f10 = fracUV.x         * (1.0 - fracUV.y);
        float f01 = (1.0 - fracUV.x) * fracUV.y;
        float f11 = fracUV.x         * fracUV.y;

        float upSharp = 40.0 / clamp(GetFovScale(), 0.65, 1.80);
        float w00 = f00 * exp(-d00 * upSharp);
        float w10 = f10 * exp(-d10 * upSharp);
        float w01 = f01 * exp(-d01 * upSharp);
        float w11 = f11 * exp(-d11 * upSharp);

        float wSum = w00 + w10 + w01 + w11;
        if (wSum < 1e-4)
        {
            outA = a00; outB = b00v; float bestD = d00;
            if (d10 < bestD) { bestD = d10; outA = a10; outB = b10v; }
            if (d01 < bestD) { bestD = d01; outA = a01; outB = b01v; }
            if (d11 < bestD) { outA = a11; outB = b11v; }
            return;
        }

        float invW = rcp(wSum);
        outA = (a00  * w00 + a10  * w10 + a01  * w01 + a11  * w11) * invW;
        outB = (b00v * w00 + b10v * w10 + b01v * w01 + b11v * w11) * invW;
#endif
    }

    // ========================================================================
    //  PASS 4 — FULL-RES 8-LIGHT STUDIO COMPOSITE
    // ========================================================================
    float4 PS_Composite(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
    {
        float3 origSRGB = tex2D(ReShade::BackBuffer, uv).rgb;
        if (HSB_Active != 1)
            return float4(origSRGB, 1.0);

        float3 origLinear  = SRGBToLinear(origSRGB);
        float  rawDepth    = ReShade::GetLinearizedDepth(uv);
        float  centerDepth = GetCleanDepth(uv);
        int    debugView   = GetDebugView();
        float  skyCutoff   = GetSkyCutoff();

        if (debugView == 4)
        {
            float splitPos = GetSplitPosition();
            if (abs(uv.x - splitPos) < ReShade::PixelSize.x * 1.5)
                return float4(1.0, 1.0, 1.0, 1.0);
            if (uv.x < splitPos)
                return float4(origSRGB, 1.0);
        }

        if (debugView == 5)
        {
            float conf = tex2Dlod(sShadowMetaCur, float4(uv, 0, 0)).b;
            return float4(lerp(float3(0.08, 0.12, 0.30), float3(0.15, 0.95, 0.50), conf), 1.0);
        }

        // Engine v2.0 Phase 3A: Live G-Buffer Inspector (Left 70% = RGB, Right 30% = Alpha)
        if (debugView >= 6 && debugView <= 8)
        {
            if (HSB_HasGBuffer == 0)
            {
                float checker = step(0.5, frac((floor(pos.x * 0.0625) + floor(pos.y * 0.0625)) * 0.5));
                float3 standby = lerp(float3(0.18, 0.07, 0.05), float3(0.28, 0.12, 0.07), checker);
                return float4(lerp(origSRGB * 0.35, standby, 0.55), 1.0);
            }

            float4 gb = (debugView == 6)
                ? tex2Dlod(sHSGBuf0, float4(uv, 0, 0))
                : ((debugView == 7)
                    ? tex2Dlod(sHSGBuf1, float4(uv, 0, 0))
                    : tex2Dlod(sHSGBuf2, float4(uv, 0, 0)));

            const float alphaSplitX = 0.70;
            if (abs(uv.x - alphaSplitX) < ReShade::PixelSize.x * 1.5)
                return float4(0.20, 0.90, 1.00, 1.0);
            if (uv.x > alphaSplitX)
                return float4(gb.aaa, 1.0);
            return float4(saturate(gb.rgb), 1.0);
        }

        float3 anchorPos   = float3(0.0, 0.0, max(HSB_AnchorDepth, 0.2));
        float  effSceneDim = HSB_SceneDimming;
        float  effBgDim    = HSB_BackdropDimming;
        float  effBgStart  = HSB_BackdropStart;
        float  effBgRange  = HSB_BackdropRange;
        float  effExpEV    = HSB_MasterExposureEV;
        bool   showGizmos  = (HSB_ShowGizmos > 0.5);

        float3 combined;
        // Protect 1px hair strands (rawDepth) while sealing alpha-dither holes (centerDepth) BEFORE skyCutoff!
        float  neonDepth  = min(rawDepth, centerDepth);
        float  neonSceneZ = (neonDepth >= skyCutoff)
            ? 1e5
            : max(neonDepth * RESHADE_DEPTH_LINEARIZATION_FAR_PLANE * GetDepthScale(), 0.01);

        if (centerDepth >= skyCutoff)
        {
            if (debugView == 1) return float4(0.0, 0.0, 0.0, 1.0);
            if (debugView == 2) return float4(1.0, 1.0, 1.0, 1.0);
            if (debugView == 3) return float4(0.5, 0.5, 1.0, 1.0);

            combined = origLinear * (1.0 - effSceneDim) * (1.0 - effBgDim);
        }
        else
        {
            float3 viewPos   = GetViewPos(uv, centerDepth);
            float3 viewDir   = normalize(-viewPos);
            float3 normal    = normalize(tex2Dlod(sNormalV,   float4(uv, 0, 0)).xyz + 1e-6);
            float3 rawNormal = normalize(tex2Dlod(sNormalRaw, float4(uv, 0, 0)).xyz + 1e-6);

            bool   hasGbPixel = false;
            float3 gb0Raw     = float3(0.0, 0.0, 0.0);
            if (HSB_HasGBuffer != 0 && HSB_CamRight.w > 0.5)
            {
                gb0Raw = tex2Dlod(sHSGBuf0, float4(uv, 0, 0)).rgb;
                hasGbPixel = (dot(gb0Raw, gb0Raw) > 1e-4);
            }

            // When native G-Buffer normal is valid, skip depth-noise smoothing penalty so fine detail stays crisp
            float  normalVar = hasGbPixel ? 0.0 : saturate((1.0 - saturate(dot(rawNormal, normal))) * 2.5);

            float4 shadA, shadB;
            SampleUpsampledShadowsDual(uv, centerDepth, shadA, shadB);

            if (debugView == 2)
                return float4(shadA.rgb, 1.0);
            if (debugView == 3)
                return float4(normal * 0.5 + 0.5, 1.0);

            float lum = Luma(origLinear);
            float3 pseudoAlbedo = origLinear / max(pow(lum + 0.12, 0.35), 0.15);
            pseudoAlbedo = clamp(pseudoAlbedo, 0.0, 1.5);

            float3 chroma = origLinear / max(lum, 0.02);
            float skinMask = saturate((chroma.r - chroma.b) * 1.6) * saturate((chroma.r - chroma.g * 0.88) * 2.5);
            float skinAffinity   = lerp(0.18, 1.0, skinMask);
            float pixelRoughness = GetSurfaceRoughness();
            float pixelSpecMult  = 1.0;
            float hairZoneMask   = 0.0;

            if (hasGbPixel)
            {
                float4 gb1 = tex2Dlod(sHSGBuf1, float4(uv, 0, 0)); // R=Spec/Metal, G=Roughness, B=Skin SSS Mask, A=Material/Shading ID
                float3 gb2 = tex2Dlod(sHSGBuf2, float4(uv, 0, 0)).rgb; // Unlit Albedo (used for micro-AO & forward-hair mismatch check)

                // Exact FFXIV Dawntrail Hair detection using Material/Shading ID (RT1.a ~= 0) + non-skin (RT1.b low):
                // catches 100% of hair uniformly (both red & olive-green RT1 strands) without patchy mismatch!
                float2 hPx = ReShade::PixelSize * 1.5;
                float4 gb1L = tex2Dlod(sHSGBuf1, float4(uv + float2(-hPx.x,   0.0), 0, 0));
                float4 gb1R = tex2Dlod(sHSGBuf1, float4(uv + float2( hPx.x,   0.0), 0, 0));
                float4 gb1U = tex2Dlod(sHSGBuf1, float4(uv + float2(  0.0, -hPx.y), 0, 0));
                float4 gb1D = tex2Dlod(sHSGBuf1, float4(uv + float2(  0.0,  hPx.y), 0, 0));

                float hC = (1.0 - smoothstep(0.08, 0.22, gb1.a))  * (1.0 - smoothstep(0.22, 0.38, gb1.b));
                float hL = (1.0 - smoothstep(0.08, 0.22, gb1L.a)) * (1.0 - smoothstep(0.22, 0.38, gb1L.b));
                float hR = (1.0 - smoothstep(0.08, 0.22, gb1R.a)) * (1.0 - smoothstep(0.22, 0.38, gb1R.b));
                float hU = (1.0 - smoothstep(0.08, 0.22, gb1U.a)) * (1.0 - smoothstep(0.22, 0.38, gb1U.b));
                float hD = (1.0 - smoothstep(0.08, 0.22, gb1D.a)) * (1.0 - smoothstep(0.22, 0.38, gb1D.b));
                hairZoneMask = max(hC, max(max(hL, hR), max(hU, hD)) * 0.80);

                // Keep seamless pseudoAlbedo from BackBuffer everywhere so FFXIV's own baked shadows
                // (under bangs, chin, eyelids, cleavage, hair strands) and wispy transparent bang tips stay 100% seamless!
                // Use RT2 only to measure gameMicroAO and detect forward-transparent hair tips over forehead skin.
                float3 rawUnlitAlbedo  = max(SRGBToLinear(gb2), 0.015);
                float  litToUnlitRatio = saturate(Luma(origLinear) / max(Luma(rawUnlitAlbedo), 0.03));
                float  gameMicroAO     = lerp(0.30, 1.0, pow(litToUnlitRatio, 0.65));

                float3 origNormChroma  = origLinear / max(Luma(origLinear), 0.02);
                float3 gbNormChroma    = rawUnlitAlbedo / max(Luma(rawUnlitAlbedo), 0.02);
                float  chromaDiff      = length(origNormChroma - gbNormChroma);
                float  gbSurfaceMatch  = 1.0 - smoothstep(0.35, 0.95, chromaDiff);

                // Per-pixel roughness modulated by user's artistic Surface Roughness slider (neutral at 0.48);
                // uniform silky hair roughness across all hair strands (zero red-vs-green patching!).
                float roughBias = clamp(GetSurfaceRoughness() / 0.48, 0.30, 2.20);
                float baseRough = clamp(lerp(0.08, 0.96, gb1.g) * roughBias, 0.06, 0.98);
                float hairRough = clamp(0.56 * roughBias, 0.38, 0.82);
                pixelRoughness  = lerp(baseRough, hairRough, hairZoneMask);

                // Micro-normal specular AA (2 neighbor taps, zero derivative-in-branch hazard)
                float2 nPx = ReShade::PixelSize;
                float3 nR  = normalize(tex2Dlod(sNormalRaw, float4(uv + float2(nPx.x, 0.0), 0, 0)).xyz + 1e-6);
                float3 nD  = normalize(tex2Dlod(sNormalRaw, float4(uv + float2(0.0, nPx.y), 0, 0)).xyz + 1e-6);
                float  nDeriv = saturate((length(nR - normal) + length(nD - normal)) * 0.22);
                pixelRoughness = max(pixelRoughness, lerp(0.0, 0.26, nDeriv));

                // Per-pixel specular reflectance & true Skin SSS mask (gated on surface match so wispy bangs don't glow peach)
                float baseSpec = lerp(0.35, 1.45, gb1.r) * lerp(0.45, 1.0, gameMicroAO);
                pixelSpecMult  = lerp(baseSpec, 0.55, hairZoneMask);
                skinAffinity   = smoothstep(0.22, 0.65, gb1.b) * (1.0 - hairZoneMask) * lerp(0.25, 1.0, gbSurfaceMatch);
            }

            // FOV-invariant 8-neighbor geometric slope guard (works identically from FOV 10° telephoto to 80° wide!)
            float2 ePx = ReShade::PixelSize;
            float eL  = abs(ReShade::GetLinearizedDepth(uv + float2(-ePx.x,   0.0)) - centerDepth);
            float eR  = abs(ReShade::GetLinearizedDepth(uv + float2( ePx.x,   0.0)) - centerDepth);
            float eU  = abs(ReShade::GetLinearizedDepth(uv + float2(  0.0, -ePx.y)) - centerDepth);
            float eD  = abs(ReShade::GetLinearizedDepth(uv + float2(  0.0,  ePx.y)) - centerDepth);
            float eTL = abs(ReShade::GetLinearizedDepth(uv + float2(-ePx.x, -ePx.y)) - centerDepth);
            float eTR = abs(ReShade::GetLinearizedDepth(uv + float2( ePx.x, -ePx.y)) - centerDepth);
            float eBL = abs(ReShade::GetLinearizedDepth(uv + float2(-ePx.x,  ePx.y)) - centerDepth);
            float eBR = abs(ReShade::GetLinearizedDepth(uv + float2( ePx.x,  ePx.y)) - centerDepth);
            float pixelDepthUnit = max(centerDepth * tan(radians(GetFOV()) * 0.5) * 2.0 * ReShade::PixelSize.y, 1e-7);
            float edgeSlope = max(max(max(eL, eR), max(eU, eD)), max(max(eTL, eTR), max(eBL, eBR))) / pixelDepthUnit;
            float hairEdgeFactor = smoothstep(2.6, 8.0, edgeSlope);

            // Prevent 1-pixel bright alpha-hair fringe pixels from being amplified into white/cyan sparkles
            if ((!hasGbPixel || hairZoneMask > 0.20) && hairEdgeFactor > 0.05)
            {
                float lL = Luma(SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv + float2(-ePx.x, 0.0), 0, 0)).rgb));
                float lR = Luma(SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv + float2( ePx.x, 0.0), 0, 0)).rgb));
                float lU = Luma(SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv + float2(0.0, -ePx.y), 0, 0)).rgb));
                float lD = Luma(SRGBToLinear(tex2Dlod(ReShade::BackBuffer, float4(uv + float2(0.0,  ePx.y), 0, 0)).rgb));
                float medL = Median5(lL, lR, lU, lD, lum);
                if (lum > medL * 1.15 + 0.01)
                {
                    float scaleDown = lerp(1.0, (medL + 0.01) / max(lum, 0.01), hairEdgeFactor * 0.90);
                    pseudoAlbedo *= scaleDown;
                }
            }

            float distBehindSubject = viewPos.z - anchorPos.z;
            float bgMask = smoothstep(effBgStart, effBgStart + effBgRange, distBehindSubject);
            // Smoothly soften low-poly studio dome / backdrop normals far behind the subject (gentle when G-Buffer active)
            float bgDomeSmooth = smoothstep(max(effBgStart * 0.65, 0.45), effBgStart + effBgRange * 0.75, distBehindSubject);
            normal = normalize(lerp(normal, viewDir, bgDomeSmooth * (hasGbPixel ? 0.15 : 0.72)) + 1e-6);

            float shadArr[8] = { shadA.x, shadA.y, shadA.z, shadA.w, shadB.x, shadB.y, shadB.z, shadB.w };
            float3 studioLight = float3(0.0, 0.0, 0.0);
            int lightCount = clamp(HSB_LightCount, 0, HSL_MAX_LIGHTS);
            float effHairEdge = hasGbPixel ? (hairEdgeFactor * lerp(0.25, 0.92, hairZoneMask)) : hairEdgeFactor;

            [loop]
            for (int i = 0; i < lightCount; ++i)
            {
                ResolvedLight RL = ResolveLight(i);
                if (!RL.enabled || RL.intensity <= 0.001)
                    continue;

                float sv = (RL.shadowSlot >= 0 && RL.shadowSlot < 8) ? shadArr[RL.shadowSlot] : 1.0;
                studioLight += EvaluateStudioLight(viewPos, normal, viewDir, pseudoAlbedo, skinAffinity, pixelRoughness, pixelSpecMult, normalVar, effHairEdge, RL, sv);
            }

            studioLight *= exp2(effExpEV);
            float rolloff = GetHighlightRolloff();

            if (debugView == 1)
            {
                float3 onlyOut = studioLight / (1.0 + studioLight * rolloff * 0.5);
                return float4(LinearToSRGB(onlyOut), 1.0);
            }

            // Apply Backdrop Falloff to both ambient AND far backdrop studio light so low-poly domes stay silky clean
            float ambientMult = (1.0 - effSceneDim) * (1.0 - effBgDim * bgMask);
            float bgLightMult = 1.0 - effBgDim * bgMask * 0.80;

            combined = origLinear * ambientMult + studioLight * bgLightMult;
        }

        // Stage3D -> StudioLight Pipeline Sync: preserve already-lit Virtual Cyclorama from Stage3D
        // (immune to SceneDimming/old room walls) while rendering 3D Neon & Light Wireframes ON TOP of it!
        if (HSB_StageMask0.x > 0.5)
        {
            float stCut = HSB_StageMask0.y;
            float stFth = max(HSB_StageMask0.z, 0.005);
            float stDepthMask = smoothstep(stCut - stFth, stCut + stFth, neonSceneZ);
            float stFloorMask = 0.0;
            if (HSB_StageMask0.w > 0.5 && neonSceneZ < 1e4)
            {
                float3 stViewP = GetViewPos(uv, neonDepth);
                float3 stUp    = normalize(HSB_StageFloorUp.xyz + 1e-5);
                float  stLocY  = dot(stViewP - HSB_StageFloorPos.xyz, stUp);
                stFloorMask = (1.0 - smoothstep(-0.015, 0.035 + stFth * 0.18, stLocY)) * smoothstep(0.25, 0.55, neonSceneZ);
            }
            float stageBgMask = max(stDepthMask, stFloorMask);
            if (stageBgMask > 0.001)
            {
                combined = lerp(combined, origLinear, stageBgMask);
                if (stageBgMask > 0.5)
                    neonSceneZ = 1e5; // Replaced room walls must not clip 3D Neon or Light Wireframes in front of Cyclorama
            }
        }

        // Single unified Visible 3D Neon pass (never duplicated across sky/scene branches!)
        combined += EvaluateVisibleNeon(uv, neonSceneZ);

        float finalRolloff = GetHighlightRolloff();
        if (finalRolloff > 0.001)
        {
            float cLum = Luma(combined);
            float compressed = cLum / (1.0 + max(cLum - 0.8, 0.0) * finalRolloff * 0.65);
            combined *= compressed / max(cLum, 1e-5);
        }

        if (showGizmos)
        {
            int gCount = clamp(HSB_LightCount, 0, HSL_MAX_LIGHTS);
            [loop]
            for (int g = 0; g < gCount; ++g)
            {
                ResolvedLight RL = ResolveLight(g);
                combined = DrawLightGizmo(combined, uv, neonSceneZ, RL, GetGizmoPaletteColor(g), g == HSB_SelectedLight);
            }
        }

        return float4(LinearToSRGB(saturate(combined)), 1.0);
    }

    // ========================================================================
    //  TECHNIQUE
    // ========================================================================
    technique Helesthetic_StudioLight <
        ui_label = "Helesthetic Studio Light v1.6.3";
        ui_tooltip = "v1.6.3 - Pure Plugin-Driven 20-Light GPose Studio Renderer (8 Dynamic Shadow Slots, V-Ray Plane Light, Real IESNA LM-63 .ies Import, World-Locked C1-Smooth 3D Spiral/Double-Helix/Vortex Neon, Exact 3D Ring/Halo Neon, Stage3D Cyclorama Sync & 1px Hair-Safe Depth).";
    >
    {
        pass Normals
        {
            VertexShader = PostProcessVS;
            PixelShader  = PS_Normals;
            RenderTarget = TexNormalRaw;
        }
        pass NormalAtrous1
        {
            VertexShader = PostProcessVS;
            PixelShader  = PS_NormalAtrous1;
            RenderTarget = TexNormalH;
        }
        pass NormalAtrous2
        {
            VertexShader = PostProcessVS;
            PixelShader  = PS_NormalAtrous2;
            RenderTarget = TexNormalV;
        }
        pass NormalAtrous3
        {
            VertexShader = PostProcessVS;
            PixelShader  = PS_NormalAtrous3;
            RenderTarget = TexNormalH;
        }
        pass NormalAtrous4
        {
            VertexShader = PostProcessVS;
            PixelShader  = PS_NormalAtrous4;
            RenderTarget = TexNormalV;
        }
        pass Shadows
        {
            VertexShader  = PostProcessVS;
            PixelShader   = PS_Shadows;
            RenderTarget0 = TexShadowRawA;
            RenderTarget1 = TexShadowRawB;
        }
        pass ShadowTemporal
        {
            VertexShader  = PostProcessVS;
            PixelShader   = PS_ShadowTemporal;
            RenderTarget0 = TexShadowAccumA;
            RenderTarget1 = TexShadowAccumB;
            RenderTarget2 = TexShadowMetaCur;
        }
        pass ShadowSaveHistory
        {
            VertexShader  = PostProcessVS;
            PixelShader   = PS_ShadowSaveHistory;
            RenderTarget0 = TexShadowHistA;
            RenderTarget1 = TexShadowHistB;
            RenderTarget2 = TexShadowMetaHist;
        }
        pass ShadowBlurH
        {
            VertexShader  = PostProcessVS;
            PixelShader   = PS_ShadowBlurH;
            RenderTarget0 = TexShadowHA;
            RenderTarget1 = TexShadowHB;
        }
        pass ShadowBlurV
        {
            VertexShader  = PostProcessVS;
            PixelShader   = PS_ShadowBlurV;
            RenderTarget0 = TexShadowVA;
            RenderTarget1 = TexShadowVB;
        }
        pass Composite
        {
            VertexShader = PostProcessVS;
            PixelShader  = PS_Composite;
        }
    }
}
