using System.Numerics;
using Avalonia;
using Avalonia.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Areas;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>The tool for filled areas, in the Terrain and in the Ground mode: setting corners, dragging them, picking an area.</summary>
public sealed partial class TerrainViewport
{
    private bool areaCornerMoved, areaCornerAdded;

    /// <summary>What the overlay of the areas shows changed: an outline, the mouse, or the mode.</summary>
    public event Action? AreasMoved;
    private void OnAreasMoved() => AreasMoved?.Invoke();

    /// <summary>The corner under the mouse, or the edge (named by the corner it starts at); -1 for none.</summary>
    internal (int Corner, int Edge) AreaHot { get; private set; } = (-1, -1);

    /// <summary>The mouse is where a click closes the outline being drawn.</summary>
    internal bool ClosesArea { get; private set; }

    /// <summary>Where the next corner would go; null while the mouse is elsewhere.</summary>
    internal Vector2? AreaPointer => Session is { IsFill: true, DrawsArea: true, CursorGround: { } g } && pointerInside && !looking ? new Vector2(g.X, g.Z) : null;

    private void SubscribeFill(EditorSession s)
    {
        s.AreasChanged += OnAreasMoved;
        s.AreaOutlineChanged += OnAreasMoved;
    }

    private void UnsubscribeFill(EditorSession s)
    {
        s.AreasChanged -= OnAreasMoved;
        s.AreaOutlineChanged -= OnAreasMoved;
    }

    private void FillPressed(EditorSession s, Point at, KeyModifiers modifiers, int clicks)
    {
        UpdateCursor(at);
        if (s.IsPickingHeight || modifiers.HasFlag(KeyModifiers.Control))
        {
            if (s.CursorGround is { } from)
            {
                if (s.FillKind == AreaKind.Height) s.PickHeight(from);
                else s.PickSurface(from);
            }
            leftDown = false;
            return;
        }
        UpdateAreaHot(at);
        if (s.DrawsArea)
        {
            leftDown = false; // letting go of the button is not a click on what was just filled
            if (s.CursorGround is not { } g || EditWorld is not { } world) return;
            bool twice = clicks == 2 && s.AreaDrawing.Count >= 3 && OnScreen(s.AreaDrawing[^1], world.Heights) is { } last && Point.Distance(last, at) <= CornerReach;
            if (ClosesArea || twice) s.FinishArea();
            else s.AddAreaPoint(new Vector2(g.X, g.Z));
            UpdateAreaHot(at);
            return;
        }
        (areaCornerMoved, areaCornerAdded) = (false, false);
        if (AreaHot.Corner >= 0)
        {
            s.SelectAreaCorner(AreaHot.Corner);
            dragKind = DragKind.AreaCorner;
        }
        else if (AreaHot.Edge >= 0 && s.CursorGround is { } g)
        {
            s.InsertAreaCorner(AreaHot.Edge, new Vector2(g.X, g.Z));
            dragKind = DragKind.AreaCorner;
            areaCornerAdded = true;
        }
    }

    private void FillMovedTo(EditorSession s, Point at)
    {
        if (dragKind == DragKind.AreaCorner)
        {
            // A click that only picks the corner must not move it.
            if (!areaCornerMoved && Point.Distance(at, pressPoint) < 3) return;
            areaCornerMoved = true;
            if (s.CursorGround is { } g) s.MoveAreaCorner(new Vector2(g.X, g.Z));
            return;
        }
        UpdateAreaHot(at);
        if (s.DrawsArea) OnAreasMoved(); // the line to the mouse
        if (s.IsPickingHeight) OnSculptMoved();
    }

    private void EndAreaCorner(bool cancel)
    {
        dragKind = DragKind.None;
        if (Session is not { } s) return;
        if (cancel) s.CancelAreaOutline();
        else if (areaCornerAdded) s.EndAreaOutline(Tr("Add corner"));
        else if (areaCornerMoved) s.EndAreaOutline(Tr("Move corner"));
    }

    /// <summary>A click beside corners and edges: the area there is worked on, or none.</summary>
    private void PickArea(EditorSession s)
    {
        if (!s.DrawsArea) s.SelectArea(s.CursorGround is { } g ? s.AreaAt(new Vector2(g.X, g.Z))?.Id ?? 0 : 0);
    }

    private void UpdateAreaHot(Point at)
    {
        var hot = Session is { DrawsArea: false, SelectedArea.Points: { } points } ? OutlineHit(points, at) : (-1, -1);
        bool closes = Session is { DrawsArea: true, AreaDrawing: { Count: >= 3 } drawn } && EditWorld is { } world &&
            OnScreen(drawn[0], world.Heights) is { } first && Point.Distance(first, at) <= CornerReach + 2;
        Cursor = hot != (-1, -1) || closes ? HandCursor : Cursor.Default;
        if (hot == AreaHot && closes == ClosesArea) return;
        (AreaHot, ClosesArea) = (hot, closes);
        OnAreasMoved();
    }

    /// <summary>Keys of the tool; the others are those of its mode.</summary>
    private bool FillKey(EditorSession s, KeyEventArgs e)
    {
        if (looking || dragKind != DragKind.None || e.KeyModifiers != KeyModifiers.None) return false;
        switch (e.Key)
        {
            case Key.Enter: s.AreaEnter(); return true;
            case Key.Delete: s.AreaDelete(); return true;
            case Key.Back when s.DrawsArea: s.RemoveLastAreaPoint(); return true;
            default: return false;
        }
    }
}
