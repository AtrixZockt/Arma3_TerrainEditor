using System.Collections.ObjectModel;
using System.Globalization;
using System.Numerics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Lines;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Roads;
using Dock.Model.Mvvm.Controls;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>A model with a part to play in a wall: the shorter piece, the post, the gate. Its list has what other recipes use there.</summary>
public sealed class LinePartViewModel(LineViewModel owner, string name, string tip, Func<LineRecipe, string?> get, Func<LineRecipe, string?, LineRecipe> set) : ObservableObject
{
    private readonly List<string?> paths = [];
    private bool relisting;

    public string Name { get; } = name;
    public string Tip => get(owner.Recipe) is { } path ? $"{tip}\n{path}" : tip;
    public ObservableCollection<string> Models { get; } = [];
    public bool IsChanged => owner.Differs(r => get(r)?.ToLowerInvariant());

    public int Index
    {
        get => relisting ? -1 : paths.FindIndex(p => string.Equals(p, get(owner.Recipe), StringComparison.OrdinalIgnoreCase));
        set { if (!relisting && !owner.IsRefreshing && (uint)value < (uint)paths.Count && value != Index) Take(paths[value]); }
    }

    public void Take(string? path) => owner.Change(r => set(r, path));
    public void Reset(LineRecipe saved) => Take(get(saved));

    internal void Refresh(IEnumerable<LineRecipe> recipes, IEnumerable<string> selected)
    {
        var now = new List<string?> { null };
        foreach (var p in recipes.Select(get).Append(get(owner.Recipe)).Concat(selected))
            if (p is not null && !now.Contains(p, StringComparer.OrdinalIgnoreCase)) now.Add(p);
        if (!now.SequenceEqual(paths))
        {
            relisting = true;
            OnPropertyChanged(nameof(Index));
            paths.Clear();
            paths.AddRange(now);
            Models.Clear();
            foreach (var p in now) Models.Add(p is null ? Tr("None") : LineViewModel.NameOf(p));
            relisting = false;
        }
        OnPropertyChanged(string.Empty);
    }
}

/// <summary>An opening of the line picked: how far along it is, and how wide where it has no gate.</summary>
public sealed class LineGapViewModel(LineViewModel owner, EditorSession session, int index) : ObservableObject
{
    private LineGap Gap => session.SelectedLine is { } l && (uint)index < (uint)l.Gaps.Count ? l.Gaps[index] : default;

    public string Label => HasGate ? Tr("Gate") : Tr("Opening");
    public bool HasGate => owner.Recipe.Gate is not null;
    public bool HasWidth => !HasGate;
    public string At
    {
        get => Gap.At.ToString("0.0", CultureInfo.InvariantCulture);
        set { owner.Number(value, v => { if (MathF.Abs(v - Gap.At) > 0.05f) session.PlaceGap(index, v); }); Raise(); }
    }
    public string Width
    {
        get => Gap.Width.ToString("0.#", CultureInfo.InvariantCulture);
        set
        {
            owner.Number(value, v => session.ChangeLine(l => l with { Gaps = [.. l.Gaps.Select((g, i) => i == index ? g with { Width = Math.Clamp(v, 0.5f, 100) } : g)] }, Tr("Change opening")));
            Raise();
        }
    }

    public IRelayCommand Remove { get; } = new RelayCommand(() => session.RemoveGap(index));

    internal void Raise() => OnPropertyChanged(string.Empty);
}

/// <summary>
/// The Line panel: what the line picked in the scene is made of, how its pieces stand, its openings and the road it follows. While
/// none is picked it holds what the next one gets.
/// </summary>
public sealed partial class LineViewModel : Tool
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly EditorSession session;
    private readonly BrushSettings mix = new();
    private BrushSettings? savedMix;
    private LineCount count;
    private bool refreshing, relisting, posted;

    public LineViewModel(EditorSession session)
    {
        this.session = session;
        Id = "Line";
        Title = Tr("Line");
        Saved = new SavedListViewModel(session, new Recipes(session));
        Parts =
        [
            new(this, Tr("Shorter piece"), Tr("Closes a side where a whole piece is too long"), r => r.Short, (r, p) => r with { Short = p }),
            new(this, Tr("Post at corners"), Tr("Stands at the corners, the ends and beside openings"), r => r.Post, (r, p) => r with { Post = p }),
            new(this, Tr("Gate"), Tr("Stands in the openings"), r => r.Gate, (r, p) => r with { Gate = p }),
        ];
        SyncMix();
        Mix = new ScatterViewModel(session, () => mix, () => savedMix, MixEdited);
        session.LinesChanged += Refresh;
        session.LineOutlineChanged += QueueLine;
        session.LayersChanged += Refresh;
        session.RoadsChanged += () => { if (session.IsLine) Refresh(); };
        session.Thumbnails.Ready += (path, picture) => Mix.ShowThumbnail(path, picture);
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(EditorSession.Terrain) or nameof(EditorSession.IsLine)) Refresh();
        };
        Refresh();
    }

    public EditorSession Session => session;
    private ObjectLine? L => session.SelectedLine;

    /// <summary>What the line picked is made of, or the next one drawn.</summary>
    internal LineRecipe Recipe => session.LineRecipeInUse;
    internal bool IsRefreshing => refreshing;
    internal static string NameOf(string path) => Path.GetFileNameWithoutExtension(path);

    public bool HasTerrain => session.Terrain is not null;
    public bool HasLine => L is not null;
    public bool HasNone => L is null;
    public bool IsJoined => Recipe.Kind == LineKind.Joined;
    public bool IsSpaced => Recipe.Kind == LineKind.Spaced;
    public bool IsWired => Recipe.Kind == LineKind.Wired;
    public bool HasMix => !IsWired;

    public string Name
    {
        get => L?.Name ?? Tr("Next line");
        set
        {
            if (refreshing || L is not { } l) return;
            if (value.Trim() is { Length: > 0 } name && name != l.Name) session.RenameLine(l.Id, name);
            OnPropertyChanged();
        }
    }

    /// <summary>"413 m, 69 objects".</summary>
    public string Facts => L is not { } l ? "" : EditorSession.RoadLength(l.Length) + (count.All == 0 ? "" : ", " + (IsJoined ? Many(count.All, "object") : EditorSession.CountText(l, count).Split(',')[0]));

    private static string Many(int n, string one) => Texts.Some(n, one);

    /// <summary>The recipe in use and the saved ones.</summary>
    public SavedListViewModel Saved { get; }

    // ---- Pieces ----

    /// <summary>The models and their shares.</summary>
    public ScatterViewModel Mix { get; }
    public IReadOnlyList<LinePartViewModel> Parts { get; }
    public MapSymbol Symbol => SymbolOf(Recipe);

    internal static MapSymbol SymbolOf(LineRecipe r) => r.Kind switch
    {
        LineKind.Joined => MapSymbol.Wall,
        LineKind.Wired => MapSymbol.Pole,
        _ => r.Pieces.MaxBy(p => p.Share) is { } most ? HierarchyViewModel.SymbolOf(ModelLibrary.Classify(most.Path)) : MapSymbol.Layer,
    };

    private void MixEdited()
    {
        Change(r => r with
        {
            Pieces = [.. mix.Items.DistinctBy(i => i.Path, StringComparer.OrdinalIgnoreCase)
                .Select(i => new LinePiece(i.Path, i.Share, r.Pieces.FirstOrDefault(p => Same(p.Path, i.Path))?.Turn ?? r.Pieces.FirstOrDefault()?.Turn ?? 0))],
        });
        Refresh();
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>The rows of the mix stay the same ones while the models do, so a share can be dragged.</summary>
    private void SyncMix()
    {
        static List<BrushItem> Items(LineRecipe r, List<BrushItem> old) => [.. r.Pieces.Select(p =>
        {
            string name = NameOf(p.Path);
            var item = old.Find(i => Same(i.Path, p.Path) && i.Name == name) ?? new BrushItem { Path = p.Path, Name = name };
            item.Share = p.Share;
            return item;
        })];
        mix.Items = Items(Recipe, mix.Items);
        savedMix = session.SavedLineRecipe is { } saved ? new BrushSettings { Items = Items(saved, []) } : null;
    }

    // ---- Poles and wires ----

    private WireSet? Wires => WireSet.All.FirstOrDefault(s => s.Name == Recipe.Wires);
    public IReadOnlyList<string> PoleSets { get; } = [.. WireSet.All.Select(s => NameOf(s.Pole))];
    public int PoleIndex
    {
        get => WireSet.All.ToList().FindIndex(s => s.Name == Recipe.Wires);
        set { if ((uint)value < (uint)WireSet.All.Count) Change(r => r with { Wires = WireSet.All[value].Name }); }
    }
    public string EndPole => Wires is { } w ? NameOf(w.End) : "";
    public bool PolesChanged => Differs(r => r.Wires);

    public bool HasWires { get => !Recipe.Unwired; set => Change(r => r with { Unwired = !value }); }
    public bool WiresChanged => Differs(r => r.Unwired);
    public string WiresText => !HasWires ? Tr("none") : Wires is { SideWire: not null } w ? new[] { Tr("one wire"), Tr("two wires"), Tr("three wires") }[Math.Min(2, w.AtPole.Sides.Length)] : Tr("one wire");
    public string WiresFact => Tr($"{Many(count.Wires, "piece")}, hung as on {(Wires?.Name == "Telephone" ? "Livonia" : "Tanoa")}");
    public bool HasWiresFact => HasWires && count.Wires > 0;

    // ---- At a distance ----

    public string Spacing { get => Text(Recipe.Spacing); set => Number(value, v => Change(r => r with { Spacing = v })); }
    private (float Low, float High) SpacingRange => IsWired ? (20, 90) : (2, 60);
    public double SpacingSlider
    {
        get => 100 * (Math.Clamp(Recipe.Spacing, SpacingRange.Low, SpacingRange.High) - SpacingRange.Low) / (SpacingRange.High - SpacingRange.Low);
        set => Slide(value, SpacingSlider, v => Change(r => r with { Spacing = MathF.Round((float)(SpacingRange.Low + v / 100 * (SpacingRange.High - SpacingRange.Low))) }));
    }
    public bool SpacingChanged => Differs(r => r.Spacing);

    /// <summary>"13 poles, 47 m apart", "19 trees on 159 m".</summary>
    public string SpacingFact
    {
        get
        {
            if (L is not { } l || count.Main == 0) return "";
            string many = EditorSession.CountText(l, count).Split(',')[0];
            int spans = l.IsRing ? count.Main : count.Main - 1;
            return IsWired && spans > 0 ? Tr($"{many}, {l.Length / spans:0} m apart") : Tr($"{many} on {l.Length:0} m");
        }
    }
    public bool HasSpacingFact => SpacingFact.Length > 0;

    public string Scatter { get => Text(Recipe.Scatter); set => Number(value, v => Change(r => r with { Scatter = v })); }
    public double ScatterSlider { get => Math.Min(100, Recipe.Scatter * 20); set => Slide(value, ScatterSlider, v => Change(r => r with { Scatter = MathF.Round((float)v / 20, 1) })); }
    public bool ScatterChanged => Differs(r => r.Scatter);

    public string ScaleMin { get => Recipe.ScaleMin.ToString("0.00#", Inv); set => Number(value, v => Change(r => r with { ScaleMin = v, ScaleMax = Math.Max(r.ScaleMax, v) })); }
    public string ScaleMax { get => Recipe.ScaleMax.ToString("0.00#", Inv); set => Number(value, v => Change(r => r with { ScaleMax = v, ScaleMin = Math.Min(r.ScaleMin, Math.Max(0.05f, v)) })); }
    public bool SizeChanged => Differs(r => (r.ScaleMin, r.ScaleMax));

    public bool RandomTurn { get => Recipe.RandomTurn; set => Change(r => r with { RandomTurn = value }); }
    public bool RandomTurnChanged => Differs(r => r.RandomTurn);

    /// <summary>Degrees all pieces are turned against the line.</summary>
    public string Turned
    {
        get => Text(Recipe.Pieces.FirstOrDefault()?.Turn ?? 0);
        set => Number(value, v => Change(r => r with { Pieces = [.. r.Pieces.Select(p => p with { Turn = ((v % 360) + 360) % 360 })] }));
    }
    public bool HasTurned => IsSpaced && !RandomTurn;
    public bool TurnedChanged => Differs(r => r.Pieces.FirstOrDefault()?.Turn ?? 0);

    // ---- How they stand ----

    public bool Slope { get => Recipe.Slope; set => Change(r => r with { Slope = value }); }
    public string SlopeText => Slope ? Tr("both ends on the ground") : Tr("upright, in steps");
    public bool SlopeChanged => Differs(r => r.Slope);

    public bool HasFront => IsJoined || HasTurned;
    public bool FlipChanged => Differs(r => r.Flip);
    [RelayCommand]
    private void TurnRound() => Change(r => r with { Flip = !r.Flip });

    public bool CanBeClosed => !IsWired && L is { Follow: null, Points.Length: > 2 };
    public bool Closed { get => L?.Closed == true; set { if (!refreshing && value != Closed) session.ChangeLine(l => l with { Closed = value }, value ? Tr("Close line") : Tr("Open line")); } }

    /// <summary>Roads stay free of walls; poles, lamps and trees keep off roads and houses.</summary>
    public bool OffRoads { get => Recipe.OffRoads; set => Change(r => r with { OffRoads = value }); }
    public string OffRoadsText => OffRoads ? Tr("the road stays free") : Tr("goes on across it");
    public bool OffRoadsChanged => Differs(r => r.OffRoads);

    // ---- Openings ----

    public ObservableCollection<LineGapViewModel> Gaps { get; } = [];
    public string GapsNote => L is { Gaps.Count: > 0 } l ? l.Gaps.Count.ToString(Inv) : "";
    [RelayCommand]
    private void AddGap() => session.AddGap();

    // ---- The point ----

    public bool HasPoint => L is { Follow: null } l && (uint)session.SelectedLinePoint < (uint)l.Points.Length;
    public string PointTitle => HasPoint ? Tr($"Point {session.SelectedLinePoint + 1} of {L!.Points.Length}") : Tr("Point");
    public string PointX { get => HasPoint ? L!.Points[session.SelectedLinePoint].X.ToString("0.0", Inv) : ""; set => MovePoint(value, (p, v) => p with { X = v }); }
    public string PointY { get => HasPoint ? L!.Points[session.SelectedLinePoint].Y.ToString("0.0", Inv) : ""; set => MovePoint(value, (p, v) => p with { Y = v }); }
    public bool CanRemovePoint => HasPoint && L!.Points.Length > 2;
    [RelayCommand]
    private void RemovePoint() => session.RemoveLinePoint();

    private void MovePoint(string text, Func<Vector2, float, Vector2> to)
    {
        if (refreshing || !HasPoint) return;
        var was = L!.Points[session.SelectedLinePoint];
        if (!InspectorViewModel.TryParse(text, out double v) || Vector2.Distance(was, to(was, (float)v)) < 0.05f) { OnPropertyChanged(string.Empty); return; }
        session.MoveLinePoint(to(was, (float)v), free: true);
        session.EndLineOutline(Tr("Move point"));
    }

    // ---- Beside a road ----

    private readonly List<int> roads = [];
    public ObservableCollection<string> Roads { get; } = [];
    public bool HasRoads => session.RoadList.Count > 0;

    /// <summary>Walls have it once they follow a road, or for the next one drawn along one.</summary>
    public bool ShowsRoad => HasNone || L!.Follow is not null || !IsJoined && HasRoads;
    public bool Follows => L?.Follow is not null;
    public bool ShowsFromRoad => HasNone || Follows;
    public int RoadIndex
    {
        get => relisting ? -1 : roads.IndexOf(L?.Follow?.Road ?? 0);
        set
        {
            if (refreshing || relisting || L is not { } l || (uint)value >= (uint)roads.Count || roads[value] == (l.Follow?.Road ?? 0)) return;
            if (roads[value] == 0) session.LetGoOfRoad();
            else session.FollowRoad(roads[value]);
        }
    }
    public IReadOnlyList<string> Sides { get; } = [Tr("Left"), Tr("Right")];
    public int SideIndex
    {
        get => L?.Follow is { Side: > 0 } ? 1 : 0;
        set { if (!refreshing && L?.Follow is { } f && value is 0 or 1 && value != SideIndex) session.ChangeLine(l => l with { Follow = l.Follow! with { Side = value == 1 ? 1 : -1 } }, Tr("Other side of the road")); }
    }
    public string FromRoad { get => Text(Recipe.FromRoad); set => Number(value, v => Change(r => r with { FromRoad = v })); }
    public double FromRoadSlider { get => Math.Min(100, Recipe.FromRoad * 5); set => Slide(value, FromRoadSlider, v => Change(r => r with { FromRoad = MathF.Round((float)v / 5 * 2) / 2 })); }
    public bool FromRoadChanged => Differs(r => r.FromRoad);
    [RelayCommand]
    private void LetGo() => session.LetGoOfRoad();

    // ---- Plants and rocks ----

    public bool Clears { get => Recipe.Clear; set => Change(r => r with { Clear = value }); }
    public string ClearText => !Clears ? Tr("they stay where they are") : L is { Cleared.Count: > 0 } l ? Tr($"{l.Cleared.Count.ToString("N0", Inv)} taken away") : Tr("they come back if the line goes");
    public bool ClearChanged => Differs(r => r.Clear);
    public string ClearBeside { get => Text(Recipe.ClearBeside); set => Number(value, v => Change(r => r with { ClearBeside = v })); }
    public double ClearBesideSlider { get => Math.Min(100, Recipe.ClearBeside * 10); set => Slide(value, ClearBesideSlider, v => Change(r => r with { ClearBeside = MathF.Round((float)v / 10 * 2) / 2 })); }
    public bool ClearBesideChanged => Differs(r => r.ClearBeside);
    public bool ShowsClear => !IsSpaced;

    // ---- The object layer they go into ----

    private readonly List<int> layers = [];
    public ObservableCollection<string> Layers { get; } = [];
    public int LayerIndex
    {
        get => relisting || L is not { } l || session.Terrain is not { } t ? -1 : layers.IndexOf(LineWork.TargetOf(t.World, l) is { } target ? t.World.Layers.IndexOf(target) : -1);
        set
        {
            if (refreshing || relisting || L is null || session.Terrain is not { } t || (uint)value >= (uint)layers.Count || value == LayerIndex || layers[value] < 0) return;
            var target = t.World.Layers[layers[value]];
            session.ChangeLine(l => l with { Into = target.Name, Target = target }, Tr("Move line into ") + target.Name);
        }
    }

    // ---- Buttons ----

    [RelayCommand]
    private void SetAgain() => session.SetLineAgain();
    [RelayCommand]
    private void Release() { if (L is { } l) session.ReleaseLine(l.Id); }
    [RelayCommand]
    private void Draw()
    {
        session.Tool = EditTool.Line;
        session.LineMode = LineMode.Draw;
    }
    [RelayCommand]
    private void ShowRecipes() => session.WantPanel("LineRecipes");

    // ---- Values ----

    private static string Text(float v) => v.ToString("0.##", Inv);

    /// <summary>A value is not the one in the saved recipe.</summary>
    internal bool Differs(Func<LineRecipe, object?> value) => session.SavedLineRecipe is { } s && !Equals(value(s), value(Recipe));

    /// <summary>The arrow beside a changed value.</summary>
    [RelayCommand]
    private void Reset(string what)
    {
        if (session.SavedLineRecipe is not { } s) return;
        Change(r => what switch
        {
            "poles" => r with { Wires = s.Wires },
            "wires" => r with { Unwired = s.Unwired },
            "spacing" => r with { Spacing = s.Spacing },
            "scatter" => r with { Scatter = s.Scatter },
            "size" => r with { ScaleMin = s.ScaleMin, ScaleMax = s.ScaleMax },
            "random turn" => r with { RandomTurn = s.RandomTurn },
            "turned" => r with { Pieces = [.. r.Pieces.Select(p => p with { Turn = s.Pieces.FirstOrDefault()?.Turn ?? 0 })] },
            "slope" => r with { Slope = s.Slope },
            "flip" => r with { Flip = s.Flip },
            "off roads" => r with { OffRoads = s.OffRoads },
            "from road" => r with { FromRoad = s.FromRoad },
            "clear" => r with { Clear = s.Clear },
            "clear beside" => r with { ClearBeside = s.ClearBeside },
            _ => r,
        });
        if (Parts.FirstOrDefault(p => p.Name == what) is { } part) part.Reset(s);
    }

    internal void Change(Func<LineRecipe, LineRecipe> change)
    {
        if (!refreshing) session.ChangeLineRecipe(change);
    }

    internal void Number(string text, Action<float> set)
    {
        if (refreshing) return;
        if (text.Length > 0 && InspectorViewModel.TryParse(text, out double v)) set((float)v);
        OnPropertyChanged(string.Empty); // not a number, or one that was held within its limits: the field shows the value in force
    }

    private void Slide(double value, double was, Action<double> set)
    {
        if (!refreshing && Math.Abs(value - was) > 0.3) set(value);
    }

    // ---- Keeping up ----

    private void Refresh()
    {
        if (refreshing) return;
        refreshing = true;
        try
        {
            count = L is { } line ? session.CountLine(line) : default;
            SyncMix();
            Mix.Refresh();
            if (session.Terrain is { } t)
            {
                var near = session.Selection.Take(200).Select(k => t.World.Models[t.World.Objects[k].ModelIndex].Path).Distinct().Take(5).ToList();
                foreach (var p in Parts) p.Refresh(LineRecipe.Ready.Concat(session.Settings.LineRecipes), near);
                var list = t.World.Layers;
                IEnumerable<int> ids = Enumerable.Range(0, list.Count);
                var names = list.Select(l => l.Name + (l.Locked ? Tr("  (locked)") : l.Visible ? "" : Tr("  (hidden)")));
                if (L is { } of && LineWork.TargetOf(t.World, of) is null) (ids, names) = (ids.Prepend(-1), names.Prepend((of.Into ?? of.Name) + Tr("  (new)")));
                Keep(nameof(LayerIndex), layers, Layers, ids, names);
                Keep(nameof(RoadIndex), roads, Roads, session.RoadList.Select(r => r.Id).Prepend(0), session.RoadList.Select(r => r.Title).Prepend(Tr("No road")));
            }
            int gaps = IsJoined ? L?.Gaps.Count ?? 0 : 0;
            while (Gaps.Count > gaps) Gaps.RemoveAt(Gaps.Count - 1);
            while (Gaps.Count < gaps) Gaps.Add(new LineGapViewModel(this, session, Gaps.Count));
            foreach (var g in Gaps) g.Raise();
            Saved.Refresh();
            OnPropertyChanged(string.Empty);
        }
        finally { refreshing = false; }
    }

    /// <summary>A list and the names shown for it. A drop-down takes the same choice again only after it was told that there is none.</summary>
    private void Keep(string choice, List<int> ids, ObservableCollection<string> shown, IEnumerable<int> nowIds, IEnumerable<string> nowNames)
    {
        var (a, b) = (nowIds.ToList(), nowNames.ToList());
        if (a.SequenceEqual(ids) && b.SequenceEqual(shown)) return;
        relisting = true;
        OnPropertyChanged(choice);
        ids.Clear();
        ids.AddRange(a);
        shown.Clear();
        foreach (var n in b) shown.Add(n);
        relisting = false;
    }

    /// <summary>The line changes with every move of the mouse: what is measured on it follows when there is time.</summary>
    private void QueueLine()
    {
        if (posted) return;
        posted = true;
        Dispatcher.UIThread.Post(() =>
        {
            posted = false;
            if (refreshing) return;
            refreshing = true;
            try
            {
                foreach (var name in new[] { nameof(Facts), nameof(HasPoint), nameof(PointTitle), nameof(PointX), nameof(PointY), nameof(CanRemovePoint), nameof(CanBeClosed), nameof(SpacingFact), nameof(HasSpacingFact) }) OnPropertyChanged(name);
                foreach (var g in Gaps) g.Raise();
            }
            finally { refreshing = false; }
        }, DispatcherPriority.Background);
    }

    /// <summary>The saved recipes as the list at the top uses them.</summary>
    private sealed class Recipes(EditorSession session) : ISavedSettings
    {
        private LineRecipe Now => session.LineRecipeInUse;
        public string Kind => Tr("recipe");
        public string Example => Tr("Garden wall");
        public IEnumerable<string> Names => session.Settings.LineRecipes.Select(r => r.Name);
        public string Current => Now.Name;
        public bool HasChanges => session.SavedLineRecipe is { } saved ? !Now.SameAs(saved) : HasContent;
        public bool HasContent => Now.Kind == LineKind.Wired ? Now.Wires is not null : Now.Pieces.Count > 0;
        public bool CanUndo => session.SelectedLine is not null;
        public void Load(string name) { if (session.FindLineRecipe(name) is { } saved) session.UseLineRecipe(saved, Tr("Use recipe ") + name); }
        public void SaveAs(string name) => session.SaveLineRecipeAs(name);
        public void New() => session.UseLineRecipe(LineRecipesViewModel.Empty(Now.Kind), Tr("New recipe"));
        public void Delete(string name) => session.DeleteLineRecipe(name);
    }
}
