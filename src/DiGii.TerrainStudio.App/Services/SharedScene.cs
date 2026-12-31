using System.Diagnostics;
using System.Numerics;
using Avalonia.Threading;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats.Models;
using DiGii.TerrainStudio.Rendering;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>The two ways to look at the terrain.</summary>
public enum ViewKind { Scene, Map }

/// <summary>
/// The open terrain on the graphics card, and the cameras that look at it. The scene and the map share it, so there is one copy
/// of the terrain, and a view hidden behind the other's tab finds everything as it left it. The device is made by the first view
/// that is shown. All of it is used on the UI thread; only a new terrain is put on the card in the background.
/// </summary>
public sealed class SharedScene
{
    private readonly EditorSession session;
    private Dictionary<int, float> lit = []; // the selection, and weaker what was found
    private int framePosted, reportedModels = -1;

    public SharedScene(EditorSession session)
    {
        this.session = session;
        SceneCamera = new Camera();
        MapCamera = new Camera();
        MapCamera.LookDown(0, 0, 1000);
        session.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(EditorSession.Terrain)) OnTerrainChanged(); };
        session.SelectionChanged += UpdateHighlight;
        session.FoundChanged += UpdateHighlight;
        session.ObjectsChanged += OnObjectsChanged;
        session.SurfacesLoaded += () => { GiveSurfaces(); _ = session.ReadPlantsAsync(); };
        session.PlantsChanged += GivePlants;
        session.SatelliteChanged += GiveSatellite;
        session.PicturePainted += (parts, area) =>
        {
            Scene?.UpdateSatellite(parts);
            Scene?.UpdateMask(area);
            Changed?.Invoke();
        };
        session.GraphicsChanged += OnGraphicsChanged;
        session.ModelsArrived += () => { Scene?.Objects.Models.Retry(); Scene?.Plants.Models.Retry(); Changed?.Invoke(); };
    }

    public GpuDevice? Gpu { get; private set; }
    public SceneRenderer? Renderer { get; private set; }

    /// <summary>The terrain on the graphics card; null while there is none, or no graphics card to put it on.</summary>
    public TerrainScene? Scene { get; private set; }

    public Camera SceneCamera { get; }
    public Camera MapCamera { get; }

    /// <summary>The map shows the whole terrain and keeps doing so when its size changes, until it is moved or zoomed.</summary>
    public bool MapShowsAll { get; set; } = true;

    /// <summary>What the map draws, beside <see cref="EditorSession.View"/> of the scene.</summary>
    public ViewSettings MapView { get; } = new() { SunDirection = ViewSettings.MapSun, SkyColor = new Vector3(0.12f, 0.12f, 0.12f) };

    /// <summary>The views have to draw again: the terrain, a model or a camera is another one now.</summary>
    public event Action? Changed;

    /// <summary>The camera of the scene moved or turned; the map shows where it is.</summary>
    public event Action? SceneCameraMoved;
    internal void RaiseSceneCameraMoved() => SceneCameraMoved?.Invoke();

    /// <summary>A mouse button is down in a view: something may be half done.</summary>
    public bool MouseHeld { get; internal set; }

    // ---- Which view is in front ----

    private readonly List<ViewKind> shown = [];

    /// <summary>The view used last. Keys pressed in a panel go to it, and the status bar explains its mouse.</summary>
    public ViewKind Used
    {
        get;
        private set
        {
            if (field == value) return;
            field = value;
            UsedChanged?.Invoke();
        }
    }

    public event Action? UsedChanged;

    /// <summary>Asks for a view to come to the front; with true it also gets the keyboard if it is beside the other one.</summary>
    public event Action<ViewKind, bool>? ViewRequested;

    /// <summary>The view asked for last: it takes the keyboard when it appears.</summary>
    internal ViewKind? Coming { get; set; }

    public void ShowView(ViewKind kind, bool keyboard = true)
    {
        Coming = kind;
        ViewRequested?.Invoke(kind, keyboard);
    }

    private long switchedAt;

    /// <summary>The key that switches is still down, and repeats itself in the view it switched to.</summary>
    internal bool SwitchHeld
    {
        get => field && Stopwatch.GetElapsedTime(switchedAt).TotalSeconds < 1.2; // letting go of it may have gone unheard
        set
        {
            field = value;
            switchedAt = Stopwatch.GetTimestamp();
        }
    }

    internal void Use(ViewKind kind) => Used = kind;

    internal void Attached(ViewKind kind)
    {
        shown.Add(kind);
        Used = kind;
    }

    internal void Detached(ViewKind kind)
    {
        shown.Remove(kind);
        if (Used == kind && shown.Count > 0) Used = shown[^1];
    }

    /// <summary>Puts the camera of the scene where it stood when the view was saved, and brings the scene to the front.</summary>
    public void LookFrom(World.SavedView view)
    {
        if (session.Terrain is not { } t) return;
        SceneCamera.Position = new(view.X, MathF.Max(view.Y, t.World.Heights.Sample(view.X, view.Z) + 1), view.Z); // the ground may be higher now
        (SceneCamera.Yaw, SceneCamera.Pitch) = (view.Yaw, view.Pitch);
        SceneCamera.ClampPitch();
        SceneCameraMoved?.Invoke();
        Changed?.Invoke();
        ShowView(ViewKind.Scene);
    }

    /// <summary>Points the camera of the scene at a place picked on the map: from the side it looks from now, near enough to see houses.</summary>
    public void LookAtInScene(Vector3 place)
    {
        SceneCamera.LookAt(place, SceneCamera.Yaw, Math.Clamp(SceneCamera.Pitch, -0.9f, -0.4f), 120);
        if (session.Terrain is { } t)
        {
            var p = SceneCamera.Position;
            SceneCamera.Position = p with { Y = MathF.Max(p.Y, t.World.Heights.Sample(p.X, p.Z) + 3) };
        }
        SceneCameraMoved?.Invoke();
        Changed?.Invoke();
        ShowView(ViewKind.Scene, keyboard: false);
    }

    // ---- The terrain on the graphics card ----

    /// <summary>Makes the device on the adapter that shows the window. The first view does it, the others find it here.</summary>
    internal void Start(long? adapter)
    {
        if (Gpu is not null) return;
        var gpu = GpuDevice.Create(adapter);
        try { Renderer = new SceneRenderer(gpu); }
        catch { gpu.Dispose(); throw; }
        Gpu = gpu;
        session.GpuText = $"{gpu.AdapterName}, Direct3D {FeatureText(gpu.FeatureLevel)}";
        session.Info(Tr("Graphics: ") + session.GpuText);
        if (session.Terrain is not null) _ = UploadAsync();
    }

    private static string FeatureText(Vortice.Direct3D.FeatureLevel f) => f switch
    {
        Vortice.Direct3D.FeatureLevel.Level_11_1 => "11.1",
        Vortice.Direct3D.FeatureLevel.Level_11_0 => "11.0",
        _ => f.ToString(),
    };

    private void OnTerrainChanged()
    {
        MapShowsAll = true;
        if (session.Terrain is null)
        {
            // Terrain closed: free the graphics memory and stop loading its models.
            Replace(null);
            Changed?.Invoke();
            return;
        }
        if (Gpu is null)
        {
            // No picture (yet): the panels still work. Start puts the terrain on the card once there is one.
            if (shown.Count > 0) session.IsLoading = false;
            return;
        }
        _ = UploadAsync();
    }

    /// <summary>What the scene's camera sees, without handles and marks: R, G, B, A. Null without a graphics card or a terrain on it.</summary>
    public byte[]? Shoot(int width, int height)
    {
        if (Gpu is not { } gpu || Renderer is not { } renderer || Scene is not { } scene) return null;
        var view = new ViewSettings();
        if (lit.Count > 0) scene.Objects.SetHighlights(lit.Keys, Array.Empty<int>());
        lit = [];
        try
        {
            using var target = RenderTarget.Create(gpu, width, height);
            renderer.Render(target, SceneCamera, scene, view);
            var p = target.ReadPixels(gpu);
            for (int i = 0; i < p.Length; i += 4) (p[i], p[i + 2], p[i + 3]) = (p[i + 2], p[i], 255);
            return p;
        }
        finally
        {
            UpdateHighlight();
            Changed?.Invoke();
        }
    }

    private async Task UploadAsync()
    {
        if (session.Terrain is not { } loaded || Gpu is not { } device) return;
        var sw = Stopwatch.StartNew();
        try
        {
            // Resource creation on a Direct3D 11 device is thread-safe; drawing stays on this thread.
            // Models come from the project drive, in the background, the ones in view first.
            var assets = loaded.Drive is { } drive ? new ModelAssetReader(drive) : null;
            var quality = session.Settings.Graphics.Quality;
            var scene = await Task.Run(() => new TerrainScene(device, loaded.World, loaded.Satellite, assets, quality));
            if (session.Terrain != loaded) { scene.Dispose(); return; }
            Replace(scene);
            GiveSurfaces();
            if (assets is null)
                session.Warn(Tr("No project drive: objects are drawn as boxes. Open the terrain from the project drive (P:) to see the real models."));
            UpdateHighlight();
            var start = StartView.Apply(SceneCamera, loaded.World);
            session.SceneReady(sw.Elapsed);
            if (start is { } p)
                session.Info(Tr($"Camera starts at the most built-up place: X {p.X:0} Y {p.Z:0} (Home shows the whole terrain)"));
            SceneCameraMoved?.Invoke();
            Changed?.Invoke();
            OnGraphicsChanged(); // they may have been changed meanwhile
        }
        catch (Exception ex)
        {
            session.Error(Tr("Could not upload the terrain to the graphics card: ") + ex.Message);
            session.IsLoading = false;
        }
    }

    /// <summary>How the views look was changed: most of it the next frame does, but textures of another size go to the card anew.</summary>
    private void OnGraphicsChanged()
    {
        if (Scene is not { } old || Gpu is not { } device || session.Terrain is not { } loaded) return;
        var quality = session.Settings.Graphics.Quality;
        if (old.Quality.SatelliteSkip == quality.SatelliteSkip && old.Quality.ModelTexture == quality.ModelTexture) return;
        try
        {
            // Here and not in the background, so that nothing can be edited meanwhile; it takes some tenths of a second.
            var next = new TerrainScene(device, loaded.World, loaded.Satellite, loaded.Drive is { } drive ? new ModelAssetReader(drive) : null, quality);
            Replace(next);
            GiveSurfaces();
            UpdateHighlight();
        }
        catch (Exception ex) { session.Error(Tr("The graphics settings could not be applied: ") + ex.Message); }
        Changed?.Invoke();
    }

    private TerrainScene? looksAsInGame;

    /// <summary>A view shows the ground as in the game: what that needs is read, once for each terrain on the card.</summary>
    internal void WantGameLook()
    {
        if (Scene is not { } now || looksAsInGame == now) return;
        looksAsInGame = now;
        _ = LookAsInGameAsync(now);
    }

    /// <summary>What the graphics card holds of the terrain and its models.</summary>
    internal long GpuBytes => Scene is { } s ? s.SatelliteBytes + s.Objects.Models.GpuBytes + s.Plants.Models.GpuBytes : 0;

    /// <summary>The ground as the game draws it, once the models in view are there: both come from the same disk.</summary>
    private async Task LookAsInGameAsync(TerrainScene scene)
    {
        try
        {
            for (int k = 0; k < 120; k++)
            {
                await Task.Delay(500);
                if (Scene != scene) return;
                if (k >= 2 && (scene.Objects.Models is not { CanLoad: true } cache || cache.Waiting == 0)) break;
            }
            if (await session.ReadGroundLookAsync() is not { } grain || Scene != scene) return;
            scene.SetMiddle(grain.Size, grain.Mips);
            Changed?.Invoke();
        }
        catch (Exception ex) { session.Warn(Tr("The ground cannot be shown as in the game: ") + ex.Message); }
    }

    private void Replace(TerrainScene? next)
    {
        if (Scene is not null)
        {
            Scene.Objects.Models.Changed -= OnModelsChanged;
            Scene.Plants.Models.Changed -= OnModelsChanged;
            Scene.Dispose();
        }
        Scene = next;
        if (next is null) looksAsInGame = null;
        lit = [];
        reportedModels = -1;
        if (Scene is null) return;
        Scene.Objects.Models.Changed += OnModelsChanged;
        Scene.Plants.Models.Changed += OnModelsChanged;
    }

    /// <summary>A model arrived on a loader thread: draw again (at most once per pass of the UI thread).</summary>
    private void OnModelsChanged()
    {
        if (Interlocked.Exchange(ref framePosted, 1) == 1) return;
        Dispatcher.UIThread.Post(() =>
        {
            Volatile.Write(ref framePosted, 0);
            Changed?.Invoke();
        }, DispatcherPriority.Background);
    }

    /// <summary>Objects moved, appeared or went.</summary>
    private void OnObjectsChanged(ObjectChange change)
    {
        if (change.Ground is { IsEmpty: false } ground) Scene?.UpdateHeights(ground);
        if (change.Surface is { IsEmpty: false } painted) Scene?.UpdateMask(painted);
        Scene?.Objects.Update(change.Objects);
        if (change.Roads) GivePlants(); // none stand on them
        if (change.Structure) UpdateHighlight();
    }

    /// <summary>The satellite tiles were written anew.</summary>
    private void GiveSatellite()
    {
        if (Scene is null || session.Terrain is not { } t) return;
        try { Scene.SetSatellite(t.Satellite); }
        catch (Exception ex) { session.Error(Tr("Could not upload the satellite picture to the graphics card: ") + ex.Message); }
        Changed?.Invoke();
    }

    /// <summary>The mask with its pictures and colours, once it is read or when it is another one.</summary>
    private void GiveSurfaces()
    {
        if (Scene is null || session.Mask is not { } mask) return;
        try { Scene.SetSurfaces(mask, session.SurfaceTextures, session.SatelliteColours); Scene.Plants.Set(session.MakeGrowth()); }
        catch (Exception ex) { session.Error(Tr("Could not upload the surfaces to the graphics card: ") + ex.Message); }
        Changed?.Invoke();
    }

    /// <summary>What grows on the ground, once that is known or when it changed.</summary>
    private void GivePlants()
    {
        if (Scene is null) return;
        Scene.Plants.Set(session.MakeGrowth());
        Changed?.Invoke();
    }

    private const float FoundLight = 0.75f, LinkedLight = 0.18f;

    /// <summary>Tints the selected and the found objects: only those whose state changed are sent to the graphics card.</summary>
    private void UpdateHighlight()
    {
        if (Scene is null) return;
        var now = new Dictionary<int, float>();
        foreach (int k in session.FoundLit) now[k] = FoundLight;
        // Of the prefab that is open all is lit so little that it is not seen: enough to stay bright while the rest is dimmed.
        if (session.EditedPrefab is { } open) foreach (int k in session.ObjectsOfLinked(open)) now[k] = 0.002f;
        foreach (int k in session.Selection) now[k] = session.IsLinked(k) ? LinkedLight : 1;
        var off = lit.Keys.Where(k => !now.ContainsKey(k)).ToArray();
        var on = now.Where(p => !lit.TryGetValue(p.Key, out float was) || was != p.Value).ToArray();
        if (off.Length + on.Length > 0) Scene.Objects.SetHighlights(off, on);
        lit = now;
    }

    /// <summary>Tells the console once the models in view have all arrived, with what could not be read.</summary>
    internal void ReportModels()
    {
        if (Scene?.Objects.Models is not { CanLoad: true } cache || cache.Waiting > 0) return;
        int done = cache.Loaded + cache.FailedCount;
        if (done == 0 || done == reportedModels) return;
        bool first = reportedModels < 0;
        reportedModels = done;
        if (first)
            session.Info(Tr($"Models in view loaded: {cache.Loaded} models, {cache.GpuBytes / 1048576.0:0} MB on the graphics card. Others load as they come into view."));
        string[] problems;
        lock (cache.Problems)
        {
            problems = cache.Problems.ToArray();
            cache.Problems.Clear();
        }
        foreach (var p in problems.Take(20)) session.Warn(Tr("Model ") + p);
        if (problems.Length > 20) session.Warn(Tr($"... and {problems.Length - 20} more models or textures that could not be read."));
    }
}
