namespace DiGii.TerrainStudio.Rendering;

/// <summary>What the 3D view trades for speed. The presets were measured on a 10 km terrain.</summary>
public sealed record GraphicsQuality
{
    /// <summary>How far the ground keeps its finest mesh, in widths of a chunk (64 height cells); each doubling halves the mesh.</summary>
    public float GroundDetail { get; init; } = 1.25f;

    /// <summary>Levels of the satellite picture left out: 0 as sharp as it is, 1 half as sharp.</summary>
    public int SatelliteSkip { get; init; }

    /// <summary>The game's grain on the ground and its textures close up; off: the plain satellite picture.</summary>
    public bool AsInGame { get; init; } = true;

    /// <summary>The ground close up is lit as rough as it is.</summary>
    public bool GroundRelief { get; init; } = true;

    /// <summary>Metres up to which buildings are drawn.</summary>
    public float ObjectDistance { get; init; } = 3000;

    /// <summary>Plants, rocks and small things are drawn up to a share of that; this multiplies it.</summary>
    public float SmallObjects { get; init; } = 1;

    /// <summary>Metres up to which the grass and other plants on the ground are drawn, if the terrain has them that far.</summary>
    public float PlantDistance { get; init; } = 65;

    /// <summary>Radius on the screen, in pixels, from which a model is drawn at its finest.</summary>
    public float ModelDetail { get; init; } = 200;

    /// <summary>Metres up to which there are shadows; 0 for none.</summary>
    public float ShadowDistance { get; init; } = 300;

    /// <summary>Longest side of a model's texture.</summary>
    public int ModelTexture { get; init; } = 1024;

    /// <summary>Samples a pixel: 1, 2, 4 or 8.</summary>
    public int Antialiasing { get; init; } = 4;

    public static GraphicsQuality Low { get; } = new() { GroundDetail = 1, SatelliteSkip = 1, AsInGame = false, GroundRelief = false, ObjectDistance = 1500, SmallObjects = 0.7f, PlantDistance = 40, ShadowDistance = 0, ModelDetail = 400, ModelTexture = 512, Antialiasing = 1 };
    public static GraphicsQuality Medium { get; } = new();
    public static GraphicsQuality High { get; } = new() { GroundDetail = 3, ObjectDistance = 6000, SmallObjects = 1.25f, PlantDistance = 100, ShadowDistance = 800, ModelDetail = 120, ModelTexture = 2048 };
    public static GraphicsQuality Highest { get; } = new() { GroundDetail = 8, ObjectDistance = 12_000, SmallObjects = 1.6f, PlantDistance = 150, ShadowDistance = 1500, ModelDetail = 60, ModelTexture = 4096, Antialiasing = 8 };

    /// <summary>What a frame needs of it. The textures and the antialiasing are set where these are made.</summary>
    public void Apply(ViewSettings view) =>
        (view.GroundDetail, view.AsInGame, view.GroundRelief, view.ObjectDrawDistance, view.SmallObjects, view.ModelDetail, view.PlantDistance, view.ShadowDistance) = (GroundDetail, AsInGame, GroundRelief, ObjectDistance, SmallObjects, ModelDetail, PlantDistance, ShadowDistance);
}
