using System.Numerics;
using Dalamud.Plugin.Services;
using GameControl = FFXIVClientStructs.FFXIV.Client.Game.Control.Control;
using SceneCameraManager = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CameraManager;

namespace HelestheticColor;

/// <summary>
/// Reads live FFXIV Camera FOV, ViewProjection Matrix, and 3D Target Head Screen-Space UV
/// for true 3D Target Face/Eye-AF and real-world physical Focal Length synchronization.
/// </summary>
public sealed unsafe class CameraTracker
{
    public bool HasCamera { get; private set; }
    public float LiveFovDeg { get; private set; } = 45.0f;
    public float LiveAspect { get; private set; } = 16f / 9f;
    public bool HasTargetTrack { get; private set; }
    public string TrackedSubjectName { get; private set; } = "None";
    public Vector2 TrackedScreenUV { get; private set; } = new(0.5f, 0.45f);
    public float TrackedDistanceMeters { get; private set; } = 3.0f;

    private Matrix4x4 _viewProj;
    private Vector3 _camPos;

    public void Update(ITargetManager targetManager, IObjectTable objectTable, float headOffsetY)
    {
        HasCamera = ReadLiveCamera();
        HasTargetTrack = false;
        TrackedSubjectName = "None";

        if (!HasCamera)
            return;

        // Priority: GPose Selected Actor -> Target -> Local Player
        var subject = targetManager.GPoseTarget ?? targetManager.Target ?? objectTable.LocalPlayer;
        if (subject == null)
            return;

        Vector3 headWorld = subject.Position + new Vector3(0f, headOffsetY, 0f);
        TrackedDistanceMeters = Math.Clamp(Vector3.Distance(_camPos, headWorld), 0.3f, 500f);

        if (TryProjectToScreenUV(headWorld, out Vector2 uv))
        {
            HasTargetTrack = true;
            TrackedScreenUV = uv;
            TrackedSubjectName = string.IsNullOrWhiteSpace(subject.Name.TextValue)
                ? "Target Actor"
                : subject.Name.TextValue;
        }
    }

    /// <summary>
    /// Computes physical lens focal length (mm) from live vertical FOV, aspect ratio, and sensor width.
    /// </summary>
    public float ComputeLiveFocalLengthMm(float sensorWidthMm)
    {
        if (!HasCamera)
            return 50f;

        float fovRad = Math.Clamp(LiveFovDeg * (MathF.PI / 180f), 0.10f, 2.40f);
        float sensorHeightMm = sensorWidthMm / Math.Max(LiveAspect, 0.35f);
        float focal = sensorHeightMm / (2f * MathF.Tan(fovRad * 0.5f));
        return Math.Clamp(focal, 14f, 250f);
    }

    private bool ReadLiveCamera()
    {
        var mgr = SceneCameraManager.Instance();
        if (mgr == null) return false;

        var sceneCam = mgr->CurrentCamera;
        if (sceneCam == null || sceneCam->RenderCamera == null) return false;

        var renderCam = sceneCam->RenderCamera;
        _camPos = sceneCam->Position;

        var control = GameControl.Instance();
        if (control != null)
        {
            Matrix4x4 vp = control->ViewProjectionMatrix;
            if (ExtractFovAspect(vp, out float fovRad, out float aspect))
            {
                _viewProj = vp;
                LiveFovDeg = fovRad * (180f / MathF.PI);
                LiveAspect = aspect;
                return true;
            }
        }

        Matrix4x4 sceneVp = sceneCam->ViewMatrix * renderCam->ProjectionMatrix;
        if (ExtractFovAspect(sceneVp, out float sFov, out float sAsp))
        {
            _viewProj = sceneVp;
            LiveFovDeg = sFov * (180f / MathF.PI);
            LiveAspect = sAsp;
            return true;
        }

        LiveFovDeg = Math.Clamp(renderCam->FoV, 0.15f, 2.4f) * (180f / MathF.PI);
        LiveAspect = renderCam->AspectRatio > 0.1f ? renderCam->AspectRatio : (16f / 9f);
        _viewProj = sceneVp;
        return true;
    }

    private static bool ExtractFovAspect(Matrix4x4 vp, out float fovRad, out float aspect)
    {
        fovRad = 0.785398f;
        aspect = 16f / 9f;

        var col0 = new Vector3(vp.M11, vp.M21, vp.M31);
        var col1 = new Vector3(vp.M12, vp.M22, vp.M32);
        var col3 = new Vector3(vp.M14, vp.M24, vp.M34);

        float wScaleSq = col3.LengthSquared();
        if (wScaleSq < 1e-6f || !float.IsFinite(wScaleSq))
            return false;

        float wScale = MathF.Sqrt(wScaleSq);
        var fwd = col3 / wScale;
        var rProj = (col0 - fwd * Vector3.Dot(col0, fwd)) / wScale;
        var uProj = (col1 - fwd * Vector3.Dot(col1, fwd)) / wScale;

        float rLen = rProj.Length();
        float uLen = uProj.Length();
        if (rLen < 1e-4f || uLen < 1e-4f || !float.IsFinite(rLen) || !float.IsFinite(uLen))
            return false;

        fovRad = Math.Clamp(2f * MathF.Atan(1f / uLen), 0.10f, 2.50f);
        aspect = Math.Clamp(uLen / rLen, 0.25f, 8.0f);
        return true;
    }

    private bool TryProjectToScreenUV(Vector3 worldPos, out Vector2 uv)
    {
        uv = new Vector2(0.5f, 0.45f);
        Vector4 clip = Vector4.Transform(new Vector4(worldPos, 1f), _viewProj);
        if (clip.W <= 0.05f || !float.IsFinite(clip.W))
            return false;

        float ndcX = clip.X / clip.W;
        float ndcY = clip.Y / clip.W;
        float u = ndcX * 0.5f + 0.5f;
        float v = 0.5f - ndcY * 0.5f;

        // Only lock when subject's head is reasonably inside the viewport
        if (u < 0.02f || u > 0.98f || v < 0.02f || v > 0.98f)
            return false;

        uv = new Vector2(u, v);
        return true;
    }
}
