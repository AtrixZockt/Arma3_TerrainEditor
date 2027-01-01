using System.Numerics;
using Avalonia;
using Avalonia.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Rivers;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>What of a river is under the mouse.</summary>
internal enum RiverPart { None, Point, Line, Water }

/// <summary>The tool for rivers: setting points, dragging them, the width with Shift, and how far the sea comes up.</summary>
public sealed partial class TerrainViewport
{
    private bool riverMoved, riverAdded, riverWidens;
    private River? riverBefore;

    /// <summary>What the overlay of the rivers shows changed: a line, the mouse, or the mode.</summary>
    public event Action? RiversMoved;
    private void OnRiversMoved() => RiversMoved?.Invoke();

    /// <summary>What is under the mouse, and which point.</summary>
    internal (RiverPart Part, int Point) RiverHot { get; private set; } = (RiverPart.None, -1);

    /// <summary>Where the next point would go; null while the mouse is elsewhere.</summary>
    internal Vector2? RiverPointer => Session is { IsRiver: true, DrawsRiver: true, CursorGround: { } g } && pointerInside && !looking ? new Vector2(g.X, g.Z) : null;

    private void SubscribeRivers(EditorSession s)
    {
        s.RiversChanged += OnRiversMoved;
        s.RiverLineChanged += OnRiversMoved;
    }

    private void UnsubscribeRivers(EditorSession s)
    {
        s.RiversChanged -= OnRiversMoved;
        s.RiverLineChanged -= OnRiversMoved;
    }

    private void RiverPressed(EditorSession s, Point at, KeyModifiers modifiers, int clicks)
    {
        UpdateCursor(at);
        UpdateRiverHot(at);
        if (s.DrawsRiver)
        {
            leftDown = false; // letting go of the button is not a click on what was just dug
            if (s.CursorGround is not { } g || EditWorld is not { } world) return;
            if (clicks == 2 && s.RiverDrawing.Count >= 2 && OnScreen(s.RiverDrawing[^1], world.Heights) is { } last && Point.Distance(last, at) <= CornerReach) s.FinishRiver();
            else s.AddRiverPoint(new Vector2(g.X, g.Z));
            UpdateRiverHot(at);
            return;
        }
        if (RiverHot.Part == RiverPart.None) return;
        (riverMoved, riverAdded, riverWidens, riverBefore) = (false, false, false, s.SelectedRiver);
        dragKind = DragKind.River;
        switch (RiverHot.Part)
        {
            case RiverPart.Point:
                s.SelectRiverPoint(RiverHot.Point);
                riverWidens = modifiers.HasFlag(KeyModifiers.Shift);
                break;
            case RiverPart.Line when s.CursorGround is { } g:
                s.InsertRiverPoint(new Vector2(g.X, g.Z));
                riverAdded = true;
                break;
        }
    }

    private void RiverMovedTo(EditorSession s, Point at)
    {
        if (dragKind == DragKind.River)
        {
            // A click that only picks a point must not move it.
            if (!riverMoved && Point.Distance(at, pressPoint) < 3) return;
            riverMoved = true;
            if (s.CursorGround is not { } g) return;
            var to = new Vector2(g.X, g.Z);
            if (RiverHot.Part == RiverPart.Water) s.MoveWaterEnd(to);
            else if (riverWidens) s.WidenRiver(to);
            else s.MoveRiverPoint(to);
            return;
        }
        UpdateRiverHot(at);
        if (s.DrawsRiver) OnRiversMoved(); // the line to the mouse
    }

    private void EndRiver(bool cancel)
    {
        dragKind = DragKind.None;
        if (Session is not { } s) return;
        if (cancel) { if (riverBefore is { } was) s.CancelRiverLine(was); }
        else if (riverAdded) s.EndRiverLine(Tr("Add point"));
        else if (riverMoved) s.EndRiverLine(RiverHot.Part == RiverPart.Water ? Tr("How far the sea comes up") : riverWidens ? Tr("Width of the river") : Tr("Move point"));
    }

    /// <summary>A click beside the line: the river there is worked on, or none.</summary>
    private void PickRiver(EditorSession s)
    {
        if (!s.DrawsRiver) s.SelectRiver(s.CursorGround is { } g ? s.RiverAt(new Vector2(g.X, g.Z))?.Id ?? 0 : 0);
    }

    private (RiverPart, int) RiverHit(Point at)
    {
        if (Session is not { DrawsRiver: false, SelectedRiver: { Points: { Length: > 1 } points } river } s || EditWorld is not { } world) return (RiverPart.None, -1);
        int point = -1;
        double best = CornerReach;
        for (int i = 0; i < points.Length; i++)
            if (OnScreen(points[i], world.Heights) is { } p && Point.Distance(p, at) is var d && d <= best) (point, best) = (i, d);
        // The handle of the water wins only where it is nearer: it may lie on a point.
        if (s.SelectedBed is { Wet: > 0 } bed && OnScreen(bed.WaterEnd, world.Heights) is { } end && Point.Distance(end, at) is var w && w <= CornerReach && (point < 0 || w < best)) return (RiverPart.Water, -1);
        if (point >= 0) return (RiverPart.Point, point);
        Point? last = null;
        foreach (var p in river.Way.At.Where((_, i) => i % 3 == 0).Append(river.Way.At[^1]))
        {
            var now = OnScreen(p, world.Heights);
            if (last is { } a && now is { } b && Distance(at, a, b) <= EdgeReach) return (RiverPart.Line, -1);
            last = now;
        }
        return (RiverPart.None, -1);
    }

    private void UpdateRiverHot(Point at)
    {
        var hot = RiverHit(at);
        Cursor = hot.Item1 != RiverPart.None ? HandCursor : Cursor.Default;
        if (hot == RiverHot) return;
        RiverHot = hot;
        OnRiversMoved();
    }

    /// <summary>Keys of the tool; the others are those of its mode.</summary>
    private bool RiverKey(EditorSession s, KeyEventArgs e)
    {
        if (looking || dragKind != DragKind.None || e.KeyModifiers != KeyModifiers.None) return false;
        switch (e.Key)
        {
            case Key.Enter: s.RiverEnter(); return true;
            case Key.Delete: s.RiverDelete(); return true;
            case Key.Back when s.DrawsRiver: s.RemoveLastRiverPoint(); return true;
            default: return false;
        }
    }
}
