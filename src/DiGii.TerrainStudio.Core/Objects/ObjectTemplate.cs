using System.Numerics;

namespace DiGii.TerrainStudio.Objects;

/// <summary>One object template of a template library, with every field Terrain Builder's .tml keeps.</summary>
public sealed record ObjectTemplate
{
    public required string Name { get; init; }

    /// <summary>Model path on the project drive, e.g. <c>a3\plants_f\tree\t_pinuss2s_f.p3d</c>.</summary>
    public required string File { get; init; }

    /// <summary>When the template was made, as Terrain Builder writes it (C <c>ctime</c> format).</summary>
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
    public float BBRadius { get; init; }
    public float BBHScale { get; init; } = 1;

    /// <summary>1 when the binarized model is centred on its bounding box (the usual case).</summary>
    public int AutoCenter { get; init; } = 1;
    public float XShift { get; init; }
    public float YShift { get; init; }
    public float ZShift { get; init; }
    public float Height { get; init; }
    public Vector3? BoundingMin { get; init; }
    public Vector3? BoundingMax { get; init; }

    /// <summary>Middle of the model's box in the model's own frame; Terrain Builder writes -999 when it could not read the model.</summary>
    public Vector3? BoundingCenter { get; init; }

    /// <summary>Placement mode: empty = upright, <c>slopelandcontact</c> = laid on the slope.</summary>
    public string Placement { get; init; } = "";

    /// <summary>The bounding centre, when Terrain Builder could read the model.</summary>
    public Vector3? KnownCenter => BoundingCenter is { } c && c.X > -998 && c.Y > -998 && c.Z > -998 ? c : null;
}

/// <summary>A named list of object templates (Terrain Builder's .tml files).</summary>
public sealed class TemplateLibrary
{
    public required string Name { get; set; }
    public string Shape { get; set; } = "rectangle";
    public int DefaultFill { get; set; } = -16777216;
    public int DefaultOutline { get; set; } = -65536;
    public int Tex { get; set; }
    public List<ObjectTemplate> Templates { get; } = new();

    /// <summary>The file the library was read from, if any.</summary>
    public string? Path { get; set; }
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
