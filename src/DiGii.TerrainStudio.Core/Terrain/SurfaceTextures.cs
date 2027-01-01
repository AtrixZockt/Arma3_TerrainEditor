using System.Numerics;

namespace DiGii.TerrainStudio.Terrain;

/// <summary>The pictures of the surfaces for the 3D view, all of one size (BC1), in the order of the mask's surfaces.</summary>
/// <param name="Data">Mip levels, largest first; null for a surface whose picture was not found.</param>
/// <param name="Mean">Its colour from far away.</param>
public sealed record SurfaceTextures(int Size, int MipLevels, IReadOnlyList<byte[][]?> Data, IReadOnlyList<Vector3> Mean, IReadOnlyList<string> Problems)
{
    /// <summary>The reliefs that belong to them; null when there are none.</summary>
    public SurfaceReliefs? Reliefs { get; init; }
}

/// <summary>
/// The reliefs of the surfaces, all of one size (BC3), as the game keeps them: how far the ground leans to the left in the alpha channel, and
/// down the picture in green, both 0.5 where it is level.
/// </summary>
/// <param name="Data">Mip levels, largest first; null for a surface without one.</param>
public sealed record SurfaceReliefs(int Size, int MipLevels, IReadOnlyList<byte[][]?> Data);
