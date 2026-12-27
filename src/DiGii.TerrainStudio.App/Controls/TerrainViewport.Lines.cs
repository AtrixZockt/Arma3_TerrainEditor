using System.Numerics;
using Avalonia;
using Avalonia.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Lines;
using DiGii.TerrainStudio.Roads;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>What of the lines is under the mouse: a point or an opening of the line worked on, or a line somewhere along it.</summary>
/// <param name="Point">A point of the line worked on; -1 for none.</param>
/// <param name="Gap">An opening of the line worked on; -1 for none.</param>
/// <param name="Line">The id of the line; 0 for none.</param>
/// <param name="At">Where on it.</param>
internal readonly record struct LineSpot(int Point, int Gap, int Line, Vector2 At)
{
    public static readonly LineSpot None = new(-1, -1, 0, default);
}

/// <summary>The line tool in the scene and on the map: setting points, dragging points and gates, adding points, picking lines, dragging along a road.</summary>
public sealed partial class TerrainViewport
{
    private bool lineMoved, linePointAdded;

    /// <summary>What the line overlay shows changed: a line, the mouse, or the camera.</summary>
    public event Action? LinesMoved;

    internal LineSpot LineHot { get; private set; } = LineSpot.None;

    /// <summary>A click now would close the line being drawn.</summary>
    internal bool ClosesLine { get; private set; }

    /// <summary>Shift: points go where the mouse is, not where whole pieces reach.</summary>
    internal bool LineFree { get; private set; }

    private bool lineOtherSide;

    /// <summary>Where the mouse is on the ground while lines are worked on; null while it is elsewhere.</summary>
    internal Vector2? LinePointer => Session is { IsLine: true, CursorGround: { } g } && pointerInside && !looking && !(panning && !IsMap) ? new Vector2(g.X, g.Z) : null;

    private void SubscribeLines(EditorSession s)
    {
        s.LinesChanged += OnLinesMoved;
        s.LineOutlineChanged += OnLinesMoved;
    }

    private void UnsubscribeLines(EditorSession s)
    {
        s.LinesChanged -= OnLinesMoved;
        s.LineOutlineChanged -= OnLinesMoved;
    }

    private void OnLinesMoved() => LinesMoved?.Invoke();

    private LineSpot LineHit(EditorSession s, Point at)
    {
        if (EditWorld is not { } world || s.LineMode != LineMode.Edit || s.CursorGround is not { } g) return LineSpot.None;
        var ground = new Vector2(g.X, g.Z);
        float reach = LineReach * Scale(ground);
        if (s.SelectedLine is { Way.Length: > 1 } line)
        {
            var (found, gap, best) = (-1, -1, CornerReach);
            var handles = line.Handles;
            for (int i = 0; i < handles.Length; i++)
                if (OnScreen(handles[i], world.Heights) is { } p && Point.Distance(p, at) is var d && d <= best) (found, best) = (i, d);
            if (found < 0)
                for (int i = 0; i < line.Gaps.Count; i++)
                    if (OnScreen(ObjectLine.On(line.Way, line.Gaps[i].At), world.Heights) is { } p && Point.Distance(p, at) is var d && d <= best) (gap, best) = (i, d);
            if (found >= 0) return new(found, -1, line.Id, handles[found]);
            if (gap >= 0) return new(-1, gap, line.Id, ObjectLine.On(line.Way, line.Gaps[gap].At));
            var (on, distance, _) = RoadLines.Nearest(line.Way, ground);
            if (distance <= reach) return new(-1, -1, line.Id, on);
        }
        // Walls are thin and wires hang above their line: a few metres beside it count from close by.
        return s.LineNear(ground, MathF.Max(reach, 1.5f)) is var (other, place) ? new(-1, -1, other.Id, place) : LineSpot.None;
    }

    private void UpdateLineHot(EditorSession s, Point at)
    {
        var hot = LineHit(s, at);
        bool closes = s.CanCloseLine && EditWorld is { } world && OnScreen(s.LineDrawing[0], world.Heights) is { } first && Point.Distance(first, at) <= CornerReach + 2;
        Cursor = hot != LineSpot.None || closes ? HandCursor : Cursor.Default;
        if (hot == LineHot && closes == ClosesLine) return;
        (LineHot, ClosesLine) = (hot, closes);
        OnLinesMoved();
    }

    private void LinePressed(EditorSession s, Point at, KeyModifiers modifiers, int clicks)
    {
        SetLineKeys(modifiers);
        UpdateCursor(at);
        UpdateLineHot(s, at);
        (lineMoved, linePointAdded) = (false, false);
        if (s.CursorGround is not { } g) return;
        var ground = new Vector2(g.X, g.Z);
        switch (s.LineMode)
        {
            case LineMode.Draw:
                if (ClosesLine || clicks == 2 && s.LineDrawing.Count >= 2) s.FinishLine(closed: ClosesLine);
                else s.AddLinePoint(ground, LineFree);
                break;
            case LineMode.AlongRoad:
                if (s.BeginAlong(ground, JoinReach * Scale(ground))) dragKind = DragKind.Along;
                break;
            default:
                if (s.SelectedLine is not { } line || LineHot.Line != line.Id) break; // released, the click picks another
                if (LineHot.Point >= 0 || LineHot.Gap >= 0) s.SelectLine(line.Id, LineHot.Point, LineHot.Gap);
                else if (!(linePointAdded = s.InsertLinePoint(LineHot.At))) break;
                dragKind = DragKind.LinePoint;
                break;
        }
        if (dragKind == DragKind.None) UpdateLineHot(s, at);
    }

    /// <summary>Shift and Ctrl as they are held now.</summary>
    private void SetLineKeys(KeyModifiers m) => (LineFree, lineOtherSide) = (m.HasFlag(KeyModifiers.Shift), m.HasFlag(KeyModifiers.Control));

    private void LineMovedTo(EditorSession s, Point at)
    {
        if (dragKind == DragKind.LinePoint)
        {
            // A click that only picks the point must not move it.
            if (!lineMoved && Point.Distance(at, pressPoint) < 3) return;
            lineMoved = true;
            if (s.CursorGround is not { } g) return;
            if (s.SelectedGap >= 0) s.MoveGap(new Vector2(g.X, g.Z), LineFree);
            else s.MoveLinePoint(new Vector2(g.X, g.Z), LineFree);
            return;
        }
        if (dragKind == DragKind.Along)
        {
            if (s.CursorGround is { } g) s.MoveAlong(new Vector2(g.X, g.Z), lineOtherSide);
            return;
        }
        UpdateLineHot(s, at);
        if (s.LineMode == LineMode.Draw) OnLinesMoved(); // the line to the mouse
    }

    /// <summary>Shift and Ctrl change what is being dragged or drawn at once, without the mouse having to move.</summary>
    private void LineKeysChanged(EditorSession s, Key key, bool down)
    {
        if (key is Key.LeftShift or Key.RightShift) LineFree = down;
        else if (key is Key.LeftCtrl or Key.RightCtrl) lineOtherSide = down;
        else return;
        if (!looking && !panning) LineMovedTo(s, lastPointer);
    }

    private void EndLinePoint(bool cancel)
    {
        dragKind = DragKind.None;
        if (Session is not { } s) return;
        if (cancel) s.CancelLineOutline();
        else if (linePointAdded) s.EndLineOutline(Tr("Add point"));
        else if (lineMoved) s.EndLineOutline(s.SelectedGap >= 0 ? Tr("Move opening") : Tr("Move point"));
    }

    private void EndAlongRoad(bool cancel)
    {
        dragKind = DragKind.None;
        Session?.EndAlong(cancel);
    }

    /// <summary>A click beside the points and the line: the line there is worked on, or none.</summary>
    private void PickLine(EditorSession s)
    {
        if (s.LineMode == LineMode.Edit) s.SelectLine(LineHot.Line);
    }

    /// <summary>Keys of the line tool; true when it was one.</summary>
    private bool LineKey(EditorSession s, KeyEventArgs e)
    {
        if (looking || dragKind != DragKind.None || e.KeyModifiers != KeyModifiers.None) return false;
        switch (e.Key)
        {
            case Key.Enter: s.LineEnter(); return true;
            case Key.Delete: s.LineDelete(); return true;
            case Key.Back: s.LineBackspace(); return true;
            default: return false;
        }
    }
}
