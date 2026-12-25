using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using DiGii.TerrainStudio.Formats.Arma;
using Microsoft.Win32;

namespace DiGii.TerrainStudio.Formats.Build;

/// <summary>Whether the library pboProject packs with can open a WRP. Not every version that was given out can.</summary>
public enum DePboState { Missing, Works, OpensNoWrp, Untried }

/// <param name="Version">"4.31"; empty when it is not known.</param>
/// <param name="DePbo">What is known about the library beside it.</param>
/// <param name="WorkingInstaller">An installer of a version that works, found on this computer.</param>
public sealed record PboProjectTool(string Exe, string Version, string DePboVersion, DePboState DePbo, string? WorkingInstaller = null);

public sealed record HemttTool(string Exe, string Version);

/// <summary>The programs that turn a terrain folder into something the game loads, as they are installed here. Only looks for them.</summary>
public sealed partial record BuildTools
{
    public PboProjectTool? PboProject { get; init; }
    public HemttTool? Hemtt { get; init; }

    /// <summary>DSSignFile.exe of Arma 3 Tools.</summary>
    public string? Signer { get; init; }

    /// <summary>arma3_x64.exe.</summary>
    public string? Game { get; init; }

    /// <summary>The folder of Arma 3 Tools.</summary>
    public string? ToolsFolder { get; init; }

    /// <summary>The project drive as the packers know it. Neither takes another letter.</summary>
    public string Drive { get; init; } = @"P:\";

    /// <summary>The mod pboProject was last told to pack into.</summary>
    public string? LastMod { get; init; }

    /// <summary>Whether the game runs now: it keeps the terrain's file open.</summary>
    public Func<bool> IsGameRunning { get; init; } = () => Any("arma3_x64");

    public bool HasDrive => Directory.Exists(Drive);

    private static bool Any(string process)
    {
        var found = Process.GetProcessesByName(process);
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }

    // Files that were tried on real terrains: 10.21 answers "Generic Error" to every WRP, 10.13 opens them.
    private static readonly Dictionary<string, (string Version, DePboState State)> KnownDePbo = new(StringComparer.OrdinalIgnoreCase)
    {
        ["55057fa1cd0996b826d55df370bba928c2a8d8681b19146b63b77ee41a40557e"] = ("10.21", DePboState.OpensNoWrp),
        ["46c26bf38d940a16a01d3b027d021a3e3808f2011c898b824a62ff38857bc61b"] = ("10.13", DePboState.Works),
    };

    /// <summary>Looks at what is installed. Takes a moment: it reads a library and asks HEMTT for its version.</summary>
    /// <param name="chosenGame">The folder of the game, when somebody chose one; else the one Steam knows.</param>
    public static BuildTools Find(string? chosenGame = null)
    {
        if (!OperatingSystem.IsWindows()) return new BuildTools();
        const string mikero = @"HKEY_CURRENT_USER\Software\Mikero\";
        var pbo = Value(mikero + "pboProject", "exe") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Mikero\DePboTools\bin\pboProject.exe");
        var tools = Value(@"HKEY_CURRENT_USER\Software\Bohemia Interactive\arma 3 tools", "path");
        var libraries = ArmaFolders.SteamLibraries();
        if (tools is null || !Directory.Exists(tools)) tools = libraries.Select(l => Path.Combine(l, "steamapps", "common", "Arma 3 Tools")).FirstOrDefault(Directory.Exists);
        var game = Existing(chosenGame, "arma3_x64.exe") ?? Existing(ArmaFolders.Game(libraries), "arma3_x64.exe") ?? Existing(Value(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\bohemia interactive\arma 3", "main"), "arma3_x64.exe");
        var hemtt = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WinGet\Links"))
            .Select(d => Existing(d, "hemtt.exe")).FirstOrDefault(f => f is not null);
        return new BuildTools
        {
            PboProject = File.Exists(pbo) ? LookAt(pbo, Dotted(Value(mikero + "pboProject", "version")), Dotted(Value(mikero + "DePbo", "version"))) : null,
            Hemtt = hemtt is not null && HemttVersion(hemtt) is { } v ? new HemttTool(hemtt, v) : null,
            ToolsFolder = tools,
            Signer = Existing(tools, @"DSSignFile\DSSignFile.exe"),
            Game = game,
            LastMod = Value(mikero + @"pboProject\Settings", "fs_target_mod"),
        };
    }

    /// <summary>pboProject with what is known about the library beside it.</summary>
    internal static PboProjectTool LookAt(string exe, string version, string depbo)
    {
        var bin = Path.GetDirectoryName(exe)!;
        var library = Path.Combine(bin, "DePbo64.dll");
        if (!File.Exists(library)) return new(exe, version, "", DePboState.Missing);
        try
        {
            using var s = new FileStream(library, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (!KnownDePbo.TryGetValue(Convert.ToHexString(SHA256.HashData(s)), out var known)) return new(exe, version, depbo, DePboState.Untried);
            var downloads = Path.Combine(Path.GetDirectoryName(bin) ?? bin, "downloads");
            var works = known.State == DePboState.OpensNoWrp && Directory.Exists(downloads) ? Directory.EnumerateFiles(downloads, "DePbo.10.13*.Installer.exe").Order(StringComparer.OrdinalIgnoreCase).FirstOrDefault() : null;
            return new(exe, version, known.Version, known.State, works);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(exe, version, depbo, DePboState.Untried); }
    }

    private static string? Existing(string? folder, string file)
    {
        try { return folder is { Length: > 0 } && Path.Combine(folder, file) is var f && File.Exists(f) ? f : null; }
        catch (ArgumentException) { return null; }
    }

    private static string? Value(string key, string name)
    {
        try { return OperatingSystem.IsWindows() && Registry.GetValue(key, name, null)?.ToString()?.Trim() is { Length: > 0 } v ? v : null; }
        catch (Exception e) when (e is IOException or System.Security.SecurityException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>"431" as the installer notes it is 4.31.</summary>
    internal static string Dotted(string? stored) => stored is null ? "" : stored.Length >= 3 && stored.All(char.IsAsciiDigit) ? stored[..^2] + "." + stored[^2..] : stored;

    /// <summary>What HEMTT says it is; it says so on the error stream and ends with 1.</summary>
    private static string? HemttVersion(string exe)
    {
        try
        {
            var said = new List<string>();
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            Programs.RunAsync(exe, "--version", null, l => { lock (said) said.Add(l); }, stop.Token).GetAwaiter().GetResult();
            return said.Select(l => VersionText().Match(l)).FirstOrDefault(m => m.Success)?.Groups[1].Value;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or OperationCanceledException) { return null; }
    }

    [GeneratedRegex(@"hemtt\s+v?(\d[\w.\-]*)", RegexOptions.IgnoreCase)]
    private static partial Regex VersionText();

    /// <summary>Makes a folder the drive P: until the computer is started anew, as Arma 3 Tools do. False when Windows refuses.</summary>
    public async Task<bool> MountAsync(string folder)
    {
        await Programs.RunAsync("subst.exe", $"{Drive.TrimEnd('\\')} \"{folder.TrimEnd('\\')}\"", null, null, CancellationToken.None);
        return HasDrive;
    }
}

/// <summary>Runs a program without a window of its own and hands on what it says.</summary>
internal static class Programs
{
    /// <returns>The code it ended with.</returns>
    public static async Task<int> RunAsync(string exe, string arguments, string? folder, Action<string>? line, CancellationToken stop)
    {
        using var p = new Process
        {
            StartInfo = new ProcessStartInfo(exe, arguments)
            {
                WorkingDirectory = folder ?? "", UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8,
            },
        };
        void Said(object _, DataReceivedEventArgs e) { if (!string.IsNullOrWhiteSpace(e.Data)) line?.Invoke(e.Data.TrimEnd()); }
        p.OutputDataReceived += Said;
        p.ErrorDataReceived += Said;
        stop.ThrowIfCancellationRequested();
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        try { await p.WaitForExitAsync(stop); }
        catch (OperationCanceledException)
        {
            // With all it started: pboProject lets binarize do the work.
            try { p.Kill(entireProcessTree: true); await p.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10)); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or TimeoutException or AggregateException) { }
            throw;
        }
        return p.ExitCode;
    }
}
