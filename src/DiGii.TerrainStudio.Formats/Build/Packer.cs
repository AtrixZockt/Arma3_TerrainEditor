using System.Text;

namespace DiGii.TerrainStudio.Formats.Build;

/// <param name="Addon">The terrain's folder on the project drive: <c>z\arm\addons\Meravos</c>.</param>
/// <param name="Mod">The mod its file goes into; made when it is not there.</param>
/// <param name="Work">The editor's own folder: HEMTT's project, and the last file while a new one is made.</param>
/// <param name="Key">A .biprivatekey to sign with; null for none.</param>
public sealed record PackJob(string Addon, string Mod, string Work, string? Key = null)
{
    public string Name => Path.GetFileName(Addon.TrimEnd('\\'));
    public string Pbo => Path.Combine(Mod, "addons", Name + ".pbo");
}

/// <summary>Why nothing was packed, when it was not the packer that said so.</summary>
public enum PackProblem { None, NoFolder, FileInUse, OtherPrefix, NotStarted, NotSigned, NoFile }

/// <param name="Unchanged">The packer saw nothing new and left the file as it was.</param>
/// <param name="Detail">What goes with the problem: a path, or what Windows said.</param>
public sealed record PackResult(bool Success, bool Unchanged, int ExitCode, PackProblem Problem = PackProblem.None, string Detail = "");

/// <summary>
/// Packs a terrain folder into the .pbo of a mod, with pboProject or HEMTT. The file that was there before stays when a build
/// fails or is stopped, and both packers give it the same name, so one replaces the file of the other.
/// </summary>
public static class Packer
{
    public static Task<PackResult> PackAsync(BuildTools tools, bool hemtt, PackJob job, Action<string> line, CancellationToken stop) => Task.Run(async () =>
    {
        var source = Path.Combine(tools.Drive, job.Addon);
        if (!Directory.Exists(source)) return new PackResult(false, false, -1, PackProblem.NoFolder, source);
        if (GiveBackConfig(source)) line(Tr("config.cpp was still put aside by a build that was broken off. It has its name again."));
        Directory.CreateDirectory(Path.GetDirectoryName(job.Pbo)!);
        if (IsInUse(job.Pbo)) return new PackResult(false, false, -1, PackProblem.FileInUse, job.Pbo);

        // The last file is kept aside until there is a new one.
        var kept = Path.Combine(job.Work, "last", job.Name + ".pbo");
        DateTime? before = File.Exists(job.Pbo) ? File.GetLastWriteTimeUtc(job.Pbo) : null;
        if (before is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
            File.Copy(job.Pbo, kept, overwrite: true);
        }
        var started = DateTime.UtcNow;
        bool good = false;
        try
        {
            var r = hemtt ? await HemttAsync(tools, job, source, line, stop) : await PboProjectAsync(tools, job, line, stop);
            if (r.Success && !File.Exists(job.Pbo)) r = r with { Success = false, Problem = PackProblem.NoFile, Detail = job.Pbo };
            if (!r.Success) return r;
            bool same = before is { } b && File.GetLastWriteTimeUtc(job.Pbo) == b;
            if (!same) PutAsideOldSignatures(job, started);
            if (job.Key is { } key && await SignAsync(tools, job, key, line, stop) is { } unsigned)
            {
                good = true; // the file itself is fine
                return r with { Success = false, Problem = PackProblem.NotSigned, Detail = unsigned };
            }
            good = true;
            return r with { Unchanged = same };
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return new PackResult(false, false, -1, PackProblem.NotStarted, e.Message);
        }
        finally
        {
            GiveBackConfig(source);
            if (before is not null)
            {
                try
                {
                    if (!good && (!File.Exists(job.Pbo) || File.GetLastWriteTimeUtc(job.Pbo) != before)) File.Copy(kept, job.Pbo, overwrite: true);
                    File.Delete(kept);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { line(Tr($"The last file is kept as {kept}: {e.Message}")); }
            }
        }
    }, CancellationToken.None);

    /// <summary>pboProject renames config.cpp while it works; stopped in the middle, it leaves it that way.</summary>
    internal static bool GiveBackConfig(string folder)
    {
        var (config, aside) = (Path.Combine(folder, "config.cpp"), Path.Combine(folder, "config.cpp.ignore"));
        if (File.Exists(config) || !File.Exists(aside)) return false;
        File.Move(aside, config);
        return true;
    }

    public static bool IsInUse(string file)
    {
        if (!File.Exists(file)) return false;
        try { using var s = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None); return false; }
        catch (IOException) { return true; }
    }

    // ---- pboProject ----

    /// <summary>For Arma 3, saying much, warnings are no errors, not waiting for a key at the end, into this mod.</summary>
    internal static string PboProjectArguments(string drive, PackJob job) => $"-E=\"arma3\" +N -W -P -M=\"{job.Mod.TrimEnd('\\')}\" \"{Path.Combine(drive, job.Addon)}\"";

    /// <summary>The logs it leaves on the project drive: the packing itself, then what binarize said.</summary>
    internal static IReadOnlyList<string> PboProjectLogs(string drive, string name) => [Path.Combine(drive, "temp", name + ".packing.log"), Path.Combine(drive, "temp", name + ".bin.log")];

    private static async Task<PackResult> PboProjectAsync(BuildTools tools, PackJob job, Action<string> line, CancellationToken stop)
    {
        var logs = PboProjectLogs(tools.Drive, job.Name);
        var arguments = PboProjectArguments(tools.Drive, job);
        line($"\"{tools.PboProject!.Exe}\" {arguments}");
        // It says nothing itself, only into its log, which is followed while it grows.
        using var follow = new Follower(logs[0], line);
        int code;
        using (var over = CancellationTokenSource.CreateLinkedTokenSource(stop))
        {
            var following = follow.RunAsync(over.Token);
            try { code = await Programs.RunAsync(tools.PboProject.Exe, arguments, Path.GetDirectoryName(tools.PboProject.Exe), line, stop); }
            finally { over.Cancel(); await following; }
        }
        follow.Read();
        if (File.Exists(logs[1]) && File.GetLastWriteTimeUtc(logs[1]) >= follow.Since)
        {
            line("");
            line("---- " + logs[1]);
            using var reader = new StreamReader(new FileStream(logs[1], FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), Encoding.UTF8);
            while (reader.ReadLine() is { } l) if (l.Length > 0) line(l);
        }
        return new PackResult(code == 0, false, code);
    }

    /// <summary>Reads what is added to a log file another program writes.</summary>
    private sealed class Follower(string file, Action<string> line) : IDisposable
    {
        public DateTime Since { get; } = DateTime.UtcNow.AddSeconds(-2);
        private readonly StringBuilder rest = new();
        private readonly Decoder decoder = Encoding.UTF8.GetDecoder();
        private long at;

        public async Task RunAsync(CancellationToken stop)
        {
            try { while (true) { await Task.Delay(300, stop); Read(); } }
            catch (OperationCanceledException) { }
        }

        public void Read()
        {
            try
            {
                if (!File.Exists(file) || File.GetLastWriteTimeUtc(file) < Since) return; // still that of the last build
                using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (s.Length < at) at = 0; // begun anew
                s.Position = at;
                var bytes = new byte[64 * 1024];
                var chars = new char[bytes.Length + 1];
                for (int n; (n = s.Read(bytes)) > 0; at += n) rest.Append(chars, 0, decoder.GetChars(bytes, 0, n, chars, 0));
                var text = rest.ToString();
                int end = text.LastIndexOf('\n') + 1;
                rest.Remove(0, end);
                foreach (var l in text[..end].Split('\n', StringSplitOptions.RemoveEmptyEntries)) if (l.TrimEnd() is { Length: > 0 } said) line(said);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // the next time then
        }

        public void Dispose()
        {
            if (rest.ToString().Trim() is { Length: > 0 } last) line(last);
            rest.Clear();
        }
    }

    // ---- HEMTT ----

    internal static string HemttProject(PackJob job) => Path.Combine(job.Work, "hemtt", job.Addon.Trim('\\').Replace('\\', '_'));

    /// <summary>
    /// HEMTT builds from a project folder. It gets one of the editor's own, whose addon is a link to the terrain folder: nothing
    /// is copied and nothing in the terrain folder changes.
    /// </summary>
    internal static string PrepareHemtt(PackJob job, string source)
    {
        var parts = job.Addon.Trim('\\').Split('\\');
        bool usual = parts.Length == 4 && parts[2].Equals("addons", StringComparison.OrdinalIgnoreCase); // else the names only show in HEMTT's own file name
        var project = HemttProject(job);
        Directory.CreateDirectory(Path.Combine(project, ".hemtt"));
        Directory.CreateDirectory(Path.Combine(project, "addons"));
        File.WriteAllText(Path.Combine(project, ".hemtt", "project.toml"), $"""
            # Written by DiGii Terrain Studio before every build.
            name = "{job.Name}"
            prefix = "{(usual ? parts[1] : "terrain")}"
            mainprefix = "{(usual ? parts[0] : "z")}"

            [version]
            major = 1
            minor = 0
            patch = 0
            git_hash = 0

            [hemtt.build]
            pdrive = "require"

            [files]
            exclude = ["*.png", "*.hpp", "*.txt"]

            """);
        var link = Path.Combine(project, "addons", job.Name);
        RemoveLinks(project);
        Programs.RunAsync("cmd.exe", $"/c mklink /J \"{link}\" \"{source}\"", null, null, CancellationToken.None).GetAwaiter().GetResult();
        if (!Directory.Exists(link)) throw new InvalidOperationException(Tr($"Windows did not link {link} to {source}."));
        return project;
    }

    /// <summary>Takes the links alone away, never what they point to. None stays: whoever clears this folder must not reach the terrain through it.</summary>
    private static void RemoveLinks(string project)
    {
        foreach (var link in new DirectoryInfo(Path.Combine(project, "addons")).EnumerateDirectories())
        {
            if (!link.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new InvalidOperationException(Tr($"{link.FullName} is in the way."));
            Directory.Delete(link.FullName, recursive: false);
        }
    }

    private static async Task<PackResult> HemttAsync(BuildTools tools, PackJob job, string source, Action<string> line, CancellationToken stop)
    {
        var prefix = Path.Combine(source, "$PBOPREFIX$");
        if (File.Exists(prefix) && File.ReadAllText(prefix).Trim().Trim('\\') is var stated && !stated.Equals(job.Addon.Trim('\\'), StringComparison.OrdinalIgnoreCase))
            return new PackResult(false, false, -1, PackProblem.OtherPrefix, stated);
        var project = PrepareHemtt(job, source);
        var built = Path.Combine(project, ".hemttout", "build", "addons");
        if (Directory.Exists(built)) foreach (var old in Directory.EnumerateFiles(built, "*.pbo")) File.Delete(old); // only a file of this run counts
        line($"\"{tools.Hemtt!.Exe}\" build --no-color");
        int code;
        try { code = await Programs.RunAsync(tools.Hemtt.Exe, "build --no-color", project, line, stop); }
        finally { RemoveLinks(project); }
        var made = Directory.Exists(built) ? Directory.GetFiles(built, "*.pbo") : [];
        if (code != 0) return new PackResult(false, false, code);
        if (made.Length != 1) return new PackResult(false, false, code, PackProblem.NoFile, built);
        File.Copy(made[0], job.Pbo + ".new", overwrite: true);
        File.Move(job.Pbo + ".new", job.Pbo, overwrite: true);
        File.SetLastWriteTimeUtc(job.Pbo, DateTime.UtcNow);
        line("File written to " + job.Pbo);
        return new PackResult(true, false, code);
    }

    // ---- Signing ----

    /// <summary>Signatures of the file that was there before fit nothing any more, and servers turn players away for them.</summary>
    private static void PutAsideOldSignatures(PackJob job, DateTime started)
    {
        foreach (var old in Directory.EnumerateFiles(Path.GetDirectoryName(job.Pbo)!, job.Name + ".pbo.*.bisign").ToList())
        {
            if (File.GetLastWriteTimeUtc(old) >= started) continue; // the packer signed it itself
            var to = Path.Combine(job.Work, "last");
            Directory.CreateDirectory(to);
            File.Move(old, Path.Combine(to, Path.GetFileName(old)), overwrite: true);
        }
    }

    /// <summary>Signs the file and puts the public key into the mod. Returns why not, or null.</summary>
    private static async Task<string?> SignAsync(BuildTools tools, PackJob job, string key, Action<string> line, CancellationToken stop)
    {
        if (tools.Signer is not { } signer) return Tr("DSSignFile of Arma 3 Tools is not installed.");
        if (!File.Exists(key)) return Tr($"{key} is not there.");
        var said = new List<string>();
        int code = await Programs.RunAsync(signer, $"\"{key}\" \"{job.Pbo}\"", Path.GetDirectoryName(signer), l => { lock (said) said.Add(l); line(l); }, stop);
        var signature = job.Pbo + "." + Path.GetFileNameWithoutExtension(key) + ".bisign";
        if (code != 0 || !File.Exists(signature)) return said.Count > 0 ? string.Join(" ", said) : Tr($"DSSignFile ended with {code}.");
        line(Tr("Signed as ") + signature);
        var open = Path.ChangeExtension(key, ".bikey");
        if (File.Exists(open))
        {
            Directory.CreateDirectory(Path.Combine(job.Mod, "keys"));
            File.Copy(open, Path.Combine(job.Mod, "keys", Path.GetFileName(open)), overwrite: true);
        }
        return null;
    }
}
