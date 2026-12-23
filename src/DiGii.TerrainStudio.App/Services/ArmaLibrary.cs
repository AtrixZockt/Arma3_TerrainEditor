using DiGii.TerrainStudio.Formats.Arma;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>What there is of Arma 3 on this computer: the game with its DLCs, the downloaded mods, the profiles. Everything is only read.</summary>
/// <param name="documents">The folder with the profiles; the user's documents unless a test says otherwise.</param>
/// <param name="libraries">The folders Steam keeps games in; found by themselves unless a test says otherwise.</param>
/// <param name="cacheFolder">Where what was read of the addons is kept.</param>
public sealed class ArmaLibrary(string? documents = null, IReadOnlyList<string>? libraries = null, string? cacheFolder = null)
{
    private IReadOnlyList<string> Libraries => libraries ?? ArmaFolders.SteamLibraries();

    public bool HasGame => ArmaFolders.Game(Libraries) is not null;

    public IReadOnlyList<ArmaProfile> Profiles() => ArmaFolders.Profiles(documents);

    public IReadOnlyList<(ulong Id, string Folder)> WorkshopItems() => ArmaFolders.WorkshopItems(Libraries).ToList();

    /// <summary>The mods and creator DLCs the game can be started with.</summary>
    public Task<IReadOnlyList<ArmaMod>> InstalledAsync() => Task.Run(() => GameClasses.Installed(ArmaFolders.Game(Libraries), WorkshopItems()));

    /// <summary>
    /// The addons as they are now, in the background: mods may have come since the last time. Only the first time takes some
    /// seconds; after that nothing but what changed is read.
    /// </summary>
    public Task<GameClasses> LoadAsync(IProgress<double>? progress = null, CancellationToken stop = default) => Task.Run(() =>
    {
        var from = Libraries;
        return GameClasses.Load(ArmaFolders.Game(from), ArmaFolders.WorkshopItems(from), cacheFolder is null ? null : Path.Combine(cacheFolder, "game-classes.bin"), progress, stop);
    }, stop);
}
