using DiGii.TerrainStudio.Objects;

namespace DiGii.TerrainStudio.Formats.Models;

/// <summary>
/// Reads the faces of models in the background, for placing things on them. Asked for a model it does not have yet it starts
/// to read it and says so; <see cref="Arrived"/> tells when to ask again. Two files at a time, to be kind to hard disks.
/// </summary>
public sealed class SurfaceReader(ProjectDrive drive)
{
    /// <summary>All are forgotten beyond this many faces (about 500 MB) and read again when needed.</summary>
    private const int MostFaces = 10_000_000;

    private readonly ModelAssetReader reader = new(drive);
    private readonly object gate = new();
    private readonly Dictionary<string, ModelSurface?> known = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> waiting = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim two = new(2);
    private long faces;

    /// <summary>A model asked for was read; comes on another thread.</summary>
    public event Action? Arrived;

    /// <summary>The faces of a model; null for one whose file is not there or cannot be read.</summary>
    /// <param name="ready">False while the model is still being read.</param>
    public ModelSurface? Get(ModelInfo model, out bool ready)
    {
        lock (gate)
        {
            ready = known.TryGetValue(model.Path, out var s);
            if (ready || !waiting.Add(model.Path)) return s;
        }
        _ = Task.Run(async () =>
        {
            await two.WaitAsync();
            ModelSurface? read = null;
            try { read = new ModelSurface(reader.LoadMesh(model.Path)); }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { }
            finally { two.Release(); }
            lock (gate)
            {
                if (faces > MostFaces) { known.Clear(); faces = 0; }
                known[model.Path] = read;
                faces += read?.Faces ?? 0;
                waiting.Remove(model.Path);
                Monitor.PulseAll(gate);
            }
            Arrived?.Invoke();
        });
        return null;
    }

    /// <summary>Waits until all that was asked for is read, but not longer than <paramref name="most"/>.</summary>
    public bool Wait(TimeSpan most)
    {
        var until = DateTime.UtcNow + most;
        lock (gate)
        {
            while (waiting.Count > 0)
            {
                var left = until - DateTime.UtcNow;
                if (left <= TimeSpan.Zero || !Monitor.Wait(gate, left)) return waiting.Count == 0;
            }
            return true;
        }
    }

    /// <summary>Files came to the project drive: what was not there is looked for again.</summary>
    public void ForgetMissing()
    {
        lock (gate)
            foreach (var path in known.Where(k => k.Value is null).Select(k => k.Key).ToList()) known.Remove(path);
    }
}
