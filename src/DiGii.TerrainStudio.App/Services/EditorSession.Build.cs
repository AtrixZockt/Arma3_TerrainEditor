using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using DiGii.TerrainStudio.Checks;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Arma;
using DiGii.TerrainStudio.Formats.Build;
using DiGii.TerrainStudio.Formats.Wrp;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>From the editor into the game: checking, writing what is out of date, packing it with pboProject or HEMTT and starting Arma.</summary>
public sealed partial class EditorSession
{
    private string OwnFolder => Path.GetDirectoryName(Settings.FilePath) ?? AppSettings.Folder;

    /// <summary>The editor's own folder for what a build needs besides the terrain.</summary>
    internal string BuildWork => Path.Combine(OwnFolder, "build");

    private WrittenFiles? written;
    /// <summary>Which files of terrain folders the editor wrote; the others belong to their owner.</summary>
    public WrittenFiles Written => written ??= new(Path.Combine(OwnFolder, "written-files.json"));

    /// <summary>The packers and the game as they are installed; null until somebody asked (<see cref="FindPackersAsync"/>).</summary>
    [ObservableProperty] private BuildTools? packers;
    private Task<BuildTools>? finding;

    public async Task<BuildTools> FindPackersAsync(bool again = false)
    {
        if (Packers is { } known && !again) return known;
        if (finding is null or { IsCompleted: true }) finding = Task.Run(() => BuildTools.Find(Settings.ArmaFolder));
        return Packers = await finding;
    }

    /// <summary>The builds of the open terrain, the newest first; one that runs is among them.</summary>
    public ObservableCollection<BuildRun> Builds { get; } = new();

    [ObservableProperty, NotifyPropertyChangedFor(nameof(StatusText), nameof(StatusIsWarning), nameof(StatusIsError))] private bool isBuilding;

    /// <summary>The build that runs, or ran last since the start.</summary>
    [ObservableProperty] private BuildRun? currentBuild;

    /// <summary>Milliseconds after which a game that still runs counts as started.</summary>
    internal int PlayPatience { get; set; } = 6000;

    private CancellationTokenSource? buildStop;
    private Task building = Task.CompletedTask;
    private DateTime terrainOpened;

    private string? BuildText => IsBuilding && CurrentBuild?.Steps.FirstOrDefault(s => s.IsRunning) is { } step ? Tr("Building: ") + step.Name : null;

    private void StartBuilds(LoadedTerrain? t)
    {
        terrainOpened = DateTime.UtcNow;
        Builds.Clear();
        if (t is not null) foreach (var b in BuildRun.Load(BuildsFolder(t))) Builds.Add(b);
        if (IsBuilding && CurrentBuild is { } b2 && buildOf == t) Builds.Insert(0, b2);
    }

    private LoadedTerrain? buildOf;

    private string BuildsFolder(LoadedTerrain t) => Path.Combine(OwnFolder, "builds", string.Concat((t.World.AddonPath ?? t.World.Name).Trim('\\').ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_')));

    // ---- Where things are ----

    /// <summary>The terrain's folder on the project drive; null when it has none.</summary>
    public string? AddonFolder => Terrain is { World.AddonPath: { Length: > 0 } addon, Drive: { } drive } ? drive.Resolve(addon) : null;

    /// <summary>What the terrain's config.cpp says, when it has one that can be read.</summary>
    public OwnConfig? ReadOwnConfig() => AddonFolder is { } f ? OwnConfig.Read(Path.Combine(f, GameFiles.Config), Terrain!.Drive) : null;

    /// <summary>The mod the terrain is packed into: the one chosen, else the one pboProject packed it into, else one of its name beside that.</summary>
    public string ModFolder
    {
        get
        {
            if (Terrain?.World is not { } w) return "";
            if (w.AddonPath is { } addon && Settings.Build.Mods.TryGetValue(addon, out var chosen)) return chosen;
            var name = PackName(w);
            if (Packers?.LastMod?.TrimEnd('\\') is { Length: > 0 } last)
            {
                if (Path.GetFileName(last).TrimStart('@').Equals(w.Name, StringComparison.OrdinalIgnoreCase) || File.Exists(Path.Combine(last, "addons", name + ".pbo"))) return last;
                if (Path.GetDirectoryName(last) is { Length: > 3 } beside) return Path.Combine(beside, "@" + w.Name);
            }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DiGii Terrain Studio", "Mods", "@" + w.Name);
        }
        set
        {
            if (Terrain?.World.AddonPath is not { } addon) return;
            Settings.Build.Mods[addon] = value;
            Settings.Save();
            OnPropertyChanged();
        }
    }

    private static string PackName(TerrainWorld w) => Path.GetFileName((w.AddonPath ?? w.Name).TrimEnd('\\'));

    /// <summary>The file the terrain is packed into.</summary>
    public string PackedFile => Terrain is { } t ? Path.Combine(ModFolder, "addons", PackName(t.World) + ".pbo") : "";

    // ---- What the game wants to know ----

    /// <summary>The settings config.cpp is written from; those of a new terrain until somebody set others.</summary>
    public GameSettings GameSettings => Terrain?.World.Game ?? new GameSettings { Author = Settings.Author };

    public void SetGameSettings(GameSettings s)
    {
        if (Terrain is not { } t || s == t.World.Game) return;
        t.World.Game = s;
        OnPropertyChanged(nameof(GameSettings));
        if (s.Author.Length > 0 && s.Author != Settings.Author) { Settings.Author = s.Author; Settings.Save(); }
        History?.MarkChanged();
        RaiseHistoryState();
        _ = ReadPlantsAsync(); // they are those of the map it is built upon
    }

    /// <summary>The picture of the map as R, G, B, A.</summary>
    internal byte[] RenderMap(LoadedTerrain t, GameSettings s, int pixels)
    {
        if (s.Picture == MapPicture.Satellite && t.Satellite is { } sat) return SatellitePicture.Render(sat, t.World.SizeMeters, pixels);
        var p = TerrainThumbnail.Render(t.World.Heights, pixels);
        for (int i = 0; i < p.Length; i += 4) (p[i], p[i + 2]) = (p[i + 2], p[i]); // B, G, R to R, G, B
        return p;
    }

    /// <summary>What would be written into the terrain's folder with these settings.</summary>
    /// <param name="named">The terrain under another name or folder than it has yet.</param>
    internal GameFiles PlanGameFiles(LoadedTerrain t, GameSettings s, IReadOnlyList<string> addons, byte[]? menu = null, TerrainWorld? named = null)
    {
        var (world, sat) = (named ?? t.World, t.Satellite);
        bool fromSatellite = s.Picture == MapPicture.Satellite && sat is not null;
        if (!fromSatellite) s = s with { Picture = MapPicture.Heights };
        var heights = world.Heights;
        byte[] Map(int pixels) => RenderMap(t, s, pixels);
        string From()
        {
            if (!fromSatellite)
            {
                ulong h = 14695981039346656037;
                foreach (var v in heights.Heights) h = (h ^ BitConverter.SingleToUInt32Bits(v)) * 1099511628211;
                return "heights " + h.ToString("x16");
            }
            var folder = world.LayersFolder;
            var newest = folder is not null && Directory.Exists(folder) ? new DirectoryInfo(folder).EnumerateFiles("S_*_lco.*").Select(f => f.LastWriteTimeUtc).DefaultIfEmpty().Max() : default;
            return "satellite " + newest.ToString("O", CultureInfo.InvariantCulture);
        }
        return new GameFiles(world, t.Drive!.Resolve(world.AddonPath!), s, Written, new GamePictures(() => Map(GamePictures.MapSize), From(), () => SatellitePicture.Edge(Map(256), 256), menu), addons, Mask?.Surfaces ?? [], PlantsOf(t).GetAwaiter().GetResult());
    }

    /// <summary>The addons of mods the terrain takes models or textures from; none is looked up when all are the game's.</summary>
    internal async Task<(IReadOnlyList<string> Needed, IReadOnlyList<string> Lacking)> AddonsInUseAsync(LoadedTerrain t, CancellationToken stop = default)
    {
        var world = t.World.Snapshot();
        var own = world.AddonPath is { } a ? a.Trim('\\') + "\\" : "?";
        bool Foreign(string? p) => p is not null && !p.StartsWith(@"a3\", StringComparison.OrdinalIgnoreCase) && !p.StartsWith(own, StringComparison.OrdinalIgnoreCase);
        var used = world.Objects.Where(o => !o.Deleted).Select(o => o.ModelIndex).ToHashSet();
        if (!used.Any(i => Foreign(world.Models[i].Path)) && Mask?.Surfaces.Any(s => Foreign(s.Texture)) != true) return ([], []);
        var classes = await Arma.LoadAsync(null, stop);
        var content = await Task.Run(() => new UsedContent(world, classes, t.Drive!, stop), stop);
        return (content.Mods.SelectMany(m => m.Addons).ToList(), content.NotRequired);
    }

    /// <summary>
    /// The terrain can still get another name or folder: nothing of it is on the project drive yet, so nothing there would be left behind.
    /// </summary>
    public bool CanMoveTerrain => Terrain is { } t && (AddonFolder is not { } f || !Directory.Exists(f) || !Directory.EnumerateFiles(f).Any(x => Path.GetExtension(x).ToLowerInvariant() is ".wrp" or ".cpp" or ".ignore")
        && t.World.LayersFolder is null && !Directory.Exists(Path.Combine(f, "data", "layers")));

    /// <summary>Gives the terrain another short name and folder on the project drive.</summary>
    public void MoveTerrain(string name, string addon)
    {
        if (Terrain is not { } t || !CanMoveTerrain || name == t.World.Name && addon == t.World.AddonPath) return;
        if (t.World.AddonPath is { } old && old != addon && Settings.Build.Mods.Remove(old, out var mod)) Settings.Build.Mods[addon] = mod;
        (t.World.Name, t.World.AddonPath) = (name, addon);
        History?.MarkChanged();
        RaiseHistoryState();
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(DocumentName));
        StartBuilds(t);
    }

    /// <summary>The window with what the game wants to know about the terrain.</summary>
    public async Task AskTerrainSettingsAsync()
    {
        if (Terrain is null || Dialogs is not { } d) return;
        using var form = new ViewModels.TerrainSettingsViewModel(this);
        await d.TerrainSettingsAsync(form);
        BuildSettingsChanged?.Invoke();
    }

    internal void SaveBuildSettings() => Settings.Save();

    /// <summary>What the Build panel shows about the terrain's folder may be different now.</summary>
    public event Action? BuildSettingsChanged;
    internal void RaiseBuildSettings() => BuildSettingsChanged?.Invoke();

    /// <summary>A panel should come to the front: its Id.</summary>
    public event Action<string>? PanelWanted;
    internal void WantPanel(string id) => PanelWanted?.Invoke(id);

    /// <summary>Folders of mods the terrain has objects or ground from, to start the game with.</summary>
    internal async Task<IReadOnlyList<string>> ModsInUseAsync()
    {
        if (Terrain is not { Drive: { } drive } t) return [];
        var world = t.World.Snapshot();
        var classes = await Arma.LoadAsync();
        var content = await Task.Run(() => new UsedContent(world, classes, drive));
        return content.Mods.Where(m => m is { Mod: not null, IsExpansion: false }).Select(m => m.Mod!.Folder).ToList();
    }

    // ---- Building ----

    private LoadedTerrain? askedOf;

    /// <summary>A terrain is built for the first time: its settings are shown and wait for a click on one of their buttons.</summary>
    public bool IsFirstBuild => Terrain is { } t && askedOf == t && Builds.Count == 0;

    /// <summary>As <see cref="BuildAsync"/>, but the first time for a terrain it shows the settings instead; asked again, it builds.</summary>
    public Task AskBuildAsync(BuildWish wish)
    {
        if (Terrain is not { } t || IsBuilding || IsLoading) return Task.CompletedTask;
        if (Builds.Count > 0 || askedOf == t) return BuildAsync(wish);
        askedOf = t;
        WantPanel("BuildSetup");
        BuildSettingsChanged?.Invoke();
        return Task.CompletedTask;
    }

    /// <summary>Packs, starts, or both. Whatever stands in the way is a message of the build.</summary>
    public Task BuildAsync(BuildWish wish)
    {
        if (Terrain is not { } t || IsBuilding || IsLoading) return Task.CompletedTask;
        return building = RunBuildAsync(t, wish);
    }

    /// <summary>Stops a build and what it started. The last packed file stays as it was.</summary>
    public async Task CancelBuildAsync()
    {
        if (!IsBuilding) return;
        buildStop?.Cancel();
        checkStop?.Cancel();
        await building;
    }

    private async Task RunBuildAsync(LoadedTerrain t, BuildWish wish)
    {
        FinishPending();
        var run = new BuildRun(wish, DateTime.Now) { IsRunning = true };
        using var stop = buildStop = new CancellationTokenSource();
        buildOf = t;
        Builds.Insert(0, run);
        CurrentBuild = run;
        WantPanel("Build");
        IsBuilding = true;
        var ticking = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        ticking.Tick += (_, _) => run.Tick();
        ticking.Start();
        var packed = PackedFile;
        try
        {
            var tools = await FindPackersAsync();
            packed = PackedFile; // the mod may only be known now
            run.Success = await StepsAsync(t, run, tools, wish, stop.Token);
        }
        catch (OperationCanceledException)
        {
            run.Said = Tr("Stopped");
        }
        catch (Exception e)
        {
            run.Messages.Insert(0, new(BuildLevel.Bad, Tr("The build stopped"), e is AggregateException a ? a.InnerExceptions[0].Message : e.Message));
        }
        finally
        {
            ticking.Stop();
            run.Tick();
            foreach (var s in run.Steps) if (s.IsRunning) s.End(BuildStepState.Failed);
            if (!run.Success)
            {
                if (run.Said.Length == 0) run.Said = wish == BuildWish.OnlyPlay || run[BuildStepKind.Pack].IsDone ? Tr("Arma 3 was not started") : Tr("Not packed");
                if (wish != BuildWish.OnlyPlay && !run[BuildStepKind.Pack].IsDone && File.Exists(packed))
                    run.Messages.Add(new(BuildLevel.Info, Tr("The last packed file is still there"), Tr($"{Path.GetFileName(packed)} from {BuildRun.Day(File.GetLastWriteTime(packed))} was not touched."), BuildAction.ShowTarget, packed));
            }
            if (File.Exists(packed)) run.File = packed;
            run.IsRunning = false;
            (buildStop, buildOf) = (null, null);
            IsBuilding = false;
            BuildSettingsChanged?.Invoke();
            if (run.Success) Info(run.Said); else Error(Tr($"{run.Said}{(run.Messages.FirstOrDefault(m => m.Level == BuildLevel.Bad) is { } why ? $": {why.Head}" : "")}. The Build panel says more."));
            try { run.Save(BuildsFolder(t)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Warn(Tr("The build was not kept in the list: ") + e.Message); }
        }
    }

    private async Task<bool> StepsAsync(LoadedTerrain t, BuildRun run, BuildTools tools, BuildWish wish, CancellationToken stop)
    {
        var o = Settings.Build;
        bool Fail(BuildStepKind step, BuildMessage why)
        {
            run.Messages.Insert(0, why);
            run[step].End(BuildStepState.Failed);
            return false;
        }
        async Task<bool> Step(BuildStepKind kind, Func<BuildStep, Task<bool>> work)
        {
            stop.ThrowIfCancellationRequested();
            if (Terrain != t) throw new OperationCanceledException(); // closed meanwhile
            var step = run[kind];
            step.Begin();
            OnPropertyChanged(nameof(StatusText));
            bool good = await work(step);
            stop.ThrowIfCancellationRequested();
            if (step.IsRunning) step.End(good ? BuildStepState.Done : BuildStepState.Failed);
            return good;
        }

        if (wish != BuildWish.Pack && tools.IsGameRunning())
            return Fail(BuildStepKind.Play, new(BuildLevel.Bad, Tr("Arma 3 is already running"), Tr("Close it first: it loads a terrain only when it starts.")));
        if (wish != BuildWish.Pack && tools.Game is null) return Fail(BuildStepKind.Play, new(BuildLevel.Bad, Tr("Arma 3 was not found"), Tr("It is not installed in any of the Steam libraries of this computer.")));

        if (wish != BuildWish.OnlyPlay)
        {
            // What would stop the packer in the end is said now, not after minutes.
            if (Obstacle(t, tools) is { } obstacle) return Fail(BuildStepKind.Pack, obstacle);
            var folder = AddonFolder!;

            if (!o.Check) run[BuildStepKind.Check].State = BuildStepState.Skipped;
            else if (!await Step(BuildStepKind.Check, async _ =>
            {
                while (IsChecking) await Task.Delay(100, stop); // one was asked for already
                if (IsChecked) LookAgain();
                else await CheckAsync(quiet: true);
                stop.ThrowIfCancellationRequested();
                var open = findings.Where(f => !IsIgnored(f)).ToList();
                if (open.Count == 0) return true;
                int errors = open.Count(f => f.Level == CheckLevel.Error);
                if (errors > 0 && o.StopAtErrors)
                    return Fail(BuildStepKind.Check, new(BuildLevel.Bad, errors == 1 ? Tr("An error on the terrain") : Tr($"{errors:N0} errors on the terrain"), Tr("Missing models or objects outside of it. The Checks panel lists them."), BuildAction.ShowChecks));
                run.Messages.Add(new(BuildLevel.Warning, open.Count == 1 ? Tr("1 finding on the terrain") : Tr($"{open.Count:N0} findings on the terrain"),
                    (errors > 0 ? Tr($"{errors:N0} of them {(errors == 1 ? Tr("is an error") : Tr("are errors"))}, but none stops the packing.") : Tr("None of them stops the packing.")) + Tr(" The Checks panel lists them."), BuildAction.ShowChecks));
                return true;
            })) return false;

            if (!o.WriteTiles) run[BuildStepKind.Tiles].State = BuildStepState.Skipped;
            else if (!await Step(BuildStepKind.Tiles, _ => WriteTilesAsync(t, run, Fail))) return false;
            if (!o.WriteTiles && !IsGroundAsItsTiles(t)) run.Messages.Add(new(BuildLevel.Warning, Tr("The ground tiles were left as they are"), t.World.NewSatellite?.Sheet is not null ? Tr("The new satellite picture is not in them.") : Tr("What was painted since they were written is not in them.")));

            if (!await Step(BuildStepKind.World, _ => WriteWorldAsync(t, run, tools, folder, Fail))) return false;
            if (!await Step(BuildStepKind.Files, async _ => await WriteRoadsAsync(t, run, folder, Fail) && await WriteNamesAsync(t, run) && await WriteGameFilesAsync(t, run, folder, Fail, stop))) return false;
            if (!await Step(BuildStepKind.Pack, _ => PackAsync(t, run, tools, stop, Fail))) return false;
        }

        if (wish == BuildWish.Pack) return true;
        if (!File.Exists(PackedFile)) return Fail(BuildStepKind.Play, new(BuildLevel.Bad, Tr("The terrain is not packed yet"), Tr($"There is no {PackedFile}. Pack it first.")));
        return await Step(BuildStepKind.Play, async _ =>
        {
            var job = Where(t);
            if (await ArmaLauncher.StartAsync(tools, job, BuildWork, run.Say, stop, PlayPatience) is { } why) return Fail(BuildStepKind.Play, new(BuildLevel.Bad, Tr("Arma 3 did not start"), why));
            var time = job.Time.ToString("HH:mm", CultureInfo.InvariantCulture);
            run.Messages.Insert(0, job.Start == PlayStart.Eden
                ? new(BuildLevel.Good, Tr("Arma 3 started in Eden"), Tr($"The Eden editor opens {job.World} with its camera at {job.X:0}, {job.Z:0}."))
                : new(BuildLevel.Good, Tr("Arma 3 started at the camera"), Tr($"You stand at {job.X:0}, {job.Z:0}, looking {Compass(job.Heading)}, at {time}.")));
            run.Said = run.Said.Length > 0 ? run.Said + Tr(". Arma 3 is running") : Tr("Arma 3 is running");
            return true;
        });
    }

    private static readonly string[] Winds = [Tr("north"), Tr("north-east"), Tr("east"), Tr("south-east"), Tr("south"), Tr("south-west"), Tr("west"), Tr("north-west")];
    internal static string Compass(float degrees) => Winds[(int)MathF.Round((degrees % 360 + 360) % 360 / 45) % 8];

    /// <summary>Why a build cannot work, as far as that is known beforehand.</summary>
    private BuildMessage? Obstacle(LoadedTerrain t, BuildTools tools)
    {
        bool hemtt = Settings.Build.Hemtt;
        if (t.World.AddonPath is not { Length: > 0 } || t.Drive is not { } drive)
            return new(BuildLevel.Bad, Tr("The terrain has no folder on the project drive"), Tr("It needs one like z\\yourtag\\addons\\") + t.World.Name + Tr(". Set it in the terrain settings."), BuildAction.TerrainSettings);
        if (hemtt && tools.Hemtt is null) return new(BuildLevel.Bad, Tr("HEMTT is not installed"), Tr("Choose pboProject in the Build panel, or install HEMTT."));
        if (!hemtt && tools.PboProject is null)
            return new(BuildLevel.Bad, Tr("pboProject is not installed"), Tr("It is part of Mikero’s tools.") + (tools.Hemtt is null ? "" : Tr(" HEMTT is there and packs too.")), tools.Hemtt is null ? BuildAction.None : BuildAction.PackWithHemtt);
        if (!tools.HasDrive)
            return new(BuildLevel.Bad, Tr($"The drive {tools.Drive[..2]} is not there"), Tr($"The packers find the terrain and the game’s data only on it. Your project drive is {drive.Root}"), BuildAction.MountDrive, drive.Root);
        if (!hemtt && tools.PboProject!.DePbo == DePboState.OpensNoWrp) return BuildMessages.CannotOpenWrp(tools);
        if (Packer.IsInUse(PackedFile))
            return new(BuildLevel.Bad, tools.IsGameRunning() ? Tr("Arma 3 holds the packed file") : Tr("Another program holds the packed file"), Tr($"Close it and try again: {PackedFile}"));
        return null;
    }

    private async Task<bool> WriteTilesAsync(LoadedTerrain t, BuildRun run, Func<BuildStepKind, BuildMessage, bool> fail)
    {
        if (IsGroundAsItsTiles(t)) return true;
        if (OwnLayersFolder is not { } folder || await PlanLayersAsync(folder, everything: false) is not { } plan)
            return fail(BuildStepKind.Tiles, new(BuildLevel.Bad, Tr("The ground could not be compared with its tiles"), Tr("The Console panel says why.")));
        if (plan.Nothing) { t.World.Surfaces = plan.Grid; return true; }
        bool had = Directory.Exists(folder) && t.World.Surfaces is not null && t.World.Satellite is not null;
        if (!await WriteLayersAsync(t, plan)) return fail(BuildStepKind.Tiles, new(BuildLevel.Bad, Tr("The ground tiles could not be written"), Tr("The Console panel says why.")));
        run.Messages.Add(new(BuildLevel.Good, Tr($"Ground written: {Files(plan)}"), !had ? Tr("The terrain had none yet.") : (plan.NewPicture is not null ? Tr("They have the new satellite picture.") : Tr("Only what you painted since the last time.")) + Tr(" The old ones were copied first.")));
        return true;
    }

    /// <summary>The WRP in the terrain's folder: under the name config.cpp has for it, when somebody wrote one.</summary>
    private string WorldFile(TerrainWorld w, string folder)
    {
        if (ReadOwnConfig()?.WorldFile is { } named && named.Trim('\\').StartsWith(w.AddonPath!.Trim('\\') + "\\", StringComparison.OrdinalIgnoreCase)) return Path.Combine(folder, named.Trim('\\')[(w.AddonPath!.Trim('\\').Length + 1)..]);
        if (w.SourcePath is { } s && s.EndsWith(".wrp", StringComparison.OrdinalIgnoreCase) && string.Equals(Path.GetDirectoryName(Path.GetFullPath(s)), Path.GetFullPath(folder).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return s;
        return Path.Combine(folder, w.Name + ".wrp");
    }

    private async Task<bool> WriteWorldAsync(LoadedTerrain t, BuildRun run, BuildTools tools, string folder, Func<BuildStepKind, BuildMessage, bool> fail)
    {
        var world = t.World.Snapshot();
        var file = WorldFile(t.World, folder);
        var draft = Path.Combine(BuildWork, "draft", Path.GetFileName(file));
        try
        {
            var report = await Task.Run(() => WrpExporter.Write(draft, world, world.Objects));
            foreach (var w in report.Warnings) run.Say("WRP: " + w);
            if (!await Task.Run(() => IsSameWorld(draft, file)))
            {
                if (File.Exists(file) && !await Task.Run(() => Written.IsOurs(file)) && !(string.Equals(t.World.SourcePath, file, StringComparison.OrdinalIgnoreCase) && File.GetLastWriteTimeUtc(file) <= terrainOpened))
                {
                    var answer = Dialogs is { } d ? await d.ChooseAsync(Tr("World file"), Tr($"{file} was not written by this editor, but perhaps by Terrain Builder.\n\nWrite the terrain as it is here over it? The file there is copied first."), Tr("Write it"), Tr("Pack the file that is there")) : null;
                    if (answer is null) throw new OperationCanceledException();
                    if (answer == false)
                    {
                        run.Messages.Add(new(BuildLevel.Warning, Tr($"{Path.GetFileName(file)} was packed as it was"), Tr("What you changed here is not in it.")));
                        return true;
                    }
                }
                var r = await Task.Run(() => WrpExporter.Write(file, world, world.Objects, BackupFolder, Settings.BackupsKept));
                await Task.Run(() => Written.Note(file));
                run.Say(Tr($"Wrote {file}: {r.Objects} objects, {r.Bytes / 1048576.0:0.0} MB"));
                if (r.Backup is not null) run.Say(Tr("The one before is kept as ") + r.Backup);
            }
            else run.Say(file + Tr(" is up to date."));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return fail(BuildStepKind.World, new(BuildLevel.Bad, Tr($"{Path.GetFileName(file)} could not be written"), e.Message));
        }
        finally
        {
            try { File.Delete(draft); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        // The drive the packers look at has to be the one this was written to.
        var seen = new FileInfo(Path.Combine(tools.Drive, t.World.AddonPath!, Path.GetRelativePath(folder, file)));
        var here = new FileInfo(file);
        return seen.Exists && seen.Length == here.Length && seen.LastWriteTimeUtc == here.LastWriteTimeUtc
            || fail(BuildStepKind.World, new(BuildLevel.Bad, Tr($"{tools.Drive[..2]} is another folder than your project drive"), Tr($"The terrain lies in {folder}, and the packers would not find it as {seen.FullName}.")));
    }

    /// <summary>Terrain Builder leaves junk in the last 56 bytes, the empty object at the end: they do not count.</summary>
    private static bool IsSameWorld(string a, string b)
    {
        if (!File.Exists(b)) return false;
        using var x = File.OpenRead(a);
        using var y = File.OpenRead(b);
        if (x.Length != y.Length) return false;
        var (p, q) = (new byte[1 << 20], new byte[1 << 20]);
        for (long left = x.Length - 56; left > 0;)
        {
            int n = (int)Math.Min(left, p.Length);
            x.ReadExactly(p, 0, n);
            y.ReadExactly(q, 0, n);
            if (!p.AsSpan(0, n).SequenceEqual(q.AsSpan(0, n))) return false;
            left -= n;
        }
        return true;
    }

    /// <summary>roads.shp, before the game files: config.cpp names it once it is there.</summary>
    private async Task<bool> WriteRoadsAsync(LoadedTerrain t, BuildRun run, string folder, Func<BuildStepKind, BuildMessage, bool> fail)
    {
        if (RoadFile is not { } shape) return true;
        try
        {
            switch (await WriteRoadsAsync(new(t.World, shape), run.Say))
            {
                case RoadsWritten.Cancelled: throw new OperationCanceledException();
                case RoadsWritten.Left: run.Messages.Add(new(BuildLevel.Warning, Tr("roads.shp was packed as it was"), Tr("The roads you changed here are not in it."))); break;
                case RoadsWritten.Written: run.Messages.Add(new(BuildLevel.Good, Tr($"Roads written: {t.World.RoadList.Count:N0}"), Tr("They are in ") + Path.GetRelativePath(folder, shape) + ".")); break;
            }
            if (RoadsLackInConfig(t.World, folder) is { } line)
                run.Messages.Add(new(BuildLevel.Warning, Tr("config.cpp names no roads, so the game shows none"), Tr($"The file is yours. Add this line to the terrain’s class: {line}")));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return fail(BuildStepKind.Files, new(BuildLevel.Bad, Tr("roads.shp could not be written"), e.Message));
        }
    }

    /// <summary>The names into a file somebody else wrote. Not a reason to stop: the terrain is packed with the file as it is.</summary>
    private async Task<bool> WriteNamesAsync(LoadedTerrain t, BuildRun run)
    {
        switch (await WriteNamesAsync(packing: true, run.Say))
        {
            case NamesWritten.Cancelled: throw new OperationCanceledException();
            case NamesWritten.Left: run.Messages.Add(new(BuildLevel.Warning, Tr("The place names were packed as they were"), Tr("The names you changed here are not in them."))); break;
            case NamesWritten.Written: run.Messages.Add(new(BuildLevel.Good, Tr($"Place names written: {t.World.Places.Count:N0}"), Tr("Only what you changed. The file before was copied first."))); break;
            case NamesWritten.Failed: run.Messages.Add(new(BuildLevel.Warning, Tr("The names you changed are not in the config"), Tr($"{namesProblem} “Copy as text” in the Place panel gives them to paste."))); break;
        }
        return true;
    }

    private async Task<bool> WriteGameFilesAsync(LoadedTerrain t, BuildRun run, string folder, Func<BuildStepKind, BuildMessage, bool> fail, CancellationToken stop)
    {
        var config = Path.Combine(folder, GameFiles.Config);
        bool ours = !File.Exists(config) || Written.IsOurs(config);
        if (ours && !GameFiles.IsClassName(t.World.Name))
            return fail(BuildStepKind.Files, new(BuildLevel.Bad, Tr($"The game takes no terrain called “{t.World.Name}”"), Tr("The short name may have letters, digits and _ only, and starts with a letter. Set it in the terrain settings."), BuildAction.TerrainSettings));
        if (ours) await EnsureMaskAsync(); // which surfaces are the terrain's own
        var (needed, lacking) = await AddonsInUseAsync(t, stop);
        try
        {
            var settings = GameSettings;
            var (names, fields) = (t.World.Places, t.World.Airfields);
            var (plan, made) = await Task.Run(() =>
            {
                var p = PlanGameFiles(t, settings, needed);
                return (p, p.Write());
            }, stop);
            foreach (var f in made) run.Say(Tr("Wrote ") + Path.Combine(folder, f));
            if (plan.Files.Any(f => f.Name == GameFiles.Names && f.State != GameFileState.Yours)) t.World.FilePlaces = names;
            if (plan.Files.Any(f => f.Name == GameFiles.Config && f.State != GameFileState.Yours)) t.World.FileAirfields = fields;
            await SyncNamesAsync();
            await SyncAirfieldsAsync();
            if (plan.ConfigIsYours && AirfieldsDifferFromConfig)
                run.Messages.Add(new(BuildLevel.Warning, Tr("config.cpp does not have the airfields as they are here"), Tr("The file is yours. The Airfield panel copies the lines for it."), BuildAction.Airfields));
            if (lacking.Count > 0 && plan.ConfigIsYours)
                run.Messages.Add(new(BuildLevel.Warning, lacking.Count == 1 ? Tr("config.cpp does not require an addon the terrain uses") : Tr($"config.cpp does not require {lacking.Count} addons the terrain uses"),
                    string.Join(", ", lacking.Take(5)) + (lacking.Count > 5 ? Tr(" and others") : "") + Tr(". The file is yours, so add them yourself."), BuildAction.UsedContent));
            var yours = plan.Files.Where(f => f.State == GameFileState.Yours).Select(f => f.Name).ToList();
            if (made.Count > 0)
                run.Messages.Add(new(BuildLevel.Good, made.Count == 1 ? Tr($"{made[0]} was written") : Tr($"{made.Count} files for the game were written"), (made.Count == 1 ? "" : string.Join(", ", made) + ". ") + Tr("The terrain settings show them."), BuildAction.TerrainSettings));
            else if (yours.Count > 0)
                run.Say(Tr("Files for the game: yours, left as they are: ") + string.Join(", ", yours));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return fail(BuildStepKind.Files, new(BuildLevel.Bad, Tr("A file for the game could not be written"), e.Message));
        }
    }

    private async Task<bool> PackAsync(LoadedTerrain t, BuildRun run, BuildTools tools, CancellationToken stop, Func<BuildStepKind, BuildMessage, bool> fail)
    {
        var o = Settings.Build;
        var job = new PackJob(t.World.AddonPath!.Trim('\\'), ModFolder, BuildWork, o.Sign && o.KeyFile is { Length: > 0 } key ? key : null);
        var said = new List<string>();
        void Line(string l) { lock (said) said.Add(l); run.Say(l); }
        var r = await Packer.PackAsync(tools, o.Hemtt, job, Line, stop);
        var file = Path.GetFileName(job.Pbo);
        bool packed = r.Success || r.Problem == PackProblem.NotSigned;
        if (r.Problem is PackProblem.None or PackProblem.NoFile or PackProblem.NotSigned)
        {
            int bad = 0; // what went wrong is read first
            foreach (var m in await Task.Run(() => BuildMessages.Explain(said, o.Hemtt, packed, tools)))
                if (m.Level == BuildLevel.Bad) run.Messages.Insert(bad++, m); else run.Messages.Add(m);
        }
        if (packed)
        {
            run.Said = Tr($"Packed {file}, {new FileInfo(job.Pbo).Length / 1048576.0:0.0} MB");
            if (r.Unchanged) run.Messages.Add(new(BuildLevel.Info, Tr("Nothing changed since the last build"), Tr($"The packer left {file} as it was.")));
            if (o.Sign && job.Key is null) run.Messages.Add(new(BuildLevel.Warning, Tr("The file is not signed"), Tr("Choose a key in the Build panel.")));
        }
        return r.Problem switch
        {
            PackProblem.NotSigned => Unsigned(),
            PackProblem.FileInUse => fail(BuildStepKind.Pack, new(BuildLevel.Bad, tools.IsGameRunning() ? Tr("Arma 3 holds the packed file") : Tr("Another program holds the packed file"), Tr($"Close it and try again: {r.Detail}"))),
            PackProblem.NoFolder => fail(BuildStepKind.Pack, new(BuildLevel.Bad, Tr("The terrain’s folder was not found"), r.Detail)),
            PackProblem.OtherPrefix => fail(BuildStepKind.Pack, new(BuildLevel.Bad, Tr("$PBOPREFIX$ names another folder"), Tr($"It says {r.Detail}, but the terrain lies in {job.Addon}. The game would not find its files."))),
            PackProblem.NotStarted => fail(BuildStepKind.Pack, new(BuildLevel.Bad, (o.Hemtt ? "HEMTT" : "pboProject") + Tr(" could not be started"), r.Detail)),
            PackProblem.NoFile when !run.Messages.Any(m => m.Level == BuildLevel.Bad) => fail(BuildStepKind.Pack, new(BuildLevel.Bad, Tr("The packer made no file"), Tr($"It reported no error, but {r.Detail} is not there."))),
            _ => r.Success,
        };

        bool Unsigned()
        {
            // The file is good for playing alone; only servers that check signatures refuse it.
            run.Messages.Insert(0, new(BuildLevel.Warning, Tr("The file is packed, but not signed"), r.Detail));
            return true;
        }
    }

    /// <summary>Where the game starts: on the ground below the scene's camera.</summary>
    private PlayJob Where(LoadedTerrain t)
    {
        var o = Settings.Build;
        var camera = Shared.SceneCamera;
        float size = t.World.SizeMeters;
        float x = Math.Clamp(camera.Position.X, 1, size - 1), z = Math.Clamp(camera.Position.Z, 1, size - 1), ground = t.World.Heights.Sample(x, z);
        var own = ReadOwnConfig();
        var date = DateOnly.TryParseExact(own?.StartDate ?? GameSettings.StartDate, "d/M/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : new DateOnly(2035, 6, 24);
        return new PlayJob(own?.Class ?? t.World.Name, o.Start, x, z, ground, Math.Max(camera.Position.Y, ground + 2), camera.HeadingDegrees, camera.Pitch * 180 / MathF.PI,
            date, BuildSettings.Read(o.Time) ?? new TimeOnly(9, 0), o.Weather, o.Windowed, [ModFolder, .. o.PlayWith.Where(m => Directory.Exists(m) && !m.Equals(ModFolder, StringComparison.OrdinalIgnoreCase))]);
    }
}
