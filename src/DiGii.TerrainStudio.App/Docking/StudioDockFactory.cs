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
/// dragged to another edge, tabbed with another, or floated into its own window. The object brush, the zone and the terrain
/// are tabs beside the inspector, so the assets stay in view to drag models from; moved to the bottom it lies in three columns.
/// </summary>
public sealed class StudioDockFactory : Factory
{
    private readonly EditorSession session;

    public StudioDockFactory(EditorSession session)
    {
        this.session = session;
        session.Shared.ViewRequested += ShowView;
    }

    public override IRootDock CreateLayout()
    {
        var hierarchy = new HierarchyViewModel(session);
        var inspector = new InspectorViewModel(session);
        var brush = new ObjectBrushViewModel(session);
        var zone = new ZoneViewModel(session);
        var sculpt = new SculptViewModel(session);
        var ground = new GroundViewModel(session);
        var surfaces = new SurfacesViewModel(session);
        var road = new RoadViewModel(session);
        var profile = new RoadProfileViewModel(session);
        var types = new RoadTypesViewModel(session);
        var line = new LineViewModel(session);
        var recipes = new LineRecipesViewModel(session);
        var assets = new AssetsViewModel(session);
        var checks = new ChecksViewModel(session);
        var build = new BuildViewModel(session);
        var setup = new BuildSetupViewModel(session);
        var console = new ConsoleViewModel(session);
        var scene = new SceneDocumentViewModel(session, brush, line, sculpt, ground, road);
        var map = new MapDocumentViewModel(session, brush, line, sculpt, ground, road);
        views = [scene, map];
        panels = [hierarchy, inspector, brush, zone, line, sculpt, ground, road, setup, assets, surfaces, profile, types, recipes, checks, build, console];
        (inspectorPanel, setupPanel) = (inspector, setup);
        ofTools = new() { [EditTool.Brush] = brush, [EditTool.Zone] = zone, [EditTool.Line] = line, [EditTool.Sculpt] = sculpt, [EditTool.Ground] = ground, [EditTool.Roads] = road };
        belowOf = new() { [EditTool.Line] = [recipes], [EditTool.Ground] = [surfaces], [EditTool.Roads] = [profile, types] };
        before = null;
        // Panels are moved, floated and hidden, not closed: there would be no way back but resetting the layout.
        foreach (var p in panels) p.CanClose = false;

        var left = new ToolDock
        {
            Id = "Left",
            Proportion = 272 / 1594.0, // 272 px of the default window
            GripMode = GripMode.Hidden,
            Alignment = Alignment.Left,
            VisibleDockables = CreateList<IDockable>(hierarchy),
            ActiveDockable = hierarchy,
        };
        var right = new ToolDock
        {
            Id = "Right",
            Proportion = 460 / 1594.0, // eight tabs beside each other
            GripMode = GripMode.Hidden,
            Alignment = Alignment.Right,
            VisibleDockables = CreateList<IDockable>(inspector, brush, zone, line, sculpt, ground, road, setup),
            ActiveDockable = inspector,
        };
        var bottom = new ToolDock
        {
            Id = "Bottom",
            Proportion = 252 / 850.0,
            GripMode = GripMode.Hidden,
            Alignment = Alignment.Bottom,
            VisibleDockables = CreateList<IDockable>(assets, surfaces, profile, types, recipes, checks, build, console),
            ActiveDockable = assets,
        };
        var documents = new DocumentDock
        {
            Id = "Documents",
            IsCollapsable = false,
            CanCreateDocument = false,
            VisibleDockables = CreateList<IDockable>(scene, map),
            ActiveDockable = scene,
        };
        var centre = new ProportionalDock
        {
            Id = "Centre",
            Orientation = Orientation.Vertical,
            VisibleDockables = CreateList<IDockable>(documents, new ProportionalDockSplitter(), bottom),
        };
        var main = new ProportionalDock
        {
            Id = "Main",
            Orientation = Orientation.Horizontal,
            VisibleDockables = CreateList<IDockable>(left, new ProportionalDockSplitter(), centre, new ProportionalDockSplitter(), right),
        };

        var root = CreateRootDock();
        root.Id = "Root";
        root.IsCollapsable = false;
        root.VisibleDockables = CreateList<IDockable>(main);
        root.ActiveDockable = main;
        root.DefaultDockable = main;
        return root;
    }

    private IDockable? inspectorPanel, setupPanel, before;
    private Dictionary<EditTool, IDockable> ofTools = [];
    private Dictionary<EditTool, IDockable[]> belowOf = []; // what comes to the front below the scene
    private IDockable[] panels = [];
    private IDockable[] views = []; // by ViewKind

    /// <summary>Brings the scene or the map to the front. Side by side both are there already.</summary>
    private void ShowView(ViewKind kind, bool keyboard)
    {
        if (views[(int)kind] is { Owner: IDock dock } view && dock.ActiveDockable != view) SetActiveDockable(view);
    }

    /// <summary>Brings a panel to the front, wherever it is docked.</summary>
    public void ShowPanel(string id)
    {
        if (panels.FirstOrDefault(p => p.Id == id) is not { } panel) return;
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
    /// Brings the panel of the tool to the front with it. With another tool the inspector comes back in its place, if they share
    /// one. The surfaces and the height profile of roads come and go below the scene in the same way.
    /// </summary>
    public void ShowPanelOf(EditTool tool)
    {
        if (ofTools.TryGetValue(tool, out var wanted)) SetActiveDockable(wanted);
        else if (inspectorPanel?.Owner is IDock dock && dock.ActiveDockable is { } front && (front == setupPanel || ofTools.ContainsValue(front))) SetActiveDockable(inspectorPanel);

        var now = belowOf.GetValueOrDefault(tool);
        if (now is [{ Owner: IDock below } first, ..])
        {
            if (below.ActiveDockable is not { } shown || now.Contains(shown)) return;
            if (!belowOf.Values.Any(p => p.Contains(shown))) before = shown; // not the one of the mode before
            SetActiveDockable(first);
        }
        else if (now is null && before is { } was)
        {
            before = null;
            if (was.Owner is IDock back && back.ActiveDockable is { } shown && belowOf.Values.Any(p => p.Contains(shown))) SetActiveDockable(was);
        }
    }

    public override void InitLayout(IDockable layout)
    {
        DefaultHostWindowLocator = () => new HostWindow { Title = "DiGii Terrain Studio" };
        base.InitLayout(layout);
    }
}
