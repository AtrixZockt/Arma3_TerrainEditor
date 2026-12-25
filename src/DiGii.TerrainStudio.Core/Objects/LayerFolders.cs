namespace DiGii.TerrainStudio.Objects;

/// <summary>
/// The folders object layers are listed in. A layer nobody put anywhere stands by the first word of its name
/// (City_chora, City_kalamia), once two share it or a folder of that name is there.
/// </summary>
public static class LayerFolders
{
    /// <summary>The folder of each layer, "" for none; written the same for all layers of a folder.</summary>
    /// <param name="folders">Folders that are there even without a layer.</param>
    public static string[] Of(IReadOnlyList<ObjectLayer> layers, IEnumerable<string>? folders = null)
    {
        var written = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in layers)
            if (l.Folder is { Length: > 0 } f) written.TryAdd(f, f);
        foreach (var f in folders ?? []) written.TryAdd(f, f);
        foreach (var g in layers.Where(l => l.Folder is null).Select(l => FirstWord(l.Name)).Where(w => w.Length > 0).GroupBy(w => w, StringComparer.OrdinalIgnoreCase))
            if (g.Count() > 1) written.TryAdd(g.Key, g.First());
        return layers.Select(l => written.GetValueOrDefault(l.Folder ?? FirstWord(l.Name), "")).ToArray();
    }

    /// <summary>What a layer is called inside its folder: chora_001 for City_chora_001 in City.</summary>
    public static string NameIn(string folder, string name) =>
        folder.Length > 0 && name.Length > folder.Length + 1 && name[folder.Length] == '_' && name.StartsWith(folder, StringComparison.OrdinalIgnoreCase) ? name[(folder.Length + 1)..] : name;

    private static string FirstWord(string name) => name.IndexOf('_') is > 0 and var i ? name[..i] : "";
}
