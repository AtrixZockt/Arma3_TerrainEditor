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
        var assets = new AssetsViewModel(session);
        var checks = new ChecksViewModel(session);
        var build = new BuildViewModel(session);
        var setup = new BuildSetupViewModel(session);
        var console = new ConsoleViewModel(session);
        var scene = new SceneDocumentViewModel(session, brush, sculpt, ground);
        var map = new MapDocumentViewModel(session, brush, sculpt, ground);
        views = [scene, map];
        panels = [hierarchy, inspector, brush, zone, sculpt, ground, setup, assets, surfaces, checks, build, console];
        (inspectorPanel, brushPanel, zonePanel, sculptPanel, groundPanel, surfacesPanel, setupPanel) = (inspector, brush, zone, sculpt, ground, surfaces, setup);
        beforeSurfaces = null;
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
            Proportion = 368 / 1594.0, // six tabs beside each other
            GripMode = GripMode.Hidden,
            Alignment = Alignment.Right,
            VisibleDockables = CreateList<IDockable>(inspector, brush, zone, sculpt, ground, setup),
            ActiveDockable = inspector,
        };
        var bottom = new ToolDock
        {
            Id = "Bottom",
            Proportion = 252 / 850.0,
            GripMode = GripMode.Hidden,
            Alignment = Alignment.Bottom,
            VisibleDockables = CreateList<IDockable>(assets, surfaces, checks, build, console),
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

    private IDockable? inspectorPanel, brushPanel, zonePanel, sculptPanel, groundPanel, surfacesPanel, setupPanel, beforeSurfaces;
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
    /// Brings the panel of the brush, the zone, the terrain or the ground to the front with its tool. With another tool the
    /// inspector comes back in its place, if they share one. The surfaces come and go with the Ground mode in the same way.
    /// </summary>
    public void ShowPanelOf(EditTool tool)
    {
        var wanted = tool switch { EditTool.Brush => brushPanel, EditTool.Zone => zonePanel, EditTool.Sculpt => sculptPanel, EditTool.Ground => groundPanel, _ => null };
        if (wanted is not null) SetActiveDockable(wanted);
        else if (inspectorPanel?.Owner is IDock dock && dock.ActiveDockable is { } front && (front == brushPanel || front == zonePanel || front == sculptPanel || front == groundPanel || front == setupPanel)) SetActiveDockable(inspectorPanel);

        if (surfacesPanel?.Owner is not IDock below) return;
        if (tool == EditTool.Ground && below.ActiveDockable != surfacesPanel)
        {
            beforeSurfaces = below.ActiveDockable;
            SetActiveDockable(surfacesPanel);
        }
        else if (tool != EditTool.Ground && beforeSurfaces is { } before)
        {
            beforeSurfaces = null;
            if (below.ActiveDockable == surfacesPanel && before.Owner == below) SetActiveDockable(before);
        }
    }

    public override void InitLayout(IDockable layout)
    {
        DefaultHostWindowLocator = () => new HostWindow { Title = "DiGii Terrain Studio" };
        base.InitLayout(layout);
    }
}
