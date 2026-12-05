using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace HelestheticStudio.UI;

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

    public static bool DrawStageToggleButton(string id, ToggleVisualState state, Vector2 size, string tooltip)
    {
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;

        bool clicked = ImGui.InvisibleButton(id, size);
        bool hovered = ImGui.IsItemHovered();
        bool held    = ImGui.IsItemActive();

        var dl = ImGui.GetWindowDrawList();
        DrawButtonFrame(dl, origin, maxPos, state, hovered, held,
            activeBorder: new Vector4(0.26f, 0.86f, 1.00f, 0.95f),
            activeFill:   new Vector4(0.09f, 0.21f, 0.26f, 1.00f));

        Vector2 c = (origin + maxPos) * 0.5f;
        float unit = MathF.Min(size.X, size.Y);
        float s = unit * 0.30f;

        uint stroke, softFill, accentCore;
        if (state == ToggleVisualState.Active)
        {
            stroke     = U32(0.32f, 0.92f, 1.00f, 1.00f);
            softFill   = U32(0.24f, 0.84f, 1.00f, 0.26f);
            accentCore = U32(0.75f, 0.98f, 1.00f, 0.95f);
            // Soft cyan stage glow
            dl.AddCircleFilled(c, s * 1.15f, U32(0.22f, 0.84f, 1.00f, 0.14f), 20);
        }
        else if (state == ToggleVisualState.Standby)
        {
            stroke     = U32(1.00f, 0.78f, 0.32f, 0.86f);
            softFill   = U32(1.00f, 0.78f, 0.32f, 0.16f);
            accentCore = U32(1.00f, 0.84f, 0.45f, 0.80f);
        }
        else
        {
            float alpha = hovered ? 0.84f : 0.58f;
            stroke     = U32(0.74f, 0.78f, 0.84f, alpha);
            softFill   = U32(0.62f, 0.66f, 0.72f, alpha * 0.24f);
            accentCore = U32(0.78f, 0.82f, 0.88f, alpha * 0.85f);
        }

        // Vector 3D Cyclorama Stage Floor + Curved Back Wall + Isometric Prop Diamond
        Vector2 fl = c + new Vector2(-s * 1.05f,  s * 0.78f);
        Vector2 fr = c + new Vector2( s * 1.05f,  s * 0.78f);
        Vector2 bl = c + new Vector2(-s * 0.72f,  s * 0.10f);
        Vector2 br = c + new Vector2( s * 0.72f,  s * 0.10f);
        Vector2 tl = c + new Vector2(-s * 0.72f, -s * 0.82f);
        Vector2 tr = c + new Vector2( s * 0.72f, -s * 0.82f);

        dl.AddQuadFilled(bl, br, fr, fl, softFill);
        dl.AddQuad(tl, tr, br, bl, stroke, 1.35f);
        dl.AddLine(bl, fl, stroke, 1.35f);
        dl.AddLine(br, fr, stroke, 1.35f);
        dl.AddLine(fl, fr, stroke, 1.50f);

        // Centered floating 3D isometric prop diamond
        Vector2 dTop = c + new Vector2( 0f, -s * 0.50f);
        Vector2 dRgt = c + new Vector2( s * 0.38f, -s * 0.22f);
        Vector2 dBot = c + new Vector2( 0f,  s * 0.06f);
        Vector2 dLft = c + new Vector2(-s * 0.38f, -s * 0.22f);
        dl.AddQuadFilled(dTop, dRgt, dBot, dLft, softFill);
        dl.AddQuad(dTop, dRgt, dBot, dLft, accentCore, 1.15f);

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
            "Camera ISP (Sensor Matrix & Profiles)",
            "Lens & DoF (Aperture, Bokeh & 3D Eye-AF)",
            "Tone & Finish (WB, Exposure, Clarity, Tonemap)",
            "Wheels & HSL (3-Way Lift/Gamma/Gain & Selective HSL)",
            "Curves (Click-Drag Monotone Spline Curves)",
            "Presets & Starter Looks",
        ];

        Vector4 colorAccent = new(0.28f, 0.92f, 0.62f, 1f); // Uniform Camera & Color Mint Green
        Vector4[] accents =
        [
            colorAccent,
            colorAccent,
            colorAccent,
            colorAccent,
            colorAccent,
            colorAccent,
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

            // Frosted-glass tab background pill
            StudioTheme.DrawGlassCardBackground(dl, origin, maxPos, accents[i], 6f, isAct, hov);

            // Active glowing bottom accent bar
            if (isAct)
            {
                dl.AddRectFilled(
                    new Vector2(origin.X + 4f, maxPos.Y - 3.6f),
                    new Vector2(maxPos.X - 4f, maxPos.Y),
                    ImGui.ColorConvertFloat4ToU32(new Vector4(accents[i].X, accents[i].Y, accents[i].Z, 0.28f)), 2f);
                dl.AddRectFilled(
                    new Vector2(origin.X + 5f, maxPos.Y - 2.6f),
                    new Vector2(maxPos.X - 5f, maxPos.Y),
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

    public static bool DrawToolPopoutButton(string id, bool isPoppedOut, Vector2 size, string tooltip)
    {
        var accent = isPoppedOut ? new Vector4(0.32f, 0.92f, 0.64f, 1f) : new Vector4(0.38f, 0.84f, 1.00f, 1f);
        bool clicked = DrawToolButtonBase(id, size, isPoppedOut, true, false, accent, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();

        // Outer window frame
        Vector2 bMin = c + new Vector2(-5.8f, -4.8f);
        Vector2 bMax = c + new Vector2( 4.6f,  5.2f);
        dl.AddRect(bMin, bMax, col, 1.5f, ImDrawFlags.None, 1.35f);

        if (!isPoppedOut)
        {
            // Pop-Out arrow (up-right)
            Vector2 a0 = c + new Vector2(-0.8f,  0.8f);
            Vector2 a1 = c + new Vector2( 6.0f, -6.0f);
            dl.AddLine(a0, a1, col, 1.65f);
            dl.AddLine(a1, a1 + new Vector2(-4.0f, 0.0f), col, 1.65f);
            dl.AddLine(a1, a1 + new Vector2( 0.0f, 4.0f), col, 1.65f);
        }
        else
        {
            // Dock-Back arrow (down-left into window)
            Vector2 a0 = c + new Vector2( 6.0f, -6.0f);
            Vector2 a1 = c + new Vector2(-0.8f,  0.8f);
            dl.AddLine(a0, a1, col, 1.65f);
            dl.AddLine(a1, a1 + new Vector2( 4.0f,  0.0f), col, 1.65f);
            dl.AddLine(a1, a1 + new Vector2( 0.0f, -4.0f), col, 1.65f);
        }

        return clicked;
    }

    public static bool DrawToolVerticalPreviewButton(string id, bool active, Vector2 size, string tooltip, out bool rightClicked)
    {
        var accent = new Vector4(0.32f, 0.92f, 0.68f, 1f);
        bool clicked = DrawToolButtonBase(id, size, active, true, false, accent, tooltip, out var c, out uint col, out bool hovered);
        rightClicked = hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Right);
        var dl = ImGui.GetWindowDrawList();

        // Crisp 9:16 portrait frame with subtle rule-of-thirds grid
        float fw = 9.0f;
        float fh = 14.0f;
        Vector2 bMin = new(c.X - fw * 0.5f, c.Y - fh * 0.5f);
        Vector2 bMax = new(c.X + fw * 0.5f, c.Y + fh * 0.5f);

        if (active)
            dl.AddRectFilled(bMin, bMax, U32(accent.X, accent.Y, accent.Z, 0.24f), 1.5f);

        dl.AddRect(bMin, bMax, col, 1.5f, ImDrawFlags.None, 1.45f);

        // Subtle inner thirds tick lines
        uint gridCol = active ? U32(accent.X, accent.Y, accent.Z, 0.70f) : U32(0.85f, 0.88f, 0.94f, 0.42f);
        dl.AddLine(new Vector2(bMin.X + fw / 3f, bMin.Y + 1.5f), new Vector2(bMin.X + fw / 3f, bMax.Y - 1.5f), gridCol, 0.9f);
        dl.AddLine(new Vector2(bMin.X + fw * 2f / 3f, bMin.Y + 1.5f), new Vector2(bMin.X + fw * 2f / 3f, bMax.Y - 1.5f), gridCol, 0.9f);
        dl.AddLine(new Vector2(bMin.X + 1.5f, bMin.Y + fh / 3f), new Vector2(bMax.X - 1.5f, bMin.Y + fh / 3f), gridCol, 0.9f);
        dl.AddLine(new Vector2(bMin.X + 1.5f, bMin.Y + fh * 2f / 3f), new Vector2(bMax.X - 1.5f, bMin.Y + fh * 2f / 3f), gridCol, 0.9f);

        return clicked;
    }

    // ========================================================================
    //  STUDIO v2.0 — PERSISTENT WORKSPACE SWITCHER (HUB | LIGHTING | COLOR | SETTINGS)
    // ========================================================================
    public static int DrawWorkspaceSwitcher(int activeMode, bool lightingLive, bool colorLive, bool stageLive = false)
    {
        float availW = ImGui.GetContentRegionAvail().X;
        const float gap = 4f;
        const float h = 28f;
        float hubW = 32f;  // Icon-only Home button (symmetric with Settings Gear!)
        float gearW = 32f;
        float remW = MathF.Max(220f, availW - hubW - gearW - gap * 4f);

        // Proportional width allocation based on actual text + icon + live dot widths
        // so all 3 module tabs have balanced breathing room and never clip.
        const string lightLabel = "Lighting & GI";
        const string stageLabel = "Stage & 3D";
        const string colorLabel = "Camera & Color";

        float wLightRaw = ImGui.CalcTextSize(lightLabel).X + 34f + (lightingLive ? 9f : 0f);
        float wStageRaw = ImGui.CalcTextSize(stageLabel).X + 34f + (stageLive    ? 9f : 0f);
        float wColorRaw = ImGui.CalcTextSize(colorLabel).X + 34f + (colorLive    ? 9f : 0f);
        float sumRaw = MathF.Max(1f, wLightRaw + wStageRaw + wColorRaw);

        float wLight = MathF.Floor(remW * (wLightRaw / sumRaw));
        float wStage = MathF.Floor(remW * (wStageRaw / sumRaw));
        float wColor = MathF.Max(70f, remW - wLight - wStage);

        var dl = ImGui.GetWindowDrawList();

        // 0: Hub (Icon-only Home button)
        if (DrawSwitcherHomeButton("##ws_hub", new Vector2(hubW, h), activeMode == 0,
            new Vector4(0.72f, 0.78f, 0.96f, 1f), dl))
            activeMode = 0;

        ImGui.SameLine(0, gap);
        // 1: Lighting & GI
        if (DrawSwitcherPill("##ws_light", lightLabel, new Vector2(wLight, h), activeMode == 1,
            new Vector4(1.00f, 0.78f, 0.28f, 1f), lightingLive, 1, dl))
            activeMode = 1;

        ImGui.SameLine(0, gap);
        // 4: Stage & 3D (Modular 3D Prop / Cyclorama / SDF Engine)
        if (DrawSwitcherPill("##ws_stage", stageLabel, new Vector2(wStage, h), activeMode == 4,
            new Vector4(0.24f, 0.84f, 1.00f, 1f), stageLive, 3, dl))
            activeMode = 4;

        ImGui.SameLine(0, gap);
        // 2: Camera & Color
        if (DrawSwitcherPill("##ws_color", colorLabel, new Vector2(wColor, h), activeMode == 2,
            new Vector4(0.28f, 0.92f, 0.62f, 1f), colorLive, 2, dl))
            activeMode = 2;

        ImGui.SameLine(0, gap);
        // 3: Settings (Gear icon)
        if (DrawSwitcherGearButton("##ws_settings", new Vector2(gearW, h), activeMode == 3,
            new Vector4(0.45f, 0.85f, 1.00f, 1f), dl))
            activeMode = 3;

        return activeMode;
    }

    private static bool DrawSwitcherHomeButton(
        string id, Vector2 size, bool active, Vector4 accent, ImDrawListPtr dl)
    {
        size = new Vector2(MathF.Max(28f, size.X), MathF.Max(22f, size.Y));
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;

        bool clicked = ImGui.InvisibleButton(id, size);
        bool hov = ImGui.IsItemHovered();
        bool held = ImGui.IsItemActive();

        StudioTheme.DrawGlassCardBackground(dl, origin, maxPos, accent, 6f, active, hov, held);

        if (active)
        {
            dl.AddRectFilled(
                new Vector2(origin.X + 3f, maxPos.Y - 3.4f),
                new Vector2(maxPos.X - 3f, maxPos.Y),
                ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.28f)), 2f);
            dl.AddRectFilled(
                new Vector2(origin.X + 4f, maxPos.Y - 2.4f),
                new Vector2(maxPos.X - 4f, maxPos.Y),
                ImGui.ColorConvertFloat4ToU32(accent), 1.5f);
        }

        Vector4 fg = active ? accent : (hov ? new Vector4(0.92f, 0.94f, 0.98f, 1f) : new Vector4(0.72f, 0.75f, 0.82f, 0.94f));
        uint uFg = ImGui.ColorConvertFloat4ToU32(fg);

        Vector2 ic = new(origin.X + size.X * 0.5f, origin.Y + size.Y * 0.5f - (active ? 0.5f : 0f));
        // Clean centered vector House icon
        dl.AddLine(new Vector2(ic.X - 6.0f, ic.Y - 0.2f), new Vector2(ic.X, ic.Y - 5.8f), uFg, 1.6f);
        dl.AddLine(new Vector2(ic.X, ic.Y - 5.8f), new Vector2(ic.X + 6.0f, ic.Y - 0.2f), uFg, 1.6f);
        dl.AddRect(new Vector2(ic.X - 4.4f, ic.Y - 0.4f), new Vector2(ic.X + 4.4f, ic.Y + 5.2f), uFg, 1f, ImDrawFlags.None, 1.45f);

        if (hov)
            ImGui.SetTooltip("Studio Hub\nQuick Module Launcher, Full Scene Presets, User Guide & Patch Notes.");

        return clicked;
    }

    private static bool DrawSwitcherGearButton(
        string id, Vector2 size, bool active, Vector4 accent, ImDrawListPtr dl)
    {
        size = new Vector2(MathF.Max(28f, size.X), MathF.Max(22f, size.Y));
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;

        bool clicked = ImGui.InvisibleButton(id, size);
        bool hov = ImGui.IsItemHovered();
        bool held = ImGui.IsItemActive();

        StudioTheme.DrawGlassCardBackground(dl, origin, maxPos, accent, 6f, active, hov, held);

        if (active)
        {
            dl.AddRectFilled(
                new Vector2(origin.X + 3f, maxPos.Y - 3.4f),
                new Vector2(maxPos.X - 3f, maxPos.Y),
                ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.28f)), 2f);
            dl.AddRectFilled(
                new Vector2(origin.X + 4f, maxPos.Y - 2.4f),
                new Vector2(maxPos.X - 4f, maxPos.Y),
                ImGui.ColorConvertFloat4ToU32(accent), 1.5f);
        }

        Vector4 fg = active ? accent : (hov ? new Vector4(0.92f, 0.94f, 0.98f, 1f) : new Vector4(0.72f, 0.75f, 0.82f, 0.94f));
        uint uFg = ImGui.ColorConvertFloat4ToU32(fg);

        Vector2 c = new(origin.X + size.X * 0.5f, origin.Y + size.Y * 0.5f - (active ? 0.5f : 0f));
        // Clean 8-tooth vector gear
        dl.AddCircle(c, 4.4f, uFg, 18, 1.6f);
        dl.AddCircleFilled(c, 1.8f, uFg, 12);
        for (int k = 0; k < 8; k++)
        {
            float a = (k / 8f) * MathF.PI * 2f;
            Vector2 dir = new(MathF.Cos(a), MathF.Sin(a));
            dl.AddLine(c + dir * 4.7f, c + dir * 6.8f, uFg, 1.8f);
        }

        if (hov)
            ImGui.SetTooltip("Studio Settings\nAutomation, Window Opacity, 3D Gizmo Scale, Defaults & Bridge Diagnostics.");

        return clicked;
    }

    private static bool DrawSwitcherPill(
        string id, string label, Vector2 size, bool active, Vector4 accent, bool liveDot, int iconKind, ImDrawListPtr dl)
    {
        size = new Vector2(MathF.Max(40f, size.X), MathF.Max(22f, size.Y));
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;

        bool clicked = ImGui.InvisibleButton(id, size);
        bool hov = ImGui.IsItemHovered();
        bool held = ImGui.IsItemActive();

        StudioTheme.DrawGlassCardBackground(dl, origin, maxPos, accent, 6f, active, hov, held);

        if (active)
        {
            dl.AddRectFilled(
                new Vector2(origin.X + 4f, maxPos.Y - 3.4f),
                new Vector2(maxPos.X - 4f, maxPos.Y),
                ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.28f)), 2f);
            dl.AddRectFilled(
                new Vector2(origin.X + 5f, maxPos.Y - 2.4f),
                new Vector2(maxPos.X - 5f, maxPos.Y),
                ImGui.ColorConvertFloat4ToU32(accent), 1.5f);
        }

        Vector4 fg = active ? accent : (hov ? new Vector4(0.92f, 0.94f, 0.98f, 1f) : new Vector4(0.72f, 0.75f, 0.82f, 0.94f));
        uint uFg = ImGui.ColorConvertFloat4ToU32(fg);

        Vector2 textSize = ImGui.CalcTextSize(label);
        float iconW = 13f;
        float iconGap = 5f;
        float contentW = iconW + iconGap + textSize.X + (liveDot ? 9f : 0f);
        float startX = origin.X + MathF.Max(5f, (size.X - contentW) * 0.5f);
        float cy = origin.Y + size.Y * 0.5f - (active ? 0.5f : 0f);
        Vector2 ic = new(startX + 6.0f, cy);

        dl.PushClipRect(origin + new Vector2(2f, 0f), maxPos - new Vector2(2f, 0f), true);

        if (iconKind == 0) // House icon (Hub)
        {
            dl.AddLine(new Vector2(ic.X - 5.2f, ic.Y - 0.5f), new Vector2(ic.X, ic.Y - 5.2f), uFg, 1.45f);
            dl.AddLine(new Vector2(ic.X, ic.Y - 5.2f), new Vector2(ic.X + 5.2f, ic.Y - 0.5f), uFg, 1.45f);
            dl.AddRect(new Vector2(ic.X - 3.8f, ic.Y - 0.5f), new Vector2(ic.X + 3.8f, ic.Y + 4.8f), uFg, 1f, ImDrawFlags.None, 1.3f);
        }
        else if (iconKind == 1) // Sun / Light icon (Lighting & GI)
        {
            dl.AddCircleFilled(ic, 2.8f, uFg, 12);
            for (int k = 0; k < 6; k++)
            {
                float a = (k / 6f) * MathF.PI * 2f;
                Vector2 dir = new(MathF.Cos(a), MathF.Sin(a));
                dl.AddLine(ic + dir * 4.2f, ic + dir * 6.0f, uFg, 1.25f);
            }
        }
        else if (iconKind == 3) // Isometric 3D Stage Cube icon (Stage & 3D)
        {
            Vector2 top = ic + new Vector2(0f, -5.4f);
            Vector2 rgt = ic + new Vector2(4.8f, -2.6f);
            Vector2 lft = ic + new Vector2(-4.8f, -2.6f);
            Vector2 mid = ic + new Vector2(0f, 0.2f);
            Vector2 bR  = ic + new Vector2(4.8f, 2.8f);
            Vector2 bL  = ic + new Vector2(-4.8f, 2.8f);
            Vector2 bot = ic + new Vector2(0f, 5.4f);
            dl.AddQuad(top, rgt, mid, lft, uFg, 1.25f);
            dl.AddLine(lft, bL, uFg, 1.25f);
            dl.AddLine(rgt, bR, uFg, 1.25f);
            dl.AddLine(mid, bot, uFg, 1.25f);
            dl.AddLine(bL, bot, uFg, 1.25f);
            dl.AddLine(bR, bot, uFg, 1.25f);
        }
        else // Mini RGB triangle discs (Camera & Color)
        {
            dl.AddCircleFilled(ic + new Vector2(0f, -2.5f), 2.4f, active ? U32(1f, 0.30f, 0.34f, 0.92f) : uFg, 12);
            dl.AddCircleFilled(ic + new Vector2(-2.3f, 2.0f), 2.4f, active ? U32(0.22f, 0.92f, 0.45f, 0.90f) : uFg, 12);
            dl.AddCircleFilled(ic + new Vector2(2.3f, 2.0f), 2.4f, active ? U32(0.28f, 0.62f, 1f, 0.90f) : uFg, 12);
        }

        dl.AddText(new Vector2(startX + iconW + iconGap, cy - textSize.Y * 0.5f), uFg, label);

        if (liveDot)
        {
            Vector2 dot = new(startX + iconW + iconGap + textSize.X + 5.5f, cy);
            dl.AddCircleFilled(dot, 3.4f, U32(0.25f, 0.95f, 0.55f, 0.28f), 12);
            dl.AddCircleFilled(dot, 2.1f, U32(0.25f, 0.95f, 0.55f, 1.00f), 12);
        }

        dl.PopClipRect();

        return clicked;
    }

    // ========================================================================
    //  STUDIO v2.0 — HUB LAUNCHER HERO CARDS
    // ========================================================================
    public static bool DrawHubModuleCard(
        string id,
        Vector2 size,
        int emblemKind, // 0 = Lighting & GI, 1 = Camera & Color, 2 = Stage & 3D
        string title,
        string subtitle,
        string line1,
        string line2,
        bool anyLive,
        Vector4 accent)
    {
        size = new Vector2(MathF.Max(135f, size.X), MathF.Max(148f, size.Y));
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;

        bool clicked = ImGui.InvisibleButton(id, size);
        bool hov = ImGui.IsItemHovered();
        bool held = ImGui.IsItemActive();

        var dl = ImGui.GetWindowDrawList();

        StudioTheme.DrawGlassCardBackground(dl, origin, maxPos, accent, 9f, anyLive || hov, hov, held);

        // Top glowing accent strip + soft outer aura
        dl.AddRectFilled(
            new Vector2(origin.X + 12f, origin.Y + 0.5f),
            new Vector2(maxPos.X - 12f, origin.Y + 3.2f),
            ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, hov ? 1.0f : (anyLive ? 0.82f : 0.52f))), 2f);

        // Top-right LIVE badge dot
        if (anyLive)
        {
            Vector2 dPos = new(maxPos.X - 14f, origin.Y + 14f);
            dl.AddCircleFilled(dPos, 5.5f, U32(0.25f, 0.95f, 0.55f, 0.24f), 16);
            dl.AddCircleFilled(dPos, 3.0f, U32(0.25f, 0.95f, 0.55f, 1.00f), 16);
        }

        // Hero Vector Emblem centered in upper portion with soft radial glass halo
        Vector2 ec = new(origin.X + size.X * 0.5f, origin.Y + 48f);
        dl.AddCircleFilled(ec, 34f, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, hov ? 0.09f : 0.045f)), 32);
        dl.AddCircleFilled(ec, 25f, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, hov ? 0.16f : 0.09f)), 32);

        if (emblemKind == 0) // Studio Softbox + GI Bounce Rays
        {
            uint gold = U32(1.00f, 0.80f, 0.28f, hov ? 1.0f : 0.90f);
            uint goldSoft = U32(1.00f, 0.80f, 0.28f, 0.24f);
            Vector2 bMin = ec - new Vector2(14f, 11f);
            Vector2 bMax = ec + new Vector2(14f, 11f);
            dl.AddRectFilled(bMin, bMax, goldSoft, 3.5f);
            dl.AddRect(bMin, bMax, gold, 3.5f, ImDrawFlags.None, 1.8f);
            dl.AddCircleFilled(ec, 4.5f, gold, 16);
            for (int k = 0; k < 8; k++)
            {
                float a = (k / 8f) * MathF.PI * 2f;
                Vector2 dir = new(MathF.Cos(a), MathF.Sin(a));
                dl.AddLine(ec + dir * 18f, ec + dir * 23f, gold, 1.6f);
            }
        }
        else if (emblemKind == 1) // RGB Prism Discs + Camera Aperture Ring
        {
            float spread = 7.5f, cr = 8.5f;
            Vector2 pR = ec + new Vector2(0f, -spread * 0.95f);
            Vector2 pG = ec + new Vector2(-spread * 0.95f, spread * 0.72f);
            Vector2 pB = ec + new Vector2(spread * 0.95f, spread * 0.72f);
            dl.AddCircleFilled(pR, cr, U32(1.00f, 0.26f, 0.32f, 0.75f), 24);
            dl.AddCircleFilled(pG, cr, U32(0.18f, 0.92f, 0.44f, 0.72f), 24);
            dl.AddCircleFilled(pB, cr, U32(0.24f, 0.58f, 1.00f, 0.75f), 24);
            dl.AddCircle(pR, cr, U32(1.00f, 0.65f, 0.68f, 0.95f), 24, 1.3f);
            dl.AddCircle(pG, cr, U32(0.65f, 1.00f, 0.76f, 0.95f), 24, 1.3f);
            dl.AddCircle(pB, cr, U32(0.68f, 0.85f, 1.00f, 0.95f), 24, 1.3f);
            dl.AddCircleFilled(ec + new Vector2(0f, 1.2f), 3.2f, U32(1f, 1f, 1f, 0.72f), 16);
        }
        else // emblemKind == 2: 3D Virtual Stage / Cyclorama Cove + 3D Prop Cube
        {
            uint cyan     = U32(0.28f, 0.88f, 1.00f, hov ? 1.00f : 0.92f);
            uint cyanSoft = U32(0.28f, 0.88f, 1.00f, 0.22f);
            // Cyclorama perspective stage floor & curved back wall silhouette
            Vector2 fl = ec + new Vector2(-18f,  12f);
            Vector2 fr = ec + new Vector2( 18f,  12f);
            Vector2 bl = ec + new Vector2(-12f,   1f);
            Vector2 br = ec + new Vector2( 12f,   1f);
            Vector2 tl = ec + new Vector2(-12f, -15f);
            Vector2 tr = ec + new Vector2( 12f, -15f);
            dl.AddQuadFilled(bl, br, fr, fl, cyanSoft);
            dl.AddQuad(tl, tr, br, bl, cyan, 1.6f);
            dl.AddLine(bl, fl, cyan, 1.6f);
            dl.AddLine(br, fr, cyan, 1.6f);
            dl.AddLine(fl, fr, cyan, 1.8f);
            // Center 3D isometric prop diamond hovering on stage
            Vector2 top = ec + new Vector2( 0f, -9f);
            Vector2 rgt = ec + new Vector2( 7f, -4f);
            Vector2 bot = ec + new Vector2( 0f,  1f);
            Vector2 lft = ec + new Vector2(-7f, -4f);
            dl.AddQuadFilled(top, rgt, bot, lft, U32(0.65f, 0.95f, 1.00f, 0.35f));
            dl.AddQuad(top, rgt, bot, lft, U32(0.85f, 0.98f, 1.00f, 0.98f), 1.4f);
            dl.AddLine(bot, ec + new Vector2(0f, 7f), U32(0.85f, 0.98f, 1.00f, 0.80f), 1.3f);
        }

        // Centered typography
        uint titleCol = ImGui.ColorConvertFloat4ToU32(hov ? accent : new Vector4(0.95f, 0.96f, 0.99f, 1f));
        uint subCol   = U32(0.76f, 0.79f, 0.86f, 0.92f);
        uint dimCol   = U32(0.58f, 0.61f, 0.68f, 0.90f);

        void DrawCenteredText(float y, uint col, string text)
        {
            float tw = ImGui.CalcTextSize(text).X;
            dl.AddText(new Vector2(origin.X + MathF.Max(8f, (size.X - tw) * 0.5f), y), col, text);
        }

        bool hasDetails = !string.IsNullOrEmpty(line1) || !string.IsNullOrEmpty(line2);
        DrawCenteredText(origin.Y + (hasDetails ? 86f : 88f), titleCol, title);
        DrawCenteredText(origin.Y + (hasDetails ? 106f : 109f), subCol, subtitle);
        if (!string.IsNullOrEmpty(line1))
            DrawCenteredText(origin.Y + 128f, dimCol, line1);
        if (!string.IsNullOrEmpty(line2))
            DrawCenteredText(origin.Y + 144f, dimCol, line2);

        // Footer CTA pill
        string cta = hov ? "Open Workspace  ->" : "Click to Open";
        float ctaW = ImGui.CalcTextSize(cta).X + 20f;
        Vector2 cMin = new(origin.X + (size.X - ctaW) * 0.5f, maxPos.Y - 30f);
        Vector2 cMax = new(cMin.X + ctaW, maxPos.Y - 10f);
        dl.AddRectFilled(cMin, cMax, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, hov ? 0.28f : 0.14f)), 4f);
        dl.AddRect(cMin, cMax, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, hov ? 0.90f : 0.45f)), 4f);
        DrawCenteredText(cMin.Y + 3f, ImGui.ColorConvertFloat4ToU32(accent), cta);

        return clicked;
    }

    // ========================================================================
    //  STUDIO v2.0 — LIGHTING & SSGI TOP ICON TOGGLES
    // ========================================================================
    public static bool DrawLightToggleButton(string id, ToggleVisualState state, Vector2 size, string tooltip)
    {
        size = new Vector2(MathF.Max(20f, size.X), MathF.Max(20f, size.Y));
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;
        bool clicked = ImGui.InvisibleButton(id, size);
        bool hovered = ImGui.IsItemHovered();
        bool held    = ImGui.IsItemActive();

        var dl = ImGui.GetWindowDrawList();
        DrawButtonFrame(dl, origin, maxPos, state, hovered, held,
            activeBorder: new Vector4(1.00f, 0.80f, 0.28f, 0.95f),
            activeFill:   new Vector4(0.24f, 0.19f, 0.10f, 1.00f));

        Vector2 c = (origin + maxPos) * 0.5f;
        float r = MathF.Min(size.X, size.Y) * 0.23f;

        uint fg = state == ToggleVisualState.Active
            ? U32(1.00f, 0.85f, 0.34f, 1.00f)
            : (state == ToggleVisualState.Standby
                ? U32(0.95f, 0.72f, 0.28f, 0.72f)
                : U32(0.74f, 0.76f, 0.82f, hovered ? 0.86f : 0.62f));

        if (state == ToggleVisualState.Active)
            dl.AddCircleFilled(c, r * 1.55f, U32(1.00f, 0.80f, 0.25f, 0.20f), 20);

        // Studio Softbox emitter + 4 rays
        Vector2 bMin = c - new Vector2(r * 0.95f, r * 0.72f);
        Vector2 bMax = c + new Vector2(r * 0.95f, r * 0.72f);
        dl.AddRectFilled(bMin, bMax, state == ToggleVisualState.Active ? U32(1.00f, 0.86f, 0.42f, 0.35f) : U32(0.6f, 0.62f, 0.68f, 0.14f), 2.2f);
        dl.AddRect(bMin, bMax, fg, 2.2f, ImDrawFlags.None, 1.45f);

        for (int k = 0; k < 4; k++)
        {
            float a = (k / 4f) * MathF.PI * 2f + MathF.PI * 0.25f;
            Vector2 dir = new(MathF.Cos(a), MathF.Sin(a));
            dl.AddLine(c + dir * (r * 1.15f), c + dir * (r * 1.55f), fg, 1.35f);
        }

        if (hovered && !string.IsNullOrEmpty(tooltip))
            ImGui.SetTooltip(tooltip);
        return clicked;
    }

    public static bool DrawSsgiToggleButton(string id, ToggleVisualState state, Vector2 size, string tooltip)
    {
        size = new Vector2(MathF.Max(20f, size.X), MathF.Max(20f, size.Y));
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;
        bool clicked = ImGui.InvisibleButton(id, size);
        bool hovered = ImGui.IsItemHovered();
        bool held    = ImGui.IsItemActive();

        var dl = ImGui.GetWindowDrawList();
        DrawButtonFrame(dl, origin, maxPos, state, hovered, held,
            activeBorder: new Vector4(0.30f, 0.94f, 0.62f, 0.95f),
            activeFill:   new Vector4(0.10f, 0.23f, 0.18f, 1.00f));

        Vector2 c = (origin + maxPos) * 0.5f;
        float r = MathF.Min(size.X, size.Y) * 0.25f;

        uint fg = state == ToggleVisualState.Active
            ? U32(0.32f, 0.96f, 0.65f, 1.00f)
            : (state == ToggleVisualState.Standby
                ? U32(0.95f, 0.78f, 0.30f, 0.72f)
                : U32(0.74f, 0.76f, 0.82f, hovered ? 0.86f : 0.62f));

        if (state == ToggleVisualState.Active)
            dl.AddCircleFilled(c, r * 1.45f, U32(0.28f, 0.94f, 0.62f, 0.18f), 20);

        // Global Illumination Bounce Sphere + indirect bounce arc
        dl.AddCircle(c, r * 0.88f, fg, 20, 1.45f);
        dl.AddCircleFilled(c + new Vector2(-r * 0.28f, -r * 0.28f), r * 0.30f, fg, 12);
        // Bounce wave arrow underneath
        dl.AddLine(new Vector2(c.X - r * 1.1f, c.Y + r * 0.95f), new Vector2(c.X + r * 1.1f, c.Y + r * 0.95f), fg, 1.35f);

        if (hovered && !string.IsNullOrEmpty(tooltip))
            ImGui.SetTooltip(tooltip);
        return clicked;
    }

    public static bool DrawGodRaysToggleButton(string id, ToggleVisualState state, Vector2 size, string tooltip)
    {
        size = new Vector2(MathF.Max(20f, size.X), MathF.Max(20f, size.Y));
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;
        bool clicked = ImGui.InvisibleButton(id, size);
        bool hovered = ImGui.IsItemHovered();
        bool held    = ImGui.IsItemActive();

        var dl = ImGui.GetWindowDrawList();
        DrawButtonFrame(dl, origin, maxPos, state, hovered, held,
            activeBorder: new Vector4(1.00f, 0.84f, 0.42f, 0.95f),
            activeFill:   new Vector4(0.26f, 0.20f, 0.11f, 1.00f));

        Vector2 c = (origin + maxPos) * 0.5f;
        float r = MathF.Min(size.X, size.Y) * 0.28f;

        uint fg = state == ToggleVisualState.Active
            ? U32(1.00f, 0.88f, 0.45f, 1.00f)
            : (state == ToggleVisualState.Standby
                ? U32(0.95f, 0.78f, 0.30f, 0.72f)
                : U32(0.74f, 0.76f, 0.82f, hovered ? 0.86f : 0.62f));

        DrawTabIconGodRays(dl, c, r * 1.08f, new Vector4(
            ((fg >> 0) & 0xFF) / 255f,
            ((fg >> 8) & 0xFF) / 255f,
            ((fg >> 16) & 0xFF) / 255f,
            ((fg >> 24) & 0xFF) / 255f), state == ToggleVisualState.Active);

        if (hovered && !string.IsNullOrEmpty(tooltip))
            ImGui.SetTooltip(tooltip);
        return clicked;
    }

    private static void DrawTabIconGodRays(ImDrawListPtr dl, Vector2 c, float r, Vector4 col, bool active)
    {
        uint uCol = ImGui.ColorConvertFloat4ToU32(col);
        Vector2 sun = c + new Vector2(-r * 0.42f, -r * 0.48f);

        if (active)
            dl.AddCircleFilled(sun, r * 0.55f, ImGui.ColorConvertFloat4ToU32(new Vector4(col.X, col.Y, col.Z, 0.24f)), 16);

        dl.AddCircleFilled(sun, r * 0.27f, uCol, 14);

        // 3 diagonal volumetric shafts fanning downward-right from the light source
        dl.AddLine(sun + new Vector2(r * 0.12f, r * 0.32f), c + new Vector2(-r * 0.15f, r * 0.95f), uCol, 1.55f);
        dl.AddLine(sun + new Vector2(r * 0.30f, r * 0.22f), c + new Vector2( r * 0.48f, r * 0.92f), uCol, 1.65f);
        dl.AddLine(sun + new Vector2(r * 0.38f, r * 0.04f), c + new Vector2( r * 0.98f, r * 0.42f), uCol, 1.45f);
    }

    public static bool DrawPhotoModeToggleButton(string id, bool active, Vector2 size, string tooltip)
    {
        var state = active ? ToggleVisualState.Active : ToggleVisualState.Off;
        size = new Vector2(MathF.Max(20f, size.X), MathF.Max(20f, size.Y));
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;
        bool clicked = ImGui.InvisibleButton(id, size);
        bool hovered = ImGui.IsItemHovered();
        bool held    = ImGui.IsItemActive();

        var dl = ImGui.GetWindowDrawList();
        DrawButtonFrame(dl, origin, maxPos, state, hovered, held,
            activeBorder: new Vector4(0.95f, 0.56f, 0.25f, 0.95f),
            activeFill:   new Vector4(0.26f, 0.16f, 0.10f, 1.00f));

        Vector2 c = (origin + maxPos) * 0.5f;
        uint fg = active ? U32(1.00f, 0.72f, 0.36f, 1f) : U32(0.74f, 0.76f, 0.82f, hovered ? 0.88f : 0.64f);

        // Eye outline + slash when gizmos hidden
        dl.AddCircle(c, 5.8f, fg, 16, 1.35f);
        dl.AddCircleFilled(c, 2.2f, fg, 10);
        if (active)
            dl.AddLine(c - new Vector2(7.5f, 6.5f), c + new Vector2(7.5f, 6.5f), U32(1.00f, 0.45f, 0.35f, 1f), 1.8f);

        if (hovered && !string.IsNullOrEmpty(tooltip))
            ImGui.SetTooltip(tooltip);
        return clicked;
    }

    // ========================================================================
    //  STUDIO v2.0 — LIGHTING & GI 6-ICON TAB BAR (ZERO NUMBERING)
    // ========================================================================
    public static int DrawLightingTabBar(int activeTab)
    {
        float availW = ImGui.GetContentRegionAvail().X;
        const float gap = 4f;
        const int tabCount = 6;
        float tabW = MathF.Max(28f, MathF.Floor((availW - gap * (tabCount - 1)) / tabCount));
        const float tabH = 34f;

        string[] tooltips =
        [
            "Studio Lights (20 World-Space Lights & 3D Gizmo)",
            "Darkroom, Material & Skin SSS",
            "Contact-Hardening Shadows",
            "SSGI & AO Engine (Live FOV & Motion-Aware)",
            "GodRays Volumetric Shafts (3D Tracked)",
            "Lighting, SSGI & GodRays Presets",
        ];

        Vector4 lightAccent = new(1.00f, 0.78f, 0.28f, 1f); // Uniform Lighting & GI Amber Gold
        Vector4[] accents =
        [
            lightAccent,
            lightAccent,
            lightAccent,
            lightAccent,
            lightAccent,
            lightAccent,
        ];

        var dl = ImGui.GetWindowDrawList();

        for (int i = 0; i < tabCount; i++)
        {
            if (i > 0) ImGui.SameLine(0, gap);

            Vector2 origin = ImGui.GetCursorScreenPos();
            Vector2 size   = new(tabW, tabH);
            Vector2 maxPos = origin + size;

            if (ImGui.InvisibleButton($"##light_tab_{i}", size))
                activeTab = i;

            bool isAct = (activeTab == i);
            bool hov   = ImGui.IsItemHovered();

            StudioTheme.DrawGlassCardBackground(dl, origin, maxPos, accents[i], 6f, isAct, hov);

            if (isAct)
            {
                dl.AddRectFilled(
                    new Vector2(origin.X + 4f, maxPos.Y - 3.6f),
                    new Vector2(maxPos.X - 4f, maxPos.Y),
                    ImGui.ColorConvertFloat4ToU32(new Vector4(accents[i].X, accents[i].Y, accents[i].Z, 0.28f)), 2f);
                dl.AddRectFilled(
                    new Vector2(origin.X + 5f, maxPos.Y - 2.6f),
                    new Vector2(maxPos.X - 5f, maxPos.Y),
                    ImGui.ColorConvertFloat4ToU32(accents[i]), 1.5f);
            }

            Vector2 c = (origin + maxPos) * 0.5f - new Vector2(0f, isAct ? 1f : 0f);
            float r = 10.2f;
            Vector4 iconCol = isAct
                ? accents[i]
                : (hov ? new Vector4(0.86f, 0.88f, 0.92f, 1f) : new Vector4(0.62f, 0.65f, 0.72f, 0.92f));
            uint uCol = ImGui.ColorConvertFloat4ToU32(iconCol);

            switch (i)
            {
                case 0: // Softbox + rays
                    dl.AddRect(c - new Vector2(7f, 5.5f), c + new Vector2(7f, 5.5f), uCol, 2f, ImDrawFlags.None, 1.5f);
                    dl.AddCircleFilled(c, 2.2f, uCol, 10);
                    dl.AddLine(new Vector2(c.X, c.Y + 5.5f), new Vector2(c.X, c.Y + 9.5f), uCol, 1.4f);
                    dl.AddLine(new Vector2(c.X - 4f, c.Y + 9.5f), new Vector2(c.X + 4f, c.Y + 9.5f), uCol, 1.4f);
                    break;
                case 1: // Material sphere with specular dot
                    dl.AddCircle(c, r * 0.86f, uCol, 24, 1.5f);
                    if (isAct) dl.AddCircleFilled(c, r * 0.86f, ImGui.ColorConvertFloat4ToU32(new Vector4(iconCol.X, iconCol.Y, iconCol.Z, 0.18f)), 24);
                    dl.AddCircleFilled(c + new Vector2(-3.2f, -3.2f), 2.3f, uCol, 12);
                    break;
                case 2: // Cast Shadow sphere + ground shadow ellipse
                    dl.AddCircleFilled(c + new Vector2(-2.5f, -2.5f), 4.8f, uCol, 16);
                    dl.AddRectFilled(new Vector2(c.X - 2f, c.Y + 4.5f), new Vector2(c.X + 8.5f, c.Y + 7.5f),
                        ImGui.ColorConvertFloat4ToU32(new Vector4(iconCol.X, iconCol.Y, iconCol.Z, 0.45f)), 2f);
                    break;
                case 3: // SSGI bounce rays
                    DrawTabIconToneSun(dl, c, r * 0.92f, iconCol, isAct);
                    break;
                case 4: // GodRays volumetric shafts
                    DrawTabIconGodRays(dl, c, r * 0.96f, iconCol, isAct);
                    break;
                case 5: // Preset bookmark
                    DrawTabIconPreset(dl, c, r, iconCol, isAct);
                    break;
            }

            if (hov)
                ImGui.SetTooltip(tooltips[i]);
        }

        return activeTab;
    }

    // ========================================================================
    //  STUDIO v2.0 — LIGHTING ACTION & LISTER VECTOR ICONS
    // ========================================================================

    // Quick Rig 0: 3-Point Studio (3 light nodes around center subject dot)
    public static bool DrawRigThreePointButton(string id, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, true, false, new(1f, 0.80f, 0.28f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        dl.AddCircle(c, 2.0f, col, 10, 1.2f);
        dl.AddCircleFilled(c + new Vector2(-5.5f, -4.0f), 2.2f, col, 10);
        dl.AddCircleFilled(c + new Vector2( 5.5f, -4.0f), 2.2f, col, 10);
        dl.AddCircleFilled(c + new Vector2( 0.0f,  5.5f), 2.2f, col, 10);
        dl.AddLine(c + new Vector2(-4.0f, -2.8f), c + new Vector2(-1.4f, -1.0f), col, 1.1f);
        dl.AddLine(c + new Vector2( 4.0f, -2.8f), c + new Vector2( 1.4f, -1.0f), col, 1.1f);
        dl.AddLine(c + new Vector2( 0.0f,  3.6f), c + new Vector2( 0.0f,  1.8f), col, 1.1f);
        return clicked;
    }

    // Quick Rig 1: Rembrandt (Dramatic split shadow/light portrait circle)
    public static bool DrawRigRembrandtButton(string id, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, true, false, new(1f, 0.72f, 0.25f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        float r = 6.2f;
        dl.AddCircle(c, r, col, 20, 1.45f);
        // Lit left semicircle
        const int segs = 10;
        for (int s = 0; s < segs; s++)
        {
            float a0 = MathF.PI * 0.5f + (s / (float)segs) * MathF.PI;
            float a1 = MathF.PI * 0.5f + ((s + 1) / (float)segs) * MathF.PI;
            dl.AddTriangleFilled(c, c + new Vector2(MathF.Cos(a0), MathF.Sin(a0)) * r, c + new Vector2(MathF.Cos(a1), MathF.Sin(a1)) * r, col);
        }
        // Signature Rembrandt cheek highlight triangle on shadow side
        dl.AddTriangleFilled(c + new Vector2(1.8f, -1.2f), c + new Vector2(4.4f, -1.2f), c + new Vector2(2.6f, 1.8f), col);
        return clicked;
    }

    // Quick Rig 2: Clamshell Beauty (Upper + lower softbox arcs cradling subject dot)
    public static bool DrawRigClamshellButton(string id, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, true, false, new(0.98f, 0.78f, 0.88f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        dl.AddCircleFilled(c, 2.2f, col, 12);
        // Upper softbox arc
        dl.AddLine(c + new Vector2(-6.0f, -3.5f), c + new Vector2(0f, -6.2f), col, 1.65f);
        dl.AddLine(c + new Vector2( 0.0f, -6.2f), c + new Vector2(6.0f, -3.5f), col, 1.65f);
        // Lower fill arc
        dl.AddLine(c + new Vector2(-6.0f,  3.5f), c + new Vector2(0f,  6.2f), col, 1.65f);
        dl.AddLine(c + new Vector2( 0.0f,  6.2f), c + new Vector2(6.0f,  3.5f), col, 1.65f);
        return clicked;
    }

    // Quick Rig 3: Gobo Window Blinds (Framed diagonal/horizontal shutter light bars)
    public static bool DrawRigGoboButton(string id, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, true, false, new(0.95f, 0.65f, 0.28f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        Vector2 bMin = c - new Vector2(6.5f, 5.5f);
        Vector2 bMax = c + new Vector2(6.5f, 5.5f);
        dl.AddRect(bMin, bMax, col, 1.5f, ImDrawFlags.None, 1.35f);
        dl.AddLine(new Vector2(bMin.X + 1.5f, c.Y - 2.6f), new Vector2(bMax.X - 1.5f, c.Y - 2.6f), col, 1.6f);
        dl.AddLine(new Vector2(bMin.X + 1.5f, c.Y + 0.2f), new Vector2(bMax.X - 1.5f, c.Y + 0.2f), col, 1.6f);
        dl.AddLine(new Vector2(bMin.X + 1.5f, c.Y + 3.0f), new Vector2(bMax.X - 1.5f, c.Y + 3.0f), col, 1.6f);
        return clicked;
    }

    // Quick Rig 4: Dual Neon Tubes (Signature vertical glowing bars framing center)
    public static bool DrawRigNeonTubesButton(string id, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, true, false, new(0.28f, 0.92f, 0.96f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(c + new Vector2(-6.2f, -5.5f), c + new Vector2(-3.6f, 5.5f), U32(1.00f, 0.74f, 0.30f, 0.95f), 1.3f);
        dl.AddRectFilled(c + new Vector2( 3.6f, -5.5f), c + new Vector2( 6.2f, 5.5f), U32(0.26f, 0.94f, 0.92f, 0.95f), 1.3f);
        dl.AddCircle(c, 2.3f, col, 14, 1.3f);
        return clicked;
    }

    // Quick Rig 5: Beauty Ring + Spline Arch Halo
    public static bool DrawRigRingHaloButton(string id, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, true, false, new(0.95f, 0.58f, 1.00f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        dl.AddCircle(c + new Vector2(0f, 1.2f), 4.2f, col, 18, 1.55f);
        // Upper glowing arch
        Vector2 a0 = c + new Vector2(-6.8f, -1.0f);
        Vector2 a1 = c + new Vector2(-3.4f, -5.8f);
        Vector2 a2 = c + new Vector2( 3.4f, -5.8f);
        Vector2 a3 = c + new Vector2( 6.8f, -1.0f);
        dl.AddLine(a0, a1, col, 1.4f);
        dl.AddLine(a1, a2, col, 1.4f);
        dl.AddLine(a2, a3, col, 1.4f);
        return clicked;
    }

    // Align Rig to Active Camera PoV (Crosshair reticle + camera-lock target)
    public static bool DrawAlignToCameraButton(string id, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, enabled, false, new(0.28f, 0.88f, 1.00f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        float r = 4.8f;
        dl.AddCircle(c, r, col, 18, 1.4f);
        dl.AddCircleFilled(c, 1.6f, col, 10);
        dl.AddLine(new Vector2(c.X, c.Y - r - 2.5f), new Vector2(c.X, c.Y - r + 1.2f), col, 1.4f);
        dl.AddLine(new Vector2(c.X, c.Y + r - 1.2f), new Vector2(c.X, c.Y + r + 2.5f), col, 1.4f);
        dl.AddLine(new Vector2(c.X - r - 2.5f, c.Y), new Vector2(c.X - r + 1.2f, c.Y), col, 1.4f);
        dl.AddLine(new Vector2(c.X + r - 1.2f, c.Y), new Vector2(c.X + r + 2.5f, c.Y), col, 1.4f);
        return clicked;
    }

    // Spawn Softbox (+Softbox: rectangle studio emitter + mini '+' corner)
    public static bool DrawSpawnSoftboxButton(string id, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, enabled, false, new(1f, 0.80f, 0.28f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        Vector2 sc = c + new Vector2(-1.5f, 0.5f);
        dl.AddRect(sc - new Vector2(6.0f, 4.5f), sc + new Vector2(6.0f, 4.5f), col, 1.8f, ImDrawFlags.None, 1.45f);
        dl.AddRect(sc - new Vector2(3.2f, 2.2f), sc + new Vector2(3.2f, 2.2f), col, 1.0f, ImDrawFlags.None, 1.0f);
        DrawMiniPlus(dl, c + new Vector2(7.0f, -5.5f), col);
        return clicked;
    }

    // Spawn Spotlight (+Spotlight: cone beam + emitter head + mini '+')
    public static bool DrawSpawnSpotlightButton(string id, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, enabled, false, new(0.28f, 0.88f, 1.00f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        Vector2 top = c + new Vector2(-1.5f, -5.0f);
        Vector2 bl  = c + new Vector2(-7.0f,  5.5f);
        Vector2 br  = c + new Vector2( 4.0f,  5.5f);
        dl.AddTriangle(top, br, bl, col, 1.4f);
        dl.AddCircleFilled(top, 2.1f, col, 10);
        DrawMiniPlus(dl, c + new Vector2(7.0f, -5.5f), col);
        return clicked;
    }

    // Spawn Point Light (+Point: glowing omnidirectional bulb with rays + mini '+')
    public static bool DrawSpawnPointLightButton(string id, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, enabled, false, new(1f, 0.84f, 0.34f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        Vector2 sc = c + new Vector2(-1.5f, 0.5f);
        dl.AddCircleFilled(sc, 3.0f, col, 14);
        for (int k = 0; k < 8; k++)
        {
            float a = (k / 8f) * MathF.PI * 2f;
            Vector2 dir = new(MathF.Cos(a), MathF.Sin(a));
            dl.AddLine(sc + dir * 4.4f, sc + dir * 6.4f, col, 1.25f);
        }
        DrawMiniPlus(dl, c + new Vector2(7.0f, -5.5f), col);
        return clicked;
    }

    // Spawn Directional / Sun (+Sun: parallel sunbeams + sun disc + mini '+')
    public static bool DrawSpawnSunLightButton(string id, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, enabled, false, new(1f, 0.72f, 0.25f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        Vector2 sun = c + new Vector2(-4.5f, -3.5f);
        dl.AddCircleFilled(sun, 2.8f, col, 12);
        // 3 parallel directional rays
        dl.AddLine(sun + new Vector2(2.5f,  2.5f), c + new Vector2( 4.5f,  5.5f), col, 1.45f);
        dl.AddLine(sun + new Vector2(-0.5f, 3.8f), c + new Vector2( 1.2f,  6.4f), col, 1.35f);
        dl.AddLine(sun + new Vector2(4.2f,  0.0f), c + new Vector2( 6.8f,  2.6f), col, 1.35f);
        DrawMiniPlus(dl, c + new Vector2(7.0f, -5.5f), col);
        return clicked;
    }

    // Spawn Tube / LED Bar (+Tube: sleek glowing diagonal capsule + mini '+')
    public static bool DrawSpawnTubeLightButton(string id, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, enabled, false, new(0.28f, 0.94f, 0.96f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        Vector2 p0 = c + new Vector2(-6.0f,  5.0f);
        Vector2 p1 = c + new Vector2( 3.5f, -4.5f);
        dl.AddLine(p0, p1, col, 3.0f);
        dl.AddCircleFilled(p0, 1.6f, col, 10);
        dl.AddCircleFilled(p1, 1.6f, col, 10);
        DrawMiniPlus(dl, c + new Vector2(7.0f, -5.5f), col);
        return clicked;
    }

    // Spawn Ring Light (+Ring: crisp circular halo + mini '+')
    public static bool DrawSpawnRingLightButton(string id, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, enabled, false, new(1.00f, 0.86f, 0.45f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        Vector2 sc = c + new Vector2(-1.5f, 0.5f);
        dl.AddCircle(sc, 5.2f, col, 20, 2.0f);
        DrawMiniPlus(dl, c + new Vector2(7.0f, -5.5f), col);
        return clicked;
    }

    // Spawn 3D Curved Spline Light (+Spline: Bezier arch curve + 3 control dots + mini '+')
    public static bool DrawSpawnSplineLightButton(string id, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, enabled, false, new(0.95f, 0.56f, 1.00f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        Vector2 b0 = c + new Vector2(-7.2f,  4.8f);
        Vector2 b1 = c + new Vector2(-1.5f, -5.8f);
        Vector2 b2 = c + new Vector2( 4.2f,  4.8f);
        Vector2 prev = b0;
        for (int s = 1; s <= 8; s++)
        {
            float t = s / 8f;
            float omt = 1f - t;
            Vector2 cur = omt * omt * b0 + 2f * omt * t * b1 + t * t * b2;
            dl.AddLine(prev, cur, col, 1.85f);
            prev = cur;
        }
        dl.AddCircleFilled(b0, 1.5f, col, 8);
        dl.AddCircleFilled(b2, 1.5f, col, 8);
        DrawMiniPlus(dl, c + new Vector2(7.0f, -5.5f), col);
        return clicked;
    }

    // Spawn Plane Light (+Plane: angled 3D rectangular softbox panel + emission arrows + mini '+')
    public static bool DrawSpawnPlaneLightButton(string id, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, enabled, false, new(0.56f, 0.86f, 1.00f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        // Perspective 3D rectangle panel
        Vector2 p0 = c + new Vector2(-7.0f, -3.5f);
        Vector2 p1 = c + new Vector2( 2.8f, -5.2f);
        Vector2 p2 = c + new Vector2( 4.2f,  3.8f);
        Vector2 p3 = c + new Vector2(-5.6f,  5.5f);
        dl.AddQuadFilled(p0, p1, p2, p3, U32(0.56f, 0.86f, 1.00f, 0.22f));
        dl.AddQuad(p0, p1, p2, p3, col, 1.5f);
        // Center emit arrow
        dl.AddLine(c + new Vector2(-1.4f, 0.2f), c + new Vector2(1.4f, 2.8f), col, 1.25f);
        DrawMiniPlus(dl, c + new Vector2(7.0f, -5.5f), col);
        return clicked;
    }

    // Spawn IES Photometric Light (+IES: scalloped double-lobe photometric beam + mini '+')
    public static bool DrawSpawnIesLightButton(string id, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, enabled, false, new(1.00f, 0.76f, 0.32f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        Vector2 top = c + new Vector2(-1.5f, -5.5f);
        dl.AddCircleFilled(top, 2.0f, col, 10);
        // Photometric scalloped lobes (classic V-Ray IES silhouette!)
        Vector2 lOut = c + new Vector2(-7.2f,  4.8f);
        Vector2 lIn  = c + new Vector2(-3.8f,  2.2f);
        Vector2 mid  = c + new Vector2(-1.5f,  6.0f);
        Vector2 rIn  = c + new Vector2( 0.8f,  2.2f);
        Vector2 rOut = c + new Vector2( 4.2f,  4.8f);
        dl.AddLine(top, lOut, col, 1.35f);
        dl.AddLine(lOut, lIn, col, 1.35f);
        dl.AddLine(lIn, mid, col, 1.35f);
        dl.AddLine(mid, rIn, col, 1.35f);
        dl.AddLine(rIn, rOut, col, 1.35f);
        dl.AddLine(rOut, top, col, 1.35f);
        DrawMiniPlus(dl, c + new Vector2(7.0f, -5.5f), col);
        return clicked;
    }

    public static bool DrawSpawnSpiralLightButton(string id, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, enabled, false, new(0.82f, 0.48f, 1.00f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        // Compact 3D helix wave silhouette
        const int segs = 14;
        Vector2 prev = Vector2.Zero;
        for (int i = 0; i <= segs; i++)
        {
            float t = i / (float)segs;
            float ang = t * MathF.PI * 4.5f;
            float px = c.X - 1.5f + MathF.Sin(ang) * 4.2f;
            float py = c.Y + 6.2f - t * 12.4f;
            var cur = new Vector2(px, py);
            if (i > 0)
                dl.AddLine(prev, cur, col, 1.45f);
            prev = cur;
        }
        DrawMiniPlus(dl, c + new Vector2(7.0f, -5.5f), col);
        return clicked;
    }

    // 3D Gizmo Operation Button: 0 = Move (Translate), 1 = Rotate, 2 = Scale
    public static bool DrawGizmoOpButton(string id, int opKind, bool active, Vector2 size, string tooltip)
    {
        Vector4 accent = opKind switch
        {
            0 => new(0.35f, 0.86f, 1.00f, 1f), // Move (Cyan)
            1 => new(1.00f, 0.78f, 0.28f, 1f), // Rotate (Amber)
            _ => new(0.32f, 0.94f, 0.62f, 1f), // Scale (Mint)
        };
        bool clicked = DrawToolButtonBase(id, size, active, true, false, accent, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();

        if (opKind == 0) // 4-way Move arrows
        {
            float r = 6.2f;
            dl.AddLine(new Vector2(c.X - r, c.Y), new Vector2(c.X + r, c.Y), col, 1.45f);
            dl.AddLine(new Vector2(c.X, c.Y - r), new Vector2(c.X, c.Y + r), col, 1.45f);
            // Arrowheads
            dl.AddTriangleFilled(new(c.X, c.Y - r - 1.2f), new(c.X - 2.3f, c.Y - r + 2.0f), new(c.X + 2.3f, c.Y - r + 2.0f), col);
            dl.AddTriangleFilled(new(c.X, c.Y + r + 1.2f), new(c.X - 2.3f, c.Y + r - 2.0f), new(c.X + 2.3f, c.Y + r - 2.0f), col);
            dl.AddTriangleFilled(new(c.X - r - 1.2f, c.Y), new(c.X - r + 2.0f, c.Y - 2.3f), new(c.X - r + 2.0f, c.Y + 2.3f), col);
            dl.AddTriangleFilled(new(c.X + r + 1.2f, c.Y), new(c.X + r - 2.0f, c.Y - 2.3f), new(c.X + r - 2.0f, c.Y + 2.3f), col);
        }
        else if (opKind == 1) // 3D Rotate orbit ring + arrowhead
        {
            float r = 5.4f;
            const int segs = 14;
            float a0 = -MathF.PI * 0.72f;
            float a1 =  MathF.PI * 0.85f;
            Vector2 prev = c + new Vector2(MathF.Cos(a0), MathF.Sin(a0)) * r;
            for (int i = 1; i <= segs; i++)
            {
                float a = a0 + (i / (float)segs) * (a1 - a0);
                Vector2 pt = c + new Vector2(MathF.Cos(a), MathF.Sin(a)) * r;
                dl.AddLine(prev, pt, col, 1.55f);
                prev = pt;
            }
            // Arrowhead at end
            dl.AddTriangleFilled(prev + new Vector2(1.2f, 0.8f), prev + new Vector2(-3.2f, 1.4f), prev + new Vector2(-0.6f, -3.0f), col);
            dl.AddCircleFilled(c, 1.7f, col, 10);
        }
        else // Scale: inner box + expanding corner arrows
        {
            dl.AddRect(c - new Vector2(5.4f, 5.4f), c + new Vector2(5.4f, 5.4f), col, 1.2f, ImDrawFlags.None, 1.25f);
            dl.AddRectFilled(c - new Vector2(2.2f, 2.2f), c + new Vector2(2.2f, 2.2f), col, 0.8f);
            // Corner ticks
            dl.AddLine(c + new Vector2(2.0f, -2.0f), c + new Vector2(5.6f, -5.6f), col, 1.4f);
            dl.AddLine(c + new Vector2(-2.0f, 2.0f), c + new Vector2(-5.6f, 5.6f), col, 1.4f);
        }
        return clicked;
    }

    // 3D Gizmo Scope Button: wholeObject == true (Uniform Object Cube) vs false (Edit Individual Points)
    public static bool DrawGizmoScopeButton(string id, bool wholeObject, bool active, Vector2 size, string tooltip)
    {
        Vector4 accent = wholeObject ? new(0.62f, 0.82f, 1.00f, 1f) : new(0.95f, 0.56f, 1.00f, 1f);
        bool clicked = DrawToolButtonBase(id, size, active, true, false, accent, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();

        if (wholeObject) // Isometric 3D cube (Whole Object mode)
        {
            Vector2 top = c + new Vector2(0f, -6.0f);
            Vector2 rT  = c + new Vector2(5.4f, -2.8f);
            Vector2 rB  = c + new Vector2(5.4f,  3.2f);
            Vector2 bot = c + new Vector2(0f,   6.2f);
            Vector2 lB  = c + new Vector2(-5.4f, 3.2f);
            Vector2 lT  = c + new Vector2(-5.4f,-2.8f);
            dl.AddLine(top, rT, col, 1.35f); dl.AddLine(rT, rB, col, 1.35f);
            dl.AddLine(rB, bot, col, 1.35f); dl.AddLine(bot, lB, col, 1.35f);
            dl.AddLine(lB, lT, col, 1.35f);  dl.AddLine(lT, top, col, 1.35f);
            dl.AddLine(c, top, col, 1.15f);  dl.AddLine(c, rB, col, 1.15f); dl.AddLine(c, lB, col, 1.15f);
        }
        else // Vertex / Control Points mode (3 nodes linked by curve)
        {
            Vector2 p0 = c + new Vector2(-5.6f,  3.6f);
            Vector2 p1 = c + new Vector2( 0.0f, -4.4f);
            Vector2 p2 = c + new Vector2( 5.6f,  3.6f);
            dl.AddLine(p0, p1, col, 1.25f);
            dl.AddLine(p1, p2, col, 1.25f);
            dl.AddCircleFilled(p0, 2.0f, col, 10);
            dl.AddCircleFilled(p1, 2.2f, col, 10);
            dl.AddCircleFilled(p2, 2.0f, col, 10);
        }
        return clicked;
    }

    // 3D Gizmo Orientation Toggle: World (Globe) vs Local (Tilted Local Axes)
    public static bool DrawGizmoSpaceButton(string id, bool isLocal, Vector2 size, string tooltip)
    {
        Vector4 accent = isLocal ? new(1.00f, 0.78f, 0.28f, 1f) : new(0.32f, 0.88f, 1.00f, 1f);
        bool clicked = DrawToolButtonBase(id, size, isLocal, true, false, accent, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();

        string lbl = isLocal ? "Local" : "World";
        Vector2 ts = ImGui.CalcTextSize(lbl);
        float totalW = 13f + 4f + ts.X;
        float startX = c.X - totalW * 0.5f;
        Vector2 ic = new(startX + 6.0f, c.Y);

        if (!isLocal) // World Globe icon
        {
            dl.AddCircle(ic, 5.2f, col, 16, 1.25f);
            dl.AddLine(ic - new Vector2(5.2f, 0f), ic + new Vector2(5.2f, 0f), col, 1.0f);
            dl.AddLine(ic - new Vector2(0f, 5.2f), ic + new Vector2(0f, 5.2f), col, 1.0f);
            dl.AddCircle(ic, 2.7f, col, 12, 0.95f);
        }
        else // Local Tilted 3D Axes icon
        {
            Vector2 o = ic + new Vector2(-2.2f, 2.2f);
            dl.AddLine(o, o + new Vector2(6.5f, -1.6f), col, 1.4f);  // Local X
            dl.AddLine(o, o + new Vector2(-1.4f, -6.5f), col, 1.4f); // Local Y
            dl.AddLine(o, o + new Vector2(4.2f, 3.6f), col, 1.25f);  // Local Z
            dl.AddCircleFilled(o, 1.8f, col, 10);
        }

        dl.AddText(new Vector2(startX + 16f, c.Y - ts.Y * 0.5f), col, lbl);
        return clicked;
    }

    // Select All Lights Group button (dashed/bracketed multi-node group)
    public static bool DrawSelectAllLightsButton(string id, bool allSelected, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, allSelected, enabled, false, new(0.35f, 0.88f, 1.00f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        // Corner selection brackets
        float bx = 6.2f, by = 5.2f, t = 2.6f;
        dl.AddLine(c + new Vector2(-bx, -by), c + new Vector2(-bx + t, -by), col, 1.3f);
        dl.AddLine(c + new Vector2(-bx, -by), c + new Vector2(-bx, -by + t), col, 1.3f);
        dl.AddLine(c + new Vector2( bx, -by), c + new Vector2( bx - t, -by), col, 1.3f);
        dl.AddLine(c + new Vector2( bx, -by), c + new Vector2( bx, -by + t), col, 1.3f);
        dl.AddLine(c + new Vector2(-bx,  by), c + new Vector2(-bx + t,  by), col, 1.3f);
        dl.AddLine(c + new Vector2(-bx,  by), c + new Vector2(-bx,  by - t), col, 1.3f);
        dl.AddLine(c + new Vector2( bx,  by), c + new Vector2( bx - t,  by), col, 1.3f);
        dl.AddLine(c + new Vector2( bx,  by), c + new Vector2( bx,  by - t), col, 1.3f);
        // 3 grouped light nodes inside
        dl.AddCircleFilled(c + new Vector2(-2.6f, -1.6f), 1.7f, col, 10);
        dl.AddCircleFilled(c + new Vector2( 2.6f, -1.6f), 1.7f, col, 10);
        dl.AddCircleFilled(c + new Vector2( 0.0f,  2.4f), 1.7f, col, 10);
        return clicked;
    }

    // Trash / Clear All icon (danger red hover)
    public static bool DrawToolTrashButton(string id, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, enabled, true, new(0.98f, 0.36f, 0.38f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        // Lid + handle
        dl.AddLine(new Vector2(c.X - 5.5f, c.Y - 3.6f), new Vector2(c.X + 5.5f, c.Y - 3.6f), col, 1.5f);
        dl.AddLine(new Vector2(c.X - 2.2f, c.Y - 5.6f), new Vector2(c.X + 2.2f, c.Y - 5.6f), col, 1.4f);
        // Bin body
        dl.AddRect(new Vector2(c.X - 4.2f, c.Y - 3.2f), new Vector2(c.X + 4.2f, c.Y + 5.6f), col, 1.2f, ImDrawFlags.None, 1.35f);
        dl.AddLine(new Vector2(c.X - 1.5f, c.Y - 1.2f), new Vector2(c.X - 1.5f, c.Y + 3.6f), col, 1.15f);
        dl.AddLine(new Vector2(c.X + 1.5f, c.Y - 1.2f), new Vector2(c.X + 1.5f, c.Y + 3.6f), col, 1.15f);
        return clicked;
    }

    // Light Lister: Power ON/OFF icon (22x20)
    public static bool DrawMiniPowerButton(string id, bool isOn, bool effectivelyOn, Vector2 size, string tooltip)
    {
        var accent = new Vector4(0.25f, 0.95f, 0.55f, 1f);
        bool clicked = DrawToolButtonBase(id, size, isOn && effectivelyOn, true, false, accent, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        float r = 4.6f;
        const int segs = 12;
        float aStart = -MathF.PI * 0.28f;
        float aEnd   =  MathF.PI * 1.28f;
        Vector2 prev = c + new Vector2(MathF.Cos(aStart), MathF.Sin(aStart)) * r;
        for (int i = 1; i <= segs; i++)
        {
            float a = aStart + (i / (float)segs) * (aEnd - aStart);
            Vector2 pt = c + new Vector2(MathF.Cos(a), MathF.Sin(a)) * r;
            dl.AddLine(prev, pt, col, 1.45f);
            prev = pt;
        }
        dl.AddLine(new Vector2(c.X, c.Y - r - 1.0f), new Vector2(c.X, c.Y - 0.5f), col, 1.55f);
        return clicked;
    }

    // Light Lister: Solo Star icon (22x20)
    public static bool DrawMiniSoloButton(string id, bool solo, Vector2 size, string tooltip)
    {
        var gold = new Vector4(1.00f, 0.78f, 0.22f, 1f);
        bool clicked = DrawToolButtonBase(id, size, solo, true, false, gold, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        // Crisp 5-point star outline / filled when solo active
        float rOut = 5.4f, rIn = 2.4f;
        Span<Vector2> pts = stackalloc Vector2[10];
        for (int i = 0; i < 10; i++)
        {
            float ang = -MathF.PI * 0.5f + i * (MathF.PI / 5f);
            float rad = (i % 2 == 0) ? rOut : rIn;
            pts[i] = c + new Vector2(MathF.Cos(ang), MathF.Sin(ang)) * rad;
        }
        for (int i = 0; i < 10; i++)
            dl.AddLine(pts[i], pts[(i + 1) % 10], col, solo ? 1.45f : 1.25f);
        if (solo)
            dl.AddCircleFilled(c, 2.4f, col, 10);
        return clicked;
    }

    // Light Lister: Duplicate overlapping squares icon (22x20)
    public static bool DrawMiniDuplicateButton(string id, bool enabled, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, enabled, false, Vector4.One, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        dl.AddRect(c + new Vector2(-4.8f, -4.5f), c + new Vector2(1.8f, 2.0f), col, 1.2f, ImDrawFlags.None, 1.25f);
        dl.AddRectFilled(c + new Vector2(-1.6f, -1.5f), c + new Vector2(4.8f, 4.8f), U32(0.14f, 0.14f, 0.17f, 1f), 1.2f);
        dl.AddRect(c + new Vector2(-1.6f, -1.5f), c + new Vector2(4.8f, 4.8f), col, 1.2f, ImDrawFlags.None, 1.35f);
        return clicked;
    }

    // Light Lister: Delete X / Trash icon (22x20)
    public static bool DrawMiniDeleteButton(string id, Vector2 size, string tooltip)
    {
        bool clicked = DrawToolButtonBase(id, size, false, true, true, new(0.98f, 0.36f, 0.38f, 1f), tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();
        float d = 3.8f;
        dl.AddLine(c - new Vector2(d, d), c + new Vector2(d, d), col, 1.6f);
        dl.AddLine(c + new Vector2(d, -d), c + new Vector2(-d, d), col, 1.6f);
        return clicked;
    }

    private static void DrawMiniPlus(ImDrawListPtr dl, Vector2 p, uint col)
    {
        dl.AddLine(new Vector2(p.X - 2.3f, p.Y), new Vector2(p.X + 2.3f, p.Y), col, 1.4f);
        dl.AddLine(new Vector2(p.X, p.Y - 2.3f), new Vector2(p.X, p.Y + 2.3f), col, 1.4f);
    }

    // Shadow Style Vector Icons: 0 = Hard/Crisp, 1 = Balanced, 2 = Silky/Soft
    public static bool DrawShadowStyleButton(string id, int styleKind, bool active, Vector2 size, string tooltip)
    {
        var accent = new Vector4(0.68f, 0.74f, 1.00f, 1f);
        bool clicked = DrawToolButtonBase(id, size, active, true, false, accent, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();

        // Base color components for penumbra feather rings
        Vector4 baseRgb = active ? new Vector4(0.75f, 0.80f, 1.00f, 1f) : new Vector4(0.76f, 0.78f, 0.84f, 1f);

        if (styleKind == 0) // Hard / Crisp: sharp solid core + razor-sharp offset shadow circle
        {
            Vector2 sh = c + new Vector2(2.6f, 2.2f);
            Vector2 ob = c + new Vector2(-2.2f, -2.0f);
            dl.AddCircleFilled(sh, 4.5f, ImGui.ColorConvertFloat4ToU32(new Vector4(baseRgb.X, baseRgb.Y, baseRgb.Z, 0.45f)), 18);
            dl.AddCircle(sh, 4.5f, col, 18, 1.35f);
            dl.AddCircleFilled(ob, 4.2f, col, 18);
        }
        else if (styleKind == 1) // Balanced: core + medium penumbra ring
        {
            Vector2 sh = c + new Vector2(2.4f, 2.0f);
            Vector2 ob = c + new Vector2(-2.2f, -2.0f);
            dl.AddCircleFilled(sh, 5.8f, ImGui.ColorConvertFloat4ToU32(new Vector4(baseRgb.X, baseRgb.Y, baseRgb.Z, 0.16f)), 18);
            dl.AddCircleFilled(sh, 4.0f, ImGui.ColorConvertFloat4ToU32(new Vector4(baseRgb.X, baseRgb.Y, baseRgb.Z, 0.36f)), 18);
            dl.AddCircle(sh, 5.2f, ImGui.ColorConvertFloat4ToU32(new Vector4(baseRgb.X, baseRgb.Y, baseRgb.Z, 0.50f)), 18, 1.0f);
            dl.AddCircleFilled(ob, 4.0f, col, 18);
        }
        else // Silky / Soft: wide multi-layered feathered penumbra
        {
            Vector2 sh = c + new Vector2(2.2f, 1.8f);
            Vector2 ob = c + new Vector2(-2.2f, -2.0f);
            dl.AddCircleFilled(sh, 7.2f, ImGui.ColorConvertFloat4ToU32(new Vector4(baseRgb.X, baseRgb.Y, baseRgb.Z, 0.10f)), 20);
            dl.AddCircleFilled(sh, 5.6f, ImGui.ColorConvertFloat4ToU32(new Vector4(baseRgb.X, baseRgb.Y, baseRgb.Z, 0.18f)), 20);
            dl.AddCircleFilled(sh, 4.0f, ImGui.ColorConvertFloat4ToU32(new Vector4(baseRgb.X, baseRgb.Y, baseRgb.Z, 0.28f)), 20);
            dl.AddCircleFilled(ob, 3.8f, col, 18);
        }

        return clicked;
    }

    // ========================================================================
    //  CAMERA SENSOR FORMAT PROPORTIONAL ICONS (MedFmt 53.7 / FF 36.0 / APS-C 23.5)
    // ========================================================================
    public static bool DrawSensorFormatButton(string id, int formatKind, bool active, Vector2 size, string tooltip)
    {
        var accent = formatKind switch
        {
            0 => new Vector4(1.00f, 0.80f, 0.30f, 1f), // Medium Format (Gold)
            1 => new Vector4(0.28f, 0.88f, 1.00f, 1f), // Full Frame (Cyan)
            _ => new Vector4(0.32f, 0.94f, 0.62f, 1f), // APS-C (Mint)
        };
        bool clicked = DrawToolButtonBase(id, size, active, true, false, accent, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();

        // Outer reference frame (Medium Format 53.7mm scale) so crop factor is visually obvious!
        Vector2 refHalf = new(7.8f, 5.6f);
        if (formatKind > 0)
            dl.AddRect(c - refHalf, c + refHalf, U32(0.55f, 0.58f, 0.65f, 0.30f), 1.5f, ImDrawFlags.None, 1.0f);

        Vector2 dieHalf = formatKind switch
        {
            0 => new(7.8f, 5.6f), // 53.7mm Medium Format (full reference)
            1 => new(5.6f, 3.8f), // 36.0mm Full Frame
            _ => new(3.8f, 2.6f), // 23.5mm APS-C crop
        };

        uint fillCol = active
            ? ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.36f))
            : U32(0.75f, 0.78f, 0.84f, 0.14f);

        dl.AddRectFilled(c - dieHalf, c + dieHalf, fillCol, 1.5f);
        dl.AddRect(c - dieHalf, c + dieHalf, col, 1.5f, ImDrawFlags.None, active ? 1.55f : 1.35f);

        // Subtle sensor center reticle dot
        dl.AddCircleFilled(c, 1.2f, col, 8);
        return clicked;
    }

    // ========================================================================
    //  CURVES CHANNEL & RESET VECTOR ICONS (Master / R / G / B / Reset Ch / Reset All)
    // ========================================================================
    public static bool DrawCurveChannelButton(string id, int channel, bool active, Vector2 size, string tooltip)
    {
        Vector4 accent = channel switch
        {
            1 => new(1.00f, 0.34f, 0.34f, 1f), // Red
            2 => new(0.28f, 0.94f, 0.45f, 1f), // Green
            3 => new(0.32f, 0.62f, 1.00f, 1f), // Blue
            _ => new(0.94f, 0.95f, 0.98f, 1f), // Master (Luma)
        };
        bool clicked = DrawToolButtonBase(id, size, active, true, false, accent, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();

        float r = 5.4f;
        if (channel == 0) // Master Luma: half-filled luminance/contrast disc
        {
            dl.AddCircle(c, r, col, 20, 1.45f);
            const int segs = 10;
            for (int s = 0; s < segs; s++)
            {
                float a0 = -MathF.PI * 0.5f + (s / (float)segs) * MathF.PI;
                float a1 = -MathF.PI * 0.5f + ((s + 1) / (float)segs) * MathF.PI;
                dl.AddTriangleFilled(c, c + new Vector2(MathF.Cos(a0), MathF.Sin(a0)) * r, c + new Vector2(MathF.Cos(a1), MathF.Sin(a1)) * r, col);
            }
        }
        else // R / G / B luminous channel orb
        {
            uint orbFill = ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, active ? 0.88f : 0.48f));
            uint orbRim  = ImGui.ColorConvertFloat4ToU32(new Vector4(
                Math.Min(accent.X + 0.25f, 1f),
                Math.Min(accent.Y + 0.25f, 1f),
                Math.Min(accent.Z + 0.25f, 1f),
                active ? 1.0f : 0.72f));
            if (active)
                dl.AddCircleFilled(c, r * 1.32f, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.22f)), 18);
            dl.AddCircleFilled(c, r * 0.85f, orbFill, 18);
            dl.AddCircle(c, r * 0.85f, orbRim, 18, 1.25f);
        }
        return clicked;
    }

    public static bool DrawCurveResetChannelButton(string id, int activeChannel, Vector2 size, string tooltip)
    {
        Vector4 accent = activeChannel switch
        {
            1 => new(1.00f, 0.38f, 0.38f, 1f),
            2 => new(0.30f, 0.92f, 0.48f, 1f),
            3 => new(0.36f, 0.65f, 1.00f, 1f),
            _ => new(0.88f, 0.90f, 0.96f, 1f),
        };
        bool clicked = DrawToolButtonBase(id, size, false, true, false, accent, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();

        // Diagonal linear reset line (identity curve) + tiny circular reset arc
        dl.AddLine(c + new Vector2(-5.5f, 4.8f), c + new Vector2(5.5f, -4.8f), col, 1.6f);
        dl.AddCircleFilled(c + new Vector2(-5.5f, 4.8f), 1.7f, col, 8);
        dl.AddCircleFilled(c + new Vector2( 5.5f, -4.8f), 1.7f, col, 8);
        // Subtle colored channel indicator dot at top-left
        dl.AddCircleFilled(c + new Vector2(-4.8f, -4.2f), 2.1f, ImGui.ColorConvertFloat4ToU32(accent), 10);
        return clicked;
    }

    public static bool DrawCurveResetAllButton(string id, Vector2 size, string tooltip)
    {
        return DrawToolResetButton(id, size, tooltip);
    }

    // ========================================================================
    //  STUDIO HUB SUB-TABS (Full Scenes | User Guide | Patch Notes)
    // ========================================================================
    public static int DrawHubSubTabs(int activeSubTab)
    {
        string[] labels = ["Full Scene Presets", "User Guide", "Patch Notes"];
        Vector4 hubAccent = new(0.72f, 0.78f, 0.96f, 1f); // Uniform Studio Hub Lavender
        Vector4[] accents =
        [
            hubAccent,
            hubAccent,
            hubAccent,
        ];

        float availW = ImGui.GetContentRegionAvail().X;
        const float gap = 5f;
        float tabW = MathF.Max(80f, MathF.Floor((availW - gap * 2f) / 3f));
        const float tabH = 26f;
        var dl = ImGui.GetWindowDrawList();

        for (int i = 0; i < 3; i++)
        {
            if (i > 0) ImGui.SameLine(0, gap);
            Vector2 origin = ImGui.GetCursorScreenPos();
            Vector2 size   = new(tabW, tabH);
            Vector2 maxPos = origin + size;

            if (ImGui.InvisibleButton($"##hub_subtab_{i}", size))
                activeSubTab = i;

            bool isAct = activeSubTab == i;
            bool hov   = ImGui.IsItemHovered();

            Vector4 bg = isAct
                ? new Vector4(0.19f, 0.20f, 0.25f, 1f)
                : (hov ? new Vector4(0.15f, 0.16f, 0.20f, 1f) : new Vector4(0.11f, 0.11f, 0.14f, 0.94f));
            Vector4 border = isAct
                ? new Vector4(accents[i].X, accents[i].Y, accents[i].Z, 0.70f)
                : new Vector4(0.28f, 0.29f, 0.34f, hov ? 0.80f : 0.45f);

            dl.AddRectFilled(origin, maxPos, ImGui.ColorConvertFloat4ToU32(bg), 4.5f);
            dl.AddRect(origin, maxPos, ImGui.ColorConvertFloat4ToU32(border), 4.5f);

            if (isAct)
            {
                dl.AddRectFilled(
                    new Vector2(origin.X + 5f, maxPos.Y - 2.2f),
                    new Vector2(maxPos.X - 5f, maxPos.Y),
                    ImGui.ColorConvertFloat4ToU32(accents[i]), 1.2f);
            }

            Vector4 fg = isAct ? accents[i] : (hov ? new Vector4(0.92f, 0.94f, 0.98f, 1f) : new Vector4(0.70f, 0.73f, 0.80f, 0.92f));
            Vector2 ts = ImGui.CalcTextSize(labels[i]);
            dl.AddText(new Vector2(origin.X + (tabW - ts.X) * 0.5f, origin.Y + (tabH - ts.Y) * 0.5f - (isAct ? 0.5f : 0f)),
                ImGui.ColorConvertFloat4ToU32(fg), labels[i]);
        }

        return activeSubTab;
    }

    // ========================================================================
    //  QUALITY TIER VECTOR ICONS (0 = Fast Bolt, 1 = Balanced Bars, 2 = Ultra Diamond Star)
    // ========================================================================
    public static bool DrawQualityTierButton(string id, int tier, bool active, Vector2 size, string tooltip)
    {
        Vector4 accent = tier switch
        {
            0 => new(0.28f, 0.88f, 1.00f, 1f), // Fast (Cyan Bolt)
            1 => new(0.32f, 0.94f, 0.62f, 1f), // Balanced (Mint)
            _ => new(1.00f, 0.80f, 0.30f, 1f), // Ultra (Gold Star)
        };
        bool clicked = DrawToolButtonBase(id, size, active, true, false, accent, tooltip, out var c, out uint col, out _);
        var dl = ImGui.GetWindowDrawList();

        if (tier == 0) // Fast: Crisp Lightning Bolt
        {
            Vector2 p0 = c + new Vector2( 1.2f, -6.2f);
            Vector2 p1 = c + new Vector2(-4.2f,  0.6f);
            Vector2 p2 = c + new Vector2(-0.2f,  0.6f);
            Vector2 p3 = c + new Vector2(-1.5f,  6.2f);
            Vector2 p4 = c + new Vector2( 4.2f, -0.8f);
            Vector2 p5 = c + new Vector2( 0.2f, -0.8f);
            dl.AddTriangleFilled(p0, p5, p1, col);
            dl.AddTriangleFilled(p5, p4, p2, col);
            dl.AddTriangleFilled(p2, p4, p3, col);
        }
        else if (tier == 1) // Balanced: 3-bar quality meter (low, medium, medium-high)
        {
            float bw = 2.6f;
            float baseY = c.Y + 5.2f;
            dl.AddRectFilled(new Vector2(c.X - 6.0f, baseY - 4.2f), new Vector2(c.X - 6.0f + bw, baseY), col, 0.8f);
            dl.AddRectFilled(new Vector2(c.X - 1.3f, baseY - 7.4f), new Vector2(c.X - 1.3f + bw, baseY), col, 0.8f);
            dl.AddRectFilled(new Vector2(c.X + 3.4f, baseY - 10.4f), new Vector2(c.X + 3.4f + bw, baseY),
                ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, active ? 0.55f : 0.35f)), 0.8f);
            dl.AddRect(new Vector2(c.X + 3.4f, baseY - 10.4f), new Vector2(c.X + 3.4f + bw, baseY), col, 0.8f);
        }
        else // Ultra: Luminous 4-Point Diamond Sparkle Star
        {
            float rOut = 6.5f;
            float rIn  = 2.1f;
            Vector2 top = c + new Vector2(0f, -rOut);
            Vector2 bot = c + new Vector2(0f,  rOut);
            Vector2 lft = c + new Vector2(-rOut, 0f);
            Vector2 rgt = c + new Vector2( rOut, 0f);
            Vector2 tl  = c + new Vector2(-rIn, -rIn);
            Vector2 tr  = c + new Vector2( rIn, -rIn);
            Vector2 br  = c + new Vector2( rIn,  rIn);
            Vector2 bl  = c + new Vector2(-rIn,  rIn);

            dl.AddTriangleFilled(c, top, tr, col);
            dl.AddTriangleFilled(c, top, tl, col);
            dl.AddTriangleFilled(c, rgt, tr, col);
            dl.AddTriangleFilled(c, rgt, br, col);
            dl.AddTriangleFilled(c, bot, br, col);
            dl.AddTriangleFilled(c, bot, bl, col);
            dl.AddTriangleFilled(c, lft, bl, col);
            dl.AddTriangleFilled(c, lft, tl, col);
        }

        return clicked;
    }
}
