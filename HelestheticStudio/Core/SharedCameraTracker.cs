using System.Numerics;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using CSGameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using GameControl = FFXIVClientStructs.FFXIV.Client.Game.Control.Control;
using SceneCameraManager = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CameraManager;

namespace HelestheticStudio;

/// <summary>
/// Unified 1x/frame FFXIVClientStructs 3D Camera & Target Tracker shared across all 4 engines:
///   - Channel 1 (StudioLight): View basis (with 90° GPose roll), WorldToShaderView, ImGuizmo matrices
///   - Channel 3 (OpticsDOF): Live GPose FOV -> Focal Length & 3D Target Head-to-Screen-UV Eye-AF
///   - Channel 4 (SSGI Studio): Live FOV 3D reconstruction & 3D Camera Motion Delta for zero-ghosting
/// </summary>
public sealed unsafe class SharedCameraTracker
{
    public bool HasCamera { get; private set; }
    public Vector3 CamPos { get; private set; }
    public Vector3 CamLookAt { get; private set; }
    public Vector3 CamRight { get; private set; } = Vector3.UnitX;
    public Vector3 CamUp { get; private set; } = Vector3.UnitY;
    public Vector3 CamForward { get; private set; } = Vector3.UnitZ;
    public float FovRad { get; private set; } = 0.785398f;
    public float FovDeg => FovRad * (180f / MathF.PI);
    public float Aspect { get; private set; } = 16f / 9f;
    public float NearPlane { get; private set; } = 0.1f;
    public float RollDeg { get; private set; }
    public string BasisSource { get; private set; } = "VP";

    // 3D Camera Motion Delta in [0..1] for SSGI temporal anti-ghosting
    public float CameraMotionDelta { get; private set; }
    private bool _hasPrevCam;
    private Vector3 _prevCamPos;
    private Vector3 _prevCamFwd;
    private float _prevFovRad;

    // 3D Target Face/Eye-AF tracking for OpticsDOF
    public bool HasTargetTrack { get; private set; }
    public bool TrackedUsingHeadBone { get; private set; }
    public Vector2 TrackedScreenUV { get; private set; } = new(0.5f, 0.45f);
    public string TrackedSubjectName { get; private set; } = string.Empty;
    public float TrackedDistanceMeters { get; private set; } = 3.0f;

    public void Update(ITargetManager targetManager, IObjectTable objectTable, float headOffsetY)
    {
        HasTargetTrack = false;
        HasCamera = ReadLiveCamera(out Matrix4x4 activeVp, out bool hasVp);

        if (HasCamera)
        {
            if (_hasPrevCam)
            {
                float posMove = Vector3.Distance(CamPos, _prevCamPos);
                float rotMove = 1f - Math.Clamp(Vector3.Dot(CamForward, _prevCamFwd), -1f, 1f);
                float fovMove = MathF.Abs(FovRad - _prevFovRad);
                float rawMotion = posMove * 3.5f + rotMove * 45.0f + fovMove * 18.0f;
                CameraMotionDelta = Math.Clamp(rawMotion, 0f, 1f);
            }
            else
            {
                CameraMotionDelta = 1f;
            }

            _prevCamPos = CamPos;
            _prevCamFwd = CamForward;
            _prevFovRad = FovRad;
            _hasPrevCam = true;

            if (hasVp)
                UpdateTargetEyeAf(targetManager, objectTable, activeVp, headOffsetY);
        }
        else
        {
            _hasPrevCam = false;
            CameraMotionDelta = 1f;
        }
    }

    public float ComputeLiveFocalLengthMm(float sensorWidthMm)
    {
        float vFov = Math.Clamp(FovRad, 0.12f, 2.40f);
        float tanHalfH = MathF.Tan(vFov * 0.5f) * Math.Clamp(Aspect, 0.4f, 4.0f);
        if (tanHalfH < 1e-4f) return 50f;
        float focalMm = sensorWidthMm / (2f * tanHalfH);
        return Math.Clamp(focalMm, 12f, 250f);
    }

    public Vector3 WorldToShaderView(Vector3 worldPos)
    {
        var d = worldPos - CamPos;
        return new Vector3(
            Vector3.Dot(d, CamRight),
            Vector3.Dot(d, CamUp),
            Vector3.Dot(d, CamForward));
    }

    public bool TryProjectWorldToScreenUV(Vector3 worldPos, out Vector2 uv, out float fadeFactor)
    {
        uv = new Vector2(0.5f, 0.15f);
        fadeFactor = 0f;
        if (!HasCamera || !IsFiniteVec3(worldPos))
            return false;

        Vector3 viewVec = WorldToShaderView(worldPos);
        return ProjectViewVectorToScreenUV(viewVec, out uv, out fadeFactor);
    }

    public bool TryProjectDirectionToScreenUV(Vector3 worldDir, out Vector2 uv, out float fadeFactor)
    {
        uv = new Vector2(0.5f, 0.15f);
        fadeFactor = 0f;
        if (!HasCamera || !IsFiniteVec3(worldDir))
            return false;

        float lenSq = worldDir.LengthSquared();
        if (lenSq < 1e-6f)
            return false;

        Vector3 dir = worldDir / MathF.Sqrt(lenSq);
        Vector3 viewVec = new(
            Vector3.Dot(dir, CamRight),
            Vector3.Dot(dir, CamUp),
            Vector3.Dot(dir, CamForward));
        return ProjectViewVectorToScreenUV(viewVec, out uv, out fadeFactor);
    }

    private bool ProjectViewVectorToScreenUV(Vector3 viewVec, out Vector2 uv, out float fadeFactor)
    {
        uv = new Vector2(0.5f, 0.15f);
        fadeFactor = 0f;

        if (!HasCamera || !IsFiniteVec3(viewVec))
            return false;

        float lenSq = viewVec.LengthSquared();
        if (lenSq < 1e-6f)
            return false;

        float len = MathF.Sqrt(lenSq);
        float cosAngle = viewVec.Z / len;
        if (cosAngle <= 0.02f || viewVec.Z <= 0.05f)
            return false;

        float tanHalfV = MathF.Tan(Math.Clamp(FovRad, 0.10f, 2.50f) * 0.5f);
        float safeAspect = Math.Clamp(Aspect, 0.25f, 8.0f);
        if (tanHalfV < 1e-4f)
            return false;

        float ndcX = viewVec.X / (viewVec.Z * tanHalfV * safeAspect);
        float ndcY = viewVec.Y / (viewVec.Z * tanHalfV);
        if (!float.IsFinite(ndcX) || !float.IsFinite(ndcY))
            return false;

        float rawU = ndcX * 0.5f + 0.5f;
        float rawV = 0.5f - ndcY * 0.5f;

        float edgeDist = MathF.Max(MathF.Max(-rawU, rawU - 1f), MathF.Max(-rawV, rawV - 1f));
        float edgeFade = 1f - SmoothStep(0.05f, 0.45f, edgeDist);
        float angleFade = SmoothStep(0.02f, 0.30f, cosAngle);
        fadeFactor = Math.Clamp(edgeFade * angleFade, 0f, 1f);

        uv = new Vector2(Math.Clamp(rawU, -0.5f, 1.5f), Math.Clamp(rawV, -0.5f, 1.5f));
        return true;
    }

    private static float SmoothStep(float edge0, float edge1, float x)
    {
        float t = Math.Clamp((x - edge0) / MathF.Max(1e-5f, edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    public bool TryGetCameraFocusTransform(ITargetManager targetManager, IObjectTable objectTable, out Vector3 chestPos, out Vector3 forward)
    {
        if (HasCamera)
        {
            // Priority 1: Anchor directly on the live visual subject's chest (works with Ktisis/Brio Y=25 moves & Camera #2!)
            var subject = targetManager.GPoseTarget ?? targetManager.Target ?? objectTable.LocalPlayer;
            if (subject != null && TryGetVisualChestPos(subject, out Vector3 subjChest))
            {
                Vector3 toSubj = subjChest - CamPos;
                float dist = toSubj.Length();
                if (dist >= 0.25f && dist <= 25.0f && Vector3.Dot(toSubj / dist, CamForward) > 0.25f)
                {
                    chestPos = subjChest;
                    // Exact PoV direction from subject's chest straight back toward the active camera
                    forward = Vector3.Normalize(CamPos - subjChest);
                    return true;
                }
            }

            forward = -CamForward;

            // Priority 2: Use CamLookAt ONLY if it actually lies along the current live CamForward ray
            Vector3 toLook = CamLookAt - CamPos;
            float lookDist = toLook.Length();
            if (lookDist >= 0.2f && lookDist <= 15.0f && Vector3.Dot(toLook / lookDist, CamForward) > 0.92f)
            {
                chestPos = CamLookAt;
                return true;
            }

            // Priority 3: Clean point 2.5m directly in front of the live camera
            chestPos = CamPos + CamForward * 2.5f;
            return true;
        }
        chestPos = Vector3.Zero;
        forward = Vector3.UnitZ;
        return false;
    }

    public bool TryGetSubjectTransform(int spawnAnchorMode, ITargetManager targetManager, IObjectTable objectTable, out Vector3 chestPos, out Vector3 forward)
    {
        switch (spawnAnchorMode)
        {
            case 1:
                if (TryGetTargetTransform(targetManager, out chestPos, out forward)) return true;
                if (TryGetCameraFocusTransform(targetManager, objectTable, out chestPos, out forward)) return true;
                return TryGetLocalPlayerTransform(objectTable, out chestPos, out forward);
            case 2:
                if (TryGetLocalPlayerTransform(objectTable, out chestPos, out forward)) return true;
                return TryGetCameraFocusTransform(targetManager, objectTable, out chestPos, out forward);
            default:
                if (TryGetCameraFocusTransform(targetManager, objectTable, out chestPos, out forward)) return true;
                return TryGetLocalPlayerTransform(objectTable, out chestPos, out forward);
        }
    }

    private static bool TryGetVisualChestPos(IGameObject actor, out Vector3 chestPos)
    {
        if (TryGetLiveHeadBoneWorldPos(actor, out Vector3 headPos))
        {
            chestPos = headPos - new Vector3(0f, 0.28f, 0f);
            return true;
        }
        if (TryGetDrawObjectWorldPos(actor, out Vector3 drawPos))
        {
            chestPos = drawPos + new Vector3(0f, 1.15f, 0f);
            return true;
        }
        chestPos = actor.Position + new Vector3(0f, 1.15f, 0f);
        return true;
    }

    private static bool IsFiniteVec3(Vector3 v) =>
        float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    private static bool IsFiniteQuat(Quaternion q) =>
        float.IsFinite(q.X) && float.IsFinite(q.Y) && float.IsFinite(q.Z) && float.IsFinite(q.W);

    private static Vector3 GetVisualForward(IGameObject actor)
    {
        if (actor.IsValid() && actor.Address != nint.Zero)
        {
            var csObj = (CSGameObject*)actor.Address;
            if (csObj != null && csObj->IsReadyToDraw())
            {
                var drawObj = csObj->DrawObject;
                if (drawObj != null && IsFiniteQuat(drawObj->Rotation))
                {
                    Vector3 fwd = Vector3.Transform(Vector3.UnitZ, drawObj->Rotation);
                    fwd.Y = 0f;
                    if (fwd.LengthSquared() > 1e-4f && float.IsFinite(fwd.X) && float.IsFinite(fwd.Z))
                        return Vector3.Normalize(fwd);
                }
            }
        }
        float rot = float.IsFinite(actor.Rotation) ? actor.Rotation : 0f;
        return new Vector3(MathF.Sin(rot), 0f, MathF.Cos(rot));
    }

    private static bool TryGetTargetTransform(ITargetManager targetManager, out Vector3 chestPos, out Vector3 forward)
    {
        var target = targetManager.GPoseTarget ?? targetManager.Target;
        if (target != null)
        {
            TryGetVisualChestPos(target, out chestPos);
            forward = GetVisualForward(target);
            return true;
        }
        chestPos = Vector3.Zero;
        forward = Vector3.UnitZ;
        return false;
    }

    private static bool TryGetLocalPlayerTransform(IObjectTable objectTable, out Vector3 chestPos, out Vector3 forward)
    {
        var player = objectTable.LocalPlayer;
        if (player != null)
        {
            TryGetVisualChestPos(player, out chestPos);
            forward = GetVisualForward(player);
            return true;
        }
        chestPos = Vector3.Zero;
        forward = Vector3.UnitZ;
        return false;
    }

    private void UpdateTargetEyeAf(ITargetManager targetManager, IObjectTable objectTable, Matrix4x4 vp, float headOffsetY)
    {
        TrackedUsingHeadBone = false;
        var actor = targetManager.GPoseTarget ?? targetManager.Target ?? objectTable.LocalPlayer;
        if (actor == null) return;

        Vector3 headWorld;
        if (TryGetLiveHeadBoneWorldPos(actor, out Vector3 boneWorld))
        {
            headWorld = boneWorld;
            TrackedUsingHeadBone = true;
        }
        else if (TryGetDrawObjectWorldPos(actor, out Vector3 drawPos))
        {
            headWorld = drawPos + new Vector3(0f, headOffsetY, 0f);
        }
        else
        {
            headWorld = actor.Position + new Vector3(0f, headOffsetY, 0f);
        }

        Vector4 clip = Vector4.Transform(new Vector4(headWorld, 1f), vp);
        if (clip.W > 0.05f && float.IsFinite(clip.W))
        {
            float ndcX = clip.X / clip.W;
            float ndcY = clip.Y / clip.W;
            float u = ndcX * 0.5f + 0.5f;
            float v = 0.5f - ndcY * 0.5f;

            if (u >= 0.02f && u <= 0.98f && v >= 0.02f && v <= 0.98f)
            {
                TrackedScreenUV = new Vector2(u, v);
                TrackedSubjectName = string.IsNullOrWhiteSpace(actor.Name.TextValue) ? "Target" : actor.Name.TextValue;
                TrackedDistanceMeters = Vector3.Distance(CamPos, headWorld);
                HasTargetTrack = true;
            }
        }
    }

    private static bool TryGetDrawObjectWorldPos(IGameObject actor, out Vector3 worldPos)
    {
        worldPos = Vector3.Zero;
        if (!actor.IsValid() || actor.Address == nint.Zero) return false;
        var csObj = (CSGameObject*)actor.Address;
        if (csObj == null || !csObj->IsReadyToDraw()) return false;
        var drawObj = csObj->DrawObject;
        if (drawObj == null) return false;
        Vector3 p = drawObj->Position;
        if (!IsFiniteVec3(p)) return false;
        worldPos = p;
        return true;
    }

    /// <summary>
    /// Reads the live posed 3D Head/Face bone (j_kao, fallback j_kubi) straight from FFXIV's
    /// Havok Skeleton ModelPose and transforms it into World Space. Works accurately across
    /// all races, emotes, sitting/lying poses, and Ktisis/Brio custom bone posing!
    /// </summary>
    private static bool TryGetLiveHeadBoneWorldPos(IGameObject actor, out Vector3 worldHead)
    {
        worldHead = Vector3.Zero;
        if (!actor.IsValid() || actor.Address == nint.Zero) return false;

        try
        {
            var csObj = (CSGameObject*)actor.Address;
            if (csObj == null || !csObj->IsReadyToDraw())
                return false;

            var drawObj = csObj->DrawObject;
            if (drawObj == null || drawObj->GetObjectType() != ObjectType.CharacterBase)
                return false;

            var charBase = (CharacterBase*)drawObj;
            var skel = charBase->Skeleton;
            if (skel == null || skel->PartialSkeletons == null ||
                skel->PartialSkeletonCount <= 0 || skel->PartialSkeletonCount > 64)
                return false;

            Vector3 basePos = charBase->Position;
            Quaternion baseRot = charBase->Rotation;
            Vector3 baseScale = charBase->Scale;
            if (!IsFiniteVec3(basePos) || !IsFiniteQuat(baseRot) || !IsFiniteVec3(baseScale))
                return false;

            int partialCount = Math.Min((int)skel->PartialSkeletonCount, 4);
            bool foundNeck = false;
            Vector3 neckLocal = Vector3.Zero;

            for (int p = 0; p < partialCount; p++)
            {
                var partial = &skel->PartialSkeletons[p];
                var poses = partial->HavokPoses;
                if (poses.Length <= 0) continue;

                ulong poseAddr = poses[0];
                if (poseAddr < 0x10000UL) continue;

                var pose = (hkaPose*)poseAddr;
                var hkaSkel = pose->Skeleton;
                if (hkaSkel == null) continue;

                if (hkaSkel->Bones.Data == null || pose->ModelPose.Data == null)
                    continue;

                int bonesLen = hkaSkel->Bones.Length;
                int poseLen = pose->ModelPose.Length;
                if (bonesLen <= 0 || poseLen <= 0 || bonesLen > 1024 || poseLen > 1024)
                    continue;

                int count = Math.Min(Math.Min(bonesLen, poseLen), 512);

                for (int b = 0; b < count; b++)
                {
                    var namePtr = hkaSkel->Bones[b].Name;
                    if (((nuint)namePtr.StringAndFlag & ~(nuint)1) < 0x10000) continue;
                    string? boneName = namePtr.String;
                    if (string.IsNullOrEmpty(boneName)) continue;

                    if (string.Equals(boneName, "j_kao", StringComparison.Ordinal))
                    {
                        var t = pose->ModelPose[b].Translation;
                        if (!float.IsFinite(t.X) || !float.IsFinite(t.Y) || !float.IsFinite(t.Z))
                            continue;
                        Vector3 localPos = new(t.X, t.Y + 0.05f, t.Z); // Center of face/eyes
                        Vector3 world = basePos + Vector3.Transform(localPos * baseScale, baseRot);
                        if (IsFiniteVec3(world))
                        {
                            worldHead = world;
                            return true;
                        }
                    }
                    else if (!foundNeck && string.Equals(boneName, "j_kubi", StringComparison.Ordinal))
                    {
                        var t = pose->ModelPose[b].Translation;
                        if (!float.IsFinite(t.X) || !float.IsFinite(t.Y) || !float.IsFinite(t.Z))
                            continue;
                        neckLocal = new Vector3(t.X, t.Y + 0.12f, t.Z);
                        foundNeck = true;
                    }
                }
            }

            if (foundNeck)
            {
                Vector3 world = basePos + Vector3.Transform(neckLocal * baseScale, baseRot);
                if (IsFiniteVec3(world))
                {
                    worldHead = world;
                    return true;
                }
            }
        }
        catch
        {
            // Fall back cleanly on managed exceptions if skeleton is mid-reload
        }

        return false;
    }

    private bool ReadLiveCamera(out Matrix4x4 activeVp, out bool hasVp)
    {
        activeVp = Matrix4x4.Identity;
        hasVp = false;

        var mgr = SceneCameraManager.Instance();
        if (mgr == null) return false;

        var sceneCam = mgr->CurrentCamera;
        if (sceneCam == null || sceneCam->RenderCamera == null) return false;

        var renderCam = sceneCam->RenderCamera;
        Vector3 scenePos = sceneCam->Position;
        Vector3 sceneLook = sceneCam->LookAtVector;
        float rawNear = renderCam->NearPlane;
        NearPlane = (float.IsFinite(rawNear) && rawNear > 0.001f) ? rawNear : 0.1f;

        float safeRenderFov = float.IsFinite(renderCam->FoV) ? Math.Clamp(renderCam->FoV, 0.15f, 2.4f) : 0.785398f;
        float safeRenderAspect = (float.IsFinite(renderCam->AspectRatio) && renderCam->AspectRatio > 0.1f)
            ? Math.Clamp(renderCam->AspectRatio, 0.25f, 8.0f)
            : (16f / 9f);

        bool extracted = false;

        var control = GameControl.Instance();
        if (control != null)
        {
            Matrix4x4 controlVp = control->ViewProjectionMatrix;
            if (TryExtractFromViewProj(controlVp, out var vpPos, out var vpRight, out var vpUp, out var vpFwd, out var vpFov, out var vpAspect))
            {
                CamPos = vpPos;
                CamRight = vpRight;
                CamUp = vpUp;
                CamForward = vpFwd;
                FovRad = vpFov;
                Aspect = vpAspect;
                BasisSource = "ControlVP";
                activeVp = controlVp;
                hasVp = true;
                extracted = true;
            }
        }

        if (!extracted)
        {
            Matrix4x4 sceneView = sceneCam->ViewMatrix;
            Matrix4x4 renderProj = renderCam->ProjectionMatrix;
            Matrix4x4 sceneVp = sceneView * renderProj;
            if (TryExtractFromViewProj(sceneVp, out var vpPos, out var vpRight, out var vpUp, out var vpFwd, out var vpFov, out var vpAspect))
            {
                CamPos = vpPos;
                CamRight = vpRight;
                CamUp = vpUp;
                CamForward = vpFwd;
                FovRad = vpFov;
                Aspect = vpAspect;
                BasisSource = "SceneVP";
                activeVp = sceneVp;
                hasVp = true;
                extracted = true;
            }
            else if (TryExtractFromViewMatrix(sceneView, out var vPos, out var vRight, out var vUp, out var vFwd))
            {
                CamPos = vPos;
                CamRight = vRight;
                CamUp = vUp;
                CamForward = vFwd;
                FovRad = safeRenderFov;
                Aspect = safeRenderAspect;
                BasisSource = "SceneV";
                extracted = true;
            }
        }

        if (!extracted)
        {
            if (!IsFiniteVec3(scenePos) || !IsFiniteVec3(sceneLook)) return false;
            var diff = sceneLook - scenePos;
            if (diff.LengthSquared() < 1e-6f) return false;

            var fwd = Vector3.Normalize(diff);
            Vector3 rawUp = sceneCam->Vector_1;
            if (!IsFiniteVec3(rawUp) || rawUp.LengthSquared() < 1e-4f) rawUp = Vector3.UnitY;
            rawUp = Vector3.Normalize(rawUp);

            var right = Vector3.Cross(fwd, rawUp);
            if (right.LengthSquared() < 1e-5f) right = Vector3.Cross(fwd, Vector3.UnitX);
            right = Vector3.Normalize(right);

            var up = Vector3.Normalize(Vector3.Cross(right, fwd));

            CamPos = scenePos;
            CamForward = fwd;
            CamRight = right;
            CamUp = up;
            FovRad = safeRenderFov;
            Aspect = safeRenderAspect;
            BasisSource = "LookAt";
        }

        CamLookAt = (IsFiniteVec3(sceneLook) && (sceneLook - CamPos).LengthSquared() > 1e-4f)
            ? sceneLook
            : (CamPos + CamForward * 3.0f);

        float upProj = Vector3.Dot(Vector3.UnitY, CamUp);
        float rightProj = Vector3.Dot(Vector3.UnitY, CamRight);
        float rollDeg = MathF.Atan2(rightProj, upProj) * (180f / MathF.PI);
        RollDeg = float.IsFinite(rollDeg) ? rollDeg : 0f;

        return true;
    }

    private static bool TryExtractFromViewProj(
        Matrix4x4 vp,
        out Vector3 camPos,
        out Vector3 right,
        out Vector3 up,
        out Vector3 fwd,
        out float fovRad,
        out float aspect)
    {
        camPos = right = up = fwd = Vector3.Zero;
        fovRad = 0.785398f;
        aspect = 16f / 9f;

        var col0 = new Vector3(vp.M11, vp.M21, vp.M31);
        var col1 = new Vector3(vp.M12, vp.M22, vp.M32);
        var col3 = new Vector3(vp.M14, vp.M24, vp.M34);

        float wScaleSq = col3.LengthSquared();
        if (wScaleSq < 1e-6f || !float.IsFinite(wScaleSq)) return false;

        float wScale = MathF.Sqrt(wScaleSq);
        fwd = col3 / wScale;

        var rProj = (col0 - fwd * Vector3.Dot(col0, fwd)) / wScale;
        var uProj = (col1 - fwd * Vector3.Dot(col1, fwd)) / wScale;

        float rLen = rProj.Length();
        float uLen = uProj.Length();
        if (rLen < 1e-4f || uLen < 1e-4f || !float.IsFinite(rLen) || !float.IsFinite(uLen)) return false;

        right = rProj / rLen;
        var uOrtho = uProj - right * Vector3.Dot(uProj, right);
        float uOrthoLen = uOrtho.Length();
        if (uOrthoLen < 1e-4f || !float.IsFinite(uOrthoLen)) return false;
        up = uOrtho / uOrthoLen;

        fovRad = Math.Clamp(2f * MathF.Atan(1f / uLen), 0.10f, 2.50f);
        aspect = Math.Clamp(uLen / rLen, 0.25f, 8.0f);

        double ax = col0.X, ay = col0.Y, az = col0.Z;
        double bx = col1.X, by = col1.Y, bz = col1.Z;
        double cx = col3.X, cy = col3.Y, cz = col3.Z;

        double bcX = by * cz - bz * cy;
        double bcY = bz * cx - bx * cz;
        double bcZ = bx * cy - by * cx;
        double det = ax * bcX + ay * bcY + az * bcZ;
        if (Math.Abs(det) < 1e-9 || !double.IsFinite(det)) return false;

        double caX = cy * az - cz * ay;
        double caY = cz * ax - cx * az;
        double caZ = cx * ay - cy * ax;

        double abX = ay * bz - az * by;
        double abY = az * bx - ax * bz;
        double abZ = ax * by - ay * bx;

        double dx = -vp.M41;
        double dy = -vp.M42;
        double dz = -vp.M44;

        double invDet = 1.0 / det;
        camPos = new Vector3(
            (float)((bcX * dx + caX * dy + abX * dz) * invDet),
            (float)((bcY * dx + caY * dy + abY * dz) * invDet),
            (float)((bcZ * dx + caZ * dy + abZ * dz) * invDet));

        return float.IsFinite(camPos.X) && float.IsFinite(camPos.Y) && float.IsFinite(camPos.Z);
    }

    private static bool TryExtractFromViewMatrix(
        Matrix4x4 v,
        out Vector3 camPos,
        out Vector3 right,
        out Vector3 up,
        out Vector3 fwd)
    {
        camPos = right = up = fwd = Vector3.Zero;

        var col0 = new Vector3(v.M11, v.M21, v.M31);
        var col1 = new Vector3(v.M12, v.M22, v.M32);
        var col2 = new Vector3(v.M13, v.M23, v.M33);

        float l0 = col0.Length();
        float l1 = col1.Length();
        float l2 = col2.Length();
        if (l0 < 0.5f || l1 < 0.5f || l2 < 0.5f || !float.IsFinite(l0 + l1 + l2)) return false;

        right = col0 / l0;
        up = col1 / l1;
        fwd = -(col2 / l2);
        camPos = -(right * v.M41 + up * v.M42 - fwd * v.M43);
        return float.IsFinite(camPos.X) && float.IsFinite(camPos.Y) && float.IsFinite(camPos.Z);
    }
}
