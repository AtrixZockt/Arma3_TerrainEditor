namespace DiGii.TerrainStudio.World;

/// <summary>
/// What a ground material of the terrain's own was made from, so it can be changed later: the pictures and how they were treated.
/// The project keeps it; the game gets the finished files only.
/// </summary>
/// <param name="Picture">The game path of the finished ground picture, as <see cref="PlantSettings.Key"/> has it.</param>
/// <param name="Folder">Where the pictures lie. In the project file a folder beside the project is kept without the way there.</param>
public sealed record GroundMaterial(string Picture, string Folder, string Colour, string? Relief = null, string? Height = null)
{
    /// <summary>1 leaves the colours as they are.</summary>
    public float Brightness { get; init; } = 1;
    public float Colourfulness { get; init; } = 1;

    /// <summary>How strong the relief is; 1 as in its picture.</summary>
    public float Strength { get; init; } = 1;

    /// <summary>The green of the relief means down (DirectX) or up (OpenGL); null when it was told from the picture.</summary>
    public bool? Down { get; init; }

    /// <summary>How often the picture lies side by side in the finished one: 1, 2 or 4.</summary>
    public int Copies { get; init; } = 1;

    /// <summary>Large lighter and darker patches are evened out, so it repeats less visibly.</summary>
    public bool Even { get; init; }
}
