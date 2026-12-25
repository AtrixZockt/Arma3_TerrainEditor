namespace DiGii.TerrainStudio.Objects;

/// <summary>A named group of objects, as Terrain Builder's object layers (.tv4l).</summary>
public sealed class ObjectLayer
{
    public ObjectLayer(string name)
    {
        Name = name;
    }

    public string Name { get; set; }

    /// <summary>Hidden layers are not drawn; their objects still go into the WRP.</summary>
    public bool Visible { get; set; } = true;

    /// <summary>Locked layers cannot be edited.</summary>
    public bool Locked { get; set; }

    /// <summary>Terrain Builder's layer priority, kept for writing layers back.</summary>
    public int Priority { get; set; }

    /// <summary>The folder it is listed in, "" for none; null as long as nobody chose, see <see cref="LayerFolders"/>.</summary>
    public string? Folder { get; set; }

    public ObjectLayer Copy() => (ObjectLayer)MemberwiseClone();

    /// <summary>The layer every terrain has, as in Terrain Builder.</summary>
    public const string DefaultName = "default";

    public override string ToString() => Name;
}
