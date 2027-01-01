using System.Globalization;
using Avalonia.Threading;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats.Heightmaps;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>The height layers over the imported heights, and importing and exporting those.</summary>
public sealed partial class EditorSession
{
    private int activeHeights = -1; // the layer's id; it stays the same when layers are moved
    private (ChangeHeights Edit, int Id)? heightStep; // a strength being dragged: in the terrain already, not yet a step
    private DispatcherTimer? heightTimer;

    /// <summary>The height layers changed: which there are, their order, names, switches or contents.</summary>
    public event Action? HeightLayersChanged;

    /// <summary>The layers to work with. Those the roads and the rivers make lie above them all and follow them alone, so they are not among them.</summary>
    public IReadOnlyList<HeightLayer> HeightLayers => Terrain?.World.HeightLayers is not { } all ? [] : all.Any(l => l.Follows) ? all.Where(l => !l.Follows).ToList() : all;

    /// <summary>The layer the brushes work on: the one picked, else the topmost. Null when there is none yet.</summary>
    public HeightLayer? ActiveHeightLayer => HeightLayers.FirstOrDefault(l => l.Id == activeHeights) ?? HeightLayers.LastOrDefault();

    public int ActiveHeightIndex => ActiveHeightLayer is { } a ? Terrain!.World.HeightLayers.IndexOf(a) : -1;

    private bool HasHeightChanges => heightStep is not null;

    public void SelectHeightLayer(int id)
    {
        if (ActiveHeightLayer?.Id == id) { activeHeights = id; return; }
        EndSculpt();
        CommitHeights();
        activeHeights = id;
        SculptText = "";
        HeightLayersChanged?.Invoke();
        ViewChanged?.Invoke();
    }

    private void ForgetHeights()
    {
        heightTimer?.Stop();
        heightStep = null;
        activeHeights = -1;
        HeightLayersChanged?.Invoke();
    }

    /// <summary>A name no other height layer has: "Harbour", else "Harbour 2".</summary>
    public string UniqueHeightName(string name)
    {
        for (int n = 1; ; n++)
        {
            var made = n == 1 ? name : $"{name} {n}";
            if (!HeightLayers.Any(l => string.Equals(l.Name, made, StringComparison.OrdinalIgnoreCase))) return made;
        }
    }

    /// <summary>Puts a new, empty layer over the active one, which the brushes then work on.</summary>
    public void AddHeightLayer(string name)
    {
        if (Terrain is not { } t || name.Trim().Length == 0) return;
        FinishPending();
        var layers = t.World.HeightLayers.ToList();
        var layer = new HeightLayer { Id = layers.Count == 0 ? 1 : layers.Max(l => l.Id) + 1, Name = UniqueHeightName(name.Trim()) };
        layers.Insert(ActiveHeightIndex + 1, layer);
        activeHeights = layer.Id;
        SetHeightLayers(Tr("New height layer"), layers, GridArea.Empty);
    }

    public void RenameHeightLayer(int id, string name)
    {
        name = name.Trim();
        if (name.Length > 0) Replace(id, Tr("Rename height layer"), l => l with { Name = name });
    }

    public void SetHeightLayerLocked(int id, bool locked) => Replace(id, locked ? Tr("Lock height layer") : Tr("Unlock height layer"), l => l with { Locked = locked });

    public void SetHeightLayerVisible(int id, bool visible) => Replace(id, visible ? Tr("Show height layer") : Tr("Hide height layer"), l => l with { Visible = visible });

    /// <summary>Changes one layer; the ground only where that makes a difference.</summary>
    private void Replace(int id, string name, Func<HeightLayer, HeightLayer> change)
    {
        if (Terrain is not { } t) return;
        FinishPending();
        var layers = t.World.HeightLayers.ToArray();
        int i = Array.FindIndex(layers, l => l.Id == id);
        if (i < 0) return;
        var (was, now) = (layers[i], change(layers[i]));
        if (was == now) return;
        layers[i] = now;
        SetHeightLayers(name, layers, was.Counts != now.Counts ? was.Area(t.World.Heights) : GridArea.Empty);
    }

    /// <summary>Up or down in the order: a layer works on what those below it made.</summary>
    public void MoveHeightLayer(int id, int by)
    {
        if (Terrain is not { } t) return;
        FinishPending();
        var layers = t.World.HeightLayers.ToList();
        int i = layers.FindIndex(l => l.Id == id), to = i + by;
        if (i < 0 || to < 0 || to >= HeightLayers.Count || by == 0) return;
        var layer = layers[i];
        layers.RemoveAt(i);
        layers.Insert(to, layer);
        SetHeightLayers(Tr("Move height layer"), layers, layer.Area(t.World.Heights));
    }

    public void DeleteHeightLayer(int id)
    {
        if (Terrain is not { } t) return;
        FinishPending();
        if (t.World.HeightLayers.FirstOrDefault(l => l.Id == id) is not { } layer) return;
        if (layer.Locked) { Warn(Tr($"Height layer {layer.Name} is locked.")); return; }
        SetHeightLayers(Tr("Delete height layer"), t.World.HeightLayers.Where(l => l.Id != id).ToArray(), layer.Area(t.World.Heights), [.. t.World.FilledAreas.Where(a => a.Kind != Areas.AreaKind.Height || a.Layer != id)]);
    }

    /// <summary>Why a layer cannot become one with the layer below it, or null.</summary>
    public string? MergeProblem(HeightLayer? layer)
    {
        int i = layer is null ? -1 : Terrain?.World.HeightLayers.FindIndex(l => l.Id == layer.Id) ?? -1;
        if (i < 0) return Tr("There is no layer yet");
        if (i == 0) return Tr("There is no layer below this one");
        var below = HeightLayers[i - 1];
        foreach (var l in (HeightLayer[])[layer!, below])
            if (l.Locked || !l.Visible) return Tr($"{l.Name} is {(l.Locked ? Tr("locked") : Tr("hidden"))}");
        return null;
    }

    /// <summary>Makes a layer and the one below it one. The ground stays as it is.</summary>
    public void MergeHeightLayer(int id)
    {
        if (Terrain is not { } t) return;
        FinishPending();
        var layers = t.World.HeightLayers.ToList();
        int i = layers.FindIndex(l => l.Id == id);
        if (i < 0) return;
        if (MergeProblem(layers[i]) is { } problem) { Warn(problem + "."); return; }
        var area = layers[i].Area(t.World.Heights).With(layers[i - 1].Area(t.World.Heights));
        var areas = AreaWork.Merged(t.World.FilledAreas, layers[i], layers[i - 1]);
        int lost = t.World.FilledAreas.Count - areas.Count;
        layers[i - 1] = layers[i].MergedInto(layers[i - 1]);
        layers.RemoveAt(i);
        activeHeights = layers[i - 1].Id;
        SetHeightLayers(Tr("Merge height layers"), layers, area, areas);
        if (lost > 0) Info(Tr($"{lost} filled area{(lost == 1 ? Tr(" is") : "s are")} ordinary ground now: a layer of theirs had less than full strength."));
    }

    /// <summary>How much of the layer counts, 0 to 1. Dragging shows it at once and is one step in the end.</summary>
    public void SetHeightStrength(int id, float strength)
    {
        if (Terrain is not { } t || History is null) return;
        strength = Math.Clamp(strength, 0, 1);
        EndSculpt();
        if (heightStep is { } other && other.Id != id) CommitHeights();
        var world = t.World;
        int i = world.HeightLayers.FindIndex(l => l.Id == id);
        if (i < 0 || world.HeightLayers[i].Strength == strength) return;
        if (world.HeightLayers[i].Locked) { Warn(Tr($"Height layer {world.HeightLayers[i].Name} is locked.")); HeightLayersChanged?.Invoke(); return; }

        // Always from where the drag began, so what is recorded in the end goes from there to here.
        var moved = new HashSet<int>();
        if (heightStep is { } step) moved.UnionWith(step.Edit.Revert(world).Objects);
        var layers = world.HeightLayers.ToArray();
        layers[i] = layers[i] with { Strength = strength };
        var area = layers[i].Area(world.Heights);
        var edit = ChangeHeights.To(world, Tr("Strength of height layer"), layers, area, objectsFollow: Sculpt.ObjectsFollow);
        moved.UnionWith(edit.Apply(world).Objects);
        heightStep = (edit, id);
        ObjectsChanged?.Invoke(new ObjectChange(moved.ToArray(), Ground: area));
        HeightLayersChanged?.Invoke();
        RaiseHistoryState();
        ViewChanged?.Invoke();
        if (heightTimer is null)
        {
            heightTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            heightTimer.Tick += (_, _) => CommitHeights();
        }
        heightTimer.Stop();
        heightTimer.Start();
    }

    /// <summary>A strength that was being dragged becomes a step.</summary>
    public void CommitHeights()
    {
        heightTimer?.Stop();
        if (heightStep is not { } step || History is null) { heightStep = null; return; }
        heightStep = null;
        History.Record(step.Edit, step.Edit.Change);
    }

    private void SetHeightLayers(string name, IReadOnlyList<HeightLayer> layers, GridArea area, IReadOnlyList<Areas.FilledArea> areas)
    {
        var world = Terrain!.World;
        var edit = ChangeHeights.To(world, name, layers, area, objectsFollow: Sculpt.ObjectsFollow);
        History?.Do(areas.SequenceEqual(world.FilledAreas) ? edit : new CompositeEdit(name, edit, new ChangeAreas("", world.FilledAreas.ToArray(), areas)));
    }

    private void SetHeightLayers(string name, IReadOnlyList<HeightLayer> layers, GridArea area, float[]? ground = null, string? source = null) =>
        History?.Do(ChangeHeights.To(Terrain!.World, name, layers, area, ground, Sculpt.ObjectsFollow, source));

    /// <summary>Other heights below the layers. Rivers are dug and fitted roads fitted to them anew, as part of the same step.</summary>
    private void SetBaseHeights(string name, float[] ground, string source)
    {
        var world = Terrain!.World;
        var area = GridArea.Whole(world.Heights);
        if (!world.RoadList.Any(r => r.Fit) && !world.Rivers.Any(r => r.Dug)) { SetHeightLayers(name, world.HeightLayers.ToArray(), area, ground, source); return; }
        FinishPending();
        Record(name, steps =>
        {
            steps.Do(ChangeHeights.To(world, name, world.HeightLayers.ToArray(), area, ground, Sculpt.ObjectsFollow, source));
            if (world.Rivers.Any(r => r.Dug)) RiverWorker(steps).Change(world.Rivers.ToArray(), again: true);
            if (world.RoadList.Any(r => r.Fit)) new RoadWork(world, Index).Change(world.RoadList, steps.Do, steps.Done, refit: true);
        });
    }

    /// <summary>After a step, an undo or a redo.</summary>
    private void HeightsChangedBy(ObjectChange change)
    {
        if (change.Ground is null) return;
        SculptText = "";
        HeightLayersChanged?.Invoke();
        RampChanged?.Invoke();
    }

    public async Task AskNewHeightLayerAsync()
    {
        if (Terrain is null) return;
        var suggested = UniqueHeightName(HeightLayers.Count == 0 ? Tr("By hand") : Tr("New layer"));
        var name = Dialogs is { } d ? await d.AskTextAsync(Tr("New height layer"), Tr("Name of the layer"), suggested) : suggested;
        if (!string.IsNullOrWhiteSpace(name)) AddHeightLayer(name);
    }

    // ---- Files ----

    public async Task AskImportHeightsAsync()
    {
        if (Terrain is null || Dialogs is null) return;
        var path = await Dialogs.OpenFileAsync(Tr("Import heights"), Tr("Heights (ASC, XYZ, GeoTIFF, PNG, RAW, WRP)"), HeightmapReader.Extensions.Select(e => "*" + (e.StartsWith('.') ? e : "." + e)).ToArray());
        if (path is not null) await ImportHeightsAsync(path);
    }

    /// <param name="kind">asc, tif, png or xyz.</param>
    public async Task AskExportHeightsAsync(string kind)
    {
        if (Terrain is not { } t || Dialogs is null) return;
        var folder = Path.GetDirectoryName(ProjectPath ?? DefaultProjectFile(t.World.Name))!;
        var what = kind switch { "asc" => Tr("ESRI ASCII grid"), "tif" => "GeoTIFF", "png" => Tr("16-bit PNG"), _ => Tr("XYZ points") };
        var path = await Dialogs.SaveFileAsync(Tr("Export heights"), Path.Combine(folder, $"{t.World.Name.ToLowerInvariant()}_heights.{kind}"), what, "*." + kind);
        if (path is not null) await ExportHeightsAsync(path);
    }

    /// <summary>Puts the heights of a file below the layers, whose changes stay. Images are asked how high black and white are.</summary>
    public async Task<bool> ImportHeightsAsync(string path)
    {
        if (Terrain is not { } t || History is null) return false;
        var name = Path.GetFileName(path);
        try
        {
            var raster = await Task.Run(() => HeightmapReader.Read(path));
            var fit = new HeightFitOptions();
            if (!raster.HasUnits)
            {
                if (Dialogs is null) return false;
                var ground = t.World.BaseHeights ?? t.World.Heights.Heights.ToArray();
                var answer = await Dialogs.AskTextAsync(Tr("Import heights"), Tr($"{name} is an image without metres. Heights of black and of white:"),
                    Tr($"{ground.Min():0.##} to {ground.Max():0.##}"));
                if (answer is null) return false;
                if (Range(answer) is not { } r) { Error(Tr("Two heights are needed, for example: -20 to 350")); return false; }
                fit = fit with { Lowest = r.Low, Highest = r.High };
            }
            var h = t.World.Heights;
            var frame = t.World.Mapframe with { GridSize = h.SamplesX, CellSize = (double)(decimal)h.CellSize };
            var (made, notes) = await Task.Run(() => HeightmapFitter.Fit(raster, frame, fit));
            if (Terrain != t) return false;
            FinishPending();
            var before = t.World.BaseHeights ?? h.Heights.ToArray();
            SetBaseHeights(Tr("Import heights"), made.Heights.ToArray(), name);
            foreach (var n in notes) Info(Tr("Heights: ") + n);
            int differ = 0;
            for (int k = 0; k < before.Length; k++) if (MathF.Abs(before[k] - made.Heights[k]) > 0.005f) differ++;
            Info(Tr($"Imported the heights of {name}: {(differ == 0 ? Tr("the same as before") : Tr($"{differ:N0} of {before.Length:N0} points are other ones"))}{(HeightLayers.Count > 0 ? Tr("; the height layers stay on top") : "")}."));
            return true;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException or ArgumentException or OverflowException)
        {
            Error(Tr($"Could not import the heights of {name}: {e.Message}"));
            return false;
        }
    }

    /// <summary>Two numbers in a text, whatever stands between them.</summary>
    internal static (float Low, float High)? Range(string text)
    {
        var found = System.Text.RegularExpressions.Regex.Matches(text, @"(?<![\d.,])-?\d+(?:[.,]\d+)?");
        if (found.Count != 2) return null;
        float Of(int i) => float.Parse(found[i].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
        return Of(1) > Of(0) ? (Of(0), Of(1)) : null;
    }

    /// <summary>Writes the ground as it is now, with every layer that is shown.</summary>
    public async Task<bool> ExportHeightsAsync(string path)
    {
        if (Terrain is not { } t) return false;
        FinishPending();
        var (heights, frame) = (t.World.Heights.Copy(), t.World.Mapframe);
        try
        {
            var said = await Task.Run(() => HeightmapWriter.Write(path, heights, frame));
            Info(Tr($"Exported the heights to {Path.GetFileName(path)}: {said}."));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Error(Tr($"Could not export the heights: {e.Message}"));
            return false;
        }
    }
}
