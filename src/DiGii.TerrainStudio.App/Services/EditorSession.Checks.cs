using System.Numerics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using DiGii.TerrainStudio.Checks;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats.Models;
using DiGii.TerrainStudio.Objects;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>
/// The checks: what is likely a mistake on the terrain. The whole terrain is looked through in the background when
/// asked; from then on the list follows every edit, because objects that change are looked at again.
/// </summary>
public sealed partial class EditorSession
{
    /// <summary>More objects changed at once than this are left to a check of the whole terrain in the background.</summary>
    private const int MostAtOnce = 5000;

    private readonly List<Finding> findings = new();
    private readonly HashSet<int> changedSinceCheck = new();
    /// <summary>Where each object was when it was last looked at: what stood on one that moved away is looked at again too.</summary>
    private List<TerrainChecker.Spot> spots = new();
    private WallPlanReader? wallPlans;
    private CancellationTokenSource? checkStop;
    private DispatcherTimer? checkTimer;

    /// <summary>Everything found, the ignored ones too, in no particular order.</summary>
    public IReadOnlyList<Finding> Findings => findings;

    /// <summary>The findings changed, or which of them are ignored.</summary>
    public event Action? FindingsChanged;

    /// <summary>The terrain was checked since it was opened, so <see cref="Findings"/> means something.</summary>
    [ObservableProperty] private bool isChecked;
    [ObservableProperty] private bool isChecking;
    /// <summary>How far the check is, 0 to 1.</summary>
    [ObservableProperty] private double checkProgress;

    /// <summary>The finding the scene shows: its road or its box is drawn over the picture.</summary>
    public Finding? ShownFinding { get; private set; }
    public event Action? ShownFindingChanged;

    /// <summary>Asks the viewport to look at an object from a side where nothing stands before it.</summary>
    public event Action<int>? ObjectViewRequested;

    internal ObjectIndex Index => objectIndex ??= new ObjectIndex(Terrain!.World);

    public bool IsIgnored(in Finding f) => Terrain is { } t && t.World.IgnoredFindings.Contains(new(t.World.Objects[f.Object].Id, f.Kind));

    private void ForgetChecks()
    {
        checkStop?.Cancel();
        checkStop = null;
        checkTimer?.Stop();
        findings.Clear();
        changedSinceCheck.Clear();
        spots = new();
        wallPlans = null;
        IsChecking = false;
        IsChecked = false;
        Show(null);
        FindingsChanged?.Invoke();
    }

    private WallPlan? WallsOf(ModelInfo model)
    {
        if (Terrain?.Drive is not { } drive) return null;
        return (wallPlans ??= new WallPlanReader(drive)).Read(model);
    }

    /// <summary>Looks through the whole terrain, in the background.</summary>
    public async Task CheckAsync(bool quiet = false)
    {
        if (Terrain is not { } t || IsLoading || IsChecking) return;
        FinishPending();
        changedSinceCheck.Clear();
        CheckProgress = 0;
        IsChecking = true;
        var stop = checkStop = new CancellationTokenSource();
        try
        {
            var world = t.World.Snapshot();
            var plans = t.Drive is { } drive ? wallPlans ??= new WallPlanReader(drive) : null;
            var progress = new Progress<double>(p => { if (checkStop == stop) CheckProgress = p; });
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var (found, places) = await Task.Run(() => (new TerrainChecker(world, new ObjectIndex(world), m => plans?.Read(world.Models[m])).Run(progress, stop.Token),
                Enumerable.Range(0, world.Objects.Count).Select(k => TerrainChecker.SpotOf(world, k)).ToList()), stop.Token);
            if (checkStop != stop) return;
            spots = places;
            findings.Clear();
            findings.AddRange(found);
            IsChecking = false;
            IsChecked = true;
            LookAgain(); // at what was edited meanwhile; tells the panel
            if (!quiet)
            {
                int open = findings.Count(f => !IsIgnored(f));
                Info(Tr($"Checked {world.LiveObjectCount:N0} objects in {clock.Elapsed.TotalSeconds:0.0} s: {(open == 0 ? Tr("nothing found") : open == 1 ? Tr("1 finding") : Tr($"{open:N0} findings"))}"));
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            Error(Tr("The check stopped: ") + e.Message);
        }
        finally
        {
            if (checkStop == stop) (checkStop, IsChecking) = (null, false);
            stop.Dispose();
        }
    }

    /// <summary>Objects changed: they are looked at again as soon as the mouse is done with them.</summary>
    private void NoteForChecks(ObjectChange change)
    {
        if (!IsChecked && !IsChecking) return;
        if (IsSculpting)
        {
            // Told again for the whole stroke when it is done.
        }
        else if (change.Ground is { IsEmpty: false } ground && Terrain is { } t)
        {
            // What stands there and did not move with the ground may float or be buried now.
            float cell = t.World.Heights.CellSize;
            var (a, b) = (new System.Numerics.Vector2(ground.X0 - 1, ground.Z0 - 1) * cell, new System.Numerics.Vector2(ground.X1 + 1, ground.Z1 + 1) * cell);
            for (int k = 0; k < t.World.Objects.Count; k++)
            {
                var at = t.World.Objects[k].Position;
                if (at.X >= a.X && at.X <= b.X && at.Z >= a.Y && at.Z <= b.Y) changedSinceCheck.Add(k);
            }
        }
        else if (change.Objects.Count == 0)
        {
            FindingsChanged?.Invoke(); // ignored, or no longer
            return;
        }
        changedSinceCheck.UnionWith(change.Objects);
        if (checkTimer is null)
        {
            checkTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            checkTimer.Tick += (_, _) => { if (activeDrag is null && !IsStroking && !IsSculpting) LookAgain(); };
        }
        checkTimer.Stop();
        checkTimer.Start();
    }

    /// <summary>Brings the findings up to date with what changed since; now, not when the timer gets to it.</summary>
    internal void LookAgain()
    {
        if (IsChecking || !IsChecked || Terrain is not { } t) return; // a running check does this when it is done
        checkTimer?.Stop();
        if (changedSinceCheck.Count > MostAtOnce)
        {
            findings.RemoveAll(f => t.World.Objects[f.Object].Deleted);
            _ = CheckAsync(quiet: true);
        }
        else if (changedSinceCheck.Count > 0)
        {
            var checker = new TerrainChecker(t.World, Index, m => WallsOf(t.World.Models[m]));
            var again = new HashSet<int>();
            while (spots.Count < t.World.Objects.Count) spots.Add(TerrainChecker.SpotOf(t.World, spots.Count));
            foreach (int k in changedSinceCheck)
            {
                again.Add(k);
                checker.Around(spots[k], again);
                checker.Around(spots[k] = TerrainChecker.SpotOf(t.World, k), again);
            }
            foreach (var f in findings) if (f.Other >= 0 && changedSinceCheck.Contains(f.Other)) again.Add(f.Object);
            findings.RemoveAll(f => again.Contains(f.Object));
            findings.AddRange(checker.Run(again));
            changedSinceCheck.Clear();
        }
        if (ShownFinding is { } shown && !findings.Any(f => f.Kind == shown.Kind && f.Object == shown.Object)) Show(null);
        FindingsChanged?.Invoke();
    }

    /// <summary>Selects the objects of findings and flies to the last one.</summary>
    public void ShowFindings(IReadOnlyList<Finding> picked)
    {
        if (Terrain is not { } t || picked.Count == 0) return;
        if (!IsTransformTool) Tool = EditTool.Move; // the brush and the zone show no selection
        var last = picked[^1];
        Select(picked.Select(f => f.Object));
        int layer = t.World.Objects[last.Object].Layer;
        if (!IsLayerVisible(t.World, layer)) Warn(Tr($"{NameOf(last.Object)} is in the hidden layer {t.World.Layers[layer].Name}."));
        Show(last);
        ObjectViewRequested?.Invoke(last.Object);
    }

    private void Show(Finding? f)
    {
        if (f == ShownFinding) return;
        ShownFinding = f;
        ShownFindingChanged?.Invoke();
    }

    private string NameOf(int k) => Terrain!.World.Models[Terrain.World.Objects[k].ModelIndex].Name;

    /// <summary>These are meant to be so and are not reported again (or are again, with <paramref name="ignore"/> false).</summary>
    public void Ignore(IReadOnlyList<Finding> picked, bool ignore = true)
    {
        if (Terrain is not { } t || History is null || picked.Count == 0) return;
        var edit = new IgnoreFindings(t.World, picked.Select(f => new IgnoredFinding(t.World.Objects[f.Object].Id, f.Kind)), ignore);
        if (edit.Count == 0) return;
        History.Do(edit);
        Info($"{(ignore ? Tr("Ignored") : Tr("Reported again"))}: {Names(picked)}");
    }

    /// <summary>Does something about findings, as one undo step.</summary>
    public async Task FixAsync(IReadOnlyList<Finding> picked, CheckFix fix)
    {
        if (Terrain is not { } t || History is null) return;
        var world = t.World;
        LookAgain(); // so what is fixed is still so
        var now = findings.ToDictionary(f => (f.Kind, f.Object));
        var found = picked.Where(p => now.ContainsKey((p.Kind, p.Object))).Select(p => now[(p.Kind, p.Object)]).DistinctBy(f => f.Object).ToList();
        var list = found.Where(f => CanEdit(f.Object)).ToList();
        if (found.Count == 0) return;
        if (list.Count == 0) { Warn(found.Count == 1 ? Tr($"{NameOf(found[0].Object)} is in the locked layer {world.Layers[world.Objects[found[0].Object].Layer].Name}.") : Tr("The objects are in locked layers.")); return; }
        if (list.Count < found.Count) Warn(Tr("Some of the objects are in a locked layer and stay as they are."));
        var objects = list.Select(f => f.Object).ToArray();
        if (fix == CheckFix.Replace) { await AskReplaceAsync(objects); LookAgain(); return; }
        string names = Names(list);
        if (fix == CheckFix.Delete)
        {
            FinishPending();
            History.Do(KeepingFree(new DeleteObjects(objects), objects));
            Info(Tr("Deleted ") + names);
            LookAgain();
            return;
        }

        var moved = new List<(Finding Finding, Matrix4x4 To)>();
        foreach (var f in list)
            if (CheckFixes.Place(world, f, fix, WallsOf(world.Models[world.Objects[f.Object].ModelIndex])) is { } to) moved.Add((f, to));
        if (moved.Count > 0)
        {
            string what = moved.Count == 1 ? Tr("object") : Tr($"{moved.Count:N0} objects");
            var (step, said) = fix switch
            {
                CheckFix.MoveOffRoad => (Tr($"Move {what} off the road"), Tr("Moved off the road: ")),
                CheckFix.Lower => (Tr($"Lower {what}"), Tr("Lowered ")),
                _ => (Tr($"Put {what} on the ground"), Tr("Put on the ground: ")),
            };
            SetTransforms(step, moved.Select(m => m.Finding.Object).ToArray(), moved.Select(m => m.To).ToArray());
            Info(said + Names(moved.Select(m => m.Finding).ToList()));
        }
        if (moved.Count < list.Count)
            Warn(Tr($"No free place beside the road for {Names(list.Except(moved.Select(m => m.Finding)).ToList())}. Move it by hand."));
        LookAgain();
    }

    private string Names(IReadOnlyList<Finding> list) => list.Count == 1 ? NameOf(list[0].Object) : Tr($"{list.Count:N0} objects");
}
