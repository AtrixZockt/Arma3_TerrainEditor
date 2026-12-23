using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Checks;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>
/// Shows over the 3D image why something was found, where the image alone does not: the road an object stands on (the
/// scene does not draw roads yet), and the box of one that is under the ground or has no model.
/// </summary>
public sealed class CheckOverlay : Control
{
    private static readonly IPen BoxLine = new Pen(new SolidColorBrush(Color.Parse("#FF9D3C")).ToImmutable(), 1.6).ToImmutable();
    private static readonly (int, int)[] Edges = [(0, 1), (1, 3), (3, 2), (2, 0), (4, 5), (5, 7), (7, 6), (6, 4), (0, 4), (1, 5), (2, 6), (3, 7)];

    private TerrainViewport? viewport;

    public CheckOverlay()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    public TerrainViewport? Viewport
    {
        get => viewport;
        set
        {
            if (viewport is not null) viewport.FindingMoved -= InvalidateVisual;
            viewport = value;
            if (viewport is not null) viewport.FindingMoved += InvalidateVisual;
        }
    }

    public override void Render(DrawingContext context)
    {
        if (viewport is not { Session: { ShownFinding: { } finding, Terrain.World: { } world } session } v || !session.Selection.Contains(finding.Object)) return;
        float w = (float)Bounds.Width, h = (float)Bounds.Height;
        var o = world.Objects[finding.Object];
        if (finding.Kind is CheckKind.PlantOnRoad or CheckKind.BuildingOnRoad or CheckKind.ObjectOnRoad && !v.ShowsRoads && world.Roads is { } roads)
            BrushOverlay.DrawRoads(context, roads.Near(o.Position.X, o.Position.Z, 70), world.Heights, v.Camera, w, h);
        if (finding.Kind is not (CheckKind.Buried or CheckKind.MissingModel)) return;
        var m = world.Models[o.ModelIndex];
        Vector3 min = m.BoundsMin ?? new Vector3(-0.5f), max = m.BoundsMax ?? new Vector3(0.5f);
        var corners = new Vector2?[8];
        for (int i = 0; i < 8; i++)
            corners[i] = v.Camera.WorldToScreen(Vector3.Transform(new Vector3((i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z), o.Transform), w, h);
        foreach (var (a, b) in Edges)
            if (corners[a] is { } p && corners[b] is { } q) context.DrawLine(BoxLine, new Point(p.X, p.Y), new Point(q.X, q.Y));
    }
}
