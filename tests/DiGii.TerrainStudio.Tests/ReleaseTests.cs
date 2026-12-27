using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.App.Views;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>What the installed program does besides editing: newer versions, the first start, About.</summary>
public class ReleaseTests
{
    private sealed class FakeUpdates : IUpdates
    {
        public bool CanUpdate { get; set; } = true;
        public bool RunsTwice { get; set; }
        public NewVersion? Newer { get; set; } = new("0.9.1", ["Shapefiles in and out from one window", "Picture of the terrain as PNG, JPG or TIF"]);
        public Exception? Fails { get; set; }
        public List<string> Did { get; } = [];
        public Task<NewVersion?> LookAsync(bool tests) { Did.Add(tests ? "look for tests" : "look"); return Fails is { } e ? Task.FromException<NewVersion?>(e) : Task.FromResult(Newer); }
        public Task LoadAsync(Action<int> percent) { Did.Add("load"); return Fails is { } e ? Task.FromException(e) : Task.CompletedTask; }
        public void InstallAtExit(bool restart) => Did.Add(restart ? "install, restart" : "install");
    }

    private static void Shoot(Window w, string name)
    {
        if (Environment.GetEnvironmentVariable("DTS_TEST_SHOTS") is not { Length: > 0 } folder) return;
        HeadlessUi.Pump(5);
        w.CaptureRenderedFrame()?.Save(Path.Combine(folder, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }

    [Fact]
    public void News_are_the_lines_of_the_list()
    {
        Assert.Equal(["Roads - Fix a junction", "A link and code"], VelopackUpdates.NewsIn("## Change Log\r\n\r\n**FIXED:**\r\n\r\n- Roads - Fix a junction (#12)\r\n* **A** [link](https://x.y/z) and `code`\r\nNot this\r\n"));
        Assert.Empty(VelopackUpdates.NewsIn(null));
    }

    [Fact]
    public async Task A_connection_that_breaks_off_is_tried_again()
    {
        List<double> waited = [];
        async Task<int> Try(int breaks, Exception with)
        {
            int asked = 0;
            waited.Clear();
            return await VelopackUpdates.TryAsync(() => ++asked <= breaks ? Task.FromException<int>(with) : Task.FromResult(asked), t => { waited.Add(t.TotalSeconds); return Task.CompletedTask; });
        }
        var cut = new HttpRequestException("The SSL connection could not be established, see inner exception.", new IOException("reset"));
        Assert.Equal(1, await Try(0, cut));
        Assert.Equal(4, await Try(3, cut));
        Assert.Equal([1, 2, 3], waited);
        Assert.Equal(2, await Try(1, new HttpIOException(HttpRequestError.ResponseEnded)));
        Assert.Equal(2, await Try(1, new IOException("reset", new System.Net.Sockets.SocketException(10054))));
        Assert.Same(cut, await Assert.ThrowsAsync<HttpRequestException>(() => Try(99, cut))); // gives up in the end
        Assert.Equal(4, waited.Count);

        // GitHub said no, or the disk is full: the same again would come of it.
        await Assert.ThrowsAsync<HttpRequestException>(() => Try(1, new HttpRequestException("limit", null, System.Net.HttpStatusCode.Forbidden)));
        await Assert.ThrowsAsync<IOException>(() => Try(1, new IOException("There is not enough space on the disk.")));
        Assert.Empty(waited);
    }

    [Fact]
    public Task A_newer_version_is_loaded_and_installed_when_the_program_ends() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var from = new FakeUpdates();
        var session = new EditorSession(HeadlessUi.Settings(t));
        var u = new UpdatesViewModel(session, new FakeDialogs(), from);
        Assert.False(u.HasNote);
        u.Finish(); // nothing to install yet
        await u.StartAsync();
        Assert.Equal(["look", "load"], from.Did);
        Assert.Equal((UpdateState.Ready, true, "Version 0.9.1 is ready"), (u.State, u.HasNote, u.NoteText));
        u.Finish();
        Assert.Equal("install", from.Did[^1]);

        // Restart now: the window is asked to close, and only then it is exchanged.
        int asked = 0;
        u.RestartWanted += () => asked++;
        from.RunsTwice = true;
        await u.GoCommand.ExecuteAsync(null);
        Assert.Equal((0, false), (asked, u.WantsRestart));
        Assert.Contains("twice", u.SubTitle);
        int before = from.Did.Count;
        u.Finish(); // the other one may have unsaved work
        Assert.Equal(before, from.Did.Count);
        from.RunsTwice = false;
        await u.GoCommand.ExecuteAsync(null);
        Assert.Equal((1, true), (asked, u.WantsRestart));
        u.Finish();
        Assert.Equal("install, restart", from.Did[^1]);
    });

    [Fact]
    public Task The_settings_say_what_happens_with_newer_versions() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var settings = HeadlessUi.Settings(t);
        var from = new FakeUpdates();
        var u = new UpdatesViewModel(new EditorSession(settings), new FakeDialogs(), from) { WishIndex = 2 };
        await u.StartAsync();
        Assert.Empty(from.Did);

        (u.WishIndex, u.TestVersions) = (1, true);
        await u.StartAsync();
        Assert.Equal(["look for tests"], from.Did);
        Assert.Equal((UpdateState.Found, "Version 0.9.1 is out", "Install"), (u.State, u.NoteText, u.GoText));
        u.Finish();
        Assert.Single(from.Did);
        await u.GoCommand.ExecuteAsync(null);
        Assert.Equal(UpdateState.Ready, u.State);
        var kept = AppSettings.Load(settings.FilePath);
        Assert.Equal((UpdateWish.Tell, true), (kept.Updates, kept.TestVersions));

        // Without a network it says so, and one can look again.
        from.Fails = new HttpRequestException("no network");
        var off = new UpdatesViewModel(new EditorSession(settings), new FakeDialogs(), from);
        await off.StartAsync();
        Assert.Equal((UpdateState.Failed, "GitHub could not be reached", false), (off.State, off.StateText, off.HasNote));
        (from.Fails, from.Newer) = (null, null);
        await off.LookCommand.ExecuteAsync(null);
        Assert.StartsWith("You have it, looked today at", off.StateText);

        // Built from the source there is nothing to exchange.
        from.CanUpdate = false;
        var own = new UpdatesViewModel(new EditorSession(settings), new FakeDialogs(), from);
        await own.StartAsync();
        Assert.Equal(UpdateState.NotLooked, own.State);
        Assert.False(own.LookCommand.CanExecute(null));
    });

    [Fact]
    public Task The_note_in_the_title_bar_and_the_settings_page() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var from = new FakeUpdates();
        var dialogs = new FakeDialogs();
        var model = new MainWindowViewModel(new EditorSession(HeadlessUi.Settings(t)), dialogs, from);
        var w = new MainWindow { Width = 1600, Height = 940, DataContext = model };
        w.Show();
        HeadlessUi.Pump(5);
        var note = w.FindControl<Button>("NewVersion")!;
        Assert.False(note.IsEffectivelyVisible);
        await model.Updates.StartAsync();
        HeadlessUi.Pump(5);
        Assert.True(note.IsEffectivelyVisible);
        Shoot(w, "release-note");
        model.Updates.FlipCommand.Execute(null);
        HeadlessUi.Pump(5);
        Shoot(w, "release-note-open");
        Assert.True(model.Updates.IsOpen);

        model.SettingsCommand.Execute("Updates");
        var s = new SettingsWindow { DataContext = dialogs.SettingsShown };
        s.Show();
        HeadlessUi.Pump(5);
        Assert.True(s.FindControl<ScrollViewer>("UpdatesPage")!.IsEffectivelyVisible);
        Assert.Equal("0.9.1, installed when you close", s.FindControl<TextBlock>("NewestText")!.Text);
        Shoot(s, "release-settings");
        s.Close();

        // Restart now closes the window.
        bool closed = false;
        w.Closed += (_, _) => closed = true;
        await model.Updates.GoCommand.ExecuteAsync(null);
        HeadlessUi.Pump(3);
        Assert.True(closed);
    });

    [Fact]
    public Task The_first_start_says_what_was_found() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var settings = HeadlessUi.Settings(t);
        settings.ProjectDrive = t.Path;
        var session = new EditorSession(settings);
        var dialogs = new FakeDialogs();
        int seen = 0;
        dialogs.OnFirstStart = async form =>
        {
            seen++;
            var w = new FirstStartWindow { DataContext = form };
            w.Show();
            await form.Looked;
            Assert.False(form.HasFiles);
            Assert.StartsWith("There is no folder a3 in", form.FilesText);
            Shoot(w, "release-first-missing");
            var drive = Directory.CreateDirectory(Path.Combine(t.Path, "drive")).FullName;
            Directory.CreateDirectory(Path.Combine(drive, "a3"));
            dialogs.Answers.Enqueue(drive);
            await form.ChooseCommand.ExecuteAsync("drive");
            Assert.True(form.HasFiles);
            Assert.StartsWith(drive, w.FindControl<TextBlock>("FilesLine")!.Text);
            Shoot(w, "release-first");
            w.Close();
        };
        var model = new MainWindowViewModel(session, dialogs);
        await model.FirstStartAsync();
        await model.FirstStartAsync(); // once is enough
        Assert.Equal(1, seen);
        Assert.True(AppSettings.Load(settings.FilePath).FirstStartDone);
    });

    [Fact]
    public Task About_tells_the_version_and_nothing_private() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var dialogs = new FakeDialogs();
        var model = new MainWindowViewModel(new EditorSession(HeadlessUi.Settings(t)), dialogs);
        await model.AboutCommand.ExecuteAsync(null);
        var form = dialogs.AboutShown!;
        var w = new AboutWindow { DataContext = form };
        w.Show();
        HeadlessUi.Pump(5);
        Shoot(w, "release-about");
        await form.CopyCommand.ExecuteAsync(null);
        Assert.Contains(UpdatesViewModel.Version, dialogs.Copied);
        foreach (var secret in new[] { Environment.UserName, Environment.MachineName, t.Path }) Assert.DoesNotContain(secret, dialogs.Copied!, StringComparison.OrdinalIgnoreCase);
        form.ReportCommand.Execute(null);
        Assert.EndsWith("/issues/new/choose", dialogs.PageOpened);
        w.Close();
    });

    [Fact]
    public void The_log_of_the_start_before_is_kept()
    {
        using var t = new TempFolder();
        var first = new EditorSession(HeadlessUi.Settings(t));
        first.Info("the first start");
        EditorSession.LogCrash(new InvalidOperationException("went wrong"));
        var second = new EditorSession(HeadlessUi.Settings(t));
        second.Info("the second start");
        var before = File.ReadAllText(second.LogBefore);
        Assert.Contains("the first start", before);
        Assert.Contains("went wrong", before);
        Assert.DoesNotContain("the first start", File.ReadAllText(second.LogFile));
    }
}
