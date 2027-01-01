using System.Numerics;
using CommunityToolkit.Mvvm.ComponentModel;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>Shaping the ground: the height brushes and their strokes. The layers they work on are in EditorSession.HeightLayers.cs.</summary>
public sealed partial class EditorSession
{
    private HeightStroke? sculpt;
    private bool sculptUnsaved;
    private EditTool objectsTool = EditTool.Move; // the one to come back to

    /// <summary>The height brushes' settings; call <see cref="SculptEdited"/> after changing them.</summary>
    public SculptSettings Sculpt => Settings.Sculpt;

    /// <summary>The left mouse button shapes the ground: the Terrain mode.</summary>
    public bool IsSculpt => Tool == EditTool.Sculpt;

    /// <summary>A brush, one of its settings, or what the scene shows while shaping changed.</summary>
    public event Action? SculptChanged;

    /// <summary>What the brush did or why it cannot; shown in the status bar.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StatusText), nameof(StatusIsWarning), nameof(StatusIsError))] private string sculptText = "";

    /// <summary>The first brush lowers instead of raising, without a key held.</summary>
    [ObservableProperty] private bool sculptLowers;
    partial void OnSculptLowersChanged(bool value) => SculptChanged?.Invoke();

    /// <summary>The next click in the scene gives the height to flatten to.</summary>
    [ObservableProperty] private bool isPickingHeight;

    /// <summary>A stroke is being made.</summary>
    public bool IsSculpting => sculpt is not null;

    /// <summary>Between shaping the ground and the tool for objects used before (T).</summary>
    public void SwitchMode() => Tool = IsSculpt ? objectsTool : EditTool.Sculpt;

    public void SetHeightTool(HeightTool tool)
    {
        EndSculpt();
        IsPickingHeight = false;
        SculptLowers = false;
        Tool = EditTool.Sculpt;
        if (Sculpt.Tool == tool) return;
        LeaveFill();
        LeaveRivers();
        Sculpt.Tool = tool;
        SculptText = "";
        FillToolChanged();
        RiverToolChanged();
        SculptEdited();
    }

    public void SculptEdited()
    {
        Sculpt.Clamp();
        sculptUnsaved = true;
        SculptChanged?.Invoke();
        ViewChanged?.Invoke();
    }

    /// <summary>Writes the brushes to the settings file if they changed since.</summary>
    public void SaveSculpt()
    {
        if (!sculptUnsaved) return;
        sculptUnsaved = false;
        Settings.Save();
    }

    private void LeaveSculpt()
    {
        EndSculpt();
        CommitHeights();
        SaveSculpt();
        IsPickingHeight = false;
        SculptText = "";
    }

    private void ForgetSculpt()
    {
        sculpt = null;
        lastRamp = null;
        ForgetHeights();
        SculptText = "";
    }

    /// <summary>Why the brush cannot work now, or null.</summary>
    public string? SculptProblem(HeightTool tool)
    {
        if (Terrain is not { } t) return Tr("No terrain open");
        if (ActiveHeightLayer is not { } layer) return tool == HeightTool.Restore ? Tr("Nothing to restore: the ground is as it was imported") : null;
        if (layer.Locked) return Tr($"Height layer {layer.Name} is locked");
        if (!layer.Visible) return Tr($"Height layer {layer.Name} is hidden");
        if (layer.Strength <= 0) return Tr($"Height layer {layer.Name} has a strength of 0 %");
        return null;
    }

    /// <summary>The mouse button went down: a stroke starts. The first one on a terrain makes the layer it goes into.</summary>
    /// <param name="ctrl">Lowers instead of raising, and the other way round.</param>
    /// <param name="shift">Smooths, whatever the tool.</param>
    public bool BeginSculpt(Vector3 ground, bool ctrl = false, bool shift = false)
    {
        if (Terrain is not { } t || History is null) return false;
        if (IsFill || IsRiver) return false;
        FinishPending();
        var tool = shift && Sculpt.Tool != HeightTool.Ramp ? HeightTool.Smooth : Sculpt.Tool;
        if (SculptProblem(tool) is { } problem)
        {
            Warn(problem + ".");
            SculptText = problem;
            return false;
        }
        sculpt = StrokeWith(Sculpt.Brush(tool, SculptLowers ^ ctrl));
        sculpt.Begin(new(ground.X, ground.Z));
        rampFrom = new(ground.X, ground.Z);
        SculptText = "";
        return true;
    }

    private HeightStroke StrokeWith(HeightBrush brush)
    {
        var world = Terrain!.World;
        var create = HeightLayers.Count == 0 ? new HeightLayer { Id = world.HeightLayers.Select(l => l.Id).DefaultIfEmpty().Max() + 1, Name = Tr("By hand") } : null;
        sculptBrush = brush;
        return new HeightStroke(world, Index, brush, ActiveHeightIndex, Sculpt.Protection, Sculpt.ObjectsFollow, create);
    }

    /// <summary>The brush goes on to a place, or stays there; some seconds passed since the last time.</summary>
    public void SculptTo(Vector2 at, double seconds)
    {
        if (sculpt is not { } s || Terrain is not { } t) return;
        var area = s.Move(at, seconds);
        rampTo = at;
        if (!area.IsEmpty) ObjectsChanged?.Invoke(new ObjectChange(s.Moved.ToArray(), Ground: area));
        if (CursorGround is { } g)
        {
            // The ground moves below a mouse that stands still.
            CursorGround = g with { Y = t.World.Heights.SurfaceHeight(g.X, g.Z) };
            ShowCursor(CursorGround);
        }
        if (s.RampMade is not null) RampChanged?.Invoke();
    }

    /// <summary>The mouse button was let go: the stroke is one undo step.</summary>
    public void EndSculpt()
    {
        if (sculpt is not { } s) return;
        sculpt = null; // first: recording it tells listeners, who may ask
        KeepStroke(s);
        SaveSculpt();
    }

    private void KeepStroke(HeightStroke s)
    {
        if (s.Finish() is not { } edit || History is null)
        {
            if (sculptBrush.Tool == HeightTool.Ramp) RampChanged?.Invoke();
            return;
        }
        lastRamp = s.RampMade is { } made ? new RampStep(edit, sculptBrush, rampFrom, rampTo, made) : null;
        History.Record(edit, edit.Change);
        int n = edit.ObjectCount;
        SculptText = n == 0 ? edit.Name : Tr($"{edit.Name}: {n:N0} object{(n == 1 ? "" : "s")} went along");
        RampChanged?.Invoke();
    }

    /// <summary>Escape during a stroke: as if it had not begun.</summary>
    public void CancelSculpt()
    {
        if (sculpt is not { } s || Terrain is not { } t) return;
        sculpt = null;
        if (s.Finish() is { } edit) ObjectsChanged?.Invoke(edit.Revert(t.World));
        RampChanged?.Invoke();
        SculptText = "";
    }

    /// <summary>Takes the height to flatten to from the ground.</summary>
    public void PickHeight(Vector3 ground)
    {
        if (IsFill)
        {
            IsPickingHeight = false;
            EditArea(a => a with { Height = MathF.Round(ground.Y, 2), OwnHeight = true });
            return;
        }
        Sculpt.Height = MathF.Round(ground.Y, 2);
        Sculpt.FixedHeight = true;
        IsPickingHeight = false;
        SculptText = Tr($"Flattens to {ground.Y:0.0} m");
        SculptEdited();
    }

    // ---- The ramp made last: its ends can still be given other heights ----

    private sealed record RampStep(IEdit Edit, HeightBrush Brush, Vector2 From, Vector2 To, (float From, float To, float Length) Made);
    private RampStep? lastRamp;
    private HeightBrush sculptBrush = new();
    private Vector2 rampFrom, rampTo;

    /// <summary>The ramp being drawn or drawn last has other ends, or there is none any more.</summary>
    public event Action? RampChanged;

    /// <summary>The heights of the ends and the length of the ramp being drawn, or of the last one while it is the newest step.</summary>
    public (float From, float To, float Length)? Ramp => sculpt is not null ? sculpt.RampMade : lastRamp is { } r && History?.Last == r.Edit ? r.Made : null;

    /// <summary>Where the ramp being drawn starts.</summary>
    internal Vector2? RampStart => sculpt is not null && sculptBrush.Tool == HeightTool.Ramp ? rampFrom : null;

    /// <summary>Draws the last ramp again between other heights.</summary>
    public void SetRamp(float from, float to)
    {
        if (sculpt is not null || lastRamp is not { } r || History is null || History.Last != r.Edit) return;
        History.Undo();
        if (SculptProblem(HeightTool.Ramp) is not null) return;
        var s = StrokeWith(r.Brush with { Height = from, EndHeight = to });
        (rampFrom, rampTo) = (r.From, r.To);
        s.Begin(r.From);
        s.Move(r.To, 0);
        KeepStroke(s);
    }
}
