using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

public partial class MainWindow : Window, IFileDialogs
{
    static MainWindow() => KeyDownEvent.AddClassHandler<Window>((w, e) =>
    {
        // F1 in any window of the program: the page about it.
        if (e.Key != Key.F1 || e.KeyModifiers != KeyModifiers.None || e.Handled) return;
        var main = w;
        while (main is not (null or MainWindow)) main = main.Owner as Window;
        if (main is not MainWindow { Model: { } model }) return;
        model.GuideCommand.Execute(GuideWindow.PageOf(w));
        e.Handled = true;
    });

    public MainWindow()
    {
        InitializeComponent();
        KeyDown += OnKeyDown;
        // Back from a text editor: what the config says about the airfields may be new.
        Activated += (_, _) => { if (Model?.Session is { IsAirfields: true } s) _ = s.SyncAirfieldsAsync(); };
        AddHandler(KeyUpEvent, (_, e) => { if (Model is { } m && m.Session.Keys.IsKey(StudioKey.SwitchView, e)) m.Session.Shared.SwitchHeld = false; }, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    // ---- The window's own title bar ----

    private void OnMinimise(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximise(object? sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty && MaximiseGlyph is not null)
            MaximiseGlyph.Data = WindowState == WindowState.Maximized ? Icons.Restore : Icons.Maximise;
        // Windows took it out of full screen: the panels come back, too.
        if (change.Property == WindowStateProperty && WindowState is WindowState.Normal or WindowState.Maximized && fills && Model is { } m) m.Session.FullScreen = false;
    }

    private bool fills; // the whole screen
    private WindowState usual; // before that

    private void FillScreen(bool fill)
    {
        if (fill == fills) return;
        Classes.Set("full", fill);
        Panels.Margin = new Thickness(fill ? 0 : 3);
        if (fill)
        {
            usual = WindowState;
            WindowState = WindowState.FullScreen;
            fills = true;
        }
        else
        {
            fills = false;
            if (WindowState == WindowState.FullScreen) WindowState = usual;
        }
    }

    private void OnKeys(object? sender, RoutedEventArgs e) => _ = new KeysWindow(Model?.Session.Keys ?? KeyMap.Default).ShowDialog(this);

    private void OnOpenLog(object? sender, RoutedEventArgs e)
    {
        if (Model is { } m) ShowInShell(m.Session.LogFile);
    }

    /// <summary>Opens a file or folder with the program Windows has for it.</summary>
    internal static void ShowInShell(string path)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException) { }
    }

    private MainWindowViewModel? Model => DataContext as MainWindowViewModel;

    /// <summary>Menu shortcuts that work wherever the focus is (a text field keeps its own Ctrl+Z, C and V).</summary>
    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.F1 && e.KeyModifiers == KeyModifiers.Shift) { OnKeys(this, e); e.Handled = true; return; }
        if (Model is { } m && RunShortcut(m, e)) { e.Handled = true; return; }
        if (!e.Handled && Model is { ShowEditor: true } && !IsTyping && Scene is { } scene && scene.TakeKey(e)) { e.Handled = true; return; }
    }

    /// <summary>The commands of the menus that have a key. True when this was one that could be done.</summary>
    private bool RunShortcut(MainWindowViewModel m, KeyEventArgs e)
    {
        var keys = m.Session.Keys;
        bool inText = FocusManager?.GetFocusedElement() is TextBox, plain = !e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key is not (>= Key.F1 and <= Key.F24);
        // What is typed is text, and a text field has its own Ctrl+Z, C and V.
        if (plain && IsTyping || inText && e.KeyModifiers == KeyModifiers.Control && e.Key is Key.Z or Key.Y or Key.X or Key.C or Key.V or Key.A) return false;
        System.Windows.Input.ICommand? command =
            keys.Is(StudioKey.New, e) ? m.NewTerrainCommand : keys.Is(StudioKey.Open, e) ? m.OpenCommand : keys.Is(StudioKey.Save, e) ? m.SaveCommand : keys.Is(StudioKey.SaveAs, e) ? m.SaveAsCommand
            : m.ShowEditor && keys.Is(StudioKey.Check, e) ? m.CheckCommand : m.ShowEditor && keys.Is(StudioKey.Pack, e) ? m.PackCommand : m.ShowEditor && keys.Is(StudioKey.Play, e) ? m.PlayCommand
            : m.ShowEditor && keys.Is(StudioKey.Find, e) ? m.FindCommand
            : m.ShowEditor && keys.Is(StudioKey.FullScreen, e) ? m.FullScreenCommand
            : inText ? null
            : keys.Is(StudioKey.Undo, e) ? m.UndoCommand : keys.Is(StudioKey.Redo, e) || e.Key == Key.Z && e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift) ? m.RedoCommand
            : keys.Is(StudioKey.Cut, e) ? m.CutCommand : keys.Is(StudioKey.SelectAll, e) ? m.SelectAllCommand : keys.Is(StudioKey.Invert, e) ? m.InvertSelectionCommand
            : keys.Is(StudioKey.Copy, e) ? m.CopyCommand : keys.Is(StudioKey.Paste, e) ? m.PasteCommand : keys.Is(StudioKey.Duplicate, e) ? m.DuplicateCommand : keys.Is(StudioKey.Replace, e) ? m.ReplaceCommand
            : null;
        if (command?.CanExecute(null) != true) return false;
        command.Execute(null);
        return true;
    }

    /// <summary>The scene or the map; the one used last when both are in view.</summary>
    private TerrainViewport? Scene => this.GetVisualDescendants().OfType<TerrainViewport>().Where(v => v.IsEffectivelyVisible)
        .OrderByDescending(v => v.IsMap == (Model?.Session.Shared.Used == ViewKind.Map)).FirstOrDefault();

    /// <summary>Letters belong to what has the keyboard: a text field, an open menu or an open list to choose from.</summary>
    private bool IsTyping => FocusManager?.GetFocusedElement() is TextBox or MenuItem or ComboBoxItem or ComboBox { IsDropDownOpen: true };

    /// <summary>Gives the keyboard back to the scene, after a value was typed in a panel.</summary>
    internal bool FocusScene() => Model is { ShowEditor: true } && Scene is { } scene && scene.Focus();

    private static string? DroppedTerrain(DragEventArgs e) =>
        e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath())
            .FirstOrDefault(p => p is not null && (p.EndsWith(".wrp", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".dtsproj", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".tv4p", StringComparison.OrdinalIgnoreCase)));

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = DroppedTerrain(e) is null ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        if (Model is null || DroppedTerrain(e) is not { } path) return;
        e.Handled = true;
        await Model.Session.OpenAsync(path);
    }

    public async Task<string?> OpenFileAsync(string title, string filterName, IReadOnlyList<string> patterns)
    {
        var files = await Front.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(filterName) { Patterns = patterns }],
        });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    public async Task<IReadOnlyList<string>> OpenFilesAsync(string title, string filterName, IReadOnlyList<string> patterns)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType(filterName) { Patterns = patterns }],
        });
        return files.Select(f => f.TryGetLocalPath()).OfType<string>().ToArray();
    }

    public async Task<string?> SaveFileAsync(string title, string suggestedPath, string filterName, string pattern)
    {
        var folder = Path.GetDirectoryName(suggestedPath);
        IStorageFolder? start = null;
        if (folder is not null)
        {
            try { Directory.CreateDirectory(folder); start = await StorageProvider.TryGetFolderFromPathAsync(folder); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = Path.GetFileName(suggestedPath),
            SuggestedStartLocation = start,
            DefaultExtension = Path.GetExtension(pattern),
            FileTypeChoices = [new FilePickerFileType(filterName) { Patterns = [pattern] }],
            ShowOverwritePrompt = true,
        });
        return file?.TryGetLocalPath();
    }

    public async Task<SaveChoice> AskSaveChangesAsync(string what)
    {
        int a = await QuestionWindow.AskAsync(this, Tr("Unsaved changes"), Tr($"Save the changes to {what}?"), [Tr("Save"), Tr("Don't save"), Tr("Cancel")], 0);
        return a switch { 0 => SaveChoice.Save, 1 => SaveChoice.Discard, _ => SaveChoice.Cancel };
    }

    public Task<string?> AskTextAsync(string title, string label, string initial) => QuestionWindow.AskTextAsync(this, title, label, initial);

    public async Task<bool> ConfirmAsync(string title, string message, string confirmText)
        => await QuestionWindow.AskAsync(this, title, message, [confirmText, Tr("Cancel")], 1) == 0;

    public async Task<bool?> ChooseAsync(string title, string message, string yes, string no)
        => await QuestionWindow.AskAsync(this, title, message, [yes, no, Tr("Cancel")], 0) switch { 0 => true, 1 => false, _ => null };

    public Task NewTerrainAsync(NewTerrainViewModel form) => new NewTerrainWindow { DataContext = form }.ShowDialog(this);

    public Task PlantsAsync(PlantsWindowViewModel form) => new PlantsWindow { DataContext = form }.ShowDialog(this);
    public Task MaterialAsync(MaterialFormViewModel form) => new MaterialWindow { DataContext = form }.ShowDialog(this);
    public Task SurfaceAsync(SurfaceFormViewModel form) => new SurfaceWindow { DataContext = form }.ShowDialog(this);
    public Task RoadTypeAsync(RoadTypeFormViewModel form) => new RoadTypeWindow { DataContext = form }.ShowDialog(this);

    public Task ReplaceAsync(ReplaceViewModel form) => new ReplaceWindow { DataContext = form }.ShowDialog(this);

    public Task CompositionsAsync(CompositionsViewModel form) => new CompositionsWindow { DataContext = form }.ShowDialog(this);

    public Task UsedContentAsync(UsedContentViewModel form) => new UsedContentWindow { DataContext = form }.ShowDialog(this);

    public Task SatelliteAsync(SatelliteViewModel form) => new SatelliteWindow { DataContext = form }.ShowDialog(this);

    private SettingsWindow? settingsWindow;

    public void ShowSettings(SettingsViewModel form)
    {
        if (settingsWindow is { } open) { open.Activate(); return; }
        settingsWindow = new SettingsWindow { DataContext = form };
        settingsWindow.Closed += (_, _) => settingsWindow = null;
        settingsWindow.Show(this); // beside this one, which stays usable
    }

    private GuideWindow? guideWindow;

    public void ShowGuide(GuideViewModel form)
    {
        if (guideWindow is { } open)
        {
            if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
            open.Activate();
            return;
        }
        guideWindow = new GuideWindow { DataContext = form };
        guideWindow.Closed += (_, _) => guideWindow = null;
        guideWindow.Show(this); // beside this one, also while a window that asks something is open
    }

    public Task TerrainSettingsAsync(TerrainSettingsViewModel form) => new TerrainSettingsWindow { DataContext = form }.ShowDialog(this);

    /// <summary>The window in front: this one, or the one open above it, which asks something of its own.</summary>
    private Window Front => OwnedWindows.LastOrDefault(w => w.IsVisible && w is not GuideWindow && (w is not SettingsWindow || w.IsActive)) ?? this;

    public Task GenerateAsync(GeneratorViewModel form) => new GeneratorWindow { DataContext = form }.ShowDialog(Front);

    public Task CropAsync(CropViewModel form) => new CropWindow { DataContext = form }.ShowDialog(this);

    public Task ShapesAsync(ShapesViewModel form) => new ShapesWindow { DataContext = form }.ShowDialog(this);

    public Task TerrainPictureAsync(TerrainPictureViewModel form) => new TerrainPictureWindow { DataContext = form }.ShowDialog(this);

    public Task UnpackAsync(UnpackViewModel form) => new UnpackWindow { DataContext = form }.ShowDialog(Front);

    public async Task<string?> OpenFolderAsync(string title)
    {
        var folders = await Front.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return folders.FirstOrDefault()?.TryGetLocalPath();
    }

    public Task FirstStartAsync(FirstStartViewModel form) => new FirstStartWindow { DataContext = form }.ShowDialog(this);

    public Task AboutAsync(AboutViewModel form) => new AboutWindow { DataContext = form }.ShowDialog(this);

    public async Task CopyTextAsync(string text)
    {
        if (Front.Clipboard is { } clipboard) await clipboard.SetTextAsync(text);
    }

    public async Task CopyPictureAsync(Avalonia.Media.Imaging.Bitmap picture)
    {
        if (Clipboard is { } clipboard) await clipboard.SetBitmapAsync(picture);
    }

    public void OpenPage(string address)
    {
        if (Uri.TryCreate(address, UriKind.Absolute, out var page) && page.Scheme == Uri.UriSchemeHttps) ShowInShell(page.AbsoluteUri);
    }

    public void ShowFolder(string file)
    {
        // The file itself marked in its folder; the folder alone when the file is gone.
        if (File.Exists(file)) System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{file}\"")?.Dispose();
        else if (Path.GetDirectoryName(file) is { } folder && Directory.Exists(folder)) ShowInShell(folder);
    }

    private void OnExit(object? sender, RoutedEventArgs e) => Close();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (Model is not { } m) return;
        m.Factory.PlaceOnScreen = PlaceOnScreen;
        m.Updates.RestartWanted += Close;
        m.Session.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(EditorSession.FullScreen)) FillScreen(m.Session.FullScreen); };
    }

    /// <summary>The saved selections stand at the end of the Edit menu, the saved views at the end of the View menu.</summary>
    private void OnEditMenu(object? sender, RoutedEventArgs e)
    {
        if (Model is { } m && e.Source == EditMenu)
            ShowSaved(EditMenu, SaveSelectionItem, m.Session.SavedSelections.Select(s => (s.Name, $"{s.Ids.Count:N0}")), Tr("Delete a saved selection"), m.UseSelectionCommand, m.DeleteSavedSelectionCommand);
    }

    private void OnViewMenu(object? sender, RoutedEventArgs e)
    {
        if (Model is { } m && e.Source == ViewMenu)
            ShowSaved(ViewMenu, SaveViewItem, m.Session.SavedViews.Select(v => (v.Name, "")), Tr("Delete a saved view"), m.UseViewCommand, m.DeleteSavedViewCommand);
    }

    private static void ShowSaved(MenuItem menu, MenuItem after, IEnumerable<(string Name, string Note)> saved, string delete, System.Windows.Input.ICommand use, System.Windows.Input.ICommand remove)
    {
        while (menu.Items.Count > menu.Items.IndexOf(after) + 1) menu.Items.RemoveAt(menu.Items.Count - 1);
        var gone = new MenuItem { Header = delete };
        foreach (var (name, note) in saved)
        {
            // The name is a text of its own: it may hold an underscore.
            var row = new DockPanel();
            if (note.Length > 0) row.Children.Add(new TextBlock { Text = note, Classes = { "muted" }, Margin = new Thickness(24, 0, 0, 0), [DockPanel.DockProperty] = Avalonia.Controls.Dock.Right });
            row.Children.Add(new TextBlock { Text = name });
            menu.Items.Add(new MenuItem { Header = row, Command = use, CommandParameter = name });
            gone.Items.Add(new MenuItem { Header = new TextBlock { Text = name }, Command = remove, CommandParameter = name });
        }
        if (gone.Items.Count > 0) menu.Items.Add(gone);
    }

    /// <summary>The menu of layouts shown last, for tests.</summary>
    internal MenuFlyout? LayoutMenu { get; private set; }

    /// <summary>The layouts to choose from, and what can be done with the one in use.</summary>
    private void OnLayouts(object? sender, RoutedEventArgs e)
    {
        if (Model is not { } m) return;
        var menu = LayoutMenu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        MenuItem Add(string text, System.Windows.Input.ICommand command, object? parameter = null)
        {
            var item = new MenuItem { Header = new TextBlock { Text = text }, Command = command, CommandParameter = parameter }; // a name may hold an underscore
            menu.Items.Add(item);
            return item;
        }
        foreach (var name in m.LayoutNames.Prepend(""))
        {
            var item = Add(name.Length > 0 ? name : Tr("Default layout"), m.SwitchLayoutCommand, name);
            if (name == m.LayoutName) item.Icon = new Glyph { Data = Icons.Tick, Size = 12 };
        }
        menu.Items.Add(new Separator());
        Add(Tr("Save layout as…"), m.SaveLayoutAsCommand);
        if (m.LayoutName.Length > 0)
        {
            Add(Tr($"Save the changes to “{m.LayoutName}”"), m.SaveLayoutOverCommand);
            Add(Tr($"Delete “{m.LayoutName}”…"), m.DeleteLayoutCommand);
        }
        menu.ShowAt(LayoutButton);
    }

    /// <summary>Where a floating window goes: where it was, or over this window if that screen is gone.</summary>
    private (double X, double Y) PlaceOnScreen(double x, double y, double width, double height)
    {
        var at = new PixelRect((int)x, (int)y, (int)Math.Max(width, 100), 40);
        return Screens.All.Any(s => s.WorkingArea.Intersects(at)) ? (x, y) : (Position.X + 80, Position.Y + 80);
    }

    private bool closeConfirmed;

    /// <summary>Unsaved changes are asked about before the window closes.</summary>
    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        Model?.Session.EndStroke();
        Model?.Session.SaveBrush();
        Model?.Session.CommitZone();
        Model?.Session.CommitLine();
        Model?.Session.CommitPlace();
        Model?.Session.CommitAirfield();
        Model?.Session.EndSculpt();
        Model?.Session.EndPaint();
        Model?.Session.SavePaint();
        Model?.Session.CommitHeights();
        Model?.Session.SaveSculpt();
        Model?.KeepLayout();
        Model?.Session.Settings.Save();
        if (closeConfirmed || Model is not { } m || !m.Session.IsDirty && !m.Session.IsBuilding)
        {
            Model?.Session.ForgetSafetyCopy();
            return;
        }
        e.Cancel = true;
        if (await m.ConfirmDiscardAsync())
        {
            closeConfirmed = true;
            Close();
        }
        else m.Updates.WantsRestart = false;
    }
}
