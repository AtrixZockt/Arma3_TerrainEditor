using System.Numerics;
using Avalonia;
using Avalonia.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Roads;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>What of the roads is under the mouse: a point of the road worked on, its line, or another road; for a way one of its ends.</summary>
/// <param name="Point">A point of the road worked on, or 0 and 1 for the ends of a way; -1 for none.</param>
/// <param name="Road">The id of the road; 0 for none.</param>
/// <param name="At">Where on its middle line.</param>
internal readonly record struct RoadSpot(int Point, int Road, Vector2 At)
{
    public static readonly RoadSpot None = new(-1, 0, default);
}

/// <summary>The Roads mode in the scene and on the map: setting points, dragging them, adding one on the line, picking and cutting roads.</summary>
public sealed partial class TerrainViewport
{
    private const float JoinReach = 12, LineReach = 7; // pixels

    private bool roadPointMoved, roadPointAdded;

    /// <summary>What the road overlay shows changed: a line, the mouse, or the camera.</summary>
    public event Action? RoadsMoved;

    internal RoadSpot RoadHot { get; private set; } = RoadSpot.None;

    /// <summary>Where the mouse is on the ground while roads are worked on; null while it is elsewhere.</summary>
    internal Vector2? RoadPointer => Session is { IsRoads: true, CursorGround: { } g } && pointerInside && !looking && !(panning && !IsMap) ? new Vector2(g.X, g.Z) : null;

    /// <summary>How far a point holds on to a road, in metres, at a place.</summary>
    internal float RoadReach(Vector2 at) => JoinReach * Scale(at);

    private float Scale(Vector2 at) => EditWorld is { } world ? camera.MetersPerPixel(new Vector3(at.X, world.Heights.Sample(at.X, at.Y), at.Y), Math.Max(1, (float)Bounds.Height)) : 1;

    private void SubscribeRoads(EditorSession s)
    {
        s.RoadsChanged += OnRoadsChanged;
        s.RoadLineChanged += OnRoadsMoved;
        s.ProfilePlaceChanged += OnRoadsMoved;
    }

    private void UnsubscribeRoads(EditorSession s)
    {
        s.RoadsChanged -= OnRoadsChanged;
        s.RoadLineChanged -= OnRoadsMoved;
        s.ProfilePlaceChanged -= OnRoadsMoved;
    }

    private void OnRoadsChanged()
    {
        OnRoadsMoved();
        if (IsMap) OnMapChanged();
        RequestFrame();
    }

    private void OnRoadsMoved() => RoadsMoved?.Invoke();

    private RoadSpot RoadHit(EditorSession s, Point at)
    {
        if (EditWorld is not { } world || s.CursorGround is not { } g) return RoadSpot.None;
        var ground = new Vector2(g.X, g.Z);
        float pixel = Scale(ground);
        int Nearest(IReadOnlyList<Vector2> points)
        {
            var (found, best) = (-1, CornerReach);
            for (int i = 0; i < points.Count; i++)
                if (OnScreen(points[i], world.Heights) is { } p && Point.Distance(p, at) is var d && d <= best) (found, best) = (i, d);
            return found;
        }
        if (s.RoadTool == RoadTool.Way)
            return s is { WayFrom: { } from, WayTo: { } to } && Nearest([from, to]) is >= 0 and var end ? new(end, 0, end == 0 ? from : to) : RoadSpot.None;
        if (s.RoadTool == RoadTool.Draw) return RoadSpot.None;
        if (s is { RoadTool: RoadTool.Edit, SelectedRoad: { } road } && road.Line.Length > 1)
        {
            if (road.HasHandles && Nearest(road.Handles) is >= 0 and var point) return new(point, road.Id, road.Handles[point]);
            if (RoadLines.Nearest(road.Line, ground) is var (on, distance, _) && distance <= LineReach * pixel) return new(-1, road.Id, on);
        }
        // Anywhere on its surface counts, and from far away a few pixels beside it.
        var near = s.RoadNear(ground, MathF.Max(LineReach * pixel, 6));
        return near is var (other, place) && Vector2.Distance(place, ground) <= MathF.Max(LineReach * pixel, world.WidthOf(other.Type) / 2) ? new(-1, other.Id, place) : RoadSpot.None;
    }

    private void UpdateRoadHot(EditorSession s, Point at)
    {
        var hot = RoadHit(s, at);
        Cursor = hot != RoadSpot.None ? HandCursor : Cursor.Default;
        if (hot == RoadHot && s.RoadTool is RoadTool.Edit) return;
        RoadHot = hot;
        OnRoadsMoved();
    }

    private void RoadPressed(EditorSession s, Point at, int clicks)
    {
        UpdateCursor(at);
        UpdateRoadHot(s, at);
        (roadPointMoved, roadPointAdded) = (false, false);
        if (s.CursorGround is not { } g) return;
        var ground = new Vector2(g.X, g.Z);
        switch (s.RoadTool)
        {
            case RoadTool.Draw:
                if (clicks == 2 && s.RoadDrawing.Count >= 2) s.FinishRoad();
                else s.AddRoadPoint(ground, RoadReach(ground));
                break;
            case RoadTool.Way:
                if (RoadHot.Point >= 0) dragKind = DragKind.RoadPoint;
                else s.SetWayPoint(ground, RoadReach(ground));
                break;
            case RoadTool.Cut:
                if (RoadHot.Road != 0) s.CutRoad(RoadHot.Road, RoadHot.At);
                break;
            default:
                if (s.SelectedRoad is not { HasHandles: true } road || RoadHot.Road != road.Id) break; // released, the click picks another
                if (RoadHot.Point >= 0) s.SelectRoad(road.Id, RoadHot.Point);
                else
                {
                    s.InsertRoadPoint(RoadHot.At);
                    roadPointAdded = true;
                }
                dragKind = DragKind.RoadPoint;
                break;
        }
        if (dragKind == DragKind.None) UpdateRoadHot(s, at);
    }

    private void RoadMovedTo(EditorSession s, Point at)
    {
        if (dragKind == DragKind.RoadPoint)
        {
            // A click that only picks the point must not move it.
            if (!roadPointMoved && Point.Distance(at, pressPoint) < 3) return;
            roadPointMoved = true;
            if (s.CursorGround is not { } g) return;
            var ground = new Vector2(g.X, g.Z);
            if (s.RoadTool == RoadTool.Way) s.SetWayEnd(RoadHot.Point == 0, ground, RoadReach(ground));
            else s.MoveRoadPoint(ground, RoadReach(ground));
            return;
        }
        UpdateRoadHot(s, at);
        if (s.RoadTool is RoadTool.Draw or RoadTool.Way) OnRoadsMoved(); // the line to the mouse
    }

    private void EndRoadPoint(bool cancel)
    {
        dragKind = DragKind.None;
        if (Session is not { } s) return;
        if (s.RoadTool == RoadTool.Way) { if (roadPointMoved) s.FindWay(); }
        else if (cancel) s.CancelRoadLine();
        else if (roadPointAdded) s.EndRoadLine(Tr("Add road point"));
        else if (roadPointMoved) s.EndRoadLine(Tr("Move road point"));
    }

    /// <summary>A click beside the points and the line: the road there is worked on, or none.</summary>
    private void PickRoad(EditorSession s)
    {
        if (s.RoadTool == RoadTool.Edit) s.SelectRoad(RoadHot.Road);
    }

    /// <summary>Keys of the Roads mode; true when it was one.</summary>
    private bool RoadKey(EditorSession s, KeyEventArgs e)
    {
        if (looking || dragKind != DragKind.None) return false;
        if (Keys.ToolIndex(e) is >= 0 and var tool)
        {
            if (tool > (int)RoadTool.Cut) return false;
            s.SetRoadTool((RoadTool)tool);
            return true;
        }
        if (e.KeyModifiers != KeyModifiers.None) return false;
        switch (e.Key)
        {
            case Key.Enter: s.RoadEnter(); return true;
            case Key.Delete: s.RoadDelete(); return true;
            case Key.Back: s.RoadBackspace(); return true;
        }
        return false;
    }
}
