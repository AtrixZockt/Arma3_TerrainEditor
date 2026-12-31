using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>What to look for among the objects, kept under a name.</summary>
public sealed record SavedSearch(string Name, ObjectQuery Query)
{
    /// <summary>Those of the first start.</summary>
    public static IReadOnlyList<SavedSearch> Ready { get; } =
    [
        new(Tr("Trees beside roads"), new() { Kind = ObjectCategory.Tree, Road = RoadRule.Near, RoadDistance = 4 }),
        new(Tr("Trees on steep ground"), new() { Kind = ObjectCategory.Tree, SlopeMin = 30 }),
    ];
}

/// <summary>Finding objects by what they are and where they stand, what the select tool takes, and the selections and views kept under names.</summary>
public sealed partial class EditorSession
{
    // ---- The select tool ----

    /// <summary>Dragging with the select tool draws around the objects freely; off: a box.</summary>
    [ObservableProperty] private bool usesLasso;

    /// <summary>The select tool takes only objects of this kind; null: of any.</summary>
    [ObservableProperty] private ObjectCategory? takeOnly;

    /// <summary>Whether the mouse may select this object with the tool in use.</summary>
    public bool Takes(int index) => work is not null ? Terrain!.World.Objects[index].Group == work.Id : Tool != EditTool.Select || TakeOnly is not { } kind || Terrain is { } t && t.World.Models[t.World.Objects[index].ModelIndex].Category == kind;

    /// <summary>What was last selected or found, for the status bar; a new message takes its place.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StatusText), nameof(StatusIsWarning), nameof(StatusIsError))] private string pickText = "";

    /// <summary>"31 buildings", "1 tree", "214 objects".</summary>
    public string Named(IReadOnlyList<int> objects)
    {
        var world = Terrain?.World;
        var kind = objects.Count > 0 && world is not null ? world.Models[world.Objects[objects[0]].ModelIndex].Category : ObjectCategory.Other;
        foreach (int k in objects)
            if (world!.Models[world.Objects[k].ModelIndex].Category != kind) { kind = ObjectCategory.Other; break; }
        var (one, many) = kind switch
        {
            ObjectCategory.Tree => (Tr("tree"), Tr("trees")),
            ObjectCategory.Bush => (Tr("bush"), Tr("bushes")),
            ObjectCategory.Rock => (Tr("rock"), Tr("rocks")),
            ObjectCategory.Building => (Tr("building"), Tr("buildings")),
            ObjectCategory.Wall => (Tr("wall or fence"), Tr("walls and fences")),
            _ => (Tr("object"), Tr("objects")),
        };
        return $"{objects.Count:N0} {(objects.Count == 1 ? one : many)}";
    }

    /// <summary>Selects what a box or a lasso was drawn around.</summary>
    public void TakeDrawn(IReadOnlyList<int> objects, SelectMode mode)
    {
        if (objects.Count == 0 && mode == SelectMode.Replace) { ClearSelection(); return; }
        if (objects.Count == 0) return;
        SelectAndSay(objects, mode);
    }

    private void SelectAndSay(IReadOnlyList<int> objects, SelectMode mode)
    {
        Select(objects, mode);
        PickText = mode switch
        {
            SelectMode.Add => Tr($"Added {Named(objects)}, {selection.Count:N0} selected"),
            SelectMode.Remove => Tr($"Took {Named(objects)} out, {selection.Count:N0} selected"),
            _ => Tr("Selected ") + Named(selection),
        };
    }

    // ---- Finding ----

    /// <summary>The Find panel is open. It looks and lights what it found while the select tool is in use.</summary>
    [ObservableProperty] private bool isFinding;

    public bool FindsNow => IsFinding && Tool == EditTool.Select && Terrain is not null;

    /// <summary>What is looked for. It is kept from start to start.</summary>
    public ObjectQuery Query => Settings.Search.Query;

    /// <summary>The objects the search is true for, in their order.</summary>
    public IReadOnlyList<int> Found { get; private set; } = [];

    /// <summary>The model picked in the list of what was found: only its objects count then. -1 for all of them.</summary>
    public int FoundModel
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            ShowFound();
        }
    } = -1;

    /// <summary>Those the buttons take: all that were found, or those of the model picked.</summary>
    public IReadOnlyList<int> FoundTaken { get; private set; } = [];

    /// <summary>What is lit in the views besides the selection.</summary>
    public IReadOnlyList<int> FoundLit => FindsNow ? FoundTaken : [];

    /// <summary>The search, or what it found, is another one.</summary>
    public event Action? FoundChanged;

    /// <summary>The panel was asked for with its key: the name to look for takes the keyboard.</summary>
    public event Action? FindWanted;

    /// <summary>Edit › Find objects.</summary>
    public void StartFinding()
    {
        if (Terrain is null) return;
        Tool = EditTool.Select;
        IsFinding = true;
        PanelWanted?.Invoke("Find");
        FindWanted?.Invoke();
    }

    partial void OnIsFindingChanged(bool value) => FindingChanged();

    /// <summary>The panel opened or closed, or the tool is another one: what was found is lit or not.</summary>
    private void FindingChanged()
    {
        PickText = "";
        if (FindsNow) Look();
        FoundChanged?.Invoke();
        ViewChanged?.Invoke();
        OnPropertyChanged(nameof(StatusText));
    }

    public void SetQuery(ObjectQuery query) => UseSearch(Settings.Search with { Query = query });

    private void UseSearch(SavedSearch search)
    {
        Settings.Search = search;
        askedForSurfaces = false;
        FoundModel = -1;
        if (IsFinding && Tool == EditTool.Select) QueueLook();
        else if (Terrain is not null) { Tool = EditTool.Select; IsFinding = true; } // the panel lies open by itself
        FoundChanged?.Invoke();
    }

    /// <summary>The surfaces of the ground are not read yet, so nothing can be said about them.</summary>
    public bool FindWaitsForSurfaces => Query.Surface is not null && Mask is null && waitsForSurfaces;

    private bool waitsForSurfaces, askedForSurfaces; // asked once for each search: a file that cannot be read is not tried on and on

    private bool lookQueued;

    /// <summary>Looks again once the mouse and key events waiting now are done: a slider or a drag asks for it many times.</summary>
    private void QueueLook()
    {
        if (lookQueued || !FindsNow) return;
        lookQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            lookQueued = false;
            if (FindsNow) Look();
        }, DispatcherPriority.Background);
    }

    /// <summary>Reads the surfaces when they are asked for the first time, then looks again.</summary>
    private async Task LookWithSurfacesAsync()
    {
        (waitsForSurfaces, askedForSurfaces) = (true, true);
        await EnsureMaskAsync();
        waitsForSurfaces = false;
        QueueLook(); // also when there are none
    }

    private void Look()
    {
        if (Query.Surface is not null && Mask is null && !askedForSurfaces) _ = LookWithSurfacesAsync();
        Found = Terrain is { } t && !Query.AsksNothing ? Query.Find(t.World) : [];
        if (FoundModel >= 0 && !Found.Any(k => Terrain!.World.Objects[k].ModelIndex == FoundModel)) { FoundModel = -1; return; } // that shows it
        ShowFound();
    }

    private void ShowFound()
    {
        FoundTaken = FoundModel < 0 || Terrain is not { } t ? Found : [.. Found.Where(k => t.World.Objects[k].ModelIndex == FoundModel)];
        PickText = "";
        OnPropertyChanged(nameof(StatusText));
        FoundChanged?.Invoke();
        ViewChanged?.Invoke();
    }

    private string? FindText => !FindsNow || Query.AsksNothing ? null : FindWaitsForSurfaces ? Tr("Reading the surfaces of the ground…") : Found.Count == 0 ? Tr("Nothing fits") : Tr("Found ") + Named(FoundTaken);

    /// <summary>Selects what was found, adds it to the selection or takes it out.</summary>
    public void TakeFound(SelectMode mode)
    {
        if (FoundTaken.Count > 0) SelectAndSay(FoundTaken, mode);
    }

    private void ForgetFound()
    {
        (Found, FoundTaken) = ([], []);
        FoundModel = -1;
        askedForSurfaces = false;
        IsFinding = false;
        PickText = "";
        FoundChanged?.Invoke();
    }

    // ---- Saved searches ----

    public SavedSearch? FindSearch(string name) => Settings.Searches.Find(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));

    public void LoadSearch(string name)
    {
        if (FindSearch(name) is not { } saved) return;
        UseSearch(saved);
        Settings.Save();
    }

    public void NewSearch() => UseSearch(new("", new()));

    public void SaveSearchAs(string name)
    {
        var made = new SavedSearch(name, Query);
        int at = Settings.Searches.FindIndex(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        if (at >= 0) Settings.Searches[at] = made;
        else Settings.Searches.Add(made);
        Settings.Searches.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        Settings.Search = made;
        Settings.Save();
        FoundChanged?.Invoke();
    }

    public void DeleteSearch(string name)
    {
        Settings.Searches.RemoveAll(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        if (string.Equals(Settings.Search.Name, name, StringComparison.OrdinalIgnoreCase)) Settings.Search = Settings.Search with { Name = "" };
        Settings.Save();
        FoundChanged?.Invoke();
    }

    // ---- Saved selections and views; they belong to the terrain ----

    public IReadOnlyList<SavedSelection> SavedSelections => Terrain?.World.SavedSelections ?? [];
    public IReadOnlyList<SavedView> SavedViews => Terrain?.World.SavedViews ?? [];

    private async Task<string?> AskNameAsync(string what, string example, IEnumerable<string> taken)
    {
        if (Dialogs is null) return null;
        var name = (await Dialogs.AskTextAsync(Tr("Save ") + what, Tr($"Name, for example \"{example}\""), ""))?.Trim();
        if (string.IsNullOrEmpty(name)) return null;
        if (taken.FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) is not { } other) return name;
        return await Dialogs.ConfirmAsync(Tr("Replace saved ") + what, Tr($"A {what} \"{other}\" is saved already. Replace it with this one?"), Tr("Replace")) ? name : null;
    }

    private static List<T> With<T>(IReadOnlyList<T> all, T made, Func<T, string> name) =>
        [.. all.Where(a => !string.Equals(name(a), name(made), StringComparison.OrdinalIgnoreCase)).Append(made).OrderBy(name, StringComparer.CurrentCultureIgnoreCase)];

    public async Task AskSaveSelectionAsync()
    {
        if (Terrain is not { } t || selection.Count == 0) return;
        int[] ids = [.. selection.Select(k => t.World.Objects[k].Id)];
        if (await AskNameAsync(Tr("selection"), Tr("Harbour lamps"), SavedSelections.Select(s => s.Name)) is not { } name || Terrain != t) return;
        History?.Do(new ChangeSaved(Tr($"Save selection {name}"), selections: With(SavedSelections, new SavedSelection(name, ids), s => s.Name)));
        PickText = Tr($"Saved {ids.Length:N0} {(ids.Length == 1 ? Tr("object") : Tr("objects"))} as “{name}”");
    }

    public void UseSelection(string name)
    {
        if (Terrain is not { } t || SavedSelections.FirstOrDefault(s => s.Name == name) is not { } saved) return;
        var found = saved.Find(t.World);
        if (IsTransformTool == false) Tool = EditTool.Select;
        Select(found);
        int gone = saved.Ids.Count - found.Count, hidden = found.Count - selection.Count;
        PickText = (selection.Count > 0 ? Tr($"Selected {Named(selection)} of “{name}”") : Tr($"Nothing of “{name}” can be selected"))
            + (gone > 0 ? Tr($", {gone:N0} {(gone == 1 ? Tr("is") : Tr("are"))} gone") : "") + (hidden > 0 ? Tr($", {hidden:N0} {(hidden == 1 ? Tr("is") : Tr("are"))} in hidden layers") : "");
    }

    public void DeleteSelectionNamed(string name) =>
        History?.Do(new ChangeSaved(Tr($"Delete saved selection {name}"), selections: [.. SavedSelections.Where(s => s.Name != name)]));

    public async Task AskSaveViewAsync()
    {
        if (Terrain is not { } t) return;
        var c = Shared.SceneCamera;
        var made = new SavedView("", c.Position.X, c.Position.Y, c.Position.Z, c.Yaw, c.Pitch);
        if (await AskNameAsync(Tr("view"), Tr("Harbour from the hill"), SavedViews.Select(v => v.Name)) is not { } name || Terrain != t) return;
        History?.Do(new ChangeSaved(Tr($"Save view {name}"), views: With(SavedViews, made with { Name = name }, v => v.Name)));
        PickText = Tr($"Saved the view “{name}”");
    }

    public void UseView(string name)
    {
        if (SavedViews.FirstOrDefault(v => v.Name == name) is { } view) Shared.LookFrom(view);
    }

    public void DeleteView(string name) =>
        History?.Do(new ChangeSaved(Tr($"Delete saved view {name}"), views: [.. SavedViews.Where(v => v.Name != name)]));
}
