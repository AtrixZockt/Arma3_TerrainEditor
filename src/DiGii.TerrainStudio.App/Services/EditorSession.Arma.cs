using System.Numerics;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Arma;
using DiGii.TerrainStudio.Prefabs;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>The game and its mods: compositions as prefabs, mods put on the project drive, and which of them the terrain uses.</summary>
public sealed partial class EditorSession
{
    private ArmaLibrary? arma;

    /// <summary>The game, its mods and profiles on this computer; tests give their own.</summary>
    public ArmaLibrary Arma { get => arma ??= new ArmaLibrary(cacheFolder: TerrainLoader.CacheFolder, chosenGame: () => Settings.ArmaFolder); set => arma = value; }

    /// <summary>The project drive in use: that of the open terrain, else the one used last.</summary>
    public ProjectDrive? Drive => Terrain?.Drive ?? (Settings.EffectiveProjectDrive() is { } root ? new ProjectDrive(root) : null);

    /// <summary>The window with the compositions of the profiles and the Workshop.</summary>
    public async Task AskCompositionsAsync()
    {
        if (Dialogs is not { } d) return;
        using var form = new CompositionsViewModel(this);
        await d.CompositionsAsync(form);
    }

    /// <summary>The window that tells which mods and DLCs the terrain uses.</summary>
    public async Task ShowUsedContentAsync()
    {
        if (Terrain is null || Dialogs is not { } d) return;
        using var form = new UsedContentViewModel(this);
        await d.UsedContentAsync(form);
    }

    /// <summary>
    /// Asks how much of the mods to put on the project drive, and does it.
    /// </summary>
    /// <param name="files">The models (and other files) that are needed.</param>
    /// <param name="then">What follows once they are there ("import"); null when nothing does.</param>
    /// <returns>What was chosen; <see cref="UnpackOutcome.Nothing"/> without a question when no installed mod has any of the files.</returns>
    public async Task<UnpackOutcome> AskUnpackAsync(GameClasses classes, IReadOnlyCollection<string> files, string? then = null)
    {
        if (Dialogs is not { } d || Drive is not { } drive || files.Count == 0) return UnpackOutcome.Nothing;
        if (!await Task.Run(() => files.Any(f => classes.Locate(f) is { Entry: not null } at && !at.Addon.Mod.IsGame))) return UnpackOutcome.Nothing;
        using var form = new UnpackViewModel(classes, files, drive, Terrain?.World.AddonPath, then);
        await d.UnpackAsync(form);
        if (form.Result is { } r)
        {
            foreach (var p in r.Problems) Warn(Tr("Unpacking ") + p);
            if (r.Files > 0) Info(Tr($"Added {r.Files:N0} files ({UnpackViewModel.Size(r.Bytes)}) of {string.Join(", ", form.Rows.Where(m => m.IsTicked).Select(m => m.Name))} to {drive.Root}"));
        }
        else if (form.Started) Info(Tr($"Stopped adding files to {drive.Root}. Those that came already stay there."));
        if (form.Started) await DriveGrewAsync();
        return form.Outcome;
    }

    /// <summary>Models that were missing may have come: the 3D view tries them again, the panels show them.</summary>
    public event Action? ModelsArrived;

    /// <summary>Files were added to the project drive: models of the terrain that were not there get their size and are drawn.</summary>
    public async Task DriveGrewAsync()
    {
        if (Terrain is not { Drive: { } drive } t) return;
        var world = t.World;
        var missing = world.Models.Models.Where(m => m.Center is null || m.Problem is not null).Select(m => m.Path).Where(drive.Exists).ToList();
        if (missing.Count > 0)
        {
            var fresh = await ReadModelsAsync(missing);
            if (Terrain != t) return; // closed meanwhile
            AddModels(fresh);
            foreach (var m in missing) Thumbnails.Forget(m);
        }
        Thumbnails.ForgetPartial();
        wallPlans = null;
        surfaces?.ForgetMissing();
        foreach (var (path, there) in modelFiles) if (!there) modelFiles.TryRemove(path, out _);
        ModelsArrived?.Invoke();
        if (missing.Count == 0) return;
        var came = missing.Select(m => world.Models.TryGetIndex(m, out int i) ? i : -1).ToHashSet();
        var objects = Enumerable.Range(0, world.Objects.Count).Where(k => came.Contains(world.Objects[k].ModelIndex)).ToArray();
        ObjectsChanged?.Invoke(new ObjectChange(objects, Structure: true)); // their boxes are known now
        Info(Tr($"{missing.Count:N0} models that were missing are there now."));
    }

    /// <summary>Keeps prefabs made from compositions, and shows them in the Assets panel.</summary>
    public bool ImportPrefabs(IReadOnlyList<Prefab> made)
    {
        if (made.Count == 0) return false;
        try
        {
            var stored = Prefabs.Import(made);
            foreach (var s in stored) Thumbnails.Forget(s.File);
            Info(stored.Count == 1 ? Tr($"Imported the composition {stored[0].Name} with {Count(stored[0].Prefab.Items.Count)}. It is in the Assets panel under Prefabs.")
                : Tr($"Imported {stored.Count:N0} compositions. They are in the Assets panel under Prefabs."));
            PrefabSaved?.Invoke(stored[0]);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Prefabs.Reload();
            Error(Tr("Could not import the compositions: ") + e.Message);
            return false;
        }
    }

    /// <summary>Selects every object with one of these models, in the layers that are shown.</summary>
    public void SelectAllOf(IEnumerable<string> models)
    {
        if (Terrain is not { } t) return;
        var wanted = models.Select(m => t.World.Models.TryGetIndex(m, out int i) ? i : -1).ToHashSet();
        Select(Enumerable.Range(0, t.World.Objects.Count).Where(k => wanted.Contains(t.World.Objects[k].ModelIndex)));
    }
}
