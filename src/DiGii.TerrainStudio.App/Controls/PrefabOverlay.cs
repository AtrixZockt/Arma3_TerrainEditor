using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Prefabs;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>
/// The ground that linked prefabs cover: the one selected in orange with its name, the others of the same prefab in blue dashes, and in
/// yellow those that are older than their prefab. While one is edited only its own outline is there.
/// </summary>
public sealed class PrefabOverlay : Control
{
    private static readonly Color Orange = Color.Parse("#FF9D3C"), Blue = Color.Parse("#62BDF5"), Yellow = Color.Parse("#E5B94E");
    private static readonly IPen Shadow = new Pen(new SolidColorBrush(Colors.Black, 0.45).ToImmutable(), 4).ToImmutable();
    private static readonly IPen Selected = Solid(Orange), SelectedOlder = Solid(Yellow), Same = Dashes(Blue, 1.5), Older = Dashes(Yellow, 1.5), Edited = Dashes(Blue, 2);
    private static readonly IPen Halo = new Pen(new SolidColorBrush(Color.Parse("#191919"), 0.85).ToImmutable(), 3.4, lineJoin: PenLineJoin.Round).ToImmutable();
    private const int Most = 400;

    private static IPen Solid(Color c) => new Pen(new SolidColorBrush(c).ToImmutable(), 2).ToImmutable();
    private static IPen Dashes(Color c, double width) => new Pen(new SolidColorBrush(c).ToImmutable(), width, new DashStyle([4, 3], 0)).ToImmutable();

    private TerrainViewport? viewport;

    public PrefabOverlay()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    public TerrainViewport? Viewport
    {
        get => viewport;
        set
        {
            if (viewport is not null) viewport.LinkedMoved -= InvalidateVisual;
            viewport = value;
            if (viewport is not null) viewport.LinkedMoved += InvalidateVisual;
        }
    }

    /// <summary>What was drawn last, for tests.</summary>
    internal (int Selected, int Others) Drawn { get; private set; }

    public override void Render(DrawingContext context)
    {
        Drawn = default;
        if (viewport is not { Session: { IsTransformTool: true, Terrain.World.Heights: { } heights } s } v) return;
        if (s.EditedPrefab is { } open)
        {
            Outline(context, v, heights, s.FootprintOf(open), Edited, false);
            Drawn = (1, 0);
            return;
        }
        var picked = s.SelectedGroups.Take(Most).Select(s.LinkedOf).OfType<PlacedPrefab>().ToList();
        if (picked.Count == 0 && !s.AsksOlder) return;
        var ids = picked.Select(p => p.Id).ToHashSet();
        var others = picked.Select(p => p.Of.Id).Distinct().Count() == 1 ? s.SameLinked(picked[0]) : [];
        if (s.AsksOlder) others = [.. others.Concat(s.OlderToAsk).DistinctBy(p => p.Id)];
        int shown = 0;
        foreach (var p in others)
        {
            if (ids.Contains(p.Id) || shown == Most) continue;
            if (Outline(context, v, heights, s.FootprintOf(p), IsBehind(s, p) ? Older : Same, false) is not null) shown++;
        }
        foreach (var p in picked)
            if (Outline(context, v, heights, s.FootprintOf(p), IsBehind(s, p) ? SelectedOlder : Selected, true) is { } top && picked.Count <= 20) Label(context, s.NameOf(p), top);
        Drawn = (picked.Count, shown);
    }

    /// <summary>Older than its prefab, and not because it was changed on its own.</summary>
    private static bool IsBehind(EditorSession s, PlacedPrefab p) => s.IsOlder(p) && !s.IsOnItsOwn(p);

    /// <returns>The middle of its upper edge on the screen; null when nothing of it is in view.</returns>
    private static Point? Outline(DrawingContext context, TerrainViewport v, HeightField heights, Vector2[] corners, IPen pen, bool shadow)
    {
        if (corners.Length == 0) return null;
        var points = Enumerable.Range(0, corners.Length).SelectMany(i => v.EdgeOnScreen(corners[i], corners[(i + 1) % corners.Length], heights)).ToList();
        var seen = points.OfType<Point>().ToList();
        if (seen.Count == 0) return null;
        double left = seen.Min(p => p.X), right = seen.Max(p => p.X), top = seen.Min(p => p.Y), bottom = seen.Max(p => p.Y);
        if (right < 0 || bottom < 0 || left > v.Bounds.Width || top > v.Bounds.Height) return null;
        var line = ScreenShape.Of(points, v.Bounds.Size, true, out _);
        if (shadow) context.DrawGeometry(null, Shadow, line);
        context.DrawGeometry(null, pen, line);
        return new((left + right) / 2, top);
    }

    private static void Label(DrawingContext context, string name, Point top)
    {
        var text = new FormattedText(name, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, weight: FontWeight.SemiBold), 12, Brushes.White);
        if (text.BuildGeometry(new Point(top.X - text.Width / 2, top.Y - text.Height - 6)) is not { } shape) return;
        context.DrawGeometry(null, Halo, shape);
        context.DrawGeometry(Brushes.White, null, shape);
    }
}
