using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.App.ViewModels;
using Dock.Avalonia.Controls;
using Dock.Model.Controls;
using Dock.Model.Core;
using Dock.Model.Mvvm;
using Dock.Model.Mvvm.Controls;

namespace DiGii.TerrainStudio.App.Docking;

/// <summary>
/// The default layout, as in the approved mockup: hierarchy on the left,
/// scene and map as tabs in the middle, assets, checks and console below it, inspector on the right. Every panel can be
/// dragged to another edge, tabbed with another, or floated into its own window. The panels of a tool are tabs beside the
/// inspector, so the assets stay in view to drag models from, and are there only while the tool is in use. One the owner put
/// into a place of its own stays. The panels live as long as the window; layouts only place them.
/// </summary>
public sealed class StudioDockFactory : Factory
{
    private readonly EditorSession session;

    public StudioDockFactory(EditorSession session)
    {
        this.session = session;
        session.Shared.ViewRequested += ShowView;
        MakePanels();
    }

    private void MakePanels()
    {
        var hierarchy = new HierarchyViewModel(session);
        var find = new FindViewModel(session);
        var inspector = new InspectorViewModel(session);
        var brush = new ObjectBrushViewModel(session);
        var zone = new ZoneViewModel(session);
        var sculpt = new SculptViewModel(session);
        var ground = new GroundViewModel(session);
        var plants = new PlantsViewModel(session);
        var surfaces = new SurfacesViewModel(session);
        var colours = new ColoursViewModel(session);
        var road = new RoadViewModel(session);
        var profile = new RoadProfileViewModel(session);
        var types = new RoadTypesViewModel(session);
        var line = new LineViewModel(session);
        var recipes = new LineRecipesViewModel(session);
        var place = new PlaceViewModel(session);
        var measure = new MeasureViewModel(session);
        var heights = new MeasureProfileViewModel(session);
        var airfield = new AirfieldViewModel(session);
        var paths = new FlightPathsViewModel(session);
        var assets = new AssetsViewModel(session);
        var checks = new ChecksViewModel(session);
        var build = new BuildViewModel(session);
        var setup = new BuildSetupViewModel(session);
        var console = new ConsoleViewModel(session);
        var scene = new SceneDocumentViewModel(session, brush, line, sculpt, ground, road);
        var map = new MapDocumentViewModel(session, brush, line, sculpt, ground, road);
        views = [scene, map];
        panels = [hierarchy, find, inspector, brush, zone, line, place, measure, airfield, sculpt, ground, plants, road, setup, assets, surfaces, colours, profile, types, recipes, heights, paths, checks, build, console];
        (inspectorPanel, setupPanel, findPanel, plantsPanel) = (inspector, setup, find, plants);
        ofTools = new() { [EditTool.Brush] = brush, [EditTool.Zone] = zone, [EditTool.Line] = line, [EditTool.Names] = place, [EditTool.Measure] = measure, [EditTool.Airfields] = airfield, [EditTool.Sculpt] = sculpt, [EditTool.Ground] = ground, [EditTool.Roads] = road };
        belowOf = new() { [EditTool.Line] = [recipes], [EditTool.Measure] = [heights], [EditTool.Airfields] = [paths], [EditTool.Ground] = [surfaces, colours], [EditTool.Roads] = [profile, types] };
        // Panels are moved, floated and hidden, not closed: there would be no way back but resetting the layout.
        foreach (var p in panels) p.CanClose = false;
        byId = panels.Concat(views).ToDictionary(p => p.Id!);
    }

    public override IRootDock CreateLayout() => CreateLayout(Default);

    /// <summary>The layout of a first start, in shares of the default window.</summary>
    internal static PanelLayout Default => new()
    {
        Main = new()
        {
            Kind = LayoutKind.Row, Id = "Main",
            Parts =
            [
                new() { Kind = LayoutKind.Panels, Id = "Left", Share = 272 / 1594.0, Side = nameof(Alignment.Left), Tabs = ["Hierarchy"] },
                new()
                {
                    Kind = LayoutKind.Column, Id = "Centre",
                    Parts =
                    [
                        new() { Kind = LayoutKind.Views, Id = "Documents", Tabs = ["Scene", "Map"] },
                        new() { Kind = LayoutKind.Panels, Id = "Bottom", Share = 252 / 850.0, Side = nameof(Alignment.Bottom), Tabs = ["Assets", "Surfaces", "Colours", "RoadProfile", "RoadTypes", "LineRecipes", "MeasureProfile", "FlightPaths", "Checks", "Build", "Console"] },
                    ],
                },
                new() { Kind = LayoutKind.Panels, Id = "Right", Share = 380 / 1594.0, Side = nameof(Alignment.Right), Tabs = ["Find", "Inspector", "Brush", "Zone", "Line", "Place", "Measure", "Airfield", "Terrain", "Ground", "Plants", "Road", "BuildSetup"] },
            ],
        },
    };

    /// <summary>
    /// Places the panels as a saved layout says. What it does not know (a panel of a newer version) goes beside the inspector, or
    /// below the scene; what is not a layout gives the default one.
    /// </summary>
    /// <param name="bare">Panels the layout does not name stay away, also those of tools.</param>
    public IRootDock CreateLayout(PanelLayout saved, bool bare = false)
    {
        this.bare = bare;
        if (!saved.Main.All().Any(n => n is { Kind: LayoutKind.Views, Id: "Documents" })) saved = Default;
        homes.Clear();
        before = null;
        var placed = new HashSet<string>();
        var main = Made(saved.Main, placed, true) ?? throw new InvalidOperationException(Tr("A layout without the scene."));
        var windows = saved.Windows.Select(w => (Saved: w, Dock: Made(w.Main, placed, false))).Where(w => w.Dock is not null).ToList();

        var root = CreateRootDock();
        root.Id = "Root";
        root.IsCollapsable = false;
        root.VisibleDockables = CreateList<IDockable>(main);
        root.ActiveDockable = main;
        root.DefaultDockable = main;
        current = root;
        InitDockable(root, null);

        foreach (var (w, dock) in windows)
        {
            var own = CreateRootDock();
            own.Id = "Window";
            own.VisibleDockables = CreateList<IDockable>(dock!);
            own.ActiveDockable = dock;
            own.DefaultDockable = dock;
            var window = CreateDockWindow();
            (window.Id, window.Title, window.Layout) = ("Window", "DiGii Terrain Studio", own);
            var (x, y) = PlaceOnScreen?.Invoke(w.X, w.Y, w.Width, w.Height) ?? (w.X, w.Y);
            (window.X, window.Y, window.Width, window.Height) = (x, y, Math.Max(200, w.Width), Math.Max(120, w.Height));
            own.Window = window;
            AddWindow(root, window);
            InitDockable(own, null);
        }

        // Panels the layout does not name.
        foreach (var p in panels.Concat(views))
        {
            if (placed.Contains(p.Id!)) continue;
            if (views.Contains(p)) { if (DocksOf(main).OfType<DocumentDock>().FirstOrDefault() is { } d) InsertDockable(d, p, d.VisibleDockables!.Count); }
            else if (!bare && !IsOfTool(p)) Place(p, UsualDock(p, main));
        }
        if (!bare) foreach (var p in ToolPanels(session.Tool)) Show(p);
        return root;
    }

    private bool bare;

    /// <summary>A panel is asked for that is away because only the scene or the map is shown.</summary>
    public event Action? PanelsNeeded;

    /// <summary>The scene and the map one behind the other and nothing beside them, but the windows of a layout.</summary>
    internal static PanelLayout OnlyViews(PanelLayout of, ViewKind front) => new()
    {
        Main = new() { Kind = LayoutKind.Row, Id = "Main", Parts = [new() { Kind = LayoutKind.Views, Id = "Documents", Tabs = ["Scene", "Map"], Front = front.ToString() }] },
        Windows = [.. of.Windows],
    };

    /// <summary>Where a window that was saved goes now: the screen it was on may be gone.</summary>
    public Func<double, double, double, double, (double X, double Y)>? PlaceOnScreen { get; set; }

    private IDock? Made(LayoutNode node, HashSet<string> placed, bool main)
    {
        double share = node.Share is > 0.01 and < 0.99 ? node.Share : double.NaN;
        if (node.Kind is LayoutKind.Row or LayoutKind.Column)
        {
            var parts = CreateList<IDockable>();
            foreach (var part in (node.Parts ?? []).Select(p => Made(p, placed, main)).OfType<IDock>())
            {
                if (parts.Count > 0) parts.Add(new ProportionalDockSplitter());
                parts.Add(part);
            }
            return parts.Count == 0 ? null : new ProportionalDock { Id = node.Id ?? "", Proportion = share, Orientation = node.Kind == LayoutKind.Row ? Orientation.Horizontal : Orientation.Vertical, VisibleDockables = parts };
        }
        bool forViews = node.Kind == LayoutKind.Views;
        var named = (node.Tabs ?? []).Select(id => byId.GetValueOrDefault(id)).OfType<IDockable>().Where(p => views.Contains(p) == forViews && placed.Add(p.Id!)).ToList();
        // Panels of tools stay away until their tool is used, unless they have the place for themselves.
        var hidden = named.Any(p => !IsOfTool(p)) ? named.Where(p => IsOfTool(p)).ToList() : [];
        var shown = CreateList<IDockable>([.. named.Except(hidden)]);
        bool keep = forViews && node.Id == "Documents";
        if (shown.Count == 0 && !keep) return null;
        IDock dock = forViews
            ? new DocumentDock { Id = node.Id ?? "", Proportion = share, IsCollapsable = !keep, CanCreateDocument = false, VisibleDockables = shown }
            : new ToolDock { Id = node.Id ?? "", Proportion = share, GripMode = GripMode.Hidden, Alignment = Enum.TryParse(node.Side, out Alignment side) ? side : Alignment.Right, VisibleDockables = shown };
        dock.ActiveDockable = shown.FirstOrDefault(p => p.Id == node.Front) ?? shown.FirstOrDefault();
        foreach (var p in hidden) homes[p] = dock;
        return dock;
    }

    /// <summary>How the panels lie now, to be kept in the settings.</summary>
    public PanelLayout Capture(IRootDock root)
    {
        var made = new PanelLayout { Main = root.VisibleDockables?.OfType<IDock>().Select(Noted).OfType<LayoutNode>().FirstOrDefault() ?? Default.Main };
        foreach (var w in root.Windows ?? [])
        {
            if (w.Host is not null) w.Save();
            if (w.Layout?.VisibleDockables?.OfType<IDock>().Select(Noted).OfType<LayoutNode>().FirstOrDefault() is { } inside)
                made.Windows.Add(new() { X = Whole(w.X), Y = Whole(w.Y), Width = Whole(w.Width), Height = Whole(w.Height), Main = inside });
        }
        // A dock split off or floated has the id of the one it came from.
        var seen = new HashSet<string>();
        foreach (var n in made.Windows.SelectMany(w => w.Main.All())) n.Id = null;
        foreach (var n in made.Main.All()) if (n.Id is { } id && !seen.Add(id)) n.Id = null;
        return made;

        static double Whole(double v) => double.IsFinite(v) ? Math.Round(v) : 0;
    }

    private LayoutNode? Noted(IDock dock)
    {
        double share = double.IsFinite(dock.Proportion) ? Math.Round(dock.Proportion, 4) : 0;
        if (dock is IProportionalDock row)
        {
            var parts = (dock.VisibleDockables ?? []).OfType<IDock>().Select(Noted).OfType<LayoutNode>().ToList();
            return parts.Count == 0 ? null : new() { Kind = row.Orientation == Orientation.Horizontal ? LayoutKind.Row : LayoutKind.Column, Id = dock.Id, Share = share, Parts = parts };
        }
        if (dock is not (IDocumentDock or IToolDock)) return null;
        var tabs = (dock.VisibleDockables ?? []).Where(p => byId.ContainsKey(p.Id ?? "")).ToList();
        foreach (var p in panels) if (homes.GetValueOrDefault(p) == dock && !tabs.Contains(p) && !IsPlaced(p)) tabs.Insert(IndexIn(tabs, p), p);
        if (tabs.Count == 0 && dock.Id != "Documents") return null;
        return new()
        {
            Kind = dock is IDocumentDock ? LayoutKind.Views : LayoutKind.Panels, Id = dock.Id, Share = share, Tabs = [.. tabs.Select(p => p.Id!)],
            Front = dock.ActiveDockable is { } front && !IsOfTool(front) ? front.Id : null, Side = dock is IToolDock t ? t.Alignment.ToString() : null,
        };
    }

    /// <summary>Takes a layout off the screen, with its windows, before another one is shown.</summary>
    public void Leave(IRootDock root)
    {
        foreach (var w in (root.Windows ?? []).ToList()) RemoveWindow(w);
    }

    // ---- Panels that come and go with their tool ----

    private IRootDock? current;
    private readonly Dictionary<IDockable, IDock> homes = []; // where a panel goes that is not shown now

    private bool IsOfTool(IDockable p) => p == findPanel || p == plantsPanel || ofTools.ContainsValue(p) || belowOf.Values.Any(b => b.Contains(p));

    /// <summary>The two pages of the Ground mode have a panel each; an area that is measured has no height profile.</summary>
    private IDockable[] BelowOf(EditTool tool) => belowOf.GetValueOrDefault(tool) is not { } all ? [] : tool switch
    {
        EditTool.Ground => session.Picture.Page ? all[1..] : all[..1],
        EditTool.Measure when session.MeasuresArea => [],
        _ => all,
    };

    /// <summary>The panel a tool brings beside the inspector. The select tool has one while objects are looked for.</summary>
    private IDockable? BesideOf(EditTool tool) => tool == EditTool.Select ? session.IsFinding ? findPanel : null : ofTools.GetValueOrDefault(tool);

    /// <summary>The surfaces have a second panel beside the first: what grows on them.</summary>
    private bool HasPlants(EditTool tool) => tool == EditTool.Ground && !session.Picture.Page && plantsPanel is not null;

    private IEnumerable<IDockable> ToolPanels(EditTool tool)
    {
        if (BesideOf(tool) is { } beside) yield return beside;
        if (HasPlants(tool)) yield return plantsPanel!;
        foreach (var p in BelowOf(tool)) yield return p;
    }

    /// <summary>Whether a panel or a dock is part of what is on screen.</summary>
    private bool IsPlaced(IDockable p)
    {
        for (var (at, n) = (p, 0); n < 50; n++)
        {
            if (at is IRootDock root) return root == current || root.Window is { } w && current?.Windows?.Contains(w) == true;
            if (at.Owner is not IDock owner) return false;
            if (owner.VisibleDockables?.Contains(at) != true) return owner is IRootDock r && IsDockablePinned(at, r);
            at = owner;
        }
        return false;
    }

    private bool IsPinned(IDockable p) => FindRoot(p) is { } root && IsDockablePinned(p, root);

    private static IEnumerable<IDock> DocksOf(IDockable? at) => at is not IDock dock ? [] : (dock.VisibleDockables ?? []).SelectMany(DocksOf).Prepend(dock);

    /// <summary>Beside the inspector, or for what lies below the scene beside the assets.</summary>
    private IDock? UsualDock(IDockable p, IDockable? tree = null)
    {
        var like = belowOf.Values.Any(b => b.Contains(p)) || p.Id is "Assets" or "Checks" or "Build" or "Console" ? byId["Assets"] : byId["Inspector"];
        if (like != p && IsPlaced(like) && like.Owner is IDock dock and not IRootDock) return dock;
        return DocksOf(tree ?? FindRoot(views[0]) ?? FindRoot(views[1])).OfType<IToolDock>().FirstOrDefault();
    }

    private int IndexIn(IEnumerable<IDockable> tabs, IDockable p)
    {
        int own = Array.IndexOf(panels, p), at = 0, n = 0;
        foreach (var t in tabs)
        {
            n++;
            if (Array.IndexOf(panels, t) is >= 0 and var i && i < own) at = n;
        }
        return at;
    }

    private void Place(IDockable p, IDock? dock)
    {
        if (dock?.VisibleDockables is not { } tabs) return;
        InsertDockable(dock, p, IndexIn(tabs, p));
    }

    private void Show(IDockable p)
    {
        if (IsPlaced(p)) return;
        Place(p, homes.TryGetValue(p, out var home) && IsPlaced(home) ? home : UsualDock(p));
    }

    /// <summary>Takes a panel away whose tool is not in use, if others keep its place for it.</summary>
    private void Hide(IDockable p)
    {
        if (!IsPlaced(p) || IsPinned(p) || p.Owner is not IDock { VisibleDockables: { } tabs } dock || tabs.All(IsOfTool)) return;
        homes[p] = dock;
        RemoveDockable(p, false);
    }

    private IDockable? inspectorPanel, setupPanel, findPanel, plantsPanel, before;
    private Dictionary<EditTool, IDockable> ofTools = [];
    private Dictionary<EditTool, IDockable[]> belowOf = []; // what comes to the front below the scene
    private IDockable[] panels = [];
    private IDockable[] views = []; // by ViewKind
    private Dictionary<string, IDockable> byId = [];

    /// <summary>Brings the scene or the map to the front. Side by side both are there already.</summary>
    private void ShowView(ViewKind kind, bool keyboard)
    {
        if (views[(int)kind] is { Owner: IDock dock } view && dock.ActiveDockable != view) SetActiveDockable(view);
    }

    /// <summary>Brings a panel to the front, wherever it is docked.</summary>
    public void ShowPanel(string id)
    {
        if (panels.FirstOrDefault(p => p.Id == id) is not { } panel) return;
        if (bare && !IsPlaced(panel)) PanelsNeeded?.Invoke();
        Show(panel);
        SetActiveDockable(panel);
        if (panel.Owner is IDock dock) SetFocusedDockable(dock, panel);
        // How it is packed beside it, unless the panel of a tool in use is there.
        if (id == "Build" && inspectorPanel?.Owner is IDock beside && beside.ActiveDockable == inspectorPanel && setupPanel is not null) SetActiveDockable(setupPanel);
        // All kinds of findings, and the steps of a build, fit in the strip below the scene, unless it was moved elsewhere or made higher already.
        if (id is "Checks" or "Build" && panel.Owner is ToolDock { Id: "Bottom", Owner: ProportionalDock { Id: "Centre" } centre } bottom && !(bottom.Proportion >= ChecksHeight)
            && centre.VisibleDockables?.Where(d => d != bottom && d is not IProportionalDockSplitter).ToList() is [var above])
            (bottom.Proportion, above.Proportion) = (ChecksHeight, 1 - ChecksHeight);
    }

    private const double ChecksHeight = 316 / 850.0;

    /// <summary>
    /// Brings the panels of the tool with it, and takes those of the tool before away. With a tool that has none the inspector comes
    /// back to the front; below the scene, what was there before.
    /// </summary>
    public void ShowPanelOf(EditTool tool)
    {
        if (bare) return;
        var now = ToolPanels(tool).ToList();
        foreach (var p in now) Show(p);

        if (BesideOf(tool) is { } wanted)
        {
            if (!(HasPlants(tool) && (wanted.Owner as IDock)?.ActiveDockable == plantsPanel)) SetActiveDockable(wanted); // the plants stay in front with another brush
        }
        else if (inspectorPanel?.Owner is IDock dock && dock.ActiveDockable is { } front && (front == setupPanel || front == findPanel || front == plantsPanel || ofTools.ContainsValue(front))) SetActiveDockable(inspectorPanel);

        if (BelowOf(tool) is [{ Owner: IDock below } first, ..] mine)
        {
            if (below.ActiveDockable is not { } shown || !mine.Contains(shown))
            {
                if (below.ActiveDockable is { } other && !IsOfTool(other)) before = other; // not the one of the mode before
                SetActiveDockable(first);
            }
        }
        else if (before is { } was)
        {
            before = null;
            if (was.Owner is IDock back && back.ActiveDockable is { } shown && belowOf.Values.Any(p => p.Contains(shown))) SetActiveDockable(was);
        }

        foreach (var p in panels) if (IsOfTool(p) && !now.Contains(p)) Hide(p);
    }

    public override void InitLayout(IDockable layout)
    {
        DefaultHostWindowLocator = () => new HostWindow { Title = "DiGii Terrain Studio" };
        base.InitLayout(layout);
    }
}
