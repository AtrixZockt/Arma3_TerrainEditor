using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using DiGii.TerrainStudio.Objects;

namespace DiGii.TerrainStudio.Formats.Arma;

/// <summary>What a class of the game is, as far as a terrain is concerned.</summary>
public enum GameClassKind
{
    /// <summary>A house, wall, plant, piece of furniture, crate: can stand on a terrain.</summary>
    Object,
    /// <summary>A person, an animal, or something they drive or carry: weapons and items lying about are drawn by the game itself.</summary>
    Vehicle,
    /// <summary>A helper without anything to see.</summary>
    Logic,
}

/// <param name="Model">The model as the terrain names it, for example a3\structures_f\mil\bagfence\bagfence_long_f.p3d; null when it has none.</param>
public sealed record GameClassInfo(string? Model, GameClassKind Kind, ArmaMod Source);

/// <summary>An addon file of the game or of a mod, and the folder of the game its files appear in.</summary>
/// <param name="Encrypted">An .ebo: nothing but its folder can be read.</param>
/// <param name="Patches">The addon names (CfgPatches) it defines, each with the folder inside the file its config is in.</param>
public sealed record AddonFile(string File, string Prefix, ArmaMod Mod, bool Encrypted, IReadOnlyList<(string Name, string Folder)> Patches)
{
    /// <summary>The addon names a file in it belongs to: those of the config nearest above it.</summary>
    public IReadOnlyList<string> PatchesOf(string inside)
    {
        var above = Patches.Where(p => p.Folder.Length == 0 || inside.StartsWith(p.Folder + "\\", StringComparison.OrdinalIgnoreCase)).ToList();
        if (above.Count == 0) above = Patches.ToList();
        int depth = above.Count == 0 ? 0 : above.Max(p => p.Folder.Length);
        return above.Where(p => p.Folder.Length == depth).Select(p => p.Name).ToList();
    }
}

/// <summary>
/// Which model each class of the game and of the installed mods has. Compositions and missions name classes, terrains name
/// models; the game's configs connect the two. They are read out of the addon files, once: what was found is kept in a file.
/// Encrypted addons (.ebo, some DLCs) are not read.
/// </summary>
public sealed partial class GameClasses
{
    private sealed record Defined(string Name, string? Base, string? Model);
    private sealed record Addon(long Size, long Time, string Prefix, bool Encrypted, (string Name, string Folder)[] Patches, Defined[] Classes);

    private readonly Dictionary<string, (string? Base, string? Model, ArmaMod Source)> classes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ArmaMod> patches = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, GameClassInfo?> known = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, List<AddonFile>> covering = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Dictionary<string, PboEntry>> tables = new(StringComparer.OrdinalIgnoreCase);

    public int Count => classes.Count;

    /// <summary>Addon files looked at, and of them those read anew.</summary>
    public int AddonFiles { get; private set; }
    public int ReadAnew { get; private set; }

    /// <summary>Addon files that could not be read, with the reason.</summary>
    public List<string> Problems { get; } = new();

    /// <summary>What a class is; null when no readable addon on this computer defines it.</summary>
    public GameClassInfo? Find(string name)
    {
        if (known.TryGetValue(name, out var info)) return info;
        string? model = null, at = name;
        ArmaMod? source = null;
        var kind = GameClassKind.Object;
        for (int i = 0; i < 100 && at is not null; i++)
        {
            if (at.Equals("AllVehicles", StringComparison.OrdinalIgnoreCase)) kind = GameClassKind.Vehicle;
            if (at.Equals("Logic", StringComparison.OrdinalIgnoreCase)) kind = GameClassKind.Logic;
            if (!classes.TryGetValue(at, out var c)) break;
            source ??= c.Source;
            model ??= c.Model;
            at = c.Base;
        }
        // A model without a folder is one of the engine's old placeholders ("bmp"); an empty one means nothing is seen.
        if (model is not null)
        {
            model = ModelLibrary.Normalize(model);
            if (!model.Contains('\\')) model = null;
            else if (!model.EndsWith(".p3d", StringComparison.OrdinalIgnoreCase)) model += ".p3d";
        }
        // Weapons, helmets and items on the ground all have one of a few stand-ins (dummyweapon.p3d) as their model.
        var file = model?[(model.LastIndexOf('\\') + 1)..] ?? "";
        if (file.StartsWith("dummy", StringComparison.OrdinalIgnoreCase)) kind = GameClassKind.Vehicle;
        else if (file.Equals("empty.p3d", StringComparison.OrdinalIgnoreCase)) model = null;
        return known[name] = source is null ? null : new GameClassInfo(model, kind, source);
    }

    /// <summary>
    /// The addon file a game path comes from, and the entry in it. For encrypted addons without the entry: that their folder
    /// covers the path is all that can be known. Null when nothing on this computer has it.
    /// </summary>
    public (AddonFile Addon, string Inside, PboEntry? Entry)? Locate(string gamePath)
    {
        gamePath = ModelLibrary.Normalize(gamePath);
        (AddonFile, string, PboEntry?)? guess = null;
        for (int cut = gamePath.LastIndexOf('\\'); cut > 0; cut = gamePath.LastIndexOf('\\', cut - 1))
        {
            if (!covering.TryGetValue(gamePath[..cut], out var addons)) continue;
            var inside = gamePath[(cut + 1)..];
            foreach (var a in addons)
                if (a.Encrypted) guess ??= (a, inside, null);
                else if (Table(a).TryGetValue(inside, out var e)) return (a, inside, e);
        }
        return guess;
    }

    /// <summary>The parts of the game and the mods with at least one addon that could be read.</summary>
    public IEnumerable<ArmaMod> Mods => covering.Values.SelectMany(a => a).Select(a => a.Mod).Distinct();

    /// <summary>The addon files of a mod.</summary>
    public IEnumerable<AddonFile> AddonsOf(ArmaMod mod) => covering.Values.SelectMany(a => a).Where(a => a.Mod == mod).OrderBy(a => a.File, StringComparer.OrdinalIgnoreCase);

    internal Dictionary<string, PboEntry> Table(AddonFile addon) => tables.GetOrAdd(addon.File, file =>
    {
        var table = new Dictionary<string, PboEntry>(StringComparer.OrdinalIgnoreCase);
        try { foreach (var e in new PboFile(file).Entries) table.TryAdd(ModelLibrary.Normalize(e.Name), e); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { } // it was readable a moment ago: gone, or being updated by Steam
        return table;
    });

    /// <summary>The mod an addon (a name in a composition's requiredAddons) belongs to; null when it is not on this computer.</summary>
    public ArmaMod? OwnerOf(string addon) => patches.GetValueOrDefault(addon);

    /// <summary>Reads the game's addons and those of all downloaded mods.</summary>
    /// <param name="cacheFile">Where to keep what was read; null for nowhere.</param>
    public static GameClasses Load(string? gameFolder, IEnumerable<(ulong Id, string Folder)> mods, string? cacheFile, IProgress<double>? progress = null, CancellationToken stop = default)
    {
        var all = new GameClasses();
        var files = new List<(FileInfo File, ArmaMod Mod)>();
        var workshop = mods.OrderBy(m => m.Id).ToList();
        if (gameFolder is not null && Directory.Exists(gameFolder))
        {
            foreach (var (folder, name) in GameParts)
                Add(new ArmaMod(name, Path.Combine(gameFolder, folder), 0, true), folder == "" ? "Addons" : Path.Combine(folder, "Addons"), gameFolder);
            // Creator DLCs lie beside them, and mods that were put there by hand (@name).
            foreach (var folder in Directory.EnumerateDirectories(gameFolder).Order(StringComparer.OrdinalIgnoreCase))
            {
                var part = Path.GetFileName(folder);
                if (GameParts.Any(p => Is(p.Folder, part)) || Is(part, "Addons") || !Directory.Exists(Path.Combine(folder, "addons"))) continue;
                if (part.StartsWith('@'))
                {
                    ulong id = PublishedId(folder);
                    if (id == 0 || workshop.All(w => w.Id != id)) Add(new ArmaMod(ModName(folder, part), folder, id, false), "addons", folder);
                }
                else if (CreatorDlcs.OfFolder(part) is { } dlc) Add(new ArmaMod(dlc, folder, 0, false, true), "addons", folder);
                else if (Directory.EnumerateFiles(Path.Combine(folder, "addons"), "*.ebo").Any()) Add(new ArmaMod(ModName(folder, part).Replace("Arma 3 Creator DLC: ", ""), folder, 0, false, true), "addons", folder);
            }
        }
        foreach (var (id, folder) in workshop)
            if (Directory.Exists(Path.Combine(folder, "addons"))) Add(new ArmaMod(ModName(folder, id.ToString()), folder, id, false), "addons", folder);
        void Add(ArmaMod mod, string addons, string root)
        {
            var folder = new DirectoryInfo(Path.Combine(root, addons));
            if (folder.Exists) files.AddRange(folder.EnumerateFiles().Where(f => Is(f.Extension, ".pbo") || Is(f.Extension, ".ebo")).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).Select(f => (f, mod)));
        }

        var cache = ReadCache(cacheFile);
        var addons = new Addon?[files.Count];
        var problems = new ConcurrentQueue<string>();
        int done = 0, anew = 0;
        Parallel.For(0, files.Count, new ParallelOptions { CancellationToken = stop, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, i =>
        {
            var f = files[i].File;
            if (cache.TryGetValue(f.FullName, out var a) && a.Size == f.Length && a.Time == f.LastWriteTimeUtc.Ticks) addons[i] = a;
            else
            {
                try { addons[i] = ReadAddon(f); }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { problems.Enqueue($"{f.FullName}: {e.Message}"); }
                Interlocked.Increment(ref anew);
            }
            int n = Interlocked.Increment(ref done);
            if ((n & 31) == 0) progress?.Report((double)n / files.Count);
        });
        all.Problems.AddRange(problems.Order());
        (all.AddonFiles, all.ReadAnew) = (files.Count, anew);
        if (anew > 0 || cache.Count != files.Count) WriteCache(cacheFile, files.Select((f, i) => (f.File.FullName, addons[i])));

        // The first to say something about a class is taken at its word: the game before its mods. Others only fill in what is missing.
        for (int i = 0; i < files.Count; i++)
        {
            if (addons[i] is not { } a) continue;
            foreach (var (p, _) in a.Patches) all.patches.TryAdd(p, files[i].Mod);
            if (!all.covering.TryGetValue(a.Prefix, out var same)) all.covering[a.Prefix] = same = [];
            same.Add(new AddonFile(files[i].File.FullName, a.Prefix, files[i].Mod, a.Encrypted, a.Patches));
            foreach (var c in a.Classes)
                all.classes[c.Name] = all.classes.TryGetValue(c.Name, out var old) ? (old.Base ?? c.Base, old.Model ?? c.Model, old.Source) : (c.Base, c.Model, files[i].Mod);
        }
        return all;
    }

    /// <summary>The game's own folders with addons, and what is sold under these names.</summary>
    private static readonly (string Folder, string Name)[] GameParts =
    [
        ("", "Arma 3"), ("Curator", "Arma 3"), ("Kart", "Karts"), ("Heli", "Helicopters"), ("Mark", "Marksmen"), ("Expansion", "Apex"), ("Jets", "Jets"),
        ("Argo", "Malden"), ("Orange", "Laws of War"), ("Tacops", "Tac-Ops"), ("Tank", "Tanks"), ("Enoch", "Contact"), ("Contact", ArmaMod.ContactExpansion), ("AoW", "Art of War"),
    ];

    private static ulong PublishedId(string folder)
    {
        try { return File.Exists(Path.Combine(folder, "meta.cpp")) && IdSetting().Match(File.ReadAllText(Path.Combine(folder, "meta.cpp"))) is { Success: true } m && ulong.TryParse(m.Groups[1].Value, out ulong id) ? id : 0; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    [GeneratedRegex(@"^\s*publishedid\s*=\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex IdSetting();

    /// <summary>The mods and creator DLCs on this computer that the game can be started with, by name.</summary>
    public static IReadOnlyList<ArmaMod> Installed(string? gameFolder, IEnumerable<(ulong Id, string Folder)> workshop)
    {
        var found = workshop.Where(w => Directory.Exists(Path.Combine(w.Folder, "addons"))).Select(w => new ArmaMod(ModName(w.Folder, w.Id.ToString()), w.Folder, w.Id, false)).ToList();
        if (gameFolder is not null && Directory.Exists(gameFolder))
            foreach (var folder in Directory.EnumerateDirectories(gameFolder))
            {
                var part = Path.GetFileName(folder);
                if (!Directory.Exists(Path.Combine(folder, "addons"))) continue;
                if (part.StartsWith('@') && PublishedId(folder) is var id && (id == 0 || found.All(m => m.WorkshopId != id))) found.Add(new ArmaMod(ModName(folder, part), folder, id, false));
                else if (CreatorDlcs.OfFolder(part) is { } dlc) found.Add(new ArmaMod(dlc, folder, 0, false, true));
            }
        return found.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string ModName(string folder, string otherwise)
    {
        foreach (var file in new[] { "mod.cpp", "meta.cpp" })
            try
            {
                var path = Path.Combine(folder, file);
                if (File.Exists(path) && NameSetting().Match(File.ReadAllText(path)) is { Success: true } m && m.Groups[1].Value.Trim() is { Length: > 0 } name && !name.StartsWith('$')) return name;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return otherwise.TrimStart('@');
    }

    [GeneratedRegex("""^\s*name\s*=\s*"([^"]*)"\s*;""", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex NameSetting();

    private static Addon ReadAddon(FileInfo file)
    {
        if (Is(file.Extension, ".ebo"))
            return new Addon(file.Length, file.LastWriteTimeUtc.Ticks, PboFile.PrefixOfEncrypted(file.FullName) ?? Path.GetFileNameWithoutExtension(file.Name), true, [], []);
        var pbo = new PboFile(file.FullName);
        var patches = new List<(string, string)>();
        var defined = new List<Defined>();
        foreach (var e in pbo.Entries)
        {
            var whole = ModelLibrary.Normalize(e.Name);
            var name = whole[(whole.LastIndexOf('\\') + 1)..];
            bool binary = name.Equals("config.bin", StringComparison.OrdinalIgnoreCase);
            if (!binary && !name.Equals("config.cpp", StringComparison.OrdinalIgnoreCase)) continue;
            GameClass root;
            try
            {
                var data = pbo.Read(e);
                root = GameConfig.IsBinary(data)
                    ? new BinaryConfig(data).Class("", 16, (c, depth) => depth == 0 ? Is(c, "CfgPatches") || Is(c, "CfgVehicles") : depth == 1)
                    : GameConfig.Read(data);
            }
            catch (InvalidDataException) when (!binary) { continue; } // written for the preprocessor
            foreach (var c in root.Classes)
                if (Is(c.Name, "CfgPatches")) patches.AddRange(c.Classes.Select(p => (p.Name, whole[..Math.Max(0, whole.Length - name.Length - 1)])));
                else if (Is(c.Name, "CfgVehicles")) defined.AddRange(c.Classes.Select(v => new Defined(v.Name, v.Parent, v["model"])));
        }
        return new Addon(file.Length, file.LastWriteTimeUtc.Ticks, pbo.Prefix, false, patches.ToArray(), defined.ToArray());
    }

    private static bool Is(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    private const string CacheMark = "DTS game classes 2";

    private static Dictionary<string, Addon> ReadCache(string? file)
    {
        var found = new Dictionary<string, Addon>(StringComparer.OrdinalIgnoreCase);
        if (file is null || !File.Exists(file)) return found;
        try
        {
            using var r = new BinaryReader(new MemoryStream(File.ReadAllBytes(file)), Encoding.UTF8);
            if (r.ReadString() != CacheMark) return found;
            for (int n = r.ReadInt32(); n > 0; n--)
            {
                var path = r.ReadString();
                long size = r.ReadInt64(), time = r.ReadInt64();
                var prefix = r.ReadString();
                bool encrypted = r.ReadBoolean();
                var patches = new (string, string)[r.ReadInt32()];
                for (int i = 0; i < patches.Length; i++) patches[i] = (r.ReadString(), r.ReadString());
                var classes = new Defined[r.ReadInt32()];
                for (int i = 0; i < classes.Length; i++) classes[i] = new Defined(r.ReadString(), Maybe(), Maybe());
                found[path] = new Addon(size, time, prefix, encrypted, patches, classes);
            }
            string? Maybe() => r.ReadBoolean() ? r.ReadString() : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or ArgumentException or OverflowException or OutOfMemoryException) { found.Clear(); } // read anew
        return found;
    }

    private static void WriteCache(string? file, IEnumerable<(string Path, Addon? Addon)> addons)
    {
        if (file is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var keep = addons.Where(a => a.Addon is not null).ToList();
            using (var w = new BinaryWriter(File.Create(file + ".tmp"), Encoding.UTF8))
            {
                void Maybe(string? s) { w.Write(s is not null); if (s is not null) w.Write(s); }
                w.Write(CacheMark);
                w.Write(keep.Count);
                foreach (var (path, a) in keep)
                {
                    w.Write(path); w.Write(a!.Size); w.Write(a.Time); w.Write(a.Prefix); w.Write(a.Encrypted);
                    w.Write(a.Patches.Length); foreach (var (p, folder) in a.Patches) { w.Write(p); w.Write(folder); }
                    w.Write(a.Classes.Length); foreach (var c in a.Classes) { w.Write(c.Name); Maybe(c.Base); Maybe(c.Model); }
                }
            }
            File.Move(file + ".tmp", file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // read again next time
    }
}
