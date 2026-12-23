using System.Numerics;

namespace DiGii.TerrainStudio.Terrain;

/// <summary>The pictures of the surfaces for the 3D view, all of one size (BC1), in the order of the mask's surfaces.</summary>
/// <param name="Data">Mip levels, largest first; null for a surface whose picture was not found.</param>
/// <param name="Mean">Its colour from far away.</param>
public sealed record SurfaceTextures(int Size, int MipLevels, IReadOnlyList<byte[][]?> Data, IReadOnlyList<Vector3> Mean, IReadOnlyList<string> Problems);
