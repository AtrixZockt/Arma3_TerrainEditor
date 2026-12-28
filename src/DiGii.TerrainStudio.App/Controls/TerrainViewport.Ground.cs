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
        if (s.IsPicture && modifiers.HasFlag(KeyModifiers.Control) && s.Picture.Tool is (PictureTool.Colour or PictureTool.Copy))
        {
            if (s.Picture.Tool == PictureTool.Copy) s.SetCopySource(new(at.X, at.Z));
            else s.PickPictureColour(at);
            leftDown = false;
            return;
        }
        if (!s.IsPicture && modifiers.HasFlag(KeyModifiers.Control) && s.Paint.Tool is (SurfaceTool.Paint or SurfaceTool.Fill or SurfaceTool.Roads))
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
        if (Session is { IsPicture: true, IsPainting: false } p)
        {
            p.Picture.Radius *= (float)Math.Pow(1.15, steps);
            p.PaintEdited();
            return;
        }
        if (Session is not { IsPainting: false, IsFill: false } s || s.Paint.Tool is SurfaceTool.Fill or SurfaceTool.Everywhere) return;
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
        if (s.IsPicture)
        {
            if (Keys.ToolIndex(e) is not (>= 0 and var at)) return false;
            if (at < PictureSettings.Tools.Count) s.SetPictureTool(PictureSettings.Tools[at]);
            return true;
        }
        if (e.Key == Key.Enter && s.Paint.Tool == SurfaceTool.Everywhere) { _ = s.ApplyRulesAsync(); return true; }
        if (Keys.ToolIndex(e) is not (>= 0 and var tool)) return false;
        if (tool < SurfaceSettings.Tools.Count) s.SetSurfaceTool(SurfaceSettings.Tools[tool]);
        return true; // 8 and 9 have nothing to do here
    }

    /// <summary>What both views draw of the painted surfaces.</summary>
    private void PrepareGround(EditorSession s, Rendering.ViewSettings view)
    {
        view.PaintSatellite = s.Paint.ColourSatellite;
        view.ShowTiles = s.IsGround && !s.IsPicture && s.Paint.Tiles;
        if (s.IsGround) view.Ground = s.IsPicture ? Rendering.GroundColour.Satellite : s.Paint.Ground;
        // The map shows the plain picture, unless it is being painted as it looks in the game.
        view.AsInGame = s.IsPicture ? !s.Picture.Only : !IsMap && s.Settings.Graphics.Quality.AsInGame;
        view.ShowPlants = !IsMap && s.ShowPlants;
        if (view.AsInGame || view.ShowPlants) s.Shared.WantGameLook();
    }
}
