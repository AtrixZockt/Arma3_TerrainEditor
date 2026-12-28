using System.Diagnostics;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.App.Views;
using DiGii.TerrainStudio.Terrain;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>What is drawn over the picture is cut at its edges: a dashed line to a place beside the camera took minutes.</summary>
public class ScreenShapeTests
{
    private static readonly Size View = new(800, 600);
    private static readonly Rect Seen = new Rect(View).Inflate(ScreenShape.Margin);

    [Fact]
    public void Lines_are_cut_at_the_edges_and_keep_their_direction()
    {
        Assert.Equal((new Point(10, 10), new Point(700, 500)), ScreenShape.Cut(new(10, 10), new(700, 500), Seen));
        Assert.Null(ScreenShape.Cut(new(-4e6, -100), new(4e6, -100), Seen));
        Assert.Null(ScreenShape.Cut(new(-500, 300), new(300, -900), Seen)); // past a corner
        var (from, to) = ScreenShape.Cut(new(400, 300), new(400 + 4e6, 300 + 1e6), Seen)!.Value;
        Assert.Equal(new Point(400, 300), from);
        Assert.Equal(840, to.X, 1e-6);
        Assert.Equal(410, to.Y, 1e-6);
        (from, to) = ScreenShape.Cut(new(-4e6, 300), new(4e6, 300), Seen)!.Value;
        Assert.Equal((-40, 840), (Math.Round(from.X, 3), Math.Round(to.X, 3)));
    }

    [Fact]
    public Task Areas_are_cut_and_stay_closed() => HeadlessUi.Run(() =>
    {
        // One around everything becomes the view itself, one beside it nothing.
        Assert.Equal(Seen.Width * Seen.Height, Area(ScreenShape.Cut([new(-4e6, -4e6), new(4e6, -4e6), new(4e6, 4e6), new(-4e6, 4e6)], Seen)), 1);
        Assert.Empty(ScreenShape.Cut([new(2000, 0), new(3000, 0), new(2500, 500)], Seen));
        Assert.Equal(4, ScreenShape.Cut([new(1, 1), new(9, 1), new(9, 9), new(1, 9)], Seen).Count);

        var shape = ScreenShape.Of([new(400, 300), new(5e6, 300), new(400, 5e6)], View, true, out bool whole);
        Assert.True(whole);
        Assert.True(shape.FillContains(new(500, 400)));
        Assert.False(shape.FillContains(new(300, 400)));
        Assert.True(Seen.Inflate(1).Contains(shape.Bounds));
        // Behind the camera it breaks, and there is nothing to fill.
        shape = ScreenShape.Of([new(100, 100), new(200, 100), null, new(300, 300), new(3e6, 300)], View, true, out whole);
        Assert.False(whole);
        Assert.True(Seen.Inflate(1).Contains(shape.Bounds));
        Assert.True(shape.StrokeContains(new Avalonia.Media.Pen(Avalonia.Media.Brushes.White, 2), new(500, 100))); // also from the last point back to the first
        Assert.False(shape.StrokeContains(new Avalonia.Media.Pen(Avalonia.Media.Brushes.White, 2), new(250, 200)));
    });

    private static double Area(List<Point> p) => Math.Abs(Enumerable.Range(0, p.Count).Sum(i => p[i].X * p[(i + 1) % p.Count].Y - p[(i + 1) % p.Count].X * p[i].Y)) / 2;

    /// <summary>From a camera with a corner of what is drawn right beside it, looking in all directions.</summary>
    [Fact]
    public Task A_corner_right_beside_the_camera_does_not_slow_the_window_down() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var y = new SnappingTests.Yard(t, height: (_, _) => 8);
        Vector2[] square = [new(300, 640), new(1000, 640), new(1000, 900), new(300, 900)];
        y.World.Airfields = [new Airfield { Id = 1, Name = "Field", Width = 30 }.Between(square[0], square[1]).WithSuggestedTaxiways()];
        y.World.Zones.Add(new() { Id = 1, Points = square, KeepClear = true });
        var s = y.Open();
        var dialogs = new FakeDialogs();
        dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        var window = new MainWindow { Width = 1600, Height = 940, DataContext = new MainWindowViewModel(s, dialogs) };
        window.Show();
        HeadlessUi.Pump(20);
        var view = window.GetVisualDescendants().OfType<TerrainViewport>().Single();
        double furthest = 0;
        foreach (var tool in new[] { EditTool.Airfields, EditTool.Zone })
        {
            s.Tool = tool;
            if (tool == EditTool.Zone) s.SelectZone(1);
            else s.SelectAirfield(1);
            var corner = tool == EditTool.Zone ? square[1] : y.World.Airfields[0].TaxiIn[^1];
            HeadlessUi.Pump(3);
            var clock = Stopwatch.StartNew();
            for (float yaw = 0; yaw < 6.2f; yaw += MathF.PI / 4)
            {
                (view.Camera.Yaw, view.Camera.Pitch) = (yaw, 0);
                view.Camera.Position = new Vector3(corner.X, 9.8f, corner.Y) - view.Camera.Forward * 0.002f + view.Camera.Right * 5;
                if (view.OnScreen(corner, y.World.Heights) is { } q) furthest = Math.Max(furthest, Math.Abs(q.X));
                foreach (var c in window.GetVisualDescendants().OfType<Control>().Where(c => c.GetType().Name.EndsWith("Overlay", StringComparison.Ordinal))) c.InvalidateVisual();
                using var frame = window.CaptureRenderedFrame();
            }
            Assert.True(clock.Elapsed.TotalSeconds < 5, $"{tool}: 8 pictures took {clock.Elapsed.TotalSeconds:0.0} s");
        }
        Assert.True(furthest > 1e5); // the case this is about
        window.Close();
    });
}
