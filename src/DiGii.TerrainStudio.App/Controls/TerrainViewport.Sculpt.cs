using System.Numerics;
using Avalonia;
using Avalonia.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Rendering;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>
/// The Terrain mode: the left button shapes the ground for as long as it is down, also while the mouse stands still. Ctrl
/// lowers (or picks the height to flatten to), Shift smooths, Ctrl and the wheel change the size.
/// </summary>
public sealed partial class TerrainViewport
{
    /// <summary>The height brush, what it shows or the ground below it changed.</summary>
    public event Action? SculptMoved;
    private void OnSculptMoved() => SculptMoved?.Invoke();

    private Vector2 sculptAt; // stays while the mouse does: the ground that rises below it would pull the brush along
    private bool sculptStepped;

    /// <summary>Where the brush of the Terrain or the Ground mode stands; null when it is not shown.</summary>
    internal Vector3? SculptGround => Session is { Terrain: not null } s && (s.IsSculpt || s.IsGround) && !looking && !(panning && !IsMap) && (pointerInside || dragKind is DragKind.Sculpt or DragKind.Paint) ? s.CursorGround : null;

    private void SubscribeSculpt(EditorSession s)
    {
        s.SculptChanged += OnSculptChanged;
        s.HeightLayersChanged += OnSculptMoved;
    }

    private void UnsubscribeSculpt(EditorSession s)
    {
        s.SculptChanged -= OnSculptChanged;
        s.HeightLayersChanged -= OnSculptMoved;
    }

    private void OnSculptChanged()
    {
        OnSculptMoved();
        RequestFrame();
    }

    private void SculptPressed(EditorSession s, Point pos, KeyModifiers modifiers)
    {
        UpdateCursor(pos);
        if (s.CursorGround is not { } at) return;
        bool ctrl = modifiers.HasFlag(KeyModifiers.Control), shift = modifiers.HasFlag(KeyModifiers.Shift) && keys.Count == 0; // it means faster while flying
        if (s.IsPickingHeight || ctrl && s.Sculpt.Tool == HeightTool.Flatten)
        {
            s.PickHeight(at);
            leftDown = false;
            return;
        }
        if (!s.BeginSculpt(at, ctrl && s.Sculpt.Tool == HeightTool.Raise, shift)) return;
        dragKind = DragKind.Sculpt;
        sculptAt = new(at.X, at.Z);
        sculptStepped = false;
        lastFrameTime = clock.Elapsed.TotalSeconds;
        OnSculptMoved();
        RequestFrame();
    }

    /// <summary>The mouse moved during a stroke.</summary>
    private void SculptMovedTo(EditorSession s)
    {
        if (dragKind == DragKind.Sculpt)
        {
            if (s.CursorGround is { } at) sculptAt = new(at.X, at.Z);
            if (!initialized) SculptOn(1 / 60f); // no picture, so no frames that would do it
        }
        OnSculptMoved();
    }

    /// <summary>The brush works on for the time that passed; true while it does.</summary>
    internal bool SculptOn(float seconds)
    {
        if (dragKind != DragKind.Sculpt || Session is not { } s) return false;
        if (!s.IsSculpting) { dragKind = DragKind.None; return false; } // something else ended it: undo, a save
        s.SculptTo(sculptAt, seconds);
        sculptStepped = true;
        KeepAboveGround();
        OnSculptMoved();
        return true;
    }

    private void EndSculpt(bool cancel)
    {
        if (!cancel)
        {
            // What the mouse did since the last frame; a click too quick for one still does a little.
            float since = initialized ? (float)Math.Clamp(clock.Elapsed.TotalSeconds - lastFrameTime, 0, 0.1) : 0;
            SculptOn(sculptStepped ? since : MathF.Max(since, 1 / 60f));
        }
        dragKind = DragKind.None;
        if (cancel) Session?.CancelSculpt();
        else Session?.EndSculpt();
        OnSculptMoved();
        RequestFrame();
    }

    /// <summary>A wider or narrower brush, in steps of 15 %.</summary>
    private void ResizeSculpt(double steps)
    {
        if (Session is not { IsSculpting: false, IsFill: false, IsRiver: false } s) return;
        s.Sculpt.Radius *= (float)Math.Pow(1.15, steps);
        s.SculptEdited();
    }

    /// <summary>Keys of the Terrain mode; true when it was one.</summary>
    private bool SculptKey(EditorSession s, KeyEventArgs e)
    {
        if (looking || dragKind != DragKind.None) return false;
        if (e.PhysicalKey is PhysicalKey.BracketLeft or PhysicalKey.BracketRight)
        {
            ResizeSculpt(e.PhysicalKey == PhysicalKey.BracketRight ? 1 : -1);
            return true;
        }
        if (e.Key == Key.Delete) return true; // the objects that are selected are out of sight here
        if (Keys.ToolIndex(e) is not (>= 0 and var tool)) return false;
        if (Enum.IsDefined((HeightTool)tool)) s.SetHeightTool((HeightTool)tool);
        return true;
    }

    /// <summary>The scene shows the ground by height or slope only while it is being shaped.</summary>
    internal void PrepareScene()
    {
        if (IsMap || Session is not { } s || View is not { } view || EditWorld is not { } world) return;
        bool shaping = s.IsSculpt;
        var o = s.Sculpt;
        view.Ground = shaping ? o.Ground : GroundColour.Satellite;
        view.ShowSatellite = !s.IsObjects || s.ShowSatellite;
        PrepareGround(s, view);
        view.ContourStep = 0;
        if (s.IsRoads && s.RoadDefaults.Ground != GroundColour.Satellite) (view.Ground, view.GroundStops) = (s.RoadDefaults.Ground, StopsOf(s.RoadDefaults.Ground, world));
        if (!shaping) return;
        view.GroundStops = StopsOf(o.Ground, world);
        if (!o.Contours) return;
        // By how far away the middle of the picture is: closer up the lines stand for smaller steps.
        var middle = world.Heights.Raycast(camera.Position, camera.Forward, 20_000) ?? camera.Position + camera.Forward * MathF.Max(50, camera.Position.Y * 2);
        view.ContourStep = GroundStop.ContourStepFor(camera.MetersPerPixel(middle, Math.Max(1, (float)Bounds.Height)));
    }
}
