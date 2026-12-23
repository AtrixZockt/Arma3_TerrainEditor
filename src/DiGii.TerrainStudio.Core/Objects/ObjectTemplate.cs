using System.Numerics;

namespace DiGii.TerrainStudio.Objects;

/// <summary>One object template of a template library, with every field Terrain Builder's .tml keeps.</summary>
public sealed record ObjectTemplate
{
    public required string Name { get; init; }

    /// <summary>Model path on the project drive, e.g. <c>a3\plants_f\tree\t_pinuss2s_f.p3d</c>.</summary>
    public required string File { get; init; }

    /// <summary>The date of the model file when the template was made, as Terrain Builder writes it (C <c>ctime</c> format).</summary>
    public string Date { get; init; } = "";
    public string Archive { get; init; } = "";
    public int Fill { get; init; } = -16777216;
    public int Outline { get; init; } = -65536;
    public float Scale { get; init; } = 1;

    /// <summary>
    /// What Terrain Builder's layers (.tv4l) store for each object instead of the template's name:
    /// the sdbm hash of the name, see <see cref="TemplateHash"/>.
    /// </summary>
    public int Hash { get; init; }

    public float ScaleRandMin { get; init; }
    public float ScaleRandMax { get; init; }
    public float YawRandMin { get; init; }
    public float YawRandMax { get; init; }
    public float PitchRandMin { get; init; }
    public float PitchRandMax { get; init; }
    public float RollRandMin { get; init; }
    public float RollRandMax { get; init; }
    public float TexLLU { get; init; }
    public float TexLLV { get; init; }
    public float TexURU { get; init; } = 1;
    public float TexURV { get; init; } = 1;
    /// <summary>Half the length (north to south) of the model's box; -1 when Terrain Builder could not read the model.</summary>
    public float BBRadius { get; init; }

    /// <summary>The box's width against its length.</summary>
    public float BBHScale { get; init; } = 1;

    /// <summary>1 when the binarized model is centred on its bounding box (the usual case).</summary>
    public int AutoCenter { get; init; } = 1;
    public float XShift { get; init; }
    public float YShift { get; init; }
    public float ZShift { get; init; }

    /// <summary>0, or half the height of the model's box. It does not lift objects: those placed with it stand on the ground (measured).</summary>
    public float Height { get; init; }
    public Vector3? BoundingMin { get; init; }
    public Vector3? BoundingMax { get; init; }

    /// <summary>Middle of the model's box in the model's own frame; Terrain Builder writes -999 when it could not read the model.</summary>
    public Vector3? BoundingCenter { get; init; }

    /// <summary>Placement mode: empty = upright, <c>slopelandcontact</c> = laid on the slope.</summary>
    public string Placement { get; init; } = "";

    /// <summary>Terrain Builder's word for "laid on the slope".</summary>
    public const string OnSlope = "slopelandcontact";

    public bool FollowsSlope => Placement.Contains("slope", StringComparison.OrdinalIgnoreCase);

    /// <summary>The model as the terrain's own list spells it.</summary>
    public string ModelPath => ModelLibrary.Normalize(File);

    /// <summary>Under another name, with the hash that belongs to it.</summary>
    public ObjectTemplate Renamed(string name) => this with { Name = name, Hash = TemplateHash.Of(name) };

    /// <summary>The bounding centre, when Terrain Builder could read the model.</summary>
    public Vector3? KnownCenter => BoundingCenter is { } c && c.X > -998 && c.Y > -998 && c.Z > -998 ? c : null;
}

/// <summary>
/// A named list of object templates (Terrain Builder's .tml files). Once a terrain holds it, a library is never
/// changed, only replaced by a changed copy (<see cref="Editing.ChangeLibraries"/>), so undo can go back to it.
/// </summary>
public sealed class TemplateLibrary
{
    public required string Name { get; set; }
    public string Shape { get; set; } = "rectangle";
    public int DefaultFill { get; set; } = -16777216;
    public int DefaultOutline { get; set; } = -65536;
    public int Tex { get; set; }
    public List<ObjectTemplate> Templates { get; } = new();

    /// <summary>The .tml file the library was read from or saved to, if any; the same for all copies of it.</summary>
    public string? Path { get => Key.File; set => Key.File = value; }

    /// <summary>The same for all copies of one library, to find it again after a change.</summary>
    public Identity Key { get; private init; } = new();

    /// <summary>What stays when a library changes: that it is this one, and its file.</summary>
    public sealed class Identity { internal string? File; }

    /// <summary>A copy to change; the templates are shared, for they never change.</summary>
    public TemplateLibrary Copy(IEnumerable<ObjectTemplate>? templates = null)
    {
        var copy = new TemplateLibrary { Name = Name, Shape = Shape, DefaultFill = DefaultFill, DefaultOutline = DefaultOutline, Tex = Tex, Key = Key };
        copy.Templates.AddRange(templates ?? Templates);
        return copy;
    }

    /// <summary>What another library holds, as a changed copy of this one (its file was read again).</summary>
    public TemplateLibrary WithContentOf(TemplateLibrary other)
    {
        var copy = new TemplateLibrary { Name = other.Name, Shape = other.Shape, DefaultFill = other.DefaultFill, DefaultOutline = other.DefaultOutline, Tex = other.Tex, Key = Key };
        copy.Templates.AddRange(other.Templates);
        return copy;
    }

    /// <summary>A template by its name; Terrain Builder tells them apart by it.</summary>
    public ObjectTemplate? Find(string name) => Templates.Find(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The name itself, or with the first number behind it that is free: "wall", "wall_2".</summary>
    public string FreeName(string name)
    {
        if (Find(name) is null) return name;
        for (int i = 2; ; i++)
            if (Find($"{name}_{i}") is null) return $"{name}_{i}";
    }
}

/// <summary>Terrain Builder's template hash: the sdbm string hash of the template name, as written (checked on 458 templates).</summary>
public static class TemplateHash
{
    public static int Of(string name)
    {
        uint h = 0;
        foreach (char ch in name)
            h = ch + (h << 6) + (h << 16) - h;
        return unchecked((int)h);
    }
}
