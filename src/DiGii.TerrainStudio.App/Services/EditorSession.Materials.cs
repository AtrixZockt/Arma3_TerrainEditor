using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats.Layers;
using DiGii.TerrainStudio.Formats.Textures;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>Ground materials of the terrain's own, made out of the pictures of a texture.</summary>
public sealed partial class EditorSession
{
    /// <summary>The window that makes one: for a new surface, or for the surface in use.</summary>
    public async Task AskMaterialAsync(bool edit)
    {
        if (Dialogs is not { } d || !await EnsureMaskAsync() || Terrain is not { } t || Mask is not { } mask) return;
        var lacking = t.Drive is null ? Tr("There is no project drive") : t.World.AddonPath is not { Length: > 0 } ? Tr("The terrain has no folder on the project drive yet")
            : !edit && mask.Surfaces.Count >= SurfaceMask.MostSurfaces ? Tr($"The terrain has {SurfaceMask.MostSurfaces} surfaces already, more cannot be told apart") : null;
        if (lacking is not null)
        {
            Error(Tr("No material can be made: ") + lacking);
            PanelWanted?.Invoke("Console");
            return;
        }
        var surface = edit ? mask.Surfaces.ElementAtOrDefault(ActiveSurface) : null;
        var form = new MaterialFormViewModel(new(
            mask.Surfaces, edit ? ActiveSurface : -1, t.World.MaterialOf(surface?.Texture), t.Drive!, d, Plants, PlantsAreInOwnConfig || Plants.IsEmpty ? null : GrowsNow(surface),
            PlantsAreInOwnConfig, MaterialFolder("?_co.paa") is not null, SaveMaterialAsync));
        await d.MaterialAsync(form);
        form.Close();
    }

    /// <summary>What a surface has now, as a mix of its own; what one without anything begins with.</summary>
    private SurfacePlants GrowsNow(GroundSurface? surface)
    {
        if (surface is null) return new();
        if (PlantSettings.Of(surface.Texture) is { } own) return own;
        return Plants.RuleOf(surface.Texture) is { } r ? new() { Plants = Plants.Mix(r.Mix)?.Plants ?? [], Footsteps = r.Footsteps, Dust = r.Dust, Speed = r.Speed } : new();
    }

    /// <summary>
    /// Where the pictures a material was made from are kept: beside the project. Null when it is not saved yet, or lies in the folder
    /// of the terrain itself: that is packed, and these pictures are large.
    /// </summary>
    private string? MaterialFolder(string picture)
    {
        if (ProjectPath is not { } p || Terrain is not { Drive: { } drive, World.AddonPath: { } addon }) return null;
        var (beside, packed) = (Path.GetDirectoryName(Path.GetFullPath(p))!, Path.GetFullPath(drive.Resolve(addon)));
        if ((beside + "\\").StartsWith(packed.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) return null;
        return Path.Combine(beside, Path.GetFileNameWithoutExtension(p) + " materials", Path.GetFileName(picture)[..^7]);
    }

    /// <summary>Writes the files and changes the terrain, all as one step. Returns what went wrong, or null.</summary>
    private async Task<string?> SaveMaterialAsync(MadeMaterial made)
    {
        if (Terrain is not { Drive: { } drive, World: { AddonPath: { } addon } world } t || Mask is not { } mask || History is null) return Tr("The terrain was closed");
        FinishPending();
        CommitPlants();
        var name = made.Surface.Name;
        int index = mask.Surfaces.FindIndex(s => s.Name == name);
        var old = index >= 0 ? mask.Surfaces[index] : null;
        bool again = old is not null && world.MaterialOf(old.Texture) is not null;
        try
        {
            var (path, files) = await Task.Run(() =>
            {
                var (colour, relief) = made.Source.Finish(made.How);
                if (!again) return (GroundPictures.Write(drive, addon, world.Name, name, colour, relief), new List<(string, byte[]?, byte[])>());
                var list = new List<(string, byte[]?, byte[])>();
                foreach (var (at, now) in new[] { (old!.Texture!, colour), (GroundPictures.ReliefBeside(old.Texture!), relief) })
                {
                    var file = drive.Resolve(at);
                    list.Add((file, File.Exists(file) ? File.ReadAllBytes(file) : null, now));
                }
                foreach (var (file, _, now) in list) { Directory.CreateDirectory(Path.GetDirectoryName(file)!); WritePatiently(file, now); }
                return (old.Texture!, list);
            });
            var how = made.How with { Picture = PlantSettings.Key(path) };
            if (MaterialFolder(path) is { } folder)
                try { how = await Task.Run(() => GroundMaterials.Keep(how, folder)); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Warn(Tr($"The pictures of {name} could not be copied beside the project: {e.Message}")); }
            if (Terrain != t || Mask != mask || History is null) return Tr("The terrain was closed");

            var step = (old is null ? Tr("Add surface ") : Tr("Change surface ")) + Nice(name, mask);
            var surface = made.Surface with { Texture = path, Material = again ? old!.Material : null, Own = true };
            var list = mask.Surfaces.ToList();
            if (old is null) list.Add(surface); else list[index] = surface;
            var steps = new List<IEdit>
            {
                new ChangeMaterials(step, world.Materials, [.. world.Materials.Where(m => m.Picture != how.Picture), how], files, WriteMaterialFile),
                new ChangeSurfaceList(step, [.. mask.Surfaces], list),
            };
            if (made.Plants is { } plants && PlantSettings.Of(path) != plants) steps.Add(new ChangePlants(step, world.Plants, PlantSettings.With(path, plants)));
            History.Do(new CompositeEdit(step, [.. steps]));
            if (old is null) SetActiveSurface(mask.Surfaces.Count - 1);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException) { return e.Message; }
    }

    /// <summary>The scene may just be reading the file, which takes a moment.</summary>
    private static void WritePatiently(string file, byte[] data)
    {
        for (int tries = 0; ; tries++)
            try { File.WriteAllBytes(file, data); return; }
            catch (IOException) when (tries < 60 && File.Exists(file)) { Thread.Sleep(25); }
    }

    private void WriteMaterialFile(string file, byte[] data)
    {
        try { WritePatiently(file, data); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error(Tr($"Could not write {Path.GetFileName(file)}: {e.Message}")); }
    }
}
