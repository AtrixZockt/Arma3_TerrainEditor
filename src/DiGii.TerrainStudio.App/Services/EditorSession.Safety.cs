using System.Diagnostics;
using System.Text.Json;
using Avalonia.Threading;
using DiGii.TerrainStudio.Formats.Project;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>A terrain as it was some minutes before the program ended unexpectedly.</summary>
/// <param name="File">The copy, a project file like any other.</param>
/// <param name="Project">Where the terrain itself is saved; null if it never was.</param>
/// <param name="Process">The program that wrote it, with the time it started: while that runs the copy is its own.</param>
public sealed record SafetyCopy(string File, string Name, string? Project, DateTime Time, int Process, DateTime Started);

/// <summary>
/// While something is not saved, a copy of the terrain is written every few minutes, beside the settings and never over the
/// project. Saving or closing in the ordinary way takes it away again, so one that is found at the start is from a crash.
/// </summary>
public sealed partial class EditorSession
{
    internal string SafetyFolder => Path.Combine(OwnFolder, "safety");

    private DispatcherTimer? safetyTimer;
    private bool changedSinceSafety, writingSafety;
    private string? safetyFile; // this terrain's copy, there or not

    private static readonly (int Id, DateTime Started) Me = WhoAmI();
    private static (int, DateTime) WhoAmI()
    {
        using var p = Process.GetCurrentProcess();
        return (p.Id, p.StartTime);
    }

    /// <summary>Starts, changes or stops the clock, as the settings say.</summary>
    public void ApplySafety()
    {
        safetyTimer?.Stop();
        safetyTimer = null;
        if (!Settings.SafetyCopies) { ForgetSafetyCopy(); return; }
        safetyTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(Settings.SafetyMinutes) };
        safetyTimer.Tick += (_, _) => _ = SafetyTickAsync();
        safetyTimer.Start();
    }

    private async Task SafetyTickAsync()
    {
        // Not in the middle of a stroke, nor while a file is being written: a little later.
        for (int k = 0; k < 60 && (Shared.MouseHeld || isSaving || IsBuilding); k++) await Task.Delay(2000);
        await WriteSafetyCopyAsync();
    }

    /// <summary>Writes the copy, if there is something in it that is nowhere else yet.</summary>
    internal async Task<bool> WriteSafetyCopyAsync()
    {
        if (Terrain is not { } t || !Settings.SafetyCopies || !IsDirty || !changedSinceSafety || writingSafety || IsLoading || Shared.MouseHeld || isSaving) return false;
        writingSafety = true;
        try
        {
            FinishPending();
            changedSinceSafety = false;
            var world = t.World.Snapshot();
            var file = safetyFile ??= Path.Combine(SafetyFolder, $"{SafeName(t.World.Name)}_{DateTime.Now:yyyyMMdd_HHmmss_fff}{ProjectFile.Extension}");
            var note = new SafetyCopy(file, t.World.Name, ProjectPath, DateTime.Now, Me.Id, Me.Started);
            await Task.Run(() =>
            {
                Directory.CreateDirectory(SafetyFolder);
                ProjectFile.Save(file, world, t.Drive?.Root);
                File.WriteAllText(NoteOf(file), JsonSerializer.Serialize(note));
            });
            // Saved or closed while it was written: then nobody needs it.
            if (safetyFile != file) { DeleteSafetyCopy(file); return false; }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            changedSinceSafety = true;
            Warn(Tr("The safety copy could not be written: ") + e.Message);
            return false;
        }
        finally { writingSafety = false; }
    }

    /// <summary>The copy just opened is this program's now.</summary>
    private void TakeSafetyCopy(SafetyCopy copy)
    {
        safetyFile = copy.File;
        History?.MarkChanged();
        RaiseHistoryState();
        changedSinceSafety = false; // the copy is what is open
        try { File.WriteAllText(NoteOf(copy.File), JsonSerializer.Serialize(copy with { Process = Me.Id, Started = Me.Started })); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static string SafeName(string name) => string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
    private static string NoteOf(string file) => Path.ChangeExtension(file, ".json");

    /// <summary>The terrain is saved, closed or another one: its copy goes.</summary>
    public void ForgetSafetyCopy()
    {
        if (safetyFile is not { } file) return;
        safetyFile = null;
        if (!writingSafety) DeleteSafetyCopy(file);
    }

    private static void DeleteSafetyCopy(string file)
    {
        try
        {
            File.Delete(file);
            File.Delete(NoteOf(file));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // it is offered at the next start, no more
    }

    /// <summary>Copies left by a program that did not end in the ordinary way, the newest first.</summary>
    public IReadOnlyList<SafetyCopy> FindSafetyCopies()
    {
        var found = new List<SafetyCopy>();
        try
        {
            if (!Directory.Exists(SafetyFolder)) return found;
            foreach (var note in Directory.GetFiles(SafetyFolder, "*.json"))
                try
                {
                    var file = Path.ChangeExtension(note, ProjectFile.Extension);
                    if (JsonSerializer.Deserialize<SafetyCopy>(File.ReadAllText(note)) is { } copy && File.Exists(file) && !StillRuns(copy)) found.Add(copy with { File = file });
                }
                catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return [.. found.OrderByDescending(c => c.Time)];
    }

    private static bool StillRuns(SafetyCopy copy)
    {
        try
        {
            using var p = Process.GetProcessById(copy.Process);
            return !p.HasExited && Math.Abs((p.StartTime - copy.Started).TotalSeconds) < 2;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }

    /// <summary>At the start: offers the copies a crash left. True when one was opened.</summary>
    public async Task<bool> OfferSafetyCopiesAsync()
    {
        if (Dialogs is not { } d) return false;
        foreach (var copy in FindSafetyCopies())
        {
            var when = copy.Time.Date == DateTime.Today ? Tr($"today at {copy.Time:HH:mm}") : Tr($"{copy.Time:d MMMM} at {copy.Time:HH:mm}");
            var saved = copy.Project is { } p && File.Exists(p) ? Tr($" The project itself was last saved on {File.GetLastWriteTime(p):d MMMM} at {File.GetLastWriteTime(p):HH:mm}.") : Tr(" It was never saved as a project.");
            switch (await d.ChooseAsync(Tr("Safety copy"), Tr($"The program ended unexpectedly while {copy.Name} had unsaved changes. There is a copy from {when}.{saved} Opening the copy does not change the project until you save."), Tr("Open the copy"), Tr("Delete the copy")))
            {
                case true:
                    return await OpenSafetyCopyAsync(copy);
                case false:
                    DeleteSafetyCopy(copy.File);
                    break;
                // Cancelled: it is offered again at the next start.
            }
        }
        return false;
    }

    /// <summary>Opens the copy in the place of its project: File › Save writes there, and until then it counts as unsaved.</summary>
    public async Task<bool> OpenSafetyCopyAsync(SafetyCopy copy)
    {
        await OpenAsync(copy.File, recovered: copy);
        if (Terrain is null || safetyFile != copy.File) return false;
        Info(Tr($"Opened the safety copy of {copy.Name} from {copy.Time:HH:mm}. File › Save keeps it{(copy.Project is { } p ? Tr(" as ") + p : "")}."));
        return true;
    }
}
