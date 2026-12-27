using System.Text.Json;
using System.Text.Json.Serialization;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Prefabs;

namespace DiGii.TerrainStudio.Formats.Prefabs;

/// <summary>A prefab as a small JSON file of its own, so it can be copied and passed on.</summary>
public static class PrefabFile
{
    public const string Extension = ".dtsprefab";
    public static bool Is(string path) => path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

    private const string Format = "DiGii Terrain Studio prefab";
    private const int Version = 1;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private sealed record Content(string? Format, int Version, string? Name, string? Author, ulong? WorkshopId, string? Composition, List<PrefabItem>? Objects);

    public static void Write(string path, Prefab prefab)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(new Content(Format, Version, prefab.Name, prefab.Author, prefab.WorkshopId, prefab.Composition, prefab.Items), Json));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Reads a prefab; throws <see cref="InvalidDataException"/> with a readable message when the file is none.</summary>
    public static Prefab Read(string path)
    {
        Content? c;
        try { c = JsonSerializer.Deserialize<Content>(File.ReadAllText(path), Json); }
        catch (JsonException e) { throw new InvalidDataException(Tr("not a prefab file: ") + e.Message, e); }
        if (c?.Format != Format || c.Objects is null) throw new InvalidDataException(Tr("not a prefab file"));
        if (c.Version > Version) throw new InvalidDataException(Tr("made by a newer version of Terrain Studio"));
        // Files come from other people too: nothing in them may put an object at no place or with no size.
        var items = c.Objects.Where(o => !string.IsNullOrWhiteSpace(o.Model) && new[] { o.X, o.Y, o.Height, o.Rise, o.Heading, o.Pitch, o.Roll }.All(float.IsFinite)
                && float.IsFinite(o.Scale) && o.Scale is > 0 and <= 1000)
            .Select(o => o with { Model = ModelLibrary.Normalize(o.Model) }).ToList();
        if (items.Count == 0) throw new InvalidDataException(Tr("the prefab holds no objects"));
        return new Prefab { Name = string.IsNullOrWhiteSpace(c.Name) ? Path.GetFileNameWithoutExtension(path) : c.Name.Trim(), Author = string.IsNullOrWhiteSpace(c.Author) ? null : c.Author.Trim(), WorkshopId = c.WorkshopId is 0 ? null : c.WorkshopId, Composition = c.Composition, Items = items };
    }
}
