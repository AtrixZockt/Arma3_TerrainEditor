using System.Text;
using DiGii.TerrainStudio.Objects;

namespace DiGii.TerrainStudio.Formats.Arma;

/// <summary>What to unpack of an addon file: what is meant of it and not on the project drive yet.</summary>
/// <param name="Only">The files meant; null for all.</param>
public sealed record UnpackAddon(AddonFile Addon, IReadOnlyList<PboEntry>? Only, int Files, long Bytes);

/// <summary>A mod with the files that are needed of it, and with all it has.</summary>
public sealed record UnpackMod(ArmaMod Mod, IReadOnlyList<UnpackAddon> Needed, IReadOnlyList<UnpackAddon> All)
{
    public int NeededFiles => Needed.Sum(a => a.Files);
    public long NeededBytes => Needed.Sum(a => a.Bytes);
    public long AllBytes => All.Sum(a => a.Bytes);
}

/// <param name="Kept">Files that were on the drive before and stayed as they were.</param>
/// <param name="Problems">What could not be unpacked, with the reason.</param>
public sealed record UnpackResult(int Files, long Bytes, int Kept, IReadOnlyList<string> Problems);

/// <summary>
/// Puts addons of installed mods on the project drive, where models have to lie to be shown and packed. Files that are there
/// already are never touched, and nothing is written outside the drive's folder, whatever a PBO says about its files.
/// Encrypted addons are left alone.
/// </summary>
public static class ModUnpacker
{
    /// <summary>
    /// What has to be unpacked so that models can be used: they themselves and the textures, materials and parts they name, and
    /// what those name in turn, found by reading them. A large mod has 14 GB, a few of its houses need some hundred MB.
    /// </summary>
    /// <param name="own">The folder of the user's own terrain: its files are never added to from a packed version of it.</param>
    public static IReadOnlyList<UnpackMod> Plan(GameClasses classes, IEnumerable<string> models, ProjectDrive drive, string? own = null, CancellationToken stop = default)
    {
        var needed = new Dictionary<AddonFile, List<PboEntry>>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var next = new Queue<string>(models.Select(ModelLibrary.Normalize).Where(m => !drive.Exists(m)));
        while (next.TryDequeue(out var path))
        {
            stop.ThrowIfCancellationRequested();
            if (!seen.Add(path) || classes.Locate(path) is not { Entry: { } entry } at || at.Addon.Mod.IsGame || IsOwn(at.Addon.Prefix, own) || drive.Exists(path)) continue;
            if (!needed.TryGetValue(at.Addon, out var entries)) needed[at.Addon] = entries = [];
            entries.Add(entry);
            bool model = path.EndsWith(".p3d", StringComparison.OrdinalIgnoreCase);
            if (!model && !path.EndsWith(".rvmat", StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                var data = new PboFile(at.Addon.File).Read(entry);
                foreach (var r in References(data)) next.Enqueue(r);
                if (model) foreach (var r in Parts(data)) next.Enqueue(r);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { } // unpacking will say what is wrong with it
        }
        return needed.GroupBy(a => a.Key.Mod).Select(g =>
        {
            stop.ThrowIfCancellationRequested();
            var all = classes.AddonsOf(g.Key).Where(a => !a.Encrypted && !IsOwn(a.Prefix, own)).Select(a => Missing(classes, a, drive)).Where(a => a.Files > 0).ToList();
            return new UnpackMod(g.Key, g.Select(a => new UnpackAddon(a.Key, a.Value, a.Value.Count, a.Value.Sum(e => (long)e.Size))).OrderBy(a => a.Addon.File, StringComparer.OrdinalIgnoreCase).ToList(), all);
        }).OrderByDescending(m => m.NeededBytes).ToList();
    }

    private static bool IsOwn(string prefix, string? own) => !string.IsNullOrEmpty(own)
        && (prefix.Equals(own.Trim('\\'), StringComparison.OrdinalIgnoreCase) || prefix.StartsWith(own.Trim('\\') + "\\", StringComparison.OrdinalIgnoreCase));

    private static UnpackAddon Missing(GameClasses classes, AddonFile addon, ProjectDrive drive)
    {
        var folder = drive.Resolve(addon.Prefix);
        var there = Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(folder, f)).ToHashSet(StringComparer.OrdinalIgnoreCase) : null;
        int files = 0;
        long bytes = 0;
        foreach (var (inside, e) in classes.Table(addon))
            if (there?.Contains(inside) != true) { files++; bytes += e.Size; }
        return new UnpackAddon(addon, null, files, bytes);
    }

    /// <summary>Unpacks addons. Stopping leaves only whole files behind.</summary>
    /// <param name="progress">Bytes done, and the addon at work.</param>
    public static UnpackResult Unpack(IReadOnlyList<UnpackAddon> addons, ProjectDrive drive, IProgress<(long Bytes, string Addon)>? progress = null, CancellationToken stop = default)
    {
        var problems = new List<string>();
        int files = 0, kept = 0;
        long bytes = 0, told = 0;
        foreach (var (addon, only, _, _) in addons)
        {
            var name = Path.GetFileName(addon.File);
            int refused = 0;
            try
            {
                if (addon.Encrypted) throw new InvalidDataException(Tr("it is encrypted"));
                var pbo = new PboFile(addon.File);
                using var from = pbo.Open();
                progress?.Report((bytes, name));
                foreach (var e in only ?? pbo.Entries)
                {
                    stop.ThrowIfCancellationRequested();
                    if (SafePath(addon.Prefix, e.Name) is not { } path) { refused++; continue; }
                    var to = Path.Combine(drive.Root, path);
                    // A readable config beside it is the source somebody works with; the packed one would only be in the way.
                    if (File.Exists(to) || Path.GetFileName(to).Equals("config.bin", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.ChangeExtension(to, ".cpp"))) { kept++; continue; }
                    var data = PboFile.Read(from, e);
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    var part = to + ".dtspart";
                    try
                    {
                        File.WriteAllBytes(part, data);
                        File.Move(part, to, overwrite: false);
                    }
                    catch { File.Delete(part); throw; }
                    files++;
                    bytes += data.Length;
                    if (bytes - told > 1 << 22) { told = bytes; progress?.Report((bytes, name)); }
                }
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                problems.Add($"{name}: {e.Message}");
                if (e is IOException && new DriveInfo(Path.GetPathRoot(Path.GetFullPath(drive.Root))!).AvailableFreeSpace < 1 << 26) break; // full: the rest fails as well
            }
            if (refused > 0) problems.Add(Tr($"{name}: {refused} files with names Windows cannot have"));
        }
        progress?.Report((bytes, ""));
        return new UnpackResult(files, bytes, kept, problems);
    }

    /// <summary>Where a file of an addon goes, below the drive's root; null for names that lead elsewhere or that Windows does not take.</summary>
    internal static string? SafePath(string prefix, string name)
    {
        var parts = (prefix + "\\" + name).Replace('/', '\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
        foreach (var p in parts)
            if (p.IndexOfAny(Bad) >= 0 || p.EndsWith('.') || p.EndsWith(' ') || p.StartsWith(' ') || Reserved.Contains(p.Split('.')[0].TrimEnd(' '), StringComparer.OrdinalIgnoreCase)) return null;
        var path = string.Join('\\', parts);
        return parts.Length == 0 || path.Length > 240 ? null : path;
    }

    private static readonly char[] Bad = [.. Path.GetInvalidFileNameChars(), ':', '*', '?', '"', '<', '>', '|'];
    private static readonly string[] Reserved = ["CON", "PRN", "AUX", "NUL", .. Enumerable.Range(1, 9).SelectMany(i => new[] { "COM" + i, "LPT" + i })];

    /// <summary>Models that are parts of a model: they stand in it as \folder\name, without the ending.</summary>
    internal static IEnumerable<string> Parts(byte[] data)
    {
        for (int i = 1; i < data.Length; i++)
        {
            if (data[i] != '\\' || data[i - 1] is not (0 or (byte)':')) continue;
            int end = i;
            while (end < data.Length && end - i < 250 && data[end] is >= 32 and < 127) end++;
            if (end < data.Length && data[end] == 0 && end - i > 5)
            {
                var path = Encoding.Latin1.GetString(data, i + 1, end - i - 1);
                int name = path.LastIndexOf('\\');
                int dot = path.IndexOf('.', name + 1); // proxy:\folder\name.001
                if (name > 0 && (dot < 0 || path[(dot + 1)..].All(char.IsAsciiDigit))) yield return (dot < 0 ? path : path[..dot]) + ".p3d";
            }
            i = end;
        }
    }

    private static readonly string[] Types = ["paa", "pac", "p3d", "rvmat"];

    /// <summary>The game paths of textures, materials and models written in a model or material, binary or not.</summary>
    internal static IEnumerable<string> References(byte[] data)
    {
        for (int i = 1; i + 3 < data.Length; i++)
        {
            if (data[i] != '.') continue;
            foreach (var type in Types)
            {
                int end = i + 1 + type.Length;
                if (end > data.Length || end < data.Length && IsText(data[end])) continue;
                bool same = true;
                for (int k = 0; k < type.Length && same; k++) same = (data[i + 1 + k] | 0x20) == type[k];
                if (!same) continue;
                int start = i;
                while (start > 0 && i - start < 250 && IsText(data[start - 1])) start--;
                var path = ModelLibrary.Normalize(Encoding.Latin1.GetString(data, start, end - start).Trim());
                if (path.Contains('\\')) yield return path;
                break;
            }
        }
        static bool IsText(byte b) => b >= 32 && b != '"' && b != ';' && b != '=' && b < 127;
    }
}
