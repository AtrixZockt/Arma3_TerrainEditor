using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.Formats.TerrainBuilder;
using DiGii.TerrainStudio.Objects;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>The template libraries in the Assets panel: their list, their templates, and what can be done with both.</summary>
public sealed partial class AssetsViewModel
{
    /// <summary>The templates of a library are shown.</summary>
    public bool IsLibrary => Source?.Library is not null;

    /// <summary>The shown library has something its file has not.</summary>
    public bool CanSaveLibrary => IsPanel && Source is { Library: not null, IsChanged: true };

    public IReadOnlyList<TemplateLibrary> Libraries => session.Terrain?.World.Libraries ?? [];

    // ---- The list on the left ----

    private bool syncing;

    private void OnLibraries()
    {
        if (session.Terrain is null) return;
        var shown = Source;
        var library = shown?.Library;
        syncing = true;
        try
        {
            SyncLibraries();
            // The list box follows its item when others move; when its library is gone, the one that took its place is shown.
            int k = shown is null ? -1 : Sources.IndexOf(shown);
            SourceIndex = k >= 0 ? k : Math.Clamp(lastSource, 0, Math.Max(0, Sources.Count - 1));
        }
        finally { syncing = false; }
        OnPropertyChanged(nameof(IsLibrary));
        OnPropertyChanged(nameof(IsPrefabs));
        OnPropertyChanged(nameof(CanSaveLibrary));
        OnPropertyChanged(nameof(SearchHint));
        if (Source == shown && Source?.Library == library && StateIndex != 4) return;

        // A renamed template is another tile: the one that is selected is found again by what the Inspector shows.
        var chosen = session.SelectedTemplates;
        showingPicked = true;
        try
        {
            Fill();
            if (chosen.Count == 1 && !IsPicker) Selected = Items.FirstOrDefault(i => ReferenceEquals(i.Template, chosen[0]));
        }
        finally { showingPicked = false; }
        if (!IsPicker && IsLibrary) ShowPicked();
    }

    private int lastSource;

    /// <summary>The entries of the libraries as the terrain has them now; an entry stays the same one for its library.</summary>
    private void SyncLibraries()
    {
        var world = session.Terrain!.World;
        lastSource = SourceIndex;
        int first = Sources.TakeWhile(s => s.Library is null).Count();
        for (int i = Sources.Count - 1; i >= first; i--)
            if (!world.Libraries.Any(l => l.Key == Sources[i].Library!.Key)) Sources.RemoveAt(i);
        for (int i = 0; i < world.Libraries.Count; i++)
        {
            var library = world.Libraries[i];
            int at = first + i;
            int k = Sources.ToList().FindIndex(s => s.Library?.Key == library.Key);
            if (k < 0) Sources.Insert(at, new AssetSource(library.Name, 0, Icons.Folder));
            else if (k != at) Sources.Move(k, at);
            var s = Sources[at];
            (s.Library, s.Name, s.Count) = (library, library.Name, library.Templates.Count);
            s.IsChanged = LibraryStore.IsChanged(world, library);
            s.Tip = library.Path is null ? Tr($"{library.Name}\nNot saved to a .tml file yet; the project keeps it") : $"{library.Name}\n{library.Path}{(s.IsChanged ? Tr("\nChanged here, not saved to the file") : "")}";
        }
    }

    private void OnLibraryShown(TemplateLibrary library, ObjectTemplate? template)
    {
        int k = Sources.ToList().FindIndex(s => s.Library?.Key == library.Key);
        if (k < 0) return;
        Search = "";
        SourceIndex = k;
        TypeIndex = StateIndex = 0;
        if (template is not null) Selected = Items.FirstOrDefault(i => string.Equals(i.Name, template.Name, StringComparison.OrdinalIgnoreCase));
    }

    // ---- What is shown of a library ----

    /// <summary>What to look for in a library.</summary>
    public string[] States { get; } = [Tr("All templates"), Tr("Placed"), Tr("Not placed"), Tr("Model missing"), Tr("Name used twice")];
    [ObservableProperty] private int stateIndex;
    partial void OnStateIndexChanged(int value) { if (!filling && !syncing) Filter(); }

    /// <summary>Looks on the project drive which models are there; the tiles follow when it is known.</summary>
    private async void FindMissing(TemplateLibrary library)
    {
        var missing = await session.MissingModelsAsync(library);
        if (Source?.Library != library) return;
        bool changed = false;
        foreach (var a in all)
        {
            bool gone = missing.Contains(a.Path);
            changed |= gone != a.IsMissing;
            a.IsMissing = gone;
        }
        if (changed && StateIndex == 3) Filter();
    }

    // ---- What is picked ----

    private bool showingPicked;

    private void ShowPicked()
    {
        if (showingPicked) return;
        if (Source?.Library is not { } library) { session.SelectTemplates(null, []); return; }
        showingPicked = true;
        try { session.SelectTemplates(library, Picked.Select(p => p.Template).OfType<ObjectTemplate>().ToList()); }
        finally { showingPicked = false; }
    }

    /// <summary>An object was selected in the scene: the template is let go of, so clicking it again shows it again.</summary>
    private void OnTemplatesSelected()
    {
        if (showingPicked || session.SelectedTemplates.Count > 0 || !IsLibrary || Selected is null) return;
        Selected = null;
    }

    /// <summary>The picked items when the one under the mouse is among them, else that one alone.</summary>
    private IReadOnlyList<AssetItem> With(AssetItem? item) => item is null ? [] : Picked.Contains(item) ? Picked : [item];

    private ObjectTemplate[] Templates(AssetItem? item) => With(item).Select(i => i.Template).OfType<ObjectTemplate>().ToArray();

    // ---- Commands on templates ----

    [RelayCommand] private void DeleteTemplates(AssetItem? item) { if (Source?.Library is { } l) session.DeleteTemplates(l, Templates(item)); }
    [RelayCommand] private Task RenameTemplate(AssetItem? item) => Source?.Library is { } l && item?.Template is { } t ? session.RenameTemplateAsync(l, t) : Task.CompletedTask;
    [RelayCommand] private Task PickModel(AssetItem? item) => Source?.Library is { } l && item?.Template is { } t ? session.PickModelAsync(l, t) : Task.CompletedTask;

    [RelayCommand]
    private void DuplicateTemplates(AssetItem? item)
    {
        if (Source?.Library is not { } l || session.DuplicateTemplates(l, Templates(item)) is not { Count: > 0 } made) return;
        Selected = Items.FirstOrDefault(i => ReferenceEquals(i.Template, made[0]));
    }

    /// <summary>The picked models or templates go into a library as well (null: into a new one).</summary>
    public Task AddToLibraryAsync(TemplateLibrary? library, AssetItem? item) => AddToLibraryAsync(library, With(item));

    public async Task AddToLibraryAsync(TemplateLibrary? library, IReadOnlyList<AssetItem> chosen)
    {
        var items = chosen.Where(i => i.IsModel).Select(i => (i.Path, i.Template)).ToList();
        if (items.Count == 0) return;
        library ??= await session.NewLibraryAsync();
        if (library is not null) await session.AddToLibraryAsync(library, items);
    }

    /// <summary>What is being dragged can be dropped onto this entry.</summary>
    public bool TakesDrop(AssetSource? source, AssetItem? dragged) => source?.Library is { } l && dragged is { IsModel: true } && l.Key != Source?.Library?.Key;

    // ---- Commands on libraries ----

    [RelayCommand] private Task NewLibrary() => session.NewLibraryAsync();
    [RelayCommand] private Task LoadLibraries() => session.LoadLibrariesAsync();
    [RelayCommand] private Task LibraryFromFolder() => session.AddModelFolderAsync(null);
    [RelayCommand] private Task AddFolder(AssetSource? s) => s?.Library is { } l ? session.AddModelFolderAsync(l) : Task.CompletedTask;
    [RelayCommand] private Task RenameLibrary(AssetSource? s) => s?.Library is { } l ? session.RenameLibraryAsync(l) : Task.CompletedTask;
    [RelayCommand] private void RemoveLibrary(AssetSource? s) { if (s?.Library is { } l) session.RemoveLibrary(l); }
    [RelayCommand] private void LibraryUp(AssetSource? s) { if (s?.Library is { } l) session.MoveLibrary(l, -1); }
    [RelayCommand] private void LibraryDown(AssetSource? s) { if (s?.Library is { } l) session.MoveLibrary(l, 1); }
    [RelayCommand] private void DeleteNotPlaced(AssetSource? s) { if (s?.Library is { } l) session.DeleteNotPlaced(l); }
    [RelayCommand] private void ShowLibraryFile(AssetSource? s) { if (s?.Library?.Path is { } file) session.Dialogs?.ShowFolder(file); }
    [RelayCommand] private Task SaveLibraryAs(AssetSource? s) => s?.Library is { } l ? session.SaveLibraryAsync(l, elsewhere: true) : Task.CompletedTask;

    /// <summary>The library of the entry, or the one shown.</summary>
    [RelayCommand] private Task SaveLibrary(AssetSource? s) => (s ?? Source)?.Library is { } l ? session.SaveLibraryAsync(l) : Task.CompletedTask;

    /// <summary>How many templates of a library are not placed, for its menu.</summary>
    public int NotPlaced(AssetSource source) => source.Library is { } l && session.Terrain is { } t ? Editing.TemplateUse.NotPlaced(t.World, l).Count : 0;
}
