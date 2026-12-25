using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using DiGii.TerrainStudio.Editing;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>
/// The lines of the move grid on the ground around what is moved, fainter further away. High over the ground (a pier over the sea floor) they
/// lie level at the object's own height, where they can be read.
/// </summary>
public sealed class GridOverlay : Control
{
    /// <summary>Lines to each side of the middle.</summary>
    private const int Reach = 12;

    /// <summary>Lines closer together than this many pixels are left out.</summary>
    private const double Closest = 7;

    private static readonly IPen[] Lines = [.. new[] { 0.5, 0.36, 0.22, 0.1 }.Select(a => (IPen)new ImmutablePen(new ImmutableSolidColorBrush(Colors.White, a), 1))];
    private static readonly IPen Through = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#FF9D3C"), 0.9), 1.4);

    private TerrainViewport? viewport;

    public GridOverlay()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    public TerrainViewport? Viewport
    {
        get => viewport;
        set
        {
            if (viewport is not null)
            {
                viewport.GridMoved -= InvalidateVisual;
                viewport.CameraMoved -= InvalidateVisual;
            }
            viewport = value;
            if (viewport is null) return;
            viewport.GridMoved += InvalidateVisual;
            viewport.CameraMoved += InvalidateVisual;
        }
    }

    /// <summary>For tests: metres between the lines drawn last; 0 when there were none.</summary>
    internal float Drawn { get; private set; }

    public override void Render(DrawingContext context)
    {
        Drawn = 0;
        if (viewport is not { GridAt: { } at, Session: { Terrain.World.Heights: { } heights } session } v || Bounds.Width < 2) return;
        var grid = session.MoveGrid;
        var middle = new Vector2(at.X, at.Z);
        bool level = MathF.Abs(at.Y - heights.Sample(at.X, at.Z)) > 1.5f;
        Point? On(Vector2 p) => v.OnScreen(p, heights, level ? at.Y : null);

        // Seen from far away only every fifth or tenth line and so on.
        if (On(middle) is not { } centre) return;
        double pixels = Math.Max(On(middle + grid.Right * grid.Every) is { } r ? Point.Distance(centre, r) : 0, On(middle + grid.Front * grid.Every) is { } f ? Point.Distance(centre, f) : 0);
        int each = 1;
        foreach (int n in (int[])[5, 10, 50, 100, 500]) { if (pixels * each >= Closest) break; each = n; }
        if (pixels * each < Closest) return;
        Drawn = grid.Every * each;

        var place = grid.InLines(middle);
        var from = new Vector2(MathF.Round(place.X / each), MathF.Round(place.Y / each));
        for (int side = 0; side < 2; side++)
            for (int i = -Reach; i <= Reach; i++)
                for (int k = -Reach; k < Reach; k++)
                {
                    float far = new Vector2(i, k + 0.5f).Length() / Reach;
                    if (far >= 1) continue;
                    Vector2 a = side == 0 ? new(i, k) : new(k, i), b = side == 0 ? new(i, k + 1) : new(k + 1, i);
                    if (On(grid.At((from + a) * each)) is not { } p || On(grid.At((from + b) * each)) is not { } q) continue;
                    // The two lines the object stands on, when it does.
                    bool through = i == 0 && MathF.Abs((side == 0 ? place.X - from.X * each : place.Y - from.Y * each)) * grid.Every < 0.02f && far < 0.3f;
                    context.DrawLine(through ? Through : Lines[Math.Min(3, (int)(far * 4))], p, q);
                }
    }
}
