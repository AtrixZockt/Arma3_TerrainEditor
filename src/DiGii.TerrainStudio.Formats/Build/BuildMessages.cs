using System.Globalization;
using System.Text.RegularExpressions;

namespace DiGii.TerrainStudio.Formats.Build;

public enum BuildLevel { Good, Info, Warning, Bad }

/// <summary>What a button beside a message does.</summary>
public enum BuildAction { None, ShowChecks, PackWithHemtt, MountDrive, TerrainSettings, ShowInstaller, ShowTarget, UsedContent, Airfields }

/// <summary>Something about a build in plain words: what it is, what it means, and what can be done.</summary>
public sealed record BuildMessage(BuildLevel Level, string Head, string Text, BuildAction Action = BuildAction.None, string? Target = null);

/// <summary>Reads what a packer said and tells what of it matters.</summary>
public static partial class BuildMessages
{
    /// <param name="success">Whether there is a new file: what is missing is then a warning, not the reason.</param>
    public static IReadOnlyList<BuildMessage> Explain(IEnumerable<string> log, bool hemtt, bool success, BuildTools tools)
    {
        int binMake = 0;
        bool wrp = false, memory = false, denied = false, space = false;
        var order = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var missing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var others = new List<string>();
        var remarks = new List<string>();
        var last = new Queue<string>();
        string? before = null;
        foreach (var raw in log)
        {
            var l = raw.Trim();
            if (l.Length == 0) continue;
            last.Enqueue(l);
            if (last.Count > 3) last.Dequeue();
            if (Has(l, "cannot run binmake")) binMake++;
            else if (BinMakeRest().IsMatch(l) || Has(l, "caustics texture")) { } // several binarize at once cut each other short; and what every build says
            else if (Has(l, "dewrp") && Has(l, "error") || Has(l, "failed to open2")) wrp = true;
            else if (Has(l, "cannot allocate") || Has(l, "out of memory")) memory = true;
            else if (Has(l, "access denied") || Has(l, "access is denied")) denied = true;
            else if (Has(l, "not enough space") || Has(l, "disk full")) space = true;
            else if (Has(l, "not ordered by face count")) order.Add(FileIn(l) ?? FileIn(before ?? "") ?? "");
            else if (MissingText().IsMatch(l) && FileIn(l) is { } file) missing.Add(file);
            else if (hemtt && HemttRemark().IsMatch(l)) remarks.Add(HemttRemark().Replace(l, ""));
            else if (hemtt ? HemttText().IsMatch(l) : ErrorText().IsMatch(l) && !Has(l, " 0 error") && !Has(l, "no error")) others.Add(l);
            before = l;
        }

        var said = new List<BuildMessage>();
        if (wrp && !success) said.Add(CannotOpenWrp(tools));
        if (memory) said.Add(new(success ? BuildLevel.Warning : BuildLevel.Bad, Tr("The packer ran out of memory"), Tr("Close other programs, above all the game, and try again.")));
        if (space) said.Add(new(success ? BuildLevel.Warning : BuildLevel.Bad, Tr("The disk is full"), Tr("The packer needs room for a second copy of the terrain on the project drive.")));
        if (denied) said.Add(new(success ? BuildLevel.Warning : BuildLevel.Bad, Tr("Windows refused a file"), Tr("Another program holds it, or it is write-protected. The full log names it.")));
        if (missing.Count > 0)
            said.Add(new(success ? BuildLevel.Warning : BuildLevel.Bad, missing.Count == 1 ? Tr("A file is missing") : Tr($"{N(missing.Count)} files are missing"), Some(missing) + (success ? Tr(" The terrain was packed without.") : "")));
        if (!success)
            foreach (var o in others.Distinct().Take(6)) said.Add(new(BuildLevel.Bad, (hemtt ? "HEMTT" : "pboProject") + Tr(" reports an error"), o));
        if (!success && said.Count == 0)
            said.Add(new(BuildLevel.Bad, (hemtt ? "HEMTT" : "pboProject") + Tr(" gave up"), last.Count == 0 ? Tr("It left no log.") : Tr("The last it said: ") + string.Join("  ", last)));

        if (binMake > 0)
            said.Add(new(BuildLevel.Info, Tr($"Binarize could not start BinMake.exe, {N(binMake)} times"),
                Tr("Materials stay readable text in the PBO, which works in the game.") + (tools.ToolsFolder is { } t && !t.StartsWith("C", StringComparison.OrdinalIgnoreCase) ? Tr($" It looks for Arma 3 Tools on C:, yours are on {t[..2]}.") : "")));
        if (order.Count > 0)
        {
            var names = order.Where(o => o.Length > 0).ToList();
            bool game = names.Count == order.Count && names.All(n => n.Contains(@"a3\", StringComparison.OrdinalIgnoreCase) || !n.Contains('\\'));
            said.Add(new(BuildLevel.Info, order.Count == 1 ? Tr("A model has its detail levels in the wrong order") : Tr($"{N(order.Count)} models have their detail levels in the wrong order"),
                (names.Count > 0 ? Some(names.Select(n => Path.GetFileNameWithoutExtension(n)).ToList()) + " " : "") + (game ? Tr("They are Bohemia’s own. Nothing to do.") : Tr("The game still draws them."))));
        }
        if (success) remarks.AddRange(hemtt ? others : []);
        if (remarks.Count > 0) said.Add(new(BuildLevel.Info, remarks.Count == 1 ? Tr("HEMTT has a remark") : Tr($"HEMTT has {N(remarks.Count)} remarks"), string.Join("  ", remarks.Distinct().Take(3))));
        return said;
    }

    /// <summary>Known before anything is packed, when the library is one that was tried.</summary>
    public static BuildMessage CannotOpenWrp(BuildTools tools)
    {
        bool known = tools.PboProject?.DePbo == DePboState.OpensNoWrp;
        var version = tools.PboProject?.DePboVersion;
        var installer = tools.PboProject?.WorkingInstaller;
        if (tools.PboProject?.DePbo == DePboState.Works)
            return new(BuildLevel.Bad, Tr("pboProject cannot open the WRP"), Tr($"Its library DePbo {version} opens world files, but gave up on this one.") + (tools.Hemtt is null ? "" : Tr(" HEMTT may take it.")),
                tools.Hemtt is null ? BuildAction.None : BuildAction.PackWithHemtt);
        return new(BuildLevel.Bad, Tr("pboProject cannot open the WRP"),
            (known ? Tr($"The installed DePbo {version} opens no WRP at all; your terrain is fine. Install DePbo 10.13") : Tr($"Its library DePbo {version} gave up on the world file. Version 10.21 is known for that; install 10.13"))
                + (tools.Hemtt is null ? "." : Tr(", or pack with HEMTT instead.")),
            tools.Hemtt is not null ? BuildAction.PackWithHemtt : installer is not null ? BuildAction.ShowInstaller : BuildAction.None, installer);
    }

    private static bool Has(string text, string part) => text.Contains(part, StringComparison.OrdinalIgnoreCase);
    private static string N(int n) => n.ToString("N0", CultureInfo.InvariantCulture);
    private static string Some(IReadOnlyCollection<string> all) => string.Join(", ", all.Take(5)) + (all.Count > 5 ? Tr($" and {N(all.Count - 5)} more.") : ".");

    private static string? FileIn(string line) => FileText().Match(line) is { Success: true } m ? m.Value.Trim() : null;

    [GeneratedRegex(@"[^\s""'<>|:;,]+\.(p3d|paa|rvmat|wrp|cpp|hpp|shp|dbf|cfg|wss|ogg|rtm|png|tga|bikb|sqf)\b", RegexOptions.IgnoreCase)]
    private static partial Regex FileText();
    [GeneratedRegex(@"missing file|file not found|not found|cannot open|cannot find|does not exist|no such file", RegexOptions.IgnoreCase)]
    private static partial Regex MissingText();
    [GeneratedRegex(@"\berror\b|\bfailed\b|\bfatal\b", RegexOptions.IgnoreCase)]
    private static partial Regex ErrorText();
    [GeneratedRegex(@"^\s*error(\[|:)|^ERROR\b", RegexOptions.None)]
    private static partial Regex HemttText();
    [GeneratedRegex(@"^WARN\s+|^warning(\[[^\]]*\])?:\s*", RegexOptions.None)]
    private static partial Regex HemttRemark();
    [GeneratedRegex(@"^.{0,14}Error 2: The system cannot find the file specified", RegexOptions.None)]
    private static partial Regex BinMakeRest();
}
