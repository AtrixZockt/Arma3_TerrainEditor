using DiGii.TerrainStudio.App.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Docking;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Formats.TerrainBuilder;
using Dock.Model.Controls;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>What a key or the mouse does with the tool in use, for the status bar.</summary>
public sealed record Hint(string Key, string What)
{
    public string Does => " " + What;
}

public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly IFileDialogs? dialogs;

    public MainWindowViewModel(EditorSession session, IFileDialogs? dialogs = null, IUpdates? updates = null)
    {
        Updates = new UpdatesViewModel(session, dialogs, updates);
        Session = session;
        this.dialogs = dialogs;
        Factory = new StudioDockFactory(session);
        // Windows of their own come once a terrain is shown, not over the start page.
        if (session.Settings.Layout is { } kept)
        {
            layout = Factory.CreateLayout(new() { Main = kept.Main });
            if (kept.Windows.Count > 0) windowsWait = kept;
        }
        else layout = Factory.CreateLayout();
        Factory.InitLayout(layout);
        session.Dialogs = dialogs;
        session.Shared.UsedChanged += () =>
        {
            OnPropertyChanged(nameof(Hints));
            OnPropertyChanged(nameof(SwitchViewText));
        };
        session.PaintChanged += () => { if (session.IsGround) OnPropertyChanged(nameof(Hints)); };
        session.RoadsChanged += () => { if (session.IsRoads) OnPropertyChanged(nameof(Hints)); };
        session.MeasureChanged += () => { if (session.IsMeasure) OnPropertyChanged(nameof(Hints)); };
        session.AirfieldsChanged += () => { if (session.IsAirfields) OnPropertyChanged(nameof(Hints)); };
        session.SculptChanged += () => { if (session.IsSculpt) OnPropertyChanged(nameof(Hints)); };
        session.AreasChanged += () => { if (session.IsFill) OnPropertyChanged(nameof(Hints)); };
        session.AreaOutlineChanged += () => { if (session.IsFill) OnPropertyChanged(nameof(Hints)); };
        session.RiversChanged += () => { if (session.IsRiver) OnPropertyChanged(nameof(Hints)); };
        session.LinkedChanged += () => OnPropertyChanged(nameof(Hints));
        bool linkedHints = false;
        session.SelectionChanged += () =>
        {
            bool now = session.SelectedLinked is not null;
            if (now != linkedHints) OnPropertyChanged(nameof(Hints));
            linkedHints = now;
        };
        session.PanelWanted += id => Factory.ShowPanel(id);
        session.PrefabSaved += _ => Factory.ShowPanel("Assets");
        Factory.PanelsNeeded += () => session.FullScreen = false;
        session.BeforeReplacingTerrain = ConfirmDiscardAsync;
        Start = new StartViewModel(session, dialogs);
        Start.NewTerrain.Created += () => StartRequested = false;
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(EditorSession.Terrain) or nameof(EditorSession.IsLoading))
            {
                if (e.PropertyName == nameof(EditorSession.IsLoading) && session.IsLoading) StartRequested = false;
                OnPropertyChanged(nameof(ShowStart));
                OnPropertyChanged(nameof(ShowEditor));
                OnPropertyChanged(nameof(ShowBars));
                OnPropertyChanged(nameof(CanGoBack));
                if (ShowEditor && windowsWait is { } wait) UseLayout(wait);
                if (ShowStart) session.FullScreen = false;
                SaveCommand.NotifyCanExecuteChanged();
                SaveAsCommand.NotifyCanExecuteChanged();
                CloseTerrainCommand.NotifyCanExecuteChanged();
                ExportWrpCommand.NotifyCanExecuteChanged();
                GenerateLayersCommand.NotifyCanExecuteChanged();
                ImportObjectsCommand.NotifyCanExecuteChanged();
                ShapesCommand.NotifyCanExecuteChanged();
                ExportShapesCommand.NotifyCanExecuteChanged();
                TerrainPictureCommand.NotifyCanExecuteChanged();
                ExportObjectsCommand.NotifyCanExecuteChanged();
                ExportSelectedCommand.NotifyCanExecuteChanged();
                CheckCommand.NotifyCanExecuteChanged();
                FindCommand.NotifyCanExecuteChanged();
                SwitchModeCommand.NotifyCanExecuteChanged();
                ObjectsModeCommand.NotifyCanExecuteChanged();
                TerrainModeCommand.NotifyCanExecuteChanged();
                HeightToolCommand.NotifyCanExecuteChanged();
                NewHeightLayerCommand.NotifyCanExecuteChanged();
                ImportHeightsCommand.NotifyCanExecuteChanged();
                GenerateHeightsCommand.NotifyCanExecuteChanged();
                ExportHeightsCommand.NotifyCanExecuteChanged();
                foreach (var c in new IRelayCommand[] { SwitchGroundCommand, GroundModeCommand, SwitchRoadsCommand, RoadsModeCommand, RoadToolCommand, AddSurfaceCommand, SatelliteCommand, CropCommand, ExportSatelliteCommand, ImportMaskCommand, ExportMaskCommand, PackCommand, PlayCommand, OnlyStartCommand, TerrainSettingsCommand }) c.NotifyCanExecuteChanged();
            }
            if (e.PropertyName == nameof(EditorSession.FullScreen))
            {
                FillScreen(session.FullScreen);
                OnPropertyChanged(nameof(ShowBars));
                OnPropertyChanged(nameof(Hints));
            }
            if (e.PropertyName == nameof(EditorSession.IsBuilding))
                foreach (var c in new IRelayCommand[] { PackCommand, PlayCommand, OnlyStartCommand, TerrainSettingsCommand }) c.NotifyCanExecuteChanged();
            if (e.PropertyName == nameof(EditorSession.Keys))
                foreach (var name in new[] { nameof(Hints), nameof(TerrainLevelText), nameof(SeaLevelText), nameof(SurfacesText) }) OnPropertyChanged(name);
            if (e.PropertyName is nameof(EditorSession.CanUndo) or nameof(EditorSession.CanRedo))
            {
                UndoCommand.NotifyCanExecuteChanged();
                RedoCommand.NotifyCanExecuteChanged();
            }
            if (e.PropertyName == nameof(EditorSession.Tool))
            {
                OnPropertyChanged(nameof(Hints));
                OnPropertyChanged(nameof(SwitchModeText));
                OnPropertyChanged(nameof(SwitchGroundText));
                OnPropertyChanged(nameof(SwitchRoadsText));
                Factory.ShowPanelOf(session.Tool);
            }
            if (e.PropertyName is nameof(EditorSession.UsesLasso) or nameof(EditorSession.GridOn)) OnPropertyChanged(nameof(Hints));
            if (e.PropertyName == nameof(EditorSession.IsFinding) && session.IsSelect) Factory.ShowPanelOf(session.Tool);
            if (e.PropertyName == nameof(EditorSession.MeasuresArea) && session.IsMeasure) Factory.ShowPanelOf(session.Tool);
            if (e.PropertyName == nameof(EditorSession.IsPicture) && session.IsGround)
            {
                OnPropertyChanged(nameof(Hints));
                Factory.ShowPanelOf(session.Tool);
            }
            if (e.PropertyName is nameof(EditorSession.ZoneMode) or nameof(EditorSession.LineMode) or nameof(EditorSession.NameMode) or nameof(EditorSession.IsPlacing)) OnPropertyChanged(nameof(Hints));
        };
    }

    /// <summary>
    /// Before the open terrain is replaced or closed: with unsaved changes, asks whether to save them. False
    /// when the user cancelled (or saving failed), so the terrain stays.
    /// </summary>
    public async Task<bool> ConfirmDiscardAsync()
    {
        if (Session.IsBuilding)
        {
            if (dialogs is not null && !await dialogs.ConfirmAsync("Build", Tr("The terrain is being packed. Stop that? The last packed file stays as it is."), Tr("Stop it"))) return false;
            await Session.CancelBuildAsync();
        }
        if (!Session.IsDirty || Session.Terrain is null || dialogs is null) return true;
        switch (await dialogs.AskSaveChangesAsync(Session.Terrain.World.Name))
        {
            case SaveChoice.Discard:
                return true;
            case SaveChoice.Save:
                if (Session.ProjectPath is null)
                {
                    var suggested = Session.DefaultProjectFile(Session.Terrain.World.Name);
                    var path = await dialogs.SaveFileAsync(Tr("Save terrain as"), suggested, Tr("Terrain Studio project"), "*.dtsproj");
                    return path is not null && await Session.SaveAsync(path);
                }
                return await Session.SaveAsync();
            default:
                return false;
        }
    }

    /// <summary>Newer versions of the program.</summary>
    public UpdatesViewModel Updates { get; }

    [RelayCommand]
    private Task About() => dialogs?.AboutAsync(new AboutViewModel(Session, dialogs, Guide)) ?? Task.CompletedTask;

    /// <summary>The first time the program is used, what it found on this PC.</summary>
    /// <returns>False when the program starts anew instead, in the language chosen.</returns>
    public async Task<bool> FirstStartAsync()
    {
        if (Session.Settings.FirstStartDone || dialogs is null) return true;
        var form = new FirstStartViewModel(Session, settings ??= new SettingsViewModel(Session, Updates), Guide);
        await dialogs.FirstStartAsync(form);
        if (form.StartsAnew) { Updates.Restart(); return false; }
        Start.RefreshRecent();
        return true;
    }

    private GuideViewModel? guide;

    /// <summary>The manual, at a page or at the one about what is being done.</summary>
    [RelayCommand]
    private void Guide(string? page = null)
    {
        guide ??= new GuideViewModel(Session, dialogs);
        guide.Go(page ?? GuideViewModel.PageFor(Session, ShowEditor));
        dialogs?.ShowGuide(guide);
    }

    private SettingsViewModel? settings;

    /// <summary>The settings of the program. The window stays open beside this one; asked for again it comes to the front.</summary>
    [RelayCommand]
    private void Settings(string? page = null)
    {
        settings ??= new SettingsViewModel(Session, Updates);
        if (page is not null) settings.Page = Tr(page);
        dialogs?.ShowSettings(settings);
    }

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo() => Session.Undo();
    private bool CanUndo() => Session.CanUndo;

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo() => Session.Redo();
    private bool CanRedo() => Session.CanRedo;

    [RelayCommand]
    private void Cut() => Session.CutSelection();

    [RelayCommand]
    private void SelectAll() => Session.SelectAll();

    [RelayCommand]
    private void InvertSelection() => Session.InvertSelection();

    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private void Find() => Session.StartFinding();

    [RelayCommand] private Task SaveSelection() => Session.AskSaveSelectionAsync();
    [RelayCommand] private void UseSelection(string name) => Session.UseSelection(name);
    [RelayCommand] private void DeleteSavedSelection(string name) => Session.DeleteSelectionNamed(name);
    [RelayCommand] private Task SaveView() => Session.AskSaveViewAsync();
    [RelayCommand] private void UseView(string name) => Session.UseView(name);
    [RelayCommand] private void DeleteSavedView(string name) => Session.DeleteView(name);

    [RelayCommand]
    private Task Copy()
    {
        if (Session.IsMeasure) return Session.CopyMeasureAsync();
        Session.CopySelection();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private void Paste() => Session.Paste();

    [RelayCommand]
    private void Duplicate() => Session.DuplicateSelection();

    [RelayCommand]
    private void Delete()
    {
        if (Session.IsZone) Session.ZoneDelete();
        else if (Session.IsLine) Session.LineDelete();
        else if (Session.IsNames) { if (Session.SelectedPlace is { } p) Session.DeletePlace(p.Id); }
        else if (Session.IsMeasure) Session.ClearMeasure();
        else if (Session.IsAirfields) Session.AirfieldDelete();
        else Session.DeleteSelection();
    }

    [RelayCommand]
    private void SelectNone() => Session.ClearSelection();

    public EditorSession Session { get; }

    public StartViewModel Start { get; }

    /// <summary>The start page was asked for (File › Terrains) while a terrain is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowStart), nameof(ShowEditor), nameof(ShowBars), nameof(CanGoBack))]
    private bool startRequested;

    public bool ShowStart => StartRequested || (Session.Terrain is null && !Session.IsLoading);
    public bool ShowEditor => !ShowStart;

    /// <summary>What lies above and beside the scene, which goes in full screen.</summary>
    public bool ShowBars => ShowEditor && !Session.FullScreen;

    /// <summary>The start page was opened over a terrain, which is still there to go back to.</summary>
    public bool CanGoBack => ShowStart && Session.Terrain is not null;

    /// <summary>The window that describes a new terrain; making it opens it.</summary>
    [RelayCommand]
    private async Task NewTerrain()
    {
        if (dialogs is not null) await dialogs.NewTerrainAsync(Start.NewTerrain);
    }

    [RelayCommand]
    private void ShowTerrains() => StartRequested = true;

    [RelayCommand]
    private void BackToTerrain() => StartRequested = false;

    [RelayCommand]
    private async Task Open()
    {
        if (dialogs is null) return;
        var path = await dialogs.OpenFileAsync(Tr("Open a terrain"), Tr("Terrain Studio project, Arma world or Terrain Builder project"), ["*.dtsproj", "*.wrp", "*.tv4p"]);
        if (path is not null) await Session.OpenAsync(path);
    }

    [RelayCommand]
    private async Task ImportTerrainBuilder()
    {
        if (dialogs is null) return;
        var path = await dialogs.OpenFileAsync(Tr("Import a Terrain Builder project"), Tr("Terrain Builder project (*.tv4p)"), ["*.tv4p"]);
        if (path is not null) await Session.OpenAsync(path);
    }

    private bool HasTerrain() => Session.Terrain is not null && !Session.IsLoading;

    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private async Task Save()
    {
        if (Session.ProjectPath is null) await SaveAs();
        else await Session.SaveAsync();
    }

    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private async Task SaveAs()
    {
        if (dialogs is null || Session.Terrain is null) return;
        var suggested = Session.ProjectPath ?? Session.DefaultProjectFile(Session.Terrain.World.Name);
        var path = await dialogs.SaveFileAsync(Tr("Save terrain as"), suggested, Tr("Terrain Studio project"), "*.dtsproj");
        if (path is not null) await Session.SaveAsync(path);
    }

    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private async Task CloseTerrain()
    {
        if (!await ConfirmDiscardAsync()) return;
        Session.CloseTerrain();
        StartRequested = false;
    }

    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private async Task ExportWrp()
    {
        if (dialogs is null) return;
        var path = await dialogs.SaveFileAsync(Tr("Export WRP"), Session.DefaultWrpFile(), Tr("Arma world"), "*.wrp");
        if (path is not null) await Session.ExportWrpAsync(path);
    }

    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private Task GenerateLayers() => Session.AskGenerateLayersAsync();

    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private async Task ImportObjects(TbHeights heights)
    {
        if (dialogs is null) return;
        var path = await dialogs.OpenFileAsync(Tr("Import objects"), Tr("Terrain Builder objects (*.txt)"), ["*.txt"]);
        if (path is not null) await Session.ImportObjectsAsync(path, heights);
    }

    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private Task Shapes() => Session.AskShapesAsync();

    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private Task ExportShapes() => Session.AskShapesAsync(export: true);

    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private Task TerrainPicture() => Session.AskTerrainPictureAsync();

    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private Task ExportObjects(TbHeights heights) => ExportText(false, heights);

    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private Task ExportSelected(TbHeights heights) => ExportText(true, heights);

    private async Task ExportText(bool selectedOnly, TbHeights heights)
    {
        if (dialogs is null || Session.Terrain is not { } t) return;
        if (selectedOnly && Session.Selection.Count == 0) { Session.Warn(Tr("Select the objects to export first.")); return; }
        var folder = Path.GetDirectoryName(Session.ProjectPath ?? Session.DefaultProjectFile(t.World.Name))!;
        var suggested = Path.Combine(folder, (heights == TbHeights.AboveGround ? "relative_" : "absolute_") + t.World.Name.ToLowerInvariant() + (selectedOnly ? "_selection" : "") + ".txt");
        var path = await dialogs.SaveFileAsync(Tr("Export objects"), suggested, Tr("Terrain Builder objects"), "*.txt");
        if (path is not null) await Session.ExportObjectsAsync(path, selectedOnly, heights);
    }

    // ---- Shaping the ground ----

    public string SwitchModeText => Session.IsSculpt ? Tr("Back to objects") : Tr("Shape the ground");

    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private void SwitchMode() => Session.SwitchMode();
    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private void ObjectsMode()
    {
        if (Session.IsSculpt) Session.SwitchMode();
        else if (Session.IsGround) Session.SwitchGround();
        else if (Session.IsRoads) Session.SwitchRoads();
    }
    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private void TerrainMode() => Session.Tool = EditTool.Sculpt;
    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private void HeightTool(Editing.HeightTool tool) => Session.SetHeightTool(tool);
    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private Task NewHeightLayer() => Session.AskNewHeightLayerAsync();
    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private Task ImportHeights() => Session.AskImportHeightsAsync();
    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private Task GenerateHeights() => Session.AskGenerateHeightsAsync();
    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private Task ExportHeights(string kind) => Session.AskExportHeightsAsync(kind);

    // ---- Painting it ----

    public string SwitchGroundText => Session.IsGround ? Tr("Back to objects") : Tr("Paint the ground");

    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private void SwitchGround() => Session.SwitchGround();
    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private void GroundMode() => Session.Tool = EditTool.Ground;
    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private Task AddSurface() => Session.AskSurfaceAsync(edit: false);
    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private Task Satellite() => Session.AskSatelliteAsync();
    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private Task Crop() => Session.AskCropAsync();
    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private Task ExportSatellite() => Session.AskExportSatelliteAsync();
    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private Task ImportMask() => Session.AskImportMaskAsync();
    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private Task ExportMask() => Session.AskExportMaskAsync();

    // ---- Roads ----

    public string SwitchRoadsText => Session.IsRoads ? Tr("Back to objects") : Tr("Draw and edit roads");

    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private void SwitchRoads() => Session.SwitchRoads();
    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private void RoadsMode() => Session.Tool = EditTool.Roads;
    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private void RoadTool(RoadTool tool) => Session.SetRoadTool(tool);

    /// <summary>Looks through the whole terrain for mistakes and shows what it found.</summary>
    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private Task Check()
    {
        Factory.ShowPanel("Checks");
        return Session.CheckAsync();
    }

    private bool CanBuild() => HasTerrain() && !Session.IsBuilding;

    [RelayCommand(CanExecute = nameof(CanBuild))]
    private Task Pack() => Session.AskBuildAsync(BuildWish.Pack);
    [RelayCommand(CanExecute = nameof(CanBuild))]
    private Task Play() => Session.AskBuildAsync(BuildWish.PackAndPlay);
    [RelayCommand(CanExecute = nameof(CanBuild))]
    private Task OnlyStart() => Session.AskBuildAsync(BuildWish.OnlyPlay);
    [RelayCommand(CanExecute = nameof(CanBuild))]
    private Task TerrainSettings() => Session.AskTerrainSettingsAsync();

    public StudioDockFactory Factory { get; }

    [ObservableProperty] private IRootDock layout;

    private Hint Fly => new(Session.Keys.FlyText, Tr("fly"));
    private Hint Frame => new(Session.Keys.Text(StudioKey.Focus), Tr("go to it"));
    private Hint UndoHint => new(Session.Keys.Text(StudioKey.Undo), Tr("undo"));
    private Hint SceneHint => new(Session.Keys.Text(StudioKey.SwitchView), Tr("back to the scene"));
    private static readonly Hint Look = new(Tr("Right mouse"), Tr("look"));
    private Hint[] SelectHints => [new(Tr("Drag"), Session.UsesLasso ? Tr("draw around them") : Tr("select in a box")), new("Shift", Tr("add")), new(Tr("Ctrl"), Tr("take out")), new(Session.Keys.Text(StudioKey.Find), Tr("find")), Frame, Fly, Look];
    private Hint[] MoveHints => [new(Tr("Drag"), Session.GridOn ? Tr("move on the grid") : Tr("move")), new(Tr("Ctrl"), Session.GridOn ? Tr("without the grid") : Tr("steps or free")), new("Shift", Tr("no snapping")), new("Alt", Tr("copy")), Frame, Fly, Look];
    private Hint[] RotateHints => [new(Tr("Drag"), Tr("turn")), new(Tr("Ctrl"), Tr("steps or free")), new("Alt", Tr("copy")), Frame, Fly, Look];
    private Hint[] ScaleHints => [new(Tr("Drag"), Tr("scale")), new("Alt", Tr("copy")), Frame, Fly, Look];
    private static readonly Hint[] BrushHints = [new(Tr("Drag"), Tr("paint")), new(Tr("Ctrl"), Tr("erase these models")), new("Shift", Tr("erase the layer")), new(Tr("Ctrl+wheel"), Tr("size")), new("Esc", Tr("done"))];

    private static readonly Hint[] ZoneHints = [new(Tr("Click"), Tr("pick a zone")), new(Tr("Drag"), Tr("move a corner")), new(Tr("Click an edge"), Tr("add a corner")), new(Tr("Del"), Tr("remove it")), new("Enter", Tr("fill")), new("Esc", Tr("done"))];
    private Hint[] DrawHints => [new(Tr("Click"), Tr("set a corner")), new("Enter", Tr("close the outline")), new(Tr("Backspace"), Tr("take one back")), Fly, Look, new("Esc", Tr("cancel"))];

    private Hint[] LineHints => [new(Tr("Drag"), Tr("move a point or the gate")), new(Tr("Click the line"), Tr("add a point")), new(Tr("Del"), Tr("remove it")), new("Shift", Tr("any length")), UndoHint, new("Esc", Tr("done"))];
    private static readonly Hint[] LineDrawHints = [new(Tr("Click"), Tr("next corner")), new(Tr("Click the first"), Tr("close it")), new("Shift", Tr("any length")), new(Tr("Backspace"), Tr("take back the last")), new("Enter", Tr("done")), new("Esc", Tr("cancel"))];
    private static readonly Hint[] LineAlongHints = [new(Tr("Drag along a road"), Tr("the line runs beside it")), new(Tr("Ctrl"), Tr("other side")), new("Esc", Tr("cancel"))];

    private Hint[] NameHints => [new(Tr("Drag"), Tr("move a name")), new(Tr("Double-click"), Tr("type its name")), new(Tr("Del"), Tr("remove it")), UndoHint, new("Esc", Tr("done"))];
    private static readonly Hint[] NameAddHints = [new(Tr("Click"), Tr("a name there")), new("Esc", Tr("cancel"))];

    private Hint[] AirfieldHints() => Session.AirfieldMode switch
    {
        AirfieldMode.Draw => [new(Tr("Drag"), Tr("from one end to the other")), new("Shift", Tr("in steps of 10°")), Fly, new("Esc", Tr("cancel"))],
        AirfieldMode.TaxiOff or AirfieldMode.TaxiIn => [new(Tr("Click"), Tr("next point")), new(Tr("Backspace"), Tr("take back the last")), new("Enter", Tr("end it here")), new("Esc", Tr("cancel"))],
        _ when Session.SelectedAirfield is null => [new(Tr("Click"), Tr("pick a runway")), Fly, Look, new("Esc", Tr("done"))],
        _ => [new(Tr("Drag an end"), Tr("length and direction")), new(Tr("Drag a point"), Tr("move the taxiway")), new(Tr("Click it"), Tr("add a point")), new(Tr("Del"), Session.AirfieldPoint.IsTaxiway ? Tr("remove the point") : Tr("remove it")), UndoHint, new("Esc", Tr("done"))],
    };

    private Hint[] MeasureHints()
    {
        int n = Session.MeasurePoints.Count;
        if (n == 0) return [new(Tr("Click"), Tr("first point")), Fly, Look, new("Esc", Tr("done"))];
        var hints = new List<Hint> { new(Tr("Click"), Session.MeasureEnded ? Tr("measure anew") : Tr("next point")), new(Tr("Drag"), Tr("move a point")) };
        if (Session.CanCloseMeasure) hints.Add(new(Tr("Click the first"), Session.MeasuresArea ? Tr("close it") : Tr("close it to an area")));
        if (n > 1 && !Session.MeasureEnded) hints.Add(new("Enter", Tr("end it here")));
        hints.Add(new(Tr("Backspace"), Tr("take back the last")));
        if (n > 1) hints.Add(new(Session.Keys.Text(StudioKey.Copy), Tr("copy the numbers")));
        return [.. hints, new("Esc", Tr("clear"))];
    }

    private Hint[] MapHints => [new(Tr("Wheel"), Tr("zoom")), new(Tr("Right mouse"), Tr("shift the map")), new(Tr("Double-click"), Tr("go there in the scene")), SceneHint];
    private Hint[] MapToolHints => [new(Tr("Wheel"), Tr("zoom")), new(Tr("Right mouse"), Tr("shift the map")), SceneHint];

    private Hint[] FillHints()
    {
        if (Session.IsPickingHeight) return [new(Tr("Click"), Tr("take the height")), new("Esc", Tr("cancel"))];
        if (Session.DrawsArea)
            return Session.AreaDrawing.Count == 0 ? [new(Tr("Click"), Tr("first corner")), Fly, Look, new("Esc", Session.AreaList.Any() ? Tr("back to the areas") : Tr("done"))]
                : [new(Tr("Click"), Tr("next corner")), new(Session.AreaDrawing.Count > 2 ? Tr("Click the first") : "Enter", Tr("close and fill it")), new(Tr("Backspace"), Tr("take back the last")), new("Esc", Tr("cancel"))];
        if (Session.SelectedArea is not { } a) return [new(Tr("Click"), Tr("pick an area")), Fly, Look, UndoHint, new("Esc", Tr("done"))];
        return [new(Tr("Drag"), Tr("move a corner")), new(Tr("Click an edge"), Tr("add a corner")), new(Tr("Del"), Session.AreaCorner >= 0 ? Tr("remove it") : Tr("delete the area")), new("Enter", a is { IsFilled: true, Stale: false } ? Tr("done") : Tr("fill it")), UndoHint];
    }

    private Hint[] RiverHints()
    {
        if (Session.DrawsRiver)
            return Session.RiverDrawing.Count == 0 ? [new(Tr("Click"), Tr("first point")), Fly, Look, new("Esc", Session.RiverList.Count > 0 ? Tr("back to the rivers") : Tr("done"))]
                : [new(Tr("Click"), Tr("next point")), new(Tr("Double-click"), Tr("the end")), new(Tr("Backspace"), Tr("take back the last")), new("Esc", Tr("cancel"))];
        if (Session.SelectedRiver is not { } r) return [new(Tr("Click"), Tr("pick a river")), Fly, Look, UndoHint, new("Esc", Tr("done"))];
        return [new(Tr("Drag"), Tr("move a point")), new(Tr("Shift+drag"), Tr("width here")), new(Tr("Click the line"), Tr("add a point")), new(Tr("Del"), Session.RiverPoint >= 0 ? Tr("remove it") : Tr("delete the river")),
            new("Enter", r.Dug && !Session.RiverIsStale ? Tr("done") : Tr("dig it")), UndoHint];
    }

    private Hint[] SculptHints()
    {
        if (Session.IsFill) return FillHints();
        if (Session.IsRiver) return RiverHints();
        var back = new Hint(Session.Keys.Text(StudioKey.Terrain), Tr("back to objects"));
        var tool = Session.Sculpt.Tool;
        if (tool == Editing.HeightTool.Ramp) return [new(Tr("Drag"), Tr("from one end to the other")), new(Tr("Ctrl+wheel"), Tr("width")), UndoHint, back];
        bool lower = Session.SculptLowers;
        var hints = new List<Hint>
        {
            new(Tr("Drag"), tool switch
            {
                Editing.HeightTool.Raise => lower ? Tr("lower") : Tr("raise"), Editing.HeightTool.Smooth => Tr("smooth"), Editing.HeightTool.Flatten => Tr("flatten"),
                Editing.HeightTool.Roughen => Tr("roughen"), Editing.HeightTool.Erode => Tr("let it rain"), Editing.HeightTool.Terrace => Tr("cut terraces"), _ => Tr("back to the layers below"),
            }),
        };
        if (tool == Editing.HeightTool.Raise) hints.Add(new(Tr("Ctrl"), lower ? Tr("raise") : Tr("lower")));
        if (tool == Editing.HeightTool.Flatten) hints.Add(new(Tr("Ctrl+click"), Tr("pick the height")));
        if (tool != Editing.HeightTool.Smooth) hints.Add(new("Shift", Tr("smooth")));
        return [.. hints, new(Tr("Ctrl+wheel"), Tr("size")), back];
    }

    private Hint[] PaintHints()
    {
        if (Session.IsPicture) return PictureHints();
        if (Session.IsFill) return FillHints();
        var hints = new List<Hint>
        {
            Session.Paint.Tool switch
            {
                Editing.SurfaceTool.Blend => new(Tr("Drag"), Tr("break up borders")), Editing.SurfaceTool.Fill => new(Tr("Click"), Tr("fill the patch")),
                Editing.SurfaceTool.Roads => new(Tr("Drag"), Tr("paint beside the roads")), Editing.SurfaceTool.Everywhere => new("Enter", Tr("paint the whole terrain")),
                Editing.SurfaceTool.Restore => new(Tr("Drag"), Tr("back to the imported mask")), _ => new(Tr("Drag"), Tr("paint")),
            },
        };
        if (Session.Paint.Tool is Editing.SurfaceTool.Paint or Editing.SurfaceTool.Fill or Editing.SurfaceTool.Roads) hints.Add(new(Tr("Ctrl+click"), Tr("pick the surface")));
        if (Session.Paint.Tool is Editing.SurfaceTool.Paint or Editing.SurfaceTool.Roads) hints.Add(new("Shift", Tr("restore")));
        if (Session.Paint.Tool is not (Editing.SurfaceTool.Fill or Editing.SurfaceTool.Everywhere)) hints.Add(new(Tr("Ctrl+wheel"), Tr("size")));
        return [.. hints, UndoHint, new(Session.Keys.Text(StudioKey.Ground), Tr("back to objects"))];
    }

    private Hint[] PictureHints()
    {
        if (Session.IsPicking) return [new(Tr("Click"), Session.Picture.Tool == Editing.PictureTool.Copy ? Tr("copy from here") : Tr("take the colour")), new("Esc", Tr("cancel"))];
        var tool = Session.Picture.Tool;
        var hints = new List<Hint>
        {
            new(Tr("Drag"), tool switch
            {
                Editing.PictureTool.Copy => Tr("copy to here"), Editing.PictureTool.Adjust => Tr("adjust"), Editing.PictureTool.Soften => Tr("soften"),
                Editing.PictureTool.Ground => Tr("lay the ground's own picture"), Editing.PictureTool.Restore => Tr("back to the imported picture"), _ => Tr("paint"),
            }),
        };
        if (tool == Editing.PictureTool.Colour) hints.Add(new(Tr("Ctrl+click"), Tr("pick the colour")));
        if (tool == Editing.PictureTool.Copy) hints.Add(new(Tr("Ctrl+click"), Tr("set the source")));
        if (tool != Editing.PictureTool.Restore) hints.Add(new("Shift", Tr("restore")));
        return [.. hints, new(Tr("Ctrl+wheel"), Tr("size")), UndoHint, new(Session.Keys.Text(StudioKey.Ground), Tr("back to objects"))];
    }

    private Hint[] RoadHints() => Session.RoadTool switch
    {
        Services.RoadTool.Draw => [new(Tr("Click"), Tr("next point")), new(Tr("Click a road"), Tr("join it")), new(Tr("Backspace"), Tr("take back the last")), new("Enter", Tr("done")), new("Esc", Tr("cancel"))],
        Services.RoadTool.Way => [new(Tr("Click"), Tr("start, then end")), new(Tr("Drag an end"), Tr("look again")), new("Enter", Tr("take it")), new("Esc", Tr("cancel"))],
        Services.RoadTool.Cut => [new(Tr("Click the road"), Tr("cut it there")), new("Esc", Tr("done"))],
        _ when Session.SelectedRoad is null => [new(Tr("Click a road"), Tr("pick it")), new(Session.Keys.ToolText(1), Tr("draw one")), new(Session.Keys.ToolText(2), Tr("find a gentle way")), new(Session.Keys.Text(StudioKey.Roads), Tr("back to objects"))],
        _ => [new(Tr("Drag"), Tr("move a point")), new(Tr("Click the line"), Tr("add a point")), new(Tr("Del"), Session.SelectedRoadPoint >= 0 ? Tr("remove it") : Tr("delete the road")), UndoHint, new(Session.Keys.Text(StudioKey.Roads), Tr("back to objects"))],
    };

    private bool OnMap => Session.Shared.Used == ViewKind.Map;

    /// <summary>The camera's keys are other ones on the map.</summary>
    private Hint[] ForView(Hint[] scene) => !OnMap ? scene
        : [.. scene.Where(h => h != Fly && h != Look && h != Frame), .. Session.IsTransformTool ? MapHints : MapToolHints];

    public string SwitchViewText => OnMap ? Tr("Back to the scene") : Tr("Map");

    [RelayCommand]
    private void SwitchView() => Session.Shared.ShowView(OnMap ? ViewKind.Scene : ViewKind.Map);

    public string TerrainLevelText => Tr($"Vertical mode: terrain level ({Session.Keys.Text(StudioKey.VerticalMode)})");
    public string SeaLevelText => Tr($"Vertical mode: sea level ({Session.Keys.Text(StudioKey.VerticalMode)})");
    public string SurfacesText => Tr($"Surface snapping ({Session.Keys.Text(StudioKey.SurfaceSnapping)})");

    private Hint[] PlaceHints => [new(Tr("Release"), Tr("place it")), new(Tr("Ctrl"), Session.StandOnGround ? Tr("at sea level: exactly as it was built") : Tr("at terrain level: follows the slope")), new("Shift", Tr("no snapping")), new("Esc", Tr("cancel"))];

    /// <summary>What the mouse and the keys do with the tool in use, or with what is being dragged into the scene.</summary>
    public IReadOnlyList<Hint> Hints => Session.FullScreen ? [.. ToolHints, new(Session.Keys.Text(StudioKey.FullScreen), Tr("leave full screen"))] : ToolHints;

    private Hint[] LinkedHints => [new(Tr("Click"), Tr("the whole group")), .. OnMap ? (Hint[])[] : [new(Tr("Double-click"), Tr("edit the prefab"))], new(Tr("Alt+drag"), Tr("copy, linked too")), new(Tr("Del"), Tr("delete")), Frame, Fly, Look];
    private Hint[] PrefabHints => [new(Tr("Drag a model in"), Tr("add it")), new(Tr("Click"), Tr("pick an object")), new(Tr("Del"), Tr("take it out")), UndoHint, new("Enter", Tr("apply to all")), new("Esc", Tr("cancel")), Frame];

    private Hint[] ToolHints => Session.IsPlacing ? PlaceHints : Session.IsEditingPrefab ? PrefabHints : Session is { IsTransformTool: true, SelectedLinked: not null } ? ForView(LinkedHints) : ForView(Session.Tool switch
    {
        EditTool.Move => MoveHints,
        EditTool.Rotate => RotateHints,
        EditTool.Scale => ScaleHints,
        EditTool.Brush => BrushHints,
        EditTool.Sculpt => SculptHints(),
        EditTool.Ground => PaintHints(),
        EditTool.Roads => RoadHints(),
        EditTool.Line => Session.LineMode switch { LineMode.Draw => LineDrawHints, LineMode.AlongRoad => LineAlongHints, _ => LineHints },
        EditTool.Names => Session.NameMode == NameMode.Add ? NameAddHints : NameHints,
        EditTool.Measure => MeasureHints(),
        EditTool.Airfields => AirfieldHints(),
        EditTool.Zone => Session.ZoneMode == ZoneMode.Edit ? ZoneHints : DrawHints,
        _ => SelectHints,
    });

    /// <summary>Brings a panel to the front (Window menu).</summary>
    [RelayCommand]
    private void ShowPanel(string id) => Factory.ShowPanel(id);

    [RelayCommand]
    private void ToGround() => Session.PutOnGround();
    [RelayCommand]
    private void Upright() => Session.StandUpright();
    [RelayCommand]
    private void Tilt() => Session.TiltWithGround();

    [RelayCommand]
    private Task Replace() => Session.AskReplaceAsync(Session.Selection.ToArray());
    [RelayCommand]
    private Task SavePrefab() => Session.SaveSelectionAsPrefabAsync();

    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private Task ImportCompositions() => Session.AskCompositionsAsync();
    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private Task ShowUsedContent() => Session.ShowUsedContentAsync();

    [RelayCommand]
    private void ViewWholeTerrain() => Session.ViewWholeTerrain();

    [RelayCommand]
    private void FrameSelection() => Session.FocusSelected();

    // ---- Layouts ----

    private PanelLayout? windowsWait; // the layout as it was kept, until its windows are shown

    /// <summary>The names of the saved layouts.</summary>
    public IReadOnlyList<string> LayoutNames => [.. Session.Settings.Layouts.Select(l => l.Name)];

    /// <summary>The layout in use; empty: the default one. The panels may have been moved since.</summary>
    public string LayoutName => Session.Settings.LayoutName;
    public string LayoutText => LayoutName.Length > 0 ? LayoutName : Tr("Default layout");

    private void UseLayout(PanelLayout wanted, bool bare = false)
    {
        windowsWait = null;
        Factory.Leave(Layout);
        var fresh = Factory.CreateLayout(wanted, bare);
        Factory.InitLayout(fresh);
        Layout = fresh;
        Factory.ShowPanelOf(Session.Tool);
    }

    private PanelLayout? beforeFull; // where the panels were, while only the scene or the map is shown

    [RelayCommand]
    private void FullScreen() => Session.FullScreen = !Session.FullScreen && ShowEditor;

    /// <summary>Leaves only the scene and the map, one behind the other; afterwards everything comes back to its place. Panels in windows of their own stay.</summary>
    private void FillScreen(bool fill)
    {
        if (fill == beforeFull is not null) return;
        var view = Session.Shared.Used;
        if (fill)
        {
            var now = Factory.Capture(Layout);
            UseLayout(StudioDockFactory.OnlyViews(now, view), bare: true);
            beforeFull = now;
        }
        else
        {
            var was = beforeFull!;
            beforeFull = null;
            UseLayout(was);
        }
        Session.Shared.ShowView(view); // with the keyboard
    }

    private void LayoutChanged(string name)
    {
        Session.Settings.LayoutName = name;
        Session.Settings.Save();
        OnPropertyChanged(nameof(LayoutName));
        OnPropertyChanged(nameof(LayoutText));
        OnPropertyChanged(nameof(LayoutNames));
    }

    /// <summary>Puts the panels where a saved layout has them; an empty name is the default one.</summary>
    [RelayCommand]
    private void SwitchLayout(string name)
    {
        Session.FullScreen = false;
        var saved = Session.Settings.Layouts.Find(l => l.Name == name);
        UseLayout(saved?.Layout ?? StudioDockFactory.Default);
        LayoutChanged(saved?.Name ?? "");
    }

    /// <summary>Puts every panel back where the default layout has it.</summary>
    [RelayCommand]
    private void ResetLayout() => SwitchLayout("");

    [RelayCommand]
    private async Task SaveLayoutAs()
    {
        if (dialogs is null) return;
        var name = (await dialogs.AskTextAsync(Tr("Save layout"), Tr("Name of the layout"), LayoutName.Length > 0 ? LayoutName : Tr("My layout")))?.Trim();
        if (string.IsNullOrEmpty(name)) return;
        if (Session.Settings.Layouts.Find(l => l.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } there)
        {
            if (there.Name != LayoutName && !await dialogs.ConfirmAsync(Tr("Save layout"), Tr($"There is a layout \u201c{there.Name}\u201d already. Replace it?"), Tr("Replace"))) return;
            name = there.Name;
        }
        SaveLayout(name);
    }

    /// <summary>Keeps how the panels lie now under the name in use.</summary>
    [RelayCommand]
    private void SaveLayoutOver() { if (LayoutName.Length > 0) SaveLayout(LayoutName); }

    private void SaveLayout(string name)
    {
        var (all, made) = (Session.Settings.Layouts, new NamedLayout(name, beforeFull ?? Factory.Capture(Layout)));
        if (all.FindIndex(l => l.Name == name) is >= 0 and var i) all[i] = made;
        else all.Add(made);
        LayoutChanged(name);
        Session.Info(Tr($"Saved the layout \u201c{name}\u201d."));
    }

    /// <summary>Forgets a saved layout; the panels stay where they are.</summary>
    [RelayCommand]
    private async Task DeleteLayout()
    {
        if (LayoutName.Length == 0 || dialogs is null || !await dialogs.ConfirmAsync(Tr("Delete layout"), Tr($"Delete the layout \u201c{LayoutName}\u201d? The panels stay where they are."), Tr("Delete"))) return;
        Session.Settings.Layouts.RemoveAll(l => l.Name == LayoutName);
        LayoutChanged("");
    }

    /// <summary>Remembers how the panels lie, for the next start.</summary>
    public void KeepLayout()
    {
        if (windowsWait is not null) return; // never shown: as it was
        Session.Settings.Layout = beforeFull ?? Factory.Capture(Layout);
        Session.Settings.Save();
    }
}
