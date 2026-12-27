using System.Text;
using System.Text.RegularExpressions;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Formats.Arma;

/// <summary>What a terrain uses a file for.</summary>
public enum UseKind { Object, Ground, Road }

/// <param name="Objects">How many objects have this model; 0 for files of the ground and the roads.</param>
public sealed record UsedFile(string Path, UseKind Kind, int Objects, bool OnDrive);

/// <summary>A mod, a DLC or a part of the game a terrain takes something from.</summary>
/// <param name="Mod">Null when it is not installed on this computer.</param>
/// <param name="Addons">What config.cpp has to name in requiredAddons, the most used first.</param>
/// <param name="Guessed">The addons are encrypted: their names are those of the files, which is not always what they are called inside.</param>
public sealed record UsedSource(string Name, ArmaMod? Mod, IReadOnlyList<UsedFile> Files, IReadOnlyList<string> Addons, bool Guessed)
{
    /// <summary>Everybody with the game has it, and it is always loaded.</summary>
    public bool IsGame => Mod?.IsGame == true && !IsExpansion;
    public bool IsExpansion => Mod is { IsGame: true, Name: ArmaMod.ContactExpansion };
    public bool IsCreatorDlc => Mod?.IsCreatorDlc == true || Mod is null && CreatorDlcs.OfPath(Files[0].Path) is not null;
    public int Objects => Files.Sum(f => f.Objects);
    public int Models => Files.Count(f => f.Kind == UseKind.Object);
    public int NotOnDrive => Files.Count(f => !f.OnDrive);
}

/// <summary>
/// Everything a terrain uses that is not its own: where each model, ground texture and road texture comes from, and which
/// addons config.cpp has to require for it. Only reads.
/// </summary>
public sealed partial class UsedContent
{
    /// <summary>Mods and DLCs first, the most used first; the parts of the game after them.</summary>
    public IReadOnlyList<UsedSource> Sources { get; }

    /// <summary>The terrain's config.cpp, when it is on the project drive.</summary>
    public string? ConfigFile { get; }

    /// <summary>What it requires now.</summary>
    public IReadOnlyList<string> Required { get; }

    public IEnumerable<UsedSource> Mods => Sources.Where(s => !s.IsGame);

    /// <summary>Addons of mods and DLCs that config.cpp should name and does not.</summary>
    public IReadOnlyList<string> NotRequired => Mods.SelectMany(s => s.Addons).Except(Required, StringComparer.OrdinalIgnoreCase).ToList();

    public UsedContent(TerrainWorld world, GameClasses classes, ProjectDrive drive, CancellationToken stop = default)
    {
        var own = world.AddonPath?.Trim('\\');
        bool Own(string path) => own is { Length: > 0 } && path.StartsWith(own + "\\", StringComparison.OrdinalIgnoreCase);

        var counts = new int[world.Models.Count];
        foreach (var o in world.Objects) if (!o.Deleted) counts[o.ModelIndex]++;
        var files = new List<UsedFile>();
        for (int i = 0; i < counts.Length; i++)
            if (counts[i] > 0 && !Own(world.Models[i].Path)) files.Add(new UsedFile(world.Models[i].Path, UseKind.Object, counts[i], drive.Exists(world.Models[i].Path)));

        if (own is { Length: > 0 } && Directory.Exists(drive.Resolve(own)))
        {
            var folder = drive.Resolve(own);
            foreach (var (name, kind) in new[] { ("layers.cfg", UseKind.Ground), ("roadslib.cfg", UseKind.Road) })
                foreach (var file in Directory.EnumerateFiles(folder, name, new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true }))
                    foreach (var path in Outside(file)) files.Add(new UsedFile(path, kind, 0, drive.Exists(path)));
            var config = Path.Combine(folder, "config.cpp");
            if (File.Exists(config)) ConfigFile = config;
        }
        Required = ConfigFile is null ? [] : RequiredIn(TextOf(ConfigFile));

        // The terrain's own files name others, in the end those of the game or a mod: layers.cfg, its materials, their textures.
        IEnumerable<string> Outside(string start)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var next = new Stack<string>([start]);
            while (next.TryPop(out var file))
            {
                stop.ThrowIfCancellationRequested();
                byte[] data;
                try { data = File.ReadAllBytes(file); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
                foreach (var r in ModUnpacker.References(data))
                    if (!seen.Add(r)) continue;
                    else if (!Own(r)) yield return r;
                    else if (r.EndsWith(".rvmat", StringComparison.OrdinalIgnoreCase)) next.Push(drive.Resolve(r));
            }
        }

        var found = new Dictionary<(string, ulong), (string Name, ArmaMod? Mod, List<UsedFile> Files, Dictionary<string, int> Addons, bool Guessed)>();
        var onDrive = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in files.DistinctBy(f => (f.Path.ToLowerInvariant(), f.Kind)))
        {
            stop.ThrowIfCancellationRequested();
            var at = classes.Locate(f.Path);
            string name;
            IReadOnlyList<string> addons;
            if (at is { } a)
            {
                name = a.Addon.Mod.Name;
                addons = a.Addon.Encrypted ? [Path.GetFileNameWithoutExtension(a.Addon.File)] : a.Addon.PatchesOf(a.Inside);
            }
            else
            {
                addons = f.OnDrive ? OnDrive(Path.GetDirectoryName(f.Path) ?? "") : [];
                name = CreatorDlcs.OfPath(f.Path) ?? (IsGamePath(f.Path) ? "Arma 3" : string.Join('\\', f.Path.Split('\\').SkipLast(1).Take(3)));
            }
            var key = (name.ToLowerInvariant(), at?.Addon.Mod.WorkshopId ?? 0);
            if (!found.TryGetValue(key, out var s))
                found[key] = s = (name, at?.Addon.Mod ?? (at is null && name == "Arma 3" ? new ArmaMod("Arma 3", "", 0, true) : null), [], new(StringComparer.OrdinalIgnoreCase), at?.Addon.Encrypted == true);
            s.Files.Add(f);
            foreach (var p in addons) s.Addons[p] = s.Addons.GetValueOrDefault(p) + Math.Max(1, f.Objects);
        }
        Sources = found.Values.Select(s => new UsedSource(s.Name, s.Mod,
                s.Files.OrderByDescending(f => f.Objects).ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList(),
                s.Addons.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.OrdinalIgnoreCase).Select(p => p.Key).ToList(), s.Guessed))
            .OrderBy(s => s.IsGame).ThenByDescending(s => s.Objects).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();

        // Not in any installed mod: an addon somebody made or unpacked themselves. The config above the file tells its name.
        IReadOnlyList<string> OnDrive(string folder)
        {
            if (folder.Length == 0) return [];
            if (onDrive.TryGetValue(folder, out var known)) return known;
            IReadOnlyList<string> names = [];
            foreach (var config in new[] { "config.cpp", "config.bin" })
            {
                var file = drive.Resolve(folder + "\\" + config);
                if (!File.Exists(file)) continue;
                try { names = GameConfig.Read(file).Class("CfgPatches")?.Classes.Select(c => c.Name).ToList() ?? []; }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { }
                if (names.Count > 0) break;
            }
            return onDrive[folder] = names.Count > 0 ? names : OnDrive(Path.GetDirectoryName(folder) ?? "");
        }
    }

    private static bool IsGamePath(string path) => path.StartsWith(@"a3\", StringComparison.OrdinalIgnoreCase) || path.StartsWith(@"core\", StringComparison.OrdinalIgnoreCase);

    private static string TextOf(string file)
    {
        try { return File.ReadAllText(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
    }

    /// <summary>The names in requiredAddons of a config.cpp, which may be written for the preprocessor and is therefore not parsed as a whole.</summary>
    internal static IReadOnlyList<string> RequiredIn(string config)
    {
        config = Comments().Replace(config, m => m.Value[0] == '"' ? m.Value : " ");
        return RequiredSetting().Matches(config).SelectMany(m => Quoted().Matches(m.Groups[1].Value)).Select(m => m.Groups[1].Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    [GeneratedRegex("""  "[^"\n]*" | //[^\n]* | /\*.*?\*/  """, RegexOptions.IgnorePatternWhitespace | RegexOptions.Singleline)]
    private static partial Regex Comments();

    [GeneratedRegex(@"\brequiredAddons\s*\[\s*\]\s*\+?=\s*\{(.*?)\}", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex RequiredSetting();

    [GeneratedRegex("\"([^\"]+)\"")]
    private static partial Regex Quoted();

    /// <summary>The line for config.cpp: what it requires now, and what is missing.</summary>
    public string RequiredAddonsLine()
    {
        var all = Required.Concat(NotRequired).ToList();
        return "requiredAddons[] = { " + string.Join(", ", all.Select(a => $"\"{a}\"")) + " };";
    }

    /// <summary>The mods and DLCs as text, with their pages: for the description of the terrain and the required items on the Workshop.</summary>
    public string ModList()
    {
        var text = new StringBuilder();
        foreach (var s in Mods)
        {
            text.Append(s.Name);
            if (s.IsCreatorDlc) text.Append(" (Creator DLC)");
            else if (s.IsExpansion) text.Append(Tr(" (DLC of Arma 3 that has to be switched on in the launcher)"));
            if (s.Mod is { WorkshopId: > 0 } m) text.Append(": ").Append(ArmaFolders.WorkshopPage(m.WorkshopId));
            text.AppendLine();
        }
        return text.ToString();
    }
}
