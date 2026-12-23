namespace DiGii.TerrainStudio.Terrain;

/// <summary>A name on the terrain's map, from <c>class Names</c> of its config (metres from the terrain's corner, X east, Z north).</summary>
/// <param name="Type">Arma's location type: NameCityCapital, NameCity, NameVillage, NameLocal, NameMarine, Airport, Hill, ...</param>
public sealed record PlaceName(string Name, string Type, float X, float Z);
