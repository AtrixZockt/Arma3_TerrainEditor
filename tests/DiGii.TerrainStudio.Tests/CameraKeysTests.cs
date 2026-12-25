using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.App.Views;
using DiGii.TerrainStudio.Editing;
using Xunit;
using static DiGii.TerrainStudio.Tests.TestAddons;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Keys as in the Eden editor: letters fly without the right mouse button, numbers pick the tool.</summary>
public class CameraKeysTests
{
    private const string Crate = @"my\crate.p3d";

    /// <summary>The editor window on a small terrain with one crate, looking north and down.</summary>
    private sealed class Desk
    {
        public Desk(TempFolder t)
        {
            Yard = new SnappingTests.Yard(t);
            CrateIndex = Yard.Add(Crate, 200, 200);
            Session = Yard.Open();
            Dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
            Window = new MainWindow { Width = 1600, Height = 940, DataContext = new MainWindowViewModel(Session, Dialogs) };
            Window.Show();
            HeadlessUi.Pump(20);
            View = Window.GetVisualDescendants().OfType<TerrainViewport>().Single();
            View.Camera.LookAt(new Vector3(200, 6, 206), 0, -0.9f, 26);
        }

        public SnappingTests.Yard Yard { get; }
        public int CrateIndex { get; }
        public EditorSession Session { get; }
        public FakeDialogs Dialogs { get; } = new();
        public MainWindow Window { get; }
        public TerrainViewport View { get; }
        public Vector3 Eye => View.Camera.Position;

        public void Press(PhysicalKey key, RawInputModifiers m = RawInputModifiers.None) { Window.KeyPressQwerty(key, m); HeadlessUi.Pump(1); }
        public void Release(PhysicalKey key, RawInputModifiers m = RawInputModifiers.None) { Window.KeyReleaseQwerty(key, m); HeadlessUi.Pump(1); }

        /// <summary>How the camera moves in a tenth of a second with a key held.</summary>
        public Vector3 Fly(PhysicalKey key, RawInputModifiers m = RawInputModifiers.None)
        {
            Press(key, m);
            var from = Eye;
            View.Fly(0.1f);
            var by = Eye - from;
            Release(key, m);
            Assert.False(View.Fly(0.1f), $"{key} still flies after it was let go");
            View.Camera.Position = from;
            return by;
        }

        public Point On(Vector3 p)
        {
            var q = View.Camera.WorldToScreen(p, (float)View.Bounds.Width, (float)View.Bounds.Height)!.Value;
            return View.TranslatePoint(new Point(q.X, q.Y), Window)!.Value;
        }
    }

    [Fact]
    public Task Letters_fly_level_without_the_right_mouse_button() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.View.Focus();
        var w = d.Fly(PhysicalKey.W);
        Assert.True(w.Z > 0.5f && MathF.Abs(w.Y) < 1e-4f && MathF.Abs(w.X) < 1e-3f, $"W went {w}, looking north and down");
        Assert.True(d.Fly(PhysicalKey.S).Z < -0.5f);
        Assert.True(d.Fly(PhysicalKey.D).X > 0.5f);
        Assert.True(d.Fly(PhysicalKey.A).X < -0.5f);
        Assert.True(d.Fly(PhysicalKey.Q).Y > 0.5f); // as in Eden
        Assert.True(d.Fly(PhysicalKey.Z).Y < -0.5f);
        Assert.True(d.Fly(PhysicalKey.ArrowUp).Z > 0.5f);

        // Shift is faster, from the moment it is pressed.
        d.Press(PhysicalKey.W);
        d.Press(PhysicalKey.ShiftLeft, RawInputModifiers.Shift);
        var from = d.Eye;
        d.View.Fly(0.1f);
        Assert.Equal(4 * w.Z, (d.Eye - from).Z, 2);
        d.Release(PhysicalKey.ShiftLeft);
        d.View.Camera.Position = from;
        d.View.Fly(0.1f);
        Assert.Equal(w.Z, (d.Eye - from).Z, 2);
        d.Release(PhysicalKey.W);

        // Without "keep the height" it flies where it looks.
        d.View.Camera.Position = from;
        d.Session.KeepCameraHeight = false;
        Assert.True(d.Fly(PhysicalKey.W).Y < -0.5f);
        Assert.False(AppSettings.Load(d.Session.Settings.FilePath).KeepCameraHeight);
        d.Window.Close();
    });

    [Fact]
    public Task The_list_of_keys_fits_its_window() => HeadlessUi.Run(() =>
    {
        var window = new KeysWindow(KeyMap.Default);
        window.Show();
        HeadlessUi.Pump(5);
        var texts = window.GetVisualDescendants().OfType<TextBlock>().Where(b => b.Text is { Length: > 0 }).ToArray();
        Assert.Contains(texts, b => b.Text == "zones");
        Assert.All(texts, b => Assert.True(b.Bounds.Width + 0.5 >= b.DesiredSize.Width && !b.TextLayout.TextLines.Any(l => l.HasCollapsed), $"\"{b.Text}\" is cut off"));
        Assert.True(window.Bounds.Height < 980, $"{window.Bounds.Height} is too high for a screen of 1080");
        EditorWindowTests.Shot(window, "keys.png");
        window.Close();
    });

    [Fact]
    public Task Shortcuts_with_Ctrl_do_not_fly() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.View.Focus();
        d.Session.Select([d.CrateIndex]);
        int before = d.Yard.World.LiveObjectCount;
        d.Press(PhysicalKey.ControlLeft, RawInputModifiers.Control);
        d.Press(PhysicalKey.D, RawInputModifiers.Control);
        Assert.Equal(before + 1, d.Yard.World.LiveObjectCount); // duplicated
        Assert.Empty(d.View.HeldKeys);
        // Ctrl is let go first and the D repeats.
        d.Release(PhysicalKey.ControlLeft);
        d.Press(PhysicalKey.D);
        Assert.False(d.View.Fly(0.1f));
        d.Release(PhysicalKey.D);
        Assert.True(d.Fly(PhysicalKey.D).X > 0.5f);
        d.Window.Close();
    });

    [Fact]
    public Task Numbers_pick_the_tool() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.View.Focus();
        foreach (var (key, tool) in new[] { (PhysicalKey.Digit2, EditTool.Move), (PhysicalKey.Digit3, EditTool.Rotate), (PhysicalKey.Digit4, EditTool.Scale),
                     (PhysicalKey.Digit5, EditTool.Brush), (PhysicalKey.Digit6, EditTool.Zone), (PhysicalKey.Digit1, EditTool.Select) })
        {
            d.Press(key);
            d.Release(key);
            Assert.Equal(tool, d.Session.Tool);
        }
        // The letters they had before do nothing to the tool.
        foreach (var key in new[] { PhysicalKey.W, PhysicalKey.E, PhysicalKey.B, PhysicalKey.Z }) { d.Press(key); d.Release(key); }
        Assert.Equal(EditTool.Select, d.Session.Tool);
        // R, once the scale tool, is the roads and back.
        foreach (var tool in new[] { EditTool.Roads, EditTool.Select })
        {
            d.Press(PhysicalKey.R);
            d.Release(PhysicalKey.R);
            Assert.Equal(tool, d.Session.Tool);
        }
        // While flying too.
        d.Press(PhysicalKey.W);
        d.Press(PhysicalKey.Digit2);
        Assert.Equal(EditTool.Move, d.Session.Tool);
        Assert.True(d.View.Fly(0.1f));
        d.Window.Close();
    });

    [Fact]
    public Task Shift_is_faster_while_flying_with_the_brush_not_erasing() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.View.Focus();
        d.Session.Tool = EditTool.Brush;
        d.Press(PhysicalKey.ShiftLeft, RawInputModifiers.Shift);
        Assert.Equal(BrushMode.EraseLayer, d.View.BrushMode);
        d.Press(PhysicalKey.W, RawInputModifiers.Shift);
        Assert.Equal(BrushMode.Paint, d.View.BrushMode);
        d.Release(PhysicalKey.W, RawInputModifiers.Shift);
        Assert.Equal(BrushMode.EraseLayer, d.View.BrushMode);
        d.Release(PhysicalKey.ShiftLeft);
        Assert.Equal(BrushMode.Paint, d.View.BrushMode);
        d.Window.Close();
    });

    [Fact]
    public Task What_is_dragged_comes_along_when_the_camera_flies() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.View.Focus();
        d.Session.Select([d.CrateIndex]);
        HeadlessUi.Pump(5);
        d.Window.MouseDown(d.On(new(200, 5.25f, 200)), MouseButton.Left);
        d.Window.MouseMove(d.On(new(200, 5.25f, 203)));
        d.Window.MouseMove(d.On(new(200, 5.25f, 204)));
        var at = d.Yard.At(d.CrateIndex);
        d.Press(PhysicalKey.W);
        var from = d.Eye;
        for (int i = 0; i < 5; i++) d.View.Fly(0.1f);
        var by = d.Eye - from;
        var now = d.Yard.At(d.CrateIndex);
        Assert.True(by.Z > 2, $"flew {by}");
        Assert.True(MathF.Abs(now.Z - at.Z - by.Z) < 0.05f && MathF.Abs(now.X - at.X) < 0.05f, $"crate from {at} to {now}, camera by {by}");
        // Switched after flying: the start counts from where the camera was then, so nothing jumps.
        d.Press(PhysicalKey.Quote);
        Assert.True(Vector3.Distance(now, d.Yard.At(d.CrateIndex)) < 0.3f, $"crate jumped from {now} to {d.Yard.At(d.CrateIndex)}");
        d.Release(PhysicalKey.Quote);
        d.Release(PhysicalKey.W);
        d.Press(PhysicalKey.Escape);
        Assert.Equal(200, d.Yard.At(d.CrateIndex).Z, 3);
        d.Window.Close();
    });

    [Fact]
    public Task Keys_work_after_a_click_in_a_panel_but_not_while_typing() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.Session.Select([d.CrateIndex]);
        HeadlessUi.Pump(5);
        IInputElement? Focused() => d.Window.FocusManager!.GetFocusedElement();

        // Typing in a search field: the letters are text, the scene does nothing.
        var search = d.Window.GetVisualDescendants().OfType<HierarchyView>().Single().GetVisualDescendants().OfType<TextBox>().First();
        search.Focus();
        d.Press(PhysicalKey.W);
        d.Press(PhysicalKey.Digit3);
        Assert.Same(search, Focused());
        Assert.False(d.View.Fly(0.1f));
        Assert.Equal(EditTool.Move, d.Session.Tool);
        d.Release(PhysicalKey.W);
        d.Release(PhysicalKey.Digit3);

        // A list, a check box or a button was clicked last: the scene takes its keys, and only those.
        var box = d.Window.GetVisualDescendants().OfType<InspectorView>().Single().GetVisualDescendants().OfType<CheckBox>().First(c => c.IsEffectivelyVisible);
        box.Focus();
        d.Press(PhysicalKey.ArrowDown);
        d.Release(PhysicalKey.ArrowDown);
        Assert.Same(box, Focused());
        d.Press(PhysicalKey.W);
        Assert.Same(d.View, Focused());
        Assert.True(d.View.Fly(0.1f));

        // Going into a text field with the key still down stops it.
        search.Focus();
        Assert.False(d.View.Fly(0.1f));
        d.Release(PhysicalKey.W);

        // A value typed in the Inspector: Enter applies it and the keys fly again.
        var field = d.Window.GetVisualDescendants().OfType<InspectorView>().Single().GetVisualDescendants().OfType<NumberField>().First(f => f.IsEffectivelyVisible && f.Text == "200.00");
        var text = field.GetVisualDescendants().OfType<TextBox>().Single();
        text.Focus();
        text.Text = "210";
        d.Press(PhysicalKey.Enter);
        Assert.Equal(210, d.Yard.At(d.CrateIndex).X, 2);
        Assert.Same(d.View, Focused());
        d.Window.Close();
    });
}
