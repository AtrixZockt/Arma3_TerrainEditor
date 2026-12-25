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
    public MainWindow()
    {
        InitializeComponent();
        KeyDown += OnKeyDown;
        AddHandler(KeyUpEvent, (_, e) => { if (e.Key == Key.M && Model is { } m) m.Session.Shared.SwitchHeld = false; }, RoutingStrategies.Bubble, handledEventsToo: true);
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
    }

    private void OnKeys(object? sender, RoutedEventArgs e) => _ = new KeysWindow().ShowDialog(this);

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
        if (e.Key == Key.F1) { OnKeys(this, e); e.Handled = true; return; }
        if (e.Key == Key.F7 && Model is { ShowEditor: true } editor && editor.CheckCommand.CanExecute(null)) { editor.CheckCommand.Execute(null); e.Handled = true; return; }
        if (e.Key is Key.F5 or Key.F8 && e.KeyModifiers == KeyModifiers.None && Model is { ShowEditor: true } packer)
        {
            var build = e.Key == Key.F5 ? packer.PlayCommand : packer.PackCommand;
            if (build.CanExecute(null)) build.Execute(null);
            e.Handled = true;
            return;
        }
        if (!e.Handled && Model is { ShowEditor: true } && !IsTyping && Scene is { } scene && scene.TakeKey(e)) { e.Handled = true; return; }
        if (Model is not { } m || e.KeyModifiers is not (KeyModifiers.Control or (KeyModifiers.Control | KeyModifiers.Shift))) return;
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        bool inText = FocusManager?.GetFocusedElement() is TextBox;
        System.Windows.Input.ICommand? command = e.Key switch
        {
            Key.N when !shift => m.NewTerrainCommand,
            Key.O when !shift => m.OpenCommand,
            Key.S when shift => m.SaveAsCommand,
            Key.S => m.SaveCommand,
            Key.Z when inText => null,
            Key.Z when shift => m.RedoCommand,
            Key.Z => m.UndoCommand,
            Key.Y when !inText => m.RedoCommand,
            Key.C when !inText && !shift => m.CopyCommand,
            Key.V when !inText && !shift => m.PasteCommand,
            Key.D when !inText && !shift => m.DuplicateCommand,
            Key.H when !inText && !shift => m.ReplaceCommand,
            _ => null,
        };
        if (command is not null && command.CanExecute(null))
        {
            command.Execute(null);
            e.Handled = true;
        }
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
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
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
        int a = await QuestionWindow.AskAsync(this, "Unsaved changes", $"Save the changes to {what}?", ["Save", "Don't save", "Cancel"], 0);
        return a switch { 0 => SaveChoice.Save, 1 => SaveChoice.Discard, _ => SaveChoice.Cancel };
    }

    public Task<string?> AskTextAsync(string title, string label, string initial) => QuestionWindow.AskTextAsync(this, title, label, initial);

    public async Task<bool> ConfirmAsync(string title, string message, string confirmText)
        => await QuestionWindow.AskAsync(this, title, message, [confirmText, "Cancel"], 1) == 0;

    public async Task<bool?> ChooseAsync(string title, string message, string yes, string no)
        => await QuestionWindow.AskAsync(this, title, message, [yes, no, "Cancel"], 0) switch { 0 => true, 1 => false, _ => null };

    public Task NewTerrainAsync(NewTerrainViewModel form) => new NewTerrainWindow { DataContext = form }.ShowDialog(this);

    public Task SurfaceAsync(SurfaceFormViewModel form) => new SurfaceWindow { DataContext = form }.ShowDialog(this);
    public Task RoadTypeAsync(RoadTypeFormViewModel form) => new RoadTypeWindow { DataContext = form }.ShowDialog(this);

    public Task ReplaceAsync(ReplaceViewModel form) => new ReplaceWindow { DataContext = form }.ShowDialog(this);

    public Task CompositionsAsync(CompositionsViewModel form) => new CompositionsWindow { DataContext = form }.ShowDialog(this);

    public Task UsedContentAsync(UsedContentViewModel form) => new UsedContentWindow { DataContext = form }.ShowDialog(this);

    public Task SatelliteAsync(SatelliteViewModel form) => new SatelliteWindow { DataContext = form }.ShowDialog(this);
    public Task TerrainSettingsAsync(TerrainSettingsViewModel form) => new TerrainSettingsWindow { DataContext = form }.ShowDialog(this);

    /// <summary>The window in front: this one, or the one open above it, which asks something of its own.</summary>
    private Window Front => OwnedWindows.LastOrDefault(w => w.IsVisible) ?? this;

    public Task GenerateAsync(GeneratorViewModel form) => new GeneratorWindow { DataContext = form }.ShowDialog(Front);

    public Task CropAsync(CropViewModel form) => new CropWindow { DataContext = form }.ShowDialog(this);

    public Task UnpackAsync(UnpackViewModel form) => new UnpackWindow { DataContext = form }.ShowDialog(Front);

    public async Task<string?> OpenFolderAsync(string title)
    {
        var folders = await Front.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return folders.FirstOrDefault()?.TryGetLocalPath();
    }

    public async Task CopyTextAsync(string text)
    {
        if (Front.Clipboard is { } clipboard) await clipboard.SetTextAsync(text);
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
        if (Model is { } m) m.Factory.PlaceOnScreen = PlaceOnScreen;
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
            var item = Add(name.Length > 0 ? name : "Default layout", m.SwitchLayoutCommand, name);
            if (name == m.LayoutName) item.Icon = new Glyph { Data = Icons.Tick, Size = 12 };
        }
        menu.Items.Add(new Separator());
        Add("Save layout as…", m.SaveLayoutAsCommand);
        if (m.LayoutName.Length > 0)
        {
            Add($"Save the changes to “{m.LayoutName}”", m.SaveLayoutOverCommand);
            Add($"Delete “{m.LayoutName}”…", m.DeleteLayoutCommand);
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
        Model?.Session.EndSculpt();
        Model?.Session.EndPaint();
        Model?.Session.SavePaint();
        Model?.Session.CommitHeights();
        Model?.Session.SaveSculpt();
        Model?.KeepLayout();
        if (closeConfirmed || Model is not { } m || !m.Session.IsDirty && !m.Session.IsBuilding) return;
        e.Cancel = true;
        if (await m.ConfirmDiscardAsync())
        {
            closeConfirmed = true;
            Close();
        }
    }
}
