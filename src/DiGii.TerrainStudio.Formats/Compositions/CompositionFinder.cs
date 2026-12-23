using System.Collections.Concurrent;
using DiGii.TerrainStudio.Formats.Arma;

namespace DiGii.TerrainStudio.Formats.Compositions;

/// <summary>A composition on this computer.</summary>
/// <param name="Profile">Whose it is, or the folder it was found in; null for one from the Workshop.</param>
/// <param name="WorkshopId">Its Workshop number; 0 for one of a profile.</param>
/// <param name="Changed">When it was saved or downloaded.</param>
public sealed record FoundComposition(Composition Composition, ArmaProfile? Profile, ulong WorkshopId, DateTime Changed);

/// <summary>Finds the compositions saved in a profile and those subscribed to in the Workshop. Only reads.</summary>
public static class CompositionFinder
{
    public static IReadOnlyList<FoundComposition> InProfile(ArmaProfile profile, ICollection<string> problems) =>
        Read(Directory.Exists(profile.Compositions) ? Directory.EnumerateDirectories(profile.Compositions).Select(d => (d, 0ul)) : [], profile, problems);

    public static IReadOnlyList<FoundComposition> InWorkshop(IEnumerable<(ulong Id, string Folder)> items, ICollection<string> problems) =>
        Read(items.Select(i => (i.Folder, i.Id)), null, problems);

    /// <summary>Those in a folder of the user's choice and in the folders inside it, a download for example.</summary>
    public static IReadOnlyList<FoundComposition> InFolder(string folder, ICollection<string> problems)
    {
        var inside = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true };
        return Read(Directory.Exists(folder) ? Directory.EnumerateFiles(folder, Composition.FileName, inside).Select(f => (Path.GetDirectoryName(f)!, 0ul)).ToList() : [], new ArmaProfile(Path.GetFileName(folder.TrimEnd('\\', '/')), folder), problems);
    }

    private static List<FoundComposition> Read(IEnumerable<(string Folder, ulong Id)> folders, ArmaProfile? profile, ICollection<string> problems)
    {
        var found = new ConcurrentBag<FoundComposition>();
        var bad = new ConcurrentBag<string>();
        Parallel.ForEach(folders, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, f =>
        {
            if (!ArmaFolders.IsComposition(f.Folder)) return;
            try { found.Add(new FoundComposition(Composition.Read(f.Folder), profile, f.Id, File.GetLastWriteTime(Path.Combine(f.Folder, Composition.FileName)))); }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { bad.Add($"{f.Folder}: {e.Message}"); }
        });
        foreach (var b in bad.Order()) problems.Add(b);
        return found.OrderBy(c => c.Composition.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(c => c.WorkshopId).ToList();
    }
}
