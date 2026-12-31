using System.Numerics;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Models;
using DiGii.TerrainStudio.Formats.TerrainBuilder;
using DiGii.TerrainStudio.Formats.Wrp;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Prefabs;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>Objects in and out: WRP export, Terrain Builder text files, and assets dragged into the scene.</summary>
public sealed partial class EditorSession
{
    /// <summary>Sizes of models read before. Beside the settings, so tests have their own.</summary>
    internal string BoundsCache => Path.Combine(Path.GetDirectoryName(Settings.FilePath) ?? AppSettings.Folder, "cache", "model-bounds.tsv");

    /// <summary>Copies of the files of a terrain that an export replaced.</summary>
    internal string BackupFolder => Path.Combine(Path.GetDirectoryName(Settings.FilePath) ?? AppSettings.Folder, "backups");

    /// <summary>Where the terrain's WRP belongs: its addon folder on the project drive, else beside the project.</summary>
    public string DefaultWrpFile()
    {
        var w = Terrain!.World;
        if (w.SourcePath is { } source && source.EndsWith(".wrp", StringComparison.OrdinalIgnoreCase)) return source;
        if (w.AddonPath is { Length: > 0 } addon && Terrain.Drive is { } drive) return Path.Combine(drive.Root, addon, w.Name + ".wrp");
        return Path.ChangeExtension(ProjectPath ?? DefaultProjectFile(w.Name), ".wrp");
    }

    /// <summary>Writes the WRP for pboProject. An existing file is backed up in the editor's own folder first.</summary>
    public async Task<bool> ExportWrpAsync(string path)
    {
        if (Terrain is not { } t) return false;
        FinishPending();
        if (!await AskLayersAsync() || Terrain != t || !await AskRoadsAsync() || Terrain != t) return false;
        var world = t.World.Snapshot(); // editing may go on meanwhile
        var backups = BackupFolder;
        try
        {
            var r = await Task.Run(() => WrpExporter.Write(path, world, world.Objects, backups, Settings.BackupsKept));
            foreach (var w in r.Warnings) Warn("WRP: " + w);
            Info(Tr($"Exported {path}: {r.Objects:N0} objects, {r.Bytes / 1048576.0:0.0} MB in {r.Time.TotalSeconds:0.0} s"));
            Written.Note(path);
            if (r.Backup is not null) Info(Tr("The WRP that was there before is kept as ") + r.Backup);
            return true;
        }
        catch (Exception e)
        {
            Error(Tr($"Could not export {Path.GetFileName(path)}: {e.Message}"));
            return false;
        }
    }

    /// <summary>Writes a Terrain Builder object text file of the selected objects, or of all.</summary>
    public async Task<bool> ExportObjectsAsync(string path, bool selectedOnly, TbHeights heights)
    {
        if (Terrain is not { } t) return false;
        FinishPending();
        var world = t.World.Snapshot();
        var objects = selectedOnly ? selection.Select(k => world.Objects[k]).ToArray() : world.Objects.ToArray();
        try
        {
            int count = await Task.Run(() =>
            {
                var lines = TbObjectExchange.ToLines(world, objects, heights);
                TbObjectFile.Write(path, lines);
                return lines.Count;
            });
            Info(Tr($"Exported {count:N0} objects to {path} (heights {(heights == TbHeights.AboveGround ? Tr("above ground") : Tr("above sea level"))})"));
            return true;
        }
        catch (Exception e)
        {
            Error(Tr($"Could not export {Path.GetFileName(path)}: {e.Message}"));
            return false;
        }
    }

    /// <summary>Reads a Terrain Builder object text file into a new layer named after it, as one undo step.</summary>
    public async Task<bool> ImportObjectsAsync(string path, TbHeights heights)
    {
        if (Terrain is not { } t) return false;
        var world = t.World;
        try
        {
            var lines = await Task.Run(() => TbObjectFile.Read(path));
            var (paths, missing) = TbObjectExchange.ResolveNames(world, lines.Select(l => l.Model));
            var fresh = await ReadModelsAsync(paths.Values.Where(p => !world.Models.TryGetIndex(p, out _)));
            if (Terrain != t || History is null) return false; // closed meanwhile
            AddModels(fresh);

            int layer = world.Layers.Count;
            var added = new List<WorldObject>(lines.Count);
            int outside = 0;
            foreach (var l in lines)
            {
                if (!paths.TryGetValue(l.Model, out var modelPath)) continue;
                int m = world.Models.GetOrAdd(modelPath);
                var tr = TbObjectExchange.ToTransform(l, heights, world.Models[m].Center ?? Vector3.Zero, world.Heights, world.Mapframe.Easting, world.Mapframe.Northing);
                if (tr.M41 < 0 || tr.M43 < 0 || tr.M41 > world.SizeMeters || tr.M43 > world.SizeMeters) outside++;
                added.Add(new WorldObject(world.NewObjectId(), m, tr, layer));
            }
            if (missing.Count > 0)
            {
                int skipped = lines.Count - added.Count;
                Warn(Tr($"{skipped:N0} objects skipped: no template or model in use is named {string.Join(", ", missing.Take(12))}{(missing.Count > 12 ? Tr($" and {missing.Count - 12} more") : "")}."));
            }
            if (added.Count == 0) { Warn(Tr($"{Path.GetFileName(path)}: nothing to import.")); return false; }
            if (outside > 0) Warn(Tr($"{outside:N0} imported objects stand outside the terrain."));

            string name = UniqueLayerName(Path.GetFileNameWithoutExtension(path));
            History.Do(new CompositeEdit(Tr($"Import {added.Count:N0} objects"), new AddLayer(new ObjectLayer(name)), new AddObjects("", added.ToArray())));
            Info(Tr($"Imported {added.Count:N0} objects from {Path.GetFileName(path)} into the new layer {name}"));
            return true;
        }
        catch (Exception e)
        {
            Error(Tr($"Could not import {Path.GetFileName(path)}: {e.Message}"));
            return false;
        }
    }

    /// <summary>Reads models' sizes away from the terrain's own list, which the 3D view reads meanwhile.</summary>
    private async Task<ModelLibrary> ReadModelsAsync(IEnumerable<string> modelPaths)
    {
        var fresh = new ModelLibrary();
        foreach (var p in modelPaths) fresh.GetOrAdd(p);
        if (fresh.Count > 0 && Terrain?.Drive is { } drive)
            await Task.Run(() => ModelBoundsReader.ReadAll(fresh, drive, BoundsCache));
        return fresh;
    }

    private void AddModels(ModelLibrary fresh)
    {
        foreach (var f in fresh.Models)
        {
            var m = Terrain!.World.Models[Terrain.World.Models.GetOrAdd(f.Path)];
            (m.BoundsMin, m.BoundsMax, m.Center, m.Problem) = (f.BoundsMin, f.BoundsMax, f.Center, f.Problem);
        }
    }

    // ---- An asset dragged from the Assets panel ----

    private AddObjects? placing;

    /// <summary>Something from the Assets panel is held over the scene.</summary>
    public bool IsPlacing => placing is not null;
    private int[] selectionBeforePlacing = [];
    private SurfaceFinder.Mover? placingMover;
    private Matrix4x4 placingUpright;

    /// <summary>The model path (and template) being dragged out of the Assets panel; null when none is.</summary>
    public (string Path, ObjectTemplate? Template)? DraggedAsset { get; set; }

    /// <summary>The prefab being dragged out of the Assets panel; null when none is.</summary>
    public Prefab? DraggedPrefab { get; set; }

    private ObjectLayer? activeLayer; // the layer itself: its index changes when others are deleted

    /// <summary>The layer new objects go into: the one with the pencil in the hierarchy.</summary>
    public int ActiveLayer
    {
        get => activeLayer is not null && Terrain is { } t ? Math.Max(0, t.World.Layers.IndexOf(activeLayer)) : 0;
        set
        {
            if (Terrain is not { } t || (uint)value >= (uint)t.World.Layers.Count || t.World.Layers[value] == activeLayer) return;
            activeLayer = t.World.Layers[value];
            OnPropertyChanged(nameof(ActiveLayer));
        }
    }

    private int LayerForNewObjects()
    {
        var layers = Terrain!.World.Layers;
        return (uint)ActiveLayer < (uint)layers.Count && !layers[ActiveLayer].Locked && layers[ActiveLayer].Visible ? ActiveLayer : FirstOpenLayer(Terrain.World);
    }

    /// <summary>Shows what is dragged standing at a point on the ground (made at the first call, then moved).</summary>
    /// <param name="surface">The height of the floor, roof or pier the mouse points at; null for the ground.</param>
    /// <param name="otherLevel">Ctrl: the other vertical mode than the one set.</param>
    /// <param name="free">Shift: it holds on to nothing but the ground.</param>
    public bool PlaceAt(Vector3 ground, float? surface = null, bool otherLevel = false, bool free = false)
    {
        if (Terrain is not { } t || History is null) return false;
        var world = t.World;
        var at = new Vector2(ground.X, ground.Z);
        if (GridOn)
        {
            at = MoveGrid.Nearest(at);
            ground = new(at.X, ground.Y, at.Y);
        }
        if (placing is null)
        {
            WorldObject[] objects;
            string name;
            PlacedPrefab[] linked = [];
            int layer = LayerForNewObjects();
            if (DraggedPrefab is { } prefab)
            {
                name = Tr($"Place {prefab.Name}");
                if (prefab.Items.Any(i => i.Part <= 0)) prefab = prefab.With(prefab.Items);
                int id = PlaceLinked && work is null ? world.NewPlacedId() : 0;
                objects = prefab.Items.Select(i => new WorldObject(world.NewObjectId(), ModelFor(i.Model), Matrix4x4.Identity, layer) { Group = id, Part = id == 0 ? 0 : i.Part }).ToArray();
                if (id != 0) linked = [new PlacedPrefab(id, prefab)];
            }
            else if (DraggedAsset is { } asset)
            {
                int model = ModelFor(asset.Path);
                name = Tr("Place ") + (asset.Template?.Name ?? world.Models[model].Name);
                objects = [new WorldObject(world.NewObjectId(), model, asset.Template is { } template ? Turned(template) : Matrix4x4.Identity, layer)];
            }
            else return false;
            selectionBeforePlacing = selection.ToArray();
            if (work is not null) Join(objects, _ => null); // it becomes part of the prefab that is open
            placing = new AddObjects(name, objects, linked);
            ObjectsChanged?.Invoke(placing.Apply(world));
            var made = Enumerable.Range(placing.First, placing.Count).ToArray();
            placingMover = SurfaceFinder.Mover.Of(world, made);
            placingUpright = objects[0].Transform;
            OnPropertyChanged(nameof(IsPlacing));
            Select(made);
        }

        var placed = Enumerable.Range(placing.First, placing.Count).ToArray();
        bool onGround = StandOnGround ^ otherLevel, useSurfaces = surface is not null && SnapToSurfaces && !free && placed.Length <= MostOnSurfaces;
        float under = useSurfaces ? GridOn ? Finder.Beneath(at.X, at.Y, surface!.Value + SurfaceFinder.StepUp, placingMover!) : surface!.Value : world.Heights.SurfaceHeight(at.X, at.Y);
        if (DraggedPrefab is { } group)
        {
            Func<float, float, float> beneath = useSurfaces ? (x, z) => Finder.Beneath(x, z, under + SurfaceFinder.StepUp, placingMover!) : (x, z) => world.Heights.SurfaceHeight(x, z);
            var transforms = group.Place(beneath, under, placed.Select(CenterOf).ToList(), at, onGround);
            for (int i = 0; i < placed.Length; i++) SetLive(placed[i], transforms[i]);
        }
        else
        {
            int k = placing.First;
            var stands = ground with { Y = under };
            var m = SnapEnds && !free && !GridOn && ContinueRow(k, placingUpright, stands, useSurfaces, onGround) is { } next ? next : Placement.WithZeroPoint(placingUpright, CenterOf(k), stands);
            if ((TiltWithSlope || DraggedAsset?.Template is { FollowsSlope: true }) && onGround && under <= world.Heights.SurfaceHeight(at.X, at.Y) + 0.01f) m = Placement.TiltWithGround(m, CenterOf(k), world.Heights);
            SetLive(k, m);
        }
        PreviewChanged(placed);
        return true;
    }

    /// <summary>A template's size and what is random about it, drawn anew for each object.</summary>
    private static Matrix4x4 Turned(ObjectTemplate t)
    {
        static double Any(float a, float b) => a + (b - a) * Random.Shared.NextDouble();
        double size = t.Scale > 0 ? t.Scale : 1, other = size + Any(t.ScaleRandMin, t.ScaleRandMax);
        return ObjectRotation.Compose(Vector3.Zero, Any(t.YawRandMin, t.YawRandMax), Any(t.PitchRandMin, t.PitchRandMax), Any(t.RollRandMin, t.RollRandMax), other > 0.01 ? other : size);
    }

    /// <summary>A model of the terrain by its path; a new one comes with its size.</summary>
    private int ModelFor(string path)
    {
        var world = Terrain!.World;
        bool known = world.Models.TryGetIndex(path, out _);
        int model = world.Models.GetOrAdd(path);
        if (!known && Terrain.Drive is { } drive) ModelBoundsReader.Read(world.Models[model], drive);
        return model;
    }

    /// <summary>Dropped: what is under the mouse stays, as one undo step.</summary>
    public void EndPlacing()
    {
        if (placing is null || History is null || Terrain is not { } t) return;
        var edit = placing;
        placing = null;
        placingMover = null;
        OnPropertyChanged(nameof(IsPlacing));
        var placed = Enumerable.Range(edit.First, edit.Count).ToArray();
        History.Record(edit, new ObjectChange(placed, Structure: true, Prefabs: true));
        var world = t.World;
        Info(Tr($"{edit.Name}{(DraggedPrefab is not null ? $" ({Count(edit.Count)})" : "")} in layer {world.Layers[world.Objects[edit.First].Layer].Name}"));
        var missing = placed.Select(k => world.Models[world.Objects[k].ModelIndex]).Where(m => m.Problem is not null).Distinct().ToList();
        if (missing.Count > 0) Warn(Tr($"{(missing.Count == 1 ? Tr($"The model {missing[0].Name} was") : Tr($"{missing.Count} models were"))} not found on the project drive: {string.Join(", ", missing.Take(5).Select(m => m.Path))}{(missing.Count > 5 ? ", …" : "")}"));
    }

    /// <summary>Dragged out of the scene again, or cancelled.</summary>
    public void CancelPlacing()
    {
        if (placing is null || Terrain is not { } t) return;
        var change = placing.Revert(t.World);
        placing = null;
        placingMover = null;
        OnPropertyChanged(nameof(IsPlacing));
        ObjectsChanged?.Invoke(change);
        Select(selectionBeforePlacing);
    }
}
