namespace DiGii.TerrainStudio.App.Services;

/// <summary>How a satellite picture is made from the ground; kept between starts.</summary>
public sealed class SatelliteSettings
{
    public static SatelliteSettings First { get; } = new();

    /// <summary>In percent.</summary>
    public float Variation { get; set; } = 60;
    public float Light { get; set; } = 60;
    public bool Roads { get; set; } = true;

    /// <summary>As #RRGGBB.</summary>
    public string Shallow { get; set; } = "#345C5C";
    public string Deep { get; set; } = "#1A2B3A";

    /// <summary>The depth in metres from which the sea has its deep colour.</summary>
    public float DeepFrom { get; set; } = 18;

    /// <summary>Surfaces whose colour in the picture was set by hand, by name.</summary>
    public Dictionary<string, string> Surfaces { get; set; } = new();

    public void Clamp()
    {
        Variation = Limit(Variation, 0, 100, First.Variation);
        Light = Limit(Light, 0, 100, First.Light);
        DeepFrom = Limit(DeepFrom, 0.5f, 500, First.DeepFrom);
        if (Read(Shallow) is null) Shallow = First.Shallow;
        if (Read(Deep) is null) Deep = First.Deep;
        Surfaces ??= new();
        foreach (var bad in Surfaces.Where(s => Read(s.Value) is null).ToList()) Surfaces.Remove(bad.Key);
    }

    internal static float Limit(float v, float least, float most, float otherwise) => float.IsFinite(v) ? Math.Clamp(v, least, most) : otherwise;

    /// <summary>The colour of "#345C5C", 0 to 255; null when it is none.</summary>
    public static System.Numerics.Vector3? Read(string? text) =>
        text?.Trim().TrimStart('#') is { Length: 6 } t && int.TryParse(t, System.Globalization.NumberStyles.HexNumber, null, out int v) ? new(v >> 16, v >> 8 & 255, v & 255) : null;

    public static string Text(System.Numerics.Vector3 c) => $"#{(int)Math.Round(c.X):X2}{(int)Math.Round(c.Y):X2}{(int)Math.Round(c.Z):X2}";
}
