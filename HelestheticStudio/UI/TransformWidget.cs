using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace HelestheticStudio.UI;

/// <summary>
/// Ktisis / Brio-style 3D Transform Editor Widget:
///   - Interactive 3D Virtual Trackball Sphere with axis-selectable Red (X) / Green (Y) / Blue (Z) rings
///   - Hover & drag directly on any colored ring to rotate strictly around that axis (or lock via Free/X/Y/Z pills)
///   - 3 color-coded numeric rows: Position (X/Y/Z), Rotation (deg X/Y/Z), Scale (X/Y/Z)
///   - Right-side quick mode switcher buttons (Move / Rotate / Scale) synced to the viewport 3D ImGuizmo
/// </summary>
public sealed class TransformWidget
{
    private bool _sphereDragging = false;
    private int _dragAxis = -1; // -1=Free, 0=X, 1=Y, 2=Z, 3=ScreenRoll
    private int _lockedAxis = -1; // -1=Auto/Hover, 0=X, 1=Y, 2=Z
    private Vector2 _dragTangent2D = Vector2.UnitX;
    private Vector2 _lastMouse = Vector2.Zero;
    private bool _numDragActive = false;
    private Vector3 _dragStartEuler = Vector3.Zero;
    private Quaternion _dragAccumQuat = Quaternion.Identity;
    private Vector3 _numSnapAccumEuler = Vector3.Zero;
    private bool _numSnapInitialized = false;

    /// <summary>Toggleable 45-degree rotation snap (also temporarily active whenever Ctrl is held).</summary>
    public bool Snap45Enabled { get; set; } = false;
    public bool IsSnap45Active => Snap45Enabled || ImGui.GetIO().KeyCtrl;

    // Gentle 3D viewing tilt so Red (X), Green (Y), and Blue (Z) rings are all clearly visible & clickable even at (0,0,0)
    private static readonly Quaternion ViewTilt =
        Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(-0.42f, 0.34f, 0.0f));

    public readonly struct TransformResult
    {
        public bool BeginUndo { get; init; }
        public Vector3 PositionDelta { get; init; }
        public Quaternion RotationDelta { get; init; }
        public Vector3 NewEulerDeg { get; init; }
        public bool RotationChanged { get; init; }
        public Vector3 ScaleRatio { get; init; }
        public Vector3 NewScale { get; init; }
        public bool ScaleChanged { get; init; }
        public bool ResetRotation { get; init; }
        public bool ResetScale { get; init; }
        public int RequestedGizmoOp { get; init; } // -1 = unchanged, 0=Move, 1=Rotate, 2=Scale
    }

    public TransformResult Draw(
        string id,
        Vector3 position,
        Vector3 eulerDeg,
        Vector3 scale,
        int activeGizmoOp,
        Vector3 camRight,
        Vector3 camUp,
        Vector3 camForward,
        string headerBadge,
        bool hasCamera = true,
        Vector3? aimDirWorld = null)
    {
        bool beginUndo = false;
        Vector3 posDelta = Vector3.Zero;
        Quaternion rotDelta = Quaternion.Identity;
        Vector3 newEuler = eulerDeg;
        bool rotChanged = false;
        Vector3 scaleRatio = Vector3.One;
        Vector3 newScale = scale;
        bool scaleChanged = false;
        bool resetRot = false;
        bool resetScale = false;
        int reqOp = -1;

        ImGui.PushID(id);
        float availW = MathF.Max(220f, ImGui.GetContentRegionAvail().X);
        var dl = ImGui.GetWindowDrawList();

        // ====================================================================
        //  1. 3D VIRTUAL TRACKBALL SPHERE PANEL (AXIS-SELECTABLE RINGS)
        // ====================================================================
        float boxH = 118f;
        Vector2 boxMin = ImGui.GetCursorScreenPos();
        Vector2 boxMax = new(boxMin.X + availW, boxMin.Y + boxH);

        dl.AddRectFilled(boxMin, boxMax, U32(0.14f, 0.15f, 0.17f, 0.96f), 6f);
        dl.AddRect(boxMin, boxMax, U32(0.28f, 0.30f, 0.35f, 0.55f), 6f, ImDrawFlags.None, 1.0f);

        if (!string.IsNullOrEmpty(headerBadge))
            dl.AddText(boxMin + new Vector2(8f, 6f), U32(0.68f, 0.72f, 0.80f, 0.85f), headerBadge);

        Vector2 center = new(boxMin.X + availW * 0.5f, boxMin.Y + boxH * 0.5f + 3f);
        float sphereR = 44f;

        // Top-right mini pills: [45°]  [Free] [X] [Y] [Z]
        float pillH = 18f;
        float pillY = boxMin.Y + 5f;
        float px = boxMax.X - 6f;
        string[] lockLabels = ["Z", "Y", "X", "Free"];
        int[] lockValues    = [2, 1, 0, -1];
        Vector4[] lockCols  =
        [
            new(0.26f, 0.54f, 1.00f, 1f),
            new(0.20f, 0.90f, 0.30f, 1f),
            new(0.95f, 0.28f, 0.24f, 1f),
            new(0.75f, 0.80f, 0.90f, 1f),
        ];
        bool overPill = false;
        Vector2 savedCursor = ImGui.GetCursorScreenPos();
        for (int p = 0; p < 4; p++)
        {
            float pw = lockValues[p] == -1 ? 34f : 20f;
            px -= pw;
            ImGui.SetCursorScreenPos(new Vector2(px, pillY));
            bool activePill = _lockedAxis == lockValues[p];
            if (ImGui.InvisibleButton($"##axlock_{p}", new Vector2(pw, pillH)))
                _lockedAxis = lockValues[p];
            bool hovP = ImGui.IsItemHovered();
            if (hovP) overPill = true;

            Vector4 ac = lockCols[p];
            Vector2 pMin = new(px, pillY);
            Vector2 pMax = new(px + pw, pillY + pillH);
            dl.AddRectFilled(pMin, pMax, U32(activePill ? ac.X * 0.32f : 0.10f, activePill ? ac.Y * 0.32f : 0.11f, activePill ? ac.Z * 0.32f : 0.14f, 0.95f), 3.5f);
            dl.AddRect(pMin, pMax, U32(ac.X, ac.Y, ac.Z, activePill ? 0.95f : (hovP ? 0.75f : 0.32f)), 3.5f, ImDrawFlags.None, activePill ? 1.3f : 1.0f);
            var ts = ImGui.CalcTextSize(lockLabels[p]);
            dl.AddText(pMin + (new Vector2(pw, pillH) - ts) * 0.5f, U32(activePill ? 1f : ac.X, activePill ? 1f : ac.Y, activePill ? 1f : ac.Z, activePill ? 1f : 0.88f), lockLabels[p]);
            px -= 3f;
        }

        // 45° snap is controlled globally in Settings -> Interface & 3D Gizmo (or temporary Ctrl-hold)
        ImGui.SetCursorScreenPos(savedCursor);

        // Project World X/Y/Z rings using the EXACT live GPose camera basis (camRight, camUp, -camForward)
        // so the UI Trackball mirrors the Viewport 3D ImGuizmo rings 1:1 at every camera angle & roll!
        Vector3 cR = NormalizeSafe(camRight, Vector3.UnitX);
        Vector3 cU = NormalizeSafe(camUp, Vector3.UnitY);
        Vector3 cF = NormalizeSafe(camForward, Vector3.UnitZ);

        // Hit-test mouse against front-hemisphere X/Y/Z rings when hovering sphere
        Vector2 curMouse = ImGui.GetMousePos();
        int hoveredAxis = _lockedAxis;
        Vector2 hoveredTangent = Vector2.UnitX;

        if (!_sphereDragging && !overPill && _lockedAxis == -1)
        {
            float distToCtr = Vector2.Distance(curMouse, center);
            if (distToCtr <= sphereR + 9f)
            {
                float bestRingDist = 9.0f;
                for (int ax = 0; ax < 3; ax++)
                {
                    if (HitTestSphereRing(curMouse, center, sphereR, cR, cU, cF, hasCamera, ax, out float rDist, out Vector2 rTang) && rDist < bestRingDist)
                    {
                        bestRingDist = rDist;
                        hoveredAxis = ax;
                        hoveredTangent = rTang;
                    }
                }
                if (hoveredAxis == -1 && MathF.Abs(distToCtr - sphereR) <= 6.5f)
                    hoveredAxis = 3; // White outer rim = screen roll
            }
        }
        else if (!_sphereDragging && _lockedAxis >= 0)
        {
            // When an axis is explicitly locked, still compute tangent at closest point on that ring for natural drag direction
            if (HitTestSphereRing(curMouse, center, sphereR, cR, cU, cF, hasCamera, _lockedAxis, out _, out Vector2 rTang))
                hoveredTangent = rTang;
            else
                hoveredTangent = _lockedAxis == 0 ? Vector2.UnitY : Vector2.UnitX;
        }

        // Invisible button covering the sphere panel (below the pill row so pills stay clickable)
        ImGui.SetCursorScreenPos(new Vector2(boxMin.X, boxMin.Y + 24f));
        ImGui.InvisibleButton("##trackball_sphere", new Vector2(availW, boxH - 24f));
        bool sphereHov = ImGui.IsItemHovered() && !overPill;
        bool sphereAct = ImGui.IsItemActive();

        if (sphereHov && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
        {
            beginUndo = true;
            resetRot = true;
        }

        if (sphereAct && ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            if (!_sphereDragging)
            {
                _sphereDragging = true;
                _lastMouse = curMouse;
                _dragAxis = _lockedAxis >= 0 ? _lockedAxis : hoveredAxis;
                _dragTangent2D = hoveredTangent.LengthSquared() > 1e-4f ? Vector2.Normalize(hoveredTangent) : Vector2.UnitX;
                _dragStartEuler = newEuler;
                _dragAccumQuat = EulerDegToQuat(newEuler);
                beginUndo = true;
            }
            else
            {
                Vector2 md = curMouse - _lastMouse;
                _lastMouse = curMouse;
                if (md.LengthSquared() > 0.01f)
                {
                    Quaternion dq = Quaternion.Identity;
                    if (_dragAxis == 0 || _dragAxis == 1 || _dragAxis == 2)
                    {
                        // Strictly rotate around the selected single axis (X, Y, or Z)!
                        Vector3 worldAxis = _dragAxis switch
                        {
                            0 => Vector3.UnitX,
                            1 => Vector3.UnitY,
                            _ => Vector3.UnitZ,
                        };
                        // Project mouse drag along the ring's screen tangent (fallback to intuitive X/Y drag)
                        float proj = Vector2.Dot(md, _dragTangent2D);
                        float angDelta = proj * 0.016f;
                        dq = Quaternion.CreateFromAxisAngle(worldAxis, angDelta);
                    }
                    else if (_dragAxis == 3)
                    {
                        // Outer white rim: Z-roll around camera forward axis (matches ImGuizmo screen-roll ring!)
                        Vector2 prevRel = (curMouse - md) - center;
                        Vector2 curRel  = curMouse - center;
                        float angDelta = MathF.Atan2(curRel.Y, curRel.X) - MathF.Atan2(prevRel.Y, prevRel.X);
                        if (angDelta > MathF.PI) angDelta -= MathF.PI * 2f;
                        if (angDelta < -MathF.PI) angDelta += MathF.PI * 2f;
                        dq = Quaternion.CreateFromAxisAngle(cF, angDelta);
                    }
                    else
                    {
                        // Free 3D Trackball orbit (Yaw + Pitch relative to live camera view, matches mouse drag direction)
                        float sens = 0.012f;
                        Quaternion qYaw   = Quaternion.CreateFromAxisAngle(cU, md.X * sens);
                        Quaternion qPitch = Quaternion.CreateFromAxisAngle(cR, md.Y * sens);
                        dq = Quaternion.Normalize(qYaw * qPitch);
                    }

                    _dragAccumQuat = Quaternion.Normalize(dq * _dragAccumQuat);

                    if (IsSnap45Active)
                    {
                        Vector3 rawEuler = QuatToEulerDeg(_dragAccumQuat);
                        Vector3 snapped  = SnapChangedAxes45(_dragStartEuler, rawEuler);
                        if ((snapped - newEuler).LengthSquared() > 1e-4f)
                        {
                            Quaternion prevQ   = EulerDegToQuat(newEuler);
                            Quaternion targetQ = EulerDegToQuat(snapped);
                            rotDelta = Quaternion.Normalize(targetQ * Quaternion.Inverse(prevQ));
                            newEuler = snapped;
                            rotChanged = true;
                        }
                    }
                    else
                    {
                        rotDelta = dq;
                        newEuler = QuatToEulerDeg(_dragAccumQuat);
                        rotChanged = true;
                    }
                }
            }
        }
        else
        {
            _sphereDragging = false;
            _dragAxis = -1;
        }

        int highlightAxis = _sphereDragging ? _dragAxis : (sphereHov ? hoveredAxis : _lockedAxis);

        // Draw dark shaded sphere body
        dl.AddCircleFilled(center, sphereR, U32(0.09f, 0.10f, 0.12f, 0.98f), 48);
        dl.AddCircleFilled(center - new Vector2(sphereR * 0.14f, sphereR * 0.14f), sphereR * 0.72f, U32(0.18f, 0.19f, 0.22f, 0.35f), 36);

        // Draw X (Red), Y (Green), Z (Blue) 3D great-circle rings matched 1:1 to Viewport ImGuizmo!
        DrawAxisRing(dl, center, sphereR, cR, cU, cF, hasCamera, 0, new Vector3(0.95f, 0.22f, 0.22f), highlightAxis);
        DrawAxisRing(dl, center, sphereR, cR, cU, cF, hasCamera, 1, new Vector3(0.16f, 0.90f, 0.28f), highlightAxis);
        DrawAxisRing(dl, center, sphereR, cR, cU, cF, hasCamera, 2, new Vector3(0.24f, 0.50f, 1.00f), highlightAxis);

        // Live light aim-direction needle (matches viewport light direction arrow!)
        if (aimDirWorld.HasValue && aimDirWorld.Value.LengthSquared() > 1e-6f)
        {
            Vector3 aimWorld = Vector3.Normalize(aimDirWorld.Value);
            if (rotChanged)
                aimWorld = Vector3.Transform(aimWorld, rotDelta);
            Vector3 pAim = WorldToCameraSpace(aimWorld, cR, cU, cF, hasCamera);
            Vector2 tip = center + new Vector2(pAim.X, -pAim.Y) * (sphereR * 0.80f);
            bool front = pAim.Z >= 0f;
            dl.AddLine(center, tip, U32(1.00f, 0.84f, 0.38f, front ? 0.92f : 0.42f), front ? 2.2f : 1.4f);
            dl.AddCircleFilled(tip, front ? 3.4f : 2.5f, U32(1.00f, 0.90f, 0.52f, front ? 1.00f : 0.50f), 14);
            dl.AddCircleFilled(center, 2.4f, U32(1.00f, 0.84f, 0.38f, 0.95f), 12);
        }

        // Crisp white outer trackball ring
        bool rimHi = highlightAxis == 3;
        dl.AddCircle(center, sphereR, U32(0.96f, 0.97f, 1.00f, rimHi ? 1.00f : (sphereHov || _sphereDragging ? 0.92f : 0.78f)), 48, rimHi ? 3.2f : 2.0f);

        // Bottom-left live axis indicator badge
        string axisBadge = highlightAxis switch
        {
            0 => "Axis: X (Pitch)",
            1 => "Axis: Y (Yaw)",
            2 => "Axis: Z (Roll)",
            3 => "Axis: View Roll",
            _ => "Free 3D Orbit",
        };
        if (IsSnap45Active)
            axisBadge += " • 45°";
        Vector4 axisBadgeCol = highlightAxis switch
        {
            0 => new(1.00f, 0.36f, 0.32f, 1f),
            1 => new(0.28f, 0.96f, 0.42f, 1f),
            2 => new(0.36f, 0.62f, 1.00f, 1f),
            3 => new(1.00f, 1.00f, 1.00f, 1f),
            _ => new(0.62f, 0.66f, 0.74f, 0.85f),
        };
        dl.AddText(new Vector2(boxMin.X + 8f, boxMax.Y - 19f), ImGui.ColorConvertFloat4ToU32(axisBadgeCol), axisBadge);

        if (sphereHov && !_sphereDragging)
            ImGui.SetTooltip("3D Rotation Trackball\nHover & drag Red (X), Green (Y), or Blue (Z) ring for single-axis rotation!\nDrag open area: Free Orbit | Right-Click: Reset Rotation");

        // Advance cursor cleanly below the sphere panel
        ImGui.SetCursorScreenPos(new Vector2(boxMin.X, boxMax.Y + 5f));

        // ====================================================================
        //  2. COLOR-CODED 3-ROW TRANSFORM INPUTS + RIGHT-SIDE MODE BUTTONS
        // ====================================================================
        const float btnW = 28f;
        const float rowH = 24f;
        const float colGap = 5f;
        float inputW = MathF.Max(52f, MathF.Floor((availW - btnW - colGap * 3f) / 3f));

        Vector4 redBdr   = new(0.86f, 0.28f, 0.24f, 0.92f);
        Vector4 greenBdr = new(0.26f, 0.78f, 0.24f, 0.92f);
        Vector4 blueBdr  = new(0.22f, 0.48f, 0.96f, 0.92f);

        // --- ROW 1: POSITION (X, Y, Z) + MOVE BUTTON ---
        Vector3 pEdit = position;
        bool pChanged = false;
        pChanged |= DrawColoredDragFloat("##px", ref pEdit.X, 0.015f, -5000f, 5000f, "%.3f", inputW, redBdr, "Position X (m)", ref beginUndo, ref _numDragActive);
        ImGui.SameLine(0, colGap);
        pChanged |= DrawColoredDragFloat("##py", ref pEdit.Y, 0.015f, -5000f, 5000f, "%.3f", inputW, greenBdr, "Position Y (m)", ref beginUndo, ref _numDragActive);
        ImGui.SameLine(0, colGap);
        pChanged |= DrawColoredDragFloat("##pz", ref pEdit.Z, 0.015f, -5000f, 5000f, "%.3f", inputW, blueBdr, "Position Z (m)", ref beginUndo, ref _numDragActive);
        if (pChanged)
            posDelta = pEdit - position;

        ImGui.SameLine(0, colGap);
        if (StudioIconButtons.DrawGizmoOpButton("##tw_move", 0, activeGizmoOp == 0, new Vector2(btnW, rowH),
            "Activate Viewport Move Gizmo"))
            reqOp = 0;

        // --- ROW 2: ROTATION (X, Y, Z deg) + ROTATE BUTTON ---
        Vector3 rEdit = newEuler;
        bool rBoxChanged = false;
        bool rResetClick = false;
        bool rxCh = DrawColoredDragFloat("##rx", ref rEdit.X, 0.5f, -360f, 360f, "%.2f", inputW, redBdr, "Rotation X / Pitch (°)\nRight-Click to reset rotation.", ref beginUndo, ref _numDragActive, ref rResetClick);
        ImGui.SameLine(0, colGap);
        bool ryCh = DrawColoredDragFloat("##ry", ref rEdit.Y, 0.5f, -360f, 360f, "%.2f", inputW, greenBdr, "Rotation Y / Yaw (°)\nRight-Click to reset rotation.", ref beginUndo, ref _numDragActive, ref rResetClick);
        ImGui.SameLine(0, colGap);
        bool rzCh = DrawColoredDragFloat("##rz", ref rEdit.Z, 0.5f, -360f, 360f, "%.2f", inputW, blueBdr, "Rotation Z / Roll (°)\nRight-Click to reset rotation.", ref beginUndo, ref _numDragActive, ref rResetClick);
        rBoxChanged = rxCh || ryCh || rzCh;
        if (rResetClick)
        {
            beginUndo = true;
            resetRot = true;
        }
        else if (rBoxChanged)
        {
            Vector3 targetEuler = rEdit;
            if (IsSnap45Active && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
            {
                if (!_numSnapInitialized)
                {
                    _numSnapAccumEuler = newEuler;
                    _numSnapInitialized = true;
                }
                if (rxCh) _numSnapAccumEuler.X += (rEdit.X - newEuler.X);
                if (ryCh) _numSnapAccumEuler.Y += (rEdit.Y - newEuler.Y);
                if (rzCh) _numSnapAccumEuler.Z += (rEdit.Z - newEuler.Z);

                targetEuler = new Vector3(
                    rxCh ? SnapAngle45(_numSnapAccumEuler.X) : newEuler.X,
                    ryCh ? SnapAngle45(_numSnapAccumEuler.Y) : newEuler.Y,
                    rzCh ? SnapAngle45(_numSnapAccumEuler.Z) : newEuler.Z);
            }

            if ((targetEuler - newEuler).LengthSquared() > 1e-6f)
            {
                Quaternion oldQ = EulerDegToQuat(newEuler);
                Quaternion newQ = EulerDegToQuat(targetEuler);
                rotDelta = Quaternion.Normalize(newQ * Quaternion.Inverse(oldQ));
                newEuler = targetEuler;
                rotChanged = true;
            }
        }

        ImGui.SameLine(0, colGap);
        if (StudioIconButtons.DrawGizmoOpButton("##tw_rot", 1, activeGizmoOp == 1, new Vector2(btnW, rowH),
            "Activate Viewport Rotate Gizmo"))
            reqOp = 1;

        // --- ROW 3: SCALE (X, Y, Z) + SCALE BUTTON ---
        Vector3 sEdit = scale;
        bool sBoxChanged = false;
        bool sResetClick = false;
        sBoxChanged |= DrawColoredDragFloat("##sx", ref sEdit.X, 0.01f, 0.05f, 10f, "%.3f", inputW, redBdr, "Scale X\nRight-Click to reset scale to 1.0.", ref beginUndo, ref _numDragActive, ref sResetClick);
        ImGui.SameLine(0, colGap);
        sBoxChanged |= DrawColoredDragFloat("##sy", ref sEdit.Y, 0.01f, 0.05f, 10f, "%.3f", inputW, greenBdr, "Scale Y\nRight-Click to reset scale to 1.0.", ref beginUndo, ref _numDragActive, ref sResetClick);
        ImGui.SameLine(0, colGap);
        sBoxChanged |= DrawColoredDragFloat("##sz", ref sEdit.Z, 0.01f, 0.05f, 10f, "%.3f", inputW, blueBdr, "Scale Z\nRight-Click to reset scale to 1.0.", ref beginUndo, ref _numDragActive, ref sResetClick);
        if (sResetClick)
        {
            beginUndo = true;
            resetScale = true;
        }
        else if (sBoxChanged)
        {
            sEdit = new Vector3(Math.Clamp(sEdit.X, 0.05f, 10f), Math.Clamp(sEdit.Y, 0.05f, 10f), Math.Clamp(sEdit.Z, 0.05f, 10f));
            scaleRatio = new Vector3(
                sEdit.X / MathF.Max(scale.X, 0.01f),
                sEdit.Y / MathF.Max(scale.Y, 0.01f),
                sEdit.Z / MathF.Max(scale.Z, 0.01f));
            newScale = sEdit;
            scaleChanged = true;
        }

        ImGui.SameLine(0, colGap);
        if (StudioIconButtons.DrawGizmoOpButton("##tw_scl", 2, activeGizmoOp == 2, new Vector2(btnW, rowH),
            "Activate Viewport Scale Gizmo"))
            reqOp = 2;

        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            _numDragActive = false;
            _numSnapInitialized = false;
        }

        ImGui.PopID();

        return new TransformResult
        {
            BeginUndo = beginUndo,
            PositionDelta = posDelta,
            RotationDelta = rotDelta,
            NewEulerDeg = newEuler,
            RotationChanged = rotChanged,
            ScaleRatio = scaleRatio,
            NewScale = newScale,
            ScaleChanged = scaleChanged,
            ResetRotation = resetRot,
            ResetScale = resetScale,
            RequestedGizmoOp = reqOp,
        };
    }

    private static Vector3 WorldToCameraSpace(
        Vector3 w, Vector3 camRight, Vector3 camUp, Vector3 camForward, bool hasCamera)
    {
        if (!hasCamera)
            return Vector3.Transform(w, ViewTilt);
        // Exact match to ImGuizmo's view matrix: +X = CamRight, +Y = CamUp, +Z = -CamForward (facing camera)
        return new Vector3(
            Vector3.Dot(w, camRight),
            Vector3.Dot(w, camUp),
            Vector3.Dot(w, -camForward));
    }

    private static bool HitTestSphereRing(
        Vector2 mouse, Vector2 center, float radius,
        Vector3 camRight, Vector3 camUp, Vector3 camForward, bool hasCamera,
        int axis, out float bestDist, out Vector2 bestTangent)
    {
        bestDist = 1e6f;
        bestTangent = Vector2.UnitX;
        const int segs = 48;
        Vector3 prev3 = Vector3.Zero;
        bool any = false;

        for (int i = 0; i <= segs; i++)
        {
            float a = (i / (float)segs) * MathF.PI * 2f;
            Vector3 local = RingPoint3D(axis, a);
            Vector3 p = WorldToCameraSpace(local, camRight, camUp, camForward, hasCamera);
            if (i > 0 && (prev3.Z + p.Z) >= -0.15f)
            {
                Vector2 s0 = center + new Vector2(prev3.X, -prev3.Y) * radius;
                Vector2 s1 = center + new Vector2(p.X, -p.Y) * radius;
                float d = DistPointToSeg2D(mouse, s0, s1);
                if (d < bestDist)
                {
                    bestDist = d;
                    Vector2 tang = s1 - s0;
                    if (tang.LengthSquared() > 1e-5f)
                        bestTangent = Vector2.Normalize(tang);
                    any = true;
                }
            }
            prev3 = p;
        }
        return any;
    }

    private static float DistPointToSeg2D(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float len2 = ab.LengthSquared();
        float t = len2 > 1e-6f ? Math.Clamp(Vector2.Dot(p - a, ab) / len2, 0f, 1f) : 0f;
        return Vector2.Distance(p, a + ab * t);
    }

    private static Vector3 RingPoint3D(int axis, float a)
    {
        float ca = MathF.Cos(a);
        float sa = MathF.Sin(a);
        // Right-handed positive-angle parameterization so increasing angle matches right-hand rule around +axis!
        return axis switch
        {
            0 => new Vector3(0f, ca, sa),   // +X rotation moves +Y -> +Z
            1 => new Vector3(sa, 0f, ca),   // +Y rotation moves +Z -> +X
            _ => new Vector3(ca, sa, 0f),   // +Z rotation moves +X -> +Y
        };
    }

    private static void DrawAxisRing(
        ImDrawListPtr dl, Vector2 center, float radius,
        Vector3 camRight, Vector3 camUp, Vector3 camForward, bool hasCamera,
        int axis, Vector3 rgb, int highlightAxis)
    {
        bool isHi   = highlightAxis == axis;
        bool dimOth = highlightAxis >= 0 && highlightAxis <= 2 && !isHi;

        float frontAlpha = isHi ? 1.00f : (dimOth ? 0.35f : 0.92f);
        float backAlpha  = isHi ? 0.32f : (dimOth ? 0.10f : 0.20f);
        float frontThick = isHi ? 3.5f  : (dimOth ? 1.4f  : 2.1f);
        float backThick  = isHi ? 1.6f  : 1.1f;

        Vector3 hiRgb = isHi ? Vector3.Lerp(rgb, Vector3.One, 0.28f) : rgb;
        uint frontCol = U32(hiRgb.X, hiRgb.Y, hiRgb.Z, frontAlpha);
        uint backCol  = U32(rgb.X, rgb.Y, rgb.Z, backAlpha);
        uint glowCol  = U32(hiRgb.X, hiRgb.Y, hiRgb.Z, 0.26f);

        const int segs = 48;
        Vector3 prev3 = Vector3.Zero;
        for (int i = 0; i <= segs; i++)
        {
            float a = (i / (float)segs) * MathF.PI * 2f;
            Vector3 p = WorldToCameraSpace(RingPoint3D(axis, a), camRight, camUp, camForward, hasCamera);
            if (i > 0)
            {
                Vector2 s0 = center + new Vector2(prev3.X, -prev3.Y) * radius;
                Vector2 s1 = center + new Vector2(p.X, -p.Y) * radius;
                bool isFront = (prev3.Z + p.Z) >= 0f;
                if (isFront && isHi)
                    dl.AddLine(s0, s1, glowCol, frontThick + 3.5f);
                dl.AddLine(s0, s1, isFront ? frontCol : backCol, isFront ? frontThick : backThick);
            }
            prev3 = p;
        }
    }

    private static bool DrawColoredDragFloat(
        string id, ref float val, float speed, float min, float max, string fmt, float width,
        Vector4 borderCol, string tooltip, ref bool beginUndo, ref bool numDragActive)
    {
        bool dummy = false;
        return DrawColoredDragFloat(id, ref val, speed, min, max, fmt, width, borderCol, tooltip, ref beginUndo, ref numDragActive, ref dummy);
    }

    private static bool DrawColoredDragFloat(
        string id, ref float val, float speed, float min, float max, string fmt, float width,
        Vector4 borderCol, string tooltip, ref bool beginUndo, ref bool numDragActive, ref bool rightClicked)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 1.35f);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 4.0f);
        ImGui.PushStyleColor(ImGuiCol.Border, borderCol);
        ImGui.PushStyleColor(ImGuiCol.FrameBg, new Vector4(0.13f, 0.14f, 0.17f, 0.96f));
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, new Vector4(0.19f, 0.20f, 0.25f, 1.00f));
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, new Vector4(0.22f, 0.24f, 0.30f, 1.00f));

        ImGui.SetNextItemWidth(width);
        bool changed = ImGui.DragFloat(id, ref val, speed, min, max, fmt);

        if (ImGui.IsItemActivated() && !numDragActive)
        {
            beginUndo = true;
            numDragActive = true;
        }
        if (ImGui.IsItemHovered())
        {
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Right))
                rightClicked = true;
            if (!ImGui.IsItemActive())
                ImGui.SetTooltip(tooltip);
        }

        ImGui.PopStyleColor(4);
        ImGui.PopStyleVar(2);
        return changed;
    }

    public static Quaternion EulerDegToQuat(Vector3 deg)
    {
        const float d2r = MathF.PI / 180f;
        return Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(deg.Y * d2r, deg.X * d2r, deg.Z * d2r));
    }

    public static Vector3 QuatToEulerDeg(Quaternion q)
    {
        q = Quaternion.Normalize(q);
        Matrix4x4 m = Matrix4x4.CreateFromQuaternion(q);
        float sinp = Math.Clamp(-m.M32, -1f, 1f);
        float pitch = MathF.Asin(sinp);
        float yaw, roll;
        if (MathF.Abs(sinp) < 0.9999f)
        {
            yaw  = MathF.Atan2(m.M31, m.M33);
            roll = MathF.Atan2(m.M12, m.M22);
        }
        else
        {
            // Gimbal-lock safe extraction at ±90° pitch
            roll = 0f;
            yaw  = MathF.Atan2(-m.M13, m.M11);
        }
        const float r2d = 180f / MathF.PI;
        return new Vector3(CleanZero(pitch * r2d), CleanZero(yaw * r2d), CleanZero(roll * r2d));
    }

    public static float SnapAngle45(float deg)
    {
        float snapped = MathF.Round(deg / 45f) * 45f;
        // Normalize -180 to +180 cleanly and avoid -0.00
        if (snapped <= -180f) snapped += 360f;
        if (snapped > 180f) snapped -= 360f;
        return CleanZero(snapped);
    }

    public static Vector3 SnapChangedAxes45(Vector3 startEuler, Vector3 rawEuler)
    {
        return new Vector3(
            AngleDeltaDeg(startEuler.X, rawEuler.X) > 0.5f ? SnapAngle45(rawEuler.X) : startEuler.X,
            AngleDeltaDeg(startEuler.Y, rawEuler.Y) > 0.5f ? SnapAngle45(rawEuler.Y) : startEuler.Y,
            AngleDeltaDeg(startEuler.Z, rawEuler.Z) > 0.5f ? SnapAngle45(rawEuler.Z) : startEuler.Z);
    }

    private static float AngleDeltaDeg(float a, float b)
    {
        float d = MathF.Abs(b - a) % 360f;
        return d > 180f ? 360f - d : d;
    }

    private static float CleanZero(float v) => MathF.Abs(v) < 0.005f ? 0f : v;

    private static Vector3 NormalizeSafe(Vector3 v, Vector3 fallback)
    {
        float len2 = v.LengthSquared();
        return len2 > 1e-6f ? v / MathF.Sqrt(len2) : fallback;
    }

    private static uint U32(float r, float g, float b, float a) =>
        ImGui.ColorConvertFloat4ToU32(new Vector4(r, g, b, a));
}
