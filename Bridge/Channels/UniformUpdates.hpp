#pragma once

// ============================================================================
//  UNIFORM RESOLUTION
// ============================================================================
static void ResolveStudioUniforms(effect_runtime *runtime)
{
    constexpr const char *FX = nullptr;

    g_u.technique = runtime->find_technique(FX, "Helesthetic_StudioLight");
    if (g_u.technique.handle == 0)
    {
        runtime->enumerate_techniques(FX, [](effect_runtime *rt, effect_technique tech) {
            if (g_u.technique.handle != 0)
                return;
            char name[256] = {};
            rt->get_technique_name(tech, name);
            if (std::strstr(name, "Helesthetic_StudioLight") != nullptr)
                g_u.technique = tech;
        });
    }

    g_u.active           = runtime->find_uniform_variable(FX, "HSB_Active");
    g_u.fov              = runtime->find_uniform_variable(FX, "HSB_FOV");
    g_u.depthScale       = runtime->find_uniform_variable(FX, "HSB_DepthScale");
    g_u.sceneDimming     = runtime->find_uniform_variable(FX, "HSB_SceneDimming");
    g_u.backdropDimming  = runtime->find_uniform_variable(FX, "HSB_BackdropDimming");
    g_u.backdropStart    = runtime->find_uniform_variable(FX, "HSB_BackdropStart");
    g_u.backdropRange    = runtime->find_uniform_variable(FX, "HSB_BackdropRange");
    g_u.anchorDepth      = runtime->find_uniform_variable(FX, "HSB_AnchorDepth");
    g_u.stateHash        = runtime->find_uniform_variable(FX, "HSB_StateHash");
    g_u.showGizmos       = runtime->find_uniform_variable(FX, "HSB_ShowGizmos");
    g_u.masterExposureEV = runtime->find_uniform_variable(FX, "HSB_MasterExposureEV");
    g_u.selectedLightIdx = runtime->find_uniform_variable(FX, "HSB_SelectedLight");
    g_u.lightCount       = runtime->find_uniform_variable(FX, "HSB_LightCount");

    g_u.mat0             = runtime->find_uniform_variable(FX, "HSB_Mat0");
    g_u.mat1             = runtime->find_uniform_variable(FX, "HSB_Mat1");
    g_u.mat2             = runtime->find_uniform_variable(FX, "HSB_Mat2");
    g_u.shadInt          = runtime->find_uniform_variable(FX, "HSB_ShadInt");
    g_u.shad0            = runtime->find_uniform_variable(FX, "HSB_Shad0");
    g_u.shad1            = runtime->find_uniform_variable(FX, "HSB_Shad1");

    g_u.arrPosInt        = runtime->find_uniform_variable(FX, "HSB_PosInt");
    g_u.arrTgtSize       = runtime->find_uniform_variable(FX, "HSB_TgtSize");
    g_u.arrColKelv       = runtime->find_uniform_variable(FX, "HSB_ColKelv");
    g_u.arrParams        = runtime->find_uniform_variable(FX, "HSB_Params");
    g_u.arrShadCfg       = runtime->find_uniform_variable(FX, "HSB_ShadCfg");
    g_u.arrFlags         = runtime->find_uniform_variable(FX, "HSB_Flags");
    const uint64_t prevIesHandle = g_u.arrIesLut.handle;
    g_u.arrIesLut        = runtime->find_uniform_variable(FX, "HSB_IesLUT");
    g_u.hasGBuffer       = runtime->find_uniform_variable(FX, "HSB_HasGBuffer");
    g_u.camRight         = runtime->find_uniform_variable(FX, "HSB_CamRight");
    g_u.camUp            = runtime->find_uniform_variable(FX, "HSB_CamUp");
    g_u.camFwd           = runtime->find_uniform_variable(FX, "HSB_CamFwd");

    if (!g_u.resolved || g_u.arrIesLut.handle != prevIesHandle)
        g_iesLastSeq = 0; // Force fresh IES LUT upload only after reload / handle change
    g_u.resolved = true;
}

static void ResolveColorUniforms(effect_runtime *runtime)
{
    constexpr const char *FX = nullptr;

    g_cu.technique = runtime->find_technique(FX, "Helesthetic_ColorStudio");
    if (g_cu.technique.handle == 0)
    {
        runtime->enumerate_techniques(FX, [](effect_runtime *rt, effect_technique tech) {
            if (g_cu.technique.handle != 0)
                return;
            char name[256] = {};
            rt->get_technique_name(tech, name);
            if (std::strstr(name, "Helesthetic_ColorStudio") != nullptr)
                g_cu.technique = tech;
        });
    }

    g_cu.active         = runtime->find_uniform_variable(FX, "HCB_Active");
    g_cu.masterStrength = runtime->find_uniform_variable(FX, "HCB_MasterStrength");
    g_cu.modesInt       = runtime->find_uniform_variable(FX, "HCB_ModesInt");
    g_cu.diagFloat      = runtime->find_uniform_variable(FX, "HCB_DiagFloat");

    g_cu.camMat0        = runtime->find_uniform_variable(FX, "HCB_CamMat0");
    g_cu.camMat1        = runtime->find_uniform_variable(FX, "HCB_CamMat1");
    g_cu.camMat2        = runtime->find_uniform_variable(FX, "HCB_CamMat2");
    g_cu.camTone        = runtime->find_uniform_variable(FX, "HCB_CamTone");
    g_cu.camBW          = runtime->find_uniform_variable(FX, "HCB_CamBW");
    g_cu.camOptics      = runtime->find_uniform_variable(FX, "HCB_CamOptics");
    g_cu.camHal0        = runtime->find_uniform_variable(FX, "HCB_CamHal0");
    g_cu.camHal1        = runtime->find_uniform_variable(FX, "HCB_CamHal1");
    g_cu.camTint        = runtime->find_uniform_variable(FX, "HCB_CamTint");
    g_cu.camCalib       = runtime->find_uniform_variable(FX, "HCB_CamCalib");

    g_cu.prim0          = runtime->find_uniform_variable(FX, "HCB_Prim0");
    g_cu.prim1          = runtime->find_uniform_variable(FX, "HCB_Prim1");
    g_cu.prim2          = runtime->find_uniform_variable(FX, "HCB_Prim2");

    g_cu.wheelLift      = runtime->find_uniform_variable(FX, "HCB_WheelLift");
    g_cu.wheelGamma     = runtime->find_uniform_variable(FX, "HCB_WheelGamma");
    g_cu.wheelGain      = runtime->find_uniform_variable(FX, "HCB_WheelGain");

    g_cu.finishInt      = runtime->find_uniform_variable(FX, "HCB_FinishInt");
    g_cu.finish0        = runtime->find_uniform_variable(FX, "HCB_Finish0");
    g_cu.finish1        = runtime->find_uniform_variable(FX, "HCB_Finish1");
    g_cu.userHSL        = runtime->find_uniform_variable(FX, "HCB_UserHSL");
    const uint64_t prevCurveHandle = g_cu.curveLUT.handle;
    g_cu.curveLUT       = runtime->find_uniform_variable(FX, "HCB_CurveLUT");
    g_cu.hasHdrScene    = runtime->find_uniform_variable(FX, "HCB_HasHdrScene");
    g_cu.hdrInspector   = runtime->find_uniform_variable(FX, "HCB_HdrInspector");

    if (!g_cu.resolved || g_cu.curveLUT.handle != prevCurveHandle)
        g_cCurveDirty = true;
    g_cu.resolved = true;
}

static void ResolveOpticsUniforms(effect_runtime *runtime)
{
    constexpr const char *FX = nullptr;

    g_ou.technique = runtime->find_technique(FX, "Helesthetic_OpticsDOF");
    if (g_ou.technique.handle == 0)
    {
        runtime->enumerate_techniques(FX, [](effect_runtime *rt, effect_technique tech) {
            if (g_ou.technique.handle != 0)
                return;
            char name[256] = {};
            rt->get_technique_name(tech, name);
            if (std::strstr(name, "Helesthetic_OpticsDOF") != nullptr)
                g_ou.technique = tech;
        });
    }

    g_ou.active   = runtime->find_uniform_variable(FX, "HDB_Active");
    g_ou.lens0    = runtime->find_uniform_variable(FX, "HDB_Lens0");
    g_ou.lens1    = runtime->find_uniform_variable(FX, "HDB_Lens1");
    g_ou.focus0   = runtime->find_uniform_variable(FX, "HDB_Focus0");
    g_ou.focusInt = runtime->find_uniform_variable(FX, "HDB_FocusInt");
    g_ou.bokeh0      = runtime->find_uniform_variable(FX, "HDB_Bokeh0");
    g_ou.bokeh1      = runtime->find_uniform_variable(FX, "HDB_Bokeh1");
    g_ou.bokehInt    = runtime->find_uniform_variable(FX, "HDB_BokehInt");
    g_ou.portrait0   = runtime->find_uniform_variable(FX, "HDB_Portrait0");
    g_ou.hasHdrScene = runtime->find_uniform_variable(FX, "HDB_HasHdrScene");

    g_ou.resolved = true;
}

static void ResolveSsgiUniforms(effect_runtime *runtime)
{
    constexpr const char *FX = nullptr;

    g_gu.technique = runtime->find_technique(FX, "Helesthetic_SSGI_Studio");
    if (g_gu.technique.handle == 0)
    {
        runtime->enumerate_techniques(FX, [](effect_runtime *rt, effect_technique tech) {
            if (g_gu.technique.handle != 0)
                return;
            char name[256] = {};
            rt->get_technique_name(tech, name);
            if (std::strstr(name, "Helesthetic_SSGI_Studio") != nullptr)
                g_gu.technique = tech;
        });
    }

    g_gu.active   = runtime->find_uniform_variable(FX, "HSG_Active");
    g_gu.gi0      = runtime->find_uniform_variable(FX, "HSG_GI0");
    g_gu.gi1      = runtime->find_uniform_variable(FX, "HSG_GI1");
    g_gu.ray0     = runtime->find_uniform_variable(FX, "HSG_Ray0");
    g_gu.ray1     = runtime->find_uniform_variable(FX, "HSG_Ray1");
    g_gu.denoise0 = runtime->find_uniform_variable(FX, "HSG_Denoise0");
    g_gu.fade0      = runtime->find_uniform_variable(FX, "HSG_Fade0");
    g_gu.modesInt   = runtime->find_uniform_variable(FX, "HSG_ModesInt");
    g_gu.hasGBuffer = runtime->find_uniform_variable(FX, "HSG_HasGBuffer");
    g_gu.camRight   = runtime->find_uniform_variable(FX, "HSG_CamRight");
    g_gu.camUp      = runtime->find_uniform_variable(FX, "HSG_CamUp");
    g_gu.camFwd     = runtime->find_uniform_variable(FX, "HSG_CamFwd");

    g_gu.resolved = true;
}

static void ResolveGodRaysUniforms(effect_runtime *runtime)
{
    constexpr const char *FX_NAME = "Helesthetic_GodRays.fx";
    constexpr const char *FX      = nullptr;

    g_ru.technique = runtime->find_technique(FX_NAME, "GodRays");
    if (g_ru.technique.handle == 0)
        g_ru.technique = runtime->find_technique(FX, "GodRays");

    if (g_ru.technique.handle == 0)
    {
        runtime->enumerate_techniques(FX, [](effect_runtime *rt, effect_technique tech) {
            if (g_ru.technique.handle != 0)
                return;
            char name[256] = {};
            rt->get_technique_name(tech, name);
            if (std::strcmp(name, "GodRays") == 0 || std::strstr(name, "GodRays") != nullptr)
                g_ru.technique = tech;
        });
    }

    g_ru.active   = runtime->find_uniform_variable(FX, "HGR_Active");
    g_ru.source0  = runtime->find_uniform_variable(FX, "HGR_Source0");
    g_ru.ray0     = runtime->find_uniform_variable(FX, "HGR_Ray0");
    g_ru.color0   = runtime->find_uniform_variable(FX, "HGR_Color0");
    g_ru.thresh0  = runtime->find_uniform_variable(FX, "HGR_Thresh0");
    g_ru.depth0   = runtime->find_uniform_variable(FX, "HGR_Depth0");
    g_ru.flagsInt = runtime->find_uniform_variable(FX, "HGR_FlagsInt");

    g_ru.resolved = true;
}

static void ResolveVertPrevUniforms(effect_runtime *runtime)
{
    constexpr const char *FX_NAME = "Helesthetic_VerticalPreview.fx";
    constexpr const char *FX      = nullptr;

    g_vu.technique = runtime->find_technique(FX_NAME, "Helesthetic_VerticalPreview");
    if (g_vu.technique.handle == 0)
        g_vu.technique = runtime->find_technique(FX, "Helesthetic_VerticalPreview");

    g_vu.active   = runtime->find_uniform_variable(FX, "HVP_Active");
    g_vu.params0  = runtime->find_uniform_variable(FX, "HVP_Params0");
    g_vu.params1  = runtime->find_uniform_variable(FX, "HVP_Params1");
    g_vu.modesInt = runtime->find_uniform_variable(FX, "HVP_ModesInt");

    g_vu.resolved = true;
}

static effect_runtime *g_lastRuntime = nullptr;

static void ResetUniformCachesForRuntime(effect_runtime *runtime)
{
    g_u = {};
    g_cu = {};
    g_ou = {};
    g_gu = {};
    g_ru = {};
    g_vu = {};
    g_cCurveDirty = true;
    g_iesLastSeq = 0;
    g_lastRuntime = runtime;
}

static void OnReloadedEffects(effect_runtime *runtime)
{
    CallbackGuard guard;
    if (!guard.entered || runtime == nullptr) return;

    ResetUniformCachesForRuntime(runtime);
    ResolveStudioUniforms(runtime);
    ResolveColorUniforms(runtime);
    ResolveOpticsUniforms(runtime);
    ResolveSsgiUniforms(runtime);
    ResolveGodRaysUniforms(runtime);
    ResolveVertPrevUniforms(runtime);
    g_reloadCompletedCount.fetch_add(1u, std::memory_order_acq_rel);
}

// ============================================================================
//  UNIFORM SETTERS
// ============================================================================
static void SetFloat1(effect_runtime *rt, effect_uniform_variable v, float x)
{
    if (v.handle != 0) rt->set_uniform_value_float(v, &x, 1);
}

static void SetFloat4(effect_runtime *rt, effect_uniform_variable v, float x, float y, float z, float w)
{
    if (v.handle != 0)
    {
        const float vals[4] = { x, y, z, w };
        rt->set_uniform_value_float(v, vals, 4);
    }
}

static void SetInt1(effect_runtime *rt, effect_uniform_variable v, int32_t x)
{
    if (v.handle != 0) rt->set_uniform_value_int(v, &x, 1);
}

static void SetInt4(effect_runtime *rt, effect_uniform_variable v, int32_t x, int32_t y, int32_t z, int32_t w)
{
    if (v.handle != 0)
    {
        const int32_t vals[4] = { x, y, z, w };
        rt->set_uniform_value_int(v, vals, 4);
    }
}

static HSBridgeDataV4 g_lastStudioSnap = {};
static bool           g_hasLastStudioSnap = false;
static HCBridgeDataV1 g_lastColorSnap = {};
static bool           g_hasLastColorSnap = false;
static HOBridgeDataV1 g_lastOpticsSnap = {};
static bool           g_hasLastOpticsSnap = false;
static HGBridgeDataV1 g_lastSsgiSnap = {};
static bool           g_hasLastSsgiSnap = false;
static HGRBridgeDataV1 g_lastGodRaysSnap = {};
static bool            g_hasLastGodRaysSnap = false;

static void SetFloat4Sanitized(effect_runtime *rt, effect_uniform_variable v, const float vals[4], float lo, float hi, float fb = 0.0f)
{
    if (v.handle != 0)
    {
        const float clean[4] = {
            SafeFloat(vals[0], lo, hi, fb),
            SafeFloat(vals[1], lo, hi, fb),
            SafeFloat(vals[2], lo, hi, fb),
            SafeFloat(vals[3], lo, hi, fb),
        };
        rt->set_uniform_value_float(v, clean, 4);
    }
}

// ============================================================================
//  PER-FRAME UPDATE: CHANNEL 1 (STUDIO LIGHT)
// ============================================================================
static void UpdateStudioChannel(effect_runtime *runtime, uint32_t frameTick)
{
    if (!g_u.resolved || (g_u.active.handle == 0 && (frameTick % 60u) == 0u))
        ResolveStudioUniforms(runtime);

    if (g_u.active.handle == 0)
        return;

    if (g_shmView == nullptr)
    {
        if ((frameTick % 30u) == 1u)
            TryOpenSharedMemory();

        if (g_shmView == nullptr)
        {
            SetInt1(runtime, g_u.active, 0);
            return;
        }
    }

    HSBridgeDataV4 snap;
    if (TryReadSeqlock(g_shmView, snap))
    {
        g_lastStudioSnap = snap;
        g_hasLastStudioSnap = true;
    }
    else if (g_hasLastStudioSnap)
    {
        snap = g_lastStudioSnap;
    }
    else
    {
        SetInt1(runtime, g_u.active, 0);
        return;
    }

    if (snap.magic != HS_IPC_MAGIC || snap.version != HS_IPC_VERSION)
    {
        SetInt1(runtime, g_u.active, 0);
        return;
    }

    if (snap.sequence != g_lastSeq)
    {
        g_lastSeq = snap.sequence;
        g_staleFrames = 0;
    }
    else if (g_staleFrames < 1000)
    {
        ++g_staleFrames;
    }

    const int32_t bridgeState = (g_staleFrames < 90) ? SafeInt(static_cast<int32_t>(snap.active), 0, 2) : 0;
    SetInt1(runtime, g_u.active, bridgeState);

    if (bridgeState != 1)
        return;

    SetFloat1(runtime, g_u.fov,              SafeFloat(snap.fovDegrees, 10.0f, 150.0f, 45.0f));
    SetFloat1(runtime, g_u.depthScale,       SafeFloat(snap.depthScale, 0.001f, 50.0f, 0.1f));
    SetFloat1(runtime, g_u.sceneDimming,     SafeFloat(snap.sceneDimming, 0.0f, 1.0f, 0.0f));
    SetFloat1(runtime, g_u.backdropDimming,  SafeFloat(snap.backdropDimming, 0.0f, 1.0f, 0.0f));
    SetFloat1(runtime, g_u.backdropStart,    SafeFloat(snap.backdropStart, 0.0f, 50.0f, 1.5f));
    SetFloat1(runtime, g_u.backdropRange,    SafeFloat(snap.backdropRange, 0.05f, 50.0f, 4.0f));
    SetFloat1(runtime, g_u.anchorDepth,      SafeFloat(snap.anchorDepth, 0.05f, 500.0f, 3.0f));
    SetFloat1(runtime, g_u.stateHash,        SafeFloatFinite(snap.stateHash, 0.0f));
    SetFloat1(runtime, g_u.showGizmos,       SafeFloat(snap.showShaderGizmos, 0.0f, 1.0f, 0.0f));
    SetFloat1(runtime, g_u.masterExposureEV, SafeFloat(snap.masterExposureEV, -5.0f, 5.0f, 0.0f));
    SetInt1  (runtime, g_u.selectedLightIdx, SafeInt(snap.selectedLightIdx, -1, HS_MAX_LIGHTS - 1));
    const int32_t clampedCount = SafeInt(snap.lightCount, 0, HS_MAX_LIGHTS);
    SetInt1  (runtime, g_u.lightCount,       clampedCount);

    SetFloat4(runtime, g_u.mat0,
        SafeFloat(snap.specularStrength, 0.0f, 4.0f, 0.45f),
        SafeFloat(snap.surfaceRoughness, 0.05f, 1.0f, 0.48f),
        SafeFloat(snap.wrapDiffuse, 0.0f, 1.0f, 0.22f),
        SafeFloat(snap.backlightOcclusion, 0.0f, 1.0f, 0.80f));
    SetFloat4(runtime, g_u.mat1,
        SafeFloat(snap.skinSSSStrength, 0.0f, 2.0f, 0.28f),
        SafeFloat(snap.skinSSSColor[0], 0.0f, 1.0f, 0.95f),
        SafeFloat(snap.skinSSSColor[1], 0.0f, 1.0f, 0.32f),
        SafeFloat(snap.skinSSSColor[2], 0.0f, 1.0f, 0.16f));
    SetFloat4(runtime, g_u.mat2,
        SafeFloat(snap.highlightRolloff, 0.0f, 2.0f, 0.65f),
        SafeFloat(snap.normalSmoothRadius, 0.0f, 5.0f, 1.40f),
        SafeFloat(snap.normalEdgePreserve, 0.1f, 16.0f, 2.00f),
        0.0f);
    SetInt4  (runtime, g_u.shadInt,
        SafeInt(snap.enableProgressiveShadows, 0, 1),
        SafeInt(snap.maxAccumFrames, 1, 64),
        SafeInt(snap.shadowSteps, 4, 48),
        SafeInt(snap.debugView, 0, 16));
    SetFloat4(runtime, g_u.shad0,
        SafeFloat(snap.penumbraScale, 0.0f, 4.0f, 1.0f),
        SafeFloat(snap.shadowMaxDistance, 0.05f, 20.0f, 1.6f),
        SafeFloat(snap.shadowThickness, 0.005f, 2.0f, 0.16f),
        SafeFloat(snap.shadowBias, 0.0f, 0.5f, 0.022f));
    SetFloat4(runtime, g_u.shad1,
        SafeFloat(snap.shadowStrength, 0.0f, 1.0f, 0.92f),
        SafeFloat(snap.shadowBlurRadius, 0.0f, 6.0f, 1.5f),
        SafeFloat(snap.skyCutoff, 0.5f, 1.0f, 0.985f),
        SafeFloat(snap.splitPosition, 0.0f, 1.0f, 0.5f));

    for (int i = 0; i < clampedCount; ++i)
    {
        const HSBridgeLightV4 &L = snap.lights[i];

        const float   posInt[4]  = {
            SafeFloatFinite(L.viewPos[0]), SafeFloatFinite(L.viewPos[1]), SafeFloatFinite(L.viewPos[2]),
            SafeFloat(L.intensity, 0.0f, 25.0f, 0.0f)
        };
        const float   tgtSize[4] = {
            SafeFloatFinite(L.viewTarget[0]), SafeFloatFinite(L.viewTarget[1]), SafeFloatFinite(L.viewTarget[2]),
            SafeFloat(L.size, 0.005f, 20.0f, 1.0f)
        };
        const float   colKelv[4] = {
            SafeFloat(L.color[0], 0.0f, 4.0f, 1.0f), SafeFloat(L.color[1], 0.0f, 4.0f, 1.0f), SafeFloat(L.color[2], 0.0f, 4.0f, 1.0f),
            SafeFloat(L.kelvin, 1000.0f, 20000.0f, 5200.0f)
        };
        const float   params[4]  = {
            SafeFloat(L.range, 0.1f, 100.0f, 12.0f),
            SafeFloat(L.spotAngle, -180.0f, 180.0f, 35.0f),
            SafeFloat(L.spotSoftness, 0.0f, 10.0f, 0.45f),
            SafeFloat(L.visibleGlow, 0.0f, 10.0f, 0.0f)
        };
        const float   shadCfg[4] = {
            SafeFloat(L.shadowStrength, 0.0f, 1.0f, 0.95f),
            SafeFloat(L.shadowSoftness, 0.0f, 4.0f, 1.0f),
            SafeFloat(L.wrapSoftness, 0.0f, 1.0f, 0.5f),
            SafeFloatFinite(L.extraParam, 0.0f)
        };
        const int32_t flags[4]   = {
            SafeInt(L.enabled, 0, 1),
            SafeInt(L.type, 0, 9),
            SafeInt(L.gobo, 0, 8),
            SafeInt(L.castShadow, -1, 7)
        };

        if (g_u.arrPosInt.handle  != 0) runtime->set_uniform_value_float(g_u.arrPosInt,  posInt,  4, static_cast<size_t>(i));
        if (g_u.arrTgtSize.handle != 0) runtime->set_uniform_value_float(g_u.arrTgtSize, tgtSize, 4, static_cast<size_t>(i));
        if (g_u.arrColKelv.handle != 0) runtime->set_uniform_value_float(g_u.arrColKelv, colKelv, 4, static_cast<size_t>(i));
        if (g_u.arrParams.handle  != 0) runtime->set_uniform_value_float(g_u.arrParams,  params,  4, static_cast<size_t>(i));
        if (g_u.arrShadCfg.handle != 0) runtime->set_uniform_value_float(g_u.arrShadCfg, shadCfg, 4, static_cast<size_t>(i));
        if (g_u.arrFlags.handle   != 0) runtime->set_uniform_value_int  (g_u.arrFlags,   flags,   4, static_cast<size_t>(i));
    }

    // Companion IES Photometric LUT upload (only uploads when sequence changes!)
    if (g_u.arrIesLut.handle != 0)
    {
        if (g_iesShmView == nullptr && (frameTick % 30u) == 5u)
            TryOpenIesSharedMemory();

        if (g_iesShmView != nullptr)
        {
            HSIesDataV1 iesSnap;
            if (TryReadSeqlock(g_iesShmView, iesSnap) &&
                iesSnap.magic == HI_IPC_MAGIC && iesSnap.version == HI_IPC_VERSION && iesSnap.sequence != g_iesLastSeq)
            {
                g_iesLastSeq = iesSnap.sequence;
                // Upload 4 slots x 8 float4 = 32 float4 vectors (clamped finite [0..1])
                for (int s = 0; s < HI_MAX_SLOTS; ++s)
                {
                    for (int q = 0; q < 8; ++q)
                    {
                        const float quad[4] = {
                            SafeFloat(iesSnap.lut[s][q * 4 + 0], 0.0f, 1.0f, 0.0f),
                            SafeFloat(iesSnap.lut[s][q * 4 + 1], 0.0f, 1.0f, 0.0f),
                            SafeFloat(iesSnap.lut[s][q * 4 + 2], 0.0f, 1.0f, 0.0f),
                            SafeFloat(iesSnap.lut[s][q * 4 + 3], 0.0f, 1.0f, 0.0f),
                        };
                        const size_t idx = static_cast<size_t>(s * 8 + q);
                        runtime->set_uniform_value_float(g_u.arrIesLut, quad, 4, idx);
                    }
                }
            }
        }
    }
}

// ============================================================================
//  PER-FRAME UPDATE: CHANNEL 2 (COLOR STUDIO)
// ============================================================================
static void UpdateColorChannel(effect_runtime *runtime, uint32_t frameTick)
{
    if (!g_cu.resolved || (g_cu.active.handle == 0 && (frameTick % 60u) == 15u))
        ResolveColorUniforms(runtime);

    if (g_cu.active.handle == 0)
        return;

    if (g_cShmView == nullptr)
    {
        if ((frameTick % 30u) == 15u)
            TryOpenColorSharedMemory();

        if (g_cShmView == nullptr)
        {
            SetInt1(runtime, g_cu.active, 0);
            return;
        }
    }

    HCBridgeDataV1 snap;
    if (TryReadSeqlock(g_cShmView, snap))
    {
        g_lastColorSnap = snap;
        g_hasLastColorSnap = true;
    }
    else if (g_hasLastColorSnap)
    {
        snap = g_lastColorSnap;
    }
    else
    {
        SetInt1(runtime, g_cu.active, 0);
        return;
    }

    if (snap.magic != HC_IPC_MAGIC || snap.version != HC_IPC_VERSION)
    {
        SetInt1(runtime, g_cu.active, 0);
        return;
    }

    if (snap.sequence != g_cLastSeq)
    {
        g_cLastSeq = snap.sequence;
        g_cStaleFrames = 0;
    }
    else if (g_cStaleFrames < 1000)
    {
        ++g_cStaleFrames;
    }

    // 0 = Offline or Disabled (zero-cost passthrough), 1 = Active Grading
    const int32_t colorState = (g_cStaleFrames < 90) ? SafeInt(static_cast<int32_t>(snap.active), 0, 1) : 0;
    SetInt1(runtime, g_cu.active, colorState);

    if (colorState != 1)
        return;

    SetFloat1(runtime, g_cu.masterStrength, SafeFloat(snap.masterStrength, 0.0f, 1.0f, 1.0f));
    SetInt4  (runtime, g_cu.modesInt,
        SafeInt(snap.splitMode, 0, 3),
        SafeInt(snap.showClipping, 0, 1),
        SafeInt(snap.curveMode, 0, 2),
        SafeInt(snap.masterBlendMode, 0, 2));
    SetFloat4(runtime, g_cu.diagFloat,
        SafeFloat(snap.splitPos, 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.clipShadow, 0.0f, 0.5f, 0.005f),
        SafeFloat(snap.clipHighlight, 0.0f, 0.5f, 0.005f),
        snap.enableDither ? 1.0f : 0.0f);

    // Stage 1: Universal Camera ISP
    SetFloat4Sanitized(runtime, g_cu.camMat0,   snap.camMat0,   -10.0f, 10.0f, 0.0f);
    SetFloat4Sanitized(runtime, g_cu.camMat1,   snap.camMat1,   -10.0f, 10.0f, 0.0f);
    SetFloat4Sanitized(runtime, g_cu.camMat2,   snap.camMat2,   -10.0f, 10.0f, 0.0f);
    SetFloat4Sanitized(runtime, g_cu.camTone,   snap.camTone,    -4.0f,  4.0f, 0.0f);
    SetFloat4Sanitized(runtime, g_cu.camBW,     snap.camBW,      -4.0f,  4.0f, 0.0f);
    SetFloat4Sanitized(runtime, g_cu.camOptics, snap.camOptics,  -4.0f,  4.0f, 0.0f);
    SetFloat4Sanitized(runtime, g_cu.camHal0,   snap.camHal0,     0.0f, 10.0f, 0.0f);
    SetFloat4Sanitized(runtime, g_cu.camHal1,   snap.camHal1,    -2.0f,  2.0f, 0.0f);
    SetFloat4Sanitized(runtime, g_cu.camTint,   snap.camTint,    -2.0f,  4.0f, 0.0f);

    if (g_cu.camCalib.handle != 0)
    {
        for (int i = 0; i < HC_CALIB_BANDS; ++i)
        {
            const float band[4] = {
                SafeFloat(snap.camCalib[i][0], -2.0f, 2.0f, 0.0f),
                SafeFloat(snap.camCalib[i][1], -2.0f, 2.0f, 0.0f),
                SafeFloat(snap.camCalib[i][2], -2.0f, 2.0f, 0.0f),
                0.0f,
            };
            runtime->set_uniform_value_float(g_cu.camCalib, band, 4, static_cast<size_t>(i));
        }
    }

    // Stage 2: Primary Grading & Clarity
    SetFloat4Sanitized(runtime, g_cu.prim0, snap.prim0, -6.0f, 6.0f, 0.0f);
    SetFloat4Sanitized(runtime, g_cu.prim1, snap.prim1, -4.0f, 4.0f, 0.0f);
    SetFloat4(runtime, g_cu.prim2,
        SafeFloat(snap.prim2[0], -2.0f, 2.0f, 0.0f),
        SafeFloat(snap.prim2[1], -2.0f, 2.0f, 0.0f),
        SafeFloat(snap.prim2[2],  0.2f, 6.0f, 1.75f),
        SafeFloat(snap.prim2[3],  0.0f, 1.0f, 0.65f));

    // Stage 3 & 4: Wheels, Vibrance/Sat, User HSL, Filmic & Soft Light
    SetFloat4(runtime, g_cu.wheelLift,
        SafeFloat(snap.wheelLift[0], 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.wheelLift[1], 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.wheelLift[2], 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.wheelLift[3], 0.0f, 2.0f, 0.35f));
    SetFloat4(runtime, g_cu.wheelGamma,
        SafeFloat(snap.wheelGamma[0], 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.wheelGamma[1], 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.wheelGamma[2], 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.wheelGamma[3], -2.0f, 2.0f, 0.0f));
    SetFloat4(runtime, g_cu.wheelGain,
        SafeFloat(snap.wheelGain[0], 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.wheelGain[1], 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.wheelGain[2], 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.wheelGain[3], -2.0f, 2.0f, 0.0f));

    SetInt4  (runtime, g_cu.finishInt, SafeInt(snap.enableUserHSL, 0, 1), SafeInt(snap.tonemapMode, 0, 4), 0, 0);
    SetFloat4(runtime, g_cu.finish0,   SafeFloat(snap.tonemapBlend, 0.0f, 1.0f, 1.0f), SafeFloat(snap.softLightOpacity, 0.0f, 1.0f, 0.0f), 0.0f, 0.0f);
    SetFloat4Sanitized(runtime, g_cu.finish1, snap.softLightCfg, 0.0f, 2.0f, 0.0f);

    if (g_cu.userHSL.handle != 0)
    {
        for (int i = 0; i < HC_CALIB_BANDS; ++i)
        {
            const float band[4] = {
                SafeFloat(snap.userHSL[i][0], -1.0f, 1.0f, 0.0f),
                SafeFloat(snap.userHSL[i][1], -1.0f, 1.0f, 0.0f),
                SafeFloat(snap.userHSL[i][2], -1.0f, 1.0f, 0.0f),
                0.0f,
            };
            runtime->set_uniform_value_float(g_cu.userHSL, band, 4, static_cast<size_t>(i));
        }
    }

    // Stage 5: 65-Step Spline Curve LUT (uploaded lazily only when curveSequence changes or after reload)
    if (g_cu.curveLUT.handle != 0 && (g_cCurveDirty || snap.curveSequence != g_cLastCurveSeq))
    {
        for (int i = 0; i < HC_CURVE_SAMPLES; ++i)
        {
            const float fallback = static_cast<float>(i) / 64.0f;
            const float lutEntry[4] = {
                SafeFloat(snap.curveLUT[i][0], 0.0f, 1.0f, fallback),
                SafeFloat(snap.curveLUT[i][1], 0.0f, 1.0f, fallback),
                SafeFloat(snap.curveLUT[i][2], 0.0f, 1.0f, fallback),
                SafeFloat(snap.curveLUT[i][3], 0.0f, 1.0f, fallback),
            };
            runtime->set_uniform_value_float(g_cu.curveLUT, lutEntry, 4, static_cast<size_t>(i));
        }
        g_cLastCurveSeq = snap.curveSequence;
        g_cCurveDirty = false;
    }
}

// ============================================================================
//  PER-FRAME UPDATE: CHANNEL 3 (OPTICS DOF)
// ============================================================================
static void UpdateOpticsChannel(effect_runtime *runtime, uint32_t frameTick)
{
    if (!g_ou.resolved || (g_ou.active.handle == 0 && (frameTick % 60u) == 30u))
        ResolveOpticsUniforms(runtime);

    if (g_ou.active.handle == 0)
        return;

    if (g_oShmView == nullptr)
    {
        if ((frameTick % 30u) == 21u)
            TryOpenOpticsSharedMemory();

        if (g_oShmView == nullptr)
        {
            SetInt1(runtime, g_ou.active, 0);
            return;
        }
    }

    HOBridgeDataV1 snap;
    if (TryReadSeqlock(g_oShmView, snap))
    {
        g_lastOpticsSnap = snap;
        g_hasLastOpticsSnap = true;
    }
    else if (g_hasLastOpticsSnap)
    {
        snap = g_lastOpticsSnap;
    }
    else
    {
        SetInt1(runtime, g_ou.active, 0);
        return;
    }

    if (snap.magic != HO_IPC_MAGIC || snap.version != HO_IPC_VERSION)
    {
        SetInt1(runtime, g_ou.active, 0);
        return;
    }

    if (snap.sequence != g_oLastSeq)
    {
        g_oLastSeq = snap.sequence;
        g_oStaleFrames = 0;
    }
    else if (g_oStaleFrames < 1000)
    {
        ++g_oStaleFrames;
    }

    const int32_t dofState = (g_oStaleFrames < 90) ? SafeInt(static_cast<int32_t>(snap.active), 0, 1) : 0;
    SetInt1(runtime, g_ou.active, dofState);

    if (dofState != 1)
        return;

    SetFloat4(runtime, g_ou.lens0,
        SafeFloat(snap.lens0[0], 8.0f, 300.0f, 50.0f),
        SafeFloat(snap.lens0[1], 0.5f, 32.0f, 2.0f),
        SafeFloat(snap.lens0[2], 8.0f, 80.0f, 36.0f),
        SafeFloat(snap.lens0[3], 1.0f, 1000.0f, 120.0f));
    SetFloat4(runtime, g_ou.lens1,
        SafeFloat(snap.lens1[0], 0.0f, 4.0f, 0.48f),
        SafeFloat(snap.lens1[1], 0.0f, 96.0f, 36.0f),
        SafeFloat(snap.lens1[2], 0.05f, 500.0f, 3.0f),
        SafeFloat(snap.lens1[3], 0.1f, 60.0f, 7.0f));
    SetFloat4(runtime, g_ou.focus0,
        SafeFloat(snap.focus0[0], 0.0f, 1.0f, 0.5f),
        SafeFloat(snap.focus0[1], 0.0f, 1.0f, 0.45f),
        SafeFloat(snap.focus0[2], 0.001f, 0.25f, 0.01f),
        SafeFloat(snap.focus0[3], 0.0f, 1.0f, 0.0f));
    SetInt4  (runtime, g_ou.focusInt,
        SafeInt(snap.focusInt[0], 0, 1),
        SafeInt(snap.focusInt[1], 0, 2),
        SafeInt(snap.focusInt[2], 0, 4),
        SafeInt(snap.focusInt[3], 16, 192));
    SetFloat4(runtime, g_ou.bokeh0,
        SafeFloat(snap.bokeh0[0], -360.0f, 360.0f, 0.0f),
        SafeFloat(snap.bokeh0[1], 0.0f, 1.0f, 0.35f),
        SafeFloat(snap.bokeh0[2], 0.4f, 3.0f, 1.0f),
        SafeFloat(snap.bokeh0[3], 0.0f, 30.0f, 7.5f));
    SetFloat4(runtime, g_ou.bokeh1,
        SafeFloat(snap.bokeh1[0], 0.01f, 1.0f, 0.55f),
        SafeFloat(snap.bokeh1[1], 0.0f, 1.0f, 0.14f),
        SafeFloat(snap.bokeh1[2], 0.0f, 1.0f, 0.22f),
        SafeFloat(snap.bokeh1[3], 0.0f, 1.0f, 0.08f));
    SetInt4  (runtime, g_ou.bokehInt,
        SafeInt(snap.bokehInt[0], 0, 12),
        SafeInt(snap.bokehInt[1], 0, 1),
        SafeInt(snap.bokehInt[2], 0, 1),
        snap.bokehInt[3]);

    // Portrait Auto-Blur (zero-ABI-break packed in focus0[3] + _pad0)
    const float subjZoneM  = SafeFloat(snap.focus0[3], 0.0f, 10.0f, 0.0f);
    const uint32_t pFlags  = snap._pad0;
    const uint32_t fallMm  = pFlags & 0xFFFFu;
    const float bgFalloffM = (fallMm >= 50u && fallMm <= 10000u) ? (static_cast<float>(fallMm) * 0.001f) : 0.65f;
    const float blurFg     = ((pFlags & (1u << 16)) != 0u) ? 1.0f : 0.0f;
    const float applyStack = ((pFlags & (1u << 17)) != 0u) ? 1.0f : 0.0f;
    SetFloat4(runtime, g_ou.portrait0, subjZoneM, bgFalloffM, blurFg, applyStack);
}

// ============================================================================
//  PER-FRAME UPDATE: CHANNEL 4 (SSGI STUDIO)
// ============================================================================
static void UpdateSsgiChannel(effect_runtime *runtime, uint32_t frameTick)
{
    if (!g_gu.resolved || (g_gu.active.handle == 0 && (frameTick % 60u) == 45u))
        ResolveSsgiUniforms(runtime);

    if (g_gu.active.handle == 0)
        return;

    if (g_gShmView == nullptr)
    {
        if ((frameTick % 30u) == 26u)
            TryOpenSsgiSharedMemory();

        if (g_gShmView == nullptr)
        {
            SetInt1(runtime, g_gu.active, 0);
            return;
        }
    }

    HGBridgeDataV1 snap;
    if (TryReadSeqlock(g_gShmView, snap))
    {
        g_lastSsgiSnap = snap;
        g_hasLastSsgiSnap = true;
    }
    else if (g_hasLastSsgiSnap)
    {
        snap = g_lastSsgiSnap;
    }
    else
    {
        SetInt1(runtime, g_gu.active, 0);
        return;
    }

    if (snap.magic != HG_IPC_MAGIC || snap.version != HG_IPC_VERSION)
    {
        SetInt1(runtime, g_gu.active, 0);
        return;
    }

    if (snap.sequence != g_gLastSeq)
    {
        g_gLastSeq = snap.sequence;
        g_gStaleFrames = 0;
    }
    else if (g_gStaleFrames < 1000)
    {
        ++g_gStaleFrames;
    }

    const int32_t ssgiState = (g_gStaleFrames < 90) ? SafeInt(static_cast<int32_t>(snap.active), 0, 1) : 0;
    SetInt1(runtime, g_gu.active, ssgiState);

    if (ssgiState != 1)
        return;

    SetFloat4(runtime, g_gu.gi0,
        SafeFloat(snap.gi0[0], 0.0f, 6.0f, 1.35f),
        SafeFloat(snap.gi0[1], 0.0f, 3.0f, 1.15f),
        SafeFloat(snap.gi0[2], 0.0f, 3.0f, 0.30f),
        SafeFloat(snap.gi0[3], 0.0f, 5.0f, 0.85f));
    SetFloat4(runtime, g_gu.gi1,
        SafeFloat(snap.gi1[0], 0.25f, 16.0f, 3.0f),
        SafeFloat(snap.gi1[1], 0.0f, 4.0f, 0.85f),
        SafeFloat(snap.gi1[2], 0.25f, 4.0f, 1.2f),
        SafeFloat(snap.gi1[3], 0.0f, 1.0f, 0.75f));
    SetFloat4(runtime, g_gu.ray0,
        SafeFloat(snap.ray0[0], 0.1f, 25.0f, 4.5f),
        SafeFloat(snap.ray0[1], 0.05f, 10.0f, 0.75f),
        SafeFloat(snap.ray0[2], 0.02f, 0.60f, 0.24f),
        SafeFloat(snap.ray0[3], 0.01f, 2.0f, 0.45f));
    SetFloat4(runtime, g_gu.ray1,
        SafeFloat(snap.ray1[0], 0.0f, 0.5f, 0.035f),
        SafeFloat(snap.ray1[1], 10.0f, 140.0f, 60.0f),
        SafeFloat(snap.ray1[2], 0.0f, 1.0f, 0.0f),
        SafeFloat(snap.ray1[3], 0.0f, 1.0f, 0.5f));
    SetFloat4(runtime, g_gu.denoise0,
        SafeFloat(snap.denoise0[0], 0.0f, 0.98f, 0.90f),
        SafeFloat(snap.denoise0[1], 0.0f, 1.0f, 0.55f),
        SafeFloat(snap.denoise0[2], 0.0f, 5.0f, 1.75f),
        SafeFloat(snap.denoise0[3], 0.5f, 120.0f, 35.0f));
    SetFloat4(runtime, g_gu.fade0,
        SafeFloat(snap.fade0[0], 0.0f, 1.0f, 0.55f),
        SafeFloat(snap.fade0[1], 0.0f, 1.0f, 0.45f),
        SafeFloat(snap.fade0[2], 0.02f, 1.0f, 0.96f),
        SafeFloat(snap.fade0[3], 0.001f, 50.0f, 0.1f));
    SetInt4  (runtime, g_gu.modesInt,
        SafeInt(snap.modesInt[0], 1, 8),
        SafeInt(snap.modesInt[1], 2, 16),
        SafeInt(snap.modesInt[2], 0, 1),
        SafeInt(snap.modesInt[3], 0, 8));
}

// ============================================================================
//  PER-FRAME UPDATE: CHANNEL 5 (GODRAYS)
// ============================================================================
static void UpdateGodRaysChannel(effect_runtime *runtime, uint32_t frameTick)
{
    if (!g_ru.resolved || (g_ru.active.handle == 0 && (frameTick % 60u) == 52u))
        ResolveGodRaysUniforms(runtime);

    if (g_ru.active.handle == 0)
        return;

    if (g_rShmView == nullptr)
    {
        if ((frameTick % 30u) == 28u)
            TryOpenGodRaysSharedMemory();

        if (g_rShmView == nullptr)
        {
            SetInt1(runtime, g_ru.active, 0);
            return;
        }
    }

    HGRBridgeDataV1 snap;
    if (TryReadSeqlock(g_rShmView, snap))
    {
        g_lastGodRaysSnap = snap;
        g_hasLastGodRaysSnap = true;
    }
    else if (g_hasLastGodRaysSnap)
    {
        snap = g_lastGodRaysSnap;
    }
    else
    {
        SetInt1(runtime, g_ru.active, 0);
        return;
    }

    if (snap.magic != HGR_IPC_MAGIC || snap.version != HGR_IPC_VERSION)
    {
        SetInt1(runtime, g_ru.active, 0);
        return;
    }

    if (snap.sequence != g_rLastSeq)
    {
        g_rLastSeq = snap.sequence;
        g_rStaleFrames = 0;
    }
    else if (g_rStaleFrames < 1000)
    {
        ++g_rStaleFrames;
    }

    // When stale, drop back to 0 (Standalone UI mode); when live, respect 0/1/2 (0=Standalone, 1=Active, 2=Standby/OFF)
    const int32_t godRaysState = (g_rStaleFrames < 90) ? SafeInt(static_cast<int32_t>(snap.active), 0, 2) : 0;
    SetInt1(runtime, g_ru.active, godRaysState);

    if (godRaysState != 1)
        return;

    SetFloat4(runtime, g_ru.source0,
        SafeFloat(snap.source0[0], -1.5f, 1.5f, 0.5f),
        SafeFloat(snap.source0[1], -1.5f, 1.5f, 0.15f),
        SafeFloat(snap.source0[2], 0.05f, 2.0f, 0.85f),
        SafeFloat(snap.source0[3], 0.0f, 3.0f, 0.6f));
    SetFloat4(runtime, g_ru.ray0,
        SafeFloat(snap.ray0[0], 0.1f, 1.5f, 0.9f),
        SafeFloat(snap.ray0[1], 0.85f, 1.0f, 0.965f),
        SafeFloat(snap.ray0[2], 0.0f, 1.0f, 0.25f),
        SafeFloat(snap.ray0[3], 0.0f, 5.0f, 1.2f));
    SetFloat4(runtime, g_ru.color0,
        SafeFloat(snap.color0[0], 0.0f, 1.0f, 1.0f),
        SafeFloat(snap.color0[1], 0.0f, 1.0f, 0.92f),
        SafeFloat(snap.color0[2], 0.0f, 1.0f, 0.75f),
        SafeFloat(snap.color0[3], 0.0f, 1.0f, 0.25f));
    SetFloat4(runtime, g_ru.thresh0,
        SafeFloat(snap.thresh0[0], 0.0f, 1.0f, 0.7f),
        SafeFloat(snap.thresh0[1], 0.01f, 0.5f, 0.2f),
        SafeFloat(snap.thresh0[2], 0.5f, 1.0f, 0.98f),
        SafeFloat(snap.thresh0[3], 0.001f, 0.1f, 0.015f));
    SetFloat4(runtime, g_ru.depth0,
        SafeFloat(snap.depth0[0], 0.0f, 1.0f, 0.35f),
        SafeFloat(snap.depth0[1], 0.01f, 1.0f, 0.25f),
        SafeFloat(snap.depth0[2], 0.0f, 100.0f, 40.0f),
        SafeFloat(snap.depth0[3], 0.0f, 1.0f, 0.0f));
    SetInt4(runtime, g_ru.flagsInt,
        SafeInt(snap.flagsInt[0], 16, 128),
        SafeInt(snap.flagsInt[1], 0, 2),
        SafeInt(snap.flagsInt[2], 0, 63),
        0);
}

static void UpdateVertPrevChannel(effect_runtime *runtime, uint32_t frameTick)
{
    if (!g_vu.resolved || (g_vu.active.handle == 0 && (frameTick % 60u) == 56u))
        ResolveVertPrevUniforms(runtime);

    if (g_vu.active.handle == 0)
        return;

    if (g_vShmView == nullptr)
    {
        if ((frameTick % 60u) != 29u || !TryOpenVertPrevSharedMemory())
        {
            SetInt1(runtime, g_vu.active, 0);
            return;
        }
    }

    HVPBridgeDataV1 snap;
    if (TryReadSeqlock(g_vShmView, snap))
    {
        g_lastVertPrevSnap = snap;
        g_hasLastVertPrevSnap = true;
    }
    else if (g_hasLastVertPrevSnap)
    {
        snap = g_lastVertPrevSnap;
    }
    else
    {
        SetInt1(runtime, g_vu.active, 0);
        return;
    }

    if (snap.magic != HVP_IPC_MAGIC || snap.version != HVP_IPC_VERSION)
    {
        SetInt1(runtime, g_vu.active, 0);
        return;
    }

    if (snap.sequence != g_vLastSeq)
    {
        g_vLastSeq = snap.sequence;
        g_vStaleFrames = 0;
    }
    else if (g_vStaleFrames < 1000)
    {
        ++g_vStaleFrames;
    }

    const int32_t vpActive = (g_vStaleFrames < 90 && snap.active == 1u) ? 1 : 0;
    SetInt1(runtime, g_vu.active, vpActive);

    if (vpActive != 1)
        return;

    SetFloat4(runtime, g_vu.params0,
        SafeFloat(snap.params0[0], 0.0f, 3.0f, 0.0f),
        SafeFloat(snap.params0[1], -1.0f, 1.0f, 0.0f),
        SafeFloat(snap.params0[2], 0.0f, 1.0f, 0.35f),
        SafeFloat(snap.params0[3], 0.0f, 1.0f, 0.65f));
    SetFloat4(runtime, g_vu.params1,
        SafeFloat(snap.params1[0], 0.0f, 1.0f, 0.45f),
        SafeFloat(snap.params1[1], 0.45f, 1.0f, 1.0f),
        0.0f, 0.0f);
    SetInt4(runtime, g_vu.modesInt,
        SafeInt(snap.modesInt[0], 0, 2),
        SafeInt(snap.modesInt[1], 0, 6),
        SafeInt(snap.modesInt[2], 0, 1),
        0);
}
