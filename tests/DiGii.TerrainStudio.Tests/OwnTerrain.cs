namespace DiGii.TerrainStudio.Tests;

/// <summary>Files of a real terrain some tests check against; those are skipped on machines without it.</summary>
internal static class OwnTerrain
{
    /// <summary>A file the terrain's generator wrote for Terrain Builder, in the owner's documents.</summary>
    public static string Export(string file) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "GameRealisticMap", "Arma3", "TerrainBuilder", "Meravos", file);
}
