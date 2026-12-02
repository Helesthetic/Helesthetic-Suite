using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace HelestheticStudio.UI;

/// <summary>
/// Interactive DaVinci / Lightroom-style Click-Drag Monotone Spline Curve Editor.
/// Supports Master + Red / Green / Blue channels, drag points, double-click add, right-click remove.
/// </summary>
public sealed class CurveEditorWidget
{
    private const int MaxPointsPerChannel = 12;
    private int _dragPointIdx = -1;

    private static readonly Vector4[] ChannelColors =
    [
        new(0.95f, 0.95f, 0.98f, 1f), // 0 Master (White)
        new(1.00f, 0.34f, 0.34f, 1f), // 1 Red
        new(0.32f, 0.94f, 0.45f, 1f), // 2 Green
        new(0.35f, 0.62f, 1.00f, 1f), // 3 Blue
    ];

    public bool Draw(ColorState state, int activeChannel, float width, float height)
    {
        bool changed = false;
        var look = state.Current;
        var activePoints = GetPoints(look, activeChannel);

        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 size = new(MathF.Max(32f, width), MathF.Max(32f, height));
        Vector2 maxPos = origin + size;

        ImGui.InvisibleButton("##helesthetic_curve_canvas", size);
        bool hovered = ImGui.IsItemHovered();
        bool active = ImGui.IsItemActive();
        Vector2 mouse = ImGui.GetIO().MousePos;

        // Convert mouse to normalized curve UV (x: 0..1 left->right, y: 0..1 bottom->top)
        Vector2 mouseUV = new(
            Math.Clamp((mouse.X - origin.X) / Math.Max(size.X, 1f), 0f, 1f),
            Math.Clamp(1f - (mouse.Y - origin.Y) / Math.Max(size.Y, 1f), 0f, 1f));

        // Find nearest point in pixel space
        int nearestIdx = -1;
        float nearestDist = 14f;
        for (int i = 0; i < activePoints.Count; i++)
        {
            Vector2 pScreen = CurveToScreen(activePoints[i], origin, size);
            float d = Vector2.Distance(mouse, pScreen);
            if (d < nearestDist)
            {
                nearestDist = d;
                nearestIdx = i;
            }
        }

        // Left-click: grab existing point, OR immediately create & drag a new point (Photoshop/Lightroom feel)
        if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            if (nearestIdx >= 0)
            {
                state.PushUndo();
                _dragPointIdx = nearestIdx;
            }
            else if (activePoints.Count < MaxPointsPerChannel)
            {
                state.PushUndo();
                float clampedX = Math.Clamp(mouseUV.X, 0.02f, 0.98f);
                // Avoid overlapping an existing point's X coordinate
                foreach (var pt in activePoints)
                {
                    if (MathF.Abs(clampedX - pt.X) < 0.02f)
                        clampedX = Math.Clamp(pt.X + 0.022f, 0.02f, 0.98f);
                }

                Vector2 newPt = new(clampedX, Math.Clamp(mouseUV.Y, 0f, 1f));
                activePoints.Add(newPt);
                activePoints.Sort((a, b) => a.X.CompareTo(b.X));
                _dragPointIdx = activePoints.FindIndex(p => p == newPt);
                changed = true;
            }
        }

        // Right-click interior point to remove it
        if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Right) && nearestIdx > 0 && nearestIdx < activePoints.Count - 1)
        {
            state.PushUndo();
            activePoints.RemoveAt(nearestIdx);
            _dragPointIdx = -1;
            changed = true;
        }

        // Update dragged point
        if (_dragPointIdx >= 0 && _dragPointIdx < activePoints.Count)
        {
            if (ImGui.IsMouseDown(ImGuiMouseButton.Left) && active)
            {
                float newX;
                if (_dragPointIdx == 0)
                    newX = 0f;
                else if (_dragPointIdx == activePoints.Count - 1)
                    newX = 1f;
                else
                {
                    float minX = activePoints[_dragPointIdx - 1].X + 0.02f;
                    float maxX = activePoints[_dragPointIdx + 1].X - 0.02f;
                    newX = Math.Clamp(mouseUV.X, minX, maxX);
                }

                float newY = Math.Clamp(mouseUV.Y, 0f, 1f);
                Vector2 updated = new(newX, newY);
                if (Vector2.DistanceSquared(updated, activePoints[_dragPointIdx]) > 1e-7f)
                {
                    activePoints[_dragPointIdx] = updated;
                    changed = true;
                }
            }
            else
            {
                _dragPointIdx = -1;
            }
        }

        if (changed)
            state.RebakeCurves();

        // Render graph canvas
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(origin, maxPos, ImGui.ColorConvertFloat4ToU32(new Vector4(0.08f, 0.08f, 0.10f, 1f)), 4f);

        // 4x4 grid lines
        uint gridCol = ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 0.10f));
        for (int g = 1; g < 4; g++)
        {
            float gx = origin.X + size.X * (g / 4f);
            float gy = origin.Y + size.Y * (g / 4f);
            dl.AddLine(new Vector2(gx, origin.Y), new Vector2(gx, maxPos.Y), gridCol, 1f);
            dl.AddLine(new Vector2(origin.X, gy), new Vector2(maxPos.X, gy), gridCol, 1f);
        }

        // Identity diagonal reference
        dl.AddLine(
            new Vector2(origin.X, maxPos.Y),
            new Vector2(maxPos.X, origin.Y),
            ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 0.18f)), 1f);

        // Draw inactive channels softly first, then active channel brightly on top
        for (int pass = 0; pass < 2; pass++)
        {
            for (int ch = 0; ch < 4; ch++)
            {
                bool isCurrent = (ch == activeChannel);
                if ((pass == 0 && isCurrent) || (pass == 1 && !isCurrent))
                    continue;

                Vector4 c4 = ChannelColors[ch];
                c4.W = isCurrent ? 0.96f : 0.30f;
                uint lineCol = ImGui.ColorConvertFloat4ToU32(c4);
                float thickness = isCurrent ? 2.4f : 1.3f;

                for (int i = 0; i < SplineMath.CurveLutSamples - 1; i++)
                {
                    float x0 = i / 64f;
                    float x1 = (i + 1) / 64f;
                    float y0 = SampleBakedChannel(state.BakedCurveLut[i], ch);
                    float y1 = SampleBakedChannel(state.BakedCurveLut[i + 1], ch);

                    dl.AddLine(
                        CurveToScreen(new Vector2(x0, y0), origin, size),
                        CurveToScreen(new Vector2(x1, y1), origin, size),
                        lineCol, thickness);
                }
            }
        }

        // Draw draggable control points for active channel
        Vector4 nodeColor = ChannelColors[activeChannel];
        for (int i = 0; i < activePoints.Count; i++)
        {
            Vector2 ptScreen = CurveToScreen(activePoints[i], origin, size);
            bool isHot = (i == _dragPointIdx) || (_dragPointIdx < 0 && i == nearestIdx && hovered);
            float r = isHot ? 6.5f : 5.0f;

            dl.AddCircleFilled(ptScreen, r + 1.5f, ImGui.ColorConvertFloat4ToU32(new Vector4(0f, 0f, 0f, 0.90f)), 16);
            dl.AddCircleFilled(ptScreen, r, ImGui.ColorConvertFloat4ToU32(nodeColor), 16);
            if (isHot)
                dl.AddCircle(ptScreen, r + 2.5f, ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 0.92f, 0.35f, 0.95f)), 16, 1.5f);
        }

        // Border
        dl.AddRect(origin, maxPos, ImGui.ColorConvertFloat4ToU32(new Vector4(0.38f, 0.38f, 0.44f, 0.85f)), 4f, ImDrawFlags.None, 1.2f);

        if (hovered && _dragPointIdx < 0)
        {
            string tip = nearestIdx >= 0
                ? $"Point {nearestIdx + 1}: In {activePoints[nearestIdx].X:F2} -> Out {activePoints[nearestIdx].Y:F2}\nLeft-drag: Move | Right-click: Delete (interior)"
                : "Click & drag anywhere to add and shape a new point.\nRight-click an interior point to delete it.";
            ImGui.SetTooltip(tip);
        }

        return changed;
    }

    private static List<Vector2> GetPoints(ColorGradingSnapshot look, int ch) => ch switch
    {
        1 => look.RedCurve,
        2 => look.GreenCurve,
        3 => look.BlueCurve,
        _ => look.MasterCurve,
    };

    private static float SampleBakedChannel(Vector4 v, int ch) => ch switch
    {
        1 => v.X,
        2 => v.Y,
        3 => v.Z,
        _ => v.W,
    };

    private static Vector2 CurveToScreen(Vector2 pt, Vector2 origin, Vector2 size)
        => new(origin.X + pt.X * size.X, origin.Y + (1f - pt.Y) * size.Y);
}
