using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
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
        Body.AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        Body.AddHandler(ContextRequestedEvent, OnMenu);
        Body.AddHandler(PointerPressedEvent, OnPress, RoutingStrategies.Tunnel);
        Body.AddHandler(PointerMovedEvent, OnMove, RoutingStrategies.Tunnel);
        Body.AddHandler(PointerReleasedEvent, (_, _) => press = null, RoutingStrategies.Tunnel);
        DragDrop.SetAllowDrop(Body, true);
        Body.AddHandler(DragDrop.DragOverEvent, OnDragOver);
        Body.AddHandler(DragDrop.DragLeaveEvent, (_, _) => Mark(null));
        Body.AddHandler(DragDrop.DropEvent, OnDrop);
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

    /// <summary>Once the lists have their new height: one that opened just now has none yet.</summary>
    private void Scroll(HierarchyRow row) => Dispatcher.UIThread.Post(() =>
        this.GetVisualDescendants().OfType<ListBox>().FirstOrDefault(l => l.DataContext == row.Section)?.ScrollIntoView(row), DispatcherPriority.Background);

    private void OnEye(object? sender, RoutedEventArgs e) => Model?.ToggleShownCommand.Execute(RowOf(sender));
    private void OnLock(object? sender, RoutedEventArgs e) => Model?.ToggleRowLockCommand.Execute(RowOf(sender));

    private void OnBar(object? sender, PointerPressedEventArgs e)
    {
        if (RowOf(sender) is not { } head || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Model?.ToggleOpenCommand.Execute(head);
        e.Handled = true;
    }

    /// <summary>The + of the layers offers a layer or a folder; the others do their one thing by themselves.</summary>
    private void OnAdd(object? sender, RoutedEventArgs e)
    {
        if (Model is not { } m) return;
        Menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        Menu.Items.Add(new MenuItem { Header = Tr("New layer…"), Command = m.NewLayerCommand });
        Menu.Items.Add(new MenuItem { Header = Tr("New folder…"), Command = m.NewFolderCommand });
        Menu.ShowAt((Control)sender!);
    }

    /// <summary>A click on whatever holds something opens or closes it.</summary>
    private void OnRowTapped(object? sender, TappedEventArgs e)
    {
        if (RowOf(sender) is { HasCaret: true } row && !OnButton(e.Source)) Model?.ToggleOpenCommand.Execute(row);
    }

    private static bool OnButton(object? source) => (source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null;

    /// <summary>A double click shows a zone, and on a model selects every one of it in the layer.</summary>
    private void OnRowDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (RowOf(sender) is not { } row || OnButton(e.Source)) return;
        if (row.Kind == HierarchyKind.Model) Model?.SelectRowCommand.Execute(row);
        else if (row.Kind == HierarchyKind.Line) Model?.FrameLineCommand.Execute(row);
        else if (row.Kind == HierarchyKind.Zone) Model?.FrameZoneCommand.Execute(row);
        else if (row.Kind == HierarchyKind.Placed) Model?.FramePlacedCommand.Execute(row);
        else if (row.Kind == HierarchyKind.Area) Model?.FrameAreaCommand.Execute(row);
        else if (row.Kind == HierarchyKind.River) Model?.FrameRiverCommand.Execute(row);
        else if (row.Kind is HierarchyKind.Place or HierarchyKind.Summit) Model?.ShowPlaceCommand.Execute(row);
        else if (row.Kind is HierarchyKind.Airfield) Model?.ShowAirfieldCommand.Execute(row);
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
            case Key.F2 when row.Kind == HierarchyKind.Folder:
                m.RenameFolderCommand.Execute(row);
                break;
            case Key.F2 when row.Zone is not null:
                m.RenameZoneCommand.Execute(row);
                break;
            case Key.F2 when row.Place is not null || row.Summit is not null:
                m.NamePlaceCommand.Execute(row);
                break;
            case Key.Delete when row.Airfield is not null:
                m.DeleteAirfieldCommand.Execute(row);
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
            case Key.F2 when row.River is not null:
                m.RenameRiverCommand.Execute(row);
                break;
            case Key.Delete when row.River is not null:
                m.DeleteRiverCommand.Execute(row);
                break;
            case Key.F2 when row.Area is not null:
                m.RenameAreaCommand.Execute(row);
                break;
            case Key.Delete when row.Area is not null:
                m.DeleteAreaCommand.Execute(row);
                break;
            case Key.F2 when row.Heights is not null:
                m.RenameHeightsCommand.Execute(row);
                break;
            case Key.Delete when row.Heights is not null:
                m.DeleteHeightsCommand.Execute(row);
                break;
            case Key.Delete when row.Kind == HierarchyKind.Placed:
                m.DeletePlacedCommand.Execute(row);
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
            menu.ShowAt(Body, true);
            e.Handled = true;
        }
        if (RowOf(e.Source) is not { } row)
        {
            Add(Tr("New layer…"), m.NewLayerCommand, null);
            Add(Tr("New folder…"), m.NewFolderCommand, null);
            menu.Items.Add(new Separator());
            Add(Tr("Draw a zone"), m.DrawZoneCommand, null);
            Add(Tr("Draw a line"), m.DrawLineCommand, null);
            Add(Tr("Draw a road"), m.DrawRoadCommand, null);
            Add(Tr("Add a place name"), m.AddNameCommand, null);
            Add(Tr("Draw a runway"), m.DrawRunwayCommand, null);
            Add(Tr("New height layer…"), m.NewHeightLayerCommand, null);
            Show();
            return;
        }
        if (row.Kind is HierarchyKind.Place or HierarchyKind.Summit or HierarchyKind.PlaceGroup || row.Key == "places")
        {
            if (row.Place is not null || row.Summit is not null)
            {
                Add(Tr("Show it"), m.ShowPlaceCommand, row);
                Add(Tr("Show it in 3D"), m.ShowPlaceInSceneCommand, row);
                menu.Items.Add(new Separator());
                Add(row.Place is null ? Tr("Name it") : Tr("Rename"), m.NamePlaceCommand, row).InputGesture = new KeyGesture(Key.F2);
                if (row.Place is not null) Add(Tr("Delete"), m.DeletePlaceCommand, row).InputGesture = new KeyGesture(Key.Delete);
                menu.Items.Add(new Separator());
            }
            Add(Tr("Add a name"), m.AddNameCommand, null);
            Show();
            return;
        }
        if (row.Kind is HierarchyKind.Airfield || row.Key == "airfields")
        {
            if (row.Airfield is not null)
            {
                Add(Tr("Show it"), m.ShowAirfieldCommand, row);
                Add(Tr("Show it in 3D"), m.ShowAirfieldInSceneCommand, row);
                menu.Items.Add(new Separator());
                if (row.CountText.Length == 0) Add(Tr("Make it the main airfield"), m.MakeMainAirfieldCommand, row);
                Add(Tr("Delete"), m.DeleteAirfieldCommand, row).InputGesture = new KeyGesture(Key.Delete);
                menu.Items.Add(new Separator());
            }
            Add(Tr("Draw a runway"), m.DrawRunwayCommand, null);
            Show();
            return;
        }
        if (row.River is not null || row.Key == "rivers")
        {
            if (row.River is { } river)
            {
                Add(Tr("Show it in the scene"), m.FrameRiverCommand, row);
                Add(river.Dug ? Tr("Take back") : Tr("Dig it"), m.TurnRiverCommand, row);
                if (river.Dug) Add(Tr("Release||river"), m.ReleaseRiverCommand, row);
                menu.Items.Add(new Separator());
                Add(Tr("Rename…"), m.RenameRiverCommand, row).InputGesture = new KeyGesture(Key.F2);
                Add(Tr("Delete"), m.DeleteRiverCommand, row).InputGesture = new KeyGesture(Key.Delete);
                menu.Items.Add(new Separator());
            }
            Add(Tr("Draw a river"), m.DrawRiverCommand, null);
            Show();
            return;
        }
        if (row.Area is { } area)
        {
            Add(Tr("Show it in the scene"), m.FrameAreaCommand, row);
            Add(area is { IsFilled: true, Stale: false } ? Tr("Take back") : Tr("Fill"), m.TurnAreaCommand, row);
            menu.Items.Add(new Separator());
            Add(Tr("Rename…"), m.RenameAreaCommand, row).InputGesture = new KeyGesture(Key.F2);
            Add(Tr("Delete"), m.DeleteAreaCommand, row).InputGesture = new KeyGesture(Key.Delete);
            Show();
            return;
        }
        if (row.Kind == HierarchyKind.Heights || row.Key == "heights")
        {
            if (row.Heights is not null)
            {
                Add(Tr("Move up"), m.HeightsUpCommand, row);
                Add(Tr("Move down"), m.HeightsDownCommand, row);
                Add(Tr("Merge with the layer below"), m.MergeHeightsCommand, row);
                menu.Items.Add(new Separator());
                Add(Tr("Rename…"), m.RenameHeightsCommand, row).InputGesture = new KeyGesture(Key.F2);
                Add(Tr("Delete"), m.DeleteHeightsCommand, row).InputGesture = new KeyGesture(Key.Delete);
                menu.Items.Add(new Separator());
                Add(row.IsShown ? Tr("Hide") : Tr("Show"), m.ToggleShownCommand, row);
                Add(row.IsLocked ? Tr("Unlock") : Tr("Lock"), m.ToggleRowLockCommand, row);
                menu.Items.Add(new Separator());
            }
            else if (row.Key == HierarchyRow.ImportedKey) Add(Tr("Import again…"), m.ImportHeightsCommand, null);
            Add(Tr("New height layer…"), m.NewHeightLayerCommand, null);
            menu.ShowAt(Body, true);
            e.Handled = true;
            return;
        }
        if (row.Kind is HierarchyKind.Road or HierarchyKind.RoadType || row.Key == "roads")
        {
            if (row.Road is not null)
            {
                Add(Tr("Show it in the scene"), m.FrameRoadCommand, row);
                Add(Tr("Rename…"), m.RenameRoadCommand, row).InputGesture = new KeyGesture(Key.F2);
                Add(Tr("Delete"), m.DeleteRoadCommand, row).InputGesture = new KeyGesture(Key.Delete);
                menu.Items.Add(new Separator());
            }
            Add(Tr("Draw a road"), m.DrawRoadCommand, null);
            if (row.Road is null)
            {
                Add(Tr("Fit the ground to them again"), m.FitRoadsCommand, null);
                menu.Items.Add(new Separator());
                Add(Tr("Import shapefile…"), m.ImportRoadsCommand, null);
                Add(Tr("Export…"), m.ExportRoadsCommand, null);
            }
            menu.ShowAt(Body, true);
            e.Handled = true;
            return;
        }
        if (row.Key.StartsWith("picture"))
        {
            Add(Tr("Import or make…"), m.MakePictureCommand, null);
            Add(Tr("Export…"), m.ExportPictureCommand, null);
            menu.ShowAt(Body, true);
            e.Handled = true;
            return;
        }
        if (row.Kind == HierarchyKind.Ground || row.Key == "ground")
        {
            Add(Tr("Import mask…"), m.ImportMaskCommand, null);
            Add(Tr("Export mask…"), m.ExportMaskCommand, null);
            menu.Items.Add(new Separator());
            Add(Tr("Add surface…"), m.AddSurfaceCommand, null);
            menu.ShowAt(Body, true);
            e.Handled = true;
            return;
        }
        if (row.Kind is HierarchyKind.Prefab or HierarchyKind.Placed || row.Key == "prefabs")
        {
            if (row.Placed is { } placed && !m.IsEditingPrefab)
            {
                bool one = row.Kind == HierarchyKind.Placed;
                if (one)
                {
                    Add(Tr("Show it in the scene"), m.FramePlacedCommand, row);
                    Add(Tr("Edit prefab"), m.EditPlacedCommand, row);
                }
                else Add(Tr($"Select all {row.CountText}"), m.SelectPlacedCommand, row);
                if (m.HasOlder(row)) Add(one ? Tr("Update") : Tr("Update all"), m.UpdatePlacedCommand, row);
                Add(one ? Tr("Release||of its prefab") : Tr("Release all"), m.ReleasePlacedCommand, row);
                if (one) Add(Tr("Delete"), m.DeletePlacedCommand, row).InputGesture = new KeyGesture(Key.Delete);
                menu.Items.Add(new Separator());
            }
            Add(Tr("Show the prefabs"), m.ShowPrefabsCommand, null);
            Show();
            return;
        }
        if (row.Zone is { } zone)
        {
            Add(Tr("Show it in the scene"), m.FrameZoneCommand, row);
            if (!zone.KeepClear)
            {
                Add(row.CountText == "0" ? Tr("Fill") : Tr("Fill again"), m.FillZoneCommand, row);
                if (row.CountText != "0") Add(Tr($"Select its {row.CountText} objects"), m.SelectZoneObjectsCommand, row);
            }
            menu.Items.Add(new Separator());
            Add(Tr("Rename…"), m.RenameZoneCommand, row).InputGesture = new KeyGesture(Key.F2);
            Add(zone.KeepClear || row.CountText == "0" ? Tr("Delete") : Tr("Delete with its objects"), m.DeleteZoneCommand, row).InputGesture = new KeyGesture(Key.Delete);
        }
        else if (row.Line is not null)
        {
            Add(Tr("Show it in the scene"), m.FrameLineCommand, row);
            Add(Tr("Set again"), m.SetLineAgainCommand, row);
            if (row.CountText != "0") Add(Tr($"Select its {row.CountText} objects"), m.SelectLineObjectsCommand, row);
            Add(Tr("Release its objects"), m.ReleaseLineCommand, row);
            menu.Items.Add(new Separator());
            Add(Tr("Rename…"), m.RenameLineCommand, row).InputGesture = new KeyGesture(Key.F2);
            Add(row.CountText == "0" ? Tr("Delete") : Tr("Delete with its objects"), m.DeleteLineCommand, row).InputGesture = new KeyGesture(Key.Delete);
        }
        else if (row.Key == "lines") Add(Tr("Draw a line"), m.DrawLineCommand, null);
        else if (row.Key == "zones")
        {
            Add(Tr("Fill all zones"), m.FillAllZonesCommand, null);
            Add(Tr("Draw a zone"), m.DrawZoneCommand, null);
        }
        else if (row.CountText != "0") Add(Tr($"Select all {row.CountText}"), m.SelectRowCommand, row);
        if (row.Kind == HierarchyKind.Model)
        {
            Add(Tr("Select it in every layer"), m.SelectAllEverywhereCommand, row.Node);
            menu.Items.Add(new Separator());
            Add(Tr($"Replace {(row.CountText == "1" ? Tr("it") : Tr("all ") + row.CountText)} here\u2026"), m.ReplaceHereCommand, row.Node);
            Add(Tr("Replace it in every layer\u2026"), m.ReplaceEverywhereCommand, row.Node);
        }
        if (row.Node is { IsLayer: true } layer)
        {
            Add(Tr("Move the selection into this layer"), m.MoveSelectionHereCommand, layer);
            Add(Tr("New objects go here"), m.MakeTargetCommand, layer).IsEnabled = !row.IsTarget;
            menu.Items.Add(new Separator());
            Add(Tr("Rename…"), m.RenameLayerCommand, layer).InputGesture = new KeyGesture(Key.F2);
            Add(Tr("Delete layer…"), m.DeleteLayerCommand, layer);
            if (layer.Children.Select(c => c.Category).Distinct().Count() > 1) Add(Tr("Split by kind"), m.SplitCommand, layer);
            var merge = new MenuItem { Header = Tr("Merge into") };
            foreach (var other in m.OtherLayers(layer))
                merge.Items.Add(new MenuItem { Header = new TextBlock { Text = other.Name }, IsEnabled = !other.Locked, Command = new RelayCommand(() => m.MergeInto(layer, other.Index)) });
            if (merge.Items.Count > 0) menu.Items.Add(merge);
            var into = new MenuItem { Header = Tr("Move to folder") };
            foreach (var f in m.Folders.Where(f => f != layer.Folder)) into.Items.Add(new MenuItem { Header = new TextBlock { Text = f }, Command = new RelayCommand(() => m.PutInFolder(layer, f)) });
            if (layer.Folder.Length > 0) into.Items.Add(new MenuItem { Header = Tr("No folder"), Command = new RelayCommand(() => m.PutInFolder(layer, "")) });
            if (into.Items.Count > 0) into.Items.Add(new Separator());
            into.Items.Add(new MenuItem { Header = Tr("New folder…"), Command = m.NewFolderCommand, CommandParameter = layer });
            menu.Items.Add(into);
        }
        if (row.Kind == HierarchyKind.Folder)
        {
            menu.Items.Add(new Separator());
            Add(Tr("Rename folder…"), m.RenameFolderCommand, row).InputGesture = new KeyGesture(Key.F2);
            Add(Tr("Remove folder, keep its layers"), m.RemoveFolderCommand, row);
        }
        if (row.HasSwitches)
        {
            menu.Items.Add(new Separator());
            Add(row.IsShown ? Tr("Hide") : Tr("Show"), m.ToggleShownCommand, row);
            Add(row.IsLocked ? Tr("Unlock") : Tr("Lock"), m.ToggleRowLockCommand, row);
            if (row.Kind != HierarchyKind.Section) Add(row.Kind == HierarchyKind.Folder ? Tr("Show only this folder") : Tr("Show only this layer"), m.ShowOnlyCommand, row);
            Add(Tr("Show all layers"), m.ShowAllCommand, null);
        }
        if (row.HasSwitches || row.Kind is HierarchyKind.Model or HierarchyKind.Category or HierarchyKind.Folder)
        {
            menu.Items.Add(new Separator());
            if (row.Kind == HierarchyKind.Folder) Add(Tr("New layer in this folder…"), m.NewLayerCommand, row);
            else Add(Tr("New layer…"), m.NewLayerCommand, null);
            Add(Tr("New folder…"), m.NewFolderCommand, null);
        }
        menu.ShowAt(Body, true);
        e.Handled = true;
    }

    // ---- Layers dragged into folders ----

    private PointerPressedEventArgs? press;
    private Point pressPoint;
    private HierarchyNode? pressed, dragged;
    private ListBoxItem? marked;

    private void Mark(ListBoxItem? row)
    {
        if (row == marked) return;
        marked?.Classes.Remove("drop");
        marked = row;
        marked?.Classes.Add("drop");
    }

    private void OnPress(object? sender, PointerPressedEventArgs e)
    {
        press = null;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || RowOf(e.Source) is not { Kind: HierarchyKind.Layer, Node: { } layer } || OnButton(e.Source)) return;
        (press, pressed, pressPoint) = (e, layer, e.GetPosition(this));
    }

    private async void OnMove(object? sender, PointerEventArgs e)
    {
        if (press is not { } start || Point.Distance(e.GetPosition(this), pressPoint) < 6) return;
        press = null;
        dragged = pressed;
        try
        {
            var data = new DataTransfer();
            data.Add(DataTransferItem.CreateText(dragged!.Name));
            await DragDrop.DoDragDropAsync(start, data, DragDropEffects.Move);
        }
        finally
        {
            dragged = null;
            Mark(null);
        }
    }

    /// <summary>Marks what the layer would go to: a folder, or a layer it would share a new folder with.</summary>
    private void OnDragOver(object? sender, DragEventArgs e)
    {
        var row = RowOf(e.Source);
        bool takes = dragged is not null && Model?.TakesDrop(row, dragged) == true;
        HierarchyRow? target = null;
        if (takes && Model!.PartnerAt(row, dragged!) is not null) target = row;
        else if (takes && Model!.FolderAt(row) is { Length: > 0 } folder) target = Model.Rows.FirstOrDefault(r => r.Kind == HierarchyKind.Folder && r.Name == folder);
        Mark(target is null ? null : this.GetVisualDescendants().OfType<ListBoxItem>().FirstOrDefault(i => i.DataContext == target));
        e.DragEffects = takes ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        var row = RowOf(e.Source);
        // Once the drag is over: a question cannot be asked in the middle of it.
        if (dragged is { } layer && Model is { } m) Dispatcher.UIThread.Post(() => _ = m.DropAsync(layer, row));
        Mark(null);
        e.Handled = true;
    }
}
