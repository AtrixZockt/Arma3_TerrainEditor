using DiGii.TerrainStudio.Prefabs;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>Prefabs: groups of objects kept under a name and placed again, on any terrain.</summary>
public sealed partial class EditorSession
{
    private PrefabStore? prefabs;

    public PrefabStore Prefabs
    {
        get
        {
            if (prefabs is not null) return prefabs;
            prefabs = new PrefabStore(Path.Combine(Path.GetDirectoryName(Settings.FilePath) ?? AppSettings.Folder, "prefabs"));
            prefabs.Reload();
            foreach (var p in prefabs.Problems) Warn("Prefab " + p);
            prefabs.Replaced += Thumbnails.Forget;
            prefabs.Changed += OnPrefabsStored;
            return prefabs;
        }
    }

    /// <summary>Asks for a name and keeps the selected objects under it.</summary>
    public async Task<bool> SaveSelectionAsPrefabAsync()
    {
        if (Terrain is not { } t || Dialogs is not { } d) return false;
        if (selection.Count == 0) { Warn(Tr("Select the objects of the prefab first.")); return false; }
        var objects = selection.ToArray();
        var kinds = objects.GroupBy(k => t.World.Objects[k].ModelIndex).OrderByDescending(g => g.Count()).ToList();
        string suggested = kinds.Count == 1 ? t.World.Models[kinds[0].Key].Name : "Prefab";
        for (int i = 2; Prefabs.Find(suggested) is not null; i++) suggested = (kinds.Count == 1 ? t.World.Models[kinds[0].Key].Name : "Prefab") + " " + i;
        var name = await d.AskTextAsync(Tr("Save as prefab"), objects.Length == 1 ? Tr("Name of the prefab") : Tr($"Name of the prefab with these {objects.Length:N0} objects"), suggested);
        if (string.IsNullOrWhiteSpace(name)) return false;
        name = name.Trim();
        if (Prefabs.Find(name) is { } old && !await d.ConfirmAsync(Tr("Save as prefab"), Tr($"There is a prefab \u201c{old.Name}\u201d with {Count(old.Prefab.Items.Count)}. Replace it?"), Tr("Replace"))) return false;
        try
        {
            var stored = Prefabs.Save(Prefab.From(t.World, objects, name));
            Info(Tr($"Saved the prefab {name} with {Count(objects.Length)}. It is in the Assets panel under Prefabs."));
            PrefabSaved?.Invoke(stored);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Error(Tr($"Could not save the prefab {name}: {e.Message}"));
            return false;
        }
    }

    /// <summary>A prefab was saved from the selection: the Assets panel shows it.</summary>
    public event Action<StoredPrefab>? PrefabSaved;

    public async Task RenamePrefabAsync(StoredPrefab prefab)
    {
        if (Dialogs is not { } d) return;
        var name = (await d.AskTextAsync(Tr("Rename prefab"), Tr("Name of the prefab"), prefab.Name))?.Trim();
        if (string.IsNullOrEmpty(name) || name == prefab.Name) return;
        if (Prefabs.Find(name) is { } other && other.File != prefab.File) { Warn(Tr($"There is a prefab {other.Name} already.")); return; }
        try { Prefabs.Rename(prefab, name); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error(Tr($"Could not rename the prefab: {e.Message}")); }
    }

    public async Task DeletePrefabAsync(StoredPrefab prefab)
    {
        if (Dialogs is not { } d || !await d.ConfirmAsync(Tr("Delete prefab"), Tr($"Delete the prefab \u201c{prefab.Name}\u201d? Its file goes to the recycle bin; what was placed with it stays."), Tr("Delete"))) return;
        try
        {
            Prefabs.Delete(prefab);
            Thumbnails.Forget(prefab.File);
            Info(Tr($"Deleted the prefab {prefab.Name}."));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException) { Error(Tr($"Could not delete the prefab: {e.Message}")); }
    }

    private static string Count(int objects) => objects == 1 ? Tr("1 object") : Tr($"{objects:N0} objects");
}
