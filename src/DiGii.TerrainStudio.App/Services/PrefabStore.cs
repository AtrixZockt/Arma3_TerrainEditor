using DiGii.TerrainStudio.Formats.Prefabs;
using DiGii.TerrainStudio.Prefabs;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>A prefab and the file it is kept in.</summary>
public sealed record StoredPrefab(string File, Prefab Prefab)
{
    public string Name => Prefab.Name;
}

/// <summary>
/// The prefabs of this computer: one file each in a folder of their own, for every terrain. Files put there by hand
/// (from someone else) appear as well.
/// </summary>
public sealed class PrefabStore(string folder)
{
    public string Folder => folder;

    public IReadOnlyList<StoredPrefab> All { get; private set; } = [];

    /// <summary>Files that could not be read, with the reason.</summary>
    public IReadOnlyList<string> Problems { get; private set; } = [];

    /// <summary>The list changed.</summary>
    public event Action? Changed;

    /// <summary>What a deleted file goes through: the recycle bin, unless a test says otherwise.</summary>
    public Action<string> Discard { get; set; } = file =>
        Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(file, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);

    /// <summary>Reads the folder again.</summary>
    public void Reload()
    {
        var found = new List<StoredPrefab>();
        var problems = new List<string>();
        if (Directory.Exists(folder))
            foreach (var file in Directory.EnumerateFiles(folder, "*" + PrefabFile.Extension))
            {
                try { found.Add(new StoredPrefab(file, PrefabFile.Read(file))); }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { problems.Add($"{Path.GetFileName(file)}: {e.Message}"); }
            }
        All = found.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        Problems = problems;
        Changed?.Invoke();
    }

    public StoredPrefab? Find(string name) => All.FirstOrDefault(p => string.Equals(p.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Another version of a prefab was written over this file; comes before <see cref="Changed"/>.</summary>
    public event Action<string>? Replaced;

    /// <summary>The prefab that something placed was made with, whatever it is called now.</summary>
    public StoredPrefab? FindId(string id) => All.FirstOrDefault(p => p.Prefab.Id == id);

    /// <summary>Keeps another version of a prefab that is here; null when it is not.</summary>
    public StoredPrefab? Change(Prefab prefab)
    {
        if (FindId(prefab.Id) is not { } old) return null;
        PrefabFile.Write(old.File, prefab.Named(old.Name));
        Replaced?.Invoke(old.File);
        Reload();
        return FindId(prefab.Id);
    }

    /// <summary>Keeps a prefab; one of the same name is replaced and stays the same prefab for those placed with it.</summary>
    public StoredPrefab Save(Prefab prefab)
    {
        var old = Find(prefab.Name);
        if (old is not null) prefab = prefab.Named(prefab.Name, old.Prefab.Id);
        var file = old?.File ?? FreeFile(prefab.Name);
        PrefabFile.Write(file, prefab);
        Replaced?.Invoke(file);
        Reload();
        return All.First(p => p.File == file);
    }

    /// <summary>
    /// Keeps prefabs made from compositions. One from the same composition is replaced, under the name it has now; a prefab
    /// that only happens to have the same name stays, and the new one gets a number.
    /// </summary>
    public IReadOnlyList<StoredPrefab> Import(IEnumerable<Prefab> prefabs)
    {
        var names = All.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var written = new List<string>();
        foreach (var p in prefabs)
        {
            var old = All.FirstOrDefault(o => o.Prefab.SameOrigin(p) && !written.Contains(o.File, StringComparer.OrdinalIgnoreCase));
            string name = old?.Name ?? p.Name;
            for (int i = 2; old is null && !names.Add(name); i++) name = $"{p.Name} {i}";
            var file = old?.File ?? FreeFile(name);
            PrefabFile.Write(file, p.Named(name, old?.Prefab.Id));
            written.Add(file);
        }
        Reload();
        return written.Select(f => All.First(p => string.Equals(p.File, f, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    /// <summary>Another name, and a file name to go with it.</summary>
    public StoredPrefab Rename(StoredPrefab old, string name)
    {
        var file = FreeFile(name, old.File);
        PrefabFile.Write(file, old.Prefab.Named(name.Trim()));
        if (!string.Equals(file, old.File, StringComparison.OrdinalIgnoreCase)) File.Delete(old.File); // it lives on under the new name
        Reload();
        return All.First(p => string.Equals(p.File, file, StringComparison.OrdinalIgnoreCase));
    }

    public void Delete(StoredPrefab prefab)
    {
        if (File.Exists(prefab.File)) Discard(prefab.File);
        Reload();
    }

    /// <summary>A file for a name, without the characters Windows does not take; numbered when another prefab has it.</summary>
    private string FreeFile(string name, string? own = null)
    {
        var clean = string.Concat(name.Trim().Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).TrimEnd('.', ' ');
        if (clean.Length == 0) clean = "Prefab";
        for (int i = 1; ; i++)
        {
            var file = Path.Combine(folder, (i == 1 ? clean : $"{clean} {i}") + PrefabFile.Extension);
            if (!File.Exists(file) || string.Equals(file, own, StringComparison.OrdinalIgnoreCase)) return file;
        }
    }
}
