namespace DiGii.TerrainStudio.Formats;

/// <summary>
/// Resolves game paths (<c>a3\plants_f\...\x.p3d</c>, <c>z\arm\addons\...</c>) to files on the
/// project drive (normally P:\), where Arma 3 Tools and Mikero's tools expect them.
/// </summary>
public sealed class ProjectDrive
{
    public ProjectDrive(string root)
    {
        Root = root.EndsWith('\\') || root.EndsWith('/') ? root : root + "\\";
    }

    public static ProjectDrive Default => new("P:\\");

    public string Root { get; }

    public bool IsAvailable => Directory.Exists(Root);

    public string Resolve(string gamePath) => Path.Combine(Root, gamePath.Replace('/', '\\').TrimStart('\\'));

    public bool Exists(string gamePath) => File.Exists(Resolve(gamePath));

    /// <summary>
    /// The game path of a file on the drive, or null if it is not under <see cref="Root"/>.
    /// Also accepts the same folder reached through another route (e.g. E:\PDrive mapped as P:).
    /// </summary>
    public string? ToGamePath(string filePath)
    {
        var full = Path.GetFullPath(filePath);
        var root = Path.GetFullPath(Root);
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full[root.Length..] : null;
    }
}
