using System.ComponentModel;
using System.Diagnostics;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats.Models;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Rendering;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>
/// The 3D view. Draws with Direct3D 11 into a texture the compositor shows directly, so normal
/// Avalonia controls (toolbars, gizmo labels, docking previews) can sit on top of it.
/// Keys as in the Eden editor (<see cref="SceneKeys"/>): W A S D fly at any time, Q and the key left of X go up and down, the
/// right mouse button looks around, the numbers pick the tool. The middle button pans, the wheel moves towards the cursor,
/// F frames the selection. The handles move, turn and scale the selection, a drag on empty ground draws a selection
/// box, Alt while dragging copies. The object brush paints with the left button, with Ctrl or Shift it erases, Ctrl and
/// the wheel change its size. Zones are outlines whose corners are set and dragged.
/// </summary>
public sealed partial class TerrainViewport : Control
{
    public static readonly StyledProperty<EditorSession?> SessionProperty =
        AvaloniaProperty.Register<TerrainViewport, EditorSession?>(nameof(Session));

    public EditorSession? Session
    {
        get => GetValue(SessionProperty);
        set => SetValue(SessionProperty, value);
    }

    private Compositor? compositor;
    private CompositionSurfaceVisual? visual;
    private CompositionDrawingSurface? surface;
    private GpuDevice? gpu;
    private SceneRenderer? renderer;
    private SharedSwapchain? swapchain;
    private TerrainScene? scene;
    private bool initialized, frameQueued;
    private readonly Action updateFrame;
    private readonly Camera camera = new();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private double lastFrameTime;
    private readonly HashSet<PhysicalKey> held = new(); // every key that is down
    private readonly HashSet<PhysicalKey> keys = new(); // those of them that fly
    private bool fast;
    private bool looking, panning, leftDown;
    private Point lastPointer, pressPoint;
    private KeyModifiers pressModifiers;
    private bool altWithMouse; // Alt held for a click or drag: letting it go must not open the menu bar
    private int[] lit = [];
    private readonly GizmoState gizmo = new();
    private static readonly Cursor HandCursor = new(StandardCursorType.Hand);

    // A drag of the left mouse button: handles, the selected object itself, a selection box, a brush stroke, or a zone's corner.
    private enum DragKind { None, Handle, Body, Box, Brush, Corner }
    private DragKind dragKind;
    private GizmoHandle dragHandle;
    private TransformDrag? drag;
    private Vector3 dragStart;          // where on the handle's line, plane or the ground the drag started
    private float dragAngle, dragTurned; // turning: the pointer's last angle about the gizmo, and the sum so far
    private double statsTimer;
    private int statsFrames;
    private double statsGpuMs;
    private EditorSession? subscribed;
    private int modelFramePosted;
    private int reportedModels = -1;

    /// <summary>For tests: the camera and the keys that fly now.</summary>
    internal Camera Camera => camera;
    internal IReadOnlyCollection<PhysicalKey> HeldKeys => keys;
    internal GizmoState Gizmo => gizmo;

    /// <summary>The selection box being drawn (in this control's pixels), or null; the scene view draws it.</summary>
    public event Action<Rect?>? MarqueeChanged;

    /// <summary>The brush moved, changed or went: the overlay draws it anew.</summary>
    public event Action? BrushMoved;

    /// <summary>Where the brush stands on the ground; null when it is not shown.</summary>
    internal Vector3? BrushGround => Session is { Tool: EditTool.Brush, Terrain: not null } s && !looking && (pointerInside || dragKind == DragKind.Brush) ? s.CursorGround : null;
    internal BrushMode BrushMode { get; private set; }

    /// <summary>What a click would place, for the overlay.</summary>
    internal IReadOnlyList<BrushPlacement> BrushPreview { get; private set; } = [];

    /// <summary>The camera moved or turned: what is drawn over the picture follows.</summary>
    public event Action? CameraMoved;

    private bool pointerInside, brushQueued;
    private (Vector3 At, float Yaw, float Pitch) cameraShown;

    /// <summary>Works out the brush's preview once the mouse events waiting now are done.</summary>
    private void QueueBrush()
    {
        if (brushQueued) return;
        brushQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            brushQueued = false;
            if (Session is { IsBrush: true } s && dragKind != DragKind.Brush)
                BrushPreview = s.PreviewBrush(BrushGround, BrushMode);
            else
                BrushPreview = [];
            BrushMoved?.Invoke();
        }, DispatcherPriority.Input);
    }

    /// <summary>Ctrl erases what the mix holds, Shift everything of the layer. A stroke keeps the mode it began with.</summary>
    private void SetBrushMode(bool ctrl, bool shift)
    {
        shift &= keys.Count == 0; // it means faster while flying
        var mode = ctrl ? BrushMode.EraseMix : shift ? BrushMode.EraseLayer : Session?.BrushErases == true ? BrushMode.EraseMix : BrushMode.Paint;
        if (mode == BrushMode || dragKind == DragKind.Brush || looking) return;
        BrushMode = mode;
        if (Session is { IsBrush: true }) QueueBrush();
    }

    /// <summary>A wider or narrower brush, in steps of 15 %.</summary>
    private void ResizeBrush(double steps)
    {
        if (Session is not { } s) return;
        s.Brush.Radius *= (float)Math.Pow(1.15, steps);
        s.BrushEdited();
    }

    public TerrainViewport()
    {
        updateFrame = UpdateFrame;
        Focusable = true;
        ClipToBounds = true;
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, OnAssetOver);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => Session?.CancelPlacing());
        AddHandler(DragDrop.DropEvent, OnAssetDrop);
    }

    /// <summary>A model dragged from the Assets panel stands on the ground under the mouse until it is dropped.</summary>
    private void OnAssetOver(object? sender, DragEventArgs e)
    {
        if (Session is not { } s || s.DraggedAsset is null && s.DraggedPrefab is null) return; // a file: the window opens it
        e.DragEffects = AssetOver(e.GetPosition(this), e.KeyModifiers) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnAssetDrop(object? sender, DragEventArgs e)
    {
        if (Session is not { } s || s.DraggedAsset is null && s.DraggedPrefab is null) return;
        AssetDropped(e.GetPosition(this), e.KeyModifiers);
        e.Handled = true;
    }

    /// <param name="modifiers">Ctrl places it by the other vertical mode, Shift on the bare ground without joining anything.</param>
    internal bool AssetOver(Point pos, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (EditWorld is null || Session is not { } s) return false;
        bool free = modifiers.HasFlag(KeyModifiers.Shift);
        if (s.PlaceUnder(camera.Position, Ray(pos), free: free) is not { } at)
        {
            s.CancelPlacing(); // over the sky
            return false;
        }
        return s.PlaceAt(at, at.Y, otherLevel: modifiers.HasFlag(KeyModifiers.Control), free: free);
    }

    internal void AssetDropped(Point pos, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (!AssetOver(pos, modifiers)) return;
        for (int n = 0; n < 4 && Session!.SettleSurfaces(); n++) AssetOver(pos, modifiers); // quicker than the models could be read
        Session!.EndPlacing();
        Session.DraggedAsset = null;
        Session.DraggedPrefab = null;
        Focus();
    }

    /// <summary>
    /// The 3D image is a separate composition layer; without something drawn here Avalonia's hit
    /// test sees an empty control and sends the mouse to whatever lies behind it.
    /// </summary>
    public override void Render(DrawingContext context) =>
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        window = TopLevel.GetTopLevel(this) as Window;
        if (window is not null) window.Deactivated += OnWindowLeft;
        Subscribe(Session);
        _ = InitializeAsync();
    }

    protected override async void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (window is not null) window.Deactivated -= OnWindowLeft;
        window = null;
        LetGoOfKeys();
        initialized = false;
        Subscribe(null);
        if (swapchain is not null) await swapchain.DisposeAsync();
        swapchain = null;
        ReplaceScene(null);
        lit = [];
        renderer?.Dispose();
        renderer = null;
        surface?.Dispose();
        surface = null;
        gpu?.Dispose();
        gpu = null;
    }

    private async Task InitializeAsync()
    {
        try
        {
            var self = ElementComposition.GetElementVisual(this);
            if (self is null) return;
            compositor = self.Compositor;
            surface = compositor.CreateDrawingSurface();
            visual = compositor.CreateSurfaceVisual();
            visual.Size = new Vector2((float)Bounds.Width, (float)Bounds.Height);
            visual.Surface = surface;
            ElementComposition.SetElementChildVisual(this, visual);

            var interop = await compositor.TryGetCompositionGpuInterop();
            if (interop is null || !interop.SupportedImageHandleTypes.Contains(KnownPlatformGraphicsExternalImageHandleTypes.D3D11TextureGlobalSharedHandle))
            {
                Session?.Error("This graphics setup cannot show Direct3D 11 images in the window (no shared-texture support).");
                if (Session is { IsLoading: true } s0) s0.IsLoading = false;
                return;
            }
            long? luid = interop.DeviceLuid is { Length: 8 } l ? BitConverter.ToInt64(l) : null;
            gpu = GpuDevice.Create(luid);
            renderer = new SceneRenderer(gpu);
            swapchain = new SharedSwapchain(gpu, interop, surface);
            initialized = true;
            if (Session is { } s)
            {
                s.GpuText = $"{gpu.AdapterName}, Direct3D {FeatureText(gpu.FeatureLevel)}";
                s.Info("Graphics: " + s.GpuText);
                if (s.Terrain is not null) _ = UploadAsync(s);
            }
            RequestFrame();
        }
        catch (Exception ex)
        {
            Session?.Error("3D view could not start: " + ex.Message);
            if (Session is { IsLoading: true } s1) s1.IsLoading = false;
        }
    }

    private static string FeatureText(Vortice.Direct3D.FeatureLevel f) => f switch
    {
        Vortice.Direct3D.FeatureLevel.Level_11_1 => "11.1",
        Vortice.Direct3D.FeatureLevel.Level_11_0 => "11.0",
        _ => f.ToString(),
    };

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BoundsProperty)
            RequestFrame();
        else if (change.Property == SessionProperty)
            Subscribe(Session);
    }

    private void Subscribe(EditorSession? s)
    {
        if (subscribed is not null)
        {
            subscribed.PropertyChanged -= OnSessionChanged;
            subscribed.ViewChanged -= RequestFrame;
            subscribed.FocusRequested -= OnFocusRequested;
            subscribed.WholeTerrainRequested -= ViewWholeTerrain;
            subscribed.ObjectViewRequested -= OnObjectViewRequested;
            subscribed.ShownFindingChanged -= OnFindingMoved;
            subscribed.SelectionChanged -= OnSelectionChanged;
            subscribed.ObjectsChanged -= OnObjectsChanged;
            subscribed.ModelsArrived -= OnModelsArrived;
            subscribed.BrushChanged -= QueueBrush;
            subscribed.LayersChanged -= QueueBrush;
            subscribed.ZoneChanged -= OnZonesMoved;
            subscribed.ZoneOutlineChanged -= OnZonesMoved;
            subscribed.SnappingChanged -= DragAgain;
        }
        subscribed = s;
        if (s is not null)
        {
            s.PropertyChanged += OnSessionChanged;
            s.ViewChanged += RequestFrame;
            s.FocusRequested += OnFocusRequested;
            s.WholeTerrainRequested += ViewWholeTerrain;
            s.ObjectViewRequested += OnObjectViewRequested;
            s.ShownFindingChanged += OnFindingMoved;
            s.SelectionChanged += OnSelectionChanged;
            s.ObjectsChanged += OnObjectsChanged;
            s.ModelsArrived += OnModelsArrived;
            s.BrushChanged += QueueBrush;
            s.LayersChanged += QueueBrush;
            s.ZoneChanged += OnZonesMoved;
            s.ZoneOutlineChanged += OnZonesMoved;
            s.SnappingChanged += DragAgain;
        }
    }

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(EditorSession.Terrain) && Session is { } s)
        {
            EndDragNow(cancel: false);
            _ = UploadAsync(s);
        }
        else if (e.PropertyName == nameof(EditorSession.Tool))
        {
            if (dragKind == DragKind.Brush) dragKind = DragKind.None; // the session ended the stroke
            if (dragKind == DragKind.Corner) dragKind = DragKind.None;
            UpdateGizmo();
            QueueBrush();
            Cursor = Cursor.Default;
            OnZonesMoved();
        }
        else if (e.PropertyName == nameof(EditorSession.ActiveLayer))
        {
            QueueBrush();
        }
        else if (e.PropertyName == nameof(EditorSession.BrushErases))
        {
            SetBrushMode(false, false);
        }
    }

    private void OnSelectionChanged()
    {
        UpdateHighlight();
        UpdateGizmo();
    }

    /// <summary>Objects moved, appeared or went: the scene takes them over, the gizmo follows.</summary>
    private void OnObjectsChanged(ObjectChange change)
    {
        scene?.Objects.Update(change.Objects);
        if (change.Structure) UpdateHighlight();
        UpdateGizmo();
        RequestFrame();
    }

    /// <summary>Files came to the project drive: what could not be drawn is tried again.</summary>
    private void OnModelsArrived()
    {
        scene?.Objects.Models.Retry();
        RequestFrame();
    }

    /// <summary>The gizmo stands on the selected objects that can be changed, when a tool other than Select is on.</summary>
    private void UpdateGizmo()
    {
        if (Session is not { } s || s.Terrain is null)
        {
            SetGizmo(null);
            return;
        }
        var mode = s.Tool switch
        {
            EditTool.Move => GizmoMode.Move,
            EditTool.Rotate => GizmoMode.Rotate,
            EditTool.Scale => GizmoMode.Scale,
            _ => GizmoMode.None,
        };
        var at = drag is { Ended: false } ? drag.Origin : s.EditablePivot();
        if (mode == GizmoMode.None || at is null)
        {
            SetGizmo(null);
            return;
        }
        gizmo.Mode = mode;
        gizmo.Origin = at.Value;
        if (dragKind != DragKind.Handle && gizmo.Hot != GizmoHandle.None && !IsPointerOver) gizmo.Hot = GizmoHandle.None;
        SetGizmo(gizmo);
    }

    private void SetGizmo(GizmoState? g)
    {
        if (Session is not { } s) return;
        if (g is null) gizmo.Hot = GizmoHandle.None;
        if (s.View.Gizmo == g) return;
        s.View.Gizmo = g;
        RequestFrame();
    }

    private async Task UploadAsync(EditorSession s)
    {
        if (s.Terrain is null)
        {
            // Terrain closed: free the graphics memory and stop loading its models.
            ReplaceScene(null);
            lit = [];
            SetGizmo(null);
            return;
        }
        if (gpu is null)
        {
            // No 3D view (yet): the panels still work. InitializeAsync uploads once the device exists.
            if (!initialized && compositor is not null) s.IsLoading = false;
            return;
        }
        var loaded = s.Terrain;
        var sw = Stopwatch.StartNew();
        var device = gpu;
        try
        {
            // Resource creation on a Direct3D 11 device is thread-safe; drawing stays on this thread.
            // Models come from the project drive, in the background, the ones in view first.
            var assets = loaded.Drive is { } drive ? new ModelAssetReader(drive) : null;
            var newScene = await Task.Run(() => new TerrainScene(device, loaded.World, loaded.Satellite, assets));
            if (s.Terrain != loaded || gpu != device) { newScene.Dispose(); return; }
            ReplaceScene(newScene);
            if (assets is null)
                s.Warn("No project drive: objects are drawn as boxes. Open the terrain from the project drive (P:) to see the real models.");
            lit = [];
            UpdateHighlight();
            UpdateGizmo();
            var start = StartView.Apply(camera, loaded.World);
            s.SceneReady(sw.Elapsed);
            if (start is { } p)
                s.Info($"Camera starts at the most built-up place: X {p.X:0} Y {p.Z:0} (Home shows the whole terrain)");
            RequestFrame();
        }
        catch (Exception ex)
        {
            s.Error("Could not upload the terrain to the graphics card: " + ex.Message);
            s.IsLoading = false;
        }
    }

    private void ReplaceScene(TerrainScene? next)
    {
        if (scene is not null)
        {
            scene.Objects.Models.Changed -= OnModelsChanged;
            scene.Dispose();
        }
        scene = next;
        reportedModels = -1;
        if (scene is not null) scene.Objects.Models.Changed += OnModelsChanged;
    }

    /// <summary>A model arrived on a loader thread: draw again (at most once per pass of the UI thread).</summary>
    private void OnModelsChanged()
    {
        if (Interlocked.Exchange(ref modelFramePosted, 1) == 1) return;
        Dispatcher.UIThread.Post(() =>
        {
            Volatile.Write(ref modelFramePosted, 0);
            RequestFrame();
        }, DispatcherPriority.Background);
    }

    /// <summary>Tells the console once the models in view have all arrived, with what could not be read.</summary>
    private void ReportModels(EditorSession s, ModelCache cache)
    {
        if (!cache.CanLoad || cache.Waiting > 0) return;
        int done = cache.Loaded + cache.FailedCount;
        if (done == 0 || done == reportedModels) return;
        bool first = reportedModels < 0;
        reportedModels = done;
        if (first)
            s.Info($"Models in view loaded: {cache.Loaded} models, {cache.GpuBytes / 1048576.0:0} MB on the graphics card. Others load as they come into view.");
        string[] problems;
        lock (cache.Problems)
        {
            problems = cache.Problems.ToArray();
            cache.Problems.Clear();
        }
        foreach (var p in problems.Take(20)) s.Warn("Model " + p);
        if (problems.Length > 20) s.Warn($"... and {problems.Length - 20} more models or textures that could not be read.");
    }

    /// <summary>Tints the selected objects: only those whose state changed are sent to the graphics card.</summary>
    private void UpdateHighlight()
    {
        if (scene is null || Session is null) return;
        var now = new HashSet<int>(Session.Selection);
        var old = new HashSet<int>(lit);
        var off = lit.Where(k => !now.Contains(k)).ToArray();
        var on = now.Where(k => !old.Contains(k)).ToArray();
        if (off.Length + on.Length > 0) scene.Objects.SetHighlights(off, on);
        lit = now.ToArray();
        RequestFrame();
    }

    /// <summary>Looks at the whole terrain from the south-west, as the overview picture does.</summary>
    public void ViewWholeTerrain()
    {
        if (scene is null) return;
        StartView.WholeTerrain(camera, scene.World);
        RequestFrame();
    }

    private void OnFocusRequested(Vector3 target, float distance)
    {
        float pitch = Math.Min(camera.Pitch, -0.35f);
        camera.LookAt(target, camera.Yaw, pitch, distance);
        RequestFrame();
    }

    private void OnObjectViewRequested(int target)
    {
        if (Session is not { Terrain: { } t } s) return;
        ObjectView.LookAt(camera, t.World, s.Index, target);
        OnFindingMoved();
        RequestFrame();
    }

    /// <summary>What <see cref="CheckOverlay"/> draws lies elsewhere in the picture now.</summary>
    public event Action? FindingMoved;
    private void OnFindingMoved() => FindingMoved?.Invoke();

    public void RequestFrame()
    {
        if (initialized && !frameQueued && compositor is not null)
        {
            frameQueued = true;
            compositor.RequestCompositionUpdate(updateFrame);
        }
    }

    private void UpdateFrame()
    {
        frameQueued = false;
        if (!initialized || gpu is null || renderer is null || swapchain is null || visual is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null || Bounds.Width < 2 || Bounds.Height < 2) return;

        double now = clock.Elapsed.TotalSeconds;
        float dt = (float)Math.Clamp(now - lastFrameTime, 0, 0.1);
        lastFrameTime = now;
        bool moving = Fly(dt);
        var view = (camera.Position, camera.Yaw, camera.Pitch);
        if (view != cameraShown)
        {
            cameraShown = view;
            CameraMoved?.Invoke();
            if (Session is { IsZone: true }) OnZonesMoved();
            if (Session is { ShownFinding: not null }) OnFindingMoved();
        }

        visual.Size = new Vector2((float)Bounds.Width, (float)Bounds.Height);
        var size = PixelSize.FromSize(Bounds.Size, top.RenderScaling);
        var frameStart = clock.Elapsed.TotalMilliseconds;
        swapchain.Present(size, target => renderer.Render(target, camera, scene, Session?.View ?? new ViewSettings()));
        UpdateStats(clock.Elapsed.TotalMilliseconds - frameStart, dt);
        if (Session is { IsBrush: true }) BrushMoved?.Invoke(); // the camera may have moved under it

        if (moving) RequestFrame();
    }

    private void UpdateStats(double cpuMs, float dt)
    {
        if (Session is not { } s) return;
        statsFrames++;
        statsGpuMs += cpuMs;
        statsTimer += dt;
        if (scene is not null) ReportModels(s, scene.Objects.Models);
        // The view's models first: thumbnails read the same disk. Checked every frame, so the last frame
        // after the last model arrived lets them go on.
        s.Thumbnails.Paused = (scene?.Objects.Models.Waiting ?? 0) > 0;
        if (statsTimer > 0.5 || statsFrames == 1)
        {
            var objects = scene?.Objects;
            int waiting = objects?.Models.Waiting ?? 0;
            s.StatsText = waiting > 0 ? $"loading {waiting} models" : $"{statsGpuMs / statsFrames:0.0} ms";
            s.StatsTip = $"{statsGpuMs / statsFrames:0.0} ms to draw a frame, {objects?.LastDrawn ?? 0:N0} objects in view\n{s.GpuText}";
            statsTimer = 0;
            statsFrames = 0;
            statsGpuMs = 0;
        }
    }

    /// <summary>Moves the camera for held keys; true while it keeps moving.</summary>
    internal bool Fly(float dt)
    {
        if (keys.Count == 0 || dt <= 0) return false;
        // As in Eden the camera stays at its height, or W with the view tilted down would run into the ground.
        var forward = Session is { KeepCameraHeight: false } ? camera.Forward : Vector3.Cross(camera.Right, Vector3.UnitY);
        var move = Vector3.Zero;
        // By key position, so the same keys fly on QWERTZ and AZERTY keyboards.
        if (keys.Contains(PhysicalKey.W) || keys.Contains(PhysicalKey.ArrowUp)) move += forward;
        if (keys.Contains(PhysicalKey.S) || keys.Contains(PhysicalKey.ArrowDown)) move -= forward;
        if (keys.Contains(PhysicalKey.D) || keys.Contains(PhysicalKey.ArrowRight)) move += camera.Right;
        if (keys.Contains(PhysicalKey.A) || keys.Contains(PhysicalKey.ArrowLeft)) move -= camera.Right;
        if (keys.Contains(SceneKeys.Up)) move += Vector3.UnitY;
        if (keys.Contains(SceneKeys.Down)) move -= Vector3.UnitY;
        if (move.LengthSquared() < 1e-6f) return false; // two that cancel each other out
        float speed = Speed() * (fast ? 4f : 1f);
        camera.Position += Vector3.Normalize(move) * speed * dt;
        KeepAboveGround();
        PointAgain();
        return true;
    }

    /// <summary>The camera moved under a mouse that stands still: it points at something else now, and what it drags comes along.</summary>
    private void PointAgain()
    {
        if (!pointerInside && !leftDown) return;
        UpdateCursor(lastPointer);
        if (looking || panning) return;
        if (dragKind is DragKind.Handle or DragKind.Body) DragAgain();
        else if (dragKind == DragKind.Brush) { if (Session?.CursorGround is { } at) Session.StrokeTo(at); }
        else if (Session is { IsZone: true } zones) ZoneMoved(zones, lastPointer);
        else if (!leftDown) UpdateHot(lastPointer);
    }

    /// <summary>Flying speed grows with height above the ground: slow among houses, fast over the island.</summary>
    private float Speed()
    {
        float ground = scene?.World.Heights.Sample(camera.Position.X, camera.Position.Z) ?? 0;
        return Math.Clamp((camera.Position.Y - ground) * 0.8f, 8f, 3000f);
    }

    private void KeepAboveGround()
    {
        if (scene is null) return;
        float ground = scene.World.Heights.Sample(camera.Position.X, camera.Position.Z);
        if (camera.Position.Y < ground + 1.5f)
            camera.Position = camera.Position with { Y = ground + 1.5f };
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var p = e.GetCurrentPoint(this);
        lastPointer = pressPoint = p.Position;
        pressModifiers = e.KeyModifiers;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Alt)) altWithMouse = true;
        if (p.Properties.IsRightButtonPressed)
        {
            looking = true;
            BrushMoved?.Invoke(); // hidden while flying
            e.Pointer.Capture(this);
        }
        else if (p.Properties.IsMiddleButtonPressed) { panning = true; e.Pointer.Capture(this); }
        else if (p.Properties.IsLeftButtonPressed && dragKind == DragKind.None)
        {
            leftDown = true;
            e.Pointer.Capture(this);
            if (Session is { IsBrush: true } s)
            {
                UpdateCursor(p.Position);
                SetBrushMode(e.KeyModifiers.HasFlag(KeyModifiers.Control), e.KeyModifiers.HasFlag(KeyModifiers.Shift));
                if (s.CursorGround is { } at && s.BeginStroke(at, BrushMode)) dragKind = DragKind.Brush;
                QueueBrush();
                e.Handled = true;
                return;
            }
            if (Session is { IsZone: true } z)
            {
                ZonePressed(z, p.Position, e.ClickCount);
                e.Handled = true;
                return;
            }
            // A handle under the pointer starts its drag at once; anything else waits to see click or drag.
            var handle = HandleAt(p.Position);
            if (handle != GizmoHandle.None) BeginHandleDrag(handle, p.Position, e.KeyModifiers.HasFlag(KeyModifiers.Alt));
        }
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var pos = e.GetPosition(this);
        if (e.InitialPressMouseButton == MouseButton.Left && leftDown)
        {
            leftDown = false;
            switch (dragKind)
            {
                case DragKind.Handle:
                case DragKind.Body:
                    for (int n = 0; n < 4 && Session is { } moving && moving.SettleSurfaces(); n++) DragAgain();
                    EndDragNow(cancel: false);
                    break;
                case DragKind.Brush:
                    EndBrush(cancel: false);
                    break;
                case DragKind.Corner:
                    EndCorner(cancel: false);
                    break;
                case DragKind.Box:
                    dragKind = DragKind.None;
                    MarqueeChanged?.Invoke(null);
                    BoxSelect(new Rect(pressPoint, pos).Normalize(), ModeFor(e.KeyModifiers));
                    break;
                default:
                    if (Point.Distance(pos, pressPoint) >= 4) break;
                    if (Session is { IsTransformTool: true }) Pick(pos, ModeFor(e.KeyModifiers));
                    else if (Session is { IsZone: true } zones) PickZone(zones);
                    break;
            }
            UpdateHot(pos);
        }
        if (e.InitialPressMouseButton == MouseButton.Right)
        {
            looking = false;
            if (Session is { IsBrush: true }) { UpdateCursor(pos); QueueBrush(); }
        }
        if (e.InitialPressMouseButton == MouseButton.Middle) panning = false;
        if (!looking && !panning && !leftDown) e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        // Another window or a menu took the mouse mid-drag: keep what was done, as releasing would.
        if (dragKind is DragKind.Handle or DragKind.Body) EndDragNow(cancel: false);
        if (dragKind == DragKind.Box) { dragKind = DragKind.None; MarqueeChanged?.Invoke(null); }
        if (dragKind == DragKind.Brush) EndBrush(cancel: false);
        if (dragKind == DragKind.Corner) EndCorner(cancel: false);
        leftDown = false;
    }

    private void EndBrush(bool cancel)
    {
        dragKind = DragKind.None;
        if (cancel) Session?.CancelStroke();
        else Session?.EndStroke();
        QueueBrush();
    }

    protected override void OnPointerEntered(PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        pointerInside = true;
        if (Session is { IsBrush: true }) QueueBrush();
        if (Session is { IsZone: true }) OnZonesMoved();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        pointerInside = false;
        if (Session is { IsBrush: true }) QueueBrush();
        if (Session is { IsZone: true }) OnZonesMoved();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var pos = e.GetPosition(this);
        var delta = pos - lastPointer;
        lastPointer = pos;
        if (leftDown && !looking && !panning)
        {
            if (dragKind == DragKind.None && Session is { IsTransformTool: true } && Point.Distance(pos, pressPoint) >= 4) StartLeftDrag(pressPoint);
            if (dragKind is DragKind.Handle or DragKind.Body) ContinueDrag(pos, e.KeyModifiers);
            else if (dragKind == DragKind.Box) MarqueeChanged?.Invoke(new Rect(pressPoint, pos).Normalize());
        }
        else if (!looking && !panning)
        {
            UpdateHot(pos);
        }
        if (looking)
        {
            camera.Yaw += (float)delta.X * 0.0035f;
            camera.Pitch -= (float)delta.Y * 0.0035f;
            camera.ClampPitch();
            RequestFrame();
        }
        else if (panning)
        {
            float k = Speed() * 0.004f;
            camera.Position += (-camera.Right * (float)delta.X + camera.Up * (float)delta.Y) * k;
            KeepAboveGround();
            RequestFrame();
        }
        UpdateCursor(pos);
        if (Session is { IsZone: true } zoning && !looking && !panning) ZoneMoved(zoning, pos);
        if (Session is { IsBrush: true } session)
        {
            if (dragKind == DragKind.Brush) { if (session.CursorGround is { } at) session.StrokeTo(at); }
            else SetBrushMode(e.KeyModifiers.HasFlag(KeyModifiers.Control), e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            QueueBrush();
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (Session is { IsBrush: true } && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            ResizeBrush(e.Delta.Y);
            e.Handled = true;
            return;
        }
        if (scene is null) return;
        var pos = e.GetPosition(this);
        var dir = camera.RayDirection((float)pos.X, (float)pos.Y, (float)Bounds.Width, (float)Bounds.Height);
        var hit = scene.World.Heights.Raycast(camera.Position, dir, 100_000f);
        float distance = hit is { } h ? Vector3.Distance(h, camera.Position) : Speed() * 2;
        float step = (float)e.Delta.Y * Math.Max(distance * 0.18f, 2f);
        if (hit is not null && step > 0) step = Math.Min(step, distance - 3f);
        camera.Position += dir * step;
        KeepAboveGround();
        RequestFrame();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        bool repeat = e.PhysicalKey != PhysicalKey.None && !held.Add(e.PhysicalKey);
        fast = e.KeyModifiers.HasFlag(KeyModifiers.Shift) || e.Key is Key.LeftShift or Key.RightShift;
        if (e.Key == Key.F && !looking && e.KeyModifiers == KeyModifiers.None) { Session?.FocusSelected(); e.Handled = true; return; }
        if (e.Key == Key.Home && !looking) { ViewWholeTerrain(); e.Handled = true; return; }
        if (e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift or KeyModifiers.Alt && Session is not null)
        {
            // They work during a drag too. Held down they switch once, not over and over.
            if (e.PhysicalKey == SceneKeys.VerticalMode) { if (!repeat) Session.StandOnGround = !Session.StandOnGround; e.Handled = true; return; }
            if (e.PhysicalKey == SceneKeys.SurfaceSnapping) { if (!repeat) Session.SnapToSurfaces = !Session.SnapToSurfaces; e.Handled = true; return; }
        }
        DragWith(e.Key, down: true);
        if (e.Key == Key.Escape && Session is not null)
        {
            if (dragKind is DragKind.Handle or DragKind.Body) EndDragNow(cancel: true);
            else if (dragKind == DragKind.Box) { dragKind = DragKind.None; leftDown = false; MarqueeChanged?.Invoke(null); }
            else if (dragKind == DragKind.Brush) { leftDown = false; EndBrush(cancel: true); }
            else if (dragKind == DragKind.Corner) { leftDown = false; EndCorner(cancel: true); }
            else if (Session.IsZone) Session.ZoneEscape();
            else if (Session.IsBrush) Session.Tool = EditTool.Select;
            else Session.ClearSelection();
            e.Handled = true;
            return;
        }
        if (Session is { IsZone: true } zones && !looking && dragKind == DragKind.None && e.KeyModifiers == KeyModifiers.None && ZoneKey(zones, e)) { e.Handled = true; return; }
        if (e.Key == Key.Delete && !looking && dragKind == DragKind.None && Session is not null) { Session.DeleteSelection(); e.Handled = true; return; }
        if (Session is { IsBrush: true })
        {
            SetBrushMode(e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.Key is Key.LeftCtrl or Key.RightCtrl, e.KeyModifiers.HasFlag(KeyModifiers.Shift) || e.Key is Key.LeftShift or Key.RightShift);
            // The two keys right of P, whatever is printed on them.
            if (!looking && e.PhysicalKey is PhysicalKey.BracketLeft or PhysicalKey.BracketRight)
            {
                ResizeBrush(e.PhysicalKey == PhysicalKey.BracketRight ? 1 : -1);
                e.Handled = true;
                return;
            }
        }
        if (dragKind == DragKind.None && e.KeyModifiers == KeyModifiers.None && Session is { } s && SceneKeys.ToolFor(e.PhysicalKey) is { } tool)
        {
            s.Tool = tool;
            e.Handled = true;
            return;
        }
        // Ctrl+S saves and Ctrl+D copies: neither flies, not even when Ctrl is let go first.
        if (SceneKeys.IsFlyKey(e.PhysicalKey) && e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift)
        {
            if (!repeat)
            {
                if (keys.Count == 0) lastFrameTime = clock.Elapsed.TotalSeconds;
                keys.Add(e.PhysicalKey);
                if (Session is { IsBrush: true }) SetBrushMode(ctrl: false, fast);
                RequestFrame();
            }
            e.Handled = true;
        }
    }

    /// <summary>A key pressed while a panel had the keyboard. True when it is one of the scene's, which has the keyboard from then on.</summary>
    internal bool TakeKey(KeyEventArgs e)
    {
        if (!SceneKeys.WorksAnywhere(e) || !IsEffectivelyVisible) return false;
        Focus();
        OnKeyDown(e);
        return e.Handled;
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.Key is Key.LeftAlt or Key.RightAlt && altWithMouse)
        {
            // Windows opens the menu bar when Alt is let go; after Alt+drag that is not what was meant.
            altWithMouse = false;
            if (TopLevel.GetTopLevel(this) is { } top)
                foreach (var menu in top.GetVisualDescendants().OfType<Menu>()) menu.Close();
            Focus();
            e.Handled = true;
        }
        fast = e.KeyModifiers.HasFlag(KeyModifiers.Shift) && e.Key is not (Key.LeftShift or Key.RightShift);
        held.Remove(e.PhysicalKey);
        keys.Remove(e.PhysicalKey);
        DragWith(e.Key, down: false);
        if (Session is { IsBrush: true })
            SetBrushMode(e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key is not (Key.LeftCtrl or Key.RightCtrl), e.KeyModifiers.HasFlag(KeyModifiers.Shift) && e.Key is not (Key.LeftShift or Key.RightShift));
    }

    /// <summary>Ctrl and Shift change a drag at once, without the mouse having to move.</summary>
    private void DragWith(Key key, bool down)
    {
        var modifier = key is Key.LeftCtrl or Key.RightCtrl ? KeyModifiers.Control : key is Key.LeftShift or Key.RightShift ? KeyModifiers.Shift : KeyModifiers.None;
        if (modifier == KeyModifiers.None || dragKind is not (DragKind.Handle or DragKind.Body)) return;
        dragModifiers = down ? dragModifiers | modifier : dragModifiers & ~modifier;
        DragAgain();
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        LetGoOfKeys();
        looking = panning = false;
    }

    private Window? window;
    private void OnWindowLeft(object? sender, EventArgs e) => LetGoOfKeys();

    /// <summary>Another window or a text field has the keyboard now, and letting go of a key will not be heard of here.</summary>
    private void LetGoOfKeys()
    {
        held.Clear();
        keys.Clear();
        fast = false;
    }

    private void UpdateCursor(Point pos)
    {
        if (EditWorld is not { } world || Session is null) return;
        var dir = camera.RayDirection((float)pos.X, (float)pos.Y, (float)Bounds.Width, (float)Bounds.Height);
        var hit = world.Heights.Raycast(camera.Position, dir, 100_000f);
        Session.ShowCursor(hit);
        Session.CursorGround = hit;
        Session.CursorRay = (camera.Position, dir);
    }

    private static SelectMode ModeFor(KeyModifiers m) =>
        m.HasFlag(KeyModifiers.Control) ? SelectMode.Toggle : m.HasFlag(KeyModifiers.Shift) ? SelectMode.Add : SelectMode.Replace;

    /// <summary>The open terrain (editing works on it even while the 3D scene is still being built).</summary>
    private TerrainWorld? EditWorld => Session?.Terrain?.World;

    private Vector3 Ray(Point pos) => camera.RayDirection((float)pos.X, (float)pos.Y, (float)Bounds.Width, (float)Bounds.Height);

    /// <summary>The gizmo handle under a pointer, if the gizmo is shown.</summary>
    private GizmoHandle HandleAt(Point pos)
    {
        if (Session?.View.Gizmo is not { } g || Bounds.Width < 2) return GizmoHandle.None;
        return GizmoShape.HitTest(g.Mode, g.Origin, camera, (float)Bounds.Width, (float)Bounds.Height, new Vector2((float)pos.X, (float)pos.Y));
    }

    /// <summary>Lights the handle under the pointer.</summary>
    private void UpdateHot(Point pos)
    {
        var hot = HandleAt(pos);
        Cursor = hot != GizmoHandle.None ? HandCursor : Cursor.Default;
        if (gizmo.Hot == hot) return;
        gizmo.Hot = hot;
        RequestFrame();
    }

    /// <summary>
    /// The left button moved far enough to be a drag: with the move tool, on a selected object, that object
    /// and the rest of the selection follow the ground; anywhere else a selection box is drawn.
    /// </summary>
    private void StartLeftDrag(Point from)
    {
        if (Session is not { } s || EditWorld is null) return;
        if (s.Tool == EditTool.Move && PickAt(from) is int k && s.Selection.Contains(k) && s.CanEdit(k))
        {
            drag = s.BeginDrag(pressModifiers.HasFlag(KeyModifiers.Alt));
            if (drag is not null && DragPoint(GizmoHandle.Centre, drag, camera.Position, Ray(from), free: false) is { } h)
            {
                dragKind = DragKind.Body;
                dragHandle = GizmoHandle.Centre;
                dragStart = h;
                dragFrom = (camera.Position, Ray(from));
                dragBy = (s.SeaLevel, s.SnapToSurfaces);
                gizmo.Hot = GizmoHandle.Centre;
                return;
            }
            if (drag is not null) { s.CancelDrag(drag); drag = null; }
        }
        dragKind = DragKind.Box;
        MarqueeChanged?.Invoke(new Rect(from, from));
    }

    private void BeginHandleDrag(GizmoHandle handle, Point pos, bool copy)
    {
        if (Session is not { } s) return;
        var d = s.BeginDrag(copy);
        if (d is null) return;
        var start = DragPoint(handle, d, camera.Position, Ray(pos), free: false);
        if (start is null && handle is not (GizmoHandle.Ring or GizmoHandle.Uniform))
        {
            s.CancelDrag(d);
            return;
        }
        drag = d;
        dragKind = DragKind.Handle;
        dragHandle = handle;
        dragStart = start ?? d.Pivot;
        dragFrom = (camera.Position, Ray(pos));
        dragBy = (s.SeaLevel, s.SnapToSurfaces);
        dragAngle = PointerAngle(d.Pivot, pos);
        dragTurned = 0;
        gizmo.Hot = handle;
        RequestFrame();
    }

    /// <summary>
    /// Where the pointer meets what a handle moves along: its axis, the level plane at the gizmo, or (dragging the object
    /// itself) the terrain and what stands on it.
    /// </summary>
    private Vector3? DragPoint(GizmoHandle handle, TransformDrag d, Vector3 eye, Vector3 dir, bool free)
    {
        var origin = d.Pivot;
        if (handle == GizmoHandle.Centre && Session is { SeaLevel: true }) handle = GizmoHandle.Plane; // it stays at its height
        switch (handle)
        {
            case GizmoHandle.AxisX:
            case GizmoHandle.AxisY:
            case GizmoHandle.AxisZ:
            {
                var axis = GizmoShape.Direction(handle);
                // Closest point of the axis line to the pointer's ray.
                var w = origin - eye;
                float b = Vector3.Dot(axis, dir), c = Vector3.Dot(axis, w), e = Vector3.Dot(dir, w);
                float denom = 1 - b * b;
                if (denom < 1e-4f) return null; // looking straight along the axis
                float t = (b * e - c) / denom;
                return origin + axis * t;
            }
            case GizmoHandle.Plane:
            {
                if (MathF.Abs(dir.Y) < 1e-4f) return null;
                float t = (origin.Y - eye.Y) / dir.Y;
                return t > 0 ? eye + dir * t : null;
            }
            case GizmoHandle.Centre:
                return Session?.PlaceUnder(eye, dir, d, free);
            default:
                return null;
        }
    }

    /// <summary>The pointer's angle about the gizmo, clockwise from north as headings count (degrees).</summary>
    private float PointerAngle(Vector3 origin, Point pos)
    {
        var dir = Ray(pos);
        if (MathF.Abs(dir.Y) > 1e-3f)
        {
            float t = (origin.Y - camera.Position.Y) / dir.Y;
            if (t > 0)
            {
                var p = camera.Position + dir * t;
                if (MathF.Abs(p.X - origin.X) + MathF.Abs(p.Z - origin.Z) > 1e-3f)
                    return MathF.Atan2(p.X - origin.X, p.Z - origin.Z) * 180f / MathF.PI;
            }
        }
        // Looking flat across: the angle on screen instead.
        var c = camera.WorldToScreen(origin, (float)Bounds.Width, (float)Bounds.Height) ?? new Vector2((float)Bounds.Width / 2, (float)Bounds.Height / 2);
        return MathF.Atan2((float)pos.X - c.X, c.Y - (float)pos.Y) * 180f / MathF.PI;
    }

    private Point dragPointer;
    private (Vector3 Eye, Vector3 Direction) dragFrom; // the pointer's ray when the drag began; the camera may fly on since
    private KeyModifiers dragModifiers;
    private (bool Sea, bool Surfaces) dragBy; // what the drag's start was measured on

    /// <summary>The same drag again: a key or a switch changed how it holds on to things, or a model is known now.</summary>
    private void DragAgain()
    {
        if (dragKind is DragKind.Handle or DragKind.Body) ContinueDrag(dragPointer, dragModifiers);
    }

    /// <summary>How many metres some pixels are at the gizmo.</summary>
    private float Metres(float pixels, Vector3 at) => Vector3.Distance(camera.Position, at) * MathF.Tan(camera.FieldOfView / 2) * 2 * pixels / Math.Max(1, (float)Bounds.Height);

    private void ContinueDrag(Point pos, KeyModifiers modifiers)
    {
        if (Session is not { } s || drag is null) return;
        (dragPointer, dragModifiers) = (pos, modifiers);
        bool invertSnap = modifiers.HasFlag(KeyModifiers.Control), free = modifiers.HasFlag(KeyModifiers.Shift);
        // Switched during the drag: its start counts on the same surface as where the pointer is now, or the object would jump.
        if (dragHandle == GizmoHandle.Centre && dragBy != (s.SeaLevel, s.SnapToSurfaces && !free))
        {
            dragStart = DragPoint(dragHandle, drag, dragFrom.Eye, dragFrom.Direction, free) ?? dragStart;
            dragBy = (s.SeaLevel, s.SnapToSurfaces && !free);
        }
        switch (dragHandle)
        {
            case GizmoHandle.AxisX:
            case GizmoHandle.AxisY:
            case GizmoHandle.AxisZ:
            case GizmoHandle.Plane:
            case GizmoHandle.Centre:
            {
                var p = DragPoint(dragHandle, drag, camera.Position, Ray(pos), free);
                if (p is null) return;
                var delta = p.Value - dragStart;
                bool body = dragHandle == GizmoHandle.Centre, vertical = dragHandle == GizmoHandle.AxisY;
                if (body) delta.Y = 0;
                // The arrows along the ground move by exactly as much as they are drawn: nothing pulls at them.
                float reach = vertical ? Math.Clamp(Metres(8, drag.Origin), 0.05f, 0.4f) : body || dragHandle == GizmoHandle.Plane ? Math.Clamp(Metres(16, drag.Origin), 0.25f, 1) : 0;
                s.DragMove(drag, delta, vertical, invertSnap, body && s.StandOnGround ? p.Value.Y : null, reach, free);
                break;
            }
            case GizmoHandle.Ring:
            {
                float a = PointerAngle(drag.Pivot, pos);
                float step = a - dragAngle;
                if (step > 180) step -= 360;
                if (step < -180) step += 360;
                dragAngle = a;
                dragTurned += step;
                s.DragTurn(drag, dragTurned, invertSnap);
                break;
            }
            case GizmoHandle.Uniform:
            {
                // Right or up grows, left or down shrinks; 100 px doubles about.
                float pixels = (float)((pos.X - pressPoint.X) - (pos.Y - pressPoint.Y));
                s.DragScale(drag, MathF.Exp(pixels * 0.007f));
                break;
            }
        }
    }

    private void EndDragNow(bool cancel)
    {
        var d = drag;
        drag = null;
        dragKind = DragKind.None;
        dragHandle = GizmoHandle.None;
        if (d is not null && Session is { } s)
        {
            if (cancel) s.CancelDrag(d);
            else s.EndDrag(d);
        }
        UpdateGizmo();
        RequestFrame();
    }

    /// <summary>Selects the objects whose middle lies inside a box on the screen (only those drawn now).</summary>
    private void BoxSelect(Rect box, SelectMode mode)
    {
        if (EditWorld is not { } world || Session is not { } s) return;
        if (box.Width < 2 || box.Height < 2) return;
        var list = new List<int>();
        if (s.View.ShowObjects)
        {
            float w = (float)Bounds.Width, h = (float)Bounds.Height;
            var vp = camera.ViewProjection(w / h);
            float range = s.View.ObjectDrawDistance;
            float range2 = range * range;
            var eye = camera.Position;
            var layers = world.Layers;
            for (int k = 0; k < world.Objects.Count; k++)
            {
                var o = world.Objects[k];
                if (o.Deleted || ((uint)o.Layer < (uint)layers.Count && !layers[o.Layer].Visible)) continue;
                var p = o.Position;
                if (Vector3.DistanceSquared(p, eye) > range2) continue;
                var clip = Vector4.Transform(new Vector4(p, 1), vp);
                if (clip.W <= 1e-4f) continue;
                double x = (clip.X / clip.W * 0.5 + 0.5) * w, y = (0.5 - clip.Y / clip.W * 0.5) * h;
                if (box.Contains(new Point(x, y))) list.Add(k);
            }
        }
        if (list.Count == 0 && mode == SelectMode.Replace) s.ClearSelection();
        else s.Select(list, mode);
    }

    /// <summary>The object under a pointer (in front of the ground), or null.</summary>
    private int? PickAt(Point pos)
    {
        if (EditWorld is not { } world || Session is null || !Session.View.ShowObjects) return null;
        var dir = Ray(pos);
        var ground = world.Heights.Raycast(camera.Position, dir, 100_000f);
        float maxDistance = ground is { } g ? Vector3.Distance(g, camera.Position) + 1f : 20_000f;
        return ObjectPicker.Pick(world, camera.Position, dir, Math.Min(maxDistance, Session.View.ObjectDrawDistance))?.Index;
    }

    private void Pick(Point pos, SelectMode mode)
    {
        if (Session is not { } s) return;
        if (PickAt(pos) is int k) s.Select([k], mode);
        else if (mode == SelectMode.Replace) s.ClearSelection();
    }
}
