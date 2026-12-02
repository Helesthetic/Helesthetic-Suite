using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using InteropGenerator.Runtime;
using RenderLight = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Light;
using SceneLight  = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Light;
using SceneObject = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object;
using SceneWorld  = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.World;

namespace HelestheticStudio;

/// <summary>
/// Manages native FFXIV Engine 3D Lights (Client.Graphics.Scene.Light / Render.Light)
/// directly inside GPose via FFXIVClientStructs — zero Brio/Ktisis dependency!
/// Provides true FFXIV engine character & object shadows, specular highlights,
/// and material response unified inside Helesthetic Studio's single workflow.
/// </summary>
public sealed unsafe class NativeGameLightManager : IDisposable
{
    public const int MaxGameLights = 16;

    private sealed class NativeHandle
    {
        public nint Ptr;
        public LightShape Shape;
    }

    private readonly Dictionary<Guid, NativeHandle> _handles = [];
    public int ActiveNativeCount => _handles.Count;
    public string LastError { get; private set; } = string.Empty;

    public static LightShape ToLightShape(int studioLightType) => studioLightType switch
    {
        9  => LightShape.PointLight,
        10 => LightShape.SpotLight,
        11 => LightShape.FlatLight,
        12 => LightShape.WorldLight,
        _  => LightShape.PointLight,
    };

    /// <summary>
    /// Synchronizes all IsGameLight entries in StudioState with live native FFXIV Scene.Light objects.
    /// Automatically cleans up all native lights whenever GPose is exited.
    /// </summary>
    public void Sync(StudioState studio, bool inGpose)
    {
        if (!inGpose)
        {
            if (_handles.Count > 0)
                DestroyAll();
            return;
        }

        var world = SceneWorld.Instance();
        if (world == null)
        {
            if (_handles.Count > 0)
                DestroyAll();
            return;
        }

        // Collect all live Game Lights from unified StudioState
        var seen = new HashSet<Guid>();
        int spawnedCount = 0;

        for (int i = 0; i < studio.Lights.Count; i++)
        {
            var l = studio.Lights[i];
            if (!l.IsGameLight) continue;
            if (spawnedCount >= MaxGameLights) break;

            seen.Add(l.Id);
            spawnedCount++;
            var desiredShape = ToLightShape(l.Type);

            if (_handles.TryGetValue(l.Id, out var existing))
            {
                if (existing.Shape != desiredShape || existing.Ptr == 0)
                {
                    DestroyNativeLight((SceneLight*)existing.Ptr);
                    _handles.Remove(l.Id);
                    existing = null;
                }
            }
            else
            {
                existing = null;
            }

            if (existing == null)
            {
                var created = CreateNativeLight(world, desiredShape);
                if (created == null) continue;
                existing = new NativeHandle { Ptr = (nint)created, Shape = desiredShape };
                _handles[l.Id] = existing;
            }

            ApplyParameters((SceneLight*)existing.Ptr, l, studio.IsLightEffectivelyEnabled(l));
        }

        // Destroy any native lights removed from StudioState (Deleted / Cleared / Converted)
        if (_handles.Count > seen.Count)
        {
            var toRemove = new List<Guid>();
            foreach (var kv in _handles)
            {
                if (!seen.Contains(kv.Key))
                {
                    DestroyNativeLight((SceneLight*)kv.Value.Ptr);
                    toRemove.Add(kv.Key);
                }
            }
            foreach (var id in toRemove)
                _handles.Remove(id);
        }
    }

    public void DestroyAll()
    {
        foreach (var kv in _handles)
            DestroyNativeLight((SceneLight*)kv.Value.Ptr);
        _handles.Clear();
    }

    public void Dispose() => DestroyAll();

    private SceneLight* CreateNativeLight(SceneWorld* world, LightShape shape)
    {
        try
        {
            // Pass null poolName -> FFXIV uses its default graphics scene allocator cleanly
            var light = SceneLight.Create(shape, new CStringPointer(null), null);
            if (light == null)
            {
                LastError = "Scene.Light.Create returned null.";
                return null;
            }

            light->IsVisible = true;
            light->Scale = Vector3.One;
            light->Rotation = Quaternion.Identity;

            if (light->RenderLight != null)
            {
                var rl = light->RenderLight;
                rl->MaxRange = RenderLight.UnlimitedMaxRange;
                rl->LightFlags = LightFlags.SpecularHighlights
                               | LightFlags.DynamicShadows
                               | LightFlags.CharacterShadows
                               | LightFlags.ObjectShadows;
                rl->FalloffType = LightFalloffType.Quadratic;
                rl->FalloffFactor = 1.0f;
                rl->ShadowPlaneNear = 0.05f;
                rl->ShadowPlaneFar = 25.0f;
                rl->CharacterShadowRange = 20.0f;
            }

            world->AddChild((SceneObject*)light);
            light->OnAddedToWorld();
            light->NotifyTransformChanged();
            light->UpdateTransforms(true);
            light->UpdateRender();

            LastError = string.Empty;
            return light;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return null;
        }
    }

    private static void ApplyParameters(SceneLight* sceneLight, StudioLight l, bool effectiveEnabled)
    {
        if (sceneLight == null) return;

        // Compute world rotation where FFXIV light forward (-Z) aims from WorldPos -> WorldTarget
        var aimDir = l.WorldTarget - l.WorldPos;
        aimDir = aimDir.LengthSquared() > 1e-6f ? Vector3.Normalize(aimDir) : new Vector3(0f, -0.45f, -0.893f);
        var zAxis = -aimDir;
        var refUp = MathF.Abs(zAxis.Y) < 0.95f ? Vector3.UnitY : Vector3.UnitX;
        var xAxis = Vector3.Normalize(Vector3.Cross(refUp, zAxis));
        var yAxis = Vector3.Cross(zAxis, xAxis);

        if (l.Type == 11 && MathF.Abs(l.SpotAngle) > 0.01f)
        {
            float rad = l.SpotAngle * (MathF.PI / 180f);
            float cr = MathF.Cos(rad);
            float sr = MathF.Sin(rad);
            var rx = xAxis * cr + yAxis * sr;
            var ry = -xAxis * sr + yAxis * cr;
            xAxis = rx;
            yAxis = ry;
        }

        var rotMat = new Matrix4x4(
            xAxis.X, xAxis.Y, xAxis.Z, 0f,
            yAxis.X, yAxis.Y, yAxis.Z, 0f,
            zAxis.X, zAxis.Y, zAxis.Z, 0f,
            0f,      0f,      0f,      1f);
        var rotQ = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(rotMat));

        var scale = l.Type == 11
            ? new Vector3(Math.Clamp(l.Size, 0.10f, 12.0f), Math.Clamp(l.PlaneHeight, 0.10f, 12.0f), 1.0f)
            : Vector3.One;

        sceneLight->Position  = l.WorldPos;
        sceneLight->Rotation  = rotQ;
        sceneLight->Scale     = scale;
        sceneLight->IsVisible = effectiveEnabled;

        var rl = sceneLight->RenderLight;
        if (rl != null)
        {
            // Combine Kelvin Color Temp + Creative Gel Tint into linear engine RGB
            var kelvinRgb = KelvinToRgb(l.Kelvin);
            var srgb = new Vector3(
                Math.Clamp(kelvinRgb.X * l.Tint.X, 0f, 1f),
                Math.Clamp(kelvinRgb.Y * l.Tint.Y, 0f, 1f),
                Math.Clamp(kelvinRgb.Z * l.Tint.Z, 0f, 1f));
            var linCol = new Vector3(
                MathF.Pow(srgb.X, 2.2f),
                MathF.Pow(srgb.Y, 2.2f),
                MathF.Pow(srgb.Z, 2.2f));

            rl->Color     = linCol;
            rl->Intensity = effectiveEnabled ? Math.Clamp(l.Intensity, 0f, 20f) : 0f;
            rl->Range     = Math.Clamp(l.Range, 0.25f, 100f);
            rl->MaxRange  = RenderLight.UnlimitedMaxRange;

            rl->FalloffType   = (LightFalloffType)Math.Clamp(l.Gobo, 0, 2);
            rl->FalloffFactor = Math.Clamp(l.ShadowSoftness, 0.05f, 4.0f);

            if (l.Type == 10) // Game Spot
            {
                float cone = Math.Clamp(l.SpotAngle, 5f, 175f);
                rl->SpotLightAngleDegrees = cone;
                rl->AngularFalloffDegrees = Math.Clamp(l.SpotSoftness * cone, 0f, 175f);
            }
            else if (l.Type == 11) // Game Flat
            {
                rl->FlatLightSkewAngleDegrees = Vector2.Zero;
            }

            LightFlags flags = l.GameSpecular ? LightFlags.SpecularHighlights : 0;
            if (l.CastShadow)
            {
                flags |= LightFlags.DynamicShadows | LightFlags.CharacterShadows | LightFlags.ObjectShadows;
            }
            rl->LightFlags           = flags;
            rl->ShadowPlaneNear      = 0.05f;
            rl->ShadowPlaneFar       = Math.Clamp(l.Range, 1.0f, 60.0f);
            rl->CharacterShadowRange = Math.Clamp(l.Range, 1.0f, 60.0f);

            if (rl->Transform != null)
            {
                rl->Transform->Position = l.WorldPos;
                rl->Transform->Rotation = rotQ;
                rl->Transform->Scale    = scale;
            }
        }

        sceneLight->NotifyTransformChanged();
        sceneLight->UpdateTransforms(true);
        sceneLight->UpdateRender();
    }

    private static void DestroyNativeLight(SceneLight* light)
    {
        if (light == null) return;
        try
        {
            light->IsVisible = false;
            if (light->RenderLight != null)
                light->RenderLight->Intensity = 0f;

            light->CleanupRender();

            var obj = (SceneObject*)light;
            var parent = obj->ParentObject;
            if (parent != null)
            {
                if (parent->ChildObject == obj)
                    parent->ChildObject = obj->NextSiblingObject;
                if (obj->PreviousSiblingObject != null)
                    obj->PreviousSiblingObject->NextSiblingObject = obj->NextSiblingObject;
                if (obj->NextSiblingObject != null)
                    obj->NextSiblingObject->PreviousSiblingObject = obj->PreviousSiblingObject;
                obj->ParentObject = null;
                obj->PreviousSiblingObject = null;
                obj->NextSiblingObject = null;
            }

            light->Dtor(1);
        }
        catch
        {
            // Protect game stability on teardown
        }
    }

    private static Vector3 KelvinToRgb(float kelvin)
    {
        float t = Math.Clamp(kelvin, 1800f, 10000f) / 100f;
        float r, g, b;

        if (t <= 66f)
        {
            r = 1f;
            g = Math.Clamp(0.390081578769f * MathF.Log(MathF.Max(t, 1f)) - 0.631841443788f, 0f, 1f);
            b = t <= 19f ? 0f : Math.Clamp(0.543206789110f * MathF.Log(t - 10f) - 1.19625408914f, 0f, 1f);
        }
        else
        {
            r = Math.Clamp(1.29293618606f * MathF.Pow(t - 60f, -0.1332047592f), 0f, 1f);
            g = Math.Clamp(1.12989086089f * MathF.Pow(t - 60f, -0.0755148492f), 0f, 1f);
            b = 1f;
        }
        return new Vector3(r, g, b);
    }
}
