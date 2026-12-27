using System.Numerics;
using Avalonia;
using Avalonia.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>The zone tool in the scene: setting corners, dragging them, adding one on an edge, picking a zone.</summary>
public sealed partial class TerrainViewport
{
    private const double CornerReach = 9, EdgeReach = 7; // pixels

    private bool cornerMoved, cornerAdded;

    /// <summary>What the zone overlay shows changed: the outline, the mouse, or the camera.</summary>
    public event Action? ZonesMoved;

    /// <summary>The corner under the mouse, or the edge (named by the corner it starts at); -1 for none.</summary>
    internal (int Corner, int Edge) ZoneHot { get; private set; } = (-1, -1);

    /// <summary>The mouse is where a click closes the outline being drawn.</summary>
    internal bool ClosesZone { get; private set; }

    /// <summary>Where the next corner would go; null while the mouse is elsewhere.</summary>
    internal Vector2? ZonePointer => Session is { IsZone: true, CursorGround: { } g } && pointerInside && !looking ? new Vector2(g.X, g.Z) : null;

    private void OnZonesMoved() => ZonesMoved?.Invoke();

    /// <summary>A place on the map in this control's pixels, on the ground there; null behind the camera.</summary>
    /// <param name="level">A height over the sea to use instead of the ground's.</param>
    internal Point? OnScreen(Vector2 p, HeightField heights, float? level = null) =>
        camera.WorldToScreen(new Vector3(p.X, level ?? heights.Sample(p.X, p.Y) + 0.25f, p.Y), (float)Bounds.Width, (float)Bounds.Height) is { } s ? new Point(s.X, s.Y) : null;

    /// <summary>An edge as it lies on the ground, in steps short enough to follow hills.</summary>
    internal IEnumerable<Point?> EdgeOnScreen(Vector2 a, Vector2 b, HeightField heights)
    {
        int steps = Math.Clamp((int)MathF.Ceiling(Vector2.Distance(a, b) / 12), 1, 80);
        for (int i = 0; i <= steps; i++) yield return OnScreen(Vector2.Lerp(a, b, i / (float)steps), heights);
    }

    /// <summary>The corner of the zone worked on under a pointer, else the edge.</summary>
    private (int Corner, int Edge) ZoneHit(Point at)
    {
        return Session is { ZoneMode: ZoneMode.Edit, SelectedZone.Points: { } points } ? OutlineHit(points, at) : (-1, -1);
    }

    /// <summary>The corner of an outline under a pointer, else the edge.</summary>
    private (int Corner, int Edge) OutlineHit(Vector2[] points, Point at)
    {
        if (EditWorld is not { } world) return (-1, -1);
        int corner = -1, edge = -1;
        double best = CornerReach;
        for (int i = 0; i < points.Length; i++)
            if (OnScreen(points[i], world.Heights) is { } p && Point.Distance(p, at) is var d && d <= best) (corner, best) = (i, d);
        if (corner >= 0) return (corner, -1);
        best = EdgeReach;
        for (int i = 0; i < points.Length; i++)
        {
            Point? last = null;
            foreach (var p in EdgeOnScreen(points[i], points[(i + 1) % points.Length], world.Heights))
            {
                if (last is { } a && p is { } b && Distance(at, a, b) is var d && d <= best) (edge, best) = (i, d);
                last = p;
            }
        }
        return (-1, edge);
    }

    private static double Distance(Point p, Point a, Point b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, length = dx * dx + dy * dy;
        double t = length > 0 ? Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / length, 0, 1) : 0;
        return Point.Distance(p, new Point(a.X + t * dx, a.Y + t * dy));
    }

    private void ZonePressed(EditorSession s, Point at, int clicks)
    {
        UpdateCursor(at);
        UpdateZoneHot(at);
        if (s.ZoneMode != ZoneMode.Edit)
        {
            if (s.CursorGround is not { } g) return;
            if (ClosesZone || clicks == 2 && s.ZoneDrawing.Count >= 3) s.FinishZone();
            else s.AddZonePoint(new Vector2(g.X, g.Z));
            UpdateZoneHot(at);
            return;
        }
        (cornerMoved, cornerAdded) = (false, false);
        if (ZoneHot.Corner >= 0)
        {
            s.SelectCorner(ZoneHot.Corner);
            dragKind = DragKind.Corner;
        }
        else if (ZoneHot.Edge >= 0 && s.CursorGround is { } g)
        {
            s.InsertCorner(ZoneHot.Edge, new Vector2(g.X, g.Z));
            dragKind = DragKind.Corner;
            cornerAdded = true;
        }
    }

    private void ZoneMoved(EditorSession s, Point at)
    {
        if (dragKind == DragKind.Corner)
        {
            // A click that only picks the corner must not move it.
            if (!cornerMoved && Point.Distance(at, pressPoint) < 3) return;
            cornerMoved = true;
            if (s.CursorGround is { } g) s.MoveCorner(new Vector2(g.X, g.Z));
            return;
        }
        UpdateZoneHot(at);
        if (s.ZoneMode != ZoneMode.Edit) OnZonesMoved(); // the line to the mouse
    }

    private void EndCorner(bool cancel)
    {
        dragKind = DragKind.None;
        if (Session is not { } s) return;
        if (cancel) s.CancelOutline();
        else if (cornerAdded) s.EndOutline(Tr("Add corner"));
        else if (cornerMoved) s.EndOutline(Tr("Move corner"));
    }

    /// <summary>A click beside corners and edges: the zone there is worked on, or none.</summary>
    private void PickZone(EditorSession s)
    {
        if (s.ZoneMode != ZoneMode.Edit) return;
        s.SelectZone(s.CursorGround is { } g ? s.ZoneAt(new Vector2(g.X, g.Z))?.Id ?? 0 : 0);
    }

    private void UpdateZoneHot(Point at)
    {
        var hot = ZoneHit(at);
        bool closes = Session is { ZoneMode: not ZoneMode.Edit, ZoneDrawing: { Count: >= 3 } drawn } && EditWorld is { } world &&
            OnScreen(drawn[0], world.Heights) is { } first && Point.Distance(first, at) <= CornerReach + 2;
        Cursor = hot != (-1, -1) || closes ? HandCursor : Cursor.Default;
        if (hot == ZoneHot && closes == ClosesZone) return;
        (ZoneHot, ClosesZone) = (hot, closes);
        OnZonesMoved();
    }

    private bool ZoneKey(EditorSession s, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter: s.ZoneEnter(); return true;
            case Key.Delete: s.ZoneDelete(); return true;
            case Key.Back when s.ZoneMode != ZoneMode.Edit: s.RemoveLastZonePoint(); return true;
            default: return false;
        }
    }
}
