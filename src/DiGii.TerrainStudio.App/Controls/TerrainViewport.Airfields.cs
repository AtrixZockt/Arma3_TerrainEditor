using System.Numerics;
using Avalonia;
using Avalonia.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>The airfields tool in the scene and on the map: drawing runways and taxiways, and moving their ends and points.</summary>
public sealed partial class TerrainViewport
{
    private AirfieldSpot airfieldHeld;
    private Vector2 airfieldFrom;
    private bool airfieldMoved;

    /// <summary>What the airfield overlay shows changed.</summary>
    public event Action? AirfieldsMoved;

    /// <summary>What of the airfield worked on is under the mouse.</summary>
    internal AirfieldSpot AirfieldHot { get; private set; }

    private void SubscribeAirfields(EditorSession s)
    {
        s.AirfieldsChanged += OnAirfieldsMoved;
        s.ProfilePlaceChanged += OnAirfieldsMoved;
    }

    private void UnsubscribeAirfields(EditorSession s)
    {
        s.AirfieldsChanged -= OnAirfieldsMoved;
        s.ProfilePlaceChanged -= OnAirfieldsMoved;
    }

    private void OnAirfieldsMoved() => AirfieldsMoved?.Invoke();

    private Vector2? MapPoint(EditorSession s) => s.CursorGround is { } g ? new(g.X, g.Z) : null;

    private AirfieldSpot AirfieldHit(EditorSession s, Point at)
    {
        if (EditWorld is not { } world || s is not { AirfieldMode: AirfieldMode.Edit, SelectedAirfield: { } f }) return AirfieldSpot.None;
        var h = world.Heights;
        double Far(Vector2 p) => OnScreen(p, h) is { } q ? Point.Distance(q, at) : double.MaxValue;
        if (Far(f.Start) <= CornerReach + 2) return new(AirfieldPart.Start);
        if (Far(f.End) <= CornerReach + 2) return new(AirfieldPart.End);
        if (s.Taxiways)
        {
            var (best, spot) = ((double)CornerReach, AirfieldSpot.None);
            foreach (var (part, way) in new[] { (AirfieldPart.TaxiOff, f.TaxiOff), (AirfieldPart.TaxiIn, f.TaxiIn) })
                for (int i = 0; i < way.Count; i++) if (Far(way[i]) is var d && d < best) (best, spot) = (d, new(part, i));
            if (spot != AirfieldSpot.None) return spot;
            best = 5;
            foreach (var (part, way) in new[] { (AirfieldPart.TaxiOff, f.TaxiOff), (AirfieldPart.TaxiIn, f.TaxiIn) })
                for (int i = 1; i < way.Count; i++)
                {
                    var line = EdgeOnScreen(way[i - 1], way[i], h).ToArray();
                    for (int k = 1; k < line.Length; k++)
                        if (line[k - 1] is { } a && line[k] is { } b && FarFromLine(a, b, at) is var d && d < best) (best, spot) = (d, new(part, i - 1, IsLine: true));
                }
            // Where a taxiway runs along the runway the runway is meant.
            if (spot != AirfieldSpot.None && !(MapPoint(s) is { } on && f.Local(on) is var q && q.X > 0 && q.X < f.Length && MathF.Abs(q.Y) < f.Width / 2)) return spot;
        }
        return MapPoint(s) is { } p && f.Local(p) is var l && l.X >= 0 && l.X <= f.Length && MathF.Abs(l.Y) <= f.Width / 2 ? new(AirfieldPart.Runway) : AirfieldSpot.None;
    }

    private static double FarFromLine(Point a, Point b, Point p)
    {
        var d = b - a;
        double l = d.X * d.X + d.Y * d.Y, t = l == 0 ? 0 : Math.Clamp(((p.X - a.X) * d.X + (p.Y - a.Y) * d.Y) / l, 0, 1);
        return Point.Distance(a + d * t, p);
    }

    /// <summary>The airfield whose runway a place on the map lies on.</summary>
    private static Airfield? AirfieldAt(EditorSession s, Vector2 p) => s.AirfieldList.FirstOrDefault(f => f.Local(p) is var q && q.X > -20 && q.X < f.Length + 20 && MathF.Abs(q.Y) < f.Width / 2 + 10);

    private void UpdateAirfieldHot(EditorSession s, Point at)
    {
        var hot = AirfieldHit(s, at);
        Cursor = s.AirfieldMode != AirfieldMode.Edit ? CrossCursor : hot != AirfieldSpot.None || MapPoint(s) is { } p && AirfieldAt(s, p) is not null ? HandCursor : Cursor.Default;
        bool drawing = s.AirfieldMode is AirfieldMode.TaxiOff or AirfieldMode.TaxiIn; // the line to the mouse
        if (hot == AirfieldHot && !drawing) return;
        AirfieldHot = hot;
        OnAirfieldsMoved();
    }

    private void AirfieldPressed(EditorSession s, Point at, int clicks)
    {
        UpdateCursor(at);
        UpdateAirfieldHot(s, at);
        airfieldMoved = false;
        if (MapPoint(s) is not { } p) return;
        switch (s.AirfieldMode)
        {
            case AirfieldMode.Draw:
                airfieldFrom = p;
                (dragKind, airfieldHeld) = (DragKind.Airfield, AirfieldSpot.None);
                return;
            case AirfieldMode.TaxiOff or AirfieldMode.TaxiIn:
                if (clicks == 2) s.FinishTaxiway();
                else s.AddTaxiPoint(p);
                UpdateAirfieldHot(s, at);
                return;
        }
        if (AirfieldHot == AirfieldSpot.None)
        {
            s.SelectAirfield(AirfieldAt(s, p)?.Id ?? 0);
            UpdateAirfieldHot(s, at);
            return;
        }
        s.PickAirfieldPoint(AirfieldHot.IsTaxiway && !AirfieldHot.IsLine ? AirfieldHot : AirfieldSpot.None);
        s.BeginAirfieldDrag();
        airfieldFrom = p;
        (dragKind, airfieldHeld) = (DragKind.Airfield, AirfieldHot);
    }

    private void AirfieldMovedTo(EditorSession s, Point at, bool steps)
    {
        if (dragKind != DragKind.Airfield) { UpdateAirfieldHot(s, at); return; }
        if (!airfieldMoved && Point.Distance(at, pressPoint) < 4) return;
        if (MapPoint(s) is not { } p) return;
        airfieldMoved = true;
        if (s.AirfieldMode == AirfieldMode.Draw) { s.DrawRunwayTo(airfieldFrom, steps ? InSteps(airfieldFrom, p) : p); return; }
        if (airfieldHeld.IsLine) airfieldHeld = s.InsertTaxiPoint(airfieldHeld, p);
        if (s.SelectedAirfield is { } f && steps && airfieldHeld.Part is AirfieldPart.Start or AirfieldPart.End)
            p = InSteps(airfieldHeld.Part == AirfieldPart.Start ? s.SelectedAirfield!.End : s.SelectedAirfield!.Start, p);
        s.DragAirfield(airfieldHeld, p, p - airfieldFrom);
    }

    /// <summary>A place as far away, in the nearest direction of whole ten degrees.</summary>
    private static Vector2 InSteps(Vector2 from, Vector2 to)
    {
        var (sin, cos) = Math.SinCos(MathF.Round(Airfield.HeadingOf(to - from) / 10) * 10 * Math.PI / 180);
        return from + new Vector2((float)sin, (float)cos) * Vector2.Distance(from, to);
    }

    private void EndAirfield(bool cancel)
    {
        dragKind = DragKind.None;
        if (Session is not { } s) return;
        if (s.AirfieldMode == AirfieldMode.Draw) { s.EndRunway(cancel); return; }
        // A click on a taxiway without moving adds a point there.
        if (!cancel && !airfieldMoved && airfieldHeld.IsLine) s.InsertTaxiPoint(airfieldHeld, airfieldFrom);
        s.EndAirfieldDrag(cancel);
        UpdateAirfieldHot(s, lastPointer);
    }

    /// <summary>Keys of the airfields tool; true when it was one.</summary>
    private bool AirfieldKey(EditorSession s, KeyEventArgs e)
    {
        if (looking || dragKind != DragKind.None || e.KeyModifiers != KeyModifiers.None) return false;
        switch (e.Key)
        {
            case Key.Enter: s.FinishTaxiway(); return true;
            case Key.Back: s.TaxiBackspace(); return true;
            case Key.Delete: s.AirfieldDelete(); return true; // never the objects selected before
            default: return false;
        }
    }
}
