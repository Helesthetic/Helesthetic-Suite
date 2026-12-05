#pragma once

// ============================================================================
//  PRESENT CALLBACK â€” STATUS REPORTING & 1-CLICK ENABLE FOR ALL 5 CHANNELS
// ============================================================================
static void UpdateChannelsPresentStatus(effect_runtime *runtime, uint32_t presentTick)
{

    if (!g_u.resolved || (g_u.technique.handle == 0 && (presentTick % 60u) == 0u))
        ResolveStudioUniforms(runtime);
    if (!g_cu.resolved || (g_cu.technique.handle == 0 && (presentTick % 60u) == 15u))
        ResolveColorUniforms(runtime);
    if (!g_ou.resolved || (g_ou.technique.handle == 0 && (presentTick % 60u) == 30u))
        ResolveOpticsUniforms(runtime);
    if (!g_gu.resolved || (g_gu.technique.handle == 0 && (presentTick % 60u) == 45u))
        ResolveSsgiUniforms(runtime);
    if (!g_ru.resolved || (g_ru.technique.handle == 0 && (presentTick % 60u) == 52u))
        ResolveGodRaysUniforms(runtime);
    if (!g_vu.resolved || (g_vu.technique.handle == 0 && (presentTick % 60u) == 56u))
        ResolveVertPrevUniforms(runtime);
    if (!g_su.resolved || (g_su.technique.handle == 0 && (presentTick % 60u) == 58u))
        ResolveStageUniforms(runtime);

    if (g_shmView == nullptr && (presentTick % 30u) == 1u)
        TryOpenSharedMemory();
    if (g_cShmView == nullptr && (presentTick % 30u) == 16u)
        TryOpenColorSharedMemory();
    if (g_oShmView == nullptr && (presentTick % 30u) == 21u)
        TryOpenOpticsSharedMemory();
    if (g_gShmView == nullptr && (presentTick % 30u) == 26u)
        TryOpenSsgiSharedMemory();
    if (g_rShmView == nullptr && (presentTick % 30u) == 28u)
        TryOpenGodRaysSharedMemory();
    if (g_vShmView == nullptr && (presentTick % 30u) == 29u)
        TryOpenVertPrevSharedMemory();
    if (g_sShmView == nullptr && (presentTick % 30u) == 27u)
        TryOpenStageSharedMemory();

    bool effectsOn = runtime->get_effects_state();

    // --- Channel 1 (StudioLight) Status & 1-Click Enable ---
    uint32_t studioShaderState = 0;
    if (g_u.technique.handle != 0)
        studioShaderState = runtime->get_technique_state(g_u.technique) ? 2u : 1u;

    if (g_shmView != nullptr)
    {
        HSBridgeDataV4 snap;
        if (TryReadSeqlock(g_shmView, snap) && snap.magic == HS_IPC_MAGIC && snap.version == HS_IPC_VERSION)
        {
            if (!g_hasInitEnableReq)
            {
                g_hasInitEnableReq = true;
                g_lastEnableReqSeq = snap.requestEnableSeq;
            }
            else if (snap.requestEnableSeq != g_lastEnableReqSeq)
            {
                g_lastEnableReqSeq = snap.requestEnableSeq;
                if (snap.requestEnableSeq != 0)
                {
                    if (!effectsOn) { runtime->set_effects_state(true); effectsOn = true; }
                    if (g_u.technique.handle != 0 && studioShaderState == 1u)
                    {
                        runtime->set_technique_state(g_u.technique, true);
                        studioShaderState = 2u;
                    }
                }
            }
        }
    }

    if (g_statusView == nullptr && (presentTick % 30u) == 1u)
        TryOpenStatusMemory();

    if (g_statusView != nullptr)
    {
        HSBridgeStatusV1 st;
        st.magic           = HS_STATUS_MAGIC;
        st.version         = HS_STATUS_VERSION;
        st.bridgeHeartbeat = ++g_statusHeartbeat;
        st.shaderState     = studioShaderState;
        st.effectsEnabled  = effectsOn ? 1u : 0u;
        st.bridgeVersion   = HS_BRIDGE_VERSION;
        st.hasUniforms     = (g_u.active.handle != 0) ? 1u : 0u;
        st.pad             = 0u;
        std::memcpy(g_statusView, &st, sizeof(HSBridgeStatusV1));
    }

    // --- Channel 2 (ColorStudio) Status & 1-Click Enable ---
    uint32_t colorShaderState = 0;
    if (g_cu.technique.handle != 0)
        colorShaderState = runtime->get_technique_state(g_cu.technique) ? 2u : 1u;

    if (g_cShmView != nullptr)
    {
        HCBridgeDataV1 csnap;
        if (TryReadSeqlock(g_cShmView, csnap) && csnap.magic == HC_IPC_MAGIC && csnap.version == HC_IPC_VERSION)
        {
            if (!g_cHasInitEnableReq)
            {
                g_cHasInitEnableReq = true;
                g_cLastEnableReqSeq = csnap.requestEnableSeq;
            }
            else if (csnap.requestEnableSeq != g_cLastEnableReqSeq)
            {
                g_cLastEnableReqSeq = csnap.requestEnableSeq;
                if (csnap.requestEnableSeq != 0)
                {
                    if (!effectsOn) { runtime->set_effects_state(true); effectsOn = true; }
                    if (g_cu.technique.handle != 0 && colorShaderState == 1u)
                    {
                        runtime->set_technique_state(g_cu.technique, true);
                        colorShaderState = 2u;
                    }
                }
            }
        }
    }

    if (g_cStatusView == nullptr && (presentTick % 30u) == 16u)
        TryOpenColorStatusMemory();

    if (g_cStatusView != nullptr)
    {
        HCBridgeStatusV1 cst;
        cst.magic           = HC_STATUS_MAGIC;
        cst.version         = HC_STATUS_VERSION;
        cst.bridgeHeartbeat = ++g_cStatusHeartbeat;
        cst.shaderState     = colorShaderState;
        cst.effectsEnabled  = effectsOn ? 1u : 0u;
        cst.bridgeVersion   = HS_BRIDGE_VERSION;
        cst.hasUniforms     = (g_cu.active.handle != 0) ? 1u : 0u;
        cst.pad             = 0u;
        std::memcpy(g_cStatusView, &cst, sizeof(HCBridgeStatusV1));
    }

    // --- Channel 3 (OpticsDOF) Status & 1-Click Enable ---
    uint32_t opticsShaderState = 0;
    if (g_ou.technique.handle != 0)
        opticsShaderState = runtime->get_technique_state(g_ou.technique) ? 2u : 1u;

    if (g_oShmView != nullptr)
    {
        HOBridgeDataV1 osnap;
        if (TryReadSeqlock(g_oShmView, osnap) && osnap.magic == HO_IPC_MAGIC && osnap.version == HO_IPC_VERSION)
        {
            if (!g_oHasInitEnableReq)
            {
                g_oHasInitEnableReq = true;
                g_oLastEnableReqSeq = osnap.requestEnableSeq;
            }
            else if (osnap.requestEnableSeq != g_oLastEnableReqSeq)
            {
                g_oLastEnableReqSeq = osnap.requestEnableSeq;
                if (osnap.requestEnableSeq != 0)
                {
                    if (!effectsOn) { runtime->set_effects_state(true); effectsOn = true; }
                    if (g_ou.technique.handle != 0 && opticsShaderState == 1u)
                    {
                        runtime->set_technique_state(g_ou.technique, true);
                        opticsShaderState = 2u;
                    }
                }
            }
        }
    }

    if (g_oStatusView == nullptr && (presentTick % 30u) == 21u)
        TryOpenOpticsStatusMemory();

    if (g_oStatusView != nullptr)
    {
        HOBridgeStatusV1 ost;
        ost.magic           = HO_STATUS_MAGIC;
        ost.version         = HO_STATUS_VERSION;
        ost.bridgeHeartbeat = ++g_oStatusHeartbeat;
        ost.shaderState     = opticsShaderState;
        ost.effectsEnabled  = effectsOn ? 1u : 0u;
        ost.bridgeVersion   = HS_BRIDGE_VERSION;
        ost.hasUniforms     = (g_ou.active.handle != 0) ? 1u : 0u;
        ost.pad             = 0u;
        std::memcpy(g_oStatusView, &ost, sizeof(HOBridgeStatusV1));
    }

    // --- Channel 4 (SSGI Studio) Status & 1-Click Enable ---
    uint32_t ssgiShaderState = 0;
    if (g_gu.technique.handle != 0)
        ssgiShaderState = runtime->get_technique_state(g_gu.technique) ? 2u : 1u;

    if (g_gShmView != nullptr)
    {
        HGBridgeDataV1 gsnap;
        if (TryReadSeqlock(g_gShmView, gsnap) && gsnap.magic == HG_IPC_MAGIC && gsnap.version == HG_IPC_VERSION)
        {
            if (!g_gHasInitEnableReq)
            {
                g_gHasInitEnableReq = true;
                g_gLastEnableReqSeq = gsnap.requestEnableSeq;
            }
            else if (gsnap.requestEnableSeq != g_gLastEnableReqSeq)
            {
                g_gLastEnableReqSeq = gsnap.requestEnableSeq;
                if (gsnap.requestEnableSeq != 0)
                {
                    if (!effectsOn) { runtime->set_effects_state(true); effectsOn = true; }
                    if (g_gu.technique.handle != 0 && ssgiShaderState == 1u)
                    {
                        runtime->set_technique_state(g_gu.technique, true);
                        ssgiShaderState = 2u;
                    }
                }
            }
        }
    }

    if (g_gStatusView == nullptr && (presentTick % 30u) == 26u)
        TryOpenSsgiStatusMemory();

    if (g_gStatusView != nullptr)
    {
        HGBridgeStatusV1 gst;
        gst.magic           = HG_STATUS_MAGIC;
        gst.version         = HG_STATUS_VERSION;
        gst.bridgeHeartbeat = ++g_gStatusHeartbeat;
        gst.shaderState     = ssgiShaderState;
        gst.effectsEnabled  = effectsOn ? 1u : 0u;
        gst.bridgeVersion   = HS_BRIDGE_VERSION;
        gst.hasUniforms     = (g_gu.active.handle != 0) ? 1u : 0u;
        gst.pad             = 0u;
        std::memcpy(g_gStatusView, &gst, sizeof(HGBridgeStatusV1));
    }

    // --- Channel 5 (GodRays) Status & 1-Click Enable ---
    uint32_t godRaysShaderState = 0;
    if (g_ru.technique.handle != 0)
        godRaysShaderState = runtime->get_technique_state(g_ru.technique) ? 2u : 1u;

    if (g_rShmView != nullptr)
    {
        HGRBridgeDataV1 rsnap;
        if (TryReadSeqlock(g_rShmView, rsnap) && rsnap.magic == HGR_IPC_MAGIC && rsnap.version == HGR_IPC_VERSION)
        {
            if (!g_rHasInitEnableReq)
            {
                g_rHasInitEnableReq = true;
                g_rLastEnableReqSeq = rsnap.requestEnableSeq;
            }
            else if (rsnap.requestEnableSeq != g_rLastEnableReqSeq)
            {
                g_rLastEnableReqSeq = rsnap.requestEnableSeq;
                if (rsnap.requestEnableSeq != 0)
                {
                    if (!effectsOn) { runtime->set_effects_state(true); effectsOn = true; }
                    if (g_ru.technique.handle != 0 && godRaysShaderState == 1u)
                    {
                        runtime->set_technique_state(g_ru.technique, true);
                        godRaysShaderState = 2u;
                    }
                }
            }

            if (!g_hasInitReloadReq)
            {
                g_hasInitReloadReq = true;
                g_lastReloadReqSeq = rsnap.requestReloadSeq;
            }
            else if (rsnap.requestReloadSeq != g_lastReloadReqSeq)
            {
                g_lastReloadReqSeq = rsnap.requestReloadSeq;
                const uint32_t seqLow = rsnap.requestReloadSeq & 0xFFFFu;
                if (seqLow != 0u)
                {
                    const bool forceFull = (rsnap.requestReloadSeq & 0x01000000u) != 0u;
                    uint32_t targetMask = (rsnap.requestReloadSeq >> 16) & 0x7Fu;
                    if (targetMask == 0u)
                        targetMask = 0x7Fu; // Default: all 7 Helesthetic core shaders

                    static constexpr const char *kCoreEffectNames[7] = {
                        "Helesthetic_StudioLight.fx",
                        "Helesthetic_ColorStudio.fx",
                        "Helesthetic_OpticsDOF.fx",
                        "Helesthetic_SSGI_Studio.fx",
                        "Helesthetic_GodRays.fx",
                        "Helesthetic_VerticalPreview.fx",
                        "Helesthetic_Stage3D.fx",
                    };
                    const bool coreLoaded[7] = {
                        g_u.technique.handle  != 0,
                        g_cu.technique.handle != 0,
                        g_ou.technique.handle != 0,
                        g_gu.technique.handle != 0,
                        g_ru.technique.handle != 0,
                        g_vu.technique.handle != 0,
                        g_su.technique.handle != 0,
                    };

                    bool needFullReload = forceFull;
                    if (!needFullReload)
                    {
                        for (int i = 0; i < 7; ++i)
                        {
                            if ((targetMask & (1u << i)) != 0u && !coreLoaded[i])
                            {
                                needFullReload = true; // New/unloaded .fx requires full search-path scan
                                break;
                            }
                        }
                    }

                    if (needFullReload)
                    {
                        char curVal[16] = {};
                        size_t curSize = sizeof(curVal);
                        const bool hasVal = runtime->get_preprocessor_definition("HELESTHETIC_RELOAD", curVal, &curSize);
                        const char *nextVal = (hasVal && curVal[0] == '1') ? "2" : "1";
                        runtime->set_preprocessor_definition("HELESTHETIC_RELOAD", nextVal);
                    }
                    else
                    {
                        // Smart Fast Reload: scoped per-effect preprocessor toggle preserves shader cache for all 100+ other shaders
                        for (int i = 0; i < 7; ++i)
                        {
                            if ((targetMask & (1u << i)) == 0u || !coreLoaded[i])
                                continue;
                            char curVal[16] = {};
                            size_t curSize = sizeof(curVal);
                            const bool hasVal = runtime->get_preprocessor_definition_for_effect(
                                kCoreEffectNames[i], "HELESTHETIC_RELOAD", curVal, &curSize);
                            const char *nextVal = (hasVal && curVal[0] == '1') ? "2" : "1";
                            runtime->set_preprocessor_definition_for_effect(
                                kCoreEffectNames[i], "HELESTHETIC_RELOAD", nextVal);
                        }
                    }
                }
            }
        }
    }

    if (g_rStatusView == nullptr && (presentTick % 30u) == 28u)
        TryOpenGodRaysStatusMemory();

    if (g_rStatusView != nullptr)
    {
        HGRBridgeStatusV1 rst;
        rst.magic                = HGR_STATUS_MAGIC;
        rst.version              = HGR_STATUS_VERSION;
        rst.bridgeHeartbeat      = ++g_rStatusHeartbeat;
        rst.shaderState          = godRaysShaderState;
        rst.effectsEnabled       = effectsOn ? 1u : 0u;
        rst.bridgeVersion        = HS_BRIDGE_VERSION;
        rst.hasUniforms          = (g_ru.active.handle != 0) ? 1u : 0u;
        rst.reloadCompletedCount = g_reloadCompletedCount.load(std::memory_order_acquire);
        std::memcpy(g_rStatusView, &rst, sizeof(HGRBridgeStatusV1));
    }

    // --- Channel 6 (Vertical Previewer) Status & 1-Click Auto-Enable ---
    uint32_t vpShaderState = 0;
    if (g_vu.technique.handle != 0)
        vpShaderState = runtime->get_technique_state(g_vu.technique) ? 2u : 1u;

    if (g_vShmView != nullptr)
    {
        HVPBridgeDataV1 vsnap;
        if (TryReadSeqlock(g_vShmView, vsnap) && vsnap.magic == HVP_IPC_MAGIC && vsnap.version == HVP_IPC_VERSION)
        {
            if (!g_vHasInitEnableReq)
            {
                g_vHasInitEnableReq = true;
                g_vLastEnableReqSeq = vsnap.requestEnableSeq;
            }
            else if (vsnap.requestEnableSeq != g_vLastEnableReqSeq)
            {
                g_vLastEnableReqSeq = vsnap.requestEnableSeq;
                if (vsnap.requestEnableSeq != 0)
                {
                    if (!effectsOn) { runtime->set_effects_state(true); effectsOn = true; }
                    if (g_vu.technique.handle != 0 && vpShaderState == 1u)
                    {
                        runtime->set_technique_state(g_vu.technique, true);
                        vpShaderState = 2u;
                    }
                }
            }
        }
    }

    if (g_vStatusView == nullptr && (presentTick % 30u) == 29u)
        TryOpenVertPrevStatusMemory();

    if (g_vStatusView != nullptr)
    {
        HVPBridgeStatusV1 vst;
        vst.magic           = HVP_STATUS_MAGIC;
        vst.version         = HVP_STATUS_VERSION;
        vst.bridgeHeartbeat = ++g_vStatusHeartbeat;
        vst.shaderState     = vpShaderState;
        vst.effectsEnabled  = effectsOn ? 1u : 0u;
        vst.bridgeVersion   = HS_BRIDGE_VERSION;
        vst.hasUniforms     = (g_vu.active.handle != 0) ? 1u : 0u;
        vst.pad             = 0u;
        std::memcpy(g_vStatusView, &vst, sizeof(HVPBridgeStatusV1));
    }

    // --- Channel 7 (Stage & 3D Prop/SDF Engine) Status & 1-Click Auto-Enable ---
    uint32_t stageShaderState = 0;
    if (g_su.technique.handle != 0)
        stageShaderState = runtime->get_technique_state(g_su.technique) ? 2u : 1u;

    if (g_sShmView != nullptr)
    {
        HSStageDataV1 ssnap;
        if (TryReadSeqlock(g_sShmView, ssnap) && ssnap.magic == HST_IPC_MAGIC && ssnap.version == HST_IPC_VERSION)
        {
            if (!g_sHasInitEnableReq)
            {
                g_sHasInitEnableReq = true;
                g_sLastEnableReqSeq = ssnap.requestEnableSeq;
            }
            else if (ssnap.requestEnableSeq != g_sLastEnableReqSeq)
            {
                g_sLastEnableReqSeq = ssnap.requestEnableSeq;
                if (ssnap.requestEnableSeq != 0)
                {
                    if (!effectsOn) { runtime->set_effects_state(true); effectsOn = true; }
                    if (g_su.technique.handle != 0 && stageShaderState == 1u)
                    {
                        runtime->set_technique_state(g_su.technique, true);
                        stageShaderState = 2u;
                    }
                    if (g_su.techniqueProps.handle != 0 && !runtime->get_technique_state(g_su.techniqueProps))
                    {
                        runtime->set_technique_state(g_su.techniqueProps, true);
                    }
                }
            }
        }
    }

    if (g_sStatusView == nullptr && (presentTick % 30u) == 27u)
        TryOpenStageStatusMemory();

    if (g_sStatusView != nullptr)
    {
        HSStageStatusV1 sst;
        sst.magic           = HST_STATUS_MAGIC;
        sst.version         = HST_STATUS_VERSION;
        sst.bridgeHeartbeat = ++g_sStatusHeartbeat;
        sst.shaderState     = stageShaderState;
        sst.effectsEnabled  = effectsOn ? 1u : 0u;
        sst.bridgeVersion   = HS_BRIDGE_VERSION;
        sst.hasUniforms     = (g_su.active.handle != 0) ? 1u : 0u;
        sst.pad             = 0u;
        std::memcpy(g_sStatusView, &sst, sizeof(HSStageStatusV1));
    }
}
