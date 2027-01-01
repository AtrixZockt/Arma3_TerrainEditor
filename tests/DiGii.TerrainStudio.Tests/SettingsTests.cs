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
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Rendering;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>File › Settings: folders, graphics, camera and keys, and the safety copies.</summary>
public class SettingsTests
{
    // ---- Keys ----

    [Fact]
    public void A_key_is_stored_by_place_or_letter()
    {
        foreach (var key in KeyMap.All)
        {
            var stroke = KeyMap.FirstOf(key);
            Assert.Equal(stroke, KeyStroke.Parse(stroke.Stored));
            Assert.Null(KeyMap.Refusal(key, stroke));
        }
        Assert.Equal("@W", KeyMap.FirstOf(StudioKey.Forward).Stored);
        Assert.Equal("Ctrl+Shift+S", KeyMap.FirstOf(StudioKey.SaveAs).Stored);
        foreach (var bad in new[] { "", "Ctrl+", "Hyper+S", "@Nowhere", "Nonsense", null }) Assert.Null(KeyStroke.Parse(bad));

        // What a settings file holds that cannot be used is left out, the rest counts.
        var map = new KeyMap(new Dictionary<string, string> { ["Forward"] = "@I", ["Nothing"] = "@J", ["Back"] = "rubbish", ["Save"] = "Alt+S", ["Check"] = "F9" });
        Assert.Equal(["Check", "Forward"], map.Changed.Keys.Order());
        Assert.Equal("I", map.Text(StudioKey.Forward));
        Assert.Equal(new KeyGesture(Key.F9), map.Gestures["Check"]);
        Assert.False(map.Gestures.ContainsKey("Forward"));
    }

    [Fact]
    public void Two_commands_on_one_key_are_told_and_some_keys_are_refused()
    {
        var map = KeyMap.Default.With(StudioKey.Focus, KeyStroke.Of(Key.M));
        Assert.Equal([StudioKey.SwitchView], map.Also(StudioKey.Focus));
        Assert.Equal([StudioKey.Focus], map.Also(StudioKey.SwitchView));
        // By place and by letter count as the same key where the same is printed on them.
        Assert.Equal([StudioKey.Terrain], KeyMap.Default.With(StudioKey.Tool1, KeyStroke.At(PhysicalKey.T)).Also(StudioKey.Tool1));
        Assert.Empty(KeyMap.Default.Also(StudioKey.Undo));

        Assert.NotNull(KeyMap.Refusal(StudioKey.Forward, new(PhysicalKey.W, Key.None, KeyModifiers.Control)));
        Assert.NotNull(KeyMap.Refusal(StudioKey.Forward, KeyStroke.At(PhysicalKey.ArrowUp)));
        Assert.NotNull(KeyMap.Refusal(StudioKey.Focus, KeyStroke.Of(Key.Delete)));
        Assert.NotNull(KeyMap.Refusal(StudioKey.Check, KeyStroke.Of(Key.F1)));
        Assert.Null(KeyMap.FromPress(StudioKey.Save, PhysicalKey.ControlLeft, Key.LeftCtrl, KeyModifiers.Control)); // the rest is to come
        Assert.Equal(StudioKey.Faster, KeyMap.All.Single(k => KeyMap.FromPress(k, PhysicalKey.ShiftLeft, Key.LeftShift, KeyModifiers.Shift) is not null));
    }

    private sealed class Desk
    {
        public Desk(TempFolder t)
        {
            Yard = new SnappingTests.Yard(t);
            Crate = Yard.Add(SnappingTests.Crate, 200, 200);
            Session = Yard.Open();
            Model = new MainWindowViewModel(Session, Dialogs);
            for (int i = 0; i < 3; i++) Dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
            Window = new MainWindow { Width = 1600, Height = 940, DataContext = Model };
            Window.Show();
            HeadlessUi.Pump(20);
            View = Window.GetVisualDescendants().OfType<TerrainViewport>().Single();
            View.Camera.LookAt(new Vector3(200, 6, 206), 0, -0.9f, 26);
        }

        public SnappingTests.Yard Yard { get; }
        public int Crate { get; }
        public EditorSession Session { get; }
        public FakeDialogs Dialogs { get; } = new();
        public MainWindowViewModel Model { get; }
        public MainWindow Window { get; }
        public TerrainViewport View { get; }

        /// <summary>Opens the settings window on a page.</summary>
        public (SettingsWindow Window, SettingsViewModel Form) Settings(string page)
        {
            Model.SettingsCommand.Execute(page);
            var w = new SettingsWindow { DataContext = Dialogs.SettingsShown! };
            w.Show();
            HeadlessUi.Pump(5);
            return (w, Dialogs.SettingsShown!);
        }

        public void Press(PhysicalKey key, RawInputModifiers m = RawInputModifiers.None) { Window.KeyPressQwerty(key, m); Window.KeyReleaseQwerty(key, m); HeadlessUi.Pump(1); }
        public AppSettings Stored => AppSettings.Load(Session.Settings.FilePath);
    }

    private static Button KeyButton(SettingsWindow w, StudioKey key) =>
        w.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("key") && b.DataContext is KeyRow r && r.Key == key);

    [Fact]
    public Task A_key_is_set_in_the_window_and_works_in_the_editor() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        var (w, form) = d.Settings("Keys");
        void Set(StudioKey key, PhysicalKey press, RawInputModifiers m = RawInputModifiers.None)
        {
            KeyButton(w, key).Focus(); // as a click does
            KeyButton(w, key).Command!.Execute(null);
            HeadlessUi.Pump(2);
            Assert.Equal("Press a key…", KeyButton(w, key).Content);
            w.KeyPressQwerty(press, m);
            w.KeyReleaseQwerty(press, m);
            HeadlessUi.Pump(2);
            Assert.Null(form.Waiting);
        }

        Set(StudioKey.Forward, PhysicalKey.I);
        Set(StudioKey.Terrain, PhysicalKey.K);
        Set(StudioKey.Duplicate, PhysicalKey.B, RawInputModifiers.Control);
        Assert.Equal("I", KeyButton(w, StudioKey.Forward).Content);
        Assert.Equal(["Duplicate", "Forward", "Terrain"], d.Stored.Keys.Keys.Order());

        // The scene, the shortcuts, the menu and the tooltips follow at once.
        d.View.Focus();
        d.Press(PhysicalKey.K);
        Assert.Equal(EditTool.Sculpt, d.Session.Tool);
        d.Press(PhysicalKey.K);
        d.Press(PhysicalKey.T);
        Assert.Equal(EditTool.Move, d.Session.Tool);
        d.Window.KeyPressQwerty(PhysicalKey.I, RawInputModifiers.None);
        float z = d.View.Camera.Position.Z;
        Assert.True(d.View.Fly(0.1f) && d.View.Camera.Position.Z > z);
        d.Window.KeyReleaseQwerty(PhysicalKey.I, RawInputModifiers.None);
        d.Window.KeyPressQwerty(PhysicalKey.W, RawInputModifiers.None);
        Assert.False(d.View.Fly(0.1f));
        d.Window.KeyReleaseQwerty(PhysicalKey.W, RawInputModifiers.None);
        d.Session.Select([d.Crate]);
        int count = d.Yard.World.LiveObjectCount;
        d.Press(PhysicalKey.D, RawInputModifiers.Control);
        Assert.Equal(count, d.Yard.World.LiveObjectCount);
        d.Press(PhysicalKey.B, RawInputModifiers.Control);
        Assert.Equal(count + 1, d.Yard.World.LiveObjectCount);
        Assert.Contains(d.Model.Hints, h => h.ToString()!.Contains("I A S D"));

        // Refused, given up, on a key in use, and back again.
        KeyButton(w, StudioKey.Focus).Focus();
        KeyButton(w, StudioKey.Focus).Command!.Execute(null);
        Assert.NotNull(form.Waiting);
        w.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Assert.Equal("F", form.Keys.Text(StudioKey.Focus));
        Assert.True(w.IsVisible && form.Waiting is null);
        Set(StudioKey.Back, PhysicalKey.ArrowDown);
        KeyRow Row(StudioKey key) => form.KeyGroups.SelectMany(g => g.Rows).Single(r => r.Key == key);
        Assert.Contains("arrow keys", Row(StudioKey.Back).Note);
        Set(StudioKey.Focus, PhysicalKey.M);
        Assert.Equal("also Scene or map", Row(StudioKey.Focus).Note);
        EditorWindowTests.Shot(w, "settings-keys.png");
        Set(StudioKey.Focus, PhysicalKey.F); // the first one again: no change to keep
        Assert.False(Row(StudioKey.Focus).IsChanged);
        Row(StudioKey.Terrain).ResetCommand.Execute(null);
        Assert.Equal("T", form.Keys.Text(StudioKey.Terrain));
        form.ResetKeysCommand.Execute(null);
        Assert.Empty(d.Stored.Keys);

        // Searching by name and by key.
        form.Search = "f7";
        Assert.Equal([StudioKey.Check], form.KeyGroups.SelectMany(g => g.Rows).Where(r => r.IsShown).Select(r => r.Key));
        form.Search = "zones";
        Assert.Equal("Tools", Assert.Single(form.KeyGroups, g => g.IsShown).Title);
        form.Search = "xyz";
        Assert.True(form.NothingFound);
        w.Close();
        d.Window.Close();
    });

    [Fact]
    public Task Typing_is_text_whatever_the_keys_are() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.Session.Keys = d.Session.Keys.With(StudioKey.Check, KeyStroke.Of(Key.K)).With(StudioKey.Undo, KeyStroke.Of(Key.U));
        d.Session.Select([d.Crate]);
        d.Session.DuplicateSelection();
        int count = d.Yard.World.LiveObjectCount;
        var search = d.Window.GetVisualDescendants().OfType<HierarchyView>().Single().GetVisualDescendants().OfType<TextBox>().First();
        search.Focus();
        d.Press(PhysicalKey.U);
        d.Press(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(count, d.Yard.World.LiveObjectCount);
        d.View.Focus();
        d.Press(PhysicalKey.U);
        Assert.Equal(count - 1, d.Yard.World.LiveObjectCount);
        d.Window.Close();
    });

    [Fact]
    public Task All_the_rest_and_cut() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        int second = d.Yard.Add(SnappingTests.Crate, 220, 200), hidden = d.Yard.Add(SnappingTests.Crate, 240, 200), locked = d.Yard.Add(SnappingTests.Crate, 260, 200);
        var w = d.Yard.World;
        w.Layers.Add(new("hidden") { Visible = false });
        w.Layers.Add(new("locked") { Locked = true });
        w.Objects[hidden] = w.Objects[hidden] with { Layer = w.Layers.Count - 2 };
        w.Objects[locked] = w.Objects[locked] with { Layer = w.Layers.Count - 1 };
        d.View.Focus();
        d.Press(PhysicalKey.A, RawInputModifiers.Control);
        Assert.Equal([d.Crate, second], d.Session.Selection);
        Assert.Empty(d.View.HeldKeys); // A alone flies
        d.Session.Select([second]);
        d.Press(PhysicalKey.I, RawInputModifiers.Control);
        Assert.Equal([d.Crate], d.Session.Selection);
        d.Press(PhysicalKey.X, RawInputModifiers.Control);
        Assert.True(w.Objects[d.Crate].Deleted);
        d.Press(PhysicalKey.V, RawInputModifiers.Control);
        Assert.Equal(4, w.LiveObjectCount);
        Assert.False(w.Objects[d.Session.Selection.Single()].Deleted);
        d.Window.Close();
    });

    // ---- The pages ----

    [Fact]
    public Task Every_page_shows_its_texts_in_full() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.Session.FrameText = "2.7 ms a frame, 13,504 objects in view, 203 MB on the graphics card";
        foreach (var page in new[] { "General", "Graphics", "Camera", "Keys" })
        {
            var (w, form) = d.Settings(page);
            Assert.Equal(page, form.Page);
            var texts = w.GetVisualDescendants().OfType<TextBlock>().Where(b => b.IsEffectivelyVisible && b.Text is { Length: > 0 }).ToArray();
            Assert.True(texts.Length > 10, page);
            Assert.All(texts, b => Assert.False(b.TextLayout.TextLines.Any(l => l.HasCollapsed), $"{page}: \"{b.Text}\" is cut off"));
            EditorWindowTests.Shot(w, $"settings-{page.ToLowerInvariant()}.png");
            w.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.False(w.IsVisible);
        }
        // The frame time in the status bar opens the graphics page.
        var time = d.Window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "FrameTime");
        time.Command!.Execute(time.CommandParameter);
        Assert.Equal("Graphics", d.Dialogs.SettingsShown!.Page);
        d.Window.Close();
    });

    [Fact]
    public Task Graphics_change_the_views_at_once_and_stay() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        var (w, form) = d.Settings("Graphics");
        int told = 0;
        d.Session.GraphicsChanged += () => told++;
        Assert.True(form.IsMedium);
        form.PresetCommand.Execute("High");
        Assert.Equal(GraphicsQuality.High.ObjectDistance, d.Session.View.ObjectDrawDistance);
        form.Distance = "4500";
        form.EdgesIndex = 0;
        form.LookIndex = 1;
        Assert.Equal((4500f, 1, false), (d.Session.Settings.Graphics.Quality.ObjectDistance, d.Session.Settings.Graphics.Quality.Antialiasing, d.Session.Settings.Graphics.Quality.AsInGame));
        Assert.Equal(4500, d.Session.View.ObjectDrawDistance);
        Assert.Equal(4, told);
        Assert.True(form.DistanceChanged && form.EdgesChanged && form.LookChanged && !form.TextureChanged);
        Assert.Equal("High*", form.HighText);
        EditorWindowTests.Shot(w, "settings-graphics-changed.png");
        form.Distance = "999999";
        Assert.Equal("12000", form.Distance);
        form.Distance = "many";
        Assert.Equal("12000", form.Distance);
        form.ShadowsUpTo = "9000";
        Assert.Equal(("2000", 2000f, true), (form.ShadowsUpTo, d.Session.View.ShadowDistance, form.ShadowsUpToChanged));
        form.ShadowsUpTo = "0";
        Assert.Equal(0, d.Session.View.ShadowDistance);
        form.Relief = false;
        Assert.True(!d.Session.View.GroundRelief && form.ReliefChanged);
        form.ResetCommand.Execute("relief");
        Assert.True(d.Session.View.GroundRelief);
        form.ResetCommand.Execute("shadows");
        form.ResetCommand.Execute("distance");
        form.ResetCommand.Execute("look");
        form.ResetCommand.Execute("edges");
        Assert.Equal("High", form.HighText);
        // Every value shown is the preset's, and the sliders do not move it by themselves.
        Assert.Equal(GraphicsQuality.High, d.Session.Settings.Graphics.Quality);
        w.Close(); // writes what waits
        Assert.Equal(("High", GraphicsQuality.High), (d.Stored.Graphics.Preset, d.Stored.Graphics.Quality));
        d.Window.Close();
    });

    [Fact]
    public Task The_camera_flies_and_looks_as_set() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        var (w, form) = d.Settings("Camera");
        float usual = d.View.FlyingSpeed();
        form.Speed = "200";
        Assert.Equal(2 * usual, d.View.FlyingSpeed(), 3);
        form.SlowNearGround = false;
        Assert.Equal(120, d.View.FlyingSpeed(), 3);
        d.View.Camera.Position += new Vector3(0, 500, 0);
        Assert.Equal(120, d.View.FlyingSpeed(), 3);
        form.Field = "80";
        Assert.Equal(80 * MathF.PI / 180, d.View.Camera.FieldOfView, 4);

        float Turn(float dy)
        {
            var centre = d.View.TranslatePoint(new(d.View.Bounds.Width / 2, d.View.Bounds.Height / 2), d.Window)!.Value;
            float before = d.View.Camera.Pitch;
            d.Window.MouseDown(centre, MouseButton.Right);
            d.Window.MouseMove(centre + new Point(0, dy));
            d.Window.MouseUp(centre + new Point(0, dy), MouseButton.Right);
            return d.View.Camera.Pitch - before;
        }
        float down = Turn(20);
        Assert.True(down < 0);
        d.View.Camera.LookAt(new Vector3(200, 6, 206), 0, -0.7f, 26);
        form.MouseSpeed = "50";
        form.SwapUpDown = true;
        Assert.Equal(-down / 2, Turn(20), 3);
        form.KeepHeight = false;
        Assert.False(d.Session.KeepCameraHeight);
        EditorWindowTests.Shot(w, "settings-camera-changed.png");
        w.Close();
        var kept = d.Stored;
        Assert.Equal((200f, false, 50f, true, 80f, false), (kept.Camera.Speed, kept.Camera.SlowNearGround, kept.Camera.MouseSpeed, kept.Camera.SwapUpDown, kept.Camera.FieldOfView, kept.KeepCameraHeight));
        d.Window.Close();
    });

    [Fact]
    public Task Folders_are_checked_before_they_are_taken() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        var (w, form) = d.Settings("General");
        form.ProjectDrive = t.File("missing");
        Assert.Contains("no folder", form.FolderNote);
        Assert.False(form.ProjectDriveChanged);
        Directory.CreateDirectory(t.File("Other"));
        d.Dialogs.Answers.Enqueue(t.File("Other"));
        await form.ChooseCommand.ExecuteAsync("drive");
        Assert.Equal(t.File("Other"), form.ProjectDrive);
        Assert.Contains("no folder a3", form.FolderNote);
        form.ResetCommand.Execute("drive");
        Assert.Equal(d.Yard.Drive.Root, form.ProjectDrive);

        form.ArmaFolder = t.File("Other");
        Assert.Contains("Arma 3 is not in", form.FolderNote);
        Directory.CreateDirectory(Path.Combine(t.File("Other"), "Addons"));
        form.ArmaFolder = t.File("Other") + "\\";
        Assert.Equal(t.File("Other"), form.ArmaFolder);
        Assert.Equal(t.File("Other"), d.Session.Settings.ArmaFolder);

        form.AddonFolder = "/z/tag/addons/";
        Assert.Equal(@"z\tag\addons", form.AddonFolder);
        form.AddonFolder = @"C:\elsewhere";
        Assert.Equal(@"z\tag\addons", form.AddonFolder);
        form.BackupsKept = "3";
        form.SafetyMinutes = "0";
        w.Close();
        var kept = d.Stored;
        Assert.Equal((@"z\tag\addons", 3, 1), (kept.AddonPrefix, kept.BackupsKept, kept.SafetyMinutes));
        d.Session.Settings.SafetyCopies = false;
        d.Session.ApplySafety();
        d.Window.Close();
    });

    // ---- Safety copies ----

    [Fact]
    public Task A_safety_copy_is_written_only_while_something_is_unsaved() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var yard = new SnappingTests.Yard(t);
        int crate = yard.Add(SnappingTests.Crate, 200, 200);
        var s = yard.Open();
        var project = t.File("yard.dtsproj");
        await s.SaveAsync(project);
        Assert.False(await s.WriteSafetyCopyAsync());
        s.Select([crate]);
        s.DuplicateSelection();
        Assert.True(await s.WriteSafetyCopyAsync());
        Assert.False(await s.WriteSafetyCopyAsync()); // nothing new since
        Assert.Single(Directory.GetFiles(s.SafetyFolder, "*.dtsproj"));
        Assert.Empty(s.FindSafetyCopies()); // this program still runs: no crash
        s.DuplicateSelection();
        Assert.True(await s.WriteSafetyCopyAsync());
        Assert.Single(Directory.GetFiles(s.SafetyFolder, "*.dtsproj")); // the same file again
        Assert.True(s.IsDirty);
        await s.SaveAsync(project);
        Assert.Empty(Directory.GetFiles(s.SafetyFolder));
    });

    [Fact]
    public Task After_a_crash_the_copy_opens_in_the_place_of_its_project() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var yard = new SnappingTests.Yard(t);
        int crate = yard.Add(SnappingTests.Crate, 200, 200);
        var s = yard.Open();
        var project = t.File("yard.dtsproj");
        await s.SaveAsync(project);
        s.Select([crate]);
        s.DuplicateSelection();
        Assert.True(await s.WriteSafetyCopyAsync());
        // As if another program had written it, one that is gone.
        var note = Directory.GetFiles(s.SafetyFolder, "*.json").Single();
        File.WriteAllText(note, File.ReadAllText(note).Replace($"\"Process\":{Environment.ProcessId}", "\"Process\":-5"));
        var asLeft = File.ReadAllBytes(project);

        var dialogs = new FakeDialogs();
        var next = new EditorSession(s.Settings) { Dialogs = dialogs };
        Assert.False(await next.OfferSafetyCopiesAsync()); // "later"
        Assert.Equal(1, dialogs.Chosen);
        Assert.Contains("unsaved changes", dialogs.Confirmed);
        dialogs.Choices.Enqueue(true);
        Assert.True(await next.OfferSafetyCopiesAsync());
        Assert.Equal((project, true, 2), (next.ProjectPath, next.IsDirty, next.Terrain!.World.LiveObjectCount));
        Assert.DoesNotContain(next.Settings.Recent, r => r.Path.Contains("safety"));
        Assert.Equal(asLeft, File.ReadAllBytes(project));
        await next.SaveAsync(next.ProjectPath!);
        Assert.False(next.IsDirty);
        Assert.Empty(Directory.GetFiles(next.SafetyFolder));
        Assert.Equal(2, ProjectFile.Load(project).World.LiveObjectCount);
    });

    [Fact]
    public Task The_last_terrain_opens_only_when_asked_for() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var s = new SnappingTests.Yard(t).Open();
        var project = t.File("yard.dtsproj");
        await s.SaveAsync(project);
        Assert.Null(s.LastTerrain);
        s.Settings.OpenLastTerrain = true;
        Assert.Equal(project, s.LastTerrain);
        File.Delete(project);
        Assert.Null(s.LastTerrain);
    });
}
