using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Rendering;
using DiGii.TerrainStudio.Terrain;
using Dock.Model.Mvvm.Controls;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>One of the height brushes, for the buttons in the scene and the menu.</summary>
public sealed partial class HeightToolItem(HeightTool tool, string name, Geometry icon) : PaletteItem(name, icon)
{
    public HeightTool Tool { get; } = tool;
}

/// <summary>The Terrain panel: the height brush in use, what it leaves alone, the layer it works on and the imported heights.</summary>
public sealed partial class SculptViewModel : Tool
{
    private readonly EditorSession session;
    private bool refreshing, posted;

    public SculptViewModel(EditorSession session)
    {
        this.session = session;
        Id = "Terrain";
        Title = Tr("Terrain||mode");
        PaletteItem.Follow(session, Tools);
        Fill = new FillViewModel(session, Areas.AreaKind.Height);
        River = new RiverViewModel(session);
        session.SculptChanged += Refresh;
        session.HeightLayersChanged += Refresh;
        session.RampChanged += RefreshRamp;
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(EditorSession.Terrain) or nameof(EditorSession.IsSculpt) or nameof(EditorSession.IsFill) or nameof(EditorSession.IsRiver)) Refresh();
            else if (e.PropertyName == nameof(EditorSession.IsPickingHeight)) OnPropertyChanged(nameof(Picking));
            else if (e.PropertyName is nameof(EditorSession.CursorText) or nameof(EditorSession.CursorHeight)) QueueCursor();
        };
        Refresh();
    }

    public EditorSession Session => session;
    private SculptSettings S => session.Sculpt;
    private static SculptSettings First => SculptSettings.First;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>The page for filled areas, in place of the brushes'.</summary>
    public FillViewModel Fill { get; }

    /// <summary>The page for rivers.</summary>
    public RiverViewModel River { get; }
    public bool HasOwnPage => session.IsFill || session.IsRiver;
    public bool ShowsBrushes => session.IsSculpt && !HasOwnPage;

    // ---- The brushes ----

    public IReadOnlyList<HeightToolItem> Tools { get; } =
    [
        new(HeightTool.Raise, Tr("Raise and lower"), Icons.Raise), new(HeightTool.Smooth, Tr("Smooth"), Icons.Smooth), new(HeightTool.Flatten, Tr("Flatten"), Icons.Flatten),
        new(HeightTool.Ramp, Tr("Ramp"), Icons.Ramp), new(HeightTool.Roughen, Tr("Roughen"), Icons.Roughen), new(HeightTool.Erode, Tr("Erode"), Icons.Erode),
        new(HeightTool.Terrace, Tr("Terraces"), Icons.Terrace), new(HeightTool.Restore, Tr("Restore"), Icons.Reset),
        new(HeightTool.Area, Tr("Fill an area"), Icons.Area), new(HeightTool.River, Tr("Rivers"), Icons.River),
    ];

    [RelayCommand]
    private void Pick(HeightTool tool) => session.SetHeightTool(tool);

    public string ToolName => Tools[(int)S.Tool].Name;
    public bool IsRaise => S.Tool == HeightTool.Raise;
    public bool IsFlatten => S.Tool == HeightTool.Flatten;
    public bool IsRamp => S.Tool == HeightTool.Ramp;
    public bool IsRoughen => S.Tool == HeightTool.Roughen;
    public bool IsTerrace => S.Tool == HeightTool.Terrace;
    public bool HasSeed => S.Tool is HeightTool.Roughen or HeightTool.Erode;
    public bool HasStrength => S.Tool is not (HeightTool.Raise or HeightTool.Roughen or HeightTool.Ramp);

    // Two buttons, one of them always down.
    public bool Raises { get => !session.SculptLowers; set { session.SculptLowers = !value; Refresh(); } }
    public bool Lowers { get => session.SculptLowers; set { session.SculptLowers = value; Refresh(); } }

    public string RadiusLabel => IsRamp ? Tr("Half width") : Tr("Radius");
    public string Radius { get => Text(S.Radius); set => Number(value, v => S.Radius = v); }
    public double RadiusSlider { get => S.Radius / 2; set => Slide(value, RadiusSlider, v => S.Radius = MathF.Round((float)v * 2)); }

    public string Edge { get => Text(S.Edge); set => Number(value, v => S.Edge = v); }
    public double EdgeSlider { get => S.Edge; set => Slide(value, EdgeSlider, v => S.Edge = Fives(v)); }
    public bool EdgeChanged => S.Edge != SculptSettings.FirstEdge(S.Tool);

    public string Speed { get => Text(IsRoughen ? S.BumpSpeed : S.Speed); set => Number(value, SetSpeed); }
    public double SpeedSlider { get => (IsRoughen ? S.BumpSpeed : S.Speed) * 5; set => Slide(value, SpeedSlider, v => SetSpeed(MathF.Max(0.5f, MathF.Round((float)v / 5 * 2) / 2))); }
    public bool SpeedChanged => IsRoughen ? S.BumpSpeed != First.BumpSpeed : S.Speed != First.Speed;
    public bool HasSpeed => IsRaise || IsRoughen;
    private void SetSpeed(float v) { if (IsRoughen) S.BumpSpeed = v; else S.Speed = v; }

    public string Strength { get => Text(S.Strength); set => Number(value, v => S.Strength = v); }
    public double StrengthSlider { get => S.Strength; set => Slide(value, StrengthSlider, v => S.Strength = MathF.Max(5, Fives(v))); }
    public bool StrengthChanged => S.Strength != First.Strength;

    public bool Limited { get => S.Limited; set => Set(() => S.Limited = value); }
    public string Limit { get => Text(S.Limit); set => Number(value, v => S.Limit = v); }
    public bool LimitChanged => S.Limited || S.Limit != First.Limit;

    public static IReadOnlyList<string> HeightChoices { get; } = [Tr("Where the stroke starts"), Tr("A set height")];
    public int HeightChoice { get => S.FixedHeight ? 1 : 0; set { if (value >= 0) Set(() => S.FixedHeight = value == 1); } }
    public string Height { get => S.FixedHeight ? Text(S.Height) : ""; set => Number(value, v => (S.FixedHeight, S.Height) = (true, v)); }
    public bool HeightChanged => S.FixedHeight;
    public bool Picking { get => session.IsPickingHeight; set => session.IsPickingHeight = value; }

    public static IReadOnlyList<string> Ways { get; } = [Tr("Up and down"), Tr("Only up: fill"), Tr("Only down: cut")];
    public int Way { get => (int)S.Way; set { if (value >= 0) Set(() => S.Way = (FlattenWay)value); } }
    public bool WayChanged => S.Way != First.Way;

    public string BumpSize { get => Text(S.BumpSize); set => Number(value, v => S.BumpSize = v); }
    public double BumpSizeSlider { get => (S.BumpSize - 10) / 1.9; set => Slide(value, BumpSizeSlider, v => S.BumpSize = Fives(10 + v * 1.9)); }
    public bool BumpSizeChanged => S.BumpSize != First.BumpSize;

    public string Step { get => Text(S.Step); set => Number(value, v => S.Step = v); }
    public double StepSlider { get => (S.Step - 0.5) / 0.145; set => Slide(value, StepSlider, v => S.Step = MathF.Round((float)(0.5 + v * 0.145) * 2) / 2); }
    public bool StepChanged => S.Step != First.Step;

    public string Seed { get => S.Seed.ToString(Inv); set => Number(value, v => S.Seed = (int)Math.Clamp(v, 0, 999_999)); }
    public bool SeedChanged => S.Seed != First.Seed;
    [RelayCommand]
    private void Shuffle() => Set(() => S.Seed = Random.Shared.Next(1, 10_000));

    // ---- The ramp drawn last ----

    public bool HasRamp => session.Ramp is not null && !session.IsSculpting;
    public string RampFrom { get => session.Ramp is { } r ? Text(r.From) : ""; set => SetRamp(value, from: true); }
    public string RampTo { get => session.Ramp is { } r ? Text(r.To) : ""; set => SetRamp(value, from: false); }
    public string RampText => session.Ramp is { } r
        ? Tr($"{r.Length:0} m long, {100 * MathF.Abs(r.To - r.From) / r.Length:0.#} %")
        : Tr("Draw one in the scene");

    private void SetRamp(string text, bool from)
    {
        if (session.Ramp is not { } r || !InspectorViewModel.TryParse(text, out double v)) { RefreshRamp(); return; }
        if (from) session.SetRamp((float)v, r.To);
        else session.SetRamp(r.From, (float)v);
        RefreshRamp();
    }

    private void RefreshRamp()
    {
        foreach (var name in new[] { nameof(HasRamp), nameof(RampFrom), nameof(RampTo), nameof(RampText) }) OnPropertyChanged(name);
    }

    // ---- What stays, and what goes along ----

    public bool KeepBuildings { get => S.Protection.Buildings; set => Set(() => S.Protection = S.Protection with { Buildings = value }); }
    public string BuildingMargin { get => Text(S.Protection.BuildingMargin); set => Number(value, v => S.Protection = S.Protection with { BuildingMargin = v }); }
    public bool BuildingsChanged => S.Protection.Buildings != First.Protection.Buildings || S.Protection.BuildingMargin != First.Protection.BuildingMargin;
    public bool KeepRoads { get => S.Protection.Roads; set => Set(() => S.Protection = S.Protection with { Roads = value }); }
    public string RoadMargin { get => Text(S.Protection.RoadMargin); set => Number(value, v => S.Protection = S.Protection with { RoadMargin = v }); }
    public bool RoadsChanged => S.Protection.Roads != First.Protection.Roads || S.Protection.RoadMargin != First.Protection.RoadMargin;
    public bool HasRoads => session.Terrain?.World.Roads is not null;
    public string RoadsTip => HasRoads ? Tr("The ground under the roads and beside them") : Tr("This terrain has no roads.shp");
    public bool KeepShore { get => S.Protection.Shore; set => Set(() => S.Protection = S.Protection with { Shore = value }); }
    public bool ShoreChanged => S.Protection.Shore != First.Protection.Shore;
    public bool ObjectsFollow { get => S.ObjectsFollow; set => Set(() => S.ObjectsFollow = value); }
    public bool FollowChanged => S.ObjectsFollow != First.ObjectsFollow;

    /// <summary>The arrow beside a changed value.</summary>
    [RelayCommand]
    private void Reset(string what) => Set(() =>
    {
        var p = S.Protection;
        switch (what)
        {
            case "edge": S.Edge = SculptSettings.FirstEdge(S.Tool); break;
            case "speed": SetSpeed(IsRoughen ? First.BumpSpeed : First.Speed); break;
            case "strength": S.Strength = First.Strength; break;
            case "limit": (S.Limited, S.Limit) = (First.Limited, First.Limit); break;
            case "height": S.FixedHeight = false; break;
            case "way": S.Way = First.Way; break;
            case "bumps": S.BumpSize = First.BumpSize; break;
            case "step": S.Step = First.Step; break;
            case "seed": S.Seed = First.Seed; break;
            case "buildings": S.Protection = p with { Buildings = First.Protection.Buildings, BuildingMargin = First.Protection.BuildingMargin }; break;
            case "roads": S.Protection = p with { Roads = First.Protection.Roads, RoadMargin = First.Protection.RoadMargin }; break;
            case "shore": S.Protection = p with { Shore = First.Protection.Shore }; break;
            case "follow": S.ObjectsFollow = First.ObjectsFollow; break;
        }
    });

    // ---- The height layer ----

    public ObservableCollection<string> Layers { get; } = new();

    /// <summary>The topmost first, as in the hierarchy.</summary>
    public int LayerIndex
    {
        get => session.HeightLayers.Count == 0 ? 0 : session.HeightLayers.Count - 1 - session.ActiveHeightIndex;
        set
        {
            var all = session.HeightLayers;
            if (!refreshing && value >= 0 && value < all.Count) session.SelectHeightLayer(all[all.Count - 1 - value].Id);
        }
    }

    public bool HasLayer => session.ActiveHeightLayer is not null;
    public bool CanChangeLayer => session.ActiveHeightLayer is { Locked: false };
    public string LayerNote => session.ActiveHeightLayer is not { } l ? Tr("made by the first stroke") : l.Locked ? Tr("locked") : l.Visible ? "" : Tr("hidden");
    public string LayerName
    {
        get => session.ActiveHeightLayer?.Name ?? Tr("By hand");
        set
        {
            if (session.ActiveHeightLayer is { } l && !string.IsNullOrWhiteSpace(value) && value.Trim() != l.Name) session.RenameHeightLayer(l.Id, value);
            else OnPropertyChanged();
        }
    }
    public string LayerStrength
    {
        get => Text((session.ActiveHeightLayer?.Strength ?? 1) * 100);
        set
        {
            if (session.ActiveHeightLayer is { } l && InspectorViewModel.TryParse(value, out double v)) { session.SetHeightStrength(l.Id, (float)v / 100); session.CommitHeights(); }
            else OnPropertyChanged();
        }
    }
    public double LayerStrengthSlider
    {
        get => (session.ActiveHeightLayer?.Strength ?? 1) * 100;
        set { if (!refreshing && session.ActiveHeightLayer is { } l) session.SetHeightStrength(l.Id, Fives(value) / 100); }
    }
    public bool LayerStrengthChanged => session.ActiveHeightLayer is { Strength: < 1 };
    [RelayCommand]
    private void ResetLayerStrength() => LayerStrength = "100";

    public bool CanMerge => session.MergeProblem(session.ActiveHeightLayer) is null;
    public string MergeTip => session.MergeProblem(session.ActiveHeightLayer) ?? Tr("This layer and the one below it become one; the ground stays as it is");
    [RelayCommand]
    private void Merge() { if (session.ActiveHeightLayer is { } l) session.MergeHeightLayer(l.Id); }
    [RelayCommand]
    private Task NewLayer() => session.AskNewHeightLayerAsync();

    // ---- The imported heights ----

    public string SourceText => session.Terrain is not { } t ? "" : $"{t.World.HeightSource ?? Tr("not known")}, {t.World.Heights.SamplesX} × {t.World.Heights.SamplesZ}";
    public bool HasTerrain => session.Terrain is not null;
    [RelayCommand]
    private Task Import() => session.AskImportHeightsAsync();
    [RelayCommand]
    private Task Export(string kind) => session.AskExportHeightsAsync(kind);

    // ---- Under the cursor ----

    public string CursorHeight { get; private set; } = "";
    public string CursorSlope { get; private set; } = "";

    private void QueueCursor()
    {
        if (posted || !session.IsSculpt) return;
        posted = true;
        Dispatcher.UIThread.Post(() => { posted = false; RefreshCursor(); }, DispatcherPriority.Input);
    }

    private void RefreshCursor()
    {
        (CursorHeight, CursorSlope) = ("", "");
        if (session is { IsSculpt: true, Terrain.World: { } world, CursorGround: { } g })
        {
            float now = world.Heights.SurfaceHeight(g.X, g.Z), by = 0;
            int k = session.ActiveHeightIndex;
            if (k >= 0) by = HeightLayers.HeightAt(world, k, g.X, g.Z) - HeightLayers.HeightAt(world, k - 1, g.X, g.Z);
            bool imported = world.HeightLayers.All(l => l.Follows) || MathF.Abs(now - HeightLayers.HeightAt(world, -1, g.X, g.Z)) < 0.05f;
            CursorHeight = string.Create(Inv, $"{now:0.0} m, ") + (MathF.Abs(by) >= 0.05f ? Tr($"{(by > 0 ? "+" : "−")}{MathF.Abs(by):0.0} m by this layer")
                : imported ? Tr("as imported") : Tr("not by this layer"));
            CursorSlope = string.Create(Inv, $"{MathF.Acos(Math.Clamp(world.Heights.Normal(g.X, g.Z).Y, -1, 1)) * 180 / MathF.PI:0.0}°");
        }
        OnPropertyChanged(nameof(CursorHeight));
        OnPropertyChanged(nameof(CursorSlope));
    }

    // ---- What the scene shows ----

    public bool GroundSatellite { get => S.Ground == GroundColour.Satellite; set => Set(() => S.Ground = GroundColour.Satellite); }
    public bool GroundHeight { get => S.Ground == GroundColour.Height; set => Set(() => S.Ground = GroundColour.Height); }
    public bool GroundSlope { get => S.Ground == GroundColour.Slope; set => Set(() => S.Ground = GroundColour.Slope); }
    public bool Contours { get => S.Contours; set => Set(() => S.Contours = value); }
    public bool Roads { get => S.Roads; set => Set(() => S.Roads = value); }

    // ---- Values ----

    private static string Text(float v) => v.ToString("0.##", Inv);
    private static float Fives(double v) => (float)Math.Round(v / 5) * 5;

    private void Set(Action change)
    {
        if (refreshing) return;
        change();
        session.SculptEdited();
    }

    private void Number(string text, Action<float> set)
    {
        if (text.Length > 0 && InspectorViewModel.TryParse(text, out double v)) Set(() => set((float)v));
        else OnPropertyChanged(string.Empty); // not a number: the field shows the value in force
    }

    private void Slide(double value, double was, Action<double> set)
    {
        if (Math.Abs(value - was) > 0.3) Set(() => set(value));
    }

    private void Refresh()
    {
        refreshing = true;
        try
        {
            Title = session.IsRiver ? Tr("Water") : Tr("Terrain||mode");
            foreach (var t in Tools) t.IsActive = session.IsSculpt && t.Tool == S.Tool;
            var names = session.HeightLayers.Reverse().Select(l => l.Name + (l.Locked ? Tr("  (locked)") : l.Visible ? "" : Tr("  (hidden)"))).DefaultIfEmpty(Tr("By hand")).ToList();
            if (!names.SequenceEqual(Layers))
            {
                Layers.Clear();
                foreach (var n in names) Layers.Add(n);
            }
            OnPropertyChanged(string.Empty);
        }
        finally { refreshing = false; }
        RefreshCursor();
    }
}
