using System.Collections.ObjectModel;
using System.Text.Json;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Lines;
using Dock.Model.Mvvm.Controls;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>A saved recipe in the Line recipes panel.</summary>
public sealed partial class LineRecipeItem(LineRecipe recipe, LineRecipesViewModel owner) : ObservableObject
{
    public LineRecipe Recipe { get; } = recipe;
    public LineRecipesViewModel Owner { get; } = owner;
    public string Name => Recipe.Name;
    public string Kind => Recipe.Kind switch { LineKind.Joined => Tr("End to end"), LineKind.Spaced => Tr("At a distance"), _ => Tr("With wires") };

    /// <summary>The model on its picture.</summary>
    public string? Model { get; } = recipe.Kind == LineKind.Wired ? WireSet.All.FirstOrDefault(s => s.Name == recipe.Wires)?.Pole : recipe.Pieces.MaxBy(p => p.Share)?.Path;
    public string Tip => $"{Name}\n{string.Join("\n", Recipe.Kind == LineKind.Wired ? [Model ?? ""] : Recipe.Pieces.Select(p => p.Path))}";
    [ObservableProperty] private Bitmap? picture;
}

/// <summary>The Line recipes panel: what lines can be made of. A click gives the line picked that recipe, or the next one drawn.</summary>
public sealed partial class LineRecipesViewModel : Tool
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private static readonly string[] Patterns = ["*.json"];
    private readonly EditorSession session;
    private bool refreshing, posted;

    public LineRecipesViewModel(EditorSession session)
    {
        this.session = session;
        Id = "LineRecipes";
        Title = Tr("Line recipes");
        session.LinesChanged += Queue;
        session.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(EditorSession.Terrain) or nameof(EditorSession.IsLine)) Queue(); };
        session.Thumbnails.Ready += (path, picture) =>
        {
            foreach (var i in Items) if (string.Equals(i.Model, path, StringComparison.OrdinalIgnoreCase)) i.Picture = picture;
        };
        Queue();
    }

    public ObservableCollection<LineRecipeItem> Items { get; } = [];

    public LineRecipeItem? Selected
    {
        get => Items.FirstOrDefault(i => string.Equals(i.Name, session.LineRecipeInUse.Name, StringComparison.OrdinalIgnoreCase));
        set { if (!refreshing && value is not null && value != Selected) session.UseLineRecipe(value.Recipe, Tr("Use recipe ") + value.Name); }
    }

    public string About => session.SelectedLine is null ? Tr("A click sets what the next line is made of") : Tr("A click changes the line in hand");

    /// <summary>A recipe to fill with models of one's own.</summary>
    internal static LineRecipe Empty(LineKind kind) => kind == LineKind.Wired
        ? new LineRecipe { Kind = kind, Wires = WireSet.All[0].Name, Spacing = 48 }
        : new LineRecipe { Kind = kind, Spacing = 10, FromRoad = 2 };

    [RelayCommand]
    private void New(LineKind kind) => session.UseLineRecipe(Empty(kind), Tr("New recipe"));

    [RelayCommand]
    private async Task Delete(LineRecipeItem? item)
    {
        if (item is null || session.Dialogs is not { } d) return;
        if (await d.ConfirmAsync(Tr("Delete saved recipe"), Tr($"Delete the saved recipe \"{item.Name}\"? Nothing on the terrain changes."), Tr("Delete"))) session.DeleteLineRecipe(item.Name);
    }

    // ---- Files, to share recipes ----

    [RelayCommand]
    private async Task Export(LineRecipeItem? item)
    {
        if (item is null || session.Dialogs is not { } d) return;
        string name = string.Concat(item.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        if (await d.SaveFileAsync(Tr("Export line recipe"), name + ".json", Tr("Line recipe"), "*.json") is not { } file) return;
        try
        {
            await File.WriteAllTextAsync(file, JsonSerializer.Serialize(item.Recipe, Json));
            session.Info(Tr($"Exported the line recipe {item.Name} to {file}"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { session.Warn(Tr($"{file} could not be written: {e.Message}")); }
    }

    [RelayCommand]
    private async Task Import()
    {
        if (session.Dialogs is not { } d) return;
        foreach (var file in await d.OpenFilesAsync(Tr("Import line recipes"), Tr("Line recipe"), Patterns))
        {
            LineRecipe? recipe = null;
            try { recipe = JsonSerializer.Deserialize<LineRecipe>(await File.ReadAllTextAsync(file)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
            if (recipe is null || recipe.Pieces is null || (recipe.Kind == LineKind.Wired ? recipe.Wires is null : recipe.Pieces.Count == 0)) { session.Warn(Tr($"{Path.GetFileName(file)} is not a line recipe")); continue; }
            session.AddLineRecipe(recipe.Clamped() with { Name = string.IsNullOrWhiteSpace(recipe.Name) ? Path.GetFileNameWithoutExtension(file) : recipe.Name.Trim() });
        }
    }

    // ---- Keeping up ----

    private void Queue()
    {
        if (posted) return;
        posted = true;
        Dispatcher.UIThread.Post(() => { posted = false; Refresh(); }, DispatcherPriority.Background);
    }

    private void Refresh()
    {
        refreshing = true;
        try
        {
            var recipes = session.Settings.LineRecipes;
            if (!recipes.SequenceEqual(Items.Select(i => i.Recipe), ReferenceEqualityComparer.Instance))
            {
                Items.Clear();
                foreach (var r in recipes) Items.Add(new LineRecipeItem(r, this));
            }
            foreach (var i in Items) if (i.Picture is null && i.Model is { } m && session.Thumbnails.TryGet(m, out var picture)) i.Picture = picture;
            OnPropertyChanged(string.Empty);
        }
        finally { refreshing = false; }
        // The pictures are drawn once lines are worked on.
        if (session.IsLine && session.Terrain?.Drive is { } drive)
            foreach (var i in Items.Reverse()) if (i.Picture is null && i.Model is { } m) session.Thumbnails.RequestFirst(m, drive);
    }
}
