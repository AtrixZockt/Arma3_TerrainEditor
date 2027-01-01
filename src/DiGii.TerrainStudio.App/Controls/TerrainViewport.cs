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
/// The 3D view, or with <see cref="IsMap"/> the same terrain from straight above (TerrainViewport.Map.cs). Draws with Direct3D 11 into a texture the compositor shows directly, so normal
/// Avalonia controls (toolbars, gizmo labels, docking previews) can sit on top of it.
/// Keys as in the Eden editor (<see cref="KeyMap"/>): W A S D fly at any time, Q and the key left of X go up and down, the
/// right mouse button looks around, the numbers pick the tool. The middle button pans, the wheel moves towards the cursor,
/// F frames the selection. The handles move, turn and scale the selection, a drag on empty ground draws a selection
/// box, Alt while dragging copies. The object brush paints with the left button, with Ctrl or Shift it erases, Ctrl and
/// the wheel change its size. Zones are outlines whose corners are set and dragged. T switches to shaping the ground
/// (TerrainViewport.Sculpt.cs) and back, G to the one that paints the ground (TerrainViewport.Ground.cs).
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
    private SharedSwapchain? swapchain;
    private int attachment; // counts how often this was shown: what was started for an earlier time is dropped
    private bool attached, initialized, frameQueued;
    private readonly Action updateFrame;

    /// <summary>The camera and the terrain on the graphics card belong to the session: they outlive this control, which goes when its tab is hidden.</summary>
    private Camera camera => Session is { Shared: { } shared } ? IsMap ? shared.MapCamera : shared.SceneCamera : noCamera;
    private readonly Camera noCamera = new();
    private TerrainScene? scene => Session?.Shared.Scene;
    private ViewSettings? View => IsMap ? Session?.Shared.MapView : Session?.View;
    private ViewKind Kind => IsMap ? ViewKind.Map : ViewKind.Scene;

    private readonly Stopwatch clock = Stopwatch.StartNew();
    private double lastFrameTime;
    private readonly HashSet<PhysicalKey> held = new(); // every key that is down
    private readonly HashSet<PhysicalKey> keys = new(); // those of them that fly
    private bool fast;
    private bool looking, panning, leftDown;
    private Point lastPointer, pressPoint;
    private KeyModifiers pressModifiers;
    private bool altWithMouse; // Alt held for a click or drag: letting it go must not open the menu bar
    private readonly GizmoState gizmo = new();
    private static readonly Cursor HandCursor = new(StandardCursorType.Hand);

    // A drag of the left mouse button: handles, the selected object itself, a selection box, a brush stroke, a zone's corner, the ground, a road's point, a place name, or a part of an airfield.
    private enum DragKind { None, Handle, Body, Box, Lasso, Brush, Corner, Sculpt, Paint, RoadPoint, LinePoint, Along, Name, MeasurePoint, AreaCorner, Airfield, River }
    private DragKind dragKind;
    private GizmoHandle dragHandle;
    private TransformDrag? drag;
    private Vector3 dragStart;          // where on the handle's line, plane or the ground the drag started
    private float dragAngle, dragTurned; // turning: the pointer's last angle about the gizmo, and the sum so far
    private double statsTimer;
    private int statsFrames;
    private double statsGpuMs;
    private EditorSession? subscribed;

    /// <summary>For tests: the camera and the keys that fly now.</summary>
    internal Camera Camera => camera;
    internal IReadOnlyCollection<PhysicalKey> HeldKeys => keys;
    internal GizmoState Gizmo => gizmo;

    /// <summary>The selection box being drawn (in this control's pixels), or null; the scene view draws it.</summary>
    public event Action<Rect?>? MarqueeChanged;

    /// <summary>The line drawn around objects with the lasso, or null; drawn as the box is.</summary>
    public event Action<IReadOnlyList<Point>?>? LassoChanged;
    private readonly List<Point> lasso = [];

    /// <summary>The brush moved, changed or went: the overlay draws it anew.</summary>
    public event Action? BrushMoved;

    /// <summary>Where the brush stands on the ground; null when it is not shown.</summary>
    internal Vector3? BrushGround => Session is { Tool: EditTool.Brush, Terrain: not null } s && !looking && (pointerInside || dragKind == DragKind.Brush) ? s.CursorGround : null;
    internal BrushMode BrushMode { get; private set; }

    /// <summary>What a click would place, for the overlay.</summary>
    internal IReadOnlyList<BrushPlacement> BrushPreview { get; private set; } = [];

    /// <summary>The camera moved or turned: what is drawn over the picture follows.</summary>
    public event Action? CameraMoved;

    /// <summary>The move grid changed, or what it is drawn around.</summary>
    public event Action? GridMoved;

    /// <summary>What the grid is drawn around: what is moved, else the place under the mouse; null when it is not shown.</summary>
    internal Vector3? GridAt => Session is { GridOn: true, Terrain: not null } s && (s.Tool == EditTool.Move || s.IsPlacing)
        ? s.IsPlacing ? s.SelectionPivot() : drag is { Ended: false } ? s.GridPoint(drag.Objects[^1]) : s.EditableSelection() is { Length: > 0 } chosen ? s.GridPoint(chosen[^1]) : pointerInside ? s.CursorGround : null
        : null;

    private bool pointerInside, brushQueued;
    private (Vector3 At, float Yaw, float Pitch, float MapHeight) cameraShown;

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
        if (s.PlaceUnder(Eye(pos), Ray(pos), free: free) is not { } at)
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
        attached = true;
        Subscribe(Session);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (window is not null) window.Deactivated -= OnWindowLeft;
        window = null;
        attached = false;
        LetGoOfKeys();
        // Another tab came to the front mid-drag: keep what was done, as releasing the mouse would.
        if (dragKind == DragKind.Brush) EndBrush(cancel: false);
        else if (dragKind == DragKind.Corner) EndCorner(cancel: false);
        else if (dragKind == DragKind.Sculpt) EndSculpt(cancel: false);
        else if (dragKind == DragKind.Paint) EndPaint(cancel: false);
        else if (drag is not null) EndDragNow(cancel: false);
        looking = panning = leftDown = pointerInside = false;
        Subscribe(null);
    }

    /// <summary>Lets go of the picture. The compositor may still show its last frame, so that is waited for, but not here.</summary>
    private void StopPicture()
    {
        attachment++;
        initialized = frameQueued = false;
        _ = Dispose(swapchain, surface);
        (swapchain, surface, visual) = (null, null, null);

        static async Task Dispose(SharedSwapchain? chain, CompositionDrawingSurface? surface)
        {
            if (chain is not null) await chain.DisposeAsync();
            surface?.Dispose();
        }
    }

    /// <summary>Asks for the keyboard once the layout around this is done.</summary>
    private void TakeKeyboard()
    {
        if (Session is { } s) s.Shared.Coming = null;
        Dispatcher.UIThread.Post(() => Focus(), DispatcherPriority.Input);
    }

    private async Task StartPictureAsync(EditorSession s, int started)
    {
        try
        {
            var self = ElementComposition.GetElementVisual(this);
            if (self is null) return;
            compositor = self.Compositor;
            var interop = await compositor.TryGetCompositionGpuInterop();
            if (started != attachment) return; // hidden again meanwhile
            if (interop is null || !interop.SupportedImageHandleTypes.Contains(KnownPlatformGraphicsExternalImageHandleTypes.D3D11TextureGlobalSharedHandle))
            {
                s.Error(Tr("This graphics setup cannot show Direct3D 11 images in the window (no shared-texture support)."));
                s.IsLoading = false;
                return;
            }
            s.Shared.Start(interop.DeviceLuid is { Length: 8 } l ? BitConverter.ToInt64(l) : null);
            surface = compositor.CreateDrawingSurface();
            visual = compositor.CreateSurfaceVisual();
            visual.Size = new Vector2((float)Bounds.Width, (float)Bounds.Height);
            visual.Surface = surface;
            ElementComposition.SetElementChildVisual(this, visual);
            swapchain = new SharedSwapchain(s.Shared.Gpu!, interop, surface);
            initialized = true;
            RequestFrame();
        }
        catch (Exception ex)
        {
            s.Error((IsMap ? Tr("The map") : Tr("3D view")) + Tr(" could not start: ") + ex.Message);
            s.IsLoading = false;
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BoundsProperty)
        {
            FitMap();
            RequestFrame();
        }
        else if (change.Property == SessionProperty && attached)
            Subscribe(Session);
    }

    /// <summary>Works with a session from now on, or with none: while this is not on screen it does not.</summary>
    private void Subscribe(EditorSession? s)
    {
        if (subscribed == s) return;
        if (subscribed is not null)
        {
            StopPicture();
            subscribed.Shared.Detached(Kind);
            subscribed.PropertyChanged -= OnSessionChanged;
            subscribed.ViewChanged -= RequestFrame;
            subscribed.FocusRequested -= OnFocusRequested;
            subscribed.WholeTerrainRequested -= ViewWholeTerrain;
            subscribed.ObjectViewRequested -= OnObjectViewRequested;
            subscribed.ShownFindingChanged -= OnFindingMoved;
            subscribed.SelectionChanged -= OnSelectionChanged;
            subscribed.ObjectsChanged -= OnObjectsChanged;
            subscribed.Shared.Changed -= RequestFrame;
            subscribed.Shared.ViewRequested -= OnViewRequested;
            subscribed.BrushChanged -= QueueBrush;
            subscribed.LayersChanged -= QueueBrush;
            subscribed.ZoneChanged -= OnZonesMoved;
            subscribed.ZoneOutlineChanged -= OnZonesMoved;
            subscribed.SnappingChanged -= DragAgain;
            UnsubscribeSculpt(subscribed);
            UnsubscribeGround(subscribed);
            UnsubscribeFill(subscribed);
            UnsubscribeRivers(subscribed);
            UnsubscribeRoads(subscribed);
            UnsubscribeLines(subscribed);
            UnsubscribeNames(subscribed);
            UnsubscribeMeasure(subscribed);
            UnsubscribeAirfields(subscribed);
            UnsubscribeLinked(subscribed);
            if (IsMap) UnsubscribeMap(subscribed);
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
            s.Shared.Changed += RequestFrame;
            s.Shared.ViewRequested += OnViewRequested;
            s.BrushChanged += QueueBrush;
            s.LayersChanged += QueueBrush;
            s.ZoneChanged += OnZonesMoved;
            s.ZoneOutlineChanged += OnZonesMoved;
            s.SnappingChanged += DragAgain;
            SubscribeSculpt(s);
            SubscribeGround(s);
            SubscribeFill(s);
            SubscribeRivers(s);
            SubscribeRoads(s);
            SubscribeLines(s);
            SubscribeNames(s);
            SubscribeMeasure(s);
            SubscribeAirfields(s);
            SubscribeLinked(s);
            if (IsMap) SubscribeMap(s);
            s.Shared.Attached(Kind);
            FitMap();
            UpdateGizmo();
            if (s.Shared.Coming == Kind) TakeKeyboard();
            _ = StartPictureAsync(s, attachment);
        }
    }

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(EditorSession.Terrain))
        {
            EndDragNow(cancel: false);
            FitMap();
        }
        else if (e.PropertyName == nameof(EditorSession.Tool))
        {
            if (dragKind == DragKind.Brush) dragKind = DragKind.None; // the session ended the stroke
            if (dragKind is DragKind.Corner or DragKind.Sculpt or DragKind.Paint or DragKind.RoadPoint or DragKind.LinePoint or DragKind.Along or DragKind.MeasurePoint or DragKind.Airfield) dragKind = DragKind.None;
            LeaveMeasure();
            AirfieldHot = AirfieldSpot.None;
            OnAirfieldsMoved();
            UpdateGizmo();
            QueueBrush();
            Cursor = Cursor.Default;
            OnZonesMoved();
            OnSculptMoved();
            RoadHot = RoadSpot.None;
            (LineHot, ClosesLine) = (LineSpot.None, false);
            OnLinesMoved();
            OnRoadsChanged();
            OnLinkedMoved();
        }
        else if (e.PropertyName == nameof(EditorSession.IsPickingHeight))
        {
            OnSculptMoved();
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
        if (IsMap) OnMapChanged(); // it outlines what is selected
        UpdateGizmo();
        RequestFrame();
    }

    private void OnViewRequested(ViewKind kind, bool keyboard)
    {
        if (kind != Kind || !IsEffectivelyVisible) return; // one that comes to the front now takes it when it is there
        if (keyboard) TakeKeyboard();
        else Session!.Shared.Coming = null;
    }

    /// <summary>Objects moved, appeared or went: the gizmo follows.</summary>
    private void OnObjectsChanged(ObjectChange change)
    {
        if (IsMap && (change.Ground is { IsEmpty: false } || Session is { HasSelection: true })) OnMapChanged(); // the heights written on the map, and the outlines of what is selected
        UpdateGizmo();
        RequestFrame();
    }

    /// <summary>The gizmo stands on the selected objects that can be changed, when a tool other than Select is on.</summary>
    private void UpdateGizmo()
    {
        GridMoved?.Invoke();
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
        if (View is not { } view) return;
        if (g is null) gizmo.Hot = GizmoHandle.None;
        if (view.Gizmo == g) return;
        view.Gizmo = g;
        RequestFrame();
    }

    /// <summary>Looks at the whole terrain from the south-west, as the overview picture does.</summary>
    public void ViewWholeTerrain()
    {
        if (EditWorld is not { } world) return;
        if (IsMap) ShowWholeMap();
        else StartView.WholeTerrain(camera, world);
        RequestFrame();
    }

    private void OnFocusRequested(Vector3 target, float distance)
    {
        if (IsMap) { ShowOnMap(target, distance * 1.6f); return; }
        float pitch = Math.Min(camera.Pitch, -0.35f);
        camera.LookAt(target, camera.Yaw, pitch, distance);
        RequestFrame();
    }

    private void OnObjectViewRequested(int target)
    {
        if (Session is not { Terrain: { } t } s) return;
        if (IsMap) ShowOnMap(t.World.Objects[target].Position, 120);
        else ObjectView.LookAt(camera, t.World, s.Index, target);
        OnFindingMoved();
        RequestFrame();
    }

    /// <summary>What <see cref="CheckOverlay"/> draws lies elsewhere in the picture now.</summary>
    public event Action? FindingMoved;
    private void OnFindingMoved() => FindingMoved?.Invoke();

    public void RequestFrame()
    {
        if (!initialized) NoticeCamera(); // no picture, but what is drawn over it still follows
        if (initialized && !frameQueued && compositor is not null)
        {
            frameQueued = true;
            compositor.RequestCompositionUpdate(updateFrame);
        }
    }

    private void UpdateFrame()
    {
        frameQueued = false;
        if (!initialized || swapchain is null || visual is null || Session is not { Shared.Renderer: { } renderer }) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null || Bounds.Width < 2 || Bounds.Height < 2) return;

        double now = clock.Elapsed.TotalSeconds;
        float dt = (float)Math.Clamp(now - lastFrameTime, 0, 0.1);
        lastFrameTime = now;
        bool moving = Fly(dt);
        moving |= SculptOn(dt);
        PaintOn();
        NoticeCamera();
        if (IsMap) PrepareMap();
        else PrepareScene();

        visual.Size = new Vector2((float)Bounds.Width, (float)Bounds.Height);
        var size = PixelSize.FromSize(Bounds.Size, top.RenderScaling);
        var frameStart = clock.Elapsed.TotalMilliseconds;
        swapchain.Present(size, Session?.Settings.Graphics.Quality.Antialiasing ?? 4, target => renderer.Render(target, camera, scene, View!));
        UpdateStats(clock.Elapsed.TotalMilliseconds - frameStart, dt);
        if (Session is { IsBrush: true }) BrushMoved?.Invoke(); // the camera may have moved under it

        if (moving) RequestFrame();
    }

    /// <summary>Tells what is drawn over the picture when the camera moved.</summary>
    private void NoticeCamera()
    {
        var view = (camera.Position, camera.Yaw, camera.Pitch, camera.MapHeight);
        if (view == cameraShown) return;
        cameraShown = view;
        CameraMoved?.Invoke();
        if (!IsMap) Session?.Shared.RaiseSceneCameraMoved();
        if (Session is { IsZone: true }) OnZonesMoved();
        if (Session is { ShownFinding: not null }) OnFindingMoved();
    }

    private void UpdateStats(double cpuMs, float dt)
    {
        if (Session is not { } s) return;
        statsFrames++;
        statsGpuMs += cpuMs;
        statsTimer += dt;
        s.Shared.ReportModels();
        // The view's models first: thumbnails read the same disk. Checked every frame, so the last frame
        // after the last model arrived lets them go on.
        s.Thumbnails.Paused = (scene?.Objects.Models.Waiting ?? 0) > 0;
        if (statsTimer > 0.5 || statsFrames == 1)
        {
            var objects = scene?.Objects;
            int waiting = objects?.Models.Waiting ?? 0;
            s.StatsText = waiting > 0 ? Tr($"loading {waiting} models") : $"{statsGpuMs / statsFrames:0.0} ms";
            s.StatsTip = Tr($"{statsGpuMs / statsFrames:0.0} ms to draw a frame, {objects?.LastDrawn ?? 0:N0} objects in view\n{s.GpuText}");
            if (!IsMap) s.FrameText = Tr($"{statsGpuMs / statsFrames:0.0} ms a frame, {objects?.LastDrawn ?? 0:N0} objects in view, {s.Shared.GpuBytes / 1e6:N0} MB on the graphics card");
            statsTimer = 0;
            statsFrames = 0;
            statsGpuMs = 0;
        }
    }

    /// <summary>Moves the camera for held keys; true while it keeps moving.</summary>
    internal bool Fly(float dt)
    {
        if (keys.Count == 0 || dt <= 0) return false;
        if (IsMap) return FlyMap(dt);
        // As in Eden the camera stays at its height, or W with the view tilted down would run into the ground.
        var forward = Session is { KeepCameraHeight: false } ? camera.Forward : Vector3.Cross(camera.Right, Vector3.UnitY);
        var move = Vector3.Zero;
        // By key position, so the same keys fly on QWERTZ and AZERTY keyboards.
        if (Flies(StudioKey.Forward, PhysicalKey.ArrowUp)) move += forward;
        if (Flies(StudioKey.Back, PhysicalKey.ArrowDown)) move -= forward;
        if (Flies(StudioKey.Right, PhysicalKey.ArrowRight)) move += camera.Right;
        if (Flies(StudioKey.Left, PhysicalKey.ArrowLeft)) move -= camera.Right;
        if (Flies(StudioKey.Up)) move += Vector3.UnitY;
        if (Flies(StudioKey.Down)) move -= Vector3.UnitY;
        if (move.LengthSquared() < 1e-6f) return false; // two that cancel each other out
        float speed = FlyingSpeed() * (fast ? 4f : 1f);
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
        else if (Session is { IsFill: true } filling) FillMovedTo(filling, lastPointer);
        else if (Session is { IsRiver: true } rivers) RiverMovedTo(rivers, lastPointer);
        else if (Session is { IsSculpt: true } shaping) SculptMovedTo(shaping);
        else if (Session is { IsGround: true } painting) PaintMovedTo(painting);
        else if (Session is { IsZone: true } zones) ZoneMoved(zones, lastPointer);
        else if (Session is { IsRoads: true } roads) RoadMovedTo(roads, lastPointer);
        else if (Session is { IsLine: true } lines) LineMovedTo(lines, lastPointer);
        else if (Session is { IsNames: true } names) NameMovedTo(names, lastPointer);
        else if (Session is { IsMeasure: true } measuring) MeasureMovedTo(measuring, lastPointer);
        else if (Session is { IsAirfields: true } flying) AirfieldMovedTo(flying, lastPointer, false);
        else if (!leftDown) UpdateHot(lastPointer);
    }

    private KeyMap Keys => Session?.Keys ?? KeyMap.Default;

    /// <summary>The key for this is down, or the arrow for it.</summary>
    private bool Flies(StudioKey key, PhysicalKey arrow = PhysicalKey.None) => keys.Contains(Keys[key].Position) || arrow != PhysicalKey.None && keys.Contains(arrow);

    /// <summary>Metres a second, as the camera settings have it.</summary>
    internal float FlyingSpeed()
    {
        var s = Session?.Settings.Camera;
        return (s?.SlowNearGround == false ? 60 : Speed()) * (s?.Speed ?? 100) / 100;
    }

    /// <summary>Grows with the height above the ground: slow among houses, fast over the island.</summary>
    private float Speed()
    {
        float ground = scene?.World.Heights.Sample(camera.Position.X, camera.Position.Z) ?? 0;
        return Math.Clamp((camera.Position.Y - ground) * 0.8f, 8f, 3000f);
    }

    private void KeepAboveGround()
    {
        if (scene is null || IsMap) return;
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
        if (Session is { } pressed) pressed.Shared.MouseHeld = true;
        pressModifiers = e.KeyModifiers;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Alt)) altWithMouse = true;
        if (IsMap && (p.Properties.IsRightButtonPressed || p.Properties.IsMiddleButtonPressed)) { panning = true; e.Pointer.Capture(this); }
        else if (p.Properties.IsRightButtonPressed)
        {
            looking = true;
            BrushMoved?.Invoke(); // hidden while flying
            OnSculptMoved();
            OnRoadsMoved();
            OnLinesMoved();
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
            if (Session is { IsFill: true } filled)
            {
                FillPressed(filled, p.Position, e.KeyModifiers, e.ClickCount);
                e.Handled = true;
                return;
            }
            if (Session is { IsRiver: true } river)
            {
                RiverPressed(river, p.Position, e.KeyModifiers, e.ClickCount);
                e.Handled = true;
                return;
            }
            if (Session is { IsSculpt: true } ground)
            {
                SculptPressed(ground, p.Position, e.KeyModifiers);
                e.Handled = true;
                return;
            }
            if (Session is { IsGround: true } painted)
            {
                PaintPressed(painted, p.Position, e.KeyModifiers);
                e.Handled = true;
                return;
            }
            if (Session is { IsZone: true } z)
            {
                ZonePressed(z, p.Position, e.ClickCount);
                e.Handled = true;
                return;
            }
            if (Session is { IsRoads: true } r)
            {
                RoadPressed(r, p.Position, e.ClickCount);
                e.Handled = true;
                return;
            }
            if (Session is { IsLine: true } l)
            {
                LinePressed(l, p.Position, e.KeyModifiers, e.ClickCount);
                e.Handled = true;
                return;
            }
            if (Session is { IsNames: true } n)
            {
                NamePressed(n, p.Position, e.ClickCount);
                e.Handled = true;
                return;
            }
            if (Session is { IsMeasure: true } m)
            {
                MeasurePressed(m, p.Position, e.ClickCount);
                e.Handled = true;
                return;
            }
            if (Session is { IsAirfields: true } af)
            {
                AirfieldPressed(af, p.Position, e.ClickCount);
                e.Handled = true;
                return;
            }
            if (IsMap && e.ClickCount == 2 && GoToInScene(p.Position)) { leftDown = false; e.Pointer.Capture(null); e.Handled = true; return; }
            if (!IsMap && e.ClickCount == 2 && e.KeyModifiers == KeyModifiers.None && OpenLinked(p.Position)) { leftDown = false; e.Pointer.Capture(null); e.Handled = true; return; }
            // A handle under the pointer starts its drag at once; anything else waits to see click or drag.
            var handle = HandleAt(p.Position);
            if (handle != GizmoHandle.None) BeginHandleDrag(handle, p.Position, e.KeyModifiers.HasFlag(KeyModifiers.Alt));
        }
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (Session is { } let) let.Shared.MouseHeld = false;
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
                case DragKind.AreaCorner:
                    EndAreaCorner(cancel: false);
                    break;
                case DragKind.River:
                    EndRiver(cancel: false);
                    break;
                case DragKind.Sculpt:
                    EndSculpt(cancel: false);
                    break;
                case DragKind.Paint:
                    EndPaint(cancel: false);
                    break;
                case DragKind.RoadPoint:
                    EndRoadPoint(cancel: false);
                    break;
                case DragKind.LinePoint:
                    EndLinePoint(cancel: false);
                    break;
                case DragKind.Along:
                    EndAlongRoad(cancel: false);
                    break;
                case DragKind.Name:
                    EndName(cancel: false);
                    break;
                case DragKind.MeasurePoint:
                    EndMeasurePoint(cancel: false);
                    break;
                case DragKind.Airfield:
                    EndAirfield(cancel: false);
                    break;
                case DragKind.Box:
                    dragKind = DragKind.None;
                    MarqueeChanged?.Invoke(null);
                    BoxSelect(new Rect(pressPoint, pos).Normalize(), DrawnMode(e.KeyModifiers));
                    break;
                case DragKind.Lasso:
                    var around = lasso.ToArray();
                    EndLasso();
                    LassoSelect(around, DrawnMode(e.KeyModifiers));
                    break;
                default:
                    if (Point.Distance(pos, pressPoint) >= 4) break;
                    if (Session is { IsTransformTool: true }) Pick(pos, ModeFor(e.KeyModifiers));
                    else if (Session is { IsZone: true } zones) PickZone(zones);
                    else if (Session is { IsFill: true } areas) PickArea(areas);
                    else if (Session is { IsRiver: true } rivers) PickRiver(rivers);
                    else if (Session is { IsRoads: true } roads) PickRoad(roads);
                    else if (Session is { IsLine: true } lines) PickLine(lines);
                    break;
            }
            if (Session is { IsMeasure: true } points) UpdateMeasureHot(points, pos);
            else if (Session is { IsFill: true }) UpdateAreaHot(pos);
            else if (Session is { IsRiver: true }) UpdateRiverHot(pos);
            else if (Session is { IsAirfields: true } fields) UpdateAirfieldHot(fields, pos);
            else UpdateHot(pos);
        }
        if (e.InitialPressMouseButton == MouseButton.Right)
        {
            looking = false;
            if (IsMap) panning = false;
            if (Session is { IsBrush: true }) { UpdateCursor(pos); QueueBrush(); }
            if (Session is { IsObjects: false } or { IsLine: true }) { UpdateCursor(pos); OnSculptMoved(); OnRoadsMoved(); OnLinesMoved(); }
            if (Session is { IsMeasure: true } measuring) { UpdateCursor(pos); UpdateMeasureHot(measuring, pos); }
        }
        if (e.InitialPressMouseButton == MouseButton.Middle) panning = false;
        if (!looking && !panning && !leftDown) e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (Session is { } let) let.Shared.MouseHeld = false;
        // Another window or a menu took the mouse mid-drag: keep what was done, as releasing would.
        if (dragKind is DragKind.Handle or DragKind.Body) EndDragNow(cancel: false);
        if (dragKind == DragKind.Box) { dragKind = DragKind.None; MarqueeChanged?.Invoke(null); }
        if (dragKind == DragKind.Lasso) EndLasso();
        if (dragKind == DragKind.Brush) EndBrush(cancel: false);
        if (dragKind == DragKind.Corner) EndCorner(cancel: false);
        if (dragKind == DragKind.AreaCorner) EndAreaCorner(cancel: false);
        if (dragKind == DragKind.Sculpt) EndSculpt(cancel: false);
        if (dragKind == DragKind.Paint) EndPaint(cancel: false);
        if (dragKind == DragKind.RoadPoint) EndRoadPoint(cancel: false);
        if (dragKind == DragKind.LinePoint) EndLinePoint(cancel: false);
        if (dragKind == DragKind.Along) EndAlongRoad(cancel: false);
        if (dragKind == DragKind.Name) EndName(cancel: false);
        if (dragKind == DragKind.MeasurePoint) EndMeasurePoint(cancel: false);
        if (dragKind == DragKind.Airfield) EndAirfield(cancel: false);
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
        OnAreasMoved();
        OnSculptMoved();
        OnRoadsMoved();
        OnLinesMoved();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        pointerInside = false;
        if (Session is { IsMeasure: true } && dragKind == DragKind.None) LeaveMeasure();
        if (Session is { IsBrush: true }) QueueBrush();
        if (Session is { IsZone: true }) OnZonesMoved();
        OnAreasMoved();
        OnSculptMoved();
        OnRoadsMoved();
        OnLinesMoved();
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
            else if (dragKind == DragKind.Lasso && Point.Distance(pos, lasso[^1]) >= 3)
            {
                lasso.Add(pos);
                LassoChanged?.Invoke(lasso);
            }
        }
        else if (!looking && !panning)
        {
            UpdateHot(pos);
        }
        if (looking)
        {
            var mouse = Session?.Settings.Camera;
            float turn = 0.0035f * (mouse?.MouseSpeed ?? 100) / 100;
            camera.Yaw += (float)delta.X * turn;
            camera.Pitch -= (float)delta.Y * turn * (mouse?.SwapUpDown == true ? -1 : 1);
            camera.ClampPitch();
            RequestFrame();
        }
        else if (panning && IsMap)
        {
            ShiftMap(delta);
        }
        else if (panning)
        {
            float k = Speed() * 0.004f;
            camera.Position += (-camera.Right * (float)delta.X + camera.Up * (float)delta.Y) * k;
            KeepAboveGround();
            RequestFrame();
        }
        UpdateCursor(pos);
        if (Session is { GridOn: true, Tool: EditTool.Move, Selection.Count: 0 }) GridMoved?.Invoke();
        if (Session is { IsZone: true } zoning && !looking && !panning) ZoneMoved(zoning, pos);
        if (Session is { IsFill: true } filling) { if (!looking && !panning) FillMovedTo(filling, pos); }
        else if (Session is { IsRiver: true } rivers) { if (!looking && !panning) RiverMovedTo(rivers, pos); }
        else if (Session is { IsSculpt: true } shaping) SculptMovedTo(shaping);
        else if (Session is { IsGround: true } painting) PaintMovedTo(painting);
        if (Session is { IsRoads: true } roads && !looking && !panning) RoadMovedTo(roads, pos);
        if (Session is { IsLine: true } lines && !looking && !panning) { SetLineKeys(e.KeyModifiers); LineMovedTo(lines, pos); }
        if (Session is { IsNames: true } names && !looking && !panning) NameMovedTo(names, pos);
        if (Session is { IsMeasure: true } measuring) { if (looking || panning && !IsMap) LeaveMeasure(); else MeasureMovedTo(measuring, pos); }
        if (Session is { IsAirfields: true } flying && !looking && !panning) AirfieldMovedTo(flying, pos, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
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
        if (Session is { IsSculpt: true } && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            ResizeSculpt(e.Delta.Y);
            e.Handled = true;
            return;
        }
        if (Session is { IsGround: true } && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            ResizePaint(e.Delta.Y);
            e.Handled = true;
            return;
        }
        if (IsMap)
        {
            ZoomMap(e.Delta.Y, e.GetPosition(this));
            e.Handled = true;
            return;
        }
        if (scene is null) return;
        var pos = e.GetPosition(this);
        var dir = Ray(pos);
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
        var map = Keys;
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift) || e.Key is Key.LeftShift or Key.RightShift;
        fast = map.ShiftIsFaster ? shift : held.Contains(map[StudioKey.Faster].Position);
        if (!map.ShiftIsFaster && map.IsKey(StudioKey.Faster, e)) { e.Handled = true; return; }
        if (!looking && map.Is(StudioKey.Focus, e)) { Session?.FocusSelected(); e.Handled = true; return; }
        if (!looking && dragKind == DragKind.None && map.Is(StudioKey.SwitchView, e) && Session?.Shared is { } shared)
        {
            if (!repeat && !shared.SwitchHeld) shared.ShowView(IsMap ? ViewKind.Scene : ViewKind.Map);
            shared.SwitchHeld = true;
            e.Handled = true;
            return;
        }
        bool terrain = map.Is(StudioKey.Terrain, e), ground = map.Is(StudioKey.Ground, e), roadway = map.Is(StudioKey.Roads, e);
        if ((terrain || ground || roadway) && !looking && dragKind == DragKind.None && Session is { Terrain: not null } modes)
        {
            if (!repeat && terrain) modes.SwitchMode();
            else if (!repeat && ground) modes.SwitchGround();
            else if (!repeat) modes.SwitchRoads();
            e.Handled = true;
            return;
        }
        if (!looking && map.Is(StudioKey.Whole, e)) { ViewWholeTerrain(); e.Handled = true; return; }
        if (Session is not null)
        {
            // They work during a drag too, whatever that has held. Held down they switch once, not over and over.
            bool Pressed(StudioKey k) => map.Is(k, e) || map[k].Modifiers == KeyModifiers.None && map.IsKey(k, e) && e.KeyModifiers is KeyModifiers.Shift or KeyModifiers.Alt;
            if (Pressed(StudioKey.VerticalMode)) { if (!repeat) Session.StandOnGround = !Session.StandOnGround; e.Handled = true; return; }
            if (Pressed(StudioKey.SurfaceSnapping)) { if (!repeat) Session.SnapToSurfaces = !Session.SnapToSurfaces; e.Handled = true; return; }
        }
        DragWith(e.Key, down: true);
        if (Session is { IsLine: true } lining) LineKeysChanged(lining, e.Key, down: true);
        if (e.Key == Key.Escape && Session is not null)
        {
            if (dragKind is DragKind.Handle or DragKind.Body) EndDragNow(cancel: true);
            else if (dragKind == DragKind.Box) { dragKind = DragKind.None; leftDown = false; MarqueeChanged?.Invoke(null); }
            else if (dragKind == DragKind.Lasso) { leftDown = false; EndLasso(); }
            else if (dragKind == DragKind.Brush) { leftDown = false; EndBrush(cancel: true); }
            else if (dragKind == DragKind.Corner) { leftDown = false; EndCorner(cancel: true); }
            else if (dragKind == DragKind.AreaCorner) { leftDown = false; EndAreaCorner(cancel: true); }
            else if (dragKind == DragKind.River) { leftDown = false; EndRiver(cancel: true); }
            else if (dragKind == DragKind.Sculpt) { leftDown = false; EndSculpt(cancel: true); }
            else if (dragKind == DragKind.Paint) { leftDown = false; EndPaint(cancel: true); }
            else if (dragKind == DragKind.RoadPoint) { leftDown = false; EndRoadPoint(cancel: true); }
            else if (dragKind == DragKind.LinePoint) { leftDown = false; EndLinePoint(cancel: true); }
            else if (dragKind == DragKind.Along) { leftDown = false; EndAlongRoad(cancel: true); }
            else if (dragKind == DragKind.Name) { leftDown = false; EndName(cancel: true); }
            else if (dragKind == DragKind.MeasurePoint) { leftDown = false; EndMeasurePoint(cancel: true); }
            else if (dragKind == DragKind.Airfield) { leftDown = false; EndAirfield(cancel: true); }
            else if (Session.IsPickingHeight) Session.IsPickingHeight = false;
            else if (Session.IsFill) { Session.AreaEscape(); if (Session.IsFill) UpdateAreaHot(lastPointer); }
            else if (Session.IsRiver) { Session.RiverEscape(); if (Session.IsRiver) UpdateRiverHot(lastPointer); }
            else if (Session.IsSculpt) Session.SwitchMode();
            else if (Session.IsPicking) Session.IsPicking = false;
            else if (Session.IsGround) Session.SwitchGround();
            else if (Session.IsRoads) Session.RoadEscape();
            else if (Session.IsZone) Session.ZoneEscape();
            else if (Session.IsLine) Session.LineEscape();
            else if (Session.IsNames) Session.NamesEscape();
            else if (Session.IsMeasure) { Session.MeasureEscape(); if (Session.IsMeasure) UpdateMeasureHot(Session, lastPointer); }
            else if (Session.IsAirfields) { Session.AirfieldEscape(); if (Session.IsAirfields) UpdateAirfieldHot(Session, lastPointer); }
            else if (Session.IsBrush) Session.Tool = EditTool.Select;
            else if (Session.IsEditingPrefab && !Session.HasSelection) _ = Session.LeavePrefabEditAsync();
            else if (Session.FullScreen && !Session.HasSelection) Session.FullScreen = false;
            else Session.ClearSelection();
            e.Handled = true;
            return;
        }
        if (Session is { IsZone: true } zones && !looking && dragKind == DragKind.None && e.KeyModifiers == KeyModifiers.None && ZoneKey(zones, e)) { e.Handled = true; return; }
        if (Session is { IsFill: true } areas && FillKey(areas, e)) { e.Handled = true; return; }
        if (Session is { IsRiver: true } watering && RiverKey(watering, e)) { e.Handled = true; return; }
        if (Session is { IsSculpt: true } heights && SculptKey(heights, e)) { e.Handled = true; return; }
        if (Session is { IsGround: true } surfaces && PaintKey(surfaces, e)) { e.Handled = true; return; }
        if (Session is { IsRoads: true } roads && RoadKey(roads, e)) { e.Handled = true; return; }
        if (Session is { IsLine: true } lines && LineKey(lines, e)) { e.Handled = true; return; }
        if (Session is { IsNames: true } names && NameKey(names, e)) { e.Handled = true; return; }
        if (Session is { IsMeasure: true } measuring && MeasureKey(measuring, e)) { e.Handled = true; return; }
        if (Session is { IsAirfields: true } flying && AirfieldKey(flying, e)) { e.Handled = true; return; }
        if (Session is { IsEditingPrefab: true } prefab && LinkedKey(prefab, e)) { e.Handled = true; return; }
        if (e.Key == Key.Delete && !looking && dragKind == DragKind.None && Session is not null) { Session.DeleteSelection(); e.Handled = true; return; }
        if (Session is { IsBrush: true })
        {
            SetBrushMode(e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.Key is Key.LeftCtrl or Key.RightCtrl, shift);
            // The two keys right of P, whatever is printed on them.
            if (!looking && e.PhysicalKey is PhysicalKey.BracketLeft or PhysicalKey.BracketRight)
            {
                ResizeBrush(e.PhysicalKey == PhysicalKey.BracketRight ? 1 : -1);
                e.Handled = true;
                return;
            }
        }
        if (dragKind == DragKind.None && Session is { IsObjects: true } s && map.ToolIndex(e) is >= 0 and var tool)
        {
            s.Tool = (EditTool)tool;
            e.Handled = true;
            return;
        }
        // Ctrl+S saves and Ctrl+D copies: neither flies, not even when Ctrl is let go first.
        if (map.IsFlyKey(e.PhysicalKey) && e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift)
        {
            if (!repeat)
            {
                if (keys.Count == 0) lastFrameTime = clock.Elapsed.TotalSeconds;
                keys.Add(e.PhysicalKey);
                if (Session is { IsBrush: true }) SetBrushMode(ctrl: false, shift);
                RequestFrame();
            }
            e.Handled = true;
        }
    }

    /// <summary>A key pressed while a panel had the keyboard. True when it is one of the scene's, which has the keyboard from then on.</summary>
    internal bool TakeKey(KeyEventArgs e)
    {
        if (!Keys.WorksAnywhere(e) || !IsEffectivelyVisible) return false;
        Focus();
        OnKeyDown(e);
        return e.Handled;
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (Session is { } session && Keys.IsKey(StudioKey.SwitchView, e)) session.Shared.SwitchHeld = false;
        if (e.Key is Key.LeftAlt or Key.RightAlt && altWithMouse)
        {
            // Windows opens the menu bar when Alt is let go; after Alt+drag that is not what was meant.
            altWithMouse = false;
            if (TopLevel.GetTopLevel(this) is { } top)
                foreach (var menu in top.GetVisualDescendants().OfType<Menu>()) menu.Close();
            Focus();
            e.Handled = true;
        }
        held.Remove(e.PhysicalKey);
        fast = Keys.ShiftIsFaster ? e.KeyModifiers.HasFlag(KeyModifiers.Shift) && e.Key is not (Key.LeftShift or Key.RightShift) : held.Contains(Keys[StudioKey.Faster].Position);
        keys.Remove(e.PhysicalKey);
        DragWith(e.Key, down: false);
        if (Session is { IsLine: true } lining) LineKeysChanged(lining, e.Key, down: false);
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

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        Session?.Shared.Use(Kind);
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
        var (eye, dir) = (Eye(pos), Ray(pos));
        var hit = world.Heights.Raycast(eye, dir, 100_000f);
        Session.ShowCursor(hit);
        Session.CursorGround = hit;
        Session.CursorRay = (eye, dir);
    }

    private static SelectMode ModeFor(KeyModifiers m) =>
        m.HasFlag(KeyModifiers.Control) ? SelectMode.Toggle : m.HasFlag(KeyModifiers.Shift) ? SelectMode.Add : SelectMode.Replace;

    /// <summary>With a box or a lasso Ctrl only takes out: what lies between would come in otherwise.</summary>
    private static SelectMode DrawnMode(KeyModifiers m) => ModeFor(m) is SelectMode.Toggle ? SelectMode.Remove : ModeFor(m);

    /// <summary>The open terrain (editing works on it even while the 3D scene is still being built).</summary>
    private TerrainWorld? EditWorld => Session?.Terrain?.World;

    private Vector3 Ray(Point pos) => camera.RayDirection((float)pos.X, (float)pos.Y, (float)Bounds.Width, (float)Bounds.Height);

    /// <summary>Where the ray through a pixel starts: at the camera, on the map above the place.</summary>
    private Vector3 Eye(Point pos) => camera.RayOrigin((float)pos.X, (float)pos.Y, (float)Bounds.Width, (float)Bounds.Height);

    /// <summary>The gizmo handle under a pointer, if the gizmo is shown.</summary>
    private GizmoHandle HandleAt(Point pos)
    {
        if (View?.Gizmo is not { } g || Bounds.Width < 2) return GizmoHandle.None;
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
            if (drag is not null && DragPoint(GizmoHandle.Centre, drag, Eye(from), Ray(from), free: false) is { } h)
            {
                dragKind = DragKind.Body;
                dragHandle = GizmoHandle.Centre;
                dragStart = h;
                dragFrom = (Eye(from), Ray(from));
                dragBy = (s.SeaLevel, s.SnapToSurfaces);
                gizmo.Hot = GizmoHandle.Centre;
                return;
            }
            if (drag is not null) { s.CancelDrag(drag); drag = null; }
        }
        if (s is { IsSelect: true, UsesLasso: true })
        {
            dragKind = DragKind.Lasso;
            lasso.Clear();
            lasso.Add(from);
            LassoChanged?.Invoke(lasso);
            return;
        }
        dragKind = DragKind.Box;
        MarqueeChanged?.Invoke(new Rect(from, from));
    }

    private void EndLasso()
    {
        dragKind = DragKind.None;
        lasso.Clear();
        LassoChanged?.Invoke(null);
    }

    private void BeginHandleDrag(GizmoHandle handle, Point pos, bool copy)
    {
        if (Session is not { } s) return;
        var d = s.BeginDrag(copy);
        if (d is null) return;
        var start = DragPoint(handle, d, Eye(pos), Ray(pos), free: false);
        if (start is null && handle is not (GizmoHandle.Ring or GizmoHandle.Uniform))
        {
            s.CancelDrag(d);
            return;
        }
        drag = d;
        dragKind = DragKind.Handle;
        dragHandle = handle;
        dragStart = start ?? d.Pivot;
        dragFrom = (Eye(pos), Ray(pos));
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
        var (eye, dir) = (Eye(pos), Ray(pos));
        if (MathF.Abs(dir.Y) > 1e-3f)
        {
            float t = (origin.Y - eye.Y) / dir.Y;
            if (t > 0)
            {
                var p = eye + dir * t;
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
        GridMoved?.Invoke();
        if (dragKind is DragKind.Handle or DragKind.Body) ContinueDrag(dragPointer, dragModifiers);
    }

    /// <summary>How many metres some pixels are at the gizmo.</summary>
    private float Metres(float pixels, Vector3 at) => camera.MetersPerPixel(at, Math.Max(1, (float)Bounds.Height)) * pixels;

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
                var p = DragPoint(dragHandle, drag, Eye(pos), Ray(pos), free);
                if (p is null) return;
                var delta = p.Value - dragStart;
                bool body = dragHandle == GizmoHandle.Centre, vertical = dragHandle == GizmoHandle.AxisY;
                if (body) delta.Y = 0;
                // The arrows along the ground move by exactly as much as they are drawn: nothing pulls at them.
                float reach = vertical ? Math.Clamp(Metres(8, drag.Origin), 0.05f, 0.4f) : body || dragHandle == GizmoHandle.Plane ? Math.Clamp(Metres(16, drag.Origin), 0.25f, 1) : 0;
                Vector2? along = dragHandle switch { GizmoHandle.AxisX => Vector2.UnitX, GizmoHandle.AxisZ => Vector2.UnitY, _ => null };
                s.DragMove(drag, delta, vertical, invertSnap, body && s.StandOnGround ? p.Value.Y : null, reach, free, along);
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
        if (box.Width >= 2 && box.Height >= 2) SelectWhere(box.Contains, mode);
    }

    /// <summary>The same with a line drawn around them; where it crosses itself, what is enclosed twice is outside.</summary>
    private void LassoSelect(Point[] around, SelectMode mode)
    {
        var line = new DiGii.TerrainStudio.Zones.Outline([.. around.Select(p => new Vector2((float)p.X, (float)p.Y))]);
        SelectWhere(p => line.Contains(new Vector2((float)p.X, (float)p.Y)), mode);
    }

    private void SelectWhere(Func<Point, bool> inside, SelectMode mode)
    {
        if (EditWorld is not { } world || Session is not { } s) return;
        var list = new List<int>();
        if (View!.ShowObjects)
        {
            float w = (float)Bounds.Width, h = (float)Bounds.Height;
            var vp = camera.ViewProjection(w / h);
            float range = IsMap ? float.PositiveInfinity : View.ObjectDrawDistance;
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
                if (inside(new Point(x, y)) && s.Takes(k)) list.Add(k);
            }
        }
        s.TakeDrawn(list, mode);
    }

    /// <summary>The object under a pointer (in front of the ground), or null.</summary>
    private int? PickAt(Point pos)
    {
        if (EditWorld is not { } world || View is not { ShowObjects: true } view) return null;
        var (eye, dir) = (Eye(pos), Ray(pos));
        var ground = world.Heights.Raycast(eye, dir, 100_000f);
        float maxDistance = ground is { } g ? Vector3.Distance(g, eye) + 1f : 20_000f;
        return ObjectPicker.Pick(world, eye, dir, IsMap ? maxDistance : Math.Min(maxDistance, view.ObjectDrawDistance), takes: Session is { } s ? s.Takes : null)?.Index ?? (IsMap && SmallNear(world, eye) is { } small && Session?.Takes(small) != false ? small : null);
    }

    private void Pick(Point pos, SelectMode mode)
    {
        if (Session is not { } s) return;
        if (PickAt(pos) is int k) s.Select([k], mode);
        else if (mode == SelectMode.Replace) s.ClearSelection();
    }
}
