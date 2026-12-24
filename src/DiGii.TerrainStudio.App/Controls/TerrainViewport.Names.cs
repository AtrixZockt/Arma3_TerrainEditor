using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>A place name as it is on screen: its dot, and its text above it where there is room.</summary>
internal readonly record struct NameMark(PlaceName Place, Point Dot, Rect? Room, FormattedText Text);

/// <summary>The place names tool in the scene and on the map: picking names and summits, dragging names, adding them.</summary>
public sealed partial class TerrainViewport
{
    private const double NameReach = 9; // pixels around a dot or a summit
    private static readonly Cursor CrossCursor = new(StandardCursorType.Cross);

    private readonly Dictionary<(string, Typeface, double), FormattedText> nameTexts = [];
    private bool nameMoved;
    private Point nameGrip; // from the mouse to the dot

    /// <summary>What the names overlay shows changed: a name, the mouse, or the camera.</summary>
    public event Action? NamesMoved;

    /// <summary>The name and the summit under the mouse.</summary>
    internal int NameHot { get; private set; }
    internal Summit? SummitHot { get; private set; }

    private void SubscribeNames(EditorSession s) => s.PlacesChanged += OnNamesMoved;
    private void UnsubscribeNames(EditorSession s) => s.PlacesChanged -= OnNamesMoved;
    private void OnNamesMoved() => NamesMoved?.Invoke();

    /// <summary>
    /// Where the names are on screen, the most important first. The one picked always has its text; of two that would cover each
    /// other the more important one has it, and the other keeps its dot.
    /// </summary>
    internal List<NameMark> LayNames()
    {
        var made = new List<NameMark>();
        if (Session is not { Terrain.World.Heights: { } heights } s) return made;
        if (nameTexts.Count > 1000) nameTexts.Clear();
        int picked = s.SelectedPlace?.Id ?? 0;
        double larger = IsMap && MapScale >= 6 ? 0 : 2;
        var taken = new List<Rect>();
        foreach (var (place, look) in s.PlaceList.Select(p => (p, Look: MapOverlay.LookOf(p.Type))).OrderByDescending(p => p.p.Id == picked).ThenBy(p => p.Look.Rank))
        {
            if (OnScreen(new Vector2(place.X, place.Z), heights) is not { } at || at.X < -150 || at.Y < -20 || at.X > Bounds.Width + 150 || at.Y > Bounds.Height + 40) continue;
            var key = (place.Name.Length > 0 ? place.Name : "?", look.Face, look.Size + larger);
            if (!nameTexts.TryGetValue(key, out var text)) nameTexts[key] = text = new FormattedText(key.Item1, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, look.Face, key.Item3, Brushes.White);
            var room = new Rect(at.X - text.Width / 2 - 3, at.Y - 5 - text.Height, text.Width + 6, text.Height);
            bool free = place.Id == picked || !taken.Any(t => t.Intersects(room));
            if (free) taken.Add(room);
            made.Add(new(place, at, free ? room : null, text));
        }
        return made;
    }

    private (int Name, Summit? Summit) NameHit(EditorSession s, Point at)
    {
        if (EditWorld is not { } world || s.NameMode != NameMode.Edit) return (0, null);
        var marks = LayNames();
        // A dot is meant more exactly than a text that lies over it.
        var near = marks.Where(m => Point.Distance(m.Dot, at) <= NameReach).OrderBy(m => Point.Distance(m.Dot, at)).Select(m => m.Place.Id).FirstOrDefault();
        if (near != 0) return (near, null);
        foreach (var f in s.FreeSummits)
            if (OnScreen(new Vector2(f.X, f.Z), world.Heights) is { } p && Point.Distance(p, at) <= NameReach) return (0, f);
        return (marks.FirstOrDefault(m => m.Room is { } r && r.Contains(at)).Place?.Id ?? 0, null);
    }

    private void UpdateNameHot(EditorSession s, Point at)
    {
        var hot = NameHit(s, at);
        Cursor = s.NameMode == NameMode.Add ? CrossCursor : hot != (0, null) ? HandCursor : Cursor.Default;
        if (hot == (NameHot, SummitHot)) return;
        (NameHot, SummitHot) = hot;
        OnNamesMoved();
    }

    private void NamePressed(EditorSession s, Point at, int clicks)
    {
        UpdateCursor(at);
        if (s.NameMode == NameMode.Add)
        {
            if (s.CursorGround is { } g) s.AddPlace(new Vector2(g.X, g.Z));
            UpdateNameHot(s, at);
            return;
        }
        UpdateNameHot(s, at);
        nameMoved = false;
        if (SummitHot is { } summit)
        {
            s.SelectSummit(summit);
            if (clicks == 2) s.WantPlaceName();
        }
        else
        {
            s.SelectPlace(NameHot);
            if (NameHot == 0) return;
            if (clicks == 2) { s.WantPlaceName(); return; }
            nameGrip = LayNames().FirstOrDefault(m => m.Place.Id == NameHot) is { Place: not null } mark ? mark.Dot - at : default;
            s.BeginPlaceDrag();
            dragKind = DragKind.Name;
        }
    }

    private void NameMovedTo(EditorSession s, Point at)
    {
        if (dragKind != DragKind.Name) { UpdateNameHot(s, at); return; }
        // A click that only picks the name must not move it.
        if (!nameMoved && Point.Distance(at, pressPoint) < 3) return;
        nameMoved = true;
        // Taken by its text, the name must not jump: its dot moves as far as the mouse did.
        if (EditWorld is not { } world) return;
        var there = lastPointer + nameGrip;
        if (world.Heights.Raycast(Eye(there), Ray(there), 100_000f) is { } to) s.MovePlace(new Vector2(to.X, to.Z));
    }

    private void EndName(bool cancel)
    {
        dragKind = DragKind.None;
        Session?.EndPlaceDrag(cancel);
    }

    /// <summary>Keys of the place names tool; true when it was one.</summary>
    private bool NameKey(EditorSession s, KeyEventArgs e)
    {
        if (looking || dragKind != DragKind.None || e.KeyModifiers != KeyModifiers.None) return false;
        switch (e.Key)
        {
            case Key.Enter or Key.F2 when s.SelectedPlace is not null || s.SelectedSummit is not null: s.WantPlaceName(); return true;
            case Key.Delete:
                if (s.SelectedPlace is { } p) s.DeletePlace(p.Id);
                return true; // never the objects selected before
            default: return false;
        }
    }
}
