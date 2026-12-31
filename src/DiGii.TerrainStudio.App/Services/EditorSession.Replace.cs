using System.Numerics;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats.Models;
using DiGii.TerrainStudio.Objects;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>What objects get instead of their model: a model, or a template with its size.</summary>
public sealed record Replacement(string Path, ObjectTemplate? Template = null);

/// <summary>Replacing the model of objects that stand on the terrain already.</summary>
public sealed partial class EditorSession
{
    /// <summary>
    /// The objects of a model that may be changed, in one layer or in all, and how many more there are in hidden or
    /// locked layers.
    /// </summary>
    public (int[] Objects, int Left) ObjectsOf(int model, int layer = -1)
    {
        if (Terrain is not { } t) return ([], 0);
        var found = new List<int>();
        int left = 0;
        for (int k = 0; k < t.World.Objects.Count; k++)
        {
            var o = t.World.Objects[k];
            if (o.Deleted || o.ModelIndex != model || layer >= 0 && o.Layer != layer) continue;
            if (CanEdit(k) && IsLayerVisible(t.World, o.Layer)) found.Add(k);
            else left++;
        }
        return (found.ToArray(), left);
    }

    /// <summary>
    /// Puts other models in the place of objects, as one undo step. The zero point of each new model stands where the
    /// old one's stood, so variants of a house and trees on their trunk do not shift. Several replacements are mixed
    /// evenly.
    /// </summary>
    /// <param name="keepSize">The objects keep their scale; otherwise they get the template's, or 1.</param>
    /// <param name="turn">Degrees clockwise to turn each object on its spot, for models that face another way.</param>
    public bool Replace(IReadOnlyList<int> objects, IReadOnlyList<Replacement> with, bool keepSize = true, float turn = 0)
    {
        if (Terrain is not { } t || History is null || with.Count == 0) return false;
        var world = t.World;
        var editable = objects.Where(CanEdit).ToArray();
        if (editable.Length == 0) { Warn(Tr("The objects are in a locked layer.")); return false; }
        editable = NotLinked(editable);
        if (editable.Length == 0) return false;

        // The new models with their zero points; without those nothing would stand right.
        var fresh = new List<ModelInfo>();
        foreach (var r in with)
        {
            var path = ModelLibrary.Normalize(r.Path);
            var m = world.Models.TryGetIndex(path, out int known) ? world.Models[known] : new ModelInfo(path);
            if (m.Center is null && t.Drive is { } drive) ModelBoundsReader.Read(m, drive);
            if (m.Center is null)
            {
                Error(Tr($"Nothing was replaced: {m.Name} {m.Problem ?? Tr("could not be read, there is no project drive")}."));
                return false;
            }
            fresh.Add(m);
        }

        // Evenly, but in no visible order: every model as often as the others, dealt out like cards.
        var deal = Enumerable.Range(0, editable.Length).Select(i => i % with.Count).ToArray();
        if (with.Count > 1) new Random(editable.Length).Shuffle(deal);

        var indices = new List<int>();
        var models = new List<int>();
        var transforms = new List<Matrix4x4>();
        int fromZones = 0, grounded = 0;
        for (int i = 0; i < editable.Length; i++)
        {
            int k = editable[i];
            var o = world.Objects[k];
            var old = world.Models[o.ModelIndex];
            var next = fresh[deal[i]];
            var center = next.Center!.Value;
            float scale = keepSize ? (float)ObjectRotation.Angles(o.Transform).Scale : with[deal[i]].Template?.Scale is > 0 and { } s ? s : 1;
            var m = Placement.WithModel(o.Transform, old.Center ?? Vector3.Zero, center, turn, scale);
            if (old.Center is null)
            {
                // The old model is missing, so its zero point is unknown and with it the height it stood at.
                m = Placement.SetHeightAboveGround(m, center, 0, world.Heights);
                grounded++;
            }
            if (string.Equals(old.Path, next.Path, StringComparison.OrdinalIgnoreCase) && Same(m, o.Transform)) continue;
            if (o.Zone != 0) fromZones++;
            indices.Add(k);
            models.Add(world.Models.Adopt(next));
            transforms.Add(m);
        }
        if (indices.Count == 0) { Info(Tr("They have that model already.")); return false; }

        var before = editable.Select(k => world.Objects[k].ModelIndex).Distinct().ToList();
        string what = before.Count == 1 ? $"{indices.Count:N0} {world.Models[before[0]].Name}" : Count(indices.Count);
        string by = with.Count == 1 ? with[0].Template?.Name ?? fresh[0].Name : Tr($"{with.Count} models");
        History.Do(new ReplaceModels(Tr($"Replace {what}"), indices.ToArray(), models.ToArray(), transforms.ToArray()));
        Info(Tr($"Replaced {what} with {by}."));
        if (fromZones > 0) Info(Tr($"{fromZones:N0} of them came from a zone or a line and now stand on their own; filling or setting it again leaves them alone. To change what it is made of, change the models in its panel."));
        if (grounded > 0) Warn(Tr($"{grounded:N0} had a missing model, so the height they stood at is unknown: they were put on the ground."));
        return true;
    }

    /// <summary>The same place but for rounding.</summary>
    private static bool Same(in Matrix4x4 a, in Matrix4x4 b)
    {
        for (int r = 0; r < 4; r++)
            for (int c = 0; c < 3; c++)
                if (MathF.Abs(a[r, c] - b[r, c]) > (r == 3 ? 0.002f : 1e-5f)) return false;
        return true;
    }

    /// <summary>Opens the window that asks what to put in the place of these objects.</summary>
    public async Task AskReplaceAsync(IReadOnlyList<int> objects, int left = 0)
    {
        if (Terrain is null || Dialogs is not { } d) return;
        var editable = objects.Where(CanEdit).ToArray();
        left += objects.Count - editable.Length;
        if (editable.Length == 0) { Warn(objects.Count == 0 && left == 0 ? Tr("Select the objects to replace first.") : Tr("The objects are in hidden or locked layers.")); return; }
        editable = NotLinked(editable);
        if (editable.Length == 0) return;
        using var form = new ViewModels.ReplaceViewModel(this, editable, left);
        await d.ReplaceAsync(form);
    }

    /// <summary>All of one model, in a layer or everywhere.</summary>
    public Task AskReplaceAllAsync(int model, int layer = -1)
    {
        var (objects, left) = ObjectsOf(model, layer);
        return AskReplaceAsync(objects, left);
    }
}
