using System.Numerics;
using DiGii.TerrainStudio.Formats.Arma;

namespace DiGii.TerrainStudio.Formats.Compositions;

/// <summary>An object of a composition, as the editor of the game keeps it.</summary>
/// <param name="Class">The game's class, for example Land_BagFence_Long_F.</param>
/// <param name="Position">From the composition's centre: east, up, north, in metres.</param>
/// <param name="OverGround">Height over the ground where it was built; 0 on it.</param>
/// <param name="Angles">About the east, up and north axis, in radians.</param>
/// <param name="Hidden">Made invisible in the editor.</param>
public readonly record struct CompositionObject(string Class, Vector3 Position, float OverGround, Vector3 Angles, float Scale, bool Hidden);

/// <summary>A composition of Arma 3's editor: what its two files say.</summary>
public sealed class Composition
{
    public required string Folder { get; init; }
    public required string Name { get; init; }
    public string Author { get; init; } = "";
    public string Category { get; init; } = "";
    public IReadOnlyList<string> RequiredAddons { get; init; } = [];
    public IReadOnlyList<CompositionObject> Objects { get; init; } = [];

    /// <summary>Where it was built, on a map the file does not name.</summary>
    public Vector3 Center { get; init; }

    /// <summary>People and what they drive in groups.</summary>
    public int Units { get; init; }

    /// <summary>Triggers, markers, modules and comments.</summary>
    public int Extras { get; init; }

    public const string FileName = "composition.sqe", HeaderName = "header.sqe";

    /// <summary>Reads a composition's folder. Throws <see cref="InvalidDataException"/> or an <see cref="IOException"/> when it cannot be read.</summary>
    public static Composition Read(string folder)
    {
        var file = GameConfig.Read(Path.Combine(folder, FileName));
        var header = File.Exists(Path.Combine(folder, HeaderName)) ? GameConfig.Read(Path.Combine(folder, HeaderName)) : new GameClass("");
        var objects = new List<CompositionObject>();
        int units = 0, extras = 0;
        void Entities(GameClass? list, bool grouped, int depth)
        {
            if (list is null || depth > 50) return;
            foreach (var e in list.Classes)
                switch (e["dataType"]?.ToLowerInvariant())
                {
                    case "layer": Entities(e.Class("Entities"), grouped, depth + 1); break;
                    case "group": Entities(e.Class("Entities"), true, depth + 1); break;
                    case "object" when grouped: units++; break;
                    case "object":
                        if (e["type"] is not { Length: > 0 } type) break;
                        var at = e.Class("PositionInfo");
                        objects.Add(new CompositionObject(type, Vector(at?.Array("position")), e.Number("atlOffset"), Vector(at?.Array("angles")), Scale(e), IsOn(e, "hideObject")));
                        break;
                    case null or "waypoint": break;
                    default: extras++; break;
                }
        }
        Entities(file.Class("items"), false, 0);
        var name = header["name"];
        return new Composition
        {
            Folder = folder,
            Name = string.IsNullOrWhiteSpace(name) ? ArmaFolders.Decode(Path.GetFileName(folder)) : name.Trim(),
            Author = header["author"]?.Trim() ?? "",
            Category = header["category"] ?? "",
            RequiredAddons = header.Array("requiredAddons") ?? [],
            Objects = objects, Units = units, Extras = extras,
            Center = Vector(file.Array("center")),
        };
    }

    private static Vector3 Vector(string[]? a) => a is { Length: >= 3 } ? new(GameClass.ToNumber(a[0]), GameClass.ToNumber(a[1]), GameClass.ToNumber(a[2])) : Vector3.Zero;

    private static string? Attribute(GameClass e, string property) =>
        e.Class("CustomAttributes")?.Classes.Find(a => property.Equals(a["property"], StringComparison.OrdinalIgnoreCase))?.Class("Value")?.Class("data")?["value"];

    private static bool IsOn(GameClass e, string property) => Attribute(e, property) is "1" or "true";

    /// <summary>The size set with 3den Enhanced; the editor itself has none.</summary>
    private static float Scale(GameClass e) => GameClass.ToNumber(Attribute(e, "ENH_objectScaling"), 1) is > 0 and <= 1000 and var s ? s : 1;
}
