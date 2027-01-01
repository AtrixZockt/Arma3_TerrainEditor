using DiGii.TerrainStudio.Rendering;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>How the views trade looks for speed: a preset, and what was changed of it.</summary>
public sealed class GraphicsSettings
{
    public const string Usual = "Medium";

    /// <summary>The presets, from the fastest to the finest.</summary>
    public static IReadOnlyList<(string Name, GraphicsQuality Quality)> Presets { get; } =
        [("Low", GraphicsQuality.Low), (Usual, GraphicsQuality.Medium), ("High", GraphicsQuality.High)];

    /// <summary>The preset chosen last.</summary>
    public string Preset { get; set; } = Usual;

    public GraphicsQuality Quality { get; set; } = GraphicsQuality.Medium;

    /// <summary>What the preset says, which the arrows go back to.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public GraphicsQuality FromPreset => Presets.FirstOrDefault(p => p.Name == Preset, Presets[1]).Quality;

    public static readonly int[] TextureSizes = [512, 1024, 2048, 4096];
    public static readonly int[] Samples = [1, 2, 4, 8];

    public void Clamp()
    {
        if (Presets.All(p => p.Name != Preset)) Preset = Usual;
        var q = Quality ?? FromPreset;
        static float In(float v, float least, float most, float otherwise) => float.IsFinite(v) ? Math.Clamp(v, least, most) : otherwise;
        Quality = q with
        {
            GroundDetail = In(q.GroundDetail, 0.5f, 6, 1.25f), SatelliteSkip = Math.Clamp(q.SatelliteSkip, 0, 2),
            ObjectDistance = In(q.ObjectDistance, 200, 12_000, 3000), SmallObjects = In(q.SmallObjects, 0.1f, 2, 1), PlantDistance = In(q.PlantDistance, 0, 250, 65), ShadowDistance = In(q.ShadowDistance, 0, 2000, 300), ModelDetail = In(q.ModelDetail, 50, 1000, 200),
            ModelTexture = TextureSizes.Contains(q.ModelTexture) ? q.ModelTexture : 1024, Antialiasing = Samples.Contains(q.Antialiasing) ? q.Antialiasing : 4,
        };
    }
}

/// <summary>How the camera of the scene flies and looks; that it keeps its height is <see cref="AppSettings.KeepCameraHeight"/>.</summary>
public sealed class CameraSettings
{
    public const float UsualField = 60;

    /// <summary>Per cent of the usual speed.</summary>
    public float Speed { get; set; } = 100;

    /// <summary>Slow among houses, fast high above the island; off: always the same.</summary>
    public bool SlowNearGround { get; set; } = true;

    /// <summary>How far a movement of the mouse turns the camera, in per cent of the usual.</summary>
    public float MouseSpeed { get; set; } = 100;

    /// <summary>Moving the mouse up looks down.</summary>
    public bool SwapUpDown { get; set; }

    /// <summary>Degrees from the top to the bottom of the picture.</summary>
    public float FieldOfView { get; set; } = UsualField;

    public void Clamp()
    {
        static float In(float v, float least, float most, float otherwise) => float.IsFinite(v) ? Math.Clamp(v, least, most) : otherwise;
        Speed = In(Speed, 10, 500, 100);
        MouseSpeed = In(MouseSpeed, 10, 400, 100);
        FieldOfView = In(FieldOfView, 30, 100, UsualField);
    }
}
