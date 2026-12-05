using System.Numerics;

namespace HelestheticStudio;

public sealed class StageHistory
{
    private const int MaxDepth = 40;
    private readonly List<Snapshot> _undo = [];
    private readonly List<Snapshot> _redo = [];

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    private sealed class Snapshot
    {
        public bool Enabled;
        public bool GposeOnly;
        public int DebugView;
        public int SelectedPropIndex;
        public List<StageProp> Props = [];
    }

    private static Snapshot Capture(StageState s) => new()
    {
        Enabled = s.Enabled,
        GposeOnly = s.GposeOnly,
        DebugView = s.DebugView,
        SelectedPropIndex = s.SelectedPropIndex,
        Props = s.Props.Select(p => p.Clone()).ToList(),
    };

    private static void Restore(StageState s, Snapshot snap)
    {
        s.Enabled = snap.Enabled;
        s.GposeOnly = snap.GposeOnly;
        s.DebugView = snap.DebugView;
        s.Props.Clear();
        foreach (var p in snap.Props)
            s.Props.Add(p.Clone());
        s.SelectSingleProp(Math.Clamp(snap.SelectedPropIndex, -1, s.Props.Count - 1));
    }

    public void PushUndo(StageState s)
    {
        _undo.Add(Capture(s));
        if (_undo.Count > MaxDepth)
            _undo.RemoveAt(0);
        _redo.Clear();
    }

    public void Undo(StageState s)
    {
        if (_undo.Count == 0) return;
        _redo.Add(Capture(s));
        var snap = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        Restore(s, snap);
    }

    public void Redo(StageState s)
    {
        if (_redo.Count == 0) return;
        _undo.Add(Capture(s));
        var snap = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        Restore(s, snap);
    }
}
