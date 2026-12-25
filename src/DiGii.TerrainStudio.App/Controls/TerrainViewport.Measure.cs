using Avalonia;
using Avalonia.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Editing;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>The measuring tool in the scene and on the map: setting points and dragging them.</summary>
public sealed partial class TerrainViewport
{
    private bool measureMoved, measureTwice;
    private int measureHeld;

    /// <summary>What the measure overlay shows changed: a point, the mouse, or the camera.</summary>
    public event Action? MeasureMoved;

    /// <summary>The point under the mouse; -1 for none.</summary>
    internal int MeasureHot { get; private set; } = -1;

    /// <summary>Where the next click sets a point; null while the mouse is elsewhere or no more are added.</summary>
    internal MeasuredPoint? MeasureNext { get; private set; }

    /// <summary>A click now closes the way.</summary>
    internal bool ClosesMeasure => MeasureHot == 0 && Session?.CanCloseMeasure == true;

    private void SubscribeMeasure(EditorSession s)
    {
        s.MeasureChanged += OnMeasureChanged;
        s.ProfilePlaceChanged += OnMeasureMoved;
    }

    private void UnsubscribeMeasure(EditorSession s)
    {
        s.MeasureChanged -= OnMeasureChanged;
        s.ProfilePlaceChanged -= OnMeasureMoved;
    }

    private void OnMeasureMoved() => MeasureMoved?.Invoke();

    private void OnMeasureChanged()
    {
        if (Session is { } s && MeasureHot >= s.MeasurePoints.Count) MeasureHot = -1;
        OnMeasureMoved();
    }

    /// <summary>The mouse is away, or moves the camera.</summary>
    private void LeaveMeasure()
    {
        (MeasureHot, MeasureNext) = (-1, null);
        OnMeasureMoved();
    }

    private void UpdateMeasureHot(EditorSession s, Point at)
    {
        int hot = -1;
        double best = CornerReach;
        if (EditWorld is { } world)
            for (int i = 0; i < s.MeasurePoints.Count; i++)
            {
                var p = s.MeasurePoints[i];
                if (OnScreen(p.At, world.Heights, s.MeasureOnGround ? null : p.On) is not { } q || Point.Distance(q, at) is var d && d > best) continue;
                (hot, best) = (i, Point.Distance(q, at));
            }
        MeasureHot = hot;
        MeasureNext = hot < 0 && !s.MeasureEnded && pointerInside && !looking && !(panning && !IsMap) ? s.MeasureUnder(Eye(at), Ray(at)) : null;
        Cursor = hot >= 0 ? HandCursor : CrossCursor;
        OnMeasureMoved();
    }

    private void MeasurePressed(EditorSession s, Point at, int clicks)
    {
        UpdateCursor(at);
        UpdateMeasureHot(s, at);
        (measureMoved, measureTwice) = (false, clicks == 2);
        if (MeasureHot >= 0)
        {
            measureHeld = MeasureHot;
            s.BeginMeasureDrag(measureHeld);
            dragKind = DragKind.MeasurePoint;
            return;
        }
        else if (s.MeasureAt(Eye(at), Ray(at)) is { } place) s.AddMeasurePoint(place);
        UpdateMeasureHot(s, at);
    }

    private void MeasureMovedTo(EditorSession s, Point at)
    {
        if (dragKind != DragKind.MeasurePoint) { UpdateMeasureHot(s, at); return; }
        // A click that closes the way must not move its first point.
        if (!measureMoved && Point.Distance(at, pressPoint) < 3) return;
        measureMoved = true;
        if (s.MeasureUnder(Eye(at), Ray(at)) is { } place) s.MoveMeasurePoint(measureHeld, place);
    }

    private void EndMeasurePoint(bool cancel)
    {
        dragKind = DragKind.None;
        if (Session is not { } s) return;
        if (cancel) s.CancelMeasureDrag(measureHeld);
        else if (measureMoved) { if (s.MeasureAt(Eye(lastPointer), Ray(lastPointer)) is { } place) s.MoveMeasurePoint(measureHeld, place); }
        else if (measureHeld == 0 && s.CanCloseMeasure) s.EndMeasure(closed: true);
        else if (measureTwice && measureHeld == s.MeasurePoints.Count - 1 && !s.MeasureEnded) s.EndMeasure(); // the first click of the two has set this point
        UpdateMeasureHot(s, lastPointer);
    }

    /// <summary>Keys of the measuring tool; true when it was one.</summary>
    private bool MeasureKey(EditorSession s, KeyEventArgs e)
    {
        if (looking || dragKind != DragKind.None || e.KeyModifiers != KeyModifiers.None) return false;
        switch (e.Key)
        {
            case Key.Enter: s.EndMeasure(closed: s.MeasuresArea); break;
            case Key.Back: s.MeasureBackspace(); break;
            case Key.Delete: s.ClearMeasure(); break; // never the objects selected before
            default: return false;
        }
        UpdateMeasureHot(s, lastPointer);
        return true;
    }
}
