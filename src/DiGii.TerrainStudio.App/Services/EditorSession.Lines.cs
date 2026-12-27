using System.Numerics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats.Models;
using DiGii.TerrainStudio.Lines;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Roads;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>What the left mouse button does with the line tool.</summary>
public enum LineMode
{
    /// <summary>Picks lines, moves their points and gates, and adds points.</summary>
    Edit,
    /// <summary>Sets the points of a new line, one click each.</summary>
    Draw,
    /// <summary>Drags a new line out along a road.</summary>
    AlongRoad,
}

/// <summary>How many of what a line has on the ground.</summary>
public readonly record struct LineCount(int Main, int Short, int Gates, int Posts, int Wires)
{
    public int All => Main + Short + Gates + Posts + Wires;
}

/// <summary>
/// Lines: walls, fences, power lines and rows of trees. The panel and the scene change a copy of the line; once a change is finished
/// it goes into the terrain as one undo step, together with the objects that were set along it.
/// </summary>
public sealed partial class EditorSession
{
    /// <summary>The road has to be dragged along this far for a line beside it.</summary>
    private const float LeastAlong = 5;

    private readonly List<Vector2> lineDrawing = new();
    private ObjectLine? line;
    private LineRecipe? lineRecipe;
    private string? lineStep; // changes not in the terrain yet, and what their undo step is called
    private DispatcherTimer? lineTimer;
    private (int Road, float Start, float Now, int Side)? along;

    public bool IsLine => Tool == EditTool.Line;

    [ObservableProperty] private LineMode lineMode;

    /// <summary>What the line tool has to say; shown in the status bar.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StatusText), nameof(StatusIsWarning), nameof(StatusIsError))] private string lineText = "";

    public IReadOnlyList<ObjectLine> LineList => Terrain?.World.Lines ?? [];

    /// <summary>The line worked on, with what was changed just now; null when none is picked.</summary>
    public ObjectLine? SelectedLine => line;

    /// <summary>The point of <see cref="SelectedLine"/> picked last: an index into its handles, or -1.</summary>
    public int SelectedLinePoint { get; private set; } = -1;

    /// <summary>The opening of <see cref="SelectedLine"/> picked last, or -1.</summary>
    public int SelectedGap { get; private set; } = -1;

    /// <summary>The points set so far of the line being drawn.</summary>
    public IReadOnlyList<Vector2> LineDrawing => lineDrawing;

    /// <summary>The way beside a road that is being dragged out.</summary>
    public Vector2[]? AlongWay { get; private set; }

    /// <summary>Another line was picked, or lines, their settings or their objects changed.</summary>
    public event Action? LinesChanged;

    /// <summary>Only what the scene shows changed: a point moved or was picked, the line drawn grew.</summary>
    public event Action? LineOutlineChanged;

    private bool HasLineChanges => lineStep is not null;

    /// <summary>The objects are set again after each change.</summary>
    public bool ResetLines
    {
        get => Settings.ResetLines;
        set
        {
            if (Settings.ResetLines == value) return;
            Settings.ResetLines = value;
            Settings.Save();
            OnPropertyChanged();
        }
    }

    /// <summary>Points of walls go where whole pieces fill the sides.</summary>
    public bool WholePieces
    {
        get => Settings.WholePieces;
        set
        {
            if (Settings.WholePieces == value) return;
            Settings.WholePieces = value;
            Settings.Save();
            OnPropertyChanged();
        }
    }

    partial void OnLineModeChanged(LineMode value)
    {
        CommitLine();
        DropLineDrawing();
        if (value != LineMode.Edit) SelectLine(0);
        LineText = "";
        LinesChanged?.Invoke();
        LineOutlineChanged?.Invoke();
    }

    private void DropLineDrawing()
    {
        lineDrawing.Clear();
        (along, AlongWay) = (null, null);
    }

    private void LeaveLines()
    {
        CommitLine();
        LineMode = LineMode.Edit;
        LineText = "";
    }

    private void ForgetLines()
    {
        lineTimer?.Stop();
        lineStep = null;
        line = null;
        lineRecipe = null;
        lengths = null;
        SelectedLinePoint = SelectedGap = -1;
        DropLineDrawing();
        LineMode = LineMode.Edit;
        LineText = "";
        LinesChanged?.Invoke();
    }

    // ---- Picking ----

    /// <summary>Works on another line; 0 = on none.</summary>
    public void SelectLine(int id, int point = -1, int gap = -1)
    {
        if ((line?.Id ?? 0) != id)
        {
            CommitLine();
            TakeLine(id);
            LineText = "";
        }
        SelectedLinePoint = line is not null && (uint)point < (uint)line.Handles.Length ? point : -1;
        SelectedGap = line is not null && (uint)gap < (uint)line.Gaps.Count ? gap : -1;
        LinesChanged?.Invoke();
        LineOutlineChanged?.Invoke();
    }

    private void TakeLine(int id)
    {
        if (line is not null) lineRecipe = line.Recipe; // the next one drawn gets the same
        line = id == 0 ? null : LineList.FirstOrDefault(l => l.Id == id);
        if (line is not null) lineRecipe = line.Recipe;
        if (line is null || SelectedLinePoint >= line.Handles.Length) SelectedLinePoint = -1;
        if (line is null || SelectedGap >= line.Gaps.Count) SelectedGap = -1;
    }

    /// <summary>The line nearest to a place on the map, within so many metres.</summary>
    public (ObjectLine Line, Vector2 At)? LineNear(Vector2 place, float reach)
    {
        (ObjectLine, Vector2)? found = null;
        float best = reach;
        foreach (var l in LineList)
        {
            if (l.Way is not { Length: > 1 } way) continue;
            var (at, distance, _) = RoadLines.Nearest(way, place);
            if (distance <= best) (best, found) = (distance, (l, at));
        }
        return found;
    }

    /// <summary>An edit, undo or redo changed lines or objects: what is shown follows.</summary>
    private void LinesChangedBy(ObjectChange change)
    {
        if (change.Lines) TakeLine(line?.Id ?? 0);
        if (!change.Lines && !change.Structure && !change.Layers) return;
        LinesChanged?.Invoke();
        if (change.Lines) LineOutlineChanged?.Invoke();
    }

    /// <summary>How many of what a line has on the ground now.</summary>
    public LineCount CountLine(ObjectLine of)
    {
        if (Terrain is not { World: { } world }) return default;
        var r = of.Recipe;
        var set = r.Kind == LineKind.Wired ? WireSet.All.FirstOrDefault(s => s.Name == r.Wires) : null;
        var kinds = new Dictionary<int, int>();
        int KindOf(int model)
        {
            string path = world.Models[model].Path;
            bool Is(string? p) => p is not null && string.Equals(ModelLibrary.Normalize(p), path, StringComparison.OrdinalIgnoreCase);
            return Is(set?.Wire) || Is(set?.SideWire) ? 4 : r.Kind != LineKind.Joined ? 0 : r.Pieces.Any(p => Is(p.Path)) ? 0 : Is(r.Short) ? 1 : Is(r.Gate) ? 2 : Is(r.Post) ? 3 : 0;
        }
        var n = new int[5];
        foreach (var o in world.Objects)
        {
            if (o.Zone != of.Id || o.Deleted) continue;
            if (!kinds.TryGetValue(o.ModelIndex, out int kind)) kinds[o.ModelIndex] = kind = KindOf(o.ModelIndex);
            n[kind]++;
        }
        return new(n[0], n[1], n[2], n[3], n[4]);
    }

    /// <summary>"58 long and 3 short pieces, 1 gate, 7 posts", "19 trees", "13 poles, 12 wires".</summary>
    public static string CountText(ObjectLine of, LineCount n)
    {
        static string Some(int count, string one, string? many = null) => Texts.Some(count, one, many);
        var parts = new List<string>();
        switch (of.Recipe.Kind)
        {
            case LineKind.Wired:
                parts.Add(Some(n.Main, "pole"));
                if (n.Wires > 0) parts.Add(Some(n.Wires, "wire"));
                break;
            case LineKind.Spaced:
                var category = of.Recipe.Pieces.Select(p => ModelLibrary.Classify(p.Path)).Distinct().ToList() is [var only] ? only : ObjectCategory.Other;
                parts.Add(category switch { ObjectCategory.Tree => Some(n.Main, "tree"), ObjectCategory.Bush => Some(n.Main, "bush", "bushes"), _ => Some(n.Main, "object") });
                break;
            default:
                parts.Add(n.Short > 0 ? Tr($"{n.Main.ToString("N0", Inv)} long and {Some(n.Short, "short piece")}") : Some(n.Main, "piece"));
                if (n.Gates > 0) parts.Add(Some(n.Gates, "gate"));
                if (n.Posts > 0) parts.Add(Some(n.Posts, "post"));
                break;
        }
        return string.Join(", ", parts);
    }

    // ---- What a line is made of ----

    /// <summary>What the next line is made of: the recipe of the line picked, else the one used last.</summary>
    public LineRecipe LineRecipeInUse => line?.Recipe ?? (lineRecipe ??= Settings.LineRecipes.FirstOrDefault() ?? LineRecipe.Ready[0]);

    /// <summary>The saved recipe the one in use came from, or null when it was not saved.</summary>
    public LineRecipe? SavedLineRecipe => FindLineRecipe(LineRecipeInUse.Name);

    public LineRecipe? FindLineRecipe(string name) => name.Length == 0 ? null : Settings.LineRecipes.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Gives the line picked another recipe, or the next one drawn. A line that still has the name of its recipe gets the new one's.</summary>
    public void UseLineRecipe(LineRecipe recipe, string step)
    {
        if (line is null)
        {
            lineRecipe = recipe;
            LinesChanged?.Invoke();
            LineOutlineChanged?.Invoke();
            return;
        }
        CommitLine(); // what was changed just before is a step of its own
        string was = line.Recipe.Name;
        bool named = was.Length > 0 && line.Name.StartsWith(was, StringComparison.OrdinalIgnoreCase) && line.Name.AsSpan(was.Length).Trim() is var rest && (rest.Length == 0 || int.TryParse(rest, out _));
        ChangeLine(l => l with { Recipe = recipe, Name = named && recipe.Name.Length > 0 && recipe.Name != was ? UniqueLineName(recipe.Name, l.Id) : l.Name }, step);
        CommitLine();
    }

    public void SaveLineRecipeAs(string name)
    {
        name = name.Trim();
        if (name.Length == 0) return;
        var saved = LineRecipeInUse with { Name = name };
        int at = Settings.LineRecipes.FindIndex(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));
        if (at >= 0) Settings.LineRecipes[at] = saved;
        else Settings.LineRecipes.Add(saved);
        Settings.Save();
        lineRecipe = saved;
        if (line is not null) ChangeLine(l => l with { Recipe = saved });
        LinesChanged?.Invoke();
    }

    /// <summary>One from a file joins the saved ones; it does not take the place of another.</summary>
    public void AddLineRecipe(LineRecipe recipe)
    {
        string name = recipe.Name;
        for (int i = 2; FindLineRecipe(recipe.Name) is not null; i++) recipe = recipe with { Name = $"{name} {i}" };
        Settings.LineRecipes.Add(recipe);
        Settings.Save();
        Info(Tr($"Added the line recipe {recipe.Name}"));
        LinesChanged?.Invoke();
    }

    public void DeleteLineRecipe(string name)
    {
        if (Settings.LineRecipes.RemoveAll(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)) == 0) return;
        Settings.Save();
        LinesChanged?.Invoke();
    }

    /// <summary>A model by its path, or null when it cannot be placed.</summary>
    internal ModelInfo? LineModel(string path) => Terrain is null ? null : BrushModel(new BrushItem { Path = path, Name = "" }) is { HasBounds: true } m ? m : null;

    /// <summary>The ends of a model that is set in rows; its faces may still have to be read (<see cref="WithSurfaces"/>).</summary>
    private PieceEnds.Ends? LineEnds(ModelInfo m)
    {
        if (Terrain is not { Drive: { } drive }) return null;
        if (surfaces is null)
        {
            surfaces = new SurfaceReader(drive);
            surfaces.Arrived += OnSurfacesArrived;
        }
        var s = surfaces.Get(m, out bool ready);
        guessed |= !ready;
        return PieceEnds.Of(m, s);
    }

    /// <summary>Reads what is not known yet of the pieces that are set end to end.</summary>
    private void PrepareLines(IEnumerable<LineRecipe> recipes)
    {
        var models = recipes.Where(r => r.Kind == LineKind.Joined).SelectMany(r => r.Pieces.Select(p => p.Path).Append(r.Short)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Select(LineModel).OfType<ModelInfo>().ToList();
        if (models.Count > 0) WithSurfaces(() => { foreach (var m in models) LineEnds(m); });
    }

    private (LineRecipe Of, (WholePieces Pieces, float? Gate)? Known)? lengths;

    /// <summary>The lengths of the pieces and the gate of a recipe, or null when it is not set end to end.</summary>
    private (WholePieces Pieces, float? Gate)? LengthsOf(LineRecipe r)
    {
        if (Terrain is not { } t || r.Kind != LineKind.Joined) return null;
        if (lengths is { } known && known.Of.SameAs(r)) return known.Known;
        PrepareLines([r]);
        var found = new LinePlacer(t.World.Heights, LineModel, LineEnds).Lengths(r);
        lengths = (r, found);
        return found;
    }

    /// <summary>How wide an opening of the line picked is: its gate's width, where it has one.</summary>
    public float GapWidth(LineRecipe r, LineGap gap) => LengthsOf(r)?.Gate ?? gap.Width;

    // ---- Changing ----

    /// <summary>
    /// Changes the line worked on. It goes into the terrain after a short pause, so dragging a slider is one undo step and the
    /// objects are not set at every pixel.
    /// </summary>
    public void ChangeLine(Func<ObjectLine, ObjectLine> change, string? step = null)
    {
        if (line is null || History is null) return;
        var changed = change(line);
        changed = changed with { Recipe = changed.Recipe.Clamped() };
        if (changed.SameAs(line)) return;
        if (Terrain is { } t) changed = LineWork.Beside(t.World, changed);
        line = changed;
        bool first = lineStep is null;
        lineStep = step ?? lineStep ?? Tr("Change line ") + line.Name;
        if (first) RaiseHistoryState();
        lineTimer ??= new DispatcherTimer(ZonePause, DispatcherPriority.Background, (_, _) => CommitLine()) { IsEnabled = false };
        lineTimer.Stop();
        lineTimer.Start();
        LinesChanged?.Invoke();
        LineOutlineChanged?.Invoke();
    }

    /// <summary>The recipe of the line picked is changed, or without one that of the next line.</summary>
    public void ChangeLineRecipe(Func<LineRecipe, LineRecipe> change, string? step = null)
    {
        if (line is not null) { ChangeLine(l => l with { Recipe = change(l.Recipe) }, step); return; }
        lineRecipe = change(LineRecipeInUse).Clamped();
        LinesChanged?.Invoke();
        LineOutlineChanged?.Invoke();
    }

    /// <summary>Puts what was changed into the terrain now, as one undo step.</summary>
    public void CommitLine()
    {
        lineTimer?.Stop();
        if (lineStep is not { } step) return;
        lineStep = null;
        if (line is not { } l) return;
        var before = LineList.FirstOrDefault(o => o.Id == l.Id);
        if (before is null || before.SameAs(l)) { RaiseHistoryState(); return; } // changed and changed back
        RecordLine(step, l, set: ResetLines && !before.SetsAs(l));
    }

    /// <summary>Sets the objects of the line picked again, whether anything changed or not.</summary>
    public void SetLineAgain()
    {
        if (line is not { } l) return;
        lineTimer?.Stop();
        lineStep = null;
        RecordLine(Tr("Set ") + l.Name + Tr(" again"), l, set: true);
    }

    private LineWork Worker(Steps steps) => new(Terrain!.World, Index, LineModel, LineEnds, steps.Do, steps.Done);

    /// <summary>One line as the terrain is to have it, with its objects when <paramref name="set"/>. False when a locked layer is in the way.</summary>
    private bool RecordLine(string step, ObjectLine changed, bool set)
    {
        if (Terrain is not { } t || History is null) return false;
        FinishPending();
        PrepareLines([changed.Recipe]);
        bool stale = !set && LineList.FirstOrDefault(l => l.Id == changed.Id) is { } was && !was.SetsAs(changed);
        LineWork? work = null;
        string? problem = null;
        Record(step, steps =>
        {
            work = Worker(steps);
            problem = set ? work.Problem(changed) : null;
            if (problem is not null && problem.StartsWith(Tr("Layer"), StringComparison.Ordinal)) return; // it stays as it was
            if (set && problem is null) work.Set(changed);
            else steps.Do(ChangeLines.Set("", t.World, changed));
        });
        TakeLine(line?.Id ?? 0);
        LinesChanged?.Invoke();
        LineOutlineChanged?.Invoke();
        if (problem is not null) LineText = problem;
        else if (work?.Result is { } result) LineText = LineSummary(changed, work, result);
        else LineText = stale ? Tr("Press Enter to set its objects again") : "";
        return problem is null;
    }

    private string LineSummary(ObjectLine of, LineWork work, LineResult result)
    {
        string text = $"{of.Name}: {CountText(of, CountLine(of))}";
        if (work.Cleared > 0) text += Tr($", {work.Cleared.ToString("N0", Inv)} {(work.Cleared == 1 ? Tr("plant or rock") : Tr("plants and rocks"))} cleared");
        if (work.Kept > 0) text += Tr($", {work.Kept.ToString("N0", Inv)} stay in locked or hidden layers");
        if (result.Notes.Count > 0) text += ". " + result.Notes[0] + (result.Notes.Count > 1 ? Tr($" (and {result.Notes.Count - 1} more)") : "");
        return text;
    }

    /// <summary>The metres of openings between two corners: their gates are not filled with pieces.</summary>
    private float OpenBetween(ObjectLine of, int side)
    {
        var way = of.Way;
        float from = 0;
        for (int i = 1; i <= side; i++) from += Vector2.Distance(way[i - 1], way[i]);
        float to = from + Vector2.Distance(way[side], way[side + 1]);
        return of.Gaps.Where(g => g.At >= from && g.At <= to).Sum(g => GapWidth(of.Recipe, g));
    }

    /// <summary>Moves the point picked; of a line beside a road the end along that road.</summary>
    /// <param name="free">Shift: not to where whole pieces fit.</param>
    public void MoveLinePoint(Vector2 to, bool free = false)
    {
        if (line is not { } l || Terrain is not { } t || (uint)SelectedLinePoint >= (uint)l.Handles.Length) return;
        int k = SelectedLinePoint;
        if (l.Follow is { } f)
        {
            if (RoadList.FirstOrDefault(r => r.Id == f.Road) is not { } r) return;
            float at = RoadLines.Along(r.Line, to), length = r.Length;
            var moved = k == 0 ? f with { From = at < 2 ? 0 : Math.Min(at, (f.To ?? length) - LeastAlong) } : f with { To = at > length - 2 ? null : Math.Max(at, f.From + LeastAlong) };
            line = LineWork.Beside(t.World, l with { Follow = moved });
        }
        else
        {
            to = Inside(to, t.World.Heights);
            if (WholePieces && !free && LengthsOf(l.Recipe) is { } known)
            {
                int n = l.Points.Length;
                (Vector2, float)? before = k > 0 ? (l.Points[k - 1], OpenBetween(l, k - 1)) : l.IsRing ? (l.Points[n - 1], OpenBetween(l, n - 1)) : null;
                (Vector2, float)? after = k < n - 1 ? (l.Points[k + 1], OpenBetween(l, k)) : l.IsRing ? (l.Points[0], OpenBetween(l, n - 1)) : null;
                to = Inside(known.Pieces.Corner(to, before, after), t.World.Heights);
            }
            line = l.Moved([.. l.Points[..k], to, .. l.Points[(k + 1)..]]);
        }
        LineOutlineChanged?.Invoke();
    }

    /// <summary>A new point on the line; it is picked, so it can be dragged on.</summary>
    public bool InsertLinePoint(Vector2 near)
    {
        if (line is not { } l) return false;
        if (l.Follow is not null) { LineText = Tr("It runs beside a road: let go of the road to give it points of its own"); return false; }
        var (at, _, side) = RoadLines.Nearest(l.Way, near);
        line = l.Moved([.. l.Points[..(side + 1)], at, .. l.Points[(side + 1)..]]);
        (SelectedLinePoint, SelectedGap) = (side + 1, -1);
        LineOutlineChanged?.Invoke();
        return true;
    }

    /// <summary>Moves the opening picked along the line.</summary>
    public void MoveGap(Vector2 to, bool free = false)
    {
        if (line is not { } l || (uint)SelectedGap >= (uint)l.Gaps.Count) return;
        SetGap(SelectedGap, RoadLines.Along(l.Way, to), free);
        LineOutlineChanged?.Invoke();
    }

    private void SetGap(int k, float at, bool free)
    {
        var l = line!;
        float half = GapWidth(l.Recipe, l.Gaps[k]) / 2, length = l.Length;
        at = length > 2 * half ? Math.Clamp(at, half, length - half) : length / 2;
        if (WholePieces && !free && LengthsOf(l.Recipe) is { Pieces: { Whole: > 0.5f } pieces })
        {
            // The side it is on: whole pieces between the corner before it and where it begins.
            float from = 0, to = 0;
            var way = l.Way;
            for (int i = 1; i < way.Length; i++)
            {
                (from, to) = (to, to + Vector2.Distance(way[i - 1], way[i]));
                if (at <= to) break;
            }
            if (to - from > 2 * half)
            {
                float others = l.Gaps.Where((g, i) => i != k && g.At >= from && g.At < at).Sum(g => GapWidth(l.Recipe, g));
                float wanted = Math.Clamp(at, from + half, to - half) - half - from - others;
                float near = wanted < pieces.Whole / 2 ? 0 : pieces.Nearest(wanted);
                at = Math.Min(from + others + near + half, to - half);
            }
        }
        line = l with { Gaps = [.. l.Gaps.Select((g, i) => i == k ? g with { At = at } : g)] };
    }

    /// <summary>Puts an opening at a distance from the start (the panel's field).</summary>
    public void PlaceGap(int k, float at)
    {
        if (line is not { } l || (uint)k >= (uint)l.Gaps.Count) return;
        var before = line;
        SetGap(k, at, free: true);
        var moved = line;
        line = before;
        ChangeLine(_ => moved, Tr("Move opening"));
    }

    /// <summary>One more opening, in the middle of the longest stretch without one.</summary>
    public void AddGap()
    {
        if (line is not { Recipe.Kind: LineKind.Joined } l || l.Length < 2) return;
        CommitLine();
        l = line;
        var marks = new List<float> { 0 };
        for (int i = 1; i < l.Way.Length; i++) marks.Add(marks[^1] + Vector2.Distance(l.Way[i - 1], l.Way[i]));
        marks.AddRange(l.Gaps.Select(g => g.At));
        marks.Sort();
        var (from, to) = marks.Zip(marks.Skip(1)).MaxBy(p => p.Second - p.First);
        line = l with { Gaps = [.. l.Gaps, new LineGap((from + to) / 2, 4)] };
        (SelectedGap, SelectedLinePoint) = (l.Gaps.Count, -1);
        SetGap(SelectedGap, (from + to) / 2, free: false);
        EndLineOutline(Tr("Add opening"));
    }

    public void RemoveGap(int k)
    {
        if (line is null || (uint)k >= (uint)line.Gaps.Count) return;
        SelectedGap = -1;
        ChangeLine(l => l with { Gaps = [.. l.Gaps.Where((_, i) => i != k)] }, Tr("Remove opening"));
        CommitLine();
    }

    /// <summary>The line was changed with the mouse; the button is up again.</summary>
    public void EndLineOutline(string step)
    {
        lineStep = step;
        CommitLine();
        LinesChanged?.Invoke();
    }

    /// <summary>Escape while dragging: the line as the terrain has it.</summary>
    public void CancelLineOutline()
    {
        TakeLine(line?.Id ?? 0);
        LinesChanged?.Invoke();
        LineOutlineChanged?.Invoke();
    }

    public void RemoveLinePoint()
    {
        if (line is not { } l || SelectedLinePoint < 0) return;
        if (l.Follow is not null) { LineText = Tr("It runs beside a road: drag its ends, or let go of the road"); return; }
        if (l.Points.Length <= 2) { LineText = Tr("A line keeps two points at least"); return; }
        line = l.Moved([.. l.Points[..SelectedLinePoint], .. l.Points[(SelectedLinePoint + 1)..]]);
        SelectedLinePoint = -1;
        EndLineOutline(Tr("Remove point"));
    }

    /// <summary>The line keeps its place and no longer goes along with its road.</summary>
    public void LetGoOfRoad()
    {
        SelectedLinePoint = -1;
        ChangeLine(LineWork.LetGo, Tr("Let go of the road"));
        CommitLine();
    }

    /// <summary>The line goes beside a road from now on, on the side it is on and as far as it runs along it; one far from it takes the whole road.</summary>
    public void FollowRoad(int road)
    {
        if (line is not { Way.Length: > 1 } l || RoadList.FirstOrDefault(r => r.Id == road) is not { Line.Length: > 1 } r) return;
        CommitLine();
        var way = l.Way;
        var (a, b) = (RoadLines.Along(r.Line, way[0]), RoadLines.Along(r.Line, way[^1]));
        var (from, to) = (MathF.Min(a, b), MathF.Max(a, b));
        if (to - from < LeastAlong) (from, to) = (0, r.Length);
        var follow = new LineFollow(road, SideOf(r, ObjectLine.On(way, l.Length / 2)), from < 3 ? 0 : from, to > r.Length - 3 ? null : to);
        SelectedLinePoint = -1;
        ChangeLine(o => o with { Follow = follow, Closed = false }, Tr("Follow ") + r.Title);
        CommitLine();
    }

    /// <summary>Deletes a line with its objects; what it cleared comes back.</summary>
    public void DeleteLine(int id)
    {
        if (Terrain is not { } t || History is null) return;
        CommitLine();
        if (LineList.FirstOrDefault(l => l.Id == id) is not { } gone) return;
        if (LockedLayerOf(ObjectZones.Of(t.World, id)) is { } locked) { Warn(Tr($"Layer {locked} is locked, and objects of {gone.Name} are in it.")); return; }
        Record(Tr("Delete line ") + gone.Name, steps => Worker(steps).Remove(gone));
        LineText = gone.Name + Tr(" deleted");
    }

    /// <summary>Keeps the objects as ordinary ones and forgets the line.</summary>
    public void ReleaseLine(int id)
    {
        if (Terrain is not { } t || History is null) return;
        CommitLine();
        if (LineList.FirstOrDefault(l => l.Id == id) is not { } gone) return;
        int n = ObjectZones.Of(t.World, id).Length;
        Record(Tr("Release objects of ") + gone.Name, steps => Worker(steps).Release(gone));
        LineText = Tr($"{gone.Name}: {n.ToString("N0", Inv)} objects are ordinary ones now, and the line is gone");
    }

    public void RenameLine(int id, string name)
    {
        name = name.Trim();
        if (Terrain is not { } t || name.Length == 0) return;
        CommitLine();
        if (LineList.FirstOrDefault(l => l.Id == id) is not { } renamed || renamed.Name == name) return;
        Record(Tr("Rename line"), steps => steps.Do(ChangeLines.Set("", t.World, renamed with { Name = name })));
    }

    /// <summary>Selects a line's objects, with a tool that can work on them.</summary>
    public void SelectLineObjects(int id)
    {
        if (Terrain is not { } t) return;
        CommitLine();
        Tool = EditTool.Move;
        Select(ObjectZones.Of(t.World, id));
    }

    public void FocusLine(ObjectLine on)
    {
        if (Terrain is not { } t || on.Way is not { Length: > 0 } way) return;
        var (low, high) = (way.Aggregate(Vector2.Min), way.Aggregate(Vector2.Max));
        var middle = way.Length > 1 ? RoadLines.Nearest(way, (low + high) / 2).At : way[0];
        Focus(new Vector3(middle.X, t.World.Heights.SurfaceHeight(middle.X, middle.Y), middle.Y), Math.Max(30, Vector2.Distance(low, high) * 1.1f));
    }

    private string UniqueLineName(string name, int except = 0)
    {
        var taken = LineList.Where(l => l.Id != except).Select(l => l.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string unique = name;
        for (int i = 2; taken.Contains(unique); i++) unique = $"{name} {i}";
        return unique;
    }

    // ---- Drawing ----

    /// <summary>Where a click sets the next point: for walls where whole pieces reach.</summary>
    public Vector2 LinePlace(Vector2 at, bool free = false)
    {
        if (Terrain is not { } t) return at;
        at = Inside(at, t.World.Heights);
        return WholePieces && !free && lineDrawing.Count > 0 && LengthsOf(LineRecipeInUse) is { } known
            ? Inside(known.Pieces.Corner(at, (lineDrawing[^1], 0), null), t.World.Heights) : at;
    }

    /// <summary>One more point of the line being drawn.</summary>
    public void AddLinePoint(Vector2 at, bool free = false)
    {
        if (Terrain is null || LineMode != LineMode.Draw) return;
        if (lineDrawing.Count > 0 && Vector2.Distance(lineDrawing[^1], at) < 0.3f) return; // a double click
        lineDrawing.Add(LinePlace(at, free));
        ShowLineDrawing();
    }

    private void ShowLineDrawing()
    {
        int n = lineDrawing.Count;
        LineText = n switch { 0 => "", 1 => Tr("1 point"), _ => Tr($"{n} points, {LengthOf(lineDrawing):#,0} m") };
        LineOutlineChanged?.Invoke();
    }

    /// <summary>A click on the first point can close the line being drawn.</summary>
    public bool CanCloseLine => LineMode == LineMode.Draw && lineDrawing.Count > 2 && LineRecipeInUse.Kind != LineKind.Wired;

    /// <summary>The points drawn become a line.</summary>
    public bool FinishLine(bool closed = false)
    {
        if (LineMode != LineMode.Draw || lineDrawing.Count == 0) return false;
        if (lineDrawing.Count < 2) { LineText = Tr("It takes two points at least"); return false; }
        AddLine([.. lineDrawing], closed && CanCloseLine);
        return true;
    }

    /// <summary>A new line with the recipe in use, set and picked.</summary>
    public ObjectLine? AddLine(Vector2[] points, bool closed = false, LineFollow? follow = null)
    {
        if (Terrain is not { } t || History is null) return null;
        CommitLine();
        var recipe = LineRecipeInUse;
        var into = (uint)ActiveLayer < (uint)t.World.Layers.Count ? t.World.Layers[ActiveLayer] : null;
        var added = LineWork.Beside(t.World, new ObjectLine
        {
            Id = t.World.NewZoneId(), Name = UniqueLineName(recipe.Name.Length > 0 ? recipe.Name : Tr("Line")), Points = points, Closed = closed, Recipe = recipe, Follow = follow,
            Seed = (ulong)Random.Shared.Next(1, 1000), Into = into?.Name, Target = into,
        });
        LineMode = LineMode.Edit; // drops what was drawn
        if (!RecordLine(Tr("Draw line"), added, set: true)) { if (LineList.All(l => l.Id != added.Id)) { Warn(LineText + "."); return null; } }
        string said = LineText;
        SelectLine(added.Id);
        LineText = said;
        return SelectedLine;
    }

    // ---- Along a road ----

    /// <summary>The mouse went down with the tool for lines beside roads: the road there is the one to follow.</summary>
    public bool BeginAlong(Vector2 at, float reach)
    {
        if (LineMode != LineMode.AlongRoad || Terrain is null) return false;
        if (RoadNear(at, Math.Max(reach, 12)) is not { } near) { LineText = Tr("Start on a road, or close beside one"); return false; }
        float start = RoadLines.Along(near.Road.Line, at);
        along = (near.Road.Id, start, start, SideOf(near.Road, at));
        MoveAlong(at, false);
        return true;
    }

    /// <summary>1 when a place is to the right of a road's way, else -1.</summary>
    private static int SideOf(Road r, Vector2 at)
    {
        var (on, _, i) = RoadLines.Nearest(r.Line, at);
        var (d, to) = (r.Line[i + 1] - r.Line[i], at - on);
        return d.Y * to.X - d.X * to.Y >= 0 ? 1 : -1;
    }

    /// <param name="other">Ctrl: on the other side than the mouse.</param>
    public void MoveAlong(Vector2 at, bool other)
    {
        if (along is not { } a || Terrain is not { } t || RoadList.FirstOrDefault(r => r.Id == a.Road) is not { } r) return;
        along = a = a with { Now = RoadLines.Along(r.Line, at), Side = SideOf(r, at) * (other ? -1 : 1) };
        AlongWay = MathF.Abs(a.Now - a.Start) < LeastAlong ? null
            : LinePlacer.Beside(LineWork.Part(r.Line, MathF.Min(a.Start, a.Now), MathF.Max(a.Start, a.Now)), t.World.WidthOf(r.Type), LineRecipeInUse.FromRoad, a.Side);
        LineText = AlongWay is null ? "" : Tr($"{LengthOf(AlongWay):#,0} m beside {r.Title}, on its {(a.Side > 0 ? Tr("right") : Tr("left"))}");
        LineOutlineChanged?.Invoke();
    }

    /// <summary>The button is up: the part of the road it was dragged along gets a line.</summary>
    public bool EndAlong(bool cancel = false)
    {
        var a = along;
        bool enough = AlongWay is not null;
        (along, AlongWay) = (null, null);
        LineOutlineChanged?.Invoke();
        if (cancel || a is not { } of || RoadList.FirstOrDefault(r => r.Id == of.Road) is not { } r) { LineText = ""; return false; }
        if (!enough) { LineText = Tr("Drag along the road as far as the line is to go"); return false; }
        float from = MathF.Min(of.Start, of.Now), to = MathF.Max(of.Start, of.Now);
        return AddLine([], follow: new LineFollow(of.Road, of.Side, from < 3 ? 0 : from, to > r.Length - 3 ? null : to)) is not null;
    }

    /// <summary>After roads changed: the lines beside them and across them, in the same step.</summary>
    private void LinesAfterRoads(Steps steps, IReadOnlyList<Road> before, IReadOnlyDictionary<int, RoadType> typesBefore)
    {
        var world = Terrain!.World;
        foreach (var l in LineWork.After(world, before, typesBefore))
        {
            var work = Worker(steps);
            if (ResetLines && work.Problem(l) is null) work.Set(l);
            else if (world.Lines.Find(o => o.Id == l.Id) is { } was && was.Follow != l.Follow) steps.Do(ChangeLines.Set("", world, l));
        }
    }

    // ---- Keys ----

    /// <summary>Delete: the opening or point picked, or the line. While drawing: the last point.</summary>
    public void LineDelete()
    {
        if (LineMode == LineMode.Draw) { LineBackspace(); return; }
        if (line is null) return;
        if (SelectedGap >= 0) RemoveGap(SelectedGap);
        else if (SelectedLinePoint >= 0) RemoveLinePoint();
        else DeleteLine(line.Id);
    }

    public void LineBackspace()
    {
        if (LineMode != LineMode.Draw || lineDrawing.Count == 0) return;
        lineDrawing.RemoveAt(lineDrawing.Count - 1);
        ShowLineDrawing();
    }

    /// <summary>Enter: ends the line being drawn, or sets the one picked again.</summary>
    public void LineEnter()
    {
        if (LineMode == LineMode.Draw) FinishLine();
        else if (LineMode == LineMode.Edit) SetLineAgain();
    }

    /// <summary>Escape: drops what is being drawn, then the mode, the point picked, the line picked, and the tool.</summary>
    public void LineEscape()
    {
        if (lineDrawing.Count > 0) { lineDrawing.Clear(); ShowLineDrawing(); }
        else if (LineMode != LineMode.Edit) LineMode = LineMode.Edit;
        else if (SelectedLinePoint >= 0 || SelectedGap >= 0) SelectLine(line?.Id ?? 0);
        else if (line is not null) SelectLine(0);
        else Tool = EditTool.Select;
    }
}
