using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace HelestheticStudio.UI;

/// <summary>
/// Scoped Glass / Soft Accent theme and lightweight ImDrawList widgets for Helesthetic Studio.
/// All style pushes are strictly scoped via IDisposable so other Dalamud plugins are never affected.
/// </summary>
public static class StudioTheme
{
    // Workspace Soft Accents
    public static readonly Vector4 AccentHub      = new(0.64f, 0.74f, 1.00f, 1f); // Soft Periwinkle
    public static readonly Vector4 AccentLighting = new(1.00f, 0.78f, 0.30f, 1f); // Warm Luminous Amber
    public static readonly Vector4 AccentStage    = new(0.24f, 0.84f, 1.00f, 1f); // Electric Studio Cyan
    public static readonly Vector4 AccentColor    = new(0.28f, 0.92f, 0.64f, 1f); // Luminous Studio Mint
    public static readonly Vector4 AccentSettings = new(0.40f, 0.86f, 1.00f, 1f); // Frosted Sky Cyan

    // Semantic Status Accents
    public static readonly Vector4 StatusGreen = new(0.26f, 0.94f, 0.58f, 1f);
    public static readonly Vector4 StatusAmber = new(1.00f, 0.78f, 0.26f, 1f);
    public static readonly Vector4 StatusRed   = new(1.00f, 0.44f, 0.40f, 1f);

    public static Vector4 ActiveAccent { get; private set; } = AccentHub;

    public static Vector4 GetWorkspaceAccent(int workspaceMode) => workspaceMode switch
    {
        1 => AccentLighting,
        2 => AccentColor,
        3 => AccentSettings,
        4 => AccentStage,
        _ => AccentHub,
    };

    public readonly struct Scope : IDisposable
    {
        private readonly int _colors;
        private readonly int _vars;

        internal Scope(int colors, int vars)
        {
            _colors = colors;
            _vars = vars;
        }

        public void Dispose()
        {
            if (_vars > 0) ImGui.PopStyleVar(_vars);
            if (_colors > 0) ImGui.PopStyleColor(_colors);
        }
    }

    public static Scope Push(int workspaceMode, float windowBgAlpha)
    {
        float alpha = Math.Clamp(windowBgAlpha, 0.35f, 1.00f);
        Vector4 acc = GetWorkspaceAccent(workspaceMode);
        ActiveAccent = acc;

        int c = 0;
        int v = 0;

        void PushCol(ImGuiCol idx, Vector4 col) { ImGui.PushStyleColor(idx, col); c++; }
        void PushVarF(ImGuiStyleVar idx, float val) { ImGui.PushStyleVar(idx, val); v++; }
        void PushVarV(ImGuiStyleVar idx, Vector2 val) { ImGui.PushStyleVar(idx, val); v++; }

        // Translucent deep obsidian glass surfaces
        float childAlpha = Math.Clamp(alpha * 0.68f, 0.38f, 0.76f);
        float frameAlpha = Math.Clamp(alpha * 0.82f, 0.52f, 0.82f);

        PushCol(ImGuiCol.Text,               new(0.94f, 0.96f, 0.99f, 1.00f));
        PushCol(ImGuiCol.TextDisabled,       new(0.58f, 0.63f, 0.73f, 0.92f));
        PushCol(ImGuiCol.WindowBg,           new(0.072f, 0.082f, 0.110f, alpha));
        PushCol(ImGuiCol.ChildBg,            new(0.105f, 0.118f, 0.156f, childAlpha));
        PushCol(ImGuiCol.PopupBg,            new(0.085f, 0.096f, 0.130f, 0.96f));
        PushCol(ImGuiCol.Border,             new(0.72f, 0.82f, 1.00f, 0.15f));
        PushCol(ImGuiCol.BorderShadow,       new(0.00f, 0.00f, 0.00f, 0.00f));

        PushCol(ImGuiCol.TitleBg,            new(0.064f, 0.073f, 0.098f, Math.Clamp(alpha + 0.04f, 0.58f, 0.98f)));
        PushCol(ImGuiCol.TitleBgActive,      new(0.082f + acc.X * 0.045f, 0.092f + acc.Y * 0.045f, 0.125f + acc.Z * 0.045f, Math.Clamp(alpha + 0.05f, 0.62f, 0.98f)));
        PushCol(ImGuiCol.TitleBgCollapsed,   new(0.064f, 0.073f, 0.098f, 0.82f));

        PushCol(ImGuiCol.FrameBg,            new(0.135f, 0.150f, 0.198f, frameAlpha));
        PushCol(ImGuiCol.FrameBgHovered,     new(0.165f + acc.X * 0.05f, 0.182f + acc.Y * 0.05f, 0.238f + acc.Z * 0.05f, Math.Clamp(frameAlpha + 0.10f, 0.65f, 0.92f)));
        PushCol(ImGuiCol.FrameBgActive,      new(0.155f + acc.X * 0.11f, 0.172f + acc.Y * 0.11f, 0.228f + acc.Z * 0.11f, 0.95f));

        PushCol(ImGuiCol.Button,             new(0.150f, 0.168f, 0.222f, Math.Clamp(frameAlpha + 0.06f, 0.62f, 0.88f)));
        PushCol(ImGuiCol.ButtonHovered,      new(0.175f + acc.X * 0.14f, 0.195f + acc.Y * 0.14f, 0.252f + acc.Z * 0.14f, 0.94f));
        PushCol(ImGuiCol.ButtonActive,       new(0.150f + acc.X * 0.22f, 0.170f + acc.Y * 0.22f, 0.220f + acc.Z * 0.22f, 1.00f));

        PushCol(ImGuiCol.Header,             new(0.135f + acc.X * 0.04f, 0.152f + acc.Y * 0.04f, 0.202f + acc.Z * 0.04f, 0.72f));
        PushCol(ImGuiCol.HeaderHovered,      new(0.165f + acc.X * 0.12f, 0.185f + acc.Y * 0.12f, 0.240f + acc.Z * 0.12f, 0.88f));
        PushCol(ImGuiCol.HeaderActive,       new(0.160f + acc.X * 0.18f, 0.180f + acc.Y * 0.18f, 0.235f + acc.Z * 0.18f, 0.95f));

        PushCol(ImGuiCol.CheckMark,          acc);
        PushCol(ImGuiCol.SliderGrab,         new(acc.X, acc.Y, acc.Z, 0.88f));
        PushCol(ImGuiCol.SliderGrabActive,   acc);

        PushCol(ImGuiCol.Separator,          new(0.72f, 0.82f, 1.00f, 0.14f));
        PushCol(ImGuiCol.SeparatorHovered,   new(acc.X, acc.Y, acc.Z, 0.55f));
        PushCol(ImGuiCol.SeparatorActive,    acc);

        PushCol(ImGuiCol.ScrollbarBg,        new(0.05f, 0.06f, 0.08f, 0.14f));
        PushCol(ImGuiCol.ScrollbarGrab,      new(0.62f, 0.70f, 0.86f, 0.28f));
        PushCol(ImGuiCol.ScrollbarGrabHovered, new(acc.X, acc.Y, acc.Z, 0.55f));
        PushCol(ImGuiCol.ScrollbarGrabActive,  new(acc.X, acc.Y, acc.Z, 0.80f));

        PushCol(ImGuiCol.ResizeGrip,         new(acc.X, acc.Y, acc.Z, 0.20f));
        PushCol(ImGuiCol.ResizeGripHovered,  new(acc.X, acc.Y, acc.Z, 0.55f));
        PushCol(ImGuiCol.ResizeGripActive,   new(acc.X, acc.Y, acc.Z, 0.85f));

        PushCol(ImGuiCol.Tab,                new(0.12f, 0.135f, 0.18f, 0.75f));
        PushCol(ImGuiCol.TabHovered,         new(0.18f + acc.X * 0.14f, 0.20f + acc.Y * 0.14f, 0.26f + acc.Z * 0.14f, 0.92f));
        PushCol(ImGuiCol.TabActive,          new(0.16f + acc.X * 0.18f, 0.18f + acc.Y * 0.18f, 0.24f + acc.Z * 0.18f, 0.96f));

        // Soft rounded glass geometry & airy spacing
        PushVarF(ImGuiStyleVar.WindowRounding,    10f);
        PushVarF(ImGuiStyleVar.ChildRounding,      8f);
        PushVarF(ImGuiStyleVar.FrameRounding,      6f);
        PushVarF(ImGuiStyleVar.PopupRounding,      8f);
        PushVarF(ImGuiStyleVar.GrabRounding,       6f);
        PushVarF(ImGuiStyleVar.ScrollbarRounding,  8f);
        PushVarF(ImGuiStyleVar.TabRounding,        6f);
        PushVarF(ImGuiStyleVar.WindowBorderSize,   1f);
        PushVarF(ImGuiStyleVar.ChildBorderSize,    1f);
        PushVarF(ImGuiStyleVar.FrameBorderSize,    1f);
        PushVarF(ImGuiStyleVar.PopupBorderSize,    1f);
        PushVarF(ImGuiStyleVar.ScrollbarSize,     10f);
        PushVarF(ImGuiStyleVar.GrabMinSize,       10f);
        PushVarV(ImGuiStyleVar.WindowPadding,     new(11f, 9f));
        PushVarV(ImGuiStyleVar.FramePadding,      new(7f, 4.5f));
        PushVarV(ImGuiStyleVar.ItemSpacing,       new(7f, 5.5f));

        return new Scope(c, v);
    }

    /// <summary>
    /// Draws a subtle top ambient accent glow and frosted glass specular rim along the top of the current window.
    /// </summary>
    public static void DrawWindowGlassChrome(int workspaceMode)
    {
        Vector4 acc = GetWorkspaceAccent(workspaceMode);
        var dl = ImGui.GetWindowDrawList();
        Vector2 winPos = ImGui.GetWindowPos();
        Vector2 winSize = ImGui.GetWindowSize();
        float titleH = ImGui.GetFrameHeight();

        // Soft ambient top wash below title bar
        Vector2 washMin = new(winPos.X + 1f, winPos.Y + titleH);
        Vector2 washMax = new(winPos.X + winSize.X - 1f, MathF.Min(winPos.Y + winSize.Y - 1f, winPos.Y + titleH + 54f));
        uint topTint = U32(acc.X, acc.Y, acc.Z, 0.085f);
        uint botTint = U32(acc.X, acc.Y, acc.Z, 0.000f);
        dl.AddRectFilledMultiColor(washMin, washMax, topTint, topTint, botTint, botTint);

        // Crisp 1px frosted glass specular edge beneath title bar
        dl.AddLine(
            new Vector2(winPos.X + 10f, winPos.Y + titleH),
            new Vector2(winPos.X + winSize.X - 10f, winPos.Y + titleH),
            U32(0.88f, 0.93f, 1.00f, 0.14f), 1.0f);
    }

    /// <summary>
    /// Reusable frosted-glass card/pill background with vertical gradient, soft accent wash, top specular edge, and hairline border.
    /// </summary>
    public static void DrawGlassCardBackground(
        ImDrawListPtr dl, Vector2 min, Vector2 max, Vector4 accent, float rounding, bool active, bool hovered, bool held = false)
    {
        float mul = held ? 0.88f : 1.0f;
        Vector4 topCol = active
            ? new Vector4((0.165f + accent.X * 0.08f) * mul, (0.180f + accent.Y * 0.08f) * mul, (0.235f + accent.Z * 0.08f) * mul, 0.94f)
            : (hovered
                ? new Vector4((0.148f + accent.X * 0.045f) * mul, (0.162f + accent.Y * 0.045f) * mul, (0.212f + accent.Z * 0.045f) * mul, 0.92f)
                : new Vector4(0.112f * mul, 0.124f * mul, 0.164f * mul, 0.86f));
        Vector4 botCol = active
            ? new Vector4((0.105f + accent.X * 0.03f) * mul, (0.116f + accent.Y * 0.03f) * mul, (0.155f + accent.Z * 0.03f) * mul, 0.96f)
            : (hovered
                ? new Vector4(0.100f * mul, 0.110f * mul, 0.146f * mul, 0.94f)
                : new Vector4(0.082f * mul, 0.090f * mul, 0.120f * mul, 0.90f));

        // Base rounded fill + vertical glass gradient overlay
        dl.AddRectFilled(min, max, ImGui.ColorConvertFloat4ToU32(botCol), rounding);
        float inset = MathF.Min(2f, rounding * 0.35f);
        dl.AddRectFilledMultiColor(
            new Vector2(min.X + inset, min.Y + 1f),
            new Vector2(max.X - inset, max.Y - 1f),
            ImGui.ColorConvertFloat4ToU32(topCol),
            ImGui.ColorConvertFloat4ToU32(topCol),
            ImGui.ColorConvertFloat4ToU32(botCol),
            ImGui.ColorConvertFloat4ToU32(botCol));

        // Top 1px frosted specular rim
        dl.AddLine(
            new Vector2(min.X + rounding, min.Y + 1f),
            new Vector2(max.X - rounding, min.Y + 1f),
            U32(1f, 1f, 1f, active ? 0.22f : (hovered ? 0.18f : 0.10f)), 1.0f);

        Vector4 borderCol = active
            ? new Vector4(accent.X, accent.Y, accent.Z, hovered ? 0.95f : 0.72f)
            : (hovered
                ? new Vector4(accent.X * 0.65f + 0.35f, accent.Y * 0.65f + 0.35f, accent.Z * 0.65f + 0.35f, 0.55f)
                : new Vector4(0.72f, 0.82f, 1.00f, 0.18f));
        dl.AddRect(min, max, ImGui.ColorConvertFloat4ToU32(borderCol), rounding, ImDrawFlags.None, active ? 1.35f : 1.0f);
    }

    /// <summary>
    /// Native ImGui SliderFloat enhanced with a Glass / Soft Accent fill wash, luminous bottom progress rail,
    /// and soft-glow position tick — preserving 100% of Ctrl+Click text input, Undo activation, and tooltips.
    /// </summary>
    public static bool SliderFloatGlass(string label, ref float val, float min, float max, string fmt, Vector4? accentOverride = null)
    {
        Vector4 acc = accentOverride ?? ActiveAccent;
        ImGui.PushStyleColor(ImGuiCol.SliderGrab, new Vector4(0f, 0f, 0f, 0f));
        ImGui.PushStyleColor(ImGuiCol.SliderGrabActive, new Vector4(0f, 0f, 0f, 0f));
        bool changed = ImGui.SliderFloat(label, ref val, min, max, fmt);
        ImGui.PopStyleColor(2);

        float denom = max - min;
        float norm = MathF.Abs(denom) > 1e-6f ? Math.Clamp((val - min) / denom, 0f, 1f) : 0f;
        DrawGlassSliderAccent(label, norm, acc);
        return changed;
    }

    /// <summary>
    /// Native ImGui SliderInt enhanced with Glass / Soft Accent fill & luminous progress rail.
    /// </summary>
    public static bool SliderIntGlass(string label, ref int val, int min, int max, Vector4? accentOverride = null)
    {
        Vector4 acc = accentOverride ?? ActiveAccent;
        ImGui.PushStyleColor(ImGuiCol.SliderGrab, new Vector4(0f, 0f, 0f, 0f));
        ImGui.PushStyleColor(ImGuiCol.SliderGrabActive, new Vector4(0f, 0f, 0f, 0f));
        bool changed = ImGui.SliderInt(label, ref val, min, max);
        ImGui.PopStyleColor(2);

        float denom = max - min;
        float norm = MathF.Abs(denom) > 1e-6f ? Math.Clamp((val - min) / denom, 0f, 1f) : 0f;
        DrawGlassSliderAccent(label, norm, acc);
        return changed;
    }

    private static void DrawGlassSliderAccent(string label, float norm, Vector4 acc)
    {
        bool hov = ImGui.IsItemHovered();
        bool act = ImGui.IsItemActive();

        // When user Ctrl+Clicks to type an exact value, leave the native text box clean
        if (act && ImGui.GetIO().WantTextInput)
            return;

        Vector2 rMin = ImGui.GetItemRectMin();
        Vector2 rMax = ImGui.GetItemRectMax();

        // GetItemRectMax().X includes the right-side visible label; subtract it to get the exact slider frame box
        int hashIdx = label.IndexOf("##", StringComparison.Ordinal);
        string visLabel = hashIdx >= 0 ? label[..hashIdx] : label;
        float frameMaxX = rMax.X;
        if (visLabel.Length > 0)
            frameMaxX -= ImGui.CalcTextSize(visLabel).X + ImGui.GetStyle().ItemInnerSpacing.X;

        float w = frameMaxX - rMin.X;
        float h = rMax.Y - rMin.Y;
        if (w < 12f || h < 8f) return;

        var dl = ImGui.GetWindowDrawList();
        float pad = 2.0f;
        float fillRight = rMin.X + pad + (w - pad * 2f) * norm;

        // Soft luminous accent fill wash (subtle so centered value text remains razor-sharp)
        if (fillRight > rMin.X + pad + 1f)
        {
            float washA = act ? 0.24f : (hov ? 0.19f : 0.14f);
            dl.AddRectFilled(
                new Vector2(rMin.X + 1f, rMin.Y + 1f),
                new Vector2(fillRight, rMax.Y - 1f),
                U32(acc.X, acc.Y, acc.Z, washA), 5f);

            // Luminous slim 2.2px progress rail along bottom edge
            dl.AddRectFilled(
                new Vector2(rMin.X + pad, rMax.Y - 3.2f),
                new Vector2(fillRight, rMax.Y - 1.0f),
                U32(acc.X, acc.Y, acc.Z, act ? 0.98f : (hov ? 0.88f : 0.72f)), 1.5f);
        }

        // Crisp luminous thumb pill at current value
        float tx = Math.Clamp(fillRight, rMin.X + 4f, frameMaxX - 4f);
        if (hov || act)
        {
            dl.AddRectFilled(
                new Vector2(tx - 3.6f, rMin.Y + 2.5f),
                new Vector2(tx + 3.6f, rMax.Y - 2.5f),
                U32(acc.X, acc.Y, acc.Z, act ? 0.30f : 0.20f), 3f);
        }
        dl.AddRectFilled(
            new Vector2(tx - 1.6f, rMin.Y + 3.5f),
            new Vector2(tx + 1.6f, rMax.Y - 3.5f),
            U32(
                MathF.Min(1f, acc.X * 0.75f + 0.25f),
                MathF.Min(1f, acc.Y * 0.75f + 0.25f),
                MathF.Min(1f, acc.Z * 0.75f + 0.25f),
                act ? 1.0f : (hov ? 0.95f : 0.80f)), 2f);

        // Top glass specular hairline
        dl.AddLine(
            new Vector2(rMin.X + 5f, rMin.Y + 1f),
            new Vector2(frameMaxX - 5f, rMin.Y + 1f),
            U32(1f, 1f, 1f, hov ? 0.16f : 0.08f), 1f);
    }

    /// <summary>
    /// Frosted-glass CollapsingHeader with a glowing left soft-accent bar.
    /// </summary>
    public static bool GlassCollapsingHeader(string label, Vector4 accent, ImGuiTreeNodeFlags flags = ImGuiTreeNodeFlags.None)
    {
        bool open = ImGui.CollapsingHeader(label, flags);
        Vector2 rMin = ImGui.GetItemRectMin();
        Vector2 rMax = ImGui.GetItemRectMax();
        var dl = ImGui.GetWindowDrawList();

        dl.AddRectFilled(
            new Vector2(rMin.X + 1f, rMin.Y + 3f),
            new Vector2(rMin.X + 4f, rMax.Y - 3f),
            U32(accent.X, accent.Y, accent.Z, open ? 0.95f : 0.45f), 2f);

        dl.AddLine(
            new Vector2(rMin.X + 6f, rMin.Y + 1f),
            new Vector2(rMax.X - 6f, rMin.Y + 1f),
            U32(1f, 1f, 1f, 0.10f), 1f);

        return open;
    }

    /// <summary>
    /// Compact frosted-glass status pill chip (supports hover highlight, tooltip & 1-click enable).
    /// state: 2 = Enabled (green), 1 = Disabled clickable (amber), 0 = Missing (rose).
    /// </summary>
    public static void DrawStatusPill(string label, int state, string shaderDesc, Action onEnableClick)
    {
        Vector4 col = state switch
        {
            2 => StatusGreen,
            1 => StatusAmber,
            _ => StatusRed,
        };
        string display = state switch
        {
            2 => label,
            1 => $"{label}: OFF",
            _ => $"{label}: ?",
        };

        Vector2 textSize = ImGui.CalcTextSize(display);
        float dotArea = 12f;
        float padX = 7f;
        float h = MathF.Max(19f, textSize.Y + 5f);
        Vector2 size = new(padX + dotArea + textSize.X + padX, h);
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;

        bool clicked = ImGui.InvisibleButton($"##pill_{label}", size);
        bool hov = ImGui.IsItemHovered();
        bool clickable = state == 1;

        var dl = ImGui.GetWindowDrawList();
        float bgA = (hov && clickable) ? 0.24f : (state == 2 ? 0.13f : 0.11f);
        float bdA = (hov && clickable) ? 0.90f : (state == 2 ? 0.44f : 0.40f);

        dl.AddRectFilled(origin, maxPos, U32(col.X, col.Y, col.Z, bgA), h * 0.5f);
        dl.AddRect(origin, maxPos, U32(col.X, col.Y, col.Z, bdA), h * 0.5f, ImDrawFlags.None, (hov && clickable) ? 1.3f : 1.0f);

        Vector2 dot = new(origin.X + padX + 3.5f, origin.Y + h * 0.5f);
        dl.AddCircleFilled(dot, 4.2f, U32(col.X, col.Y, col.Z, 0.26f), 12);
        dl.AddCircleFilled(dot, 2.4f, U32(col.X, col.Y, col.Z, 1.00f), 12);

        uint txtCol = U32(
            MathF.Min(1f, col.X * 0.45f + 0.58f),
            MathF.Min(1f, col.Y * 0.45f + 0.58f),
            MathF.Min(1f, col.Z * 0.45f + 0.58f),
            1.0f);
        dl.AddText(new Vector2(origin.X + padX + dotArea, origin.Y + (h - textSize.Y) * 0.5f), txtCol, display);

        if (hov)
        {
            string tip = state switch
            {
                2 => $"{shaderDesc}\nStatus: ENABLED & READY",
                1 => $"{shaderDesc}\nStatus: Disabled in ReShade.\nClick to 1-Click Enable!",
                _ => $"{shaderDesc}\nStatus: Shader not loaded in active ReShade preset.",
            };
            ImGui.SetTooltip(tip);
        }

        if (clicked && clickable)
            onEnableClick();
    }

    /// <summary>
    /// Compact frosted-glass version pill for the status bar.
    /// </summary>
    public static void DrawVersionPill(string text, Vector4 accent, string? tooltip = null)
    {
        Vector2 ts = ImGui.CalcTextSize(text);
        float h = MathF.Max(19f, ts.Y + 5f);
        Vector2 size = new(ts.X + 14f, h);
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;

        ImGui.Dummy(size);
        bool hov = ImGui.IsItemHovered();

        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(origin, maxPos, U32(accent.X, accent.Y, accent.Z, 0.14f), h * 0.5f);
        dl.AddRect(origin, maxPos, U32(accent.X, accent.Y, accent.Z, 0.45f), h * 0.5f);
        dl.AddText(new Vector2(origin.X + 7f, origin.Y + (h - ts.Y) * 0.5f), U32(accent.X, accent.Y, accent.Z, 1f), text);

        if (hov && !string.IsNullOrEmpty(tooltip))
        {
            ImGui.BeginTooltip();
            ImGui.TextUnformatted(tooltip);
            ImGui.EndTooltip();
        }
    }

    /// <summary>
    /// Compact frosted-glass vector reload pill button (for 1-click ReShade/GShade reload on the status bar).
    /// </summary>
    public static bool DrawReloadPillButton(string id, bool enabled, bool isReloading, string tooltip)
    {
        float h = MathF.Max(19f, ImGui.GetTextLineHeight() + 5f);
        Vector2 size = new(h + 4f, h);
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;

        bool clicked = ImGui.InvisibleButton(id, size) && enabled && !isReloading;
        bool hov = ImGui.IsItemHovered();
        bool held = ImGui.IsItemActive() && enabled && !isReloading;

        Vector4 accent = isReloading
            ? StatusAmber
            : (enabled ? new Vector4(0.38f, 0.86f, 1.00f, 1f) : new Vector4(0.55f, 0.58f, 0.65f, 1f));
        float bgAlpha = !enabled ? 0.08f : (held ? 0.30f : (hov ? 0.24f : 0.14f));
        float rimAlpha = !enabled ? 0.25f : (hov ? 0.78f : 0.45f);
        float iconAlpha = !enabled ? 0.45f : 0.96f;

        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(origin, maxPos, U32(accent.X, accent.Y, accent.Z, bgAlpha), h * 0.5f);
        dl.AddRect(origin, maxPos, U32(accent.X, accent.Y, accent.Z, rimAlpha), h * 0.5f);

        Vector2 c = (origin + maxPos) * 0.5f;
        float r = h * 0.26f;
        float spin = isReloading ? (float)(ImGui.GetTime() * 6.0) : 0f;
        float aStart = -MathF.PI * 0.75f + spin;
        float aEnd = MathF.PI * 0.85f + spin;
        uint iconCol = U32(accent.X, accent.Y, accent.Z, iconAlpha);

        dl.PathClear();
        dl.PathArcTo(c, r, aStart, aEnd, 14);
        dl.PathStroke(iconCol, ImDrawFlags.None, 1.55f);

        // Crisp vector arrowhead at arc end
        Vector2 tip = c + new Vector2(MathF.Cos(aEnd), MathF.Sin(aEnd)) * r;
        Vector2 tangent = new(-MathF.Sin(aEnd), MathF.Cos(aEnd));
        Vector2 radial = new(MathF.Cos(aEnd), MathF.Sin(aEnd));
        Vector2 p1 = tip - tangent * 3.2f + radial * 2.1f;
        Vector2 p2 = tip - tangent * 3.2f - radial * 2.1f;
        dl.AddTriangleFilled(tip + tangent * 1.1f, p1, p2, iconCol);

        if (hov && !string.IsNullOrEmpty(tooltip))
        {
            ImGui.BeginTooltip();
            ImGui.TextUnformatted(tooltip);
            ImGui.EndTooltip();
        }

        return clicked;
    }

    /// <summary>
    /// Compact frosted-glass vector portrait-frame pill button for Vertical Previewer (Left-click toggles, Right-click opens popup).
    /// </summary>
    public static bool DrawVerticalPreviewPillButton(string id, bool active, string tooltip, out bool rightClicked)
    {
        float h = MathF.Max(19f, ImGui.GetTextLineHeight() + 5f);
        Vector2 size = new(h + 6f, h);
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;

        bool clicked = ImGui.InvisibleButton(id, size);
        bool hov = ImGui.IsItemHovered();
        bool held = ImGui.IsItemActive();
        rightClicked = hov && ImGui.IsMouseClicked(ImGuiMouseButton.Right);

        Vector4 accent = active ? StatusGreen : new Vector4(0.68f, 0.74f, 0.84f, 1f);
        float bgAlpha = held ? 0.30f : (hov ? 0.24f : (active ? 0.18f : 0.10f));
        float rimAlpha = hov ? 0.80f : (active ? 0.62f : 0.35f);

        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(origin, maxPos, U32(accent.X, accent.Y, accent.Z, bgAlpha), h * 0.5f);
        dl.AddRect(origin, maxPos, U32(accent.X, accent.Y, accent.Z, rimAlpha), h * 0.5f);

        // Crisp 9:16 portrait frame icon with subtle rule-of-thirds cross
        Vector2 c = (origin + maxPos) * 0.5f;
        float fw = h * 0.36f;
        float fh = h * 0.58f;
        Vector2 fMin = new(c.X - fw * 0.5f, c.Y - fh * 0.5f);
        Vector2 fMax = new(c.X + fw * 0.5f, c.Y + fh * 0.5f);
        uint col = U32(accent.X, accent.Y, accent.Z, active ? 1f : 0.80f);
        dl.AddRect(fMin, fMax, col, 1.5f, ImDrawFlags.None, 1.35f);
        if (active)
            dl.AddRectFilled(fMin + new Vector2(1.5f, 1.5f), fMax - new Vector2(1.5f, 1.5f), U32(accent.X, accent.Y, accent.Z, 0.25f), 0.5f);

        if (hov && !string.IsNullOrEmpty(tooltip))
        {
            ImGui.BeginTooltip();
            ImGui.TextUnformatted(tooltip);
            ImGui.EndTooltip();
        }

        return clicked;
    }

    private static uint U32(float r, float g, float b, float a) =>
        ImGui.ColorConvertFloat4ToU32(new Vector4(r, g, b, a));
}
