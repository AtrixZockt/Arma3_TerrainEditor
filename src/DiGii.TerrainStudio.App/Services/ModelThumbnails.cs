using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Images;
using DiGii.TerrainStudio.Formats.Models;
using DiGii.TerrainStudio.Formats.Prefabs;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Rendering;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>
/// Pictures of models for the asset browser and the inspector. They are made on one background thread with a
/// graphics device of its own and kept as PNG files in the cache folder, keyed by the P3D file's path, size and
/// time, so each model is rendered once. Asking again for the same list costs nothing. The full path of a prefab
/// file works as well: its picture shows the whole group.
/// </summary>
public sealed class ModelThumbnails : IDisposable
{
    /// <summary>Pixels per side of the files; tiles get them halved, the inspector's preview whole.</summary>
    public const int Size = 256;
    private const int TileSize = 128;

    private readonly string folder;
    private readonly object sync = new();
    private readonly LinkedList<string> queue = new();
    private readonly HashSet<string> queued = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> urgent = new(StringComparer.OrdinalIgnoreCase); // of those queued: asked for by RequestFirst
    private readonly HashSet<string> partial = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Bitmap?> done = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> files = new(StringComparer.OrdinalIgnoreCase);
    private readonly Thread worker;
    private ProjectDrive? drive;
    private ThumbnailRenderer? renderer;
    private string? rendererRoot;
    private bool stopping, unavailable;
    private volatile bool paused;

    private readonly Func<ProjectDrive, IModelAssets> assetsFor;

    /// <param name="cacheFolder">Where the PNG files are kept.</param>
    /// <param name="assets">Reads the models of a project drive; the P3D reader unless a test gives its own.</param>
    public ModelThumbnails(string cacheFolder, Func<ProjectDrive, IModelAssets>? assets = null)
    {
        folder = cacheFolder;
        assetsFor = assets ?? (d => new ModelAssetReader(d));
        worker = new Thread(Work) { IsBackground = true, Name = "Thumbnails", Priority = ThreadPriority.BelowNormal };
        worker.Start();
    }

    /// <summary>A picture arrived (or a model turned out to have none: null). Raised on the UI thread.</summary>
    public event Action<string, Bitmap?>? Ready;

    /// <summary>Thumbnails could not be made at all (no graphics device); raised once, on the UI thread.</summary>
    public event Action<string>? Unavailable;

    /// <summary>Models rendered (not taken from the cache) since the start, for the tests and the console.</summary>
    public int Rendered { get; private set; }

    /// <summary>
    /// Holds the work back while the 3D view is still loading the models in view, so both do not read the
    /// project drive at once (on a hard disk that makes both slow).
    /// </summary>
    public bool Paused
    {
        get => paused;
        set
        {
            paused = value;
            if (!value) lock (sync) Monitor.PulseAll(sync);
        }
    }

    /// <summary>The picture of a model if it was made already; false while it is still to come.</summary>
    public bool TryGet(string modelPath, out Bitmap? bitmap)
    {
        lock (sync) return done.TryGetValue(modelPath, out bitmap);
    }

    /// <summary>The picture in its full size, for the inspector; null until it has been made.</summary>
    public Bitmap? Large(string modelPath)
    {
        string? png;
        lock (sync) if (!files.TryGetValue(modelPath, out png)) return null;
        try { return new Bitmap(png); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    /// <summary>
    /// Asks for the pictures of these models, in this order. Replaces what was asked for before but not made yet
    /// (the list on screen changed), but not what <see cref="RequestFirst"/> asked for.
    /// </summary>
    public void Request(IEnumerable<string> modelPaths, ProjectDrive? projectDrive)
    {
        lock (sync)
        {
            var kept = projectDrive?.Root == drive?.Root ? queue.Where(urgent.Contains).ToList() : [];
            queue.Clear();
            queued.Clear();
            urgent.Clear();
            drive = projectDrive;
            if (projectDrive is null) return;
            foreach (var p in kept) { queue.AddLast(p); queued.Add(p); urgent.Add(p); }
            foreach (var p in modelPaths)
                if (!done.ContainsKey(p) && queued.Add(p)) queue.AddLast(p);
            Monitor.PulseAll(sync);
        }
    }

    /// <summary>Asks for one picture before all others (the inspector's), keeping the rest of the list.</summary>
    public void RequestFirst(string modelPath, ProjectDrive? projectDrive)
    {
        lock (sync)
        {
            if (projectDrive is null || done.ContainsKey(modelPath)) return;
            drive = projectDrive;
            if (queued.Contains(modelPath)) queue.Remove(modelPath);
            queued.Add(modelPath);
            urgent.Add(modelPath);
            queue.AddFirst(modelPath);
            Monitor.PulseAll(sync);
        }
    }

    /// <summary>Waits until everything asked for has been made (tests and the command line).</summary>
    public bool WaitIdle(TimeSpan timeout)
    {
        var end = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < end)
        {
            lock (sync)
                if (queue.Count == 0 && !busy) return true;
            Thread.Sleep(20);
        }
        return false;
    }

    private bool busy;

    private void Work()
    {
        while (true)
        {
            string path;
            ProjectDrive current;
            lock (sync)
            {
                while (!stopping && (queue.Count == 0 || paused || unavailable))
                    Monitor.Wait(sync, 500);
                if (stopping) break;
                path = queue.First!.Value;
                queue.RemoveFirst();
                queued.Remove(path);
                urgent.Remove(path);
                current = drive!;
                busy = true;
            }

            Bitmap? bitmap = null;
            try
            {
                bitmap = Make(path, current);
            }
            catch (ThumbnailDeviceException e)
            {
                lock (sync) unavailable = true;
                Dispatcher.UIThread.Post(() => Unavailable?.Invoke(e.Message));
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                bitmap = null; // unreadable model: the tile keeps its placeholder
            }
            lock (sync)
            {
                done[path] = bitmap;
                busy = false;
            }
            Dispatcher.UIThread.Post(() => Ready?.Invoke(path, bitmap));
        }
        renderer?.Dispose(); // the device belongs to this thread
    }

    private Bitmap? Make(string path, ProjectDrive current)
    {
        var file = new FileInfo(PrefabFile.Is(path) ? path : current.Resolve(path));
        if (!file.Exists) return null;
        var key = Key($"{path.ToLowerInvariant()}|{file.Length}|{file.LastWriteTimeUtc.Ticks}|{(PrefabFile.Is(path) ? ThumbnailRenderer.GroupVersion : ThumbnailRenderer.Version)}|{Size}");
        var png = Path.Combine(folder, key + ".png");
        var none = Path.Combine(folder, key + ".none");
        if (File.Exists(none)) return null;
        if (!File.Exists(png))
        {
            var r = Renderer(current);
            var pixels = PrefabFile.Is(path) ? RenderPrefab(r, path, current) : r.Render(path);
            Directory.CreateDirectory(folder);
            Rendered++;
            if (r.IsPartial)
            {
                // Good for now, but the missing models may come: not taken from the cache next time.
                png = Path.Combine(folder, key + ".part.png");
                lock (sync) partial.Add(path);
            }
            if (pixels is null)
            {
                if (!r.IsPartial) File.WriteAllBytes(none, []);
                return null;
            }
            var tmp = png + ".tmp";
            PngWriter.WriteBgra(tmp, pixels, Size, Size, keepAlpha: true);
            File.Move(tmp, png, overwrite: true);
        }
        lock (sync) files[path] = png;
        using var stream = File.OpenRead(png);
        return Bitmap.DecodeToWidth(stream, TileSize);
    }

    private static byte[]? RenderPrefab(ThumbnailRenderer r, string file, ProjectDrive current)
    {
        var prefab = PrefabFile.Read(file);
        var models = new Dictionary<string, ModelInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var i in prefab.Items)
        {
            if (models.ContainsKey(i.Model)) continue;
            var info = new ModelInfo(i.Model);
            ModelBoundsReader.Read(info, current); // for its zero point
            models.Add(i.Model, info);
        }
        var transforms = prefab.PlaceFlat(prefab.Items.Select(i => models[i.Model].Center ?? Vector3.Zero).ToList());
        return r.Render(prefab.Items.Select((i, k) => (i.Model, transforms[k])).ToList());
    }

    /// <summary>Forgets the picture of a prefab whose file was written anew or deleted.</summary>
    public void Forget(string path)
    {
        lock (sync)
        {
            done.Remove(path);
            files.Remove(path);
        }
    }

    /// <summary>Files came to the project drive: pictures in which something was missing are made anew when asked for.</summary>
    public void ForgetPartial()
    {
        lock (sync)
        {
            foreach (var path in partial)
            {
                done.Remove(path);
                files.Remove(path);
            }
            partial.Clear();
        }
    }

    private ThumbnailRenderer Renderer(ProjectDrive current)
    {
        if (renderer is not null && string.Equals(rendererRoot, current.Root, StringComparison.OrdinalIgnoreCase))
            return renderer;
        renderer?.Dispose();
        renderer = null;
        GpuDevice gpu;
        try { gpu = GpuDevice.Create(); }
        catch (Exception e) { throw new ThumbnailDeviceException(Tr($"Model thumbnails are off: no Direct3D 11 device ({e.Message}).")); }
        renderer = new ThumbnailRenderer(gpu, assetsFor(current), Size, ownsDevice: true);
        rendererRoot = current.Root;
        return renderer;
    }

    private static string Key(string text) => Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(text)));

    public void Dispose()
    {
        lock (sync)
        {
            stopping = true;
            Monitor.PulseAll(sync);
        }
        worker.Join(TimeSpan.FromSeconds(5));
    }

    private sealed class ThumbnailDeviceException(string message) : Exception(message);
}
