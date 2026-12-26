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
        session.SculptChanged += () => { if (session.IsSculpt) OnPropertyChanged(nameof(Hints)); };
        session.AreasChanged += () => { if (session.IsFill) OnPropertyChanged(nameof(Hints)); };
        session.AreaOutlineChanged += () => { if (session.IsFill) OnPropertyChanged(nameof(Hints)); };
        session.PanelWanted += id => Factory.ShowPanel(id);
        session.PrefabSaved += _ => Factory.ShowPanel("Assets");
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
                OnPropertyChanged(nameof(CanGoBack));
                if (ShowEditor && windowsWait is { } wait) UseLayout(wait);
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
            if (dialogs is not null && !await dialogs.ConfirmAsync("Build", "The terrain is being packed. Stop that? The last packed file stays as it is.", "Stop it")) return false;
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
                    var path = await dialogs.SaveFileAsync("Save terrain as", suggested, "Terrain Studio project", "*.dtsproj");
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
    public async Task FirstStartAsync()
    {
        if (Session.Settings.FirstStartDone || dialogs is null) return;
        await dialogs.FirstStartAsync(new FirstStartViewModel(Session, settings ??= new SettingsViewModel(Session, Updates), Guide));
        Start.RefreshRecent();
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
        if (page is not null) settings.Page = page;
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
        else Session.DeleteSelection();
    }

    [RelayCommand]
    private void SelectNone() => Session.ClearSelection();

    public EditorSession Session { get; }

    public StartViewModel Start { get; }

    /// <summary>The start page was asked for (File › Terrains) while a terrain is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowStart), nameof(ShowEditor), nameof(CanGoBack))]
    private bool startRequested;

    public bool ShowStart => StartRequested || (Session.Terrain is null && !Session.IsLoading);
    public bool ShowEditor => !ShowStart;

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
        var path = await dialogs.OpenFileAsync("Open a terrain", "Terrain Studio project, Arma world or Terrain Builder project", ["*.dtsproj", "*.wrp", "*.tv4p"]);
        if (path is not null) await Session.OpenAsync(path);
    }

    [RelayCommand]
    private async Task ImportTerrainBuilder()
    {
        if (dialogs is null) return;
        var path = await dialogs.OpenFileAsync("Import a Terrain Builder project", "Terrain Builder project (*.tv4p)", ["*.tv4p"]);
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
        var path = await dialogs.SaveFileAsync("Save terrain as", suggested, "Terrain Studio project", "*.dtsproj");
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
        var path = await dialogs.SaveFileAsync("Export WRP", Session.DefaultWrpFile(), "Arma world", "*.wrp");
        if (path is not null) await Session.ExportWrpAsync(path);
    }

    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private Task GenerateLayers() => Session.AskGenerateLayersAsync();

    [RelayCommand(CanExecute = nameof(HasTerrain))]
    private async Task ImportObjects(TbHeights heights)
    {
        if (dialogs is null) return;
        var path = await dialogs.OpenFileAsync("Import objects", "Terrain Builder objects (*.txt)", ["*.txt"]);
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
        if (selectedOnly && Session.Selection.Count == 0) { Session.Warn("Select the objects to export first."); return; }
        var folder = Path.GetDirectoryName(Session.ProjectPath ?? Session.DefaultProjectFile(t.World.Name))!;
        var suggested = Path.Combine(folder, (heights == TbHeights.AboveGround ? "relative_" : "absolute_") + t.World.Name.ToLowerInvariant() + (selectedOnly ? "_selection" : "") + ".txt");
        var path = await dialogs.SaveFileAsync("Export objects", suggested, "Terrain Builder objects", "*.txt");
        if (path is not null) await Session.ExportObjectsAsync(path, selectedOnly, heights);
    }

    // ---- Shaping the ground ----

    public string SwitchModeText => Session.IsSculpt ? "Back to objects" : "Shape the ground";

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

    public string SwitchGroundText => Session.IsGround ? "Back to objects" : "Paint the ground";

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

    public string SwitchRoadsText => Session.IsRoads ? "Back to objects" : "Draw and edit roads";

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

    private Hint Fly => new(Session.Keys.FlyText, "fly");
    private Hint Frame => new(Session.Keys.Text(StudioKey.Focus), "go to it");
    private Hint UndoHint => new(Session.Keys.Text(StudioKey.Undo), "undo");
    private Hint SceneHint => new(Session.Keys.Text(StudioKey.SwitchView), "back to the scene");
    private static readonly Hint Look = new("Right mouse", "look");
    private Hint[] SelectHints => [new("Drag", Session.UsesLasso ? "draw around them" : "select in a box"), new("Shift", "add"), new("Ctrl", "take out"), new(Session.Keys.Text(StudioKey.Find), "find"), Frame, Fly, Look];
    private Hint[] MoveHints => [new("Drag", Session.GridOn ? "move on the grid" : "move"), new("Ctrl", Session.GridOn ? "without the grid" : "steps or free"), new("Shift", "no snapping"), new("Alt", "copy"), Frame, Fly, Look];
    private Hint[] RotateHints => [new("Drag", "turn"), new("Ctrl", "steps or free"), new("Alt", "copy"), Frame, Fly, Look];
    private Hint[] ScaleHints => [new("Drag", "scale"), new("Alt", "copy"), Frame, Fly, Look];
    private static readonly Hint[] BrushHints = [new("Drag", "paint"), new("Ctrl", "erase these models"), new("Shift", "erase the layer"), new("Ctrl+wheel", "size"), new("Esc", "done")];

    private static readonly Hint[] ZoneHints = [new("Click", "pick a zone"), new("Drag", "move a corner"), new("Click an edge", "add a corner"), new("Del", "remove it"), new("Enter", "fill"), new("Esc", "done")];
    private Hint[] DrawHints => [new("Click", "set a corner"), new("Enter", "close the outline"), new("Backspace", "take one back"), Fly, Look, new("Esc", "cancel")];

    private Hint[] LineHints => [new("Drag", "move a point or the gate"), new("Click the line", "add a point"), new("Del", "remove it"), new("Shift", "any length"), UndoHint, new("Esc", "done")];
    private static readonly Hint[] LineDrawHints = [new("Click", "next corner"), new("Click the first", "close it"), new("Shift", "any length"), new("Backspace", "take back the last"), new("Enter", "done"), new("Esc", "cancel")];
    private static readonly Hint[] LineAlongHints = [new("Drag along a road", "the line runs beside it"), new("Ctrl", "other side"), new("Esc", "cancel")];

    private Hint[] NameHints => [new("Drag", "move a name"), new("Double-click", "type its name"), new("Del", "remove it"), UndoHint, new("Esc", "done")];
    private static readonly Hint[] NameAddHints = [new("Click", "a name there"), new("Esc", "cancel")];

    private Hint[] MeasureHints()
    {
        int n = Session.MeasurePoints.Count;
        if (n == 0) return [new("Click", "first point"), Fly, Look, new("Esc", "done")];
        var hints = new List<Hint> { new("Click", Session.MeasureEnded ? "measure anew" : "next point"), new("Drag", "move a point") };
        if (Session.CanCloseMeasure) hints.Add(new("Click the first", Session.MeasuresArea ? "close it" : "close it to an area"));
        if (n > 1 && !Session.MeasureEnded) hints.Add(new("Enter", "end it here"));
        hints.Add(new("Backspace", "take back the last"));
        if (n > 1) hints.Add(new(Session.Keys.Text(StudioKey.Copy), "copy the numbers"));
        return [.. hints, new("Esc", "clear")];
    }

    private Hint[] MapHints => [new("Wheel", "zoom"), new("Right mouse", "shift the map"), new("Double-click", "go there in the scene"), SceneHint];
    private Hint[] MapToolHints => [new("Wheel", "zoom"), new("Right mouse", "shift the map"), SceneHint];

    private Hint[] FillHints()
    {
        if (Session.IsPickingHeight) return [new("Click", "take the height"), new("Esc", "cancel")];
        if (Session.DrawsArea)
            return Session.AreaDrawing.Count == 0 ? [new("Click", "first corner"), Fly, Look, new("Esc", Session.AreaList.Any() ? "back to the areas" : "done")]
                : [new("Click", "next corner"), new(Session.AreaDrawing.Count > 2 ? "Click the first" : "Enter", "close and fill it"), new("Backspace", "take back the last"), new("Esc", "cancel")];
        if (Session.SelectedArea is not { } a) return [new("Click", "pick an area"), Fly, Look, UndoHint, new("Esc", "done")];
        return [new("Drag", "move a corner"), new("Click an edge", "add a corner"), new("Del", Session.AreaCorner >= 0 ? "remove it" : "delete the area"), new("Enter", a is { IsFilled: true, Stale: false } ? "done" : "fill it"), UndoHint];
    }

    private Hint[] SculptHints()
    {
        if (Session.IsFill) return FillHints();
        var back = new Hint(Session.Keys.Text(StudioKey.Terrain), "back to objects");
        var tool = Session.Sculpt.Tool;
        if (tool == Editing.HeightTool.Ramp) return [new("Drag", "from one end to the other"), new("Ctrl+wheel", "width"), UndoHint, back];
        bool lower = Session.SculptLowers;
        var hints = new List<Hint>
        {
            new("Drag", tool switch
            {
                Editing.HeightTool.Raise => lower ? "lower" : "raise", Editing.HeightTool.Smooth => "smooth", Editing.HeightTool.Flatten => "flatten",
                Editing.HeightTool.Roughen => "roughen", Editing.HeightTool.Erode => "let it rain", Editing.HeightTool.Terrace => "cut terraces", _ => "back to the layers below",
            }),
        };
        if (tool == Editing.HeightTool.Raise) hints.Add(new("Ctrl", lower ? "raise" : "lower"));
        if (tool == Editing.HeightTool.Flatten) hints.Add(new("Ctrl+click", "pick the height"));
        if (tool != Editing.HeightTool.Smooth) hints.Add(new("Shift", "smooth"));
        return [.. hints, new("Ctrl+wheel", "size"), back];
    }

    private Hint[] PaintHints()
    {
        if (Session.IsPicture) return PictureHints();
        if (Session.IsFill) return FillHints();
        var hints = new List<Hint>
        {
            Session.Paint.Tool switch
            {
                Editing.SurfaceTool.Blend => new("Drag", "break up borders"), Editing.SurfaceTool.Fill => new("Click", "fill the patch"),
                Editing.SurfaceTool.Roads => new("Drag", "paint beside the roads"), Editing.SurfaceTool.Everywhere => new("Enter", "paint the whole terrain"),
                Editing.SurfaceTool.Restore => new("Drag", "back to the imported mask"), _ => new("Drag", "paint"),
            },
        };
        if (Session.Paint.Tool is Editing.SurfaceTool.Paint or Editing.SurfaceTool.Fill or Editing.SurfaceTool.Roads) hints.Add(new("Ctrl+click", "pick the surface"));
        if (Session.Paint.Tool is Editing.SurfaceTool.Paint or Editing.SurfaceTool.Roads) hints.Add(new("Shift", "restore"));
        if (Session.Paint.Tool is not (Editing.SurfaceTool.Fill or Editing.SurfaceTool.Everywhere)) hints.Add(new("Ctrl+wheel", "size"));
        return [.. hints, UndoHint, new(Session.Keys.Text(StudioKey.Ground), "back to objects")];
    }

    private Hint[] PictureHints()
    {
        if (Session.IsPicking) return [new("Click", Session.Picture.Tool == Editing.PictureTool.Copy ? "copy from here" : "take the colour"), new("Esc", "cancel")];
        var tool = Session.Picture.Tool;
        var hints = new List<Hint>
        {
            new("Drag", tool switch
            {
                Editing.PictureTool.Copy => "copy to here", Editing.PictureTool.Adjust => "adjust", Editing.PictureTool.Soften => "soften",
                Editing.PictureTool.Ground => "lay the ground's own picture", Editing.PictureTool.Restore => "back to the imported picture", _ => "paint",
            }),
        };
        if (tool == Editing.PictureTool.Colour) hints.Add(new("Ctrl+click", "pick the colour"));
        if (tool == Editing.PictureTool.Copy) hints.Add(new("Ctrl+click", "set the source"));
        if (tool != Editing.PictureTool.Restore) hints.Add(new("Shift", "restore"));
        return [.. hints, new("Ctrl+wheel", "size"), UndoHint, new(Session.Keys.Text(StudioKey.Ground), "back to objects")];
    }

    private Hint[] RoadHints() => Session.RoadTool switch
    {
        Services.RoadTool.Draw => [new("Click", "next point"), new("Click a road", "join it"), new("Backspace", "take back the last"), new("Enter", "done"), new("Esc", "cancel")],
        Services.RoadTool.Way => [new("Click", "start, then end"), new("Drag an end", "look again"), new("Enter", "take it"), new("Esc", "cancel")],
        Services.RoadTool.Cut => [new("Click the road", "cut it there"), new("Esc", "done")],
        _ when Session.SelectedRoad is null => [new("Click a road", "pick it"), new(Session.Keys.ToolText(1), "draw one"), new(Session.Keys.ToolText(2), "find a gentle way"), new(Session.Keys.Text(StudioKey.Roads), "back to objects")],
        _ => [new("Drag", "move a point"), new("Click the line", "add a point"), new("Del", Session.SelectedRoadPoint >= 0 ? "remove it" : "delete the road"), UndoHint, new(Session.Keys.Text(StudioKey.Roads), "back to objects")],
    };

    private bool OnMap => Session.Shared.Used == ViewKind.Map;

    /// <summary>The camera's keys are other ones on the map.</summary>
    private Hint[] ForView(Hint[] scene) => !OnMap ? scene
        : [.. scene.Where(h => h != Fly && h != Look && h != Frame), .. Session.IsTransformTool ? MapHints : MapToolHints];

    public string SwitchViewText => OnMap ? "Back to the scene" : "Map";

    [RelayCommand]
    private void SwitchView() => Session.Shared.ShowView(OnMap ? ViewKind.Scene : ViewKind.Map);

    public string TerrainLevelText => $"Vertical mode: terrain level ({Session.Keys.Text(StudioKey.VerticalMode)})";
    public string SeaLevelText => $"Vertical mode: sea level ({Session.Keys.Text(StudioKey.VerticalMode)})";
    public string SurfacesText => $"Surface snapping ({Session.Keys.Text(StudioKey.SurfaceSnapping)})";

    private Hint[] PlaceHints => [new("Release", "place it"), new("Ctrl", Session.StandOnGround ? "at sea level: exactly as it was built" : "at terrain level: follows the slope"), new("Shift", "no snapping"), new("Esc", "cancel")];

    /// <summary>What the mouse and the keys do with the tool in use, or with what is being dragged into the scene.</summary>
    public IReadOnlyList<Hint> Hints => Session.IsPlacing ? PlaceHints : ForView(Session.Tool switch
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
    public string LayoutText => LayoutName.Length > 0 ? LayoutName : "Default layout";

    private void UseLayout(PanelLayout wanted)
    {
        windowsWait = null;
        Factory.Leave(Layout);
        var fresh = Factory.CreateLayout(wanted);
        Factory.InitLayout(fresh);
        Layout = fresh;
        Factory.ShowPanelOf(Session.Tool);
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
        var name = (await dialogs.AskTextAsync("Save layout", "Name of the layout", LayoutName.Length > 0 ? LayoutName : "My layout"))?.Trim();
        if (string.IsNullOrEmpty(name)) return;
        if (Session.Settings.Layouts.Find(l => l.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } there)
        {
            if (there.Name != LayoutName && !await dialogs.ConfirmAsync("Save layout", $"There is a layout \u201c{there.Name}\u201d already. Replace it?", "Replace")) return;
            name = there.Name;
        }
        SaveLayout(name);
    }

    /// <summary>Keeps how the panels lie now under the name in use.</summary>
    [RelayCommand]
    private void SaveLayoutOver() { if (LayoutName.Length > 0) SaveLayout(LayoutName); }

    private void SaveLayout(string name)
    {
        var (all, made) = (Session.Settings.Layouts, new NamedLayout(name, Factory.Capture(Layout)));
        if (all.FindIndex(l => l.Name == name) is >= 0 and var i) all[i] = made;
        else all.Add(made);
        LayoutChanged(name);
        Session.Info($"Saved the layout \u201c{name}\u201d.");
    }

    /// <summary>Forgets a saved layout; the panels stay where they are.</summary>
    [RelayCommand]
    private async Task DeleteLayout()
    {
        if (LayoutName.Length == 0 || dialogs is null || !await dialogs.ConfirmAsync("Delete layout", $"Delete the layout \u201c{LayoutName}\u201d? The panels stay where they are.", "Delete")) return;
        Session.Settings.Layouts.RemoveAll(l => l.Name == LayoutName);
        LayoutChanged("");
    }

    /// <summary>Remembers how the panels lie, for the next start.</summary>
    public void KeepLayout()
    {
        if (windowsWait is not null) return; // never shown: as it was
        Session.Settings.Layout = Factory.Capture(Layout);
        Session.Settings.Save();
    }
}
