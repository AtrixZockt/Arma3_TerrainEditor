using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Formats.TerrainBuilder;

/// <summary>
/// The .tml files behind a terrain's template libraries. A library changed in the editor stays in the project until it
/// is saved to its file, so a Terrain Builder project that uses the same file only sees it when that is wanted.
/// </summary>
public static class LibraryStore
{
    private static readonly ConditionalWeakTable<TemplateLibrary, string> Prints = new(); // a library in a terrain never changes

    /// <summary>The same for the same content, however the file it came from was laid out.</summary>
    public static string Fingerprint(TemplateLibrary library) =>
        Prints.GetValue(library, l => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(TmlFile.Write(l)))));

    /// <summary>The library is not what its .tml holds, or has no file yet.</summary>
    public static bool IsChanged(TerrainWorld world, TemplateLibrary library) =>
        library.Path is null || !world.LibraryFiles.TryGetValue(library.Path, out var print) || print != Fingerprint(library);

    /// <summary>Reads a .tml and remembers what it held.</summary>
    public static TemplateLibrary Load(TerrainWorld world, string path)
    {
        var library = TmlFile.Load(path);
        world.LibraryFiles[library.Path!] = Fingerprint(library);
        return library;
    }

    /// <summary>What is in the file now, or null when it is gone or cannot be read.</summary>
    public static TemplateLibrary? OnDisk(string? path)
    {
        if (path is null || !File.Exists(path)) return null;
        try { return TmlFile.Load(path); }
        catch (Exception e) when (e is IOException or System.Xml.XmlException or FormatException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The file holds something else than when it was last read or written here: another program saved it.</summary>
    public static bool ChangedOutside(TerrainWorld world, TemplateLibrary? onDisk) =>
        onDisk?.Path is { } path && world.LibraryFiles.TryGetValue(path, out var print) && print != Fingerprint(onDisk);

    /// <summary>
    /// Names in the file that the library no longer has although objects of their model stand on the terrain. Terrain
    /// Builder knows its objects by the template's name: a project of it that uses the file would lose them.
    /// </summary>
    public static List<string> NamesLost(TerrainWorld world, TemplateLibrary library, TemplateLibrary? onDisk)
    {
        if (onDisk is null) return [];
        var names = library.Templates.Select(t => t.Name).ToHashSet(StringComparer.Ordinal); // its hash minds the case
        var placed = TemplateUse.CountByModel(world);
        return onDisk.Templates.Where(t => !names.Contains(t.Name) && placed.ContainsKey(t.ModelPath)).Select(t => t.Name).Distinct().ToList();
    }

    /// <summary>
    /// Writes the library. The file appears complete or not at all, and one already there is first copied into
    /// <paramref name="backupFolder"/> (the newest <paramref name="keep"/> are kept). Returns the backup, if there was one to make.
    /// </summary>
    public static string? Save(TerrainWorld world, TemplateLibrary library, string path, string? backupFolder, int keep = 5)
    {
        path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".saving";
        string? backup = null;
        try
        {
            TmlFile.Save(library, temp);
            if (backupFolder is not null && File.Exists(path)) backup = Backup(path, backupFolder, keep);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
        world.LibraryFiles[path] = Fingerprint(library);
        return backup;
    }

    private static string Backup(string path, string folder, int keep)
    {
        Directory.CreateDirectory(folder);
        string name = Path.GetFileNameWithoutExtension(path);
        var copy = Path.Combine(folder, $"{name}_{DateTime.Now:yyyyMMdd_HHmmss_fff}.tml");
        File.Copy(path, copy);
        foreach (var old in Directory.GetFiles(folder, name + "_????????_??????_???.tml").OrderByDescending(f => f, StringComparer.Ordinal).Skip(Math.Max(1, keep)))
            File.Delete(old);
        return copy;
    }
}
