using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

public partial class HierarchyView : UserControl
{
    private HierarchyViewModel? shown;

    /// <summary>The menu shown last, for tests.</summary>
    internal MenuFlyout? Menu { get; private set; }

    public HierarchyView()
    {
        InitializeComponent();
        List.AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        List.AddHandler(ContextRequestedEvent, OnMenu);
    }

    private HierarchyViewModel? Model => DataContext as HierarchyViewModel;
    private static HierarchyRow? RowOf(object? sender) => (sender as StyledElement)?.DataContext as HierarchyRow;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (shown is not null) shown.BringIntoView -= Scroll;
        shown = Model;
        if (shown is not null) shown.BringIntoView += Scroll;
    }

    private void Scroll(HierarchyRow row) => List.ScrollIntoView(row);

    private void OnEye(object? sender, RoutedEventArgs e) => Model?.ToggleShownCommand.Execute(RowOf(sender));
    private void OnLock(object? sender, RoutedEventArgs e) => Model?.ToggleRowLockCommand.Execute(RowOf(sender));

    private void OnCaret(object? sender, PointerPressedEventArgs e)
    {
        if (RowOf(sender) is not { HasCaret: true } row || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Model?.ToggleOpenCommand.Execute(row);
        e.Handled = true; // folding does not select
    }

    /// <summary>A double click folds a layer, shows a zone, and on a model selects every one of it in the layer.</summary>
    private void OnRowDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        if (row.Kind == HierarchyKind.Model) Model?.SelectRowCommand.Execute(row);
        else if (row.Kind == HierarchyKind.Line) Model?.FrameLineCommand.Execute(row);
        else if (row.Kind == HierarchyKind.Zone) Model?.FrameZoneCommand.Execute(row);
        else if (row.Kind is HierarchyKind.Place or HierarchyKind.Summit) Model?.ShowPlaceCommand.Execute(row);
        else if (row.Kind == HierarchyKind.Road) Model?.FrameRoadCommand.Execute(row);
        else Model?.ToggleOpenCommand.Execute(row);
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (Model is not { SelectedRow: { } row } m) return;
        switch (e.Key)
        {
            case Key.Right when row is { HasCaret: true, IsOpen: false }:
            case Key.Left when row is { HasCaret: true, IsOpen: true }:
                m.ToggleOpenCommand.Execute(row);
                break;
            case Key.F2 when row.Node is { IsLayer: true } n:
                m.RenameLayerCommand.Execute(n);
                break;
            case Key.F2 when row.Zone is not null:
                m.RenameZoneCommand.Execute(row);
                break;
            case Key.F2 when row.Place is not null || row.Summit is not null:
                m.NamePlaceCommand.Execute(row);
                break;
            case Key.Delete when row.Place is not null:
                m.DeletePlaceCommand.Execute(row);
                break;
            case Key.F2 when row.Line is not null:
                m.RenameLineCommand.Execute(row);
                break;
            case Key.Delete when row.Line is not null:
                m.DeleteLineCommand.Execute(row);
                break;
            case Key.F2 when row.Road is not null:
                m.RenameRoadCommand.Execute(row);
                break;
            case Key.Delete when row.Road is not null:
                m.DeleteRoadCommand.Execute(row);
                break;
            case Key.F2 when row.Heights is not null:
                m.RenameHeightsCommand.Execute(row);
                break;
            case Key.Delete when row.Heights is not null:
                m.DeleteHeightsCommand.Execute(row);
                break;
            case Key.Delete when row.Zone is not null:
                m.DeleteZoneCommand.Execute(row);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    /// <summary>The menu of the row under the mouse, with only what applies to it; beside the rows, what can be added.</summary>
    private void OnMenu(object? sender, ContextRequestedEventArgs e)
    {
        if (Model is not { } m || !m.HasTerrain) return;
        var menu = Menu = new MenuFlyout();
        MenuItem Add(string text, System.Windows.Input.ICommand command, object? parameter)
        {
            var item = new MenuItem { Header = text, Command = command, CommandParameter = parameter };
            menu.Items.Add(item);
            return item;
        }
        void Show()
        {
            menu.ShowAt(List, true);
            e.Handled = true;
        }
        if (RowOf(e.Source) is not { } row)
        {
            Add("New layer…", m.NewLayerCommand, null);
            menu.Items.Add(new Separator());
            Add("Draw a zone", m.DrawZoneCommand, null);
            Add("Draw a line", m.DrawLineCommand, null);
            Add("Draw a road", m.DrawRoadCommand, null);
            Add("Add a place name", m.AddNameCommand, null);
            Add("New height layer…", m.NewHeightLayerCommand, null);
            Show();
            return;
        }
        if (row.Kind is HierarchyKind.Place or HierarchyKind.Summit or HierarchyKind.PlaceGroup || row.Key == "places")
        {
            if (row.Place is not null || row.Summit is not null)
            {
                Add("Show it", m.ShowPlaceCommand, row);
                Add("Show it in 3D", m.ShowPlaceInSceneCommand, row);
                menu.Items.Add(new Separator());
                Add(row.Place is null ? "Name it" : "Rename", m.NamePlaceCommand, row).InputGesture = new KeyGesture(Key.F2);
                if (row.Place is not null) Add("Delete", m.DeletePlaceCommand, row).InputGesture = new KeyGesture(Key.Delete);
                menu.Items.Add(new Separator());
            }
            Add("Add a name", m.AddNameCommand, null);
            Show();
            return;
        }
        if (row.Kind == HierarchyKind.Heights || row.Key == "heights")
        {
            if (row.Heights is not null)
            {
                Add("Move up", m.HeightsUpCommand, row);
                Add("Move down", m.HeightsDownCommand, row);
                Add("Merge with the layer below", m.MergeHeightsCommand, row);
                menu.Items.Add(new Separator());
                Add("Rename…", m.RenameHeightsCommand, row).InputGesture = new KeyGesture(Key.F2);
                Add("Delete", m.DeleteHeightsCommand, row).InputGesture = new KeyGesture(Key.Delete);
                menu.Items.Add(new Separator());
                Add(row.IsShown ? "Hide" : "Show", m.ToggleShownCommand, row);
                Add(row.IsLocked ? "Unlock" : "Lock", m.ToggleRowLockCommand, row);
                menu.Items.Add(new Separator());
            }
            else if (row.Key == HierarchyRow.ImportedKey) Add("Import again…", m.ImportHeightsCommand, null);
            Add("New height layer…", m.NewHeightLayerCommand, null);
            menu.ShowAt(List, true);
            e.Handled = true;
            return;
        }
        if (row.Kind is HierarchyKind.Road or HierarchyKind.RoadType || row.Key == "roads")
        {
            if (row.Road is not null)
            {
                Add("Show it in the scene", m.FrameRoadCommand, row);
                Add("Rename…", m.RenameRoadCommand, row).InputGesture = new KeyGesture(Key.F2);
                Add("Delete", m.DeleteRoadCommand, row).InputGesture = new KeyGesture(Key.Delete);
                menu.Items.Add(new Separator());
            }
            Add("Draw a road", m.DrawRoadCommand, null);
            if (row.Road is null)
            {
                Add("Fit the ground to them again", m.FitRoadsCommand, null);
                menu.Items.Add(new Separator());
                Add("Import shapefile…", m.ImportRoadsCommand, null);
                Add("Export…", m.ExportRoadsCommand, null);
            }
            menu.ShowAt(List, true);
            e.Handled = true;
            return;
        }
        if (row.Kind == HierarchyKind.Ground || row.Key == "ground")
        {
            Add("Import mask…", m.ImportMaskCommand, null);
            Add("Export mask…", m.ExportMaskCommand, null);
            menu.Items.Add(new Separator());
            Add("Add surface…", m.AddSurfaceCommand, null);
            menu.ShowAt(List, true);
            e.Handled = true;
            return;
        }
        if (row.Zone is { } zone)
        {
            Add("Show it in the scene", m.FrameZoneCommand, row);
            if (!zone.KeepClear)
            {
                Add(row.CountText == "0" ? "Fill" : "Fill again", m.FillZoneCommand, row);
                if (row.CountText != "0") Add($"Select its {row.CountText} objects", m.SelectZoneObjectsCommand, row);
            }
            menu.Items.Add(new Separator());
            Add("Rename…", m.RenameZoneCommand, row).InputGesture = new KeyGesture(Key.F2);
            Add(zone.KeepClear || row.CountText == "0" ? "Delete" : "Delete with its objects", m.DeleteZoneCommand, row).InputGesture = new KeyGesture(Key.Delete);
        }
        else if (row.Line is not null)
        {
            Add("Show it in the scene", m.FrameLineCommand, row);
            Add("Set again", m.SetLineAgainCommand, row);
            if (row.CountText != "0") Add($"Select its {row.CountText} objects", m.SelectLineObjectsCommand, row);
            Add("Release its objects", m.ReleaseLineCommand, row);
            menu.Items.Add(new Separator());
            Add("Rename…", m.RenameLineCommand, row).InputGesture = new KeyGesture(Key.F2);
            Add(row.CountText == "0" ? "Delete" : "Delete with its objects", m.DeleteLineCommand, row).InputGesture = new KeyGesture(Key.Delete);
        }
        else if (row.Key == "lines") Add("Draw a line", m.DrawLineCommand, null);
        else if (row.Key == "zones")
        {
            Add("Fill all zones", m.FillAllZonesCommand, null);
            Add("Draw a zone", m.DrawZoneCommand, null);
        }
        else if (row.CountText != "0") Add($"Select all {row.CountText}", m.SelectRowCommand, row);
        if (row.Kind == HierarchyKind.Model)
        {
            Add("Select it in every layer", m.SelectAllEverywhereCommand, row.Node);
            menu.Items.Add(new Separator());
            Add($"Replace {(row.CountText == "1" ? "it" : "all " + row.CountText)} here\u2026", m.ReplaceHereCommand, row.Node);
            Add("Replace it in every layer\u2026", m.ReplaceEverywhereCommand, row.Node);
        }
        if (row.Node is { IsLayer: true } layer)
        {
            Add("Move the selection into this layer", m.MoveSelectionHereCommand, layer);
            menu.Items.Add(new Separator());
            Add("Rename…", m.RenameLayerCommand, layer).InputGesture = new KeyGesture(Key.F2);
            Add("Delete layer…", m.DeleteLayerCommand, layer);
        }
        if (row.HasSwitches)
        {
            menu.Items.Add(new Separator());
            Add(row.IsShown ? "Hide" : "Show", m.ToggleShownCommand, row);
            Add(row.IsLocked ? "Unlock" : "Lock", m.ToggleRowLockCommand, row);
        }
        if (row.HasSwitches || row.Kind == HierarchyKind.Model)
        {
            menu.Items.Add(new Separator());
            Add("New layer…", m.NewLayerCommand, null);
        }
        menu.ShowAt(List, true);
        e.Handled = true;
    }
}
