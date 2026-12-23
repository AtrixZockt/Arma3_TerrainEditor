using System.Security.Cryptography;
using System.Text.Json;

namespace DiGii.TerrainStudio.Formats.Build;

/// <summary>
/// Which files of terrain folders the editor wrote, and what was in them then. A file that is not in this list, or that
/// was changed since, is its owner's: it is read and never written.
/// </summary>
public sealed class WrittenFiles
{
    /// <param name="Print">A fingerprint of what was written.</param>
    /// <param name="From">What it was made from, for pictures: they are made anew when that changes.</param>
    private sealed record Entry(string Print, string? From);

    private readonly string? store;
    private readonly Dictionary<string, Entry> files = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="store">The file the list is kept in; null keeps it in memory.</param>
    public WrittenFiles(string? store)
    {
        this.store = store;
        try
        {
            if (store is not null && File.Exists(store) && JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(store)) is { } known)
                foreach (var (f, e) in known) files[f] = e;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { } // then every file counts as its owner's
    }

    /// <summary>Whether the file is there as the editor wrote it.</summary>
    public bool IsOurs(string file)
    {
        Entry? e;
        lock (files) if (!files.TryGetValue(Key(file), out e)) return false;
        return File.Exists(file) && Print(file) == e.Print;
    }

    public string? MadeFrom(string file) { lock (files) return files.GetValueOrDefault(Key(file))?.From; }

    /// <summary>Remembers a file as it is now.</summary>
    public void Note(string file, string? from = null)
    {
        var print = Print(file);
        lock (files)
        {
            files[Key(file)] = new(print, from);
            foreach (var gone in files.Keys.Where(f => !File.Exists(f) && Path.GetPathRoot(f) is { Length: > 0 } root && Directory.Exists(root)).ToList()) files.Remove(gone);
            if (store is null) return;
            Directory.CreateDirectory(Path.GetDirectoryName(store)!);
            File.WriteAllText(store + ".tmp", JsonSerializer.Serialize(files, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(store + ".tmp", store, overwrite: true);
        }
    }

    private static string Key(string file) => Path.GetFullPath(file);

    private static string Print(string file)
    {
        using var s = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(s));
    }
}
