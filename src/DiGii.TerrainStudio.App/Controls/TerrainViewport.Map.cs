using System.ComponentModel;
using System.Numerics;
using Avalonia;
using Avalonia.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Rendering;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>
/// The view as a map: straight from above with north on top. Every tool works as in the scene; only the camera is moved
/// differently. The right or middle mouse button shifts the map, the wheel zooms about the cursor, W A S D shift it and the
/// keys for up and down zoom. A double-click sends the camera of the scene there.
/// </summary>
public sealed partial class TerrainViewport
{
    /// <summary>This is the map and not the scene. Set once, in the view's XAML.</summary>
    public bool IsMap { get; init; }

    /// <summary>Something the map writes over the picture changed: its options, the selection, the camera of the scene.</summary>
    public event Action? MapChanged;
    private void OnMapChanged() => MapChanged?.Invoke();

    /// <summary>The closest the map goes, in metres from bottom to top.</summary>
    private const float ClosestMap = 12;

    private void SubscribeMap(EditorSession s)
    {
        s.Map.PropertyChanged += OnMapOptions;
        s.Shared.SceneCameraMoved += OnMapChanged;
    }

    private void UnsubscribeMap(EditorSession s)
    {
        s.Map.PropertyChanged -= OnMapOptions;
        s.Shared.SceneCameraMoved -= OnMapChanged;
    }

    private void OnMapOptions(object? sender, PropertyChangedEventArgs e)
    {
        PrepareMap();
        OnMapChanged();
        if (Session is { IsBrush: true }) QueueBrush(); // roads the map shows are not drawn by the brush
        OnFindingMoved();
        RequestFrame();
    }

    /// <summary>Metres per pixel of this control (which are not those of the screen when Windows enlarges everything).</summary>
    internal float MapScale => camera.MapHeight / Math.Max(1, (float)Bounds.Height);

    /// <summary>The roads are drawn already.</summary>
    internal bool ShowsRoads => IsMap && Session is { } s && (s.Map.Roads || s.IsRoads);

    /// <summary>The metres from bottom to top that show all of the terrain.</summary>
    private float WholeMap(TerrainWorld world) =>
        world.SizeMeters * 1.04f * Math.Max(1, (float)(Bounds.Height / Math.Max(1, Bounds.Width)));

    private void ShowWholeMap()
    {
        if (Session is not { } s) return;
        s.Shared.MapShowsAll = true;
        FitMap();
    }

    /// <summary>Keeps the whole terrain in view when that was asked for, whatever the size of the view.</summary>
    private void FitMap()
    {
        if (!IsMap || Session is not { Shared.MapShowsAll: true } || EditWorld is not { } world || Bounds.Height < 2) return;
        camera.LookDown(world.SizeMeters / 2, world.SizeMeters / 2, WholeMap(world));
        RequestFrame();
    }

    /// <summary>Shows a part of the map: around a place, so many metres from bottom to top.</summary>
    internal void ShowOnMap(Vector3 at, float metres)
    {
        if (Session is not { } s || EditWorld is not { } world) return;
        s.Shared.MapShowsAll = false;
        camera.LookDown(Math.Clamp(at.X, 0, world.SizeMeters), Math.Clamp(at.Z, 0, world.SizeMeters), Math.Clamp(metres, ClosestMap, WholeMap(world) * 1.5f));
        RequestFrame();
    }

    /// <summary>Shows where the camera of the scene stands.</summary>
    public void ShowSceneCamera()
    {
        if (Session is { } s) ShowOnMap(s.Shared.SceneCamera.Position, Math.Min(camera.MapHeight, 1500));
    }

    /// <summary>One press of the buttons for closer and further away: about the middle.</summary>
    public void ZoomMap(double steps) => ZoomMap(steps, new Point(Bounds.Width / 2, Bounds.Height / 2));

    /// <summary>Closer or further away; what is under the pointer stays there.</summary>
    private void ZoomMap(double steps, Point about)
    {
        if (EditWorld is null) return;
        var before = Eye(about);
        float metres = camera.MapHeight * (float)Math.Pow(1.25, -steps);
        ShowOnMap(camera.Position, metres);
        var after = Eye(about);
        ShowOnMap(camera.Position + before - after, camera.MapHeight);
        PointAgain();
    }

    private void ShiftMap(Point pixels) =>
        ShowOnMap(camera.Position + new Vector3(-(float)pixels.X, 0, (float)pixels.Y) * MapScale, camera.MapHeight);

    /// <summary>The keys that fly in the scene shift the map; up and down zoom.</summary>
    private bool FlyMap(float dt)
    {
        var move = Vector3.Zero;
        if (keys.Contains(PhysicalKey.W) || keys.Contains(PhysicalKey.ArrowUp)) move.Z++;
        if (keys.Contains(PhysicalKey.S) || keys.Contains(PhysicalKey.ArrowDown)) move.Z--;
        if (keys.Contains(PhysicalKey.D) || keys.Contains(PhysicalKey.ArrowRight)) move.X++;
        if (keys.Contains(PhysicalKey.A) || keys.Contains(PhysicalKey.ArrowLeft)) move.X--;
        float zoom = (keys.Contains(SceneKeys.Up) ? 1 : 0) - (keys.Contains(SceneKeys.Down) ? 1 : 0);
        if (move == Vector3.Zero && zoom == 0) return false;
        if (move != Vector3.Zero) move = Vector3.Normalize(move);
        dt *= fast ? 3 : 1;
        ShowOnMap(camera.Position + move * (camera.MapHeight * 0.7f * dt), camera.MapHeight * MathF.Exp(zoom * 1.3f * dt));
        PointAgain();
        return true;
    }

    /// <summary>A double-click: the camera of the scene goes there. False on a handle and beside the terrain.</summary>
    private bool GoToInScene(Point pos)
    {
        if (Session is not { } s || HandleAt(pos) != GizmoHandle.None) return false;
        UpdateCursor(pos);
        if (s.CursorGround is not { } ground) return false;
        s.Shared.LookAtInScene(ground);
        return true;
    }

    private const float SmallReach = 5; // pixels

    /// <summary>
    /// From far out a house is a dot that is hard to hit, so a click beside it counts too. Only for what was built: the
    /// map keeps those large enough to see, while a click into a forest would pick some tree.
    /// </summary>
    private int? SmallNear(TerrainWorld world, Vector3 at)
    {
        float reach = SmallReach * MapScale;
        if (reach < 1) return null;
        int? best = null;
        float nearest = reach * reach;
        for (int k = 0; k < world.Objects.Count; k++)
        {
            var o = world.Objects[k];
            float x = o.Transform.M41 - at.X, z = o.Transform.M43 - at.Z, d = x * x + z * z;
            if (d >= nearest || o.Deleted || (uint)o.Layer < (uint)world.Layers.Count && !world.Layers[o.Layer].Visible) continue;
            if (world.Models[o.ModelIndex].Category is ObjectCategory.Tree or ObjectCategory.Bush or ObjectCategory.Rock) continue;
            (best, nearest) = (k, d);
        }
        return best;
    }

    /// <summary>Puts the options into what the renderer draws. The contour lines follow the scale.</summary>
    private void PrepareMap()
    {
        if (!IsMap || Session is not { } s || View is not { } view || EditWorld is not { } world) return;
        var o = s.Map;
        view.Ground = o.Ground;
        view.GroundStops = StopsOf(o.Ground, world);
        PrepareGround(s, view);
        view.ShowWater = view.Ground is GroundColour.Satellite or GroundColour.Textures;
        view.ShowObjects = o.Objects;
        view.MapShapes = o.Shapes;
        view.ShowGrid = o.Grid;
        view.ContourStep = o.Contours ? GroundStop.ContourStepFor(MapScale) : 0;
    }

    internal static IReadOnlyList<GroundStop> StopsOf(GroundColour ground, TerrainWorld world) =>
        ground == GroundColour.Slope ? GroundStop.Slopes : GroundStop.Heights(world.Heights.MinHeight, world.Heights.MaxHeight);
}
