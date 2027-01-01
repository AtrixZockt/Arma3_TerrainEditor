using System.Numerics;
using CommunityToolkit.Mvvm.ComponentModel;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Zones;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>
/// The tool the left mouse button uses in the scene (keys 1 to 9 and 0, see <see cref="KeyMap"/>). Sculpt is the Terrain
/// mode; which of the height brushes it uses is in <see cref="SculptSettings.Tool"/>. Ground is the
/// mode that paints surfaces, with the brush in <see cref="SurfaceSettings.Tool"/>. Roads is the mode for roads, with what a click does in
/// <see cref="EditorSession.RoadTool"/>.
/// </summary>
public enum EditTool { Select, Move, Rotate, Scale, Brush, Zone, Line, Names, Measure, Airfields, Sculpt, Ground, Roads }

public enum SelectMode
{
    /// <summary>The new selection replaces the old one.</summary>
    Replace,
    /// <summary>Added to the selection (Shift).</summary>
    Add,
    /// <summary>Each one added if not selected, taken out if it was (Ctrl and a click).</summary>
    Toggle,
    /// <summary>Taken out of the selection (Ctrl and a box or a lasso).</summary>
    Remove,
}

/// <summary>Selection, undo and the object edits: everything that changes the terrain's objects.</summary>
public sealed partial class EditorSession
{
    private readonly List<int> selection = new();
    private bool syncingSelection;
    private List<(int Model, Matrix4x4 Transform, int Layer, float Height, int Group, int Part)> clipboard = new();
    private Dictionary<int, Prefabs.PlacedPrefab> clipboardLinked = [];
    private Vector3 clipboardCentre;

    /// <summary>The selected objects, the last one picked last (it is <see cref="SelectedObject"/>).</summary>
    public IReadOnlyList<int> Selection => selection;

    /// <summary>The selection changed (what is highlighted and where the gizmo stands).</summary>
    public event Action? SelectionChanged;

    /// <summary>Objects were moved, added, deleted or moved between layers, by an edit, undo or redo.</summary>
    public event Action<ObjectChange>? ObjectsChanged;

    /// <summary>Undo and redo of the open terrain.</summary>
    public EditHistory? History { get; private set; }

    /// <summary>Asked before the open terrain is replaced or closed; false keeps it (unsaved changes, cancelled).</summary>
    public Func<Task<bool>>? BeforeReplacingTerrain { get; set; }

    /// <summary>Questions and names for the panels (rename a layer, confirm a delete).</summary>
    public IFileDialogs? Dialogs { get; set; }

    [ObservableProperty] private EditTool tool = EditTool.Move;

    /// <summary>
    /// Moved objects keep their height over the ground (Terrain Builder's behaviour); otherwise that over the sea. The Eden
    /// editor's vertical mode.
    /// </summary>
    [ObservableProperty] private bool standOnGround = true;

    /// <summary>Moved objects lean with the slope where they land (rocks, not houses).</summary>
    [ObservableProperty] private bool tiltWithSlope;

    /// <summary>The rotate gizmo turns in steps of <see cref="RotationStep"/>; Ctrl does the other.</summary>
    [ObservableProperty] private bool snapRotation = true;

    /// <summary>The move gizmo moves in steps of <see cref="MoveStep"/>; Ctrl does the other.</summary>
    [ObservableProperty] private bool snapMove;

    /// <summary>The steps the snap menu offers.</summary>
    public static IReadOnlyList<float> RotationSteps { get; } = [1f, 5f, 10f, 15f, 22.5f, 30f, 45f, 90f];
    public static IReadOnlyList<float> MoveSteps { get; } = [0.1f, 0.25f, 0.5f, 1f, 2f, 5f, 10f];

    [ObservableProperty] private float rotationStep = 15f;
    [ObservableProperty] private float moveStep = 1f;

    /// <summary>Where the mouse last pointed at the ground in the scene (for paste).</summary>
    public Vector3? CursorGround { get; set; }

    /// <summary>The line of sight through the mouse, for what it points at besides the ground.</summary>
    public (Vector3 Origin, Vector3 Direction)? CursorRay { get; set; }

    /// <summary>The move step as the tool options show it: free, or a step in metres (Ctrl does the other while dragging).</summary>
    public static IReadOnlyList<string> MoveChoices { get; } = [Tr("Free"), .. MoveSteps.Select(m => $"{m:0.##} m")];
    public static IReadOnlyList<string> TurnChoices { get; } = [Tr("Free"), .. RotationSteps.Select(r => $"{r:0.#}°")];

    public int MoveChoice
    {
        get => SnapMove ? 1 + NearestStep(MoveSteps, MoveStep) : 0;
        set
        {
            if (value < 0) return;
            if (value > 0) MoveStep = MoveSteps[value - 1];
            SnapMove = value > 0;
            OnPropertyChanged();
        }
    }

    public int TurnChoice
    {
        get => SnapRotation ? 1 + NearestStep(RotationSteps, RotationStep) : 0;
        set
        {
            if (value < 0) return;
            if (value > 0) RotationStep = RotationSteps[value - 1];
            SnapRotation = value > 0;
            OnPropertyChanged();
        }
    }

    private static int NearestStep(IReadOnlyList<float> steps, float step) => Enumerable.Range(0, steps.Count).MinBy(i => Math.Abs(steps[i] - step));

    partial void OnSnapRotationChanged(bool value) => OnPropertyChanged(nameof(TurnChoice));
    partial void OnRotationStepChanged(float value) => OnPropertyChanged(nameof(TurnChoice));
    partial void OnSnapMoveChanged(bool value) => OnPropertyChanged(nameof(MoveChoice));
    partial void OnMoveStepChanged(float value) => OnPropertyChanged(nameof(MoveChoice));

    partial void OnToolChanged(EditTool oldValue, EditTool newValue)
    {
        if (oldValue is not (EditTool.Sculpt or EditTool.Ground or EditTool.Roads)) objectsTool = oldValue;
        if (!IsTransformTool) FinishPrefabEdit();
        LeaveFill();
        LeaveRivers();
        LeaveSculpt();
        LeaveGround();
        EndStroke();
        SaveBrush();
        BrushErases = false;
        LeaveZoneTool();
        LeaveLines();
        LeaveNames();
        LeaveAirfields();
        LeaveRoads();
        OnPropertyChanged(nameof(IsBrush));
        OnPropertyChanged(nameof(IsZone));
        OnPropertyChanged(nameof(IsLine));
        OnPropertyChanged(nameof(IsNames));
        OnPropertyChanged(nameof(IsMeasure));
        OnPropertyChanged(nameof(IsAirfields));
        OnPropertyChanged(nameof(IsSculpt));
        OnPropertyChanged(nameof(IsGround));
        OnPropertyChanged(nameof(IsPicture));
        OnPropertyChanged(nameof(IsRoads));
        OnPropertyChanged(nameof(IsObjects));
        OnPropertyChanged(nameof(IsTransformTool));
        OnPropertyChanged(nameof(IsSelect));
        OnPropertyChanged(nameof(IsMoving));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusIsWarning));
        OnPropertyChanged(nameof(StatusIsError));
        ViewChanged?.Invoke();
        if (IsFinding || PickText.Length > 0) FindingChanged();
        if (newValue == EditTool.Names) EnterNames();
        if (newValue == EditTool.Airfields) EnterAirfields();
        FillToolChanged();
        RiverToolChanged();
        if (newValue == EditTool.Ground || newValue == EditTool.Roads && RoadList.Any(r => r.Paint is not null)) _ = EnsureMaskAsync();
    }

    /// <summary>Selecting, moving, turning or scaling: the tools that work on objects already there.</summary>
    public bool IsTransformTool => Tool is EditTool.Select or EditTool.Move or EditTool.Rotate or EditTool.Scale;

    public bool IsSelect => Tool == EditTool.Select;

    /// <summary>Moving, turning or scaling: these have the options for snapping.</summary>
    public bool IsMoving => Tool is EditTool.Move or EditTool.Rotate or EditTool.Scale;

    /// <summary>The terrain differs from the saved project (or from the file it was opened from).</summary>
    public bool IsDirty => isSaving || (History?.IsDirty ?? false) || HasAreaChanges || HasRiverChanges || HasZoneChanges || HasLineChanges || HasPlaceChanges || HasAirfieldChanges || HasHeightChanges || HasRoadChanges || HasPlantChanges;

    public string UndoText => History?.UndoName is { } u ? Tr("Undo ") + u : Tr("Undo");
    public string RedoText => History?.RedoName is { } r ? Tr("Redo ") + r : Tr("Redo");
    public string UndoTip => $"{UndoText} ({Keys.Text(StudioKey.Undo)})";
    public string RedoTip => $"{RedoText} ({Keys.Text(StudioKey.Redo)})";
    public bool CanUndo => (History?.CanUndo ?? false) || HasAreaChanges || HasRiverChanges || HasZoneChanges || HasLineChanges || HasPlaceChanges || HasAirfieldChanges || HasHeightChanges || HasRoadChanges || HasPlantChanges;
    public bool CanRedo => History?.CanRedo ?? false;

    private void StartHistory(LoadedTerrain? terrain)
    {
        ForgetSafetyCopy();
        activeDrag = null;
        History = terrain is null ? null : new EditHistory(terrain.World);
        if (History is not null)
        {
            History.Starting += FinishPending;
            History.Changed += OnHistoryChanged;
        }
        ForgetBrushTerrain();
        ForgetZones();
        ForgetLines();
        ForgetNames();
        ForgetMeasure();
        ForgetAirfields();
        ForgetChecks();
        ForgetSurfaces();
        ForgetGrid();
        ForgetLibraries();
        ForgetLinked();
        ForgetAreas();
        ForgetRivers();
        ForgetSculpt();
        ForgetPlants();
        ForgetGround();
        ForgetRoads();
        satelliteFile = null;
        activeLayer = null;
        selection.Clear();
        clipboard = new();
        RaiseHistoryState();
    }

    private void OnHistoryChanged(ObjectChange change)
    {
        ForgetGroups(change);
        // Objects that are gone now (deleted, or an addition undone) leave the selection.
        if (change.Structure && Terrain is { } t)
        {
            int before = selection.Count;
            selection.RemoveAll(k => k >= t.World.Objects.Count || t.World.Objects[k].Deleted);
            if (CompleteSelection() || selection.Count != before) PublishSelection();
        }
        if (change.Structure && SelectedObject >= 0 && Terrain is { } now) SelectedModel = now.World.Objects[SelectedObject].ModelIndex;
        ObjectsChanged?.Invoke(change);
        ZonesChangedBy(change);
        LinesChangedBy(change);
        PlacesChangedBy(change);
        MeasureChangedBy(change);
        LibrariesChangedBy(change);
        HeightsChangedBy(change);
        SurfacesChangedBy(change);
        AreasChangedBy(change);
        RiversChangedBy(change);
        PlantsChangedBy(change);
        SatelliteChangedBy(change);
        PictureChangedBy(change);
        RoadsChangedBy(change);
        AirfieldsChangedBy(change);
        LinkedChangedBy(change);
        QueueLook();
        if (change.Structure || change.Layers) LayersChanged?.Invoke();
        if (change.Layers) OnPropertyChanged(nameof(ActiveLayer)); // its index may be another one now
        RaiseHistoryState();
        ViewChanged?.Invoke();
    }

    private void RaiseHistoryState()
    {
        changedSinceSafety = true;
        OnPropertyChanged(nameof(IsDirty));
        RaiseTitle();
        OnPropertyChanged(nameof(UndoText));
        OnPropertyChanged(nameof(RedoText));
        OnPropertyChanged(nameof(UndoTip));
        OnPropertyChanged(nameof(RedoTip));
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
    }

    // ---- Selection ----

    /// <summary>Changes the selection. Deleted objects and hidden layers are never selected.</summary>
    public void Select(IEnumerable<int> objects, SelectMode mode = SelectMode.Replace)
    {
        if (Terrain is not { } t) return;
        var world = t.World;
        var list = objects.Where(k => (uint)k < (uint)world.Objects.Count && !world.Objects[k].Deleted && IsLayerVisible(world, world.Objects[k].Layer)).ToList();
        list = Whole(list);
        if (mode == SelectMode.Replace) selection.Clear();
        var present = new HashSet<int>(selection);
        var leaves = new HashSet<int>();
        foreach (int k in list)
        {
            if (mode == SelectMode.Remove) leaves.Add(k);
            else if (present.Add(k)) selection.Add(k);
            else if (mode == SelectMode.Toggle) leaves.Add(k);
            else if (mode == SelectMode.Add && list.Count == 1)
            {
                // Picked again: it becomes the last one (the inspector shows it).
                selection.Remove(k);
                selection.Add(k);
            }
        }
        if (leaves.Count > 0) selection.RemoveAll(leaves.Contains);
        PublishSelection();
    }

    public void ClearSelection()
    {
        if (selection.Count == 0) return;
        selection.Clear();
        PublishSelection();
    }

    /// <summary>Everything that shows and may be changed: hidden and locked layers are left out.</summary>
    public void SelectAll()
    {
        if (Terrain is { } t) Select(Enumerable.Range(0, t.World.Objects.Count).Where(CanEdit));
    }

    /// <summary>What is not selected instead of what is, hidden and locked layers left out.</summary>
    public void InvertSelection()
    {
        if (Terrain is not { } t) return;
        var now = selection.ToHashSet();
        Select(Enumerable.Range(0, t.World.Objects.Count).Where(k => !now.Contains(k) && CanEdit(k)).ToArray());
    }

    private static bool IsLayerVisible(TerrainWorld world, int layer) => (uint)layer >= (uint)world.Layers.Count || world.Layers[layer].Visible;

    private void PublishSelection()
    {
        syncingSelection = true;
        try { SelectedObject = selection.Count > 0 ? selection[^1] : -1; }
        finally { syncingSelection = false; }
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(SelectedObjectText));
        OnPropertyChanged(nameof(Selection));
        if (selection.Count > 0) SelectTemplates(null, []);
        PickText = "";
        SelectionChanged?.Invoke();
        ViewChanged?.Invoke();
    }

    /// <summary>Keeps the list in step when <see cref="SelectedObject"/> is set directly (a click, Escape).</summary>
    private void SyncSelectionFrom(int value)
    {
        if (syncingSelection) return;
        selection.Clear();
        if (value >= 0) selection.AddRange(Whole([value]));
        OnPropertyChanged(nameof(Selection));
        if (value >= 0) SelectTemplates(null, []);
        PickText = "";
        SelectionChanged?.Invoke();
    }

    /// <summary>An object that may be changed: there, not deleted, and its layer not locked.</summary>
    public bool CanEdit(int index)
    {
        if (Terrain is not { } t || (uint)index >= (uint)t.World.Objects.Count) return false;
        var o = t.World.Objects[index];
        if (work is not null && o.Group != work.Id) return false; // only the prefab that is open
        return !o.Deleted && !((uint)o.Layer < (uint)t.World.Layers.Count && t.World.Layers[o.Layer].Locked);
    }

    /// <summary>The selected objects that may be changed (locked layers left out).</summary>
    public int[] EditableSelection() => OnlyWhole(selection.Where(CanEdit).ToArray());

    /// <summary>Where the model's own zero point lies from its origin (zero if not known).</summary>
    public Vector3 CenterOf(int index)
    {
        if (Terrain is not { } t) return Vector3.Zero;
        return t.World.Models[t.World.Objects[index].ModelIndex].Center ?? Vector3.Zero;
    }

    /// <summary>The point the gizmo stands on: the zero point of one object, the middle of several.</summary>
    public Vector3? SelectionPivot()
    {
        if (Terrain is not { } t || selection.Count == 0) return null;
        var sum = Vector3.Zero;
        foreach (int k in selection) sum += Placement.ZeroPoint(t.World.Objects[k].Transform, CenterOf(k));
        return sum / selection.Count;
    }

    // ---- Edits ----

    public void Undo()
    {
        if (History?.Undo() == true) Info(Tr("Undone: ") + (History.RedoName ?? ""));
    }

    public void Redo()
    {
        if (History?.Redo() == true) Info(Tr("Redone: ") + (History.UndoName ?? ""));
    }

    /// <summary>Records transforms that are already in the world (the end of a drag).</summary>
    public void RecordTransforms(string name, int[] objects, Matrix4x4[] before, Matrix4x4[] after, IEdit? addedFirst = null)
    {
        if (History is null || Terrain is not { } t || objects.Length == 0) return;
        var transform = new TransformObjects(name, objects, before, after);
        var kept = KeptPlace.Of(t.World, objects, before);
        kept?.Apply(t.World);
        transform.LeaveZones(t.World);
        IEdit[] steps = [.. new[] { addedFirst, kept, transform }.OfType<IEdit>()];
        History.Record(steps.Length > 1 ? new CompositeEdit(name, steps) : transform, new ObjectChange(objects, Structure: addedFirst is not null, Zones: transform.LeftZones));
    }

    /// <summary>New transforms, as one undo step (the inspector's fields).</summary>
    public void SetTransforms(string name, int[] objects, Matrix4x4[] after)
    {
        if (History is null || Terrain is not { } t || objects.Length == 0) return;
        FinishPending(); // a zone's changes first: filling it replaces its objects
        var before = objects.Select(k => t.World.Objects[k].Transform).ToArray();
        History.Do(KeepingOwn(KeepingFree(new TransformObjects(name, objects, before, after), objects), objects, after));
    }

    /// <summary>Stands the selected objects upright again (pitch and roll 0).</summary>
    public void StandUpright() => EditEach(Tr("Stand {0} upright"), (m, c, _) =>
    {
        var a = ObjectRotation.Angles(m);
        return Placement.WithRotation(m, c, a.Heading, 0, 0, a.Scale);
    });

    /// <summary>Tilts the selected objects with the ground under them.</summary>
    public void TiltWithGround() => EditEach(Tr("Tilt {0} with the ground"), (m, c, w) => Placement.TiltWithGround(m, c, w.Heights));

    private void EditEach(string name, Func<Matrix4x4, Vector3, TerrainWorld, Matrix4x4> edit)
    {
        if (Terrain is not { } t) return;
        var objects = NotLinked(EditableSelection());
        if (objects.Length == 0) return;
        SetTransforms(string.Format(name, objects.Length == 1 ? Tr("object") : Tr($"{objects.Length:N0} objects")), objects,
            objects.Select(k => edit(t.World.Objects[k].Transform, CenterOf(k), t.World)).ToArray());
    }

    /// <summary>Tells the views that objects changed outside the history (a drag in progress).</summary>
    public void PreviewChanged(IReadOnlyList<int> objects) => ObjectsChanged?.Invoke(new ObjectChange(objects));

    public void DeleteSelection()
    {
        FinishPending();
        var objects = EditableSelection();
        if (History is null || objects.Length == 0)
        {
            if (selection.Count > 0) Warn(Tr("The selected objects are in a locked layer."));
            return;
        }
        History.Do(KeepingFree(new DeleteObjects(objects), objects));
    }

    /// <summary>
    /// Copies of the selected objects in the same place, in the same layers, selected instead of them. Returns
    /// the edit so a drag can include it in its own undo step (Alt+drag) instead of the history.
    /// </summary>
    public AddObjects? DuplicateSelection(bool record = true)
    {
        if (Terrain is not { } t) return null;
        var objects = EditableSelection();
        if (objects.Length == 0) return null;
        var copies = objects.Select(k =>
        {
            var o = t.World.Objects[k];
            return new WorldObject(t.World.NewObjectId(), o.ModelIndex, o.Transform, o.Layer) { Group = o.Group, Part = o.Part };
        }).ToArray();
        var linked = Join(copies, LinkedOf);
        var edit = new AddObjects(copies.Length == 1 ? Tr("Duplicate object") : Tr($"Duplicate {copies.Length:N0} objects"), copies, linked);
        if (record)
        {
            History!.Do(edit);
        }
        else
        {
            var change = edit.Apply(t.World);
            ObjectsChanged?.Invoke(change);
            LayersChanged?.Invoke();
        }
        Select(Enumerable.Range(edit.First, edit.Count));
        return edit;
    }

    public void CutSelection()
    {
        if (EditableSelection().Length > 0) CopySelection();
        DeleteSelection();
    }

    public void CopySelection()
    {
        if (Terrain is not { } t || selection.Count == 0) return;
        var world = t.World;
        var centre = SelectionPivot() ?? Vector3.Zero;
        var objects = selection.ToArray();
        // Heights count from what the objects stand on: a chair on a floor is copied with height 0.
        Func<Vector3, float> under = p => world.Heights.SurfaceHeight(p.X, p.Z);
        if (SnapToSurfaces && t.Drive is not null && objects.Length <= MostCopiedOnSurfaces)
        {
            var mover = SurfaceFinder.Mover.Of(world, objects);
            under = p => Finder.Beneath(p.X, p.Z, p.Y + Sunk, mover);
        }
        WithSurfaces(() =>
        {
            clipboard = objects.Select(k =>
            {
                var o = world.Objects[k];
                var zero = Placement.ZeroPoint(o.Transform, CenterOf(k));
                return (o.ModelIndex, o.Transform, o.Layer, zero.Y - under(zero), o.Group, o.Part);
            }).ToList();
            clipboardCentre = centre with { Y = under(centre) };
        });
        clipboardLinked = SelectedGroups.Select(LinkedOf).OfType<Prefabs.PlacedPrefab>().ToDictionary(p => p.Id);
        Info(clipboard.Count == 1 ? Tr("Copied 1 object") : Tr($"Copied {clipboard.Count:N0} objects"));
    }

    /// <summary>Of more objects than this the height over the ground is copied; looking under each could mean reading many models.</summary>
    private const int MostCopiedOnSurfaces = 200;

    public bool CanPaste => clipboard.Count > 0 && Terrain is not null;

    /// <summary>
    /// Pastes the copied objects around what the mouse points at: over the terrain each as high over what it stands on as it
    /// was, over the sea the group in one piece.
    /// </summary>
    public void Paste()
    {
        if (Terrain is not { } t || History is null || clipboard.Count == 0) return;
        var world = t.World;
        WorldObject[] copies = [];
        bool useSurfaces = SnapToSurfaces && t.Drive is not null && CursorRay is not null && clipboard.Count <= MostOnSurfaces;
        WithSurfaces(() =>
        {
            var at = (useSurfaces ? PlaceUnder(CursorRay!.Value.Origin, CursorRay.Value.Direction) : null) ?? CursorGround ?? clipboardCentre + new Vector3(5, 0, 5);
            var offset = at - clipboardCentre;
            if (GridOn)
            {
                var last = Placement.ZeroPoint(clipboard[^1].Transform, world.Models[clipboard[^1].Model].Center ?? Vector3.Zero) + offset;
                var on = MoveGrid.Nearest(new(last.X, last.Z));
                offset += new Vector3(on.X - last.X, 0, on.Y - last.Z);
            }
            copies = clipboard.Select(c =>
            {
                var tr = c.Transform;
                tr.Translation += offset;
                var center = world.Models[c.Model].Center ?? Vector3.Zero;
                if (StandOnGround)
                {
                    var zero = Placement.ZeroPoint(tr, center);
                    float under = useSurfaces ? Finder.Beneath(zero.X, zero.Z, at.Y + SurfaceFinder.StepUp, SurfaceFinder.Mover.None) : world.Heights.SurfaceHeight(zero.X, zero.Z);
                    tr = Placement.WithZeroPoint(tr, center, zero with { Y = under + c.Height });
                }
                int layer = (uint)c.Layer < (uint)world.Layers.Count && !world.Layers[c.Layer].Locked ? c.Layer : FirstOpenLayer(world);
                return new WorldObject(0, c.Model, tr, layer) { Group = c.Group, Part = c.Part };
            }).ToArray();
        });
        for (int i = 0; i < copies.Length; i++) copies[i].Id = world.NewObjectId();
        FinishPending();
        var linked = Join(copies, g => clipboardLinked.GetValueOrDefault(g));
        var edit = new AddObjects(copies.Length == 1 ? Tr("Paste object") : Tr($"Paste {copies.Length:N0} objects"), copies, linked);
        History.Do(edit);
        Select(Enumerable.Range(edit.First, edit.Count));
    }

    private static int FirstOpenLayer(TerrainWorld world)
    {
        for (int l = 0; l < world.Layers.Count; l++)
            if (!world.Layers[l].Locked) return l;
        return 0;
    }

    /// <summary>Every object of a model (in one layer, or all layers), as the hierarchy's "Select all" does.</summary>
    public void SelectAllOf(int model, int layer = -1)
    {
        if (Terrain is not { } t) return;
        var objects = t.World.Objects;
        var list = new List<int>();
        for (int k = 0; k < objects.Count; k++)
            if (objects[k].ModelIndex == model && (layer < 0 || objects[k].Layer == layer)) list.Add(k);
        Select(list);
    }

    /// <summary>Every object of these models in a layer.</summary>
    public void SelectModels(IReadOnlySet<int> models, int layer)
    {
        if (Terrain is not { } t) return;
        var objects = t.World.Objects;
        var list = new List<int>();
        for (int k = 0; k < objects.Count; k++)
            if (objects[k].Layer == layer && models.Contains(objects[k].ModelIndex)) list.Add(k);
        Select(list);
    }

    public void SelectLayer(int layer) => SelectLayers(new HashSet<int> { layer });

    /// <summary>Every object of these layers.</summary>
    public void SelectLayers(IReadOnlySet<int> layers)
    {
        if (Terrain is not { } t) return;
        var objects = t.World.Objects;
        var list = new List<int>();
        for (int k = 0; k < objects.Count; k++)
            if (layers.Contains(objects[k].Layer)) list.Add(k);
        Select(list);
    }

    // ---- Layers ----

    /// <param name="folder">The folder it goes into; null lets its name decide.</param>
    public void AddLayer(string name, string? folder = null)
    {
        if (History is null) return;
        History.Do(new AddLayer(new ObjectLayer(UniqueLayerName(name)) { Folder = folder }));
    }

    /// <summary>Makes an empty folder in the list of layers.</summary>
    public void AddFolder(string name)
    {
        if (Terrain is not { } t || History is null) return;
        if (LayerFolders.Of(t.World.Layers).Concat(t.World.Folders).Contains(name, StringComparer.OrdinalIgnoreCase)) { Warn(Tr($"There is already a folder {name}.")); return; }
        History.Do(new PutInFolder([], name, Tr($"New folder {name}")));
    }

    /// <summary>Gives a folder another name; an empty name removes it. Its layers stay either way.</summary>
    public void RenameFolder(string folder, string name)
    {
        if (Terrain is not { } t || History is null || folder == name) return;
        var now = LayerFolders.Of(t.World.Layers, t.World.Folders);
        History.Do(new PutInFolder([.. t.World.Layers.Where((_, l) => now[l] == folder)], name, name.Length == 0 ? Tr($"Remove folder {folder}") : Tr($"Rename folder {folder}"), folder));
    }

    /// <summary>Puts layers into a folder of the hierarchy; "" takes them out.</summary>
    public void PutInFolder(IReadOnlyList<int> layers, string folder)
    {
        if (Terrain is not { } t || History is null || layers.Count == 0) return;
        folder = folder.Trim();
        var now = LayerFolders.Of(t.World.Layers, t.World.Folders);
        if (layers.All(l => now[l] == folder)) return;
        string what = layers.Count == 1 ? Tr("layer ") + t.World.Layers[layers[0]].Name : Tr($"{layers.Count} layers");
        History.Do(new PutInFolder(layers.Select(l => t.World.Layers[l]).ToArray(), folder, folder.Length == 0 ? Tr($"Take {what} out of the folder") : Tr($"Put {what} into {folder}")));
    }

    /// <summary>Makes a layer of its own for each kind of object in a layer: trees, bushes, rocks and so on.</summary>
    public void SplitLayer(int layer)
    {
        if (Terrain is not { } t || History is null || (uint)layer >= (uint)t.World.Layers.Count) return;
        var world = t.World;
        var from = world.Layers[layer];
        if (from.Locked) { Warn(Tr($"The layer {from.Name} is locked.")); return; }
        var kinds = new SortedDictionary<ObjectCategory, List<int>>();
        for (int k = 0; k < world.Objects.Count; k++)
        {
            var o = world.Objects[k];
            if (o.Layer != layer || o.Deleted || o.Zone != 0) continue;
            var kind = world.Models[o.ModelIndex].Category;
            if (!kinds.TryGetValue(kind, out var list)) kinds[kind] = list = [];
            list.Add(k);
        }
        if (kinds.Count < 2) { Warn(Tr($"The layer {from.Name} holds a single kind of object.")); return; }
        bool plain = from.Name == ObjectLayer.DefaultName;
        var parts = kinds.Select(k => (new ObjectLayer(UniqueLayerName(plain ? HierarchyViewModel.CategoryName(k.Key) : $"{from.Name}_{HierarchyViewModel.CategoryName(k.Key).ToLowerInvariant().Replace(' ', '_')}"))
            { Visible = from.Visible, Folder = from.Folder, Priority = from.Priority }, k.Value.ToArray())).ToList();
        bool target = activeLayer is null ? layer == 0 : activeLayer == from;
        History.Do(new SplitLayer(world, layer, parts));
        if (target && !world.Layers.Contains(from)) ActiveLayer = world.Layers.IndexOf((parts.Find(p => world.Models[world.Objects[p.Item2[0]].ModelIndex].Category == ObjectCategory.Building) is { Item1: not null } b ? b : parts[0]).Item1);
        Info(Tr($"Split {from.Name} into {parts.Count} layers"));
    }

    /// <summary>Puts everything of a layer into another one; the empty layer goes.</summary>
    public void MergeLayer(int layer, int into)
    {
        if (Terrain is not { } t || History is null || layer == into || (uint)layer >= (uint)t.World.Layers.Count || (uint)into >= (uint)t.World.Layers.Count) return;
        var (from, to) = (t.World.Layers[layer], t.World.Layers[into]);
        if (from.Locked || to.Locked) { Warn(Tr($"The layer {(from.Locked ? from : to).Name} is locked.")); return; }
        bool target = ActiveLayer == layer;
        FinishPending();
        History.Do(new MergeLayer(t.World, layer, into));
        if (target) ActiveLayer = t.World.Layers.IndexOf(to);
        Info(Tr($"Merged {from.Name} into {to.Name}"));
    }

    public string UniqueLayerName(string name)
    {
        if (Terrain is not { } t) return name;
        var names = new HashSet<string>(t.World.Layers.Select(l => l.Name), StringComparer.OrdinalIgnoreCase);
        if (!names.Contains(name)) return name;
        for (int i = 2; ; i++)
            if (!names.Contains($"{name} {i}")) return $"{name} {i}";
    }

    public void RenameLayer(int layer, string name)
    {
        if (Terrain is not { } t || (uint)layer >= (uint)t.World.Layers.Count || string.IsNullOrWhiteSpace(name)) return;
        t.World.Layers[layer].Name = name.Trim();
        History?.MarkChanged();
        RaiseHistoryState();
        LayersChanged?.Invoke();
    }

    public void SetLayerLocked(int layer, bool locked)
    {
        if (Terrain is not { } t || (uint)layer >= (uint)t.World.Layers.Count) return;
        t.World.Layers[layer].Locked = locked;
        History?.MarkChanged();
        RaiseHistoryState();
        LayersChanged?.Invoke();
        SelectionChanged?.Invoke(); // the gizmo shows only for objects that can be changed
        ViewChanged?.Invoke();
    }

    public void DeleteLayer(int layer)
    {
        if (Terrain is not { } t || History is null || (uint)layer >= (uint)t.World.Layers.Count) return;
        if (t.World.Layers.Count < 2) { Warn(Tr("A terrain keeps at least one layer.")); return; }
        History.Do(new DeleteLayer(t.World, layer));
    }

    public void MoveSelectionToLayer(int layer)
    {
        if (Terrain is not { } t || History is null || (uint)layer >= (uint)t.World.Layers.Count) return;
        var objects = EditableSelection().Where(k => t.World.Objects[k].Layer != layer).ToArray();
        if (objects.Length == 0) return;
        History.Do(new MoveToLayer(t.World, objects, layer));
    }
}
