using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace HelestheticStudio.UI;

/// <summary>
/// Interactive DaVinci Resolve-style 2D Color Wheel widget for Lift / Gamma / Gain.
/// Center = Neutral (0.5, 0.5, 0.5). Drag puck to shift tint; double-click to reset.
/// </summary>
public static class ColorWheelWidget
{
    public static bool Draw(string id, string label, ref Vector3 color, float radius, Action? onBeforeEdit = null)
    {
        bool changed = false;
        radius = MathF.Max(16f, radius);
        float diameter = radius * 2f;

        ImGui.BeginGroup();

        // Centered header label
        float labelW = ImGui.CalcTextSize(label).X;
        float curX = ImGui.GetCursorPosX();
        ImGui.SetCursorPosX(curX + Math.Max(0f, (diameter - labelW) * 0.5f));
        ImGui.TextUnformatted(label);

        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 center = origin + new Vector2(radius, radius);

        ImGui.InvisibleButton($"##wheel_{id}", new Vector2(diameter, diameter));
        bool hovered = ImGui.IsItemHovered();
        bool active = ImGui.IsItemActive();

        if (ImGui.IsItemActivated())
            onBeforeEdit?.Invoke();

        // Double-click or right-click resets to neutral
        if (hovered && (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left) || ImGui.IsMouseClicked(ImGuiMouseButton.Right)))
        {
            onBeforeEdit?.Invoke();
            color = new Vector3(0.5f, 0.5f, 0.5f);
            changed = true;
        }
        else if (active)
        {
            Vector2 delta = ImGui.GetIO().MousePos - center;
            float dist = delta.Length();
            float normR = Math.Clamp(dist / (radius - 4f), 0f, 1f);
            float angle = MathF.Atan2(delta.Y, delta.X);
            if (angle < 0f) angle += MathF.PI * 2f;

            float hue = angle / (MathF.PI * 2f);
            Vector3 rgb = HsvToRgb(hue, normR, 1f);
            // Map center (sat=0) to 0.5 neutral, rim (sat=1) to [0.0..1.0] zero-mean tint around 0.5
            float avg = (rgb.X + rgb.Y + rgb.Z) / 3f;
            Vector3 offset = (rgb - new Vector3(avg)) * 0.72f;
            color = Vector3.Clamp(new Vector3(0.5f) + offset, Vector3.Zero, Vector3.One);
            changed = true;
        }

        // Render wheel using ImGui DrawList
        var dl = ImGui.GetWindowDrawList();

        // Subtle dark circular backdrop
        uint bgCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.11f, 0.11f, 0.13f, 1f));
        dl.AddCircleFilled(center, radius, bgCol, 48);

        // Hue pie segments (36 slices) with tinted radial gradient ring
        const int slices = 36;
        float innerR = radius * 0.18f;
        float outerR = radius - 3f;
        for (int i = 0; i < slices; i++)
        {
            float a0 = (i / (float)slices) * MathF.PI * 2f;
            float a1 = ((i + 1) / (float)slices) * MathF.PI * 2f;
            float midHue = (i + 0.5f) / slices;
            Vector3 rimRgb = HsvToRgb(midHue, 0.85f, 0.75f);

            uint colOuter = ImGui.ColorConvertFloat4ToU32(new Vector4(rimRgb.X, rimRgb.Y, rimRgb.Z, 0.55f));
            uint colMid   = ImGui.ColorConvertFloat4ToU32(new Vector4(rimRgb.X * 0.5f + 0.15f, rimRgb.Y * 0.5f + 0.15f, rimRgb.Z * 0.5f + 0.15f, 0.22f));

            Vector2 p0 = center + new Vector2(MathF.Cos(a0), MathF.Sin(a0)) * outerR;
            Vector2 p1 = center + new Vector2(MathF.Cos(a1), MathF.Sin(a1)) * outerR;
            Vector2 m0 = center + new Vector2(MathF.Cos(a0), MathF.Sin(a0)) * (outerR * 0.58f);
            Vector2 m1 = center + new Vector2(MathF.Cos(a1), MathF.Sin(a1)) * (outerR * 0.58f);

            dl.AddTriangleFilled(m0, p0, p1, colOuter);
            dl.AddTriangleFilled(m0, p1, m1, colOuter);
            dl.AddTriangleFilled(center, m0, m1, colMid);
        }

        // Crosshairs & inner neutral ring
        uint gridCol = ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 0.16f));
        dl.AddLine(center - new Vector2(outerR, 0), center + new Vector2(outerR, 0), gridCol, 1f);
        dl.AddLine(center - new Vector2(0, outerR), center + new Vector2(0, outerR), gridCol, 1f);
        dl.AddCircle(center, innerR, gridCol, 24, 1f);
        dl.AddCircle(center, radius - 1f, ImGui.ColorConvertFloat4ToU32(new Vector4(0.45f, 0.45f, 0.50f, 0.65f)), 48, 1.2f);

        // Project current RGB offset back onto 2D wheel puck position
        Vector2 puckOffset = ColorToWheelOffset(color) * (radius - 4f);
        if (puckOffset.Length() > radius - 5f)
            puckOffset = Vector2.Normalize(puckOffset) * (radius - 5f);
        Vector2 puckPos = center + puckOffset;

        // Line from center to puck
        if (puckOffset.Length() > 2f)
            dl.AddLine(center, puckPos, ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 0.55f)), 1.2f);

        // Puck preview circle
        Vector3 previewRgb = Vector3.Clamp(color * 1.35f, Vector3.Zero, Vector3.One);
        dl.AddCircleFilled(puckPos, 6.5f, ImGui.ColorConvertFloat4ToU32(new Vector4(0f, 0f, 0f, 0.90f)), 18);
        dl.AddCircleFilled(puckPos, 5.0f, ImGui.ColorConvertFloat4ToU32(new Vector4(previewRgb.X, previewRgb.Y, previewRgb.Z, 1f)), 18);
        dl.AddCircle(puckPos, 5.5f, ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 0.95f)), 18, 1.3f);

        // Compact numeric readout below wheel
        Vector3 disp = color - new Vector3(0.5f);
        string readout = $"{disp.X:+0.00;-0.00} {disp.Y:+0.00;-0.00} {disp.Z:+0.00;-0.00}";
        float rw = ImGui.CalcTextSize(readout).X;
        ImGui.SetCursorPosX(curX + Math.Max(0f, (diameter - rw) * 0.5f));
        ImGui.TextDisabled(readout);

        ImGui.EndGroup();

        if (hovered)
            ImGui.SetTooltip($"{label} Color Wheel\nDrag to shift color tint.\nDouble-click or Right-click to reset.");

        return changed;
    }

    private static Vector2 ColorToWheelOffset(Vector3 col)
    {
        // Project zero-mean (R,G,B) onto opponent wheel axes (0°=R, 120°=G, 240°=B)
        float dr = col.X - 0.5f;
        float dg = col.Y - 0.5f;
        float db = col.Z - 0.5f;

        float x = dr - 0.5f * dg - 0.5f * db;
        float y = 0.8660254f * (dg - db);
        return new Vector2(x, y) * 2.15f;
    }

    private static Vector3 HsvToRgb(float h, float s, float v)
    {
        float r = Math.Clamp(MathF.Abs(((h * 6f) % 6f) - 3f) - 1f, 0f, 1f);
        float g = Math.Clamp(MathF.Abs((((h + 2f / 3f) * 6f) % 6f) - 3f) - 1f, 0f, 1f);
        float b = Math.Clamp(MathF.Abs((((h + 1f / 3f) * 6f) % 6f) - 3f) - 1f, 0f, 1f);
        return new Vector3(
            v * (1f + s * (r - 1f)),
            v * (1f + s * (g - 1f)),
            v * (1f + s * (b - 1f)));
    }
}
