using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace HelestheticColor.UI;

/// <summary>
/// Crisp resolution-independent vector icon toggle buttons rendered via ImGui DrawList:
///   1. RGB Color Grading Toggle (3 triangle-arranged circles that illuminate R / G / B when active)
///   2. Camera Lens DoF Toggle (minimalist camera body + illuminated aperture lens ring & LED)
/// </summary>
public static class StudioIconButtons
{
    public enum ToggleVisualState
    {
        Off = 0,
        Standby = 1, // Armed (e.g., GPose Only while outside GPose)
        Active = 2,  // Live rendering
    }

    public static bool DrawRgbGradingButton(string id, ToggleVisualState state, Vector2 size, string tooltip)
    {
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;

        bool clicked = ImGui.InvisibleButton(id, size);
        bool hovered = ImGui.IsItemHovered();
        bool held    = ImGui.IsItemActive();

        var dl = ImGui.GetWindowDrawList();
        DrawButtonFrame(dl, origin, maxPos, state, hovered, held,
            activeBorder: new Vector4(0.32f, 0.88f, 0.56f, 0.95f),
            activeFill:   new Vector4(0.11f, 0.22f, 0.17f, 1.00f));

        Vector2 c = (origin + maxPos) * 0.5f;
        float unit = MathF.Min(size.X, size.Y);
        float circleR = unit * 0.195f;
        float spread  = unit * 0.165f;

        // Equilateral triangle arrangement: Top (Red), Bottom-Left (Green), Bottom-Right (Blue)
        Vector2 pRed   = c + new Vector2(0f, -spread * 0.96f);
        Vector2 pGreen = c + new Vector2(-spread * 0.94f, spread * 0.72f);
        Vector2 pBlue  = c + new Vector2( spread * 0.94f, spread * 0.72f);

        if (state == ToggleVisualState.Active)
        {
            // Soft outer neon glow halos
            dl.AddCircleFilled(pRed,   circleR * 1.48f, U32(1.00f, 0.20f, 0.26f, 0.22f), 24);
            dl.AddCircleFilled(pGreen, circleR * 1.48f, U32(0.16f, 0.95f, 0.42f, 0.22f), 24);
            dl.AddCircleFilled(pBlue,  circleR * 1.48f, U32(0.22f, 0.55f, 1.00f, 0.24f), 24);

            // Vibrant R / G / B translucent overlapping discs
            dl.AddCircleFilled(pRed,   circleR, U32(1.00f, 0.24f, 0.30f, 0.86f), 24);
            dl.AddCircleFilled(pGreen, circleR, U32(0.18f, 0.92f, 0.42f, 0.82f), 24);
            dl.AddCircleFilled(pBlue,  circleR, U32(0.24f, 0.56f, 1.00f, 0.84f), 24);

            // Crisp luminous rims
            dl.AddCircle(pRed,   circleR, U32(1.00f, 0.62f, 0.66f, 0.95f), 24, 1.25f);
            dl.AddCircle(pGreen, circleR, U32(0.62f, 1.00f, 0.74f, 0.95f), 24, 1.25f);
            dl.AddCircle(pBlue,  circleR, U32(0.65f, 0.82f, 1.00f, 0.95f), 24, 1.25f);

            // Subtle bright additive white core where R+G+B converge
            dl.AddCircleFilled(c + new Vector2(0f, spread * 0.12f), circleR * 0.34f, U32(1f, 1f, 1f, 0.68f), 16);
        }
        else if (state == ToggleVisualState.Standby)
        {
            // Dimmed warm-tinted R/G/B when armed for GPose Only
            dl.AddCircleFilled(pRed,   circleR, U32(0.85f, 0.36f, 0.32f, 0.48f), 24);
            dl.AddCircleFilled(pGreen, circleR, U32(0.38f, 0.75f, 0.42f, 0.45f), 24);
            dl.AddCircleFilled(pBlue,  circleR, U32(0.36f, 0.56f, 0.85f, 0.48f), 24);

            dl.AddCircle(pRed,   circleR, U32(1.00f, 0.78f, 0.32f, 0.75f), 24, 1.1f);
            dl.AddCircle(pGreen, circleR, U32(1.00f, 0.78f, 0.32f, 0.75f), 24, 1.1f);
            dl.AddCircle(pBlue,  circleR, U32(1.00f, 0.78f, 0.32f, 0.75f), 24, 1.1f);
        }
        else
        {
            // Clean monochrome gray OFF state
            float alpha = hovered ? 0.82f : 0.58f;
            uint fill = U32(0.62f, 0.64f, 0.68f, alpha * 0.32f);
            uint rim  = U32(0.74f, 0.76f, 0.82f, alpha);

            dl.AddCircleFilled(pRed,   circleR, fill, 24);
            dl.AddCircleFilled(pGreen, circleR, fill, 24);
            dl.AddCircleFilled(pBlue,  circleR, fill, 24);

            dl.AddCircle(pRed,   circleR, rim, 24, 1.25f);
            dl.AddCircle(pGreen, circleR, rim, 24, 1.25f);
            dl.AddCircle(pBlue,  circleR, rim, 24, 1.25f);
        }

        if (hovered && !string.IsNullOrEmpty(tooltip))
            ImGui.SetTooltip(tooltip);

        return clicked;
    }

    public static bool DrawCameraDofButton(string id, ToggleVisualState state, Vector2 size, string tooltip)
    {
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;

        bool clicked = ImGui.InvisibleButton(id, size);
        bool hovered = ImGui.IsItemHovered();
        bool held    = ImGui.IsItemActive();

        var dl = ImGui.GetWindowDrawList();
        DrawButtonFrame(dl, origin, maxPos, state, hovered, held,
            activeBorder: new Vector4(0.28f, 0.84f, 0.96f, 0.95f),
            activeFill:   new Vector4(0.10f, 0.20f, 0.25f, 1.00f));

        Vector2 c = (origin + maxPos) * 0.5f;
        float unit = MathF.Min(size.X, size.Y);

        // Camera body proportions
        float bodyW = unit * 0.72f;
        float bodyH = unit * 0.46f;
        Vector2 bodyMin = new(c.X - bodyW * 0.5f, c.Y - bodyH * 0.42f);
        Vector2 bodyMax = new(c.X + bodyW * 0.5f, c.Y + bodyH * 0.58f);

        // Top viewfinder pentaprism hump
        float humpWTop = bodyW * 0.28f;
        float humpWBot = bodyW * 0.44f;
        float humpH    = unit * 0.13f;
        Vector2 hTL = new(c.X - humpWTop * 0.5f, bodyMin.Y - humpH);
        Vector2 hTR = new(c.X + humpWTop * 0.5f, bodyMin.Y - humpH);
        Vector2 hBR = new(c.X + humpWBot * 0.5f, bodyMin.Y + 0.5f);
        Vector2 hBL = new(c.X - humpWBot * 0.5f, bodyMin.Y + 0.5f);

        // Shutter button on top-right
        Vector2 shutMin = new(bodyMax.X - bodyW * 0.26f, bodyMin.Y - unit * 0.075f);
        Vector2 shutMax = new(bodyMax.X - bodyW * 0.12f, bodyMin.Y + 0.5f);

        Vector2 lensCenter = new(c.X, (bodyMin.Y + bodyMax.Y) * 0.5f + 0.5f);
        float lensOuterR = bodyH * 0.36f;
        float lensInnerR = bodyH * 0.17f;

        if (state == ToggleVisualState.Active)
        {
            // Illuminated camera body
            uint bodyCol = U32(0.86f, 0.94f, 0.98f, 0.95f);
            dl.AddQuadFilled(hTL, hTR, hBR, hBL, bodyCol);
            dl.AddRectFilled(shutMin, shutMax, U32(0.32f, 0.95f, 0.72f, 1.0f), 1.5f);
            dl.AddRectFilled(bodyMin, bodyMax, bodyCol, 3.5f);

            // Dark lens barrel + glowing cyan-emerald glass ring
            dl.AddCircleFilled(lensCenter, lensOuterR + 1.5f, U32(0.08f, 0.14f, 0.18f, 1.0f), 24);
            dl.AddCircleFilled(lensCenter, lensOuterR * 1.25f, U32(0.22f, 0.88f, 1.00f, 0.25f), 24);
            dl.AddCircle(lensCenter, lensOuterR, U32(0.26f, 0.92f, 1.00f, 1.0f), 24, 1.8f);
            dl.AddCircleFilled(lensCenter, lensInnerR, U32(0.22f, 0.82f, 0.95f, 0.92f), 20);
            // Tiny specular lens glint
            dl.AddCircleFilled(lensCenter + new Vector2(-lensInnerR * 0.45f, -lensInnerR * 0.45f), 1.3f, U32(1f, 1f, 1f, 0.95f), 10);

            // Active status LED on top-left corner of body
            dl.AddCircleFilled(new Vector2(bodyMin.X + bodyW * 0.15f, bodyMin.Y + bodyH * 0.22f), 1.7f, U32(0.20f, 1.00f, 0.55f, 1.0f), 12);
        }
        else if (state == ToggleVisualState.Standby)
        {
            // Armed (GPose Only while in Gameplay) — amber accent
            uint bodyCol = U32(0.74f, 0.70f, 0.60f, 0.80f);
            dl.AddQuadFilled(hTL, hTR, hBR, hBL, bodyCol);
            dl.AddRectFilled(shutMin, shutMax, U32(1.00f, 0.76f, 0.25f, 0.90f), 1.5f);
            dl.AddRectFilled(bodyMin, bodyMax, bodyCol, 3.5f);

            dl.AddCircleFilled(lensCenter, lensOuterR + 1.2f, U32(0.12f, 0.12f, 0.14f, 1.0f), 24);
            dl.AddCircle(lensCenter, lensOuterR, U32(1.00f, 0.78f, 0.28f, 0.95f), 24, 1.6f);
            dl.AddCircleFilled(lensCenter, lensInnerR, U32(0.95f, 0.72f, 0.24f, 0.55f), 18);
        }
        else
        {
            // Clean monochrome gray OFF state
            float alpha = hovered ? 0.85f : 0.60f;
            uint bodyCol = U32(0.68f, 0.70f, 0.75f, alpha);
            dl.AddQuadFilled(hTL, hTR, hBR, hBL, bodyCol);
            dl.AddRectFilled(shutMin, shutMax, bodyCol, 1.5f);
            dl.AddRectFilled(bodyMin, bodyMax, bodyCol, 3.5f);

            dl.AddCircleFilled(lensCenter, lensOuterR + 1.0f, U32(0.14f, 0.15f, 0.17f, 1.0f), 24);
            dl.AddCircle(lensCenter, lensOuterR, U32(0.55f, 0.58f, 0.64f, alpha), 24, 1.4f);
            dl.AddCircleFilled(lensCenter, lensInnerR * 0.85f, U32(0.38f, 0.40f, 0.45f, alpha), 16);
        }

        if (hovered && !string.IsNullOrEmpty(tooltip))
            ImGui.SetTooltip(tooltip);

        return clicked;
    }

    private static void DrawButtonFrame(
        ImDrawListPtr dl,
        Vector2 min,
        Vector2 max,
        ToggleVisualState state,
        bool hovered,
        bool held,
        Vector4 activeBorder,
        Vector4 activeFill)
    {
        Vector4 fill;
        Vector4 border;

        if (state == ToggleVisualState.Active)
        {
            fill = activeFill;
            border = activeBorder;
        }
        else if (state == ToggleVisualState.Standby)
        {
            fill = new Vector4(0.22f, 0.19f, 0.11f, 1.00f);
            border = new Vector4(0.95f, 0.74f, 0.24f, 0.88f);
        }
        else
        {
            fill = new Vector4(0.14f, 0.14f, 0.16f, 1.00f);
            border = new Vector4(0.34f, 0.35f, 0.40f, 0.75f);
        }

        if (hovered)
        {
            fill = new Vector4(
                Math.Min(fill.X + 0.06f, 1f),
                Math.Min(fill.Y + 0.06f, 1f),
                Math.Min(fill.Z + 0.06f, 1f),
                1f);
            border.W = 1f;
        }
        if (held)
        {
            fill = new Vector4(fill.X * 0.85f, fill.Y * 0.85f, fill.Z * 0.85f, 1f);
        }

        dl.AddRectFilled(min, max, ImGui.ColorConvertFloat4ToU32(fill), 6f);
        dl.AddRect(min, max, ImGui.ColorConvertFloat4ToU32(border), 6f, ImDrawFlags.None,
            state == ToggleVisualState.Active ? 1.6f : 1.1f);
    }

    private static uint U32(float r, float g, float b, float a)
        => ImGui.ColorConvertFloat4ToU32(new Vector4(r, g, b, a));

    // ========================================================================
    //  STUDIO VECTOR ICON TAB BAR (6 TABS — ZERO EXTERNAL ASSETS)
    // ========================================================================
    public static int DrawStudioTabBar(int activeTab)
    {
        float availW = ImGui.GetContentRegionAvail().X;
        const float gap = 4f;
        const int tabCount = 6;
        float tabW = MathF.Max(28f, MathF.Floor((availW - gap * (tabCount - 1)) / tabCount));
        const float tabH = 34f;

        string[] tooltips =
        [
            "1. Camera ISP (Sensor Matrix & Profiles)",
            "2. Lens & DoF (Aperture, Bokeh & 3D Eye-AF)",
            "3. Tone & Finish (WB, Exposure, Clarity, Tonemap)",
            "4. Wheels & HSL (3-Way Lift/Gamma/Gain & Selective HSL)",
            "5. Curves (Click-Drag Monotone Spline Curves)",
            "6. Presets & Starter Looks",
        ];

        Vector4[] accents =
        [
            new(1.00f, 0.82f, 0.30f, 1f), // 0 Camera ISP (Gold)
            new(0.28f, 0.88f, 1.00f, 1f), // 1 Lens & DoF (Cyan)
            new(1.00f, 0.72f, 0.34f, 1f), // 2 Tone & Finish (Warm Sun)
            new(0.95f, 0.45f, 0.85f, 1f), // 3 Wheels & HSL (Chroma)
            new(0.68f, 0.72f, 1.00f, 1f), // 4 Curves (Periwinkle)
            new(0.32f, 0.92f, 0.62f, 1f), // 5 Presets (Mint)
        ];

        var dl = ImGui.GetWindowDrawList();

        for (int i = 0; i < tabCount; i++)
        {
            if (i > 0) ImGui.SameLine(0, gap);

            Vector2 origin = ImGui.GetCursorScreenPos();
            Vector2 size   = new(tabW, tabH);
            Vector2 maxPos = origin + size;

            if (ImGui.InvisibleButton($"##studio_tab_{i}", size))
                activeTab = i;

            bool isAct = (activeTab == i);
            bool hov   = ImGui.IsItemHovered();

            // Tab background pill
            Vector4 bg = isAct
                ? new Vector4(0.19f, 0.20f, 0.24f, 1.0f)
                : (hov ? new Vector4(0.16f, 0.17f, 0.20f, 1.0f) : new Vector4(0.11f, 0.11f, 0.13f, 0.95f));
            Vector4 border = isAct
                ? new Vector4(accents[i].X, accents[i].Y, accents[i].Z, 0.55f)
                : new Vector4(0.28f, 0.29f, 0.34f, hov ? 0.85f : 0.45f);

            dl.AddRectFilled(origin, maxPos, ImGui.ColorConvertFloat4ToU32(bg), 5f);
            dl.AddRect(origin, maxPos, ImGui.ColorConvertFloat4ToU32(border), 5f, ImDrawFlags.None, 1f);

            // Active glowing bottom accent bar
            if (isAct)
            {
                dl.AddRectFilled(
                    new Vector2(origin.X + 4f, maxPos.Y - 2.6f),
                    new Vector2(maxPos.X - 4f, maxPos.Y),
                    ImGui.ColorConvertFloat4ToU32(accents[i]), 1.5f);
            }

            Vector2 c = (origin + maxPos) * 0.5f - new Vector2(0f, isAct ? 1f : 0f);
            float r = 10.5f;
            Vector4 iconCol = isAct
                ? accents[i]
                : (hov ? new Vector4(0.86f, 0.88f, 0.92f, 1f) : new Vector4(0.62f, 0.65f, 0.72f, 0.92f));

            switch (i)
            {
                case 0: DrawTabIconSensor(dl, c, r, iconCol, isAct); break;
                case 1: DrawTabIconAperture(dl, c, r, iconCol, isAct); break;
                case 2: DrawTabIconToneSun(dl, c, r, iconCol, isAct); break;
                case 3: DrawTabIconColorWheel(dl, c, r, isAct, hov); break;
                case 4: DrawTabIconCurve(dl, c, r, iconCol, isAct); break;
                case 5: DrawTabIconPreset(dl, c, r, iconCol, isAct); break;
            }

            if (hov)
                ImGui.SetTooltip(tooltips[i]);
        }

        return activeTab;
    }

    // Icon 0: Camera Sensor Chip (pins + frame + active inner sensor die)
    private static void DrawTabIconSensor(ImDrawListPtr dl, Vector2 c, float r, Vector4 col, bool active)
    {
        uint uCol = ImGui.ColorConvertFloat4ToU32(col);
        uint uFill = ImGui.ColorConvertFloat4ToU32(new Vector4(col.X, col.Y, col.Z, active ? 0.24f : 0.10f));

        float w = r * 1.15f, h = r * 0.82f;
        Vector2 bMin = c - new Vector2(w, h);
        Vector2 bMax = c + new Vector2(w, h);

        dl.AddRectFilled(bMin, bMax, uFill, 2.5f);
        dl.AddRect(bMin, bMax, uCol, 2.5f, ImDrawFlags.None, 1.5f);

        // Inner sensor frame (medium format / 3:2 ratio rectangle)
        dl.AddRect(c - new Vector2(w * 0.58f, h * 0.52f), c + new Vector2(w * 0.58f, h * 0.52f), uCol, 1f, ImDrawFlags.None, 1.2f);
        if (active)
            dl.AddCircleFilled(c, 2.0f, uCol, 12);

        // 3 chip contact pins on top & bottom
        for (int p = -1; p <= 1; p++)
        {
            float px = c.X + p * (w * 0.52f);
            dl.AddLine(new Vector2(px, bMin.Y - 2.6f), new Vector2(px, bMin.Y), uCol, 1.4f);
            dl.AddLine(new Vector2(px, bMax.Y), new Vector2(px, bMax.Y + 2.6f), uCol, 1.4f);
        }
    }

    // Icon 1: Camera Aperture Iris Blades (6-blade optical diaphragm)
    private static void DrawTabIconAperture(ImDrawListPtr dl, Vector2 c, float r, Vector4 col, bool active)
    {
        uint uCol = ImGui.ColorConvertFloat4ToU32(col);
        float outerR = r * 0.98f;
        float innerR = r * 0.42f;

        if (active)
            dl.AddCircleFilled(c, outerR, ImGui.ColorConvertFloat4ToU32(new Vector4(col.X, col.Y, col.Z, 0.16f)), 24);

        dl.AddCircle(c, outerR, uCol, 24, 1.6f);

        const int blades = 6;
        for (int b = 0; b < blades; b++)
        {
            float a0 = (b / (float)blades) * MathF.PI * 2f;
            float a1 = ((b + 1.35f) / (float)blades) * MathF.PI * 2f;
            Vector2 pIn  = c + new Vector2(MathF.Cos(a0), MathF.Sin(a0)) * innerR;
            Vector2 pOut = c + new Vector2(MathF.Cos(a1), MathF.Sin(a1)) * outerR;
            dl.AddLine(pIn, pOut, uCol, 1.35f);
        }
    }

    // Icon 2: Exposure / Contrast Sun (split contrast disc + 8 rays)
    private static void DrawTabIconToneSun(ImDrawListPtr dl, Vector2 c, float r, Vector4 col, bool active)
    {
        uint uCol = ImGui.ColorConvertFloat4ToU32(col);
        float coreR = r * 0.52f;

        dl.AddCircle(c, coreR, uCol, 20, 1.5f);

        // Filled right semicircle for contrast/exposure feel
        const int segs = 10;
        for (int s = 0; s < segs; s++)
        {
            float a0 = -MathF.PI * 0.5f + (s / (float)segs) * MathF.PI;
            float a1 = -MathF.PI * 0.5f + ((s + 1) / (float)segs) * MathF.PI;
            dl.AddTriangleFilled(
                c,
                c + new Vector2(MathF.Cos(a0), MathF.Sin(a0)) * coreR,
                c + new Vector2(MathF.Cos(a1), MathF.Sin(a1)) * coreR,
                uCol);
        }

        // 8 radial sun rays
        float rayIn  = coreR + 2.2f;
        float rayOut = r * 1.02f;
        for (int k = 0; k < 8; k++)
        {
            float ang = (k / 8f) * MathF.PI * 2f;
            Vector2 dir = new(MathF.Cos(ang), MathF.Sin(ang));
            dl.AddLine(c + dir * rayIn, c + dir * rayOut, uCol, active ? 1.55f : 1.35f);
        }
    }

    // Icon 3: Rainbow Hue Color Wheel Ring (DaVinci Wheels & HSL)
    private static void DrawTabIconColorWheel(ImDrawListPtr dl, Vector2 c, float r, bool active, bool hov)
    {
        float outerR = r * 0.98f;
        float innerR = r * 0.48f;
        float alpha = active ? 0.96f : (hov ? 0.85f : 0.65f);
        float sat   = active ? 0.90f : (hov ? 0.65f : 0.45f);

        const int slices = 18;
        for (int i = 0; i < slices; i++)
        {
            float a0 = (i / (float)slices) * MathF.PI * 2f;
            float a1 = ((i + 1) / (float)slices) * MathF.PI * 2f;
            Vector3 rgb = SimpleHsv((i + 0.5f) / slices, sat, active ? 0.98f : 0.82f);
            uint col = U32(rgb.X, rgb.Y, rgb.Z, alpha);

            Vector2 o0 = c + new Vector2(MathF.Cos(a0), MathF.Sin(a0)) * outerR;
            Vector2 o1 = c + new Vector2(MathF.Cos(a1), MathF.Sin(a1)) * outerR;
            Vector2 i0 = c + new Vector2(MathF.Cos(a0), MathF.Sin(a0)) * innerR;
            Vector2 i1 = c + new Vector2(MathF.Cos(a1), MathF.Sin(a1)) * innerR;

            dl.AddQuadFilled(i0, o0, o1, i1, col);
        }

        dl.AddCircleFilled(c, innerR * 0.42f, U32(0.95f, 0.95f, 0.98f, alpha), 12);
    }

    // Icon 4: Tone Spline S-Curve Graph
    private static void DrawTabIconCurve(ImDrawListPtr dl, Vector2 c, float r, Vector4 col, bool active)
    {
        uint uCol = ImGui.ColorConvertFloat4ToU32(col);
        uint uBox = ImGui.ColorConvertFloat4ToU32(new Vector4(col.X, col.Y, col.Z, active ? 0.55f : 0.35f));

        float half = r * 0.90f;
        Vector2 bMin = c - new Vector2(half, half);
        Vector2 bMax = c + new Vector2(half, half);
        dl.AddRect(bMin, bMax, uBox, 2f, ImDrawFlags.None, 1.2f);

        // Smooth S-curve inside box
        Vector2 prev = new(bMin.X + 2f, bMax.Y - 2f);
        const int steps = 10;
        for (int s = 1; s <= steps; s++)
        {
            float t = s / (float)steps;
            float y = t * t * (3f - 2f * t); // Classic S-curve
            Vector2 cur = new(
                bMin.X + 2f + t * (half * 2f - 4f),
                bMax.Y - 2f - y * (half * 2f - 4f));
            dl.AddLine(prev, cur, uCol, 1.8f);
            prev = cur;
        }

        // Two glowing curve anchor dots
        dl.AddCircleFilled(new Vector2(bMin.X + 2.5f, bMax.Y - 2.5f), 2.1f, uCol, 10);
        dl.AddCircleFilled(new Vector2(bMax.X - 2.5f, bMin.Y + 2.5f), 2.1f, uCol, 10);
    }

    // Icon 5: Presets Bookmark Ribbon
    private static void DrawTabIconPreset(ImDrawListPtr dl, Vector2 c, float r, Vector4 col, bool active)
    {
        uint uCol  = ImGui.ColorConvertFloat4ToU32(col);
        uint uFill = ImGui.ColorConvertFloat4ToU32(new Vector4(col.X, col.Y, col.Z, active ? 0.28f : 0.12f));

        float w = r * 0.68f;
        float h = r * 0.92f;
        Vector2 tl = new(c.X - w, c.Y - h);
        Vector2 tr = new(c.X + w, c.Y - h);
        Vector2 br = new(c.X + w, c.Y + h);
        Vector2 mid = new(c.X, c.Y + h * 0.35f);
        Vector2 bl = new(c.X - w, c.Y + h);

        // Fill left & right ribbon halves
        dl.AddQuadFilled(tl, new Vector2(c.X, tl.Y), mid, bl, uFill);
        dl.AddQuadFilled(new Vector2(c.X, tl.Y), tr, br, mid, uFill);

        // Crisp ribbon outline
        dl.AddLine(tl, tr, uCol, 1.55f);
        dl.AddLine(tr, br, uCol, 1.55f);
        dl.AddLine(br, mid, uCol, 1.55f);
        dl.AddLine(mid, bl, uCol, 1.55f);
        dl.AddLine(bl, tl, uCol, 1.55f);

        // Small horizontal preset bar detail inside ribbon
        dl.AddLine(new Vector2(c.X - w * 0.5f, c.Y - h * 0.32f), new Vector2(c.X + w * 0.5f, c.Y - h * 0.32f), uCol, 1.3f);
    }

    private static Vector3 SimpleHsv(float h, float s, float v)
    {
        float r = Math.Clamp(MathF.Abs(((h * 6f) % 6f) - 3f) - 1f, 0f, 1f);
        float g = Math.Clamp(MathF.Abs((((h + 2f / 3f) * 6f) % 6f) - 3f) - 1f, 0f, 1f);
        float b = Math.Clamp(MathF.Abs((((h + 1f / 3f) * 6f) % 6f) - 3f) - 1f, 0f, 1f);
        return new Vector3(
            v * (1f + s * (r - 1f)),
            v * (1f + s * (g - 1f)),
            v * (1f + s * (b - 1f)));
    }

    // ========================================================================
    //  STUDIO COMPACT UTILITY TOOLBAR ICONS (ROW 2)
    // ========================================================================
    public static void DrawToolbarDivider(float height = 24f)
    {
        ImGui.SameLine(0, 6);
        Vector2 p = ImGui.GetCursorScreenPos();
        ImGui.Dummy(new Vector2(2f, height));
        var dl = ImGui.GetWindowDrawList();
        dl.AddLine(
            new Vector2(p.X + 1f, p.Y + 4f),
            new Vector2(p.X + 1f, p.Y + height - 4f),
            U32(0.45f, 0.48f, 0.56f, 0.38f), 1.0f);
    }

    private static bool DrawToolButtonBase(
        string id,
        Vector2 size,
        bool active,
        bool enabled,
        bool dangerHover,
        Vector4 activeAccent,
        string tooltip,
        out Vector2 center,
        out uint iconColor,
        out bool rightClicked)
    {
        size = new Vector2(MathF.Max(20f, size.X), MathF.Max(20f, size.Y));
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;
        center = (origin + maxPos) * 0.5f;

        bool rawClick = ImGui.InvisibleButton(id, size);
        bool hovered  = ImGui.IsItemHovered();
        bool held     = ImGui.IsItemActive();
        rightClicked  = enabled && hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Right);
        bool clicked  = enabled && rawClick;

        Vector4 fill;
        Vector4 border;
        Vector4 fg;

        if (!enabled)
        {
            fill   = new Vector4(0.10f, 0.10f, 0.12f, 0.72f);
            border = new Vector4(0.24f, 0.25f, 0.29f, 0.35f);
            fg     = new Vector4(0.42f, 0.44f, 0.48f, 0.48f);
        }
        else if (active)
        {
            fill   = new Vector4(activeAccent.X * 0.24f + 0.06f, activeAccent.Y * 0.24f + 0.06f, activeAccent.Z * 0.24f + 0.07f, 1.0f);
            border = new Vector4(activeAccent.X, activeAccent.Y, activeAccent.Z, hovered ? 1.0f : 0.80f);
            fg     = new Vector4(
                Math.Min(activeAccent.X + 0.12f, 1f),
                Math.Min(activeAccent.Y + 0.12f, 1f),
                Math.Min(activeAccent.Z + 0.12f, 1f),
                1.0f);
        }
        else if (dangerHover && hovered)
        {
            fill   = new Vector4(0.32f, 0.13f, 0.15f, 1.0f);
            border = new Vector4(0.96f, 0.38f, 0.40f, 0.92f);
            fg     = new Vector4(1.00f, 0.62f, 0.62f, 1.0f);
        }
        else
        {
            fill   = hovered ? new Vector4(0.20f, 0.21f, 0.25f, 1.0f) : new Vector4(0.13f, 0.13f, 0.16f, 0.96f);
            border = hovered ? new Vector4(0.50f, 0.53f, 0.62f, 0.90f) : new Vector4(0.30f, 0.31f, 0.36f, 0.60f);
            fg     = hovered ? new Vector4(0.95f, 0.96f, 0.99f, 1.0f) : new Vector4(0.76f, 0.78f, 0.84f, 0.94f);
        }

        if (enabled && held)
            fill = new Vector4(fill.X * 0.82f, fill.Y * 0.82f, fill.Z * 0.82f, 1.0f);

        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(origin, maxPos, ImGui.ColorConvertFloat4ToU32(fill), 4.5f);
        dl.AddRect(origin, maxPos, ImGui.ColorConvertFloat4ToU32(border), 4.5f, ImDrawFlags.None, active ? 1.4f : 1.0f);

        iconColor = ImGui.ColorConvertFloat4ToU32(fg);

        if (hovered && !string.IsNullOrEmpty(tooltip))
            ImGui.SetTooltip(tooltip);

        return clicked;
    }

    public static bool DrawToolUndoButton(string id, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, enabled, false, Vector4.One, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();

        // Curved U-turn arrow pointing left (Undo)
        Vector2 tip   = new(c.X - 6.0f, c.Y - 2.2f);
        Vector2 topR  = new(c.X + 1.5f, c.Y - 2.2f);
        Vector2 arcC  = new(c.X + 1.5f, c.Y + 1.6f);
        float arcR    = 3.8f;

        // Top horizontal stem
        dl.AddLine(tip + new Vector2(1.0f, 0f), topR, col, 1.6f);

        // Right semicircle curve
        const int segs = 10;
        Vector2 prev = topR;
        for (int i = 1; i <= segs; i++)
        {
            float a = -MathF.PI * 0.5f + (i / (float)segs) * MathF.PI;
            Vector2 pt = arcC + new Vector2(MathF.Cos(a), MathF.Sin(a)) * arcR;
            dl.AddLine(prev, pt, col, 1.6f);
            prev = pt;
        }
        // Bottom short tail
        dl.AddLine(prev, new Vector2(c.X - 3.2f, arcC.Y + arcR), col, 1.6f);

        // Crisp arrowhead pointing left
        dl.AddLine(tip, tip + new Vector2(3.4f, -3.0f), col, 1.6f);
        dl.AddLine(tip, tip + new Vector2(3.4f,  3.0f), col, 1.6f);

        return clicked;
    }

    public static bool DrawToolRedoButton(string id, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, enabled, false, Vector4.One, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();

        // Curved U-turn arrow pointing right (Redo)
        Vector2 tip   = new(c.X + 6.0f, c.Y - 2.2f);
        Vector2 topL  = new(c.X - 1.5f, c.Y - 2.2f);
        Vector2 arcC  = new(c.X - 1.5f, c.Y + 1.6f);
        float arcR    = 3.8f;

        dl.AddLine(topL, tip - new Vector2(1.0f, 0f), col, 1.6f);

        const int segs = 10;
        Vector2 prev = topL;
        for (int i = 1; i <= segs; i++)
        {
            float a = -MathF.PI * 0.5f - (i / (float)segs) * MathF.PI;
            Vector2 pt = arcC + new Vector2(MathF.Cos(a), MathF.Sin(a)) * arcR;
            dl.AddLine(prev, pt, col, 1.6f);
            prev = pt;
        }
        dl.AddLine(prev, new Vector2(c.X + 3.2f, arcC.Y + arcR), col, 1.6f);

        // Crisp arrowhead pointing right
        dl.AddLine(tip, tip + new Vector2(-3.4f, -3.0f), col, 1.6f);
        dl.AddLine(tip, tip + new Vector2(-3.4f,  3.0f), col, 1.6f);

        return clicked;
    }

    public static bool DrawToolStoreBButton(string id, bool hasSnapshotB, Vector2 size, string tooltip)
    {
        var accent = new Vector4(0.32f, 0.85f, 0.98f, 1f);
        bool clicked = DrawToolButtonBase(id, size, false, true, false, accent, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();

        // Snapshot frame with centered '+' (Capture Snapshot B)
        float hw = 6.2f, hh = 5.2f;
        dl.AddRect(c - new Vector2(hw, hh), c + new Vector2(hw, hh), col, 2.0f, ImDrawFlags.None, 1.45f);

        // '+' inside frame
        dl.AddLine(new Vector2(c.X - 3.0f, c.Y), new Vector2(c.X + 3.0f, c.Y), col, 1.5f);
        dl.AddLine(new Vector2(c.X, c.Y - 3.0f), new Vector2(c.X, c.Y + 3.0f), col, 1.5f);

        // Glowing indicator dot in top-right when Slot B holds a snapshot
        if (hasSnapshotB)
        {
            Vector2 dot = new(c.X + hw + 2.2f, c.Y - hh - 1.5f);
            dl.AddCircleFilled(dot, 3.2f, U32(0.28f, 0.92f, 0.65f, 0.30f), 12);
            dl.AddCircleFilled(dot, 2.0f, U32(0.28f, 0.95f, 0.68f, 1.00f), 12);
        }

        return clicked;
    }

    public static bool DrawToolCompareABButton(string id, bool viewingB, bool hasSnapshotB, Vector2 size, string tooltip)
    {
        var goldAccent = new Vector4(1.00f, 0.76f, 0.26f, 1f);
        bool clicked = DrawToolButtonBase(id, size, viewingB, true, false, goldAccent, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();

        float hw = 7.0f, hh = 5.4f;
        Vector2 bMin = c - new Vector2(hw, hh);
        Vector2 bMax = c + new Vector2(hw, hh);

        // Active half fill (left = A, right = B)
        uint fillActive = viewingB
            ? U32(1.00f, 0.78f, 0.28f, 0.62f)
            : U32(0.76f, 0.80f, 0.88f, hasSnapshotB ? 0.34f : 0.16f);

        if (viewingB)
            dl.AddRectFilled(new Vector2(c.X, bMin.Y), bMax, fillActive, 1.5f);
        else
            dl.AddRectFilled(bMin, new Vector2(c.X, bMax.Y), fillActive, 1.5f);

        // Outer frame + center A|B divider
        dl.AddRect(bMin, bMax, col, 2.0f, ImDrawFlags.None, 1.45f);
        dl.AddLine(new Vector2(c.X, bMin.Y - 1.4f), new Vector2(c.X, bMax.Y + 1.4f), col, 1.5f);

        // Tiny crisp indicator dot inside active half
        float dotX = viewingB ? (c.X + hw * 0.5f) : (c.X - hw * 0.5f);
        dl.AddCircleFilled(new Vector2(dotX, c.Y), 1.65f, col, 10);

        return clicked;
    }

    public static bool DrawToolSplitWipeButton(string id, int splitMode, Vector2 size, string tooltip, out bool resetToOff)
    {
        var cyanAccent = new Vector4(0.28f, 0.88f, 1.00f, 1f);
        bool active = splitMode > 0;
        bool clicked = DrawToolButtonBase(id, size, active, true, false, cyanAccent, tooltip, out var c, out uint col, out resetToOff);
        var dl = ImGui.GetWindowDrawList();

        float hw = 7.2f, hh = 5.2f;
        Vector2 bMin = c - new Vector2(hw, hh);
        Vector2 bMax = c + new Vector2(hw, hh);
        uint shade = active ? U32(0.28f, 0.88f, 1.00f, 0.34f) : U32(0.65f, 0.68f, 0.75f, 0.14f);

        if (splitMode == 1) // Vertical wipe
        {
            dl.AddRectFilled(bMin, new Vector2(c.X, bMax.Y), shade, 1.5f);
            dl.AddRect(bMin, bMax, col, 2.0f, ImDrawFlags.None, 1.4f);
            dl.AddLine(new Vector2(c.X, bMin.Y - 2.0f), new Vector2(c.X, bMax.Y + 2.0f), col, 1.8f);
        }
        else if (splitMode == 2) // Horizontal wipe
        {
            dl.AddRectFilled(bMin, new Vector2(bMax.X, c.Y), shade, 1.5f);
            dl.AddRect(bMin, bMax, col, 2.0f, ImDrawFlags.None, 1.4f);
            dl.AddLine(new Vector2(bMin.X - 2.0f, c.Y), new Vector2(bMax.X + 2.0f, c.Y), col, 1.8f);
        }
        else if (splitMode == 3) // Diagonal wipe
        {
            dl.AddTriangleFilled(bMin, new Vector2(bMax.X, bMin.Y), new Vector2(bMin.X, bMax.Y), shade);
            dl.AddRect(bMin, bMax, col, 2.0f, ImDrawFlags.None, 1.4f);
            dl.AddLine(new Vector2(bMin.X - 1.2f, bMax.Y + 1.2f), new Vector2(bMax.X + 1.2f, bMin.Y - 1.2f), col, 1.8f);
        }
        else // Off
        {
            dl.AddRect(bMin, bMax, col, 2.0f, ImDrawFlags.None, 1.35f);
            // Subtle dotted/split preview
            dl.AddLine(new Vector2(c.X, bMin.Y + 1.5f), new Vector2(c.X, c.Y - 1.0f), col, 1.2f);
            dl.AddLine(new Vector2(c.X, c.Y + 1.0f), new Vector2(c.X, bMax.Y - 1.5f), col, 1.2f);
        }

        return clicked;
    }

    public static bool DrawToolClipWarningButton(string id, bool showClipping, Vector2 size, string tooltip)
    {
        var warnAccent = new Vector4(1.00f, 0.38f, 0.30f, 1f);
        bool clicked = DrawToolButtonBase(id, size, showClipping, true, false, warnAccent, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();

        // Lightroom-style Clipping Warning Triangle with '!'
        Vector2 pTop = new(c.X, c.Y - 6.0f);
        Vector2 pBL  = new(c.X - 6.8f, c.Y + 5.2f);
        Vector2 pBR  = new(c.X + 6.8f, c.Y + 5.2f);

        if (showClipping)
            dl.AddTriangleFilled(pTop, pBR, pBL, U32(1.00f, 0.34f, 0.26f, 0.26f));

        dl.AddTriangle(pTop, pBR, pBL, col, 1.5f);

        // Exclamation mark inside triangle
        dl.AddLine(new Vector2(c.X, c.Y - 2.2f), new Vector2(c.X, c.Y + 1.6f), col, 1.6f);
        dl.AddCircleFilled(new Vector2(c.X, c.Y + 3.5f), 1.0f, col, 8);

        return clicked;
    }

    public static bool DrawToolResetButton(string id, Vector2 size, string tooltip)
    {
        var redAccent = new Vector4(0.98f, 0.38f, 0.40f, 1f);
        bool clicked = DrawToolButtonBase(id, size, false, true, true, redAccent, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();

        // Circular counter-clockwise Reset arrow (280 deg arc + crisp tip)
        float r = 5.4f;
        const int segs = 16;
        float startA = -MathF.PI * 0.72f;
        float endA   =  MathF.PI * 0.90f;

        Vector2 prev = c + new Vector2(MathF.Cos(startA), MathF.Sin(startA)) * r;
        Vector2 tip  = prev;
        for (int i = 1; i <= segs; i++)
        {
            float a = startA + (i / (float)segs) * (endA - startA);
            Vector2 pt = c + new Vector2(MathF.Cos(a), MathF.Sin(a)) * r;
            dl.AddLine(prev, pt, col, 1.6f);
            prev = pt;
        }

        // Arrowhead at startA pointing counter-clockwise
        dl.AddLine(tip, tip + new Vector2(0.0f, -3.5f), col, 1.6f);
        dl.AddLine(tip, tip + new Vector2(3.6f,  0.4f), col, 1.6f);

        return clicked;
    }
}
