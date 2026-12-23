using System.Numerics;
using Avalonia;
using Avalonia.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Editing;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>
/// The Ground mode: the left button paints surfaces. Ctrl picks the surface under the mouse, Shift takes painting back, Ctrl and
/// the wheel change the size. The ring is that of the Terrain mode.
/// </summary>
public sealed partial class TerrainViewport
{
    private Vector2 paintAt;
    private bool paintWaiting;

    private void SubscribeGround(EditorSession s)
    {
        s.PaintChanged += OnSculptChanged;
        s.SurfacesChanged += OnSculptChanged;
    }

    private void UnsubscribeGround(EditorSession s)
    {
        s.PaintChanged -= OnSculptChanged;
        s.SurfacesChanged -= OnSculptChanged;
    }

    private void PaintPressed(EditorSession s, Point pos, KeyModifiers modifiers)
    {
        UpdateCursor(pos);
        if (s.CursorGround is not { } at) return;
        if (modifiers.HasFlag(KeyModifiers.Control) && s.Paint.Tool is (SurfaceTool.Paint or SurfaceTool.Fill or SurfaceTool.Roads))
        {
            s.PickSurface(at);
            leftDown = false;
            return;
        }
        s.BeginPaint(at, modifiers.HasFlag(KeyModifiers.Shift) && keys.Count == 0); // it means faster while flying
        if (!s.IsPainting) return; // a patch is filled with the click
        dragKind = DragKind.Paint;
        (paintAt, paintWaiting) = (new(at.X, at.Z), false);
        OnSculptMoved();
        RequestFrame();
    }

    /// <summary>The mouse moved in the Ground mode; the brush follows with the next frame.</summary>
    private void PaintMovedTo(EditorSession s)
    {
        if (dragKind == DragKind.Paint)
        {
            if (s.CursorGround is { } at) (paintAt, paintWaiting) = (new(at.X, at.Z), true);
            if (!initialized) PaintOn(); // no picture, so no frames that would do it
            else RequestFrame();
        }
        OnSculptMoved();
    }

    internal void PaintOn()
    {
        if (dragKind != DragKind.Paint || Session is not { } s) return;
        if (!s.IsPainting) { dragKind = DragKind.None; return; } // something else ended it: undo, a save
        if (!paintWaiting) return;
        paintWaiting = false;
        s.PaintTo(paintAt);
    }

    private void EndPaint(bool cancel)
    {
        if (!cancel) PaintOn(); // what the mouse did since the last frame
        dragKind = DragKind.None;
        paintWaiting = false;
        if (cancel) Session?.CancelPaint();
        else Session?.EndPaint();
        OnSculptMoved();
        RequestFrame();
    }

    /// <summary>A wider or narrower brush, in steps of 15 %.</summary>
    private void ResizePaint(double steps)
    {
        if (Session is not { IsPainting: false } s || s.Paint.Tool is SurfaceTool.Fill or SurfaceTool.Everywhere) return;
        s.Paint.Radius *= (float)Math.Pow(1.15, steps);
        s.PaintEdited();
    }

    /// <summary>Keys of the Ground mode; true when it was one.</summary>
    private bool PaintKey(EditorSession s, KeyEventArgs e)
    {
        if (looking || dragKind != DragKind.None) return false;
        if (e.PhysicalKey is PhysicalKey.BracketLeft or PhysicalKey.BracketRight)
        {
            ResizePaint(e.PhysicalKey == PhysicalKey.BracketRight ? 1 : -1);
            return true;
        }
        if (e.Key == Key.Delete) return true; // the objects that are selected are out of sight here
        if (e.Key == Key.Enter && s.Paint.Tool == SurfaceTool.Everywhere) { _ = s.ApplyRulesAsync(); return true; }
        if (e.KeyModifiers != KeyModifiers.None) return false;
        if (SceneKeys.SurfaceToolFor(e.PhysicalKey) is { } tool) { s.SetSurfaceTool(tool); return true; }
        return SceneKeys.HeightToolFor(e.PhysicalKey) is not null; // 7 and 8 have nothing to do here
    }

    /// <summary>What both views draw of the painted surfaces.</summary>
    private void PrepareGround(EditorSession s, Rendering.ViewSettings view)
    {
        view.PaintSatellite = s.Paint.ColourSatellite;
        view.ShowTiles = s.IsGround && s.Paint.Tiles;
        if (s.IsGround) view.Ground = s.Paint.Ground;
    }
}
