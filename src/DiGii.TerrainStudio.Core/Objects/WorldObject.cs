using System.Numerics;

namespace DiGii.TerrainStudio.Objects;

/// <summary>
/// One placed object, stored exactly as the WRP stores it so a round trip loses nothing.
/// <see cref="Transform"/> uses System.Numerics row vectors in Arma world axes
/// (X east, Y up, Z north); M41..M43 is the position of the model's origin,
/// which for binarized models is the centre of its bounding box.
/// </summary>
public struct WorldObject
{
    public int Id;
    public int ModelIndex;
    public Matrix4x4 Transform;

    /// <summary>Index into the terrain's <c>Layers</c>.</summary>
    public int Layer;

    /// <summary>
    /// Deleted in the editor. The object stays in the list so undo can bring it back and every other object
    /// keeps its index; deleted objects are not drawn, picked, counted or saved.
    /// </summary>
    public bool Deleted;

    /// <summary>
    /// The zone or line that placed the object and replaces it when it is filled or set again; 0 for none. Moving an object by
    /// hand takes it out of its zone, so it stays where it was put.
    /// </summary>
    public int Zone;

    /// <summary>The placed prefab the object belongs to (<see cref="Prefabs.PlacedPrefab"/>) and which part of it it is; 0 for none.</summary>
    public int Group, Part;

    public WorldObject(int id, int modelIndex, Matrix4x4 transform, int layer = 0)
    {
        Id = id;
        ModelIndex = modelIndex;
        Transform = transform;
        Layer = layer;
    }

    public readonly Vector3 Position => new(Transform.M41, Transform.M42, Transform.M43);
}
