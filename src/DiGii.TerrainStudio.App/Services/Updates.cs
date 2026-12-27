using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Velopack;
using Velopack.Sources;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>What happens when there is a newer version.</summary>
public enum UpdateWish { Install, Tell, Never }

/// <summary>A version newer than the one that runs, and its changes, one a line.</summary>
public sealed record NewVersion(string Version, IReadOnlyList<string> News);

/// <summary>Where newer versions come from. Behind an interface, so tests need no network and no installed program.</summary>
public interface IUpdates
{
    /// <summary>The program was installed (or is the portable one), so it can be exchanged. Not when it was built from the source.</summary>
    bool CanUpdate { get; }

    /// <summary>The newest version, null when this is it. Throws when it cannot be found out.</summary>
    Task<NewVersion?> LookAsync(bool tests);

    /// <summary>Fetches the version found last.</summary>
    Task LoadAsync(Action<int> percent);

    /// <summary>Whether the program runs a second time from the same folder; exchanging it would end that one too.</summary>
    bool RunsTwice { get; }

    /// <summary>Exchanges the program as soon as it has ended.</summary>
    void InstallAtExit(bool restart);
}

/// <summary>Versions from the releases of the project on GitHub, installed by Velopack.</summary>
public sealed partial class VelopackUpdates : IUpdates
{
    public const string Project = "https://github.com/AtrixZockt/Arma3_TerrainEditor";

    private readonly bool installed = new UpdateManager(new GithubSource(Project, null, false)).IsInstalled;
    private UpdateManager? manager;
    private UpdateInfo? found;

    public bool CanUpdate => installed;

    public async Task<NewVersion?> LookAsync(bool tests)
    {
        manager = new UpdateManager(new GithubSource(Project, null, tests));
        found = await TryAsync(manager.CheckForUpdatesAsync);
        return found is { } f ? new(f.TargetFullRelease.Version.ToString(), NewsIn(f.TargetFullRelease.NotesMarkdown)) : null;
    }

    public Task LoadAsync(Action<int> percent) => manager is { } m && found is { } f ? TryAsync(async () => { await m.DownloadUpdatesAsync(f, percent); return true; }) : Task.CompletedTask;

    /// <summary>Tries again when the connection breaks off, which GitHub's download servers do now and then. Not when the server
    /// answered with a no, such as over its limit: asking again does not help there.</summary>
    internal static async Task<T> TryAsync<T>(Func<Task<T>> what, Func<TimeSpan, Task>? wait = null)
    {
        for (var tried = 1; ; tried++)
        {
            try { return await what(); }
            catch (Exception e) when (tried < 5 && BrokeOff(e)) { await (wait ?? Task.Delay)(TimeSpan.FromSeconds(tried)); }
        }
    }

    private static bool BrokeOff(Exception e) => e switch
    {
        HttpRequestException r => r.StatusCode is null or >= System.Net.HttpStatusCode.InternalServerError,
        HttpIOException => true,
        IOException => e.InnerException is System.Net.Sockets.SocketException,
        _ => false,
    };

    public bool RunsTwice => AnotherRuns();

    public void InstallAtExit(bool restart)
    {
        if (manager is { } m && found is { } f) m.WaitExitThenApplyUpdates(f.TargetFullRelease, silent: true, restart: restart);
    }

    internal static bool AnotherRuns()
    {
        using var me = Process.GetCurrentProcess();
        var all = Process.GetProcessesByName(me.ProcessName);
        try
        {
            return all.Any(p =>
            {
                try { return p.Id != me.Id && string.Equals(p.MainModule?.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase); }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; }
            });
        }
        finally { foreach (var p in all) p.Dispose(); }
    }

    /// <summary>The lines of a list in the notes of a version, without marks and numbers of pull requests.</summary>
    public static IReadOnlyList<string> NewsIn(string? markdown) =>
        [.. (markdown ?? "").ReplaceLineEndings("\n").Split('\n').Select(l => Line().Match(l)).Where(m => m.Success)
            .Select(m => Number().Replace(Link().Replace(m.Groups[1].Value, "$1"), "").Replace("**", "").Replace("`", "").Trim()).Where(l => l.Length > 0)];

    [GeneratedRegex(@"^\s*[-*]\s+(.+)$")] private static partial Regex Line();
    [GeneratedRegex(@"\[([^\]]+)\]\([^)]*\)")] private static partial Regex Link();
    [GeneratedRegex(@"\s*\(#\d+\)")] private static partial Regex Number();

    /// <summary>What the installer asks of the program, before anything else of it runs. Ends the program when that was all.</summary>
    public static void AtStart()
    {
        VelopackApp.Build()
            .SetAutoApplyOnStartup(!AnotherRuns())
            .OnAfterInstallFastCallback(_ => ProjectFiles.Register())
            .OnAfterUpdateFastCallback(_ => ProjectFiles.Register())
            .OnBeforeUninstallFastCallback(_ => ProjectFiles.Unregister())
            .Run();
    }
}

/// <summary>Double-clicking a .dtsproj opens it, and it has a picture of its own. For this user of Windows only.</summary>
internal static class ProjectFiles
{
    private const string Classes = @"Software\Classes\", Kind = "DiGiiTerrainStudio.Project";

    public static void Register()
    {
        if (!OperatingSystem.IsWindows() || Environment.ProcessPath is not { } exe) return;
        Set(Classes + ".dtsproj", Kind);
        Set(Classes + Kind, "Terrain Studio project");
        Set(Classes + Kind + @"\DefaultIcon", $"\"{Path.Combine(AppContext.BaseDirectory, "project.ico")}\"");
        Set(Classes + Kind + @"\shell\open\command", $"\"{exe}\" \"%1\"");
    }

    public static void Unregister()
    {
        if (!OperatingSystem.IsWindows()) return;
        Registry.CurrentUser.DeleteSubKeyTree(Classes + Kind, throwOnMissingSubKey: false);
        using (var end = Registry.CurrentUser.OpenSubKey(Classes + ".dtsproj", writable: true))
        {
            if (end?.GetValue(null) as string != Kind) return; // another program's by now
            end.DeleteValue("", throwOnMissingValue: false);
            if (end.ValueCount + end.SubKeyCount > 0) return;
        }
        Registry.CurrentUser.DeleteSubKey(Classes + ".dtsproj", throwOnMissingSubKey: false);
    }

    private static void Set(string key, string value)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var k = Registry.CurrentUser.CreateSubKey(key);
        k.SetValue(null, value);
    }
}
